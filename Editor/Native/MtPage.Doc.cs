using System;
using System.Collections.Generic;
using System.Linq;

namespace MotionTool.Native
{
    public sealed class Snapshot
    {
        public string name; public double fps; public int frameCount; public bool loop;
        public List<(int i, List<Key> keys)> tracks;
        public List<(string id, List<Key> keys)> shapes;
        public List<KeyValuePair<int, int>> interp;
        public PoseSave pose;
        public List<int> edited;
        public List<string> shapeEdited;
        public int frame;
    }

    public sealed class PoseSave
    {
        public List<(Q q, V3 p)> bones;
        public double[] shapes;
    }

    public partial class MtPage
    {
        public Action refreshKeysUI, refreshAll, updateOnion;

        // ================================================================
        //  キーと補間
        // ================================================================

        public Track track(int i)
        {
            var t = D.tracks.Get(i);
            if (t == null) { t = new Track(); D.tracks.Set(i, t); }
            return t;
        }

        public static void insertKey(List<Key> keys, Key k)
        {
            int at = keys.FindIndex(x => x.f >= k.f);
            if (at < 0) keys.Add(k);
            else if (keys[at].f == k.f) keys[at] = k;
            else keys.Insert(at, k);
        }

        public void setKey(int i, int f)
        {
            var b = M.bones[i];
            insertKey(track(i).keys, new Key { f = f, q = b.quaternion.Clone(), p = hasPos(i) ? b.position.Clone() : null });
        }

        public void keyBones(List<int> list, List<string> shapes = null)
        {
            shapes ??= new List<string>();
            if (M == null || (list.Count == 0 && shapes.Count == 0)) return;
            if (S.falloff) foreach (var i in list) spreadToNeighbors(i, S.frame);
            foreach (var i in list) setKey(i, S.frame);
            foreach (var i in list) S.edited.Delete(i);
            foreach (var id in shapes)
            {
                insertKey(shapeTrack(id).keys, new Key { f = S.frame, v = shapeValue(id) });
                S.shapeEdited.Delete(id);
            }
            docVer++;
            markDirty();
            refreshKeysUI?.Invoke();
        }
        public void keyShapes(List<string> ids) => keyBones(new List<int>(), ids);

        public double falloffWeight(double d)
        {
            double R = S.falloffR;
            if (d >= R) return 0;
            double u = 1 - d / R;
            return u * u * (3 - 2 * u);
        }

        public void spreadToNeighbors(int i, int f)
        {
            var t = D.tracks.Get(i);
            if (t == null || !t.keys.Any(k => k.f != f)) return;
            var b = M.bones[i];
            var oldQ = new Q();
            var oldP = b.position.Clone();
            bool hadPos = evalTrack(t, M.restQ[i], f, oldQ, oldP, LowerOf(i));
            var dq = b.quaternion.Clone().Multiply(oldQ.Invert());
            var dp = hadPos ? b.position.Clone().Sub(oldP) : null;
            if (1 - Math.Abs(dq.w) < 1e-10 && (dp == null || dp.LengthSq() < 1e-14)) return;
            var I = new Q();
            int last = D.frameCount;
            foreach (var k in t.keys)
            {
                if (k.f == f || k.f < 0 || k.f > last) continue;
                double d = Math.Abs(k.f - f);
                if (D.loop) d = Math.Min(d, last - d);
                double w = falloffWeight(d);
                if (w <= 0) continue;
                k.q = I.Clone().Slerp(dq, w).Multiply(k.q).Normalize();
                if (dp != null && k.p != null) k.p = k.p.Clone().AddScaledVector(dp, w);
            }
        }

        public LView LowerOf(int i) => M.lowerView != null && M.lowerView.TryGetValue(i, out var v) ? v : null;

