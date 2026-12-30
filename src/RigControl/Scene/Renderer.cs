using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using RigControl.Core;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace RigControl.Scene;

/// <summary>A label in the page and the part of the PC its thin line points to: from X0 along to X1 at height Y, then to the part.</summary>
/// <param name="Id">The same line as before: it glides from where it was.</param>
public readonly record struct Leader(Vector3 Anchor, float X0, float X1, float Y, string Id = "");

/// <summary>Where the camera stands: the PC turned by Pitch and Yaw (degrees) about Pivot, which sits at X (share of the width) and
/// Y (dips on the screen) from the middle, and Z towards the eye.</summary>
public readonly record struct Shot(float Pitch, float Yaw, float X, float Y, float Z, Vector3 Pivot)
{
    const float D = 1100, Near = 120, Far = 6000, K = Far / (Far - Near);
    /// <summary>To the screen (view * projection), like a CSS 3D transform; y down. The same picture at every size: only its scale follows the window.</summary>
    public Matrix4x4 Matrix(float w, float h, out Matrix4x4 view)
    {
        const float rad = MathF.PI / 180; float fit = MathF.Min(h / 860, w / 1240);
        view = Matrix4x4.CreateTranslation(-Pivot) * Matrix4x4.CreateRotationY(Yaw * rad) * Matrix4x4.CreateRotationX(Pitch * rad)
            * Matrix4x4.CreateTranslation(X * w / fit * (D - Z) / D, Y / fit * (D - Z) / D, Z);
        return view * new Matrix4x4(2 * fit / w, 0, 0, 0, 0, -2 * fit / h, 0, 0, 0, 0, -K / D, -1 / D, 0, 0, K * (1 - Near / D), 1);
    }
    public static Vector2 Project(in Matrix4x4 m, Vector3 p, float w, float h) { var q = Vector4.Transform(new Vector4(p, 1), m); return new((q.X / q.W + 1) * w / 2, (1 - q.Y / q.W) * h / 2); }
    public static readonly Vector3 Eye = new(0, 0, D);
}

/// <summary>What the PC is doing, handed over about once a second. One entry per fan of the model.</summary>
/// <param name="Rpm">NaN: not reading, so the fan stands still and its ring is dark.</param>
/// <param name="Color">Each ring's colour, 0 to 1.</param>
/// <param name="Hot">The hottest temperature, for the lights and the air leaving the case.</param>
/// <param name="Lit">The fans to pick out, the others fade back; null = all.</param>
public sealed record SceneLive(float[] Rpm, Vector3[] Color, float Hot, string[]? Lit);

/// <summary>The lights of one part (<see cref="PcModel.RowOf"/>, or FanRow and the fan's number): which of a device's LEDs, in order along it or around it.</summary>
public sealed record LitRow(int Row, string Device, int[] Leds, bool Ring);
/// <summary>Where every light is, and what they all show now.</summary>
public sealed record LitMap(LitRow[] Rows, Func<IReadOnlyDictionary<string, Rgb[]>?> Now);

/// <summary>The 3D view. Its own thread owns the device, the swap chain and every frame; the page only sets the fields under
/// "from the page". A lost device is built again; without one Windows draws in software.</summary>
public sealed unsafe class Renderer
{
    // from the page
    public volatile float MouseX = -1, MouseY = -1, Width, Height, Scale, Refresh = 60, Bottom = float.MaxValue;
    public volatile bool Focused = true, Leading = true, Tilt = true;
    public volatile Leader[] Leaders = []; /* the window changes size: lines follow at once */ public volatile bool Snap; public volatile Palette Palette = Palette.Normal; public volatile BandView? Band;
    public volatile PcModel Model; public volatile SceneLive? Live;
    /// <summary>Parts show their lights; null: the temperatures.</summary>
    public volatile LitMap? Map;
    /// <summary>What the keyboard's screen shows, 128 by 40, row by row; null: it's dark.</summary>
    public volatile bool[]? Screen;
    /// <summary>The parts to pick out, the others fade back; null = all.</summary>
    public volatile IReadOnlySet<string>? Picked;
    /// <summary>How light the room is: less where the lights matter.</summary>
    public volatile float Room = 1;
    public Shot Shot { set { _shot = new(value); Touch(); } }
    sealed record Box(Shot S); volatile Box _shot = new(default(Shot));
    public bool Calm { get => _calm; set { _calm = value; _wake.Set(); } }
    /// <summary>The low mode: it slows down to a still picture, drawn about once a second, and speeds up again from there.</summary>
    public bool Low { get => _low; set { _low = value; _wake.Set(); } }
    bool Still => _calm || _low && _go <= 0;
    public bool Paused { get => _paused; set { if (_paused == value) return; _paused = value; if (!value) _wake.Set(); } }
    /// <summary>Something is being touched: the next half second runs at the screen's full rate.</summary>
    public void Touch() { Volatile.Write(ref _touched, Stopwatch.GetTimestamp()); if (_calm || _low || _rests) _wake.Set(); }
    /// <summary>Neither the graphics card nor Windows' software drawing works (on the render thread). It keeps trying.</summary>
    public event Action<string?>? Failed;
    public bool Software { get; private set; }

    float _go = 1; volatile bool _calm, _low, _paused, _quit, _rests; long _touched;
    readonly AutoResetEvent _wake = new(false); readonly Thread _thread;
    readonly Action<nint> _show; // hands the swap chain to the panel, on its thread

    [StructLayout(LayoutKind.Sequential)]
    struct FrameData { public Matrix4x4 VP, LightVP; public Vector4 Eye, Heat, Screen, Sun, Streak, Back; public Lights Glow, GlowColor; public Vector4 More; }
    const int MostLights = 14; // of fans; the rest are the other parts'
    const int AllLights = 30; [InlineArray(AllLights)] struct Lights { Vector4 _; }
    [StructLayout(LayoutKind.Sequential)] struct Inst { public Vector4 X, Y, N, At, Light; }
    [StructLayout(LayoutKind.Sequential)] struct Air { public Vector4 A, B, C, D; }

    public Renderer(Action<nint> show, PcModel model, float width, float height, float scale)
    {
        _show = show; Model = model; Width = width; Height = height; Scale = scale;
        _thread = new Thread(Run) { Name = "3D view", IsBackground = true, Priority = ThreadPriority.AboveNormal };
    }
    public void Start() => _thread.Start();
    /// <summary>Ends the thread, which frees everything on the graphics card.</summary>
    public void Stop() { _quit = true; _wake.Set(); _thread.Join(1000); }
    int Px(float dips) => Math.Max(8, (int)MathF.Round(dips * Scale));

