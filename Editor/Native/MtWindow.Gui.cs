using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MotionTool.Native
{
    /// <summary>色（CSS の書き方）</summary>
    static class Css
    {
        static readonly Dictionary<string, Color> cache = new Dictionary<string, Color>();
        public static Color C(string css)
        {
            if (css == null) return Color.clear;
            if (cache.TryGetValue(css, out var c)) return c;
            if (css.StartsWith("#"))
            {
                string h = css.Substring(1);
                if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
                int v = int.Parse(h, NumberStyles.HexNumber);
                c = new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, 1);
            }
            else if (css.StartsWith("rgba("))
            {
                var p = css.Substring(5, css.Length - 6).Split(',');
                c = new Color(float.Parse(p[0], CultureInfo.InvariantCulture) / 255f, float.Parse(p[1], CultureInfo.InvariantCulture) / 255f, float.Parse(p[2], CultureInfo.InvariantCulture) / 255f, float.Parse(p[3], CultureInfo.InvariantCulture));
            }
            else c = Color.magenta;
            return cache[css] = c;
        }
        public static readonly Color bg = C("#1c1d20"), panel = C("#25272b"), panel2 = C("#2f3136"), line = C("#3a3d44"), text = C("#d9dbe0"), dim = C("#8a8f99"),
            accent = C("#4ea1ff"), key = C("#e2b340"), sel = C("#ff8a3d"), red = C("#e0605a"), on = C("#2b4666"), hover = C("#2c2f35"), border2 = C("#5a5f69"), menuLine = C("#50545c");
    }

    /// <summary>canvas 2D を GUI に描く（タイムライン）。座標は canvas の px ＝ GUI の点</summary>
    sealed class GuiCanvas : ICanvas2D
    {
        readonly Stack<Vector2> origins = new Stack<Vector2>();
        Vector2 o;
        GUIStyle st;
        public void Begin(Rect r)
        {
            GUI.BeginClip(r);
            origins.Clear(); o = Vector2.zero;
            if (st == null) st = new GUIStyle(EditorStyles.label) { padding = new RectOffset(), margin = new RectOffset(), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Overflow, wordWrap = false };
        }
        public void End() { while (origins.Count > 0) PopClip(); GUI.EndClip(); }
        Vector2 P(double x, double y) => new Vector2((float)x - o.x, (float)y - o.y);
        public void FillRect(double x, double y, double w, double h, string css)
        {
            if (w <= 0 || h <= 0) return;
            var p = P(x, y);
            EditorGUI.DrawRect(new Rect(p.x, p.y, (float)w, (float)h), Css.C(css));
        }
        public void Line(double x0, double y0, double x1, double y1, string css, double width = 1)
        {
            Handles.color = Css.C(css);
            if (width <= 1) Handles.DrawLine(P(x0, y0), P(x1, y1));
            else Handles.DrawAAPolyLine((float)width * 1.6f, P(x0, y0), P(x1, y1));
        }
        public void Poly(double[] xy, string fill, string stroke)
        {
            var pts = new Vector3[xy.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = P(xy[i * 2], xy[i * 2 + 1]);
            if (fill != null) { Handles.color = Css.C(fill); Handles.DrawAAConvexPolygon(pts); }
            if (stroke != null) { Handles.color = Css.C(stroke); var loop = pts.Concat(new[] { pts[0] }).ToArray(); Handles.DrawPolyLine(loop); }
        }
        public void Circle(double cx, double cy, double r, string fill, string stroke)
        {
            var c = P(cx, cy);
            if (fill != null) { Handles.color = Css.C(fill); Handles.DrawSolidDisc(c, Vector3.forward, (float)r); }
            if (stroke != null) { Handles.color = Css.C(stroke); Handles.DrawWireDisc(c, Vector3.forward, (float)r); }
        }
        public void Text(string s, double x, double y, double px, string css)
        {
            st.fontSize = (int)Math.Round(px);
            st.normal.textColor = Css.C(css);
            var p = P(x, y);
            GUI.Label(new Rect(p.x, p.y - (float)px, 2000, (float)px * 2), s, st);
        }
        public void PushClip(double x, double y, double w, double h)
        {
            var p = P(x, y);
            GUI.BeginClip(new Rect(p.x, p.y, Math.Max(0, (float)w), Math.Max(0, (float)h)));
            origins.Push(o);
            o = new Vector2((float)x, (float)y);
        }
        public void PopClip() { GUI.EndClip(); o = origins.Pop(); }
    }

    public sealed partial class MtWindow
    {
        const float SIDE_W = 240, BTN_H = 23;
        readonly GuiCanvas canvas = new GuiCanvas();
        [NonSerialized] GUIStyle sText, sCenter, sSmall, sField;
        Rect viewRect, tlRect, sideListRect, tlResizeRect;
        Vector2 sideScroll;
        string tlCursor = "default";

        void Styles()
        {
            if (sText != null) return;
            sText = new GUIStyle(EditorStyles.label) { fontSize = 12, padding = new RectOffset(), margin = new RectOffset(), alignment = TextAnchor.MiddleLeft, clipping = TextClipping.Clip, wordWrap = false };
            sText.normal.textColor = Css.text;
            sCenter = new GUIStyle(sText) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            sSmall = new GUIStyle(sText) { fontSize = 9, alignment = TextAnchor.MiddleCenter };
            sField = new GUIStyle(EditorStyles.textField) { fontSize = 12, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(4, 4, 2, 2) };
            sField.normal.textColor = sField.focused.textColor = sField.hover.textColor = Css.text;
        }

        float TextW(string s, GUIStyle st = null) => (st ?? sText).CalcSize(new GUIContent(s)).x;

        static void Fill(Rect r, Color c) => EditorGUI.DrawRect(r, c);
        static void Border(Rect r, Color c)
        {
            Fill(new Rect(r.x, r.y, r.width, 1), c); Fill(new Rect(r.x, r.yMax - 1, r.width, 1), c);
            Fill(new Rect(r.x, r.y, 1, r.height), c); Fill(new Rect(r.xMax - 1, r.y, 1, r.height), c);
        }
        void Label(Rect r, string s, Color c, GUIStyle st = null)
        {
            if (Event.current.type != EventType.Repaint) return;
            st = st ?? sText;
            var old = st.normal.textColor;
            st.normal.textColor = c;
            st.Draw(r, s, false, false, false, false);
            st.normal.textColor = old;
        }

        float BtnW(string label) => TextW(label) + 16;

        /// <summary>ページの button（.on・:hover・:disabled）</summary>
        bool Button(Rect r, string label, bool on = false, bool disabled = false, string tip = null)
        {
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                bool hover = !disabled && r.Contains(e.mousePosition) && modal == null;
                Fill(r, on ? Css.on : Css.panel2);
                Border(r, on ? Css.accent : hover ? Css.border2 : Css.line);
                var c = Css.text; if (disabled) c.a = 0.4f;
                Label(r, label, c, sCenter);
            }
            if (disabled) { GUI.Label(r, new GUIContent("", tip), GUIStyle.none); return false; }
            return GUI.Button(r, new GUIContent("", tip), GUIStyle.none);
        }

        // ---------------- 全体 ----------------

        /// <summary>元のページは毎フレーム描く。ウィンドウは頼まれたときしか描かないので、マウス・キーで何か動いたらすぐ描き直す（しないと次の操作まで 1 つ前の姿が残る）</summary>
        void OnGUI()
        {
            var t = Event.current.type;
            OnGUIBody();
            if (t != EventType.Repaint && t != EventType.Layout && t != EventType.Used && Event.current.type == EventType.Used) Repaint();
        }

        void OnGUIBody()
        {
            Styles();
            var e = Event.current;
            var W = position.width; var H = position.height;
            Fill(new Rect(0, 0, W, H), Css.bg);
            if (pg?.M == null)
            {
                Label(new Rect(0, 0, W, H), "ヒエラルキーでアバターを選んで、Tools/SisMotionUniを選んでください", Css.dim, new GUIStyle(sCenter) { fontSize = 14 });
                return;
            }
            if (e.type == EventType.Repaint)
            {
                double now = EditorApplication.timeSinceStartup;
                pg.tick(now - lastTick);
                lastTick = now;
            }
            HandleKeys(e);
            HandleDrop(e);

            float tbH = Toolbar(W);
            float tlTop = H - TimelineHeight(W);
            float vpw = videoOn ? VideoWidth(W) : 0;
            viewRect = new Rect(SIDE_W, tbH, Mathf.Max(1, W - SIDE_W - vpw), Mathf.Max(1, tlTop - tbH));
            videoRect = new Rect(viewRect.xMax, tbH, vpw, Mathf.Max(1, tlTop - tbH));
            Resize();

            // 前に出る物（メニュー・小さい窓）は先に入力を取る
            if (modal != null && e.type != EventType.Repaint && e.type != EventType.Layout) { ModalInput(e); }
            if (ikPopOpen && e.type == EventType.MouseDown && !ikPopRect.Contains(e.mousePosition) && !ikBtnRect.Contains(e.mousePosition)) ikPopOpen = false;
            if (modal == null) PopOutside(e);

            Side(new Rect(0, tbH, SIDE_W, tlTop - tbH));
            View(e);
            if (videoOn) VideoPane(videoRect);
            Timeline(new Rect(0, tlTop, W, H - tlTop));
            ToolbarDraw(W, tbH);
            if (ikPopOpen) IkPop();
            if (modal == null) Pops(W);
            if (modal != null) ModalDraw(W, H);
            if (e.type == EventType.Repaint) pg.afterRender();
        }

        void Resize()
        {
            if (pg == null) return;
            if (Math.Abs(pg.viewW - viewRect.width) > 0.01 || Math.Abs(pg.viewH - viewRect.height) > 0.01) pg.resize(viewRect.width, viewRect.height);
        }

        // ---------------- ツールバー ----------------

        sealed class TbItem { public string label, tip, id; public Action run; public bool on, disabled, sep, field; public float w; public Rect r; public bool ikList; }
        readonly List<TbItem> tb = new List<TbItem>();
        Rect statusRect, ikBtnRect;

        float Toolbar(float W)
        {
            tb.Clear();
            var S = pg.S; var M = pg.M;
            bool generic = M.generic;
            bool noIk = generic && M.limbs.Count == 0 && !pg.hasHeadIK();
            void B(string l, Action run, bool on = false, bool dis = false, string tip = null, bool ikList = false, string id = null) => tb.Add(new TbItem { label = l, run = run, on = on, disabled = dis, tip = tip, w = BtnW(l), ikList = ikList, id = id });
            void Sep() => tb.Add(new TbItem { sep = true, w = 7 });
            var run = pg.RUN();
            B("新規", run["newDoc"], tip: "キーを全部消して最初から");
            B("開く", run["openProj"], tip: ".sismotion（プロジェクト）を開く");
            B("プロジェクト保存", run["saveProj"], tip: "キー・呼吸などをそのまま .sismotion に保存する（あとで開いて続きを作れる）");
            B(".anim保存", run["save"], tip: "Ctrl+S");
            B(".anim別名保存", run["saveAs"]);
            Sep();
            B("移動", run["move"], S.mode == "translate", tip: "W");
            B("回転", run["rotate"], S.mode == "rotate", tip: "E");
            B(S.space == "local" ? "ローカル" : "ワールド", run["space"], tip: "X");
            Sep();
            B("IK", run["ik"], S.ik, noIk, "手先・足先をIKで動かす");
            B("▾", () => ikPopOpen = !ikPopOpen, false, noIk, "IKごとに、出す・しまう・固定する", true);
            B("固定", run["pin"], S.pinOn, !S.ik || noIk, "IKの固定をまとめて入 / 切する。切っても、IKごとの固定（「▾」）は覚えている");
            B("自動キー", run["autoKey"], S.autoKey, tip: "動かし終えたらキーを打つ");
            B("対称", pg.toggleSym, S.sym, tip: "左右の骨を一緒に動かす");
            B("上限", pg.toggleLimits, S.limits, generic, "首や手首などを回しすぎないようにする");
            B("伝染", pg.toggleFalloff, S.falloff, tip: "キーを打つとき、前後のキーにも同じ動きを少しずつ足す（離れるほど弱く）");
            tb.Add(new TbItem { field = true, w = 44, disabled = !S.falloff });
            Sep();
            B("ポーズ ▾", PoseMenu, id: "pose");
            B(pg.boneViewLabel(), run["boneView"], tip: "骨の表示");
            B("オニオン", pg.toggleOnion, S.onion, tip: "前後のキーの骨を重ねる");
            B("手パッド", pg.toggleHandPad, pg.handPad, generic, "手首か指を選んだとき、指を曲げる・開くパッドを出す");
            B("呼吸", () => TogglePop("breath"), MtJson.Truthy(pg.D.breath["on"]), generic, id: "breath");
            if (pg.EXPERIMENTAL) B("補正", () => TogglePop("nat"), pg.natAny(), false, "動きの補正（実験的な機能）", id: "nat");
            B("動画", ToggleVideo, videoOn);
            if (pg.EXPERIMENTAL) B("相手 ▾", () => TogglePop("pair"), pg.P.M != null && pg.P.show, false, "2人目のアバター（相手役）を出して、同じタイムラインで一緒に再生する", id: "pair");
            if (pg.P.M != null)
            {
                B(pg.second ? "⇄ 2体目" : "⇄ 1体目", pg.switchActor, false, false, "動かすほうを入れ替える（ロックを外していれば、相手役の体のクリックでも入れ替わる）");
                B("相手を表示", () => { pg.P.show = !pg.P.show; pg.pairChanged(); }, pg.P.show, false, "相手役を出す / 隠す");
            }
            B("設定", OpenSettings, tip: "マウスとキーの割り当て・保存のしかた");
            B("シーン", ToggleScene, view.InScene, !CanScene, "シーンの物も写す");
            B("?", () => modal = "help");
            // flex-wrap: gap 4、padding 4px 6px
            float x = 6, y = 4;
            foreach (var it in tb)
            {
                if (x + it.w > W - 6 && x > 6) { x = 6; y += BTN_H + 4; }
                it.r = it.sep ? new Rect(x + 3, y + 2.5f, 1, 18) : new Rect(x, y, it.w, BTN_H);
                if (it.ikList) ikBtnRect = it.r;
                if (it.id != null) tbRects[it.id] = it.r;
                x += it.w + 4;
            }
            float sw = Mathf.Min(TextW(pg.status) + 8, W * 0.45f);
            if (x + sw > W - 6 && x > 6) { x = 6; y += BTN_H + 4; }
            statusRect = new Rect(W - 6 - sw, y, sw, BTN_H);
            return y + BTN_H + 4 + 1;
        }

        void ToolbarDraw(float W, float tbH)
        {
            if (Event.current.type == EventType.Repaint)
            {
                Fill(new Rect(0, 0, W, tbH), Css.panel);
                Fill(new Rect(0, tbH - 1, W, 1), Css.line);
            }
            foreach (var it in tb)
            {
                if (it.sep) { if (Event.current.type == EventType.Repaint) Fill(it.r, Css.line); continue; }
                if (it.field) { FalloffField(it.r, it.disabled); continue; }
                if (Button(it.r, it.label, it.on, it.disabled, it.tip) && modal == null) { it.run(); UpdateTitle(); }
            }
            var sr = new Rect(statusRect.x + 8, statusRect.y, statusRect.width - 8, statusRect.height);
            Label(sr, pg.status, pg.statusErr ? Css.red : Css.dim, new GUIStyle(sText) { clipping = TextClipping.Clip });
        }

        // ---------------- IK の小さい窓（ikPop） ----------------

        [NonSerialized] bool ikPopOpen;
        Rect ikPopRect;
        void IkPop()
        {
            var e = Event.current;
            var S = pg.S;
            float x = ikBtnRect.x, y = ikBtnRect.yMax + 4;
            var rows = MtPage.IK_KINDS.Where(k => pg.ikExists(k[0])).ToList();
            string note = "固定したIKは、体を動かしてもその場に残る（赤い印）";
            float w = Mathf.Max(BtnW("全部出す") + BtnW("全部しまう") + BtnW("固定を全部外す") + 10, TextW(note)) + 16;
            float h = 6 + BTN_H + 5 + rows.Count * (BTN_H + 2) + 5 + 18 + 6;
            ikPopRect = new Rect(x, y, w, h);
            if (e.type == EventType.Repaint)
            {
                Fill(ikPopRect, Css.panel2);
                Border(ikPopRect, Css.menuLine);
            }
            float cx = x + 8, cy = y + 6;
            foreach (var (label, what, v) in new[] { ("全部出す", "show", true), ("全部しまう", "show", false), ("固定を全部外す", "pin", false) })
            {
                var r = new Rect(cx, cy, BtnW(label), BTN_H);
                if (Button(r, label, false, !S.ik)) pg.setAllIk(what, v);
                cx += r.width + 5;
            }
            cy += BTN_H + 5;
            foreach (var k in rows)
            {
                cx = x + 8;
                Label(new Rect(cx, cy, 36, BTN_H), k[1], Css.text);
                cx += 36 + 5;
                foreach (var (what, text) in new[] { ("show", "出す"), ("pin", "固定") })
                {
                    bool cur = what == "show" ? S.ikOpt[k[0]].show : S.ikOpt[k[0]].pin;
                    var r = new Rect(cx, cy + 4, 15, 15);
                    EditorGUI.BeginDisabledGroup(!S.ik);
                    bool nv = EditorGUI.Toggle(r, cur);
                    EditorGUI.EndDisabledGroup();
                    var lr = new Rect(cx + 17, cy, TextW(text), BTN_H);
                    Label(lr, text, S.ik ? Css.text : Css.dim);
                    if (S.ik && e.type == EventType.MouseDown && e.button == 0 && lr.Contains(e.mousePosition)) { nv = !cur; e.Use(); }
                    if (nv != cur) pg.setIkOpt(k[0], what, nv);
                    cx += 17 + lr.width + 5;
                }
                cy += BTN_H + 2;
            }
            cy += 3;
            Label(new Rect(x + 8, cy, w - 16, 18), note, Css.dim);
            if (e.type == EventType.MouseDown && ikPopRect.Contains(e.mousePosition)) e.Use();
        }

        // ---------------- 小さい窓（ask・help） ----------------

        [NonSerialized] string modal; // "ask" / "help"
        [NonSerialized] string askTitle, askValue;
        Action<string> askDone;
        bool askFocus;

        void Ask(string title, string value, Action<string> done)
        {
            modal = "ask"; askTitle = title; askValue = value; askDone = done; askFocus = true;
            Repaint();
        }
        void AskEnd(bool ok)
        {
            var d = askDone; string v = askValue;
            modal = null; askDone = null;
            GUI.FocusControl(null);
            d?.Invoke(ok ? v : null);
            Repaint();
        }

        void ModalInput(Event e)
        {
            if (e.type == EventType.KeyDown)
            {
                if (modal == "settings" && keyCapture != null) { CaptureKey(Combo(e)); e.Use(); return; }
                if (e.keyCode == KeyCode.Escape) { if (modal == "ask") AskEnd(false); else if (modal == "settings") CloseSettings(); else modal = null; e.Use(); return; }
                if (modal == "ask" && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)) { AskEnd(true); e.Use(); return; }
            }
            if (e.type == EventType.MouseDown && modal == "help" && !modalBox.Contains(e.mousePosition)) { modal = null; e.Use(); }
        }

        Rect modalBox;
        void ModalDraw(float W, float H)
        {
            var e = Event.current;
            if (e.type == EventType.Repaint) Fill(new Rect(0, 0, W, H), new Color(0, 0, 0, 0.45f));
            if (modal == "ask")
            {
                float bw = Mathf.Min(440, W * 0.8f) + 28, bh = 12 + 20 + BTN_H + 10 + BTN_H + 12;
                modalBox = new Rect((W - bw) / 2, (H - bh) / 2, bw, bh);
                if (e.type == EventType.Repaint) { Fill(modalBox, Css.panel); Border(modalBox, Css.menuLine); }
                Label(new Rect(modalBox.x + 14, modalBox.y + 12, bw - 28, 18), askTitle, Css.text, new GUIStyle(sText) { fontStyle = FontStyle.Bold, fontSize = 13 });
                GUI.SetNextControlName("mtAsk");
                askValue = EditorGUI.TextField(new Rect(modalBox.x + 14, modalBox.y + 32, bw - 28, BTN_H), askValue, sField);
                if (askFocus) { EditorGUI.FocusTextInControl("mtAsk"); askFocus = false; }
                float by = modalBox.y + 32 + BTN_H + 10;
                var ok = new Rect(modalBox.xMax - 14 - BtnW("OK"), by, BtnW("OK"), BTN_H);
                var no = new Rect(ok.x - 6 - BtnW("やめる"), by, BtnW("やめる"), BTN_H);
                bool keep = modal == "ask";
                modal = null; // ボタンを押せるように
                if (Button(no, "やめる")) { modal = "ask"; AskEnd(false); return; }
                if (Button(ok, "OK")) { modal = "ask"; AskEnd(true); return; }
                if (keep) modal = "ask";
            }
            else if (modal == "settings") SettingsDraw(W, H);
            else if (modal == "help")
            {
                var rows = HelpRows();
                float kw = rows.Max(r => TextW(r.k)) + 10;
                float bw = Mathf.Min(520, W - 40);
                float vw = bw - 28 - kw;
                var wrap = new GUIStyle(sText) { wordWrap = true };
                float th = rows.Sum(r => Mathf.Max(18, wrap.CalcHeight(new GUIContent(r.v), vw)) + 4);
                string note = "「.anim保存」で、Unityのプロジェクトに.animができる。「プロジェクト保存」で.sismotionに残せる" +
                    (pg.M.generic ? "。人型でないモデルは、骨を回して作る（" + (pg.EXPERIMENTAL ? "脚と頭のIKは試験的。" : "IK・") + "手パッド・呼吸・上限は使えない。位置を動かせるのは、ルートと、ルートのすぐ下の骨）" : "") +
                    (!pg.EXPERIMENTAL ? "" : "。「相手」で2人目のアバターを出して一緒に再生できる。Qで動かすほうが入れ替わる。相手役は最初ロックされていて、クリックで触れない（「相手」のロックを外すと、相手の体のクリックで入れ替わり、「くっつける」が使える）。「補正」は足のすべり・重心・空中・遅れを直す（再生と保存のときだけ）");
                float nh = wrap.CalcHeight(new GUIContent(note), bw - 28) + 8;
                float bh = Mathf.Min(H * 0.86f, 12 + 22 + th + nh + 12);
                modalBox = new Rect((W - bw) / 2, (H - bh) / 2, bw, bh);
                if (e.type == EventType.Repaint) { Fill(modalBox, Css.panel); Border(modalBox, Css.menuLine); }
                Label(new Rect(modalBox.x + 14, modalBox.y + 12, bw - 28, 18), "操作", Css.text, new GUIStyle(sText) { fontStyle = FontStyle.Bold, fontSize = 13 });
                float y = modalBox.y + 34;
                GUI.BeginClip(new Rect(modalBox.x, y, bw, modalBox.yMax - 12 - y));
                float yy = 0;
                foreach (var (k, v) in rows)
                {
                    float rh = Mathf.Max(18, wrap.CalcHeight(new GUIContent(v), vw));
                    Label(new Rect(14, yy, kw, 18), k, Css.key);
                    if (e.type == EventType.Repaint) { var old = wrap.normal.textColor; wrap.normal.textColor = Css.text; wrap.Draw(new Rect(14 + kw, yy, vw, rh), v, false, false, false, false); wrap.normal.textColor = old; }
                    yy += rh + 4;
                }
                if (e.type == EventType.Repaint) { var old = wrap.normal.textColor; wrap.normal.textColor = Css.dim; wrap.Draw(new Rect(14, yy + 4, bw - 28, nh), note, false, false, false, false); wrap.normal.textColor = old; }
                GUI.EndClip();
            }
            if (e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.ScrollWheel || e.type == EventType.MouseDrag) e.Use();
        }

        List<(string k, string v)> HelpRows()
        {
            var o = new List<(string, string)>();
            var CFG = pg.CFG;
            string mouseLabel(Settings.MB b) => b == null ? "なし" : (b.ctrl ? "Ctrl+" : "") + (b.shift ? "Shift+" : "") + (b.alt ? "Alt+" : "") + new[] { "左", "中", "右" }[b.button] + "ドラッグ";
            o.Add(("クリック", "骨を選ぶ（体をクリックしても選べる）"));
            foreach (var (id, label) in new[] { ("orbit", "視点を回す"), ("pan", "視点をずらす"), ("zoom", "寄る・引く（ドラッグ）") })
                if (CFG.mouse.TryGetValue(id, out var b) && b != null) o.Add((mouseLabel(b), label));
            o.Add(("ホイール", "寄る・引く"));
            o.Add(("右クリック", "その場所のメッシュ（服など）を隠す。「表示」タブでも切り替え"));
            o.Add(("緑の四角", "ルート。全体の移動と回転（腰から下がまとめて動く）"));
            o.Add(("IK", "水色の四角（手先・足先・頭・腰）を動かすと、腕・脚・背骨と首が付いてくる。腰の四角は足先を残して腰を動かし、回すと腰だけが回る（胸の向きはそのまま）。桃色の四角は頭の向きの的。「▾」でIKごとに出す・しまう・固定する。「固定」を切ると、IKごとの固定を覚えたまま効かなくする。固定したIK（赤）は、体を動かしてもその場に残る"));
            o.Add(("手パッド", "手首か指を選ぶと右上に出る。赤い所を縦にドラッグで関節を曲げる（Shiftで指全体、手のひらで4本まとめて）、青い所を横にドラッグで指を開く。クリックでその骨を選ぶ"));
            foreach (var a in Settings.ACTIONS)
                if (CFG.keys.TryGetValue(a[0], out var kk) && !string.IsNullOrEmpty(kk)) o.Add((Settings.comboLabel(kk), a[1]));
            o.Add(("目盛り", "ドラッグでフレーム、右端の印で長さ、ホイールで拡大、ダブルクリックで全体"));
            o.Add(("キー", "ドラッグで移動、何もない所のドラッグで範囲選択、Shiftで足す、右クリックでつなぎ方"));
            o.Add(("行", "名前で選ぶ、＋ かダブルクリックでキー、ホイールで縦、Shift+ホイールで横、Ctrl+ホイールで拡大"));
            return o;
        }


        // ---------------- 左（骨・シェイプ・表示） ----------------


        string slideShape; bool slidePushed;

        void Side(Rect r)
        {
            var e = Event.current;
            var S = pg.S; var M = pg.M;
            if (e.type == EventType.Repaint) { Fill(r, Css.panel); Fill(new Rect(r.xMax - 1, r.y, 1, r.height), Css.line); }
            // タブ
            float tw = (r.width - 1 - 8 - 4) / 3;
            string[] tabs = { "bones", "shapes", "meshes" };
            string[] names = { "骨", "シェイプ", pg.meshTabLabel() };
            for (int k = 0; k < 3; k++)
                if (Button(new Rect(r.x + 4 + k * (tw + 2), r.y + 4, tw, BTN_H), names[k], S.tab == tabs[k]) && modal == null) { pg.setTab(tabs[k]); GUI.FocusControl(null); }
            if (e.type == EventType.Repaint) Fill(new Rect(r.x, r.y + 27, r.width - 1, 1), Css.line);
            // 探す
            var fr = new Rect(r.x + 4, r.y + 32, r.width - 1 - 8, BTN_H);
            GUI.SetNextControlName("mtFilter");
            pg.filter = EditorGUI.TextField(fr, pg.filter, sField);
            if (string.IsNullOrEmpty(pg.filter) && GUI.GetNameOfFocusedControl() != "mtFilter") Label(new Rect(fr.x + 5, fr.y, fr.width, fr.height), "探す", Css.dim);
            if (e.type == EventType.Repaint) Fill(new Rect(r.x, r.y + 59, r.width - 1, 1), Css.line);
            sideListRect = new Rect(r.x, r.y + 60, r.width - 1, r.height - 60);
            if (S.tab == "bones") BoneList(sideListRect);
            else if (S.tab == "shapes") ShapeList(sideListRect);
            else MeshList(sideListRect);
        }

        List<int> BoneRows(out bool humanOnly)
        {
            var M = pg.M; var S = pg.S;
            string q = S.tab == "bones" ? pg.filter.Trim().ToLowerInvariant() : "";
            humanOnly = S.boneView == "human" && M.humanSet.Count >= 10;
            var o = new List<int>();
            for (int i = 0; i < M.bones.Count; i++)
            {
                bool show;
                if (q != "") show = M.names[i].ToLowerInvariant().Contains(q);
                else if (humanOnly) show = M.humanSet.Contains(i) || i == M.rootBone;
                else { show = true; for (int p = M.parent[i]; p >= 0; p = M.parent[p]) if (pg.collapsed.Contains(p)) { show = false; break; } }
                if (show) o.Add(i);
            }
            return o;
        }

        void BoneList(Rect r)
        {
            var e = Event.current; var M = pg.M; var S = pg.S;
            int sel = pg.selectedBone();
            if (pg.selChanged)
            {
                pg.selChanged = false;
                if (sel >= 0)
                {
                    for (int p = M.parent[sel]; p >= 0; p = M.parent[p]) pg.collapsed.Remove(p);
                    var rows0 = BoneRows(out _);
                    int at = rows0.IndexOf(sel);
                    if (at >= 0)
                    {
                        float y0 = 2 + at * 19;
                        if (y0 < sideScroll.y) sideScroll.y = y0;
                        else if (y0 + 19 > sideScroll.y + r.height) sideScroll.y = y0 + 19 - r.height;
                    }
                }
            }
            var rows = BoneRows(out bool humanOnly);
            var content = new Rect(0, 0, r.width - 14, 4 + rows.Count * 19);
            sideScroll = GUI.BeginScrollView(r, sideScroll, content, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            int first = Mathf.Max(0, (int)((sideScroll.y - 2) / 19)), last = Mathf.Min(rows.Count - 1, (int)((sideScroll.y + r.height) / 19) + 1);
            float rw = content.height > r.height ? r.width - 14 : r.width;
            for (int k = first; k <= last; k++)
            {
                int i = rows[k];
                var rr = new Rect(0, 2 + k * 19, rw, 19);
                int depth = M.depth[i];
                if (humanOnly) { depth = 0; for (int p = M.parent[i]; p >= 0; p = M.parent[p]) if (M.humanSet.Contains(p)) depth++; }
                float x = 2 + depth * 10;
                string tws = !humanOnly && M.children[i].Count > 0 ? (pg.collapsed.Contains(i) ? "▸" : "▾") : "";
                var twr = new Rect(x, rr.y, 12, 19);
                var t = pg.D.tracks.Get(i);
                bool keyed = t != null && t.keys.Count > 0, keynow = t != null && t.keys.Any(kk => kk.f == S.frame);
                if (e.type == EventType.Repaint)
                {
                    if (i == sel) Fill(rr, Css.on);
                    else if (rr.Contains(e.mousePosition) && modal == null) Fill(rr, Css.hover);
                    Label(twr, tws, Css.dim, sCenter);
                    Label(new Rect(x + 12, rr.y, rw - x - 12 - 16, 19), M.names[i], M.humanSet.Contains(i) ? Color.white : Css.C("#aab0ba"));
                    Label(new Rect(rw - 16, rr.y, 12, 19), "◆", keynow ? Css.key : keyed ? Css.C("#8a7433") : Color.clear, sSmall);
                }
                if (e.type == EventType.MouseDown && e.button == 0 && rr.Contains(e.mousePosition) && modal == null)
                {
                    if (tws != "" && twr.Contains(e.mousePosition)) { if (!pg.collapsed.Remove(i)) pg.collapsed.Add(i); }
                    else
                    {
                        pg.select(new Sel { kind = "bone", i = i });
                        if (e.clickCount == 2) pg.focusSelected();
                    }
                    e.Use();
                }
            }
            GUI.EndScrollView();
        }

        void ShapeList(Rect r)
        {
            var e = Event.current; var M = pg.M; var S = pg.S;
            if (M.shapes.Count == 0) { Label(new Rect(r.x + 4, r.y + 2, r.width - 8, 21), "シェイプキーはありません", Css.dim); return; }
            string q = pg.filter.Trim().ToLowerInvariant();
            var byMesh = new List<(string path, List<Shape> list)>();
            foreach (var s in M.shapes)
            {
                int at = byMesh.FindIndex(b => b.path == s.path);
                if (at < 0) { byMesh.Add((s.path, new List<Shape>())); at = byMesh.Count - 1; }
                byMesh[at].list.Add(s);
            }
            var rows = new List<(string head, Shape s)>();
            foreach (var (path, list) in byMesh)
            {
                var shown = list.Where(s => q != "" ? s.name.ToLowerInvariant().Contains(q) : pg.openMeshes.Contains(path)).ToList();
                if (shown.Count > 0 || q == "") rows.Add((path, null));
                foreach (var s in shown) rows.Add((null, s));
            }
            var content = new Rect(0, 0, r.width - 14, 4 + rows.Count * 21);
            sideScroll = GUI.BeginScrollView(r, sideScroll, content, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            float rw = content.height > r.height ? r.width - 14 : r.width;
            int first = Mathf.Max(0, (int)((sideScroll.y - 2) / 21)), last = Mathf.Min(rows.Count - 1, (int)((sideScroll.y + r.height) / 21) + 1);
            for (int k = first; k <= last; k++)
            {
                var rr = new Rect(0, 2 + k * 21, rw, 21);
                var (head, s) = rows[k];
                bool hover = rr.Contains(e.mousePosition) && modal == null;
                if (head != null)
                {
                    int n = byMesh.First(b => b.path == head).list.Count;
                    if (e.type == EventType.Repaint)
                    {
                        if (hover) Fill(rr, Css.hover);
                        string tws = q != "" ? "" : pg.openMeshes.Contains(head) ? "▾" : "▸";
                        float tx = 4;
                        if (tws != "") { Label(new Rect(tx, rr.y, 12, 21), tws, Css.dim, sCenter); tx += 12; }
                        Label(new Rect(tx, rr.y, rw - tx - 4, 21), $"{head}（{n}）", Css.dim);
                    }
                    if (e.type == EventType.MouseDown && e.button == 0 && hover) { if (!pg.openMeshes.Remove(head)) pg.openMeshes.Add(head); e.Use(); }
                    continue;
                }
                double v = Math.Round(pg.shapeValue(s.id));
                var t = pg.D.shapes.Get(s.id);
                bool keyed = t != null && t.keys.Count > 0, keynow = t != null && t.keys.Any(kk => kk.f == S.frame);
                bool edited = S.shapeEdited.Has(s.id);
                float kdX = rw - 4 - 10, valX = kdX - 4 - 24, slX = valX - 4 - 70;
                var sl = new Rect(slX, rr.y + 3.5f, 70, 14);
                if (e.type == EventType.Repaint)
                {
                    if (S.shapeSel == s.id) Fill(rr, Css.on); else if (hover) Fill(rr, Css.hover);
                    Label(new Rect(16, rr.y, slX - 4 - 16, 21), s.name, v != 0 ? Color.white : Css.C("#aab0ba"));
                    // range
                    float tt = Mathf.Clamp01((float)(v / 100));
                    Fill(new Rect(sl.x, sl.center.y - 2, sl.width, 4), Css.line);
                    Fill(new Rect(sl.x, sl.center.y - 2, sl.width * tt, 4), Css.accent);
                    var kn = new Rect(sl.x + sl.width * tt - 6, sl.center.y - 6, 12, 12);
                    Handles.color = Css.accent; Handles.DrawSolidDisc(kn.center, Vector3.forward, 6);
                    Label(new Rect(valX, rr.y, 24, 21), ((int)v).ToString(), edited ? Css.sel : Css.dim, new GUIStyle(sText) { alignment = TextAnchor.MiddleRight });
                    Label(new Rect(kdX, rr.y, 10, 21), "◆", keynow ? Css.key : keyed ? Css.C("#8a7433") : Color.clear, sSmall);
                }
                int id = GUIUtility.GetControlID(("mtShape" + s.id).GetHashCode(), FocusType.Passive, sl);
                if (e.type == EventType.MouseDown && e.button == 0 && modal == null && new Rect(sl.x - 6, rr.y, sl.width + 12, 21).Contains(e.mousePosition))
                {
                    GUIUtility.hotControl = id; slideShape = s.id; slidePushed = false;
                    Slide(s.id, e.mousePosition.x, sl);
                    e.Use();
                }
                else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == id) { Slide(s.id, e.mousePosition.x, sl); e.Use(); }
                else if (e.type == EventType.MouseUp && GUIUtility.hotControl == id)
                {
                    GUIUtility.hotControl = 0;
                    if (slidePushed) { if (S.autoKey) pg.keyShapes(new List<string> { s.id }); else pg.markDirty(); }
                    slideShape = null; slidePushed = false;
                    e.Use();
                }
                else if (e.type == EventType.MouseDown && e.button == 0 && hover && modal == null) { pg.selectShape(s.id); e.Use(); }
            }
            GUI.EndScrollView();
        }

        void Slide(string id, float mx, Rect sl)
        {
            double v = Math.Round(Mathf.Clamp01((mx - sl.x) / sl.width) * 100);
            if (v == Math.Round(pg.shapeValue(id)) && slidePushed) return;
            if (!slidePushed) { pg.pushUndo(); slidePushed = true; }
            pg.setShapeValue(id, v);
            pg.S.shapeEdited.Add(id);
            if (pg.S.shapeSel != id) pg.selectShape(id);
            Repaint();
        }

        void MeshList(Rect r)
        {
            var e = Event.current;
            var ms = pg.viewMeshes;
            float x = r.x + 4;
            if (Button(new Rect(x, r.y + 4, BtnW("全部表示"), BTN_H), "全部表示") && modal == null) pg.setMeshesVisible((m, k) => true);
            if (Button(new Rect(x + BtnW("全部表示") + 4, r.y + 4, BtnW("全部隠す"), BTN_H), "全部隠す") && modal == null) pg.setMeshesVisible((m, k) => false);
            if (e.type == EventType.Repaint) Fill(new Rect(r.x, r.y + 31, r.width, 1), Css.line);
            var lr = new Rect(r.x, r.y + 32, r.width, r.height - 32);
            string q = pg.filter.Trim().ToLowerInvariant();
            var rows = Enumerable.Range(0, ms.Count).Where(k => q == "" || ms[k].label.ToLowerInvariant().Contains(q)).ToList();
            var content = new Rect(0, 0, lr.width - 14, 4 + rows.Count * 21);
            sideScroll = GUI.BeginScrollView(lr, sideScroll, content, false, false, GUIStyle.none, GUI.skin.verticalScrollbar);
            float rw = content.height > lr.height ? lr.width - 14 : lr.width;
            for (int n = 0; n < rows.Count; n++)
            {
                int k = rows[n];
                var rr = new Rect(0, 2 + n * 21, rw, 21);
                bool hover = rr.Contains(e.mousePosition) && modal == null;
                if (e.type == EventType.Repaint)
                {
                    if (hover) Fill(rr, Css.hover);
                    Label(new Rect(6 + 18, rr.y, rw - 30, 21), ms[k].label, ms[k].visible ? Css.text : Css.dim);
                }
                bool nv = EditorGUI.Toggle(new Rect(6, rr.y + 3, 15, 15), ms[k].visible);
                if (e.type == EventType.MouseDown && e.button == 0 && hover) { nv = !ms[k].visible; e.Use(); }
                if (nv != ms[k].visible) { int kk = k; pg.setMeshesVisible((m, j) => j == kk ? nv : m.visible); }
            }
            GUI.EndScrollView();
        }

        // ---------------- 3D 表示 ----------------

        int viewHot;
        void View(Event e)
        {
            var r = viewRect;
            if (e.type == EventType.Repaint && !EnsureView())
            {
                Fill(r, Css.C("#2a2c30"));
                Label(r, "アバターが見つかりません", Css.dim, sCenter);
            }
            else if (e.type == EventType.Repaint)
            {
                var pairKeep = PairBeforeRender();
                CurView.ApplyPose(pg.M, pg.viewMeshes);
                var ov = OtherView;
                if (ov != null && !ov.Lost && pg.P.M != null) ov.ApplyPose(pg.P.M, pg.P.st.viewMeshes, pg.P.show);
                var tex = view.Render(pg, r, pg.P.ghost && pg.P.show && pg.P.M != null, out var under);
                pg.afterPairRender(pairKeep);
                if (under != null)
                {
                    GUI.DrawTexture(r, under, ScaleMode.StretchToFill, false);
                    var oc = GUI.color; GUI.color = new Color(1, 1, 1, 0.4f);
                    GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, true);
                    GUI.color = oc;
                }
                else GUI.DrawTexture(r, tex, ScaleMode.StretchToFill, false);
                GUI.BeginClip(r);
                Overlay();
                GUI.EndClip();
            }
            if (modal == null && pg.M != null)
            {
                GUI.BeginClip(r);
                var ev = Event.current;
                bool used = HandPadInput(ev, ev.mousePosition);
                HandPadDraw();
                GUI.EndClip();
                if (used) return;
            }
            int id = GUIUtility.GetControlID("mtView".GetHashCode(), FocusType.Passive, r);
            if (modal != null) return;
            var mp = e.mousePosition - r.position;
            int Btn(int b) => b == 1 ? 2 : b == 2 ? 1 : 0;
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (!r.Contains(e.mousePosition) || GUIUtility.hotControl != 0 || ikPopOpen && ikPopRect.Contains(e.mousePosition) || PopBlocks(e.mousePosition)) break;
                    GUIUtility.hotControl = id; viewHot = Btn(e.button);
                    GUI.FocusControl(null);
                    pg.viewPointerDown(viewHot, mp.x, mp.y, e.alt, e.shift, e.control || e.command);
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    pg.viewPointerMove(mp.x, mp.y, true);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id || Btn(e.button) != viewHot) break;
                    GUIUtility.hotControl = 0;
                    var menu = pg.viewPointerUp(viewHot, mp.x, mp.y);
                    e.Use();
                    if (menu != null) ShowMenu(menu);
                    break;
                case EventType.MouseMove:
                    if (!r.Contains(e.mousePosition)) break;
                    pg.viewPointerMove(mp.x, mp.y, false);
                    Repaint();
                    break;
                case EventType.ScrollWheel:
                    if (!r.Contains(e.mousePosition)) break;
                    pg.viewWheel(e.delta.y * 100 / 3);
                    e.Use();
                    break;
                case EventType.ContextClick:
                    if (r.Contains(e.mousePosition)) e.Use();
                    break;
            }
        }

        void ShowMenu(List<MenuItem> items)
        {
            var m = new GenericMenu();
            foreach (var it in items)
            {
                if (it == null) { m.AddSeparator(""); continue; }
                var run = it.run;
                m.AddItem(new GUIContent(it.label.Replace("/", "／")), false, () => { run(); UpdateTitle(); Repaint(); });
            }
            m.ShowAsContext();
        }

        Vector2 Scr(V3 p, out bool front)
        {
            var s = pg.screenOf(p);
            front = s.z <= 1;
            return new Vector2((float)s.x, (float)s.y);
        }

        void Overlay()
        {
            void Lines(List<V3> pts, Color c)
            {
                Handles.color = c;
                for (int i = 0; i + 1 < pts.Count; i += 2)
                {
                    var a = pts[i].Clone().Project(pg.camera); var b = pts[i + 1].Clone().Project(pg.camera);
                    if (a.z > 1 || b.z > 1 || a.z < -1 || b.z < -1) continue;
                    Handles.DrawLine(Scr(pts[i], out _), Scr(pts[i + 1], out _));
                }
            }
            NatMarks();
            Lines(pg.MK_lines, new Color(0xc8 / 255f, 0xd0 / 255f, 0xe0 / 255f, 0.45f));
            Lines(pg.MK_poleLines, new Color(0x9f / 255f, 0xd0 / 255f, 1f, 0.5f));
            if (pg.S.onion && !pg.S.playing)
            {
                if (pg.onionPrev != null) Lines(pg.onionPrev, new Color(0xff / 255f, 0x5a / 255f, 0x4f / 255f, 0.8f));
                if (pg.onionNext != null) Lines(pg.onionNext, new Color(0x5f / 255f, 0xd0 / 255f, 0x6a / 255f, 0.8f));
            }
            foreach (var m in pg.MK_points)
            {
                var s = Scr(m.p, out bool f); if (!f) continue;
                Handles.color = new Color((float)m.r, (float)m.g, (float)m.b, 1);
                Handles.DrawSolidDisc(s, Vector3.forward, 5.5f);
            }
            foreach (var m in pg.MK_handles)
            {
                var s = Scr(m.p, out bool f); if (!f) continue;
                Fill(new Rect(s.x - 6.5f, s.y - 6.5f, 13, 13), new Color((float)m.r, (float)m.g, (float)m.b, 1));
            }
            Gizmo();
        }

        void Gizmo()
        {
            var g = pg.gizmo;
            if (g.@object == null) return;
            foreach (var grp in new[] { g.gizmo[g.mode], g.helper[g.mode] })
                foreach (var h in grp.children)
                {
                    if (!h.visible || h.geo == null) continue;
                    var c = new Color((float)h.mat.r, (float)h.mat.g, (float)h.mat.b, (float)h.mat.opacity);
                    if (c.a <= 0) continue;
                    Handles.color = c;
                    var geo = h.geo;
                    int n = geo.VertexCount;
                    var sp = new Vector3[n]; var nz = new double[n]; var ndc = new V3[n];
                    var tmp = new V3();
                    bool any = false;
                    for (int v = 0; v < n; v++)
                    {
                        geo.Vertex(v, tmp);
                        var w = tmp.Clone().ApplyMatrix4(h.matrixWorld);
                        var pr = w.Clone().Project(pg.camera);
                        ndc[v] = pr; nz[v] = pr.z;
                        sp[v] = new Vector3((float)((pr.x + 1) / 2 * pg.viewW), (float)((1 - pr.y) / 2 * pg.viewH), 0);
                        if (pr.z <= 1) any = true;
                    }
                    if (!any) continue;
                    if (h.isLine)
                    {
                        if (geo.index != null) { var pts = geo.index.Select(ix => sp[ix]).ToArray(); Handles.DrawPolyLine(pts); }
                        else Handles.DrawPolyLine(sp);
                        continue;
                    }
                    bool cw = h.matrixWorld.Determinant() < 0;
                    int tn = geo.TriangleCount;
                    var tri = new Vector3[3];
                    for (int t = 0; t < tn; t++)
                    {
                        geo.Triangle(t, out int a, out int b, out int cc);
                        if (nz[a] > 1 || nz[b] > 1 || nz[cc] > 1) continue;
                        double area = (ndc[b].x - ndc[a].x) * (ndc[cc].y - ndc[a].y) - (ndc[cc].x - ndc[a].x) * (ndc[b].y - ndc[a].y);
                        if (cw ? area > 0 : area < 0) continue;
                        tri[0] = sp[a]; tri[1] = sp[b]; tri[2] = sp[cc];
                        Handles.DrawAAConvexPolygon(tri);
                    }
                }
        }

        // ---------------- タイムライン ----------------

        int tlHot, tlResizeHot;
        float tlResizeFromY, tlResizeFromH;
        readonly List<(Rect r, Action a, string label, bool on, bool dis, string tip)> tlBtns = new List<(Rect, Action, string, bool, bool, string)>();

        float TlBarHeight(float W, bool layout = false)
        {
            // tlbar: padding 4px 6px、gap 4、折り返し
            var items = TlItems();
            float x = 6, y = 4;
            foreach (var w in items) { if (x + w > W - 6 && x > 6) { x = 6; y += BTN_H + 4; } x += w + 4; }
            return y + BTN_H + 4;
        }
        float[] TlItems()
        {
            var S = pg.S;
            return new[]
            {
                BtnW(S.playing ? "■" : "▶"), BtnW("|◀"), BtnW("◀"), 52f, BtnW("▶"), BtnW("▶|"), TextW("/"), 52f, TextW("fps"), 52f, 18 + TextW("ループ"), 7f,
                BtnW("キー"), BtnW("全身キー"), BtnW("キーを消す"), 90f, TextW(pg.unkeyedText()),
            };
        }

        float TimelineHeight(float W) => 1 + TlBarHeight(W) + tlH;

        void Timeline(Rect r)
        {
            var e = Event.current; var S = pg.S; var D = pg.D;
            if (e.type == EventType.Repaint) { Fill(r, Css.panel); Fill(new Rect(r.x, r.y, r.width, 1), Css.line); }
            // 高さを変える所
            tlResizeRect = new Rect(r.x, r.y - 4, r.width, 7);
            int rid = GUIUtility.GetControlID("mtTlResize".GetHashCode(), FocusType.Passive, tlResizeRect);
            EditorGUIUtility.AddCursorRect(tlResizeRect, MouseCursor.ResizeVertical);
            if (e.type == EventType.Repaint && (tlResizeRect.Contains(e.mousePosition) && modal == null || GUIUtility.hotControl == rid)) Fill(tlResizeRect, Css.accent);
            if (modal == null)
            {
                if (e.type == EventType.MouseDown && e.button == 0 && tlResizeRect.Contains(e.mousePosition) && GUIUtility.hotControl == 0) { GUIUtility.hotControl = rid; tlResizeFromY = e.mousePosition.y; tlResizeFromH = tlH; e.Use(); }
                else if (e.type == EventType.MouseDrag && GUIUtility.hotControl == rid) { tlH = Mathf.Clamp(tlResizeFromH + (tlResizeFromY - e.mousePosition.y), 64, Mathf.Round(position.height * 0.7f)); e.Use(); Repaint(); }
                else if (e.type == EventType.MouseUp && GUIUtility.hotControl == rid) { GUIUtility.hotControl = 0; EditorPrefs.SetFloat(PrefKey + "tlHeight", tlH); e.Use(); }
            }

            // ボタンの行
            var run = pg.RUN();
            float x = r.x + 6, y = r.y + 1 + 4;
            Rect Next(float w) { if (x + w > r.xMax - 6 && x > r.x + 6) { x = r.x + 6; y += BTN_H + 4; } var rr = new Rect(x, y, w, BTN_H); x += w + 4; return rr; }
            bool Bt(string l, Action a, string tip = null) { var rr = Next(BtnW(l)); bool c = Button(rr, l, false, false, tip) && modal == null; if (c) { a(); UpdateTitle(); } return c; }
            Bt(S.playing ? "■" : "▶", run["play"], "Space");
            Bt("|◀", run["prevKey"], "Shift+,");
            Bt("◀", run["prevFrame"], ",");
            var fr = Next(52);
            int nf = EditorGUI.DelayedIntField(fr, S.frame, sField);
            if (nf != S.frame) pg.goFrame(nf);
            Bt("▶", run["nextFrame"], ".");
            Bt("▶|", run["nextKey"], "Shift+.");
            Label(Next(TextW("/")), "/", Css.dim);
            var fcr = Next(52);
            int nfc = EditorGUI.DelayedIntField(fcr, new GUIContent("", "フレーム数"), D.frameCount, sField);
            if (nfc != D.frameCount) { pg.setFrames(nfc); UpdateTitle(); }
            Label(Next(TextW("fps")), "fps", Css.dim);
            var fpr = Next(52);
            float nfps = EditorGUI.DelayedFloatField(fpr, (float)D.fps, sField);
            if (Math.Abs(nfps - D.fps) > 1e-6) { pg.setFps(nfps); UpdateTitle(); }
            var lr = Next(18 + TextW("ループ"));
            bool nl = EditorGUI.Toggle(new Rect(lr.x, lr.y + 4, 15, 15), D.loop);
            Label(new Rect(lr.x + 18, lr.y, lr.width - 18, BTN_H), "ループ", Css.text);
            if (e.type == EventType.MouseDown && e.button == 0 && new Rect(lr.x + 18, lr.y, lr.width - 18, BTN_H).Contains(e.mousePosition) && modal == null) { nl = !D.loop; e.Use(); }
            if (nl != D.loop) { pg.setLoop(nl); UpdateTitle(); }
            var sp = Next(7);
            if (e.type == EventType.Repaint) Fill(new Rect(sp.x + 3, sp.y + 2.5f, 1, 18), Css.line);
            Bt("キー", run["key"], "K");
            Bt("全身キー", run["keyAll"], "Shift+K");
            Bt("キーを消す", run["deleteKey"], "Delete");
            var ir = Next(90);
            var allF = pg.allKeyFrames();
            int cur = allF.Contains(S.frame) ? (D.interp.TryGet(S.frame, out int md) ? md : 0) : 0;
            int ni = EditorGUI.Popup(ir, cur, MtPage.MODE_NAMES);
            if (ni != cur) { pg.setInterp(ni); UpdateTitle(); }
            GUI.Label(ir, new GUIContent("", "このフレームから次のキーまでのつなぎ方"), GUIStyle.none);
            string uk = pg.unkeyedText();
            Label(Next(TextW(uk)), uk, Css.sel);

            float top = y + BTN_H + 4;
            tlRect = new Rect(r.x, top, r.width, r.yMax - top);
            TimelineCanvas(e);
        }

        void TimelineCanvas(Event e)
        {
            var r = tlRect;
            pg.TL.width = r.width; pg.TL.height = r.height;
            if (e.type == EventType.Repaint)
            {
                canvas.Begin(r);
                pg.drawTimeline(canvas);
                canvas.End();
            }
            var cur = tlCursor == "ew-resize" ? MouseCursor.ResizeHorizontal : tlCursor == "pointer" ? MouseCursor.Link : MouseCursor.Arrow;
            if (pg.TL.drag == null) EditorGUIUtility.AddCursorRect(r, cur);
            int id = GUIUtility.GetControlID("mtTl".GetHashCode(), FocusType.Passive, r);
            if (modal != null) return;
            var mp = e.mousePosition - r.position;
            int Btn(int b) => b == 1 ? 2 : b == 2 ? 1 : 0;
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (!r.Contains(e.mousePosition) || GUIUtility.hotControl != 0) break;
                    GUI.FocusControl(null);
                    int b = Btn(e.button);
                    if (b == 2) { e.Use(); break; }
                    if (pg.tlPointerDown(b, mp.x, mp.y, e.shift || e.control || e.command)) { GUIUtility.hotControl = id; tlHot = b; }
                    if (e.clickCount == 2 && b == 0) dblPending = true;
                    UpdateTitle();
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id) break;
                    pg.tlPointerMove(mp.x, mp.y);
                    e.Use();
                    break;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl == id && Btn(e.button) == tlHot) { GUIUtility.hotControl = 0; pg.tlEndDrag(false); UpdateTitle(); e.Use(); }
                    if (dblPending && Btn(e.button) == 0 && r.Contains(e.mousePosition)) { dblPending = false; pg.tlDblClick(mp.x, mp.y); UpdateTitle(); e.Use(); }
                    break;
                case EventType.MouseMove:
                    if (r.Contains(e.mousePosition)) { var c = pg.tlPointerMove(mp.x, mp.y); if (c != null && c != tlCursor) { tlCursor = c; Repaint(); } }
                    else if (tlCursor != "default" || pg.TL.hoverPlus != -1 || pg.TL.hoverEnd) { tlCursor = "default"; pg.tlPointerLeave(); }
                    break;
                case EventType.ScrollWheel:
                    if (!r.Contains(e.mousePosition)) break;
                    pg.tlWheel(mp.x, mp.y, e.delta.y * 100 / 3, e.delta.x * 100 / 3, e.shift, e.control || e.command || e.alt);
                    e.Use();
                    break;
                case EventType.ContextClick:
                    if (!r.Contains(e.mousePosition)) break;
                    var menu = pg.tlContextMenu(mp.x, mp.y);
                    e.Use();
                    if (menu != null) ShowMenu(menu);
                    break;
            }
        }
        bool dblPending;

        // ---------------- .sismotion を落とす ----------------

        void HandleDrop(Event e)
        {
            if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;
            var f = DragAndDrop.paths.FirstOrDefault(p => p.EndsWith(".sismotion", StringComparison.OrdinalIgnoreCase));
            if (f == null) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (e.type == EventType.DragPerform) { DragAndDrop.AcceptDrag(); OpenProjectFile(f); }
            e.Use();
        }
    }
}
