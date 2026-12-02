// R8Hook.dll: loaded into Run-8 Train Simulator V3.exe by the dxgi.dll beside it (dxgi.c, hookload.h), to drive the
// game for reference shots to compare the port with. It listens on 127.0.0.1:8795 only (nothing leaves the machine)
// for one-line commands, and logs every one to run8hook.log beside the exe. It reads and sets the game's own fields
// by reflection; nothing on disk is changed but the log and the game's own ScreenShots\ folder.
//   ping                                  -> ok R8Hook 1
//   loading                               -> ok idle|busy threads <n> near <n> distant <n> paused <bool>   (NE.J, QNP.F / Q, NE.L)
//   where                                 -> ok <tile x> <tile z> <x> <y> <z> <pitch deg> <yaw deg> <fov deg>   (the camera)
//   fov <deg>                             -> ok   its vertical field of view (GA.FOVDeg)
//   cam <tx> <tz> <x> <y> <z> <pitch> <yaw> -> ok   the free camera there (GA: WL none, TileXZ, D, QP; GA.CV)
//   shot [keep]                           -> ok <png>   the game's own screenshot (RS.V, RS.YP: .\ScreenShots\)
//   start <region> [scenario]             -> ok loading ..   a session (VYP.VG's start, without hosting a server)
//   time <yyyy-mm-ddThh:mm:ss>            -> ok <clock>   the game's clock, as its options menu sets it
//   spawn | spawnai <train save>          -> ok spawning ..   the Load/Save menu's Spawn / Spawn As AI (DR.D)
//   trains                                -> ok | <id> <type> takeable <bool> cars <n> <unit> mph <v> | ..   (JDP.YP)
//   take <id>                             -> ok   the train made the player's, as a click on it does (JDP.XP)
//   engines [start|run|stop]              -> ok | <unit> QK .. HF .. QF .. SF .. LD VD GD PD .. | ..   (the cab's controls)
//   handbrakes on|off                     -> ok   the player's train's handbrakes (LeftShift+F5 / F5: JDP.EP)
//   drive [<rev> <notch> <train> <indy>]  -> ok rev .. notch .. train .. indy .. mph .. MR .. ER .. BP .. BC .. handbrakes ..
//   ds [<route name or id>]               -> ok | <route id> | ..  /  ok ds <id>   the dispatcher's screens; one opened
//   watch <s> <path>.. | watchlog         -> ok watching / ok <n> | <t> <path> <value> | .. ||   read only, each path every
//                                            5 ms, a line on each change (<Type>:<chain>, mine.<chain>, new.<chain>, train<id>.<chain>)
//   switches [n] | switch <route|id>      -> ok | <route|id> thrown <bool> armed <bool> m <metres> | ..   (MRP.G's NTP)
//   throw <route|id>                      -> ok <route|id> thrown .. armed True   armed as a click arms it (NTP.OP)
//   statics <type>                        -> ok | <field> <type> <value or count> | ..   read only, for finding things
//   get <path> | set <path> <value>       -> ok <value>   any field or property by a watch path; set writes back through structs
//   hold <path> <value> | unhold [<path>] | holds   a value set again every 5 ms (what the game works out each frame)
//   call <type> <method>[:<return type>] [args] -> ok <result>   a static method, the overload the arguments parse as
//   stations                              -> ok day <d> | <i> <name> m <metres> low=.. storm=.. .. stormnow <bool> | ..
//   today <i|near|all> key=value ..       -> ok ..   today's weather of stations (FZP.K[i].V[day]), the WX mode Auto, FZP.I
//   beds [on|off]                         -> ok ..   our Options > Graphics > Turnout Beds (on by default, R8Hook.ini
//                                            beds=0): the port's merged turnout beds (tools/r8bedexport.js) in the loaded tiles
// The game's names (cache/decompiled): CVP.I (RDP) .L the camera (GA): WL the unit it rides (null: free), TileXZ its
// tile, D its place in the tile, QP pitch / yaw / roll in radians, HP its free-flight speed, XP orbiting; VYP.FP the
// game (RS) whose bool V asks for a screenshot at the end of the next frame (RS.cs:2548, 2977).
using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Collections.Generic;

namespace R8Hook {
  public static partial class Hook {
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static string dir = "";
    static readonly System.Collections.Generic.List<string> watchLog = new System.Collections.Generic.List<string>();

    public static int Start(string arg) {
      dir = arg ?? "";
      Log("started in " + Path.GetFileName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName));
      LoadNames();
#if PUBLIC
      // the public build (github.com/bartbrinkman/run8-mods): the command port only when R8Hook.ini
      // says control=1
      if (IniIs("control", "1")) new Thread(Serve) { IsBackground = true, Name = "R8Hook" }.Start();
      else Log("command port off (R8Hook.ini: control=1 to turn it on)");
#else
      new Thread(Serve) { IsBackground = true, Name = "R8Hook" }.Start();
#endif
      new Thread(BedsLoop) { IsBackground = true, Name = "R8Hook beds" }.Start();
#if GFX
      new Thread(GfxLoop) { IsBackground = true, Name = "R8Hook graphics" }.Start();   // Bart's Highball: R8Gfx.cs, R8Relief.cs
#endif
      return 0;
    }

