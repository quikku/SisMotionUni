using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MotionTool.Native
{
    /// <summary>
    /// 3D 表示。シーンのアバターを複製して PreviewRenderUtility で描く（元のシーンは触らない）。
    /// 計算は全部ページ（three.js の向きと単位）でして、ここで描く直前に Unity に写す: 位置 (-x, y, z)、回転 (x, -y, -z, w)。
    /// ページと Unity の大きさ・原点の違いは、元のポーズの骨の位置を重ねて決める（拡大と平行移動だけ）
    /// </summary>
    public sealed class MtAvatarView : IDisposable
    {
        PreviewRenderUtility pru;
        GameObject dup;
        Transform dupRoot;
        /// <summary>ページの骨 → 複製の Transform（無ければ null）</summary>
        Transform[] boneT;
        Quaternion[] urest;
        Vector3[] urestPos;
        int[] order;
        readonly Dictionary<Transform, int> boneOf = new Dictionary<Transform, int>();
        Vector3 uBar; V3 pBar = new V3(); double k = 1;
        public readonly List<Renderer> renderers = new List<Renderer>();
        readonly List<bool> shownInScene = new List<bool>();
        public readonly List<string> labels = new List<string>();
        readonly Dictionary<string, (SkinnedMeshRenderer r, int idx)> shapeOf = new Dictionary<string, (SkinnedMeshRenderer, int)>();
        Mesh gridMesh; string gridFirst;
        double gridBuiltSize = -1; int gridBuiltDiv = -1;
        Material gridMat;
        public string error;

        // シーンに重ねて描くとき（小物と合わせる用）: 複製はシーンの中の見えない入れ物に置き、描く間だけ写す
        Transform sceneHolder;
        UnityEngine.Camera sceneCam;
        RenderTexture sceneRT;
        Renderer[] origRenderers, dupRenderers;
        bool[] origOff;
        public bool InScene => sceneHolder != null;
        bool builtInScene;
        /// <summary>シーンを閉じるなどで複製が消えた</summary>
        public bool Lost => dup == null || builtInScene && sceneHolder == null || host != null && host.Lost;

        // 相手役（2 体目）: 自分の描く物を持たず、1 体目（host）の絵の中に描く。置き場所は 1 体目の場所で
        MtAvatarView host;
        public MtAvatarView guest;
        float scaleRatio = 1;
        MtAvatarView H => host ?? this;
        /// <summary>今の 1 体目の場所 → 1 体目の場所（2 体目を動かしているときに、置き場所の分だけずらす）</summary>
        M4 first = new M4(); Q firstQ = new Q(); string firstKey = "";
        public void SetFirst(M4 m)
        {
            first = m.Clone();
            V3 p = new V3(), sc = new V3(); firstQ = new Q();
            m.Decompose(p, firstQ, sc);
            firstKey = string.Join(",", m.e.Select(x => x.ToString("R")));
        }
        V3 F(V3 p) => p.Clone().ApplyMatrix4(first);
        V3 FD(V3 d) => d.Clone().ApplyQuaternion(firstQ);
        Vector3 Map(V3 p) => H.W(H.Pos(H.F(p)));
        Quaternion MapR(Q q) => H.WR(Rot(H.firstQ.Clone().Multiply(q)));

        /// <summary>シーンに重ねて描けるか（シーンに置いたアバターだけ）</summary>
        public static bool CanUseScene(GameObject instance) => instance != null && !EditorUtility.IsPersistent(instance) && instance.scene.IsValid() && instance.scene.isLoaded;

        public bool Build(MtPage pg, GameObject model, GameObject instance, bool inScene = false, MtAvatarView hostView = null)
        {
            var M = pg.M;
            host = hostView;
            if (host == null) pru = new PreviewRenderUtility();
            if (pru != null) {
            pru.camera.clearFlags = CameraClearFlags.SolidColor;
            pru.camera.backgroundColor = new Color32(0x2a, 0x2c, 0x30, 255);
            pru.camera.fieldOfView = 35;
            pru.camera.allowHDR = false;
            pru.camera.allowMSAA = true;
            }

            // 動かない入れ物（プレビュー用のシーン）の中で複製する。Awake・OnEnable を走らせないように、入れ物は切っておく
            var holderScene = EditorSceneManager.NewPreviewScene();
            var holder = new GameObject("holder");
            SceneManager.MoveGameObjectToScene(holder, holderScene);
            holder.SetActive(false);
            var drivers = AvatarPartsBridge.Drivers(model, instance);
            dup = UnityEngine.Object.Instantiate(instance, holder.transform);
            dup.name = instance.name;
            dupRoot = dup.transform;
            dupRoot.localPosition = Vector3.zero; dupRoot.localRotation = Quaternion.identity;
            // 元と複製を同じパスで結ぶ
            var dupOf = new Dictionary<Transform, Transform>();
            Pair(instance.transform, dupRoot, dupOf);
            // 出ていない物（オフ・EditorOnly）は描かない（ページは渡されない）
            foreach (var r in dup.GetComponentsInChildren<Renderer>(true))
                for (var t = r.transform; t != null && t != dupRoot; t = t.parent) if (t.CompareTag("EditorOnly")) { r.enabled = false; break; }
            StripComponents(dup);
            // 肌の行列はふつう 1 フレームに 1 回しか計算されず、骨を動かした直後の描画が 1 つ前の姿になる。描くたびに計算させる
            foreach (var s in dup.GetComponentsInChildren<SkinnedMeshRenderer>(true)) { s.forceMatrixRecalculationPerRender = true; s.updateWhenOffscreen = true; }

            // ページの骨 → 複製の骨（FBX のルートからのパス）
            boneT = new Transform[M.bones.Count];
            for (int i = 0; i < M.bones.Count; i++)
            {
                string path = PagePath(M, i);
                if (path == null) continue;
                var mt = model.transform.Find(path);
                var it = instance.transform.Find(path);
                if (mt == null || it == null || !dupOf.TryGetValue(it, out var dt)) continue;
                boneT[i] = dt;
                boneOf[dt] = i;
            }
            // 衣装の骨などは、付いて動く素体の骨の子にする（ページの部品と同じ。形は崩さずに付いて動く）
            var moves = new List<(Transform t, Transform d)>();
            foreach (var kv in drivers)
            {
                if (!dupOf.TryGetValue(kv.Key, out var t) || !dupOf.TryGetValue(kv.Value, out var d)) continue;
                if (boneOf.ContainsKey(t) || d.IsChildOf(t) || t.parent == d) continue;
                moves.Add((t, d));
            }
            foreach (var (t, d) in moves) t.SetParent(d, true);

            // 元のポーズ: 人型の骨は FBX の値（ページの元のポーズと同じ）
            var animator = instance.GetComponent<Animator>();
            if (animator != null && animator.isHuman)
                for (var hb = HumanBodyBones.Hips; hb < HumanBodyBones.LastBone; hb++)
                {
                    var ht = animator.GetBoneTransform(hb);
                    if (ht == null || !dupOf.TryGetValue(ht, out var dt)) continue;
                    var mt = model.transform.Find(AnimationUtility.CalculateTransformPath(ht, instance.transform));
                    if (mt == null) continue;
                    dt.localRotation = mt.localRotation;
                    dt.localPosition = mt.localPosition;
                }
            urest = new Quaternion[M.bones.Count];
            urestPos = new Vector3[M.bones.Count];
            var used = new List<int>();
            for (int i = 0; i < M.bones.Count; i++)
            {
                if (boneT[i] == null) continue;
                urest[i] = boneT[i].rotation;
                urestPos[i] = boneT[i].position;
                used.Add(i);
            }
            order = used.OrderBy(i => M.depth[i]).ToArray();
            // ページ → Unity の大きさと原点（元のポーズで重ねる）
            if (used.Count == 0) { error = "骨が合いません"; return false; }
            pBar = new V3(); uBar = Vector3.zero;
            foreach (var i in used) { pBar.Add(M.restWP[i]); uBar += urestPos[i]; }
            pBar.MultiplyScalar(1.0 / used.Count); uBar /= used.Count;
            double num = 0, den = 0;
            foreach (var i in used)
            {
                var p = M.restWP[i].Clone().Sub(pBar);
                var u = urestPos[i] - uBar;
                num += -p.x * u.x + p.y * u.y + p.z * u.z;
                den += p.LengthSq();
            }
            k = den > 1e-12 ? num / den : 1;
            if (!(k > 1e-6)) k = 1;

            // メッシュ（表示タブ）とシェイプキー
            var modelRenderers = new Dictionary<string, Renderer>();
            foreach (var r in model.GetComponentsInChildren<Renderer>(true)) modelRenderers[AnimationUtility.CalculateTransformPath(r.transform, model.transform)] = r;
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer) || !dupOf.TryGetValue(r.transform, out var dt)) continue;
                var dr = dt.GetComponent<Renderer>();
                if (dr == null) continue;
                bool shown = Shown(r, instance.transform);
                if (!shown) continue;
                string path = AnimationUtility.CalculateTransformPath(r.transform, instance.transform);
                bool fbx = modelRenderers.TryGetValue(path, out var mr) && MeshOf(mr) == MeshOf(r);
                renderers.Add(dr);
                shownInScene.Add(shown);
                labels.Add(fbx ? r.name : path);
            }
            foreach (var s in M.shapes)
            {
                var t = dupRoot.Find(s.path);
                var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
                if (smr == null || smr.sharedMesh == null) continue;
                int idx = smr.sharedMesh.GetBlendShapeIndex(s.name);
                if (idx >= 0) shapeOf[s.id] = (smr, idx);
            }

            if (host != null)
            {
                // 1 体目の絵の中に置く。大きさは 1 体目の倍率にそろえる
                scaleRatio = (float)(host.k / k);
                if (host.sceneHolder != null)
                {
                    dupRoot.SetParent(host.sceneHolder, false);
                    foreach (var t in dup.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
                }
                else dupRoot.SetParent(null, false);
                dupRoot.localScale = Vector3.one * scaleRatio;
                UnityEngine.Object.DestroyImmediate(holder);
                if (host.sceneHolder == null) host.pru.AddSingleGO(dup);
                EditorSceneManager.ClosePreviewScene(holderScene);
                dup.SetActive(true);
                dupRenderers = dup.GetComponentsInChildren<Renderer>(true);
                if (host.sceneHolder != null)
                {
                    foreach (var r in dupRenderers) r.forceRenderingOff = true;
                    origRenderers = CanUseScene(instance) ? instance.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                    origOff = new bool[origRenderers.Length];
                }
                return true;
            }
            if (inScene && CanUseScene(instance))
            {
                // 入れ物はシーンのアバターと同じ所。保存されず、ヒエラルキーにも出ない
                var it = instance.transform;
                builtInScene = true;
                var h = EditorUtility.CreateGameObjectWithHideFlags("MotionTool View", HideFlags.HideAndDontSave);
                sceneHolder = h.transform;
                sceneHolder.SetPositionAndRotation(it.position, it.rotation);
                var ls = it.localScale; var lossy = it.lossyScale;
                sceneHolder.localScale = new Vector3(Div(lossy.x, ls.x), Div(lossy.y, ls.y), Div(lossy.z, ls.z));
                dupRoot.SetParent(sceneHolder, false);
                foreach (var t in dup.GetComponentsInChildren<Transform>(true)) t.gameObject.hideFlags = HideFlags.HideAndDontSave;
                UnityEngine.Object.DestroyImmediate(holder);
                EditorSceneManager.ClosePreviewScene(holderScene);
                dup.SetActive(true);
                // 描く間のほかは、シーンビューにもゲームビューにも出さない
                dupRenderers = dup.GetComponentsInChildren<Renderer>(true);
                foreach (var r in dupRenderers) r.forceRenderingOff = true;
                origRenderers = instance.GetComponentsInChildren<Renderer>(true);
                origOff = new bool[origRenderers.Length];
                var cg = EditorUtility.CreateGameObjectWithHideFlags("MotionTool Camera", HideFlags.HideAndDontSave, typeof(UnityEngine.Camera));
                sceneCam = cg.GetComponent<UnityEngine.Camera>();
                sceneCam.enabled = false;
                sceneCam.clearFlags = CameraClearFlags.Skybox;
                sceneCam.backgroundColor = new Color32(0x2a, 0x2c, 0x30, 255);
                sceneCam.allowHDR = false;
                sceneCam.allowMSAA = true;
            }
            else
            {
                dupRoot.SetParent(null, false);
                UnityEngine.Object.DestroyImmediate(holder);
                pru.AddSingleGO(dup);
                EditorSceneManager.ClosePreviewScene(holderScene);
                dup.SetActive(true);
                dupRenderers = dup.GetComponentsInChildren<Renderer>(true);
            }

            // 光: HemisphereLight(0xffffff, 0x50505a, 2.2) と DirectionalLight(0xffffff, 1.4) を (1, 2, 3) から
            pru.lights[0].type = LightType.Directional;
            pru.lights[0].intensity = 1.0f;
            pru.lights[0].color = Color.white;
            pru.lights[0].transform.rotation = Quaternion.LookRotation(-new Vector3(-1, 2, 3).normalized);
            pru.lights[1].intensity = 0;
            pru.ambientColor = new Color(0.62f, 0.62f, 0.64f);

            gridMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            gridMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.LessEqual);
            gridMat.SetInt("_ZWrite", 0);
            gridMat.SetInt("_Cull", 0);
            return true;
        }

        static float Div(float a, float b) => Mathf.Abs(b) > 1e-12f ? a / b : 1;

        /// <summary>このアバターのページの点 → シーンの点（アバターが it の所に立っているとして。シーンに重ねて描くときと同じ写し方）</summary>
        public Vector3 SceneWorld(Transform it, V3 p)
        {
            var ps = it.parent != null ? it.parent.lossyScale : Vector3.one;
            var local = uBar + (float)k * new Vector3((float)-(p.x - pBar.x), (float)(p.y - pBar.y), (float)(p.z - pBar.z));
            return it.position + it.rotation * Vector3.Scale(ps, local);
        }
        /// <summary>SceneWorld の逆</summary>
        public V3 PageOfScene(Transform it, Vector3 w)
        {
            var ps = it.parent != null ? it.parent.lossyScale : Vector3.one;
            var local = Quaternion.Inverse(it.rotation) * (w - it.position);
            local = new Vector3(Div(local.x, ps.x), Div(local.y, ps.y), Div(local.z, ps.z));
            var v = (local - uBar) / (float)k;
            return new V3(-v.x, v.y, v.z).Add(pBar);
        }

        // 複製の置き場所（シーンに重ねるときは入れ物の中）→ 世界
        Vector3 W(Vector3 p) => sceneHolder != null ? sceneHolder.TransformPoint(p) : p;
        Quaternion WR(Quaternion q) => sceneHolder != null ? sceneHolder.rotation * q : q;
        float WS => sceneHolder != null ? sceneHolder.lossyScale.y : 1;

        static void Pair(Transform a, Transform b, Dictionary<Transform, Transform> map)
        {
            map[a] = b;
            for (int c = 0; c < a.childCount && c < b.childCount; c++) Pair(a.GetChild(c), b.GetChild(c), map);
        }

        /// <summary>FBX のルートからのパス（ページの「ルート」は飛ばす）。ページだけの物は null</summary>
        static string PagePath(Model M, int i)
        {
            var parts = new List<string>();
            for (var n = M.bones[i]; n != null && n != M.root; n = n.parent)
            {
                if (i == M.rootBone && n == M.bones[i]) return null;
                if (M.index.TryGetValue(n, out int j) && j == M.rootBone) continue;
                parts.Add(!string.IsNullOrEmpty(n.originalName) ? n.originalName : n.name);
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>見た目（Transform・SkinnedMeshRenderer・MeshRenderer・MeshFilter）のほかは外す。ほかの物に要る物（RequireComponent）は後に回す</summary>
        static void StripComponents(GameObject go)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) GameObjectUtility.RemoveMonoBehavioursWithMissingScript(t.gameObject);
            static bool Keep(Component c) => c is Transform || c is SkinnedMeshRenderer || c is MeshRenderer || c is MeshFilter;
            for (int pass = 0; pass < 10; pass++)
            {
                bool left = false;
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                {
                    var all = t.GetComponents<Component>();
                    foreach (var c in all)
                    {
                        if (c == null || Keep(c)) continue;
                        if (Required(c, all)) { left = true; continue; }
                        UnityEngine.Object.DestroyImmediate(c);
                    }
                }
                if (!left) break;
            }
        }

        static bool Required(Component c, Component[] all)
        {
            var ct = c.GetType();
            foreach (var o in all)
            {
                if (o == null || o == c) continue;
                foreach (RequireComponent rq in o.GetType().GetCustomAttributes(typeof(RequireComponent), true))
                    foreach (var rt in new[] { rq.m_Type0, rq.m_Type1, rq.m_Type2 })
                        if (rt != null && rt.IsAssignableFrom(ct)) return true;
            }
            return false;
        }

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

        // ---------------- ページ → Unity ----------------

        public Vector3 Pos(V3 p) => uBar + (float)k * new Vector3((float)-(p.x - pBar.x), (float)(p.y - pBar.y), (float)(p.z - pBar.z));
        public static Vector3 Dir(V3 d) => new Vector3((float)-d.x, (float)d.y, (float)d.z);
        public static Quaternion Rot(Q q) => new Quaternion((float)q.x, (float)-q.y, (float)-q.z, (float)q.w);
        public V3 PagePos(Vector3 u) { var v = (u - uBar) / (float)k; return new V3(-v.x, v.y, v.z).Add(pBar); }

        /// <summary>今のページの骨（描く姿）を複製に写す</summary>
        /// <summary>M の骨（描く姿）を複製に写す。M は 1 体目か相手役（今動かしているほうの場所で）</summary>
        public void ApplyPose(Model M, List<ViewMesh> meshes, bool visible = true)
        {
            // 入れ物（骨の無いメッシュはこれに付いて動く）
            dupRoot.position = Map(MtPage.wp(M.root)) - H.W(H.Pos(new V3())) + H.W(Vector3.zero);
            dupRoot.rotation = MapR(MtPage.wq(M.root));
            foreach (var i in order)
            {
                var t = boneT[i];
                var b = M.bones[i];
                var w = MtPage.wq(b).Multiply(M.restWQ[i].Clone().Invert());
                t.rotation = (MapR(w) * urest[i]).normalized;
                int p = M.parent[i];
                bool moved = i == M.hips || i == M.rootBone || p < 0 || boneT[p] == null || b.position.DistanceTo(M.restP[i]) > 1e-9 * M.size;
                if (moved) t.position = Map(MtPage.wp(b));
            }
            foreach (var s in M.shapes)
                if (shapeOf.TryGetValue(s.id, out var e)) e.r.SetBlendShapeWeight(e.idx, (float)(s.mesh.morphTargetInfluences[s.idx] * 100));
            for (int k2 = 0; k2 < renderers.Count; k2++) renderers[k2].enabled = visible && (k2 >= meshes.Count || meshes[k2].visible);
        }

        /// <summary>肌に効いている骨（重み 0.01 より大きい、4 つまで）。人型でないモデルの脚を見分けるのに使う</summary>
        public HashSet<int> WeightedBones()
        {
            var o = new HashSet<int>();
            foreach (var r in renderers)
            {
                if (!(r is SkinnedMeshRenderer s) || s.sharedMesh == null) continue;
                var bones = s.bones; var mesh = s.sharedMesh;
                var counts = mesh.GetBonesPerVertex(); var weights = mesh.GetAllBoneWeights();
                int at = 0;
                for (int v = 0; v < counts.Length; v++)
                {
                    for (int kk = 0; kk < counts[v]; kk++)
                    {
                        var w = weights[at + kk];
                        if (kk < 4 && w.weight > 0.01f && w.boneIndex < bones.Length && bones[w.boneIndex] != null && boneOf.TryGetValue(bones[w.boneIndex], out int i)) o.Add(i);
                    }
                    at += counts[v];
                }
            }
            return o;
        }

        public void SetCamera(MtPage pg, float aspect)
        {
            var c = pg.camera;
            var cam = sceneCam != null ? sceneCam : pru.camera;
            cam.transform.position = W(Pos(F(c.position)));
            var fwd = FD(new V3(0, 0, -1).ApplyQuaternion(c.quaternion));
            var up = FD(new V3(0, 1, 0).ApplyQuaternion(c.quaternion));
            cam.transform.rotation = WR(Quaternion.LookRotation(Dir(fwd), Dir(up)));
            cam.fieldOfView = (float)c.fov;
            cam.nearClipPlane = (float)(c.near * k * WS);
            cam.farClipPlane = (float)(c.far * k * WS);
            cam.aspect = aspect;
        }

        /// <summary>GridHelper(size, div, 0x5a5a5a, 0x3a3a3a) を、ページの床（y = 0）に</summary>
        void BuildGrid(double size, int div)
        {
            if (gridMesh != null && size == gridBuiltSize && div == gridBuiltDiv && gridFirst == firstKey) return;
            gridBuiltSize = size; gridBuiltDiv = div; gridFirst = firstKey;
            if (gridMesh == null) gridMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            gridMesh.Clear();
            var v = new List<Vector3>(); var col = new List<Color>(); var idx = new List<int>();
            double center = div / 2.0, step = size / div, half = size / 2;
            var c1 = new Color32(0x5a, 0x5a, 0x5a, 255); var c2 = new Color32(0x3a, 0x3a, 0x3a, 255);
            for (int i = 0; i <= div; i++)
            {
                double kk = -half + i * step;
                Color c = i == center ? (Color)c1 : c2;
                if (QualitySettings.activeColorSpace == ColorSpace.Linear) c = c.linear;
                foreach (var p in new[] { new V3(-half, 0, kk), new V3(half, 0, kk), new V3(kk, 0, -half), new V3(kk, 0, half) })
                { idx.Add(v.Count); v.Add(Pos(F(p))); col.Add(c); }
            }
            gridMesh.SetVertices(v); gridMesh.SetColors(col); gridMesh.SetIndices(idx.ToArray(), MeshTopology.Lines, 0);
            gridMesh.RecalculateBounds();
        }

        /// <summary>描く。rect は GUI の点。返り値の絵を GUI に貼る</summary>
        /// <summary>
        /// 描く。rect は GUI の点。返り値の絵を GUI に貼る。
        /// ghost: 相手役を半透明にする。相手役なしの絵を under に写し、相手役ありの絵を 0.4 の濃さで重ねてもらう
        /// （three.js の opacity 0.4・depthWrite なしと同じく、相手役は手前にある所だけ混ざる）
        /// </summary>
        public Texture Render(MtPage pg, Rect rect, bool ghost, out Texture under)
        {
            under = null;
            bool g = ghost && guest != null && !guest.Lost && guest.dupRenderers != null;
            if (g)
            {
                var keep = guest.dupRenderers.Select(r => r != null && r.forceRenderingOff).ToArray();
                foreach (var r in guest.dupRenderers) if (r != null) r.forceRenderingOff = true;
                bool k2 = guest.hideAll; guest.hideAll = true;
                var t0 = RenderOnce(pg, rect);
                guest.hideAll = k2;
                for (int i = 0; i < keep.Length; i++) if (guest.dupRenderers[i] != null) guest.dupRenderers[i].forceRenderingOff = keep[i];
                if (ghostRT == null || ghostRT.width != t0.width || ghostRT.height != t0.height)
                {
                    if (ghostRT != null) { ghostRT.Release(); UnityEngine.Object.DestroyImmediate(ghostRT); }
                    ghostRT = new RenderTexture(t0.width, t0.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default) { hideFlags = HideFlags.HideAndDontSave };
                }
                Graphics.Blit(t0, ghostRT);
                under = ghostRT;
            }
            return RenderOnce(pg, rect);
        }
        RenderTexture ghostRT;
        bool hideAll;

        Texture RenderOnce(MtPage pg, Rect rect)
        {
            if (sceneCam != null) return RenderScene(pg, rect);
            pru.BeginPreview(rect, GUIStyle.none);
            SetCamera(pg, rect.width / Mathf.Max(1, rect.height));
            BuildGrid(pg.gridSize, pg.gridDiv);
            pru.DrawMesh(gridMesh, Matrix4x4.identity, gridMat, 0);
            pru.Render(false, false);
            return pru.EndPreview();
        }

        /// <summary>シーンのカメラで描く。元のアバターは描く間だけ消して、複製を出す（どちらも保存されない値だけ触る）</summary>
        Texture RenderScene(MtPage pg, Rect rect)
        {
            float s = EditorGUIUtility.pixelsPerPoint;
            int w = Mathf.Max(1, Mathf.RoundToInt(rect.width * s)), h = Mathf.Max(1, Mathf.RoundToInt(rect.height * s));
            if (sceneRT == null || sceneRT.width != w || sceneRT.height != h)
            {
                if (sceneRT != null) { sceneRT.Release(); UnityEngine.Object.DestroyImmediate(sceneRT); }
                sceneRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default) { antiAliasing = 4, hideFlags = HideFlags.HideAndDontSave };
            }
            SetCamera(pg, rect.width / Mathf.Max(1, rect.height));
            sceneCam.targetTexture = sceneRT;
            for (int i = 0; i < origRenderers.Length; i++)
                if (origRenderers[i] != null) { origOff[i] = origRenderers[i].forceRenderingOff; origRenderers[i].forceRenderingOff = true; }
            foreach (var r in dupRenderers) if (r != null) r.forceRenderingOff = false;
            var gv = guest != null && !guest.Lost && guest.origRenderers != null ? guest : null;
            if (gv != null)
            {
                for (int i = 0; i < gv.origRenderers.Length; i++)
                    if (gv.origRenderers[i] != null) { gv.origOff[i] = gv.origRenderers[i].forceRenderingOff; gv.origRenderers[i].forceRenderingOff = true; }
                if (!gv.hideAll) foreach (var r in gv.dupRenderers) if (r != null) r.forceRenderingOff = false;
            }
            try { sceneCam.Render(); }
            finally
            {
                if (gv != null)
                {
                    foreach (var r in gv.dupRenderers) if (r != null) r.forceRenderingOff = true;
                    for (int i = gv.origRenderers.Length - 1; i >= 0; i--) if (gv.origRenderers[i] != null) gv.origRenderers[i].forceRenderingOff = gv.origOff[i];
                }
                foreach (var r in dupRenderers) if (r != null) r.forceRenderingOff = true;
                for (int i = 0; i < origRenderers.Length; i++) if (origRenderers[i] != null) origRenderers[i].forceRenderingOff = origOff[i];
                sceneCam.targetTexture = null;
            }
            return sceneRT;
        }

        // ---------------- クリック ----------------

        struct TriHit { public float dist; public int r, a, b, c; public Vector3 bary; }

        UnityEngine.Ray UnityRay(MtPage pg, double x, double y)
        {
            var rc = new Raycaster();
            var (nx, ny) = pg.ndc(x, y);
            rc.SetFromCamera(nx, ny, pg.camera);
            return new UnityEngine.Ray(H.Pos(H.F(rc.ray.origin)), Dir(H.FD(rc.ray.direction)).normalized); // 置き場所の中の向き
        }

        List<TriHit> Hits(MtPage pg, double x, double y, List<ViewMesh> meshes)
        {
            var ray = H.UnityRay(pg, x, y);
            var hits = new List<TriHit>();
            var baked = new Mesh();
            for (int ri = 0; ri < renderers.Count; ri++)
            {
                if (ri < meshes.Count && !meshes[ri].visible) continue;
                var r = renderers[ri];
                Mesh mesh; Matrix4x4 m;
                if (r is SkinnedMeshRenderer s)
                {
                    if (s.sharedMesh == null) continue;
                    s.BakeMesh(baked, true);
                    mesh = baked;
                    m = Matrix4x4.TRS(s.transform.position, s.transform.rotation, Vector3.one);
                }
                else
                {
                    var f = r.GetComponent<MeshFilter>();
                    if (f == null || f.sharedMesh == null || !f.sharedMesh.isReadable) continue;
                    mesh = f.sharedMesh;
                    m = r.transform.localToWorldMatrix;
                }
                if (H.sceneHolder != null) m = H.sceneHolder.worldToLocalMatrix * m;
                var verts = mesh.vertices;
                for (int vi = 0; vi < verts.Length; vi++) verts[vi] = m.MultiplyPoint3x4(verts[vi]);
                for (int sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    if (mesh.GetTopology(sm) != MeshTopology.Triangles) continue;
                    var tri = mesh.GetTriangles(sm);
                    for (int t = 0; t + 2 < tri.Length; t += 3)
                        if (Intersect(ray, verts[tri[t]], verts[tri[t + 1]], verts[tri[t + 2]], out float d, out Vector3 bc))
                            hits.Add(new TriHit { dist = d, r = ri, a = tri[t], b = tri[t + 1], c = tri[t + 2], bary = bc });
                }
            }
            UnityEngine.Object.DestroyImmediate(baked);
            return hits.Select((h, i) => (h, i)).OrderBy(z => z.h.dist).ThenBy(z => z.i).Select(z => z.h).ToList();
        }

        static bool Intersect(UnityEngine.Ray ray, Vector3 a, Vector3 b, Vector3 c, out float dist, out Vector3 bary)
        {
            dist = 0; bary = default;
            var e1 = b - a; var e2 = c - a;
            var pv = Vector3.Cross(ray.direction, e2);
            float det = Vector3.Dot(e1, pv);
            if (Mathf.Abs(det) < 1e-12f) return false;
            float inv = 1 / det;
            var tv = ray.origin - a;
            float u = Vector3.Dot(tv, pv) * inv;
            if (u < 0 || u > 1) return false;
            var qv = Vector3.Cross(tv, e1);
            float v = Vector3.Dot(ray.direction, qv) * inv;
            if (v < 0 || u + v > 1) return false;
            dist = Vector3.Dot(e2, qv) * inv;
            if (dist < 0) return false;
            bary = new Vector3(1 - u - v, u, v);
            return true;
        }

        /// <summary>pick の raycaster.intersectObjects ＋ boneAtHit の前半（骨の番号ごとの重み）。近い順</summary>
        public List<Dictionary<int, double>> RaycastBody(MtPage pg, double x, double y, List<ViewMesh> meshes)
        {
            var o = new List<Dictionary<int, double>>();
            foreach (var h in Hits(pg, x, y, meshes))
            {
                var acc = new Dictionary<int, double>();
                o.Add(acc);
                if (!(renderers[h.r] is SkinnedMeshRenderer s) || s.sharedMesh == null) continue;
                var bones = s.bones;
                var mesh = s.sharedMesh;
                var counts = mesh.GetBonesPerVertex();
                var weights = mesh.GetAllBoneWeights();
                if (counts.Length == 0) continue;
                var start = new int[counts.Length];
                for (int v = 1; v < counts.Length; v++) start[v] = start[v - 1] + counts[v - 1];
                foreach (var (vi, bw) in new[] { (h.a, h.bary.x), (h.b, h.bary.y), (h.c, h.bary.z) })
                {
                    // three.js の skinWeight は 4 つまで
                    for (int kk = 0; kk < counts[vi] && kk < 4; kk++)
                    {
                        var w = weights[start[vi] + kk];
                        double ww = w.weight * bw;
                        if (!(ww > 0) || w.boneIndex >= bones.Length) continue;
                        var t = bones[w.boneIndex];
                        while (t != null && !boneOf.ContainsKey(t)) t = t.parent;
                        if (t == null) continue;
                        int i = boneOf[t];
                        acc[i] = (acc.TryGetValue(i, out double old) ? old : 0) + ww;
                    }
                }
            }
            return o;
        }

        /// <summary>いちばん近い当たりの距離（ページの単位）。無ければ +∞</summary>
        public double NearestHit(MtPage pg, double x, double y, List<ViewMesh> meshes)
        {
            var h = Hits(pg, x, y, meshes);
            return h.Count > 0 ? h[0].dist / H.k : double.PositiveInfinity;
        }

        public int RaycastMesh(MtPage pg, double x, double y, List<ViewMesh> meshes)
        {
            var h = Hits(pg, x, y, meshes);
            return h.Count > 0 ? h[0].r : -1;
        }

        public void Dispose()
        {
            if (guest != null) { guest.Dispose(); guest = null; }
            if (ghostRT != null) { ghostRT.Release(); UnityEngine.Object.DestroyImmediate(ghostRT); ghostRT = null; }
            if (pru != null) { pru.Cleanup(); pru = null; }
            if (dup != null) UnityEngine.Object.DestroyImmediate(dup);
            if (sceneHolder != null) UnityEngine.Object.DestroyImmediate(sceneHolder.gameObject);
            if (sceneCam != null) UnityEngine.Object.DestroyImmediate(sceneCam.gameObject);
            if (sceneRT != null) { sceneRT.Release(); UnityEngine.Object.DestroyImmediate(sceneRT); }
            if (gridMesh != null) UnityEngine.Object.DestroyImmediate(gridMesh);
            if (gridMat != null) UnityEngine.Object.DestroyImmediate(gridMat);
        }
    }

    /// <summary>AvatarParts は MotionTool の中だけなので、ここから呼ぶ口</summary>
    static class AvatarPartsBridge
    {
        public static Dictionary<Transform, Transform> Drivers(GameObject model, GameObject instance) => AvatarParts.Drivers(model, instance);
    }
}
