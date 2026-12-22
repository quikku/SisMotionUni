using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MotionTool.Native
{
    public partial class MtPage
    {
        public const string PROJECT_FORMAT = "SisMotion";
        public Action clearTimelineSel;

        static List<object> Arr4(Q q) => MtJson.L(q.x, q.y, q.z, q.w);
        static List<object> Arr3(V3 v) => MtJson.L(v.x, v.y, v.z);
        static List<object> R6(double[] a) => MtJson.Nums(a.Select(r6));

        // ================================================================
        //  保存（.motion.json と同じ中身）
        // ================================================================

        public SortedSet<double> curveFrames(KeyList ks, SortedSet<double> frames)
        {
            int last = D.frameCount;
            for (int j = 0; j < ks.Count; j++)
            {
                var k = ks[j];
                if (k.f >= 0 && k.f <= last) frames.Add(k.f);
                if (j + 1 < ks.Count && k.mode != 2) for (double f = Math.Max(k.f + 1, 0); f < ks[j + 1].f && f <= last; f++) frames.Add(f);
            }
            return frames;
        }

        public JObj buildFile()
        {
            var saved = savePose();
            var tracked = D.tracks.Keys.Where(i => D.tracks.Get(i).keys.Count > 0).OrderBy(i => i).ToList();
            var real = new HashSet<int>(allKeyFrames());
            var frames = new SortedSet<double>(tracked.Count > 0 ? new double[] { 0, D.frameCount } : new double[0]);
            foreach (var i in tracked) curveFrames(prepTrack(D.tracks.Get(i), M.restQ[i], LowerOf(i)).ks, frames);
            var breathing = tracked.Count > 0 ? breathBones() : new List<int>();
            if (breathing.Count > 0) for (int f = 0; f <= D.frameCount; f++) frames.Add(f);
            var natural = tracked.Count > 0 ? natBones() : new List<int>();
            if (natural.Count > 0) for (int f = 0; f <= D.frameCount; f++) frames.Add(f);
            int startMode = startInterp();
            var written = tracked.Concat(breathing).Concat(natural).Distinct().OrderBy(i => i).Where(i => i != M.rootBone).ToList();
            if (tracked.Contains(M.rootBone) && !written.Contains(M.hips)) { written.Add(M.hips); written.Sort(); }
            var poses = new List<object>();
            foreach (var f in frames)
            {
                poseAt(f, true);
                var rot = new double[written.Count * 4];
                void put(int k)
                {
                    int i = written[k];
                    var d = M.fileRest != null ? wq(M.bones[i]).Multiply(M.fileRest[i].q.Clone().Invert()) : deltaOf(i);
                    rot[k * 4] = r6(d.x); rot[k * 4 + 1] = r6(d.y); rot[k * 4 + 2] = r6(d.z); rot[k * 4 + 3] = r6(d.w);
                }
                for (int k = 0; k < written.Count; k++) if (M.humanSet.Contains(written[k]) || written[k] == M.hips) put(k);
                var view = applyUnityView();
                for (int k = 0; k < written.Count; k++) if (!M.humanSet.Contains(written[k]) && written[k] != M.hips) put(k);
                restoreUnityView(view);
                var hp = hipsDelta();
                int fi = (int)f;
                int interp = real.Contains(fi) ? (D.interp.TryGet(fi, out int m) && m == 2 ? 2 : 1) : (f == 0 ? startMode : 1);
                var p = new JObj();
                p["frame"] = f; p["interp"] = (double)interp; p["key"] = real.Contains(fi) ? 1.0 : 0.0;
                p["rot"] = MtJson.Nums(rot); p["hipsPos"] = MtJson.L(r6(hp.x), r6(hp.y), r6(hp.z));
                poses.Add(p);
            }
            restorePose(saved);

            var shapeCurves = new List<object>();
            var shapeKeys = new List<object>();
            foreach (var kv in D.shapes)
            {
                var t = kv.Value;
                if (t.keys.Count == 0) continue;
                var sh = M.shapeById[kv.Key];
                var list = curveFrames(prepShape(t).ks, new SortedSet<double> { 0, D.frameCount }).ToList();
                var own = new HashSet<double>(t.keys.Select(k => k.f));
                var c = new JObj();
                c["path"] = sh.path; c["name"] = sh.name; c["frames"] = MtJson.Nums(list);
                c["values"] = MtJson.Nums(list.Select(f => r6(evalShape(t, f))));
                c["interp"] = MtJson.Nums(list.Select(f => (double)(own.Contains(f) ? (D.interp.TryGet((int)f, out int m) && m == 2 ? 2 : 1) : (f == 0 ? startMode : 1))));
                c["key"] = MtJson.Nums(list.Select(f => own.Contains(f) ? 1.0 : 0.0));
                shapeCurves.Add(c);
                var sk = new JObj();
                sk["mesh"] = sh.path; sk["name"] = sh.name;
                sk["keys"] = t.keys.Select(k => { var o = new JObj(); o["f"] = k.f; o["v"] = r6(k.v); return (object)o; }).ToList();
                shapeKeys.Add(sk);
            }

            var seen = new HashSet<string>();
            var restBones = new List<object>();
            var rest = new List<object>();
            for (int i = 0; i < M.names.Length; i++)
            {
                string n = M.names[i];
                if (seen.Contains(n) || i == M.rootBone) continue;
                seen.Add(n);
                restBones.Add(n);
                var rp = M.fileRest != null ? M.fileRest[i].p : M.restWP[i];
                rest.Add(r6(rp.x)); rest.Add(r6(rp.y)); rest.Add(r6(rp.z));
            }
            var o2 = new JObj();
            o2["format"] = "MotionToolWeb"; o2["version"] = 1.0; o2["model"] = M.name; o2["name"] = D.name;
            o2["fps"] = D.fps; o2["frameCount"] = (double)D.frameCount; o2["loop"] = D.loop;
            o2["restFrom"] = "three"; o2["restBones"] = restBones; o2["rest"] = rest; o2["hips"] = M.names[M.hips];
            o2["bones"] = written.Select(i => (object)M.names[i]).ToList();
            o2["poses"] = poses; o2["shapeCurves"] = shapeCurves;
            o2["human"] = M.human.Select(kv => (object)$"{kv.Key}:{M.names[kv.Value]}").ToList();
            if (M.unityInfo != null) foreach (var kv in M.unityInfo) if (MtJson.Truthy(kv.Value)) o2[kv.Key] = kv.Value;
            o2["tracks"] = tracked.Select(i =>
            {
                var tr = new JObj();
                tr["bone"] = M.names[i];
                tr["keys"] = D.tracks.Get(i).keys.Select(k =>
                {
                    var ko = new JObj();
                    ko["f"] = k.f; ko["q"] = R6(k.q.ToArray());
                    if (k.p != null) ko["p"] = R6(k.p.ToArray());
                    return (object)ko;
                }).ToList();
                return (object)tr;
            }).ToList();
            o2["shapes"] = shapeKeys;
            o2["interp"] = D.interp.Where(kv => real.Contains(kv.Key)).Select(kv => (object)MtJson.L((double)kv.Key, (double)kv.Value)).ToList();
            o2["breath"] = D.breath.Clone();
            o2["natural"] = D.natural.Clone();
            return o2;
        }

        /// <summary>saveToUnity の edit（buildFile から、Unity が .anim に書く物を除いた物）</summary>
        public static JObj editOf(JObj file)
        {
            var edit = file.Clone();
            foreach (var k in new[] { "poses", "shapeCurves", "restBones", "rest", "human", "axes", "twist", "unityRest", "zeroPose" }) edit.Remove(k);
            return edit;
        }

        public static string clipNameOf(string fileName) => Regex.Replace(Regex.Replace(fileName, "\\.json$", "", RegexOptions.IgnoreCase), "\\.motion$", "", RegexOptions.IgnoreCase);

        // ================================================================
        //  写し替え・プロジェクト（.sismotion）
        // ================================================================

        public const string RETARGET_ROOT = "Root";
        public sealed class Ref
        {
            public string kind;
            public Q[] Z, A;
            public M4[] PM;
            public V3[] WP;
            public double height;
            public OMap<string, int> byHuman;
            public Dictionary<int, string> humanOf;
        }

        public Ref retargetRef(bool useZero)
        {
            var saved = savePose();
            applyRest();
            var zero = useZero ? M.unityInfo?["zeroPose"] as List<object> : null;
            if (zero != null)
            {
                var list = zero.Cast<JObj>().Select(e => (i: M.byName.TryGetValue(e.Str("bone") ?? "", out int ii) ? ii : -1, q: MtJson.Doubles(e["q"])))
                    .Where(x => x.i >= 0).OrderBy(x => M.depth[x.i]).ToList();
                foreach (var (i, q) in list) setWorldQuat(M.bones[i], new Q().FromArray(q).Multiply(M.restWQ[i]));
            }
            M.root.UpdateMatrixWorld(true);
            MtNode parentOf(int i) => M.bones[i].parent;
            double hy = M.hips >= 0 && M.hips < M.restWP.Length ? M.restWP[M.hips].y : double.NaN;
            var r = new Ref
            {
                kind = zero != null ? "zero" : "rest",
                Z = M.bones.Select(b => wq(b)).ToArray(),
                A = M.bones.Select((b, i) => parentOf(i) != null ? wq(parentOf(i)) : new Q()).ToArray(),
                PM = M.bones.Select((b, i) => parentOf(i) != null ? parentOf(i).matrixWorld.Clone() : new M4()).ToArray(),
                WP = M.bones.Select(b => wp(b)).ToArray(),
                height = Math.Max(1e-3, MtJson.Truthy(hy) ? hy : M.size / 2),
                byHuman = new OMap<string, int>(),
            };
            foreach (var kv in M.human) r.byHuman.Set(kv.Key, kv.Value);
            if (M.rootBone >= 0) r.byHuman.Set(RETARGET_ROOT, M.rootBone);
            r.humanOf = new Dictionary<int, string>();
            foreach (var kv in r.byHuman) r.humanOf[kv.Value] = kv.Key;
            restorePose(saved);
            return r;
        }

        public static JObj toCanon(Ref r, int i, Key k)
        {
            var c = r.A[i].Clone().Multiply(k.q).Multiply(r.Z[i].Clone().Invert());
            var o = new JObj();
            o["f"] = k.f; o["q"] = Arr4(c);
            if (k.p != null) o["p"] = Arr3(k.p.Clone().ApplyMatrix4(r.PM[i]).Sub(r.WP[i]).DivideScalar(r.height));
            return o;
        }
        public Key fromCanon(Ref r, int i, JObj k)
        {
            var q = r.A[i].Clone().Invert().Multiply(new Q().FromArray(MtJson.Doubles(k["q"]))).Multiply(r.Z[i]).Normalize();
            V3 p = null;
            if (MtJson.Truthy(k["p"]) && hasPos(i)) p = new V3().FromArray(MtJson.Doubles(k["p"])).MultiplyScalar(r.height).Add(r.WP[i]).ApplyMatrix4(r.PM[i].Clone().Invert());
            return new Key { f = k.Num("f"), q = q, p = p };
        }

        public JObj docData()
        {
            var r = M != null ? retargetRef(false) : null;
            var rz = M?.unityInfo?["zeroPose"] != null ? retargetRef(true) : null;
            var o = new JObj();
            o["format"] = PROJECT_FORMAT; o["version"] = 1.0; o["model"] = M?.name; o["name"] = D.name;
            o["fps"] = D.fps; o["frameCount"] = (double)D.frameCount; o["loop"] = D.loop;
            o["breath"] = D.breath.Clone();
            var nat = natDefaults(); foreach (var kv in D.natural) nat[kv.Key] = MtJson.DeepClone(kv.Value);
            o["natural"] = nat;
            o["tracks"] = D.tracks.Where(kv => kv.Value.keys.Count > 0).Select(kv =>
            {
                int i = kv.Key; var t = kv.Value;
                var tr = new JObj();
                tr["bone"] = M.names[i];
                tr["keys"] = t.keys.Select(k => { var ko = new JObj(); ko["f"] = k.f; ko["q"] = Arr4(k.q); if (k.p != null) ko["p"] = Arr3(k.p); return (object)ko; }).ToList();
                if (r.humanOf.TryGetValue(i, out string hn))
                {
                    tr["human"] = hn;
                    tr["humanKeys"] = t.keys.Select(k => (object)toCanon(r, i, k)).ToList();
                    if (rz != null) tr["humanKeysZero"] = t.keys.Select(k => (object)toCanon(rz, i, k)).ToList();
                }
                return (object)tr;
            }).ToList();
            o["shapes"] = D.shapes.Where(kv => kv.Value.keys.Count > 0).Select(kv =>
            {
                var so = new JObj();
                so["id"] = kv.Key;
                so["keys"] = kv.Value.keys.Select(k => { var ko = new JObj(); ko["f"] = k.f; ko["v"] = k.v; return (object)ko; }).ToList();
                return (object)so;
            }).ToList();
            o["interp"] = D.interp.Select(kv => (object)MtJson.L((double)kv.Key, (double)kv.Value)).ToList();
            o["frame"] = (double)S.frame;
            return o;
        }

        public sealed class ReadResult { public Doc doc; public int missing; }

        public ReadResult readProject(JObj obj)
        {
            var tracks = new OMap<int, Track>();
            var shapes = new OMap<string, Track>();
            var interp = new OMap<int, int>();
            foreach (var e in obj.Arr("interp") ?? new List<object>())
                if (e is List<object> pr && pr.Count >= 2) interp.Set((int)MtJson.D(pr[0]), (int)MtJson.D(pr[1]));
            int missing = 0;
            var trs = (obj.Arr("tracks") ?? new List<object>()).Cast<JObj>().ToList();
            bool other = obj.Str("model") != M.name && trs.Any(t => MtJson.Truthy(t["human"]));
            bool zero = other && M.unityInfo?["zeroPose"] != null && trs.Any(t => MtJson.Truthy(t["humanKeysZero"]));
            var r = other ? retargetRef(zero) : null;
            var byHuman = new HashSet<JObj>();
            foreach (var t in trs)
            {
                if (r == null || !MtJson.Truthy(t["human"]) || !r.byHuman.TryGet(t.Str("human"), out int i)) continue;
                var keys = (zero ? t.Arr("humanKeysZero") : t.Arr("humanKeys")).Cast<JObj>().Select(k => fromCanon(r, i, k)).ToList();
                tracks.Set(i, new Track { keys = keys });
                byHuman.Add(t);
            }
            foreach (var t in trs)
            {
                if (byHuman.Contains(t)) continue;
                if (!M.byName.TryGetValue(t.Str("bone") ?? "", out int i) || tracks.Has(i)) { missing++; continue; }
                tracks.Set(i, new Track
                {
                    keys = t.Arr("keys").Cast<JObj>().Select(k => new Key
                    {
                        f = k.Num("f"), q = new Q().FromArray(MtJson.Doubles(k["q"])),
                        p = MtJson.Truthy(k["p"]) && hasPos(i) ? new V3().FromArray(MtJson.Doubles(k["p"])) : null,
                    }).ToList(),
                });
            }
            foreach (var so in obj.Arr("shapes") ?? new List<object>())
            {
                var sh = (JObj)so;
                if (!M.shapeById.ContainsKey(sh.Str("id") ?? "")) { missing++; continue; }
                shapes.Set(sh.Str("id"), new Track { keys = sh.Arr("keys").Cast<JObj>().Select(k => new Key { f = k.Num("f"), v = k.Num("v") }).ToList() });
            }
            var doc = new Doc
            {
                name = MtJson.Truthy(obj["name"]) ? obj.Str("name") : "NewMotion",
                fps = MtJson.Truthy(obj["fps"]) ? obj.Num("fps") : 30,
                frameCount = (int)Math.Max(1, MtJson.Truthy(obj["frameCount"]) ? obj.Num("frameCount") : 60),
                loop = !(obj["loop"] is bool lb && lb == false),
                tracks = tracks, shapes = shapes, interp = interp,
            };
            doc.breath = Doc.NewBreath();
            foreach (var kv in obj.Obj("breath") ?? new JObj()) doc.breath[kv.Key] = MtJson.DeepClone(kv.Value);
            doc.natural = natDefaults();
            foreach (var kv in obj.Obj("natural") ?? new JObj()) doc.natural[kv.Key] = MtJson.DeepClone(kv.Value);
            return new ReadResult { doc = doc, missing = missing };
        }

        public int applyProject(JObj obj)
        {
            if (second) switchActor();
            var rr = readProject(obj);
            var doc = rr.doc;
            D.name = doc.name; D.fps = doc.fps; D.frameCount = doc.frameCount; D.loop = doc.loop;
            D.breath = doc.breath; D.natural = doc.natural; D.interp = doc.interp;
            D.tracks.Clear();
            D.shapes.Clear();
            foreach (var kv in doc.tracks) D.tracks.Set(kv.Key, kv.Value);
            foreach (var kv in doc.shapes) D.shapes.Set(kv.Key, kv.Value);
            docVer++;
            if (obj.Obj("pair") != null) restorePair(obj.Obj("pair"));
            clearTimelineSel?.Invoke();
            TL.fit = true;
            goFrame(obj.Num("frame", 0));
            refreshAll?.Invoke();
            return rr.missing;
        }

        /// <summary>Unity が覚えていた編集用のデータ（または .anim から起こしたポーズ）を開く。確かめるのは呼ぶ側</summary>
        public void applyMotionJson(JObj obj, string fileName)
        {
            pushUndo();
            var notes = new List<string>();
            string model = obj.Str("model");
            if (MtJson.Truthy(model) && model != M.name) notes.Add($"モデルが違う（{model}）");
            applyHumanFromJson(obj);
            if (model == M.name && setUnityInfo(obj)) notes.Add("関節の軸はUnity");
            D.fps = MtJson.Truthy(obj["fps"]) ? obj.Num("fps") : 30;
            D.frameCount = (int)Math.Max(1, MtJson.Truthy(obj["frameCount"]) ? obj.Num("frameCount") : 60);
            D.loop = MtJson.Truthy(obj["loop"]);
            D.breath = Doc.NewBreath();
            foreach (var kv in obj.Obj("breath") ?? new JObj()) D.breath[kv.Key] = MtJson.DeepClone(kv.Value);
            D.natural = natDefaults();
            foreach (var kv in obj.Obj("natural") ?? new JObj()) D.natural[kv.Key] = MtJson.DeepClone(kv.Value);
            D.name = clipNameOf(fileName);
            D.tracks.Clear();
            D.shapes.Clear();
            D.interp.Clear();

            var trs = obj.Arr("tracks");
            bool usable = trs != null && trs.Count > 0 && trs.Cast<JObj>().All(t => M.byName.ContainsKey(t.Str("bone") ?? "")) && model == M.name;
            if (usable)
            {
                foreach (JObj t in trs)
                {
                    int i = M.byName[t.Str("bone")];
                    D.tracks.Set(i, new Track
                    {
                        keys = t.Arr("keys").Cast<JObj>().Select(k => new Key
                        {
                            f = k.Num("f"), q = new Q().FromArray(MtJson.Doubles(k["q"])),
                            p = MtJson.Truthy(k["p"]) && hasPos(i) ? new V3().FromArray(MtJson.Doubles(k["p"])) : null,
                        }).ToList(),
                    });
                }
                foreach (var e in obj.Arr("interp") ?? new List<object>())
                    if (e is List<object> pr && pr.Count >= 2) D.interp.Set((int)MtJson.D(pr[0]), (int)MtJson.D(pr[1]));
            }
            else if ((obj.Arr("poses")?.Count ?? 0) > 0)
            {
                var fit = fitRest(obj);
                if (!fit.ok) { undoStack.RemoveAt(undoStack.Count - 1); setStatus(fit.message, true); return; }
                notes.Add($"骨の位置の差 最大{MathU.Fixed(fit.error / M.size * 100, 2)}%");
                posesToTracks(obj, fit.scale);
            }
            int missingShapes = 0;
            var shs = obj.Arr("shapes");
            if (shs != null && shs.Count > 0 && model == M.name)
            {
                foreach (JObj sh in shs)
                {
                    string id = $"{sh.Str("mesh")}|{sh.Str("name")}";
                    if (M.shapeById.ContainsKey(id)) D.shapes.Set(id, new Track { keys = sh.Arr("keys").Cast<JObj>().Select(k => new Key { f = k.Num("f"), v = k.Num("v") }).ToList() });
                    else missingShapes++;
                }
            }
            else
            {
                foreach (JObj c in obj.Arr("shapeCurves") ?? new List<object>())
                {
                    string id = $"{c.Str("path")}|{c.Str("name")}";
                    if (!M.shapeById.ContainsKey(id)) { missingShapes++; continue; }
                    var keys = new List<Key>();
                    var frames = MtJson.Doubles(c["frames"]);
                    var key = MtJson.Doubles(c["key"]);
                    var values = MtJson.Doubles(c["values"]);
                    var interp = MtJson.Doubles(c["interp"]);
                    for (int k = 0; k < frames.Length; k++)
                    {
                        double f = frames[k];
                        if (key != null && key[k] == 0) continue;
                        keys.Add(new Key { f = f, v = values[k] });
                        double m = interp != null && k < interp.Length ? interp[k] : double.NaN;
                        if (MtJson.Truthy(m) && !D.interp.Has((int)f) && !(m == 1 && obj.Str("restFrom") != "unity")) D.interp.Set((int)f, (int)m);
                    }
                    D.shapes.Set(id, new Track { keys = keys });
                }
            }
            if (missingShapes > 0) notes.Add($"モデルに無いシェイプ{missingShapes}個");
            docVer++;
            S.dirty = false;
            clearTimelineSel?.Invoke();
            goFrame(0);
            refreshAll?.Invoke();
            setStatus($"開いた: {fileName}  キー{allKeyFrames().Count}個" + (notes.Count > 0 ? "  " + string.Join("、", notes) : ""), notes.Any(n => n.StartsWith("モデル")));
        }

        public (bool ok, double scale, double error, string message) fitRest(JObj obj)
        {
            if (!(obj["restBones"] is List<object> rb) || !(obj["rest"] is List<object>)) return (false, 1, 0, "jsonに元のポーズがありません");
            var rest = MtJson.Doubles(obj["rest"]);
            string hipsName = obj.Str("hips");
            int hj = hipsName == null ? -1 : rb.FindIndex(x => x as string == hipsName);
            int hi = hipsName != null && M.byName.TryGetValue(hipsName, out int h) ? h : -1;
            var oj = hj >= 0 ? new V3().FromArray(rest, hj * 3) : new V3();
            var oi = hi >= 0 ? M.restWP[hi] : new V3();
            var a = new List<V3>(); var b = new List<V3>();
            for (int k = 0; k < rb.Count; k++)
            {
                if (!(rb[k] is string n) || !M.byName.TryGetValue(n, out int i)) continue;
                a.Add(M.restWP[i].Clone().Sub(oi));
                b.Add(new V3().FromArray(rest, k * 3).Sub(oj));
            }
            if (a.Count < 3) return (false, 1, 0, "モデルと名前が合う骨がほとんどありません");
            double ab = 0, bb = 0;
            for (int k = 0; k < a.Count; k++) { ab += a[k].Dot(b[k]); bb += b[k].Dot(b[k]); }
            double scale = bb > 0 ? ab / bb : 1;
            double error = 0;
            for (int k = 0; k < a.Count; k++) error = Math.Max(error, b[k].Clone().MultiplyScalar(scale).DistanceTo(a[k]));
            if (!(scale > 0) || error > M.size * 0.02) return (false, scale, error, $"骨の位置がモデルと合いません（最大{MathU.Fixed(error / M.size * 100, 1)}%）");
            return (true, scale, error, null);
        }

        public void posesToTracks(JObj obj, double scale)
        {
            var bonesL = obj.Arr("bones") ?? new List<object>();
            var order = bonesL.Select((n, k) => (i: n is string s && M.byName.TryGetValue(s, out int ii) ? ii : -1, k)).Where(x => x.i >= 0).OrderBy(x => M.depth[x.i]).ToList();
            int hi = obj.Str("hips") != null && M.byName.TryGetValue(obj.Str("hips"), out int h) ? h : M.hips;
            var saved = savePose();
            var poses = (obj.Arr("poses") ?? new List<object>()).Cast<JObj>().Where(p => !(p["key"] is double kd && kd == 0)).ToList();
            foreach (var p in poses)
            {
                applyRest();
                var rot = MtJson.Doubles(p["rot"]);
                void place((int i, int k) x) => setWorldQuat(M.bones[x.i], new Q().FromArray(rot, x.k * 4).Multiply(M.restWQ[x.i]));
                void placeHips()
                {
                    var hp = MtJson.Doubles(p["hipsPos"]);
                    if (hp != null && hi >= 0) setWorldPos(M.bones[hi], M.restWP[hi].Clone().Add(new V3().FromArray(hp).MultiplyScalar(scale)));
                }
                if (M.generic)
                {
                    order.ForEach(place);
                    placeHips();
                }
                else
                {
                    order.Where(x => M.humanSet.Contains(x.i)).ToList().ForEach(place);
                    if (obj.Str("restFrom") == "unity") unityBonesToRaw();
                    placeHips();
                    var view = applyUnityView();
                    order.Where(x => !M.humanSet.Contains(x.i)).ToList().ForEach(place);
                    restoreUnityView(view);
                }
                var keyed = new OSet<int>(order.Select(x => x.i));
                if (hi >= 0) keyed.Add(hi);
                foreach (var i in keyed)
                {
                    var b = M.bones[i];
                    track(i).keys.Add(new Key { f = p.Num("frame"), q = b.quaternion.Clone(), p = i == M.hips ? b.position.Clone() : null });
                }
                double ip = p.Num("interp", double.NaN);
                if (MtJson.Truthy(ip) && !(ip == 1 && obj.Str("restFrom") != "unity")) D.interp.Set((int)p.Num("frame"), (int)ip);
            }
            foreach (var t in D.tracks.Values) t.keys = t.keys.OrderBy(k => k.f).ToList();
            restorePose(saved);
        }
    }
}
