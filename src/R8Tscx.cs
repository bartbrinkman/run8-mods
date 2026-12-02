#if GFX
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace R8Hook {
  // The TSC-X as the game's RailDriver (ours). The game reads a RailDriver (PI Engineering, product 210) through PIEHid64Net:
  // KR.L (GKP) polls its PIEDevice each frame, ReadData -> bytes 1 reverser, 2 throttle, 3 train brake, 4 independent,
  // 5 bail, 6 / 7 the headlights, 8 on the buttons' bits (GKP.WO, GKP.cs:480-520); with none, keyboard control. Here a
  // PIEDevice of product 210 made by us (its public constructor; connected, its readRing ours: PIEDevice.ReadData only
  // takes the ring's next report, PIEHid64Net ReadData; WriteData - the RailDriver's LED display - answers 402 with no
  // output report) stands in KR.L.HG, fed from the TSC-X (vendor 0x5739, product 0x0004; its game-controller collection)
  // read through Windows' HID parser (hid.dll HidP_*: its own report descriptor, as app/run8hid.js reads it over WebHID).
  // Each lever the player gives a TSC-X axis (the TSC-X window, Levers), put on 0-255 by its logical range (the
  // RailDriver's byte); the game's own Calibrate RailDriver then works on it unchanged. The TSC-X's buttons are not the
  // RailDriver's: each the player gives cab functions (Functions), sent as the game's own cab control device sends them
  // (RunEight.CabControlDevice_UDP: header, UDP_IO_MessageType, value, XOR check; its handler YM's per type) - the game's
  // class, an instance of ours on TSCX_UDP_PORT in its slot YM.P (polled each frame) when the player has none of their
  // own; the headlights and the bail through the RailDriver's bytes 5-7 (the game sets them from it each frame, QDP).
  // R8Hook.ini: tscx=1 on; tscx.<lever>=<axis index>[!] (! inverted) or none; tscx.fn.<function>=<button> or none.
  public static partial class Hook {
    const int TSCX_VID = 0x5739, TSCX_PID = 0x0004, RD_REPORT = 15;   // the RailDriver's input report: id + 14 bytes
    static readonly string[] TSCX_LEVERS = { "reverser", "throttle", "dynamic", "train", "indep" };
    static readonly string[] TSCX_NAMES = { "Reverser", "Throttle", "Dynamic brake", "Train brake", "Independent brake" };
    // the RailDriver report's byte of each lever (GKP.WO); throttle and dynamic brake share byte 2
    static readonly Dictionary<string, int> TSCX_BYTE = new Dictionary<string, int> { { "reverser", 1 }, { "throttle", 2 }, { "train", 3 }, { "indep", 4 } };
    // the cab functions a button gives (the game's UDP_IO_MessageType; github.com/Antarctican0/ctrlconductor config.py's
    // list): n 0 a push button (pressed 1, released 0), 1 a switch flipped each press, k > 1 a switch of k positions
    // stepped each press; rd: through the RailDriver's bytes. A heading where msg is null
    class TscxFn { public string name, msg; public int n; public TscxFn(string a, string b, int c) { name = a; msg = b; n = c; } }
    static readonly TscxFn[] TSCX_FNS = {
      new TscxFn("Cab", null, 0), new TscxFn("Reverser forward", "rd:revf", 0), new TscxFn("Reverser back", "rd:revb", 0), new TscxFn("Alerter", "Alerter", 0), new TscxFn("Horn", "Horn", 0), new TscxFn("Bell", "Bell", 0),
      new TscxFn("Sander", "Sand", 0), new TscxFn("Independent bail", "rd:bail", 0), new TscxFn("Distance counter", "DistanceCounter", 3),
      new TscxFn("Parking brake set", "ParkingBrakeSet", 0), new TscxFn("Parking brake release", "ParkingBrakeRelease", 0),
      new TscxFn("Lights and wipers", null, 0), new TscxFn("Front headlight", "rd:front", 3), new TscxFn("Rear headlight", "rd:rear", 3),
      new TscxFn("MU headlight switch", "Headlight_MU", 5), new TscxFn("Class lights", "ClassLightSwitch", 4), new TscxFn("Wipers", "WiperSwitch", 4),
      new TscxFn("Cab light", "LightSwitch_Cab", 1), new TscxFn("Step light", "LightSwitch_Step", 1), new TscxFn("Gauge light", "LightSwitch_Gauge", 1),
      new TscxFn("Engine and electrical", null, 0), new TscxFn("Engine start", "EngineStart", 0), new TscxFn("Engine stop", "EngineStop", 0),
      new TscxFn("Isolation switch", "IsolationSwitch", 3), new TscxFn("HEP switch", "HepSwitch", 1), new TscxFn("Breaker: control", "CB_Control", 1),
      new TscxFn("Breaker: dynamic brake", "CB_DynamicBrake", 1), new TscxFn("Breaker: engine run", "CB_EngineRun", 1), new TscxFn("Breaker: generator field", "CB_GenField", 1),
      new TscxFn("DPU", null, 0), new TscxFn("DPU throttle up", "DPUThrottleIncrease", 0), new TscxFn("DPU throttle down", "DPUThrottleDecrease", 0),
      new TscxFn("DPU dynamic brake setup", "DPUDynamicBrakeSetup", 0), new TscxFn("DPU fence up", "DPUFenceIncrease", 0), new TscxFn("DPU fence down", "DPUFenceDecrease", 0),
      new TscxFn("Radio", null, 0), new TscxFn("Radio volume up", "RadioVolumeIncrease", 0), new TscxFn("Radio volume down", "RadioVolumeDecrease", 0),
      new TscxFn("Radio mute", "RadioMute", 0), new TscxFn("Radio channel mode", "Radio_Chan", 0), new TscxFn("Radio DTMF mode", "Radio_DTMF", 0),
      new TscxFn("DTMF 1", "DTMF_1", 0), new TscxFn("DTMF 2", "DTMF_2", 0), new TscxFn("DTMF 3", "DTMF_3", 0), new TscxFn("DTMF 4", "DTMF_4", 0),
      new TscxFn("DTMF 5", "DTMF_5", 0), new TscxFn("DTMF 6", "DTMF_6", 0), new TscxFn("DTMF 7", "DTMF_7", 0), new TscxFn("DTMF 8", "DTMF_8", 0),
      new TscxFn("DTMF 9", "DTMF_9", 0), new TscxFn("DTMF 0", "DTMF_0", 0), new TscxFn("DTMF *", "DTMF_Star", 0), new TscxFn("DTMF #", "DTMF_Pound", 0),
      new TscxFn("Other", null, 0), new TscxFn("EOT emergency stop", "EOTEmgStop", 0), new TscxFn("Slow speed", "SlowSpeedSwitch", 1),
      new TscxFn("Slow speed up", "SlowSpeedIncrement", 0), new TscxFn("Slow speed down", "SlowSpeedDecrement", 0) };
    // the buttons given by default (Bart, 2026-12-02): 1 alerter, 2 horn, 3 bell
    static readonly Dictionary<string, int> TSCX_FN_DEFAULT = new Dictionary<string, int> { { "Alerter", 1 }, { "Horn", 2 }, { "Bell", 3 } };
    const int TSCX_BUTTONS = 32, TSCX_UDP_PORT = 18890;
    class TscxAxis { public ushort page, usage; public byte rid; public int min, max, bits; public string name; }
    static readonly object tscxLock = new object();
    static List<TscxAxis> tscxAxes = new List<TscxAxis>();
    static int[] tscxVals = new int[0];                                   // each axis 0..255
    static readonly HashSet<int> tscxButtons = new HashSet<int>();        // pressed, 1-based (HID button usages)
    static string tscxState = "not started";
    static Thread tscxThread;
    static object tscxDev, tscxRing, tscxFor;                             // our PIEDevice, its ring, the GKP it stands in
    static MethodInfo tscxPut;
    static object tscxItem, tscxParent;

    // ---- hid.dll / setupapi
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(IntPtr h, ref HIDD_ATTRIBUTES a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(IntPtr h, out IntPtr pp);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, out HIDP_CAPS caps);
    [DllImport("hid.dll")] static extern int HidP_GetValueCaps(int type, [Out] HIDP_VALUE_CAPS[] caps, ref ushort len, IntPtr pp);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr pp, byte[] report, uint len);
    [DllImport("hid.dll")] static extern int HidP_GetUsages(int type, ushort page, ushort link, [Out] ushort[] list, ref uint len, IntPtr pp, byte[] report, uint rlen);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr w, uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA d);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set, ref SP_DEVICE_INTERFACE_DATA d, IntPtr detail, uint size, out uint need, IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern Microsoft.Win32.SafeHandles.SafeFileHandle CreateFile(string p, uint access, uint share, IntPtr sa, uint disp, uint flags, IntPtr t);
    [StructLayout(LayoutKind.Sequential)] struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID, ProductID, VersionNumber; }
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid g; public int flags; public IntPtr reserved; }
    [StructLayout(LayoutKind.Sequential)] struct HIDP_CAPS {
      public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
      [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
      public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
        NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices, NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
    }
    [StructLayout(LayoutKind.Explicit, Size = 72)] struct HIDP_VALUE_CAPS {
      [FieldOffset(0)] public ushort UsagePage; [FieldOffset(2)] public byte ReportID; [FieldOffset(6)] public ushort LinkCollection;
      [FieldOffset(12)] public byte IsRange; [FieldOffset(18)] public ushort BitSize; [FieldOffset(20)] public ushort ReportCount;
      [FieldOffset(40)] public int LogicalMin; [FieldOffset(44)] public int LogicalMax;
      [FieldOffset(56)] public ushort UsageMin; [FieldOffset(58)] public ushort UsageMax;      // NotRange: Usage at 56
    }
    const int HIDP_INPUT = 0, HIDP_OK = 0x00110000;

    // an axis is a control by the HID Usage Tables (app/run8hid.js r8HidControl): Generic Desktop 0x30-0x48, the
    // Simulation (2) and Game (5) Controls pages
    static bool TscxControl(int page, int usage) { return (page == 1 && usage >= 0x30 && usage <= 0x48) || page == 2 || page == 5; }
    static readonly Dictionary<int, string> TSCX_AXNAME = new Dictionary<int, string> { { 0x30, "X" }, { 0x31, "Y" }, { 0x32, "Z" }, { 0x33, "Rx" }, { 0x34, "Ry" }, { 0x35, "Rz" }, { 0x36, "Slider" }, { 0x37, "Dial" }, { 0x38, "Wheel" } };

    // the reader: the device found (its controller collection), its axes from the descriptor, its reports read for good
    static void TscxStart() {
      if (tscxThread != null) return;
      tscxThread = new Thread(TscxRun) { IsBackground = true, Name = "R8Hook TSC-X" };
      tscxThread.Start();
    }
    static void TscxRun() {
      while (true) {
        try { TscxOpenAndRead(); } catch (Exception e) { tscxState = "error: " + e.Message; }
        Thread.Sleep(3000);                                               // unplugged, or not found: looked for again
      }
    }
    static void TscxOpenAndRead() {
      Guid g; HidD_GetHidGuid(out g);
      var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
      string found = null;
      try {
        var d = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
        for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref d) && found == null; i++) {
          uint need; SetupDiGetDeviceInterfaceDetail(set, ref d, IntPtr.Zero, 0, out need, IntPtr.Zero);
          var buf = Marshal.AllocHGlobal((int)need);
          try {
            Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(set, ref d, buf, need, out need, IntPtr.Zero)) continue;
            var path = Marshal.PtrToStringUni(buf + 4);
            if (path.IndexOf("vid_5739&pid_0004", StringComparison.OrdinalIgnoreCase) < 0) continue;
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
              if (h.IsInvalid) continue;
              IntPtr pp; if (!HidD_GetPreparsedData(h.DangerousGetHandle(), out pp)) continue;
              HIDP_CAPS c; HidP_GetCaps(pp, out c);
              if (c.UsagePage == 1 && (c.Usage == 4 || c.Usage == 5)) found = path;   // the joystick / game pad collection
            }
          } finally { Marshal.FreeHGlobal(buf); }
        }
      } finally { SetupDiDestroyDeviceInfoList(set); }
      if (found == null) { tscxState = "no TSC-X connected"; return; }
      using (var h = CreateFile(found, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero)) {
        if (h.IsInvalid) { tscxState = "the TSC-X could not be opened (" + Marshal.GetLastWin32Error() + ")"; return; }
        IntPtr pp; HidD_GetPreparsedData(h.DangerousGetHandle(), out pp);
        HIDP_CAPS c; HidP_GetCaps(pp, out c);
        ushort nv = c.NumberInputValueCaps; var vc = new HIDP_VALUE_CAPS[Math.Max((int)nv, 1)];
        HidP_GetValueCaps(HIDP_INPUT, vc, ref nv, pp);
        var axes = new List<TscxAxis>();
        for (int i = 0; i < nv; i++) {
          var v = vc[i];
          int u0 = v.UsageMin, u1 = v.IsRange != 0 ? v.UsageMax : v.UsageMin;
          for (int u = u0; u <= u1; u++) {
            if (!TscxControl(v.UsagePage, u)) continue;
            string nm; TSCX_AXNAME.TryGetValue(u, out nm);
            axes.Add(new TscxAxis { page = v.UsagePage, usage = (ushort)u, rid = v.ReportID, min = v.LogicalMin, max = v.LogicalMax, bits = v.BitSize,
              name = (nm ?? ("0x" + v.UsagePage.ToString("x") + ":" + u.ToString("x"))) });
          }
        }
        lock (tscxLock) { tscxAxes = axes; tscxVals = new int[axes.Count]; tscxButtons.Clear(); }
        tscxState = "TSC-X: " + axes.Count + " levers";
        Log("TSC-X found: " + axes.Count + " levers (" + string.Join(", ", axes.Select(a => a.name)) + "), report " + c.InputReportByteLength + " bytes");
        using (var fs = new FileStream(h, FileAccess.Read, c.InputReportByteLength, false)) {
          var rep = new byte[c.InputReportByteLength]; var us = new ushort[128];
          while (true) {
            int n = fs.Read(rep, 0, rep.Length);
            if (n <= 0) break;
            lock (tscxLock) {
              for (int i = 0; i < axes.Count; i++) {
                var a = axes[i]; if (a.rid != rep[0]) continue;
                uint raw; if (HidP_GetUsageValue(HIDP_INPUT, a.page, 0, a.usage, out raw, pp, rep, (uint)rep.Length) != HIDP_OK) continue;
                long v = raw;
                if (a.min < 0 && a.bits > 0 && a.bits < 32 && v >= (1L << (a.bits - 1))) v -= 1L << a.bits;   // signed fields
                tscxVals[i] = a.max > a.min ? (int)Math.Max(0, Math.Min(255, Math.Round((v - a.min) * 255.0 / (a.max - a.min)))) : 0;
              }
              uint len = (uint)us.Length;
              if (HidP_GetUsages(HIDP_INPUT, 9, 0, us, ref len, pp, rep, (uint)rep.Length) == HIDP_OK) { tscxButtons.Clear(); for (int i = 0; i < len; i++) tscxButtons.Add(us[i]); }
            }
            try { TscxInput(); } catch (Exception e) { tscxState = "error: " + e.Message; }
          }
        }
        tscxState = "the TSC-X was unplugged";
      }
    }

    // the mapping: lever -> axis index (-1: none), inverted
    // a lever's input: R8Hook.ini's tscx.<lever> (none: at rest), else the default by the axis's name - throttle X, train
    // brake Y, independent Z (Bart, 2026-12-02; the TSC-X reports them Z, Y, X)
    static readonly Dictionary<string, string> TSCX_DEFAULT = new Dictionary<string, string> { { "throttle", "X" }, { "train", "Y" }, { "indep", "Z" } };
    static int TscxMap(string lever, out bool inv) {
      inv = false; var s = IniStr("tscx." + lever);
      if (s == "none") return -1;
      // a default lever inverted (Bart, 2026-12-02: the TSC-X's levers rest at their low end, the game's release and idle high)
      if (s == null) { inv = true; string nm; if (!TSCX_DEFAULT.TryGetValue(lever, out nm)) return -1; var ax = tscxAxes; for (int k = 0; k < ax.Count; k++) if (ax[k].name == nm) return k; return -1; }
      inv = s.EndsWith("!"); int v; return int.TryParse(s.TrimEnd('!'), out v) ? v : -1;
    }
    // a lever with no axis: at its resting point of the game's calibration (KR.P, SA: idle, release, off; the reverser
    // between forward and reverse)
    static byte TscxRest(string lever) {
      var sa = F(T("A.KR"), "P").GetValue(null); if (sa == null) return 0;
      Func<string, int> f = n => Convert.ToInt32(F(sa.GetType(), n).GetValue(sa));
      switch (lever) {
        case "reverser": return (byte)((f("EP") + f("XP")) / 2);
        case "throttle": return (byte)f("VL");
        case "train": return (byte)f("JL");
        case "indep": return (byte)f("AP");
        case "front": return (byte)f("RP");
        case "rear": return (byte)f("HP");
        default: return 0;
      }
    }

    // on the game's thread each tick: our device in the game's RailDriver slot (again when the game made a new GKP: "Use
    // RailDriver" re-runs KR.V), and the TSC-X's state put into its ring as a RailDriver report
    static void TscxTick() {
      // a submenu of the game's Controls menu (beside its RailDriver): Use TSC-X (checked: it stands in; off until enabled,
      // tscx=1) and Configure... (the dialog: TscxConfigure); made again with each session's menus
      var hm = F(T("A.CVP"), "I").GetValue(null) == null ? null : MenusTop("Controls");
      if (hm != null && !ReferenceEquals(hm, tscxParent)) {
        tscxParent = hm;
        var sub = Activator.CreateInstance(hm.GetType()); Prop(sub, "Header", "TSC-X");
        var hi = hm.GetType().GetProperty("Items").GetValue(hm, null);
        hi.GetType().GetMethods().First(m => m.Name == "Add" && m.GetParameters().Length == 1).Invoke(hi, new[] { sub });
        tscxItem = GfxItem(sub, "Use TSC-X", IniIs("tscx", "1"), "TscxClick");
        var cfg = GfxItem(sub, "Configure...", false, "TscxConfigure"); Prop(cfg, "IsCheckable", false); Prop(cfg, "StaysOpenOnClick", false);
      }
      TscxDialogUpdate();
      if (!IniIs("tscx", "1")) return;
      TscxStart();
      int na; lock (tscxLock) na = tscxAxes.Count;
      if (na == 0) return;                                               // no TSC-X (yet)
      var kr = T("A.KR"); var gkp = F(kr, "L").GetValue(null);
      if (gkp == null) return;
      var gt = gkp.GetType(); var hgF = F(gt, "HG");
      var hg = hgF.GetValue(gkp);
      if (hg != null && !ReferenceEquals(hg, tscxDev)) return;             // a real RailDriver: the game's own
      if (!ReferenceEquals(gkp, tscxFor)) {
        if (tscxDev == null) {
          // made whole before it is kept (a half-made one had stood in with no ring)
          var pt = hgF.FieldType;                                         // PIEHid64Net.PIEDevice
          var dev = Activator.CreateInstance(pt, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
            new object[] { "R8Hook TSC-X", 0x5F3L, 210L, 1L, 4L, 12L, (long)RD_REPORT, 0L, "R8Hook", "TSC-X as RailDriver" }, null);
          var rf = pt.GetField("readRing", Any); var ringT = rf.FieldType;  // RngBuf2n.RngBuf2
          var ring = Activator.CreateInstance(ringT, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, new object[] { 128, RD_REPORT }, null);
          rf.SetValue(dev, ring);
          pt.GetField("connected", Any).SetValue(dev, true);
          tscxPut = ringT.GetMethod("put", Any); tscxRing = ring; tscxDev = dev;
        }
        hgF.SetValue(gkp, tscxDev);
        gt.GetProperty("okForUse", Any).GetSetMethod(true).Invoke(gkp, new object[] { true });
        // the game's "Use RailDriver" (CVP.K.AG) on with it (OverheadOptionsMenu.cs:1792: AG = KR.V(true))
        var K = F(T("A.CVP"), "K").GetValue(null); F(K.GetType(), "AG").SetValue(K, true);
        tscxFor = gkp;
        Log("TSC-X stands in as the RailDriver");
      }
      TscxRefresh();
      TscxSend(true);
    }

    // ---- the state the reader's thread works from, made on the game's thread each tick: the levers' axes, the game's
    // RailDriver calibration (KR.P: IA.cs), the buttons' functions, the window open, the cab control device
    static int[] tscxLevAx = new int[0]; static bool[] tscxLevInv = new bool[0];
    static int[] tscxCal;                                                 // VL GL OL ZL, reverser EP XP, JL, AP, front RP QP, rear HP SP, bail LL, train emergency ML, independent full WL
    static Dictionary<int, List<int>> tscxFnOf = new Dictionary<int, List<int>>();
    static readonly int[] tscxFnPos = new int[TSCX_FNS.Length];
    static HashSet<int> tscxPrev = new HashSet<int>();
    static volatile bool tscxDlgOpen, tscxLive, tscxBail; static volatile int tscxRev;   // the reverser by its buttons: -1 reverse, 0 neutral, 1 forward
    static System.Net.Sockets.UdpClient tscxUdp; static int tscxUdpTo; static object tscxOwnUdp; static Type tscxMsgT;
    static MethodInfo tscxClear, tscxEmpty; static int tscxLastPut;
    static int TscxFnButton(int i) {
      var f = TSCX_FNS[i]; if (f.msg == null) return 0;
      var s = IniStr("tscx.fn." + f.msg); int b;
      if (s == "none") return 0;
      if (s != null && int.TryParse(s, out b)) return b;
      return TSCX_FN_DEFAULT.TryGetValue(f.msg, out b) ? b : 0;
    }
    static void TscxRefresh() {
      tscxDlgOpen = tscxDlg != null && (bool)tscxDlg.GetType().GetProperty("IsVisible", Any).GetValue(tscxDlg, null);
      var ax = new int[TSCX_LEVERS.Length]; var inv = new bool[TSCX_LEVERS.Length];
      for (int i = 0; i < TSCX_LEVERS.Length; i++) ax[i] = TscxMap(TSCX_LEVERS[i], out inv[i]);
      tscxLevAx = ax; tscxLevInv = inv;
      var sa = F(T("A.KR"), "P").GetValue(null);
      if (sa != null) { Func<string, int> c = n => Convert.ToInt32(F(sa.GetType(), n).GetValue(sa));
        tscxCal = new[] { c("VL"), c("GL"), c("OL"), c("ZL"), c("EP"), c("XP"), c("JL"), c("AP"), c("RP"), c("QP"), c("HP"), c("SP"), c("LL"), c("ML"), c("WL") }; }
      var fo = new Dictionary<int, List<int>>();
      for (int i = 0; i < TSCX_FNS.Length; i++) { int b = TscxFnButton(i); if (b <= 0) continue; List<int> l; if (!fo.TryGetValue(b, out l)) fo[b] = l = new List<int>(); l.Add(i); }
      tscxFnOf = fo;
      // the cab control device: the player's own (Options, the game's UDP port CVP.K.LY) when on, else ours in its slot
      var slot = T("A.YM").GetFields(Any).First(f => f.IsStatic && f.FieldType.Name == "CabControlDevice_UDP");
      var cur = slot.GetValue(null);
      bool ok = cur != null && (bool)cur.GetType().GetProperty("OkForUse").GetValue(cur, null);
      if (!ok) {
        if (tscxOwnUdp == null) {
          var log = T("A.VYP").GetFields(Any).First(f => f.IsStatic && f.FieldType.Name == "ILog").GetValue(null);
          tscxOwnUdp = Activator.CreateInstance(slot.FieldType, log, TSCX_UDP_PORT);
          Log("TSC-X: the game's cab control device on port " + TSCX_UDP_PORT);
        }
        slot.SetValue(null, tscxOwnUdp); tscxUdpTo = TSCX_UDP_PORT;
      } else tscxUdpTo = ReferenceEquals(cur, tscxOwnUdp) ? TSCX_UDP_PORT : Convert.ToInt32(F(F(T("A.CVP"), "K").GetValue(null).GetType(), "LY").GetValue(F(T("A.CVP"), "K").GetValue(null)));
      if (tscxUdp == null) tscxUdp = new System.Net.Sockets.UdpClient();
      if (tscxMsgT == null) tscxMsgT = slot.FieldType.Assembly.GetType("RunEight.UDP_IO_MessageType", true);
      if (tscxClear == null && tscxRing != null) { tscxClear = tscxRing.GetType().GetMethod("clear", Any); tscxEmpty = tscxRing.GetType().GetMethod("IsEmpty", Any); }
      tscxLive = tscxPut != null;
    }
    static void TscxOff() {                                               // the game's keyboard control back, our device out
      tscxLive = false;
      var gkp = F(T("A.KR"), "L").GetValue(null);
      if (gkp != null && ReferenceEquals(F(gkp.GetType(), "HG").GetValue(gkp), tscxDev)) {
        F(gkp.GetType(), "HG").SetValue(gkp, null); gkp.GetType().GetProperty("okForUse", Any).GetSetMethod(true).Invoke(gkp, new object[] { false });
      }
      tscxFor = null;
      if (tscxOwnUdp != null) {
        var slot = T("A.YM").GetFields(Any).First(f => f.IsStatic && f.FieldType.Name == "CabControlDevice_UDP");
        if (ReferenceEquals(slot.GetValue(null), tscxOwnUdp)) slot.SetValue(null, null);
        tscxOwnUdp.GetType().GetMethod("Shutdown").Invoke(tscxOwnUdp, null); tscxOwnUdp = null;
      }
    }

    // the RailDriver report, from the reader's thread at each change (at most every 15 ms) and each tick: the levers; the
    // bail and headlights from their functions; the buttons' bits clear. The ring cleared first: the game reads the
    // latest, not a queue. None while the window is open: the game keeps the levers where they were
    static void TscxSend(bool force) {
      var c = tscxCal; if (!tscxLive || tscxDlgOpen || c == null || tscxClear == null) return;
      int now = Environment.TickCount; if (!force && unchecked(now - tscxLastPut) < 15) return; tscxLastPut = now;
      int[] vals; lock (tscxLock) vals = (int[])tscxVals.Clone();
      var ax = tscxLevAx; var inv = tscxLevInv;
      Func<int, int> val = li => li < ax.Length && ax[li] >= 0 && ax[li] < vals.Length ? (inv[li] ? 255 - vals[ax[li]] : vals[ax[li]]) : -1;
      Func<double, byte> B = v => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
      var r = new byte[RD_REPORT];
      // each lever as how far it is from its rest (0..1), put on the game's own calibration (IA.cs): the train brake from
      // release JL to emergency ML, the independent from release AP to full WL, the reverser from reverse XP to forward
      // EP (IA.T: under EP + 10 forward); a reverser with no lever by its buttons
      int rv = val(0), tb = val(3), ib = val(4), th = val(1), db = val(2);
      int rev = tscxRev;
      r[1] = rv >= 0 ? B(c[5] + (c[4] - c[5]) * rv / 255.0) : B(rev > 0 ? c[4] : rev < 0 ? c[5] : (c[4] + c[5]) / 2.0);
      r[3] = B(tb >= 0 ? c[6] + (c[13] - c[6]) * tb / 255.0 : c[6]);
      r[4] = B(ib >= 0 ? c[7] + (c[14] - c[7]) * ib / 255.0 : c[7]);
      // throttle and dynamic brake, two TSC-X levers on the RailDriver's one (IA.cs: idle VL, full throttle GL, dynamic
      // from OL to full ZL): the throttle off idle wins; else the dynamic brake off its rest; else idle
      float t = th >= 0 ? th / 255f : 0, d = db >= 0 ? db / 255f : 0;
      r[2] = B(t > 0.05f ? c[0] + (c[1] - c[0]) * t : d > 0.05f ? c[2] + (c[3] - c[2]) * d : c[0]);
      r[5] = tscxBail ? (byte)c[12] : (byte)0;
      int pf = TscxPos("rd:front"), pr = TscxPos("rd:rear");
      r[6] = B(c[8] + (c[9] - c[8]) * pf / 2.0); r[7] = B(c[10] + (c[11] - c[10]) * pr / 2.0);
      lock (tscxRing) { if (!(bool)tscxEmpty.Invoke(tscxRing, null)) tscxClear.Invoke(tscxRing, null); tscxPut.Invoke(tscxRing, new object[] { r }); }
    }
    static int TscxPos(string msg) { for (int i = 0; i < TSCX_FNS.Length; i++) if (TSCX_FNS[i].msg == msg) return tscxFnPos[i]; return 0; }
    // the buttons, from the reader's thread: each change to its functions - a push button pressed / released, a switch
    // flipped or stepped on each press - then the report
    static void TscxInput() {
      HashSet<int> now; lock (tscxLock) now = new HashSet<int>(tscxButtons);
      var prev = tscxPrev; tscxPrev = now;
      bool rd = false;
      if (tscxLive && !tscxDlgOpen) {
        var fo = tscxFnOf;
        foreach (var b in now.Union(prev).ToList()) {
          bool down = now.Contains(b); if (down == prev.Contains(b)) continue;
          List<int> fl; if (!fo.TryGetValue(b, out fl)) continue;
          foreach (var i in fl) {
            var f = TSCX_FNS[i];
            if (f.n == 0) {
              if (f.msg == "rd:bail") { tscxBail = down; rd = true; }
              else if (f.msg == "rd:revf" || f.msg == "rd:revb") { if (down) { tscxRev = Math.Max(-1, Math.Min(1, tscxRev + (f.msg == "rd:revf" ? 1 : -1))); rd = true; } }
              else TscxFnSend(f.msg, down ? 1 : 0);
            }
            else if (down) {
              tscxFnPos[i] = f.n == 1 ? 1 - tscxFnPos[i] : (tscxFnPos[i] + 1) % f.n;
              if (f.msg.StartsWith("rd:")) rd = true; else TscxFnSend(f.msg, tscxFnPos[i]);
            }
          }
        }
      }
      TscxSend(rd);
    }
    // one function as the game's cab control device reads it (CabControlDevice_UDP.C): header 0xE0 (input, with its
    // sound), the type high and low, the value, the XOR of the others
    static void TscxFnSend(string msg, int v) {
      var u = tscxUdp; if (u == null || tscxMsgT == null || tscxUdpTo == 0) return;
      int t = Convert.ToInt32(Enum.Parse(tscxMsgT, msg));
      var p = new byte[] { 0xE0, (byte)(t >> 8), (byte)t, (byte)v, 0 };
      p[4] = (byte)(p[0] ^ p[1] ^ p[2] ^ p[3]);
      u.Send(p, p.Length, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, tscxUdpTo));
    }
    // (no Opacity on its elements: Noesis then drew none of the window in DI's offscreen render; plain TextBlocks take no
    // colour from the theme, so theirs is set)
    // the TSC-X window (Controls > TSC-X > Configure...): a DI window (the game's Noesis dialog, KI.cs:857-888) shown as
    // its others; its XAML ours (R8TscxMenu.xaml, served by R8XamlProvider), its root class the game's PauseMenu
    // (PauseMenu.cs: Init, Shown, Hidden, Process all empty; ConnectEvent false), so every control is wired here. Two
    // pages by the tabs at its top: Levers - per lever its TSC-X input (or none: at rest), Invert, the value live;
    // Functions - per cab function the TSC-X button that gives it
    const string TSCX_XAML = @"<UserControl x:Class=""RunEight.PauseMenu"" xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
  xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" Width=""640"" Height=""540"" Name=""MainControl"" Foreground=""#FFE9E6DF"">
  <Viewbox Stretch=""Fill"" UseLayoutRounding=""False"">
    <Canvas Width=""640"" Height=""540"" Background=""{StaticResource CanvasBgBrush}"">
      <Label Name=""MenuLabel"" Content=""TSC-X"" FontSize=""22"" HorizontalContentAlignment=""Center"" Width=""640""/>
      <TextBlock Name=""TscxStatus"" Canvas.Left=""20"" Canvas.Top=""44"" Width=""600"" FontSize=""14"" Foreground=""#FFE9E6DF""/>
      <CheckBox Name=""TscxUse"" Content=""Use TSC-X"" Canvas.Left=""20"" Canvas.Top=""70"" FontSize=""14""/>
      <Rectangle Canvas.Left=""20"" Canvas.Top=""129"" Width=""600"" Height=""1"" Fill=""#FF3A3D42""/>
      <Button Name=""TscxTabL"" Content=""Levers"" Canvas.Left=""20"" Canvas.Top=""100"" Width=""90"" Height=""28"" FontSize=""15"" Cursor=""Hand"">
        <Button.Template><ControlTemplate TargetType=""Button""><Border Background=""Transparent""><ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/></Border></ControlTemplate></Button.Template>
      </Button>
      <Button Name=""TscxTabF"" Content=""Functions"" Canvas.Left=""114"" Canvas.Top=""100"" Width=""100"" Height=""28"" FontSize=""15"" Cursor=""Hand"">
        <Button.Template><ControlTemplate TargetType=""Button""><Border Background=""Transparent""><ContentPresenter HorizontalAlignment=""Center"" VerticalAlignment=""Center""/></Border></ControlTemplate></Button.Template>
      </Button>
      <Rectangle Name=""TscxUlL"" Canvas.Left=""20"" Canvas.Top=""127"" Width=""90"" Height=""3"" Fill=""#FFE9E6DF""/>
      <Rectangle Name=""TscxUlF"" Canvas.Left=""114"" Canvas.Top=""127"" Width=""100"" Height=""3"" Fill=""#FFE9E6DF""/>
      <Canvas Name=""TscxPL"" Canvas.Left=""0"" Canvas.Top=""148"" Width=""640"" Height=""300"">LEVERS</Canvas>
      <ScrollViewer Name=""TscxPF"" Canvas.Left=""20"" Canvas.Top=""140"" Width=""600"" Height=""312"" VerticalScrollBarVisibility=""Auto"" Visibility=""Collapsed"">
        <StackPanel>FUNCTIONS</StackPanel>
      </ScrollViewer>
      <TextBlock Name=""TscxButtons"" Canvas.Left=""20"" Canvas.Top=""462"" Width=""600"" FontSize=""14"" Foreground=""#FFE9E6DF""/>
      <Button Name=""TscxClose"" Content=""Close"" Canvas.Left=""536"" Canvas.Top=""494"" Width=""84"" Height=""30""/>
    </Canvas>
  </Viewbox>
