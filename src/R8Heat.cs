#if GFX
// R8Heat.cs: the heat over the locomotives' radiators and stacks in the game (ours; app/run8heat.js the port's, whose
// look this follows): Options > Graphics > Bart's Highball > Heat Shimmer (R8Hook.ini heat=, on by default). Run8 draws
// none. The scene already drawn is sampled a little off, by noise, where the view passes through hot air - in the game's
// own Haze pass (Haze.tkb: ColorMap, DepthMap and IVP, the pixel's place relative to the camera, VYP.cs:2496-2501), its
// pixel shader ours: the shimmer's offset first, then the game's haze unchanged. The game's handles to the pass's
// parameters fetched again (VYP.MG) when ours replaces it, as the supersampling's final pass does (R8Gfx.cs).
// The sources: heat.txt, built into the dll (tools/r8heatdata.js from the port's data/fans.json and vehicles.json: per body its
// fans, radiator sections and stacks in the body's frame). Each a column of hot air rising heatRise m from its top,
// widening; the nearest HEAT_MAX columns within heatRange of the camera, of locomotives whose engine runs or cranks, as the smoke (QDP.HF || QF). Its strength
// and rise by the engine's load as the port's r8HeatOf: VJ (rpm over its top), the rpm over its target (GJ / VR). Not
// read here: the coolant model's fans on or off (the port's r8HeatShapeOf), the water's temperature, the stacks' pulses.
// A unit's place: its first entry's frame FP and point PP (GZ[0], XCP.SU), the body's mesh bodyY below PP.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using SharpDX;
using SharpDX.Toolkit.Graphics;

