using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace MotionTool
{
    /// <summary>
    /// シーンのアバターに付いている、FBX に無い見た目（衣装・髪・アクセ）をページに渡す形にする。
    /// メッシュは Unity が持っている物をそのまま書き出す（FBX の読み込みの設定や、着せ方の道具に左右されないように）。
    /// 衣装の骨は、素体の骨にぶら下げて動かす（揺れものも揺らさず、親の骨に付いてくる）。
    /// どの素体の骨に付けるかは、素体の骨の下にあればその骨、無ければ同じ名前の素体の骨（MA の Merge Armature の前後の文字は外す）。
    /// </summary>
    static class AvatarParts
    {
        [Serializable]
        public class Parts
        {
            /// <summary>
            /// 素体の骨の名前と、シーンでの位置（モデルのルートから、Unity の向きと単位）。ページはこれを自分の元のポーズに重ねて、Unity の空間 → ページの空間を決める。
            /// FBX でなくシーンの位置にしてあるのは、Armature ごと拡大した改変でも、衣装がページの素体にそろうように。
            /// </summary>
            public string[] refNames;
            public float[] refPos;
            public PartNode[] nodes;
            public PartMesh[] meshes;
            /// <summary>シーンで出ていない FBX のメッシュ（モデルのルートからのパス）。ページは最初から隠す。</summary>
            public string[] hide;
        }

        [Serializable]
        public class PartNode
        {
            public string name;
            /// <summary>付ける素体の骨の名前。空なら腰。</summary>
            public string driver;
            /// <summary>シーンでのモデルのルートからの行列（列ごとに 16 個）。</summary>
            public float[] m;
        }

        [Serializable]
        public class PartMesh
        {
            /// <summary>モデルのルートからのパス（表示タブの名前）。</summary>
            public string name;
            public string url;
            public int vertexCount;
            public int indexCount;
            /// <summary>このメッシュの骨（nodes の番号）。バイナリの骨の番号はこの並び。</summary>
            public int[] bones;
            public bool normals;
            public bool uv;
            public PartSub[] subs;
        }

        [Serializable]
        public class PartSub
        {
            public int start, count;
            /// <summary>メインテクスチャ（無ければ空）。</summary>
            public string tex;
            public float[] color;
        }

        public class Result
        {
            public Parts parts;
            /// <summary>"unity/part0.bin" など → 中身。</summary>
            public readonly List<KeyValuePair<string, byte[]>> files = new List<KeyValuePair<string, byte[]>>();
        }

        /// <summary>textureUrl: テクスチャ → ページから読むアドレス（渡せなければ null）。</summary>
        public static Result Build(GameObject model, GameObject instance, Func<Texture, string> textureUrl)
        {
            var res = new Result();
            var root = instance.transform;
            var modelRenderers = new Dictionary<string, Renderer>();
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
                modelRenderers[AnimationUtility.CalculateTransformPath(r.transform, model.transform)] = r;

            // 素体の骨（FBX のメッシュが使う骨の、シーンの物）
            var bodyBones = new HashSet<Transform>();
            var bodyByName = new Dictionary<string, Transform>();
            var refNames = new List<string>();
            var refPos = new List<float>();
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in r.bones)
                {
                    if (b == null || !b.IsChildOf(model.transform)) continue;
                    var s = root.Find(AnimationUtility.CalculateTransformPath(b, model.transform));
                    if (s == null || !bodyBones.Add(s)) continue;
                    if (!bodyByName.ContainsKey(s.name)) bodyByName[s.name] = s;
                    var p = root.InverseTransformPoint(s.position);
                    refNames.Add(s.name);
                    refPos.Add(p.x); refPos.Add(p.y); refPos.Add(p.z);
                }
            var constrained = ConstraintSources(root);
            Transform hips = null;
            var animator = instance.GetComponent<Animator>();
            if (animator != null && animator.isHuman) hips = animator.GetBoneTransform(HumanBodyBones.Hips);

            var nodes = new List<PartNode>();
            var nodeOf = new Dictionary<Transform, int>();
            int NodeOf(Transform t)
            {
                if (nodeOf.TryGetValue(t, out int k)) return k;
                var d = Driver(t, root, bodyBones, bodyByName, constrained, 0) ?? hips;
                var m = root.worldToLocalMatrix * t.localToWorldMatrix;
                var a = new float[16];
                for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++) a[c * 4 + r] = m[r, c];
                nodes.Add(new PartNode { name = t.name, driver = d != null ? d.name : "", m = a });
                return nodeOf[t] = nodes.Count - 1;
            }

            var meshes = new List<PartMesh>();
            var hide = new List<string>();
            foreach (var kv in modelRenderers)
            {
                var s = root.Find(kv.Key);
                var sr = s != null ? s.GetComponent<Renderer>() : null;
                if (!Shown(sr, root) || MeshOf(sr) != MeshOf(kv.Value)) hide.Add(kv.Key);
            }
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || !Shown(r, root)) continue;
                var mesh = MeshOf(r);
                if (mesh == null || mesh.vertexCount == 0) continue;
                string path = AnimationUtility.CalculateTransformPath(r.transform, root);
                // FBX のままのメッシュはページが FBX から出す
                if (modelRenderers.TryGetValue(path, out var mr) && MeshOf(mr) == mesh) continue;
                var pm = new PartMesh { name = path, url = "unity/part" + meshes.Count + ".bin" };
                byte[] bin;
                try { bin = MeshBytes(r, mesh, pm, NodeOf); }
                catch (Exception e)
                {
                    Debug.LogWarning("[SisMotionTooL] メッシュを渡せません: " + path + "\n" + e.Message);
                    continue;
                }
                var mats = r.sharedMaterials;
                for (int i = 0; i < pm.subs.Length && i < mats.Length; i++)
                {
                    var mat = mats[i];
                    if (mat == null) continue;
                    var tex = MainTexture(mat);
                    pm.subs[i].tex = tex != null ? textureUrl(tex) ?? "" : "";
                    var col = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                    pm.subs[i].color = new[] { col.r, col.g, col.b, col.a };
                }
                res.files.Add(new KeyValuePair<string, byte[]>(pm.url, bin));
                meshes.Add(pm);
            }
            res.parts = new Parts
            {
                refNames = refNames.ToArray(), refPos = refPos.ToArray(),
                nodes = nodes.ToArray(), meshes = meshes.ToArray(), hide = hide.ToArray(),
            };
            return res;
        }

        /// <summary>
        /// Unity の中のウィンドウ用。シーンのアバターの、素体の骨でない物（衣装の骨など）→ 付いて動く素体の骨（Build の nodes の driver と同じ。無ければ腰）。
        /// 素体の骨は入れない
        /// </summary>
        public static Dictionary<Transform, Transform> Drivers(GameObject model, GameObject instance)
        {
            var root = instance.transform;
            var bodyBones = new HashSet<Transform>();
            var bodyByName = new Dictionary<string, Transform>();
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in r.bones)
                {
                    if (b == null || !b.IsChildOf(model.transform)) continue;
                    var s = root.Find(AnimationUtility.CalculateTransformPath(b, model.transform));
                    if (s == null || !bodyBones.Add(s)) continue;
                    if (!bodyByName.ContainsKey(s.name)) bodyByName[s.name] = s;
                }
            var constrained = ConstraintSources(root);
            Transform hips = null;
            var animator = instance.GetComponent<Animator>();
            if (animator != null && animator.isHuman) hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            var o = new Dictionary<Transform, Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == root || bodyBones.Contains(t)) continue;
                var d = Driver(t, root, bodyBones, bodyByName, constrained, 0) ?? hips;
                if (d != null) o[t] = d;
            }
            return o;
        }

        /// <summary>アバターの中で出ているか（オフ・EditorOnly は出ていない扱い）。アバター自体がオフでも、中の物の見え方で決める。</summary>
        static bool Shown(Renderer r, Transform root)
        {
            if (r == null || !r.enabled) return false;
            for (var t = r.transform; t != null && t != root; t = t.parent) if (!t.gameObject.activeSelf || t.CompareTag("EditorOnly")) return false;
            return true;
        }

        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer s) return s.sharedMesh;
            var f = r != null ? r.GetComponent<MeshFilter>() : null;
            return f != null ? f.sharedMesh : null;
        }

        static Texture MainTexture(Material m)
        {
            foreach (var name in new[] { "_MainTex", "_BaseMap" })
                if (m.HasProperty(name) && m.GetTexture(name) != null) return m.GetTexture(name);
            return null;
        }

        /// <summary>
        /// t が付いて動く素体の骨。上にたどって、素体の骨があればそれ。
        /// 途中に、コンストレイントで動かしている物・MA の Bone Proxy・素体の骨と同じ名前の物（Merge Armature などで合わせる衣装の骨）があれば、その相手。
        /// </summary>
        static Transform Driver(Transform t, Transform root, HashSet<Transform> bodyBones, Dictionary<string, Transform> bodyByName, Dictionary<Transform, Transform> constrained, int depth)
        {
            if (depth > 8) return null; // コンストレイントの輪
            for (var x = t; x != null && x != root; x = x.parent)
            {
                if (bodyBones.Contains(x)) return x;
                if (constrained.TryGetValue(x, out var src) && src != x && src.IsChildOf(root)) return Driver(src, root, bodyBones, bodyByName, constrained, depth + 1);
                var proxy = BoneProxyTarget(x);
                if (proxy != null && proxy != x && proxy.IsChildOf(root)) return Driver(proxy, root, bodyBones, bodyByName, constrained, depth + 1);
                if (bodyByName.TryGetValue(StripMerge(x), out var b)) return b;
            }
            return null;
        }

        /// <summary>
        /// コンストレイントで動かしている物 → いちばん重みの大きい元。Unity のコンストレイントと、VRChat のコンストレイント（型を参照せずに中身を読む）。
        /// 動かす先（TargetTransform）が別に決めてあればそちら。オフの物は数えない。
        /// </summary>
        static Dictionary<Transform, Transform> ConstraintSources(Transform root)
        {
            var map = new Dictionary<Transform, Transform>();
            foreach (var c in root.GetComponentsInChildren<Component>(true))
            {
                if (c == null) continue;
                Transform target = c.transform, best = null;
                float bestW = 0f;
                if (c is UnityEngine.Animations.IConstraint uc)
                {
                    if (!uc.constraintActive || !((Behaviour)c).enabled) continue;
                    for (int i = 0; i < uc.sourceCount; i++)
                    {
                        var src = uc.GetSource(i);
                        if (src.sourceTransform != null && src.weight > bestW) { bestW = src.weight; best = src.sourceTransform; }
                    }
                }
                else if (c.GetType().Name.StartsWith("VRC") && c.GetType().Name.EndsWith("Constraint"))
                {
                    if (c is Behaviour bh && !bh.enabled) continue;
                    var so = new SerializedObject(c);
                    var active = so.FindProperty("IsActive");
                    if (active != null && !active.boolValue) continue;
                    var tt = so.FindProperty("TargetTransform");
                    if (tt != null && tt.objectReferenceValue is Transform tr) target = tr;
                    for (int i = 0; ; i++)
                    {
                        var st = so.FindProperty($"Sources.source{i}.SourceTransform");
                        if (st == null) break;
                        var w = so.FindProperty($"Sources.source{i}.Weight");
                        float wv = w != null ? w.floatValue : 1f;
                        if (st.objectReferenceValue is Transform sx && wv > bestW) { bestW = wv; best = sx; }
                    }
                    // 多いときは overflowList に続く
                    var over = so.FindProperty("Sources.overflowList");
                    if (over != null && over.isArray)
                        for (int i = 0; i < over.arraySize; i++)
                        {
                            var e = over.GetArrayElementAtIndex(i);
                            var sx = e.FindPropertyRelative("SourceTransform")?.objectReferenceValue as Transform;
                            var w = e.FindPropertyRelative("Weight");
                            float wv = w != null ? w.floatValue : 1f;
                            if (sx != null && wv > bestW) { bestW = wv; best = sx; }
                        }
                }
                else continue;
                if (best != null && !map.ContainsKey(target)) map[target] = best;
            }
            return map;
        }

        /// <summary>MA の Merge Armature の prefix / suffix を外した名前（MA が無ければそのまま）。</summary>
        static string StripMerge(Transform x)
        {
            string name = x.name;
            for (var p = x; p != null; p = p.parent)
            {
                var c = Component(p, "ModularAvatarMergeArmature");
                if (c == null) continue;
                string pre = Member(c, "prefix") as string, suf = Member(c, "suffix") as string;
                if (!string.IsNullOrEmpty(pre) && name.StartsWith(pre)) name = name.Substring(pre.Length);
                if (!string.IsNullOrEmpty(suf) && name.EndsWith(suf)) name = name.Substring(0, name.Length - suf.Length);
                break;
            }
            return name;
        }

        static Transform BoneProxyTarget(Transform x)
        {
            var c = Component(x, "ModularAvatarBoneProxy");
            return c != null ? Member(c, "target") as Transform : null;
        }

        /// <summary>型の名前で探す（MA を参照に入れずに読むため）。</summary>
        static Component Component(Transform t, string typeName)
        {
            foreach (var c in t.GetComponents<Component>()) if (c != null && c.GetType().Name == typeName) return c;
            return null;
        }

        static object Member(Component c, string name)
        {
            try
            {
                var type = c.GetType();
                var f = type.GetField(name);
                if (f != null) return f.GetValue(c);
                var p = type.GetProperty(name);
                return p != null ? p.GetValue(c) : null;
            }
            catch (Exception) { return null; }
        }

        /// <summary>
        /// 位置 f32×3、法線 f32×3、UV f32×2、骨の番号 u16×4、重み f32×4、バインドポーズ f32×16（骨ごと、列ごと）、三角形 u32。
        /// シェイプキーは今の値で焼き込む。骨の無いメッシュは、置いてある物 1 つを骨にする。
        /// </summary>
        static byte[] MeshBytes(Renderer r, Mesh mesh, PartMesh pm, Func<Transform, int> nodeOf)
        {
            int n = mesh.vertexCount;
            var pos = mesh.vertices;
            var nrm = mesh.normals;
            bool hasN = nrm != null && nrm.Length == n;
            var uv = mesh.uv;
            bool hasUv = uv != null && uv.Length == n;
            var smr = r as SkinnedMeshRenderer;
            if (smr != null) BakeShapes(smr, mesh, pos, hasN ? nrm : null);

            Transform[] bones;
            Matrix4x4[] binds;
            BoneWeight[] weights = null;
            if (smr != null && smr.bones.Length > 0 && mesh.bindposes.Length == smr.bones.Length && mesh.boneWeights.Length == n)
            {
                bones = (Transform[])smr.bones.Clone();
                binds = mesh.bindposes;
                weights = mesh.boneWeights;
                // 骨が抜けているときは、メッシュの置いてある所で代える
                for (int i = 0; i < bones.Length; i++) if (bones[i] == null) bones[i] = smr.rootBone != null ? smr.rootBone : r.transform;
            }
            else
            {
                bones = new[] { r.transform };
                binds = new[] { Matrix4x4.identity };
            }
            pm.bones = new int[bones.Length];
            for (int i = 0; i < bones.Length; i++) pm.bones[i] = nodeOf(bones[i]);

            var subs = new List<PartSub>();
            var tris = new List<int>();
            for (int s = 0; s < mesh.subMeshCount; s++)
            {
                var sub = new PartSub { start = tris.Count, color = new[] { 1f, 1f, 1f, 1f }, tex = "" };
                if (mesh.GetTopology(s) == MeshTopology.Triangles) tris.AddRange(mesh.GetTriangles(s));
                sub.count = tris.Count - sub.start;
                subs.Add(sub);
            }
            pm.subs = subs.ToArray();
            pm.vertexCount = n;
            pm.indexCount = tris.Count;
            pm.normals = hasN;
            pm.uv = hasUv;

            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                foreach (var v in pos) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
                if (hasN) foreach (var v in nrm) { w.Write(v.x); w.Write(v.y); w.Write(v.z); }
                if (hasUv) foreach (var v in uv) { w.Write(v.x); w.Write(v.y); }
                for (int i = 0; i < n; i++)
                {
                    if (weights == null) { w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); w.Write((ushort)0); continue; }
                    var b = weights[i];
                    w.Write((ushort)b.boneIndex0); w.Write((ushort)b.boneIndex1); w.Write((ushort)b.boneIndex2); w.Write((ushort)b.boneIndex3);
                }
                for (int i = 0; i < n; i++)
                {
                    if (weights == null) { w.Write(1f); w.Write(0f); w.Write(0f); w.Write(0f); continue; }
                    var b = weights[i];
                    w.Write(b.weight0); w.Write(b.weight1); w.Write(b.weight2); w.Write(b.weight3);
                }
                foreach (var m in binds) for (int c = 0; c < 4; c++) for (int k = 0; k < 4; k++) w.Write(m[k, c]);
                foreach (int i in tris) w.Write(i);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>シェイプキーを今の値で足し込む（フレームが複数あるときは、前後のフレームのあいだを線形に）。</summary>
        static void BakeShapes(SkinnedMeshRenderer r, Mesh mesh, Vector3[] pos, Vector3[] nrm)
        {
            int n = mesh.vertexCount;
            var dv = new Vector3[n];
            var dn = new Vector3[n];
            var dt = new Vector3[n];
            var dv2 = new Vector3[n];
            var dn2 = new Vector3[n];
            for (int s = 0; s < mesh.blendShapeCount; s++)
            {
                float wgt = r.GetBlendShapeWeight(s);
                if (Mathf.Abs(wgt) < 1e-4f) continue;
                int frames = mesh.GetBlendShapeFrameCount(s);
                if (frames == 0) continue;
                // 使うフレーム a と b、b の割合 t（a が -1 なら 0 から）
                int a = -1, b = 0;
                float t;
                float w0 = mesh.GetBlendShapeFrameWeight(s, 0);
                if (frames == 1 || wgt <= w0) { b = 0; t = Mathf.Abs(w0) > 1e-6f ? wgt / w0 : 0f; }
                else
                {
                    b = frames - 1;
                    for (int k = 1; k < frames; k++) if (wgt <= mesh.GetBlendShapeFrameWeight(s, k)) { b = k; break; }
                    a = b - 1;
                    float wa = mesh.GetBlendShapeFrameWeight(s, a), wb = mesh.GetBlendShapeFrameWeight(s, b);
                    t = Mathf.Abs(wb - wa) > 1e-6f ? (wgt - wa) / (wb - wa) : 1f;
                }
                mesh.GetBlendShapeFrameVertices(s, b, dv, dn, dt);
                if (a >= 0) mesh.GetBlendShapeFrameVertices(s, a, dv2, dn2, dt);
                for (int i = 0; i < n; i++)
                {
                    var va = a >= 0 ? dv2[i] : Vector3.zero;
                    pos[i] += va + (dv[i] - va) * t;
                    if (nrm != null)
                    {
                        var na = a >= 0 ? dn2[i] : Vector3.zero;
                        nrm[i] += na + (dn[i] - na) * t;
                    }
                }
            }
        }
    }
}