        public KeyList effectiveKeys(List<Key> keys, Func<Key, double, int, Key> copy)
        {
            int last = D.frameCount;
            var ks = new KeyList(keys.Where(k => k.f >= 0 && k.f <= last).Select(k => copy(k, k.f, D.interp.TryGet((int)k.f, out int m) ? m : 0)));
            if (D.loop && ks.Count >= 2) return loopKeys(ks, copy, last);
            if (ks.Count > 0)
            {
                if (ks[0].f > 0) ks.Insert(0, copy(ks[0], 0, 2));
                if (ks[ks.Count - 1].f < last) ks.Add(copy(ks[ks.Count - 1], last, 0));
            }
            return ks;
        }

        public static KeyList loopKeys(KeyList ks, Func<Key, double, int, Key> copy, int last)
        {
            bool both = ks[0].f == 0 && ks[ks.Count - 1].f == last;
            var bse = both ? ks.Take(ks.Count - 1).ToList() : ks.ToList();
            int m = bse.Count;
            Key lap(int j)
            {
                int q = (int)Math.Floor(j / (double)m);
                var k = bse[j - q * m];
                var o = copy(k, k.f + q * last, k.mode);
                o.lap = q;
                return o;
            }
            var outK = new KeyList();
            outK.Add(lap(-2)); outK.Add(lap(-1));
            outK.AddRange(ks);
            if (!both) outK.Add(lap(m));
            outK.Add(lap(m + 1));
            if (both) { outK.lapFrom = 2; outK.lapTo = 2 + ks.Count - 1; }
            return outK;
        }

        public static double[] shiftLaps(KeyList ks, double[] y)
        {
            if (ks.lapFrom == null) return y;
            double d = y[ks.lapTo.Value] - y[ks.lapFrom.Value];
            for (int i = 0; i < ks.Count; i++) if (ks[i].lap != 0) y[i] += ks[i].lap * d;
            return y;
        }

        public int startInterp()
        {
            if (!D.loop) return 2;
            var frames = allKeyFrames();
            return frames.Count > 0 && D.interp.TryGet(frames[frames.Count - 1], out int m) && m == 2 ? 2 : 1;
        }

        public static double[] autoTangents(KeyList ks, double[] y)
        {
            int n = ks.Count;
            var m = new double[n];
            for (int j = 1; j < n - 1; j++)
            {
                double a = y[j] - y[j - 1], b = y[j + 1] - y[j];
                if (a * b <= 0) continue;
                double dt = ks[j + 1].f - ks[j - 1].f;
                double s = (y[j + 1] - y[j - 1]) / dt;
                m[j] = Math.Sign(s) * Math.Min(Math.Abs(s), 4 * Math.Min(Math.Abs(a), Math.Abs(b)) / dt);
            }
            return m;
        }

        public static double[] rotVecOf(Q q, Q rest)
        {
            var d = q.Clone().Multiply(rest.Clone().Invert());
            if (d.w < 0) d.Set(-d.x, -d.y, -d.z, -d.w);
            double s = MathU.Hypot(d.x, d.y, d.z);
            if (s < 1e-12) return new double[] { 0, 0, 0 };
            double k = 2 * Math.Atan2(s, d.w) / s;
            return new[] { d.x * k, d.y * k, d.z * k };
        }
        public static Q quatOfRotVec(double x, double y, double z, Q rest, Q outQ)
        {
            double a = MathU.Hypot(x, y, z);
            if (a < 1e-12) return outQ.Copy(rest);
            double k = Math.Sin(a / 2) / a;
            return outQ.Set(x * k, y * k, z * k, Math.Cos(a / 2)).Multiply(rest).Normalize();
        }

        static Key CopyQP(Key k, double f, int mode) => new Key { f = f, q = k.q.Clone(), p = k.p?.Clone(), mode = mode };
        static Key CopyV(Key k, double f, int mode) => new Key { f = f, v = k.v, mode = mode };

