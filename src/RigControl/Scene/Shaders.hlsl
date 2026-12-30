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
    float4 Glow[9];      // the coloured lights: position, strength
    float4 GlowColor[9];
};
Texture2D<float> ShadowMap : register(t0);
SamplerComparisonState ShadowSampler : register(s0);
Texture2D Atlas : register(t1);
SamplerState Linear : register(s1);

struct VsIn { float3 pos : POSITION; float3 nor : NORMAL; float4 col : COLOR; };
struct Inst { float4 ax : I0; float4 ay : I1; float4 an : I2; float4 at : I3; float4 light : I4; }; // ax.w = angle, ay.w = how visible, an.w = body offset, at.w = lit
struct Lit { float4 pos : SV_Position; float3 wp : WP; float3 nor : NORMAL; float4 col : COLOR; nointerpolation float4 light : LIGHT; };

Lit SceneVS(VsIn v) { Lit o; o.pos = mul(float4(v.pos, 1), VP); o.wp = v.pos; o.nor = v.nor; o.col = v.col; o.light = float4(Heat.rgb, 1); return o; }
float4 ShadowVS(VsIn v) : SV_Position { return mul(float4(v.pos, 1), LightVP); }

float3 Place(float3 p, Inst i) { return i.at.xyz + i.ax.xyz * p.x + i.ay.xyz * p.y + i.an.xyz * p.z; }
Lit Fan(VsIn v, Inst i, float3 p, float3 n)
{
    Lit o; o.wp = Place(p, i); o.nor = normalize(i.ax.xyz * n.x + i.ay.xyz * n.y + i.an.xyz * n.z);
    o.pos = mul(float4(o.wp, 1), VP); o.col = v.col; o.light = float4(i.light.rgb, i.ay.w); return o;
}
Lit FrameVS(VsIn v, Inst i) { return Fan(v, i, v.pos, v.nor); }
float4 FrameShadowVS(VsIn v, Inst i) : SV_Position { return mul(float4(Place(v.pos, i), 1), LightVP); }
Lit RotorVS(VsIn v, Inst i)
{
    float s, c; sincos(i.ax.w, s, c);
    return Fan(v, i, float3(v.pos.x * c - v.pos.y * s, v.pos.x * s + v.pos.y * c, v.pos.z + i.an.w), float3(v.nor.x * c - v.nor.y * s, v.nor.x * s + v.nor.y * c, v.nor.z));
}

float Shadow(float3 wp, float3 n)
{
    float4 p = mul(float4(wp + n * 3, 1), LightVP);
    float2 uv = p.xy * float2(.5, -.5) + .5; float s = 0;
    [unroll] for (int y = -2; y <= 2; y++) [unroll] for (int x = -2; x <= 2; x++)
        s += ShadowMap.SampleCmpLevelZero(ShadowSampler, uv + float2(x, y) * (2.2 / 1024), p.z - .0015);
    return s / 25;
}

float4 ScenePS(Lit i) : SV_Target
{
    if (i.col.a > .5) return float4(lerp(Back.rgb, lerp(i.light.rgb, 1, .12), i.light.a), 1);
    float3 v = normalize(Eye.xyz - i.wp), n = normalize(i.nor); if (dot(n, v) < 0) n = -n;
    float3 alb = pow(abs(i.col.rgb), 2.2);
    float sh = Shadow(i.wp, n), deep = lerp(.55, 1, saturate((i.wp.z + 140) / 280));
    float3 l = alb * (saturate(dot(n, Sun.xyz)) * sh * 1.15 + lerp(.16, .5, saturate(-n.y * .5 + .5)) * deep + .12 * saturate(-n.x));
    float3 h = normalize(Sun.xyz + v);
    l += pow(saturate(dot(n, h)), 48) * .10 * sh + pow(1 - saturate(dot(n, v)), 5) * .02;
    [unroll] for (int k = 0; k < 9; k++) { float3 d = Glow[k].xyz - i.wp; float q = dot(d, d); l += (alb + .015) * GlowColor[k].rgb * Glow[k].w * saturate(dot(n, d) / sqrt(q) * .8 + .2) / (1 + q / 2600); }
    return float4(lerp(Back.rgb, pow(saturate(l), 1 / 2.2), i.light.a), 1);
}

struct Halo { float4 pos : SV_Position; float2 p : P; nointerpolation float4 light : L; };
Halo HaloVS(uint id : SV_VertexID, Inst i)
{
    float2 q = float2(id & 1, id >> 1) * 2 - 1; q *= 1.4; Halo o; o.p = q; o.light = float4(i.light.rgb, i.at.w * i.ay.w);
    o.pos = mul(float4(Place(float3(q, .12), i), 1), VP); return o;
}
float4 HaloPS(Halo i) : SV_Target { float r = abs(length(i.p) - .92); return float4(i.light.rgb * i.light.a * (exp(-r * 13) * .34) * saturate((1.4 - length(i.p)) * 4), 0); }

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
    float fade = saturate(a.w / .06) * saturate((1 - a.w) / .1);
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