    static void Log(string s) {
      try { File.AppendAllText(Path.Combine(dir, "run8hook.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " R8Hook: " + s + "\r\n"); }
      catch { }
    }

    static void Serve() {
      TcpListener l;
      // the port: 8795, or R8HOOK_PORT from the environment Run8 started with (a second Run8 here, a client of the first)
      int port = 8795; int.TryParse(Environment.GetEnvironmentVariable("R8HOOK_PORT") ?? "", out port); if (port <= 0) port = 8795;
      try { l = new TcpListener(IPAddress.Loopback, port); l.Start(); Log("listening on " + port); }
      catch (Exception e) { Log("cannot listen: " + e.Message); return; }
      while (true) {
        try {
          using (var c = l.AcceptTcpClient())
          using (var s = c.GetStream())
          using (var r = new StreamReader(s, Encoding.ASCII))
          using (var w = new StreamWriter(s, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" }) {
            string line;
            while ((line = r.ReadLine()) != null) {
              string reply;
              try { reply = Run(line.Trim()); }
              catch (Exception e) { reply = "err " + e.GetType().Name + ": " + e.Message; }
              Log(line.Trim() + " -> " + reply);
              w.WriteLine(reply);
            }
          }
        } catch (Exception e) { Log("connection: " + e.Message); }
      }
    }

    // The game's names here and in the commands are the ones the port read (cache/decompiled). An exe that renamed them
    // (3.6) is read through R8Hook.names beside it (tools/r8names.py --hook: C old new, F/P/M class old new, E enum old
    // new); none, the names as they are. A member of a class in the map is matched by its new name only (the
    // obfuscator reuses short names: an old one can be another member now); elsewhere by the name given.
    static readonly System.Collections.Generic.Dictionary<string, string> NC = new System.Collections.Generic.Dictionary<string, string>(), NCB = new System.Collections.Generic.Dictionary<string, string>();
    static readonly System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>> NMem = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>>();
    static readonly System.Collections.Generic.Dictionary<string, string> NEB = new System.Collections.Generic.Dictionary<string, string>();
    // "old class + old method" -> (new name, signature): the obfuscator gives one name to many overloads, and 3.6 added
    // methods beside them (QBA.AA(int), the display name, beside MRP.PP(int) = QBA.PA): a method is told by both
    static readonly System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string[]>> NSig = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string[]>>();
    static readonly Regex R8Obf = new Regex(@"\b[A-Z][A-Z0-9_]{0,3}\b");
    static readonly System.Collections.Generic.Dictionary<Type, string> R8Kw = new System.Collections.Generic.Dictionary<Type, string> {
      { typeof(int), "int" }, { typeof(string), "string" }, { typeof(bool), "bool" }, { typeof(float), "float" }, { typeof(double), "double" },
      { typeof(void), "void" }, { typeof(byte), "byte" }, { typeof(long), "long" }, { typeof(uint), "uint" }, { typeof(object), "object" },
      { typeof(short), "short" }, { typeof(char), "char" }, { typeof(ulong), "ulong" }, { typeof(ushort), "ushort" }, { typeof(sbyte), "sbyte" }, { typeof(decimal), "decimal" } };
    // a type as the decompile writes it in a signature (tools/r8names.py norm: no spaces, the obfuscated names T)
    static string R8Type(Type t) {
      string k;
      if (R8Kw.TryGetValue(t, out k)) return k;
      if (t.IsArray) return R8Type(t.GetElementType()) + "[]";
      if (t.IsGenericType) {
        var n = t.Name.Substring(0, t.Name.IndexOf('`'));
        if (n == "Nullable") return R8Type(t.GetGenericArguments()[0]) + "?";
        return n + "<" + string.Join(",", t.GetGenericArguments().Select(R8Type)) + ">";
      }
      return t.IsNested && !t.DeclaringType.IsGenericType ? R8Type(t.DeclaringType) + "." + t.Name : t.Name;
    }
    static string R8Sig(MethodInfo m) {
      var ps = m.GetParameters().Select(p => p.IsOut ? "out" : p.ParameterType.IsByRef ? "ref"
        : p.IsDefined(typeof(ParamArrayAttribute), false) ? "params" : R8Type(p.ParameterType));
      return R8Obf.Replace(R8Type(m.ReturnType) + "(" + string.Join(",", ps) + ")", "T");
    }
    // the map compiled into the dll (build.cmd: cache/notes/R8Hook.names, tools/r8names.py --hook); a file beside the exe
    // only when the dll has none
    static void LoadNames() {
      string[] lines = null;
      using (var s = typeof(Hook).Assembly.GetManifestResourceStream("R8Hook.names"))
        if (s != null) using (var r = new StreamReader(s)) lines = r.ReadToEnd().Split(new[] { (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries);
      if (lines == null) { var p = Path.Combine(dir, "R8Hook.names"); if (!File.Exists(p)) return; lines = File.ReadAllLines(p); }
      foreach (var line in lines) {
        var w = line.Split(' ');
        if (w.Length == 3 && w[0] == "C") { NC[w[1]] = w[2]; NCB[w[2]] = w[1]; }
        else if (w.Length == 5 && w[0] == "S") {                          // a method pair with its signature (R8Sig's form)
          string key = w[1] + " " + w[2];
          if (!NSig.ContainsKey(key)) NSig[key] = new System.Collections.Generic.List<string[]>();
          NSig[key].Add(new[] { w[3], w[4] });
        }
        else if (w.Length == 4) {
          string key = w[0] + " " + w[1];                                  // F/P/M/E and the old class
          if (!NMem.ContainsKey(key)) NMem[key] = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>>();
          if (!NMem[key].ContainsKey(w[2])) NMem[key][w[2]] = new System.Collections.Generic.List<string>();
          NMem[key][w[2]].Add(w[3]);
          if (w[0] == "E") NEB[w[1] + " " + w[3]] = w[2];
        }
      }
      Log("names: " + NC.Count + " classes renamed (R8Hook.names)");
    }
    // a class's old name; a generic one by its name without the arity (SR`1 is SR, old DI: the menus' holder, 3.6)
    static string CO(string now) { string o; int g = now.IndexOf('`'); if (g > 0) now = now.Substring(0, g); return NCB.TryGetValue(now, out o) ? o : now; }
    static string TN(string name) { string n; return name.StartsWith("A.") && NC.TryGetValue(name.Substring(2), out n) ? "A." + n : name; }
    // is this member the one the old name means? its kind (F field, P property, M method) and its class's old name
    static bool Is(MemberInfo mi, string old) {
      string kind = mi is FieldInfo ? "F" : mi is PropertyInfo ? "P" : "M";
      System.Collections.Generic.List<string[]> sg;
      if (mi is MethodInfo && NSig.TryGetValue(CO(mi.DeclaringType.Name) + " " + old, out sg)) {
        var s = R8Sig((MethodInfo)mi);                                   // a pair of this signature decides
        if (sg.Any(x => x[1] == s)) return sg.Any(x => x[1] == s && x[0] == mi.Name);
      }
      System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> m;
      if (NMem.TryGetValue(kind + " " + CO(mi.DeclaringType.Name), out m) && m.ContainsKey(old)) return m[old].Contains(mi.Name);
      // a renamed class: only through the map (QDP's own GO is a bool now; XCP.GO, the speed, is its base's): the old
      // name here is another member, or none
      if (NCB.ContainsKey(mi.DeclaringType.Name)) return false;
      return mi.Name == old;
    }
    // a member's old name (the one the port cites), its own when the map has none
    static string OldName(MemberInfo mi) {
      string kind = mi is FieldInfo ? "F" : mi is PropertyInfo ? "P" : "M";
      System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> m;
      if (NMem.TryGetValue(kind + " " + CO(mi.DeclaringType.Name), out m))
        foreach (var kv in m) if (kv.Value.Contains(mi.Name)) return kv.Key;
      return NCB.ContainsKey(mi.DeclaringType.Name) ? "?" + mi.Name : mi.Name;
    }
    static string EnumOld(object v) { string o; return v is Enum && NEB.TryGetValue(CO(v.GetType().Name) + " " + v, out o) ? o : v.ToString(); }
    static object EnumNew(Type t, string old) {
      System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string>> m;
      if (NMem.TryGetValue("E " + CO(t.Name), out m) && m.ContainsKey(old)) return Enum.Parse(t, m[old][0]);
      return Enum.Parse(t, old);
    }

    static Type T(string name) {
      name = TN(name);
      foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) { var t = a.GetType(name, false); if (t != null) return t; }
      throw new Exception("type " + name + " not found");
    }
    // the obfuscator reuses names across members of one type, so fields are matched by name over the list, not GetField
    // (a base type's too: the map is per declaring class)
    static FieldInfo F(Type t, string name) {
      FieldInfo f = null;
      for (var b = t; b != null && f == null; b = b.BaseType) f = b.GetFields(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => Is(x, name));
      if (f == null) throw new Exception(t.Name + "." + name + " not found"); return f; }
    // the game's free camera at a tile and place (the cam command; cab's move to the train)
    static void CamTo(int tx, int tz, float cx, float cy, float cz, double pitch, double yaw) {
        var cam = Camera(); var ct = cam.GetType();
        var tileProp = ct.GetProperty("TileXZ", Any);
        F(ct, "WL").SetValue(cam, null);                                    // free: riding nothing
        F(ct, "XP").SetValue(cam, false);                                   // not orbiting (GA.CV's free branch)
        F(ct, "DP").SetValue(cam, true);                                    // flying: on foot (DP false) RDP sets D.Y to the
                                                                            // ground + 1.803 each frame (XNP.DL, IL 756745)
        tileProp.SetValue(cam, Activator.CreateInstance(tileProp.PropertyType, new object[] { tx, tz }), null);
        var vt = F(ct, "D").FieldType;
        F(ct, "D").SetValue(cam, V3(vt, cx, cy, cz));
        F(ct, "HP").SetValue(cam, V3(vt, 0, 0, 0));                         // no free-flight speed left over
        F(ct, "QP").SetValue(cam, V3(vt, (float)(pitch * Math.PI / 180), (float)(yaw * Math.PI / 180), 0));
        // the region's known tiles re-centered on the new tile, as QNP.IL does when the camera leaves them
        // (QNP.cs:756-765: QL(TileXZ, 62)); without it a jump beyond 62 tiles finds no tiles to stream
        var qnp = T("A.QNP");
        qnp.GetMethods(Any).First(m => Is(m, "QL") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { tileProp.PropertyType, typeof(int) }))
          .Invoke(null, new[] { tileProp.GetValue(cam, null), (object)62 });
        F(ct, "LP").SetValue(cam, true);                                    // and the near tiles rebuilt on the next frame, as
                                                                            // on a tile change (QNP: LP -> F.Clear, BL, IL, SL)
    }
    static object Camera() {
      var game = F(T("A.CVP"), "I").GetValue(null);
      if (game == null) throw new Exception("no session (CVP.I)");
      var cam = F(game.GetType(), "L").GetValue(game);
      if (cam == null) throw new Exception("no camera (CVP.I.L)");
      return cam;
    }
    // a dotted chain of fields from an object (each the first field of that name, as F)
    static object Chain(object o, string chain) {
      foreach (var n in chain.Split('.')) { if (o == null) return null; o = F(o.GetType(), n).GetValue(o); }
      return o;
    }
    static float G(object v, string axis) { return (float)v.GetType().GetField(axis).GetValue(v); }
    static object V3(Type t, float x, float y, float z) { return Activator.CreateInstance(t, new object[] { x, y, z }); }
    static string N(double v) { return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture); }
    static float P(string s) { return float.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }

    // run on the game's own thread: its window (VYP.L.OP), whose loop pumps messages, so menus and the clock are
    // touched where the game touches them
    static string OnGame(Func<string> f) {
      var vyp = F(T("A.VYP"), "L").GetValue(null);
      if (vyp == null) throw new Exception("no game (VYP.L)");
      var form = (System.Windows.Forms.Form)F(vyp.GetType(), "OP").GetValue(vyp);
      string reply = null; Exception err = null;
      var done = new ManualResetEvent(false);
      form.BeginInvoke((Action)(() => {
        try { reply = f(); } catch (TargetInvocationException e) { err = e.InnerException; } catch (Exception e) { err = e; }
        done.Set();
      }));
      if (!done.WaitOne(30000)) return "err the game's thread did not run it within 30 s";
      if (err != null) throw err;
      return reply;
    }

    // watch: a root and a chain of members (fields, else properties; [i] an index), see `watch`
    static object Walk(string path, object fresh) {
      string root, chain; int c = path.IndexOf(':');
      if (c >= 0) { root = path.Substring(0, c); chain = path.Substring(c + 1); }
      else { int d = path.IndexOf('.'); root = d < 0 ? path : path.Substring(0, d); chain = d < 0 ? "" : path.Substring(d + 1); }
      object o;
      if (root == "mine") o = F(T("A.JDP"), "LP").GetValue(null);
      else if (root == "new") { if (fresh == null) return "none yet"; o = fresh; }
      else if (root.StartsWith("train")) { int id = int.Parse(root.Substring(5)); o = null;
        foreach (var t in ((System.Collections.IDictionary)F(T("A.JDP"), "YP").GetValue(null)).Values) if ((int)F(t.GetType(), "DV").GetValue(t) == id) o = t; }
      else { var parts = chain.Split(new[] { '.' }, 2); var ty = T(root); o = Member(ty, null, parts[0]); chain = parts.Length > 1 ? parts[1] : ""; }
      foreach (var n in chain.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries)) { if (o == null) return null; o = Member(o.GetType(), o, n); }
      return o;
    }
    static object Member(Type t, object o, string n) {
      int k = -1, b = n.IndexOf('[');
      if (b >= 0) { k = int.Parse(n.Substring(b + 1, n.IndexOf(']') - b - 1)); n = n.Substring(0, b); }
      object v;
      if (n.EndsWith("()")) {                                             // a method without arguments (a buffer's GetData())
        var m = t.GetMethods(Any).FirstOrDefault(x => Is(x, n.Substring(0, n.Length - 2)) && x.GetParameters().Length == 0 && !x.IsGenericMethodDefinition && (o != null || x.IsStatic));
        if (m == null) throw new Exception(t.Name + "." + n + " not found");
        v = m.Invoke(o, null);
        if (k >= 0) v = ((System.Collections.IEnumerable)v).Cast<object>().ElementAt(k);
        return v;
      }
      FieldInfo f = null;                                                 // private fields of a base type too (XCP's under QDP)
      for (var b0 = t; b0 != null && f == null; b0 = b0.BaseType) f = b0.GetFields(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => Is(x, n) && (o != null || x.IsStatic));
      if (f != null) v = f.GetValue(o);
      else { var p = t.GetProperties(Any).FirstOrDefault(x => Is(x, n) && x.GetIndexParameters().Length == 0); if (p == null) throw new Exception(t.Name + "." + n + " not found"); v = p.GetValue(o, null); }
      if (k >= 0) { if (v is System.Collections.IDictionary) v = ((System.Collections.IDictionary)v).Values.Cast<object>().ElementAt(k); else v = ((System.Collections.IEnumerable)v).Cast<object>().ElementAt(k); }
      return v;
    }
    static string Show(object v) {
      if (v == null) return "null";
      if (v is double) return N(Math.Round((double)v, 4));
      if (v is float) return N(Math.Round((float)v, 4));
      if (v is System.Collections.ICollection && !(v is string)) return "count " + ((System.Collections.ICollection)v).Count;
      return EnumOld(v);
    }

    // set: a path as watch's (<Type>:<chain>, mine.<chain>, train<id>.<chain>; [i] an index) given a value, written
    // back up through every struct on the way (a KZP in ZTP.V, a Vector2 in it)
    static object Parse(string v, Type t) {
      var ci = System.Globalization.CultureInfo.InvariantCulture;
      if (t == typeof(string)) return v;
      if (t == typeof(bool)) return v == "1" || v.ToLower() == "true";
      if (t.IsEnum) return EnumNew(t, v);
      if (t == typeof(int)) return int.Parse(v, ci);
      if (t == typeof(long)) return long.Parse(v, ci);
      if (t == typeof(float)) return float.Parse(v, ci);
      if (t == typeof(double)) return double.Parse(v, ci);
      if (t == typeof(TimeSpan)) return TimeSpan.Parse(v, ci);
      if (!t.IsValueType && (v == "mine" || v.StartsWith("train"))) { var o = Walk(v, null); if (o != null && t.IsInstanceOfType(o)) return o; throw new Exception(v + " is not a " + t.Name); }   // call's train arguments
      if (t.IsValueType && (t.Name == "Vector2" || t.Name == "Vector3" || t.Name == "Vector4")) {
        var x = v.Split(',').Select(q => (object)float.Parse(q, ci)).ToArray();
        return Activator.CreateInstance(t, x);
      }
      throw new Exception("cannot set a " + t.Name + " from text");
    }
    static Type MemberType(Type t, object o, string n) {
      for (var b0 = t; b0 != null; b0 = b0.BaseType) { var f = b0.GetFields(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => Is(x, n) && (o != null || x.IsStatic)); if (f != null) return f.FieldType; }
      var p = t.GetProperties(Any).FirstOrDefault(x => Is(x, n) && x.GetIndexParameters().Length == 0); if (p == null) throw new Exception(t.Name + "." + n + " not found");
      return p.PropertyType;
    }
    static void Assign(Type t, object o, string n, object v) {
      for (var b0 = t; b0 != null; b0 = b0.BaseType) { var f = b0.GetFields(Any | BindingFlags.DeclaredOnly).FirstOrDefault(x => Is(x, n) && (o != null || x.IsStatic)); if (f != null) { f.SetValue(o, v); return; } }
      var p = t.GetProperties(Any).FirstOrDefault(x => Is(x, n) && x.GetIndexParameters().Length == 0); if (p == null) throw new Exception(t.Name + "." + n + " not found");
      var set = p.GetSetMethod(true); if (set == null) throw new Exception(t.Name + "." + n + " has no setter");
      set.Invoke(o, new[] { v });
    }
    // o (null: t's statics) with chain[i..] set to text; returns o (a value type's new box, for its holder to write back)
    static object SetIn(Type t, object o, string[] chain, int i, string text) {
      string n = chain[i]; int k = -1, b = n.IndexOf('[');
      if (b >= 0) { k = int.Parse(n.Substring(b + 1, n.IndexOf(']') - b - 1)); n = n.Substring(0, b); }
      bool last = i == chain.Length - 1;
      if (last && k < 0) { Assign(t, o, n, Parse(text, MemberType(t, o, n))); return o; }
      var v = Member(t, o, n);
      if (k < 0) {
        if (v == null) throw new Exception(n + " is null");
        var nv = SetIn(v.GetType(), v, chain, i + 1, text);
        if (v.GetType().IsValueType) Assign(t, o, n, nv);
        return o;
      }
      object el;
      if (v is Array) el = ((Array)v).GetValue(k); else if (v is System.Collections.IList) el = ((System.Collections.IList)v)[k];
      else throw new Exception(n + " is not an array or list");
      object ne = last ? Parse(text, el != null ? el.GetType() : typeof(string)) : SetIn(el.GetType(), el, chain, i + 1, text);
      if (last || el.GetType().IsValueType) { if (v is Array) ((Array)v).SetValue(ne, k); else ((System.Collections.IList)v)[k] = ne; }
      return o;
    }
    static void SetPath(string path, string text) {
      string root, chain; int c = path.IndexOf(':');
      if (c >= 0) { root = path.Substring(0, c); chain = path.Substring(c + 1); }
      else { int d = path.IndexOf('.'); root = d < 0 ? path : path.Substring(0, d); chain = d < 0 ? "" : path.Substring(d + 1); }
      var parts = chain.Split(new[] { '.' }, StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length == 0) throw new Exception("nothing to set in " + path);
      if (c >= 0) { SetIn(T(root), null, parts, 0, text); return; }
      object o = Walk(root, null);                                         // mine, train<id>
      if (o == null) throw new Exception(root + " is null");
      SetIn(o.GetType(), o, parts, 0, text);
    }
    // hold: paths set again every 5 ms (on the game's thread) until unhold
    static readonly System.Collections.Generic.Dictionary<string, string> holds = new System.Collections.Generic.Dictionary<string, string>();
    static Thread holder;

    // the weather stations (FZP.K, each a ZTP: R its name, Q its tile, U.Center its place, V its 366 days (KZP)) and
    // today's day of one (V[IE.DayOfYear - 1]): the KZP fields under the names the port uses
    static readonly string[][] DayKeys = {
      new[] { "low", "P" }, new[] { "high", "L" }, new[] { "dew", "V" }, new[] { "congmax", "O" }, new[] { "congmin", "J" },
      new[] { "medmax", "K" }, new[] { "medmin", "C" }, new[] { "precip", "D" }, new[] { "snow", "F" }, new[] { "upper", "R" },
      new[] { "uppertype", "T" }, new[] { "storm", "U" }, new[] { "tsstart", "H" }, new[] { "tsend", "I" }, new[] { "tsxz", "Q" }, new[] { "g", "G" } };
    static System.Collections.Generic.List<object> Stations() { return ((System.Collections.IEnumerable)F(T("A.FZP"), "K").GetValue(null)).Cast<object>().ToList(); }
    static int Today() { return (int)T("A.IE").GetProperties(Any).First(p => Is(p, "DayOfYear") && p.PropertyType == typeof(int)).GetValue(null, null) - 1; }
    static double StationDist(object s) {
      var cam = Camera(); var ct = cam.GetType();
      var ctile = ct.GetProperty("TileXZ", Any).GetValue(cam, null); var cd = F(ct, "D").GetValue(cam);
      var tile = F(s.GetType(), "Q").GetValue(s); var u = F(s.GetType(), "U").GetValue(s); var at = u.GetType().GetField("Center").GetValue(u);
      Func<object, string, int> TI = (o, k) => (int)o.GetType().GetField(k).GetValue(o);
      double dx = (TI(tile, "x") - TI(ctile, "x")) * 844.3211 + G(at, "X") - G(cd, "X");
      double dz = (TI(ctile, "z") - TI(tile, "z")) * 1026.0822 + G(at, "Z") - G(cd, "Z");
      return Math.Sqrt(dx * dx + dz * dz);
    }
    static string DayText(object day) {
      var sb = new StringBuilder();
      foreach (var k in DayKeys) { var v = F(day.GetType(), k[1]).GetValue(day); sb.Append(' ').Append(k[0]).Append('=').Append(v is float ? N(Math.Round((float)v, 3)) : v.ToString().Replace(" ", "")); }
      return sb.ToString();
    }

    static string IniPath() { return Path.Combine(dir, "R8Hook.ini"); }
    // R8Hook.ini: key=0 turns one of ours off; on when absent
    static bool IniOn(string key) { try { return !File.ReadAllLines(IniPath()).Any(l => l.Trim() == key + "=0"); } catch { return true; } }
    static bool IniIs(string key, string value) { try { return File.ReadAllLines(IniPath()).Any(l => l.Trim() == key + "=" + value); } catch { return false; } }
    static void IniSave(string key, bool on) {
      try {
        var keep = File.Exists(IniPath()) ? File.ReadAllLines(IniPath()).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith(key + "=")).ToList() : new System.Collections.Generic.List<string>();
        keep.Add(key + "=" + (on ? 1 : 0));
        File.WriteAllText(IniPath(), string.Join("\r\n", keep) + "\r\n");
      } catch (Exception e) { Log("R8Hook.ini: " + e.Message); }
    }
    static void Prop(object o, string n, object v) { o.GetType().GetProperty(n).SetValue(o, v, null); }

    // the loaded tiles (QNP.TileList), a tile's index (XNP.U) and its key "x z" (the beds' files)
    static object TileOf(object xnp) { return xnp.GetType().GetFields(Any).First(x => Is(x, "U") && x.FieldType.Name == "TileIndex").GetValue(xnp); }
    static System.Collections.IList TileList() { return (System.Collections.IList)T("A.QNP").GetProperties(Any).First(p => Is(p, "TileList")).GetValue(null, null); }
    static string TileKey(object u) { return u.GetType().GetField("x").GetValue(u) + " " + u.GetType().GetField("z").GetValue(u); }

    // Turnout Blend: the game
    // sweeps each switch leg's whole roadbed, two beds on each other through a turnout (FTP.cs:66-200). The game's beds kept;
    // per loaded tile once, BedsTile marks each piece's partner and side in its vertices and R8Relief.cs's bed shader keeps
    // each bed on its side of the midline. Needs Ground Texture Occlusion on (our bed shader). Off: the game's vertices back.
    static object bedsMenu, bedsItem;
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static int bedsTiles, bedsFlagged;
    // a vertex type's field by its VertexElement semantic (the IX fields' names change with the obfuscation)
    static FieldInfo BedField(Type ix, string sem) {
      return ix.GetFields(BindingFlags.Public | BindingFlags.Instance).First(f => f.GetCustomAttributesData().Any(a => a.AttributeType.Name == "VertexElementAttribute" && (string)a.ConstructorArguments[0].Value == sem));
    }
    static object BedsNew(object dev, Type bufT, string kind, Type et, object arr) {
      var m = bufT.GetNestedType(kind, Any).GetMethods(Any).Where(x => x.Name == "New" && x.IsGenericMethodDefinition).Select(x => x.MakeGenericMethod(et))
        .First(x => { var p = x.GetParameters(); return p.Length >= 2 && p[1].ParameterType == et.MakeArrayType(); });
      var ps = m.GetParameters(); var args = new object[ps.Length]; args[0] = dev; args[1] = arr;
      for (int i = 2; i < ps.Length; i++) args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null);
      return m.Invoke(null, args);
    }
    static Array BedsGet(object buf, Type et) { return (Array)buf.GetType().GetMethods().First(mi => mi.Name == "GetData" && mi.IsGenericMethod && mi.GetParameters().Length == 0).MakeGenericMethod(et).Invoke(buf, null); }
    static bool BedIn(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz) {
      float d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz), d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz), d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
      return !((d1 < -1e-4f || d2 < -1e-4f || d3 < -1e-4f) && (d1 > 1e-4f || d2 > 1e-4f || d3 > 1e-4f));
    }
    static int BedRoot(int[] p, int i) { while (p[i] != i) { p[i] = p[p[i]]; i = p[i]; } return i; }
    static List<object> BedMeshes(object xnp) {
      FieldInfo gF = F(T("A.FTP"), "F"), hF = F(T("A.FTP"), "R");
      return ((System.Collections.IEnumerable)F(xnp.GetType(), "LL").GetValue(xnp)).Cast<object>().Where(m => m != null && gF.GetValue(m) != null && hF.GetValue(m) != null).ToList();
    }
    // one tile's turnout beds: each bed piece (one sweep: triangles joined by shared indices) its centerline fitted - a circle,
    // a line as a 100 km circle - and its partner, the piece it lies on (a vertex inside its triangles, y within 0.5 m, not
    // end to end); its vertices carry that partner's circle (binormal) and, in the tangent's length, which edge faces it and
    // the partner's tie band; the bed shader (R8Relief.cs) keeps each bed on its own side of the midline up to the frog, a
    // crossfade past it. The 3.82-degree diverging piece is lined up with the main's ties (its v the main's, its own v's
    // offset in the tangent for a fade past the frog); the 7.5-degree pieces crossfade from the points (the pair on
    // complementary dither). false when the tile's beds are not built yet (tried again next tick); true when its work is started
    static bool BedsTile(object xnp) {
    Type ftp = T("A.FTP"), ix = T("A.NY"); FieldInfo vF = F(ftp, "F"), iF = F(ftp, "R");
    var all0 = ((System.Collections.IEnumerable)F(xnp.GetType(), "LL").GetValue(xnp)).Cast<object>().ToList();
    if (all0.Count == 0 || all0.All(m0 => iF.GetValue(m0) == null)) return false;
    var meshes = BedMeshes(xnp); var tileU = TileOf(xnp); string key = TileKey(tileU);
    Func<object, string, int> TI = (u, c) => (int)u.GetType().GetField(c).GetValue(u);
    int tX = TI(tileU, "x"), tZ = TI(tileU, "z"), nOwn = meshes.Count;
    // a switch across a tile's edge has its legs' beds on two tiles: the loaded neighbors' beds read too, moved into this tile's frame (a tile 844.3211 m east,
    // 1026.0822 m south: R8Beds.cs TX / TZ), as partners only - each tile writes its own
    var offs = new List<double[]>(); for (int m = 0; m < nOwn; m++) offs.Add(new double[] { 0, 0 });
    var nbKeys = new Dictionary<string, double[]>(); var ownerOf = new Dictionary<object, object>(); var pieceMesh = new List<int>();
    foreach (var nx in TileList().Cast<object>().ToList()) {
      if (nx == null || ReferenceEquals(nx, xnp)) continue; var nu = TileOf(nx); int dx = TI(nu, "x") - tX, dz = TI(nu, "z") - tZ;
      if (Math.Abs(dx) > 1 || Math.Abs(dz) > 1) continue;
      var oo = new double[] { dx * 844.3211059570312, -dz * 1026.0821533203125 }; nbKeys[TileKey(nu)] = oo;
      foreach (var m in BedMeshes(nx)) { meshes.Add(m); offs.Add(oo); ownerOf[m] = nx; }
    }
    FieldInfo pos = BedField(ix, "SV_Position"), tan = BedField(ix, "TANGENT"), bin = BedField(ix, "BINORMAL"), nrm = BedField(ix, "NORMAL");
    Type v3 = pos.FieldType; Func<object, string, float> G = (o, a) => (float)o.GetType().GetField(a).GetValue(o);
    var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
    var bufT = vF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
    // the game's own vertices (kept at a mesh's first pass): a tile done again when a neighbor loads starts from them
    Func<object, Array> Orig = mm => { object kept; if (bedsOrig.TryGetValue(mm, out kept)) return (Array)kept; var a0 = BedsGet(vF.GetValue(mm), ix); bedsOrig.Add(mm, a0); return a0; };
    // on the game's thread only the buffers' reads (GetData); the rest runs in the background (bedsJob) and the game's
    // thread swaps in its vertex buffers (BedsOn)
    var idsOf = new Dictionary<object, int[]>();
    // every mesh's own vertices read here, also those whose geometry is kept: after Turnout Blend off (bedsOrig dropped) the
    // background would otherwise read a GPU buffer itself (D3D11 from another thread: the game crashed on turning it on again)
    foreach (var mm in meshes) { Orig(mm); object g1; if (bedsGeo.TryGetValue(mm, out g1)) continue; idsOf[mm] = (int[])BedsGet(iF.GetValue(mm), typeof(int)); }
    var tileXnp = xnp;
    bedsJob = System.Threading.Tasks.Task.Run(() => {
    var writes = new List<object[]>();
    // each mesh's geometry read once: x, y, z, u, v and the indices of the game's own vertices, kept per mesh
    Func<object, object[]> Geo = mm => { object g0; if (bedsGeo.TryGetValue(mm, out g0)) return (object[])g0;
      var a0 = Orig(mm); int n0 = a0.Length; var gx = new float[n0]; var gy = new float[n0]; var gz = new float[n0]; var gu = new float[n0]; var gv = new float[n0];
      var uvf = BedField(ix, "TEXCOORD0"); var fx = pos.FieldType.GetField("X"); var fy = pos.FieldType.GetField("Y"); var fz = pos.FieldType.GetField("Z"); var ux = uvf.FieldType.GetField("X"); var uy = uvf.FieldType.GetField("Y");
      for (int i = 0; i < n0; i++) { var o = a0.GetValue(i); var p = pos.GetValue(o); gx[i] = (float)fx.GetValue(p); gy[i] = (float)fy.GetValue(p); gz[i] = (float)fz.GetValue(p); var uv = uvf.GetValue(o); gu[i] = (float)ux.GetValue(uv); gv[i] = (float)uy.GetValue(uv); }
      var r = new object[] { gx, gy, gz, gu, gv, idsOf[mm] }; bedsGeo.Add(mm, r); return r; };
    // a neighbor's beds within 60 m of this tile only (a tile local x 0..844, z -1026..0)
    for (int m = meshes.Count - 1; m >= nOwn; m--) {
      var g0 = Geo(meshes[m]); var gx = (float[])g0[0]; var gz = (float[])g0[2]; bool near = false;
      for (int i = 0; i < gx.Length && !near; i++) { double x = gx[i] + offs[m][0], z = gz[i] + offs[m][1]; near = x > -60 && x < 844.33 + 60 && z > -1026.09 - 60 && z < 60; }
      if (!near) { meshes.RemoveAt(m); offs.RemoveAt(m); }
    }
    int nm = meshes.Count; var VS = new Array[nm]; var IDS = new int[nm][]; var PC = new int[nm][]; var PX = new float[nm][]; var PY = new float[nm][]; var PZ = new float[nm][];
    var UU = new float[nm][]; var VV = new float[nm][];
    int pieces = 0;
    for (int m = 0; m < nm; m++) {
      var g0 = Geo(meshes[m]); var ids = (int[])g0[5]; var vs = m < nOwn ? Orig(meshes[m]) : null;
      int n = ((float[])g0[0]).Length; VS[m] = vs; IDS[m] = ids; PX[m] = new float[n]; PY[m] = (float[])g0[1]; PZ[m] = new float[n]; UU[m] = (float[])g0[3]; VV[m] = (float[])g0[4];
      for (int i = 0; i < n; i++) { PX[m][i] = (float)(((float[])g0[0])[i] + offs[m][0]); PZ[m][i] = (float)(((float[])g0[2])[i] + offs[m][1]); }
      var par = Enumerable.Range(0, n).ToArray();
      for (int t = 0; t + 2 < ids.Length; t += 3) { int a = BedRoot(par, ids[t]), b = BedRoot(par, ids[t + 1]); par[b] = a; par[BedRoot(par, ids[t + 2])] = a; }
      var map = new Dictionary<int, int>(); PC[m] = new int[n];
      for (int i = 0; i < n; i++) { int r = BedRoot(par, i), p; if (!map.TryGetValue(r, out p)) { map[r] = p = pieces++; pieceMesh.Add(m); } PC[m][i] = p; }
    }
    // each piece's centerline
    var ptsOf = new List<double[]>[pieces]; for (int p = 0; p < pieces; p++) ptsOf[p] = new List<double[]>();
    for (int m = 0; m < nm; m++) for (int i = 0; i < PX[m].Length; i++) ptsOf[PC[m][i]].Add(new double[] { PX[m][i], PZ[m][i] });
    // a fit too tight or too wide for a bed (a short piece across its axis): none
    var fit = ptsOf.Select(l => { if (l.Count < 3) return null; var f = BedFit(l); return f[2] < 50 || f[3] > 3 ? null : f; }).ToArray();
    // which piece lies on which: a vertex inside another piece's triangle (y within 0.5 m), not end to end (5 cm)
    Func<float, float, long> K = (x, z) => ((long)(int)Math.Floor(x / 2) << 32) ^ (uint)(int)Math.Floor(z / 2);
    var tg = new Dictionary<long, List<int[]>>(); var vg = new Dictionary<long, List<int[]>>();
    for (int m = 0; m < nm; m++) {
      var ids = IDS[m];
      for (int t = 0; t + 2 < ids.Length; t += 3) { int a = ids[t], b = ids[t + 1], c = ids[t + 2];
        foreach (var k in BedCells(PX[m][a], PZ[m][a], PX[m][b], PZ[m][b], PX[m][c], PZ[m][c])) { List<int[]> l; if (!tg.TryGetValue(k, out l)) tg[k] = l = new List<int[]>(); l.Add(new[] { m, t }); } }
      for (int i = 0; i < PX[m].Length; i++) { long k = K(PX[m][i], PZ[m][i]); List<int[]> l; if (!vg.TryGetValue(k, out l)) vg[k] = l = new List<int[]>(); l.Add(new[] { m, i }); }
    }
    var count = new Dictionary<long, int>();                        // (piece << 32 | under) -> vertices of piece inside under
    var overAt = new Dictionary<long, double[]>();                  // the same key -> those vertices' x, z summed (where it lies on it)
    for (int m = 0; m < nm; m++) for (int v = 0; v < PX[m].Length; v++) {
      float x = PX[m][v], y = PY[m][v], z = PZ[m][v]; int me = PC[m][v]; List<int[]> cell; if (!tg.TryGetValue(K(x, z), out cell)) continue;
      var touching = new HashSet<int>();
      for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) { List<int[]> vc; if (vg.TryGetValue(K(x + dx * 2, z + dz * 2), out vc)) foreach (var w in vc) {
        if (PC[w[0]][w[1]] == me) continue; float ex = PX[w[0]][w[1]] - x, ez = PZ[w[0]][w[1]] - z; if (ex * ex + ez * ez < 0.0025f) touching.Add(PC[w[0]][w[1]]); } }
      var seen = new HashSet<int>();
      foreach (var e in cell) {
        int om = e[0], t = e[1]; var oi = IDS[om]; int i0 = oi[t], i1 = oi[t + 1], i2 = oi[t + 2], op = PC[om][i0];
        if (op == me || touching.Contains(op) || seen.Contains(op)) continue;
        if (Math.Abs(y - (PY[om][i0] + PY[om][i1] + PY[om][i2]) / 3) > 0.5f) continue;
        if (!BedIn(x, z, PX[om][i0], PZ[om][i0], PX[om][i1], PZ[om][i1], PX[om][i2], PZ[om][i2])) continue;
        seen.Add(op); long k = ((long)me << 32) | (uint)op; int c0; count.TryGetValue(k, out c0); count[k] = c0 + 1;
        double[] ps0; if (!overAt.TryGetValue(k, out ps0)) overAt[k] = ps0 = new double[2]; ps0[0] += x; ps0[1] += z;
      }
    }
    // each piece's partner: the one it has most vertices over; and the partner's back (the straight under a curve has few
    // or no vertices over the curve: it takes the curve as partner when the curve lies over it)
    // each piece's partner: the one it has most vertices over; and the partner's back (the straight under a curve has few
    // or no vertices over the curve: it takes the curve as partner when the curve lies over it)
    var partner = new int[pieces]; for (int p = 0; p < pieces; p++) partner[p] = -1;
    var best = new int[pieces];
    foreach (var kv in count) { int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff); if (fit[b] != null && kv.Value > best[a]) { best[a] = kv.Value; partner[a] = b; } }
    foreach (var kv in count) { int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff); if (partner[b] < 0 && fit[a] != null) partner[b] = a; }
    // a piece clearly covered by another (20 of its vertices on it or more, and more than it has over its partner) takes
    // that one, not a neighbor merely touching it
    foreach (var kv in count.OrderByDescending(k => k.Value)) {
      int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff); if (kv.Value < 20 || fit[a] == null) continue;
      int have = partner[b] >= 0 && count.ContainsKey(((long)b << 32) | (uint)partner[b]) ? count[((long)b << 32) | (uint)partner[b]] : 0;
      if (partner[b] != a && kv.Value > have && kv.Value > best[b]) { partner[b] = a; best[b] = kv.Value; }
    }
    // pieces still without a partner (e.g. past a frog each leg one piece of two rings, both sharing their frog-end ring:
    // every vertex shared, so none counted, and two rings give the parabola no curvature): points across each of its triangles (not only its vertices)
    // inside another piece's triangles, the other's centerline from its two rings where it has none. Pieces paired above
    // keep theirs
    {
      var fit2 = fit.Select((f0, p) => f0 ?? BedRingFit(ptsOf[p])).ToArray();
      var c2 = new Dictionary<long, int>();
      var bary = new[] { new[] { 0.6, 0.2, 0.2 }, new[] { 0.2, 0.6, 0.2 }, new[] { 0.2, 0.2, 0.6 }, new[] { 1 / 3.0, 1 / 3.0, 1 / 3.0 }, new[] { 0.45, 0.45, 0.1 }, new[] { 0.1, 0.45, 0.45 }, new[] { 0.45, 0.1, 0.45 } };
      for (int m = 0; m < nm; m++) {
        var ids = IDS[m];
        for (int t = 0; t + 2 < ids.Length; t += 3) {
          int a = ids[t], b = ids[t + 1], c = ids[t + 2], me = PC[m][a]; if (partner[me] >= 0) continue;
          foreach (var w in bary) {
            float x = (float)(w[0] * PX[m][a] + w[1] * PX[m][b] + w[2] * PX[m][c]), y = (float)(w[0] * PY[m][a] + w[1] * PY[m][b] + w[2] * PY[m][c]), z = (float)(w[0] * PZ[m][a] + w[1] * PZ[m][b] + w[2] * PZ[m][c]);
            List<int[]> cell; if (!tg.TryGetValue(K(x, z), out cell)) continue; var seen2 = new HashSet<int>();
            foreach (var e in cell) {
              int om = e[0], ot = e[1]; var oi = IDS[om]; int i0 = oi[ot], i1 = oi[ot + 1], i2 = oi[ot + 2], op = PC[om][i0];
              if (op == me || seen2.Contains(op)) continue;
              if (Math.Abs(y - (PY[om][i0] + PY[om][i1] + PY[om][i2]) / 3) > 0.5f) continue;
              if (!BedIn(x, z, PX[om][i0], PZ[om][i0], PX[om][i1], PZ[om][i1], PX[om][i2], PZ[om][i2])) continue;
              seen2.Add(op); long k = ((long)me << 32) | (uint)op; int c0; c2.TryGetValue(k, out c0); c2[k] = c0 + 1;
            }
          }
        }
      }
      var best2 = new int[pieces];
      foreach (var kv in c2) { int a = (int)(kv.Key >> 32), b = (int)(kv.Key & 0xffffffff); if (fit2[b] != null && kv.Value > best2[a]) { best2[a] = kv.Value; partner[a] = b; } }
      for (int p = 0; p < pieces; p++) if (partner[p] >= 0 && fit[partner[p]] == null) fit[partner[p]] = fit2[partner[p]];
    }
    // a piece lying on two beds far apart (a main between two switches): each vertex the one of them whose overlap lies
    // nearest. Only where the overlaps are 30 m apart or more; a piece with one overlap keeps its one partner
    var multi = new Dictionary<int, List<int[]>>();                // piece -> [under, x, z] of each overlap
    foreach (var grp in count.Where(kv => kv.Value >= 3 && fit[(int)(kv.Key & 0xffffffff)] != null).GroupBy(kv => (int)(kv.Key >> 32))) {
      var at0 = grp.Select(kv => new[] { (int)(kv.Key & 0xffffffff), (int)(overAt[kv.Key][0] / kv.Value), (int)(overAt[kv.Key][1] / kv.Value) }).ToList();
      if (at0.Count > 1 && at0.Any(a => at0.Any(b => BedSq(a[1] - b[1]) + BedSq(a[2] - b[2]) > 900))) multi[grp.Key] = at0;
    }
    Func<int, int, int, int> PartnerAt = (m, v, p) => { List<int[]> l; if (!multi.TryGetValue(p, out l)) return partner[p];
      return l.OrderBy(a => BedSq(a[1] - PX[m][v]) + BedSq(a[2] - PZ[m][v])).First()[0]; };
    // each piece's edge facing its partner's centerline: the side of u (around 0.5) whose vertices lie nearer to it
    // (per partner where a piece has several)
    FieldInfo uvF = BedField(ix, "TEXCOORD0");
    var corr = new double[pieces]; var corr2 = new Dictionary<long, double>();
    for (int m = 0; m < nm; m++) for (int v = 0; v < PX[m].Length; v++) {
      int p = PC[m][v], q = PartnerAt(m, v, p); if (q < 0 || fit[q] == null) continue;
      double u = UU[m][v], d = Math.Abs(Math.Sqrt((PX[m][v] - fit[q][0]) * (PX[m][v] - fit[q][0]) + (PZ[m][v] - fit[q][1]) * (PZ[m][v] - fit[q][1])) - fit[q][2]);
      if (multi.ContainsKey(p)) { long k2 = ((long)p << 32) | (uint)q; double c0; corr2.TryGetValue(k2, out c0); corr2[k2] = c0 + (u - 0.5) * d; }
      else corr[p] += (u - 0.5) * d;
    }
    // the 3.82-degree switches on this tile (NTP.K's curved leg: a BTP with J and Q not 0; Q the angle, FTP's frog table):
    // a curved piece within 40 m of such a stand, lying on its partner, is stretched to the midline
    var stretch = new bool[pieces]; var stands = new List<double[]>(); var f75 = new bool[pieces]; var stands75 = new List<double[]>();
    // the 7.5-degree switches' pieces (within 40 m of such a stand, with a partner): their crossfade starts before the frog
    foreach (var sw in BedSwitches()) {
      double[] so = (string)sw[1] == key ? new double[] { 0, 0 } : nbKeys.ContainsKey((string)sw[1]) ? nbKeys[(string)sw[1]] : null; if (so == null) continue;
      double ang = (double)sw[0], sx = (double)sw[2] + so[0], sz = (double)sw[3] + so[1];
      if (Math.Abs(ang - 3.82) <= 0.01) stands.Add(new[] { sx, sz }); else if (Math.Abs(ang - 7.5) <= 0.01) stands75.Add(new[] { sx, sz });
    }
    for (int p = 0; p < pieces; p++) if (partner[p] >= 0 && stands75.Any(st => ptsOf[p].Any(q => Math.Sqrt((q[0] - st[0]) * (q[0] - st[0]) + (q[1] - st[1]) * (q[1] - st[1])) < 40))) f75[p] = true;
    for (int p = 0; p < pieces; p++) if (partner[p] >= 0 && fit[p] != null && fit[p][2] < 99999 && stands.Any(st => ptsOf[p].Any(q => Math.Sqrt((q[0] - st[0]) * (q[0] - st[0]) + (q[1] - st[1]) * (q[1] - st[1])) < 40))) stretch[p] = true;
    // the 3.82 diverging leg's ties lined up with the bed under it along the track: the leg's chain - its
    // diverging piece, then each piece continuing it end to end (a shared end, 5 cm) while that lies on another bed - each
    // vertex given the v of the bed under its piece (that bed's v linear along its centerline: s around its circle, least
    // squares), easing back to its own v from the chain's points end to its far end (a transition from beginning to end)
    FieldInfo uvT = BedField(ix, "TEXCOORD0"); Type v2 = uvT.FieldType;
    var newV = new Dictionary<long, float>(); var vDelta = new Dictionary<long, float>();
    Func<double[], double, double, double> Sof = (f, x, z) => Math.Atan2(z - f[1], x - f[0]) * f[2];
    var vertsOf = new List<int[]>[pieces]; for (int p = 0; p < pieces; p++) vertsOf[p] = new List<int[]>();
    for (int m = 0; m < nm; m++) for (int v = 0; v < PX[m].Length; v++) vertsOf[PC[m][v]].Add(new[] { m, v });
    Func<int, int, bool> Joined = (p, q) => vertsOf[p].Any(a => vertsOf[q].Any(b => BedSq(PX[a[0]][a[1]] - PX[b[0]][b[1]]) + BedSq(PZ[a[0]][a[1]] - PZ[b[0]][b[1]]) < 0.0025));
    Func<int, bool> OnAnother = p => count.Keys.Any(k => (int)(k >> 32) == p) || count.Keys.Any(k => (int)(k & 0xffffffff) == p);
    var vfit = new Dictionary<int, double[]>();                 // a bed's v along its centerline: [a, b, sRef]
    Func<int, double[]> VFit = q => { double[] r; if (vfit.TryGetValue(q, out r)) return r; var fq = fit[q]; double n0 = 0, sS = 0, sV = 0, sSS = 0, sSV = 0, sRef = double.NaN;
      foreach (var mv in vertsOf[q]) { double sv = Sof(fq, PX[mv[0]][mv[1]], PZ[mv[0]][mv[1]]); if (double.IsNaN(sRef)) sRef = sv; sv -= sRef; double vv = VV[mv[0]][mv[1]]; n0++; sS += sv; sV += vv; sSS += sv * sv; sSV += sv * vv; }
      r = n0 < 2 || Math.Abs(n0 * sSS - sS * sS) < 1e-9 ? null : new[] { (sV - (n0 * sSV - sS * sV) / (n0 * sSS - sS * sS) * sS) / n0, (n0 * sSV - sS * sV) / (n0 * sSS - sS * sS), sRef }; vfit[q] = r; return r; };
    var chained = new List<int>();
    for (int p0 = 0; p0 < pieces; p0++) {
      if (!stretch[p0]) continue;
      var chain = new List<int> { p0 }; var seen = new HashSet<int> { p0 };
      for (int guard = 0; guard < 0; guard++) {                    // the chain past p0: off
        int last = chain[chain.Count - 1]; int nxt = -1;
        for (int q = 0; q < pieces && nxt < 0; q++) if (!seen.Contains(q) && fit[q] != null && partner[q] >= 0 && partner[q] != last && OnAnother(q) && Joined(last, q)) nxt = q;
        if (nxt < 0) break; chain.Add(nxt); seen.Add(nxt);
      }
      // distance along the chain: each vertex's distance from the chain's start (the points end of p0), summed piece by piece
      var fp0 = fit[p0]; int q0 = partner[p0]; if (q0 < 0 || fit[q0] == null) continue;
      Func<double[], int[], double> Sep = (fp, mv) => { double x = PX[mv[0]][mv[1]], z = PZ[mv[0]][mv[1]], dx = x - fp[0], dz = z - fp[1], l = Math.Sqrt(dx * dx + dz * dz);
        double qx = fp[0] + dx / l * fp[2], qz = fp[1] + dz / l * fp[2], f0 = fit[q0][0], f1 = fit[q0][1], f2 = fit[q0][2]; return Math.Abs(Math.Sqrt((qx - f0) * (qx - f0) + (qz - f1) * (qz - f1)) - f2); };
      // the points: p0's end where the legs are closest
      var start = vertsOf[p0].OrderBy(mv => Sep(fp0, mv)).First(); double sx = PX[start[0]][start[1]], sz = PZ[start[0]][start[1]];
      Func<int[], double> Dist = mv => Math.Sqrt(BedSq(PX[mv[0]][mv[1]] - sx) + BedSq(PZ[mv[0]][mv[1]] - sz));
      double total = chain.SelectMany(c => vertsOf[c]).Max(Dist);
      foreach (var c in chain) {
        int q = partner[c]; if (q < 0 || fit[q] == null) continue; var vf = VFit(q); if (vf == null) continue;
        foreach (var mv in vertsOf[c]) {
          double vOwn = VV[mv[0]][mv[1]], vRef = vf[0] + vf[1] * (Sof(fit[q], PX[mv[0]][mv[1]], PZ[mv[0]][mv[1]]) - vf[2]);
          // lined up everywhere; its own v's offset kept for the shader's fade past the frog
          newV[((long)mv[0] << 32) | (uint)mv[1]] = (float)vRef; vDelta[((long)mv[0] << 32) | (uint)mv[1]] = (float)(vOwn - vRef);
        }
      }
      chained.Add(-1); chained.AddRange(chain);
    }
    // the neighbors whose beds pair with this tile's (either way): only those are done again (bedsRedo, BedsOn)
    bedsRedo.Clear();
    for (int p = 0; p < pieces; p++) {
      var qs = new List<int> { partner[p] }; List<int[]> ml; if (multi.TryGetValue(p, out ml)) qs.AddRange(ml.Select(a => a[0]));
      foreach (var q in qs) { if (q < 0) continue; int pm = pieceMesh[p], qm = pieceMesh[q];
        if ((pm < nOwn) == (qm < nOwn)) continue; object nb; if (ownerOf.TryGetValue(meshes[pm < nOwn ? qm : pm], out nb) && !bedsRedo.Contains(nb)) bedsRedo.Add(nb); }
    }
    Func<float, float, int, int> PartnerXZ = (x, z, p) => { List<int[]> l; if (!multi.TryGetValue(p, out l)) return partner[p];
      return l.OrderBy(a => BedSq(a[1] - x) + BedSq(a[2] - z)).First()[0]; };
    for (int m = 0; m < nOwn; m++) {
      // a piece giving way to two beds: its triangles split at their edges' midpoints (shared, no cracks) to 4 m at most,
      // each new vertex the partner nearest it (one long triangle would blend two partners' circles across it)
      int n0 = VS[m].Length; var vObj = new List<object>(); var vP = new List<int>(); var vX = new List<float>(); var vZ = new List<float>();
      for (int v = 0; v < n0; v++) { vObj.Add(null); vP.Add(PC[m][v]); vX.Add(PX[m][v]); vZ.Add(PZ[m][v]); }
      int[] ids2 = null;
      if (multi.Keys.Any(pp => pieceMesh[pp] == m)) {
        var tri = new List<int>(IDS[m]); var mid = new Dictionary<long, int>(); bool more = true;
        Func<int, object> VO = i => vObj[i] ?? VS[m].GetValue(i);
        Func<int, int, int> Mid = (a, b) => { long k = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a; int r;
          if (mid.TryGetValue(k, out r)) return r; vObj.Add(BedLerp(ix, VO(a), VO(b))); vP.Add(vP[a]); vX.Add((vX[a] + vX[b]) / 2); vZ.Add((vZ[a] + vZ[b]) / 2); mid[k] = r = vObj.Count - 1; return r; };
        Func<int, int, float> Len2 = (a, b) => BedSqF(vX[a] - vX[b]) + BedSqF(vZ[a] - vZ[b]);
        while (more) {
          more = false; var next = new List<int>(tri.Count);
          for (int t = 0; t + 2 < tri.Count; t += 3) {
            int a = tri[t], b = tri[t + 1], c = tri[t + 2];
            if (!multi.ContainsKey(vP[a])) { next.Add(a); next.Add(b); next.Add(c); continue; }
            float ab = Len2(a, b), bc = Len2(b, c), ca = Len2(c, a), mx = Math.Max(ab, Math.Max(bc, ca));
            if (mx <= 16) { next.Add(a); next.Add(b); next.Add(c); continue; }
            more = true;
            if (mx == ab) { int d = Mid(a, b); next.AddRange(new[] { a, d, c, d, b, c }); }
            else if (mx == bc) { int d = Mid(b, c); next.AddRange(new[] { a, b, d, a, d, c }); }
            else { int d = Mid(c, a); next.AddRange(new[] { a, b, d, d, b, c }); }
          }
          tri = next;
        }
        ids2 = tri.ToArray();
      }
      var arr = Array.CreateInstance(ix, vObj.Count);
      for (int v = 0; v < vObj.Count; v++) {
        object o = vObj[v] ?? VS[m].GetValue(v); int p = vP[v], q = PartnerXZ(vX[v], vZ[v], p); double cr = corr[p]; if (multi.ContainsKey(p)) corr2.TryGetValue(((long)p << 32) | (uint)q, out cr);
        var t0 = tan.GetValue(o); float tx = G(t0, "X"), ty = G(t0, "Y"), tz = G(t0, "Z"), l = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz);
        // the other bed's tie band: 1.30 of its 2.05 m half-width (the game's ring: its top's corners, u 0.148 / 0.852, 2.6 m
        // apart; the ring 4.1 m, measured at BNSF_BakersfieldSub 2950); the high-u edge faces it when corr < 0 (0.3 + W / 10),
        // else the low-u one (0.6 + W / 10)
        float want = (q >= 0 && fit[q] != null) ? (float)((cr < 0 ? 0.3 : 0.6) + (f75[p] ? (p > partner[p] ? 3 : 2) : 0) + Math.Min(2.5, fit[q][3] * 1.30 / 2.05) / 10) : 1f;
        float vd0;
        if (stretch[p] && q >= 0 && fit[q] != null && vDelta.TryGetValue(((long)m << 32) | (uint)v, out vd0)) {
          // the 3.82 diverging piece: its tangent (vd, 1, 0) scaled to the flag's length + 1 (the shader reads vd = x / y)
          float w2 = want + 1, ln = (float)Math.Sqrt(vd0 * vd0 + 1); tan.SetValue(o, V3(v3, vd0 / ln * w2, 1 / ln * w2, 0f));
        } else if (l > 1e-6f) tan.SetValue(o, V3(v3, tx * want / l, ty * want / l, tz * want / l));
        if (q >= 0 && fit[q] != null) bin.SetValue(o, V3(v3, (float)fit[q][0], (float)fit[q][1], (float)fit[q][2]));
        float nv0; if (newV.TryGetValue(((long)m << 32) | (uint)v, out nv0)) { var uv0 = uvT.GetValue(o); uvT.SetValue(o, Activator.CreateInstance(v2, G(uv0, "X"), nv0)); }
        arr.SetValue(o, v);
      }
      writes.Add(new object[] { meshes[m], arr, ids2 });
    }
    return new object[] { tileXnp, writes, bedsRedo.ToList() };
    });
    return true;
    }
    static double BedSq(double x) { return x * x; }
    static float BedSqF(float x) { return x * x; }
    // a vertex halfway between two (every field: vectors by component, floats; the rest the first's)
    static object BedLerp(Type ix, object a, object b) {
      var o = Activator.CreateInstance(ix);
      foreach (var f in ix.GetFields(BindingFlags.Public | BindingFlags.Instance)) {
        object va = f.GetValue(a), vb = f.GetValue(b);
        if (va is float) { f.SetValue(o, ((float)va + (float)vb) / 2); continue; }
        var ft = f.FieldType; var comps = new[] { "X", "Y", "Z", "W" }.Select(n => ft.GetField(n)).Where(x => x != null && x.FieldType == typeof(float)).ToList();
        if (comps.Count == 0) { f.SetValue(o, va); continue; }
        var r = Activator.CreateInstance(ft); foreach (var c in comps) c.SetValue(r, ((float)c.GetValue(va) + (float)c.GetValue(vb)) / 2);
        f.SetValue(o, r);
      }
      return o;
    }
    // the 2 m cells a triangle crosses (its x extent per row of cells: the triangle clipped to the row), not its bounding
    // box - the game's bed triangles run up to 234 m along the track, diagonally
    static IEnumerable<long> BedCells(float ax, float az, float bx, float bz, float cx, float cz) {
      var P = new[] { new[] { ax, az }, new[] { bx, bz }, new[] { cx, cz } };
      int z0 = (int)Math.Floor(Math.Min(az, Math.Min(bz, cz)) / 2), z1 = (int)Math.Floor(Math.Max(az, Math.Max(bz, cz)) / 2);
      for (int gz = z0; gz <= z1; gz++) {
        float lo = gz * 2f, hi = lo + 2f, mn = float.MaxValue, mx = float.MinValue;
        for (int e = 0; e < 3; e++) {
          float[] u = P[e], w = P[(e + 1) % 3];
          if (u[1] >= lo && u[1] <= hi) { mn = Math.Min(mn, u[0]); mx = Math.Max(mx, u[0]); }
          foreach (var zc in new[] { lo, hi }) if ((u[1] - zc) * (w[1] - zc) < 0) { float x = u[0] + (w[0] - u[0]) * (zc - u[1]) / (w[1] - u[1]); mn = Math.Min(mn, x); mx = Math.Max(mx, x); }
        }
        if (mn > mx) continue;
        for (int gx = (int)Math.Floor(mn / 2); gx <= (int)Math.Floor(mx / 2); gx++) yield return ((long)gx << 32) ^ (uint)gz;
      }
    }
    // every switch's angle (its curved leg's BTP.Q), tile and stand (NTP.Q: V in L), read once a session (a tile had
    // scanned them all twice: 0.4 s)
    static List<object[]> bedSwitches; static object bedSwitchesFor;
    static List<object[]> BedSwitches() {
      var routes = F(T("A.MRP"), "G").GetValue(null);
      if (bedSwitches != null && ReferenceEquals(routes, bedSwitchesFor)) return bedSwitches;
      var l = new List<object[]>(); Func<object, string, object> Gq = (o, n) => F(o.GetType(), n).GetValue(o);
      foreach (var r in (System.Collections.IEnumerable)routes) foreach (var sw in (System.Collections.IEnumerable)F(r.GetType(), "D").GetValue(r)) {
        var sec = Gq(sw, "K"); if (sec == null) continue; float ang = 0;
        foreach (var bt in (System.Collections.IEnumerable)Gq(sec, "L")) { if (bt == null) continue; if ((bool)Gq(bt, "J") && (float)Gq(bt, "Q") != 0) { ang = Math.Abs((float)Gq(bt, "Q")); break; } }
        if (ang == 0) continue;
        var qq = Gq(sw, "Q"); var vv = Gq(qq, "V");
        l.Add(new object[] { (double)ang, TileKey(Gq(qq, "L")), (double)(float)vv.GetType().GetField("X").GetValue(vv), (double)(float)vv.GetType().GetField("Z").GetValue(vv) });
      }
      bedSwitches = l; bedSwitchesFor = routes; return l;
    }
    // a piece of two rings (a sweep's two ends): its centerline from them - each ring's centre and its axis across the
    // track (the ring's spread); the circle's centre where the two axes meet, a line (100 km) where they are parallel;
    // [cx, cz, R, W] as BedFit; null when not two rings apart or too tight for a bed
    static double[] BedRingFit(List<double[]> pts) {
      if (pts.Count < 4) return null;
      var a0 = pts[0]; var r1 = pts.Where(q => BedSq(q[0] - a0[0]) + BedSq(q[1] - a0[1]) < 25).ToList(); var r2 = pts.Except(r1).ToList();
      if (r2.Count < 2 || r1.Count < 2) return null;
      var b0 = r2[0]; if (r2.Any(q => BedSq(q[0] - b0[0]) + BedSq(q[1] - b0[1]) > 25)) return null;
      Func<List<double[]>, double[]> Ax = r => {
        double mx = r.Average(q => q[0]), mz = r.Average(q => q[1]), sxx = 0, sxz = 0, szz = 0;
        foreach (var q in r) { double dx = q[0] - mx, dz = q[1] - mz; sxx += dx * dx; sxz += dx * dz; szz += dz * dz; }
        double ang = 0.5 * Math.Atan2(2 * sxz, sxx - szz); return new[] { mx, mz, Math.Cos(ang), Math.Sin(ang) };
      };
      var A = Ax(r1); var B = Ax(r2);
      double den = A[2] * B[3] - A[3] * B[2], cx, cz, R;
      if (Math.Abs(den) < 1e-4) {                                         // parallel axes: a line, its centre 100 km off it
        double tx = B[0] - A[0], tz = B[1] - A[1], tl = Math.Sqrt(tx * tx + tz * tz); if (tl < 1) return null;
        double nx = -tz / tl, nz = tx / tl; R = 1e5; cx = A[0] + nx * R; cz = A[1] + nz * R;
      } else {
        double s = ((B[0] - A[0]) * B[3] - (B[1] - A[1]) * B[2]) / den;    // A + s * axisA meets B's axis
        cx = A[0] + s * A[2]; cz = A[1] + s * A[3];
        R = (Math.Sqrt(BedSq(A[0] - cx) + BedSq(A[1] - cz)) + Math.Sqrt(BedSq(B[0] - cx) + BedSq(B[1] - cz))) / 2;
        if (R > 1e5) { R = 1e5; }
      }
      if (R < 50) return null;
      double W = pts.Max(q => Math.Abs(Math.Sqrt(BedSq(q[0] - cx) + BedSq(q[1] - cz)) - R));
      return W > 3 ? null : new[] { cx, cz, R, W };
    }
    // a piece's centerline: [cx, cz, R, W] - PCA axis, offsets o(s) = a + b s + c s^2 (least squares), curvature 2c
    static double[] BedFit(List<double[]> pts) {
      int n = pts.Count; double mx = pts.Average(p => p[0]), mz = pts.Average(p => p[1]);
      double sxx = 0, sxz = 0, szz = 0; foreach (var p in pts) { double dx = p[0] - mx, dz = p[1] - mz; sxx += dx * dx; sxz += dx * dz; szz += dz * dz; }
      double ang = 0.5 * Math.Atan2(2 * sxz, sxx - szz), dX = Math.Cos(ang), dZ = Math.Sin(ang), nX = -dZ, nZ = dX;
      // normal equations for o = a + b s + c s^2
      double[,] A = new double[3, 3]; double[] B = new double[3];
      foreach (var p in pts) { double s = (p[0] - mx) * dX + (p[1] - mz) * dZ, o = (p[0] - mx) * nX + (p[1] - mz) * nZ; double[] r = { 1, s, s * s };
        for (int i = 0; i < 3; i++) { B[i] += r[i] * o; for (int j = 0; j < 3; j++) A[i, j] += r[i] * r[j]; } }
      var c = BedSolve(A, B);
      double W = pts.Max(p => { double s = (p[0] - mx) * dX + (p[1] - mz) * dZ, o = (p[0] - mx) * nX + (p[1] - mz) * nZ; return Math.Abs(o - (c[0] + c[1] * s + c[2] * s * s)); });
      double R = Math.Abs(c[2]) < 5e-6 ? 1e5 : 1 / (2 * Math.Abs(c[2])), side = c[2] >= 0 ? 1 : -1;
      double px = mx + nX * c[0], pz = mz + nZ * c[0];                    // the centerline at s = 0 (its slope b ~ 0 on the PCA axis)
      return new[] { px + nX * side * R, pz + nZ * side * R, R, W };
    }
    static double[] BedSolve(double[,] A, double[] b) {
      int n = 3; var M = new double[n, n + 1]; for (int i = 0; i < n; i++) { for (int j = 0; j < n; j++) M[i, j] = A[i, j]; M[i, n] = b[i]; }
      for (int k = 0; k < n; k++) { int p = k; for (int i = k + 1; i < n; i++) if (Math.Abs(M[i, k]) > Math.Abs(M[p, k])) p = i;
        for (int j = 0; j <= n; j++) { var t = M[k, j]; M[k, j] = M[p, j]; M[p, j] = t; }
        if (Math.Abs(M[k, k]) < 1e-12) continue;
        for (int i = 0; i < n; i++) if (i != k) { var f = M[i, k] / M[k, k]; for (int j = k; j <= n; j++) M[i, j] -= f * M[k, j]; } }
      return new[] { M[0, 3] / (Math.Abs(M[0, 0]) < 1e-12 ? 1 : M[0, 0]), M[1, 3] / (Math.Abs(M[1, 1]) < 1e-12 ? 1 : M[1, 1]), M[2, 3] / (Math.Abs(M[2, 2]) < 1e-12 ? 1 : M[2, 2]) };
    }


    // on the game's thread: the next loaded tile not yet done (one a tick)
    static string BedsOn() {
      // a tile in the background: its vertex buffers swapped in once it is done (the game's thread waits for nothing)
      if (bedsJob != null) {
        if (!bedsJob.IsCompleted) return "ok busy";
        var job = bedsJob; bedsJob = null;
        if (job.IsFaulted) { Log("Turnout Blend: " + (job.Exception.InnerException ?? job.Exception).Message); return "err"; }
        var r = job.Result; var xnp = r[0];
        if (!TileList().Cast<object>().Contains(xnp)) return "ok tile gone";   // unloaded meanwhile
        Type ix = T("A.NY"); FieldInfo vF = F(T("A.FTP"), "F");
        var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
        var bufT = vF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
        FieldInfo iF = F(T("A.FTP"), "R");
        foreach (var w in (List<object[]>)r[1]) {
          // the index buffer first when it changes (FTP draws R.ElementCount, FTP.cs:2215); the game's own kept
          object keptI; bool had = bedsIdxOrig.TryGetValue(w[0], out keptI);
          if (w[2] != null || had) {
            object geo; int[] own = had ? (int[])keptI : (bedsGeo.TryGetValue(w[0], out geo) ? (int[])((object[])geo)[5] : null);
            if (own != null) {
              if (!had) bedsIdxOrig.Add(w[0], own);
              var oldI = iF.GetValue(w[0]); iF.SetValue(w[0], BedsNew(dev, bufT, "Index", typeof(int), w[2] ?? own));
              var di = oldI as IDisposable; if (di != null) di.Dispose();
              if (w[2] == null) bedsIdxOrig.Remove(w[0]);
            }
          }
          var oldV = vF.GetValue(w[0]); vF.SetValue(w[0], BedsNew(dev, bufT, "Vertex", ix, w[1]));
          var dsp = oldV as IDisposable; if (dsp != null) dsp.Dispose();
        }
        object d0; if (!bedded.TryGetValue(xnp, out d0)) bedded.Add(xnp, true);
        // a tile new to the blend: the done neighbors its beds pair with again (a switch across the edge)
        object seen; if (!bedsEver.TryGetValue(xnp, out seen)) {
          bedsEver.Add(xnp, true); bedsTiles++;
          foreach (var nx in (List<object>)r[2]) bedded.Remove(nx);
        }
        return "ok tile " + TileKey(TileOf(xnp));
      }
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        if (xnp == null) continue;
        object done; if (bedded.TryGetValue(xnp, out done)) continue;
        if (BedsTile(xnp)) return "ok started " + TileKey(TileOf(xnp));
      }
      return "ok";
    }    // the game's own vertices back (kept per mesh: they go with the mesh when its tile unloads)
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedsOrig = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedsGeo = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();   // mesh -> its x, y, z, u, v, indices
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedsIdxOrig = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();   // mesh -> the game's own indices, where ours replaced them
    static readonly List<object> bedsRedo = new List<object>();   // BedsTile: the loaded neighbors its beds pair with
    static System.Threading.Tasks.Task<object[]> bedsJob;   // a tile's blend in the background: [tile, [mesh, vertices], neighbors to redo]
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedsEver = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();   // tiles done once (their neighbors redone then)
    static string BedsOff() {
      Type ix = T("A.NY"); FieldInfo gF = F(T("A.FTP"), "F");
      var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
      var bufT = gF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
      int n = 0;
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        object done; if (xnp == null || !bedded.TryGetValue(xnp, out done)) continue;
        foreach (var m in BedMeshes(xnp)) { object o; if (!bedsOrig.TryGetValue(m, out o)) continue;
          object oi; if (bedsIdxOrig.TryGetValue(m, out oi)) { var iF0 = F(T("A.FTP"), "R"); var oldI = iF0.GetValue(m); iF0.SetValue(m, BedsNew(dev, bufT, "Index", typeof(int), oi)); var di = oldI as IDisposable; if (di != null) di.Dispose(); bedsIdxOrig.Remove(m); }
          var old = gF.GetValue(m); gF.SetValue(m, BedsNew(dev, bufT, "Vertex", ix, o)); var d = old as IDisposable; if (d != null) d.Dispose(); bedsOrig.Remove(m); n++; }
      }
      bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); bedsEver = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); bedsTiles = bedsFlagged = 0; bedsJob = null;
      return "ok " + n + " meshes put back";
    }
    static void BedsTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) { if (bedsTiles > 0) { bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); bedsEver = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); bedsTiles = bedsFlagged = 0; bedsJob = null; } return; }   // no session
