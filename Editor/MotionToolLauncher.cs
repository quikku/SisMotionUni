using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MotionTool
{
    /// <summary>
    /// Tools/SisMotionTooL。ヒエラルキーで選んだアバターを、ブラウザのモーションツールで開く。
    /// ブラウザはこのPCのファイルを勝手に読み書きできないので、このPCの中だけで動く小さなHTTPサーバーを立てて、
    /// ページ・FBX・モデルの情報（人型の骨と関節の軸）・テクスチャを渡し、ページの「保存」を受け取って .anim にする。
    /// 開くたびに推測できない合言葉（token）を作り、ページを /s/{token}/ に置く。ページは相対のアドレスで読み書きするので、
    /// 保存などはこの合言葉の付いたアドレスにだけ届く。ほかのサイトのページは合言葉を知らないので、.anim を書き換えられない。
    /// 合言葉ごとにアバターを覚えておくので、別のアバターを開いたあとでも、前のタブはそのタブのアバターで保存する。
    /// </summary>
    [InitializeOnLoad]
    public static class MotionToolLauncher
    {
        /// <summary>Web~ が無いとき（配布先）にページを取ってくる場所。</summary>
        public const string PageUrl = "https://quikku.github.io/motion-tool/";
        /// <summary>ブラウザは設定を「アドレス＋ポート」ごとに覚えるので、できるだけ同じポートを使う。</summary>
        const int FirstPort = 37650, PortTries = 10;
        const string SaveDirKey = "MotionTool.Web.SaveDir";
        /// <summary>スクリプトの再コンパイルをまたいで覚えておく、開いたタブの一覧（Unity を閉じると消える）。</summary>
        const string SessionsKey = "MotionTool.Serve.Sessions";
        /// <summary>覚えておくタブの数（古いものから忘れる）。</summary>
        const int MaxSessions = 20;
        /// <summary>.anim の .meta に入れる編集用のデータの目印。</summary>
        const string EditPrefix = "{\"format\":\"MotionToolWeb\"";
        /// <summary>
        /// 編集用のデータに足す、保存したときのクリップの中身の要約（EditPrefix のすぐ後ろに入れる）。
        /// 開くときに今のクリップと違えば、Unity 側で直されたとみなして編集用のデータは使わない。
        /// </summary>
        const string ClipHashField = ",\"unityClip\":\"";

        /// <summary>開いたタブ 1 つ分。</summary>
        [Serializable]
        class Session
        {
            public string token;
            /// <summary>アバターの FBX（Assets からのパス）。</summary>
            public string model;
            /// <summary>シーン上のアバター（GlobalObjectId）。</summary>
            public string instance;
            /// <summary>開いている .anim（最後に保存した場所）。</summary>
            public string anim;
            /// <summary>"/unity/..." で返す物。再コンパイルのあとは null（読まれたときに組み直す）。</summary>
            [NonSerialized] public volatile Dictionary<string, Entry> routes;
        }

        [Serializable]
        class SessionList
        {
            public List<Session> items = new List<Session>();
        }

        class Entry
        {
            public string file;
            public byte[] bytes;
            public string type;
        }

        [Serializable]
        class Manifest
        {
            public string model;
            public string fbx;
            public string info;
            public ManifestTexture[] textures;
            /// <summary>開く .anim（Assets からのパス）。無ければ空。</summary>
            public string anim;
            public string motion;
            public string saveDir;
            /// <summary>シーンのアバターの体型（Body）。FBX そのものを開いたときは空。</summary>
            public string body;
            /// <summary>シーンのアバターの、FBX に無い見た目（衣装・髪・アクセ。AvatarParts）。FBX そのものを開いたときは空。</summary>
            public string parts;
            /// <summary>アバターを見分ける名前（GlobalObjectId）。ページは隠したメッシュの記憶をこれで分ける（同じ FBX の改変違いで混ざらないように）。</summary>
            public string avatar;
        }

        /// <summary>シーンのアバターで、FBX から変えてある体型（シェイプキーの値と骨の調整）。</summary>
        [Serializable]
        class Body
        {
            public BodyShape[] shapes;
            public BodyBone[] bones;
            /// <summary>
            /// Unity が読んだ FBX の骨のローカルの回転（全部）。動きの付いたまま書き出した FBX では、ファイルに書かれた回転と違うことがあり、
            /// ページ（three.js はファイルの値を読む）の元のポーズがずれて、保存で「骨の位置がモデルと合いません」になる。
            /// </summary>
            public BodyRest[] fbxRest;
        }

        [Serializable]
        class BodyRest
        {
            public string name;
            public float[] rot;
        }

        [Serializable]
        class BodyShape
        {
            /// <summary>メッシュのパス（モデルのルートから）。</summary>
            public string path;
            public string name;
            public float value;
        }

        [Serializable]
        class BodyBone
        {
            public string name;
            /// <summary>大きさの比（シーン ÷ FBX）。変えていなければ空。</summary>
            public float[] scale;
            /// <summary>ローカルの位置の差（シーン − FBX、Unity の向きと単位）。人型の骨は空（再生で Avatar の位置になるため）。</summary>
            public float[] move;
            /// <summary>FBX でのローカルの位置（ページの単位に直す用）。</summary>
            public float[] fbxPos;
            /// <summary>ローカルの回転の差（FBX の回転 × これ = シーンの回転）。人型の骨は空（再生で上書きされるため）。</summary>
            public float[] turn;
        }

        [Serializable]
        class ManifestTexture
        {
            /// <summary>FBX の中でのマテリアルの名前。</summary>
            public string material;
            public string file;
            public string url;
        }

        [Serializable]
        class SaveRequest
        {
            public string path;
            public bool overwrite;
            /// <summary>.motion.json と同じ中身（文字列）。</summary>
            public string motion;
            /// <summary>編集用のデータ（骨ごとのキー）。.anim の .meta に入れておき、次に開くときに返す。</summary>
            public string edit;
            /// <summary>.sismotion の中身。.anim の隣に同じ名前の .sismotion があるときだけ書き換える。</summary>
            public string project;
        }

        [Serializable]
        class SaveResponse
        {
            public bool ok;
            /// <summary>同じ名前の .anim が既にある（上書きしてよいか聞いてから、もう一度送ってもらう）。</summary>
            public bool exists;
            public string path;
            public string message;
        }

        static HttpListener listener;
        static int port;
        /// <summary>開いたタブ。サーバーのスレッドからも読むので、触るときは lock する。</summary>
        static readonly SessionList sessions = new SessionList();
        static string webDir;
        static byte[] downloadedPage;

        /// <summary>最後に開いたアドレス（確認用）。</summary>
        public static string LastUrl { get; private set; }

        static MotionToolLauncher()
        {
            // 再コンパイルでサーバーが止まるので、開いたままのページから保存できるように立て直す
            try { JsonUtility.FromJsonOverwrite(SessionState.GetString(SessionsKey, "{}"), sessions); }
            catch (Exception) { /* 読めなければ空のまま */ }
            if (sessions.items == null) sessions.items = new List<Session>();
            if (sessions.items.Count > 0) EditorApplication.delayCall += () => StartServer(out _);
        }

        static Session FindSession(string token)
        {
            lock (sessions)
                foreach (var s in sessions.items) if (s.token == token) return s;
            return null;
        }

        /// <summary>メインスレッドから呼ぶ。</summary>
        static void SaveSessions()
        {
            string json;
            lock (sessions) json = JsonUtility.ToJson(sessions);
            SessionState.SetString(SessionsKey, json);
        }

        static string NewToken()
        {
            var bytes = new byte[16];
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            var sb = new StringBuilder(32);
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }

#if SISMOTION_WEB // ブラウザ版のメニュー（MMDworld では Editor/csc.rsp で入れる。配る SisMotionUni はウィンドウ版だけ）
        [MenuItem("Tools/SisMotionTooL")]
#endif
        static void Menu()
        {
            if (!Launch(Selection.activeGameObject, null, true, out string message)) EditorUtility.DisplayDialog("SisMotionTooL", message, "OK");
        }

#if SISMOTION_WEB // ブラウザ版のメニュー（MMDworld では Editor/csc.rsp で入れる。配る SisMotionUni はウィンドウ版だけ）
        [MenuItem("Assets/SisMotionTooL/開く", true)]
#endif
        static bool OpenClipValidate() => Selection.activeObject is AnimationClip && AssetDatabase.GetAssetPath(Selection.activeObject).EndsWith(".anim", StringComparison.OrdinalIgnoreCase);

        /// <summary>.anim を、最後に開いたアバターで開く。</summary>
#if SISMOTION_WEB // ブラウザ版のメニュー（MMDworld では Editor/csc.rsp で入れる。配る SisMotionUni はウィンドウ版だけ）
        [MenuItem("Assets/SisMotionTooL/開く")]
#endif
        static void OpenClipMenu()
        {
            var avatar = LastAvatar();
            if (avatar == null) { EditorUtility.DisplayDialog("SisMotionTooL", "先に、ヒエラルキーでアバターを選んで Tools/SisMotionTooL を開いてください。", "OK"); return; }
            if (!Launch(avatar, AssetDatabase.GetAssetPath(Selection.activeObject), true, out string message)) EditorUtility.DisplayDialog("SisMotionTooL", message, "OK");
        }

        /// <summary>selected が null なら、モデル無しでページだけ開く。animPath を渡すと、その .anim を開いた状態にする。</summary>
        public static bool Launch(GameObject selected, string animPath, bool openBrowser, out string message)
        {
            message = null;
            Session session = null;
            if (selected != null)
            {
                if (!FindAvatar(selected, out var model, out var instance, out message)) return false;
                var next = new Dictionary<string, Entry>();
                if (!BuildRoutes(model, instance, animPath, next, out message)) return false;
                string modelPath = AssetDatabase.GetAssetPath(model);
                EditorPrefs.SetString(WebMotionBridge.LastModelKey, modelPath);
                session = new Session
                {
                    token = NewToken(), model = modelPath, instance = GlobalObjectId.GetGlobalObjectIdSlow(instance).ToString(),
                    anim = animPath ?? "", routes = next,
                };
            }
            if (!StartServer(out message)) return false;
            if (session != null)
            {
                lock (sessions)
                {
                    sessions.items.Add(session);
                    while (sessions.items.Count > MaxSessions) sessions.items.RemoveAt(0);
                }
                SaveSessions();
            }
            // ?unity は、ページにアバターを Unity から受け取らせる目印。数字は、ブラウザに前の内容を使い回させないため。
            // 何も選んでいないときは見本（茜犬）。配布先には Web~ が無く、見本のモデルをこのサーバーから渡せないので、公開ページを開く
            LastUrl = session != null ? $"http://localhost:{port}/s/{session.token}/?unity={DateTime.Now.Ticks % 100000000}"
                : webDir != null ? $"http://localhost:{port}/" : PageUrl;
            if (openBrowser) Application.OpenURL(LastUrl);
            return true;
        }

        /// <summary>最後に開いたアバター（シーン上の物が残っていればそれ、無ければ FBX）。</summary>
        static GameObject LastAvatar()
        {
            Session last = null;
            lock (sessions) if (sessions.items.Count > 0) last = sessions.items[sessions.items.Count - 1];
            if (last != null) return AvatarOf(last);
            return AssetDatabase.LoadAssetAtPath<GameObject>(EditorPrefs.GetString(WebMotionBridge.LastModelKey, ""));
        }

        /// <summary>そのタブのアバター（シーン上の物が残っていればそれ、無ければ FBX）。</summary>
        static GameObject AvatarOf(Session session)
        {
            if (GlobalObjectId.TryParse(session.instance ?? "", out var id) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is GameObject go) return go;
            return AssetDatabase.LoadAssetAtPath<GameObject>(session.model ?? "");
        }

        // ----------------------------------------------------------------
        //  選んだ物から、モデル（FBX）とシーン上のアバターを決める
        // ----------------------------------------------------------------

        static bool IsHuman(Animator a) => a != null && a.avatar != null && a.avatar.isValid && a.avatar.isHuman;

        static bool IsModel(string path) => !string.IsNullOrEmpty(path) && AssetImporter.GetAtPath(path) is ModelImporter;

        /// <summary>
        /// instance はマテリアルを読む相手（シーン上のアバター。着せ替えで差し替えたマテリアルもそのまま出る）。
        /// FBX そのものを選んだときは model と同じ。
        /// </summary>
        public static bool FindAvatar(GameObject selected, out GameObject model, out GameObject instance, out string message)
        {
            model = null; instance = null; message = null;
            string selectedPath = AssetDatabase.GetAssetPath(selected);
            if (IsModel(selectedPath))
            {
                model = instance = AssetDatabase.LoadAssetAtPath<GameObject>(selectedPath);
                return HasBones(model, out message);
            }

            // 選んだ物に Animator があれば、それ（人型でなくても。アバターの中に置いたペットなども開けるように）
            Animator animator = selected.GetComponent<Animator>();
            // 無ければ、選んだ物から上にたどって、いちばん上の人型の Animator。無ければ下を探す
            if (animator == null)
                foreach (var a in selected.GetComponentsInParent<Animator>(true)) if (IsHuman(a)) animator = a;
            if (animator == null)
                foreach (var a in selected.GetComponentsInChildren<Animator>(true)) if (IsHuman(a)) { animator = a; break; }
            // 人型が無ければ、人型でない（Generic の）Animator。上にたどっていちばん近い物、無ければ下
            if (animator == null) { var up = selected.GetComponentsInParent<Animator>(true); if (up.Length > 0) animator = up[0]; }
            if (animator == null) animator = selected.GetComponentInChildren<Animator>(true);
            // Animator がどこにも無いとき（Animation Type が None の FBX、ギミックの小物など）は、骨の付いたメッシュのあるモデルを探す
            instance = animator != null ? animator.gameObject : ModelRootOf(selected);
            if (instance == null) { message = "モデルを選んでください（Animator か、骨の付いたメッシュ（SkinnedMeshRenderer）のある物）。"; return false; }
            bool human = IsHuman(animator);

            string path = animator != null && animator.avatar != null ? AssetDatabase.GetAssetPath(animator.avatar) : null;
            if (!IsModel(path))
            {
                // Avatar が FBX の物でないとき（Avatar だけ別のアセットにしてある、Avatar が無い）は、メッシュの出どころの FBX
                path = null;
                foreach (var r in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    string p = r.sharedMesh != null ? AssetDatabase.GetAssetPath(r.sharedMesh) : null;
                    if (IsModel(p) && (!human || ((ModelImporter)AssetImporter.GetAtPath(p)).animationType == ModelImporterAnimationType.Human)) { path = p; break; }
                }
                if (path == null) { message = human ? "このアバターの FBX が見つかりません。" : "このモデルの FBX が見つかりません（骨の付いたメッシュの無いモデルは開けません）。"; return false; }
            }
            model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null) { message = "このアバターの FBX を読めません。"; return false; }
            return HasBones(model, out message);
        }

        /// <summary>
        /// Animator が無い物を選んだときの、モデルの根。選んだ物を含む FBX の根（FBX でなければ選んだ物）の下に、
        /// 骨の付いたメッシュがあれば、そのメッシュを含む FBX の根。無ければ null。
        /// </summary>
        static GameObject ModelRootOf(GameObject selected)
        {
            var root = PrefabUtility.GetNearestPrefabInstanceRoot(selected) ?? selected;
            var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (smr == null) return null;
            return PrefabUtility.GetNearestPrefabInstanceRoot(smr.gameObject) ?? root;
        }

        /// <summary>人型でないモデルは、骨の付いたメッシュ（SkinnedMeshRenderer）が無ければ開かない（ページは骨を回して作るので）。</summary>
        static bool HasBones(GameObject model, out string message)
        {
            message = null;
            if (IsHuman(model.GetComponent<Animator>()) || MotionRig.TopSkinBone(model.transform) != null) return true;
            message = "骨の無いモデルは開けません（骨の付いたメッシュ（SkinnedMeshRenderer）のあるモデルを選んでください）。";
            return false;
        }

        // ----------------------------------------------------------------
        //  渡す物をそろえる
        // ----------------------------------------------------------------

        static bool BuildRoutes(GameObject model, GameObject instance, string animPath, Dictionary<string, Entry> next, out string message)
        {
            string fbxPath = AssetDatabase.GetAssetPath(model);
            var manifest = new Manifest
            {
                model = Path.GetFileName(fbxPath), fbx = "unity/model.fbx", info = "unity/info.json",
                saveDir = EditorPrefs.GetString(SaveDirKey, "Assets"),
                avatar = GlobalObjectId.GetGlobalObjectIdSlow(instance).ToString(),
            };
            using (var inst = WebMotionBridge.ModelInstance.Create(model, out message))
            {
                if (inst == null) return false;
                next["/unity/info.json"] = Json(JsonUtility.ToJson(WebMotionBridge.ModelHeader(inst)));
                if (!string.IsNullOrEmpty(animPath))
                {
                    string motion = MotionOf(animPath, inst, Path.GetFileName(fbxPath), out message);
                    if (motion == null) return false;
                    next["/unity/motion.json"] = Json(motion);
                    manifest.anim = animPath;
                    manifest.motion = "unity/motion.json";
                    manifest.saveDir = Path.GetDirectoryName(animPath).Replace('\\', '/');
                }
            }
            next["/unity/model.fbx"] = new Entry { file = Path.GetFullPath(fbxPath), type = "application/octet-stream" };

            var textures = new List<ManifestTexture>();
            var urlOf = new Dictionary<Texture, string>();
            // 渡せないテクスチャは null（同じ物を何度も変換しないように覚えておく）
            string TexUrl(Texture tex)
            {
                if (urlOf.TryGetValue(tex, out string url)) return url;
                var entry = TextureEntry(tex, urlOf.Count);
                url = entry != null ? "unity/tex" + urlOf.Count + Path.GetExtension(entry.file).ToLowerInvariant() : null;
                if (entry != null) next["/" + url] = entry;
                return urlOf[tex] = url;
            }
            foreach (var kv in TexturesByMaterial(model, instance))
            {
                string url = TexUrl(kv.Value);
                if (url == null) continue;
                textures.Add(new ManifestTexture { material = kv.Key, file = Path.GetFileName(next["/" + url].file), url = url });
            }
            manifest.textures = textures.ToArray();
            if (instance != model)
            {
                next["/unity/body.json"] = Json(JsonUtility.ToJson(BodyOf(model, instance)));
                manifest.body = "unity/body.json";
                var parts = AvatarParts.Build(model, instance, TexUrl);
                foreach (var f in parts.files) next["/" + f.Key] = new Entry { bytes = f.Value, type = "application/octet-stream" };
                next["/unity/parts.json"] = Json(JsonUtility.ToJson(parts.parts));
                manifest.parts = "unity/parts.json";
            }
            next["/unity/manifest.json"] = Json(JsonUtility.ToJson(manifest));
            return true;
        }

        // ---------------- Unity の中のウィンドウ（Native/MtWindow）から使う口。中身はページに渡す物と同じ ----------------

        /// <summary>ウィンドウが開くアバター。ページの manifest と、そこから読む物を 1 つにまとめた物。</summary>
        public sealed class NativeModel
        {
            public GameObject model, instance;
            public string modelPath, fileName, info, body, motion, anim, saveDir, avatar;
            public byte[] fbx;
        }

        /// <summary>BuildRoutes と同じ中身。体型（body）は、FBX そのものを開いたときも渡す（fbxRest のため）</summary>
        public static NativeModel NativeOpen(GameObject selected, string animPath, out string message)
        {
            if (!FindAvatar(selected, out var model, out var instance, out message)) return null;
            string fbxPath = AssetDatabase.GetAssetPath(model);
            var r = new NativeModel
            {
                model = model, instance = instance, modelPath = fbxPath, fileName = Path.GetFileName(fbxPath),
                saveDir = EditorPrefs.GetString(SaveDirKey, "Assets"),
                avatar = GlobalObjectId.GetGlobalObjectIdSlow(instance).ToString(),
                fbx = File.ReadAllBytes(fbxPath),
            };
            using (var inst = WebMotionBridge.ModelInstance.Create(model, out message))
            {
                if (inst == null) return null;
                r.info = JsonUtility.ToJson(WebMotionBridge.ModelHeader(inst));
                if (!string.IsNullOrEmpty(animPath))
                {
                    r.motion = MotionOf(animPath, inst, r.fileName, out message);
                    if (r.motion == null) return null;
                    r.anim = animPath;
                    r.saveDir = Path.GetDirectoryName(animPath).Replace('\\', '/');
                }
            }
            r.body = JsonUtility.ToJson(BodyOf(model, instance));
            EditorPrefs.SetString(WebMotionBridge.LastModelKey, fbxPath);
            return r;
        }

        public sealed class NativeSaveResult { public bool ok, exists; public string path, message; }

        /// <summary>ページの unity/save と同じ（Save をそのまま通す）</summary>
        public static NativeSaveResult NativeSave(string modelPath, string path, bool overwrite, string motion, string edit, string project)
        {
            var session = new Session { token = "", model = modelPath, anim = "" };
            var req = new SaveRequest { path = path, overwrite = overwrite, motion = motion, edit = edit, project = project };
            var res = Save(session, JsonUtility.ToJson(req));
            return new NativeSaveResult { ok = res.ok, exists = res.exists, path = res.path, message = res.message };
        }

        static Entry Json(string text) => new Entry { bytes = Encoding.UTF8.GetBytes(text), type = "application/json" };

        /// <summary>
        /// シーンのアバターを FBX と比べて、変えてあるシェイプキーの値と骨の大きさ・位置・向きを集める（同じパスの物どうし。着せた衣装の骨は数えない）。
        /// 腰より上（Armature など）は入れない。拡大してあると、ページの腰の動きが Unity の再生と倍率の分ずれるため。
        /// </summary>
        static Body BodyOf(GameObject model, GameObject instance)
        {
            var shapes = new List<BodyShape>();
            var bones = new List<BodyBone>();
            var animator = instance.GetComponent<Animator>();
            var human = new HashSet<Transform>();
            Transform hips = null;
            if (IsHuman(animator))
            {
                for (var hb = HumanBodyBones.Hips; hb < HumanBodyBones.LastBone; hb++) { var ht = animator.GetBoneTransform(hb); if (ht != null) human.Add(ht); }
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            }
            else
            {
                // 人型でないモデル: ページで位置も動かす骨（スキンのいちばん上の骨）を腰の代わりにする
                var top = MotionRig.TopSkinBone(model.transform);
                if (top != null) hips = instance.transform.Find(AnimationUtility.CalculateTransformPath(top, model.transform));
            }
            float[] V(Vector3 v) => new[] { v.x, v.y, v.z };
            var fbxRest = new List<BodyRest>();
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                if (t == model.transform) continue;
                var r = t.localRotation;
                fbxRest.Add(new BodyRest { name = t.name, rot = new[] { r.x, r.y, r.z, r.w } });
                var s = instance.transform.Find(AnimationUtility.CalculateTransformPath(t, model.transform));
                if (s == null || (hips != null && s != hips && hips.IsChildOf(s))) continue;
                var b = new BodyBone { name = t.name };
                bool used = false;
                var ratio = new Vector3(Ratio(s.localScale.x, t.localScale.x), Ratio(s.localScale.y, t.localScale.y), Ratio(s.localScale.z, t.localScale.z));
                if ((ratio - Vector3.one).sqrMagnitude > 1e-8f) { b.scale = V(ratio); used = true; }
                if (!human.Contains(s))
                {
                    var d = s.localPosition - t.localPosition;
                    if (d.sqrMagnitude > 1e-12f) { b.move = V(d); b.fbxPos = V(t.localPosition); used = true; }
                    var q = Quaternion.Inverse(t.localRotation) * s.localRotation;
                    if (Quaternion.Angle(q, Quaternion.identity) > 0.01f) { b.turn = new[] { q.x, q.y, q.z, q.w }; used = true; }
                }
                if (used) bones.Add(b);
            }
            // シェイプキー: FBX のメッシュと同じ名前のシェイプキーを、シーンの値で（メッシュを差し替えてあっても名前で拾う）
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (r.sharedMesh == null) continue;
                string path = AnimationUtility.CalculateTransformPath(r.transform, model.transform);
                var st = instance.transform.Find(path);
                var sr = st != null ? st.GetComponent<SkinnedMeshRenderer>() : null;
                if (sr == null || sr.sharedMesh == null) continue;
                for (int k = 0; k < r.sharedMesh.blendShapeCount; k++)
                {
                    string name = r.sharedMesh.GetBlendShapeName(k);
                    int j = sr.sharedMesh.GetBlendShapeIndex(name);
                    if (j < 0) continue;
                    float v = sr.GetBlendShapeWeight(j);
                    // FBX が最初から 0 以外の値を持つ物（ミルティナのパンツの Panty_squeeze など）は、FBX と同じ値でも渡す（ページは FBX の初期値を 0 として扱う）
                    if (Mathf.Abs(v - r.GetBlendShapeWeight(k)) > 1e-3f || Mathf.Abs(v) > 1e-3f) shapes.Add(new BodyShape { path = path, name = name, value = v });
                }
            }
            return new Body { shapes = shapes.ToArray(), bones = bones.ToArray(), fbxRest = fbxRest.ToArray() };
        }

        static float Ratio(float a, float b) => Mathf.Abs(b) > 1e-12f ? a / b : 1f;

        /// <summary>
        /// ページで開く形にした .anim。このツールで保存したあと変わっていない物は、.meta に入れておいた編集用のデータ（骨ごとのキー）を返す。
        /// 編集用のデータが別のモデルで作った物なら（骨の名前が合わない）、隣の同じ名前の .sismotion を返す（ページが人型で写し替える）。
        /// どちらも使えない .anim（Unity 側で直した物も）は、キーの時刻ごとのポーズにして返す。
        /// </summary>
        static string MotionOf(string animPath, WebMotionBridge.ModelInstance inst, string model, out string message)
        {
            message = null;
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animPath);
            if (clip == null) { message = "クリップを読めません。"; return null; }
            var importer = AssetImporter.GetAtPath(animPath);
            if (importer != null && SplitEdit(importer.userData, out string hash, out string edit) && hash == ClipHash(clip))
            {
                if (EditModel(edit) == model) return edit;
                string sis = Path.ChangeExtension(animPath, ".sismotion");
                if (File.Exists(sis)) return File.ReadAllText(sis);
            }
            var file = WebMotionBridge.FromClip(clip, inst, out message);
            return file != null ? JsonUtility.ToJson(file) : null;
        }

        /// <summary>編集用のデータを作ったモデル（FBX の名前）。</summary>
        static string EditModel(string edit)
        {
            const string key = "\"model\":\"";
            int i = edit.IndexOf(key, StringComparison.Ordinal);
            if (i < 0) return null;
            int end = edit.IndexOf('"', i + key.Length);
            return end < 0 ? null : edit.Substring(i + key.Length, end - i - key.Length);
        }

        /// <summary>.meta の編集用のデータに、クリップの中身の要約を入れる。</summary>
        static string JoinEdit(string edit, string hash) => EditPrefix + ClipHashField + hash + "\"" + edit.Substring(EditPrefix.Length);

        /// <summary>JoinEdit の逆。要約の無い物（前の版で保存した物）は false（中身を確かめられないので使わない）。</summary>
        static bool SplitEdit(string userData, out string hash, out string edit)
        {
            hash = edit = null;
            if (userData == null || !userData.StartsWith(EditPrefix + ClipHashField)) return false;
            int start = EditPrefix.Length + ClipHashField.Length;
            int end = userData.IndexOf('"', start);
            if (end < 0) return false;
            hash = userData.Substring(start, end - start);
            edit = EditPrefix + userData.Substring(end + 1);
            return true;
        }

        /// <summary>クリップの中身（カーブのキー、フレームレート、ループ）の要約。</summary>
        static string ClipHash(AnimationClip clip)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append(clip.frameRate.ToString("R", inv)).Append('|').Append(AnimationUtility.GetAnimationClipSettings(clip).loopTime).Append('\n');
            var bindings = new List<EditorCurveBinding>(AnimationUtility.GetCurveBindings(clip));
            bindings.Sort((a, b) => string.CompareOrdinal(a.path + "\0" + a.type.FullName + "\0" + a.propertyName, b.path + "\0" + b.type.FullName + "\0" + b.propertyName));
            foreach (var b in bindings)
            {
                sb.Append(b.path).Append('\0').Append(b.type.FullName).Append('\0').Append(b.propertyName).Append('\n');
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null) continue;
                foreach (var k in curve.keys)
                    sb.Append(k.time.ToString("R", inv)).Append(',').Append(k.value.ToString("R", inv)).Append(',')
                      .Append(k.inTangent.ToString("R", inv)).Append(',').Append(k.outTangent.ToString("R", inv)).Append(',')
                      .Append(k.inWeight.ToString("R", inv)).Append(',').Append(k.outWeight.ToString("R", inv)).Append(',').Append((int)k.weightedMode).Append('\n');
            }
            foreach (var b in AnimationUtility.GetObjectReferenceCurveBindings(clip))
                sb.Append("pptr\0").Append(b.path).Append('\0').Append(b.propertyName).Append('\n');
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
                var hex = new StringBuilder(64);
                foreach (var x in digest) hex.Append(x.ToString("x2"));
                return hex.ToString();
            }
        }

        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer s) return s.sharedMesh;
            var f = r.GetComponent<MeshFilter>();
            return f != null ? f.sharedMesh : null;
        }

        static Texture MainTexture(Material m)
        {
            foreach (var name in new[] { "_MainTex", "_BaseMap" })
                if (m.HasProperty(name) && m.GetTexture(name) != null) return m.GetTexture(name);
            return null;
        }

        /// <summary>
        /// 「FBX の中でのマテリアルの名前 → いま付いているマテリアルのメインテクスチャ」。
        /// ブラウザ側は FBX のマテリアルの名前しか知らないので、Unity が同じメッシュの同じスロットで対応を取る。
        /// </summary>
        public static Dictionary<string, Texture> TexturesByMaterial(GameObject model, GameObject instance)
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(model));
            // 読み込みのときに差し替えたマテリアル → FBX での名前（1 つのマテリアルに複数の名前が当たることもある）
            var fbxNames = new Dictionary<Material, List<string>>();
            foreach (var kv in importer.GetExternalObjectMap())
            {
                if (kv.Key.type != typeof(Material) || !(kv.Value is Material m)) continue;
                if (!fbxNames.TryGetValue(m, out var list)) fbxNames[m] = list = new List<string>();
                list.Add(kv.Key.name);
            }

            var slots = new Dictionary<Mesh, Material[]>();
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mesh = MeshOf(r);
                if (mesh != null && !slots.ContainsKey(mesh)) slots[mesh] = r.sharedMaterials;
            }

            var result = new Dictionary<string, Texture>();
            foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
            {
                var mesh = MeshOf(r);
                if (mesh == null || !slots.TryGetValue(mesh, out var imported)) continue;
                var now = r.sharedMaterials;
                for (int i = 0; i < imported.Length && i < now.Length; i++)
                {
                    if (imported[i] == null || now[i] == null) continue;
                    var tex = MainTexture(now[i]);
                    if (tex == null) continue;
                    if (!fbxNames.TryGetValue(imported[i], out var names)) names = new List<string> { imported[i].name };
                    foreach (var n in names) if (!result.ContainsKey(n)) result[n] = tex;
                }
            }
            return result;
        }

        /// <summary>png / jpg はファイルをそのまま。ほか（psd、tga など）はブラウザが読めないので png にして Temp に置く。</summary>
        static Entry TextureEntry(Texture tex, int index)
        {
            string path = AssetDatabase.GetAssetPath(tex);
            string ext = string.IsNullOrEmpty(path) ? "" : Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
                return new Entry { file = Path.GetFullPath(path), type = ext == ".png" ? "image/png" : "image/jpeg" };

            int w = Mathf.Min(tex.width, 4096), h = Mathf.Min(tex.height, 4096);
            var rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;
            Texture2D copy = null;
            try
            {
                Graphics.Blit(tex, rt);
                RenderTexture.active = rt;
                copy = new Texture2D(w, h, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                string dir = Path.GetFullPath("Temp/MotionTool");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, $"tex{index}_{Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(path) ? tex.name : path)}.png");
                File.WriteAllBytes(file, copy.EncodeToPNG());
                return new Entry { file = file, type = "image/png" };
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SisMotionTooL] テクスチャを渡せません: " + tex.name + "\n" + e.Message);
                return null;
            }
            finally
            {
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                if (copy != null) Object.DestroyImmediate(copy);
            }
        }

        // ----------------------------------------------------------------
        //  保存（ページ → .anim）
        // ----------------------------------------------------------------

        static SaveResponse Save(Session session, string body)
        {
            var res = new SaveResponse();
            SaveRequest req;
            WebMotionFile file;
            try
            {
                req = JsonUtility.FromJson<SaveRequest>(body);
                file = JsonUtility.FromJson<WebMotionFile>(req.motion);
            }
            catch (Exception e) { res.message = "読めません: " + e.Message; return res; }

            string path = (req.path ?? "").Replace('\\', '/').Trim();
            if (!path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) path += ".anim";
            if (!path.StartsWith("Assets/") || path.Contains("..") || Path.GetFileNameWithoutExtension(path).Length == 0) { res.message = "Assets の中の場所を指定してください。"; return res; }
            res.path = path;
            if (File.Exists(path) && !req.overwrite) { res.exists = true; return res; }

            // モデルは、このタブで開いたアバターの FBX（同じ名前の FBX が複数あっても迷わない）
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(session.model ?? "");
            if (model == null) { res.message = "このタブのアバターの FBX が見つかりません。"; return res; }
            string dir = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(dir);
            if (!WebMotionBridge.WriteClip(file, model, path, out string message)) { res.message = message; return res; }

            var importer = AssetImporter.GetAtPath(path);
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (importer != null && clip != null && !string.IsNullOrEmpty(req.edit) && req.edit.StartsWith(EditPrefix)
                && (string.IsNullOrEmpty(importer.userData) || importer.userData.StartsWith(EditPrefix)))
            {
                importer.userData = JoinEdit(req.edit, ClipHash(clip));
                importer.SaveAndReimport();
            }
            // 隣の .sismotion は、別のアバターで開くときに人型で写す元になる。古いまま残らないように一緒に書き換える
            string sis = Path.ChangeExtension(path, ".sismotion");
            if (!string.IsNullOrEmpty(req.project) && File.Exists(sis))
            {
                File.WriteAllText(sis, req.project, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(sis);
            }
            EditorPrefs.SetString(SaveDirKey, dir);
            session.anim = path;
            SaveSessions();
            res.ok = true;
            res.message = message;
            return res;
        }

        static void EnsureFolder(string dir)
        {
            if (AssetDatabase.IsValidFolder(dir)) return;
            string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(dir));
        }

        // ----------------------------------------------------------------
        //  メインスレッドでの実行（サーバーは別スレッドで受けるが、アセットを触れるのはメインスレッドだけ）
        // ----------------------------------------------------------------

        class Job
        {
            public Func<object> work;
            public object result;
            public Exception error;
            public readonly ManualResetEventSlim done = new ManualResetEventSlim();
        }

        static readonly Queue<Job> jobs = new Queue<Job>();

        static T OnMain<T>(Func<T> work)
        {
            var job = new Job { work = () => work() };
            lock (jobs) jobs.Enqueue(job);
            if (!job.done.Wait(60000)) throw new TimeoutException("Unity が応答しません。");
            if (job.error != null) throw job.error;
            return (T)job.result;
        }

        /// <summary>たまっている仕事を片付ける（EditorApplication.update から毎回呼ばれる）。</summary>
        public static void Pump()
        {
            for (;;)
            {
                Job job;
                lock (jobs)
                {
                    if (jobs.Count == 0) return;
                    job = jobs.Dequeue();
                }
                try { job.result = job.work(); }
                catch (Exception e) { job.error = e; }
                job.done.Set();
            }
        }

        // ----------------------------------------------------------------
        //  サーバー（このPCの中からしかつながらない）
        // ----------------------------------------------------------------

        /// <summary>Web~ は Unity が読み込まないので、asmdef の場所から辿る。無ければ null。</summary>
        public static string WebDir()
        {
            foreach (var guid in AssetDatabase.FindAssets("MotionTool.Editor t:AssemblyDefinitionAsset"))
            {
                string asmdef = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileName(asmdef) != "MotionTool.Editor.asmdef") continue;
                string dir = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetFullPath(asmdef))), "Web~");
                return File.Exists(Path.Combine(dir, "index.html")) ? dir : null;
            }
            return null;
        }

        static bool StartServer(out string message)
        {
            message = null;
            webDir = WebDir();
            if (listener != null && listener.IsListening) return true;
            // 止まっていたら、登録したイベントごと片付けてから立て直す（二重に登録しないように）
            StopServer();
            for (int i = 0; i < PortTries; i++)
            {
                var l = new HttpListener();
                l.Prefixes.Add($"http://localhost:{FirstPort + i}/");
                l.Prefixes.Add($"http://127.0.0.1:{FirstPort + i}/");
                try { l.Start(); }
                catch (Exception) { continue; }
                listener = l;
                port = FirstPort + i;
                // スクリプトの再コンパイルで static が消えるので、その前に閉じる（開いたままだと次に同じポートを使えない）
                AssemblyReloadEvents.beforeAssemblyReload += StopServer;
                EditorApplication.quitting += StopServer;
                EditorApplication.update += Pump;
                l.BeginGetContext(OnContext, l);
                return true;
            }
            message = $"ポート {FirstPort}〜{FirstPort + PortTries - 1} が使えません。";
            return false;
        }

        public static void StopServer()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= StopServer;
            EditorApplication.quitting -= StopServer;
            EditorApplication.update -= Pump;
            var l = listener;
            listener = null;
            if (l == null) return;
            try { l.Close(); } catch (Exception) { /* もう閉じている */ }
        }

        static void OnContext(IAsyncResult ar)
        {
            var l = (HttpListener)ar.AsyncState;
            HttpListenerContext ctx;
            try { ctx = l.EndGetContext(ar); }
            catch (Exception) { return; } // 閉じたとき
            try { l.BeginGetContext(OnContext, l); } catch (Exception) { /* 閉じたとき */ }
            try { Respond(ctx); }
            catch (Exception e)
            {
                try { Send(ctx, 500, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes(e.Message)); } catch (Exception) { /* 相手が切った */ }
            }
        }

        /// <summary>このサーバーのページから来たか（ブラウザが Origin を付けたときだけ確かめる。付けないブラウザもあるので、主な守りは合言葉）。</summary>
        static bool FromOwnPage(HttpListenerRequest req)
        {
            string origin = req.Headers["Origin"];
            return origin == null || origin == $"http://localhost:{port}" || origin == $"http://127.0.0.1:{port}";
        }

        static void Respond(HttpListenerContext ctx)
        {
            string method = ctx.Request.HttpMethod;
            string path = Uri.UnescapeDataString(ctx.Request.Url.AbsolutePath);

            // /s/{合言葉}/... は、そのタブの物。合言葉の後ろを path として扱う
            Session session = null;
            if (path.StartsWith("/s/"))
            {
                int slash = path.IndexOf('/', 3);
                session = slash > 3 ? FindSession(path.Substring(3, slash - 3)) : null;
                if (session == null)
                {
                    Send(ctx, 404, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("Unity で Tools/SisMotionTooL をもう一度選んでください。"));
                    return;
                }
                path = path.Substring(slash);
            }

            if (method == "POST")
            {
                if (session == null || path != "/unity/save" || !FromOwnPage(ctx.Request)) { Send(ctx, 403, "text/plain", new byte[0]); return; }
                string body;
                using (var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) body = reader.ReadToEnd();
                var res = OnMain(() => Save(session, body));
                Send(ctx, 200, "application/json", Encoding.UTF8.GetBytes(JsonUtility.ToJson(res)));
                return;
            }
            if (method != "GET" && method != "HEAD") { Send(ctx, 405, "text/plain", new byte[0]); return; }

            if (path == "/" || path == "/index.html")
            {
                byte[] page = Page(out string error);
                if (page == null) Send(ctx, 502, "text/plain; charset=utf-8", Encoding.UTF8.GetBytes("ページを取得できません: " + error));
                else Send(ctx, 200, "text/html; charset=utf-8", page);
                return;
            }
            if (session != null && path.StartsWith("/unity/"))
            {
                // 再コンパイルのあとは渡す物が無くなっているので、ページを読み直されたら組み直す
                var routes = session.routes ?? (OnMain(() => Rebuild(session)) ? session.routes : null);
                if (routes != null && routes.TryGetValue(path, out var entry))
                {
                    Send(ctx, 200, entry.type, entry.bytes ?? File.ReadAllBytes(entry.file));
                    return;
                }
            }
            // Web~ の中の物（見本のモデルなど）。外には出ない
            if (webDir != null)
            {
                string root = Path.GetFullPath(webDir) + Path.DirectorySeparatorChar;
                string full = Path.GetFullPath(Path.Combine(webDir, path.TrimStart('/')));
                if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && !full.Substring(root.Length).StartsWith(".") && File.Exists(full))
                {
                    Send(ctx, 200, ContentType(full), File.ReadAllBytes(full));
                    return;
                }
            }
            Send(ctx, 404, "text/plain", new byte[0]);
        }

        static bool Rebuild(Session session)
        {
            if (session.routes != null) return true; // 先に来た読み込みが組み直した
            var avatar = AvatarOf(session);
            if (avatar == null) return false;
            var next = new Dictionary<string, Entry>();
            string anim = session.anim ?? "";
            if (!FindAvatar(avatar, out var model, out var instance, out _)) return false;
            if (!BuildRoutes(model, instance, File.Exists(anim) ? anim : null, next, out _)) return false;
            session.routes = next;
            return true;
        }

        /// <summary>手元に Web~ があればそれ、無ければ公開しているページを取ってくる（1 回だけ）。</summary>
        static byte[] Page(out string error)
        {
            error = null;
            if (webDir != null) return File.ReadAllBytes(Path.Combine(webDir, "index.html"));
            if (downloadedPage != null) return downloadedPage;
            try
            {
                using (var client = new WebClient()) downloadedPage = client.DownloadData(PageUrl + "index.html");
                return downloadedPage;
            }
            catch (Exception e)
            {
                error = e.Message;
                return null;
            }
        }

        static string ContentType(string file)
        {
            switch (Path.GetExtension(file).ToLowerInvariant())
            {
                case ".html": return "text/html; charset=utf-8";
                case ".json": return "application/json";
                case ".js": return "text/javascript";
                case ".png": return "image/png";
                case ".jpg": case ".jpeg": return "image/jpeg";
                default: return "application/octet-stream";
            }
        }

        static void Send(HttpListenerContext ctx, int status, string type, byte[] body)
        {
            var res = ctx.Response;
            res.StatusCode = status;
            res.ContentType = type;
            res.Headers["Cache-Control"] = "no-store";
            res.ContentLength64 = body.Length;
            if (ctx.Request.HttpMethod != "HEAD") res.OutputStream.Write(body, 0, body.Length);
            res.Close();
        }
    }
}
