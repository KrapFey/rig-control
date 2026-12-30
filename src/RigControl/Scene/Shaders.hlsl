// Compiled when the app is built (CompileShaders in RigControl.csproj); every function ending in VS or PS becomes a resource.
cbuffer Frame : register(b0)
{
    row_major float4x4 VP;
    row_major float4x4 LightVP;
    float4 Eye;
    float4 Heat;         // light colour, sRGB
    float4 Screen;       // width, height (dips), pixels per dip, hottest temperature
    float4 Sun;          // direction to the light
    float4 Streak;       // tail length, half width (dips), opacity
    float4 Back;         // the window's background; a dimmed fan fades towards it
    float4 Glow[30];     // the coloured lights: position, strength
    float4 GlowColor[30];
    float4 More;         // how many lights, seconds, how far a new case has come in, how light the room is
};
Texture2D Rows : register(t3); // each part's light colours along it, a row per part; alpha = how visible the part is
Texture2D<float> ShadowMap : register(t0);
SamplerComparisonState ShadowSampler : register(s0);
Texture2D Atlas : register(t1);
Texture2D<float> Heights : register(t2); // the PC seen straight from the glass: how far out each point reaches
SamplerState Linear : register(s1);
Texture2D<float> Dots : register(t4);    // the screen on a keyboard
Texture2D<float> Legend : register(t5);  // what is printed on keys
static const float3 Cap = float3(.105, .11, .118); // a keycap, as Keyboard.Cap

struct VsIn { float3 pos : POSITION; float3 nor : NORMAL; float4 col : COLOR; uint part : PART; };
struct Inst { float4 ax : I0; float4 ay : I1; float4 an : I2; float4 at : I3; float4 light : I4; }; // ax.w = angle, ay.w = how visible, an.w = body offset, at.w = lit, light.w = its row
struct Lit { float4 pos : SV_Position; centroid float3 wp : WP; centroid float3 nor : NORMAL; centroid float4 col : COLOR; nointerpolation float2 light : LIGHT; }; // its row, how visible
float3 LightAt(float row, float u) { return Rows.SampleLevel(Linear, float2((saturate(u) * 31 + .5) / 32, (row + .5) / 56), 0).rgb; }

Lit SceneVS(VsIn v) { Lit o; o.pos = mul(float4(v.pos, 1), VP); o.wp = v.pos; o.nor = v.nor; o.col = v.col; o.light = float2(v.part, More.z * Rows.Load(int3(0, v.part, 0)).a); return o; }
float4 ShadowVS(VsIn v) : SV_Position { return mul(float4(v.pos, 1), LightVP); }

float4 Height(float3 p) { return float4(p.x / 480, -p.y / 480, (240 - p.z) / 560, 1); }
float4 HeightVS(VsIn v) : SV_Position { return Height(v.pos); }

float3 Place(float3 p, Inst i) { return i.at.xyz + i.ax.xyz * p.x + i.ay.xyz * p.y + i.an.xyz * p.z; }
Lit Fan(VsIn v, Inst i, float3 p, float3 n)
{
    Lit o; o.wp = Place(p, i); o.nor = normalize(i.ax.xyz * n.x + i.ay.xyz * n.y + i.an.xyz * n.z);
    o.pos = mul(float4(o.wp, 1), VP); o.col = v.col; o.light = float2(i.light.w, i.ay.w); return o;
}
Lit FrameVS(VsIn v, Inst i) { return Fan(v, i, v.pos, v.nor); }
float4 FrameShadowVS(VsIn v, Inst i) : SV_Position { return mul(float4(Place(v.pos, i), 1), LightVP); }
float4 FrameHeightVS(VsIn v, Inst i) : SV_Position { return Height(Place(v.pos, i)); }
Lit RotorVS(VsIn v, Inst i)
{
    float s, c; sincos(i.ax.w, s, c);
    return Fan(v, i, float3(v.pos.x * c - v.pos.y * s, v.pos.x * s + v.pos.y * c, v.pos.z + i.an.w), float3(v.nor.x * c - v.nor.y * s, v.nor.x * s + v.nor.y * c, v.nor.z));
}

