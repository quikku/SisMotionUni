using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MotionTool.Native
{
    // index.html（071cf99）の計算の部分を、関数の名前もそのままで写したもの。
    // 向き・単位は three.js（FBX のまま、右手系）。Unity の Transform は触らない（表示のときだけ写す）。

    public sealed class Limb
    {
        public string key, label;
        public string[] parts;
        public bool arm, animal;
        public int a, b, c;
        public int? m;
        public V3 hingeInA;
        public MtNode target = new MtNode(), pole = new MtNode();
        public LView view;
        public Limb Clone() => (Limb)MemberwiseClone();
    }

    public sealed class LView
    {
        public V3 uA, uB, hB, lB, lC, mC;
        public double k1, k2;
        public Q r0;
        public V3 xl, z0;
        public double tauRest;
    }

    public sealed class Dof { public string kind; public V3 axis, hinge; }
    public sealed class LimitInfo { public V3 axis; public double? twist, swing; }

    public sealed class MeshEntry
    {
        public MtNode node;
        public double[] morphTargetInfluences;
        public List<string> shapeNames;
        public string path;
    }

    public sealed class Shape { public string id, path, name; public MeshEntry mesh; public int idx; }

    public sealed class Key
    {
        public double f;
        public Q q;
        public V3 p;
        public int mode;
        public int lap;
        public double v;
        public Key CloneQP() => new Key { f = f, q = q?.Clone(), p = p?.Clone() };
    }

    public sealed class KeyList : List<Key>
    {
        public int? lapFrom, lapTo;
        public KeyList() { }
        public KeyList(IEnumerable<Key> e) : base(e) { }
    }

    public sealed class TrackCache { public KeyList ks; public List<double[]> vals, tans; public Q rest; public double[] y, m; }
    public sealed class Track { public List<Key> keys = new List<Key>(); public int ver = -1; public TrackCache cache; }

    /// <summary>JS の Map と同じく、入れた順を持つ辞書。</summary>
    public sealed class OMap<TK, TV> : IEnumerable<KeyValuePair<TK, TV>>
    {
        readonly List<TK> order = new List<TK>();
        readonly Dictionary<TK, TV> map = new Dictionary<TK, TV>();
        public int Count => order.Count;
        public bool Has(TK k) => map.ContainsKey(k);
        public TV Get(TK k) => map.TryGetValue(k, out var v) ? v : default;
        public bool TryGet(TK k, out TV v) => map.TryGetValue(k, out v);
        public void Set(TK k, TV v) { if (!map.ContainsKey(k)) order.Add(k); map[k] = v; }
        public bool Delete(TK k) { if (!map.Remove(k)) return false; order.Remove(k); return true; }
        public void Clear() { order.Clear(); map.Clear(); }
        public IEnumerable<TK> Keys => order.ToArray();
        public IEnumerable<TV> Values { get { foreach (var k in order.ToArray()) yield return map[k]; } }
        public IEnumerator<KeyValuePair<TK, TV>> GetEnumerator() { foreach (var k in order.ToArray()) yield return new KeyValuePair<TK, TV>(k, map[k]); }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    /// <summary>JS の Set と同じく、入れた順を持つ集合。</summary>
    public sealed class OSet<T> : IEnumerable<T>
    {
        readonly List<T> order = new List<T>();
        readonly HashSet<T> set = new HashSet<T>();
        public OSet() { }
        public OSet(IEnumerable<T> e) { foreach (var x in e) Add(x); }
        public int Count => order.Count;
        public bool Has(T x) => set.Contains(x);
        public void Add(T x) { if (set.Add(x)) order.Add(x); }
        public bool Delete(T x) { if (!set.Remove(x)) return false; order.Remove(x); return true; }
        public void Clear() { order.Clear(); set.Clear(); }
        public IEnumerator<T> GetEnumerator() => ((IEnumerable<T>)order.ToArray()).GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public sealed class Model
    {
        public MtNode root;
        public string name;
        public bool generic;
        public List<MtNode> bones;
        public Dictionary<MtNode, int> index;
        public string[] names;
        public Dictionary<string, int> byName;
        public int[] parent, depth;
        public List<int>[] children;
        public List<MeshEntry> meshes;
        public int rootBone;
        public List<Shape> shapes;
        public Dictionary<string, Shape> shapeById;
        public Dictionary<string, int> shapeIndex;
        public Q[] restQ, restWQ;
        public V3[] restP, restWP;
        public OMap<string, int> human = new OMap<string, int>();
        public string humanFrom = "";
        public HashSet<int> humanSet = new HashSet<int>();
        public int hips = -1;
        public List<Limb> limbs = new List<Limb>();
        public double size = 1;
        public JObj muscleInfo;
        public Dictionary<int, List<V3>> unityAxes;
        public JObj unityInfo;
        public Dictionary<int, V3> playOffsets;
        public Dictionary<int, Dof> dof, dofWorld;
        public Dictionary<int, LView> lowerView;
        public OMap<int, Q> restOffset;
        public List<int> headChain, spineChain;
        public int? animalHead;
        public int[] partner;
        public Dictionary<int, LimitInfo> limitMap;
        public (V3 p, Q q)[] fileRest;
        public Dictionary<string, double> shapeBase;
        public object handRig;
        public int? H(string n) => human.TryGet(n, out int v) ? v : (int?)null;
    }

    public sealed class Doc
    {
        public string name = "NewMotion";
        public double fps = 30;
        public int frameCount = 60;
        public bool loop = true;
        public OMap<int, Track> tracks = new OMap<int, Track>();
        public OMap<string, Track> shapes = new OMap<string, Track>();
        public OMap<int, int> interp = new OMap<int, int>();
        public JObj breath = NewBreath();
        public JObj natural = MtPage.natDefaults();
        public static JObj NewBreath() { var o = new JObj(); o["on"] = false; o["period"] = 4.0; o["amp"] = 100.0; return o; }
    }

    public sealed class Sel
    {
        public string kind; // bone / ik / pole / head / hips / look
        public int i = -1;
        public int limb = -1;
        public Sel Clone() => (Sel)MemberwiseClone();
    }

    public sealed class IkOpt { public bool show, pin; }

    public sealed class State
    {
        public int frame;
        public bool playing;
        public double playT;
        public Sel sel;
        public OSet<int> edited = new OSet<int>();
        public OSet<string> shapeEdited = new OSet<string>();
        public string shapeSel;
        public string tab = "bones";
        public bool autoKey = true, ik = true, falloff = false;
        public double falloffR = 10;
        public string space = "local", mode = "rotate", boneView = "human";
        public bool onion = false, unityView = true, dirty = false;
        public bool limits = true, pinOn = true, sym = false;
        public Dictionary<string, IkOpt> ikOpt = new Dictionary<string, IkOpt>();
        public bool booting;
    }

    public partial class MtPage
    {
        public Model M;
        public Doc D = new Doc();
        public State S = new State();
        public int docVer;
        public MtNode ownWrap = MtNode.Group();
        public MtNode scene = MtNode.Group();
        /// <summary>試験的な機能（設定の画面で入れる）。この版では切ったまま</summary>
        public bool EXPERIMENTAL = false;
        /// <summary>ギズモをドラッグしている（ウィンドウ側が入れる）</summary>
        public bool gizmoDragging;
        public Action onDirty, onStatus;
        public string status = "";
        public bool statusErr;

        public MtPage()
        {
            scene.Add(ownWrap);
            foreach (var k in IK_KINDS)
            {
                bool limb = k[0].Contains("Hand") || k[0].Contains("Foot");
                S.ikOpt[k[0]] = new IkOpt { show = limb, pin = limb };
            }
            scene.Add(HEADIK_target);
            scene.Add(HIPSIK_target);
            scene.Add(LOOK_target);
        }

        // ---------- 小物 ----------
        public static Q wq(MtNode o) => o.GetWorldQuaternion(new Q());
        public static V3 wp(MtNode o) => o.GetWorldPosition(new V3());
        public static void setWorldQuat(MtNode o, Q q)
        {
            var pq = o.parent != null ? wq(o.parent) : new Q();
            o.quaternion.Copy(pq.Invert().Multiply(q)).Normalize();
            o.UpdateMatrixWorld(true);
        }
        public static void setWorldPos(MtNode o, V3 p)
        {
            o.parent.UpdateWorldMatrix(true, false);
            o.position.Copy(p.Clone().ApplyMatrix4(o.parent.matrixWorld.Clone().Invert()));
            o.UpdateMatrixWorld(true);
        }
        public static Q mirrorQ(Q q) => new Q(q.x, -q.y, -q.z, q.w);
        public static V3 mirrorV(V3 v) => new V3(-v.x, v.y, v.z);
        public static double clamp(double v, double a, double b) => Math.Max(a, Math.Min(b, v));
        public static double r6(double v) => MathU.Round(v * 1e6) / 1e6;
        public static Q axisAngleQ(V3 axis, double angle) => new Q().SetFromAxisAngle(axis, angle);
        public static Q quatOf(double[] a) => new Q(a[0], a[1], a[2], a[3]);
        public static V3 vecOf(double[] a) => new V3(a[0], a[1], a[2]);

        public void setStatus(string text, bool err = false) { status = text ?? ""; statusErr = err; onStatus?.Invoke(); }
        public void markDirty() { S.dirty = true; onDirty?.Invoke(); }

        // ================================================================
        //  モデル
        // ================================================================

        public const string ROOT_NAME = "ルート";
        public bool hasPos(int i) => i == M.hips || i == M.rootBone;

        /// <summary>parseModelFiles の、FBX を読んだあと（軸の回転と applyBodyBones）。fileRest を返す</summary>
        public static Dictionary<string, (V3 p, Q q)> prepareGroup(MtNode group, byte[] fbx, JObj body)
        {
            group.quaternion.SetFromRotationMatrix(FbxReader.AxisConversion(FbxReader.ReadAxes(fbx)));
            return applyBodyBones(group, body);
        }

        public static Dictionary<string, (V3 p, Q q)> applyBodyBones(MtNode group, JObj body)
        {
            var byName = new Dictionary<string, MtNode>();
            group.Traverse(o => { string n = o.NameOr; if (o.isBone && !byName.ContainsKey(n)) byName[n] = o; });
            foreach (var ro in body?.Arr("fbxRest") ?? new List<object>())
            {
                if (!(ro is JObj r)) continue;
                var rot = MtJson.Doubles(r["rot"]);
                if (!byName.TryGetValue(r.Str("name") ?? "", out var o) || rot == null || rot.Length != 4) continue;
                var q = mirrorQ(new Q(rot[0], rot[1], rot[2], rot[3]));
                if (o.quaternion.AngleTo(q) > 0.1 * Math.PI / 180) o.quaternion.Copy(q);
            }
            var bones = body?.Arr("bones");
            if (bones == null || bones.Count == 0) return null;
            group.UpdateMatrixWorld(true);
            var before = new Dictionary<string, (V3 p, Q q)>();
            foreach (var kv in byName) before[kv.Key] = (wp(kv.Value), wq(kv.Value));
            foreach (var bo in bones)
            {
                if (!(bo is JObj b)) continue;
                if (!byName.TryGetValue(b.Str("name") ?? "", out var o)) continue;
                var sc = MtJson.Doubles(b["scale"]);
                if (sc != null && sc.Length == 3) o.scale.Multiply(new V3(sc[0], sc[1], sc[2]));
                var mv = MtJson.Doubles(b["move"]);
                if (mv != null && mv.Length == 3)
                {
                    var fp = MtJson.Doubles(b["fbxPos"]);
                    double rf = MathU.Hypot(fp);
                    o.position.Add(mirrorV(new V3(mv[0], mv[1], mv[2])).MultiplyScalar(rf > 1e-9 ? o.position.Length() / rf : 1));
                }
                var tn = MtJson.Doubles(b["turn"]);
                if (tn != null && tn.Length == 4) o.quaternion.Multiply(mirrorQ(new Q(tn[0], tn[1], tn[2], tn[3])));
            }
            group.UpdateMatrixWorld(true);
            return before;
        }

        /// <summary>loadModelFiles: setModel ＋ fileRest ＋ applyBodyShapes</summary>
        public void loadModel(FbxScene.Result r, string name, JObj info, byte[] fbx, JObj body)
        {
            var fileRest = prepareGroup(r.group, fbx, body);
            setModel(r.group, name, info, r.meshes);
            if (M != null && fileRest != null)
                M.fileRest = M.names.Select((n, i) => fileRest.TryGetValue(n, out var v) ? v : (M.restWP[i], M.restWQ[i])).ToArray();
            applyBodyShapes(body);
        }

        public void applyBodyShapes(JObj body, bool quiet = false)
        {
            if (M == null) return;
            M.shapeBase = new Dictionary<string, double>();
            foreach (var so in body?.Arr("shapes") ?? new List<object>())
            {
                if (!(so is JObj s)) continue;
                string id = $"{s.Str("path")}|{s.Str("name")}";
                if (M.shapeById.ContainsKey(id)) M.shapeBase[id] = s.Num("value", 0);
            }
            if (M.shapeBase.Count > 0 && !quiet) goFrame(S.frame);
        }

        bool isBone(MtNode o) => o.isBone && !(o.parent != null && o.parent.isBone && o.parent.ID == o.ID);

        public void setModel(MtNode group, string name, JObj info, List<FbxScene.MeshInfo> meshInfos, MtNode into = null)
        {
            OMap<string, Track> oldNames = null;
            if (M != null && D.tracks.Count > 0)
            {
                oldNames = new OMap<string, Track>();
                foreach (var kv in D.tracks) oldNames.Set(M.names[kv.Key], kv.Value);
            }
            if (M != null)
            {
                M.root.parent?.Remove(M.root);
                foreach (var L in M.limbs) { scene.Remove(L.target); scene.Remove(L.pole); }
            }
            (into ?? ownWrap).Add(group);
            group.UpdateMatrixWorld(true);

            var ownInfo = info != null && info.Str("model") == name ? info : null;
            bool generic = ownInfo?.Str("rig") == "Generic";
            var rootNode = MtNode.Group();
            {
                var list = new List<MtNode>();
                group.Traverse(o => { if (isBone(o)) list.Add(o); });
                var hipsObj = findHipsObject(list, ownInfo);
                if (hipsObj != null) { hipsObj.parent.Add(rootNode); rootNode.Add(hipsObj); }
            }
            var bones = new List<MtNode>();
            group.Traverse(o => { if (isBone(o) || o == rootNode) bones.Add(o); });
            var index = new Dictionary<MtNode, int>();
            for (int i = 0; i < bones.Count; i++) index[bones[i]] = i;
            var names = bones.Select(b => b == rootNode ? "" : (!string.IsNullOrEmpty(b.originalName) ? b.originalName : b.name)).ToArray();
            if (index.TryGetValue(rootNode, out int ri)) names[ri] = names.Contains(ROOT_NAME) ? ROOT_NAME + "*" : ROOT_NAME;
            var byName = new Dictionary<string, int>();
            for (int i = 0; i < names.Length; i++) if (!byName.ContainsKey(names[i])) byName[names[i]] = i;
            var parent = bones.Select(b => { for (var p = b.parent; p != null; p = p.parent) if (index.TryGetValue(p, out int pi)) return pi; return -1; }).ToArray();
            var depth = new int[bones.Count];
            for (int i = 0; i < bones.Count; i++) depth[i] = parent[i] >= 0 ? depth[parent[i]] + 1 : 0;
            var children = bones.Select(_ => new List<int>()).ToArray();
            for (int i = 0; i < parent.Length; i++) if (parent[i] >= 0) children[parent[i]].Add(i);

            var meshes = new List<MeshEntry>();
            var infoOf = new Dictionary<MtNode, FbxScene.MeshInfo>();
            foreach (var mi in meshInfos ?? new List<FbxScene.MeshInfo>()) infoOf[mi.node] = mi;
            group.Traverse(o =>
            {
                if (!o.isMesh) return;
                var path = new List<string>();
                for (var x = o; x != null && x != group; x = x.parent) path.Insert(0, x.originalName ?? x.name);
                infoOf.TryGetValue(o, out var mi);
                var me = new MeshEntry { node = o, shapeNames = mi?.shapes, path = string.Join("/", path) };
                if (me.shapeNames != null) me.morphTargetInfluences = new double[me.shapeNames.Count];
                meshes.Add(me);
            });
            var shapes = new List<Shape>();
            foreach (var m in meshes)
            {
                if (m.shapeNames == null) continue;
                // morphTargetDictionary: 名前 → 番号（同じ名前は後の番号。キーの位置は最初の物）、番号の順に並べる
                var dict = new OMap<string, int>();
                for (int k = 0; k < m.shapeNames.Count; k++) { string n = m.shapeNames[k]; if (string.IsNullOrEmpty(n)) n = k.ToString(); dict.Set(n, k); }
                foreach (var kv in dict.OrderBy(x => x.Value))
                    shapes.Add(new Shape { id = $"{m.path}|{kv.Key}", mesh = m, path = m.path, name = kv.Key, idx = kv.Value });
            }

            M = new Model
            {
                root = group, name = name, generic = generic, bones = bones, index = index, names = names, byName = byName,
                parent = parent, depth = depth, children = children, meshes = meshes, rootBone = index.TryGetValue(rootNode, out int rb) ? rb : -1,
                shapes = shapes,
                restQ = bones.Select(b => b.quaternion.Clone()).ToArray(),
                restP = bones.Select(b => b.position.Clone()).ToArray(),
                restWQ = bones.Select(b => wq(b)).ToArray(),
                restWP = bones.Select(b => wp(b)).ToArray(),
            };
            M.shapeById = new Dictionary<string, Shape>();
            M.shapeIndex = new Dictionary<string, int>();
            for (int k = 0; k < shapes.Count; k++) { M.shapeById[shapes[k].id] = shapes[k]; M.shapeIndex[shapes[k].id] = k; }
            double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
            foreach (var p in M.restWP) { minY = Math.Min(minY, p.y); maxY = Math.Max(maxY, p.y); }
            M.size = Math.Max(1e-3, maxY - minY) * 1.1;

            setHuman(generic ? new OMap<string, int>() : guessHuman());
            M.humanFrom = "名前から推測";
            if (ownInfo != null && !generic) applyHumanFromJson(ownInfo);
            M.muscleInfo = (ownInfo?.Obj("muscle")?.Arr("bones")?.Count ?? 0) > 0 ? ownInfo : null;
            string axesFrom = generic ? "" : ownInfo != null && setUnityInfo(ownInfo) ? "Unity" : "";

            D.tracks.Clear();
            if (oldNames != null) foreach (var kv in oldNames) if (byName.TryGetValue(kv.Key, out int ni)) D.tracks.Set(ni, kv.Value);
            foreach (var id in D.shapes.Keys.ToList()) if (!M.shapeById.ContainsKey(id)) D.shapes.Delete(id);
            docVer++;
            if (into != null) return;
            S.shapeSel = null;
            // 画面があるとき（InitView の後）だけ
            if (orbit != null) { frameCamera(); buildBoneList(); buildShapeList(); buildMeshList(); }
            S.sel = null;
            goFrame(S.frame);
            setStatus($"{name}  骨{bones.Count}本、" + (generic ? genericNote()
                : $"人型{M.humanSet.Count}本（{M.humanFrom}）" + (axesFrom != "" ? $"、関節の軸は{axesFrom}" : "")));
        }

        string genericNote()
        {
            if (!EXPERIMENTAL) return "人型でないモデル（骨を回して作る。IK・手パッド・呼吸・上限は使えない）";
            var ik = M.limbs.Select(L => L.label).ToList();
            if (hasHeadIK()) ik.Add("頭");
            return $"人型でないモデル（IKは試験的: {(ik.Count > 0 ? string.Join("・", ik) : "脚と頭が見つからない")}。手パッド・呼吸・上限は使えない）";
        }

        static string StripNs(string n) => Regex.Replace(n, "^.*:", "");

        MtNode findHipsObject(List<MtNode> list, JObj info)
        {
            if (list.Count == 0) return null;
            var names = list.Select(b => !string.IsNullOrEmpty(b.originalName) ? b.originalName : b.name).ToList();
            MtNode pick(string n) => n != null && names.Contains(n) ? list[names.IndexOf(n)] : null;
            if (info?.Str("rig") == "Generic") return pick(info.Str("hips")) ?? list[0];
            string fromInfo = null;
            if (info?.Arr("human") is List<object> hum)
                foreach (var t in hum) if (t is string s && s.StartsWith("Hips:")) { fromInfo = s; break; }
            MtNode r = fromInfo != null ? pick(fromInfo.Substring(5)) : null;
            if (r != null) return r;
            int a = names.FindIndex(n => Regex.IsMatch(StripNs(n), "^(hips?|pelvis)$", RegexOptions.IgnoreCase));
            if (a >= 0) return list[a];
            int b2 = names.FindIndex(n => Regex.IsMatch(n, "hip|pelvis", RegexOptions.IgnoreCase));
            if (b2 >= 0) return list[b2];
            return list[0];
        }

        public void applyHumanFromJson(JObj obj)
        {
            if (!(obj.Arr("human") is List<object> h) || h.Count == 0) return;
            var map = new OMap<string, int>();
            foreach (var o in h)
            {
                string s = o as string ?? (o == null ? "null" : MtJson.Stringify(o));
                int at = s.IndexOf(':');
                // JS: slice(at + 1) と slice(0, at)。at が -1 なら全体と「最後の 1 文字を除いた物」
                string bone = s.Substring(at + 1);
                string key = at >= 0 ? s.Substring(0, at) : (s.Length > 0 ? s.Substring(0, s.Length - 1) : "");
                if (M.byName.TryGetValue(bone, out int i)) map.Set(key, i);
            }
            if (map.Count >= 10)
            {
                M.humanFrom = "json";
                setHuman(map);
            }
        }

        public void setHuman(IEnumerable<KeyValuePair<string, int>> map)
        {
            M.human = new OMap<string, int>();
            foreach (var kv in JsKeyOrder(map)) if (kv.Value >= 0) M.human.Set(Regex.Replace(kv.Key, "\\s+", ""), kv.Value);
            M.humanSet = new HashSet<int>(M.human.Values);
            if (M.generic) M.hips = M.rootBone >= 0 && M.children[M.rootBone].Count > 0 ? M.children[M.rootBone][0] : 0;
            else M.hips = M.H("Hips") ?? (bonesMatching(new Regex("hip|pelvis", RegexOptions.IgnoreCase)).Cast<int?>().FirstOrDefault() ?? 0);
            M.limitMap = null;
            buildLimbs();
            if (M.unityInfo != null) setUnityInfo(M.unityInfo, false);
            else { buildDof(); buildUnityView(); }
            S.boneView = M.humanSet.Count >= 10 ? "human" : "all";
        }

        /// <summary>JS の Object.entries の順（整数のキーが先）。人型の名前は整数にならないので、ふつうは入れた順</summary>
        static IEnumerable<KeyValuePair<string, int>> JsKeyOrder(IEnumerable<KeyValuePair<string, int>> src)
        {
            var list = src.ToList();
            var ints = list.Where(kv => JsObj.IsIndex(kv.Key, out _)).OrderBy(kv => { JsObj.IsIndex(kv.Key, out uint v); return v; });
            return ints.Concat(list.Where(kv => !JsObj.IsIndex(kv.Key, out _)));
        }

        public List<int> bonesMatching(Regex re) { var o = new List<int>(); for (int i = 0; i < M.names.Length; i++) if (re.IsMatch(M.names[i])) o.Add(i); return o; }

        public static string sideOf(string n)
        {
            if (Regex.IsMatch(n, "left", RegexOptions.IgnoreCase)) return "Left";
            if (Regex.IsMatch(n, "right", RegexOptions.IgnoreCase)) return "Right";
            if (Regex.IsMatch(n, "(^|[_.\\s-])[lL]([_.\\s-]|\\d|$)")) return "Left";
            if (Regex.IsMatch(n, "(^|[_.\\s-])[rR]([_.\\s-]|\\d|$)")) return "Right";
            if (Regex.IsMatch(n, "[a-z][L]$")) return "Left";
            if (Regex.IsMatch(n, "[a-z][R]$")) return "Right";
            return "";
        }

        static readonly (string hn, Regex re)[] HumanTable =
        {
            ("Hips", new Regex("^(hips?|pelvis)$")), ("Spine", new Regex("^spine$")), ("Chest", new Regex("^(chest|spine1)$")), ("UpperChest", new Regex("^(upperchest|spine2)$")),
            ("Neck", new Regex("^neck$")), ("Head", new Regex("^head$")),
            ("Shoulder", new Regex("^(shoulder|clavicle)$")), ("UpperArm", new Regex("^(upperarm|uparm|arm)$")), ("LowerArm", new Regex("^(lowerarm|forearm|elbow)$")),
            ("Hand", new Regex("^(hand|wrist)$")), ("UpperLeg", new Regex("^(upperleg|upleg|thigh)$")), ("LowerLeg", new Regex("^(lowerleg|leg|calf|knee|shin)$")),
            ("Foot", new Regex("^(foot|ankle)$")), ("Toes", new Regex("^(toes?|toebase)$")), ("Eye", new Regex("^eyes?$")),
        };

        public OMap<string, int> guessHuman()
        {
            var fingers = new OMap<string, string>();
            fingers.Set("thumb", "Thumb"); fingers.Set("index", "Index"); fingers.Set("middle", "Middle"); fingers.Set("ring", "Ring"); fingers.Set("little", "Little"); fingers.Set("pinky", "Little");
            var segNames = new Dictionary<string, int> { ["proximal"] = 0, ["intermediate"] = 1, ["distal"] = 2 };
            string[] SEG = { "Proximal", "Intermediate", "Distal" };
            var outM = new OMap<string, int>();
            var fingerBones = new List<(string side, string f, string g, int i)>();
            string[] center = { "Hips", "Spine", "Chest", "UpperChest", "Neck", "Head" };
            var fre = new Regex("^(?:hand)?(thumb|index|middle|ring|little|pinky)(?:finger)?(proximal|intermediate|distal|\\d)?$");
            for (int i = 0; i < M.names.Length; i++)
            {
                string n = StripNs(M.names[i]);
                if (Regex.IsMatch(n, "_end$|end$", RegexOptions.IgnoreCase)) continue;
                string side = sideOf(n);
                string bse = Regex.Replace(n, "left|right", "", RegexOptions.IgnoreCase);
                bse = Regex.Replace(bse, "(^|[_.\\s-])[lLrR](?=[_.\\s-]|\\d|$)", "$1");
                bse = Regex.Replace(bse, "([a-z])[LR]$", "$1").ToLowerInvariant();
                bse = Regex.Replace(bse, "[^a-z0-9]", "");
                foreach (var (hn, re) in HumanTable)
                {
                    bool sided = !center.Contains(hn);
                    if (sided != (side != "") || !re.IsMatch(bse)) continue;
                    string key = sided ? side + hn : hn;
                    if (!outM.Has(key)) outM.Set(key, i);
                }
                var fm = fre.Match(bse);
                if (fm.Success && side != "") fingerBones.Add((side, fingers.Get(fm.Groups[1].Value), fm.Groups[2].Success ? fm.Groups[2].Value : null, i));
            }
            foreach (var side in new[] { "Left", "Right" })
                foreach (var f in fingers.Values.Distinct())
                {
                    var list = fingerBones.Where(x => x.side == side && x.f == f).ToList();
                    if (list.Count == 0) continue;
                    var nums = list.Select(x => x.g != null && segNames.ContainsKey(x.g) ? segNames[x.g] : x.g != null ? (int?)int.Parse(x.g) : null).ToList();
                    var valid = nums.Where(v => v != null).Select(v => (double)v.Value).ToList();
                    double min = valid.Count > 0 ? valid.Min() : double.PositiveInfinity;
                    for (int k = 0; k < list.Count; k++)
                    {
                        var x = list[k];
                        double seg = nums[k] != null ? nums[k].Value - (x.g != null && segNames.ContainsKey(x.g) ? 0 : min) : k;
                        if (seg >= 0 && seg < 3 && seg == Math.Floor(seg))
                        {
                            string key = side + f + SEG[(int)seg];
                            if (!outM.Has(key)) outM.Set(key, x.i);
                        }
                    }
                }
            int up(int i) { int p = M.parent[i]; while (p >= 0 && Regex.IsMatch(M.names[p], "twist|roll|捩", RegexOptions.IgnoreCase)) p = M.parent[p]; return p; }
            foreach (var side in new[] { "Left", "Right" })
                foreach (var (end, mid, top) in new[] { ("Hand", "LowerArm", "UpperArm"), ("Foot", "LowerLeg", "UpperLeg") })
                {
                    if (!outM.TryGet(side + end, out int c)) continue;
                    int b = up(c), a = b >= 0 ? up(b) : -1;
                    if (b >= 0) outM.Set(side + mid, b);
                    if (a >= 0) outM.Set(side + top, a);
                }
            return outM;
        }

        public int partnerOf(int i)
        {
            if (M.partner == null)
            {
                M.partner = M.names.Select((n, j) =>
                {
                    string[] cands =
                    {
                        n.Replace("Left", "Right"), n.Replace("Right", "Left"), n.Replace("left", "right"), n.Replace("right", "left"),
                        Regex.Replace(n, "(^|[_.\\s-])L(?=[_.\\s-]|\\d|$)", "$1R"), Regex.Replace(n, "(^|[_.\\s-])R(?=[_.\\s-]|\\d|$)", "$1L"),
                        Regex.Replace(n, "(^|[_.\\s-])l(?=[_.\\s-]|\\d|$)", "$1r"), Regex.Replace(n, "(^|[_.\\s-])r(?=[_.\\s-]|\\d|$)", "$1l"),
                        Regex.Replace(n, "([a-z])L$", "$1R"), Regex.Replace(n, "([a-z])R$", "$1L"),
                    };
                    foreach (var c in cands) if (c != n && M.byName.TryGetValue(c, out int k)) return k;
                    return j;
                }).ToArray();
            }
            return M.partner[i];
        }

        // ================================================================
        //  IK
        // ================================================================

        static readonly (string key, string label, string[] parts, bool arm)[] LIMBS =
        {
            ("LeftHand", "左手", new[] { "LeftUpperArm", "LeftLowerArm", "LeftHand" }, true),
            ("RightHand", "右手", new[] { "RightUpperArm", "RightLowerArm", "RightHand" }, true),
            ("LeftFoot", "左足", new[] { "LeftUpperLeg", "LeftLowerLeg", "LeftFoot" }, false),
            ("RightFoot", "右足", new[] { "RightUpperLeg", "RightLowerLeg", "RightFoot" }, false),
        };

        public V3 modelForward()
        {
            foreach (var s in new[] { "Left", "Right" })
            {
                int? f = M.H(s + "Foot"), t = M.H(s + "Toes");
                if (f != null && t != null)
                {
                    var d = M.restWP[t.Value].Clone().Sub(M.restWP[f.Value]);
                    d.y = 0;
                    if (d.LengthSq() > 1e-12) return d.Normalize();
                }
            }
            return new V3(0, 0, 1);
        }

        public void buildLimbs()
        {
            foreach (var L in M.limbs ?? new List<Limb>()) { scene.Remove(L.target); scene.Remove(L.pole); }
            M.limbs = new List<Limb>();
            M.partner = null;
            M.headChain = null;
            M.animalHead = null;
            if (M.generic)
            {
                if (EXPERIMENTAL) buildAnimalLimbs();
                else M.headChain = new List<int>();
                return;
            }
            var fwd = modelForward();
            foreach (var def in LIMBS)
            {
                int? cq = M.H(def.parts[2]);
                if (cq == null) continue;
                int c = cq.Value;
                int b = M.H(def.parts[1]) ?? M.parent[c];
                int a = M.H(def.parts[0]) ?? (b >= 0 ? M.parent[b] : -1);
                if (a < 0 || b < 0) continue;
                var flex = def.arm ? fwd.Clone() : fwd.Clone().Negate();
                var v = M.restWP[c].Clone().Sub(M.restWP[b]).Normalize();
                var h = v.Clone().Cross(flex);
                if (h.LengthSq() < 1e-8) h = v.Clone().Cross(new V3(0, 1, 0));
                h.Normalize();
                var hingeInA = h.ApplyQuaternion(M.restWQ[a].Clone().Invert());
                var L = new Limb { key = def.key, label = def.label, parts = def.parts, arm = def.arm, a = a, b = b, c = c, hingeInA = hingeInA };
                scene.Add(L.target); scene.Add(L.pole);
                M.limbs.Add(L);
            }
        }

        public int? headIkBone() => M.H("Head") ?? M.animalHead;

        public V3 limbHinge(Limb L) => L.hingeInA.Clone().ApplyQuaternion(wq(M.bones[L.a])).Normalize();

        public void syncLimb(Limb L)
        {
            var C = M.bones[L.c];
            L.target.position.Copy(wp(C));
            L.target.quaternion.Copy(wq(C));
            L.target.UpdateMatrixWorld(true);
            L.pole.position.Copy(defaultPole(L));
            L.pole.UpdateMatrixWorld(true);
        }
        public void syncLimbs(Limb except = null)
        {
            if (M == null) return;
            foreach (var L in M.limbs) if (L != except) syncLimb(L);
            syncHipsIK(); syncHeadIK(); syncLook();
        }

        public static readonly string[][] IK_KINDS =
        {
            new[] { "Head", "頭" }, new[] { "Look", "視線" }, new[] { "Hips", "腰" }, new[] { "LeftHand", "左手" }, new[] { "RightHand", "右手" }, new[] { "LeftFoot", "左足" }, new[] { "RightFoot", "右足" },
        };
        public bool ikShown(string key) => S.ik && S.ikOpt.TryGetValue(key, out var o) && o.show;
        public bool ikPinned(string key) => S.pinOn && ikShown(key) && S.ikOpt.TryGetValue(key, out var o) && o.pin;
        public string ikKeyOfSel(Sel sel = null)
        {
            sel ??= S.sel;
            if (sel == null || M == null) return null;
            if (sel.kind == "ik" || sel.kind == "pole") return sel.limb >= 0 && sel.limb < M.limbs.Count ? M.limbs[sel.limb].key : null;
            if (sel.kind == "head") return "Head";
            if (sel.kind == "hips") return "Hips";
            if (sel.kind == "look") return "Look";
            return null;
        }

        public readonly MtNode HEADIK_target = new MtNode();
        public List<int> headChain()
        {
            if (M.headChain == null)
            {
                int? head = M.H("Head");
                M.headChain = head == null ? new List<int>()
                    : new[] { "Spine", "Chest", "UpperChest", "Neck" }.Select(n => M.H(n)).Where(i => i != null && isAncestor(i.Value, head.Value)).Select(i => i.Value).ToList();
            }
            return M.headChain;
        }
        public bool hasHeadIK() => M != null && headChain().Count > 0;
        public void syncHeadIK(bool force = false)
        {
            if (!hasHeadIK() || (!force && S.sel?.kind == "head" && gizmoDragging)) return;
            var h = M.bones[headIkBone().Value];
            HEADIK_target.position.Copy(wp(h));
            HEADIK_target.quaternion.Copy(wq(h));
            HEADIK_target.UpdateMatrixWorld(true);
        }

        public void solveHeadIK()
        {
            var chain = headChain();
            int hi = headIkBone().Value;
            var head = M.bones[hi];
            var t = HEADIK_target.position;
            var endQ = HEADIK_target.quaternion.Clone();
            var id = new Q();
            for (int it = 0; it < 8; it++)
            {
                for (int k = 0; k < chain.Count; k++)
                {
                    int j = chain[k];
                    var p = wp(M.bones[j]);
                    var cur = wp(head).Sub(p);
                    var want = t.Clone().Sub(p);
                    if (cur.LengthSq() < 1e-12 || want.LengthSq() < 1e-12) continue;
                    var q = new Q().SetFromUnitVectors(cur.Normalize(), want.Normalize());
                    rotateWorld(M.bones[j], id.Clone().Slerp(q, 1.0 / (chain.Count - k)));
                    constrainBone(j);
                }
                double e = M.size * 1e-4;
                if (wp(head).DistanceToSquared(t) < e * e) break;
            }
            setWorldQuat(head, endQ);
            constrainBone(hi);
            foreach (var j in chain) S.edited.Add(j);
            S.edited.Add(hi);
        }

        public readonly MtNode HIPSIK_target = new MtNode();
        public Q HIPSIK_chestQ;
        public List<int> spineChain()
        {
            if (M.spineChain == null)
                M.spineChain = new[] { "Spine", "Chest", "UpperChest" }.Select(n => M.H(n)).Where(i => i != null && isAncestor(M.hips, i.Value)).Select(i => i.Value).ToList();
            return M.spineChain;
        }
        public bool hasHipsIK() => M != null && !M.generic && M.hips >= 0 && M.hips != M.rootBone;
        public void syncHipsIK()
        {
            if (!hasHipsIK() || (S.sel?.kind == "hips" && gizmoDragging)) return;
            var h = M.bones[M.hips];
            HIPSIK_target.position.Copy(wp(h));
            HIPSIK_target.quaternion.Copy(wq(h));
            HIPSIK_target.UpdateMatrixWorld(true);
        }
        public void solveHipsIK()
        {
            var h = M.bones[M.hips];
            setWorldPos(h, HIPSIK_target.position);
            setWorldQuat(h, HIPSIK_target.quaternion);
            S.edited.Add(M.hips);
            var chain = spineChain();
            if (chain.Count == 0 || HIPSIK_chestQ == null) return;
            var top = M.bones[chain[chain.Count - 1]];
            var id = new Q();
            for (int k = 0; k < chain.Count; k++)
            {
                int j = chain[k];
                var rest = HIPSIK_chestQ.Clone().Multiply(wq(top).Invert());
                rotateWorld(M.bones[j], id.Clone().Slerp(rest, 1.0 / (chain.Count - k)));
                constrainBone(j);
                S.edited.Add(j);
            }
        }

        public void followPins(List<int> changed, string except = null)
        {
            bool moved(int root) => changed.Any(i => isAncestor(i, root));
            bool keepFeet = except == "Hips";
            if (hasHipsIK() && except != "Hips")
            {
                if (ikPinned("Hips") && moved(M.hips))
                {
                    var h = M.bones[M.hips];
                    setWorldPos(h, HIPSIK_target.position);
                    setWorldQuat(h, HIPSIK_target.quaternion);
                    S.edited.Add(M.hips);
                    changed = changed.Concat(new[] { M.hips }).ToList();
                }
                else syncHipsIK();
            }
            if (hasHeadIK() && except != "Head")
            {
                if (ikPinned("Head") && moved(headChain()[0])) { solveHeadIK(); changed = changed.Concat(headChain()).ToList(); }
                else syncHeadIK();
            }
            foreach (var L in M.limbs)
            {
                if (L.key == except) continue;
                if (keepFeet && !L.arm) { L.pole.position.Copy(defaultPole(L)); L.pole.UpdateMatrixWorld(true); solveLimb(L); }
                else if (ikPinned(L.key) && moved(L.a)) solveLimb(L);
                else syncLimb(L);
            }
            if (except != "Look" && M.H("Head") != null)
            {
                if (ikPinned("Look") && moved(M.H("Neck") ?? M.H("Head").Value)) solveLook();
                else syncLook();
            }
        }

        public V3 defaultPole(Limb L)
        {
            V3 a = wp(M.bones[L.a]), b = wp(M.bones[L.b]), c = wp(M.bones[L.m ?? L.c]);
            double len = a.DistanceTo(b) + b.DistanceTo(c);
            var ac = c.Clone().Sub(a);
            var mid = a.Clone().Add(ac.Clone().MultiplyScalar(b.Clone().Sub(a).Dot(ac) / Math.Max(1e-12, ac.LengthSq())));
            var dir = b.Clone().Sub(mid);
            if (dir.Length() < len * 0.03) dir = c.Clone().Sub(b).Cross(limbHinge(L));
            return b.Add(dir.Normalize().MultiplyScalar(len * 0.5));
        }

        public static void rotateWorld(MtNode o, Q q) => setWorldQuat(o, q.Clone().Multiply(wq(o)));

        public void solveLimb(Limb L, V3 t = null, V3 p = null, Q endQ = null)
        {
            t ??= L.target.position.Clone();
            p ??= L.pole.position.Clone();
            endQ ??= L.target.quaternion.Clone();
            if (L.m != null)
            {
                var off = wp(M.bones[L.c]).Sub(wp(M.bones[L.m.Value]));
                var L2 = L.Clone(); L2.c = L.m.Value; L2.m = null;
                solveLimb(L2, t.Clone().Sub(off), p, wq(M.bones[L.m.Value]));
                setWorldQuat(M.bones[L.c], endQ);
                constrainBone(L.c);
                S.edited.Add(L.c);
                return;
            }
            MtNode A = M.bones[L.a], B = M.bones[L.b], C = M.bones[L.c];
            V3 a = wp(A), b = wp(B), c = wp(C);
            double l1 = a.DistanceTo(b), l2 = b.DistanceTo(c);
            double dist = clamp(t.DistanceTo(a), Math.Abs(l1 - l2) + (l1 + l2) * 1e-4, (l1 + l2) * 0.9999);

            var h = limbHinge(L);
            var w = b.Clone().Sub(a);
            var v = c.Clone().Sub(b);
            var vPar = h.Clone().MultiplyScalar(v.Dot(h));
            var vPerp = v.Clone().Sub(vPar);
            var hxv = h.Clone().Cross(vPerp);
            double P = w.Dot(vPerp), Qv = w.Dot(hxv);
            double Sv = (dist * dist - w.LengthSq() - v.LengthSq()) / 2 - w.Dot(vPar);
            double R0 = MathU.Hypot(P, Qv);
            if (R0 > 1e-12)
            {
                double phi = Math.Atan2(Qv, P), acv = Math.Acos(clamp(Sv / R0, -1, 1));
                var u = w.Clone().Normalize();
                double bestTh = 0, bestScore = double.NaN;
                bool have = false;
                foreach (double th0 in new[] { phi + acv, phi - acv })
                {
                    double th = Math.Atan2(Math.Sin(th0), Math.Cos(th0));
                    var vr = v.Clone().ApplyAxisAngle(h, th);
                    double flex = Math.Atan2(h.Dot(u.Clone().Cross(vr)), u.Dot(vr));
                    double score = (flex >= -1e-3 ? 0 : 10) + Math.Abs(th);
                    if (!have || score < bestScore) { bestTh = th; bestScore = score; have = true; }
                }
                rotateWorld(B, new Q().SetFromAxisAngle(h, bestTh));
            }
            var from = wp(C).Sub(a).Normalize();
            var to = t.Clone().Sub(a).Normalize();
            rotateWorld(A, new Q().SetFromUnitVectors(from, to));
            var bp = wp(B).Sub(a);
            var pp = p.Sub(a);
            bp.Sub(to.Clone().MultiplyScalar(bp.Dot(to)));
            pp.Sub(to.Clone().MultiplyScalar(pp.Dot(to)));
            if (bp.LengthSq() > 1e-14 && pp.LengthSq() > 1e-14)
            {
                double ang = Math.Atan2(to.Dot(bp.Clone().Cross(pp)), bp.Dot(pp));
                rotateWorld(A, new Q().SetFromAxisAngle(to, ang));
            }
            setWorldQuat(C, endQ);
            constrainBone(L.c);
            S.edited.Add(L.a); S.edited.Add(L.b); S.edited.Add(L.c);
        }

        // ================================================================
        //  人型の骨の自由度
        // ================================================================

        public Q parentRestInv(int i) => M.restWQ[i].Clone().Multiply(M.restQ[i].Clone().Invert()).Invert();
        public V3 toParentFrame(int i, V3 v) => v.Clone().ApplyQuaternion(parentRestInv(i)).Normalize();

        public void buildDof()
        {
            M.handRig = null;
            M.dof = new Dictionary<int, Dof>();
            M.dofWorld = new Dictionary<int, Dof>();
            V3 dirTo(int i, int j) => M.restWP[j].Clone().Sub(M.restWP[i]);
            V3 ownDir(int i)
            {
                int c = M.children[i].FindIndex(k => M.restWP[k].DistanceToSquared(M.restWP[i]) > 1e-10);
                return c >= 0 ? dirTo(i, M.children[i][c]) : dirTo(M.parent[i], i);
            }
            V3 perp(V3 v, V3 to) { var t = to.Clone().Normalize(); return v.Clone().Sub(t.MultiplyScalar(v.Dot(t))).Normalize(); }
            void set(int i, string kind, V3 axisW, V3 hingeW)
            {
                M.dof[i] = new Dof { kind = kind, axis = toParentFrame(i, axisW), hinge = hingeW != null ? toParentFrame(i, hingeW) : null };
                M.dofWorld[i] = new Dof { kind = kind, axis = axisW.Clone().Normalize(), hinge = hingeW?.Clone().Normalize() };
            }
            foreach (var L in M.limbs) if (!L.animal) set(L.b, "hingeTwist", dirTo(L.b, L.c), limbHingeRest(L));
            string[] F = { "Thumb", "Index", "Middle", "Ring", "Little" };
            if (M.unityAxes != null && M.unityAxes.Count > 0)
            {
                foreach (var s in new[] { "Left", "Right" })
                {
                    var names = new List<string> { s + "Shoulder", s + "Toes" };
                    foreach (var f in F) foreach (var g in new[] { "Proximal", "Intermediate", "Distal" }) names.Add(s + f + g);
                    foreach (var hn in names)
                    {
                        int? i = M.H(hn);
                        if (i == null || !M.unityAxes.TryGetValue(i.Value, out var ax)) continue;
                        if (ax.Count == 1) set(i.Value, "hinge", ownDir(i.Value), ax[0]);
                        else if (ax.Count == 2) set(i.Value, "swing", ax[0].Clone().Cross(ax[1]), null);
                    }
                }
                return;
            }
            foreach (var s in new[] { "Left", "Right" })
            {
                if (M.H(s + "Shoulder") is int sh) set(sh, "swing", ownDir(sh), null);
                int? toe = M.H(s + "Toes");
                var leg = M.limbs.FirstOrDefault(L => L.key == s + "Foot");
                if (toe != null && leg != null) set(toe.Value, "hinge", ownDir(toe.Value), limbHingeRest(leg));
                int? hand = M.H(s + "Hand"), ip = M.H(s + "IndexProximal"), lp = M.H(s + "LittleProximal") ?? M.H(s + "RingProximal");
                var knuckles = ip != null && lp != null ? dirTo(lp.Value, ip.Value) : null;
                var palm = hand != null && knuckles != null ? dirTo(hand.Value, ip.Value).Cross(dirTo(hand.Value, lp.Value)) : null;
                foreach (var f in F)
                {
                    if (M.H(s + f + "Proximal") is int prox) set(prox, "swing", ownDir(prox), null);
                    foreach (var g in new[] { "Intermediate", "Distal" })
                    {
                        if (!(M.H(s + f + g) is int i)) continue;
                        var dir = ownDir(i);
                        var bse = f == "Thumb" ? palm : knuckles;
                        if (bse != null && bse.LengthSq() > 1e-12 && perp(bse, dir).LengthSq() > 0.5) set(i, "hinge", dir, perp(bse, dir));
                        else set(i, "swing", dir, null);
                    }
                }
            }
        }

        public V3 limbHingeRest(Limb L) => L.hingeInA.Clone().ApplyQuaternion(M.restWQ[L.a]).Normalize();

        JObj playOffsetsOf(JObj obj)
        {
            var po = obj["playOffset"];
            if (po is JObj pj && pj.Str("units") == "html") return pj;
            if (!(po is List<object> pl) || pl.Count == 0) return null;
            bool fitOk = false; double scale = 1;
            if (obj["rest"] is List<object>) { var fit = fitRest(obj); if (fit.ok) { fitOk = true; scale = fit.scale; } }
            if (!fitOk) scale = 1;
            var list = new List<object>();
            foreach (var eo in pl)
            {
                if (!(eo is JObj e)) continue;
                var o = new JObj();
                o["bone"] = e["bone"];
                o["d"] = MtJson.Nums(mirrorV(vecOf(MtJson.Doubles(e["d"]))).DivideScalar(scale).ToArray());
                list.Add(o);
            }
            var r = new JObj(); r["units"] = "html"; r["list"] = list;
            return r;
        }

        void buildPlayOffsets()
        {
            M.playOffsets = new Dictionary<int, V3>();
            var po = M.unityInfo?.Obj("playOffset");
            if (po == null) return;
            foreach (var eo in po.Arr("list") ?? new List<object>())
            {
                var e = (JObj)eo;
                if (!M.byName.TryGetValue(e.Str("bone") ?? "", out int i) || M.parent[i] < 0 || i == M.hips) continue;
                M.playOffsets[i] = vecOf(MtJson.Doubles(e["d"])).ApplyQuaternion(M.restWQ[M.parent[i]].Clone().Invert());
            }
        }

        public bool setUnityInfo(JObj obj, bool remember = true)
        {
            if (M == null || obj == null || !(obj["axes"] is List<object> axes) || axes.Count == 0) return false;
            var map = new Dictionary<int, List<V3>>();
            foreach (var eo in axes)
            {
                if (!(eo is JObj e)) continue;
                var a = MtJson.Doubles(e["axes"]);
                if (!M.byName.TryGetValue(e.Str("bone") ?? "", out int i) || a == null || a.Length < 3) continue;
                var ax = new List<V3>();
                for (int k = 0; k + 2 < a.Length; k += 3) ax.Add(new V3(a[k], a[k + 1], a[k + 2]).Normalize());
                map[i] = ax;
            }
            if (map.Count < 10) return false;
            M.unityAxes = map;
            var ui = new JObj();
            ui["axes"] = obj["axes"];
            ui["twist"] = MtJson.Truthy(obj["twist"]) ? obj["twist"] : null;
            ui["unityRest"] = MtJson.Truthy(obj["unityRest"]) ? obj["unityRest"] : null;
            ui["zeroPose"] = MtJson.Truthy(obj["zeroPose"]) ? obj["zeroPose"] : null;
            ui["playOffset"] = playOffsetsOf(obj);
            M.unityInfo = ui;
            buildPlayOffsets();
            foreach (var L in M.limbs)
            {
                if (!map.TryGetValue(L.b, out var ax) || ax.Count < 2) continue;
                var bone = M.restWP[L.c].Clone().Sub(M.restWP[L.b]).Normalize();
                var hinge = ax.Aggregate((best, a) => Math.Abs(a.Dot(bone)) < Math.Abs(best.Dot(bone)) ? a : best).Clone();
                if (hinge.Dot(limbHingeRest(L)) < 0) hinge.Negate();
                L.hingeInA = hinge.ApplyQuaternion(M.restWQ[L.a].Clone().Invert());
            }
            buildDof();
            buildUnityView();
            return true;
        }

        // ================================================================
        //  Unity で再生したときの骨の向き
        // ================================================================

        public void buildUnityView()
        {
            if (M == null) return;
            var tw = MtJson.Doubles(M.unityInfo?["twist"]);
            var zeroLocal = new Dictionary<int, Q>();
            if (M.unityInfo?["zeroPose"] is List<object> zp)
            {
                var saved = savePose();
                applyRest();
                var list = zp.Cast<JObj>().Select(e => (i: M.byName.TryGetValue(e.Str("bone") ?? "", out int ii) ? ii : -1, q: MtJson.Doubles(e["q"])))
                    .Where(x => x.i >= 0).OrderBy(x => M.depth[x.i]).ToList();
                foreach (var (i, q) in list) setWorldQuat(M.bones[i], new Q().FromArray(q).Multiply(M.restWQ[i]));
                foreach (var (i, _) in list) zeroLocal[i] = M.bones[i].quaternion.Clone();
                restorePose(saved);
            }
            foreach (var L in M.limbs)
            {
                L.view = null;
                MtNode A = M.bones[L.a], B = M.bones[L.b], C = M.bones[L.c];
                if (B.parent != A || C.parent != B) continue;
                V3 pick(int i, V3 dir)
                {
                    if (M.unityAxes == null || !M.unityAxes.TryGetValue(i, out var ax)) return dir.Clone().Normalize();
                    var best = ax.Aggregate((x, a) => Math.Abs(a.Dot(dir)) > Math.Abs(x.Dot(dir)) ? a : x);
                    return best.Clone().MultiplyScalar(best.Dot(dir) < 0 ? -1 : 1);
                }
                var axisU = pick(L.a, M.restWP[L.b].Clone().Sub(M.restWP[L.a]));
                var axisL = pick(L.b, M.restWP[L.c].Clone().Sub(M.restWP[L.b]));
                var hinge = limbHingeRest(L);
                List<V3> axC = null;
                M.unityAxes?.TryGetValue(L.c, out axC);
                var axisE = axisL.Clone();
                if (axC != null && axC.Count == 2)
                {
                    axisE = axC[0].Clone().Cross(axC[1]).Normalize();
                    if (axisE.Dot(axisL) < 0) axisE.Negate();
                }
                L.view = new LView
                {
                    uA = toParentFrame(L.a, axisU), uB = toParentFrame(L.b, axisU), hB = toParentFrame(L.b, hinge),
                    lB = toParentFrame(L.b, axisL), lC = toParentFrame(L.c, axisL), mC = toParentFrame(L.c, axisE),
                    k1 = tw != null ? tw[L.arm ? 0 : 2] : 0.5, k2 = tw != null ? tw[L.arm ? 1 : 3] : 0.5,
                };
                if (zeroLocal.TryGetValue(L.a, out var r0))
                {
                    var xl = axisU.Clone().ApplyQuaternion(M.restWQ[L.a].Clone().Invert()).Normalize();
                    var v = L.view;
                    v.r0 = r0;
                    v.xl = xl;
                    v.z0 = xl.Clone().ApplyQuaternion(r0).Normalize();
                    v.tauRest = upperTwist(v, M.restQ[L.a]).tau;
                }
            }
            M.lowerView = new Dictionary<int, LView>();
            foreach (var L in M.limbs) if (L.view != null) M.lowerView[L.b] = L.view;
            docVer++;
            M.restOffset = new OMap<int, Q>();
            foreach (var eo in (M.unityInfo?["unityRest"] as List<object>) ?? new List<object>())
            {
                if (!(eo is JObj e)) continue;
                var qa = MtJson.Doubles(e["q"]);
                if (!M.byName.TryGetValue(e.Str("bone") ?? "", out int i) || qa == null) continue;
                var kw = new Q().FromArray(qa);
                M.restOffset.Set(i, M.restWQ[i].Clone().Invert().Multiply(kw).Multiply(M.restWQ[i]).Normalize());
            }
        }

        List<(int i, Q q)> restOffsetLocals(bool inverse)
        {
            var next = new List<(int, Q)>();
            Q parentK(int i) { int p = M.parent[i]; return p >= 0 && M.bones[i].parent == M.bones[p] ? M.restOffset.Get(p) : null; }
            foreach (var kv in M.restOffset)
            {
                int i = kv.Key; var k = kv.Value;
                var kp = parentK(i);
                var q = inverse ? M.bones[i].quaternion.Clone().Multiply(k.Clone().Invert()) : M.bones[i].quaternion.Clone().Multiply(k);
                if (kp != null) q.Premultiply(inverse ? kp : kp.Clone().Invert());
                next.Add((i, q.Normalize()));
            }
            foreach (var kv in M.restOffset)
            {
                int i = kv.Key; var k = kv.Value;
                foreach (var c in M.children[i])
                {
                    if (M.restOffset.Has(c) || M.bones[c].parent != M.bones[i] || !M.humanSet.Contains(c)) continue;
                    next.Add((c, (inverse ? k.Clone() : k.Clone().Invert()).Multiply(M.bones[c].quaternion).Normalize()));
                }
            }
            return next;
        }

        public void unityBonesToRaw()
        {
            if (M.restOffset == null || M.restOffset.Count == 0) return;
            foreach (var (i, q) in restOffsetLocals(true)) M.bones[i].quaternion.Copy(q);
            M.root.UpdateMatrixWorld(true);
        }

        public static double twistAngle(Q q, V3 axis)
        {
            double d = q.x * axis.x + q.y * axis.y + q.z * axis.z;
            double a = 2 * Math.Atan2(d, q.w);
            if (a > Math.PI) a -= 2 * Math.PI;
            if (a < -Math.PI) a += 2 * Math.PI;
            return a;
        }

        public static (Q arc, double tau) upperTwist(LView v, Q q)
        {
            var u = v.xl.Clone().ApplyQuaternion(q).Normalize();
            var arc = new Q().SetFromUnitVectors(v.z0, u);
            var rest = arc.Clone().Invert().Multiply(q).Multiply(v.r0.Clone().Invert());
            return (arc, twistAngle(rest, v.z0));
        }

        static double wrap(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));

        public static (double rho, double theta, double b) lowerAngles(LView v, Q dB)
        {
            var dir = v.lB.Clone().ApplyQuaternion(dB);
            double hl = v.hB.Dot(v.lB), hu = v.hB.Dot(v.uB);
            double pa = v.lB.Dot(v.uB) - hl * hu, pb = v.hB.Clone().Cross(v.lB).Dot(v.uB), pc = dir.Dot(v.uB) - hl * hu;
            double pr = MathU.Hypot(pa, pb);
            double theta = 0;
            if (pr > 1e-9)
            {
                double bse = Math.Atan2(pb, pa), ac = Math.Acos(clamp(pc / pr, -1, 1));
                double guess = hingeAngle(dB, v.lB, v.hB);
                double c1 = wrap(bse + ac), c2 = wrap(bse - ac);
                theta = Math.Abs(c1 - guess) < Math.Abs(c2 - guess) ? c1 : c2;
            }
            var e = v.lB.Clone().ApplyAxisAngle(v.hB, theta);
            var ep = e.Clone().Sub(v.uB.Clone().MultiplyScalar(e.Dot(v.uB)));
            var dp = dir.Clone().Sub(v.uB.Clone().MultiplyScalar(dir.Dot(v.uB)));
            double rho = ep.LengthSq() > 3e-3 && dp.LengthSq() > 3e-3 ? Math.Atan2(v.uB.Dot(ep.Clone().Cross(dp)), ep.Dot(dp)) : 0;
            var rem = axisAngleQ(v.uB, rho).Multiply(axisAngleQ(v.hB, theta)).Invert().Multiply(dB);
            return (rho, theta, twistAngle(rem, v.lB));
        }
        public static Q lowerQuat(LView v, double rho, double theta, double b, Q rest, Q outQ) =>
            outQ.Copy(axisAngleQ(v.uB, rho)).Multiply(axisAngleQ(v.hB, theta)).Multiply(axisAngleQ(v.lB, b)).Multiply(rest).Normalize();

        sealed class LimbRead { public Q sA, arc; public double theta, t1, t2; }
        LimbRead analyzeLimb(Limb L)
        {
            var v = L.view;
            Q qA = M.bones[L.a].quaternion, qB = M.bones[L.b].quaternion, qC = M.bones[L.c].quaternion;
            var dA = qA.Clone().Multiply(M.restQ[L.a].Clone().Invert());
            var sA = swingTwist(dA, v.uA).swing;
            double a = twistAngle(dA, v.uA);
            Q arc = null;
            if (v.r0 != null) { var r = upperTwist(v, qA); arc = r.arc; a = r.tau - v.tauRest; }
            var la = lowerAngles(v, qB.Clone().Multiply(M.restQ[L.b].Clone().Invert()));
            var dC = qC.Clone().Multiply(M.restQ[L.c].Clone().Invert());
            double c = twistAngle(dC, v.mC);
            return new LimbRead { sA = sA, arc = arc, theta = la.theta, t1 = wrap(a + la.rho), t2 = wrap(la.b + c) };
        }

        public List<(int i, Q q, V3 p)> applyUnityView()
        {
            if (M == null || M.limbs == null) return null;
            var saved = new List<(int, Q, V3)>();
            void keep(int i) => saved.Add((i, M.bones[i].quaternion.Clone(), M.bones[i].position.Clone()));
            foreach (var L in M.limbs)
            {
                if (L.view == null) continue;
                var v = L.view;
                MtNode A = M.bones[L.a], B = M.bones[L.b], C = M.bones[L.c];
                var r = analyzeLimb(L);
                var qA = (r.arc != null
                    ? r.arc.Clone().Multiply(axisAngleQ(v.z0, v.tauRest + (1 - v.k1) * r.t1)).Multiply(v.r0)
                    : r.sA.Clone().Multiply(axisAngleQ(v.uA, (1 - v.k1) * r.t1)).Multiply(M.restQ[L.a])).Normalize();
                var qB = axisAngleQ(v.uB, v.k1 * r.t1).Multiply(axisAngleQ(v.hB, r.theta)).Multiply(axisAngleQ(v.lB, (1 - v.k2) * r.t2)).Multiply(M.restQ[L.b]).Normalize();
                var chain = A.quaternion.Clone().Multiply(B.quaternion).Multiply(C.quaternion);
                var qC = qB.Clone().Invert().Multiply(qA.Clone().Invert()).Multiply(chain).Normalize();
                keep(L.a); keep(L.b); keep(L.c);
                A.quaternion.Copy(qA); B.quaternion.Copy(qB); C.quaternion.Copy(qC);
            }
            if (M.restOffset != null && M.restOffset.Count > 0)
            {
                var changed = new HashSet<int>(saved.Select(x => x.Item1));
                foreach (var (i, q) in restOffsetLocals(false))
                {
                    if (!changed.Contains(i)) { keep(i); changed.Add(i); }
                    M.bones[i].quaternion.Copy(q);
                }
            }
            if (M.playOffsets != null && M.playOffsets.Count > 0)
            {
                var have = new HashSet<int>(saved.Select(x => x.Item1));
                foreach (var kv in M.playOffsets)
                {
                    if (!have.Contains(kv.Key)) { keep(kv.Key); have.Add(kv.Key); }
                    M.bones[kv.Key].position.Copy(M.restP[kv.Key]).Add(kv.Value);
                }
            }
            M.root.UpdateMatrixWorld(true);
            return saved;
        }
        public void restoreUnityView(List<(int i, Q q, V3 p)> saved)
        {
            if (saved == null) return;
            foreach (var (i, q, p) in saved) { M.bones[i].quaternion.Copy(q); M.bones[i].position.Copy(p); }
            M.root.UpdateMatrixWorld(true);
        }

        public static (Q swing, Q twist) swingTwist(Q q, V3 axis)
        {
            double d = q.x * axis.x + q.y * axis.y + q.z * axis.z;
            var twist = new Q(axis.x * d, axis.y * d, axis.z * d, q.w);
            if (twist.LengthSq() < 1e-12) twist.Identity(); else twist.Normalize();
            return (q.Clone().Multiply(twist.Clone().Invert()), twist);
        }

        public static double hingeAngle(Q delta, V3 axis, V3 hinge)
        {
            var dir = axis.Clone().ApplyQuaternion(delta);
            dir.Sub(hinge.Clone().MultiplyScalar(dir.Dot(hinge)));
            return dir.LengthSq() > 1e-12 ? Math.Atan2(hinge.Dot(axis.Clone().Cross(dir)), axis.Dot(dir)) : 0;
        }

        public bool constrainDof(int i)
        {
            if (M.dof == null || !M.dof.TryGetValue(i, out var d)) return false;
            var b = M.bones[i];
            var delta = b.quaternion.Clone().Multiply(M.restQ[i].Clone().Invert());
            Q outQ;
            if (d.kind == "swing") outQ = swingTwist(delta, d.axis).swing;
            else if (d.kind == "hinge") outQ = new Q().SetFromAxisAngle(d.hinge, hingeAngle(delta, d.axis, d.hinge));
            else
            {
                if (M.lowerView != null && M.lowerView.TryGetValue(i, out var v))
                {
                    var r = lowerAngles(v, delta);
                    outQ = axisAngleQ(v.hB, clamp(r.theta, -0.09, 2.7)).Multiply(axisAngleQ(v.lB, r.b));
                }
                else
                {
                    double th = clamp(hingeAngle(delta, d.axis, d.hinge), -0.09, 2.7);
                    outQ = new Q().SetFromAxisAngle(d.hinge, th).Multiply(swingTwist(delta, d.axis).twist);
                }
            }
            var q = outQ.Multiply(M.restQ[i]).Normalize();
            if (Math.Abs(q.Dot(b.quaternion)) > 1 - 1e-10) return false;
            b.quaternion.Copy(q);
            b.UpdateMatrixWorld(true);
            return true;
        }

        public bool isAncestor(int i, int j) { for (int p = M.parent[j]; p >= 0; p = M.parent[p]) if (p == i) return true; return false; }
        public Limb limbOfBone(int i) => M.limbs.FirstOrDefault(L => L.a == i || L.b == i || L.c == i || L.m == i);

        // ---------- 視線 ----------
        public readonly MtNode LOOK_target = new MtNode();
        public double? LOOK_lastYaw;
        public Q deltaOf(int i) => wq(M.bones[i]).Multiply(M.restWQ[i].Clone().Invert());
        public Q parentDelta(int i) => M.parent[i] >= 0 ? deltaOf(M.parent[i]) : new Q();
        public V3 eyePos()
        {
            int? le = M.H("LeftEye"), re = M.H("RightEye");
            if (le != null && re != null) return wp(M.bones[le.Value]).Add(wp(M.bones[re.Value])).MultiplyScalar(0.5);
            int head = M.H("Head").Value;
            return wp(M.bones[head]).Add(new V3(0, M.size * 0.05, 0).ApplyQuaternion(deltaOf(head)));
        }
        public V3 headForward() => modelForward().ApplyQuaternion(deltaOf(M.H("Head").Value));
        public void syncLook()
        {
            if (M == null || M.H("Head") == null || (S.sel?.kind == "look" && gizmoDragging)) return;
            LOOK_target.position.Copy(eyePos().AddScaledVector(headForward(), M.size * 0.35));
            LOOK_target.UpdateMatrixWorld(true);
        }
        public static readonly (double yaw, double up, double down) LOOK_LIMIT = (100, 60, 70);
        public void solveLook()
        {
            int? neck = M.H("Neck");
            int head = M.H("Head").Value;
            var t = LOOK_target.position;
            var bse = parentDelta(neck ?? head);
            var inv = bse.Clone().Invert();
            var up = new V3(0, 1, 0);
            var fwd = modelForward();
            var left = up.Clone().Cross(fwd).Normalize();
            double rad = Math.PI / 180;
            for (int k = 0; k < 3; k++)
            {
                var d = t.Clone().Sub(eyePos()).ApplyQuaternion(inv).Normalize();
                double yaw = Math.Atan2(d.Dot(left), d.Dot(fwd)), pitch = Math.Asin(clamp(d.Dot(up), -1, 1));
                if (S.limits)
                {
                    double lim = LOOK_LIMIT.yaw * rad;
                    if (Math.Abs(yaw) > lim && LOOK_lastYaw != null) yaw = LOOK_lastYaw >= 0 ? lim : -lim;
                    yaw = clamp(yaw, -lim, lim);
                    pitch = clamp(pitch, -LOOK_LIMIT.down * rad, LOOK_LIMIT.up * rad);
                }
                double y0 = yaw, p0 = pitch;
                Q turn(double frac) => axisAngleQ(up, y0 * frac).Multiply(axisAngleQ(left, -p0 * frac));
                if (k == 2) LOOK_lastYaw = yaw;
                if (neck != null) setWorldQuat(M.bones[neck.Value], bse.Clone().Multiply(turn(0.4)).Multiply(M.restWQ[neck.Value]));
                setWorldQuat(M.bones[head], bse.Clone().Multiply(turn(1)).Multiply(M.restWQ[head]));
            }
            if (neck != null) S.edited.Add(neck.Value);
            S.edited.Add(head);
        }

        // ---------- 上限 ----------
        static readonly Dictionary<string, (double? twist, double? swing)> LIMIT_DEG = new Dictionary<string, (double?, double?)>
        {
            ["Spine"] = (35, 50), ["Chest"] = (35, 50), ["UpperChest"] = (35, 50), ["Neck"] = (55, 50), ["Head"] = (55, 50),
            ["Shoulder"] = (null, 50), ["UpperArm"] = (120, null), ["LowerArm"] = (110, null), ["Hand"] = (60, 95),
            ["UpperLeg"] = (70, null), ["LowerLeg"] = (45, null), ["Foot"] = (50, 70),
        };
        public LimitInfo limitOf(int i)
        {
            if (M.limitMap == null)
            {
                M.limitMap = new Dictionary<int, LimitInfo>();
                foreach (var kv in M.human)
                {
                    int bi = kv.Value;
                    if (!LIMIT_DEG.TryGetValue(Regex.Replace(kv.Key, "^(Left|Right)", ""), out var lim)) continue;
                    int c = M.children[bi].FindIndex(k => M.restWP[k].DistanceToSquared(M.restWP[bi]) > 1e-10);
                    var dir = c >= 0 ? M.restWP[M.children[bi][c]].Clone().Sub(M.restWP[bi]) : M.restWP[bi].Clone().Sub(M.restWP[M.parent[bi]]);
                    M.limitMap[bi] = new LimitInfo { axis = toParentFrame(bi, dir), twist = lim.twist, swing = lim.swing };
                }
            }
            return M.limitMap.TryGetValue(i, out var L) ? L : null;
        }
        public bool applyLimits(int i)
        {
            if (!S.limits || M == null) return false;
            var L = limitOf(i);
            if (L == null) return false;
            var b = M.bones[i];
            var delta = b.quaternion.Clone().Multiply(M.restQ[i].Clone().Invert());
            var (swing, twist) = swingTwist(delta, L.axis);
            bool changed = false;
            if (L.twist != null)
            {
                double ang = 2 * Math.Atan2(twist.x * L.axis.x + twist.y * L.axis.y + twist.z * L.axis.z, twist.w);
                double a = Math.Atan2(Math.Sin(ang), Math.Cos(ang)), max = L.twist.Value * Math.PI / 180;
                if (Math.Abs(a) > max) { twist.SetFromAxisAngle(L.axis, Math.Sign(a) * max); changed = true; }
            }
            if (L.swing != null)
            {
                if (swing.w < 0) swing.Set(-swing.x, -swing.y, -swing.z, -swing.w);
                double ang = 2 * Math.Acos(clamp(swing.w, -1, 1)), max = L.swing.Value * Math.PI / 180;
                if (ang > max) { swing.Copy(new Q().Slerp(swing, max / ang)); changed = true; }
            }
            if (!changed) return false;
            b.quaternion.Copy(swing.Multiply(twist).Multiply(M.restQ[i]).Normalize());
            b.UpdateMatrixWorld(true);
            return true;
        }
        public bool constrainBone(int i)
        {
            bool a = constrainDof(i);
            bool b = applyLimits(i);
            return a || b;
        }

        // ---------- 呼吸 ----------
        static readonly Dictionary<string, double> BREATH_DEG = new Dictionary<string, double> { ["Spine"] = 0.6, ["Chest"] = 1.2, ["UpperChest"] = 1.2, ["Shoulder"] = 2.5 };
        public List<int> breathBones()
        {
            if (M == null || !MtJson.Truthy(D.breath["on"]) || !(D.breath.Num("amp", double.NaN) > 0)) return new List<int>();
            return new[] { "Spine", "Chest", "UpperChest", "Neck", "Head", "LeftShoulder", "RightShoulder" }.Select(n => M.H(n)).Where(i => i != null).Select(i => i.Value).ToList();
        }
        public (double frames, int count) breathCycle()
        {
            double per = D.breath.Num("period", double.NaN);
            if (!MtJson.Truthy(per)) per = 4;
            double p = Math.Max(0.5, per) * D.fps;
            if (!D.loop) return (p, 0);
            int count = (int)Math.Max(1, MathU.Round(D.frameCount / p));
            return (D.frameCount / (double)count, count);
        }
        public double breathWave(double f)
        {
            double u = (((f / breathCycle().frames) % 1) + 1) % 1, a = 0.4;
            return u < a ? 0.5 - 0.5 * Math.Cos(Math.PI * u / a) : 0.5 + 0.5 * Math.Cos(Math.PI * (u - a) / (1 - a));
        }
        public void applyBreath(double f)
        {
            if (breathBones().Count == 0) return;
            double s = (breathWave(f) - 0.5) * (D.breath.Num("amp", 0) / 100) * Math.PI / 180;
            var up = new V3(0, 1, 0);
            var right = modelForward().Cross(up).Normalize();
            Q bodyQ(int i) { int p = M.parent[i]; return p < 0 ? new Q() : wq(M.bones[p]).Multiply(M.restWQ[p].Clone().Invert()); }
            void pitch(int i, double deg) => rotateWorld(M.bones[i], axisAngleQ(right.Clone().ApplyQuaternion(bodyQ(i)), deg * s));
            double total = 0;
            foreach (var n in new[] { "Spine", "Chest", "UpperChest" })
            {
                int? i = M.H(n);
                if (i == null) continue;
                pitch(i.Value, BREATH_DEG[n]);
                total += BREATH_DEG[n];
            }
            var back = new[] { M.H("Neck"), M.H("Head") }.Where(i => i != null).Select(i => i.Value).ToList();
            foreach (var i in back) pitch(i, -total / back.Count);
            foreach (var side in new[] { "Left", "Right" })
            {
                int? i = M.H(side + "Shoulder"), c = M.H(side + "UpperArm");
                if (i == null || c == null) continue;
                var axis = wp(M.bones[c.Value]).Sub(wp(M.bones[i.Value])).Cross(up.Clone().ApplyQuaternion(bodyQ(i.Value)));
                if (axis.LengthSq() < 1e-12) continue;
                rotateWorld(M.bones[i.Value], axisAngleQ(axis.Normalize(), BREATH_DEG["Shoulder"] * s));
            }
        }

        // ---------- 動きの補正（MtPage.Nat.cs） ----------
        public static JObj natDefaults() { var o = new JObj(); o["foot"] = false; o["com"] = false; o["air"] = false; o["lag"] = false; o["lagAmt"] = 100.0; return o; }
    }
}
