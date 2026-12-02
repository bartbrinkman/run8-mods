// R8Gfx.cs: the port's graphics carried into the game. Built into R8Hook.dll with /define:GFX and the game's SharpDX dlls as references
// (build.cmd, when they are there); the public build has none of it.
//
// Supersampling (ours): Options > Graphics > Bart's Highball > Supersampling, Off / 2x / 3x / 4x (R8Hook.ini ss=, 2x by
// default). A scale is offered only while the scene stays within D3D11's
// 16384 texels a side (SsMax): at 2560x1440 up to 6x, so 8x not at all; 4x the most offered.
// - The G-buffer is the window's size times FVP.IO (VN.KP, VN.cs:550; 3.6 SNA.RM), a render scale the game never sets.
// - The scene binds the presenter's depth buffer with it (GraphicsDevice.DepthStencilBuffer: VN.cs:405,
//   VYP.cs:2475-2682, CY.cs:110, QNP.cs:2104); D3D11 binds nothing when their sizes differ (seen: a blank frame), so the
//   presenter is given one of the same scaled size.
// - The last pass, Composite01 FinalRender (VYP.cs:3123-3128), copies through PointClamp: one sample in s*s kept.
//   Ours replaces only that pixel shader in the game's own Composite01.tkb (EffectData), averaging every sample under
//   the pixel in linear light; VYP.MG() reads its parameters again (VYP.cs:2504-2507).
// Measured at Barstow, 2560x1440: 128 fps at 1x, 125 at 2x, 64-68 at 3x.
#if GFX
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SharpDX.Toolkit.Graphics;

namespace R8Hook {
  public static partial class Hook {
    // ours: the uv's slope gives the scale (1 at 1x: a plain copy of the one sample)
    const string SS_FINAL = @"
Texture2D ColorMap;
sampler MapSampler;
float4 Pixel_Shader01(float2 uv : TEXCOORD, float4 pos : SV_Position) : SV_Target0
{
    uint w, h; ColorMap.GetDimensions(w, h);
    int s = max(1, (int)round(abs(ddx(uv.x)) * w));
    int2 at = int2(pos.xy) * s;
    float3 sum = 0;
    for (int j = 0; j < s; j++) for (int i = 0; i < s; i++)
        sum += pow(max(ColorMap.Load(int3(at + int2(i, j), 0)).rgb, 0), 2.2f);
    return float4(pow(sum / (s * s), 1.0f / 2.2f), 1.0f);
}
technique11 FinalRender { pass Pass0 { PixelShader = compile ps_5_0 Pixel_Shader01(); } }
";
    static object ssMenu; static readonly System.Collections.Generic.List<object> ssItems = new System.Collections.Generic.List<object>();
    static Effect ssFinal, ssFinalGame;
    static DepthStencilBuffer ssDepth;
    static string ssErr;

    static int SsScale() {
      try { foreach (var l in File.ReadAllLines(IniPath())) { var t = l.Trim(); if (t.StartsWith("ss=")) return Math.Max(1, Math.Min(SsMax(), int.Parse(t.Substring(3)))); } } catch { }
      return Math.Min(2, SsMax());
    }
    // the largest scale offered: 4x, less when the window times it passes D3D11's 16384 texels (D3D11_REQ_TEXTURE2D_U_OR_V_DIMENSION)
    static int SsMax() {
      try { var b = GfxDevice().Presenter.BackBuffer; return Math.Max(1, Math.Min(4, 16384 / Math.Max(b.Width, b.Height))); } catch { return 2; }
    }
    static void SsSave(int s) {
      try {
        var keep = File.Exists(IniPath()) ? File.ReadAllLines(IniPath()).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith("ss=")).ToList() : new System.Collections.Generic.List<string>();
        keep.Add("ss=" + s); File.WriteAllText(IniPath(), string.Join("\r\n", keep) + "\r\n");
      } catch { }
    }
    static string SsLabel(int s) { return "Supersampling: " + (s == 1 ? "Off" : s + "x"); }
    static GraphicsDevice GfxDevice() { var g = F(T("A.VYP"), "VP").GetValue(null); return (GraphicsDevice)g.GetType().GetProperty("GraphicsDevice", Any).GetValue(g, null); }
    static void VypCall(string old) { T("A.VYP").GetMethods(Any).First(m => Is(m, old) && m.GetParameters().Length == 0).Invoke(null, null); }