float Shadow(float3 wp, float3 n, bool full)
{
    float4 p = mul(float4(wp + n * 3, 1), LightVP);
    float2 uv = p.xy * float2(.5, -.5) + .5; float s = 0;
    if (!full) return ShadowMap.SampleCmpLevelZero(ShadowSampler, uv, p.z - .0015);
    [unroll] for (int y = -2; y <= 2; y++) [unroll] for (int x = -2; x <= 2; x++) if (((x + y) & 1) == 0) // every other one of 5 by 5
        s += ShadowMap.SampleCmpLevelZero(ShadowSampler, uv + float2(x, y) * (2.2 / 1024), p.z - .0015);
    return s / 13;
}

// How much of the room a point sees: what around it reaches further out takes light away.
static const float2 Around[12] = { float2(1, 0), float2(-.5, .87), float2(-.5, -.87), float2(0, 1), float2(.87, -.5), float2(-.87, -.5), float2(-1, 0), float2(.5, .87), float2(.5, -.87), float2(0, -1), float2(.87, .5), float2(-.87, .5) };
float Open(float3 wp, float3 n)
{
    float3 p = wp + n * 5; float o = 0;
    [unroll] for (int k = 0; k < 12; k++)
    {
        float r = k < 3 ? 7 : k < 7 ? 20 : 52; float2 at = p.xy + Around[k] * r;
        float up = 240 - Heights.Load(int3((at / 960 + .5) * 1024, 0)) * 560 - p.z;
        o += saturate(up / r - .1) * lerp(1, .35, saturate((up - r * 2) / 90));
    }
    return 1 - o / 12;
}

// A room to be reflected: a wide soft light above left, a narrow one at the right, a dark floor.
float3 Room(float3 r)
{
    float wide = smoothstep(.45, .95, dot(r, normalize(float3(-.45, -.55, .7)))), strip = smoothstep(.16, .02, abs(r.x - .55)) * saturate(r.z);
    return lerp(float3(.05, .052, .056), float3(.2, .205, .215), saturate(-r.y * .5 + .5)) + wide * .95 + strip * .4;
}

