// R8Relief.cs: the port's ballast relief in the game: Options > Graphics > Ballast
// Relief (R8Hook.ini relief=, on by default). As the port's R8_BED_GLSL with Tune's Track at Occlusion: the bed's height
// map under its surface, 2.5 cm deep (Tune's bedReliefDepth), the view's ray marched down through it (8 to 24 steps),
// the relief's own shadow toward the sun, within 66.7 m (the game's own normal-map reach, 0.05 / 0.00075).
// - The game draws its beds alone with TrackRender's technique 6, TrackRender_NormalMapping (VYP.YG, VYP.cs:2073:
//   MRP.D's FTP.GP; port_render.md). Its vertex shader (#9) is shared with technique 5 (the models), so technique 6 gets
//   a copy of its own (ours, the same transform transcribed from 009_Vertex.asm) that also hands on the position
//   (camera-relative: GA.WV, the eye at the origin); its pixel shader (#11, 011_Pixel.asm) is replaced by ours. The
//   game's effect file is read from the install (EffectData), only those two shaders ours.
// - The height map as the port's r8BedHeight: the texture's local light and shade ((L - the 9 x 9 mean) / 2.5
//   deviations over 0.2..0.85, a lone texel's light first clamped to its neighbours': no spikes) with the ties raised flat within their outlines (tools/r8tieexport.js -> R8Ties.cs, in the dll),
//   made on the GPU from the game's own bed texture, into a copy of it whose alpha holds it: 0 where the game's alpha
//   cuts (< 0.196, kept), else 0.35 + 0.6 x height (under 0.97: the shader's sign of a copy of ours). The tile's bed groups (XNP.LL's FTP.I) are given the copy; only
//   textures with ties outlines raise their ties; the others their stones alone.
// - Deferred: the relief's shadow darkens the bed's AO (RtStencilAO), which the sun pass multiplies into the sun and
//   the ambient alike (port_render.md §2); the port darkened the sun's share alone.
// - The sun's direction (IE.D, toward the sun, world axes: CA.cs:430) set on our parameter each tick. The relief's
//   shadow off by default (R8Hook.ini reliefshadow=1 on): it draws dark lines round the stones; reliefdepth= its depth in cm.
#if GFX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SharpDX.Toolkit.Graphics;