    // ---- the device: everything here belongs to one, and goes with it
    ID3D11Device _dev = null!; ID3D11DeviceContext _ctx = null!; IDXGISwapChain2 _swap = null!; nint _waitable;
    readonly List<IDisposable> _own = []; T Own<T>(T x) where T : IDisposable { _own.Add(x); return x; }
    ID3D11RenderTargetView? _rtv, _show2D; ID3D11DepthStencilView? _dsv; ID3D11Texture2D? _msaa, _back; ID3D11ShaderResourceView? _msaaView; int _pw, _ph, _sh, _samples; bool _fresh; float _atlasScale;
    ID3D11VertexShader _sceneVS = null!, _frameVS = null!, _rotorVS = null!, _haloVS = null!, _airVS = null!, _flatVS = null!, _wholeVS = null!, _shadowVS = null!, _frameShadowVS = null!, _heightVS = null!, _frameHeightVS = null!;
    ID3D11PixelShader _scenePS = null!, _haloPS = null!, _airPS = null!, _flatPS = null!, _litePS = null!, _glassPS = null!, _floorPS = null!, _resolvePS = null!;
    ID3D11Texture2D _rowsTex = null!; ID3D11ShaderResourceView _rowsView = null!;
    ID3D11InputLayout _sceneIL = null!, _fanIL = null!, _haloIL = null!, _airIL = null!, _flatIL = null!;
    ID3D11Buffer _cb = null!, _frameVB = null!, _rotorVB = null!, _instVB = null!, _airVB = null!, _flatVB = null!, _flatIB = null!; ID3D11Buffer? _caseVB;
    ID3D11BlendState _blend = null!; ID3D11DepthStencilState _write = null!, _same = null!, _read = null!, _off = null!; ID3D11RasterizerState _raster = null!;
    ID3D11SamplerState _cmp = null!, _linear = null!; ID3D11ShaderResourceView _shadow = null!; ID3D11DepthStencilView _shadowDsv = null!, _heightDsv = null!; ID3D11ShaderResourceView _heights = null!; ID3D11ShaderResourceView? _atlas, _legends, _dots; ID3D11Texture2D? _dotsTex; bool[]? _shown;
    const SwapChainFlags Flags = SwapChainFlags.FrameLatencyWaitableObject; const int MostFans = PcModel.MostFans, MostAir = 170;
    static readonly Mesh FrameMesh = Mesh.Frame(), RotorMesh = Mesh.Rotor(); int _caseN, _floorN, _glassN; PcModel? _built;

    static byte[] Code(string name)
    {
        using var s = typeof(Renderer).Assembly.GetManifestResourceStream(name + ".cso") ?? throw new InvalidOperationException($"shader {name} is missing");
        var b = new byte[s.Length]; s.ReadExactly(b); return b;
    }
    // Building a model leaves tens of megabytes behind, which the runtime would keep for a long time: they go back once the page is there.
    static readonly Timer Tidier = new(_ =>
    {
        System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
#if UITEST
        AppConfig.Log?.Invoke($"tidied: {GC.GetGCMemoryInfo(GCKind.FullBlocking).PauseDurations[0].TotalMilliseconds:0.0} ms, {Process.GetCurrentProcess().PrivateMemorySize64 >> 20} MB");
#endif
    });
    static void Tidy() => Tidier.Change(1500, Timeout.Infinite);

    ID3D11Buffer Static<T>(T[] data, BindFlags bind) where T : unmanaged => _dev.CreateBuffer(data, bind, ResourceUsage.Immutable);
    ID3D11Buffer Dynamic(int bytes, BindFlags bind) => Own(_dev.CreateBuffer(new BufferDescription((uint)bytes, bind, ResourceUsage.Dynamic, CpuAccessFlags.Write)));