#if GFX
      // under Bart's Highball > Visual Improvements with the rest of ours
      var hm = GfxMenu();
      if (hm != null && !ReferenceEquals(hm, bedsMenu)) { bedsItem = VisItem(hm, "Switches: Ballast Blend", IniOn("beds"), "BedsClick"); bedsMenu = hm; Log("Turnout Blend in Bart's Highball"); }
#else
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc != null && !ReferenceEquals(uc, bedsMenu)) {
        var vig = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "UseVignette" });
        var parent = vig.GetType().GetProperty("Parent").GetValue(vig, null);
        var items = parent.GetType().GetProperty("Items").GetValue(parent, null);
        var mi = Activator.CreateInstance(vig.GetType());
        Prop(mi, "Header", "Turnout Blend"); Prop(mi, "IsCheckable", true); Prop(mi, "StaysOpenOnClick", true); Prop(mi, "IsChecked", IniOn("beds"));
        var ev = mi.GetType().GetEvent("Click");
        ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("BedsClick", BindingFlags.NonPublic | BindingFlags.Static)));
        int at = (int)items.GetType().GetMethods().First(m => Is(m, "IndexOf") && m.GetParameters().Length == 1).Invoke(items, new[] { vig });
        items.GetType().GetMethods().First(m => Is(m, "Insert") && m.GetParameters().Length == 2).Invoke(items, new object[] { at + 1, mi });
        bedsMenu = uc; bedsItem = mi;
        Log("Turnout Blend in Options > Graphics");
      }