namespace R8Hook {
  public static partial class Hook {
    const string RELIEF_BED = @"
float4x4 World;
float4x4 ViewProj;
float4 Color;
float AOScalar;
int XSize;
int YSize;
float2 UV[16];
cbuffer R8Relief { float4 R8SunDir; float4 R8ReliefSet; };   // set: x depth (m), y reach (m), z the shadow (1 on), w the roads' share of the depth
// Turnout Blend (R8Hook.cs BedsTile): a bed lying over another fades from u 0.15 (gone) to 0.19 (whole): a tight fade
// at its edge where it sits on top
static const float R8_EU0 = 0.215, R8_EU1 = 0.22, R8_EF0 = 0.10, R8_EF1 = 0.27;
static const bool R8_BLEND_DEBUG = false;
static const float R8_XB = 0.15;   // m: past the frog, the crossfade each side of the midline
Texture2D Texture0;
Texture2D MRAOTexture;
Texture2D NormalMap;
sampler TextureSampler;
// our copies' alpha: 0 where the game's cut, else 0.35 + 0.6 x height (never 0.97 or more: the game's own textures,
// a building's at 1, are left as they are)
float R8H(float2 uv, float2 d1, float2 d2) { return saturate((Texture0.SampleGrad(TextureSampler, uv, d1, d2).a - 0.35) / 0.6); }
// R8_BED_GLSL's occlusion: the view's ray marched down through the height map (8 to 24 steps), the relief's shadow
// toward the sun when on; p the fragment from the eye (camera-relative world), n its normal, k the depth's share
float2 R8March(float2 st, float2 d1, float2 d2, float3 p, float3 n, float k, out float lit)
{
    lit = 1;
    float3 dp1 = ddx(p), dp2 = ddy(p);
    float det = d1.x * d2.y - d1.y * d2.x, dist = length(p);
    if (abs(det) <= 1e-12 || R8ReliefSet.x * k <= 0 || dist >= R8ReliefSet.y) return st;
    float3 dpdu = (dp1 * d2.y - dp2 * d1.y) / det, dpdv = (dp2 * d1.x - dp1 * d2.x) / det;
    if (dot(dpdu, dpdu) <= 1e-12 || dot(dpdv, dpdv) <= 1e-12) return st;
    float3 V = -p / max(dist, 1e-4);
    float vn = max(dot(V, n), 0.08), fade = 1 - smoothstep(R8ReliefSet.y * 0.6, R8ReliefSet.y, dist);
    float3 Vt = V - n * dot(V, n);
    float2 duv = -float2(dot(Vt, dpdu) / dot(dpdu, dpdu), dot(Vt, dpdv) / dot(dpdv, dpdv)) / vn * R8ReliefSet.x * k * fade;
    float steps = lerp(24.0, 8.0, vn), layer = 1.0 / steps, depth = 0, prevGap = -1;
    float2 uv = st, prev = st;
    [loop] for (int i = 0; i < 25; i++)
    {
        float gap = depth - (1 - R8H(uv, d1, d2));
        if (gap >= 0) { uv = i == 0 ? uv : lerp(prev, uv, -prevGap / (gap - prevGap)); break; }
        prev = uv; prevGap = gap; depth += layer; uv = st + duv * depth;
        if ((float)i >= steps) break;
    }
    float ht = R8H(uv, d1, d2), ln = dot(R8SunDir.xyz, n);
    if (R8ReliefSet.z > 0.5 && ln > 0.02)
    {
        float3 Lt = R8SunDir.xyz - n * ln;
        float2 luv = float2(dot(Lt, dpdu) / dot(dpdu, dpdu), dot(Lt, dpdv) / dot(dpdv, dpdv)) / ln * R8ReliefSet.x * k * fade;
        float occ = 0;
        [unroll] for (int j = 1; j <= 8; j++) { float t = j / 8.0 * (1 - ht); occ = max(occ, (R8H(uv + luv * t, d1, d2) - (ht + t)) * 12); }
        lit = 1 - saturate(occ);
    }
    return uv;
}
struct R8Out { float4 c : SV_Target0; float4 n : SV_Target1; float d : SV_Target2; float ao : SV_Target3; };
float3 R8Dir(float3 v) { float4 w = mul(float4(v, 0), World); return (w * rsqrt(dot(w, w))).xyz; }

// the beds: technique 6 (009_Vertex / 011_Pixel transcribed, the position added)
struct R8BedV { float4 pos : SV_Position; float3 n : NORMAL; float2 uv : TEXCOORD0; float3 t : TANGENT; float3 b : BINORMAL; };
struct R8BedP { float4 pos : SV_Position; float4 dp : DP; float3 n : NORMAL; float2 uv : TEXCOORD0; float3 t : TANGENT; float3 b : BINORMAL; float3 wp : R8WPOS; float bw : R8BLEND; float2 op : R8OPOS; float3 arc : R8ARC; float st : R8STRETCH; float vd : R8VDELTA; float f75 : R8F75; float rl : R8ROLE; };
R8BedP R8BedVS(R8BedV i)
{
    R8BedP o;
    float4 wp = mul(i.pos, World);
    o.pos = mul(wp, ViewProj); o.dp = o.pos;
    o.n = R8Dir(i.n); o.uv = i.uv; o.t = R8Dir(i.t); o.b = R8Dir(i.b);
    o.wp = wp.xyz; o.op = i.pos.xz; o.arc = i.b;
    // Turnout Blend: a tangent 0.3..0.56 long: the high-u edge faces the other leg; 0.6..0.86: the low-u one; (length -
    // 0.3 or 0.6) x 10 the other bed's tie band; the binormal its centerline's circle (centre x, z, radius; a line as a
    // 100 km circle); the binormal for the normal map then t x n (the game's, measured)
    float tl = length(i.t);
    o.bw = 0;
    if (tl > 0.3 && tl < 0.56) { o.bw = (tl - 0.3) * 10; o.b = R8Dir(cross(i.t / tl, i.n)); }
    else if (tl > 0.6 && tl < 0.86) { o.bw = -(tl - 0.6) * 10; o.b = R8Dir(cross(i.t / tl, i.n)); }
    // the same + 1: a 3.82-degree switch's diverging bed: v lined up with the main's, its own v's offset in the tangent's
    // direction (x / y); its tangent frame rebuilt per pixel
    o.st = 0; o.vd = 0; o.f75 = 0; o.rl = 0;
    // + 3: a 7.5-degree bed of the other role (its dither threshold the complement of its partner's)
    if (tl > 3.3 && tl < 3.56) { o.bw = (tl - 3.3) * 10; o.f75 = 1; o.rl = 1; o.b = R8Dir(cross(i.t / tl, i.n)); }
    else if (tl > 3.6 && tl < 3.86) { o.bw = -(tl - 3.6) * 10; o.f75 = 1; o.rl = 1; o.b = R8Dir(cross(i.t / tl, i.n)); }
    // the same + 2: a 7.5-degree switch's bed, its crossfade starting before the frog
    if (tl > 2.3 && tl < 2.56) { o.bw = (tl - 2.3) * 10; o.f75 = 1; o.b = R8Dir(cross(i.t / tl, i.n)); }
    else if (tl > 2.6 && tl < 2.86) { o.bw = -(tl - 2.6) * 10; o.f75 = 1; o.b = R8Dir(cross(i.t / tl, i.n)); }
    if (tl > 1.3 && tl < 1.56) { o.bw = (tl - 1.3) * 10; o.st = 1; o.vd = i.t.x / i.t.y; }
    else if (tl > 1.6 && tl < 1.86) { o.bw = -(tl - 1.6) * 10; o.st = 1; o.vd = i.t.x / i.t.y; }
    return o;
}
R8Out R8BedPS(R8BedP i)
{
    // Turnout Blend: over the other leg's bed (its circle, half-width i.bw) a tight fade at this bed's texture edge,
    // against a 4 x 4 ordered dither; R8_BLEND_DEBUG tints the fade's area green
    bool over = false;
    if (i.bw != 0)
    {
        float dB = abs(length(i.op - i.arc.xy) - i.arc.z), own = abs(i.uv.x - 0.5) * 2.6 / 0.704;   // the tie band: u 0.148..0.852 across 2.6 m (the game's ring, measured)
        float full = abs(i.bw) * 2.05 / 1.30;                           // the other bed's half-width (bw: its tie band)
        bool facing = i.bw > 0 ? i.uv.x > 0.5 : i.uv.x < 0.5;
        if (facing && dB < full)
        {
            // up to the frog (the centerlines closer than the rails, 1.489 m) a hard line 2 cm past the midline; past it a
            // crossfade over R8_XB m each side of the midline, against the 4 x 4 ordered dither
            // 7.5-degree beds: a crossfade over 15 cm each side of the midline from the points to the frog, the pair on
            // complementary dither thresholds (one threshold for both leaves a gap where both drop a pixel)
            if (own + dB < 1.489 && i.f75 > 0.5)
            {
                uint2 q7 = uint2(i.pos.xy) & 3;
                const float bay7[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
                float th7 = (bay7[q7.y * 4 + q7.x] + 0.5) / 16; if (i.rl > 0.5) th7 = 1 - th7;
                float k7 = saturate(0.5 + (dB - own) / (2 * 0.15));
                over = k7 < 0.999; clip(k7 - th7);
            }
            else if (own + dB < 1.489) { over = dB + 0.02 < own; clip(dB + 0.02 - own); }
            else
            {
                uint2 q = uint2(i.pos.xy) & 3;
                const float bay[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
                float k = saturate(0.5 + (dB - own) / (2 * R8_XB));
                over = k < 0.999;
                clip(k - (bay[q.y * 4 + q.x] + 0.5) / 16);
            }
        }
    }
    {
        // a 3.82-degree diverging bed: lined up with the main's ties up to the frog (the centerlines 1.489 m apart), then
        // its own ties (v + vd) faded in over 0.3 m more separation, dithered; its tangent frame from the
        // uv's derivatives (the tangent carries vd)
        float2 g1 = ddx(i.uv), g2 = ddy(i.uv); float gd = g1.x * g2.y - g1.y * g2.x;
        float3 dpdu = abs(gd) > 1e-12 ? (ddx(i.wp) * g2.y - ddy(i.wp) * g1.y) / gd : float3(1, 0, 0);
        if (i.st > 0.5)
        {
            float3 nn = normalize(i.n); i.t = normalize(dpdu - nn * dot(dpdu, nn)); i.b = cross(i.t, nn);
            float dB2 = abs(length(i.op - i.arc.xy) - i.arc.z), own2 = abs(i.uv.x - 0.5) * 2.6 / 0.704;
            bool facing2 = i.bw > 0 ? i.uv.x > 0.5 : i.uv.x < 0.5;
            float sep = facing2 ? own2 + dB2 : max(dB2 - own2, 0);
            uint2 q2 = uint2(i.pos.xy) & 3;
            const float bay2[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            if (saturate((sep - 1.489) / 0.3) > (bay2[q2.y * 4 + q2.x] + 0.5) / 16) i.uv.y += i.vd;
        }
    }
    float2 d1 = ddx(i.uv), d2 = ddy(i.uv);
    float lit, a0 = Texture0.SampleGrad(TextureSampler, i.uv, d1, d2).a;
    float2 st = a0 < 0.97 ? R8March(i.uv, d1, d2, i.wp, normalize(i.n), 1, lit) : i.uv;
    if (a0 >= 0.97) lit = 1;
    float4 base = Texture0.SampleGrad(TextureSampler, st, d1, d2);
    clip(base.a < 0.196 ? -1 : 1);
    float3 mrao = MRAOTexture.SampleGrad(TextureSampler, st, d1, d2).xyz, n = i.n;
    if (i.dp.z / i.dp.w > 0.00075)
    {
        float2 r = NormalMap.SampleGrad(TextureSampler, st, d1, d2).xy * 2 - 1;
        n = normalize(r.x * i.t + r.y * i.b + sqrt(saturate(1 - r.x * r.x - r.y * r.y)) * i.n);
    }
    R8Out o;
    if (R8_BLEND_DEBUG && over) base.rgb = lerp(base.rgb, float3(0.1, 0.9, 0.1), 0.45);
    o.c = float4(base.rgb, max(mrao.y, 0.004));
    o.n = float4(n * 0.5 + 0.5, max(mrao.x, 0.005));
    o.d = i.pos.z;
    o.ao = mrao.z * lit;
    return o;
}
// the roads (and the procedural buildings, left as the game's): technique 0 (000_Vertex / 001_Pixel transcribed)
struct R8RoadV { float4 pos : SV_Position; float3 n : NORMAL; float2 uv : TEXCOORD0; };
struct R8RoadP { float4 pos : SV_Position; float3 n : NORMAL; float2 uv : TEXCOORD0; float3 wp : R8WPOS; };
R8RoadP R8RoadVS(R8RoadV i)
{
    R8RoadP o;
    float4 wp = mul(i.pos, World);
    o.pos = mul(wp, ViewProj);
    o.n = normalize(i.n); o.uv = i.uv; o.wp = wp.xyz;
    return o;
}
R8Out R8RoadPS(R8RoadP i)
{
    float2 d1 = ddx(i.uv), d2 = ddy(i.uv);
    float lit = 1, a0 = Texture0.SampleGrad(TextureSampler, i.uv, d1, d2).a;
    float2 st = (a0 < 0.97 && a0 >= 0.3) ? R8March(i.uv, d1, d2, i.wp, normalize(i.n), R8ReliefSet.w, lit) : i.uv;
    float4 base = Texture0.SampleGrad(TextureSampler, st, d1, d2);
    clip(base.a < 0.196 ? -1 : 1);
    float3 mrao = MRAOTexture.SampleGrad(TextureSampler, st, d1, d2).xyz;
    R8Out o;
    o.c = float4(base.rgb, max(mrao.y, 0.004));
    o.n = float4(i.n * 0.5 + 0.5, max(mrao.x, 0.005));
    o.d = i.pos.z;
    o.ao = mrao.z * lit;
    return o;
}
technique11 R8Bed { pass Pass0 { VertexShader = compile vs_5_0 R8BedVS(); PixelShader = compile ps_5_0 R8BedPS(); } }
technique11 R8Road { pass Pass0 { VertexShader = compile vs_5_0 R8RoadVS(); PixelShader = compile ps_5_0 R8RoadPS(); } }
";
    // the height map into the texture's alpha (r8BedHeight on the GPU); one pass per bed texture
    const string RELIEF_HEIGHT = @"
Texture2D Src;
float4 R8Ties[8];          // per tie band from the image's bottom: v centre, v half, u0, u1
float4 R8TieOn;            // x: 1 with ties, y: 1 with paint
Texture2D Mask;            // the paint (app/ties.html): 0 neither, 0.5 stone, 1 sleeper (R8Ties.cs RELIEF_MASKS)
float R8L(int2 q, int2 s) { return dot(Src.Load(int3((q + s) % s, 0)).rgb, float3(0.299, 0.587, 0.114)); }
float4 R8HeightPS(float2 uv : TEXCOORD, float4 pos : SV_Position) : SV_Target0
{
    uint W, H; Src.GetDimensions(W, H);
    int2 s = int2(W, H), q = int2(pos.xy);
    float4 c = Src.Load(int3(q, 0));
    // a lone texel's light clamped to the range of its 8 neighbours before it is height: single bright or dark texels
    // make thin spikes (ours; a 5 x 5 blur would take the stones' detail too); the 9 x 9 mean and deviation as the port
    float L = R8L(q, s), m = 0, m2 = 0, lo = 1e9, hi = -1e9, n1 = 0, n2 = 0;
    [unroll] for (int ny = -1; ny <= 1; ny++) [unroll] for (int nx = -1; nx <= 1; nx++) { float l = R8L(q + int2(nx, ny) + s, s); n1 += l; n2 += l * l; if (nx != 0 || ny != 0) { lo = min(lo, l); hi = max(hi, l); } }
    // how smooth the texel's 3 x 3 is (wood: little variation; stones: much): within a tie's outline only the smooth
    // texels lifted to its top, the stones it overlaps kept (the outlines reach into the stones)
    float sd3 = sqrt(max(0, n2 / 9 - (n1 / 9) * (n1 / 9))), smooth3 = 1 - smoothstep(0.05, 0.12, sd3);
    L = clamp(L, lo, hi);
    [loop] for (int y = -4; y <= 4; y++) [unroll] for (int x = -4; x <= 4; x++) { float l = R8L(q + int2(x, y) + s, s); m += l; m2 += l * l; }
    m /= 81; m2 /= 81;
    float sd = sqrt(max(0, m2 - m * m)), h = 0.2 + 0.65 * saturate(0.5 + (L - m) / (2.5 * sd + 1e-3));
    float hb = h;              // the ballast's own height (the paint's stone)
    if (R8TieOn.x > 0.5)
    {
        float bh = H / 8.0, px = q.x, py = q.y;
        [unroll] for (int k = 0; k < 8; k++)
        {
            float4 t = R8Ties[k];
            float x0 = t.z * W, x1 = t.w * W, y0 = H - k * bh - (t.x + t.y) * bh, y1 = H - k * bh - (t.x - t.y) * bh;
            float e = min(min(px + 0.5 - x0, x1 - px - 0.5), min(py + 0.5 - y0, y1 - py - 0.5)) + 0.5;
            // the outline's core flat whatever its grain (wood to walk on); within 3 % of the width of its
            // ends (along the tie: where an end may lie over stones), the smooth texels only
            if (e > 0) { float top = 1 - 0.05 * (1 - h); h += (top - h) * min(1, e) * lerp(smooth3, 1, saturate((min(px + 0.5 - x0, x1 - px - 0.5) - 0.03 * W) / 4)); }
        }
    }
    // the paint over the outlines (r8BedHeightField): sleeper flat 1, stone the ballast's height
    if (R8TieOn.y > 0.5) { float mv = Mask.Load(int3(q, 0)).r; if (mv > 0.75) h = 1; else if (mv > 0.25) h = hb; }
    return float4(c.rgb, c.a < 0.196 ? 0 : 0.35 + 0.6 * h);
}
technique11 R8Height { pass Pass0 { PixelShader = compile ps_5_0 R8HeightPS(); } }
";
    static object reliefMenu, reliefItem;
    static Effect reliefFx, reliefFxGame, reliefHeightFx;
    static readonly Dictionary<object, Texture2D> reliefTex = new Dictionary<object, Texture2D>();      // the game's texture -> ours (null: not ours)
    static readonly Dictionary<object, object> reliefGave = new Dictionary<object, object>();          // a bed group (FTP) -> the game's texture it had
    static Dictionary<string, float[]> reliefTies;
    static string reliefErr;
    // the roads' share of the depth: the port's R8_ROAD_RELIEF (at the ballast's 2.5 cm asphalt reads as stones)
    const float RELIEF_DEPTH = 0.025f, RELIEF_REACH = 0.05f / 0.00075f, RELIEF_ROAD = 0.15f;

    static EffectData GfxCompile(string src, string name) {
      var res = new EffectCompiler().Compile(src, name);
      if (res.HasErrors) throw new Exception(name + ": " + string.Join(" | ", res.Logger.Messages.Select(m => m.ToString())));
      return res.EffectData;
    }
    // the game's TrackRender with technique 6's vertex shader ours (added) and its pixel shader ours (in place)
    static Effect ReliefBuild(GraphicsDevice dev) {
      var d = EffectData.Load(Path.Combine(dir, "Content", "Shaders", "TrackRender.tkb"));
      var dev8 = Path.Combine(dir, "R8Hook", "relief.hlsl");             // a working copy of RELIEF_BED, when there (relief reload)
      var ours = GfxCompile(File.Exists(dev8) ? File.ReadAllText(dev8) : RELIEF_BED, "R8Bed.fx");
      var op = ours.Description.Techniques.First(t => t.Name == "R8Bed").Passes[0].Pipeline;
      var gp = d.Description.Techniques.First(t => t.Name == "TrackRender_NormalMapping").Passes[0].Pipeline;
      d.Shaders.Add(ours.Shaders[op.Links[0].Index]);
      gp.Links[0] = new EffectData.ShaderLink { Index = d.Shaders.Count - 1 };
      d.Shaders[gp.Links[4].Index] = ours.Shaders[op.Links[4].Index];
      // the roads: technique 0, "TrackRender" (QKP.R, VYP.YG; its shaders #0 / #1 are its own)
      var orp = ours.Description.Techniques.First(t => t.Name == "R8Road").Passes[0].Pipeline;
      var grp = d.Description.Techniques.First(t => t.Name == "TrackRender").Passes[0].Pipeline;
      d.Shaders[grp.Links[0].Index] = ours.Shaders[orp.Links[0].Index];
      d.Shaders[grp.Links[4].Index] = ours.Shaders[orp.Links[4].Index];
      return new Effect(dev, d);
    }
    // R8Ties.cs RELIEF_MASKS: name, width, height, the codes raw-deflated in base64 (tools/r8tieexport.js)
    static Dictionary<string, byte[]> reliefMasks;
    static Dictionary<string, byte[]> ReliefMasks() {
      if (reliefMasks != null) return reliefMasks;
      var t = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
      foreach (var l in RELIEF_MASKS.Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries)) {
        var p = l.Split(' ');
        if (p.Length != 4) continue;
        int w = int.Parse(p[1]), h = int.Parse(p[2]); var o = new byte[w * h];
        using (var z = new System.IO.Compression.DeflateStream(new MemoryStream(Convert.FromBase64String(p[3])), System.IO.Compression.CompressionMode.Decompress)) {
          int n = 0, r; while (n < o.Length && (r = z.Read(o, n, o.Length - n)) > 0) n += r;
        }
        t[p[0]] = o;
      }
      return reliefMasks = t;
    }
    static Dictionary<string, float[]> ReliefTies() {
      var t = new Dictionary<string, float[]>(StringComparer.OrdinalIgnoreCase);
      foreach (var l in RELIEF_TIES.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) {
        var p = l.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 33) t[p[0]] = p.Skip(1).Select(P).ToArray();
      }
      return t;
    }
    // the bed texture's name: its key in the track textures' cache (QNP.J, XNP.cs:3943: V3Routes\TrackTextures\<name>)
    static string ReliefName(object tex) {
      var cache = F(T("A.QNP"), "J").GetValue(null);
      var v = (System.Collections.IDictionary)F(cache.GetType(), "V").GetValue(cache);
      lock (v) foreach (System.Collections.DictionaryEntry e in v) if (ReferenceEquals(e.Value, tex)) return Path.GetFileName(((string)e.Key).TrimEnd('\\'));
      return null;
    }
    // our copy of a bed texture with its height in the alpha; null when it has no ties outlines
    // road: no ties, any texture (the port's roads: r8BedHeight of the road's texture, R8_ROAD_RELIEF of the depth)
    static Texture2D ReliefMake(GraphicsDevice dev, Texture2D src, bool road) {
      // a bed texture without measured tie outlines (the HRS beds): its stones' relief all the same, the ties not raised -
      // smooth wood comes out mid-height in the light-and-shade map (the port leaves such beds flat, their ties smeared
      // along the track when marched)
      string name = road ? "road" : ReliefName(src); float[] ties = null;
      if (!road && name == null) return null;
      if (!road) reliefTies.TryGetValue(name, out ties);
      if (reliefHeightFx == null) reliefHeightFx = new Effect(dev, GfxCompile(RELIEF_HEIGHT, "R8Height.fx"));
      var srgb = src.Description.Format.ToString().Contains("SRgb");
      var rt = RenderTarget2D.New(dev, src.Width, src.Height, MipMapCount.Auto, srgb ? PixelFormat.R8G8B8A8.UNormSRgb : PixelFormat.R8G8B8A8.UNorm);
      var fx = reliefHeightFx;
      fx.Parameters["Src"].SetResource(src);
      var v = new SharpDX.Vector4[8];
      if (ties != null) for (int k = 0; k < 8; k++) v[k] = new SharpDX.Vector4(ties[4 * k], ties[4 * k + 1], ties[4 * k + 2], ties[4 * k + 3]);
      fx.Parameters["R8Ties"].SetValue(v);
      // the paint, when the texture has one at its own size
      Texture2D mask = null; byte[] codes;
      if (!road && ReliefMasks().TryGetValue(name, out codes) && codes.Length == src.Width * src.Height) {
        var g = new byte[codes.Length]; for (int i = 0; i < g.Length; i++) g[i] = (byte)(codes[i] == 1 ? 255 : codes[i] == 2 ? 128 : 0);
        mask = Texture2D.New(dev, src.Width, src.Height, PixelFormat.R8.UNorm, g);
        fx.Parameters["Mask"].SetResource(mask);
      }
      fx.Parameters["R8TieOn"].SetValue(new SharpDX.Vector4(ties != null ? 1 : 0, mask != null ? 1 : 0, 0, 0));
      dev.SetBlendState(dev.BlendStates.Opaque); dev.SetDepthStencilState(dev.DepthStencilStates.None); dev.SetRasterizerState(dev.RasterizerStates.CullNone);
      dev.SetRenderTargets(rt);
      dev.SetViewport(0, 0, src.Width, src.Height);
      fx.CurrentTechnique = fx.Techniques[0];
      dev.Quad.Draw(fx, true);
      dev.SetRenderTargets(dev.BackBuffer);                             // ours unbound, for its mips
      ((SharpDX.Direct3D11.DeviceContext)dev).GenerateMips(rt);
      // FTP.I is a Texture2D: the result copied into one, the target let go
      var tex = Texture2D.New(dev, src.Width, src.Height, MipMapCount.Auto, srgb ? PixelFormat.R8G8B8A8.UNormSRgb : PixelFormat.R8G8B8A8.UNorm);
      dev.Copy(rt, tex);
      rt.Dispose();
      if (mask != null) mask.Dispose();
      Log("Ballast Relief: " + name + " " + src.Width + "x" + src.Height + " " + src.Description.Format);
      return tex;
    }

    // R8Hook.ini key=number written (the Grass Settings' sliders)
    static void IniSaveNum(string key, float v) {
      try {
        var keep = File.Exists(IniPath()) ? File.ReadAllLines(IniPath()).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith(key + "=")).ToList() : new List<string>();
        keep.Add(key + "=" + v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture)); File.WriteAllText(IniPath(), string.Join("\r\n", keep) + "\r\n");
      } catch { }
    }
    // R8Hook.ini key=number (reliefdepth cm, reliefshadow 0/1), else the default
    static float IniNum(string key, float def) {
      try { foreach (var l in File.ReadAllLines(IniPath())) { var t = l.Trim(); if (t.StartsWith(key + "=")) return P(t.Substring(key.Length + 1)); } } catch { }
      return def;
    }
    static string ReliefApply() {
      bool on = IniOn("relief");
      var dev = GfxDevice();
      var yl = F(T("A.VYP"), "YL");
      var cur = yl.GetValue(null) as Effect;
      if (on && cur != null && !ReferenceEquals(cur, reliefFx)) {
        if (reliefFx == null || !ReferenceEquals(cur, reliefFxGame)) {
          try { reliefFx = ReliefBuild(dev); reliefErr = null; }
          catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != reliefErr) Log("Ballast Relief: " + m); reliefErr = m; return "err " + m; }
        }
        reliefFxGame = cur; yl.SetValue(null, reliefFx);
      } else if (!on && reliefFxGame != null && ReferenceEquals(cur, reliefFx)) yl.SetValue(null, reliefFxGame);
      if (reliefFx != null) {
        var sun = (SharpDX.Vector3)F(T("A.IE"), "D").GetValue(null);
        reliefFx.Parameters["R8SunDir"].SetValue(new SharpDX.Vector4(sun, 0));
        reliefFx.Parameters["R8ReliefSet"].SetValue(new SharpDX.Vector4(on ? IniNum("reliefdepth", RELIEF_DEPTH * 100) / 100 : 0, RELIEF_REACH, IniNum("reliefshadow", 0), RELIEF_ROAD));
      }
      // the bed groups of the loaded tiles: given our copy of their texture (on), their own back (off)
      if (reliefTies == null) reliefTies = ReliefTies();
      int given = 0, made = 0; var live = new HashSet<object>();
      var tiles = (System.Collections.IEnumerable)T("A.QNP").GetProperties(Any).First(p => Is(p, "TileList")).GetValue(null, null);
      foreach (var tile in tiles) {
        if (tile == null) continue;
        foreach (var kind in new[] { new[] { "LL", "I" }, new[] { "VL", "C" } }) {      // the beds (FTP.I), the roads (QKP.C)
          var groups = F(tile.GetType(), kind[0]).GetValue(tile) as System.Collections.IEnumerable;
          if (groups == null) continue;
          bool road = kind[0] == "VL";
          foreach (var g in groups) {
            var fi = F(g.GetType(), kind[1]);
            var tex = fi.GetValue(g); live.Add(g);
            if (!on) { object back; if (reliefGave.TryGetValue(g, out back)) { fi.SetValue(g, back); reliefGave.Remove(g); } continue; }
            if (tex == null || reliefGave.ContainsKey(g)) continue;
            Texture2D ours;
            if (!reliefTex.TryGetValue(tex, out ours)) { ours = ReliefMake(dev, (Texture2D)tex, road); reliefTex[tex] = ours; made++; }
            if (ours == null) continue;
            reliefGave[g] = tex; fi.SetValue(g, ours); given++;
          }
        }
      }
      // groups of tiles the game has dropped: forgotten (bounded); the loaded ones kept, so off puts every one back
      foreach (var g in reliefGave.Keys.Where(k => !live.Contains(k)).ToList()) reliefGave.Remove(g);
      return "ok relief " + (on ? "on" : "off") + ": " + made + " textures made, " + given + " bed groups given";
    }
    static void ReliefTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;            // no session
      var menu = GfxMenu();
      if (menu != null && !ReferenceEquals(menu, reliefMenu)) {
        reliefItem = VisItem(menu, "Ground Texture Occlusion", IniOn("relief"), "ReliefClick");
        reliefMenu = menu;
      }
      ReliefApply();
    }
    static void ReliefClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("relief", on);
        Log("Ballast Relief " + ReliefApply());
      } catch (Exception e) { Log("Ballast Relief: " + (e.InnerException ?? e).Message); }
    }
    // every group's own texture back, our copies and the height effect dropped (made again on the next apply)
    static void ReliefForget() {
      foreach (var kv in reliefGave) {
        var g = kv.Key; var t = g.GetType();
        var fi = t.GetFields(Any).FirstOrDefault(f => (Is(f, "I") || Is(f, "C")) && ReferenceEquals(f.GetValue(g), reliefTex.ContainsKey(kv.Value) ? reliefTex[kv.Value] : null));
        if (fi != null) fi.SetValue(g, kv.Value);
      }
      reliefGave.Clear();
      foreach (var t in reliefTex.Values) if (t != null) t.Dispose();
      reliefTex.Clear();
      if (reliefHeightFx != null) { reliefHeightFx.Dispose(); reliefHeightFx = null; }
    }
    static string ReliefCommand(string[] a) {
      if (a.Length > 1 && a[1] == "reload") return OnGame(() => {        // the effect and the height maps made again
        var g = F(T("A.VYP"), "YL"); if (reliefFxGame != null && ReferenceEquals(g.GetValue(null), reliefFx)) g.SetValue(null, reliefFxGame); reliefFx = null;
        ReliefForget();
        return ReliefApply();
      });
      else if (a.Length > 1 && a[1] == "ties") reliefTies = null;              // R8Hook	ies.txt read again (for textures not made yet)
      else if (a.Length > 1) { IniSave("relief", a[1] == "on"); if (reliefItem != null) Prop(reliefItem, "IsChecked", a[1] == "on"); }
      return OnGame(ReliefApply);
    }
  }
}
#endif