        public TrackCache prepTrack(Track t, Q rest, LView lower)
        {
            if (t.ver == docVer) return t.cache;
            var ks = effectiveKeys(t.keys, CopyQP);
            var rv = new List<double[]>();
            if (lower != null)
            {
                foreach (var k in ks) { var r = lowerAngles(lower, k.q.Clone().Multiply(rest.Clone().Invert())); rv.Add(new[] { r.rho, r.theta, r.b }); }
                for (int i = 1; i < rv.Count; i++)
                    foreach (int c in new[] { 0, 2 })
                    {
                        while (rv[i][c] - rv[i - 1][c] > Math.PI) rv[i][c] -= 2 * Math.PI;
                        while (rv[i][c] - rv[i - 1][c] < -Math.PI) rv[i][c] += 2 * Math.PI;
                    }
            }
            else
            {
                foreach (var k in ks) rv.Add(rotVecOf(k.q, rest));
                for (int i = 1; i < rv.Count; i++)
                {
                    double a = MathU.Hypot(rv[i]);
                    if (a < 1e-9) continue;
                    var alt = rv[i].Select(v => v * (1 - 2 * Math.PI / a)).ToArray();
                    double d0 = 0, d1 = 0;
                    for (int c = 0; c < 3; c++) { d0 += Math.Pow(rv[i][c] - rv[i - 1][c], 2); }
                    for (int c = 0; c < 3; c++) { d1 += Math.Pow(alt[c] - rv[i - 1][c], 2); }
                    if (d1 < d0) rv[i] = alt;
                }
            }
            var vals = new List<double[]>();
            var tans = new List<double[]>();
            for (int c = 0; c < 6; c++)
            {
                var y = new double[ks.Count];
                for (int i = 0; i < ks.Count; i++) y[i] = c < 3 ? rv[i][c] : (ks[i].p != null ? ks[i].p[c - 3] : 0);
                y = shiftLaps(ks, y);
                vals.Add(y);
                tans.Add(autoTangents(ks, y));
            }
            t.cache = new TrackCache { ks = ks, vals = vals, tans = tans, rest = rest };
            t.ver = docVer;
            return t.cache;
        }

        public static int segmentAt(KeyList ks, double f)
        {
            int n = ks.Count;
            if (f <= ks[0].f) return -1;
            if (f >= ks[n - 1].f) return n - 1;
            int i = 0;
            while (i < n - 2 && ks[i + 1].f <= f) i++;
            return i;
        }
        public static double hermite(double u, double dt, double y0, double m0, double y1, double m1)
        {
            double u2 = u * u, u3 = u2 * u;
            return (2 * u3 - 3 * u2 + 1) * y0 + (u3 - 2 * u2 + u) * dt * m0 + (-2 * u3 + 3 * u2) * y1 + (u3 - u2) * dt * m1;
        }

        public bool evalTrack(Track t, Q rest, double f, Q outQ, V3 outP, LView lower)
        {
            var c0 = prepTrack(t, rest, lower);
            var ks = c0.ks; var vals = c0.vals; var tans = c0.tans;
            int n = ks.Count;
            if (n == 0) return false;
            int i = segmentAt(ks, f);
            if (i < 0 || i >= n - 1)
            {
                var k = ks[Math.Max(0, i)];
                outQ.Copy(k.q);
                if (k.p != null && outP != null) outP.Copy(k.p);
                return k.p != null;
            }
            Key k0 = ks[i], k1 = ks[i + 1];
            double dt = k1.f - k0.f, u = (f - k0.f) / dt;
            if (k0.mode == 2)
            {
                outQ.Copy(k0.q);
                if (k0.p != null && outP != null) outP.Copy(k0.p);
                return k0.p != null;
            }
            Func<int, double> e;
            if (k0.mode == 1) e = c => vals[c][i] + (vals[c][i + 1] - vals[c][i]) * u;
            else e = c => hermite(u, dt, vals[c][i], tans[c][i], vals[c][i + 1], tans[c][i + 1]);
            if (lower != null) lowerQuat(lower, e(0), e(1), e(2), rest, outQ);
            else quatOfRotVec(e(0), e(1), e(2), rest, outQ);
            if (k0.p != null && outP != null) outP.Set(e(3), e(4), e(5));
            return k0.p != null;
        }