    void Create(bool software)
    {
#if UITEST
        if (Test == "none") throw new InvalidOperationException("no graphics device (test)");
        software |= Test == "warp";
#endif
        D3D11.D3D11CreateDevice(null, software ? DriverType.Warp : DriverType.Hardware, DeviceCreationFlags.BgraSupport | DeviceCreationFlags.PreventInternalThreadingOptimizations /* a driver's own threads cost more here than they save */, [FeatureLevel.Level_11_0], out ID3D11Device? dev, out ID3D11DeviceContext? ctx).CheckError();
        _dev = Own(dev!); _ctx = Own(ctx!); Software = software; _samples = software ? 1 : 4;
        using (var dxgi = _dev.QueryInterface<IDXGIDevice1>())
        using (var adapter = dxgi.GetAdapter())
        using (var factory = adapter.GetParent<IDXGIFactory2>())
        {
            // "Microsoft Basic Render Driver": Windows has no driver for the card and draws in software anyway
            if (!software && adapter.Description is { VendorId: 0x1414 }) { Software = true; _samples = 1; }
            _pw = Px(Width); _ph = Px(Height);
            using var sc = factory.CreateSwapChainForComposition(_dev, new SwapChainDescription1
            {
                Width = (uint)_pw, Height = (uint)_ph, Format = Format.B8G8R8A8_UNorm, SampleDescription = new(1, 0), BufferUsage = Usage.RenderTargetOutput,
                BufferCount = 3, Scaling = Scaling.Stretch, SwapEffect = SwapEffect.FlipDiscard, AlphaMode = Vortice.DXGI.AlphaMode.Ignore, Flags = Flags,
            });
            _swap = Own(sc.QueryInterface<IDXGISwapChain2>()); _swap.MaximumFrameLatency = 1; _waitable = _swap.FrameLatencyWaitableObject;
        }

        ID3D11VertexShader VS(string n) => Own(_dev.CreateVertexShader(Code(n))); ID3D11PixelShader PS(string n) => Own(_dev.CreatePixelShader(Code(n)));
        _sceneVS = VS("SceneVS"); _frameVS = VS("FrameVS"); _rotorVS = VS("RotorVS"); _haloVS = VS("HaloVS"); _airVS = VS("AirVS"); _flatVS = VS("FlatVS"); _shadowVS = VS("ShadowVS"); _frameShadowVS = VS("FrameShadowVS"); _heightVS = VS("HeightVS"); _frameHeightVS = VS("FrameHeightVS");
        _scenePS = PS("ScenePS"); _haloPS = PS("HaloPS"); _airPS = PS("AirPS"); _flatPS = PS("FlatPS"); _litePS = PS("LitePS"); _glassPS = PS("GlassPS"); _floorPS = PS("FloorPS"); _resolvePS = PS("ResolvePS"); _wholeVS = VS("WholeVS");
        InputElementDescription[] vert = [new("POSITION", 0, Format.R32G32B32_Float, 0, 0), new("NORMAL", 0, Format.R32G32B32_Float, 12, 0), new("COLOR", 0, Format.R8G8B8A8_UNorm, 24, 0), new("PART", 0, Format.R32_UInt, 28, 0)];
        InputElementDescription[] Per(string s, int n, uint slot) => [.. Enumerable.Range(0, n).Select(i => new InputElementDescription(s, (uint)i, Format.R32G32B32A32_Float, (uint)i * 16, slot, InputClassification.PerInstanceData, 1))];
        _sceneIL = Own(_dev.CreateInputLayout(vert, Code("SceneVS"))); _fanIL = Own(_dev.CreateInputLayout([.. vert, .. Per("I", 5, 1)], Code("RotorVS")));
        _haloIL = Own(_dev.CreateInputLayout(Per("I", 5, 0), Code("HaloVS"))); _airIL = Own(_dev.CreateInputLayout(Per("S", 4, 0), Code("AirVS")));
        _flatIL = Own(_dev.CreateInputLayout([new("POSITION", 0, Format.R32G32_Float, 0, 0), new("UV", 0, Format.R32G32_Float, 8, 0), new("COLOR", 0, Format.R8G8B8A8_UNorm, 16, 0), new("K", 0, Format.R32_Float, 20, 0)], Code("FlatVS")));

        _frameVB = Own(Static(FrameMesh.V.ToArray(), BindFlags.VertexBuffer)); _rotorVB = Own(Static(RotorMesh.V.ToArray(), BindFlags.VertexBuffer));
        _cb = Dynamic((sizeof(FrameData) + 15) / 16 * 16, BindFlags.ConstantBuffer); _instVB = Dynamic(sizeof(Inst) * MostFans, BindFlags.VertexBuffer); _airVB = Dynamic(sizeof(Air) * MostAir, BindFlags.VertexBuffer);
        _flatVB = Dynamic(sizeof(FlatVertex) * _flat.V.Length, BindFlags.VertexBuffer);
        var ix = new ushort[Flat.MaxQuads * 6]; for (int i = 0; i < Flat.MaxQuads; i++) { int v = i * 4, k = i * 6; ix[k] = (ushort)v; ix[k + 1] = (ushort)(v + 1); ix[k + 2] = (ushort)(v + 2); ix[k + 3] = (ushort)v; ix[k + 4] = (ushort)(v + 2); ix[k + 5] = (ushort)(v + 3); }
        _flatIB = Own(Static(ix, BindFlags.IndexBuffer));

        _rowsTex = Own(_dev.CreateTexture2D(new Texture2DDescription(Format.R8G8B8A8_UNorm, Columns, PcModel.Rows, 1, 1, BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write))); _rowsView = Own(_dev.CreateShaderResourceView(_rowsTex));

        _blend = Own(_dev.CreateBlendState(new BlendDescription(Blend.One, Blend.InverseSourceAlpha))); // colours arrive premultiplied; alpha 0 adds light
        _write = Own(_dev.CreateDepthStencilState(DepthStencilDescription.Default)); _same = Own(_dev.CreateDepthStencilState(new DepthStencilDescription(true, DepthWriteMask.Zero, ComparisonFunction.LessEqual))); _read = Own(_dev.CreateDepthStencilState(DepthStencilDescription.DepthRead)); _off = Own(_dev.CreateDepthStencilState(DepthStencilDescription.None));
        _raster = Own(_dev.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { MultisampleEnable = true, DepthClipEnable = true }));
        _cmp = Own(_dev.CreateSamplerState(new SamplerDescription(Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.LessEqual, 0, 0)));
        _linear = Own(_dev.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.Never, 0, float.MaxValue)));
        (ID3D11DepthStencilView, ID3D11ShaderResourceView) Map()
        {
            using var tex = _dev.CreateTexture2D(new Texture2DDescription(Format.R16_Typeless, ShadowSize, ShadowSize, 1, 1, BindFlags.DepthStencil | BindFlags.ShaderResource));
            return (Own(_dev.CreateDepthStencilView(tex, new DepthStencilViewDescription(DepthStencilViewDimension.Texture2D, Format.D16_UNorm))), Own(_dev.CreateShaderResourceView(tex, new ShaderResourceViewDescription(ShaderResourceViewDimension.Texture2D, Format.R16_UNorm, 0, 1))));
        }
        (_shadowDsv, _shadow) = Map(); (_heightDsv, _heights) = Map(); _lite = Software;
        var sun = Vector3.Normalize(new(-.38f, -.34f, 1)); _fd.Sun = new(sun, 0);
        _fd.LightVP = Matrix4x4.CreateLookAt(sun * 1200, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreateOrthographic(1120, 1120, 400, 2000);
    }

    void Free()
    {
        try { _ctx?.ClearState(); _ctx?.Flush(); } catch { } // a lost device may refuse
        foreach (IDisposable? d in (IDisposable?[])[_caseVB, _atlas, _legends, _dots, _dotsTex]) d?.Dispose(); Drop();
        (_caseVB, _atlas, _legends, _dots, _dotsTex, _shown) = (null, null, null, null, null, null);
        for (int i = _own.Count; i-- > 0;) _own[i].Dispose();
        _own.Clear(); if (_waitable != 0) Native.CloseHandle(_waitable); _waitable = 0; _atlasScale = 0; _built = null; _shape = 0; _ctx = null!; _dev = null!; _swap = null!;
    }

    /// <summary>The big pictures it draws into, which come back with the next frame.</summary>
    void Drop()
    {
        foreach (IDisposable? d in (IDisposable?[])[_rtv, _show2D, _dsv, _msaaView, _msaa, _back]) d?.Dispose();
        (_rtv, _show2D, _dsv, _msaaView, _msaa, _back) = (null, null, null, null, null, null);
    }

    const uint ShadowSize = 1024;
    /// <summary>Another PC to draw: its triangles, its fans, and its shadow, drawn once because neither light nor case ever moves.</summary>
    void Build(PcModel m)
    {
        var h = new HashCode(); h.AddBytes(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(m.Case.V)[..m.Case.Core])); int hash = h.ToHashCode();
        if (hash != _shape) { if (_built is not null) _appear = .2f; _shape = hash; } // another case or part: it comes in from the dark
        if (m.Keyboard >= 0 && _legends is null)
        {
            _legends = Legends.Build(_dev); _dotsTex = _dev.CreateTexture2D(new Texture2DDescription(Format.R8_UNorm, 128, 40, 1, 1, BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write));
            _dots = _dev.CreateShaderResourceView(_dotsTex); Dots(null);
        }
        _caseVB?.Dispose(); _glassN = m.Case.V.Count - m.Case.Glass; _floorN = m.Case.Glass - m.Case.Floor; _caseN = m.Case.Floor;
        for (int i = 0; i < m.Desk.Length; i++) if (_built is null || i >= _built.Desk.Length || _built.Desk[i] != m.Desk[i]) _seen[PcModel.DeskRow + i] = 0; // it fades in
        _caseVB = _dev.CreateBuffer<Vertex>(CollectionsMarshal.AsSpan(m.Case.V), BindFlags.VertexBuffer, ResourceUsage.Immutable);
        m.Case.V.TrimExcess(); Tidy();
        var old = Enumerable.Range(0, _built is null ? 0 : _fans).ToDictionary(i => _state[i].Key, i => (_state[i], Framed: i < _framed)); bool first = _built is null;
        _built = m; _fans = _framed = 0; var many = new Dictionary<string, int>();
        void Add(Spot f, int of, string key)
        {
            float r = f.Size / 2; var to = new Inst { X = new(f.X * r, 0), Y = new(f.Y * r, 1), N = new(f.Normal * r, f.Framed ? .12f : .06f), At = new(f.At, 0), Light = new(HeatOf(40), 0) };
            var was = old.GetValueOrDefault(key); int i = _fans++; if (f.Framed) _framed++;
            if (was.Item1.Key is not null) { _state[i] = was.Item1; to.Light = _state[i].Now.Light; }
            else _state[i] = new() { Key = key, Now = to with { X = to.X with { W = i * .7f } }, Grow = first ? 1 : 0 };
            _state[i].To = to; _state[i].Of = of; _inst[i] = to; _place[i] = f.Place;
        }
        string Key(string id) { many[id] = many.GetValueOrDefault(id) + 1; return $"{id}#{many[id]}"; }
        var keys = m.FanIds.Select(Key).ToArray(); int own = m.Fans.Count(f => !f.Framed);
        for (int i = 0; i < m.Fans.Length && _fans < MostFans - own; i++) if (m.Fans[i].Framed) Add(m.Fans[i], i, keys[i]);
        // fans that are gone shrink away where they were
        foreach (var (key, (state, framed)) in old)
            if (framed && !keys.Contains(key) && state.Grow > .05f && _fans < MostFans - own) { _state[_fans] = state; _state[_fans].Of = -1; _inst[_fans] = default; _place[_fans++] = PcPlace.Pump; _framed++; }
        for (int i = 0; i < m.Fans.Length && _fans < MostFans; i++) if (!m.Fans[i].Framed) Add(m.Fans[i], i, keys[i]);
        // the first two lights are the memory's and the card's, then one before each fan, then the other parts'
        _lights = Math.Min(MostLights, _framed); _lamps = Math.Min(m.Lamps.Count, AllLights - _lights); for (int i = 0; i < AllLights; i++) _fd.Glow[i] = default;
        for (int i = 0; i < _lamps; i++) _fd.Glow[Lamp(i)] = new(m.Lamps[i].At, 0);
        for (int i = 0; i < _lights; i++) { var f = _state[i].To; float r = f.X.AsVector3().Length(); _fd.Glow[2 + i] = new(f.At.AsVector3() + f.N.AsVector3() * (.24f + 34 / Math.Max(1, r)), 0); }

        Upload(_cb, ref _fd); Upload<Inst>(_instVB, _inst);
        _ctx.PSSetShaderResource(0, null!); _ctx.PSSetShaderResource(2, null!);
        _ctx.OMSetDepthStencilState(_write); _ctx.RSSetState(_raster); _ctx.RSSetViewport(0, 0, ShadowSize, ShadowSize); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList); _ctx.PSSetShader(null); _ctx.VSSetConstantBuffer(0, _cb);
        foreach (var (map, scene, frame) in ((ID3D11DepthStencilView, ID3D11VertexShader, ID3D11VertexShader)[])[(_shadowDsv, _shadowVS, _frameShadowVS), (_heightDsv, _heightVS, _frameHeightVS)])
        {
            _ctx.ClearDepthStencilView(map, DepthStencilClearFlags.Depth, 1, 0); _ctx.OMSetRenderTargets((ID3D11RenderTargetView?)null!, map);
            _ctx.IASetInputLayout(_sceneIL); _ctx.IASetVertexBuffer(0, _caseVB, (uint)sizeof(Vertex)); _ctx.VSSetShader(scene); _ctx.Draw((uint)_caseN, 0);
            if (_framed > 0) { Fans(_frameVB); _ctx.VSSetShader(frame); _ctx.DrawInstanced((uint)FrameMesh.V.Count, (uint)_framed, 0, 0); }
        }
        _ctx.OMSetRenderTargets((ID3D11RenderTargetView?)null!, null);
        if (first) for (int i = 0; i < _air.Length; i++) { Born(i); _air[i].A.W = _rnd.NextSingle(); } // the rest follow the new layout as they are born
    }
    void Dots(bool[]? on)
    {
        _shown = on; var to = _ctx.Map(_dotsTex!, 0, MapMode.WriteDiscard);
        for (int y = 0; y < 40; y++) { var line = new Span<byte>((byte*)to.DataPointer + y * to.RowPitch, 128); line.Clear(); if (on is { Length: 128 * 40 }) for (int x = 0; x < 128; x++) if (on[y * 128 + x]) line[x] = 255; }
        _ctx.Unmap(_dotsTex!, 0);
    }
    void Fans(ID3D11Buffer mesh) { _ctx.IASetInputLayout(_fanIL); _ctx.IASetVertexBuffer(0, mesh, (uint)sizeof(Vertex)); _ctx.IASetVertexBuffer(1, _instVB, (uint)sizeof(Inst)); }

    void Targets()
    {
        int w = Px(Width), h = Px(Height); float scale = Scale;
        int seen = _samples > 1 ? (int)Math.Clamp(MathF.Ceiling(Bottom * scale), Math.Min(h, 64), h) : h; // smaller only once the camera is there
        if (_rtv != null && w == _pw && h == _ph && _atlasScale == scale && (seen == _sh || seen < _sh && _moving)) return;
        Drop(); _ctx.ClearState(); _ctx.Flush(); _sh = seen; _fresh = true;
        if (w != _pw || h != _ph) { _pw = w; _ph = h; _swap.ResizeBuffers(0, (uint)w, (uint)h, Format.Unknown, Flags).CheckError(); }
        _swap.MatrixTransform = Matrix3x2.CreateScale(1 / scale);
        _back = _swap.GetBuffer<ID3D11Texture2D>(0);
        if (_samples > 1) _msaa = _dev.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)_sh, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, (uint)_samples, 0));
        if (_msaa != null) _msaaView = _dev.CreateShaderResourceView(_msaa);
        _rtv = _dev.CreateRenderTargetView(_msaa ?? _back); _show2D = _dev.CreateRenderTargetView(_back);
        using var depth = _dev.CreateTexture2D(new Texture2DDescription(Format.D32_Float, (uint)w, (uint)_sh, 1, 1, BindFlags.DepthStencil, ResourceUsage.Default, CpuAccessFlags.None, (uint)_samples, 0)); _dsv = _dev.CreateDepthStencilView(depth);
        if (_atlasScale != scale) { _atlas?.Dispose(); _atlas = _flat.BuildAtlas(_dev, scale); _atlasScale = scale; }
    }

    void Upload<T>(ID3D11Buffer b, ref T value) where T : unmanaged { var m = _ctx.Map(b, 0, MapMode.WriteDiscard); Unsafe.Write((void*)m.DataPointer, value); _ctx.Unmap(b, 0); }
    void Upload<T>(ID3D11Buffer b, ReadOnlySpan<T> data) where T : unmanaged { var m = _ctx.Map(b, 0, MapMode.WriteDiscard); data.CopyTo(new Span<T>((void*)m.DataPointer, data.Length)); _ctx.Unmap(b, 0); }

    // ---- the thread
    void Run()
    {
        nint timer = Native.CreateWaitableTimerExW(0, 0, 2 /* high resolution */, 0x1F0003); int failures = 0; bool told = false;
        while (!_quit)
        {
            long began = Stopwatch.GetTimestamp();
            try
            {
                Create(software: failures >= 3); Targets(); _show(_swap.NativePointer);
                if (told) { told = false; Failed?.Invoke(null); }
                Loop(timer);
            }
            catch (Exception e) // the driver was updated or reset, the card was unplugged: start over
            {
                if (Stopwatch.GetElapsedTime(began).TotalMinutes > 1) failures = 0;
                failures++; AppConfig.Log?.Invoke($"3D view, try {failures}: {e.Message}");
                if (failures > 4 && !told) { told = true; Failed?.Invoke(e.Message); }
            }
            finally { Free(); }
            if (!_quit && failures > 0) _wake.WaitOne(failures switch { 1 => 100, < 5 => 1000, _ => 60_000 });
        }
        Native.CloseHandle(timer);
    }

