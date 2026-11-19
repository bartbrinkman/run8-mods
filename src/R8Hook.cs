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
//   veil on|off                           -> ok ..   our Options > Graphics > Fence Veil (on by default, R8Hook.ini): the
//                                            .tx8 of R8Hook\veil in the game's texture caches in memory, models repointed
//   beds [on|off]                         -> ok ..   our Options > Graphics > Turnout Beds (on by default, R8Hook.ini
//                                            beds=0): the port's merged turnout beds (tools/r8bedexport.js) in the loaded tiles
//   wires [on|off]                        -> ok ..   our Options > Graphics > Power Lines (on by default, R8Hook.ini): the
//                                            .rn8 of R8Hook\wires\<region> into the loaded tiles' scenery (XNP.DL)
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

namespace R8Hook {
  public static class Hook {
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    static string dir = "";
    static readonly System.Collections.Generic.List<string> watchLog = new System.Collections.Generic.List<string>();

    public static int Start(string arg) {
      dir = arg ?? "";
      Log("started in " + Path.GetFileName(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName));
      LoadNames();
#if PUBLIC
      // the public build (github.com/bartbrinkman/run8-mods; Bart, 2026-11-19): no Fence Veil (its textures are the game's
      // own, rebuilt: not handed out), and the command port only when R8Hook.ini says control=1
      if (IniIs("control", "1")) new Thread(Serve) { IsBackground = true, Name = "R8Hook" }.Start();
      else Log("command port off (R8Hook.ini: control=1 to turn it on)");
#else
      new Thread(Serve) { IsBackground = true, Name = "R8Hook" }.Start();
      new Thread(VeilLoop) { IsBackground = true, Name = "R8Hook veil" }.Start();
#endif
      new Thread(WiresLoop) { IsBackground = true, Name = "R8Hook wires" }.Start();
      new Thread(BedsLoop) { IsBackground = true, Name = "R8Hook beds" }.Start();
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
    static void LoadNames() {
      var p = Path.Combine(dir, "R8Hook.names");
      if (!File.Exists(p)) return;
      foreach (var line in File.ReadAllLines(p)) {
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

    // veil: the fence textures of tools/r8veil.py build (R8Hook\veil beside the exe) put in the game's texture caches in
    // memory, its files untouched. Our "Fence Veil" in its Options > Graphics menu, on unless unchecked (R8Hook.ini
    // veil=0), applied whenever a session is up (VeilLoop). A cache (IX: JDP.H, XNP.P, QNP.J, PVP.K, CA.Q) keys a file by
    // IX.Q(string) then IX.H(string) (IX.cs:208, 726) and never disposes (IX.cs); a model keeps the texture it was given
    // (MY.P, RZP.cs:354), so the loaded ones are repointed (RZP.G's JN, JN.J's MY) and the key holds the new one for
    // models loaded later. Each mod file read once, by IX's own reader (IX.cs:284).
    class RefEq : System.Collections.Generic.IEqualityComparer<object> {
      public new bool Equals(object x, object y) { return ReferenceEquals(x, y); }
      public int GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
    }
    class VeilEntry { public object Ix; public string Key; public object Old, New; }
    static readonly System.Collections.Generic.List<VeilEntry> veiled = new System.Collections.Generic.List<VeilEntry>();
    static readonly System.Collections.Generic.Dictionary<string, object> veilTex = new System.Collections.Generic.Dictionary<string, object>();
    static readonly System.Collections.Generic.Dictionary<object, object> veilSwap = new System.Collections.Generic.Dictionary<object, object>(new RefEq());
    static int veilAgain;                                                 // ticks left to repoint models added mid-swap
    static object veilMenu, veilItem;                                     // the options menu our item is in; the item
    static string VeilDir() { return Path.Combine(dir, "R8Hook", "veil"); }
    static string VeilIni() { return Path.Combine(dir, "R8Hook.ini"); }
    static bool VeilWanted() { return IniOn("veil"); }
    static void VeilSave(bool on) { IniSave("veil", on); }
    // R8Hook.ini: key=0 turns one of ours off; on when absent
    static bool IniOn(string key) { try { return !File.ReadAllLines(VeilIni()).Any(l => l.Trim() == key + "=0"); } catch { return true; } }
    static bool IniIs(string key, string value) { try { return File.ReadAllLines(VeilIni()).Any(l => l.Trim() == key + "=" + value); } catch { return false; } }
    static void IniSave(string key, bool on) {
      try {
        var keep = File.Exists(VeilIni()) ? File.ReadAllLines(VeilIni()).Where(l => l.Trim().Length > 0 && !l.Trim().StartsWith(key + "=")).ToList() : new System.Collections.Generic.List<string>();
        keep.Add(key + "=" + (on ? 1 : 0));
        File.WriteAllText(VeilIni(), string.Join("\r\n", keep) + "\r\n");
      } catch (Exception e) { Log("R8Hook.ini: " + e.Message); }
    }
    // the field of that name whose type is a list of elem (the obfuscator reuses names in a type)
    static System.Collections.IEnumerable ListOf(object o, string name, string elem) {
      var f = o.GetType().GetFields(Any).FirstOrDefault(x => Is(x, name) && x.FieldType.IsGenericType && CO(x.FieldType.GetGenericArguments()[0].Name) == elem);
      if (f == null) throw new Exception(o.GetType().Name + "." + name + " (a list of " + elem + ") not found");
      return (System.Collections.IEnumerable)f.GetValue(o);
    }
    static Type IX() { return T("A.IX"); }
    static MethodInfo IXM(string n, Type rt) { return IX().GetMethods(Any).First(m => Is(m, n) && m.ReturnType == rt && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string) })); }
    static System.Collections.Generic.List<object> VeilCaches() {
      return new[] { "JDP.H", "XNP.P", "QNP.J", "PVP.K", "CA.Q" }.Select(s => {
        var p = s.Split('.'); return T("A." + p[0]).GetFields(Any).First(x => Is(x, p[1]) && x.FieldType == IX()).GetValue(null);
      }).Where(o => o != null).Distinct(new RefEq()).ToList();
    }
    static int Repoint(System.Collections.Generic.Dictionary<object, object> to) {
      int n = 0;
      foreach (var c in VeilCaches()) {
        var models = (System.Collections.IDictionary)F(IX(), "L").GetValue(c);
        System.Collections.Generic.List<object> ms; lock (models) ms = models.Values.Cast<object>().ToList();
        foreach (var m in ms) foreach (var jn in ListOf(m, "G", "JN")) foreach (var my in ListOf(jn, "J", "MY")) {
          var f = F(my.GetType(), "P"); var t = f.GetValue(my); object nt;
          if (t != null && to.TryGetValue(t, out nt)) { f.SetValue(my, nt); n++; }
        }
      }
      return n;
    }
    // the caches not veiled yet (some are made with a session: PVP.K, CA.Q)
    static string VeilOn() {
      var ix = IX(); var blank = F(ix, "G").GetValue(null);
      var norm = IXM("Q", typeof(string)); var alias = IXM("H", typeof(string)); var read = IXM("Q", F(ix, "G").FieldType);
      var vd = VeilDir();
      if (!Directory.Exists(vd)) return "err no " + vd + " (python tools/r8veil.py build)";
      var files = Directory.GetFiles(vd, "*.tx8", SearchOption.AllDirectories);
      var caches = VeilCaches().Where(c => !veiled.Any(e => ReferenceEquals(e.Ix, c))).ToList();
      if (caches.Count == 0) return "ok veiled";
      var swap = new System.Collections.Generic.Dictionary<object, object>(new RefEq());
      int inUse = 0, ahead = 0;
      foreach (var p in files) {
        var rel = p.Substring(vd.Length + 1);
        object nt;
        if (!veilTex.TryGetValue(p, out nt)) {
          nt = read.Invoke(caches[0], new object[] { p.Substring(0, p.Length - 4) });
          if (ReferenceEquals(nt, blank)) return "err " + rel + " not read (run8hook.log: the game's message)";
          veilTex[p] = nt;
        }
        foreach (var c in caches) {
          var key = (string)alias.Invoke(c, new object[] { (string)norm.Invoke(c, new object[] { rel }) });
          var v = (System.Collections.IDictionary)F(ix, "V").GetValue(c);
          lock (F(ix, "F").GetValue(c)) lock (v) {
            // the models' names may differ in case from the file's: every key of it taken
            var hit = v.Keys.Cast<string>().Where(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var k in hit) { var old = v[k]; veiled.Add(new VeilEntry { Ix = c, Key = k, Old = old, New = nt }); swap[old] = nt; v[k] = nt; inUse++; }
            if (hit.Count == 0) { veiled.Add(new VeilEntry { Ix = c, Key = key, Old = null, New = nt }); v[key] = nt; ahead++; }
          }
        }
      }
      foreach (var kv in swap) veilSwap[kv.Key] = kv.Value;
      veilAgain = 3;
      return "ok " + files.Length + " textures, " + caches.Count + " caches: " + inUse + " in use, " + ahead + " ahead of their load, " + Repoint(swap) + " model parts";
    }
    static string VeilOff() {
      if (veiled.Count == 0) return "ok not veiled";
      var ix = IX(); var read = IXM("Q", F(ix, "G").FieldType);
      var back = new System.Collections.Generic.Dictionary<object, object>(new RefEq());
      foreach (var e in veiled) {
        var v = (System.Collections.IDictionary)F(ix, "V").GetValue(e.Ix);
        var old = e.Old ?? read.Invoke(e.Ix, new object[] { e.Key });            // not loaded when veiled: the game's file now
        lock (F(ix, "F").GetValue(e.Ix)) lock (v) v[e.Key] = old;
        back[e.New] = old;
      }
      int parts = Repoint(back), keys = veiled.Count;
      veiled.Clear(); veilSwap.Clear(); veilAgain = 0;
      return "ok " + keys + " keys back, " + parts + " model parts";
    }
    static void Prop(object o, string n, object v) { o.GetType().GetProperty(n).SetValue(o, v, null); }
    // on the game's thread, every 2 s: our item into Options > Graphics, after Vignette (OverheadOptionsMenu.xaml; the
    // menu is made again with each session, KI.cs:874), and the veil applied while wanted
    static void VeilTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) return;              // no session
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc != null && !ReferenceEquals(uc, veilMenu)) {
        var vig = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "UseVignette" });
        var parent = vig.GetType().GetProperty("Parent").GetValue(vig, null);
        var items = parent.GetType().GetProperty("Items").GetValue(parent, null);
        var mi = Activator.CreateInstance(vig.GetType());
        Prop(mi, "Header", "Fence Veil"); Prop(mi, "IsCheckable", true); Prop(mi, "StaysOpenOnClick", true); Prop(mi, "IsChecked", VeilWanted());
        var ev = mi.GetType().GetEvent("Click");
        ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("VeilClick", BindingFlags.NonPublic | BindingFlags.Static)));
        int at = (int)items.GetType().GetMethods().First(m => Is(m, "IndexOf") && m.GetParameters().Length == 1).Invoke(items, new[] { vig });
        items.GetType().GetMethods().First(m => Is(m, "Insert") && m.GetParameters().Length == 2).Invoke(items, new object[] { at + 1, mi });
        veilMenu = uc; veilItem = mi;
        Log("Fence Veil in Options > Graphics");
      }
      if (!VeilWanted()) return;
      var r = VeilOn();
      if (r != "ok veiled") Log("veil: " + r);
      else if (veilAgain > 0) { veilAgain--; Repoint(veilSwap); }
    }
    static void VeilClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        VeilSave(on);
        Log("Fence Veil " + (on ? "on: " + VeilOn() : "off: " + VeilOff()));
      } catch (Exception e) { Log("Fence Veil: " + (e.InnerException ?? e).Message); }
    }
    static void VeilLoop() {
      string last = null;
      while (true) {
        Thread.Sleep(2000);
        try {
          if (System.Windows.Forms.Application.OpenForms.Count == 0) continue;   // the game's window not up: nothing touched
          OnGame(() => { VeilTick(); return "ok"; }); last = null;
        } catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != last) Log("veil: " + m); last = m; }
      }
    }

    // wires: the port's wires between the poles (tools/r8wires.py build: R8Hook\wires\<region>\, per tile its .rn8
    // chunks and index.txt) put into the tiles the game has loaded, as scenery: each a YN given to the tile's own
    // XNP.DL(YN) (XNP.cs:3231-3412: new PVP("V3Routes\\Splendid Assets\\", yn, XNP.P), posed, added to its AP, drawn and
    // culled as the tile's other models); its name reaches our folder from there (IX.J, the Content root). A tile is in
    // QNP.TileList only once loaded (QNP.VV moves it from the loader's T on the game's thread, QNP.cs:1446-1476), a
    // reload is a new XNP; so the game's thread adds to it, WIRES_TICK chunks at a time. Our "Power Lines" in Options >
    // Graphics, on unless unchecked (R8Hook.ini wires=0); off takes ours out of the tiles' AP.
    const int WIRES_TICK = 24;                                            // chunks a tick (each a small .rn8 read)
    const string WIRES_PREFIX = "..\\..\\..\\R8Hook\\wires\\";
    static object wiresMenu, wiresItem;
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> wired = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static string wiresRegion;
    static System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string[]>> wiresIndex;
    static int wiresAdded;
    static string WiresDir() { return Path.Combine(dir, "R8Hook", "wires"); }
    static System.Collections.IList TileList() { return (System.Collections.IList)T("A.QNP").GetProperties(Any).First(p => Is(p, "TileList")).GetValue(null, null); }
    static object TileOf(object xnp) { return xnp.GetType().GetFields(Any).First(x => Is(x, "U") && x.FieldType.Name == "TileIndex").GetValue(xnp); }
    static string TileKey(object u) { return u.GetType().GetField("x").GetValue(u) + " " + u.GetType().GetField("z").GetValue(u); }
    static System.Collections.IList AP(object xnp) { return (System.Collections.IList)xnp.GetType().GetFields(Any).First(x => Is(x, "AP") && x.FieldType.IsGenericType).GetValue(xnp); }
    static bool Ours(object pvp) { var h = F(pvp.GetType(), "H").GetValue(pvp) as string; return h != null && h.StartsWith(WIRES_PREFIX); }
    static void WiresIndex(string region) {
      if (region == wiresRegion) return;
      wiresRegion = region; wiresIndex = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<string[]>>();
      var f = Path.Combine(WiresDir(), region ?? "", "index.txt");
      if (region == null || !File.Exists(f)) { Log("wires: none for " + region + " (python tools/r8wires.py build)"); return; }
      foreach (var l in File.ReadAllLines(f)) {
        var a = l.Split(' '); if (a.Length != 6) continue;
        System.Collections.Generic.List<string[]> v;
        if (!wiresIndex.TryGetValue(a[0] + " " + a[1], out v)) wiresIndex[a[0] + " " + a[1]] = v = new System.Collections.Generic.List<string[]>();
        v.Add(a);
      }
      Log("wires: " + wiresIndex.Count + " tiles of " + region);
    }
    static object WireYN(Type yn, object tile, string[] a) {
      var y = Activator.CreateInstance(yn, true);
      F(yn, "P").SetValue(y, WIRES_PREFIX + wiresRegion + "\\" + a[2]);
      F(yn, "L").SetValue(y, tile);
      var v3 = F(yn, "V").FieldType;
      F(yn, "V").SetValue(y, V3(v3, P(a[3]), P(a[4]), P(a[5])));
      F(yn, "G").SetValue(y, V3(v3, 0, 0, 0));
      F(yn, "O").SetValue(y, V3(v3, 1, 1, 1));
      F(yn, "C").SetValue(y, Activator.CreateInstance(F(yn, "C").FieldType));
      return y;
    }
    // on the game's thread: up to WIRES_TICK chunks into the loaded tiles that lack theirs
    static string WiresOn() {
      WiresIndex(F(T("A.MRP"), "T").GetValue(null) as string);
      if (wiresIndex == null || wiresIndex.Count == 0) return "ok none";
      var xt = T("A.XNP"); var yn = T("A.YN");
      var dl = xt.GetMethods(Any).First(m => Is(m, "DL") && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == yn);
      int budget = WIRES_TICK, tiles = 0;
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        if (xnp == null) continue;
        object done; int from = 0;
        if (wired.TryGetValue(xnp, out done)) from = (int)done;
        var tile = TileOf(xnp);
        System.Collections.Generic.List<string[]> chunks;
        if (!wiresIndex.TryGetValue(TileKey(tile), out chunks) || from >= chunks.Count) continue;
        int i = from;
        for (; i < chunks.Count && budget > 0; i++, budget--) { dl.Invoke(xnp, new[] { WireYN(yn, tile, chunks[i]) }); wiresAdded++; }
        wired.Remove(xnp); wired.Add(xnp, i); tiles++;
        if (budget == 0) break;
      }
      return "ok " + tiles + " tiles topped up, " + wiresAdded + " chunks added this session";
    }
    static string WiresOff() {
      int n = 0;
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        if (xnp == null) continue;
        var ap = AP(xnp);
        for (int i = ap.Count - 1; i >= 0; i--) if (Ours(ap[i])) { ap.RemoveAt(i); n++; }
      }
      wired = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); wiresAdded = 0;
      return "ok " + n + " chunks taken out";
    }
    // on the game's thread, every 250 ms: our item into Options > Graphics, after Vignette (as VeilTick), and the tiles
    // topped up while wanted
    static void WiresTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) { wiresRegion = null; return; }    // no session
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc != null && !ReferenceEquals(uc, wiresMenu)) {
        var vig = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "UseVignette" });
        var parent = vig.GetType().GetProperty("Parent").GetValue(vig, null);
        var items = parent.GetType().GetProperty("Items").GetValue(parent, null);
        var mi = Activator.CreateInstance(vig.GetType());
        Prop(mi, "Header", "Power Lines"); Prop(mi, "IsCheckable", true); Prop(mi, "StaysOpenOnClick", true); Prop(mi, "IsChecked", IniOn("wires"));
        var ev = mi.GetType().GetEvent("Click");
        ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("WiresClick", BindingFlags.NonPublic | BindingFlags.Static)));
        int at = (int)items.GetType().GetMethods().First(m => Is(m, "IndexOf") && m.GetParameters().Length == 1).Invoke(items, new[] { vig });
        items.GetType().GetMethods().First(m => Is(m, "Insert") && m.GetParameters().Length == 2).Invoke(items, new object[] { at + 1, mi });
        wiresMenu = uc; wiresItem = mi;
        Log("Power Lines in Options > Graphics");
      }
      if (IniOn("wires")) WiresOn();
    }
    static void WiresClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("wires", on);
        Log("Power Lines " + (on ? "on: " + WiresOn() : "off: " + WiresOff()));
      } catch (Exception e) { Log("Power Lines: " + (e.InnerException ?? e).Message); }
    }
    static void WiresLoop() {
      string last = null;
      while (true) {
        Thread.Sleep(250);
        try {
          if (System.Windows.Forms.Application.OpenForms.Count == 0) continue;   // the game's window not up: nothing touched
          OnGame(() => { WiresTick(); return "ok"; }); last = null;
        } catch (Exception e) { var m = (e.InnerException ?? e).Message; if (m != last) Log("wires: " + m); last = m; }
      }
    }

    // beds: the port's merged turnout beds (Bart, 2026-11-18: "turnout ballast looks better in our version"; run8world.js
    // R8_BED_MERGE: Run8 sweeps every switch leg's whole roadbed, two beds through a turnout, their ties crossing), from
    // tools/r8bedexport.js (R8Hook\beds\<region>\<x>_<z>.bin beside the exe). A tile's beds are its FTP meshes (XNP.LL:
    // one per roadbed texture, its beds in F / R - 3.6 SGA.G / H - drawn only with R set, SGA.cs:2090-2117); each loaded
    // tile once: a game bed triangle whose middle lies inside one of the port's (x, z; y within 1 m) is dropped, the port's
    // triangles of a section go to the mesh that lost the most to it (wound the other way round: the game's), new buffers
    // on the game's device (VYP.VP), the old kept to put back. Tangent / binormal from the uv. Our "Turnout Beds" in
    // Options > Graphics, on unless unchecked (R8Hook.ini beds=0). Tried first as tools/run8hook/snippets/beds.cs.
    static object bedsMenu, bedsItem;
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static readonly System.Collections.Generic.List<object[]> bedsOld = new System.Collections.Generic.List<object[]>();   // [mesh, F, R]
    static int bedsTiles, bedsDropped, bedsAdded;
    static string BedsDir(string region) { return Path.Combine(dir, "R8Hook", "beds", region ?? ""); }
    class BedSec { public float[] V; public int[] I; }
    static System.Collections.Generic.List<BedSec> BedsRead(string f) {
      var r = new System.Collections.Generic.List<BedSec>(); var b = File.ReadAllBytes(f); int o = 0;
      while (o < b.Length) {
        int nl = BitConverter.ToInt32(b, o); o += 4 + nl + 4;              // the route's name and the section id: not needed here
        int nv = BitConverter.ToInt32(b, o), ni = BitConverter.ToInt32(b, o + 4); o += 8;
        var s = new BedSec { V = new float[nv * 8], I = new int[ni] };
        Buffer.BlockCopy(b, o, s.V, 0, nv * 32); o += nv * 32; Buffer.BlockCopy(b, o, s.I, 0, ni * 4); o += ni * 4;
        r.Add(s);
      }
      return r;
    }
    static bool BedIn(float px, float pz, float ax, float az, float bx, float bz, float cx, float cz) {
      float d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz), d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz), d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
      return !((d1 < -1e-4f || d2 < -1e-4f || d3 < -1e-4f) && (d1 > 1e-4f || d2 > 1e-4f || d3 > 1e-4f));
    }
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
    // one tile's beds swapped; false when its meshes are not built yet (tried again next tick)
    static bool BedsTile(object xnp, System.Collections.Generic.List<BedSec> ours) {
      Type ftp = T("A.FTP"), ix = T("A.NY");
      FieldInfo gF = F(ftp, "F"), hF = F(ftp, "R");
      var meshes = ((System.Collections.IEnumerable)F(xnp.GetType(), "LL").GetValue(xnp)).Cast<object>().ToList();
      if (meshes.Count == 0 || meshes.All(m => hF.GetValue(m) == null)) return false;
      FieldInfo pos = BedField(ix, "SV_Position"), nrm = BedField(ix, "NORMAL"), uv = BedField(ix, "TEXCOORD0"), tan = BedField(ix, "TANGENT"), bin = BedField(ix, "BINORMAL");
      Type v3 = pos.FieldType, v2 = uv.FieldType; FieldInfo X = v3.GetField("X"), Y = v3.GetField("Y"), Z = v3.GetField("Z");
      var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
      var bufT = gF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
      // ours on a 2 m grid (x, z): [section, first index]
      var grid = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int[]>>();
      for (int s = 0; s < ours.Count; s++) { var q = ours[s]; for (int i = 0; i + 2 < q.I.Length; i += 3) {
        float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        for (int k = 0; k < 3; k++) { int j = q.I[i + k] * 8; x0 = Math.Min(x0, q.V[j]); x1 = Math.Max(x1, q.V[j]); z0 = Math.Min(z0, q.V[j + 2]); z1 = Math.Max(z1, q.V[j + 2]); }
        for (int gx = (int)Math.Floor(x0 / 2); gx <= (int)Math.Floor(x1 / 2); gx++) for (int gz = (int)Math.Floor(z0 / 2); gz <= (int)Math.Floor(z1 / 2); gz++) {
          long key = ((long)gx << 32) ^ (uint)gz; System.Collections.Generic.List<int[]> l;
          if (!grid.TryGetValue(key, out l)) grid[key] = l = new System.Collections.Generic.List<int[]>(); l.Add(new[] { s, i }); } } }
      var lost = new int[meshes.Count, ours.Count]; var keep = new System.Collections.Generic.List<int>[meshes.Count]; var verts = new Array[meshes.Count];
      for (int m = 0; m < meshes.Count; m++) {
        object gb = gF.GetValue(meshes[m]), hb = hF.GetValue(meshes[m]);
        if (gb == null || hb == null) continue;
        var vs = BedsGet(gb, ix); var ids = (int[])BedsGet(hb, typeof(int));
        var px = new float[vs.Length]; var py = new float[vs.Length]; var pz = new float[vs.Length];
        for (int i = 0; i < vs.Length; i++) { var p = pos.GetValue(vs.GetValue(i)); px[i] = (float)X.GetValue(p); py[i] = (float)Y.GetValue(p); pz[i] = (float)Z.GetValue(p); }
        var k2 = new System.Collections.Generic.List<int>(ids.Length);
        for (int i = 0; i + 2 < ids.Length; i += 3) {
          int a = ids[i], b = ids[i + 1], c = ids[i + 2];
          float cx = (px[a] + px[b] + px[c]) / 3, cy = (py[a] + py[b] + py[c]) / 3, cz = (pz[a] + pz[b] + pz[c]) / 3;
          int hit = -1; System.Collections.Generic.List<int[]> cell;
          if (grid.TryGetValue(((long)(int)Math.Floor(cx / 2) << 32) ^ (uint)(int)Math.Floor(cz / 2), out cell)) foreach (var e in cell) {
            var q = ours[e[0]]; int A = q.I[e[1]] * 8, B = q.I[e[1] + 1] * 8, Cc = q.I[e[1] + 2] * 8;
            if (Math.Abs(cy - (q.V[A + 1] + q.V[B + 1] + q.V[Cc + 1]) / 3) > 1f) continue;
            if (BedIn(cx, cz, q.V[A], q.V[A + 2], q.V[B], q.V[B + 2], q.V[Cc], q.V[Cc + 2])) { hit = e[0]; break; }
          }
          if (hit >= 0) lost[m, hit]++; else { k2.Add(a); k2.Add(b); k2.Add(c); }
        }
        keep[m] = k2; verts[m] = vs;
      }
      var to = new System.Collections.Generic.List<int>[meshes.Count];
      for (int s = 0; s < ours.Count; s++) { int best = -1, bn = 0; for (int m = 0; m < meshes.Count; m++) if (lost[m, s] > bn) { bn = lost[m, s]; best = m; } if (best >= 0) (to[best] = to[best] ?? new System.Collections.Generic.List<int>()).Add(s); }
      for (int m = 0; m < meshes.Count; m++) {
        if (keep[m] == null) continue;
        int dropHere = 0; for (int s = 0; s < ours.Count; s++) dropHere += lost[m, s];
        if (dropHere == 0) continue;
        var vs = verts[m]; var nv = new System.Collections.Generic.List<object>(vs.Length); foreach (var o in vs) nv.Add(o);
        var ni = new System.Collections.Generic.List<int>(keep[m]);
        if (to[m] != null) foreach (int s in to[m]) {
          var q = ours[s]; int b0 = nv.Count, n = q.V.Length / 8; var tg = new float[n * 3];
          for (int i = 0; i + 2 < q.I.Length; i += 3) {                 // the uv's u along the triangle: the tangent
            int a = q.I[i] * 8, b = q.I[i + 1] * 8, c = q.I[i + 2] * 8;
            float e1x = q.V[b] - q.V[a], e1y = q.V[b + 1] - q.V[a + 1], e1z = q.V[b + 2] - q.V[a + 2], e2x = q.V[c] - q.V[a], e2y = q.V[c + 1] - q.V[a + 1], e2z = q.V[c + 2] - q.V[a + 2];
            float du1 = q.V[b + 6] - q.V[a + 6], dv1 = q.V[b + 7] - q.V[a + 7], du2 = q.V[c + 6] - q.V[a + 6], dv2 = q.V[c + 7] - q.V[a + 7], r = du1 * dv2 - du2 * dv1;
            if (Math.Abs(r) < 1e-12f) continue; r = 1 / r;
            float tx = (e1x * dv2 - e2x * dv1) * r, ty = (e1y * dv2 - e2y * dv1) * r, tz = (e1z * dv2 - e2z * dv1) * r;
            foreach (var w in new[] { a, b, c }) { tg[w / 8 * 3] += tx; tg[w / 8 * 3 + 1] += ty; tg[w / 8 * 3 + 2] += tz; }
          }
          for (int j = 0; j < n; j++) {
            int o = j * 8; float nx = q.V[o + 3], ny = q.V[o + 4], nz = q.V[o + 5];
            float tx = tg[j * 3], ty = tg[j * 3 + 1], tz = tg[j * 3 + 2], d = tx * nx + ty * ny + tz * nz;
            tx -= d * nx; ty -= d * ny; tz -= d * nz; float l = (float)Math.Sqrt(tx * tx + ty * ty + tz * tz); if (l < 1e-6f) { tx = 1; ty = 0; tz = 0; l = 1; }
            tx /= l; ty /= l; tz /= l;
            object v = Activator.CreateInstance(ix);
            pos.SetValue(v, V3(v3, q.V[o], q.V[o + 1], q.V[o + 2])); nrm.SetValue(v, V3(v3, nx, ny, nz));
            uv.SetValue(v, Activator.CreateInstance(v2, q.V[o + 6], q.V[o + 7]));
            tan.SetValue(v, V3(v3, tx, ty, tz)); bin.SetValue(v, V3(v3, ny * tz - nz * ty, nz * tx - nx * tz, nx * ty - ny * tx));
            nv.Add(v);
          }
          for (int i = 0; i + 2 < q.I.Length; i += 3) { ni.Add(b0 + q.I[i]); ni.Add(b0 + q.I[i + 2]); ni.Add(b0 + q.I[i + 1]); }
          bedsAdded += q.I.Length / 3;
        }
        bedsDropped += dropHere;
        var arr = Array.CreateInstance(ix, nv.Count); for (int i = 0; i < nv.Count; i++) arr.SetValue(nv[i], i);
        bedsOld.Add(new[] { meshes[m], gF.GetValue(meshes[m]), hF.GetValue(meshes[m]) });
        gF.SetValue(meshes[m], BedsNew(dev, bufT, "Vertex", ix, arr)); hF.SetValue(meshes[m], BedsNew(dev, bufT, "Index", typeof(int), ni.ToArray()));
      }
      return true;
    }
    // on the game's thread: the next loaded tile with a file and not yet done (one a tick: a tile's swap takes ~0.1-0.5 s)
    static string BedsOn() {
      var region = F(T("A.MRP"), "T").GetValue(null) as string;
      if (region == null || !Directory.Exists(BedsDir(region))) return "ok none for " + region + " (node tools/r8bedexport.js)";
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        if (xnp == null) continue;
        object done; if (bedded.TryGetValue(xnp, out done)) continue;
        var f = Path.Combine(BedsDir(region), TileKey(TileOf(xnp)).Replace(' ', '_') + ".bin");
        if (!File.Exists(f)) { bedded.Add(xnp, false); continue; }
        if (!BedsTile(xnp, BedsRead(f))) continue;
        bedded.Add(xnp, true); bedsTiles++;
        return "ok tile " + TileKey(TileOf(xnp));
      }
      return "ok";
    }
    static string BedsOff() {
      var ftp = T("A.FTP"); FieldInfo gF = F(ftp, "F"), hF = F(ftp, "R");
      int n = bedsOld.Count;
      for (int i = bedsOld.Count - 1; i >= 0; i--) { gF.SetValue(bedsOld[i][0], bedsOld[i][1]); hF.SetValue(bedsOld[i][0], bedsOld[i][2]); }
      bedsOld.Clear(); bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
      bedsTiles = bedsDropped = bedsAdded = 0;
      return "ok " + n + " meshes put back";
    }
    static void BedsTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) { if (bedsOld.Count > 0) { bedsOld.Clear(); bedded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); } return; }   // no session
      var dm = T("A.KI").GetProperties(Any).First(p => Is(p, "OverheadOptionsMenu")).GetValue(null, null);
      var uc = dm == null ? null : dm.GetType().GetFields(Any).First(x => Is(x, "G") && x.FieldType.Name == "UserControl").GetValue(dm);
      if (uc != null && !ReferenceEquals(uc, bedsMenu)) {
        var vig = uc.GetType().GetMethod("FindName", new[] { typeof(string) }).Invoke(uc, new object[] { "UseVignette" });
        var parent = vig.GetType().GetProperty("Parent").GetValue(vig, null);
        var items = parent.GetType().GetProperty("Items").GetValue(parent, null);
        var mi = Activator.CreateInstance(vig.GetType());
        Prop(mi, "Header", "Turnout Beds"); Prop(mi, "IsCheckable", true); Prop(mi, "StaysOpenOnClick", true); Prop(mi, "IsChecked", IniOn("beds"));
        var ev = mi.GetType().GetEvent("Click");
        ev.AddEventHandler(mi, Delegate.CreateDelegate(ev.EventHandlerType, typeof(Hook).GetMethod("BedsClick", BindingFlags.NonPublic | BindingFlags.Static)));
        int at = (int)items.GetType().GetMethods().First(m => Is(m, "IndexOf") && m.GetParameters().Length == 1).Invoke(items, new[] { vig });
        items.GetType().GetMethods().First(m => Is(m, "Insert") && m.GetParameters().Length == 2).Invoke(items, new object[] { at + 1, mi });
        bedsMenu = uc; bedsItem = mi;
        Log("Turnout Beds in Options > Graphics");
      }
      if (IniOn("beds")) BedsOn();
    }
    static void BedsClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("beds", on);
        Log("Turnout Beds " + (on ? "on: " + BedsOn() : "off: " + BedsOff()));
      } catch (Exception e) { Log("Turnout Beds: " + (e.InnerException ?? e).Message); }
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
      if (a[0] == "loading") {
        // the game's tile loading (QNP): NE.J the loader threads running (NE.K / NE.C), QNP.F the near tiles queued,
        // QNP.Q the distant ones, NE.L its pause; idle when all are 0 and false (NE.F(), QNP.cs:1555-1590)
        var ne = T("A.NE"); var qnp = T("A.QNP");
        int j = (int)ne.GetFields(Any).First(x => Is(x, "J") && x.FieldType == typeof(int)).GetValue(null);
        Func<string, int> qn = n => ((System.Collections.ICollection)qnp.GetFields(Any).First(x => Is(x, n) && x.FieldType.Name.StartsWith("Queue")).GetValue(null)).Count;
        bool l = (bool)ne.GetFields(Any).First(x => Is(x, "L") && x.FieldType == typeof(bool)).GetValue(null);
        int f = qn("F"), q = qn("Q");
        return "ok " + (j == 0 && f == 0 && q == 0 && !l ? "idle" : "busy") + " threads " + j + " near " + f + " distant " + q + " paused " + l;
      }
      if (a[0] == "veil" && a.Length == 2 && (a[1] == "on" || a[1] == "off")) return OnGame(() => {
        // as our Options > Graphics > Fence Veil clicked
        bool on = a[1] == "on"; VeilSave(on); if (veilItem != null) Prop(veilItem, "IsChecked", on);
        return on ? VeilOn() : VeilOff();
      });
      if (a[0] == "wires" && a.Length == 2 && (a[1] == "on" || a[1] == "off")) return OnGame(() => {
        // as our Options > Graphics > Power Lines clicked
        bool on = a[1] == "on"; IniSave("wires", on); if (wiresItem != null) Prop(wiresItem, "IsChecked", on);
        return on ? WiresOn() : WiresOff();
      });
      if (a[0] == "beds" && a.Length == 2 && (a[1] == "on" || a[1] == "off")) return OnGame(() => {
        // as our Options > Graphics > Turnout Beds clicked
        bool on = a[1] == "on"; IniSave("beds", on); if (bedsItem != null) Prop(bedsItem, "IsChecked", on);
        return on ? BedsOn() : BedsOff();
      });
      if (a[0] == "beds" && a.Length == 1) return OnGame(() => "ok " + (IniOn("beds") ? "on" : "off") + " tiles " + bedsTiles + " meshes " + bedsOld.Count + " dropped " + bedsDropped + " added " + bedsAdded);
      if (a[0] == "wires" && a.Length == 1) return OnGame(() => {
        int tiles = 0, chunks = 0;
        foreach (var xnp in TileList().Cast<object>()) { if (xnp == null) continue; int n = AP(xnp).Cast<object>().Count(Ours); if (n > 0) { tiles++; chunks += n; } }
        return "ok " + (IniOn("wires") ? "on" : "off") + " region " + wiresRegion + " tiles " + tiles + " chunks " + chunks;
      });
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
      if (a[0] == "cam" && a.Length == 8) return OnGame(() => {
        var cam = Camera(); var ct = cam.GetType();
        var tileProp = ct.GetProperty("TileXZ", Any);
        F(ct, "WL").SetValue(cam, null);                                    // free: riding nothing
        F(ct, "XP").SetValue(cam, false);                                   // not orbiting (GA.CV's free branch)
        F(ct, "DP").SetValue(cam, true);                                    // flying: on foot (DP false) RDP sets D.Y to the
                                                                            // ground + 1.803 each frame (XNP.DL, IL 756745)
        tileProp.SetValue(cam, Activator.CreateInstance(tileProp.PropertyType, new object[] { int.Parse(a[1]), int.Parse(a[2]) }), null);
        var vt = F(ct, "D").FieldType;
        F(ct, "D").SetValue(cam, V3(vt, P(a[3]), P(a[4]), P(a[5])));
        F(ct, "HP").SetValue(cam, V3(vt, 0, 0, 0));                         // no free-flight speed left over
        F(ct, "QP").SetValue(cam, V3(vt, (float)(P(a[6]) * Math.PI / 180), (float)(P(a[7]) * Math.PI / 180), 0));
        // the region's known tiles re-centered on the new tile, as QNP.IL does when the camera leaves them
        // (QNP.cs:756-765: QL(TileXZ, 62)); without it a jump beyond 62 tiles finds no tiles to stream
        var qnp = T("A.QNP");
        qnp.GetMethods(Any).First(m => Is(m, "QL") && m.ReturnType == typeof(void) && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { tileProp.PropertyType, typeof(int) }))
          .Invoke(null, new[] { tileProp.GetValue(cam, null), (object)62 });
        F(ct, "LP").SetValue(cam, true);                                    // and the near tiles rebuilt on the next frame, as
                                                                            // on a tile change (QNP: LP -> F.Clear, BL, IL, SL)
        return "ok";
      });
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
          if (F(jdp, "LP").GetValue(null) != null) throw new Exception("the player has a train already (JDP.LP)");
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
        // and steps without rebuilding the hook and restarting Run8 (Bart, 2026-11-12: "just hook into the game"). It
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