</UserControl>";
    static string TscxXaml() {
      var lev = new System.Text.StringBuilder();
      for (int i = 0; i < TSCX_LEVERS.Length; i++) {
        int y = i * 36;
        lev.Append("<TextBlock Canvas.Left=\"20\" Canvas.Top=\"" + (y + 5) + "\" Width=\"190\" FontSize=\"14\" Foreground=\"#FFE9E6DF\" Text=\"" + TSCX_NAMES[i] + "\"/>");
        lev.Append("<ComboBox Name=\"TscxIn" + i + "\" Canvas.Left=\"215\" Canvas.Top=\"" + y + "\" Width=\"170\" Height=\"28\" FontSize=\"14\"/>");
        lev.Append("<CheckBox Name=\"TscxInv" + i + "\" Content=\"Invert\" Canvas.Left=\"398\" Canvas.Top=\"" + (y + 5) + "\" FontSize=\"14\"/>");
        lev.Append("<ProgressBar Name=\"TscxBar" + i + "\" Canvas.Left=\"480\" Canvas.Top=\"" + (y + 8) + "\" Width=\"140\" Height=\"12\" Minimum=\"0\" Maximum=\"255\"/>");
      }
      var fn = new System.Text.StringBuilder();
      for (int i = 0; i < TSCX_FNS.Length; i++) {
        var f = TSCX_FNS[i];
        // a category: its name larger, space above it, a rule under it; its functions indented under it
        if (f.msg == null) {
          fn.Append("<TextBlock Margin=\"0," + (i == 0 ? 4 : 22) + ",0,4\" FontSize=\"17\" FontWeight=\"Bold\" Foreground=\"#FFE9E6DF\" Text=\"" + f.name + "\"/>");
          fn.Append("<Rectangle Height=\"1\" Margin=\"0,0,16,8\" Fill=\"#FF3A3D42\"/>"); continue;
        }
        fn.Append("<StackPanel Orientation=\"Horizontal\" Margin=\"14,4,0,4\"><TextBlock Width=\"290\" FontSize=\"15\" Foreground=\"#FFE9E6DF\" VerticalAlignment=\"Center\" Text=\"" + f.name.Replace("&", "&amp;") + "\"/>");
        fn.Append("<ComboBox Name=\"TscxFn" + i + "\" Width=\"170\" Height=\"28\" FontSize=\"14\"/></StackPanel>");
      }
      lev.Append("<TextBlock Canvas.Left=\"20\" Canvas.Top=\"" + (TSCX_LEVERS.Length * 36 + 14) + "\" Width=\"600\" FontSize=\"13\" Foreground=\"#FF9C9A94\" Text=\"The levers follow the game&apos;s RailDriver calibration: Controls &gt; RailDriver &gt; Calibrate.\"/>");
      return TSCX_XAML.Replace("LEVERS", lev.ToString()).Replace("FUNCTIONS", fn.ToString());
    }
    static object tscxDlg; static Noesis.UserControl tscxRoot; static int tscxBuilt = -1; static bool tscxFilling, tscxFnBuilt;
    static void TscxConfigure(object item, object args) {
      try {
        TscxStart();
        if (tscxDlg == null) {
          UiProviderOn();                                                // R8TscxMenu.xaml served even with Bart's UI Style off
          Type di = T("A.KI").Assembly.GetType(TN("A.DI") + "`1", true).MakeGenericType(T("RunEight.PauseMenu")), ci = T("A.CI");
          var ctor = di.GetConstructors(Any).First(c => c.GetParameters().Length == 7);
          tscxDlg = ctor.Invoke(new object[] { 640, 540, "R8TscxMenu.xaml", EnumNew(ci, "O"), false, 0, false });
          tscxRoot = (Noesis.UserControl)di.GetProperty("ChildControl", Any).GetValue(tscxDlg, null);
          ((Noesis.CheckBox)tscxRoot.FindName("TscxUse")).Click += (s, e) => { try { TscxUse(((Noesis.CheckBox)s).IsChecked == true); } catch (Exception x) { Log("TSC-X: " + x.Message); } };
          ((Noesis.Button)tscxRoot.FindName("TscxClose")).Click += (s, e) => TscxShow(false);
          ((Noesis.Button)tscxRoot.FindName("TscxTabL")).Click += (s, e) => TscxPage(false);
          ((Noesis.Button)tscxRoot.FindName("TscxTabF")).Click += (s, e) => TscxPage(true);
          for (int i = 0; i < TSCX_LEVERS.Length; i++) {
            int li = i;
            ((Noesis.ComboBox)tscxRoot.FindName("TscxIn" + i)).SelectionChanged += (s, e) => TscxSave(li);
            ((Noesis.CheckBox)tscxRoot.FindName("TscxInv" + i)).Click += (s, e) => TscxSave(li);
          }
          for (int i = 0; i < TSCX_FNS.Length; i++) {
            if (TSCX_FNS[i].msg == null) continue; int fi = i;
            ((Noesis.ComboBox)tscxRoot.FindName("TscxFn" + i)).SelectionChanged += (s, e) => TscxFnSave(fi);
          }
          tscxBuilt = -1; tscxFnBuilt = false;
          TscxPage(false);
        }
        TscxShow(true);
      } catch (Exception e) { Log("TSC-X dialog: " + (e.InnerException ?? e).Message); }
    }
    static void TscxPage(bool functions) {
      tscxRoot.FindName("TscxPL").GetType().GetProperty("Visibility").SetValue(tscxRoot.FindName("TscxPL"), functions ? Noesis.Visibility.Collapsed : Noesis.Visibility.Visible, null);
      tscxRoot.FindName("TscxPF").GetType().GetProperty("Visibility").SetValue(tscxRoot.FindName("TscxPF"), functions ? Noesis.Visibility.Visible : Noesis.Visibility.Collapsed, null);
      // the tabs: the page's bright and underlined, the other dim
      var on = new Noesis.SolidColorBrush(new Noesis.Color { A = 255, R = 0xE9, G = 0xE6, B = 0xDF }); var off = new Noesis.SolidColorBrush(new Noesis.Color { A = 255, R = 0x9C, G = 0x9A, B = 0x94 });
      ((Noesis.Button)tscxRoot.FindName("TscxTabL")).Foreground = functions ? off : on;
      ((Noesis.Button)tscxRoot.FindName("TscxTabF")).Foreground = functions ? on : off;
      ((Noesis.UIElement)tscxRoot.FindName("TscxUlL")).Visibility = functions ? Noesis.Visibility.Hidden : Noesis.Visibility.Visible;
      ((Noesis.UIElement)tscxRoot.FindName("TscxUlF")).Visibility = functions ? Noesis.Visibility.Visible : Noesis.Visibility.Hidden;
    }
    // shown or hidden as the game does its own (KI.YV: the current menu hidden, or this one made current and shown)
    static void TscxShow(bool show) {
      if (tscxDlg == null) return;
      bool vis = (bool)tscxDlg.GetType().GetProperty("IsVisible", Any).GetValue(tscxDlg, null);
      if (vis == show) return;
      var ki = T("A.KI");
      ki.GetMethods(Any).First(m => Is(m, "YV") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsAssignableFrom(tscxDlg.GetType())).Invoke(null, new[] { tscxDlg });
    }
    static void TscxSave(int i) {
      if (tscxFilling || tscxRoot == null) return;
      int ax = ((Noesis.ComboBox)tscxRoot.FindName("TscxIn" + i)).SelectedIndex - 1; bool inv = ((Noesis.CheckBox)tscxRoot.FindName("TscxInv" + i)).IsChecked == true;
      IniSaveStr("tscx." + TSCX_LEVERS[i], ax < 0 ? "none" : ax + (inv ? "!" : ""));
    }
    static void TscxFnSave(int i) {
      if (tscxFilling || tscxRoot == null) return;
      int b = ((Noesis.ComboBox)tscxRoot.FindName("TscxFn" + i)).SelectedIndex;
      IniSaveStr("tscx.fn." + TSCX_FNS[i].msg, b <= 0 ? "none" : b.ToString());
    }
    // each tick while shown: the choices once the device is read, the values live
    static void TscxDialogUpdate() {
      if (tscxDlg == null || tscxRoot == null || !(bool)tscxDlg.GetType().GetProperty("IsVisible", Any).GetValue(tscxDlg, null)) return;
      List<TscxAxis> axes; int[] vals; int[] pressed;
      lock (tscxLock) { axes = tscxAxes; vals = (int[])tscxVals.Clone(); pressed = tscxButtons.OrderBy(x => x).ToArray(); }
      ((Noesis.TextBlock)tscxRoot.FindName("TscxStatus")).Text = tscxState;
      ((Noesis.CheckBox)tscxRoot.FindName("TscxUse")).IsChecked = IniIs("tscx", "1");
      ((Noesis.TextBlock)tscxRoot.FindName("TscxButtons")).Text = "Buttons pressed: " + (pressed.Length == 0 ? "none" : string.Join(", ", pressed));
      tscxFilling = true;
      try {
        for (int i = 0; i < TSCX_LEVERS.Length; i++) {
          var cb = (Noesis.ComboBox)tscxRoot.FindName("TscxIn" + i); bool inv; int m = TscxMap(TSCX_LEVERS[i], out inv);
          if (tscxBuilt != axes.Count) { cb.Items.Clear(); cb.Items.Add("None"); foreach (var a in axes) cb.Items.Add(a.name); }
          int want = m >= 0 && m < axes.Count ? m + 1 : 0; if (cb.SelectedIndex != want) cb.SelectedIndex = want;
          ((Noesis.CheckBox)tscxRoot.FindName("TscxInv" + i)).IsChecked = inv;
          ((Noesis.ProgressBar)tscxRoot.FindName("TscxBar" + i)).Value = m >= 0 && m < vals.Length ? (inv ? 255 - vals[m] : vals[m]) : 0;
        }
        tscxBuilt = axes.Count;
        for (int i = 0; i < TSCX_FNS.Length; i++) {
          if (TSCX_FNS[i].msg == null) continue;
          var cb = (Noesis.ComboBox)tscxRoot.FindName("TscxFn" + i);
          if (!tscxFnBuilt) { cb.Items.Clear(); cb.Items.Add("None"); for (int b = 1; b <= TSCX_BUTTONS; b++) cb.Items.Add("Button " + b); }
          int want = Math.Min(TSCX_BUTTONS, TscxFnButton(i)); if (cb.SelectedIndex != want) cb.SelectedIndex = want;
        }
        tscxFnBuilt = true;
      } finally { tscxFilling = false; }
    }
    static void TscxUse(bool on) {
      IniSave("tscx", on); if (tscxItem != null) Prop(tscxItem, "IsChecked", on);
      if (!on) TscxOff();
    }
    static void TscxClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("tscx", on);
        if (!on) TscxOff();
      } catch (Exception e) { Log("TSC-X: " + (e.InnerException ?? e).Message); }
    }
  }
}
#endif
