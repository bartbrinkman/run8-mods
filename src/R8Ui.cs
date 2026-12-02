#if GFX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;

namespace R8Hook {
  // Run8's UI in run8js's look (ours; DESIGN.md's tokens, app/run8ui.css). The game's UI is Noesis 2.1 XAML in its exe (RunEight.Content.
  // Menus_Noesis.*, JWG_XamlProvider); at its start KI.JV sets that provider and loads Run8NoesisTheme.xaml as the
  // application resources (KI.cs:838-839, VYP.cs:328), and the session's menus are built later, once, by KI.YV from the
  // loading screen (LoadingScreen.cs:116, KI.cs:850-916). Between the two the hook puts its own provider over the game's:
  // each XAML read through the game's, restyled as text, the theme loaded again - so every menu is built in our style, no
  // file changed. The theme's brushes change in place no further once loaded (Noesis keeps them frozen). The cab's screens (build_run8_screens.py PANELS) and the dispatcher's panel keep the game's look. Our "Run8.js
  // UI Style" (R8Hook.ini uistyle=), at the next session's menus.
  public static partial class Hook {
    static bool uiDone;
    static readonly HashSet<string> UI_KEEP = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
      "ConductorDigitalMPH.xaml", "GE_StarTrekPanel.xaml", "DigitalSpeedo.xaml", "GE_MFD.xaml", "SD70ACE_MFD.xaml", "QuantamCounter.xaml",
      "SpectraRadio.xaml", "AstraSpectraRadio.xaml", "TrainLinkII.xaml", "RitronRadio.xaml", "GE_ATCCTS.xaml", "PTCDisplay.xaml",
      "DispatchScreen.xaml", "DSTrainDataDisplay.xaml" };
    // the theme's brushes by key -> DESIGN.md's tokens (ARGB)
    static readonly Dictionary<string, string> UI_BRUSH = new Dictionary<string, string> {
      { "NormalFgBrush", "#FFE9E6DF" }, { "OverFgBrush", "#FFFFFFFF" }, { "CanvasFgBrush", "#FFE9E6DF" }, { "NormalBdBrush", "#FF4A4C50" },
      { "MenuBgBrush", "#FF161718" }, { "CanvasBgBrush", "#FF161718" }, { "CanvasBgBrush02", "#00000000" }, { "NormalBgBrush", "#00000000" },
      { "NormalGroupBoxBgBrush", "#FF161718" }, { "OverBgBrush", "#FF25262A" }, { "OverBdBrush", "#FF77797D" }, { "PressBgBrush", "#FF2A2B2E" },
      { "PressBdBrush", "#FFE9E6DF" }, { "FocusBdBrush", "#FFE9E6DF" }, { "CheckBgBrush", "#FFE9A23B" }, { "LBOverBgBrush", "#FF1D1E20" },
      { "OverBgListViewBrush", "#FF1D1E20" }, { "PressBgListViewBrush", "#26E9A23B" }, { "TrackBgBrush", "#FF121314" }, { "TrackBdBrush", "#FF3A3C40" },
      { "ComboBoxBgBrush", "#FF121314" }, { "ComboBoxItemBgBrush", "#FF161718" }, { "DisabledFgBrush", "#FF66655F" }, { "DisabledBgBrush", "#FF1D1E20" },
      { "DisabledBdBrush", "#FF2A2C2F" }, { "DisabledTrackBgBrush", "#FF121314" }, { "DisabledCheckBgBrush", "#FF66655F" },
      // the toggles' state fields (#99 red / green): faint tints of remove-red and running-green (DESIGN.md)
      { "NMRedBG", "#1FFF6B5E" }, { "NMGreenBG", "#1F7FD37F" } };
    // named colors the menus set inline that are the game's look, not a meaning: its blue text and lines
    static readonly string[][] UI_INLINE = {
      new[] { "Foreground=\"LightGray\"", "Foreground=\"#FF9C9A94\"" },   // the menus' shortcut column
      // the game drew field names and column heads in its border brush (147 uses): ink-dim, the names' color (DESIGN.md)
      new[] { "Foreground=\"{StaticResource NormalBdBrush}\"", "Foreground=\"#FF9C9A94\"" },
      new[] { "\"OrangeRed\"", "\"#FFFF6B5E\"" },   // what removes (AI Delete, Delete All): remove-red
      new[] { "Background=\"Purple\"", "Background=\"#FF1D1E20\"" },   // the crew avatars' empty frames: raised panel
      // the fuel and air gauges' glass blue fills: dim ink (a level, not a meaning)
      new[] { "Fill=\"#751166FF\"", "Fill=\"#809C9A94\"" }, new[] { "Fill=\"#551166FF\"", "Fill=\"#809C9A94\"" },
      new[] { "\"DeepSkyBlue\"", "\"#FFE9E6DF\"" }, new[] { "\"RoyalBlue\"", "\"#FF9C9A94\"" }, new[] { "\"#CC000055\"", "\"#F5161718\"" } };

