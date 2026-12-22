using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace MotionTool.Native
{
    /// <summary>
    /// SisMotionUni を Unity のウィンドウにした物。ページ（index.html 071cf99）の画面と操作をそのまま移してある。
    /// 計算は MtPage（ページの関数と同じ名前）、描くのはここと MtAvatarView
    /// </summary>
    public sealed partial class MtWindow : EditorWindow
    {
        // ---------------- 開く ----------------

        [UnityEditor.MenuItem("Tools/SisMotionUni")]
        static void Menu()
        {
            var w = GetWindow<MtWindow>();
            w.Show();
            if (Selection.activeGameObject != null) w.OpenAvatar(Selection.activeGameObject, null);
            else if (w.pg == null) EditorUtility.DisplayDialog("SisMotionUni", "ヒエラルキーでアバターを選んでから開いてください。", "OK");
        }

        [UnityEditor.MenuItem("Assets/SisMotionUni/開く", true)]
        static bool OpenClipValidate() => Selection.activeObject is AnimationClip && AssetDatabase.GetAssetPath(Selection.activeObject).EndsWith(".anim", StringComparison.OrdinalIgnoreCase);

        [UnityEditor.MenuItem("Assets/SisMotionUni/開く")]
        static void OpenClipMenu()
        {
            string anim = AssetDatabase.GetAssetPath(Selection.activeObject);
            var w = HasOpenInstances<MtWindow>() ? GetWindow<MtWindow>() : null;
            var avatar = w != null ? w.Avatar() : null;
            if (avatar == null) { EditorUtility.DisplayDialog("SisMotionUni", "先に、ヒエラルキーでアバターを選んで Tools/SisMotionUniを開いてください。", "OK"); return; }
            w.OpenAvatar(avatar, anim);
        }

        MtPage pg;
        MtAvatarView view;
        [SerializeField] string modelPath, instanceId, openAnim;
        [SerializeField] string fileName;

        GameObject Avatar()
        {
            if (!string.IsNullOrEmpty(instanceId) && GlobalObjectId.TryParse(instanceId, out var gid) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) is GameObject g && g != null) return g;
            return !string.IsNullOrEmpty(modelPath) ? AssetDatabase.LoadAssetAtPath<GameObject>(modelPath) : null;
        }

        void OpenAvatar(GameObject selected, string anim)
        {
            if (pg != null && pg.S.dirty && pg.hasKeys() && !EditorUtility.DisplayDialog("SisMotionUni", "今の内容を閉じて開きますか？", "OK", "キャンセル")) return;
            var nm = MotionToolLauncher.NativeOpen(selected, anim, out string message);
            if (nm == null) { EditorUtility.DisplayDialog("SisMotionUni", message, "OK"); return; }
            if (!Load(nm, null)) return;
            modelPath = nm.modelPath; instanceId = nm.avatar; openAnim = anim; fileName = nm.fileName;
            Focus();
        }

        /// <summary>state: 再コンパイルの前に覚えておいた中身（無ければ Unity から開いたとき）</summary>
        bool Load(MotionToolLauncher.NativeModel nm, JObj state)
        {
            Close3D();
            var p = new MtPage
            {
                loadPref = k => EditorPrefs.HasKey(PrefKey + k) ? EditorPrefs.GetString(PrefKey + k) : null,
                savePref = (k, v) => EditorPrefs.SetString(PrefKey + k, v),
                avatarId = nm.avatar,
                modelSrc = new MtPage.PairSrc { kind = "unity", avatar = nm.avatar, user = nm },
            };
            p.InitView();
            try
            {
                var r = FbxScene.Load(nm.fbx);
                p.loadModel(r, nm.fileName, (JObj)MtJson.Parse(nm.info), nm.fbx, nm.body != null ? (JObj)MtJson.Parse(nm.body) : null);
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("SisMotionUni", "モデルを読めません: " + e.Message, "OK");
                return false;
            }
            if (p.M == null) { EditorUtility.DisplayDialog("SisMotionUni", p.status, "OK"); return false; }
            var v = new MtAvatarView();
            bool built;
            try { built = v.Build(p, nm.model, nm.instance, SceneOn); }
            catch (Exception e) { v.Dispose(); EditorUtility.DisplayDialog("SisMotionUni", "表示を作れません: " + e.Message, "OK"); return false; }
            if (!built) { v.Dispose(); EditorUtility.DisplayDialog("SisMotionUni", v.error, "OK"); return false; }
            pg = p; view = v;
            curModel = nm.model; curInstance = nm.instance;
            pg.viewMeshes = view.labels.Select(l => new ViewMesh { label = l }).ToList();
            pg.buildMeshList();
            HookPair();
            pg.rebuildGenericLimbs();
            pg.requestRedraw = Repaint;
            pg.onStatus = Repaint;
            pg.onDirty = UpdateTitle;
            pg.confirm = text => EditorUtility.DisplayDialog("SisMotionUni", text, "OK", "キャンセル");
            pg.onSave = asNew => Save(asNew);
            pg.onSaveProject = SaveProject;
            pg.onOpenProject = OpenProject;
            pg.unityDir = nm.saveDir ?? "Assets";
            pg.unityPath = nm.anim;
            Resize();
            if (state != null) RestoreState(state);
            else
            {
                OpenFromUnity(nm);
                pg.S.dirty = false;
            }
            UpdateTitle();
            lastTick = EditorApplication.timeSinceStartup;
            Repaint();
            return true;
        }

        /// <summary>openFromUnity</summary>
        void OpenFromUnity(MotionToolLauncher.NativeModel nm)
        {
            if (string.IsNullOrEmpty(nm.motion)) return;
            try
            {
                string name = Regex(nm.anim);
                var obj = (JObj)MtJson.Parse(nm.motion);
                if ((obj["format"] as string) == "SisMotion")
                {
                    var o = obj.Clone(); o["frame"] = 0.0; o["name"] = name;
                    int missing = pg.applyProject(o);
                    pg.unityPath = nm.anim;
                    pg.S.dirty = false;
                    pg.setStatus($"開いた: {name}.anim  {obj["model"]} で作った動きを人型で写した" + (missing > 0 ? $"  このモデルに無い骨・シェイプ {missing}個" : ""), missing > 0);
                    return;
                }
                pg.applyMotionJson(obj, name + ".motion.json");
                pg.unityPath = nm.anim;
                pg.setStatus(pg.status.Replace(name + ".motion.json", name + ".anim"), pg.statusErr);
            }
            catch (Exception e) { pg.setStatus(".animを開けません: " + e.Message, true); }
        }
        static string Regex(string anim) => System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(anim ?? "", "^.*/", ""), "\\.anim$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        const string PrefKey = "MotionTool.Native.";

        [NonSerialized] GameObject curModel, curInstance;

        /// <summary>シーンに重ねて描く（小物と合わせる用）。覚えておく</summary>
        static bool SceneOn { get => EditorPrefs.GetBool(PrefKey + "sceneView", true); set => EditorPrefs.SetBool(PrefKey + "sceneView", value); }

        internal bool CanScene => MtAvatarView.CanUseScene(curInstance);

        /// <summary>1 体目の複製（2 体目を動かしているときは、相手役の側の M で）</summary>
        bool BuildFirst(MtAvatarView v, bool inScene) => pg.second ? pg.asPair(() => v.Build(pg, curModel, curInstance, inScene)) : v.Build(pg, curModel, curInstance, inScene);

        /// <summary>シーンを閉じた・切り替えたなどで複製が消えたら作り直す。アバターごと無ければ false</summary>
        internal bool EnsureView()
        {
            if (!view.Lost) return true;
            if (curInstance == null) return false;
            var v = new MtAvatarView();
            bool built;
            try { built = BuildFirst(v, SceneOn); }
            catch (Exception) { built = false; }
            if (!built) { v.Dispose(); return false; }
            DisposeHostKeepPair();
            view = v;
            if (pairNm != null) BuildPairView();
            return true;
        }

        internal void ToggleScene()
        {
            if (pg?.M == null || !CanScene) return;
            bool on = !view.InScene;
            var v = new MtAvatarView();
            bool built;
            try { built = BuildFirst(v, on); }
            catch (Exception e) { v.Dispose(); pg.setStatus("表示を作れません: " + e.Message, true); return; }
            if (!built) { v.Dispose(); pg.setStatus(v.error, true); return; }
            DisposeHostKeepPair();
            view = v;
            if (pairNm != null) BuildPairView();
            SceneOn = on;
            Repaint();
        }

        void DisposeHostKeepPair()
        {
            if (view == null) return;
            view.Dispose();
        }

        void Close3D()
        {
            if (view != null) { view.Dispose(); view = null; }
        }

        void UpdateTitle()
        {
            if (pg == null) { titleContent = new GUIContent("SisMotionUni"); return; }
            titleContent = new GUIContent($"{pg.D.name}{(pg.S.dirty ? " *" : "")} - SisMotionUni");
            hasUnsavedChanges = pg.S.dirty;
            saveChangesMessage = "保存していない変更があります。.anim に保存しますか？";
            Repaint();
        }

        public override void SaveChanges()
        {
            if (pg != null && pg.hasKeys()) Save(false);
            if (pg == null || !pg.S.dirty) base.SaveChanges();
        }

        // ---------------- 保存（saveToUnity） ----------------

        void Save(bool asNew)
        {
            if (pg?.M == null) return;
            if (!pg.hasKeys()) { pg.setStatus("キーがありません", true); return; }
            string path = pg.unityPath;
            if (asNew || string.IsNullOrEmpty(path))
            {
                Ask("保存先", $"{pg.unityDir}/{pg.D.name}.anim", p => { if (!string.IsNullOrEmpty(p)) SaveTo(p); });
                return;
            }
            SaveTo(path);
        }

        void SaveTo(string path)
        {
            var file = pg.buildFile();
            var edit = MtPage.editOf(file);
            string motion = MtJson.Stringify(file), editText = MtJson.Stringify(edit), project = MtJson.Stringify(pg.docData());
            MotionToolLauncher.NativeSaveResult res;
            try
            {
                string mp = CurNm?.modelPath ?? modelPath;
                res = MotionToolLauncher.NativeSave(mp, path, path == pg.unityPath, motion, editText, project);
                if (res.exists)
                {
                    if (!EditorUtility.DisplayDialog("SisMotionUni", $"{res.path} を上書きしますか？", "OK", "キャンセル")) return;
                    res = MotionToolLauncher.NativeSave(mp, path, true, motion, editText, project);
                }
            }
            catch (Exception e) { pg.setStatus("保存できません: " + e.Message, true); return; }
            if (!res.ok) { pg.setStatus("保存できません: " + res.message, true); return; }
            pg.unityPath = res.path;
            pg.unityDir = System.Text.RegularExpressions.Regex.Replace(res.path, "/[^/]*$", "");
            pg.D.name = Regex(res.path);
            pg.S.dirty = false;
            UpdateTitle();
            pg.setStatus($"保存: {res.path}" + (!string.IsNullOrEmpty(res.message) ? "  " + res.message : ""));
        }

        // ---------------- プロジェクト（.sismotion） ----------------

        void SaveProject()
        {
            if (pg?.M == null) return;
            string baseName = System.Text.RegularExpressions.Regex.Replace((pg.second && pg.P.D != null ? pg.P.D : pg.D).name ?? "NewMotion", "\\.(anim|sismotion)$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (baseName == "") baseName = "NewMotion";
            string dir = EditorPrefs.GetString(PrefKey + "projDir", pg.unityDir ?? "Assets");
            string path = EditorUtility.SaveFilePanel("プロジェクト保存", dir, baseName + ".sismotion", "sismotion");
            if (string.IsNullOrEmpty(path)) { pg.setStatus("保存をやめました"); return; }
            try
            {
                string text = MtJson.Stringify(pg.projectData());
                File.WriteAllText(path, text, new UTF8Encoding(false));
                EditorPrefs.SetString(PrefKey + "projDir", Path.GetDirectoryName(path));
                string rel = AssetPathOf(path);
                if (rel != null) AssetDatabase.ImportAsset(rel);
                pg.setStatus($"プロジェクトを保存: {Path.GetFileName(path)}");
            }
            catch (Exception e) { pg.setStatus("保存できません: " + e.Message, true); }
        }

        static string AssetPathOf(string full)
        {
            string root = Path.GetFullPath(".").Replace('\\', '/') + "/";
            full = Path.GetFullPath(full).Replace('\\', '/');
            return full.StartsWith(root + "Assets/", StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : null;
        }

        void OpenProject()
        {
            if (pg?.M == null) return;
            string dir = EditorPrefs.GetString(PrefKey + "projDir", pg.unityDir ?? "Assets");
            string path = EditorUtility.OpenFilePanel("開く", dir, "sismotion");
            if (string.IsNullOrEmpty(path)) return;
            OpenProjectFile(path);
        }

        void OpenProjectFile(string path)
        {
            string name = Path.GetFileName(path);
            JObj obj;
            try { obj = MtJson.Parse(File.ReadAllText(path)) as JObj; } catch (Exception) { obj = null; }
            if (obj == null || (obj["format"] as string) != "SisMotion") { pg.setStatus("開けません: " + name + " は .sismotion ではありません", true); return; }
            if (pg.S.dirty && pg.hasKeys() && !EditorUtility.DisplayDialog("SisMotionUni", "今の内容を閉じて開きますか？（今の内容は取り消しで戻せます）", "OK", "キャンセル")) return;
            EditorPrefs.SetString(PrefKey + "projDir", Path.GetDirectoryName(path));
            pg.pushUndo();
            int missing;
            try
            {
                var o = obj.Clone(); o["frame"] = 0.0;
                o["name"] = !string.IsNullOrEmpty(obj["name"] as string) ? obj["name"] : System.Text.RegularExpressions.Regex.Replace(name, "\\.sismotion$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                missing = pg.applyProject(o);
            }
            catch (Exception) { pg.undo(); pg.setStatus("開けません: " + name + " の中身が壊れています", true); return; }
            pg.S.dirty = false;
            UpdateTitle();
            var notes = new List<string>();
            if (obj["model"] is string mdl && mdl != pg.M.name) notes.Add($"作ったときのモデルは {mdl}");
            if (missing > 0) notes.Add($"このモデルに無い骨・シェイプ {missing}個");
            pg.setStatus($"開いた: {name}  キー{pg.allKeyFrames().Count}個" + (notes.Count > 0 ? "  " + string.Join("、", notes) : ""), missing > 0);
        }

        // ---------------- 再コンパイルをまたぐ ----------------

        string StateKey => "MotionTool.Native.State." + GetInstanceID();

        void OnEnable()
        {
            wantsMouseMove = true;
            float th = EditorPrefs.GetFloat(PrefKey + "tlHeight", 170);
            if (th >= 64) tlH = th;
            AssemblyReloadEvents.beforeAssemblyReload += SaveState;
            EditorApplication.update += OnUpdate;
            if (pg == null && !string.IsNullOrEmpty(modelPath))
            {
                string json = SessionState.GetString(StateKey, "");
                SessionState.EraseString(StateKey);
                var avatar = Avatar();
                if (avatar == null) return;
                var nm = MotionToolLauncher.NativeOpen(avatar, null, out _);
                if (nm == null) return;
                JObj st = null;
                try { if (json != "") st = MtJson.Parse(json) as JObj; } catch (Exception) { st = null; }
                Load(nm, st);
            }
            UpdateTitle();
        }

        void OnDisable()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= SaveState;
            EditorApplication.update -= OnUpdate;
            Close3D();
            CloseVideo();
            if (hpTex != null) { DestroyImmediate(hpTex); hpTex = null; }
        }

        void SaveState()
        {
            if (pg?.M == null) return;
            if (pg.second) pg.switchActor();
            try { SessionState.SetString(StateKey, MtJson.Stringify(MtState.Save(this, pg))); } catch (Exception e) { Debug.LogWarning("[SisMotionUni] 覚えておけません: " + e.Message); }
        }

        void RestoreState(JObj st)
        {
            try { MtState.Restore(this, pg, st); }
            catch (Exception e) { Debug.LogWarning("[SisMotionUni] 前の中身を戻せません: " + e.Message); }
            if (st.Obj("pair") is JObj pd)
            {
                bool dirty = pg.S.dirty;
                pg.P.restoring = true;
                try { pg.restorePair(pd); } catch (Exception e) { Debug.LogWarning("[SisMotionUni] 相手役を戻せません: " + e.Message); }
                finally { pg.P.restoring = false; }
                pg.S.dirty = dirty;
            }
        }

        internal float tlH = 170;

        double lastTick;
        void OnUpdate()
        {
            if (pg != null && pg.S.playing) Repaint();
            VideoTick();
        }
    }
}