        // ---------- シェイプキー（値は Unity と同じ 0〜100） ----------

        public Track shapeTrack(string id)
        {
            var t = D.shapes.Get(id);
            if (t == null) { t = new Track(); D.shapes.Set(id, t); }
            return t;
        }
        public double shapeValue(string id) => M.shapeById.TryGetValue(id, out var s) ? s.mesh.morphTargetInfluences[s.idx] * 100 : 0;
        public void setShapeValue(string id, double v) { if (M.shapeById.TryGetValue(id, out var s)) s.mesh.morphTargetInfluences[s.idx] = clamp(v, -100, 200) / 100; }
        public TrackCache prepShape(Track t)
        {
            if (t.ver == docVer) return t.cache;
            var ks = effectiveKeys(t.keys, CopyV);
            var y = shiftLaps(ks, ks.Select(k => k.v).ToArray());
            t.cache = new TrackCache { ks = ks, y = y, m = autoTangents(ks, y) };
            t.ver = docVer;
            return t.cache;
        }
        public double evalShape(Track t, double f)
        {
            var c = prepShape(t);
            var ks = c.ks; var y = c.y; var m = c.m;
            int n = ks.Count;
            if (n == 0) return 0;
            int i = segmentAt(ks, f);
            if (i < 0 || i >= n - 1) return ks[Math.Max(0, i)].v;
            Key k0 = ks[i], k1 = ks[i + 1];
            double dt = k1.f - k0.f, u = (f - k0.f) / dt;
            if (k0.mode == 2) return k0.v;
            if (k0.mode == 1) return k0.v + (k1.v - k0.v) * u;
            return hermite(u, dt, y[i], m[i], y[i + 1], m[i + 1]);
        }

        public void poseAt(double f, bool breath = false)
        {
            for (int i = 0; i < M.bones.Count; i++)
            {
                var b = M.bones[i];
                var t = D.tracks.Get(i);
                if (t != null && t.keys.Count > 0)
                {
                    if (!evalTrack(t, M.restQ[i], f, b.quaternion, b.position, LowerOf(i))) b.position.Copy(M.restP[i]);
                }
                else
                {
                    b.quaternion.Copy(M.restQ[i]);
                    b.position.Copy(M.restP[i]);
                }
            }
            foreach (var s in M.shapes)
            {
                var t = D.shapes.Get(s.id);
                double v = t != null && t.keys.Count > 0 ? evalShape(t, f) : (M.shapeBase != null && M.shapeBase.TryGetValue(s.id, out double bv) ? bv : 0);
                s.mesh.morphTargetInfluences[s.idx] = v / 100;
            }
            M.root.UpdateMatrixWorld(true);
            if (breath) applyBreath(f);
            if (breath && !NAT_building && natOn()) natApplyAt(natData(), f);
        }

        public void applyRest()
        {
            for (int i = 0; i < M.bones.Count; i++) { M.bones[i].quaternion.Copy(M.restQ[i]); M.bones[i].position.Copy(M.restP[i]); }
            M.root.UpdateMatrixWorld(true);
        }

        public PoseSave savePose() => new PoseSave
        {
            bones = M.bones.Select(b => (b.quaternion.Clone(), b.position.Clone())).ToList(),
            shapes = M.shapes.Select(x => x.mesh.morphTargetInfluences[x.idx]).ToArray(),
        };
        public void restorePose(PoseSave s)
        {
            for (int i = 0; i < M.bones.Count; i++) { M.bones[i].quaternion.Copy(s.bones[i].q); M.bones[i].position.Copy(s.bones[i].p); }
            if (s.shapes != null) for (int k = 0; k < M.shapes.Count; k++) M.shapes[k].mesh.morphTargetInfluences[M.shapes[k].idx] = s.shapes[k];
            M.root.UpdateMatrixWorld(true);
        }