#if UITEST
    static readonly bool Touching = Environment.GetEnvironmentVariable("RIGCONTROL_TOUCH") == "1"; // as if the pointer never rested
#else
    const bool Touching = false;
#endif

    void Loop(nint timer)
    {
        long last = Stopwatch.GetTimestamp(), next = last, begun = last; bool ready = false; // ready: the screen waits for a frame already
        while (!_quit)
        {
            if (_paused)
            {
                // nobody sees it: after a while the memory goes back, until it's looked at again
                if (!_wake.WaitOne(3000) && _paused) { _ctx.ClearState(); Drop(); _ctx.Flush(); (_lite, _late) = (Software, 0); using (var dxgi = _dev.QueryInterface<IDXGIDevice3>()) dxgi.Trim(); _wake.WaitOne(); }
                last = next = Stopwatch.GetTimestamp(); continue;
            }
            double hz = Math.Max(24, Refresh); bool touched = _moving || Touching || Stopwatch.GetElapsedTime(Volatile.Read(ref _touched)).TotalSeconds < .5;
            int n = Software ? Math.Max(1, (int)Math.Ceiling(hz / 30 - .01)) : FramePacing.Refreshes(hz, touched, Focused);
            bool still = Still, rests = _rests && !touched && !still; if (rests) n = Math.Max(n, (int)Math.Ceiling(hz / 30 - .01));
            if (rests) _wake.WaitOne((int)(1000 * n / hz)); // nothing moves but, maybe, a light
            else if (still && !_calm) { _wake.WaitOne(1000); Thread.Sleep(30); } // the low mode: once a second, and no more than thirty times for the pointer
            else if (_calm) _wake.WaitOne(250); // still pictures: when something is touched, and four a second for the history
            else if (n > 4) // more refreshes than Present can wait for
            {
                next = Math.Max(next + (long)(Stopwatch.Frequency * n / hz), Stopwatch.GetTimestamp());
                long due = -(next - Stopwatch.GetTimestamp()) * 10_000_000 / Stopwatch.Frequency; if (due < 0 && Native.SetWaitableTimer(timer, &due, 0, 0, 0, 0)) Native.WaitForSingleObject(timer, 100);
            }
            else next = Stopwatch.GetTimestamp();
            if (!ready) Native.WaitForSingleObject(_waitable, 200);
            ready = true;
            long now = Stopwatch.GetTimestamp(); float dt = (now - last) / (float)Stopwatch.Frequency; last = now;
            if (_low) _go = Math.Max(0, _go - dt / 1.2f); else if (_go < 1) { if (_go == 0) (_lite, _late) = (Software, 0); _go = Math.Min(1, _go + Math.Min(dt, .05f) / 1.2f); }
            // two seconds of frames that take far longer than they should: the simple shading, until the view is built again
            if (!still && !_low && !_lite) { _late = Math.Clamp(_late + (dt > 1.6 * n / hz ? dt : -dt * .5f), 0, 3); if (_late > 2) { _lite = true; AppConfig.Log?.Invoke("3D view: frames came late, so the shading is simpler now"); } }
            Targets();
#if UITEST
            Clock(true);
#endif
            if (!Frame(MathF.Min(dt, .05f))) continue; // it would be the picture that is there
            ready = false;
#if UITEST
            Clock(false);
#endif
            long done = Stopwatch.GetTimestamp();
            _swap.Present(still || rests || n > 4 ? 1u : (uint)n, PresentFlags.None).CheckError();
#if UITEST
            Count(dt, (done - now) / (float)Stopwatch.Frequency, n);
            if (Test == "lose" && !_lost && Stopwatch.GetElapsedTime(begun).TotalSeconds > 4) { _lost = true; throw new InvalidOperationException("the device was lost (test)"); }
#endif
        }
    }

