using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace MotionTool.Native
{
    /// <summary>
    /// キーの割り当て。Unity にも割り当てのあるキー（Ctrl+Z・Ctrl+S・W・E など）は、このウィンドウの中だけの Shortcut にして、
    /// このウィンドウにフォーカスがあるときは Unity に渡さない（Unity の取り消しやシーンの保存が動かないように）
    /// </summary>
    public sealed partial class MtWindow
    {
        static readonly HashSet<string> SHORTCUT = new HashSet<string>
        {
            "KeyW", "KeyE", "KeyX", "KeyK", "Shift+KeyK", "Delete", "Comma", "Period", "Shift+Comma", "Shift+Period", "Space", "KeyF",
            "Ctrl+KeyZ", "Ctrl+KeyY", "Ctrl+KeyC", "Ctrl+KeyV", "Ctrl+Shift+KeyV", "Ctrl+KeyS", "Ctrl+Shift+KeyS", "Ctrl+Alt+KeyS", "Ctrl+KeyO", "KeyQ",
        };

        static void Sc(ShortcutArguments a, string combo) { if (a.context is MtWindow w) w.RunCombo(combo); }
        [Shortcut("SisMotionUni/移動", typeof(MtWindow), KeyCode.W)] static void ScW(ShortcutArguments a) => Sc(a, "KeyW");
        [Shortcut("SisMotionUni/回転", typeof(MtWindow), KeyCode.E)] static void ScE(ShortcutArguments a) => Sc(a, "KeyE");
        [Shortcut("SisMotionUni/ローカル・ワールド", typeof(MtWindow), KeyCode.X)] static void ScX(ShortcutArguments a) => Sc(a, "KeyX");
        [Shortcut("SisMotionUni/キー", typeof(MtWindow), KeyCode.K)] static void ScK(ShortcutArguments a) => Sc(a, "KeyK");
        [Shortcut("SisMotionUni/全身キー", typeof(MtWindow), KeyCode.K, ShortcutModifiers.Shift)] static void ScSK(ShortcutArguments a) => Sc(a, "Shift+KeyK");
        [Shortcut("SisMotionUni/キーを消す", typeof(MtWindow), KeyCode.Delete)] static void ScDel(ShortcutArguments a) => Sc(a, "Delete");
        [Shortcut("SisMotionUni/前のフレーム", typeof(MtWindow), KeyCode.Comma)] static void ScComma(ShortcutArguments a) => Sc(a, "Comma");
        [Shortcut("SisMotionUni/次のフレーム", typeof(MtWindow), KeyCode.Period)] static void ScPeriod(ShortcutArguments a) => Sc(a, "Period");
        [Shortcut("SisMotionUni/前のキー", typeof(MtWindow), KeyCode.Comma, ShortcutModifiers.Shift)] static void ScSComma(ShortcutArguments a) => Sc(a, "Shift+Comma");
        [Shortcut("SisMotionUni/次のキー", typeof(MtWindow), KeyCode.Period, ShortcutModifiers.Shift)] static void ScSPeriod(ShortcutArguments a) => Sc(a, "Shift+Period");
        [Shortcut("SisMotionUni/再生・停止", typeof(MtWindow), KeyCode.Space)] static void ScSpace(ShortcutArguments a) => Sc(a, "Space");
        [Shortcut("SisMotionUni/選んだ骨に寄る", typeof(MtWindow), KeyCode.F)] static void ScF(ShortcutArguments a) => Sc(a, "KeyF");
        [Shortcut("SisMotionUni/取り消し", typeof(MtWindow), KeyCode.Z, ShortcutModifiers.Action)] static void ScZ(ShortcutArguments a) => Sc(a, "Ctrl+KeyZ");
        [Shortcut("SisMotionUni/やり直し", typeof(MtWindow), KeyCode.Y, ShortcutModifiers.Action)] static void ScY(ShortcutArguments a) => Sc(a, "Ctrl+KeyY");
        [Shortcut("SisMotionUni/コピー", typeof(MtWindow), KeyCode.C, ShortcutModifiers.Action)] static void ScC(ShortcutArguments a) => Sc(a, "Ctrl+KeyC");
        [Shortcut("SisMotionUni/貼り付け", typeof(MtWindow), KeyCode.V, ShortcutModifiers.Action)] static void ScV(ShortcutArguments a) => Sc(a, "Ctrl+KeyV");
        [Shortcut("SisMotionUni/反転して貼り付け", typeof(MtWindow), KeyCode.V, ShortcutModifiers.Action | ShortcutModifiers.Shift)] static void ScSV(ShortcutArguments a) => Sc(a, "Ctrl+Shift+KeyV");
        [Shortcut("SisMotionUni/.anim保存", typeof(MtWindow), KeyCode.S, ShortcutModifiers.Action)] static void ScS(ShortcutArguments a) => Sc(a, "Ctrl+KeyS");
        [Shortcut("SisMotionUni/.anim別名保存", typeof(MtWindow), KeyCode.S, ShortcutModifiers.Action | ShortcutModifiers.Shift)] static void ScSS(ShortcutArguments a) => Sc(a, "Ctrl+Shift+KeyS");
        [Shortcut("SisMotionUni/プロジェクト保存", typeof(MtWindow), KeyCode.S, ShortcutModifiers.Action | ShortcutModifiers.Alt)] static void ScAS(ShortcutArguments a) => Sc(a, "Ctrl+Alt+KeyS");
        [Shortcut("SisMotionUni/開く", typeof(MtWindow), KeyCode.O, ShortcutModifiers.Action)] static void ScO(ShortcutArguments a) => Sc(a, "Ctrl+KeyO");
        [Shortcut("SisMotionUni/動かすアバターを入れ替え", typeof(MtWindow), KeyCode.Q)] static void ScQ(ShortcutArguments a) => Sc(a, "KeyQ");

        static readonly Dictionary<KeyCode, string> CODE = BuildCodes();
        static Dictionary<KeyCode, string> BuildCodes()
        {
            var d = new Dictionary<KeyCode, string>();
            for (var k = KeyCode.A; k <= KeyCode.Z; k++) d[k] = "Key" + k;
            for (int n = 0; n <= 9; n++) { d[KeyCode.Alpha0 + n] = "Digit" + n; d[KeyCode.Keypad0 + n] = "Numpad" + n; }
            for (int n = 1; n <= 15; n++) d[KeyCode.F1 + n - 1] = "F" + n;
            d[KeyCode.Comma] = "Comma"; d[KeyCode.Period] = "Period"; d[KeyCode.Slash] = "Slash"; d[KeyCode.Semicolon] = "Semicolon"; d[KeyCode.Quote] = "Quote";
            d[KeyCode.LeftBracket] = "BracketLeft"; d[KeyCode.RightBracket] = "BracketRight"; d[KeyCode.Backslash] = "Backslash"; d[KeyCode.Minus] = "Minus"; d[KeyCode.Equals] = "Equal";
            d[KeyCode.BackQuote] = "Backquote"; d[KeyCode.Space] = "Space"; d[KeyCode.Delete] = "Delete"; d[KeyCode.Backspace] = "Backspace"; d[KeyCode.Escape] = "Escape";
            d[KeyCode.Return] = "Enter"; d[KeyCode.KeypadEnter] = "NumpadEnter"; d[KeyCode.Tab] = "Tab";
            d[KeyCode.LeftArrow] = "ArrowLeft"; d[KeyCode.RightArrow] = "ArrowRight"; d[KeyCode.UpArrow] = "ArrowUp"; d[KeyCode.DownArrow] = "ArrowDown";
            d[KeyCode.Home] = "Home"; d[KeyCode.End] = "End"; d[KeyCode.PageUp] = "PageUp"; d[KeyCode.PageDown] = "PageDown"; d[KeyCode.Insert] = "Insert";
            return d;
        }

        /// <summary>comboOf</summary>
        static string Combo(Event e)
        {
            if (!CODE.TryGetValue(e.keyCode, out string code)) return "";
            return (e.control || e.command ? "Ctrl+" : "") + (e.shift ? "Shift+" : "") + (e.alt ? "Alt+" : "") + code;
        }

        string lastCombo; double lastComboAt;

        /// <summary>キーの割り当てを動かす。返り値: 動かしたか</summary>
        bool RunCombo(string combo)
        {
            if (pg?.M == null || string.IsNullOrEmpty(combo)) return false;
            if (modal == "settings" && keyCapture != null) return CaptureKey(combo);
            // 同じキーが Shortcut とコマンド（Copy など）の両方から来ても 1 回だけ
            double now = EditorApplication.timeSinceStartup;
            if (combo == lastCombo && now - lastComboAt < 0.05) return true;
            string id = pg.CFG.actionOf(combo);
            if (combo == "Escape") { ikPopOpen = false; if (modal == "help") { modal = null; Repaint(); return true; } if (modal == "settings") { CloseSettings(); return true; } }
            if (id == null) return false;
            bool mod = combo.StartsWith("Ctrl+") || combo.Contains("Alt+");
            bool anywhere = Settings.WHILE_TYPING.Contains(id) && mod;
            if (modal != null && !(anywhere && modal != "ask")) return false;
            bool typing = EditorGUIUtility.editingTextField;
            if (typing && !anywhere) return false;
            lastCombo = combo; lastComboAt = now;
            pg.RUN()[id]();
            UpdateTitle();
            Repaint();
            return true;
        }

        static readonly Dictionary<string, string> COMMAND = new Dictionary<string, string>
        {
            ["Copy"] = "Ctrl+KeyC", ["Paste"] = "Ctrl+KeyV", ["Delete"] = "Delete", ["SoftDelete"] = "Delete", ["FrameSelected"] = "KeyF", ["FrameSelectedWithLock"] = "KeyF",
            ["UndoRedoPerformed"] = null,
        };

        void HandleKeys(Event e)
        {
            if (pg?.M == null) return;
            if ((e.type == EventType.ValidateCommand || e.type == EventType.ExecuteCommand) && COMMAND.TryGetValue(e.commandName, out string c) && c != null)
            {
                if (EditorGUIUtility.editingTextField || modal != null) return;
                if (e.type == EventType.ValidateCommand) { if (pg.CFG.actionOf(c) != null) e.Use(); return; }
                if (RunCombo(c)) e.Use();
                return;
            }
            if (e.type != EventType.KeyDown || e.keyCode == KeyCode.None || modal != null) return;
            string combo = Combo(e);
            if (combo == "" || SHORTCUT.Contains(combo)) return;
            if (RunCombo(combo)) e.Use();
        }
    }

    /// <summary>再コンパイルの前に、ウィンドウの中身（キー・取り消しの履歴・今のポーズ・選択・カメラ）を覚えておく</summary>
    static class MtState
    {
        static List<object> L(params object[] a) => new List<object>(a);
        static object Qa(Q q) => q == null ? null : (object)L(q.x, q.y, q.z, q.w);
        static object Va(V3 v) => v == null ? null : (object)L(v.x, v.y, v.z);
        static Q Q(object o) { var d = MtJson.Doubles(o); return d == null ? null : new Q(d[0], d[1], d[2], d[3]); }
        static V3 V(object o) { var d = MtJson.Doubles(o); return d == null ? null : new V3(d[0], d[1], d[2]); }
        static object K(Key k) => L(k.f, Qa(k.q), Va(k.p), k.v);
        static Key Kr(object o) { var a = (List<object>)o; return new Key { f = MtJson.D(a[0]), q = a[1] == null ? null : Q(a[1]), p = a[2] == null ? null : V(a[2]), v = MtJson.D(a[3]) }; }

        static JObj Snap(Snapshot s)
        {
            var o = new JObj();
            o["name"] = s.name; o["fps"] = s.fps; o["frameCount"] = (double)s.frameCount; o["loop"] = s.loop;
            o["tracks"] = s.tracks.Select(t => (object)L((double)t.i, t.keys.Select(K).ToList())).ToList();
            o["shapes"] = s.shapes.Select(t => (object)L(t.id, t.keys.Select(K).ToList())).ToList();
            o["interp"] = s.interp.Select(kv => (object)L((double)kv.Key, (double)kv.Value)).ToList();
            if (s.pose != null)
            {
                var p = new JObj();
                p["bones"] = s.pose.bones.Select(b => (object)L(Qa(b.q), Va(b.p))).ToList();
                p["shapes"] = MtJson.Nums(s.pose.shapes ?? new double[0]);
                o["pose"] = p;
            }
            o["edited"] = s.edited.Select(i => (object)(double)i).ToList();
            o["shapeEdited"] = s.shapeEdited.Select(x => (object)x).ToList();
            o["frame"] = (double)s.frame;
            return o;
        }
        static Snapshot Unsnap(JObj o)
        {
            var s = new Snapshot
            {
                name = o.Str("name"), fps = o.Num("fps"), frameCount = (int)o.Num("frameCount"), loop = o["loop"] is bool b && b,
                tracks = o.Arr("tracks").Select(t => { var a = (List<object>)t; return ((int)MtJson.D(a[0]), ((List<object>)a[1]).Select(Kr).ToList()); }).ToList(),
                shapes = o.Arr("shapes").Select(t => { var a = (List<object>)t; return ((string)a[0], ((List<object>)a[1]).Select(Kr).ToList()); }).ToList(),
                interp = o.Arr("interp").Select(t => { var a = (List<object>)t; return new KeyValuePair<int, int>((int)MtJson.D(a[0]), (int)MtJson.D(a[1])); }).ToList(),
                edited = o.Arr("edited").Select(x => (int)MtJson.D(x)).ToList(),
                shapeEdited = o.Arr("shapeEdited").Select(x => (string)x).ToList(),
                frame = (int)o.Num("frame"),
            };
            if (o.Obj("pose") is JObj p)
                s.pose = new PoseSave
                {
                    bones = p.Arr("bones").Select(x => { var a = (List<object>)x; return (Q(a[0]), V(a[1])); }).ToList(),
                    shapes = MtJson.Doubles(p["shapes"]),
                };
            return s;
        }

        public static JObj Save(MtWindow w, MtPage pg)
        {
            var S = pg.S;
            var o = new JObj();
            o["now"] = Snap(pg.snapshot());
            o["undo"] = pg.undoStack.Select(s => (object)Snap(s)).ToList();
            o["redo"] = pg.redoStack.Select(s => (object)Snap(s)).ToList();
            o["breath"] = pg.D.breath; o["natural"] = pg.D.natural;
            if (S.sel != null) { var s = new JObj(); s["kind"] = S.sel.kind; s["i"] = (double)S.sel.i; s["limb"] = (double)S.sel.limb; o["sel"] = s; }
            o["tab"] = S.tab; o["autoKey"] = S.autoKey; o["ik"] = S.ik; o["space"] = S.space; o["mode"] = S.mode; o["boneView"] = S.boneView;
            o["dirty"] = S.dirty; o["shapeSel"] = S.shapeSel; o["unityPath"] = pg.unityPath; o["unityDir"] = pg.unityDir;
            o["cam"] = L(Va(pg.camera.position), Qa(pg.camera.quaternion), Va(pg.orbit.target), pg.camera.near, pg.camera.far);
            o["tl"] = L(pg.TL.start, pg.TL.ppf, pg.TL.fit, pg.TL.scrollY);
            o["tlSel"] = pg.TL.sel.Select(x => (object)x).ToList();
            o["collapsed"] = pg.collapsed.Select(i => (object)(double)i).ToList();
            o["openMeshes"] = pg.openMeshes.Select(x => (object)x).ToList();
            o["status"] = pg.status; o["statusErr"] = pg.statusErr;
            o["filter"] = pg.filter;
            var pd = pg.projectData().Obj("pair");
            if (pd != null) o["pair"] = pd;
            return o;
        }

        public static void Restore(MtWindow w, MtPage pg, JObj o)
        {
            var S = pg.S;
            pg.restoreSnapshot(Unsnap(o.Obj("now")));
            pg.undoStack.Clear(); pg.undoStack.AddRange(o.Arr("undo").Select(x => Unsnap((JObj)x)));
            pg.redoStack.Clear(); pg.redoStack.AddRange(o.Arr("redo").Select(x => Unsnap((JObj)x)));
            if (o.Obj("breath") is JObj br) pg.D.breath = br;
            if (o.Obj("natural") is JObj na) pg.D.natural = na;
            S.tab = o.Str("tab") ?? "bones"; S.autoKey = o["autoKey"] is bool ak && ak; S.ik = !(o["ik"] is bool ik) || ik;
            S.space = o.Str("space") ?? "local"; S.mode = o.Str("mode") ?? "rotate"; S.boneView = o.Str("boneView") ?? "human";
            S.dirty = o["dirty"] is bool d && d; S.shapeSel = o.Str("shapeSel");
            pg.unityPath = o.Str("unityPath"); pg.unityDir = o.Str("unityDir") ?? "Assets";
            var cam = o.Arr("cam");
            pg.camera.position.Copy(V(cam[0])); pg.camera.quaternion.Copy(Q(cam[1])); pg.orbit.target.Copy(V(cam[2]));
            pg.camera.near = MtJson.D(cam[3]); pg.camera.far = MtJson.D(cam[4]); pg.camera.UpdateProjectionMatrix();
            pg.orbit.Update();
            var tl = o.Arr("tl");
            pg.TL.start = MtJson.D(tl[0]); pg.TL.ppf = MtJson.D(tl[1]); pg.TL.fit = tl[2] is bool f && f; pg.TL.scrollY = MtJson.D(tl[3]);
            pg.TL.sel = new OSet<string>(o.Arr("tlSel").Select(x => (string)x));
            pg.collapsed.Clear(); foreach (var x in o.Arr("collapsed")) pg.collapsed.Add((int)MtJson.D(x));
            pg.openMeshes.Clear(); foreach (var x in o.Arr("openMeshes")) pg.openMeshes.Add((string)x);
            pg.filter = o.Str("filter") ?? "";
            pg.syncLimbs();
            var sel = o.Obj("sel");
            if (sel != null) pg.select(new Sel { kind = sel.Str("kind"), i = (int)sel.Num("i"), limb = (int)sel.Num("limb") });
            else pg.attachGizmo();
            pg.setStatus(o.Str("status") ?? "", o["statusErr"] is bool se && se);
        }
    }
}