    // the game's Composite01 with FinalRender's pixel shader ours (compiled by the game's own Toolkit compiler)
    static Effect SsBuild(GraphicsDevice dev) {
      var d = EffectData.Load(Path.Combine(dir, "Content", "Shaders", "Composite01.tkb"));
      var res = new EffectCompiler().Compile(SS_FINAL, "R8FinalRender.fx");
      if (res.HasErrors) throw new Exception("compile: " + string.Join(" | ", res.Logger.Messages.Select(m => m.ToString())));
      Func<EffectData, int> pixelOf = e => e.Description.Techniques.First(t => t.Name == "FinalRender").Passes[0].Pipeline.Links[4].Index;
      d.Shaders[pixelOf(d)] = res.EffectData.Shaders[pixelOf(res.EffectData)];
      return new Effect(dev, d);
    }

    // on the game's thread, every 250 ms (as BedsTick): the menu item, then the scale, the depth buffer, the targets
    // and the final pass made to agree with ss=
    static void SsTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;            // no session
      var menu = GfxMenu();
      if (menu != null && !ReferenceEquals(menu, ssMenu)) {
        // a submenu: Off, 2x, 3x, 4x, the one in use checked; above SsMax (the window too large) disabled
        var sub = Activator.CreateInstance(menu.GetType()); Prop(sub, "Header", "Supersampling");
        var mi = menu.GetType().GetProperty("Items").GetValue(menu, null);
        mi.GetType().GetMethods().First(m => m.Name == "Add" && m.GetParameters().Length == 1).Invoke(mi, new[] { sub });
        ssItems.Clear();
        for (int k = 1; k <= 4; k++) { var it = GfxItem(sub, k == 1 ? "Off" : k + "x", SsScale() == k, "SsClick"); Prop(it, "Tag", k.ToString()); Prop(it, "IsEnabled", k <= SsMax()); ssItems.Add(it); }
        ssMenu = menu;
      }
      SsApply();
    }
    static string SsApply() {
      int s = SsScale();
      var dev = GfxDevice(); var pres = dev.Presenter;
      var K = F(T("A.CVP"), "K").GetValue(null); var io = F(K.GetType(), "IO");
      bool remake = false;
      if (Math.Abs((float)io.GetValue(K) - s) > 1e-3) { io.SetValue(K, (float)s); remake = true; }
      // the depth buffer: the back buffer's size times s (the presenter makes a new one of its own on a resize)
      int w = pres.BackBuffer.Width * s, h = pres.BackBuffer.Height * s;
      var ds = pres.DepthStencilBuffer;
      if (ds.Width != w || ds.Height != h) {
        var desc = ds.Description; desc.Width = w; desc.Height = h;
        var next = DepthStencilBuffer.New(dev, desc);
        pres.GetType().GetProperty("DepthStencilBuffer", Any).GetSetMethod(true).Invoke(pres, new object[] { next });
        if (ReferenceEquals(ds, ssDepth)) ds.Dispose();
        ssDepth = next; remake = true;
      }
      var tgt = F(T("A.VYP"), "T").GetValue(null);
      if (tgt != null) {
        var wm = (MemberInfo)tgt.GetType().GetProperty("Width", Any) ?? tgt.GetType().GetField("Width", Any);
        int tw = Convert.ToInt32(wm is PropertyInfo ? ((PropertyInfo)wm).GetValue(tgt, null) : ((FieldInfo)wm).GetValue(tgt));
        if (tw != w) remake = true;
      }
      // the targets anew (VN.KP reads IO) as the game's own settings do: VN.K and VN.C, its next frame then VYP.PG, then
      // CVP.I.L.BV and VYP.LG (RS.cs:2918-2937; the start the same, RS.cs:91-93); PG alone leaves the new targets without
      // LG's set-up (VN.YP): no shadows
      if (remake) { var vn = T("A.VN"); F(vn, "K").SetValue(null, true); F(vn, "C").SetValue(null, true); }
      // the final pass: ours whenever supersampling, the game's at Off
      var kl = F(T("A.VYP"), "KL");
      var cur = kl.GetValue(null) as Effect;
      if (s > 1 && cur != null && !ReferenceEquals(cur, ssFinal)) {
        if (ssFinal == null || !ReferenceEquals(cur, ssFinalGame)) {
          try { ssFinal = SsBuild(dev); ssErr = null; }
          catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != ssErr) Log("Supersampling: " + m); ssErr = m; return "err " + m; }
        }
        ssFinalGame = cur; kl.SetValue(null, ssFinal); VypCall("MG");
      } else if (s == 1 && ssFinalGame != null && ReferenceEquals(cur, ssFinal)) { kl.SetValue(null, ssFinalGame); VypCall("MG"); }
      SsAa(s);
      return "ok supersampling " + (s == 1 ? "off" : s + "x") + ": scene " + w + "x" + h;
    }
    // the game's own anti-aliasing (FXAA / SMAA 1x, CVP.K.VY; VYP.CG, VYP.cs:3040) off while supersampling is on; the
    // setting before kept and given back at
    // Off. (Its SMAA sizes its search by the window, VYP.cs:3000, not the scene.)
    static object ssAaWas;
    static string IniStr(string key) {
      try { foreach (var l in File.ReadAllLines(IniPath())) { var t = l.Trim(); if (t.StartsWith(key + "=")) return t.Substring(key.Length + 1); } } catch { }
      return null;
    }
    static void IniSaveStr(string key, string v) {
      try {
        var keep = File.Exists(IniPath()) ? File.ReadAllLines(IniPath()).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith(key + "=")).ToList() : new System.Collections.Generic.List<string>();
        if (v != null) keep.Add(key + "=" + v);
        File.WriteAllText(IniPath(), string.Join("\r\n", keep) + "\r\n");
      } catch { }
    }
    static void SsAa(int s) {
      var K = F(T("A.CVP"), "K").GetValue(null); var vy = F(K.GetType(), "VY");
      var cur = vy.GetValue(K); var off = Enum.Parse(vy.FieldType, "Off");
      // kept in R8Hook.ini too (ssaa=): the game saves its own settings, so a session ended with supersampling on had lost it
      if (ssAaWas == null) { var w = IniStr("ssaa"); if (w != null) try { ssAaWas = Enum.Parse(vy.FieldType, w); } catch { } }
      if (s > 1) { if (!cur.Equals(off)) { ssAaWas = cur; IniSaveStr("ssaa", cur.ToString()); vy.SetValue(K, off); Log("Supersampling: the game's anti-aliasing " + cur + " off"); } }
      else if (ssAaWas != null) { vy.SetValue(K, ssAaWas); Log("Supersampling off: the game's anti-aliasing " + ssAaWas + " back"); ssAaWas = null; IniSaveStr("ssaa", null); }
    }
    static void SsChecks() { foreach (var it in ssItems) Prop(it, "IsChecked", (string)it.GetType().GetProperty("Tag").GetValue(it, null) == SsScale().ToString()); }
    static void SsClick(object item, object args) {
      try {
        int s = Math.Max(1, Math.Min(SsMax(), int.Parse((string)item.GetType().GetProperty("Tag").GetValue(item, null))));
        SsSave(s); SsChecks();
        Log(SsApply());
      } catch (Exception e) { Log("Supersampling: " + (e.InnerException ?? e).Message); }
    }
    // our options as one submenu of Options > Graphics, "Bart's Highball", after Vignette (OverheadOptionsMenu.xaml; the menu made again with each session, KI.cs:874)
    static object gfxUc, gfxMenu;
    static object GfxMenu() {
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc == null) return null;
      if (ReferenceEquals(uc, gfxUc)) return gfxMenu;
      var vig = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "UseVignette" });
      var parent = vig.GetType().GetProperty("Parent").GetValue(vig, null);
      var items = parent.GetType().GetProperty("Items").GetValue(parent, null);
      var mi = Activator.CreateInstance(vig.GetType());
      Prop(mi, "Header", "Bart's Highball");
      int at = (int)items.GetType().GetMethods().First(m => m.Name == "IndexOf" && m.GetParameters().Length == 1).Invoke(items, new[] { vig });
      items.GetType().GetMethods().First(m => m.Name == "Insert" && m.GetParameters().Length == 2).Invoke(items, new object[] { at + 1, mi });
      gfxUc = uc; gfxMenu = mi;
      Log("Bart's Highball in Options > Graphics");
      return mi;
    }
    // Bart's Highball's visual items: the switches' ballast blend and points, the ground's texture occlusion, the heat, in this order
    static readonly string[] VIS_ORDER = { "Switches: Ballast Blend", "Switches: Points and Guard Rails", "Ground Texture Occlusion", "Heat Shimmer" };
    static object VisItem(object hm, string header, bool on, string click) {
      // in Bart's Highball itself, the three together in VIS_ORDER (after any of them already there that come first)
      var it = GfxItem(hm, header, on, click);
      var items = hm.GetType().GetProperty("Items").GetValue(hm, null);
      var list = ((System.Collections.IEnumerable)items).Cast<object>().ToList();
      Func<object, int> ord = o => { var hp = o.GetType().GetProperty("Header"); return hp == null ? -1 : Array.IndexOf(VIS_ORDER, (hp.GetValue(o, null) as string) ?? ""); };
      int mine = Array.IndexOf(VIS_ORDER, header), at = list.IndexOf(it);
      var before = list.Where(o => o != it && ord(o) >= 0 && ord(o) < mine).ToList(); var after = list.Where(o => o != it && ord(o) > mine).ToList();
      if (before.Count > 0) at = list.IndexOf(before.Last()) + 1; else if (after.Count > 0) at = list.IndexOf(after.First());
      if (at > list.IndexOf(it)) at--;
      items.GetType().GetMethods().First(m => m.Name == "Remove" && m.GetParameters().Length == 1).Invoke(items, new[] { it });
      items.GetType().GetMethods().First(m => m.Name == "Insert" && m.GetParameters().Length == 2).Invoke(items, new object[] { at, it });
      return it;
    }
    // a checkable item in our menu, its click the named handler
    static object GfxItem(object menu, string header, bool on, string click) {
      var mi = Activator.CreateInstance(menu.GetType());
      Prop(mi, "Header", header); Prop(mi, "IsCheckable", true); Prop(mi, "StaysOpenOnClick", true); Prop(mi, "IsChecked", on);
      var ev = mi.GetType().GetEvent("Click");
      ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod(click, BindingFlags.NonPublic | BindingFlags.Static)));
      var items = menu.GetType().GetProperty("Items").GetValue(menu, null);
      items.GetType().GetMethods().First(m => m.Name == "Add" && m.GetParameters().Length == 1).Invoke(items, new[] { mi });
      return mi;
    }
    // Show FPS: the game's own, its Sim Info stats
    // page ("FPS:", ShiftZDisplay.TSA; DrawStats.SimInfo in CVP.H (3.6 TNA.C), toggled by its own key: RS.cs:2367); the item follows
    // the page when the key turns it
    static object fpsMenu, fpsItem;
    static void FpsTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;
      var menu = GfxMenu();
      var c = F(T("A.CVP"), "H"); bool shown = c.GetValue(null).ToString() == "SimInfo";
      // (no item of its own: the game's Sim Info page is Views > In-Game Text > Sim Info)
      if (fpsItem != null && Convert.ToBoolean(fpsItem.GetType().GetProperty("IsChecked").GetValue(fpsItem, null)) != shown) Prop(fpsItem, "IsChecked", shown);
    }
    static void FpsClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        var c = F(T("A.CVP"), "H"); c.SetValue(null, Enum.Parse(c.FieldType, on ? "SimInfo" : "Off"));
      } catch (Exception e) { Log("Show FPS: " + (e.InnerException ?? e).Message); }
    }
    // one loop for ours, in the menu's order
    static void GfxLoop() {
      string last = null;
      while (true) {
        System.Threading.Thread.Sleep(250);
        try {
          if (System.Windows.Forms.Application.OpenForms.Count == 0) continue;
          OnGame(() => { SsTick(); ReliefTick(); GrassTick(); FpsTick(); RailsTick(); HeatTick(); TscxTick(); UiTick(); MenusTick(); return "ok"; }); last = null;
        } catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != last) Log("Bart's Highball: " + m); last = m; }
      }
    }
    static string SsCommand(string[] a) {
      if (a.Length > 1) { int s = a[1] == "off" ? 1 : int.Parse(a[1].TrimEnd('x')); SsSave(Math.Max(1, Math.Min(SsMax(), s))); SsChecks(); }
      return OnGame(SsApply);
    }
  }
}
#endif