namespace R8Hook {
  public static partial class Hook {
    const int HEAT_MAX = 48;
    // the port's R8_HEAT_GLSL (app/run8heat.js) in HLSL: each column a box in its frame (across, up, along), the ray's
    // stretch through it sampled at 6 points, density and two octaves of noise; nothing borrowed from in front of the air
    const string HEAT_FX = @"
sampler MapSampler;
Texture2D ColorMap;
Texture2D<float> DepthMap;
float3 LigneBlue;
float4x4 IVP;
float4 HazeSettings;
float4 HeatT;                      // x the noise's fineness, y the columns, z the strength, w the largest bend (uv)
float4 HeatP[48];                  // the column's base, camera-relative (m); w its strength
float4 HeatU[48];                  // up; w its noise's phase (m risen)
float4 HeatF[48];                  // along; w half its length
float4 HeatS[48];                  // across; w half its width (< 0 a stack)
float4 HeatR;                      // x the air's rise (m)
float r8hh(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
float r8hn(float3 x) { float3 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
  return lerp(lerp(lerp(r8hh(i), r8hh(i + float3(1,0,0)), f.x), lerp(r8hh(i + float3(0,1,0)), r8hh(i + float3(1,1,0)), f.x), f.y),
              lerp(lerp(r8hh(i + float3(0,0,1)), r8hh(i + float3(1,0,1)), f.x), lerp(r8hh(i + float3(0,1,1)), r8hh(i + float3(1,1,1)), f.x), f.y), f.z); }
float3 r8pos(float2 uv, float depth) { float4 p = float4(uv * 2 - 1, depth, 1); p.y = -p.y; p = mul(p, IVP); return p.xyz / p.w; }
float r8far(float2 uv) { float z = DepthMap.Sample(MapSampler, uv).r; return z == 0 ? 1.0e6 : length(r8pos(uv, z)); }
float4 Pixel_Shader(float2 uv : TEXCOORD) : SV_Target0
{
    float far = r8far(uv);
    float3 d = normalize(r8pos(uv, 0.5));
    float2 off = 0; float nearAir = 1.0e6; float H = HeatR.x;
    for (int i = 0; i < (int)HeatT.y; i++) {
        float3 c = HeatP[i].xyz, U = HeatU[i].xyz, F = HeatF[i].xyz, S = HeatS[i].xyz;
        float ph = HeatU[i].w, hl = HeatF[i].w, hw = abs(HeatS[i].w), fade = HeatS[i].w < 0 ? 0.0056 : 0.05;   // a stack (w < 0) hot from its outlet up
        float3 o = float3(dot(-c, S), dot(-c, U), dot(-c, F)), r = float3(dot(d, S), dot(d, U), dot(d, F));
        float3 hi = float3(hw + 0.35 * H, H, hl + 0.35 * H), lo = float3(-hi.x, 0, -hi.z);
        float3 rr = float3(abs(r.x) < 1e-6 ? 1e-6 : r.x, abs(r.y) < 1e-6 ? 1e-6 : r.y, abs(r.z) < 1e-6 ? 1e-6 : r.z);
        float3 t0 = (lo - o) / rr, t1 = (hi - o) / rr, tn = min(t0, t1), tx = max(t0, t1);
        float a = max(max(tn.x, tn.y), max(tn.z, 0)), b = min(min(tx.x, tx.y), min(tx.z, far));
        if (b <= a) continue;
        nearAir = min(nearAir, a);
        float2 g = 0;
        for (int k = 0; k < 6; k++) {
            float t = lerp(a, b, (k + 0.5) / 6.0); float3 q = o + r * t;
            float h = saturate(q.y / H), wide = 1.0 + 1.6 * h;
            float den = (1.0 - smoothstep(hw * wide, hw * wide + 0.4 + 0.3 * h * H, abs(q.x)))
                      * (1.0 - smoothstep(hl * wide, hl * wide + 0.4 + 0.3 * h * H, abs(q.z)))
                      * (1.0 - h) * (1.0 - h) * smoothstep(0.0, fade, h) / wide;
            float3 nq = float3(q.x * 7.0, (q.y - ph * 2.0) * 5.0, q.z * 7.0) * HeatT.x;
            g += den * (float2(r8hn(nq), r8hn(nq + float3(17.3, 5.1, 9.7))) - 0.5
                 + 0.5 * (float2(r8hn(nq * 2.7 + 3.1), r8hn(nq * 2.7 + float3(11.0, 2.0, 7.0))) - 0.5));
        }
        float tm = 0.5 * (a + b), behind = far > 1.0e5 ? 1.0 : lerp(0.6, 1.0, saturate((far - tm) / max(far, 1.0)));
        // each column's bend capped by itself (a stronger stack's cap as much larger as its strength over a radiator's 1.6 at most)
        float2 oc = g / 6.0 * (b - a) * HeatP[i].w * behind * HeatT.z; float cl = length(oc), cc = HeatT.w * max(1.0, HeatP[i].w / 1.6);
        if (cl > cc) oc *= cc / cl;
        off += oc;
    }
    float2 uv2 = uv + off;
    if ((off.x != 0 || off.y != 0) && r8far(uv2) >= nearAir) uv = uv2;
    // the game's haze (Haze.fx), unchanged
    float4 result = ColorMap.Sample(MapSampler, uv);
    float depth = DepthMap.Sample(MapSampler, uv).r;
    float4 position; position.xy = uv * 2.0f - 1.0f; position.y *= -1.0f; position.z = depth; position.w = 1.0f;
    position = mul(position, IVP); position /= position.w;
    float3 rangeVector = position.xyz; float distance = length(rangeVector);
    float infiniteDepth = depth == 0.0f ? 0.0f : 1.0f;
    result.rgb = lerp(result.rgb, LigneBlue, clamp(distance / 20000.0f, 0.0f, 1.0f) * infiniteDepth);
    float hazeVerticalDepth = 350.0f;
    float hazeDepth = (hazeVerticalDepth / max(hazeVerticalDepth, rangeVector.y)) * distance;
    float dxh = exp(-(hazeDepth * HazeSettings.w));
    result.rgb = result.rgb * (dxh) + HazeSettings.rgb * (1.0f - dxh);
    result.a = 1.0f;
    return result;
}
technique11 Haze { pass Pass0 { VertexShader = null; PixelShader = compile ps_5_0 Pixel_Shader(); } }
";

    // the game's Haze with our pixel shader; its heat values set at each draw
    class R8HeatEffect : Effect {
      public R8HeatEffect(GraphicsDevice dev, EffectData d) : base(dev, d, null) { }
      protected override EffectPass OnApply(EffectPass pass) { try { HeatSet(this); } catch (Exception e) { HeatErr(e); } return base.OnApply(pass); }
    }
    static Effect heatFx, heatFxGame; static object heatMenu, heatItem; static string heatErr;
    static Dictionary<string, float[][]> heatBodies;                     // body key -> [bodyY], then sources: [kind, ...]
    static readonly List<object> heatUnits = new List<object>();         // the running locomotives near (the tick's pick)

    static bool HeatOn() { return !IniIs("heat", "0"); }
    static void HeatErr(Exception e) { var m = (e.InnerException ?? e).Message; if (m != heatErr) Log("Heat shimmer: " + m); heatErr = m; }
    static void HeatLoad() {
      heatBodies = new Dictionary<string, float[][]>();
      string[] lines;
      using (var st = typeof(Hook).Assembly.GetManifestResourceStream("heat.txt")) {
        if (st == null) { Log("Heat shimmer: no heat.txt in the dll (tools/r8heatdata.js)"); return; }
        using (var rd = new StreamReader(st)) lines = rd.ReadToEnd().Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);
      }
      var inv = System.Globalization.CultureInfo.InvariantCulture;
      foreach (var line in lines) {
        var w = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries); if (w.Length < 2) continue;
        var src = new List<float[]> { new[] { float.Parse(w[1], inv) } };
        for (int i = 2; i < w.Length;) {
          int n = w[i] == "f" ? 4 : w[i] == "s" ? 5 : w[i] == "e" ? 3 : 0; if (n == 0 || i + n >= w.Length) break;
          var a = new float[n + 1]; a[0] = w[i] == "f" ? 0 : w[i] == "s" ? 1 : 2;
          for (int k = 0; k < n; k++) a[k + 1] = float.Parse(w[i + 1 + k], inv);
          src.Add(a); i += n + 1;
        }
        heatBodies[w[0]] = src.ToArray();
      }
      Log("Heat shimmer: " + heatBodies.Count + " bodies");
    }