float4 Shade(Lit i, bool full)
{
    if (i.col.a > .9) return float4(lerp(Back.rgb, lerp(LightAt(i.light.x, i.col.g), 1, .1) * (1 - i.col.b), i.light.y), 1); // blue: how much it has dimmed away
    if (i.col.a > .7)
    {
        float2 dot_ = abs(frac(i.col.rg * float2(128, 40)) - .5); float fine = fwidth(i.col.r * 128); // dots to a pixel: from afar they melt together
        float on = lerp(Dots.Load(int3(min(i.col.r * 128, 127), min(i.col.g * 40, 39), 0)) * smoothstep(.5, .5 - max(fine, .12), max(dot_.x, dot_.y)), Dots.Sample(Linear, i.col.rg), saturate(fine * 2 - .4));
        return float4(lerp(Back.rgb, lerp(float3(.02, .022, .026), float3(.86, .93, 1), saturate(on * 1.15)), i.light.y), 1);
    }
    float printed = 0; float3 print = 0;
    if (i.col.a > .5) { printed = Legend.Sample(Linear, i.col.rg); print = max(lerp(LightAt(i.light.x, i.col.b), 1, .22), .34); i.col = float4(Cap, 0); }
    int mat = (int)(i.col.a * 255 / 8 + .5); // 0 matte, 1 metal, 2 gloss, 3 soft
    float3 v = normalize(Eye.xyz - i.wp), n = normalize(i.nor); if (dot(n, v) < 0) n = -n;
    float3 alb = pow(abs(i.col.rgb), 2.2);
    float sh = Shadow(i.wp, n, full), open = full ? Open(i.wp, n) : lerp(.6, 1, saturate((i.wp.z + 140) / 280)); open *= open;
    float3 l = alb * (saturate(dot(n, Sun.xyz)) * sh * 1.35 + (lerp(.2, .62, saturate(-n.y * .5 + .5)) + .16 * saturate(-n.x)) * open) * More.w;
    if (mat == 1 || mat == 2)
    {
        float3 m = n; if (mat == 1) { float fine = saturate(1.3 - fwidth(i.wp.y) * 1.6); m = normalize(n + float3(0, (sin(i.wp.y * 2.3) + sin(i.wp.y * 5.1 + i.wp.z)) * .035 * fine, 0)); } // brushed
        float3 room = Room(reflect(-v, m)) * lerp(.35, 1, sh) * open * More.w; float edge = pow(1 - saturate(dot(n, v)), 5);
        l = mat == 1 ? l * .55 + room * lerp(alb * 1.5, 1, edge * .5) : l + room * (.05 + edge * .5);
    }
    else if (mat == 0) { float3 h = normalize(Sun.xyz + v); l += pow(saturate(dot(n, h)), 40) * .07 * sh + pow(1 - saturate(dot(n, v)), 5) * .03 * open; }
    int lights = full ? (int)More.x : 4; float glow = max(1, 3.4 - 2.4 * More.w); /* in a dark room lights reach further */ float shine = mat == 1 ? .25 : mat == 2 ? .12 : .015;
    [loop] for (int k = 0; k < lights; k++)
    {
        float3 d = Glow[k].xyz - i.wp; float q = dot(d, d), f = Glow[k].w * glow / (1 + q / 2600);
        if (f * max(GlowColor[k].r, max(GlowColor[k].g, GlowColor[k].b)) < .004) continue; // too far or too dark to be seen
        d /= sqrt(q); l += GlowColor[k].rgb * f * (alb * 1.25 * saturate(dot(n, d) * .8 + .2) + shine * pow(saturate(dot(reflect(-v, n), d)), 12)) * lerp(.5, 1, open);
    }
    l = l / (1 + max(0, l - .7) * .6); // bright metal keeps its shape
    return float4(lerp(Back.rgb, lerp(pow(saturate(l), 1 / 2.2), print, printed), i.light.y), 1);
}
float4 ScenePS(Lit i) : SV_Target { return Shade(i, true); }
float4 LitePS(Lit i) : SV_Target { return Shade(i, false); }

// The scene, drawn with four samples a pixel, onto the picture that is shown.
Texture2DMS<float4, 4> Samples : register(t6);
float4 WholeVS(uint id : SV_VertexID) : SV_Position { return float4(float2(id & 1, id >> 1) * float2(2, -2) + float2(-1, 1), 0, 1); }
float4 ResolvePS(float4 at : SV_Position) : SV_Target { int2 p = at.xy; return (Samples.Load(p, 0) + Samples.Load(p, 1) + Samples.Load(p, 2) + Samples.Load(p, 3)) / 4; }

// What it all stands on: dark, seen by the lights that fall on it and shine in it.
float4 FloorPS(Lit i) : SV_Target
{
    float3 v = normalize(Eye.xyz - i.wp), n = float3(0, -1, 0), r = reflect(-v, n), l = 0;
    [loop] for (int k = 0; k < (int)More.x; k++)
    {
        float3 d = Glow[k].xyz - i.wp; float q = dot(d, d); d /= sqrt(q); float f = Glow[k].w / (1 + q / 2600);
        l += GlowColor[k].rgb * f * (.16 * saturate(dot(n, d) * .9 + .1) + .3 * pow(saturate(dot(r, d)), 24));
    }
    return float4((pow(saturate(l + .0021), 1 / 2.2) - .061) * i.light.y, 0);
}

// The panel in front: a slanted reflection that slides as you look around.
float4 GlassPS(Lit i) : SV_Target
{
    float3 v = normalize(Eye.xyz - i.wp); float s = (i.wp.x * .9 + i.wp.y * .55) / 660 + (Eye.x - Eye.y) / 1500 + sin(More.y * .11) * .12;
    float a = smoothstep(0, .02, frac(s)) * smoothstep(.34, .3, frac(s)) * .6 + smoothstep(.38, .39, frac(s)) * smoothstep(.44, .43, frac(s)) * .4;
    float edge = pow(saturate(1 - abs(dot(normalize(i.nor), v))), 3); a = a * lerp(.05, .012, saturate((i.wp.y + 330) / 660)) + edge * .05;
    return float4(i.col.rgb * a, a * .3);
}