    // the game's glass: its buttons' and radio buttons' templates (NGlassButton, NGlassRadioButton: a translucent black
    // border with a blue edge, rounded, a white shine over it, a blue glow on hover) flat as ours (run8ui.css .mini:
    // transparent, a 1 px line, square; the hover a fill; pressed darker), the windows' heads and frames
    static readonly string[][] UI_SHAPE = {
      new[] { "Background=\"#AF000000\" BorderBrush=\"#554169E1\"", "Background=\"#00000000\" BorderBrush=\"#FF4A4C50\"" },
      new[] { "\"#B28DBDFF\"", "\"#FF25262A\"" }, new[] { "\"#008DBDFF\"", "\"#FF25262A\"" },   // the glow: hover-panel
      new[] { "Value=\"#55111111\"", "Value=\"#FF2A2C2F\"" },   // a disabled button keeps a (soft) line
      new[] { "\"#60FFFFFF\"", "\"#00FFFFFF\"" }, new[] { "\"#11FFFFFF\"", "\"#00FFFFFF\"" },
      new[] { "CornerRadius=\"4,4,4,4\"", "CornerRadius=\"0\"" }, new[] { "CornerRadius=\"4,4,0,0\"", "CornerRadius=\"0\"" },
      new[] { "Value=\"#CC000000\"", "Value=\"#FF2A2B2E\"" },
      // the radio buttons' (the windows' tabs) mark: a 2 px line along the foot (run8ui.css: the tabs' underline), not the
      // bar at the left edge; its color the button's text, as the game's
      new[] { "<Border Canvas.Top=\"0\" Width=\"15\" HorizontalAlignment=\"Left\" CornerRadius=\"1\" Grid.RowSpan=\"2\">", "<Border Height=\"2\" VerticalAlignment=\"Bottom\" HorizontalAlignment=\"Stretch\" Grid.RowSpan=\"2\">" },
      new[] { "<Border Width=\"5\" HorizontalAlignment=\"Right\" CornerRadius=\"1\" Name=\"RadioMark\" >", "<Border HorizontalAlignment=\"Stretch\" Name=\"RadioMark\" >" },
      // every glass shine (the white or blue sheen over a button's or tab's top half) gone; the tabs' body ours
      new[] { "x:Name=\"shine\"", "x:Name=\"shine\" Visibility=\"Collapsed\"" },
      new[] { "Background=\"#7F000000\" BorderBrush=\"#FF000000\"", "Background=\"#00000000\" BorderBrush=\"#00000000\"" },
      new[] { "BorderBrush=\"#AA555555\"", "BorderBrush=\"#FF3A3C40\"" },
      new[] { "CornerRadius=\"6,6,0,0\"", "CornerRadius=\"0\"" }, new[] { "CornerRadius=\"5,5,0,0\"", "CornerRadius=\"0\"" },
      // the head see-through as the game's gradient mostly was (tabs share its row), the window's frame our line
      new[] { "\"#203333FF\"", "\"#00000000\"" }, new[] { "\"#BB000000\"", "\"#00000000\"" }, new[] { "\"#303333FF\"", "\"#FF3A3C40\"" },
      // the glass blue line where it stands alone (ToggleButtonTemplate, Run8NoesisTheme.xaml:465: the DPU toggles, disabled
      // or not): the control line; after the glass pair above, which takes it with its fill
      new[] { "BorderBrush=\"#554169E1\"", "BorderBrush=\"#FF4A4C50\"" } };
    // one anatomy (title, then tabs, as NetworkMenu): AITrainMenu and IndustryList put their TabControl at the window's top, under the title; moved down 40 as
    // NetworkMenu's (Canvas.Top 40) and shortened by as much - the window's size is the game's code (KI.cs:884-885:
    // DI(1100, 700) / DI(1320, 740)), so the lists at their foot give the 40 (they scroll). Element: name, top, height.
    static readonly Dictionary<string, string[][]> UI_LAYOUT = new Dictionary<string, string[][]>(StringComparer.OrdinalIgnoreCase) {
      { "AITrainMenu.xaml", new[] { new[] { "MainTabControl", "40", "700" }, new[] { "AITrainsListView", null, "638" } } },
      { "IndustryList.xaml", new[] { new[] { "MainTabControl", "40", "660" }, new[] { "IndustryCarsListView", null, "563" },
        new[] { "AllIndustryConfigData", null, "399" }, new[] { "IndustryConfigDataListView", "414", "201" },
        new[] { "ExportDataButton", "41", null } } },   // Generate Car Report: from the title row to the tab row's right
      { "AISpawnPointsControl.xaml", new[] { new[] { "SpawnPointsListView", null, "599" } } },
      { "AITrainTypesControl.xaml", new[] { new[] { "TrainTypesListView", null, "599" } } },
      { "AIGeneratedOptionsControl.xaml", new[] { new[] { "TrainSymbolsListView", null, "599" }, new[] { "OwnershipGroupBox", null, "599" } } },
      { "AISavedTrainsControl.xaml", new[] { new[] { "SavedTrainsListView", null, "599" } } },
      // the pickers these panels open (698 high, Close at 652): 40 shorter, the list giving it, Close moved up with the foot
      { "AIManifestCarSelectionUI.xaml", new[] { new[] { "BackgroundBorder", null, "658" }, new[] { "CarSelectionListView", null, "566" }, new[] { "CloseButton", "612", null } } },
      { "AINonManifestCarSelectionUI.xaml", new[] { new[] { "BackgroundBorder", null, "658" }, new[] { "CarSelectionListView", null, "566" }, new[] { "CloseButton", "612", null } } },
      { "AILocalFreightSelectionUI.xaml", new[] { new[] { "BackgroundBorder", null, "658" }, new[] { "CarSelectionListView", null, "566" }, new[] { "CloseButton", "612", null } } },
      { "AISavedTrainSelectionUI.xaml", new[] { new[] { "BackgroundBorder", null, "658" }, new[] { "ScenarioListView", null, "608" },
        new[] { "CloseButton", "610", null }, new[] { "UseSelectedButton", "610", null } } },
    };
    // the same for elements with no name: the file, the text as the game has it, ours
    static readonly string[][] UI_LAYOUT_RAW = {
      new[] { "AISavedTrainSelectionUI.xaml", "Width=\"553\" Height=\"614\" Canvas.Top=\"31\"", "Width=\"553\" Height=\"574\" Canvas.Top=\"31\"" },
      // TMU's section heads in Orange (amber's look, not a choice): ink
      new[] { "TMUMenu.xaml", "Foreground=\"Orange\"", "Foreground=\"#FFE9E6DF\"" },
    };
    static string UiLayout(string name, string s) {
      foreach (var r in UI_LAYOUT_RAW) if (string.Equals(r[0], name, StringComparison.OrdinalIgnoreCase)) s = s.Replace(r[1], r[2]);
      string[][] moves; if (!UI_LAYOUT.TryGetValue(name, out moves)) return s;
      foreach (var mv in moves)
        s = Regex.Replace(s, "<[\\w:]+\\s[^>]*\\bName=\"" + mv[0] + "\"[^>]*>", m => {
          var t = m.Value;
          if (mv[1] != null) t = t.Contains("Canvas.Top=\"") ? Regex.Replace(t, "Canvas.Top=\"[0-9.]*\"", "Canvas.Top=\"" + mv[1] + "\"")
            : Regex.Replace(t, "\\bName=\"" + mv[0] + "\"", "$0 Canvas.Top=\"" + mv[1] + "\"");
          if (mv[2] != null) t = Regex.Replace(t, "(\\s)Height=\"[0-9.]*\"", "${1}Height=\"" + mv[2] + "\"");
          return t;
        });
      return s;
    }
    // the layout edits:
    // R8Ui.layout.txt, compiled in - per file, the element found by a text in its tag (outside comments), its attributes
    // set; '*' before the text: every such element
    static List<string[]> uiEdits;
    static List<string[]> UiEdits() {
      if (uiEdits != null) return uiEdits;
      uiEdits = new List<string[]>();
      try {
        using (var st = typeof(Hook).Assembly.GetManifestResourceStream("R8Ui.layout"))
          if (st != null) using (var rd = new StreamReader(st))
            foreach (var l in rd.ReadToEnd().Split('\n').Select(x => x.TrimEnd('\r')))
              if (l.Length > 0 && !l.StartsWith("#")) { var p = l.Split('|'); if (p.Length == 3) uiEdits.Add(p); }
      } catch (Exception e) { Log("UI style: layout edits not read: " + e.Message); }
      return uiEdits;
    }
    static string UiEdit(string name, string s) {
      foreach (var e in UiEdits().Where(x => string.Equals(x[0], name, StringComparison.OrdinalIgnoreCase)))
        s = UiSetAttrs(s, e[1], e[2]);
      return s;
    }
    // the tag(s) holding `match` (outside <!-- -->) given the attributes "A=v;B=w" (replaced, else added)
    static string UiSetAttrs(string s, string match, string attrs) {
      bool all = match.StartsWith("*"); if (all) match = match.Substring(1);
      var comments = Regex.Matches(s, "<!--.*?-->", RegexOptions.Singleline).Cast<Match>().ToList();
      int done = 0;
      // a tag read attribute by attribute: a '>' inside a value (TMU's Content="Place Train >") ends no tag
      var r = Regex.Replace(s, "<[\\w:]+(?:\\s+[^\\s=/>]+\\s*=\\s*\"[^\"]*\")*\\s*/?>", m => {
        if ((done > 0 && !all) || m.Value.IndexOf(match, StringComparison.Ordinal) < 0) return m.Value;
        if (comments.Any(c => m.Index >= c.Index && m.Index < c.Index + c.Length)) return m.Value;
        done++;
        var t = m.Value;
        foreach (var kv in attrs.Split(';').Select(a => a.Split(new[] { '=' }, 2)).Where(a => a.Length == 2)) {
          var re = new Regex("(?<=\\s)" + Regex.Escape(kv[0]) + "=\"[^\"]*\"");
          if (re.IsMatch(t)) t = re.Replace(t, kv[0] + "=\"" + kv[1] + "\"", 1);
          else t = t.EndsWith("/>") ? t.Substring(0, t.Length - 2) + " " + kv[0] + "=\"" + kv[1] + "\"/>" : t.Substring(0, t.Length - 1) + " " + kv[0] + "=\"" + kv[1] + "\">";
        }
        return t;
      });
      if (done == 0) Log("UI style: layout edit found nothing: " + match);
      return r;
    }
    // the title's row: the game's Label sits at the
    // window's top with no padding, aligned Top (the theme's Label style), over a row whose depth each window sets by where
    // its content starts (25-49); the title given that depth (the first sibling 20 or more down, clamped 25-40) and
    // centred in it - buttons at 0 (Notes, Stats, the close X) share the row
    // A window's title row one height in every window: 30, the first content of every window at 29 or
    // below; its buttons 22 high, 4 from the top; the X a 22 square 8 in from the right. A panel inside a window (the AI
    // panels' nav bar: *Control.xaml, the pickers *SelectionUI.xaml) keeps the row its content gives.
    const double UI_TITLE_ROW = 30, UI_TITLE_BTN = 22;
    static string UiTitle(string s, string name) {
      System.Xml.Linq.XDocument d;
      try { d = System.Xml.Linq.XDocument.Parse(s.TrimStart('﻿')); } catch (Exception e) { Log("UI style: title row not read: " + e.Message); return s; }
      var lab = d.Descendants().FirstOrDefault(e => (string)e.Attribute("Name") == "MenuLabel");
      if (lab == null || lab.Parent == null) return s;
      bool window = !(name.EndsWith("Control.xaml", StringComparison.OrdinalIgnoreCase) || name.EndsWith("SelectionUI.xaml", StringComparison.OrdinalIgnoreCase));
      var tops = lab.Parent.Elements().Where(e => e != lab).Select(e => {
        var a = e.Attribute("Canvas.Top"); double v;
        return a != null && double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0;
      }).Where(v => v >= 20).ToList();
      double row = window ? UI_TITLE_ROW : Math.Max(25, Math.Min(40, tops.Count > 0 ? tops.Min() : 40));
      double W; var pw = (string)lab.Parent.Attribute("Width") ?? (string)lab.Attribute("Width");
      if (!double.TryParse(pw, NumberStyles.Float, CultureInfo.InvariantCulture, out W)) W = 0;
      foreach (var b in lab.Parent.Elements().Where(e => e.Name.LocalName == "Button" || e.Name.LocalName == "ToggleButton").ToList()) {
        double top, h;
        if (!double.TryParse((string)b.Attribute("Canvas.Top") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out top) || top >= 20) continue;
        var nm = (string)b.Attribute("Name") ?? (string)b.Attribute(System.Xml.Linq.XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"));
        var content = (string)b.Attribute("Content");
        var match = nm != null ? "Name=\"" + nm + "\"" : content != null ? "Content=\"" + content + "\"" : null;
        if (match == null) continue;
        var inv = CultureInfo.InvariantCulture;
        double bt = Math.Round((row - UI_TITLE_BTN) / 2);
        if (window && content == "X" && W > 0)
          s = UiSetAttrs(s, match, "Width=" + UI_TITLE_BTN + ";Height=" + UI_TITLE_BTN + ";Canvas.Top=" + bt.ToString(inv) + ";Canvas.Left=" + (W - UI_TITLE_BTN - 8).ToString(inv));
        else if (window)
          s = UiSetAttrs(s, match, "Height=" + UI_TITLE_BTN + ";Canvas.Top=" + bt.ToString(inv));
        else if (double.TryParse((string)b.Attribute("Height"), NumberStyles.Float, inv, out h) && h < row)
          s = UiSetAttrs(s, match, "Canvas.Top=" + Math.Round((row - h) / 2).ToString(inv));
      }
      return new Regex("<Label Name=\"MenuLabel\"[^>]*?(/?)>").Replace(s, m => {
        // the row ruled beneath (DESIGN.md: the title bar ruled; one 1 px rule, the window being the game's size)
        var t = Regex.Replace(m.Value, "\\s(Height|VerticalContentAlignment|Padding|BorderBrush|BorderThickness)=\"[^\"]*\"", "");
        return t.Substring(0, t.Length - m.Groups[1].Length - 1) + " Height=\"" + row.ToString(CultureInfo.InvariantCulture) +
          "\" VerticalContentAlignment=\"Center\" Padding=\"0\" BorderBrush=\"#FF3A3C40\" BorderThickness=\"0,0,0,1\"" + m.Groups[1].Value + ">";
      }, 1);
    }
    // the game's own values of the theme brushes we recolor, read from its theme as it loads: the cab screens kept vanilla
    // take them written in (PTCDisplay.xaml's background is the theme's CanvasBgBrush)
    static readonly Dictionary<string, string> uiGameBrush = new Dictionary<string, string>();
    static string UiStyle(string name, string xaml) {
      if (UI_KEEP.Contains(Path.GetFileName(name))) {
        var k = xaml;
        foreach (var kv in uiGameBrush) k = k.Replace("{StaticResource " + kv.Key + "}", kv.Value);
        return k;
      }
      var s = UiTitle(UiEdit(Path.GetFileName(name), UiLayout(Path.GetFileName(name), xaml)), Path.GetFileName(name));
      // Custom USB Device's UDP port (OverheadOptionsMenu.xaml:418-432: a 165-tall Canvas, Arial, its VID / PID fields
      // commented out) one row in the menu's type; its name and handler kept
      if (name.EndsWith("OverheadOptionsMenu.xaml", StringComparison.OrdinalIgnoreCase)) {
        var s0 = s;
        s = new Regex("<Canvas Height=\"165\">.*?</Canvas>", RegexOptions.Singleline).Replace(s, m => !m.Value.Contains("UDPTextbox") ? m.Value :
          "<StackPanel Orientation=\"Horizontal\" Margin=\"0,2,0,2\"><TextBlock Text=\"UDP Port\" VerticalAlignment=\"Center\" Margin=\"0,0,12,0\"/>" +
          "<TextBox Name=\"UDPTextbox\" Text=\"18888\" Width=\"72\" MaxLength=\"5\" HorizontalContentAlignment=\"Center\" VerticalContentAlignment=\"Center\" TextChanged=\"UDP_TextChanged\"/></StackPanel>", 1);
        if (ReferenceEquals(s, s0) || s == s0) Log("UI style: Custom USB Device's port row not found");
      }
      // the menus' Canvases sized to what they hold: a menu's popup takes its items' width, and a Canvas with none
      // (Controls > Mouse and View: OverheadOptionsMenu.xaml:380) or too little left its sliders outside the menu
      if (name.EndsWith("OverheadOptionsMenu.xaml", StringComparison.OrdinalIgnoreCase)) s = UiCanvasFit(s);
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase))
        foreach (var kv in UI_BRUSH) {
          var g = Regex.Match(s, "x:Key=\"" + kv.Key + "\"\\s+Color=\"([^\"]*)\"");
          if (g.Success) uiGameBrush[kv.Key] = g.Groups[1].Value;
          s = Regex.Replace(s, "(x:Key=\"" + kv.Key + "\"\\s+Color=\")[^\"]*\"", "${1}" + kv.Value + "\"");
        }
      // no filled boxes: the inner panels and lists on the window's
      // own ground - CanvasBgBrush02 clear (UI_BRUSH), the lists' and the tab body's fill (the theme's ListView, ListBox and
      // TabControl styles: TrackBgBrush) clear, the lists filled Black in the AI pickers clear; the fields keep their well
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase))
        s = Regex.Replace(s, "(<Style TargetType=\"\\{x:Type (ListView|ListBox|TabControl)\\}\"[^>]*>\\s*<Setter Property=\"Background\" Value=\")\\{StaticResource TrackBgBrush\\}\"",
          "${1}#00000000\"");
      s = Regex.Replace(s, "<ListView\\b[^>]*>", m => m.Value.Replace("Background=\"Black\"", "Background=\"#00000000\""));
      // no boxes (DESIGN.md: sections under a ruled heading, lists ruled, square,
      // no tinted cards): a section (GroupBox) its name in the condensed cut over one rule, no frame, no fill; the border
      // every control inherits (DefaultControlStyle, Run8NoesisTheme.xaml:62: the lists' frames, their header rule) the
      // soft rule; the column grips' lines only on hover; buttons and fields keep their line (DESIGN.md: Components)
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase)) {
        s = new Regex("<Setter Property=\"Control.BorderBrush\" Value=\"\\{StaticResource NormalBdBrush\\}\"/>").Replace(s,
          "<Setter Property=\"Control.BorderBrush\" Value=\"#FF2A2C2F\"/>", 1);
        s = s.Replace("<Rectangle x:Name=\"Rect\" Width=\"1\" HorizontalAlignment=\"Center\" Fill=\"{StaticResource NormalBdBrush}\"/>",
          "<Rectangle x:Name=\"Rect\" Width=\"1\" HorizontalAlignment=\"Center\" Fill=\"#00000000\"/>");
        s = new Regex("<ControlTemplate TargetType=\"\\{x:Type GroupBox\\}\">.*?</ControlTemplate>", RegexOptions.Singleline).Replace(s,
          "<ControlTemplate TargetType=\"{x:Type GroupBox}\"><Grid><Grid.RowDefinitions><RowDefinition Height=\"Auto\"/><RowDefinition Height=\"*\"/></Grid.RowDefinitions>" +
          "<Border Grid.Row=\"0\" BorderBrush=\"#FF3A3C40\" BorderThickness=\"0,0,0,1\"><ContentPresenter Margin=\"2,2,0,3\" ContentSource=\"Header\"" +
          " TextElement.FontFamily=\"Fonts/#Sofia Sans Condensed\" TextElement.FontWeight=\"Bold\"/></Border>" +
          "<ContentPresenter Grid.Row=\"1\" Margin=\"{TemplateBinding Padding}\"/></Grid>" +
          "<ControlTemplate.Triggers><Trigger Property=\"IsEnabled\" Value=\"False\"><Setter Property=\"Foreground\" Value=\"{StaticResource DisabledFgBrush}\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>", 1);
      }
      // the menus' shortcuts (SubmenuItemTemplate, Run8NoesisTheme.xaml:1769: bottom-aligned, each sized to its text) one
      // column: centred on the label's line, a fixed width, right-aligned;
      // collapsed where an item has none, so menus without shortcuts keep their width
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase)) {
        s = Regex.Replace(s, "x:Name=\"InputGestureText\"(\\s+)Grid.Column=\"2\"(\\s+)VerticalAlignment=\"Bottom\"",
          "x:Name=\"InputGestureText\"$1Grid.Column=\"2\"$2VerticalAlignment=\"Center\" Width=\"92\" Margin=\"20,0,0,0\" TextAlignment=\"Right\"");
        var at = s.IndexOf("x:Key=\"SubmenuItemTemplate\"", StringComparison.Ordinal);
        var tr = at < 0 ? -1 : s.IndexOf("<ControlTemplate.Triggers>", at, StringComparison.Ordinal);
        if (tr > 0) s = s.Insert(tr + "<ControlTemplate.Triggers>".Length,
          "<Trigger Property=\"InputGestureText\" Value=\"\"><Setter TargetName=\"InputGestureText\" Property=\"Visibility\" Value=\"Collapsed\"/></Trigger>" +
          "<Trigger Property=\"InputGestureText\" Value=\"{x:Null}\"><Setter TargetName=\"InputGestureText\" Property=\"Visibility\" Value=\"Collapsed\"/></Trigger>");
      }
      // the tabs (the theme's TabItem template, Run8NoesisTheme.xaml:1964): plain, the open one in ink and underscored in
      // amber (DESIGN.md: page bar, Signal amber), the rest dim; on the template's own presenter, so the game's code
      // coloring the tab (AITrainMenu.cs:1171, IndustryList.cs:1650: RoyalBlue) no longer shows
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase))
        s = new Regex("<ControlTemplate TargetType=\"\\{x:Type TabItem\\}\">.*?</ControlTemplate>", RegexOptions.Singleline).Replace(s,
          "<ControlTemplate TargetType=\"{x:Type TabItem}\"><Grid Background=\"#00000000\">" +
          "<ContentPresenter x:Name=\"label\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" ContentSource=\"Header\" TextElement.Foreground=\"#FF9C9A94\"/>" +
          "<Border x:Name=\"mark\" Height=\"2\" VerticalAlignment=\"Bottom\" Background=\"#FFE9A23B\" Visibility=\"Collapsed\"/></Grid>" +
          "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"label\" Property=\"TextElement.Foreground\" Value=\"#FFE9E6DF\"/></Trigger>" +
          "<Trigger Property=\"IsSelected\" Value=\"True\"><Setter TargetName=\"label\" Property=\"TextElement.Foreground\" Value=\"#FFE9E6DF\"/>" +
          "<Setter TargetName=\"mark\" Property=\"Visibility\" Value=\"Visible\"/></Trigger></ControlTemplate.Triggers></ControlTemplate>", 1);
      // the polish: the controls' states and amber's one meaning
      if (name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase)) {
        // one hover (DESIGN.md: a control's line turns ink, its panel lifts to #25262a, its text white): the glass buttons'
        // 325 ms fade 120, their line ink and text white on hover - on their presenter, over the text color the code sets
        s = s.Replace("KeyTime=\"00:00:00.3250000\"", "KeyTime=\"00:00:00.1200000\"");
        // a Label's text centred on its row (the theme's Label style: Top) - a name beside a control sat high (layout critique G1)
        { var li = s.IndexOf("TargetType=\"{x:Type Label}\"", StringComparison.Ordinal);
          var lv = li < 0 ? -1 : s.IndexOf("<Setter Property=\"VerticalContentAlignment\" Value=\"Top\"/>", li, StringComparison.Ordinal);
          if (lv > 0 && lv - li < 600) s = s.Substring(0, lv) + "<Setter Property=\"VerticalContentAlignment\" Value=\"Center\"/>" + s.Substring(lv + "<Setter Property=\"VerticalContentAlignment\" Value=\"Top\"/>".Length); }
        // the theme's on / off toggles (ToggleButtonTemplate: red text on NMRedBG #99FF0000, DarkRed when disabled - read
        // poorly): DESIGN.md's remove-red and running-green on a faint tint of them
        { var ta = s.IndexOf("x:Key=\"ToggleButtonTemplate\"", StringComparison.Ordinal);
          var tb = ta < 0 ? -1 : s.IndexOf("</ControlTemplate>", ta, StringComparison.Ordinal);
          if (tb > 0) s = s.Substring(0, ta) + s.Substring(ta, tb - ta).Replace("Value=\"Red\"", "Value=\"#FFFF6B5E\"")
            .Replace("Value=\"LimeGreen\"", "Value=\"#FF7FD37F\"").Replace("Value=\"DarkRed\"", "Value=\"#FF8A4A44\"") + s.Substring(tb); }
        foreach (var key in new[] { "NGlassButton", "NGlassRadioButton" }) {
          var a = s.IndexOf("x:Key=\"" + key + "\"", StringComparison.Ordinal); if (a < 0) continue;
          var b = s.IndexOf("</ControlTemplate>", a, StringComparison.Ordinal); if (b < 0) continue;
          var blk = s.Substring(a, b - a);
          blk = new Regex("<ContentPresenter (?![^>]*x:Name)").Replace(blk, "<ContentPresenter x:Name=\"r8label\" ", 1);
          blk = blk.Replace("<Trigger Property=\"IsMouseOver\" Value=\"True\">", "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
            "<Setter TargetName=\"border\" Property=\"BorderBrush\" Value=\"#FFE9E6DF\"/><Setter TargetName=\"r8label\" Property=\"TextElement.Foreground\" Value=\"#FFFFFFFF\"/>");
          s = s.Substring(0, a) + blk + s.Substring(b);
        }
        // a choice of one (NGlassRadioButton): the game's code tells the chosen part only by its text color (KI.Q ink, the
        // rest KI.T / KI.R translucent white - LoadSaveMenu.cs:298-301; the first state from the XAML's NormalFgBrush), so
        // the template shows what that color gives: its mark (the foot line) in it, as the game, and a body lifted by it.
        // An amber mark on the chosen part only could not be told apart (a Trigger on the brush compares instances, a
        // DataTrigger on its Color does not fire, the first state is the XAML's)
        {
          var a = s.IndexOf("x:Key=\"NGlassRadioButton\"", StringComparison.Ordinal);
          var b = a < 0 ? -1 : s.IndexOf("</ControlTemplate>", a, StringComparison.Ordinal);
          if (b > 0) {
            var blk = s.Substring(a, b - a);
            // the chosen part lifted (run8js's .sg-seg button.on: a fill, ink text - run8ui.css:62): the body filled with the
            // text's color at 12 %, the code's chosen ink giving a clear lift, its translucent unchosen whites (KI.T 106,
            // KI.R 25 alpha) next to none
            var before = blk;
            blk = new Regex("<Border x:Name=\"border\" Background=\"#AF000000\"([^>]*)>").Replace(blk, "<Border x:Name=\"border\"$1><Border.Background>" +
              "<SolidColorBrush Opacity=\"0.12\" Color=\"{Binding Foreground.Color, RelativeSource={RelativeSource TemplatedParent}}\"/></Border.Background>", 1);
            if (blk == before) Log("UI style: the choice template's body not found");
            s = s.Substring(0, a) + blk + s.Substring(b);
          }
        }
        // amber means chosen or changed, nothing else (DESIGN.md): the arrows (scroll, combo, submenu, expander, tree) dim
        // ink, the text selection a faint ink, links ink; the check marks, the chosen radio dot and the sliders' value keep it
        s = Regex.Replace(s, "<Path\\s+x:Name=\"(Arrow|ExpandPath)\"[^>]*>", m => m.Value.Replace("{StaticResource CheckBgBrush}", "#FF9C9A94"));
        s = s.Replace("<Setter Property=\"SelectionBrush\" Value=\"{StaticResource CheckBgBrush}\"/>", "<Setter Property=\"SelectionBrush\" Value=\"#4DE9E6DF\"/>");
        s = Regex.Replace(s, "(<Style TargetType=\"\\{x:Type Hyperlink\\}\">\\s*<Setter Property=\"Foreground\" Value=\")\\{StaticResource CheckBgBrush\\}\"", "${1}#FFE9E6DF\"");
        // the main action (DESIGN.md: ink fill, graphite text; reverse-ink #0b0b0b), a template of its own
        s = s.Replace("</ResourceDictionary>", "<ControlTemplate x:Key=\"R8MainButton\" TargetType=\"{x:Type Button}\">" +
          "<Border x:Name=\"border\" Background=\"#FFE9E6DF\" BorderBrush=\"#FFE9E6DF\" BorderThickness=\"1\">" +
          "<ContentPresenter x:Name=\"r8label\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\" TextElement.Foreground=\"#FF0B0B0B\"/></Border>" +
          "<ControlTemplate.Triggers><Trigger Property=\"IsMouseOver\" Value=\"True\"><Setter TargetName=\"border\" Property=\"Background\" Value=\"#FFFFFFFF\"/>" +
          "<Setter TargetName=\"border\" Property=\"BorderBrush\" Value=\"#FFFFFFFF\"/></Trigger>" +
          "<Trigger Property=\"IsEnabled\" Value=\"False\"><Setter TargetName=\"border\" Property=\"Background\" Value=\"#00000000\"/>" +
          "<Setter TargetName=\"border\" Property=\"BorderBrush\" Value=\"#FF2A2C2F\"/><Setter TargetName=\"r8label\" Property=\"TextElement.Foreground\" Value=\"#FF66655F\"/></Trigger>" +
          "</ControlTemplate.Triggers></ControlTemplate></ResourceDictionary>");
      }
      // the main actions given it, by name: Load\Save's Spawn / Load, Track Bulletins' Create, Network's Host Session and
      // Join Session, Renumber, the industry editor's Save
      foreach (var main in new[] { "LoadSave_LoadScenarioButton", "CreateButton", "Host_HostSessionButton", "Client_JoinSessionButton", "RenumberButton", "ManualSaveButton" })
        s = Regex.Replace(s, "<Button\\s[^>]*\\bName=\"" + main + "\"[^>]*>", m => m.Value.Replace("{StaticResource NGlassButton}", "{StaticResource R8MainButton}"));
      // each window's header (a Label "MenuLabel": RoyalBlue Arial Black, centred, over a navy radial gradient): our head -
      // the panel's color, the title in ink, the condensed cut's ExtraBold (DESIGN.md: window title condensed 800)
      s = Regex.Replace(s, "<Label Name=\"MenuLabel\"[^>]*>", m => m.Value.Replace("FontWeight=\"Black\"", "FontWeight=\"ExtraBold\"")
        .Replace("Foreground=\"RoyalBlue\"", "Foreground=\"#FFE9E6DF\"")); // centred as the game's: some windows' tabs share the header's row
      // our type (DESIGN.md: Sofia Sans; the heads Sofia Sans Condensed): the menus' Arial, Calibri and Microsoft Sans Serif;
      // named with a folder (Fonts/#...) - Noesis asks a font provider only for those, a bare name only Windows' fonts
      s = Regex.Replace(s, "(<Label Name=\"MenuLabel\"[^>]*)FontFamily=\"Arial\"", "${1}FontFamily=\"Fonts/#Sofia Sans Condensed\"");
      foreach (var f in new[] { "Arial", "Calibri", "Microsoft Sans Serif" }) s = s.Replace("FontFamily=\"" + f + "\"", "FontFamily=\"Fonts/#Sofia Sans\"");
      // quieter: text 0.75 of the game's (its 16 body 12), the window title 0.68; the theme's default (12) kept; every element in a fixed
      // box (Canvas), so nothing reflows
      s = Regex.Replace(s, "<[^!?/][^>]*>", m => {
        var tag = m.Value; if (tag.IndexOf("FontSize", StringComparison.Ordinal) < 0) return tag;
        double k = tag.Contains("Name=\"MenuLabel\"") ? 0.68 : 0.75;
        // 12 and under kept as the game's (the car panel's air readouts at 10): smaller would not read
        return Regex.Replace(tag, "(FontSize=\")([0-9.]+)\"", f => {
          var v = double.Parse(f.Groups[2].Value, CultureInfo.InvariantCulture);
          return f.Groups[1].Value + (v <= 12 ? v : Math.Max(12, Math.Round(v * k * 2) / 2)).ToString(CultureInfo.InvariantCulture) + "\"";
        });
      });
      // the lines: 2 px ones 1 px; the windows' own frames (Borders on the control line - not the theme's, whose
      // control templates draw the fields' and buttons' lines with it) gone, square
      s = s.Replace("BorderThickness=\"2\"", "BorderThickness=\"1\"");
      bool theme = name.EndsWith("Run8NoesisTheme.xaml", StringComparison.OrdinalIgnoreCase);
      // a Border filled Black is a dialog over the window (the AI pickers' BackgroundBorder, AIConfirmCopyControl): the
      // panel's color with the rule as its edge
      s = Regex.Replace(s, "<Border\\b[^>]*>", m => (theme ? m.Value : m.Value.Contains("Background=\"Black\"")
          ? Regex.Replace(m.Value.Replace("Background=\"Black\"", "Background=\"#FF161718\""), "BorderBrush=\"[^\"]*\"", "BorderBrush=\"#FF3A3C40\"")
          : m.Value.Replace("BorderBrush=\"{StaticResource NormalBdBrush}\"", "BorderBrush=\"#00000000\""))
        .Replace("CornerRadius=\"4\"", "CornerRadius=\"0\""));
      // the root's font ours, so text with none of its own (MessageWindow's lines, what the code makes) inherits it; the
      // fallback stays the game's Arial (the cab screens' Quartz MS, not on Windows, falls back to it as before)
      s = Regex.Replace(s, @"^(\uFEFF?\s*<(UserControl|Window|Page)\b)(?![^>]*FontFamily=)", "${1} FontFamily=\"Fonts/#Sofia Sans\"");
      foreach (var p in UI_INLINE) s = s.Replace(p[0], p[1]);
      foreach (var p in UI_SHAPE) s = s.Replace(p[0], p[1]);
      // square everywhere (DESIGN.md: no radius): every corner and rectangle radius left - last, as UI_SHAPE matches the
      // game's own radii (the radio mark's CornerRadius="1")
      s = Regex.Replace(s, "CornerRadius=\"[^\"{]*\"", "CornerRadius=\"0\"");
      s = Regex.Replace(s, "\\b(RadiusX|RadiusY)=\"[^\"{]*\"", "$1=\"0\"");
      // a restyle that is not well-formed XML gives the game its own file: a window that fails to load stops the game
      // while it builds its menus (SR.TA from LoadingScreen.Process - a '>' inside a value once broke a tag: seen)
      try { System.Xml.Linq.XDocument.Parse(s.TrimStart('\uFEFF')); }
      catch (Exception e) { Log("UI style: " + Path.GetFileName(name) + " kept as the game's - the restyle is not well-formed: " + e.Message); return xaml; }
      return s;
    }

    // the provider over the game's: its XAML read through it, restyled (Noesis.XamlProvider: LoadXaml)
    class R8XamlProvider : Noesis.XamlProvider {
      readonly Noesis.XamlProvider game; readonly bool style;
      public R8XamlProvider(Noesis.XamlProvider g, bool styled = true) { game = g; style = styled; }
      public override Stream LoadXaml(string filename) {
        // our own dialogs' XAML (R8Tscx.cs TscxXaml), styled as the game's when the style is on
        if (Path.GetFileName(filename) == "R8TscxMenu.xaml") { var t = TscxXaml(); return new MemoryStream(new UTF8Encoding(false).GetBytes(style ? UiStyle(filename, t) : t)); }
        var s = game.LoadXaml(filename);
        if (s == null) return null;
        if (!style) return s;
        try {
          string text; using (var r = new StreamReader(s, Encoding.UTF8, true)) text = r.ReadToEnd();
          return new MemoryStream(new UTF8Encoding(false).GetBytes(UiStyle(filename, text)));
        } catch (Exception e) { Log("UI style: " + filename + ": " + e.Message); return game.LoadXaml(filename); }
      }
    }

    // the fonts: ours (Sofia Sans, Sofia Sans Condensed: static weights made from the variable fonts with fontTools into
    // cache/ui-fonts, compiled into the dll) and the Windows fonts the game's XAML names (Arial, Tahoma, Calibri, Microsoft
    // Sans Serif - Quartz MS is not on Windows: it falls back as before), offered for every folder Noesis asks about
    static readonly string[] UI_OWN_FONTS = { "SofiaSans-Regular.ttf", "SofiaSans-SemiBold.ttf", "SofiaSans-Bold.ttf", "SofiaSans-ExtraBold.ttf",
      "SofiaSansCondensed-Bold.ttf", "SofiaSansCondensed-ExtraBold.ttf" };
    static readonly string[] UI_SYS_FONTS = { "arial.ttf", "arialbd.ttf", "ariali.ttf", "arialbi.ttf", "tahoma.ttf", "tahomabd.ttf",
      "calibri.ttf", "calibrib.ttf", "calibrii.ttf", "calibriz.ttf", "micross.ttf" };
    class R8FontProvider : Noesis.FontProvider {
      static int scans, opens;
      public override void ScanFolder(string folder) {
        if (scans++ < 6) Log("UI style: fonts asked for '" + folder + "'");
        foreach (var f in UI_OWN_FONTS) if (typeof(Hook).Assembly.GetManifestResourceInfo("font." + f) != null) RegisterFont(folder, "r8:" + f);
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        foreach (var f in UI_SYS_FONTS) if (File.Exists(Path.Combine(win, f))) RegisterFont(folder, "sys:" + f);
      }
      public override Stream OpenFont(string folder, string id) {
        if (opens++ < 12) Log("UI style: font opened " + id);
        if (id.StartsWith("r8:")) return typeof(Hook).Assembly.GetManifestResourceStream("font." + id.Substring(3));
        if (id.StartsWith("sys:")) return File.OpenRead(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), id.Substring(4)));
        return null;
      }
    }
    // on the game's thread: once the game has its theme (KI.JV: KI.VV) and before the session's menus (KI.YV: KI.GV)
    static object uiItem, uiMenu;
    static void UiClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("uistyle", on);
        UiSay("Bart's UI Style " + (on ? "on" : "off") + " - from the next start of Run8");
        Log("UI style " + (on ? "on" : "off") + " (from the next start)");
      } catch (Exception e) { Log("UI style: " + (e.InnerException ?? e).Message); }
    }
    // a line in the game's message window (CVP.T.PDP(string), as its own "Shadows Enabled": OverheadOptionsMenu.cs:1718)
    static void UiSay(string text) {
      var mw = F(T("A.CVP"), "T").GetValue(null);
      var m = mw.GetType().GetMethods(Any).FirstOrDefault(x => Is(x, "PDP") && x.GetParameters().Length >= 1 && x.GetParameters()[0].ParameterType == typeof(string) && x.GetParameters().Skip(1).All(q => q.HasDefaultValue));
      if (m != null) { var ps = m.GetParameters(); var a = new object[ps.Length]; a[0] = text; for (int i = 1; i < ps.Length; i++) a[i] = ps[i].DefaultValue; m.Invoke(mw, a); }
    }
    static void UiTick() {
      // the user's switch in Bart's Highball, on by default; the menus are built once per start of the game, so a change takes effect at the next
      var hm = GfxMenu();
      if (hm != null && !ReferenceEquals(hm, uiMenu)) { uiMenu = hm; uiItem = GfxItem(hm, "Bart's UI Style", IniOn("uistyle"), "UiClick"); }
      if (uiDone && uiStyled && !uiBuilt) UiBuilt();
      if (uiDone || !IniOn("uistyle")) return;
      var ki = T("A.KI");
      bool themed = (bool)F(ki, "VV").GetValue(null), built = (bool)F(ki, "GV").GetValue(null);
      if (!themed) return;
      uiDone = true;
      if (built) { Log("UI style: the menus were built before the hook (no restyle this run)"); return; }
      // the brushes the game's code gives its text (KI.Q / WP DeepSkyBlue - the text, a chosen tab -, H DimGray - one not
      // chosen -, I RoyalBlue - labels; KI.cs:134-140): ink and dim
      Func<uint, Noesis.Brush> B = argb => new Noesis.SolidColorBrush(Noesis.Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
      F(ki, "Q").SetValue(null, B(0xFFE9E6DF)); F(ki, "WP").SetValue(null, B(0xFFE9E6DF));
      F(ki, "H").SetValue(null, B(0xFF9C9A94)); F(ki, "I").SetValue(null, B(0xFF9C9A94));
      // the on / off toggles (KI.JV(ToggleButton), KI.cs:985: on LimeGreen text on KI.J, off Red text on KI.K - both the
      // game's color at alpha 50, KI.cs:118-120): the game's text colors kept, their fields a faint tint of running-green
      // and remove-red (DESIGN.md) so the text, not a red block, says the state (red on red read poorly)
      F(ki, "J").SetValue(null, B(0x1F7FD37F)); F(ki, "K").SetValue(null, B(0x1FFF6B5E));
      var gp = ki.Assembly.GetType("RunEight.JWG_XamlProvider", true);
      var game = (Noesis.XamlProvider)Activator.CreateInstance(gp);
      if (typeof(Hook).Assembly.GetManifestResourceInfo("font.SofiaSans-Regular.ttf") != null) {
        Noesis.GUI.SetFontProvider(new R8FontProvider());
      }
      Noesis.GUI.SetXamlProvider(new R8XamlProvider(game));
      Noesis.GUI.LoadApplicationResources("Run8NoesisTheme.xaml");
      uiStyled = true;
      Log("UI style: run8js's look over the game's theme and menus");
    }
    static bool uiStyled, uiBuilt, uiProvided;
    // our provider in place for our dialogs' XAML: with Bart's UI Style off, one that passes the game's XAML through as is
    static void UiProviderOn() {
      if (uiStyled || uiProvided) return;
      var gp = T("A.KI").Assembly.GetType("RunEight.JWG_XamlProvider", true);
      Noesis.GUI.SetXamlProvider(new R8XamlProvider((Noesis.XamlProvider)Activator.CreateInstance(gp), false)); uiProvided = true;
    }
    // once the session's menus are built (KI.GV): the brushes the windows keep in their own fields - the locomotive
    // panel's fuel bar (LocoRVOptionsMenu.UB, (50,22,120,255) glass blue, LocoRVOptionsMenu.cs:138, 913) dim ink
    static void UiBuilt() {
      var ki = T("A.KI");
      if (!(bool)F(ki, "GV").GetValue(null)) return;
      uiBuilt = true;
      try {
        var di = ki.GetProperty("LocoRVOptionsMenu", Any).GetValue(null, null);
        var cc = di.GetType().GetProperty("ChildControl", Any).GetValue(di, null);
        F(cc.GetType(), "UB").SetValue(cc, new Noesis.SolidColorBrush(Noesis.Color.FromArgb(0x80, 0x9C, 0x9A, 0x94)));
      } catch (Exception e) { Log("UI style: fuel bar's brush not set: " + (e.InnerException ?? e).Message); }
      // the messages (MessageWindow: 11 Labels made in code, Arial Bold 20, padding 1 - MessageWindow.cs:33-50): our type
      // and room around it
      try {
        var di = ki.GetProperty("TextMessageWindow", Any).GetValue(null, null);
        var cc = di.GetType().GetProperty("ChildControl", Any).GetValue(di, null);
        uiMsgs = ((System.Collections.IEnumerable)F(cc.GetType(), "WS").GetValue(cc)).Cast<Noesis.Label>().ToList();
        // a message (DESIGN.md: a square slip, its kind as a colored dot): the panel's slip, ink text, the game's color
        // for the message (Message Options) as the dot, on an ink ring. The slip in the template: the game sets each Label's Background
        // every time it shows a message (MessageWindow.cs:98), faster than the hook's 250 ms tick could follow
        var tpl = Noesis.GUI.ParseXaml("<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" TargetType=\"Label\">" +
          "<Border Background=\"#E6161718\" Padding=\"{TemplateBinding Padding}\"><StackPanel Orientation=\"Horizontal\">" +
          "<Grid Width=\"12\" Height=\"12\" Margin=\"0,0,8,0\" VerticalAlignment=\"Center\"><Ellipse Fill=\"#FFE9E6DF\"/>" +
          "<Ellipse Width=\"8\" Height=\"8\" Fill=\"{TemplateBinding Foreground}\"/></Grid>" +
          "<ContentPresenter VerticalAlignment=\"Center\" TextElement.Foreground=\"#FFE9E6DF\"/></StackPanel></Border></ControlTemplate>") as Noesis.ControlTemplate;
        foreach (var l in uiMsgs) {
          l.FontFamily = new Noesis.FontFamily("Fonts/#Sofia Sans"); l.FontWeight = Noesis.FontWeights.SemiBold; l.FontSize = 16;
          l.Padding = new Noesis.Thickness(10, 3, 12, 3);
          if (tpl != null) l.Template = tpl;
        }
        if (tpl == null) Log("UI style: the message template did not parse");
      } catch (Exception e) { Log("UI style: messages not restyled: " + (e.InnerException ?? e).Message); }
    }
    static List<Noesis.Label> uiMsgs;
    // each Canvas (not the 1920 x 1080 root) at least as wide and high as its children reach (Canvas.Left + Width,
    // Canvas.Top + Height) and 8 more; its own children only (a nested Canvas counts by its own box)
    static string UiCanvasFit(string s) {
      var open = new Regex(@"<Canvas\b([^>]*?)(/?)>"); var num = new Func<string, string, double>((tag, at) => {
        var m = Regex.Match(tag, @"\s" + Regex.Escape(at) + @"=""([-0-9.]+)"""); double v; return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN; });
      var sb = new StringBuilder(); int pos = 0, fixedN = 0;
      foreach (Match m in open.Matches(s)) {
        if (m.Groups[2].Value == "/" || num(m.Value, "Width") >= 1900) continue;
        // the block to its </Canvas>, counting nested ones; its direct children's tags at depth 0
        int i = m.Index + m.Length, end = -1; double right = 0, bottom = 0;
        var tag = new Regex(@"<(/?)([A-Za-z:.]+)\b([^>]*?)(/?)>"); int inner = 0;
        for (var t = tag.Match(s, i); t.Success; t = t.NextMatch()) {
          bool close = t.Groups[1].Value == "/", self = t.Groups[4].Value == "/";
          if (close) { if (inner == 0 && t.Groups[2].Value == "Canvas") { end = t.Index; break; } inner--; continue; }
          if (inner == 0) {
            double l = num(t.Value, "Canvas.Left"), w = num(t.Value, "Width"), tp = num(t.Value, "Canvas.Top"), h = num(t.Value, "Height");
            if (!double.IsNaN(w)) right = Math.Max(right, (double.IsNaN(l) ? 0 : l) + w);
            if (!double.IsNaN(h)) bottom = Math.Max(bottom, (double.IsNaN(tp) ? 0 : tp) + h);
          }
          if (!self) inner++;
        }
        if (end < 0 || right <= 0) continue;
        double cw = num(m.Value, "Width"), ch = num(m.Value, "Height"); string t2 = m.Value;
        var inv = CultureInfo.InvariantCulture;
        if (double.IsNaN(cw) || cw < right + 8) { t2 = double.IsNaN(cw) ? t2.Replace("<Canvas", "<Canvas Width=\"" + (right + 8).ToString(inv) + "\"") : Regex.Replace(t2, @"\sWidth=""[-0-9.]+""", " Width=\"" + (right + 8).ToString(inv) + "\""); fixedN++; }
        if (bottom > 0 && !double.IsNaN(ch) && ch < bottom + 4) t2 = Regex.Replace(t2, @"\sHeight=""[-0-9.]+""", " Height=\"" + (bottom + 4).ToString(inv) + "\"");
        sb.Append(s, pos, m.Index - pos).Append(t2); pos = m.Index + m.Length;
      }
      sb.Append(s, pos, s.Length - pos);
      if (fixedN > 0) Log("UI style: " + fixedN + " menu Canvases widened to their contents");
      return sb.ToString();
    }
    // no Noesis object among the class's statics: made when the hook loads, before Noesis starts, one left the theme's
    // brushes unresolved
  }
}
#endif