        public void goFrame(double f)
        {
            S.frame = (int)clamp(MathU.Round(f), 0, D.frameCount);
            if (M == null) { refreshKeysUI?.Invoke(); return; }
            poseAt(S.frame);
            S.edited.Clear();
            S.shapeEdited.Clear();
            syncLimbs();
            updateOnion?.Invoke();
            refreshKeysUI?.Invoke();
        }

        public List<int> allKeyFrames()
        {
            var set = new HashSet<int>();
            foreach (var t in D.tracks.Values) foreach (var k in t.keys) set.Add((int)k.f);
            foreach (var t in D.shapes.Values) foreach (var k in t.keys) set.Add((int)k.f);
            var l = set.ToList();
            l.Sort();
            return l;
        }
        public bool hasKeys() => D.tracks.Values.Concat(D.shapes.Values).Any(t => t.keys.Count > 0);

        public V3 hipsDelta() => wp(M.bones[M.hips]).Sub(M.restWP[M.hips]);

        // ================================================================
        //  取り消し
        // ================================================================

        public readonly List<Snapshot> undoStack = new List<Snapshot>(), redoStack = new List<Snapshot>();
        public Snapshot snapshot() => new Snapshot
        {
            name = D.name, fps = D.fps, frameCount = D.frameCount, loop = D.loop,
            tracks = D.tracks.Select(kv => (kv.Key, kv.Value.keys.Select(k => k.CloneQP()).ToList())).ToList(),
            shapes = D.shapes.Select(kv => (kv.Key, kv.Value.keys.Select(k => new Key { f = k.f, v = k.v }).ToList())).ToList(),
            interp = D.interp.ToList(),
            pose = M != null ? savePose() : null, edited = S.edited.ToList(), shapeEdited = S.shapeEdited.ToList(), frame = S.frame,
        };
        public void restoreSnapshot(Snapshot s)
        {
            D.name = s.name; D.fps = s.fps; D.frameCount = s.frameCount; D.loop = s.loop;
            D.tracks = new OMap<int, Track>();
            foreach (var (i, keys) in s.tracks) D.tracks.Set(i, new Track { keys = keys.Select(k => k.CloneQP()).ToList() });
            D.shapes = new OMap<string, Track>();
            foreach (var (id, keys) in s.shapes) D.shapes.Set(id, new Track { keys = keys.Select(k => new Key { f = k.f, v = k.v }).ToList() });
            D.interp = new OMap<int, int>();
            foreach (var kv in s.interp) D.interp.Set(kv.Key, kv.Value);
            docVer++;
            S.frame = s.frame;
            if (M != null && s.pose != null) restorePose(s.pose);
            S.edited = new OSet<int>(s.edited);
            S.shapeEdited = new OSet<string>(s.shapeEdited);
            syncLimbs();
            updateOnion?.Invoke();
            refreshAll?.Invoke();
        }
        public void pushUndo()
        {
            undoStack.Add(snapshot());
            if (undoStack.Count > 200) undoStack.RemoveAt(0);
            redoStack.Clear();
        }
        public void undo()
        {
            if (undoStack.Count == 0) return;
            redoStack.Add(snapshot());
            var s = undoStack[undoStack.Count - 1]; undoStack.RemoveAt(undoStack.Count - 1);
            restoreSnapshot(s);
            markDirty();
        }
        public void redo()
        {
            if (redoStack.Count == 0) return;
            undoStack.Add(snapshot());
            var s = redoStack[redoStack.Count - 1]; redoStack.RemoveAt(redoStack.Count - 1);
            restoreSnapshot(s);
            markDirty();
        }
    }
}