#if UITEST
    // How the tests see the frame rate: one line a second (frames, mean, 95% and 99% times, work, refreshes per frame).
    // What a frame costs the graphics card, by its own clock: one frame at a time is timed.
    ID3D11Query? _q0, _q1, _qd; int _qs; double _gpu; int _gpuN;
    void Clock(bool start)
    {
        if (Stats is null) return;
        if (_q0 is null || _q0.Device.NativePointer != _dev.NativePointer) { _q0 = _dev.CreateQuery(new QueryDescription(QueryType.Timestamp)); _q1 = _dev.CreateQuery(new QueryDescription(QueryType.Timestamp)); _qd = _dev.CreateQuery(new QueryDescription(QueryType.TimestampDisjoint)); _qs = 0; }
        if (start && _qs == 0) { _ctx.Begin(_qd!); _ctx.End(_q0); _qs = 1; }
        else if (!start && _qs == 1) { _ctx.End(_q1!); _ctx.End(_qd!); _qs = 2; }
        else if (start && _qs == 2 && _ctx.GetData(_qd!, out QueryDataTimestampDisjoint d) && _ctx.GetData(_q0, out ulong a) && _ctx.GetData(_q1!, out ulong b)) { _qs = 0; if (!d.Disjoint) { _gpu += (b - a) * 1000.0 / d.Frequency; _gpuN++; } }
    }
    static readonly string? Test = Environment.GetEnvironmentVariable("RIGCONTROL_GPU"), Stats = Environment.GetEnvironmentVariable("RIGCONTROL_STATS");
    bool _lost; readonly List<float> _times = []; float _sum, _work, _ns;
    void Count(float dt, float work, int n)
    {
        if (Stats is null) return;
        _times.Add(dt); _sum += dt; _work += work; _ns += n; if (_sum < 1) return;
        _times.Sort(); File.AppendAllText(Stats, FormattableString.Invariant($"{DateTime.Now:HH:mm:ss} fps {_times.Count / _sum:0.0} p95 {_times[(int)(_times.Count * .95)] * 1000:0.00} p99 {_times[(int)(_times.Count * .99)] * 1000:0.00} work {_work / _times.Count * 1000:0.00} n {_ns / _times.Count:0.00} gpu {_gpu / Math.Max(1, _gpuN):0.000} managed {GC.GetTotalMemory(false) / 1048576.0:0} heap {GC.GetGCMemoryInfo().TotalCommittedBytes / 1048576.0:0} tris {(_caseN + _framed * FrameMesh.V.Count + _fans * RotorMesh.V.Count) / 3}\n")); (_gpu, _gpuN) = (0, 0);
        _times.Clear(); _sum = _work = _ns = 0;
    }