struct Halo { float4 pos : SV_Position; float2 p : P; nointerpolation float2 light : L; };
Halo HaloVS(uint id : SV_VertexID, Inst i)
{
    float2 q = float2(id & 1, id >> 1) * 2 - 1; q *= 1.4; Halo o; o.p = q; o.light = float2(i.light.w, i.at.w * i.ay.w);
    o.pos = mul(float4(Place(float3(q, .12), i), 1), VP); return o;
}
float4 HaloPS(Halo i) : SV_Target { float r = abs(length(i.p) - .92); return float4(LightAt(i.light.x, frac(atan2(i.p.y, i.p.x) / 6.2831853 + 1)) * i.light.y * (exp(-r * 13) * .34) * saturate((1.4 - length(i.p)) * 4), 0); }

static const float4 Stops[5] = { float4(159, 211, 234, 24), float4(223, 230, 223, 42), float4(255, 207, 107, 56), float4(255, 138, 60, 70), float4(255, 74, 50, 86) };
float3 HeatOf(float t) { float3 c = Stops[0].rgb; [unroll] for (int i = 0; i < 4; i++) c = lerp(c, Stops[i + 1].rgb, saturate((t - Stops[i].w) / (Stops[i + 1].w - Stops[i].w))); return c / 255; }

struct Air { float4 pos : SV_Position; float4 col : COLOR; float side : S; };
float3 Path(float4 a, float4 b, float4 c, float4 d, float u) { float q = 1 - u; return a.xyz * (q * q * q) + b.xyz * (3 * q * q * u) + c.xyz * (3 * q * u * u) + d.xyz * (u * u * u); }
Air AirVS(uint id : SV_VertexID, float4 a : S0, float4 b : S1, float4 c : S2, float4 d : S3) // four points from the intake to the exhaust; a.w = how far along
{
    float t = (id >> 1) / 8.0, side = (id & 1) * 2.0 - 1, u = max(0, a.w - Streak.x * t), e = .004;
    float4 p = mul(float4(Path(a, b, c, d, u), 1), VP), q = mul(float4(Path(a, b, c, d, u + e), 1), VP);
    float2 dir = normalize((q.xy / q.w - p.xy / p.w) * Screen.xy + 1e-5);
    p.xy += float2(-dir.y, dir.x) * side * (Streak.y + 1 / Screen.z) * 2 / Screen.xy * p.w;
    Air o; o.pos = p; o.side = side * (Streak.y * Screen.z + 1);
    float fade = saturate(a.w / .03) * saturate((1 - a.w) / .06);
    o.col = float4(HeatOf(lerp(26, Screen.w, saturate((u - .22) / .5))), Streak.z * (1 - t * .85) * fade); return o;
}
float4 AirPS(Air i) : SV_Target { float a = i.col.a * saturate(Streak.y * Screen.z + .5 - abs(i.side)); return float4(i.col.rgb * a, a); }

struct Flat { float4 pos : SV_Position; float2 uv : UV; float4 col : COLOR; nointerpolation float kind : K; };
Flat FlatVS(float2 p : POSITION, float2 uv : UV, float4 col : COLOR, float kind : K)
{ Flat o; o.pos = float4(p.x / Screen.x * 2 - 1, 1 - p.y / Screen.y * 2, 0, 1); o.uv = uv; o.col = col; o.kind = kind; return o; }
float4 FlatPS(Flat i) : SV_Target // 0 solid, 1 line (uv = distance, half width), 2 text, 10 + r circle
{
    float line_ = saturate(i.uv.y + .5 - abs(i.uv.x)), text = Atlas.SampleLevel(Linear, i.uv, 0).a, circle = saturate(i.kind - 10 + .5 - length(i.uv));
    float a = i.col.a * (i.kind < .5 ? 1 : i.kind < 1.5 ? line_ : i.kind < 9 ? text : circle);
    return float4(i.col.rgb * a, a);
}