#endif
      if (IniOn("beds")) BedsOn();
    }
    static void BedsClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("beds", on);
        Log("Turnout Blend " + (on ? "on: " + BedsOn() : "off: " + BedsOff()));
      } catch (Exception e) { Log("Turnout Blend: " + (e.InnerException ?? e).Message); }
    }
    static void BedsLoop() {
      string last = null;
      while (true) {
        Thread.Sleep(250);
        try {
          if (System.Windows.Forms.Application.OpenForms.Count == 0) continue;
          OnGame(() => { BedsTick(); return "ok"; }); last = null;
        } catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != last) Log("beds: " + m); last = m; }
      }
    }

    static string Run(string line) {
      var a = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
      if (a.Length == 0) return "err empty";
      if (a[0] == "ping") return "ok R8Hook 1";
#if GFX
      if (a[0] == "ss") return SsCommand(a);                             // ss [off|2|3|4]: Bart's Highball > Supersampling (R8Gfx.cs)
      if (a[0] == "grass") return GrassCommand(a);                       // grass [on|off|reload]: Bart's Highball > Grass (R8Grass.cs)
      if (a[0] == "relief") return ReliefCommand(a);                     // relief [on|off|reload]: Bart's Highball > Ballast Relief (R8Relief.cs)
#endif
      if (a[0] == "loading") {
        // the game's tile loading (QNP): NE.J the loader threads running (NE.K / NE.C), QNP.F the near tiles queued,
        // QNP.Q the distant ones, NE.L its pause; idle when all are 0 and false (NE.F(), QNP.cs:1555-1590)
        var ne = T("A.NE"); var qnp = T("A.QNP");
        int j = (int)ne.GetFields(Any).First(x => Is(x, "J") && x.FieldType == typeof(int)).GetValue(null);
        Func<string, int> qn = n => ((System.Collections.ICollection)qnp.GetFields(Any).First(x => Is(x, n) && x.FieldType.Name.StartsWith("Queue")).GetValue(null)).Count;
        bool l = (bool)ne.GetFields(Any).First(x => Is(x, "L") && x.FieldType == typeof(bool)).GetValue(null);
        int f = qn("F"), q = qn("Q");
        // the session's trains still to place (DR.G, 3.6 OB.J: the queue behind "Placing train", OB.cs:800-860), reported
        // only: a session can hold dozens of AI trains placed over time, so it is not what "loaded" means
        int p = ((System.Collections.ICollection)F(T("A.DR"), "G").GetValue(null)).Count;
        return "ok " + (j == 0 && f == 0 && q == 0 && !l ? "idle" : "busy") + " threads " + j + " near " + f + " distant " + q + " paused " + l + " placing " + p;
      }
      if (a[0] == "beds" && a.Length == 2 && (a[1] == "on" || a[1] == "off")) return OnGame(() => {
        // as our Switches: Ballast Blend clicked
        bool on = a[1] == "on"; IniSave("beds", on); if (bedsItem != null) Prop(bedsItem, "IsChecked", on);
        return on ? BedsOn() : BedsOff();
      });
#if GFX
      if (a[0] == "tscx") return OnGame(() => {
        if (a.Length > 1 && a[1] == "window") { TscxWindow(); return "ok the TSC-X window"; }
        int[] v; int[] b; string n; lock (tscxLock) { v = (int[])tscxVals.Clone(); b = tscxButtons.OrderBy(x => x).ToArray(); n = string.Join(",", tscxAxes.Select(x => x.name)); }
        var gkp = F(T("A.KR"), "L").GetValue(null); bool stands = gkp != null && tscxDev != null && ReferenceEquals(F(gkp.GetType(), "HG").GetValue(gkp), tscxDev);
        string rd = gkp == null ? "" : " railDriver rev " + gkp.GetType().GetProperty("reverser", Any).GetValue(gkp, null) + " thr " + gkp.GetType().GetProperty("throttle", Any).GetValue(gkp, null);
        return "ok " + (IniIs("tscx", "1") ? "on" : "off") + " " + tscxState + " [" + n + "] values " + string.Join(" ", v) + " buttons " + string.Join(" ", b) + " stands in " + stands + rd; });
      if (a[0] == "blades") return OnGame(() => {
        if (a.Length > 1) { IniSave("blades", a[1] == "on"); if (bladesItem != null) Prop(bladesItem, "IsChecked", a[1] == "on"); if (a[1] == "off") return BladesOff(); }
        return "ok " + (IniOn("blades") ? "on" : "off") + " moving rails done " + bladesDone + " kept " + bladesOld.Count + ", guard rails " + guardsDone + " in " + guardOld.Count + " rail buffers (the profile's field side read on " + guardsStock + ", not on " + guardsOdd + ")"; });
#endif
      if (a[0] == "beds" && a.Length == 1) return OnGame(() => "ok " + (IniOn("beds") ? "on" : "off") + " tiles " + bedsTiles + " vertices flagged " + bedsFlagged);
      if (a[0] == "where") {
        var cam = Camera(); var ct = cam.GetType();
        var tile = ct.GetProperty("TileXZ", Any).GetValue(cam, null);
        var d = F(ct, "D").GetValue(cam); var qp = F(ct, "QP").GetValue(cam);
        return "ok " + tile.GetType().GetField("x").GetValue(tile) + " " + tile.GetType().GetField("z").GetValue(tile) + " " +
          N(G(d, "X")) + " " + N(G(d, "Y")) + " " + N(G(d, "Z")) + " " + N(G(qp, "X") * 180 / Math.PI) + " " + N(G(qp, "Y") * 180 / Math.PI) +
          " " + N((float)ct.GetProperty("FOVDeg", Any).GetValue(cam, null));     // GA.FOVDeg: the vertical field of view (DA.P, PerspectiveFovRH)
      }
      if (a[0] == "fov" && a.Length == 2) {
        // the camera's vertical field of view, as its wheel sets it (GA.FOVDeg; 9..100, the middle button 45: GA.QV)
        var cam = Camera();
        cam.GetType().GetProperty("FOVDeg", Any).SetValue(cam, P(a[1]), null);
        return "ok";
      }
      if (a[0] == "cab" && a.Length == 1) return OnGame(() => {
        // EngineerView (LeftControl+F11, RS.cs:2055): JDP.XP(null, true, ME.O), the controlling unit's first engineer
        // seat, looking ahead; its message when refused
        var jdp = T("A.JDP"); var xcp = T("A.XCP"); var me = T("A.ME");
        jdp.GetMethods(Any).First(m => Is(m, "XP") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { xcp, typeof(bool), me }))
          .Invoke(null, new object[] { null, true, EnumNew(me, "O") });
        var cam = Camera();
        if (F(cam.GetType(), "WL").GetValue(cam) == null) {
          // too far (JDP.XP: XVP.C(camera, CV.GZ[0].WP, GZ[0].I) < CVP.K.XL): the camera to that truck, then again - so a
          // train taken anywhere can be ridden without placing the camera first
          var lp = F(jdp, "LP").GetValue(null);
          var cv = lp == null ? null : F(lp.GetType(), "CV").GetValue(lp);
          if (cv != null) {
            var gz = ((System.Collections.IEnumerable)F(cv.GetType(), "GZ").GetValue(cv)).Cast<object>().First();
            var wp = F(gz.GetType(), "WP").GetValue(gz); var ti = F(gz.GetType(), "I").GetValue(gz);
            int tx = Convert.ToInt32(ti.GetType().GetField("x").GetValue(ti)), tz = Convert.ToInt32(ti.GetType().GetField("z").GetValue(ti));
            CamTo(tx, tz, G(wp, "X"), G(wp, "Y") + 5, G(wp, "Z"), 0, 0);
            jdp.GetMethods(Any).First(m => Is(m, "XP") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { xcp, typeof(bool), me }))
              .Invoke(null, new object[] { null, true, EnumNew(me, "O") });
          }
        }
        return F(cam.GetType(), "WL").GetValue(cam) == null ? "err not in a cab (no engineer seat, or too far)" : "ok";
      });
      if (a[0] == "headout" && a.Length == 2) return OnGame(() => {
        // EngineerViewHeadOutFwd / Rev (RightControl+Up / Down, RS.cs:1998-2043): in a locomotive's seat, GA.SP = the
        // attach point's G (the head out of the window), then GA.WV() looking ahead or GA.PV() looking back
        var cam = Camera(); var ct = cam.GetType();
        var ap = ct.GetProperty("CurrentAttachPoint", Any).GetValue(cam, null);
        if (F(ct, "WL").GetValue(cam) == null || ap == null) return "err not in a seat";
        F(ct, "SP").SetValue(cam, F(ap.GetType(), "G").GetValue(ap));
        ct.GetMethods(Any).First(m => Is(m, a[1] == "rev" ? "PV" : "WV") && m.GetParameters().Length == 0 && m.ReturnType == typeof(void)).Invoke(cam, null);
        return "ok";
      });
      if (a[0] == "mow" && a.Length == 2) return OnGame(() => {
        // the MOW menu's buttons (MOWMenu -> FMP.D(MOWObjectType, string)): one placed at the camera, its heading's way;
        // "delete" the Delete MOW Object button (FMP.T(): the nearest within 3 m)
        var fmp = T("A.FMP");
        if (a[1] == "delete") { fmp.GetMethods(Any).First(m => Is(m, "T") && m.GetParameters().Length == 0).Invoke(null, null); return "ok"; }
        var mt = T("RunEight.MOWObjectType");
        fmp.GetMethods(Any).First(m => Is(m, "D") && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { mt, typeof(string) }))
          .Invoke(null, new object[] { EnumNew(mt, a[1]), a[1] });
        return "ok";
      });
      if (a[0] == "wx" && a.Length == 2) return OnGame(() => {
        // the WX Mode (CVP.K.HV, A.TF: P Auto, L Sunny, V Cloudy, G Precip, O Stormy)
        var k = F(T("A.CVP"), "K").GetValue(null); var f = F(k.GetType(), "HV");
        f.SetValue(k, EnumNew(f.FieldType, a[1]));
        return "ok";
      });
      if (a[0] == "look" && a.Length == 3) return OnGame(() => {
        // the camera's look (GA.QP: pitch X, yaw Y, degrees); in a seat relative to the body (GA.YV: the body's frame x it)
        var cam = Camera(); var ct = cam.GetType(); var vt = F(ct, "QP").FieldType;
        F(ct, "QP").SetValue(cam, V3(vt, (float)(P(a[1]) * Math.PI / 180), (float)(P(a[2]) * Math.PI / 180), 0));
        return "ok";
      });
      if (a[0] == "cam" && a.Length == 8) return OnGame(() => { CamTo(int.Parse(a[1]), int.Parse(a[2]), P(a[3]), P(a[4]), P(a[5]), P(a[6]), P(a[7])); return "ok"; });
      if (a[0] == "shot") {
        var game = F(T("A.VYP"), "FP").GetValue(null);
        if (game == null) throw new Exception("no game (VYP.FP)");
        // `shot keep` with a dispatcher's screen open (KI.KV()): the frame is only RS.CP(device), the panel drawn into the back buffer,
        // and returns before RS.YP's screenshot (RS.JP, RS.cs:2895-2979). So CP is run once more here, on the game's
        // thread, and the back buffer saved as YP saves it (BackBuffer.Save(.., Png), RS.cs:2838)
        var kiT = T("A.KI");
        if (a.Length >= 2 && a[1] == "keep" && (bool)kiT.GetMethods(Any).First(m => Is(m, "KV") && m.ReturnType == typeof(bool) && m.GetParameters().Length == 0).Invoke(null, null))
          return OnGame(() => {
            var gd = T("A.VYP").GetFields(Any).Where(f => Is(f, "VP") && f.IsStatic).Select(f => f.GetValue(null)).First();
            var device = gd.GetType().GetProperty("GraphicsDevice", Any).GetValue(gd, null);
            game.GetType().GetMethods(Any).First(m => Is(m, "CP") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(device)).Invoke(game, new[] { device });
            var bb = device.GetType().GetProperty("BackBuffer", Any).GetValue(device, null);
            var dsFolder = Path.Combine(Environment.CurrentDirectory, "ScreenShots");
            Directory.CreateDirectory(dsFolder);
            var file = Path.Combine(dsFolder, "r8hook_ds_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png");
            var save = bb.GetType().GetMethods().First(m => Is(m, "Save") && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(string));
            save.Invoke(bb, new[] { file, EnumNew(save.GetParameters()[1].ParameterType, "Png") });
            return "ok " + file;
          });
        // an open menu closed first, as the game toggles it (KI.YV(INoesisMenu), KI.cs:2518); the overhead menu
        // opens again while the mouse rests in the window's top-left strip (JTP.F, JTP.cs:454); `shot keep` keeps it
        if (a.Length < 2 || a[1] != "keep") OnGame(() => {
          var ki = T("A.KI");
          var open = ki.GetProperty("CurrentOpenMenu", Any).GetValue(null, null);
          if (open != null) ki.GetMethods(Any).First(m => Is(m, "YV") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.Name == "INoesisMenu").Invoke(null, new[] { open });
          return "ok";
        });
        Thread.Sleep(300);
        var folder = Path.Combine(Environment.CurrentDirectory, "ScreenShots");
        var before = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.png").ToDictionary(f => f, f => true) : new System.Collections.Generic.Dictionary<string, bool>();
        F(game.GetType(), "V").SetValue(game, true);                        // RS.V: saved at the end of the next frame
        for (int i = 0; i < 100; i++) {
          Thread.Sleep(100);
          if (!Directory.Exists(folder)) continue;
          var made = Directory.GetFiles(folder, "*.png").FirstOrDefault(f => !before.ContainsKey(f));
          if (made != null) { Thread.Sleep(300); return "ok " + made; }
        }
        return "err no screenshot within 10 s";
      }
      if (a[0] == "start" && a.Length >= 2) {
        // VYP.VG's AutoServerConfig start (VYP.cs:1001-1105) without its server: HT.G stays unset, so RS never runs
        // IDP.YP's "Server Auto-Start" (RS.cs:1090) and nothing is hosted. MRP.T the region; the scenario's .info from
        // the region's Trains\ (else AutoSaves\Auto Save World.info); every route (BWL.P) as VG with no RoutesToLoad;
        // BYP.H(ScnInfo, routes) shows the LoadingScreen, whose thread builds the session (LoadingScreen.BX: RS.VP).
        string region = a[1], name = a.Length > 2 ? string.Join(" ", a.Skip(2)) : "";
        return OnGame(() => {
          if (F(T("A.CVP"), "I").GetValue(null) != null) throw new Exception("a session is open (CVP.I)");
          var mrp = T("A.MRP");
          var regions = (System.Collections.IEnumerable)F(mrp, "C").GetValue(null);
          if (!regions.Cast<object>().Any(r => (string)r == region)) throw new Exception("no region " + region + " (MRP.C)");
          F(mrp, "T").SetValue(null, region);
          var root = Path.Combine(System.Windows.Forms.Application.StartupPath, "Content", "V3Routes", "Regions", region);
          var scn = T("RunEight.ScnInfo");
          var read = scn.GetMethod("ReadFromFile", Any, null, new[] { typeof(string) }, null);
          object info = name == "" ? null : read.Invoke(null, new object[] { Path.Combine(root, "Trains", Path.GetFileNameWithoutExtension(name) + ".info") });
          if (info == null) info = read.Invoke(null, new object[] { Path.Combine(root, "AutoSaves", "Auto Save World.info") });
          if (info == null) throw new Exception("no scenario " + name + " nor Auto Save World in " + root);
          var routes = F(T("A.BWL"), "P").GetValue(null);
          var byp = T("A.BYP");
          var bwlP = F(T("A.BWL"), "P").FieldType;
          byp.GetMethods(Any).First(m => Is(m, "H") && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { scn, bwlP })).Invoke(null, new[] { info, routes });
          return "ok loading " + region + " " + (name == "" ? "Auto Save World" : name);
        });
      }
      if (a[0] == "time" && a.Length == 2) {
        // OverheadOptionsMenu's date and time (OverheadOptionsMenu.cs:1089-1097): IE.Q = MRP.PP() (the region's UTC
        // offset), the clock's offset IE.VL = UtcNow - the time (IE.ZP = UtcNow - IE.VL, IE.cs:1033), IE.GL(true);
        // the game allows only past and present ("Oops: Date and Time is limited to current UTC").
        var when = DateTime.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None);
        return OnGame(() => {
          if (F(T("A.CVP"), "I").GetValue(null) == null) throw new Exception("no session (CVP.I)");
          var ie = T("A.IE");
          var mrp = T("A.MRP");
          // MRP.PP() -> AtmosphericConditionsCLR.TimeZones (the IL's call; the obfuscator overloads PP by return type)
          var zone = mrp.GetMethods(Any).First(m => Is(m, "PP") && m.GetParameters().Length == 0 && m.ReturnType.Name == "TimeZones").Invoke(null, null);
          F(ie, "Q").SetValue(null, zone);
          int q = Convert.ToInt32(zone);
          if (when.AddHours(-q) > DateTime.UtcNow) throw new Exception("the game allows only past and present (UTC" + (q >= 0 ? "+" : "") + q + ")");
          // IE.VL is also a bool property (Wednesday); the TimeSpan one is the offset (set_VL(TimeSpan), then GL(bool))
          ie.GetProperties(Any).First(p => Is(p, "VL") && p.PropertyType == typeof(TimeSpan)).SetValue(null, DateTime.UtcNow.Subtract(when), null);
          ie.GetMethods(Any).First(m => Is(m, "GL") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(bool) })).Invoke(null, new object[] { true });
          return "ok " + ((DateTime)F(ie, "ZP").GetValue(null)).ToString("s");
        });
      }
      if (a[0] == "fields" && a.Length == 3) {
        // read only: the instance fields of a type's static object (pointers as hex), for native objects behind a wrapper
        var o = F(T(a[1]), a[2]).GetValue(null); if (o == null) return "err null";
        var sb = new StringBuilder("ok " + o.GetType().FullName);
        for (var t = o.GetType(); t != null; t = t.BaseType)
          foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
            object v; try { v = f.GetValue(o); } catch { continue; }
            sb.Append(" | ").Append(f.Name).Append(' ').Append(f.FieldType.Name).Append(' ');
            if (v is IntPtr) sb.Append("0x").Append(((IntPtr)v).ToInt64().ToString("x"));
            else if (v != null && v.GetType().IsPointer) sb.Append("ptr");
            else sb.Append(v == null ? "null" : v.ToString());
          }
        return sb.ToString();
      }
      if (a[0] == "peek" && a.Length == 4) {
        // read only: n doubles at a module's RVA in this process (SilverLiningInt.dll's statics: the sky's tone map)
        var m = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
          .FirstOrDefault(x => string.Equals(x.ModuleName, a[1], StringComparison.OrdinalIgnoreCase));
        if (m == null && a[1] != "abs") return "err no module " + a[1];
        long at = (a[1] == "abs" ? 0 : m.BaseAddress.ToInt64()) + Convert.ToInt64(a[2], 16); int n = int.Parse(a[3]);
        var sb = new StringBuilder("ok");
        for (int i = 0; i < n; i++) sb.Append(' ').Append(BitConverter.Int64BitsToDouble(System.Runtime.InteropServices.Marshal.ReadInt64(new IntPtr(at + 8 * i))).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        return sb.ToString();
      }
      if (a[0] == "statics" && a.Length == 2) {
        // read only: a type's static fields, collections by their count (for finding where the game keeps things)
        var t = T(a[1]); var sb = new StringBuilder("ok");
        foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
          object v; try { v = f.GetValue(null); } catch { continue; }
          var on = OldName(f);                                   // the old name the port cites; the 3.6 one after it where they differ
          sb.Append(" | ").Append(on == f.Name ? on : on + "(" + f.Name + ")").Append(' ').Append(f.FieldType.Name).Append(' ');
          if (v == null) sb.Append("null");
          else if (v is System.Collections.ICollection) sb.Append("count ").Append(((System.Collections.ICollection)v).Count);
          else if (v is string || v.GetType().IsPrimitive || v.GetType().IsEnum) sb.Append(v);
          else if (v.GetType().IsValueType && v.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public).Length <= 4)   // small structs: TileIndex, Vector3 (their instance fields)
            sb.Append(string.Join(",", v.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public).Select(x => x.Name + "=" + x.GetValue(v))));
          else sb.Append("set");
        }
        return sb.ToString();
      }
      if (a[0] == "trains") {
        // every train (JDP.YP, by id; JDP.TotalUnitsInWorld counts its cars, JDP.cs:1015): its id (LCP.DV), type,
        // whether it can be taken (LCP.DO), cars (DKP.LP), the controlling unit (XCP.DisplayUnitString), its mph (XCP.GO)
        return OnGame(() => {
          var list = ((System.Collections.IDictionary)F(T("A.JDP"), "YP").GetValue(null)).Values;
          var sb = new StringBuilder("ok");
          foreach (var t in list) {
            var lt = t.GetType();
            var cv = F(lt, "CV").GetValue(t);
            var gv = F(lt, "GV").GetValue(t);
            int cars = (int)gv.GetType().GetProperties(Any).First(p => Is(p, "LP") && p.PropertyType == typeof(int)).GetValue(gv, null);
            sb.Append(" | ").Append(F(lt, "DV").GetValue(t)).Append(' ').Append(lt.GetProperty("Type", Any).GetValue(t, null))
              .Append(" takeable ").Append(lt.GetProperties(Any).First(p => Is(p, "DO") && p.PropertyType == typeof(bool)).GetValue(t, null))
              .Append(" cars ").Append(cars);
            if (cv != null) sb.Append(' ').Append(cv.GetType().GetProperty("DisplayUnitString", Any).GetValue(cv, null)).Append(" mph ").Append(N((double)F(cv.GetType(), "GO").GetValue(cv)));
          }
          return sb.ToString();
        });
      }
      if (a[0] == "take" && a.Length == 2) {
        // RS.TP's click on a train (RS.cs:3226-3265): takeable (LCP.DO), no train of the player's (JDP.LP), and the
        // session single player or hosting (ZR.G OR.P / OR.V; a client asks the host instead, OT.V) ->
        // JDP.XP(train, car) "Train now belongs to you" (JDP.cs:4383); the car given here is its controlling unit
        int id = int.Parse(a[1]);
        return OnGame(() => {
          var jdp = T("A.JDP");
          var held = F(jdp, "LP").GetValue(null);
          if (held != null) {
            // the train held relinquished first, as the Options menu's Relinquish (OverheadOptionsMenu RDP: JDP.EP(true,
            // true) when moving, then JDP.AP(LP, false)) - so take can be repeated in one session
            var hcv = F(held.GetType(), "CV").GetValue(held);
            if (hcv != null && Math.Abs((double)F(hcv.GetType(), "GO").GetValue(hcv)) > 0.1)
              jdp.GetMethods(Any).First(m => Is(m, "EP") && m.GetParameters().Length == 2 && m.GetParameters().All(x => x.ParameterType == typeof(bool))).Invoke(null, new object[] { true, true });
            jdp.GetMethods(Any).First(m => Is(m, "AP") && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == held.GetType() && m.GetParameters()[1].ParameterType == typeof(bool))
              .Invoke(null, new object[] { held, false });
          }
          var zr = T("A.ZR"); var state = F(zr, "G").GetValue(null);
          if (EnumOld(state) != "P" && EnumOld(state) != "V") throw new Exception("a network client (ZR.G " + EnumOld(state) + ")");
          object train = null;
          foreach (var t in ((System.Collections.IDictionary)F(jdp, "YP").GetValue(null)).Values) if ((int)F(t.GetType(), "DV").GetValue(t) == id) train = t;   // JDP.YP
          if (train == null) throw new Exception("no train " + id + " (JDP.YP)");
          var lt = train.GetType();
          if (!(bool)lt.GetProperties(Any).First(p => Is(p, "DO") && p.PropertyType == typeof(bool)).GetValue(train, null)) throw new Exception("train " + id + " cannot be taken (LCP.DO)");
          var cv = F(lt, "CV").GetValue(train);
          var xcp = T("A.XCP");
          jdp.GetMethods(Any).First(m => Is(m, "XP") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { lt, xcp, typeof(bool) })).Invoke(null, new object[] { train, cv, false });
          return "ok train " + id + " is the player's";
        });
      }
      if (a[0] == "cs" && a.Length == 2) {
        // a C# file compiled in the running game and its R8Snippet.Run() (string) called on the game's thread: probes
        // and steps without rebuilding the hook and restarting Run8. It
        // references the game's executable and the framework; Hook's helpers through R8Hook.Hook (internal: reflection)
        string file = a[1];
        var src = File.ReadAllText(file);
        var prov = new Microsoft.CSharp.CSharpCodeProvider();
        var opt = new System.CodeDom.Compiler.CompilerParameters { GenerateInMemory = true, GenerateExecutable = false };
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
          try { if (!asm.IsDynamic && !string.IsNullOrEmpty(asm.Location)) opt.ReferencedAssemblies.Add(asm.Location); } catch { }
        var res = prov.CompileAssemblyFromSource(opt, src);
        if (res.Errors.HasErrors) {
          var sb = new StringBuilder("err compile:");
          foreach (System.CodeDom.Compiler.CompilerError e in res.Errors) if (!e.IsWarning) sb.Append(" | ").Append(e.Line).Append(": ").Append(e.ErrorText);
          return sb.ToString();
        }
        var run = res.CompiledAssembly.GetType("R8Snippet").GetMethod("Run", BindingFlags.Public | BindingFlags.Static);
        return OnGame(() => "ok " + (string)run.Invoke(null, null));
      }
      if (a[0] == "tmuplace" && a.Length == 1) {
        // the Train Maker-Upper opened (KI.MV(KI.TMUMenu), as DR.F opens it, DR.cs:674), its Copy Player Train
        // (TMUMenu.QDP: PDP(JDP.LP)) and Place Train > (ZDP: VYP, KI.JV(true)) with OYP / ZYP false - a player's train,
        // not AI or a spawn point (RDP / UDP set those). The copy then follows the mouse and the game's own left click in
        // the view places it (TMUMenu.Process while VYP; DR.R: "Track not clear" and the rest refused as the game does)
        return OnGame(() => {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train to copy (JDP.LP)");
          var ki = T("A.KI");
          var di = ki.GetProperty("TMUMenu", Any).GetValue(null, null);
          ki.GetMethods(Any).First(m => Is(m, "MV") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(di)).Invoke(null, new[] { di });
          var menu = di.GetType().GetProperty("ChildControl", Any).GetValue(di, null);
          var mt = menu.GetType();
          mt.GetMethods(Any).First(m => Is(m, "PDP") && !m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == lp.GetType()).Invoke(menu, new[] { lp });
          var n = (int)F(mt, "OMP").GetValue(menu).GetType().GetProperty("Items").PropertyType.GetProperty("Count").GetValue(F(mt, "OMP").GetValue(menu).GetType().GetProperty("Items").GetValue(F(mt, "OMP").GetValue(menu), null), null);
          if (n == 0) throw new Exception("Copy Player Train left the new train empty (TMUMenu.OMP)");
          F(mt, "OYP").SetValue(menu, false);
          F(mt, "ZYP").SetValue(menu, false);
          mt.GetMethods(Any).First(m => Is(m, "ZDP") && !m.IsStatic && m.GetParameters().Length == 0).Invoke(menu, null);
          return "ok placing a copy of the player's train (" + n + " units): click the track, or tmuat";
        });
      }
      if (a[0] == "tmuat" && a.Length == 6) {
        // after tmuplace: the copy put on the track at a game position (tile x z, its frame x y z) as the Train
        // Maker-Upper's click puts it under the mouse (TMUMenu.Process, TMUMenu.cs:741-803 and 673-740): NDP.L(pos,
        // tile) the track there -> KYP (the piece) and CYP (along it), MYP; then the click's own branch, LYP and
        // PDP(List<CDP>) of the new-train list, whose thread builds the train by KDP.P(list, KYP, CYP)
        // (TMUMenu.cs:1316) into DR.O; DR.R places it once the menu is down (RS.cs:925)
        int tx = int.Parse(a[1]), tz = int.Parse(a[2]);
        float x = P(a[3]), y = P(a[4]), z = P(a[5]);
        return OnGame(() => {
          var ki = T("A.KI");
          var di = ki.GetProperty("TMUMenu", Any).GetValue(null, null);
          var menu = di.GetType().GetProperty("ChildControl", Any).GetValue(di, null);
          var mt = menu.GetType();
          if (!(bool)F(mt, "VYP").GetValue(menu)) throw new Exception("not placing: tmuplace first (TMUMenu.VYP)");
          var ndpL = T("A.NDP").GetMethods(Any).First(m => Is(m, "L") && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.Name == "TileIndex");
          var ps = ndpL.GetParameters();
          var pos = Activator.CreateInstance(ps[0].ParameterType, new object[] { x, y, z });
          var tile = Activator.CreateInstance(ps[1].ParameterType, new object[] { tx, tz });
          var fdp = ndpL.Invoke(null, new[] { pos, tile });
          if (fdp == null) throw new Exception("no track at " + tx + " " + tz + " " + x + " " + y + " " + z + " (NDP.L)");
          // the found place's piece and distance by their types (NDP.FDP.P a BTP, .O a float; 3.6 renames the nested class)
          var ft = fdp.GetType();
          var kyp = F(mt, "KYP");
          var piece = ft.GetFields(Any).First(f => f.FieldType == kyp.FieldType).GetValue(fdp);
          var along = ft.GetFields(Any).First(f => f.FieldType == typeof(float)).GetValue(fdp);
          kyp.SetValue(menu, piece);
          F(mt, "CYP").SetValue(menu, along);
          F(mt, "MYP").SetValue(menu, true);
          var items = (System.Collections.IEnumerable)F(mt, "OMP").GetValue(menu).GetType().GetProperty("Items").GetValue(F(mt, "OMP").GetValue(menu), null);
          var build = mt.GetMethods(Any).First(m => Is(m, "PDP") && !m.IsStatic && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsGenericType);
          var list = (System.Collections.IList)Activator.CreateInstance(build.GetParameters()[0].ParameterType);
          foreach (var it in items) list.Add(it);
          if (list.Count == 0) throw new Exception("the new train is empty (TMUMenu.OMP)");
          // the build thread's own first step, here, so its refusal is seen (it returns quietly on none, TMUMenu.cs:1309)
          var kdp = T("A.KDP").GetMethods(Any).First(m => Is(m, "P") && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == kyp.FieldType && m.GetParameters()[2].ParameterType == typeof(float));
          object units;
          try { units = kdp.Invoke(null, new[] { list, piece, along }); }
          catch (TargetInvocationException e) { throw new Exception("KDP.P threw: " + e.InnerException.GetType().Name + ": " + e.InnerException.Message); }
          int made = units == null ? 0 : ((System.Collections.ICollection)units).Count;
          if (made == 0) throw new Exception("KDP.P made no units at " + along + " m along the piece (the build would stop here)");
          F(mt, "LYP").SetValue(menu, true);
          build.Invoke(menu, new object[] { list });
          return "ok building " + list.Count + " units (KDP.P made " + made + ") at " + along + " m along the piece; the menu down then places it (DR.R)";
        });
      }
      if ((a[0] == "spawn" || a[0] == "spawnai") && a.Length >= 2) {
        // the Load/Save menu's Spawn / Spawn As AI on a Train save of the region's Trains\ (LoadSaveMenu.VDP,
        // LoadSaveMenu.cs:148-203; buttons LoadSave_LoadScenarioButton / LoadSave_LoadAsAIButton, LoadSaveMenu.xaml):
        // DR.D(file, KVP.L, true), as AI KVP.J; the train at its saved place, unless "Track not clear" (DR.cs:854-870)
        string name = string.Join(" ", a.Skip(1)); bool ai = a[0] == "spawnai";
        return OnGame(() => {
          if (F(T("A.CVP"), "I").GetValue(null) == null) throw new Exception("no session (CVP.I)");
          var region = (string)F(T("A.MRP"), "T").GetValue(null);
          var file = Path.Combine(System.Windows.Forms.Application.StartupPath, "Content", "V3Routes", "Regions", region, "Trains", name + ".info");
          var scn = T("RunEight.ScnInfo");
          var info = scn.GetMethod("ReadFromFile", Any, null, new[] { typeof(string) }, null).Invoke(null, new object[] { file });
          if (info == null) throw new Exception("no train save " + file);
          if (F(scn, "SaveType").GetValue(info).ToString() != "Train") throw new Exception(name + " is not a Train save");
          var kvp = T("A.KVP");
          T("A.DR").GetMethods(Any).First(m => Is(m, "D") && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string), kvp, typeof(bool) }))
            .Invoke(null, new[] { F(scn, "Filename").GetValue(info), EnumNew(kvp, ai ? "J" : "L"), true });
          return "ok spawning " + name + (ai ? " as AI" : "");
        });
      }
      if (a[0] == "ds") {
        // the dispatcher's screens (KI.DispatchScreens, one a loaded route; DispatchScreen.BK its route id): no
        // argument lists them; with a route's name or id, its screen opened as the game's DS-screen keys do
        // (KI.JV(int), KI.cs:1983: PV = its index, QV() shows it). `shot keep` then shoots it with the screen open.
        return OnGame(() => {
          var ki = T("A.KI");
          var screens = (System.Collections.IEnumerable)ki.GetProperty("DispatchScreens", Any).GetValue(null, null);
          if (a.Length == 1) {
            var sb = new StringBuilder("ok");
            foreach (var s in screens) { var c = s.GetType().GetProperty("ChildControl", Any).GetValue(s, null); sb.Append(" | ").Append(F(c.GetType(), "BK").GetValue(c)); }
            return sb.ToString();
          }
          int id;
          if (!int.TryParse(a[1], out id))
            id = (int)T("A.MRP").GetMethods(Any).First(m => Is(m, "LP") && m.ReturnType == typeof(int) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) })).Invoke(null, new object[] { a[1] });
          ki.GetMethods(Any).First(m => Is(m, "JV") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(int) })).Invoke(null, new object[] { id });
          return "ok ds " + id;
        });
      }
      if (a[0] == "handbrakes" && a.Length == 2 && (a[1] == "on" || a[1] == "off")) {
        // the player's train's handbrakes as its keys set them (port_controls.md): ParkingBrake LeftShift+F5
        // JDP.EP(true, true, true), ParkingBrakeRelease F5 JDP.EP(false, false) (JDP.cs:4271)
        bool on = a[1] == "on";
        return OnGame(() => {
          var jdp = T("A.JDP");
          if (F(jdp, "LP").GetValue(null) == null) throw new Exception("no player's train (JDP.LP)");
          jdp.GetMethods(Any).First(m => Is(m, "EP") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(bool), typeof(bool), typeof(bool) }))
            .Invoke(null, new object[] { on, on, on });
          return "ok handbrakes " + a[1];
        });
      }
      if (a[0] == "engines" && (a.Length == 1 || a[1] == "start" || a[1] == "run" || a[1] == "stop")) {
        // every locomotive of the player's train through its cab's own controls (port_controls.md): start = the
        // breakers in as their keys set them (CB_Control EU(true, true) LD, CB_EngineRun AH VD, CB_GenField XH GD,
        // CB_DynamicBrake EH PD) and the engineStart button (VLP.NV, VLP.cs:896: isolation QK P or L, not running HF,
        // not cranking QF -> PQ(true)); run = the IsolationSwitch to Run (VLP.DL: HU(DF.V)); stop = engineStop (PQ(false)).
        // QDP.PQ(bool) (QDP.cs:13236): start with fuel SF > 0 sets cranking QF for a crank time JK by power model, stop
        // clears QF and running HF. Each locomotive's state: unit, isolation QK, HF, QF, fuel SF, breakers.
        string what = a.Length == 1 ? "" : a[1];
        return OnGame(() => {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train (JDP.LP)");
          var df = T("A.DF");
          var sb = new StringBuilder("ok");
          foreach (var u in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp)) {
            var q = u.GetType();
            if (CO(q.Name) != "QDP") continue;                    // by its old name (3.6: WSA)
            Func<string, Type[], MethodInfo> M = (n, ps) => q.GetMethods(Any).First(m => Is(m, n) && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(ps));
            Func<string, bool> B = n => (bool)F(q, n).GetValue(u);
            var bb = new[] { typeof(bool), typeof(bool) };
            if (what == "start") {
              if (!B("LD")) M("EU", bb).Invoke(u, new object[] { true, true });
              if (!B("VD")) M("AH", bb).Invoke(u, new object[] { true, true });
              if (!B("GD")) M("XH", bb).Invoke(u, new object[] { true, true });
              if (!B("PD")) M("EH", bb).Invoke(u, new object[] { true, true });
              var qk = EnumOld(F(q, "QK").GetValue(u));
              if ((qk == "P" || qk == "L") && !B("HF") && !B("QF")) M("PQ", new[] { typeof(bool) }).Invoke(u, new object[] { true });
            }
            if (what == "run") M("HU", new[] { df }).Invoke(u, new[] { EnumNew(df, "V") });
            if (what == "stop") M("PQ", new[] { typeof(bool) }).Invoke(u, new object[] { false });
            sb.Append(" | ").Append(q.GetProperty("DisplayUnitString", Any).GetValue(u, null)).Append(" QK ").Append(EnumOld(F(q, "QK").GetValue(u)))
              .Append(" HF ").Append(B("HF")).Append(" QF ").Append(B("QF")).Append(" SF ").Append(N((double)F(q, "SF").GetValue(u))).Append(" LD VD GD PD ")
              .Append(B("LD") ? 1 : 0).Append(B("VD") ? 1 : 0).Append(B("GD") ? 1 : 0).Append(B("PD") ? 1 : 0);
          }
          return sb.ToString();
        });
      }
      if (a[0] == "drive" && (a.Length == 1 || a.Length == 5)) {
        // the player's controlling unit (JDP.LP the player's train, LCP.CV its controlling unit; QDP.NH acts only on it,
        // QDP.cs:17119) set through the cab's own lever methods (YCP / VLP dispatch, IL 486070-486092): reverser
        // IU(float, bool) as the ReverserLever (YCP.ML), throttle one notch at a time BH() / HH() as the ThrottleLever
        // (YCP.NL), train brake WQ(float), independent BU(float). With no arguments: only the state.
        return OnGame(() => {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train (JDP.LP)");
          var cv = F(lp.GetType(), "CV").GetValue(lp);
          if (cv == null || CO(cv.GetType().Name) != "QDP") throw new Exception("the player's train has no controlling locomotive (LCP.CV)");
          var q = cv.GetType();
          Func<string, Type[], MethodInfo> M = (n, ps) => q.GetMethods(Any).First(m => Is(m, n) && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(ps));
          var notchProp = q.GetProperties(Any).First(p => Is(p, "QU") && p.PropertyType == typeof(byte));
          Func<int> notch = () => (byte)notchProp.GetValue(cv, null);
          if (a.Length == 5) {
            float rev = P(a[1]), train = P(a[3]), indy = P(a[4]); int want = int.Parse(a[2]);
            var up = M("BH", new Type[0]); var down = M("HH", new Type[0]);
            if ((float)F(q, "IV").GetValue(cv) != rev) {
              for (int i = 0; i < 9 && notch() > 0; i++) down.Invoke(cv, null);   // the game refuses the reverser off idle
              M("IU", new[] { typeof(float), typeof(bool) }).Invoke(cv, new object[] { rev, false });
            }
            for (int i = 0; i < 9 && notch() < want; i++) up.Invoke(cv, null);
            for (int i = 0; i < 9 && notch() > want; i++) down.Invoke(cv, null);
            M("WQ", new[] { typeof(float) }).Invoke(cv, new object[] { train });
            M("BU", new[] { typeof(float) }).Invoke(cv, new object[] { indy });
          }
          // and the gauges of the game's DrivingData line (ShiftZDisplay YDP): MR EU() (float), ER RG.I, BP RG.L.P, BC
          // RG.K.P; the cars with a handbrake on (XCP.PZ)
          float mr = (float)q.GetMethods(Any).First(m => Is(m, "EU") && m.ReturnType == typeof(float) && m.GetParameters().Length == 0).Invoke(cv, null);
          int hand = 0;
          foreach (var car in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp))
            if ((bool)F(car.GetType(), "PZ").GetValue(car)) hand++;
          return "ok rev " + N((float)F(q, "IV").GetValue(cv)) + " notch " + notch() + " train " + N((float)F(q, "RD").GetValue(cv)) +
            " indy " + N((float)F(q, "UD").GetValue(cv)) + " mph " + N((double)F(q, "GO").GetValue(cv)) +
            " MR " + N(mr) + " ER " + N(Convert.ToDouble(Chain(cv, "RG.I"))) + " BP " + N(Convert.ToDouble(Chain(cv, "RG.L.P"))) +
            " BC " + N(Convert.ToDouble(Chain(cv, "RG.K.P"))) + " handbrakes " + hand;
        });
      }
      if (a[0] == "consist") {
        // the player's train in its order (LCP.GV): each unit's index, name (DisplayUnitString), its type, mph (GO)
        return OnGame(() => {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train (JDP.LP)");
          var sb = new StringBuilder("ok"); int i = 0;
          foreach (var u in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp))
            sb.Append(" | ").Append(i++).Append(' ').Append(u.GetType().GetProperty("DisplayUnitString", Any).GetValue(u, null)).Append(' ').Append(CO(u.GetType().Name));
          return sb.ToString();
        });
      }
      if (a[0] == "uncouple" && a.Length == 3) {
        // the CouplerMenu's uncoupling lever (CouplerMenu.YDP, CouplerMenu.cs:1430-1470) on coupler <c> (XCP.YZ[c], a
        // CCP) of unit <k> of the player's train: refused under stretch (CCP.SU() false: "Too much stretch-force on the
        // coupler; cannot release Coupler-Pin"); a local train (LCP.GO) CCP.EU(), else HMP.P(ccp, CVP.I.Q.YP)
        int k = int.Parse(a[1]), c = int.Parse(a[2]);
        return OnGame(() => {
          string at = "train";
          try {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train (JDP.LP)");
          object unit = null; int i = 0;
          foreach (var u in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp)) if (i++ == k) unit = u;
          if (unit == null) throw new Exception("no unit " + k);
          at = "XCP.YZ";
          var ccp = ((System.Collections.IList)F(unit.GetType(), "YZ").GetValue(unit))[c];   // XCP.YZ, a List<CCP>
          if (ccp == null) throw new Exception("no coupler " + c);
          var ct = ccp.GetType();
          at = "CCP.SU";
          // by name and return type: the obfuscated CCP has more than one parameterless SU and EU
          Func<string, Type, MethodInfo> M0 = (n, rt) => ct.GetMethods(Any).First(m => Is(m, n) && m.ReturnType == rt && m.GetParameters().Length == 0);
          if (!(bool)M0("SU", typeof(bool)).Invoke(ccp, null)) return "ok refused: too much stretch-force on the coupler";
          at = "XCP.TG";
          var tg = F(unit.GetType(), "TG").GetValue(unit);
          at = "LCP.GO";
          bool local = (bool)tg.GetType().GetProperties(Any).First(p => Is(p, "GO") && p.PropertyType == typeof(bool)).GetValue(tg, null);
          at = local ? "CCP.EU" : "HMP.P";
          if (local) M0("EU", typeof(void)).Invoke(ccp, null);
          else {
            var q = F(T("A.CVP"), "I").GetValue(null); q = F(q.GetType(), "Q").GetValue(q);
            var yp = F(q.GetType(), "YP").GetValue(q);
            T("A.HMP").GetMethods(Any).First(m => Is(m, "P") && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == ct).Invoke(null, new[] { ccp, yp });
          }
          return "ok uncoupled unit " + k + " coupler " + c + " (" + unit.GetType().GetProperty("DisplayUnitString", Any).GetValue(unit, null) + ")";
          } catch (TargetInvocationException e) { throw new Exception("at " + at + ": " + e.InnerException.GetType().Name + " " + e.InnerException.Message + " " + e.InnerException.StackTrace); }
          catch (Exception e) { throw new Exception("at " + at + ": " + e.GetType().Name + " " + e.Message); }
        });
      }
      if (a[0] == "cars" && a.Length <= 2) {
        // the player's train (or train <id> of JDP.YP) unit by unit (LCP.GV): mass HU (Max(LO + QU, 2), US tons), load
        // QU, brake cylinder RG.K.P, brake pipe RG.L.P, handbrake PZ; a locomotive also its role (QDP.OJ) and
        // equalizing reservoir RG.I; then the sums
        return OnGame(() => {
          object lp = null;
          if (a.Length == 2) { foreach (var t in ((System.Collections.IDictionary)F(T("A.JDP"), "YP").GetValue(null)).Values) if ((int)F(t.GetType(), "DV").GetValue(t) == int.Parse(a[1])) lp = t; }
          else lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception(a.Length == 2 ? "no train " + a[1] + " (JDP.YP)" : "no player's train (JDP.LP)");
          var sb = new StringBuilder("ok"); int i = 0; double tons = 0, bcMax = 0; int hand = 0, braked = 0;
          foreach (var u in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp)) {
            var t = u.GetType();
            float hu = (float)t.GetProperties(Any).First(p => Is(p, "HU") && p.PropertyType == typeof(float)).GetValue(u, null);
            float qu = (float)t.GetProperties(Any).First(p => Is(p, "QU") && p.PropertyType == typeof(float)).GetValue(u, null);
            double bc = Convert.ToDouble(Chain(u, "RG.K.P")), bp = Convert.ToDouble(Chain(u, "RG.L.P"));
            bool pz = (bool)F(t, "PZ").GetValue(u);
            tons += hu; bcMax = Math.Max(bcMax, bc); if (pz) hand++; if (bc > 1) braked++;
            sb.Append(" | ").Append(i++).Append(' ').Append(t.GetProperty("DisplayUnitString", Any).GetValue(u, null)).Append(" t ").Append(N(Math.Round(hu, 2)))
              .Append(" load ").Append(N(Math.Round(qu, 2))).Append(" BP ").Append(N(Math.Round(bp, 1))).Append(" BC ").Append(N(Math.Round(bc, 1))).Append(pz ? " HB" : "");
            if (CO(t.Name) == "QDP") sb.Append(" role ").Append(F(t, "OJ").GetValue(u)).Append(" ER ").Append(N(Math.Round(Convert.ToDouble(Chain(u, "RG.I")), 1)));
          }
          return "ok units " + i + " tons " + N(Math.Round(tons, 1)) + " braked " + braked + " max BC " + N(Math.Round(bcMax, 1)) + " handbrakes " + hand + sb.ToString().Substring(2);
        });
      }
      if (a[0] == "cocks" && a.Length == 4) {
        // the CouplerMenu's angle cocks with LeftShift: both of a joint (CouplerMenu.PDP(AngleCockState), :1100-1200):
        // the joint's (CCP.WP, a DCP) R and U each CCP.QU(AngleCockState); the train marked changed (LCP.FG)
        int k = int.Parse(a[1]), c = int.Parse(a[2]); string state = a[3] == "closed" ? "Closed" : a[3] == "open" ? "Open" : a[3];
        return OnGame(() => {
          var lp = F(T("A.JDP"), "LP").GetValue(null);
          if (lp == null) throw new Exception("no player's train (JDP.LP)");
          object unit = null; int i = 0;
          foreach (var u in (System.Collections.IEnumerable)F(lp.GetType(), "GV").GetValue(lp)) if (i++ == k) unit = u;
          if (unit == null) throw new Exception("no unit " + k);
          var ccp = ((System.Collections.IList)F(unit.GetType(), "YZ").GetValue(unit))[c];
          var joint = F(ccp.GetType(), "WP").GetValue(ccp);
          if (joint == null) throw new Exception("coupler " + c + " of unit " + k + " is not joined (CCP.WP)");
          var acs = T("RunEight.AngleCockState");
          var qu = ccp.GetType().GetMethods(Any).First(m => Is(m, "QU") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == acs);
          var v = EnumNew(acs, state);
          foreach (var side in new[] { "R", "U" }) qu.Invoke(F(joint.GetType(), side).GetValue(joint), new[] { v });
          var tg = F(unit.GetType(), "TG").GetValue(unit);
          var fg = tg.GetType().GetFields(Any).FirstOrDefault(x => Is(x, "FG") && x.FieldType == typeof(bool));
          if (fg != null) fg.SetValue(tg, true); else tg.GetType().GetProperties(Any).First(p => Is(p, "FG") && p.PropertyType == typeof(bool)).SetValue(tg, true, null);
          return "ok anglecocks " + state + " at unit " + k + " coupler " + c;
        });
      }
      if (a[0] == "get" && a.Length == 2) return OnGame(() => "ok " + Show(Walk(a[1], null)));
      if (a[0] == "set" && a.Length >= 3) return OnGame(() => { SetPath(a[1], string.Join(" ", a.Skip(2))); return "ok " + Show(Walk(a[1], null)); });
      if (a[0] == "hold" && a.Length >= 3) {
        // a value kept: set now and again every 5 ms (what the game works out each frame, as IE.OvercastScalar)
        string path = a[1], text = string.Join(" ", a.Skip(2));
        OnGame(() => { SetPath(path, text); return "ok"; });
        lock (holds) holds[path] = text;
        if (holder == null) {
          holder = new Thread(() => {
            while (true) {
              System.Collections.Generic.KeyValuePair<string, string>[] hs; lock (holds) hs = holds.ToArray();
              if (hs.Length > 0) try { OnGame(() => { foreach (var h in hs) try { SetPath(h.Key, h.Value); } catch (Exception) { } return "ok"; }); } catch (Exception) { }
              Thread.Sleep(5);
            }
          }) { IsBackground = true, Name = "R8Hook hold" };
          holder.Start();
        }
        return "ok holding " + path + " = " + text;
      }
      if (a[0] == "unhold") { lock (holds) { if (a.Length == 2) holds.Remove(a[1]); else holds.Clear(); return "ok " + holds.Count + " held"; } }
      if (a[0] == "holds") { lock (holds) return "ok " + holds.Count + string.Concat(holds.Select(h => " | " + h.Key + " = " + h.Value)); }
      if (a[0] == "call" && a.Length >= 3) return OnGame(() => {
        // a static method by name, the overload whose parameters the arguments parse as (obfuscated names repeat across
        // overloads); its result
        // <method>:<return type name> picks among overloads that differ by return type alone (IE.VL: void, Vector4)
        var t = T(a[1]); var args = a.Skip(3).ToArray(); var mn = a[2].Split(':');
        foreach (var m in t.GetMethods(Any).Where(x => Is(x, mn[0]) && x.IsStatic && x.GetParameters().Length == args.Length && (mn.Length < 2 || CO(x.ReturnType.Name) == mn[1]))) {
          object[] vs;
          try { vs = m.GetParameters().Select((q, i) => Parse(args[i], q.ParameterType)).ToArray(); } catch (Exception) { continue; }
          return "ok " + Show(m.Invoke(null, vs));
        }
        return "err no static " + a[1] + "." + a[2] + " taking " + args.Length + " such arguments";
      });
      if (a[0] == "stations" && a.Length == 1) return OnGame(() => {
        // the weather stations, nearest first: index, name, metres from the camera, today's day (KZP), and whether one
        // storms now (ZTP.O, its cumulonimbus layer)
        var all = Stations(); int d = Today(); var sb = new StringBuilder("ok day " + d);
        foreach (var s in all.OrderBy(StationDist)) {
          var day = ((Array)F(s.GetType(), "V").GetValue(s)).GetValue(d);
          sb.Append(" | ").Append(all.IndexOf(s)).Append(' ').Append(((string)F(s.GetType(), "R").GetValue(s)).Replace(' ', '_')).Append(" m ").Append(N(Math.Round(StationDist(s))))
            .Append(DayText(day)).Append(" stormnow ").Append(F(s.GetType(), "O").GetValue(s) != null);
        }
        return sb.ToString();
      });
      if (a[0] == "today" && a.Length >= 2) return OnGame(() => {
        // today's day of stations (<index>, near: the nearest the camera, all) written key=value (the keys of
        // `stations`; tsxz x,z), then the WX mode Auto (CVP.K.HV P: the other modes override the day, ZTP.JL) and
        // FZP.I, so the next FZP.ZP has every station copy its day again (ZTP.VL(true) -> JL) as at a new day
        var all = Stations(); int d = Today();
        var which = a[1] == "all" ? all : a[1] == "near" ? new System.Collections.Generic.List<object> { all.OrderBy(StationDist).First() } : new System.Collections.Generic.List<object> { all[int.Parse(a[1])] };
        var sb = new StringBuilder("ok day " + d);
        foreach (var s in which) {
          var arr = (Array)F(s.GetType(), "V").GetValue(s); var day = arr.GetValue(d);
          foreach (var kv in a.Skip(2)) {
            var e = kv.IndexOf('='); if (e < 0) throw new Exception("not key=value: " + kv);
            var key = DayKeys.FirstOrDefault(k => k[0] == kv.Substring(0, e)); if (key == null) throw new Exception("no key " + kv.Substring(0, e) + " (" + string.Join(" ", DayKeys.Select(k => k[0])) + ")");
            var f = F(day.GetType(), key[1]); f.SetValue(day, Parse(kv.Substring(e + 1), f.FieldType));
          }
          arr.SetValue(day, d);
          sb.Append(" | ").Append(((string)F(s.GetType(), "R").GetValue(s)).Replace(' ', '_')).Append(DayText(day));
        }
        var k0 = F(T("A.CVP"), "K").GetValue(null); var hv = F(k0.GetType(), "HV"); hv.SetValue(k0, EnumNew(hv.FieldType, "P"));
        F(T("A.FZP"), "I").SetValue(null, true);
        return sb.ToString();
      });
      if (a[0] == "watch" && a.Length >= 3) {
        // read only, on a thread of its own for <s> seconds: each <path> sampled every 5 ms, a line recorded whenever
        // one changes (at most 2000); `watchlog` returns them. A path is a chain of fields or properties, [i] indexing
        // a list (a dictionary by its values), from a root: <Type>:<chain> a type's static (A.JDP:LP.CV.GO), mine: the
        // player's train (JDP.LP), new: the first train to appear after the watch starts (JDP.YP), train<id>: one by id
        double secs = P(a[1]); var paths = a.Skip(2).ToArray();
        lock (watchLog) watchLog.Clear();
        var yp = F(T("A.JDP"), "YP");
        Func<System.Collections.Generic.IEnumerable<object>> trains = () => ((System.Collections.IDictionary)yp.GetValue(null)).Values.Cast<object>().ToList();
        var seen = new System.Collections.Generic.HashSet<int>(trains().Select(t => (int)F(t.GetType(), "DV").GetValue(t)));
        new Thread(() => {
          var t0 = DateTime.Now; object nt = null; string last = "";
          while ((DateTime.Now - t0).TotalSeconds < secs) {
            try {
              if (nt == null) nt = trains().FirstOrDefault(t => !seen.Contains((int)F(t.GetType(), "DV").GetValue(t)));
              var vals = paths.Select(p => { try { return p + " " + Show(Walk(p, nt)); } catch (Exception e) { return p + " ?" + e.Message; } }).ToArray();
              var rec = string.Join(" | ", vals);
              if (rec != last) { last = rec; lock (watchLog) if (watchLog.Count < 2000) watchLog.Add(N(Math.Round((DateTime.Now - t0).TotalSeconds, 3)) + " " + rec); }
            } catch (Exception) { }
            Thread.Sleep(5);
          }
        }) { IsBackground = true, Name = "R8Hook watch" }.Start();
        return "ok watching " + paths.Length + " for " + a[1] + " s";
      }
      if (a[0] == "watchlog") { lock (watchLog) return "ok " + watchLog.Count + (watchLog.Count > 0 ? " | " + string.Join(" || ", watchLog) : ""); }
      if ((a[0] == "switches" && a.Length <= 2) || ((a[0] == "switch" || a[0] == "throw") && a.Length == 2)) {
        // the switches (MRP.G's routes, UTP.D each a NTP): one named as the port names it, <route>|<section id> - the
        // route's folder MRP.PP(NTP.L) and its section NTP.WP (UTP.cs:455-470: K = the section, WP = K.G, L = UTP.T).
        //   switches [n]  the n (5) nearest the camera: key, thrown (IsThrownReverse), armed (OP), metres to the stand
        //   switch <key>  that one's state
        //   throw <key>   armed as a click arms it (RDP.cs:1446-1523: every switch's OP cleared, its own set); the game's
        //                 NTP.TP then counts I = 0.46293 s down and throws it, or refuses, through NP(true, id) with its
        //                 own messages (a locked CTC switch, wheels on it: NTP.cs:242-330)
        return OnGame(() => {
          var ntp = T("A.NTP");
          var mrp = T("A.MRP");
          var name = mrp.GetMethods(Any).First(m => Is(m, "PP") && m.ReturnType == typeof(string) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(int) }));
          var thrown = ntp.GetProperty("IsThrownReverse", Any);
          Func<string, Type, FieldInfo> FT = (n, ft) => ntp.GetFields(Any).First(x => Is(x, n) && x.FieldType == ft);
          FieldInfo fL = FT("L", typeof(int)), fWP = FT("WP", typeof(int)), fOP = FT("OP", typeof(bool)), fQ = F(ntp, "Q");
          var all = new System.Collections.Generic.List<object>();
          foreach (var r in (System.Collections.IEnumerable)F(mrp, "G").GetValue(null))
            foreach (var s in (System.Collections.IEnumerable)F(r.GetType(), "D").GetValue(r)) all.Add(s);
          Func<object, string> Key = s => name.Invoke(null, new object[] { (int)fL.GetValue(s) }) + "|" + fWP.GetValue(s);
          Func<object, string> State = s => Key(s) + " thrown " + thrown.GetValue(s, null) + " armed " + fOP.GetValue(s);
          if (a[0] == "switches") {
            // metres from the camera to the stand (YN Q: V in tile L), tiles apart as GA.AL: 844.3211 m east, 1026.0822 m south
            var cam = Camera(); var ct = cam.GetType();
            var ctile = ct.GetProperty("TileXZ", Any).GetValue(cam, null); var cd = F(ct, "D").GetValue(cam);
            Func<object, string, int> TI = (t, k) => (int)t.GetType().GetField(k).GetValue(t);
            Func<object, double> Dist = s => {
              var q = fQ.GetValue(s); var v = F(q.GetType(), "V").GetValue(q); var t = F(q.GetType(), "L").GetValue(q);
              double dx = (TI(t, "x") - TI(ctile, "x")) * 844.3211 + G(v, "X") - G(cd, "X");
              double dz = (TI(ctile, "z") - TI(t, "z")) * 1026.0822 + G(v, "Z") - G(cd, "Z");
              return Math.Sqrt(dx * dx + dz * dz);
            };
            var sb = new StringBuilder("ok");
            foreach (var s in all.OrderBy(Dist).Take(a.Length == 2 ? int.Parse(a[1]) : 5))
              sb.Append(" | ").Append(State(s)).Append(" m ").Append(N(Math.Round(Dist(s), 1)));
            return sb.ToString();
          }
          var sw = all.FirstOrDefault(s => Key(s) == a[1]);
          if (sw == null) throw new Exception("no switch " + a[1] + " (MRP.G)");
          if (a[0] == "throw") {
            foreach (var s in all) fOP.SetValue(s, false);
            fOP.SetValue(sw, true);
          }
          return "ok " + State(sw);
        });
      }
      return "err unknown command: " + a[0];
    }
  }
}
