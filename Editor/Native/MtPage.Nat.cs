using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace MotionTool.Native
{
    /// <summary>three.js の Vector2（補正で使う分だけ）</summary>
    public sealed class V2
    {
        public double x, y;
        public V2(double x = 0, double y = 0) { this.x = x; this.y = y; }
        public V2 Clone() => new V2(x, y);
        public V2 Copy(V2 v) { x = v.x; y = v.y; return this; }
        public V2 Set(double a, double b) { x = a; y = b; return this; }
        public V2 Add(V2 v) { x += v.x; y += v.y; return this; }
        public V2 Sub(V2 v) { x -= v.x; y -= v.y; return this; }
        public V2 AddScaledVector(V2 v, double s) { x += v.x * s; y += v.y * s; return this; }
        public V2 MultiplyScalar(double s) { x *= s; y *= s; return this; }
        public double Dot(V2 v) => x * v.x + y * v.y;
        public double LengthSq() => x * x + y * y;
        public double Length() => Math.Sqrt(x * x + y * y);
        public V2 Normalize() { double l = Length(); return MultiplyScalar(l == 0 ? 1 : 1 / l); }
        public double DistanceToSquared(V2 v) { double dx = x - v.x, dy = y - v.y; return dx * dx + dy * dy; }
        public V2 Lerp(V2 v, double a) { x += (v.x - x) * a; y += (v.y - y) * a; return this; }
        public double this[string c] { get => c == "x" ? x : y; set { if (c == "x") x = value; else y = value; } }
    }

    /// <summary>
    /// 動きの補正（実験的な機能。呼吸と同じく、キーの上に足す。再生と保存のときだけ）。ページの nat〜 をそのまま
    /// </summary>
    public partial class MtPage
    {
        public sealed class NatLeg { public Limb L; public int toe; }
        public sealed class NatFoot { public Limb L; public int toe; public byte[] on; public double[] w, hw; public V3[] corr; public double reach; public double[] ext; }
        public sealed class NatC
        {
            public int n; public bool loop;
            public List<Q[]> lag; public List<int> lagBones = new List<int>(), lagTops = new List<int>();
            public List<NatFoot> legs = new List<NatFoot>();
            public V3[] shift; public double[] drop, air; public List<V2> zmp;
            public string key; public Model M;
        }

        bool natFlag(string k) => MtJson.Truthy(D.natural?[k]);
        double natNum(string k) => D.natural?[k] is double d ? d : double.NaN;
        public bool natAny() { var n = D.natural; return n != null && (natFlag("foot") || natFlag("com") || natFlag("air") || (natFlag("lag") && natNum("lagAmt") > 0)); }
        /// <summary>人型でないモデルでは効かない</summary>
        public bool natOn() => EXPERIMENTAL && M != null && !M.generic && natAny();

        static readonly (string[] names, double hz, bool sided)[] NAT_LAG =
        {
            (new[] { "Chest", "UpperChest", "Spine" }, 6, false), (new[] { "Head", "Neck" }, 4.5, false),
            (new[] { "UpperArm" }, 4, true), (new[] { "LowerArm" }, 6, true), (new[] { "Hand" }, 7, true),
        };
        const double NAT_DAMP = 0.55;
        static readonly double NAT_LAG_CAP = 30 * Math.PI / 180;
        static double natEase(double t) => t * t * (3 - 2 * t);

        public List<(int i, double hz)> natLagBones()
        {
            var o = new List<(int, double)>();
            foreach (var (names, hz, sided) in NAT_LAG)
                foreach (var s in sided ? new[] { "Left", "Right" } : new[] { "" })
                {
                    int? i = names.Select(n => M.H(s + n)).FirstOrDefault(j => j != null && j != M.hips);
                    if (i != null) o.Add((i.Value, hz));
                }
            // Array.prototype.sort は安定
            return o.Select((x, k) => (x, k)).OrderBy(z => M.depth[z.x.Item1]).ThenBy(z => z.k).Select(z => z.x).ToList();
        }
        /// <summary>つま先の骨。無ければ足の子で足首から離れた骨。無ければ -1</summary>
        public int natToe(string side)
        {
            int? t = M.H(side + "Toes"), f = M.H(side + "Foot");
            if (t != null) return t.Value;
            if (f == null) return -1;
            int k = M.children[f.Value].FindIndex(c => M.restWP[c].DistanceTo(M.restWP[f.Value]) > 0.02 * M.size);
            return k >= 0 ? M.children[f.Value][k] : -1;
        }
        public List<NatLeg> natLegs() => M.limbs.Where(L => !L.arm).Select(L => new NatLeg { L = L, toe = natToe(L.key.Replace("Foot", "")) }).ToList();
        /// <summary>補正で動く骨（保存のとき、毎フレーム書く）</summary>
        public List<int> natBones()
        {
            if (!natOn()) return new List<int>();
            var o = new OSet<int>();
            if (natFlag("lag") && natNum("lagAmt") > 0) foreach (var (i, _) in natLagBones()) o.Add(i);
            if (natFlag("foot") || natFlag("com") || natFlag("air"))
            {
                foreach (var g in natLegs()) { o.Add(g.L.a); o.Add(g.L.b); o.Add(g.L.c); }
                o.Add(M.hips);
            }
            return o.ToList();
        }

        /// <summary>今の姿の重心</summary>
        public V3 natCom()
        {
            V3 P(string n) => wp(M.bones[M.H(n).Value]);
            bool has(params string[] n) => n.All(k => M.H(k) != null);
            V3 mid(string a, string b, double t) => P(a).Lerp(P(b), t);
            var c = new V3();
            double m = 0;
            void add(double w, V3 p) { c.AddScaledVector(p, w); m += w; }
            if (has("Hips", "LeftUpperLeg", "RightUpperLeg")) add(0.142, P("Hips").Lerp(mid("LeftUpperLeg", "RightUpperLeg", 0.5), 0.5));
            string chest = M.H("Chest") != null ? "Chest" : M.H("UpperChest") != null ? "UpperChest" : null;
            if (chest != null && has("Spine")) add(0.139, mid("Spine", chest, 0.5));
            if (chest != null && has("Neck")) add(0.216, mid(chest, "Neck", 0.5));
            if (has("Head", "Neck")) { var h = P("Head"); add(0.081, h.Clone().Add(h.Clone().Sub(P("Neck")).Normalize().MultiplyScalar(0.06 * M.size))); }
            foreach (var s in new[] { "Left", "Right" })
            {
                if (has(s + "UpperArm", s + "LowerArm")) add(0.028, mid(s + "UpperArm", s + "LowerArm", 0.436));
                if (has(s + "LowerArm", s + "Hand")) add(0.016, mid(s + "LowerArm", s + "Hand", 0.43));
                if (has(s + "Hand")) add(0.006, has(s + "MiddleProximal") ? mid(s + "Hand", s + "MiddleProximal", 0.5) : P(s + "Hand"));
                if (has(s + "UpperLeg", s + "LowerLeg")) add(0.1, mid(s + "UpperLeg", s + "LowerLeg", 0.433));
                if (has(s + "LowerLeg", s + "Foot")) add(0.0465, mid(s + "LowerLeg", s + "Foot", 0.433));
                int toe = natToe(s);
                if (has(s + "Foot")) add(0.0145, toe >= 0 ? P(s + "Foot").Lerp(wp(M.bones[toe]), 0.5) : P(s + "Foot"));
            }
            return m > 0 ? c.MultiplyScalar(1 / m) : wp(M.bones[M.hips]);
        }

        public double natThr() => 0.025 * M.size;
        public double natHeight(NatLeg g, V3 A, V3 T)
        {
            double h = A.y - M.restWP[g.L.c].y;
            return T != null ? Math.Min(h, T.y - M.restWP[g.toe].y) : h;
        }
        public List<V2> natSole(V3 A, V3 T)
        {
            var d = T != null ? new V2(T.x - A.x, T.z - A.z) : new V2();
            double len = d.Length();
            if (len < 0.01 * M.size)
            {
                double r = 0.04 * M.size;
                return new[] { (r, r), (r, -r), (-r, -r), (-r, r) }.Select(p => new V2(A.x + p.Item1, A.z + p.Item2)).ToList();
            }
            d.MultiplyScalar(1 / len);
            V2 pt(V3 o, double along, double side) => new V2(o.x + d.x * along - d.y * side, o.z + d.y * along + d.x * side);
            return new List<V2> { pt(A, -0.35 * len, 0.25 * len), pt(A, -0.35 * len, -0.25 * len), pt(T, 0, 0.35 * len), pt(T, 0, -0.35 * len), pt(T, 0.45 * len, 0) };
        }
        static double natCross(V2 o, V2 a, V2 b) => (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
        /// <summary>凸包（反時計回り）</summary>
        public static List<V2> natHull(List<V2> pts)
        {
            // JS の sort（安定）
            var p = pts.Select((v, k) => (v, k)).OrderBy(z => z.v.x).ThenBy(z => z.v.y).ThenBy(z => z.k).Select(z => z.v).ToList();
            if (p.Count < 3) return p;
            List<V2> half(IEnumerable<V2> list)
            {
                var h = new List<V2>();
                foreach (var q in list) { while (h.Count >= 2 && natCross(h[h.Count - 2], h[h.Count - 1], q) <= 0) h.RemoveAt(h.Count - 1); h.Add(q); }
                h.RemoveAt(h.Count - 1);
                return h;
            }
            var lower = half(p);
            p.Reverse();
            return lower.Concat(half(p)).ToList();
        }
        public static bool natInside(List<V2> h, V2 q) { if (h.Count < 3) return false; for (int k = 0; k < h.Count; k++) if (natCross(h[k], h[(k + 1) % h.Count], q) < 0) return false; return true; }
        V2 natIntoHull(List<V2> h, V2 q)
        {
            if (h.Count < 3 || natInside(h, q)) return q.Clone();
            V2 best = null; double bd = double.PositiveInfinity;
            for (int k = 0; k < h.Count; k++)
            {
                var a = h[k];
                var ab = h[(k + 1) % h.Count].Clone().Sub(a);
                double t = clamp(q.Clone().Sub(a).Dot(ab) / Math.Max(1e-12, ab.LengthSq()), 0, 1);
                var pp = a.Clone().AddScaledVector(ab, t); double d = pp.DistanceToSquared(q);
                if (d < bd) { bd = d; best = pp; }
            }
            var toMid = h.Aggregate(new V2(), (s, a) => s.Add(a)).MultiplyScalar(1.0 / h.Count).Sub(best);
            double m = Math.Min(0.01 * M.size, toMid.Length() * 0.5);
            return toMid.LengthSq() > 1e-12 ? best.AddScaledVector(toMid.Normalize(), m) : best;
        }

        static V3 natRotVec(Q q)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            if (w < 0) { x = -x; y = -y; z = -z; w = -w; }
            double s = Math.Sqrt(x * x + y * y + z * z);
            if (s < 1e-12) return new V3(2 * x, 2 * y, 2 * z);
            return new V3(x, y, z).MultiplyScalar(2 * Math.Atan2(s, w) / s);
        }
        static Q natQuatOf(V3 v)
        {
            double a = v.Length();
            return a < 1e-12 ? new Q() : new Q().SetFromAxisAngle(v.Clone().MultiplyScalar(1 / a), a);
        }

        public static (int i0, int i1, double u) natAt(NatC c, double f)
        {
            double t = c.loop ? ((f % c.n) + c.n) % c.n : clamp(f, 0, c.n);
            int i0 = (int)Math.Floor(t);
            return (i0, Math.Min(i0 + 1, c.n), t - i0);
        }

        sealed class Run { public int s, e; public bool all; }
        static List<Run> natRuns(IList<bool> on, int len, bool loop)
        {
            int z = 0;
            if (loop) { z = -1; for (int k = 0; k < len; k++) if (!on[k]) { z = k; break; } }
            if (z < 0) return new List<Run> { new Run { s = 0, e = len - 1, all = true } };
            var runs = new List<Run>();
            int s = -1;
            for (int k = 0; k <= len; k++)
            {
                int j = z + k; bool v = k < len && on[j % len];
                if (v && s < 0) s = j;
                if (!v && s >= 0) { runs.Add(new Run { s = s, e = j - 1 }); s = -1; }
            }
            return runs;
        }

        static List<V2> natSmooth(List<V2> list, double sig, bool loop, int N)
        {
            int r = (int)Math.Ceiling(sig * 3);
            var ker = new List<double>();
            for (int k = -r; k <= r; k++) ker.Add(Math.Exp(-k * k / (2 * sig * sig)));
            return list.Select((_, f) =>
            {
                var s = new V2();
                double w = 0;
                for (int k = -r; k <= r; k++)
                {
                    int j = f + k;
                    if (loop) j = ((j % N) + N) % N;
                    else if (j < 0 || j > N) continue;
                    s.AddScaledVector(list[j], ker[k + r]);
                    w += ker[k + r];
                }
                return s.MultiplyScalar(1 / w);
            }).ToList();
        }

        static List<V2> natZmpSolve(List<V2> d, double a, bool loop, int N)
        {
            var o = d.Select(_ => new V2()).ToList();
            if (N < 2) { for (int f = 0; f < o.Count; f++) o[f].Copy(d[f]); return o; }
            if (loop)
            {
                var cos = new double[N]; var sin = new double[N];
                for (int j = 0; j < N; j++) { cos[j] = Math.Cos(2 * Math.PI * j / N); sin[j] = Math.Sin(2 * Math.PI * j / N); }
                foreach (var comp in new[] { "x", "y" })
                {
                    var re = new double[N]; var im = new double[N];
                    for (int k = 0; k < N; k++) for (int j = 0; j < N; j++) { int t = (int)(((long)k * j) % N); re[k] += d[j][comp] * cos[t]; im[k] -= d[j][comp] * sin[t]; }
                    for (int k = 0; k < N; k++) { double s = 1 + a * (2 - 2 * cos[k]); re[k] /= s; im[k] /= s; }
                    for (int j = 0; j < N; j++)
                    {
                        double v = 0;
                        for (int k = 0; k < N; k++) { int t = (int)(((long)k * j) % N); v += re[k] * cos[t] - im[k] * sin[t]; }
                        o[j][comp] = v / N;
                    }
                }
                o[N].Copy(o[0]);
                return o;
            }
            int n = N + 1;
            var cp = new double[n]; var dp = d.Select(_ => new V2()).ToList();
            for (int i = 0; i < n; i++)
            {
                double diag = (i == 0 || i == n - 1 ? 1 + a : 1 + 2 * a) + (i > 0 ? a * cp[i - 1] : 0);
                cp[i] = -a / diag;
                dp[i].Copy(d[i]);
                if (i > 0) dp[i].AddScaledVector(dp[i - 1], a);
                dp[i].MultiplyScalar(1 / diag);
            }
            o[n - 1].Copy(dp[n - 1]);
            for (int i = n - 2; i >= 0; i--) o[i].Copy(dp[i]).AddScaledVector(o[i + 1], -cp[i]);
            return o;
        }

        sealed class Spring { public double k, c; public Q Ws = new Q(), d = new Q(); public V3 w = new V3(); }

        List<Q[]> natLagSim(List<(int i, double hz)> lagBones, List<int> chain, List<Q[]> baseQ, double amt)
        {
            int N = D.frameCount; double fps = D.fps; bool loop = D.loop;
            var at = new Dictionary<int, int>();
            for (int k = 0; k < chain.Count; k++) at[chain[k]] = k;
            var par = chain.Select(i => at.TryGetValue(M.parent[i], out int k) ? k : -1).ToArray();
            var topW = chain.Select(i => M.bones[i].parent != null ? wq(M.bones[i].parent) : new Q()).ToArray();
            var springs = new Dictionary<int, Spring>();
            foreach (var (i, hz) in lagBones)
            {
                double w0 = 2 * Math.PI * hz;
                springs[at[i]] = new Spring { k = w0 * w0, c = 2 * NAT_DAMP * w0 };
            }
            int sub = Math.Max(1, (int)Math.Ceiling(240 / fps)); double dt = 1 / (fps * sub);
            var world = chain.Select(_ => new Q()).ToArray(); var local = new Q();
            Q baseAt(double t, int k)
            {
                t = loop ? ((t % N) + N) % N : clamp(t, 0, N);
                int i0 = (int)Math.Floor(t), i1 = Math.Min(i0 + 1, N);
                return local.Copy(baseQ[i0][k]).Slerp(baseQ[i1][k], t - i0);
            }
            void advance(double t, bool first)
            {
                for (int k = 0; k < chain.Count; k++)
                {
                    var pw = par[k] >= 0 ? world[par[k]] : topW[k];
                    baseAt(t, k);
                    if (!springs.TryGetValue(k, out var s)) { world[k].Copy(pw).Multiply(local); continue; }
                    var target = pw.Clone().Multiply(local);
                    if (first) s.Ws.Copy(target);
                    else
                    {
                        var e = natRotVec(target.Multiply(s.Ws.Clone().Invert()));
                        s.w.MultiplyScalar(1 - s.c * dt).AddScaledVector(e, s.k * dt);
                        s.Ws.Premultiply(natQuatOf(s.w.Clone().MultiplyScalar(dt))).Normalize();
                    }
                    var diff = local.Clone().Invert().Multiply(pw.Clone().Invert().Multiply(s.Ws));
                    var rv = natRotVec(diff).MultiplyScalar(amt); double a = rv.Length();
                    if (a > 1e-9) rv.MultiplyScalar(NAT_LAG_CAP * Math.Tanh(a / NAT_LAG_CAP) / a);
                    s.d.Copy(natQuatOf(rv));
                    world[k].Copy(pw).Multiply(local).Multiply(s.d);
                }
            }
            var o = new Q[N + 1][];
            void rec(int f) { o[f] = lagBones.Select(b => springs[at[b.i]].d.Clone()).ToArray(); }
            int laps = loop ? Math.Max(1, (int)Math.Ceiling(fps / N)) : 0;
            advance(0, true);
            if (!loop) rec(0);
            for (int lap = 0; lap <= laps; lap++)
                for (int f = 0; f < N; f++)
                {
                    if (loop && lap == laps) rec(f);
                    for (int s = 1; s <= sub; s++) advance(f + (double)s / sub, false);
                    if (!loop) rec(f + 1);
                }
            if (loop) o[N] = o[0].Select(q => q.Clone()).ToArray();
            return o.ToList();
        }

        sealed class FootTrack { public List<V3> A = new List<V3>(), T = new List<V3>(), U = new List<V3>(); public List<Q> Q = new List<Q>(); }
        sealed class FootData { public NatLeg g; public double[] h, hMax; public V3[] slide; public bool[] on; public int k; }

        List<NatFoot> natFeet(List<NatLeg> legs, List<FootTrack> ft, List<V3> hipsP)
        {
            int N = D.frameCount; double fps = D.fps; bool loop = D.loop; double thr = natThr(); int R = Math.Max(1, (int)Math.Round(0.12 * fps, MidpointRounding.AwayFromZero));
            int len = loop ? N : N + 1;
            int cyc(int j) => loop ? ((j % N) + N) % N : j;
            var data = legs.Select((g, k) =>
            {
                var d = ft[k];
                var h = d.A.Select((A, f) => natHeight(g, A, d.T[f])).ToArray();
                var hMax = d.A.Select((A, f) => d.T[f] != null ? Math.Max(A.y - M.restWP[g.L.c].y, d.T[f].y - M.restWP[g.toe].y) : A.y - M.restWP[g.L.c].y).ToArray();
                var slide = d.A.Select(_ => new V3()).ToArray();
                for (int f = 1; f <= N; f++)
                {
                    var T = d.T[f];
                    double s = T != null ? clamp((d.A[f].y - M.restWP[g.L.c].y - (T.y - M.restWP[g.toe].y)) / thr, 0, 1) : 0;
                    var off = T != null ? T.Clone().Sub(d.A[f]).MultiplyScalar(s) : new V3();
                    var before = d.A[f - 1].Clone().Add(off.Clone().ApplyQuaternion(d.Q[f].Clone().Invert()).ApplyQuaternion(d.Q[f - 1]));
                    slide[f].Copy(d.A[f]).Add(off).Sub(before).SetY(0);
                }
                return new FootData { g = g, h = h, hMax = hMax, slide = slide, on = h.Select(v => v < thr).ToArray(), k = k };
            }).ToList();
            var belt = new V3();
            bool inPlace = loop && hipsP[N].Clone().Sub(hipsP[0]).SetY(0).Length() < 0.05 * M.size;
            double vmax = 0.2 * M.size / fps; var fwd = modelForward();
            V3 motion(FootData d, int f)
            {
                V3 atj(int j)
                {
                    if (loop) j = ((j - 1) % N + N) % N + 1;
                    else if (j < 1 || j > N) return null;
                    return d.slide[j].Clone();
                }
                V3 a = atj(f), b = atj(f + 1);
                return a == null ? b : b == null ? a : a.Add(b).MultiplyScalar(0.5);
            }
            bool flatOn(FootData d, int f)
            {
                var m = motion(d, f);
                if (m == null) return true;
                double ahead = m.Dot(fwd);
                return ahead < 4 * vmax && m.AddScaledVector(fwd, -ahead).Length() < 4 * vmax;
            }
            void plant()
            {
                foreach (var d in data)
                {
                    d.on = d.h.Select((hh, f) =>
                    {
                        if (!(hh < thr)) return false;
                        if (d.hMax[f] < 0.3 * thr) return flatOn(d, f);
                        var m = motion(d, f);
                        return m == null || m.Sub(belt).Length() < vmax;
                    }).ToArray();
                    if (loop) d.on[N] = d.on[0];
                }
            }
            if (inPlace)
            {
                V3 average(Func<FootData, int, bool> ok, bool mid)
                {
                    var xs = new List<double>(); var zs = new List<double>();
                    foreach (var d in data) for (int f = 1; f <= N; f++) if (ok(d, f) && ok(d, f - 1)) { xs.Add(d.slide[f].x); zs.Add(d.slide[f].z); }
                    if (xs.Count < 4) return null;
                    double m(List<double> a)
                    {
                        if (!mid) { double s = 0; foreach (var v in a) s += v; return s / a.Count; }
                        a.Sort();
                        int k = a.Count >> 1;
                        return a.Count % 2 == 1 ? a[k] : (a[k - 1] + a[k]) / 2;
                    }
                    return new V3(m(xs), 0, m(zs));
                }
                belt.Copy(average((d, f) => d.hMax[f] < 0.3 * thr && flatOn(d, f), true) ?? average((d, f) => d.h[f] < thr, true) ?? belt);
                plant();
                belt.Copy(average((d, f) => d.on[f], false) ?? belt);
            }
            plant();
            return data.Select(dd =>
            {
                var on = dd.on; var slide = dd.slide; var h = dd.h; int k = dd.k; var g = dd.g;
                var w = new double[N + 1]; var corr = Enumerable.Range(0, N + 1).Select(_ => new V3()).ToArray();
                var hw = new double[N + 1];
                var runs = natRuns(on, len, loop);
                V3 into(int j) => slide[loop && j == 0 ? N : j];
                var ends = runs.Select(r =>
                {
                    var list = new List<V3> { new V3() };
                    for (int j = r.s + 1; j <= r.e; j++) list.Add(list[list.Count - 1].Clone().Sub(into(cyc(j))).Add(belt));
                    if (r.all)
                    {
                        var drift = list[list.Count - 1].Clone().Sub(into(cyc(r.s))).Add(belt);
                        for (int q = 0; q < list.Count; q++) list[q].AddScaledVector(drift, -(double)q / len);
                    }
                    var mid = list[0].Clone().Add(list[list.Count - 1]).MultiplyScalar(0.5);
                    for (int q = 0; q < list.Count; q++)
                    {
                        var v = list[q];
                        v.Sub(mid);
                        corr[cyc(r.s + q)].Copy(v);
                        w[cyc(r.s + q)] = 1;
                        hw[cyc(r.s + q)] = r.all ? 1 : Math.Min(1, (double)(r.e - r.s - q + 1) / (R + 1));
                    }
                    return (a: list[0], b: list[list.Count - 1]);
                }).ToList();
                void fill(int from, int to, V3 a, V3 b)
                {
                    int G = to - from + 1;
                    for (int q = 0; q < G; q++)
                    {
                        int j = cyc(from + q), dl = q + 1, dr = G - q;
                        double el = a != null && dl <= R ? natEase(1 - (double)dl / (R + 1)) : 0, er = b != null && dr <= R ? natEase(1 - (double)dr / (R + 1)) : 0;
                        w[j] = Math.Max(el, er);
                        hw[j] = er;
                        var v = corr[j].Set(0, 0, 0);
                        if (a != null && b != null && G < 2 * R) v.Copy(a).Lerp(b, natEase((double)dl / (G + 1)));
                        else { if (a != null) v.AddScaledVector(a, el); if (b != null) v.AddScaledVector(b, er); }
                    }
                }
                if (runs.Count > 0 && !runs[0].all)
                {
                    if (loop) for (int q = 0; q < runs.Count; q++) fill(runs[q].e + 1, (q + 1 < runs.Count ? runs[q + 1].s : runs[0].s + len) - 1, ends[q].b, ends[(q + 1) % runs.Count].a);
                    else
                    {
                        fill(0, runs[0].s - 1, null, ends[0].a);
                        for (int q = 0; q < runs.Count; q++) fill(runs[q].e + 1, (q + 1 < runs.Count ? runs[q + 1].s : N + 1) - 1, ends[q].b, q + 1 < runs.Count ? ends[q + 1].a : null);
                    }
                }
                if (loop) { w[N] = w[0]; hw[N] = hw[0]; corr[N].Copy(corr[0]); }
                for (int f = 0; f <= N; f++) corr[f].y = Math.Max(0, -h[f]);
                if (!natFlag("foot")) foreach (var v in corr) v.Set(0, 0, 0);
                double reach = M.restWP[g.L.a].DistanceTo(M.restWP[g.L.b]) + M.restWP[g.L.b].DistanceTo(M.restWP[g.L.c]);
                var ext = ft[k].A.Select((A, f) => A.DistanceTo(ft[k].U[f])).ToArray();
                return new NatFoot { L = g.L, toe = g.toe, on = on.Select(b => (byte)(b ? 1 : 0)).ToArray(), w = w, hw = hw, corr = corr, reach = reach, ext = ext };
            }).ToList();
        }

        /// <summary>今の姿（キーのままのフレーム f の姿）に補正を足す</summary>
        public double natApplyAt(NatC c, double f)
        {
            var (i0, i1, u) = natAt(c, f);
            if (c.lag != null)
            {
                for (int k = 0; k < c.lagBones.Count; k++) M.bones[c.lagBones[k]].quaternion.Multiply(c.lag[i0][k].Clone().Slerp(c.lag[i1][k], u));
                foreach (var i in c.lagBones) constrainBone(i);
                foreach (var i in c.lagTops) M.bones[i].UpdateMatrixWorld(true);
            }
            if (c.legs.Count == 0) return 0;
            var move = c.shift[i0].Clone().Lerp(c.shift[i1], u); var h = M.bones[M.hips];
            if (c.air != null) move.y += c.air[i0] + (c.air[i1] - c.air[i0]) * u;
            var bas = c.legs.Select(l => wp(M.bones[l.L.c])).ToList(); var footQ = c.legs.Select(l => wq(M.bones[l.L.c])).ToList();
            var ws = c.legs.Select(l => l.w[i0] + (l.w[i1] - l.w[i0]) * u).ToList();
            var goal = c.legs.Select((l, k) => bas[k].Clone().Add(l.corr[i0].Clone().Lerp(l.corr[i1], u))).ToList();
            if (move.LengthSq() > 0) setWorldPos(h, wp(h).Add(move));
            double? firm = null;
            var soft = new List<(double w, double d)>();
            for (int k = 0; k < c.legs.Count; k++)
            {
                var l = c.legs[k];
                double hk = l.hw[i0] + (l.hw[i1] - l.hw[i0]) * u;
                if (hk <= 0) continue;
                var v = wp(M.bones[l.L.a]).Sub(goal[k]); double ln = Math.Min(l.ext[i0] + (l.ext[i1] - l.ext[i0]) * u, l.reach * 0.998);
                double r2 = ln * ln - v.x * v.x - v.z * v.z, down = r2 > 0 ? v.y - Math.Sqrt(r2) : v.y;
                if (hk >= 1 - 1e-6) firm = firm == null ? down : Math.Max(firm.Value, down);
                else soft.Add((hk, down));
            }
            double need;
            if (firm != null) { need = firm.Value; foreach (var (w, d) in soft) need += w * Math.Max(0, d - need); }
            else need = soft.Sum(z => z.w * z.d) / Math.Max(1, soft.Sum(z => z.w));
            need = clamp(need, -0.1 * M.size, 0.1 * M.size);
            double drop = c.drop != null ? c.drop[i0] + (c.drop[i1] - c.drop[i0]) * u : need;
            if (drop != 0) { setWorldPos(h, wp(h).SetY(wp(h).y - drop)); move.y -= drop; }
            var keep = S.edited.ToList();
            for (int k = 0; k < c.legs.Count; k++)
            {
                var l = c.legs[k];
                var t = goal[k].AddScaledVector(move, 1 - ws[k]);
                if (t.DistanceToSquared(wp(M.bones[l.L.c])) < Math.Pow(M.size * 1e-5, 2)) continue;
                solveLimb(l.L, t, defaultPole(l.L), footQ[k]);
            }
            S.edited.Clear();
            foreach (var i in keep) S.edited.Add(i);
            return need;
        }

        void natSetDrop(NatC c, List<double> raw)
        {
            int N = c.n, r = Math.Max(1, (int)Math.Round(0.05 * D.fps, MidpointRounding.AwayFromZero));
            if (raw.All(v => Math.Abs(v) < 1e-7)) { c.drop = raw.Select(_ => 0.0).ToArray(); return; }
            double at(int j) => raw[c.loop ? ((j % N) + N) % N : (int)clamp(j, 0, N)];
            var wide = raw.Select((_, f) => { double m = double.NegativeInfinity; for (int k = -r; k <= r; k++) m = Math.Max(m, at(f + k)); return new V2(m, 0); }).ToList();
            c.drop = natSmooth(wide, r, c.loop, N).Select(v => v.x).ToArray();
            if (c.loop) c.drop[N] = c.drop[0];
        }

        /// <summary>全フレームの補正を計算する</summary>
        NatC natCompute()
        {
            int N = D.frameCount; bool loop = D.loop;
            var c = new NatC { n = N, loop = loop, shift = Enumerable.Range(0, N + 1).Select(_ => new V3()).ToArray() };
            var legs = natFlag("foot") || natFlag("com") || natFlag("air") ? natLegs() : new List<NatLeg>();
            var lagBones = natFlag("lag") && natNum("lagAmt") > 0 ? natLagBones() : new List<(int, double)>();
            var chainSet = new OSet<int>();
            foreach (var (i, _) in lagBones) for (int p = i; p >= 0; p = M.parent[p]) chainSet.Add(p);
            var chain = chainSet.Select((v, k) => (v, k)).OrderBy(z => M.depth[z.v]).ThenBy(z => z.k).Select(z => z.v).ToList();
            var baseQ = new List<Q[]>(); var ft = legs.Select(_ => new FootTrack()).ToList(); var hipsP = new List<V3>();
            for (int f = 0; f <= N; f++)
            {
                poseAt(f, true);
                if (chain.Count > 0) baseQ.Add(chain.Select(i => M.bones[i].quaternion.Clone()).ToArray());
                for (int k = 0; k < legs.Count; k++)
                {
                    var g = legs[k];
                    ft[k].A.Add(wp(M.bones[g.L.c]));
                    ft[k].U.Add(wp(M.bones[g.L.a]));
                    ft[k].T.Add(g.toe >= 0 ? wp(M.bones[g.toe]) : null);
                    ft[k].Q.Add(wq(M.bones[g.L.c]));
                }
                hipsP.Add(wp(M.bones[M.hips]));
            }
            if (lagBones.Count > 0)
            {
                c.lag = natLagSim(lagBones, chain, baseQ, natNum("lagAmt") / 100);
                c.lagBones = lagBones.Select(b => b.Item1).ToList();
                c.lagTops = c.lagBones.Where(i => !c.lagBones.Any(j => isAncestor(j, i))).ToList();
            }
            if (legs.Count == 0) return c;
            c.legs = natFeet(legs, ft, hipsP);
            c.drop = new double[N + 1];
            double g9 = 9.81 * (M.size > 20 ? 100 : 1);
            if (!natFlag("com"))
            {
                var need = new List<double>();
                for (int f = 0; f <= N; f++) { poseAt(f, true); need.Add(natApplyAt(c, f)); }
                natSetDrop(c, need);
            }
            else natComPasses(c, g9);
            if (natFlag("air")) natAir(c, g9);
            return c;
        }

        void natAir(NatC c, double g)
        {
            int N = c.n; bool loop = c.loop; double fps = D.fps; int len = loop ? N : N + 1;
            int cyc(int j) => loop ? ((j % N) + N) % N : j;
            c.air = new double[N + 1];
            var ys = new List<double>();
            for (int f = 0; f <= N; f++) { poseAt(f, true); natApplyAt(c, f); ys.Add(natCom().y); }
            var off = Enumerable.Range(0, N + 1).Select(f => !c.legs.Any(l => l.on[f] != 0)).ToList();
            foreach (var r in natRuns(off, len, loop))
            {
                if (r.all) return;
                int t0 = r.s - 1, t1 = r.e + 1;
                if (!loop && (t0 < 0 || t1 > N)) continue;
                double y0 = ys[cyc(t0)], y1 = ys[cyc(t1)], T = (t1 - t0) / fps;
                for (int j = r.s; j <= r.e; j++)
                {
                    double t = (j - t0) / fps;
                    c.air[cyc(j)] = y0 + (y1 - y0) * t / T + 0.5 * g * t * (T - t) - ys[cyc(j)];
                }
            }
            if (loop) c.air[N] = c.air[0];
        }

        void natComPasses(NatC c, double g)
        {
            int N = c.n; bool loop = c.loop; double fps = D.fps;
            int cyc(int j) => loop ? ((j % N) + N) % N : (int)clamp(j, 0, N);
            for (int pass = 0; pass < 3; pass++)
            {
                var com = new List<V3>(); var hulls = new List<List<V2>>(); var need = new List<double>();
                for (int f = 0; f <= N; f++)
                {
                    poseAt(f, true);
                    need.Add(natApplyAt(c, f));
                    com.Add(natCom());
                    var pts = new List<V2>();
                    foreach (var l in c.legs) if (l.w[f] >= 0.5) pts.AddRange(natSole(wp(M.bones[l.L.c]), l.toe >= 0 ? wp(M.bones[l.toe]) : null));
                    hulls.Add(pts.Count > 0 ? natHull(pts) : null);
                }
                var raw = new List<V2>();
                c.zmp = new List<V2>();
                for (int f = 0; f <= N; f++)
                {
                    V3 a;
                    if (N < 2) a = new V3();
                    else if (loop) a = com[cyc(f - 1)].Clone().Add(com[cyc(f + 1)]).AddScaledVector(com[cyc(f)], -2).MultiplyScalar(fps * fps);
                    else { int k = (int)clamp(f, 1, N - 1); a = com[k - 1].Clone().Add(com[k + 1]).AddScaledVector(com[k], -2).MultiplyScalar(fps * fps); }
                    var cm = com[cyc(f)]; double den = g + a.y; var z = new V2(cm.x, cm.z);
                    bool ok = den > 0.2 * g;
                    if (ok) z.AddScaledVector(new V2(a.x, a.z), -Math.Max(0, cm.y) / den);
                    c.zmp.Add(z);
                    raw.Add(ok && hulls[f] != null && hulls[f].Count >= 3 ? natIntoHull(hulls[f], z).Sub(z) : new V2());
                }
                natSetDrop(c, need);
                if (pass == 2) break;
                double h = com.Sum(v => Math.Max(0, v.y)) / com.Count;
                var want = natSmooth(raw, Math.Max(1, 0.03 * fps), loop, N).Select(v => v.MultiplyScalar(1 / 0.8)).ToList();
                var sol = natZmpSolve(want, h * fps * fps / g, loop, N);
                for (int f = 0; f < sol.Count; f++) c.shift[f].Add(new V3(sol[f].x, 0, sol[f].y));
                if (loop) c.shift[N].Copy(c.shift[0]);
            }
        }

        public bool NAT_building;
        static readonly ConditionalWeakTable<Doc, NatC> natCache = new ConditionalWeakTable<Doc, NatC>();
        /// <summary>今の動きの補正（キーや設定が変わったら計算し直す）</summary>
        public NatC natData()
        {
            string key = string.Join("|", docVer, MtJson.Num(D.fps), D.frameCount, D.loop ? "true" : "false", S.limits ? "true" : "false", MtJson.Stringify(D.natural));
            if (natCache.TryGetValue(D, out var old) && old.key == key && old.M == M) return old;
            var saved = savePose(); var edited = S.edited.ToList();
            NAT_building = true;
            NatC c;
            try { c = natCompute(); }
            finally
            {
                NAT_building = false;
                restorePose(saved);
                S.edited.Clear();
                foreach (var i in edited) S.edited.Add(i);
            }
            c.key = key; c.M = M;
            natCache.Remove(D);
            natCache.Add(D, c);
            return c;
        }

        // ---------- 補正の画面 ----------
        public void changeNat(Action<JObj> fn)
        {
            if (D.natural == null) D.natural = natDefaults();
            fn(D.natural);
            docVer++;
            markDirty();
            requestRedraw?.Invoke();
        }

        /// <summary>床の印（updateNatMarks）: 着いている足の輪・足の範囲・重心の点。出さないときは null</summary>
        public sealed class NatMarks { public List<(V3 p, double r)> rings = new List<(V3, double)>(); public List<V3> poly; public V3 dot; public double dotR; public string dotColor; }
        public NatMarks updateNatMarks()
        {
            if (M == null || D.natural == null) return null;
            bool on = natOn() && (natFlag("foot") || natFlag("com"));
            if (!on) return null;
            var o = new NatMarks();
            var legs = natLegs(); double y = 0.002 * M.size; var c = S.playing ? natData() : null;
            var feet = legs.Select(g => (A: wp(M.bones[g.L.c]), T: g.toe >= 0 ? wp(M.bones[g.toe]) : null)).ToList();
            var t = c != null ? natAt(c, S.playT) : default;
            var planted = legs.Select((g, k) =>
            {
                var l = c != null && k < c.legs.Count ? c.legs[k] : null;
                return l != null ? l.w[t.i0] + (l.w[t.i1] - l.w[t.i0]) * t.u >= 0.5 : natHeight(g, feet[k].A, feet[k].T) < natThr();
            }).ToList();
            for (int k = 0; k < legs.Count && k < 2; k++)
            {
                if (!planted[k]) continue;
                var p = feet[k].T != null ? feet[k].A.Clone().Lerp(feet[k].T, 0.5) : feet[k].A;
                o.rings.Add((new V3(p.x, y, p.z), 0.03 * M.size));
            }
            if (natFlag("com"))
            {
                var pts = new List<V2>();
                for (int k = 0; k < feet.Count; k++) if (planted[k]) pts.AddRange(natSole(feet[k].A, feet[k].T));
                var hull = pts.Count > 0 ? natHull(pts) : new List<V2>();
                if (hull.Count >= 3) o.poly = hull.Select(p => new V3(p.x, y, p.y)).ToList();
                V2 z;
                if (c?.zmp != null) z = c.zmp[t.i0].Clone().Lerp(c.zmp[t.i1], t.u);
                else { var cm = natCom(); z = new V2(cm.x, cm.z); }
                o.dot = new V3(z.x, y * 2, z.y);
                o.dotR = 0.012 * M.size;
                o.dotColor = hull.Count < 3 ? "#8a8f99" : natInside(hull, z) ? "#ffffff" : "#e0605a";
            }
            return o;
        }
    }
}
