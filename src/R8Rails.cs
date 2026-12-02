#if GFX
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace R8Hook {
  // Switch blades (ours, beyond the game): the game's moving
  // rails (TTP, one per moving rail in its tile's FTP.H, FTP.cs:40; vertices NY - F place, P normal, L uv, J tangent, Q
  // binormal - about the pivot, TTP.H(TileIndex, ...) TTP.cs; both legs' moving rails, each its rings of 12 (r8RailProfile's
  // points) then its two caps of 12)
  // remade as run8world.js r8Blade does: over the switch point's length from the toe (the ring far from the pivot) every
  // point beyond a plane moving evenly from the foot's outer edge (toward the stock rail: the side of the head's 15/32 top
  // point) to 3 mm short of the gauge face at the toe is moved onto it, the head eased 6 mm down at the toe; rings added
  // every 0.25 m there (a straight leg's rail is 2 rings); the foot and web (u from 0.8) one plain row of rail01 (v 0.594): no
  // clips. Normals from the faces (FTP.GP's way), tangent along, binormal across.
  public static partial class Hook {
    // a double vector
    struct D3 {
      public double x, y, z;
      public D3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
      public static D3 operator +(D3 a, D3 b) { return new D3(a.x + b.x, a.y + b.y, a.z + b.z); }
      public static D3 operator -(D3 a, D3 b) { return new D3(a.x - b.x, a.y - b.y, a.z - b.z); }
      public static D3 operator *(D3 a, double k) { return new D3(a.x * k, a.y * k, a.z * k); }
      public double Dot(D3 b) { return x * b.x + y * b.y + z * b.z; }
      public D3 Cross(D3 b) { return new D3(y * b.z - z * b.y, z * b.x - x * b.z, x * b.y - y * b.x); }
      public double Len() { return Math.Sqrt(Dot(this)); }
      public D3 Norm() { double l = Len(); return l > 0 ? this * (1 / l) : this; }
      public static D3 Lerp(D3 a, D3 b, double f) { return a + (b - a) * f; }
    }
    // the point's length by the throw (TTP.C, the throw angle: FTP.cs:168-176) - run8world.js R8_BLADE (AREMA not read)
    static readonly double[][] BLADE = { new[] { 0.0021, 11.89 }, new[] { 0.0029, 7.92 }, new[] { 0.0042, 5.03 }, new[] { 0.0056, 5.03 } };
    const double BLADE_V = 0.594, BLADE_TIP = 0.003, BLADE_DROP = 0.006, BLADE_STEP = 0.25, RAIL_E = 0.034923, RAIL_A = 0.069846;
    static object bladesItem, bladesMenu;
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> bladed = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static readonly List<object[]> bladesOld = new List<object[]>();   // [ttp, J, K]
    static int bladesDone;

    // Guard rails' flared ends (ours; run8world.js r8Flare): FTP's pieces beyond a switch's heels sit in the tile's rail buffer (FTP.T / U,
    // FTP.cs:403-512) in its order - the lead at the stock rail's place (no caps), the wing piece at 0.61 m (capped), the
    // guard rail at 0.61 m (capped): the guard rail is the capped run after another's caps, its length the whole piece
    // (6, 5.9, 4, 3 m by the angle: build_run8_world.py FROG; measured: 239 at 3 m, 139 at 4 m, 6 at 6, 3 at 5.9 in the
    // loaded tiles; the wing pieces 2.36, 3.36, 4.65 m). Over GUARD_FLARE m at each end it bends GUARD_OFF away from its
    // stock rail (the nearest other rail, 13 cm off), eased in: the flangeway widened at the ends to gather the wheels
    // (a flare: 'a tapered widening of the flangeway at the end of the guard line', NMRA RP-13.6's definition; full size
    // e.g. 3 1/2 in narrowing to the 1 7/8 in at the frog) - its length and opening ours, the AREMA plans not read.
    const double GUARD_FLARE = 0.6, GUARD_OFF = 0.04, GUARD_STEP = 0.1;
    static readonly double[] GUARD_LEN = { 6, 5.9, 4, 3 };
    static System.Runtime.CompilerServices.ConditionalWeakTable<object, object> guarded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>();
    static readonly List<object[]> guardOld = new List<object[]>();   // [ftp, T, U]
    static int guardsDone, guardsStock, guardsOdd, wedgesDone;
    static void RailsTick() {
      if (F(T("A.CVP"), "I").GetValue(null) == null) { if (bladesOld.Count > 0 || guardOld.Count > 0) { bladesOld.Clear(); guardOld.Clear(); bladed = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); guarded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); } return; }
      var hm = GfxMenu();
      if (hm != null && !ReferenceEquals(hm, bladesMenu)) { bladesMenu = hm; bladesItem = VisItem(hm, "Switches: Points and Guard Rails", IniOn("blades"), "BladesClick"); }
      if (!IniOn("blades")) return;
      // a few switches a tick (a rebuild is small: ~200 vertices); a tile's rails one FTP a tick
      int n = 0; var ftpT = T("A.FTP"); var hF = F(ftpT, "H");
      foreach (var xnp in TileList().Cast<object>().ToList()) {
        if (xnp == null) continue;
        foreach (var f in ((System.Collections.IEnumerable)F(xnp.GetType(), "LL").GetValue(xnp)).Cast<object>()) {
          object g; if (!guarded.TryGetValue(f, out g)) { guarded.Add(f, true); try { guardsDone += Guards(f); } catch (Exception e) { Log("Guard rails: " + (e.InnerException ?? e).Message); } if (++n >= 16) return; }
        }
        foreach (var f in ((System.Collections.IEnumerable)F(xnp.GetType(), "LL").GetValue(xnp)).Cast<object>())
          foreach (var t in ((System.Collections.IEnumerable)hF.GetValue(f)).Cast<object>().ToList()) {
            object d; if (bladed.TryGetValue(t, out d)) continue;
            bladed.Add(t, true);
            try { if (Blade(t)) bladesDone++; } catch (Exception e) { Log("Switch Blades: " + (e.InnerException ?? e).Message); }
            if (++n >= 16) return;
          }
      }
    }
    static void BladesClick(object item, object args) {
      try {
        bool on = Convert.ToBoolean(item.GetType().GetProperty("IsChecked").GetValue(item, null));
        IniSave("blades", on);
        if (!on) BladesOff();
        Log("Switch Blades " + (on ? "on" : "off"));
      } catch (Exception e) { Log("Switch Blades: " + (e.InnerException ?? e).Message); }
    }
    static string BladesOff() {
      var ttp = T("A.TTP"); FieldInfo jF = F(ttp, "J"), kF = F(ttp, "K");
      int n = bladesOld.Count;
      foreach (var o in bladesOld) { jF.SetValue(o[0], o[1]); kF.SetValue(o[0], o[2]); }
      bladesOld.Clear(); bladed = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); bladesDone = 0;
      var ftpT = T("A.FTP"); FieldInfo tF = F(ftpT, "T"), uF = F(ftpT, "U");
      int g = guardOld.Count;
      foreach (var o in guardOld) { tF.SetValue(o[0], o[1]); uF.SetValue(o[0], o[2]); }
      guardOld.Clear(); guarded = new System.Runtime.CompilerServices.ConditionalWeakTable<object, object>(); guardsDone = guardsStock = guardsOdd = wedgesDone = 0;
      return "ok " + n + " moving rails and " + g + " rail buffers put back";
    }

    // one FTP's guard rails flared: their new rings and caps appended to its rail buffer, their old triangles dropped
    static int Guards(object f) {
      var ftpT = T("A.FTP"); var ny = T("A.NY");
      FieldInfo tF = F(ftpT, "T"), uF = F(ftpT, "U");
      object Tb = tF.GetValue(f), Ub = uF.GetValue(f);
      if (Tb == null || Ub == null) return 0;
      var vs = BedsGet(Tb, ny); var ids = (int[])BedsGet(Ub, typeof(int));
      FieldInfo fP = BedField(ny, "SV_Position"), fN = BedField(ny, "NORMAL"), fL = BedField(ny, "TEXCOORD0"), fT = BedField(ny, "TANGENT"), fB = BedField(ny, "BINORMAL");
      Type v3 = fP.FieldType, v2 = fL.FieldType;
      FieldInfo X = v3.GetField("X"), Y = v3.GetField("Y"), Z = v3.GetField("Z"), U2 = v2.GetField("X"), V2 = v2.GetField("Y");
      int nv = vs.Length; if (nv % 12 != 0) return 0;
      Func<int, D3> pos = i => { var p = fP.GetValue(vs.GetValue(i)); return new D3((float)X.GetValue(p), (float)Y.GetValue(p), (float)Z.GetValue(p)); };
      Func<int, bool> cap = i => { var l = fL.GetValue(vs.GetValue(i)); return (float)U2.GetValue(l) == 0 && (float)V2.GetValue(l) == 0; };
      Func<int, D3> ctr = r => { var c = new D3(0, 0, 0); for (int k = 0; k < 12; k++) c = c + pos(r + k); return c * (1.0 / 12); };
      Func<D3, D3, double> flat = (a, b) => Math.Sqrt((a.x - b.x) * (a.x - b.x) + (a.z - b.z) * (a.z - b.z));
      // every ring's middle (the nearest other rail's side); the guard rails: [first ring, rings, first cap]
      var mids = new List<D3>(); var isCap = new bool[nv / 12];
      for (int r = 0; r < nv / 12; r++) { isCap[r] = cap(r * 12); mids.Add(isCap[r] ? new D3(0, 0, 0) : ctr(r * 12)); }
      var guards = new List<int[]>();
      for (int r = 1; r + 1 < nv / 12; r++) {
        if (!isCap[r] || !isCap[r + 1] || isCap[r - 1]) continue;       // a cap pair after rings
        int a = r - 1; double len = 0;
        while (a - 1 >= 0 && !isCap[a - 1]) { double d = flat(mids[a], mids[a - 1]); if (d < 0.5) break; len += d; a--; }
        if (a - 1 < 0 || !isCap[a - 1]) continue;                       // not after another's caps: the wing piece or a track end
        if (!GUARD_LEN.Any(L => Math.Abs(L - len) < 0.05)) continue;
        guards.Add(new[] { a, r - a, r });
      }
      // the frogs: each by its wedge (r8Frog, FTP.cs:906-932: 12
      // vertices, u 0.7912234 / 0.8131649 at its sides, v 0 its narrow end at the entry, v 0.25 its wide end); its wing
      // rails - capped runs not after another's caps, one end at the entry (within 0.35 m) - flared at their far end only
      // (the entry end joins the incoming rail end to end), and the wedge's wide end widened by the same GUARD_OFF each side
      // to stay under them
      Func<int, float> Uv = i => (float)U2.GetValue(fL.GetValue(vs.GetValue(i))); Func<int, float> Vv = i => (float)V2.GetValue(fL.GetValue(vs.GetValue(i)));
      var wedgeN = new List<int>(); var wedgeW = new List<int>();
      for (int i = 0; i < nv; i++) { float u = Uv(i), v = Vv(i); if (Math.Abs(u - 0.7912234f) > 1e-4f && Math.Abs(u - 0.8131649f) > 1e-4f) continue;
        if (Math.Abs(v) < 1e-4f) wedgeN.Add(i); else if (Math.Abs(v - 0.25f) < 1e-4f) wedgeW.Add(i); }
      Func<List<int>, List<List<int>>> Cluster = l => { var cs = new List<List<int>>(); foreach (var i in l) { var c = cs.FirstOrDefault(g => flat(pos(g[0]), pos(i)) < 1); if (c == null) cs.Add(c = new List<int>()); c.Add(i); } return cs; };
      Func<List<int>, D3> Ctr = g => { var c = new D3(0, 0, 0); foreach (var i in g) c = c + pos(i); return c * (1.0 / g.Count); };
      var entries = new List<D3>(); var wides = new List<List<int>>();
      var nCl = Cluster(wedgeN); var wCl = Cluster(wedgeW);
      foreach (var ng in nCl) { if (ng.Count != 6) continue; var nc = Ctr(ng); var wg = wCl.Where(g => g.Count == 6).OrderBy(g => flat(Ctr(g), nc)).FirstOrDefault();
        if (wg == null || flat(Ctr(wg), nc) > 6) continue; entries.Add(nc); wides.Add(wg); }
      var farOnly = new Dictionary<int, D3>();                         // a run's first ring -> its entry
      if (entries.Count > 0) for (int r = 1; r + 1 < nv / 12; r++) {
        if (!isCap[r] || !isCap[r + 1] || isCap[r - 1]) continue;
        int a = r - 1; double len = 0;
        while (a - 1 >= 0 && !isCap[a - 1]) { double d = flat(mids[a], mids[a - 1]); if (d < 0.5) break; len += d; a--; }
        if (a - 1 >= 0 && isCap[a - 1]) continue;                       // after another's caps: a guard rail
        if (r - a < 2) continue;
        var en = entries.FirstOrDefault(e => Math.Min(flat(mids[a], e), flat(mids[r - 1], e)) < 0.35);
        if (en.x == 0 && en.y == 0 && en.z == 0) continue;
        guards.Add(new[] { a, r - a, r }); farOnly[a] = en;
      }
      if (guards.Count == 0) return 0;
      var nvx = new List<object>(nv); foreach (var o in vs) nvx.Add(o);
      var drop = new bool[nv]; var add = new List<int>();
      var up = new D3(0, 1, 0);
      foreach (var g in guards) {
        int a = g[0], nr = g[1], c0 = g[2];
        for (int q = a * 12; q < (c0 + 2) * 12; q++) drop[q] = true;
        // its rings and their places along, rings added within GUARD_FLARE of each end
        var rings = new List<D3[]>(); var uvs = new List<double[][]>(); var dist = new List<double>(); var gn = new List<D3[]>();
        for (int r = 0; r < nr; r++) {
          var ring = new D3[12]; var uv = new double[12][]; var nr0 = new D3[12];
          for (int k = 0; k < 12; k++) { int i = (a + r) * 12 + k; ring[k] = pos(i); var l = fL.GetValue(vs.GetValue(i)); uv[k] = new[] { (double)(float)U2.GetValue(l), (double)(float)V2.GetValue(l) };
            var nn = fN.GetValue(vs.GetValue(i)); nr0[k] = new D3((float)X.GetValue(nn), (float)Y.GetValue(nn), (float)Z.GetValue(nn)); }
          rings.Add(ring); uvs.Add(uv); gn.Add(nr0);
        }
        double total = 0; for (int r = 1; r < nr; r++) total += flat(mids[a + r], mids[a + r - 1]);
        var R = new List<D3[]>(); var RU = new List<double[][]>(); var RN = new List<D3[]>(); double s = 0;
        R.Add(rings[0]); RU.Add(uvs[0]); RN.Add(gn[0]); dist.Add(0);
        for (int r = 1; r < nr; r++) {
          double L = flat(mids[a + r], mids[a + r - 1]);
          for (double q = Math.Ceiling((s + 1e-6) / GUARD_STEP) * GUARD_STEP; q < s + L - 1e-6; q += GUARD_STEP) {
            if (q > GUARD_FLARE && q < total - GUARD_FLARE) continue;
            double t = (q - s) / L; var ring = new D3[12]; var uv = new double[12][];
            for (int k = 0; k < 12; k++) { ring[k] = D3.Lerp(rings[r - 1][k], rings[r][k], t); uv[k] = new[] { uvs[r][k][0], uvs[r - 1][k][1] + (uvs[r][k][1] - uvs[r - 1][k][1]) * t }; }
            R.Add(ring); RU.Add(uv); RN.Add(gn[r]); dist.Add(q);
          }
          s += L; R.Add(rings[r]); RU.Add(uvs[r]); RN.Add(gn[r]); dist.Add(s);
        }
        // away from its stock rail: the rail profile's high head point (u 15/32, r8RailProfile) is on its field side - the
        // stock rail's (as on the moving rails); not the nearest rail, which is often another bed's (143 of 366)
        D3 mid = mids[a + nr / 2], along = new D3(mids[a + nr - 1].x - mids[a].x, 0, mids[a + nr - 1].z - mids[a].z).Norm(), side = up.Cross(along).Norm();
        var r0m = rings[nr / 2]; int hi = 5; double hu = 1;
        for (int k = 0; k < 12; k++) { double du = Math.Abs(uvs[nr / 2][k][0] - 0.46875); if (du < hu) { hu = du; hi = k; } }
        D3 rc = new D3(0, 0, 0); foreach (var q in r0m) rc = rc + q; rc = rc * (1.0 / 12);
        double sg = -Math.Sign((r0m[hi] - rc).Dot(side)); if (sg == 0) sg = 1;
        if (hu < 1e-3) guardsStock++; else guardsOdd++;                    // the 15/32 point found on its ring
        D3 entry; bool wing = farOnly.TryGetValue(a, out entry);
        bool entryAtStart = wing && flat(mids[a], entry) < flat(mids[a + nr - 1], entry);
        for (int r = 0; r < R.Count; r++) {
          double d = !wing ? Math.Min(dist[r], total - dist[r]) : entryAtStart ? total - dist[r] : dist[r]; if (d >= GUARD_FLARE) continue;
          double t = 1 - d / GUARD_FLARE; var sh = side * (sg * GUARD_OFF * t * t);
          for (int k = 0; k < 12; k++) R[r][k] = R[r][k] + sh;
        }
        // the new vertices: rings (normals from the faces), then its caps at the end rings' places
        int b0 = nvx.Count, n2 = R.Count; var Pn = new List<D3>(); var Nn = new List<D3>(); var I2 = new List<int>();
        foreach (var ring in R) foreach (var p in ring) { Pn.Add(p); Nn.Add(new D3(0, 0, 0)); }
        for (int r = 1; r < n2; r++) for (int k = 0; k < 11; k++) { int p0 = (r - 1) * 12 + k, p1 = r * 12 + k; I2.AddRange(new[] { p0 + 1, p0, p1, p1, p1 + 1, p0 + 1 }); }
        for (int q = 0; q + 2 < I2.Count; q += 3) { D3 x0 = Pn[I2[q]], x1 = Pn[I2[q + 1]], x2 = Pn[I2[q + 2]]; var fn = (x1 - x0).Cross(x2 - x0); for (int w = 0; w < 3; w++) Nn[I2[q + w]] = Nn[I2[q + w]] + fn; }
        Func<D3, D3, D3, D3, D3, object> mk = (p, nn, tg, bn, uvv) => {
          object o = Activator.CreateInstance(ny);
          fP.SetValue(o, V3(v3, (float)p.x, (float)p.y, (float)p.z)); fN.SetValue(o, V3(v3, (float)nn.x, (float)nn.y, (float)nn.z));
          fL.SetValue(o, Activator.CreateInstance(v2, (float)uvv.x, (float)uvv.y));
          fT.SetValue(o, V3(v3, (float)tg.x, (float)tg.y, (float)tg.z)); fB.SetValue(o, V3(v3, (float)bn.x, (float)bn.y, (float)bn.z));
          return o; };
        for (int q = 0; q < Pn.Count; q++) {
          var g0 = RN[q / 12][q % 12]; var nn = Nn[q].Len() > 1e-12 ? Nn[q].Norm() : g0; if (nn.Dot(g0) < 0) nn = nn * -1;
          var bn = nn.Cross(along).Norm(); var uv = RU[q / 12][q % 12];
          nvx.Add(mk(Pn[q], nn, along, bn, new D3(uv[0], uv[1], 0)));
        }
        foreach (var x in I2) add.Add(b0 + x);
        int cb = nvx.Count;
        for (int cp = 0; cp < 2; cp++) {
          var first = pos((c0 + cp) * 12); bool atStart = (first - rings[0][0]).Len() < (first - rings[nr - 1][0]).Len();
          var src = atStart ? R[0] : R[n2 - 1];
          for (int k = 0; k < 12; k++) { var o = vs.GetValue((c0 + cp) * 12 + k); var nn = fN.GetValue(o); var nd = new D3((float)X.GetValue(nn), (float)Y.GetValue(nn), (float)Z.GetValue(nn));
            nvx.Add(mk(src[k], nd, along, nd.Cross(along).Norm(), new D3(0, 0, 0))); }
        }
        for (int q = 0; q + 2 < ids.Length; q += 3) if (ids[q] >= c0 * 12 && ids[q] < (c0 + 2) * 12 && ids[q + 1] >= c0 * 12 && ids[q + 1] < (c0 + 2) * 12 && ids[q + 2] >= c0 * 12 && ids[q + 2] < (c0 + 2) * 12)
          for (int w = 0; w < 3; w++) add.Add(ids[q + w] - c0 * 12 + cb);
      }
      for (int k = 0; k < wides.Count; k++) {
        var wg = wides[k]; var lo = wg.Where(i => Math.Abs(Uv(i) - 0.7912234f) < 1e-4f).ToList(); var hi = wg.Where(i => Math.Abs(Uv(i) - 0.8131649f) < 1e-4f).ToList();
        if (lo.Count == 0 || hi.Count == 0) continue;
        var ax = (Ctr(hi) - Ctr(lo)); ax = new D3(ax.x, 0, ax.z).Norm();
        foreach (var grp in new[] { Tuple.Create(lo, -1.0), Tuple.Create(hi, 1.0) }) foreach (var i in grp.Item1) {
          var o = nvx[i]; var p0 = pos(i) + ax * (grp.Item2 * GUARD_OFF);
          fP.SetValue(o, V3(v3, (float)p0.x, (float)p0.y, (float)p0.z)); nvx[i] = o; }
        wedgesDone++;
      }
      var I = new List<int>(ids.Length + add.Count);
      for (int q = 0; q + 2 < ids.Length; q += 3) if (!drop[ids[q]] && !drop[ids[q + 1]] && !drop[ids[q + 2]]) { I.Add(ids[q]); I.Add(ids[q + 1]); I.Add(ids[q + 2]); }
      I.AddRange(add);
      var arr = Array.CreateInstance(ny, nvx.Count); for (int q = 0; q < nvx.Count; q++) arr.SetValue(nvx[q], q);
      var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
      var bufT = tF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
      guardOld.Add(new[] { f, Tb, Ub });
      tF.SetValue(f, BedsNew(dev, bufT, "Vertex", ny, arr)); uF.SetValue(f, BedsNew(dev, bufT, "Index", typeof(int), I.ToArray()));
      return guards.Count;
    }
    struct V { public D3 p, n; public double u, v; }
    static bool Blade(object t) {
      var ttp = T("A.TTP"); var ny = T("A.NY");
      FieldInfo jF = F(ttp, "J"), kF = F(ttp, "K"), cF = F(ttp, "C");
      object J = jF.GetValue(t), K = kF.GetValue(t);
      if (J == null || K == null) return false;
      var vs = BedsGet(J, ny); var ids = (int[])BedsGet(K, typeof(int));
      FieldInfo fP = BedField(ny, "SV_Position"), fN = BedField(ny, "NORMAL"), fL = BedField(ny, "TEXCOORD0"), fT = BedField(ny, "TANGENT"), fB = BedField(ny, "BINORMAL");
      Type v3 = fP.FieldType, v2 = fL.FieldType;
      FieldInfo X = v3.GetField("X"), Y = v3.GetField("Y"), Z = v3.GetField("Z"), U2 = v2.GetField("X"), V2 = v2.GetField("Y");
      int nv = vs.Length;
      Func<int, V> rd = i => { var o = vs.GetValue(i); var p = fP.GetValue(o); var q = fN.GetValue(o); var l = fL.GetValue(o);
        return new V { p = new D3((float)X.GetValue(p), (float)Y.GetValue(p), (float)Z.GetValue(p)), n = new D3((float)X.GetValue(q), (float)Y.GetValue(q), (float)Z.GetValue(q)), u = (float)U2.GetValue(l), v = (float)V2.GetValue(l) }; };
      Func<V[], D3> ctr = ring => { var c = new D3(0, 0, 0); foreach (var q in ring) c = c + q.p; return c * (1.0 / 12); };
      Func<D3, double> flat = c => Math.Sqrt(c.x * c.x + c.z * c.z);
      double j = Math.Abs(Convert.ToDouble(cF.GetValue(t))), len = BLADE.OrderBy(b => Math.Abs(b[0] - j)).First()[1];
      var up = new D3(0, 1, 0);
      var P = new List<D3>(); var N = new List<D3>(); var UV = new List<double[]>(); var TG = new List<D3>(); var I = new List<int>();
      // both legs' moving rails in one TTP (FTP.cs:357-470: each leg's swept into tTP.F): each its rings, then its two caps
      // (the only vertices with uv (0, 0))
      var blocks = new List<int[]>(); int at = 0;                         // [first ring vertex, rings, first cap vertex]
      while (at < nv) {
        int r0 = at;
        while (at + 12 <= nv && !(rd(at).u == 0 && rd(at).v == 0)) at += 12;
        int nr0 = (at - r0) / 12, cc = at; at += 24;
        if (nr0 < 2 || at > nv) return false;
        blocks.Add(new[] { r0, nr0, cc });
      }
      // each rail's ring middles: the stock rail's side of a moving rail is the side away from the other moving rail (both
      // lie between the stock rails; the profile's 15/32 point is on the other side in the game's TTP than in r8RailProfile)
      var mids = blocks.Select(bk => Enumerable.Range(0, bk[1]).Select(r => ctr(Enumerable.Range(0, 12).Select(k => rd(bk[0] + r * 12 + k)).ToArray())).ToList()).ToList();
      for (int bi = 0; bi < blocks.Count; bi++) {
        int r0 = blocks[bi][0], nr = blocks[bi][1], c0 = blocks[bi][2];
        var others = mids.Where((m, k) => k != bi).SelectMany(m => m).ToList();
        var rings = new List<V[]>();
        for (int r = 0; r < nr; r++) { var ring = new V[12]; for (int k = 0; k < 12; k++) ring[k] = rd(r0 + r * 12 + k); rings.Add(ring); }
        if (Math.Abs(rings[0][5].u - 0.46875) > 1e-3 && Math.Abs(rings[0][6].u - 0.46875) > 1e-3) return false;   // not the rail's profile
        // the toe: the ring far from the pivot (the origin, TTP.H)
        bool toeLast = flat(ctr(rings[nr - 1])) > flat(ctr(rings[0]));
        if (toeLast) rings.Reverse();
        // rings every BLADE_STEP m within the point's length (the rings linear between theirs)
        var dense = new List<V[]>(); var dist = new List<double>(); double s = 0;
        dense.Add(rings[0]); dist.Add(0);
        for (int r = 1; r < rings.Count; r++) {
          D3 a = ctr(rings[r - 1]), b = ctr(rings[r]); double L = (b - a).Len();
          for (double q = Math.Ceiling((s + 1e-6) / BLADE_STEP) * BLADE_STEP; q < Math.Min(len, s + L) - 1e-6; q += BLADE_STEP) {
            double f = (q - s) / L; var ring = new V[12];
            for (int k = 0; k < 12; k++) ring[k] = new V { p = D3.Lerp(rings[r - 1][k].p, rings[r][k].p, f), n = rings[r][k].n, u = rings[r][k].u, v = rings[r - 1][k].v + (rings[r][k].v - rings[r - 1][k].v) * f };
            dense.Add(ring); dist.Add(q);
          }
          s += L; dense.Add(rings[r]); dist.Add(s);
        }
        // the planing
        for (int r = 0; r < dense.Count; r++) {
          var ring = dense[r];
          for (int k = 0; k < 12; k++) if (ring[k].u >= 0.8) ring[k].v = BLADE_V;      // no clips (R8_BLADE_V: rail01's row 608, its foot plain)
          if (dist[r] >= len) continue;
          D3 c = ctr(ring), along = (ctr(dense[Math.Min(dense.Count - 1, r + 1)]) - ctr(dense[Math.Max(0, r - 1)]));
          along = new D3(along.x, 0, along.z).Norm();
          var side = up.Cross(along).Norm();
          double sg;
          if (others.Count > 0) { var near = others.OrderBy(m => (m - c).Len()).First(); sg = -Math.Sign((near - c).Dot(side)); }
          else { int outer = Math.Abs(ring[5].u - 0.46875) < 1e-3 ? 6 : 5; sg = Math.Sign((ring[outer].p - c).Dot(side)); }
          if (sg == 0) sg = 1;
          double tt = Math.Max(0, dist[r] / len), plane = -RAIL_E + BLADE_TIP + (RAIL_A + RAIL_E - BLADE_TIP) * tt, dy = -BLADE_DROP * (1 - tt);
          for (int k = 0; k < 12; k++) {
            double o = (ring[k].p - c).Dot(side) * sg;
            if (o > plane) ring[k].p = ring[k].p - side * (sg * (o - plane));
            if (k >= 4 && k <= 7) ring[k].p = ring[k].p + up * dy;
          }
        }
        if (toeLast) dense.Reverse();
        // its rings, the game's winding (p0 + 1, p0, p1 / p1, p1 + 1, p0 + 1); normals from the faces (FTP.GP)
        int R = dense.Count, b0 = P.Count, i0 = I.Count;
        for (int r = 0; r < R; r++) {
          var tg = (ctr(dense[Math.Min(R - 1, r + 1)]) - ctr(dense[Math.Max(0, r - 1)])).Norm();
          foreach (var q in dense[r]) { P.Add(q.p); N.Add(new D3(0, 0, 0)); UV.Add(new[] { q.u, q.v }); TG.Add(tg); }
        }
        for (int r = 1; r < R; r++) for (int k = 0; k < 11; k++) { int p0 = b0 + (r - 1) * 12 + k, p1 = b0 + r * 12 + k; I.AddRange(new[] { p0 + 1, p0, p1, p1, p1 + 1, p0 + 1 }); }
        for (int q = i0; q + 2 < I.Count; q += 3) { D3 a = P[I[q]], b = P[I[q + 1]], c = P[I[q + 2]]; var fn = (b - a).Cross(c - a); for (int w = 0; w < 3; w++) N[I[q + w]] = N[I[q + w]] + fn; }
        // each turned as the game's own normal there (the winding's sense not assumed: the rails came out lit from inside)
        for (int q = b0; q < P.Count; q++) { var l = N[q].Len(); var g0 = dense[(q - b0) / 12][(q - b0) % 12].n; N[q] = l > 1e-12 ? N[q] * (1 / l) : g0; if (N[q].Dot(g0) < 0) N[q] = N[q] * -1; }
        // its caps as the game's: their triangles from its index list, each cap's 12 at its end ring's places
        int cNew = P.Count;
        for (int cap = 0; cap < 2; cap++) {
          var first = rd(c0 + cap * 12).p;
          bool atStart = (first - rd(r0).p).Len() < (first - rd(r0 + (nr - 1) * 12).p).Len();
          var src = atStart ? dense[0] : dense[R - 1]; var tg = TG[atStart ? b0 : b0 + (R - 1) * 12];
          for (int k = 0; k < 12; k++) { var o = rd(c0 + cap * 12 + k); P.Add(src[k].p); N.Add(o.n); UV.Add(new[] { o.u, o.v }); TG.Add(tg); }
        }
        for (int q = 0; q + 2 < ids.Length; q += 3) if (ids[q] >= c0 && ids[q] < c0 + 24 && ids[q + 1] >= c0 && ids[q + 1] < c0 + 24 && ids[q + 2] >= c0 && ids[q + 2] < c0 + 24)
          for (int w = 0; w < 3; w++) I.Add(ids[q + w] - c0 + cNew);
      }
      // tangent along the rail, binormal across
      var arr = Array.CreateInstance(ny, P.Count);
      for (int q = 0; q < P.Count; q++) {
        var tg = TG[q]; var bn = N[q].Cross(tg).Norm();
        object o = Activator.CreateInstance(ny);
        fP.SetValue(o, V3(v3, (float)P[q].x, (float)P[q].y, (float)P[q].z)); fN.SetValue(o, V3(v3, (float)N[q].x, (float)N[q].y, (float)N[q].z));
        fL.SetValue(o, Activator.CreateInstance(v2, (float)UV[q][0], (float)UV[q][1]));
        fT.SetValue(o, V3(v3, (float)tg.x, (float)tg.y, (float)tg.z)); fB.SetValue(o, V3(v3, (float)bn.x, (float)bn.y, (float)bn.z));
        arr.SetValue(o, q);
      }
      var dev = F(T("A.VYP"), "VP").GetValue(null); dev = dev.GetType().GetProperty("GraphicsDevice", Any).GetValue(dev, null);
      var bufT = jF.FieldType; while (bufT.Name != "Buffer") bufT = bufT.BaseType;
      bladesOld.Add(new[] { t, J, K });
      jF.SetValue(t, BedsNew(dev, bufT, "Vertex", ny, arr)); kF.SetValue(t, BedsNew(dev, bufT, "Index", typeof(int), I.ToArray()));
      return true;
    }
  }
}
#endif
