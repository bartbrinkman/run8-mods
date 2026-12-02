// R8Grass.hlsl: the port's ground shader (app/run8world.js R8_GROUND_GLSL) for the game's TerrainRender technique 0,
// embedded in the dll at build time (build.cmd). The game's part transcribed from TerrainRender.fx (its SDBG source:
// 001_Pixel.src.hlsl: the weights' mix with 0.1 of the base texture, Scalar, the snow); ours over it: the smooth blend
// of the weight map (r8WeightAt) and the ground's relief (occlusion, the ballast's depth). The grass's strands were
// here too and are out; with no texture marked as grass,
// gveg stays 0 (the port's grass-only parts: off). The strand functions below are left unused (the compiler drops them).
matrix World;
matrix ViewProj;
float ClipDistance = 0.0f;
float2 ScreenXY;
float Scalar = 1.0f;
Texture2D Texture0;
Texture2D Texture1;
Texture2D Texture2;
Texture2D Texture3;
Texture2D Texture4;
Texture2D WeightMapTexture;
Texture2D SnowAccumulationTexture;
sampler GroundTextureSampler;
sampler WeightMapSampler;
// ours, set by the hook (R8Grass.cs): the port's uniforms by their names there
cbuffer R8Ground
{
    float4 groundBlend;   // mode (-1 off, 0 bilinear, 1 smooth), sharpness, breakup, breakup scale
    float4 groundPom;     // mode (2 occlusion), depth m, the grass's depth m, the reach m
    float4 grassU;        // high-pass, contrast, relief lighting, the average's width
    float4 grassS;        // on, length m, spacing m, steps
    float4 grassS2;       // width / spacing, root shade, tip shade, ground shade
    float4 grassS3;       // shortest / length, LOD bias, levels, reach m
    float4 grassS4;       // place jitter, width spread, shade spread, depth jitter
    float4 grassS5;       // lean patch m, rows per spacing, low poly, largest lean (tan)
    float4 grassS6;       // grass share where blades start, where full, the blend's span along an edge (texels), mesh reach (0)
    float4 grassW;        // wind direction x, y (the tile's u, v), lean (tan), the gusts' travel m
    float4 grassW2;       // gust share, gust length m, sheen, 1 = a blade's foot by a plain read
    float4 r8View;        // x: m per pixel per m of distance; y, z: the tile's size m (R8_TILE)
    float4 grassL;        // ours, the game: x LOD start m, y the march's steps at the reach (from grassS.w at the start)
};
static const float REP = 50.0;            // TerrainRender: uv x 50

struct VSInput { float4 Pos : SV_Position; float3 Normal : NORMAL; float2 Texcoord : TEXCOORD0; };
struct VSOutput { float4 Pos : SV_Position; float3 Normal : NORMAL; float2 UV : TEXCOORD0; float Z : ZREF; float3 WP : R8WPOS; };
struct PSOutput { float4 color : SV_Target0; float4 normal : SV_Target1; float depth : SV_Target2; float stencilAO : SV_Target3; };

// Vertex_Shader2 transcribed (the snow lifts the ground), the position handed on (camera-relative: the tile's translation)
VSOutput R8GroundVS(VSInput In)
{
    VSOutput Out;
    Out.UV = In.Texcoord;
    float4 tex = SnowAccumulationTexture.SampleLevel(WeightMapSampler, Out.UV, 0);
    Out.Pos = In.Pos;
    Out.Normal = In.Normal;
    if (tex.r > 0.007 && Out.Normal.y >= 0.5) Out.Pos.y += tex.r;
    float4 wp = mul(Out.Pos, World);
    Out.WP = wp.xyz;
    Out.Pos = mul(wp, ViewProj);
    Out.Z = Out.Pos.z;
    return Out;
}

static float r8WLod = 0;
static float2 wsize = 1;
static float4 gveg = 0;
static float gveg4 = 0;

