// R8Grass.cs: the port's ground in the game, with Options > Graphics > Bart's Highball > Visual Improvements > Ground
// Texture Occlusion (R8Hook.ini relief=): the weight map's smooth blend and the ground's relief. The grass's strands,
// their Grass item, Grass Settings dialog and the grass textures' marked copies are out; the code below that served them (GrassMark, GrassSettings, the wind) is left unused. R8Grass.hlsl (embedded in the dll: no file beside the game) is the port's
// R8_GROUND_GLSL on the game's own terrain shader: the weight map's smooth blend, the grass's relief and its strands in
// the wind, with the Tune values of app/run8settings.json.
// - The near tiles draw with TerrainRender's technique 0 (VYP.ZL; QNP.QL, QNP.cs:1992-1999: Texture0..4 the tile's
//   XNP.Q, H, I, WP, PP, its weight map XNP.KP); its vertex shader (#0) is shared with technique 1 (the distant
//   tiles), so technique 0 gets a copy of ours (the game's own, transcribed, the position handed on); its pixel shader
//   (#1) ours. QNP caches the effect's parameters once (QNP.QL(Effect), gated by QNP.WP): WP cleared after a swap.
// - Which textures are grass (the port's R8_GROUND_VEG: grass, kudzu, chaparral, by the texture's name in the game's
//   cache): those given a copy whose alpha is 0.5 (the shader reads it; the game's terrain never reads alpha).
// - Cheaper than the port's Tune (measured at 2x supersampling, Barstow yard: off 119 fps, the port's 55): a blade's
//   foot by one plain read (71), the strands out to 120 m, the plain texture past (91); the march's steps cost nothing.
// - The wind from the weather, as the port's r8GroundWindTick (GrassWindWant).
#if GFX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using SharpDX.Toolkit.Graphics;

