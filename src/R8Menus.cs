// R8Menus.cs: a Views menu in Run8's menu bar (OverheadOptionsMenu's Menu, after Train), and Industries, AI Trains (in
// Sim-Options below Switch List) and MOW (in Train below Crew Avatars); the tag toggles show the game's state. An item
// does what its key does: it presses the game's key
// action (QJP.L: the bindings, LYP.O the action's name, LYP.H set once - the game's handler runs as for the key, as
// r8rd.js press), its shortcut the binding's keys now (LYP.L, as the Keyboard window shows them); a window with no key
// action of its own is opened as the game opens it (KI.MV: shown when not, KI.cs:2556).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace R8Hook {
  public static partial class Hook {
    // [header, "a:<key action>" | "w:<KI window>" | "-" (a separator) | ">" (a submenu of the items up to "<")]
    static readonly string[][] MENU_VIEWS = {
      new[] { "Engineer", "a:EngineerView" }, new[] { "Head Out, Forward", "a:EngineerViewHeadOutFwd" },
      new[] { "Head Out, Rear", "a:EngineerViewHeadOutRev" }, new[] { "End of Train", "a:EOTView" }, new[] { "-", "-" },
      new[] { "Tracking", "a:CameraTracking" }, new[] { "Ground", "a:CameraGround" }, new[] { "Free Fly", "a:CameraFreeFly" },
      new[] { "Dispatcher's Screen", "a:DSScreen" }, new[] { "-", "-" },
      new[] { "Railcar Tags", ">" }, new[] { "Off", "a:CarTags=0" }, new[] { "Unit Number", "a:CarTags=1" }, new[] { "Destination", "a:CarTags=2" },
      new[] { "Train Stats", "a:CarTags=3" }, new[] { "<", "<" }, new[] { "Industry Tags", "a:ToggleIndustryTags" },
      new[] { "Milepost Tags", "a:ToggleMpTags" }, new[] { "Avatar Tags", "a:ToggleAvatarTags" },
      new[] { "In-Game Text", ">" }, new[] { "Off", "a:ShowHUDOff" }, new[] { "Sim Info", "a:ShowHUDSim" },
      new[] { "Driving Data", "a:ShowHUDEngine" }, new[] { "Train Stats", "a:ShowHUDTrain" },
      new[] { "Couplers and Brakes", "a:ShowHUDCouplerBrakes" }, new[] { "Track Info", "a:ShowHUDTrack" }, new[] { "<", "<" },
      new[] { "-", "-" },
      new[] { "View 1", "a:LoadView1" }, new[] { "View 2", "a:LoadView2" }, new[] { "View 3", "a:LoadView3" },
      new[] { "View 4", "a:LoadView4" }, new[] { "View 5", "a:LoadView5" },
      new[] { "Save This View As", ">" }, new[] { "View 1", "a:SaveView1" }, new[] { "View 2", "a:SaveView2" },
      new[] { "View 3", "a:SaveView3" }, new[] { "View 4", "a:SaveView4" }, new[] { "View 5", "a:SaveView5" }, new[] { "<", "<" } };
    // into the game's own menus: [menu, the item to follow (null: at the end),
    // header, "a:<key action>" | "w:<KI window>"]
    static readonly string[][] MENU_INTO = {
      new[] { "Sim-Options", "Switch List", "Industries", "a:IndustryList" }, new[] { "Sim-Options", "Industries", "AI Trains", "a:AITrainsMenu" },
      new[] { "Train", "Crew Avatars", "MOW", "a:MOWWindow" } };

    static object menusUc;
    // a top menu of the game's menu bar by its header (OverheadOptionsMenu's Menu: "Controls", "Sim-Options", ...), or null
    static object MenusTop(string header) {
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      var bar = uc == null ? null : uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "Menu" });
      if (bar == null) return null;
      return ((System.Collections.IEnumerable)bar.GetType().GetProperty("Items").GetValue(bar, null)).Cast<object>()
        .FirstOrDefault(i => i.GetType().GetProperty("Header") != null && ((i.GetType().GetProperty("Header").GetValue(i, null) as string) ?? "").Trim() == header);
    }
    static readonly List<object> menusItems = new List<object>();   // our items, their shortcuts refreshed as a menu opens
    static readonly List<object> menusHooked = new List<object>();  // the game's menus given our SubmenuOpened
    static void MenusTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc == null || ReferenceEquals(uc, menusUc)) return;
      var bar = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "Menu" });
      if (bar == null) return;
      menusUc = uc; menusItems.Clear(); menusHooked.Clear();
      var items = bar.GetType().GetProperty("Items").GetValue(bar, null);
      var list = ((System.Collections.IEnumerable)items).Cast<object>().ToList();
      var train = list.FirstOrDefault(i => ((i.GetType().GetProperty("Header").GetValue(i, null) as string) ?? "").Trim() == "Train");
      int at = train == null ? list.Count : list.IndexOf(train) + 1;
      var miType = list[0].GetType();
      Func<object, string> Hd = i => ((i.GetType().GetProperty("Header").GetValue(i, null) as string) ?? "").Trim();
      Action<object, string> Clicks = (it, tag) => {
        Prop(it, "Tag", tag);
        var ce = it.GetType().GetEvent("Click");
        ce.AddEventHandler(it, Delegate.CreateDelegate(ce.EventHandlerType, typeof(Hook).GetMethod("MenusClick", BindingFlags.NonPublic | BindingFlags.Static)));
        menusItems.Add(it);
      };
      foreach (var e in MENU_INTO) {
        var menu = list.FirstOrDefault(i => miType.IsInstanceOfType(i) && Hd(i) == e[0]);
        if (menu == null) { Log("menus: no menu " + e[0]); continue; }
        var mi = menu.GetType().GetProperty("Items").GetValue(menu, null);
        var subs = ((System.Collections.IEnumerable)mi).Cast<object>().ToList();
        var after = e[1] == null ? null : subs.FirstOrDefault(i => i.GetType().GetProperty("Header") != null && Hd(i) == e[1]);
        if (e[1] != null && after == null) Log("menus: no " + e[1] + " in " + e[0] + ", " + e[2] + " at its end");
        var it = Activator.CreateInstance(miType); Prop(it, "Header", e[2]); Clicks(it, e[3]);
        int pos = after == null ? subs.Count : subs.IndexOf(after) + 1;
        mi.GetType().GetMethods().First(m => m.Name == "Insert" && m.GetParameters().Length == 2).Invoke(mi, new object[] { pos, it });
        var ev2 = menu.GetType().GetEvent("SubmenuOpened");
        if (ev2 != null && !menusHooked.Contains(menu)) { ev2.AddEventHandler(menu, Delegate.CreateDelegate(ev2.EventHandlerType, typeof(Hook).GetMethod("MenusOpened", BindingFlags.NonPublic | BindingFlags.Static))); menusHooked.Add(menu); }
      }
      // About > View Change-Log opens the game's PDF (OverheadOptionsMenu.cs:3949, UserGuide/V3 ChangeLog.pdf) in its own
      // window: said in the label
      var about = list.FirstOrDefault(i => miType.IsInstanceOfType(i) && Hd(i) == "About");
      if (about != null) foreach (var i in ((System.Collections.IEnumerable)about.GetType().GetProperty("Items").GetValue(about, null)).Cast<object>())
        if (i.GetType().GetProperty("Header") != null && Hd(i) == "View Change-Log") Prop(i, "Header", "View Change-Log (opens in new window)");
      foreach (var top in new[] { Tuple.Create("Views", MENU_VIEWS) }) {
        var head = Activator.CreateInstance(miType); Prop(head, "Header", top.Item1 + "   ");   // padded as the game's ("Sim-Options   ")
        var ev = head.GetType().GetEvent("SubmenuOpened");
        if (ev != null) ev.AddEventHandler(head, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("MenusOpened", BindingFlags.NonPublic | BindingFlags.Static)));
        object into = head;
        foreach (var e in top.Item2) {
          if (e[1] == "<") { into = head; continue; }
          object it = e[1] == "-" ? Activator.CreateInstance(miType.Assembly.GetType("Noesis.Separator")) : Activator.CreateInstance(miType);
          if (e[1] != "-") { Prop(it, "Header", e[0]); }
          if (e[1].StartsWith("a:") || e[1].StartsWith("w:")) Clicks(it, e[1]);
          var to = into.GetType().GetProperty("Items").GetValue(into, null);
          to.GetType().GetMethods().First(m => m.Name == "Add" && m.GetParameters().Length == 1).Invoke(to, new[] { it });
          if (e[1] == ">") into = it;
        }
        items.GetType().GetMethods().First(m => m.Name == "Insert" && m.GetParameters().Length == 2).Invoke(items, new object[] { at++, head });
      }
      MenusOpened(null, null);
      Log("Views in the menu bar; Industries, AI Trains in Sim-Options; MOW in Train");
    }
    // the binding of a key action (QJP.L, LYP.O its name)
    static object MenusBinding(string action) {
      var l = F(T("A.QJP"), "L").GetValue(null) as System.Collections.IEnumerable;
      if (l == null) return null;
      foreach (var b in l) { if (b == null) continue; var o = F(b.GetType(), "O").GetValue(b) as string; if (o == action) return b; }
      return null;
    }
    // each item's shortcut: its binding's keys now (LYP.L), as the Keyboard window names them
    static void MenusOpened(object sender, object args) {
      foreach (var it in menusItems) {
        var tag = it.GetType().GetProperty("Tag").GetValue(it, null) as string;
        string keys = "";
        if (tag != null && tag.StartsWith("a:")) {
          var b = MenusBinding(tag.Substring(2));
          if (b != null) { var kl = F(b.GetType(), "L").GetValue(b) as System.Collections.IEnumerable; if (kl != null) keys = string.Join(" ", kl.Cast<object>().Select(k => MenusKey(k.ToString()))); }
        }
        Prop(it, "InputGestureText", keys);
        // the tags' state as the game holds it (port_controls.md: ToggleCarTags VYP.O cycles ZF P / L / V / G with
        // "Railcar Tags: Off / Unit Number / Destination / Train Stats"; Industry VYP.G, Milepost VYP.V, Avatar CVP.K.EV)
        try {
          object on = null;
          if (tag != null && tag.StartsWith("a:CarTags=")) { var z = F(T("A.VYP"), "O").GetValue(null); on = z != null && Convert.ToInt32(z) == tag[10] - '0'; }
          if (tag == "a:ToggleIndustryTags") on = F(T("A.VYP"), "G").GetValue(null);
          else if (tag == "a:ToggleMpTags") on = F(T("A.VYP"), "V").GetValue(null);
          else if (tag == "a:ToggleAvatarTags") { var k = F(T("A.CVP"), "K").GetValue(null); if (k != null) on = F(k.GetType(), "EV").GetValue(k); }
          // the in-game text's page (port_controls.md: CVP.H, DrawStats Off / SimInfo / DrivingData / TrainStats /
          // CouplerBrakes / TrackInfo; ShowHUDSim etc. toggle their page)
          var page = new Dictionary<string, string> { { "a:ShowHUDOff", "Off" }, { "a:ShowHUDSim", "SimInfo" }, { "a:ShowHUDEngine", "DrivingData" }, { "a:ShowHUDTrain", "TrainStats" },
            { "a:ShowHUDCouplerBrakes", "CouplerBrakes" }, { "a:ShowHUDTrack", "TrackInfo" } };
          string want; if (tag != null && page.TryGetValue(tag, out want)) {
            var h = F(T("A.CVP"), "H").GetValue(null); string hn = h == null ? "" : h.ToString();
            on = hn == want || (h != null && h.GetType().GetField(hn) != null && Is(h.GetType().GetField(hn), want));
          }
          if (on is bool) { Prop(it, "IsCheckable", true); Prop(it, "IsChecked", (bool)on); }
        } catch (Exception e) { Log("menus: tags state: " + (e.InnerException ?? e).Message); }
      }
    }
    // a key as the game's own menu writes it ("Left-Ctrl F1", OverheadOptionsMenu.xaml): modifiers short, digits bare
    static string MenusKey(string k) {
      foreach (var side in new[] { "Left", "Right" }) {
        if (k == side + "Control") return side + "-Ctrl"; if (k == side + "Shift") return side + "-Shift"; if (k == side + "Alt") return side + "-Alt";
      }
      if (k.Length == 2 && k[0] == 'D' && char.IsDigit(k[1])) return k.Substring(1);
      return k == "Down" ? "Dn" : k;
    }
    // an item's effect at once, as the game's key handler does it: a pressed key action waits while a menu blocks the
    // game's input (RS.ZP runs its actions only when !KI.DoesAMenuHaveKeyboardFocus && !KI.IsMenuOpenThatShouldPreventHandleInput,
    // KI.cs:1254-1321: the menu bar under the mouse), so the menu's items changed nothing until the mouse left it
    static bool MenusDirect(string action) {
      Type vyp = T("A.VYP"), cvp = T("A.CVP"); var K = F(cvp, "K").GetValue(null);
      Action<string> say = text => {                                     // CVP.T.PDP(text, CVP.K.FV), as the handlers
        var mw = F(cvp, "T").GetValue(null); var col = F(K.GetType(), "FV").GetValue(K);
        var m = mw.GetType().GetMethods(Any).FirstOrDefault(x => Is(x, "PDP") && x.GetParameters().Length == 2 && x.GetParameters()[0].ParameterType == typeof(string) && x.GetParameters()[1].ParameterType.IsInstanceOfType(col));
        if (m != null) m.Invoke(mw, new[] { text, col }); };
      Func<FieldInfo, object, bool> flip = (f, o) => { bool v = !(bool)f.GetValue(o); f.SetValue(o, v); return v; };
      switch (action) {
        case "CarTags=0": case "CarTags=1": case "CarTags=2": case "CarTags=3": {   // one mode picked (ZF P, L, V, G: RS.cs:1880-1910)
          var f = F(vyp, "O"); int v = action[8] - '0'; f.SetValue(null, Enum.ToObject(f.FieldType, v));
          say("Railcar Tags: " + new[] { "Off", "Unit Number", "Destination", "Train Stats" }[v]); return true; }
        case "ToggleCarTags": {                                          // RS.cs:1880-1910: ZF P, L, V, G in turn
          var f = F(vyp, "O"); int v = (Convert.ToInt32(f.GetValue(null)) + 1) % 4; f.SetValue(null, Enum.ToObject(f.FieldType, v));
          say("Railcar Tags: " + new[] { "Off", "Unit Number", "Destination", "Train Stats" }[v]); return true; }
        case "ToggleAvatarTags": say("Avatar Tags " + (flip(F(K.GetType(), "EV"), K) ? "On." : "Off.")); return true;          // RS.cs:1922-1944
        case "ToggleMpTags": say("Milepost Tags " + (flip(F(vyp, "V"), null) ? "On." : "Off.")); return true;                  // RS.cs:1955-1958
        case "ToggleIndustryTags": say("Industry Tags " + (flip(F(vyp, "G"), null) ? "On." : "Off.")); return true;          // RS.cs:1960-1982
      }
      // the in-game text's pages (RS.cs:2355-2420: a page's key shows it, again turns it off)
      var pages = new Dictionary<string, string> { { "ShowHUDOff", "Off" }, { "ShowHUDSim", "SimInfo" }, { "ShowHUDEngine", "DrivingData" }, { "ShowHUDTrain", "TrainStats" },
        { "ShowHUDCouplerBrakes", "CouplerBrakes" }, { "ShowHUDTrack", "TrackInfo" } };
      string page; if (pages.TryGetValue(action, out page)) {
        var h = F(cvp, "H"); h.SetValue(null, Enum.Parse(h.FieldType, h.GetValue(null).ToString() == page ? "Off" : page)); return true; }
      return MenusView(action, say);
    }
    // the views, as their key handlers (RS.cs): the camera GA is CVP.I.L
    static float[] MenusV3(object v) { var t = v.GetType(); return new[] { (float)t.GetField("X").GetValue(v), (float)t.GetField("Y").GetValue(v), (float)t.GetField("Z").GetValue(v) }; }
    static object MenusV3(Type t, float[] a) { return Activator.CreateInstance(t, a[0], a[1], a[2]); }
    static bool MenusView(string action, Action<string> say) {
      Type cvp = T("A.CVP"), jdp = T("A.JDP"); var I = F(cvp, "I").GetValue(null); var L = F(I.GetType(), "L").GetValue(I); var lt = L.GetType();
      Func<string, int, MethodInfo> M = (n, k) => lt.GetMethods(Any).First(m => Is(m, n) && m.GetParameters().Length == k && !m.IsStatic);
      Func<string, FieldInfo> LF = n => F(lt, n);
      int view;
      if (action.StartsWith("LoadView") && int.TryParse(action.Substring(8), out view)) {               // RS.cs:2739-2750: UE.V(n)
        T("A.UE").GetMethods(Any).First(m => Is(m, "V") && m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int)).Invoke(null, new object[] { view }); return true; }
      if (action.StartsWith("SaveView") && int.TryParse(action.Substring(8), out view)) {               // RS.cs:2726-2738: UE.L(n)
        T("A.UE").GetMethods(Any).First(m => Is(m, "L") && m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int)).Invoke(null, new object[] { view }); return true; }
      bool busy = (bool)F(I.GetType(), "I").GetValue(I);                                               // CVP.I.I: the views refused
      switch (action) {
        case "CameraGround": M("JV", 0).Invoke(L, null); return true;                                     // RS.cs:2571
        case "CameraFreeFly": M("ZV", 0).Invoke(L, null); return true;                                    // RS.cs:2274
        case "DSScreen": { var ki = T("A.KI"); ki.GetMethods(Any).First(m => Is(m, "NV") && m.IsStatic && m.GetParameters().Length == 0).Invoke(null, null); return true; }   // KI.cs:1500
        case "EngineerView": {                                                                             // RS.cs:2044: JDP.XP(null, true, ME.O)
          if (busy) return true; Type xcp = T("A.XCP"), me = T("A.ME");
          jdp.GetMethods(Any).First(m => Is(m, "XP") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { xcp, typeof(bool), me }))
            .Invoke(null, new object[] { null, true, EnumNew(me, "O") }); return true; }
        case "EngineerViewHeadOutFwd": case "EngineerViewHeadOutRev": {                                   // RS.cs:1998-2043, the hook's headout
          var ap = lt.GetProperty("CurrentAttachPoint", Any).GetValue(L, null); if (LF("WL").GetValue(L) == null || ap == null) return true;
          LF("SP").SetValue(L, F(ap.GetType(), "G").GetValue(ap));
          lt.GetMethods(Any).First(m => Is(m, action.EndsWith("Rev") ? "PV" : "WV") && m.GetParameters().Length == 0 && m.ReturnType == typeof(void)).Invoke(L, null); return true; }
        case "CameraTracking": {                                                                           // RS.cs:1760-1812
          var xcpo = LF("WL").GetValue(L) ?? LF("LL").GetValue(L);
          var x = xcpo == null ? null : xcpo.GetType();
          if (xcpo != null && (float)F(x, "AO").GetValue(xcpo) < 500f) {
            var jF = LF("J"); var j = jF.GetValue(L); LF("LL").SetValue(L, xcpo);
            var gz0 = ((System.Collections.IEnumerable)F(x, "GZ").GetValue(xcpo)).Cast<object>().First(); var fp = F(gz0.GetType(), "FP").GetValue(gz0);
            if (j.ToString() == "Grounded") {
              float side = new Random().Next(0, 100) > 50 ? 5f : -5f; var dF = LF("D"); var d = MenusV3(dF.GetValue(L));
              var fw = MenusV3(fp.GetType().GetProperty("Forward").GetValue(fp, null)); var rt = MenusV3(fp.GetType().GetProperty("Right").GetValue(fp, null));
              for (int k = 0; k < 3; k++) d[k] += fw[k] * 65f + rt[k] * side;
              dF.SetValue(L, MenusV3(dF.FieldType, d));
            }
            jF.SetValue(L, Enum.ToObject(jF.FieldType, LF("WL").GetValue(L) == null ? 0 : 1));
            var jn = jF.GetValue(L);
            if (!jn.Equals(j)) { var mw = F(cvp, "T").GetValue(null); var pd = mw.GetType().GetMethods(Any).FirstOrDefault(m => Is(m, "PDP") && m.GetParameters().Length >= 1 && m.GetParameters()[0].ParameterType == typeof(string) && m.GetParameters().Skip(1).All(q => q.HasDefaultValue));
              if (pd != null) pd.Invoke(mw, new object[] { "Camera Tracking Mode: " + jn }.Concat(pd.GetParameters().Skip(1).Select(q => q.DefaultValue)).ToArray()); }
            LF("DP").SetValue(L, jn.ToString() == "Orbiting"); LF("XP").SetValue(L, true); LF("WL").SetValue(L, null);
          } else { LF("XP").SetValue(L, false); LF("DP").SetValue(L, false); }
          return true; }
        case "EOTView": {                                                                                  // RS.cs:2057-2208: to the train's far open end
          if (busy) return true;
          try {
            var lp = F(jdp, "LP").GetValue(null); if (lp == null) return true;
            var ends = new List<object>();
            foreach (var car in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp)) {
              if (car == null) continue; var yz = ((System.Collections.IEnumerable)F(car.GetType(), "YZ").GetValue(car)).Cast<object>().ToArray();
              foreach (var c in yz.Take(2)) if (!(bool)F(c.GetType(), "T").GetValue(c)) ends.Add(c); }
            var dist = T("A.XVP").GetMethods(Any).FirstOrDefault(m => Is(m, "D") && m.IsStatic && m.GetParameters().Length == 2 && ends.Count > 0 && m.GetParameters()[0].ParameterType.IsInstanceOfType(ends[0]) && m.GetParameters()[1].ParameterType.IsInstanceOfType(L));
            object far = null; float best = 0;
            foreach (var c in ends) { float dd = (float)dist.Invoke(null, new[] { c, L }); if (dd > best) { best = dd; far = c; } }
            if (far == null) return true;
            var owner = F(far.GetType(), "I").GetValue(far); var g0 = ((System.Collections.IEnumerable)F(owner.GetType(), "GZ").GetValue(owner)).Cast<object>().First(); var fp = F(g0.GetType(), "FP").GetValue(g0);
            Func<string, float[]> dir = n => MenusV3(fp.GetType().GetProperty(n).GetValue(fp, null));
            LF("XP").SetValue(L, false); LF("LL").SetValue(L, null); LF("WL").SetValue(L, null); LF("DP").SetValue(L, false);
            lt.GetProperty("TileXZ", Any).SetValue(L, F(g0.GetType(), "I").GetValue(g0), null);
            var box = F(far.GetType(), "D").GetValue(far); var dF = LF("D"); var d = MenusV3(box.GetType().GetProperty("Center").GetValue(box, null));
            bool back = (float)F(far.GetType(), "F").GetValue(far) < 0f;
            var a = dir(back ? "Backward" : "Forward"); var b = dir(back ? "Left" : "Right");
            for (int k = 0; k < 3; k++) d[k] += a[k] * 2f + b[k] * 2f;
            dF.SetValue(L, MenusV3(dF.FieldType, d));
            var look = dir(back ? "Forward" : "Backward");
            lt.GetMethods(Any).First(m => Is(m, "AL") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == dF.FieldType).Invoke(L, new[] { MenusV3(dF.FieldType, look) });
          } catch { say("Dog-Gonnit: Couldn't move to EndOfTrain View"); }
          return true; }
      }
      return false;
    }
    static void MenusClick(object item, object args) {
      try {
        var tag = item.GetType().GetProperty("Tag").GetValue(item, null) as string;
        if (tag == null) return;
        if (tag.StartsWith("a:") && MenusDirect(tag.Substring(2))) { MenusOpened(null, null); return; }
        if (tag.StartsWith("a:")) {
          var b = MenusBinding(tag.Substring(2));
          if (b == null) { Log("menus: no key action " + tag.Substring(2)); return; }
          F(b.GetType(), "H").SetValue(b, true);
        } else {
          var ki = T("A.KI");
          var win = ki.GetProperties(Any).First(p => Is(p, tag.Substring(2))).GetValue(null, null);
          var mv = ki.GetMethods(Any).First(m => Is(m, "MV") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsAssignableFrom(win.GetType()));
          mv.Invoke(null, new[] { win });
        }
      } catch (Exception e) { Log("menus: " + (e.InnerException ?? e).Message); }
    }
  }
}