float r8GroundH(float3 c) { return saturate(dot(c, float3(0.299, 0.587, 0.114)) * 1.6); }
// the textures that weigh in only (ours, the game: the relief's march read all five at every step; most ground mixes one
// or two)
float3 r8GroundMix(float2 uv, float4 w, float base, float2 d1, float2 d2)
{
    float3 c = base * Texture4.SampleGrad(GroundTextureSampler, uv, d1, d2).rgb;
    [branch] if (w.r > 0.004) c += w.r * Texture0.SampleGrad(GroundTextureSampler, uv, d1, d2).rgb;
    [branch] if (w.g > 0.004) c += w.g * Texture1.SampleGrad(GroundTextureSampler, uv, d1, d2).rgb;
    [branch] if (w.b > 0.004) c += w.b * Texture2.SampleGrad(GroundTextureSampler, uv, d1, d2).rgb;
    [branch] if (w.a > 0.004) c += w.a * Texture3.SampleGrad(GroundTextureSampler, uv, d1, d2).rgb;
    return c;
}
float4 r8StrandHash4(float k, float j, float salt)
{
    uint h = uint(int(k)) * 1664525u ^ uint(int(j)) * 22695477u ^ uint(int(salt)) * 2654435761u ^ 0x9e3779b9u;
    h ^= h >> 16; h *= 0x7feb352du; h ^= h >> 15; h *= 0x846ca68bu; h ^= h >> 16;
    return float4(float(h & 255u), float((h >> 8) & 255u), float((h >> 16) & 255u), float(h >> 24)) / 255.0;
}
// a smooth noise of a few sines, 0 to 1 (ours, the game: the port's value noise, four hashes a row for the lean and four
// for the gusts, cost 10 fps over a grass field at 2x supersampling; the port's blend breakup made the same swap)
float r8SineNoise(float2 p, float salt)
{
    p += salt;
    return saturate(0.5 + 0.25 * (sin(p.x * 1.7 + 1.3 * cos(p.y * 1.1)) + cos(p.y * 1.9 + 1.2 * sin(p.x * 1.3 + 0.7))));
}
float r8StrandLean(float c, float l, bool ax)
{
    float2 xy = (ax ? float2(c, l) : float2(l, c)) / grassS5.x;
    return grassS5.w * (2.0 * r8SineNoise(xy, 3.0) - 1.0);
}
float2 r8WeightIn(float2 q) { return clamp(q, 0.5 / wsize, 1.0 - 0.5 / wsize); }
float4 r8W(float2 q) { return WeightMapTexture.SampleLevel(WeightMapSampler, q, r8WLod); }
float4 r8WeightAt(float2 uv)
{
    if (groundBlend.x < -0.5) return r8W(uv);
    float2 q = uv;
    if (groundBlend.z > 0.0)
    {
        float2 p = uv * wsize * groundBlend.w;
        float2 o = float2(sin(p.x * 1.7 + 1.3 * cos(p.y * 1.1)), cos(p.y * 1.9 + 1.2 * sin(p.x * 1.3))) * 0.5;
        q = r8WeightIn(q + o * groundBlend.z / wsize);
    }
    float4 w;
    // a weight-map texel smaller than a pixel (its mip past 0.5): its steps cannot show, the plain read - still sharpened
    // below, as the near ground: unsharpened, the mix changes in a ring round the camera
    if (groundBlend.x < 0.5 || r8WLod > 0.5) w = r8W(q);
    else if (grassS6.z > 0.0)
    {
        float2 tx = 1.0 / wsize;
        float4 ex = r8W(q + float2(tx.x, 0.0)) - r8W(q - float2(tx.x, 0.0));
        float4 ey = r8W(q + float2(0.0, tx.y)) - r8W(q - float2(0.0, tx.y));
        float a = dot(ex, ex), c = dot(ey, ey), b = dot(ex, ey);
        float l = 0.5 * (a + c) - sqrt(0.25 * (a - c) * (a - c) + b * b);
        float2 t = abs(b) > 1e-6 ? normalize(float2(b, l - a)) : (a < c ? float2(1.0, 0.0) : float2(0.0, 1.0));
        float coh = (a + c) > 1e-5 ? saturate((0.5 * (a + c) - l) * 2.0 / (a + c) * 2.0 - 1.0) : 0.0;
        float2 o = t * tx * grassS6.z * coh;
        w = 0.2 * r8W(q) + 0.2 * (r8W(q + o * 0.5) + r8W(q - o * 0.5)) + 0.2 * (r8W(q + o) + r8W(q - o));
    }
    else
    {
        float2 tc = q * wsize, c = floor(tc - 0.5) + 0.5, f = tc - c, f2 = f * f, f3 = f2 * f;
        float2 w0 = (1.0 - 3.0 * f + 3.0 * f2 - f3) / 6.0, w1 = (4.0 - 6.0 * f2 + 3.0 * f3) / 6.0, w2 = (1.0 + 3.0 * f + 3.0 * f2 - 3.0 * f3) / 6.0, w3 = f3 / 6.0;
        float2 s0 = w0 + w1, s1 = w2 + w3, t0 = r8WeightIn((c - 1.0 + w1 / s0) / wsize), t1 = r8WeightIn((c + 1.0 + w3 / s1) / wsize);
        w = s0.y * (s0.x * r8W(float2(t0.x, t0.y)) + s1.x * r8W(float2(t1.x, t0.y))) + s1.y * (s0.x * r8W(float2(t0.x, t1.y)) + s1.x * r8W(float2(t1.x, t1.y)));
    }
    if (groundBlend.y != 1.0)
    {
        float sum = w.r + w.g + w.b + w.a;
        float4 ws = pow(max(w, 0.0), groundBlend.y);
        float ss = ws.r + ws.g + ws.b + ws.a;
        if (ss > 1e-6) w = ws * (sum / ss);
    }
    return w;
}
float r8GrassAt(float2 q)
{
    float4 w;
    [branch] if (grassW2.w > 0.5) w = r8W(r8WeightIn(saturate(q))); else w = r8WeightAt(saturate(q));
    float total = w.r + w.g + w.b + w.a;
    return total <= 0.0 ? 0.0 : saturate((dot(w, gveg) + 0.1 * gveg4) / (total + 0.1));
}
float2 r8StrandWind(float c, float l, bool ax)
{
    if (grassW.z <= 0.0) return 0;
    float2 xy = ax ? float2(c, l) : float2(l, c), d = grassW.xy, q = float2(dot(xy, d) - grassW.w, dot(xy, float2(-d.y, d.x))) / grassW2.y;
    float n = r8SineNoise(q, 41.0);
    float b = grassW.z * max(0.0, 1.0 - grassW2.x + 2.0 * grassW2.x * n);
    return float2(b * (ax ? d.y : d.x), b);
}
float2 r8StrandMarch(float c0, float l0, float rc, float rl, float a, float H, float S, float W, float e, float kv, bool ax, float steps, out float tFirst, out float2 root)
{
    float Lu = r8View.y, Lv = r8View.z;
    float gs = lerp(1.0, grassS2.w, kv), salt = 7919.0 + log2(W) * 64.0;
    float dir = rc >= 0.0 ? 1.0 : -1.0;
    if (abs(rc) < 1e-5) rc = dir * 1e-5;
    float jc = grassS4.w * S;
    float k = dir > 0.0 ? floor((c0 - 0.5 * jc) / S) + 1.0 : ceil((c0 + 0.5 * jc) / S) - 1.0, sh = 0.0, al = 0.0;
    bool done = false, lowPoly = grassS5.z > 0.5;
    tFirst = -1.0; root = 0;
    float tt[3], cv[3], bsh[3];
    float2 rt[3];
    [loop] for (int i = 0; i < 64; i++)
    {
        if (float(i) >= steps) break;
        float tn = (k * S - dir * 0.5 * jc - c0) / rc;
        if (tn * a > H) { sh += (1.0 - al) * gs; al = 1.0; done = true; break; }
        float tm = max((k * S - c0) / rc, 0.0), lm = l0 + rl * tm;
        float2 wind = r8StrandWind(k * S, lm, ax);
        float lean = r8StrandLean(k * S, lm, ax) + wind.x, bow = 1.0 / (1.0 + wind.y);
        float jn = floor((lm - lean * max(H - tm * a, 0.0)) / W);
        [unroll] for (int q = 0; q < 3; q++)
        {
            float jj = jn + float(q - 1);
            tt[q] = 1e9; cv[q] = 0.0; bsh[q] = 0; rt[q] = 0;
            float4 r = r8StrandHash4(k, jj, salt);
            float cb = k * S + (r.w - 0.5) * jc, t = (cb - c0) / rc, depth = t * a;
            if (t < 0.0 || depth > H) continue;
            float h = H - depth, lp = l0 + rl * t - lean * h;
            float hb = H * lerp(grassS3.x, 1.0, r.x) * bow, lc = (jj + 0.5 + (r.y - 0.5) * grassS4.x) * W, hw = W * 0.5 * (1.0 - grassS4.y + grassS4.y * r.z);
            if (lowPoly) hb = max(W, floor(hb / W + 0.5) * W);
            float c = saturate(((lowPoly ? hw : hw * max(1.0 - h / hb, 0.0)) - abs(lp - lc)) / e + 0.5) * saturate((hb - h) / e + 0.5);
            if (c <= 0.0) continue;
            float lr = lc;
            [branch] if (frac(r.w * 7.31 + r.y * 3.17) * grassS5.y >= smoothstep(grassS6.x, grassS6.y, r8GrassAt(ax ? float2(cb / Lu, lr / Lv) : float2(lr / Lu, cb / Lv)))) continue;
            tt[q] = t; cv[q] = c; rt[q] = float2(cb, lc);
            bsh[q] = (lowPoly ? lerp(grassS2.y, grassS2.z, 0.5 + 0.35 * (r.z - 0.5)) : lerp(grassS2.y, grassS2.z, saturate(h / hb)))
                   * (1.0 - 0.5 * grassS4.z + grassS4.z * r.x) * (1.0 + grassW2.z * wind.y);
        }
        [unroll] for (int pi = 0; pi < 3; pi++)
        {
            int bi = -1; float bt = 1e9;
            [unroll] for (int q2 = 0; q2 < 3; q2++) if (cv[q2] > 0.0 && tt[q2] < bt) { bt = tt[q2]; bi = q2; }
            if (bi < 0) break;
            if (tFirst < 0.0) { tFirst = tt[bi]; root = rt[bi]; }
            sh += (1.0 - al) * cv[bi] * bsh[bi];
            al += (1.0 - al) * cv[bi];
            cv[bi] = 0.0;
        }
        if (al > 0.97) { done = true; break; }
        k += dir;
    }
    if (!done) sh += (1.0 - al) * lerp(gs, 0.5 * (grassS2.y + grassS2.z), kv);
    return float2(sh, 1.0);
}
float r8GroundHt(float2 uv, float4 w, float base, float2 d1, float2 d2, float hc, float kv)
{
    float3 c = r8GroundMix(uv, w, base, d1, d2);
    float h = r8GroundH(c);
    if (kv <= 0.0) return h;
    float g = grassU.x > 0.0 ? saturate(0.5 + (dot(c, float3(0.299, 0.587, 0.114)) - hc) * grassU.x) : h;
    if (grassU.y > 0.0) g = smoothstep(0.5 * grassU.y, 1.0 - 0.5 * grassU.y, g);
    return lerp(h, g, kv);
}