#endif

    // ---- one frame
    FrameData _fd; readonly Inst[] _inst = new Inst[MostFans]; struct FanState { public string Key; public int Of; public Inst Now, To; public float Speed, Lit, Grow; } // Of: which of the model's fans, or -1 for one that's leaving
    readonly FanState[] _state = new FanState[MostFans]; readonly PcPlace[] _place = new PcPlace[MostFans]; int _shape; float _appear = 1; Leader[] _lines = []; Leader[]? _goal; int _fans, _framed, _lights; bool _lite; float _late; double _clock;
    readonly Flat _flat = new(); readonly Band _band = new(); readonly Air[] _air = new Air[MostAir]; readonly float[] _airSpeed = new float[MostAir]; readonly Random _rnd = new(3);
    readonly Spring[] _cam = [new(20, 34, 10.5f), new(-22, 34, 10.5f), new(0, 34, 10.5f), new(60, 34, 10.5f), new(-900, 34, 10.5f), new(0, 34, 10.5f), new(0, 34, 10.5f), new(0, 34, 10.5f)];
    Spring _mx = new(0, 40, 12), _my = new(0, 40, 12), _fade = new(1, 90, 19); float _hot = 40; bool _moving;
    readonly Vector2[] _line = new Vector2[3];
    static readonly float[] HeatT = [24, 42, 56, 70, 86]; static readonly Vector3[] HeatC = [new(159, 211, 234), new(223, 230, 223), new(255, 207, 107), new(255, 138, 60), new(255, 74, 50)];

    /// <summary>A temperature's colour, 0 to 1 each.</summary>
    public static Vector3 HeatOf(float t) { int i = 1; while (i < 4 && t > HeatT[i]) i++; return Vector3.Lerp(HeatC[i - 1], HeatC[i], Math.Clamp((t - HeatT[i - 1]) / (HeatT[i] - HeatT[i - 1]), 0, 1)) / 255; }
    float Rnd(float a, float b) => a + _rnd.NextSingle() * (b - a);

    /// <summary>How much air a fan moves: its speed and its size.</summary>
    float Moves(int i) => _state[i].Of < 0 || _state[i].Speed < .05f ? 0 : _state[i].Speed * _state[i].To.X.AsVector3().LengthSquared() / 9000;

    /// <summary>
    /// A streak of air from a turning intake to a turning exhaust, more of them where more air moves; with only one of
    /// the two, in at the front or out at the back. Some go through the processor's cooler while its fans turn.
    /// </summary>
    void Born(int i)
    {
        var m = _built!; var c = m.Center; bool tower = m.Layout.Cooler == PcCooler.Air; float speed = 1;
        int Pick(Func<int, bool> of) { float sum = 0; int pick = -1; for (int f = 0; f < _framed; f++) if (of(f) && Moves(f) is > 0 and var w && _rnd.NextSingle() * (sum += w) < w) pick = f; return pick; }
        int cpu = tower ? Pick(f => _place[f] == PcPlace.Cpu) : -1;
        if (cpu >= 0 && _rnd.Next(4) == 0)
        {
            float a = Rnd(0, MathF.Tau), r = MathF.Sqrt(_rnd.NextSingle()) * 74; var at = new Vector3(0, -130 + MathF.Cos(a) * r, 36 + MathF.Sin(a) * r); float x0 = Rnd(20, 80), x1 = Rnd(-300, -230); if (m.In[_state[cpu].Of]) (x0, x1) = (-250, 60);
            _air[i] = new() { A = new(at with { X = x0 }, 0), B = new(at with { X = float.Lerp(x0, x1, .2f) }, 0), C = new(at with { X = float.Lerp(x0, x1, .6f) }, 0), D = new(x1, at.Y - 30, at.Z, 0) }; _airSpeed[i] = Rnd(.9f, 1.3f) * _state[cpu].Speed; return;
        }
        Vector3 End(bool intake, Vector3 other, out Vector3 normal)
        {
            int pick = Pick(f => _place[f] is not (PcPlace.Cpu or PcPlace.Pump or PcPlace.Gpu) && m.In[_state[f].Of] == intake);
            if (pick < 0) { normal = intake ? -Vector3.UnitX : Vector3.UnitX; return other + new Vector3(0, Rnd(-150, 150), Rnd(-80, 110)); }
            ref var fan = ref _state[pick].To; normal = Vector3.Normalize(fan.N.AsVector3()); speed = _state[pick].Speed; float a = Rnd(0, MathF.Tau), r = MathF.Sqrt(_rnd.NextSingle()) * .8f;
            return fan.At.AsVector3() + (fan.X.AsVector3() * MathF.Cos(a) + fan.Y.AsVector3() * MathF.Sin(a)) * r;
        }
        var to = End(false, new(-330, c.Y - 60, 0), out var no); var from = End(true, new(c.X * 2 + 330, c.Y, 0), out var ni);
        float reach = Rnd(150, 290); var bend = new Vector3(0, Rnd(-50, 50), Rnd(20, 90));
        float Outside(Vector3 n) => n.Y < -.5f ? 26 : Rnd(110, 170); // seen coming in and going out; under the case there is only its feet's height
        _air[i] = new() { A = new(from - ni * Outside(ni), 0), B = new(from + ni * reach + bend, 0), C = new(to + no * reach + bend, 0), D = new(to - no * Outside(no), 0) }; _airSpeed[i] = Rnd(.75f, 1.25f) * speed;
    }

    // ---- the lights: what each part shows along it, on its way to what its LEDs show
    const int Columns = 32; readonly Vector3[] _rows = new Vector3[PcModel.Rows * Columns]; readonly float[] _seen = [.. Enumerable.Repeat(1f, PcModel.Rows)]; readonly LitRow?[] _from = new LitRow?[PcModel.Rows];
    LitMap? _map; IReadOnlyDictionary<string, Rgb[]>? _frames; Rgb[] _leds = new Rgb[64]; int _lamps; float _room = 1;
    int Lamp(int i) => i < 2 ? i : i + _lights;

    /// <summary>A part's row goes towards its LEDs' colours, or to one colour. Returns its mean.</summary>
    Vector3 Row(int row, LitRow? from, Vector3 plain, float ease)
    {
        var to = _rows.AsSpan(row * Columns, Columns); var sum = Vector3.Zero; Span<Rgb> now = stackalloc Rgb[Columns]; bool lit = false;
        if (from is not null)
        {
            if (_frames?.GetValueOrDefault(from.Device) is { } all)
            {
                if (_leds.Length < from.Leds.Length) _leds = new Rgb[from.Leds.Length];
                for (int i = 0; i < from.Leds.Length; i++) _leds[i] = (uint)from.Leds[i] < all.Length ? all[from.Leds[i]] : default;
                LightMap.Along(_leds.AsSpan(0, from.Leds.Length), now, from.Ring);
            }
            lit = true; // no frame: dark
        }
        for (int c = 0; c < Columns; c++) { to[c] += ((lit ? new Vector3(now[c].R, now[c].G, now[c].B) / 255 : plain) - to[c]) * ease; sum += to[c]; }
        return sum / Columns;
    }

    /// <summary>The case, its parts and the desk; the fans do their own.</summary>
    void Rows(PcModel m, LitMap? map, IReadOnlySet<string>? picked, float dt, bool calm)
    {
        if (!ReferenceEquals(map, _map)) { _map = map; Array.Clear(_from); foreach (var r in map?.Rows ?? []) _from[r.Row] = r; }
        _frames = map?.Now(); float fast = calm ? 1 : 1 - MathF.Exp(-dt / .06f), dim = calm ? 1 : 1 - MathF.Exp(-dt / .12f);
        Span<Vector3> mean = stackalloc Vector3[PcModel.FanRow];
        for (int r = 0; r < PcModel.FanRow; r++)
        {
            float to = picked is null || r == 0 && picked.Count == 0 ? 1 : r == 0 ? .42f : .28f;
            if (picked is not null && r > 0) foreach (var p in picked) if (r < PcModel.DeskRow ? PcModel.RowOf(p) == r : r - PcModel.DeskRow < m.Desk.Length && p.AsSpan().StartsWith("desk:") && p.AsSpan(5).SequenceEqual(m.Desk[r - PcModel.DeskRow].Key)) to = 1;
            _seen[r] += (to - _seen[r]) * dim; _moving |= MathF.Abs(to - _seen[r]) > .02f;
            if (r > 0) mean[r] = Row(r, _from[r], map is null && r < PcModel.DeskRow ? _fd.Heat.AsVector3() : new(.05f, .052f, .056f), map is null && _map is null ? 1 : fast);
        }
        if (m.Keyboard >= 0) for (int r = PcModel.KeyRow; r < PcModel.Rows; r++) { _seen[r] = _seen[PcModel.DeskRow + m.Keyboard]; Row(r, _from[r], new(.05f, .052f, .056f), fast); }
        for (int i = 0; i < _lamps; i++)
        {
            var (row, u, _, strength) = m.Lamps[i]; int k = Lamp(i); bool on = map is null ? row < PcModel.DeskRow : _from[row] is not null;
            var at = _rows[row * Columns + (int)(u * (Columns - 1))]; _fd.Glow[k].W = on ? strength * _seen[row] : 0; _fd.GlowColor[k] = new(Vector3.Lerp(at, mean[row], .4f), 0);
        }
    }

    readonly uint[] _packed = new uint[PcModel.Rows * Columns];
    ReadOnlySpan<uint> PackRows()
    {
        for (int r = 0; r < PcModel.Rows; r++)
        {
            uint a = (uint)(Math.Clamp(_seen[r], 0, 1) * 255) << 24;
            for (int c = 0; c < Columns; c++) { var v = Vector3.Clamp(_rows[r * Columns + c], default, Vector3.One) * 255; _packed[r * Columns + c] = (uint)v.X | (uint)v.Y << 8 | (uint)v.Z << 16 | a; }
        }
        return _packed;
    }
    void UploadRows()
    {
        var to = _ctx.Map(_rowsTex, 0, MapMode.WriteDiscard);
        for (int r = 0; r < PcModel.Rows; r++) _packed.AsSpan(r * Columns, Columns).CopyTo(new Span<uint>((byte*)to.DataPointer + r * to.RowPitch, Columns));
        _ctx.Unmap(_rowsTex, 0);
    }

    int _was;
    /// <summary>False: nothing has changed since the last one, so nothing was drawn.</summary>
    bool Frame(float dt)
    {
        var model = Model; if (!ReferenceEquals(model, _built)) Build(model);
        float W = Width, H = Height; bool calm = Still; var live = Live; var c = Palette; if (live?.Rpm.Length != model.Fans.Length) live = null; // for the model before
        float ease = calm ? 1 : 1 - MathF.Exp(-dt / .5f); if (live != null) { _hot += (live.Hot - _hot) * ease; }

        var to = _shot.S; _moving = false;
        for (int i = 0; i < 8; i++)
        {
            _cam[i].Target = i switch { 0 => to.Pitch, 1 => to.Yaw, 2 => to.X, 3 => to.Y, 4 => to.Z, _ => to.Pivot[i - 5] }; _cam[i].Step(dt, calm);
            float near = i == 2 ? .0005f : .3f; _moving |= MathF.Abs(_cam[i].Target - _cam[i].X) > near || MathF.Abs(_cam[i].V) > near;
        }
        if (MouseX >= 0 && Tilt && !_low) { _mx.Target = (MouseX / W - .5f) * 9; _my.Target = (MouseY / H - .5f) * -5; } else _mx.Target = _my.Target = 0;
        _mx.Step(dt, calm); _my.Step(dt, calm); _fade.Target = Leading ? 1 : 0; _fade.Step(dt, calm); _moving |= MathF.Abs(_mx.Target - _mx.X) + MathF.Abs(_my.Target - _my.X) > .05f || MathF.Abs(_fade.V) > .02f || _band.Moving;

        _fd.VP = new Shot(_cam[0].X + _my.X, _cam[1].X + _mx.X, _cam[2].X, _cam[3].X, _cam[4].X, new(_cam[5].X, _cam[6].X, _cam[7].X)).Matrix(W, H, out var view); Matrix4x4.Invert(view, out var inv);
        _fd.Eye = new(Vector3.Transform(Shot.Eye, inv), 0); _fd.Heat = new(HeatOf(_hot), 0); _fd.Screen = new(W, H, Scale, _hot); _fd.Streak = new(.07f, 1, .74f, 0);
        _fd.Back = new((c.Back >> 16 & 255) / 255f, (c.Back >> 8 & 255) / 255f, (c.Back & 255) / 255f, 1); _clock += calm || _rests ? 0 : dt; /* the glass shimmers on once something else moves */ var map = Map; var picked = Picked;
        _room += (Room - _room) * (calm ? 1 : 1 - MathF.Exp(-dt / .22f)); _moving |= MathF.Abs(Room - _room) > .01f; _fd.More = new(_lights + _lamps, (float)_clock, _appear, _room);
        Rows(model, map, picked, dt, calm);

        float glide = calm ? 1 : 1 - MathF.Exp(-dt / .14f), fast = calm ? 1 : 1 - MathF.Exp(-dt / .06f), total = 0; bool turns = false;
        for (int i = 0; i < _fans; i++)
        {
            ref var a = ref _state[i]; ref var f = ref a.Now; float rpm = a.Of >= 0 ? live?.Rpm[a.Of] ?? float.NaN : float.NaN; bool runs = rpm > 0;
            a.Speed += ((runs ? Math.Clamp(rpm / 620, .25f, 4.2f) : 0) - a.Speed) * ease; // slower than life, or it would seem to stand still
            if (calm) a.Speed = 0; else if (runs || a.Speed > .01f) turns = true; else a.Speed = 0;
            float angle = calm ? f.X.W : (f.X.W + a.Speed * _go * MathF.Tau * dt) % MathF.Tau, seen = a.Of >= 0 && (picked is not null ? !picked.Contains(model.Fans[a.Of].Id) : live?.Lit is { } lit && Array.IndexOf(lit, model.FanIds[a.Of]) < 0) ? .28f : 1, shown = f.Y.W + (seen - f.Y.W) * (calm ? 1 : 1 - MathF.Exp(-dt / .12f));
            float gone = a.Of < 0 ? 0 : 1; a.Grow += (gone - a.Grow) * glide; if (MathF.Abs(gone - a.Grow) < .004f) a.Grow = gone;
            _moving |= MathF.Abs(seen - shown) > .02f || a.Grow != gone || Vector4.DistanceSquared(f.At with { W = 0 }, a.To.At) > .1f;
            f.X = Vector4.Lerp(f.X, a.To.X, glide) with { W = angle }; f.Y = Vector4.Lerp(f.Y, a.To.Y, glide) with { W = shown }; f.N = Vector4.Lerp(f.N, a.To.N, glide) with { W = a.To.N.W }; f.At = Vector4.Lerp(f.At, a.To.At, glide);
            var source = map is not null && a.Of >= 0 ? _from[PcModel.FanRow + a.Of] : null; a.Lit += ((map is null ? runs : source is not null) ? 1 - a.Lit : -a.Lit) * (map is null ? ease : glide);
            // a ring that's off is a dull grey
            if (live != null && a.Of >= 0) f.Light = Vector4.Lerp(f.Light, new(Vector3.Lerp(new(.17f, .175f, .185f), live.Color[a.Of], a.Lit), 0), calm ? 1 : 1 - MathF.Exp(-dt / .25f));
            f.Light.W = PcModel.FanRow + i; var mean = Row(PcModel.FanRow + i, source, map is null || a.Of < 0 ? f.Light.AsVector3() : new(.1f, .103f, .11f), map is null ? 1 : fast);
            if (i < _lights) { int k = _lamps > 1 ? 2 + i : _lamps + i; _fd.Glow[k].W = .7f * a.Lit * shown * a.Grow; _fd.GlowColor[k] = new(mean, 0); }
            ref var g = ref _inst[i]; g = f; g.X = new(f.X.AsVector3() * a.Grow, angle); g.Y = new(f.Y.AsVector3() * a.Grow, shown); g.N = new(f.N.AsVector3() * a.Grow, f.N.W); g.At.W = i < _framed ? a.Lit : 0;
            if (i < _framed && _place[i] != PcPlace.Pump) total += Moves(i);
        }
        _appear += (1 - _appear) * glide; _moving |= _appear < .99f; _fd.More.Z = _appear;
        int streaks = calm || _built!.Only is not null || Room < 1 || c != Palette.Normal ? 0 : Math.Min(_air.Length, (int)MathF.Round(total * 7 * _go));
        for (int i = 0; i < streaks; i++) { _air[i].A.W += dt * (.05f + _airSpeed[i] * .13f); if (_air[i].A.W > 1.05f) Born(i); }
        if (streaks > 0) Upload<Air>(_airVB, _air);

        _flat.Quads = 0; _flat.Rect(0, 0, W, 44, Flat.Rgb(c.Back, .8f)); _flat.Fade(0, 44, W, 84, Flat.Rgb(c.Back, .8f), Flat.Rgb(c.Back, 0)); // keeps the title bar readable over the close-up
        float show = Math.Clamp(_fade.X, 0, 1);
        var lines = Leaders; bool snap = Snap || calm;
        if (!ReferenceEquals(lines, _goal)) // the same lines go on from where they are
        {
            var was = _lines; _lines = [.. lines.Select(l => !snap && l.Id.Length > 0 && was.FirstOrDefault(o => o.Id == l.Id) is { Id.Length: > 0 } o ? o : l)]; _goal = lines;
        }
        for (int i = 0; i < _lines.Length; i++) { ref var l = ref _lines[i]; var g = lines[i]; _moving |= MathF.Abs(g.Y - l.Y) > .3f; float t = snap ? 1 : glide; l = new(Vector3.Lerp(l.Anchor, g.Anchor, t), float.Lerp(l.X0, g.X0, t), float.Lerp(l.X1, g.X1, t), float.Lerp(l.Y, g.Y, t), g.Id); }
        if (show > .02f) foreach (ref readonly var l in _lines.AsSpan())
        {
            var a = Shot.Project(_fd.VP, l.Anchor, W, H); _line[0] = new(l.X0, l.Y); _line[1] = new(l.X1, l.Y); _line[2] = a;
            uint ink = Flat.Rgb(c.Ink, show * .85f); _flat.Line(_line, 1.2f, ink); _flat.Dot(a, 4, ink);
        }
        if (Band is { Visible: true } band) _band.Draw(_flat, c, band, dt, calm, W, MouseX, MouseY);

        _rests = !_moving && !turns && streaks == 0;
        var same = new HashCode(); same.AddBytes(MemoryMarshal.AsBytes(new ReadOnlySpan<FrameData>(in _fd))); same.AddBytes(MemoryMarshal.AsBytes(_inst.AsSpan(0, _fans))); same.AddBytes(MemoryMarshal.AsBytes(PackRows())); same.AddBytes(MemoryMarshal.AsBytes(_flat.V.AsSpan(0, _flat.Quads * 4)));
        int sum = same.ToHashCode(); if (_rests && !_fresh && sum == _was && ReferenceEquals(Screen, _shown)) return false;
        _was = sum; _fresh = false;
        UploadRows(); Upload(_cb, ref _fd); Upload<Inst>(_instVB, _inst); Upload<FlatVertex>(_flatVB, _flat.V.AsSpan(0, _flat.Quads * 4));

        _ctx.OMSetRenderTargets(_rtv!, _dsv); _ctx.ClearRenderTargetView(_rtv!, new Color4(_fd.Back)); _ctx.ClearDepthStencilView(_dsv!, DepthStencilClearFlags.Depth, 1, 0);
        _ctx.RSSetViewport(0, 0, _pw, _ph); _ctx.RSSetState(_raster); _ctx.VSSetConstantBuffer(0, _cb); _ctx.PSSetConstantBuffer(0, _cb);
        _ctx.PSSetShaderResource(0, _shadow); _ctx.PSSetShaderResource(1, _atlas!); _ctx.PSSetShaderResource(2, _heights); _ctx.PSSetShaderResource(3, _rowsView); _ctx.VSSetShaderResource(3, _rowsView); if (_dots is not null) { if (!ReferenceEquals(Screen, _shown)) Dots(Screen); _ctx.PSSetShaderResource(4, _dots); _ctx.PSSetShaderResource(5, _legends!); } _ctx.PSSetSampler(0, _cmp); _ctx.PSSetSampler(1, _linear);

        // first only how near everything is, so that each point's light is worked out once
        _ctx.OMSetBlendState(null); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        for (int pass = Software ? 1 : 0; pass < 2; pass++)
        {
            _ctx.OMSetDepthStencilState(pass == 0 || Software ? _write : _same); _ctx.PSSetShader(pass == 0 ? null : _lite ? _litePS : _scenePS);
            _ctx.IASetInputLayout(_sceneIL); _ctx.IASetVertexBuffer(0, _caseVB!, (uint)sizeof(Vertex)); _ctx.VSSetShader(_sceneVS); _ctx.Draw((uint)_caseN, 0);
            if (_framed > 0) { Fans(_frameVB); _ctx.VSSetShader(_frameVS); _ctx.DrawInstanced((uint)FrameMesh.V.Count, (uint)_framed, 0, 0); }
            if (_fans > 0) { Fans(_rotorVB); _ctx.VSSetShader(_rotorVS); _ctx.DrawInstanced((uint)RotorMesh.V.Count, (uint)_fans, 0, 0); }
        }

        _ctx.OMSetBlendState(_blend); _ctx.OMSetDepthStencilState(_read);
        if (_floorN > 0 && _fd.Eye.Y < model.Ground && c == Palette.Normal) { _ctx.IASetInputLayout(_sceneIL); _ctx.IASetVertexBuffer(0, _caseVB!, (uint)sizeof(Vertex)); _ctx.VSSetShader(_sceneVS); _ctx.PSSetShader(_floorPS); _ctx.Draw((uint)_floorN, (uint)_caseN); }
        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip);
        if (streaks > 0) { _ctx.IASetInputLayout(_airIL); _ctx.IASetVertexBuffer(0, _airVB, (uint)sizeof(Air)); _ctx.VSSetShader(_airVS); _ctx.PSSetShader(_airPS); _ctx.DrawInstanced(18, (uint)streaks, 0, 0); }
        if (_framed > 0) { _ctx.IASetInputLayout(_haloIL); _ctx.IASetVertexBuffer(0, _instVB, (uint)sizeof(Inst)); _ctx.VSSetShader(_haloVS); _ctx.PSSetShader(_haloPS); _ctx.DrawInstanced(4, (uint)_framed, 0, 0); }

        _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        if (_glassN > 0) { _ctx.IASetInputLayout(_sceneIL); _ctx.IASetVertexBuffer(0, _caseVB!, (uint)sizeof(Vertex)); _ctx.VSSetShader(_sceneVS); _ctx.PSSetShader(_glassPS); _ctx.Draw((uint)_glassN, (uint)(_caseN + _floorN)); }
        _ctx.OMSetDepthStencilState(_off);
        if (_msaa != null)
        {
            _ctx.OMSetRenderTargets(_show2D!, null); if (_sh < _ph) _ctx.ClearRenderTargetView(_show2D!, new Color4(_fd.Back));
            _ctx.RSSetViewport(0, 0, _pw, _sh); _ctx.OMSetBlendState(null); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleStrip); _ctx.VSSetShader(_wholeVS); _ctx.PSSetShader(_resolvePS); _ctx.PSSetShaderResource(6, _msaaView!); _ctx.Draw(4, 0);
            _ctx.PSSetShaderResource(6, null!); _ctx.RSSetViewport(0, 0, _pw, _ph); _ctx.OMSetBlendState(_blend); _ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        }
        _ctx.IASetInputLayout(_flatIL); _ctx.IASetVertexBuffer(0, _flatVB, (uint)sizeof(FlatVertex));
        _ctx.IASetIndexBuffer(_flatIB, Format.R16_UInt, 0); _ctx.VSSetShader(_flatVS); _ctx.PSSetShader(_flatPS); _ctx.DrawIndexed((uint)_flat.Quads * 6, 0, 0);
        return true;
    }
}