    // each tick (250 ms): the menu item; the effect in place or the game's back; the running locomotives within reach
    static void HeatTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;
      var menu = GfxMenu();
      if (menu != null && !ReferenceEquals(menu, heatMenu)) { heatItem = VisItem(menu, "Heat Shimmer", HeatOn(), "HeatClick"); heatMenu = menu; }
      var hl = F(T("A.VYP"), "HL"); var cur = hl.GetValue(null) as Effect;
      if (!HeatOn()) { if (heatFx != null && ReferenceEquals(cur, heatFx) && heatFxGame != null) { hl.SetValue(null, heatFxGame); VypCall("MG"); } return; }
      if (heatBodies == null) HeatLoad();
      if (cur != null && !ReferenceEquals(cur, heatFx)) {
        try {
          var dev = GfxDevice(); var d = EffectData.Load(Path.Combine(dir, "Content", "Shaders", "Haze.tkb"));
          var res = new EffectCompiler().Compile(HEAT_FX, "R8Haze.fx");
          if (res.HasErrors) throw new Exception("compile: " + string.Join(" | ", res.Logger.Messages.Select(m => m.ToString())));
          Func<EffectData, int> pixelOf = e => e.Description.Techniques.First(t => t.Name == "Haze").Passes[0].Pipeline.Links[4].Index;
          d.Shaders[pixelOf(d)] = res.EffectData.Shaders[pixelOf(res.EffectData)];
          heatFxGame = cur; heatFx = new R8HeatEffect(dev, d); hl.SetValue(null, heatFx); VypCall("MG"); heatErr = null;
          Log("Heat shimmer in the game's Haze pass");
        } catch (Exception e) { HeatErr(e); return; }
      }
      // the running locomotives within reach (QDP, its engine running HF), nearest first
      heatUnits.Clear();
      var qdp = T("A.QDP"); var cam = Camera(); var ct = cam.GetType(); var ctile = ct.GetProperty("TileXZ", Any).GetValue(cam, null); var cd = F(ct, "D").GetValue(cam);
      var near = new List<Tuple<float, object>>();
      foreach (var tr in ((System.Collections.IDictionary)F(T("A.JDP"), "YP").GetValue(null)).Values) {
        if (tr == null) continue;
        foreach (var u in (System.Collections.IEnumerable)F(tr.GetType(), "GV").GetValue(tr)) {
          if (u == null || !qdp.IsInstanceOfType(u) || !((bool)F(qdp, "HF").GetValue(u) || (bool)F(qdp, "QF").GetValue(u))) continue;   // as the smoke: running or cranking (WP = HF || QF)
          float[] p = HeatRel(u, ctile, cd); if (p == null) continue;
          float dd = (float)Math.Sqrt(p[0] * p[0] + p[1] * p[1] + p[2] * p[2]); if (dd < heatRange) near.Add(Tuple.Create(dd, u));
        }
      }
      foreach (var t in near.OrderBy(x => x.Item1)) heatUnits.Add(t.Item2);
    }
    static void HeatClick(object item, object args) {
      try { IniSave("heat", Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null))); } catch (Exception e) { HeatErr(e); }
    }
    // a unit's body point relative to the camera (m, the camera's tile frame): GZ[0].PP in GZ[0].I's tile
    static float[] HeatRel(object u, object ctile, object cd) {
      var gz0 = ((System.Collections.IEnumerable)F(u.GetType(), "GZ").GetValue(u)).Cast<object>().FirstOrDefault(); if (gz0 == null) return null;
      var pp = F(gz0.GetType(), "WP").GetValue(gz0); var ti = F(gz0.GetType(), "I").GetValue(gz0);
      Func<object, string, int> TI = (t, k) => (int)t.GetType().GetField(k).GetValue(t);
      Func<object, string, float> C = (v, k) => Convert.ToSingle(v.GetType().GetField(k).GetValue(v));
      return new[] { (TI(ti, "x") - TI(ctile, "x")) * 844.3211f + C(pp, "X") - C(cd, "X"), C(pp, "Y") - C(cd, "Y"), (TI(ctile, "z") - TI(ti, "z")) * 1026.0822f + C(pp, "Z") - C(cd, "Z") };
    }
    // at each draw of the pass: the columns of the units the tick picked, at their places this frame
    static readonly Vector4[] heatP = new Vector4[HEAT_MAX], heatU = new Vector4[HEAT_MAX], heatF = new Vector4[HEAT_MAX], heatS = new Vector4[HEAT_MAX];
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, float[]> heatPh = new System.Runtime.CompilerServices.ConditionalWeakTable<object, float[]>();
    static readonly System.Diagnostics.Stopwatch heatClock = System.Diagnostics.Stopwatch.StartNew();
    static double heatLast;
    // the look, set live through the command port (r8shot.js cs): the noise's fineness, the strength, the largest bend in uv
    public static float heatFine = 1f, heatAmp = 0.0004f, heatCap = 0.00025f, heatStackK = 4f, heatRange = 1000f, heatRise = 9f;   // heatRange: units within it (m); heatRise: the air's height (m)   // heatStackK: the stacks' strength over the radiators'
    static void HeatSet(Effect fx) {
      int n = 0; double now = heatClock.Elapsed.TotalSeconds; float dt = (float)Math.Min(0.25, Math.Max(0, now - heatLast)); heatLast = now;
      if (heatBodies != null && heatUnits.Count > 0) {
        var cam = Camera(); var ct = cam.GetType(); var ctile = ct.GetProperty("TileXZ", Any).GetValue(cam, null); var cd = F(ct, "D").GetValue(cam);
        var qdp = T("A.QDP");
        foreach (var u in heatUnits) {
          if (n >= HEAT_MAX) break;
          var name = (F(qdp, "SG").GetValue(u) as string) ?? (F(qdp, "IG").GetValue(u) as string); if (name == null) continue;
          float[][] src; if (!heatBodies.TryGetValue("v3railvehicles/body/" + Path.GetFileNameWithoutExtension(name).ToLowerInvariant(), out src)) continue;
          var rel = HeatRel(u, ctile, cd); if (rel == null) continue;
          var gz0 = ((System.Collections.IEnumerable)F(u.GetType(), "GZ").GetValue(u)).Cast<object>().First(); var fp = (Matrix)F(gz0.GetType(), "FP").GetValue(gz0);
          Vector3 R = new Vector3(fp.M11, fp.M12, fp.M13), U = new Vector3(fp.M21, fp.M22, fp.M23), Z = new Vector3(fp.M31, fp.M32, fp.M33);
          // the port's r8HeatOf: strength and rise by the load (VJ) and the climb to the target rpm (GJ / VR); the stack's air
          // as the smoke leaves it, 0.5 + 2 VJ^2 m/s (QDP.WU)
          float gj = Convert.ToSingle(F(qdp, "GJ").GetValue(u)), vr = Convert.ToSingle(F(qdp, "VR").GetValue(u)), vj = Math.Min(1f, Math.Max(0f, Convert.ToSingle(F(qdp, "VJ").GetValue(u))));
          float rr = vr > 0 ? Math.Min(1f, Math.Max(0f, gj / vr)) : 1f, surge = 1 + (0.6f + (0.08f - 0.6f) * rr - 0.08f) / 0.52f * 0.6f;
          float I = Math.Min(1.6f, (0.3f + 0.7f * vj) * surge), v = (1 + 9 * vj * vj) * (1 + 1.5f * (1 - rr)), vStack = 0.5f + 2 * vj * vj;
          float bodyY = src[0][0]; var o = new Vector3(rel[0], rel[1], rel[2]);
          Func<float, float, float, Vector3> at = (x, y, z) => o + R * x + U * (y - bodyY + 0.05f) + Z * z;
          var ph = heatPh.GetValue(u, k => new float[src.Length]); if (ph.Length != src.Length) continue;
          for (int i = 1; i < src.Length && n < HEAT_MAX; i++) {
            var s = src[i]; bool stack = s[0] == 2;
            ph[i] = (ph[i] + (stack ? vStack : v) * dt) % 1000;
            if (s[0] == 0) { heatP[n] = new Vector4(at(s[1], s[2], s[3]), I); heatF[n] = new Vector4(Z, s[4]); heatS[n] = new Vector4(R, s[4]); }
            else if (s[0] == 1) { heatP[n] = new Vector4(at((s[1] + s[2]) / 2, s[3], (s[4] + s[5]) / 2), I); heatF[n] = new Vector4(Z, Math.Abs(s[5] - s[4]) / 2); heatS[n] = new Vector4(R, Math.Abs(s[2] - s[1]) / 2); }
            else { heatP[n] = new Vector4(at(s[1], s[2], s[3]), I * heatStackK); heatF[n] = new Vector4(Z, 0.35f); heatS[n] = new Vector4(R, -0.35f); }
            heatU[n] = new Vector4(U, ph[i]);
            n++;
          }
        }
      }
      fx.Parameters["HeatT"].SetValue(new Vector4(heatFine, n, heatAmp, heatCap));
      fx.Parameters["HeatP"].SetValue(heatP); fx.Parameters["HeatU"].SetValue(heatU); fx.Parameters["HeatF"].SetValue(heatF); fx.Parameters["HeatS"].SetValue(heatS); fx.Parameters["HeatR"].SetValue(new Vector4(heatRise, 0, 0, 0));
    }
  }
}
#endif