// the grass textures: the hook's copies carry 0.5 in their alpha (R8Grass.cs: by name, R8_GROUND_VEG), the others 1
float r8Veg(Texture2D t) { return t.SampleLevel(GroundTextureSampler, float2(0.5, 0.5), 16).a < 0.75 ? 1 : 0; }

PSOutput R8GroundPS(VSOutput In)
{
    clip(In.Z > ClipDistance ? -1 : 1);
    PSOutput result;
    uint ww, wh; WeightMapTexture.GetDimensions(ww, wh); wsize = float2(ww, wh);
    float2 sa = ddx(In.UV) * wsize, sb = ddy(In.UV) * wsize;
    r8WLod = max(0.0, 0.5 * log2(max(dot(sa, sa), dot(sb, sb))));
    float4 w0 = WeightMapTexture.Sample(WeightMapSampler, In.UV);
    clip(w0.r + w0.g + w0.b + w0.a == 0.0f ? -1 : 1);
    float4 w = r8WeightAt(In.UV);
    float total = w.r + w.g + w.b + w.a + 0.1;
    float base = 0.1 / total;
    w /= total;
    float2 st = In.UV, d1 = ddx(st) * REP, d2 = ddy(st) * REP;
    float3 p = In.WP, n = normalize(In.Normal), nLit = n;
    float dist = length(p);
    float3 dp1 = ddx(p), dp2 = ddy(p);
    float2 s1 = ddx(st), s2 = ddy(st);
    float det = s1.x * s2.y - s1.y * s2.x;
    // [branch] throughout: left to itself Direct3D's compiler may flatten these (both sides run on every pixel), the
    // port's ANGLE regression again (run8world.js r8WLod: the strands' march on every ground pixel)
    [branch] if (groundPom.x > 0.5 && dist < groundPom.w && abs(det) > 1e-14)
    {
        float3 dpdu = (dp1 * s2.y - dp2 * s1.y) / det, dpdv = (dp2 * s1.x - dp1 * s2.x) / det;
        [branch] if (dot(dpdu, dpdu) > 1e-12 && dot(dpdv, dpdv) > 1e-12)
        {
            float3 V = -p / max(dist, 1e-4);
            float kv = saturate(dot(w, gveg) + base * gveg4);
            float hc = kv > 0.0 && grassU.x > 0.0 ? dot(r8GroundMix(st * REP, w, base, d1 * 4.0 + float2(1.0 / grassU.w, 0.0), d2 * 4.0 + float2(0.0, 1.0 / grassU.w)), float3(0.299, 0.587, 0.114)) : 0.0;
            float vn = max(dot(V, n), 0.08), fade = 1.0 - smoothstep(groundPom.w * 0.6, groundPom.w, dist);
            float3 Vt = V - n * dot(V, n);
            float deep = lerp(groundPom.y, max(groundPom.y, groundPom.z), kv);
            float2 duv = -float2(dot(Vt, dpdu) / dot(dpdu, dpdu), dot(Vt, dpdv) / dot(dpdv, dpdv)) / vn * deep * fade;
            [branch] if (groundPom.x < 0.5 || fade <= 0.0) {}
            else if (groundPom.x < 1.5) st += duv * (1.0 - r8GroundHt(st * REP, w, base, d1, d2, hc, kv));
            else
            {
                float steps = lerp(16.0, 6.0, vn), layer = 1.0 / steps, depth = 0.0, prevGap = -1.0;
                float2 q = st, prev = st;
                [loop] for (int i = 0; i < 17; i++)
                {
                    float gap = depth - (1.0 - r8GroundHt(q * REP, w, base, d1, d2, hc, kv));
                    if (gap >= 0.0) { q = i == 0 ? q : lerp(prev, q, -prevGap / (gap - prevGap)); break; }
                    prev = q; prevGap = gap; depth += layer; q = st + duv * depth;
                    if (float(i) >= steps) break;
                }
                st = q;
            }
            [branch] if (groundPom.x > 0.5 && kv > 0.0 && fade > 0.0 && grassU.z > 0.0)
            {
                float e = max(max(length(s1), length(s2)), 1.0 / (REP * 1024.0));
                float h0 = r8GroundHt(st * REP, w, base, d1, d2, hc, kv);
                float hu = (r8GroundHt((st + float2(e, 0.0)) * REP, w, base, d1, d2, hc, kv) - h0) / e;
                float hv = (r8GroundHt((st + float2(0.0, e)) * REP, w, base, d1, d2, hc, kv) - h0) / e;
                float3 grad = (hu * dpdu / dot(dpdu, dpdu) + hv * dpdv / dot(dpdv, dpdv)) * deep * fade * grassU.z;
                nLit = normalize(lerp(n, normalize(n - grad), kv));
            }
        }
    }
    float3 c = r8GroundMix(st * REP, w, base, d1, d2);
    c *= Scalar;
    // the game's snow (TerrainRender: x 50, to 0.8 white)
    float snow = saturate(SnowAccumulationTexture.Sample(GroundTextureSampler, In.UV).r * 50.0f);
    snow = min(snow, 0.8f);
    result.color = float4(lerp(c, float3(1, 1, 1), snow), 1.0f);
    result.normal = float4(nLit * 0.5f + 0.5f, 0.004f);
    result.depth = In.Pos.z;
    result.stencilAO = 0.0f;
    return result;
}
technique11 R8Ground { pass Pass0 { VertexShader = compile vs_5_0 R8GroundVS(); PixelShader = compile ps_5_0 R8GroundPS(); } }