namespace R8Hook {
  public static partial class Hook {
    const string GRASS_MARK = @"
Texture2D Src;
float4 R8MarkPS(float2 uv : TEXCOORD, float4 pos : SV_Position) : SV_Target0 { return float4(Src.Load(int3(int2(pos.xy), 0)).rgb, 0.5); }
technique11 R8Mark { pass Pass0 { PixelShader = compile ps_5_0 R8MarkPS(); } }
";
    static readonly Regex GRASS_VEG = new Regex("grass|kudzu|chaparral", RegexOptions.IgnoreCase);   // R8_GROUND_VEG
    // textures named for grass that are not (jwg_kindaGreenGrass is stones); more by R8Hook.ini grass.skip=name,name
    static readonly string[] GRASS_SKIP = { "jwg_kindaGreenGrass" };
    static bool GrassSkip(string name) {
      if (GRASS_SKIP.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase))) return true;
      try { foreach (var l in File.ReadAllLines(IniPath())) if (l.Trim().StartsWith("grass.skip=")) return l.Trim().Substring(11).Split(',').Any(n => string.Equals(n.Trim(), name, StringComparison.OrdinalIgnoreCase)); } catch { }
      return false;
    }
    static readonly float[] GRASS_TILE = { 844.3211f, 1026.0822f };                                    // R8_TILE
    static object grassMenu, grassItem;
    static Effect grassFx, grassFxGame, grassMarkFx;
    static readonly Dictionary<object, Texture2D> grassTex = new Dictionary<object, Texture2D>();
    // a tile -> its five textures as the game gave them, held weakly (a tile the game drops goes with it); never cleared,
    // so off puts every loaded tile's back
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object[]> grassGave = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object[]>();
    static string grassErr;
    static float grassTravel;
    static DateTime grassAt = DateTime.Now;

    static float grassMs = 1.5f, grassWant = 1.5f;
    static DateTime grassWxAt = DateTime.MinValue;
    static float GrassWindWant() {
      var st = Stations().OrderBy(StationDist).FirstOrDefault();
      if (st == null) return 1.5f;
      var day = ((Array)F(st.GetType(), "V").GetValue(st)).GetValue(Today());
      float cong = Math.Max(Convert.ToSingle(F(day.GetType(), "O").GetValue(day)), Convert.ToSingle(F(day.GetType(), "K").GetValue(day)));
      var cam = Camera(); var ep = F(cam.GetType(), "EP").GetValue(cam);   // the port's R8WX.EP: the camera's GA.EP, filled by FZP.LP each frame (GA.cs:1486; FZP.cs:259-260)
      float rain = ep == null ? 0 : Convert.ToSingle(F(ep.GetType(), "R").GetValue(ep));
      var cb = F(st.GetType(), "O").GetValue(st);
      float storm = cb == null ? 0 : Convert.ToSingle(F(cb.GetType(), "P").GetValue(cb));
      return 1.5f + 3 * cong + 6 * Math.Min(1, rain) + 10 * storm;
    }
    static string GrassSource() {
      var dev8 = Path.Combine(dir, "R8Hook", "grass.hlsl");             // a working copy, when there (grass reload)
      if (File.Exists(dev8)) return File.ReadAllText(dev8);
      using (var s = typeof(Hook).Assembly.GetManifestResourceStream("R8Grass.hlsl")) using (var r = new StreamReader(s)) return r.ReadToEnd();
    }
    static Effect GrassBuild(GraphicsDevice dev) {
      var d = EffectData.Load(Path.Combine(dir, "Content", "Shaders", "TerrainRender.tkb"));
      var ours = GfxCompile(GrassSource(), "R8Grass.fx");
      var op = ours.Description.Techniques.First(t => t.Name == "R8Ground").Passes[0].Pipeline;
      var gp = d.Description.Techniques.First(t => t.Name == "GBufferRenderNoTessellation").Passes[0].Pipeline;
      d.Shaders.Add(ours.Shaders[op.Links[0].Index]);
      gp.Links[0] = new EffectData.ShaderLink { Index = d.Shaders.Count - 1 };
      d.Shaders[gp.Links[4].Index] = ours.Shaders[op.Links[4].Index];
      return new Effect(dev, d);
    }
    // a grass texture's copy, its alpha 0.5; null for any other
    static Texture2D GrassMark(GraphicsDevice dev, Texture2D src) {
      var name = ReliefName(src);
      if (name == null || !GRASS_VEG.IsMatch(name) || GrassSkip(name)) return null;
      if (grassMarkFx == null) grassMarkFx = new Effect(dev, GfxCompile(GRASS_MARK, "R8Mark.fx"));
      var srgb = src.Description.Format.ToString().Contains("SRgb");
      var fmt = srgb ? PixelFormat.R8G8B8A8.UNormSRgb : PixelFormat.R8G8B8A8.UNorm;
      var rt = RenderTarget2D.New(dev, src.Width, src.Height, MipMapCount.Auto, fmt);
      grassMarkFx.Parameters["Src"].SetResource(src);
      dev.SetBlendState(dev.BlendStates.Opaque); dev.SetDepthStencilState(dev.DepthStencilStates.None); dev.SetRasterizerState(dev.RasterizerStates.CullNone);
      dev.SetRenderTargets(rt);
      dev.SetViewport(0, 0, src.Width, src.Height);
      grassMarkFx.CurrentTechnique = grassMarkFx.Techniques[0];
      dev.Quad.Draw(grassMarkFx, true);
      dev.SetRenderTargets(dev.BackBuffer);
      ((SharpDX.Direct3D11.DeviceContext)dev).GenerateMips(rt);
      var tex = Texture2D.New(dev, src.Width, src.Height, MipMapCount.Auto, fmt);
      dev.Copy(rt, tex);
      rt.Dispose();
      Log("Grass: " + name + " marked");
      return tex;
    }
    static void GrassSet(Effect fx, string n, float x, float y, float z, float w) { var p = fx.Parameters[n]; if (p != null) p.SetValue(new SharpDX.Vector4(x, y, z, w)); }
    static string GrassApply() {
      // with the beds' and roads' relief; the strands are out
      bool on = IniOn("relief");
      var dev = GfxDevice();
      var zl = F(T("A.VYP"), "ZL");
      var cur = zl.GetValue(null) as Effect;
      bool swapped = false;
      if (on && cur != null && !ReferenceEquals(cur, grassFx)) {
        if (grassFx == null || !ReferenceEquals(cur, grassFxGame)) {
          try { grassFx = GrassBuild(dev); grassErr = null; }
          catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != grassErr) Log("Grass: " + m); grassErr = m; return "err " + m; }
        }
        grassFxGame = cur; zl.SetValue(null, grassFx); swapped = true;
      } else if (!on && grassFxGame != null && ReferenceEquals(cur, grassFx)) { zl.SetValue(null, grassFxGame); swapped = true; }
      if (swapped) F(T("A.QNP"), "WP").SetValue(null, false);          // QNP.QL(Effect) caches the parameters again
      if (grassFx != null) {
        var fx = grassFx;
        // the Tune values: Smooth blend sharp 2, breakup 0.1, scale 2, along 1.5; relief Occlusion 2.5 cm, grass 5 cm;
        // strands 11 cm long, 14 cm apart, 64 steps, width 0.1, root 0.6, tip 1.35, ground 0.5, shortest 0.45, 5 levels,
        // 250 m; jitter 1, shade spread 0.3, depth jitter 1; lean patch 30 cm, 4 rows, 15 degrees; edge 0.25..0.6;
        // wind from 250 degrees, gain 0.06, gusts 0.6 over 6 m, sheen 0.8
        GrassSet(fx, "groundBlend", 1, IniNum("grass.blendsharp", 2), IniNum("grass.blendbreak", 0.1f), 2);
        GrassSet(fx, "groundPom", 2, IniNum("reliefdepth", RELIEF_DEPTH * 100) / 100, 0, RELIEF_REACH);   // the ballast's depth and reach
        GrassSet(fx, "grassU", 0, 0, 0, 32);
        GrassSet(fx, "grassS", 0, 0.11f, 0.14f, 64);                     // no strands
        GrassSet(fx, "grassS2", IniNum("grass.width", 0.1f), IniNum("grass.root", 0.6f), IniNum("grass.tip", 1.35f), IniNum("grass.ground", 0.5f));
        GrassSet(fx, "grassS3", IniNum("grass.shortest", 0.45f), IniNum("grass.bias", 0), IniNum("grass.levels", 5), IniNum("grass.reach", 120));
        GrassSet(fx, "grassL", IniNum("grass.lodstart", 40), IniNum("grass.farsteps", 8), 0, 0);                        // reach 120 m, not 250 (2x supersampling: 55 -> 91 fps with the plain foot)
        GrassSet(fx, "grassS4", 1, IniNum("grass.widthspread", 0), IniNum("grass.shadespread", 0.3f), 1);
        GrassSet(fx, "grassS5", IniNum("grass.leanpatch", 30) / 100, IniNum("grass.rows", 4), 0, (float)Math.Tan(IniNum("grass.lean", 15) * Math.PI / 180));
        GrassSet(fx, "grassS6", IniNum("grass.edgestart", 0.25f), Math.Max(IniNum("grass.edgestart", 0.25f) + 0.01f, IniNum("grass.edgefull", 0.6f)), 1.5f, 0);
        var now = DateTime.Now; float dt = Math.Min(0.25f, (float)(now - grassAt).TotalSeconds); grassAt = now;
        // the wind as the port's r8GroundWindTick: 1.5 m/s + 3 x the cumulus (the nearest station's day: congestus or
        // mediocris at most, KZP.O / K) + 6 x the rain falling (GA.EP.R) + 10 x its thunderstorm now (the station's
        // cumulonimbus, ZTP.O's P); eased 0.3 m/s a second; read once a second
        if ((now - grassWxAt).TotalSeconds > 1) { grassWxAt = now; try { grassWant = GrassWindWant(); } catch (Exception e) { if (e.Message != grassErr) Log("Grass wind: " + e.Message); } }
        grassMs += Math.Sign(grassWant - grassMs) * Math.Min(Math.Abs(grassWant - grassMs), 0.3f * dt);
        float ms = grassMs;
        grassTravel = (grassTravel + dt * ms * 0.8f) % 100000f;           // the gusts travel at 0.8 x the wind (r8GroundWindTick)
        double a = 250 * Math.PI / 180;
        GrassSet(fx, "grassW", (float)Math.Cos(a), (float)Math.Sin(a), Math.Min(1.2f, IniNum("grass.wind", 0.06f) * ms), grassTravel);
        GrassSet(fx, "grassW2", IniNum("grass.gust", 0.6f), Math.Max(0.5f, IniNum("grass.gustlength", 6)), IniNum("grass.sheen", 0.8f), IniNum("grass.plainfoot", 1));                         // a blade's foot by a plain read (Tune's Strand foot read; 55 -> 71 fps)
        // a pixel's size per m of distance: 2 tan(fov / 2) / the G-buffer's height (czm_metersPerPixel)
        var cam = Camera(); float fov = Convert.ToSingle(cam.GetType().GetProperty("FOVDeg", Any).GetValue(cam, null));
        var tgt = F(T("A.VYP"), "T").GetValue(null);
        var hm = (MemberInfo)tgt.GetType().GetProperty("Height", Any) ?? tgt.GetType().GetField("Height", Any);
        int h = Convert.ToInt32(hm is PropertyInfo ? ((PropertyInfo)hm).GetValue(tgt, null) : ((FieldInfo)hm).GetValue(tgt));
        GrassSet(fx, "r8View", (float)(2 * Math.Tan(fov * Math.PI / 360) / Math.Max(h, 1)), GRASS_TILE[0], GRASS_TILE[1], 0);
      }
      int given = 0;
      return "ok ground relief " + (on ? "on" : "off");
    }
    static void GrassTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;
      GrassApply();                                                      // no menu item: Ballast, Road and Ground Relief switches it
    }

    // Grass Settings: a WinForms tool window owned by the game's (VYP.L.OP): the game's own movable menus (JMP<P>) take a
    // type of the game's (FYP), not ours. Each slider saved to R8Hook.ini at once, read by GrassApply every tick. The
    // port's Tune names and ranges (run8tune.js)
    static readonly object[][] GRASS_SET = {
      new object[] { "grass.length", "Blade length (cm)", 3f, 30f, 11f }, new object[] { "grass.spacing", "Blade spacing (cm)", 5f, 40f, 14f },
      new object[] { "grass.width", "Blade width (share of spacing)", 0.05f, 0.5f, 0.1f }, new object[] { "grass.shortest", "Shortest blade (share)", 0.1f, 1f, 0.45f },
      new object[] { "grass.rows", "Density (rows per spacing)", 1f, 8f, 4f }, new object[] { "grass.reach", "Reach (m)", 30f, 500f, 120f },
      new object[] { "grass.levels", "Detail levels", 1f, 8f, 5f }, new object[] { "grass.bias", "Detail bias (coarser sooner)", 0f, 3f, 0f },
      new object[] { "grass.lodstart", "LOD start (m)", 5f, 300f, 40f }, new object[] { "grass.farsteps", "March steps at the reach", 1f, 64f, 8f }, new object[] { "grass.depth", "Relief depth (cm)", 0f, 10f, 5f },
      new object[] { "grass.root", "Root shade", 0.2f, 1.2f, 0.6f }, new object[] { "grass.tip", "Tip shade", 0.8f, 2f, 1.35f },
      new object[] { "grass.ground", "Ground between blades", 0.2f, 1.2f, 0.5f }, new object[] { "grass.shadespread", "Shade spread", 0f, 1f, 0.3f },
      new object[] { "grass.widthspread", "Width spread", 0f, 1f, 0f }, new object[] { "grass.lean", "Lean (degrees)", 0f, 45f, 15f },
      new object[] { "grass.leanpatch", "Lean patch (cm)", 5f, 200f, 30f }, new object[] { "grass.wind", "Wind (0: off)", 0f, 0.2f, 0.06f },
      new object[] { "grass.gust", "Gusts", 0f, 1f, 0.6f }, new object[] { "grass.gustlength", "Gust length (m)", 0.5f, 20f, 6f },
      new object[] { "grass.sheen", "Sheen of bent blades", 0f, 2f, 0.8f }, new object[] { "grass.edgestart", "Blades start at grass share", 0f, 1f, 0.25f },
      new object[] { "grass.edgefull", "Blades full at grass share", 0f, 1f, 0.6f }, new object[] { "grass.blendsharp", "Ground blend sharpness", 0.5f, 4f, 2f },
      new object[] { "grass.blendbreak", "Ground blend breakup", 0f, 1f, 0.1f } };
    static System.Windows.Forms.Form grassForm;
    static void GrassSettings(object menu) {
      var mi = Activator.CreateInstance(menu.GetType());
      Prop(mi, "Header", "Grass Settings...");
      var ev = mi.GetType().GetEvent("Click");
      ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("GrassSettingsClick", BindingFlags.NonPublic | BindingFlags.Static)));
      var items = menu.GetType().GetProperty("Items").GetValue(menu, null);
      items.GetType().GetMethods().First(m => m.Name == "Add" && m.GetParameters().Length == 1).Invoke(items, new[] { mi });
    }
    static void GrassSettingsClick(object item, object args) {
      try {
        if (grassForm != null && !grassForm.IsDisposed) { grassForm.Show(); grassForm.Activate(); return; }
        var vyp = F(T("A.VYP"), "L").GetValue(null);
        var owner = (System.Windows.Forms.Form)F(vyp.GetType(), "OP").GetValue(vyp);
        System.Drawing.Color bg = System.Drawing.Color.FromArgb(24, 26, 28), fg = System.Drawing.Color.FromArgb(220, 222, 224), dim = System.Drawing.Color.FromArgb(150, 154, 158);
        var f = new System.Windows.Forms.Form { Text = "Grass Settings", FormBorderStyle = System.Windows.Forms.FormBorderStyle.SizableToolWindow, ShowInTaskbar = false,
          BackColor = bg, ForeColor = fg, Font = new System.Drawing.Font("Segoe UI", 9f), StartPosition = System.Windows.Forms.FormStartPosition.Manual,
          Width = 520, Height = 40 + 30 * (GRASS_SET.Length + 2), AutoScroll = true };
        f.Location = new System.Drawing.Point(owner.Left + 40, owner.Top + 80);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        int y = 10;
        foreach (var g in GRASS_SET) {
          string key = (string)g[0]; float lo = (float)g[2], hi = (float)g[3], v = IniNum(key, (float)g[4]);
          var lab = new System.Windows.Forms.Label { Text = (string)g[1], Left = 12, Top = y + 4, Width = 210, ForeColor = dim };
          var val = new System.Windows.Forms.Label { Text = v.ToString("0.###", inv), Left = 450, Top = y + 4, Width = 50 };
          var tb = new System.Windows.Forms.TrackBar { Left = 222, Top = y, Width = 224, Height = 26, Minimum = 0, Maximum = 1000, TickStyle = System.Windows.Forms.TickStyle.None, AutoSize = false, BackColor = bg,
            Value = (int)Math.Round(Math.Max(0, Math.Min(1, (v - lo) / (hi - lo))) * 1000) };
          tb.Scroll += (o, e) => {
            float x = lo + (hi - lo) * tb.Value / 1000f;
            if (key == "grass.rows" || key == "grass.levels" || key == "grass.farsteps") x = (float)Math.Round(x);
            IniSaveNum(key, x); val.Text = x.ToString("0.###", inv);
          };
          f.Controls.Add(lab); f.Controls.Add(tb); f.Controls.Add(val);
          y += 30;
        }
        var plain = new System.Windows.Forms.CheckBox { Text = "Blade foot by a plain read (faster)", Left = 12, Top = y + 2, Width = 300, ForeColor = fg, Checked = IniNum("grass.plainfoot", 1) > 0.5f };
        plain.CheckedChanged += (o, e) => IniSaveNum("grass.plainfoot", plain.Checked ? 1 : 0);
        var reset = new System.Windows.Forms.Button { Text = "Defaults", Left = 420, Top = y, Width = 80, FlatStyle = System.Windows.Forms.FlatStyle.Flat, ForeColor = fg };
        reset.Click += (o, e) => { foreach (var g in GRASS_SET) IniSaveNum((string)g[0], (float)g[4]); IniSaveNum("grass.plainfoot", 1); f.Close(); grassForm = null; GrassSettingsClick(item, args); };
        f.Controls.Add(plain); f.Controls.Add(reset);
        grassForm = f;
        f.Show(owner);
      } catch (Exception e) { Log("Grass Settings: " + (e.InnerException ?? e).Message); }
    }
    static void GrassClick(object item, object args) {
      try {
        IniSave("grass", Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null)));
        Log("Grass " + GrassApply());
      } catch (Exception e) { Log("Grass: " + (e.InnerException ?? e).Message); }
    }
    static string GrassCommand(string[] a) {
      if (a.Length > 1 && a[1] == "reload") { var g = F(T("A.VYP"), "ZL"); if (grassFxGame != null && ReferenceEquals(g.GetValue(null), grassFx)) g.SetValue(null, grassFxGame); grassFx = null; }
      else if (a.Length > 1) { IniSave("grass", a[1] == "on"); if (grassItem != null) Prop(grassItem, "IsChecked", a[1] == "on"); }
      return OnGame(GrassApply);
    }
  }
}
#endif
