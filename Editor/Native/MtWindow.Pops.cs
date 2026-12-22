using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MotionTool.Native
{
    /// <summary>ツールバーから開く小さい窓（呼吸・補正・相手）、ポーズのメニュー、伝染の範囲の欄、手のパッド、設定</summary>
    public sealed partial class MtWindow
    {
        [NonSerialized] string pop; // "breath" / "nat" / "pair"
        Rect popRect;
        readonly Dictionary<string, Rect> tbRects = new Dictionary<string, Rect>();

        void TogglePop(string id) { pop = pop == id ? null : id; Repaint(); }

        /// <summary>小さい窓の外を押したら閉じる（ページの document の pointerdown）</summary>
        void PopOutside(Event e)
        {
            if (pop == null || e.type != EventType.MouseDown) return;
            if (popRect.Contains(e.mousePosition)) return;
            if (tbRects.TryGetValue(pop, out var br) && br.Contains(e.mousePosition)) return;
            pop = null;
        }
        bool PopBlocks(Vector2 p) => pop != null && popRect.Contains(p);

        // ---------- 部品 ----------

        float CheckW(string label) => 18 + TextW(label);
        /// <summary>label の付いたチェック（label を押しても切り替わる）</summary>
        bool Check(Rect r, bool v, string label, bool dis = false, string tip = null)
        {
            var e = Event.current;
            EditorGUI.BeginDisabledGroup(dis);
            bool nv = EditorGUI.Toggle(new Rect(r.x, r.y + 4, 15, 15), v);
            EditorGUI.EndDisabledGroup();
            var lr = new Rect(r.x + 18, r.y, r.width - 18, BTN_H);
            var c = Css.text; if (dis) c.a = 0.4f;
            Label(lr, label, c);
            if (tip != null) GUI.Label(r, new GUIContent("", tip), GUIStyle.none);
            if (!dis && e.type == EventType.MouseDown && e.button == 0 && lr.Contains(e.mousePosition)) { nv = !v; e.Use(); }
            return nv;
        }
        double Num(Rect r, double v, bool dis = false, string tip = null)
        {
            EditorGUI.BeginDisabledGroup(dis);
            double nv = EditorGUI.DelayedDoubleField(r, new GUIContent("", tip), v, sField);
            EditorGUI.EndDisabledGroup();
            return nv;
        }

        sealed class Flow
        {
            public float x0, x, y, maxX, h;
            public Flow(float x, float y, float maxX) { x0 = this.x = x; this.y = y; this.maxX = maxX; h = 23; }
            public Rect Next(float w) { if (x + w > maxX && x > x0) { x = x0; y += h + 5; } var r = new Rect(x, y, w, h); x += w + 5; return r; }
            public void Line() { x = x0; y += h + 5; }
            public float Right => x;
        }

        void PopBox(Rect r)
        {
            popRect = r;
            if (Event.current.type == EventType.Repaint) { Fill(r, Css.panel2); Border(r, Css.menuLine); }
        }
        void PopEnd()
        {
            var e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseUp || e.type == EventType.ScrollWheel) && popRect.Contains(e.mousePosition)) e.Use();
        }

        void Pops(float W)
        {
            if (pop == null || pg?.M == null) return;
            if (!tbRects.TryGetValue(pop, out var br)) { pop = null; return; }
            if (pop == "breath") BreathPop(br);
            else if (pop == "nat") NatPop(br);
            else if (pop == "pair") PairPop(br, W);
        }

        // ---------- 呼吸 ----------

        void BreathPop(Rect br)
        {
            var b = pg.D.breath;
            bool on = MtJson.Truthy(b["on"]);
            double period = b.Num("period", 4), amp = b.Num("amp", 100);
            string note = pg.breathNote();
            float w = 8 + CheckW("入れる") + 5 + TextW("周期") + 5 + 56 + 5 + TextW("秒") + 5 + TextW("強さ") + 5 + 56 + 5 + TextW("%") + 5 + TextW(note) + 8;
            var r = new Rect(br.x, br.yMax + 4, w, BTN_H + 12);
            PopBox(r);
            var f = new Flow(r.x + 8, r.y + 6, r.xMax);
            bool non = Check(f.Next(CheckW("入れる")), on, "入れる");
            if (non != on) { pg.setBreathOn(non); UpdateTitle(); }
            Label(f.Next(TextW("周期")), "周期", Css.text);
            double np = Num(f.Next(56), period);
            if (np != period) { pg.setBreathPeriod(np); UpdateTitle(); }
            Label(f.Next(TextW("秒")), "秒", Css.text);
            Label(f.Next(TextW("強さ")), "強さ", Css.text);
            double na = Num(f.Next(56), amp);
            if (na != amp) { pg.setBreathAmp(na); UpdateTitle(); }
            Label(f.Next(TextW("%")), "%", Css.text);
            Label(f.Next(TextW(note)), note, Css.dim);
            PopEnd();
        }

        // ---------- 補正 ----------

        void NatPop(Rect br)
        {
            var n = pg.D.natural ?? MtPage.natDefaults();
            const string note = "再生と保存のときだけ効く";
            float w = Mathf.Max(CheckW("重心を足の上に"), CheckW("遅れ") + 5 + TextW("強さ") + 5 + 56 + 5 + TextW("%"), TextW(note)) + 16;
            float h = 6 + 4 * (BTN_H + 5) + 18 + 6;
            float x = Mathf.Max(4, Mathf.Min(br.x, position.width - w - 4));
            var r = new Rect(x, br.yMax + 4, w, h);
            PopBox(r);
            float y = r.y + 6;
            void Flag(string k, string label)
            {
                bool v = MtJson.Truthy(n[k]);
                bool nv = Check(new Rect(r.x + 8, y, CheckW(label), BTN_H), v, label);
                if (nv != v) { pg.changeNat(o => o[k] = nv); UpdateTitle(); }
                y += BTN_H + 5;
            }
            Flag("foot", "足のすべり止め");
            Flag("com", "重心を足の上に");
            Flag("air", "空中は放物線");
            var f = new Flow(r.x + 8, y, r.xMax);
            bool lag = MtJson.Truthy(n["lag"]);
            bool nl = Check(f.Next(CheckW("遅れ")), lag, "遅れ");
            if (nl != lag) { pg.changeNat(o => o["lag"] = nl); UpdateTitle(); }
            Label(f.Next(TextW("強さ")), "強さ", Css.text);
            double amt = n.Num("lagAmt", 100);
            double na = Num(f.Next(56), amt);
            if (na != amt) { pg.changeNat(o => o["lagAmt"] = MtPage.clamp(double.IsNaN(na) ? 0 : na, 0, 300)); UpdateTitle(); }
            Label(f.Next(TextW("%")), "%", Css.text);
            y += BTN_H + 5;
            Label(new Rect(r.x + 8, y, w - 16, 18), note, Css.dim);
            PopEnd();
        }

        // ---------- 相手 ----------

        [NonSerialized] Animator pairPick;

        void PairPop(Rect br, float W)
        {
            var P = pg.P;
            bool has = P.M != null;
            float w = 560;
            float x = Mathf.Max(4, Mathf.Min(br.x, W - w));
            var e = Event.current;
            // 高さは中身から（先に 1 回測る）
            float y0 = br.yMax + 4;
            var r = new Rect(x, y0, w, pairPopH);
            PopBox(r);
            var f = new Flow(r.x + 8, r.y + 6, r.xMax - 8);
            float Lbl(string s, Color c) { Label(f.Next(TextW(s)), s, c); return 0; }
            bool Bt(string l, bool dis = false, string tip = null, bool on = false) => Button(f.Next(BtnW(l)), l, on, dis, tip);

            // 名前と入れ替え
            string name = pg.pairName();
            float swapW = BtnW("⇄ 入れ替え");
            Label(new Rect(f.x, f.y, r.width - 16 - swapW - 5, BTN_H), name, Css.dim, new GUIStyle(sText) { clipping = TextClipping.Clip });
            if (Button(new Rect(r.xMax - 8 - swapW, f.y, swapW, BTN_H), "⇄ 入れ替え", false, !has, "動かすほうを入れ替える（キーを打てるのは動かしているほうだけ）")) { pg.switchActor(); UpdateTitle(); }
            f.Line();

            Lbl("出す", Css.text);
            if (Bt("同じアバター", CurNm == null, "今のアバターをもう1体出す")) PairSame();
            var sr = f.Next(BtnW("シーンから ▾"));
            if (Button(sr, "シーンから ▾", false, false, "シーンに置いたアバターから選ぶ")) SceneAvatarMenu(sr);
            var pr = f.Next(170);
            // Animator で絞る（GameObject だと選び窓に骨まで全部並ぶ）
            var picked = (Animator)EditorGUI.ObjectField(pr, new GUIContent("", "シーンかプロジェクトのアバターを選ぶ（衣装なども出る）"), pairPick, typeof(Animator), true);
            if (picked != pairPick) { pairPick = null; if (picked != null) PairFrom(picked.gameObject); }
            if (Bt("消す", !has)) { pg.removePair(); pg.setStatus("相手役を消しました"); }
            f.Line();

            bool show = Check(f.Next(CheckW("見せる")), P.show, "見せる", !has);
            if (show != P.show) { P.show = show; pg.pairChanged(); }
            bool ghost = Check(f.Next(CheckW("半透明")), P.ghost, "半透明", !has);
            if (ghost != P.ghost) { P.ghost = ghost; pg.pairChanged(); }
            bool lk = Check(f.Next(CheckW("ロック")), P.@lock, "ロック", !has, "相手役の体をクリックで触れなくする（入れ替わらない。くっつけるも使えない）");
            if (lk != P.@lock) pg.setPairLock(lk);
            var sp = f.Next(7); if (e.type == EventType.Repaint) Fill(new Rect(sp.x + 3, sp.y + 2.5f, 1, 18), Css.line);
            Lbl("動き", Css.text);
            if (Bt(".sismotion…", !has, "相手役の .sismotion を開く（同じタイムラインで一緒に再生する）")) PairMotion();
            if (Bt("今の動きを写す", !has, "今のアバターのキーを、骨の名前で相手役に写す")) pg.copyToPair();
            if (Bt("動きなし", !has, "相手役の動きを外して、元のポーズにする")) pg.pairStill();
            f.Line();

            var pl = has ? pg.otherPlace() : new MtPage.Place();
            Lbl("位置", Css.text);
            foreach (var (k, lab, v) in new[] { ("x", "X", pl.x), ("y", "Y", pl.y), ("z", "Z", pl.z) })
            {
                Lbl(lab, Css.text);
                double nv = Num(f.Next(64), v, !has);
                if (nv != v) pg.setPairPlaceValue(k, nv);
            }
            Lbl("向き", Css.text);
            double ny = Num(f.Next(64), pl.yaw, !has);
            if (ny != pl.yaw) pg.setPairPlaceValue("yaw", ny);
            Lbl("°", Css.text);
            if (Bt("向かい合わせ", !has, "今のアバターの正面に、こちらを向けて置く")) pg.facePair();
            if (Bt("シーンの位置に合わせる", !has || !CanMatchScene, "2体ともシーンに置いたアバターのとき、シーンでの位置と向きを入れる")) MatchScenePlace();
            f.Line();

            string ut = pg.pairUnityText();
            Label(new Rect(f.x, f.y, r.width - 16, BTN_H), ut, Css.dim);
            GUI.Label(new Rect(f.x, f.y, r.width - 16, BTN_H), new GUIContent("", "Unityで2体の.animを再生するときは、この置き方にすると、ここで見たとおりに組み合う"), GUIStyle.none);
            f.Line();

            Lbl("くっつける", Css.text);
            if (Bt("選んだ手足・腰 → 相手の体…", !has || P.@lock, "IKで選んだ手先・足先か、選んだ腰（ルート）を、相手の体にくっつける。押してから相手の体をクリックする（今のフレームでの位置の関係を、ほかのフレームでも保つ）")) pg.startContactPick();
            if (Bt("視線 → 相手の顔", !has, "首と頭を、相手の顔（目の間）に向けてキーを打つ")) pg.startLook();
            string ci = pg.contactInfo();
            Label(f.Next(Mathf.Max(1, TextW(ci))), ci, Css.dim);
            f.Line();

            if (pg.contactOk())
            {
                var c = pg.contact;
                Lbl("フレーム", Css.text);
                double nf = Num(f.Next(56), c.from);
                if (nf != c.from) c.from = double.IsNaN(nf) ? 0 : nf;
                Lbl("〜", Css.text);
                double nt = Num(f.Next(56), c.to);
                if (nt != c.to) c.to = double.IsNaN(nt) ? 0 : nt;
                Lbl("間隔", Css.text);
                double ns = Num(f.Next(44), c.step);
                if (ns != c.step) c.step = Math.Max(1, double.IsNaN(ns) || ns == 0 ? 1 : ns);
                if (!c.look)
                {
                    bool nr = Check(f.Next(CheckW("向きも")), c.rot, "向きも", false, "手先・足先の向きも、相手の骨と一緒に回す");
                    if (nr != c.rot) c.rot = nr;
                }
                if (Bt("キーを打つ", false, "この範囲のフレームに、くっついた姿勢でキーを打つ（相手の動きを変えたら、もう一度押す）")) { pg.bakeContact(); UpdateTitle(); }
                if (Bt("やめる")) pg.contact = null;
                f.Line();
            }
            float hNow = f.y - r.y + 1;
            if (Math.Abs(hNow - pairPopH) > 0.5f) { pairPopH = hNow; Repaint(); }
            PopEnd();
        }
        float pairPopH = 200;

        /// <summary>シーンに置いたアバター（人型の Animator が付いた一番上の物）</summary>
        static List<GameObject> SceneAvatars()
        {
            var o = new List<GameObject>();
            foreach (var a in UnityEngine.Object.FindObjectsOfType<Animator>())
            {
                if (a.avatar == null || (a.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0 || !MtAvatarView.CanUseScene(a.gameObject)) continue;
                bool top = true;
                for (var t = a.transform.parent; t != null; t = t.parent) if (t.GetComponent<Animator>() != null) { top = false; break; }
                if (top) o.Add(a.gameObject);
            }
            return o.OrderBy(g => g.scene.name).ThenBy(g => g.transform.GetSiblingIndex()).ToList();
        }

        void SceneAvatarMenu(Rect r)
        {
            var list = SceneAvatars();
            var m = new GenericMenu();
            if (list.Count == 0) m.AddDisabledItem(new GUIContent("シーンにアバターがありません"));
            var names = list.Select(g => g.name).ToList();
            for (int i = 0; i < list.Count; i++)
            {
                var g = list[i];
                string label = names.Count(n => n == g.name) > 1 ? (g.transform.parent != null ? g.transform.parent.name + "／" : "") + g.name + $"（{i + 1}）" : g.name;
                bool now = pairNm != null && pairNm.instance == g;
                m.AddItem(new GUIContent(label.Replace("/", "／")), now, () => { PairFrom(g); Repaint(); });
            }
            m.DropDown(r);
        }

        bool CanMatchScene => curInstance != null && pairNm?.instance != null && MtAvatarView.CanUseScene(curInstance) && MtAvatarView.CanUseScene(pairNm.instance) && pairView != null && !pairView.Lost;

        /// <summary>シーンでの 2 体の位置と向き（傾きは見ない）を、相手役の置き場所に入れる</summary>
        void MatchScenePlace()
        {
            if (!CanMatchScene) return;
            var ta = curInstance.transform; var tb = pairNm.instance.transform;
            var o = view.PageOfScene(ta, pairView.SceneWorld(tb, new V3()));
            var f = Quaternion.Inverse(ta.rotation) * tb.rotation * Vector3.forward;
            double yaw = -Math.Atan2(f.x, f.z) * 180 / Math.PI;
            pg.P.place = MtPage.placeOf(MtPage.placeMatrix(new MtPage.Place { x = o.x, y = o.y, z = o.z, yaw = yaw }));
            pg.pairChanged();
            UpdateTitle();
        }

        void PairMotion()
        {
            if (pg.P.M == null) return;
            string dir = EditorPrefs.GetString(PrefKey + "projDir", pg.unityDir ?? "Assets");
            string path = EditorUtility.OpenFilePanel("相手役の動き", dir, "sismotion");
            if (string.IsNullOrEmpty(path)) return;
            string file = System.IO.Path.GetFileName(path);
            JObj obj;
            try { obj = MtJson.Parse(System.IO.File.ReadAllText(path)) as JObj; } catch (Exception) { obj = null; }
            if (obj == null || (obj["format"] as string) != MtPage.PROJECT_FORMAT) { pg.setStatus("相手役: " + file + " は .sismotion ではありません", true); return; }
            int missing;
            try { missing = pg.setPairMotion(obj, System.Text.RegularExpressions.Regex.Replace(file, "\\.sismotion$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)); }
            catch (Exception) { pg.setStatus("相手役: " + file + " の中身が壊れています", true); return; }
            pg.setStatus($"相手役の動き: {file}" + (missing > 0 ? $"  相手のモデルに無い骨・シェイプ {missing}個" : ""), missing > 0);
        }

        // ---------- ポーズのメニュー ----------

        void PoseMenu()
        {
            var m = new GenericMenu();
            void Add(string l, Action a) => m.AddItem(new GUIContent(l.Replace("/", "／")), false, () => { a(); UpdateTitle(); Repaint(); });
            Add("コピー" + pg.keyHint("copy"), pg.copyPose);
            Add("貼り付け" + pg.keyHint("paste"), () => pg.pastePose(false));
            Add("反転して貼り付け" + pg.keyHint("pasteMirror"), () => pg.pastePose(true));
            m.AddSeparator("");
            Add("全身を反転", () => pg.mirrorPose("all"));
            Add("左 → 右", () => pg.mirrorPose("L2R"));
            Add("右 → 左", () => pg.mirrorPose("R2L"));
            Add("選んだ骨を反対側へ", () => pg.mirrorPose("sel"));
            m.AddSeparator("");
            Add("元のポーズに戻す", pg.resetPose);
            var r = tbRects.TryGetValue("pose", out var br) ? br : new Rect(Event.current.mousePosition, Vector2.zero);
            m.DropDown(new Rect(r.x, r.yMax + 2, 0, 0));
        }

        // ---------- 伝染の範囲（左右にドラッグかホイールで増減、クリックで打ち込み。Shift で 5 ずつ） ----------

        int scrubId; float scrubX0; double scrubV0; bool scrubMoved;
        void FalloffField(Rect r, bool dis)
        {
            var e = Event.current;
            var S = pg.S;
            const string tip = "伝染させる範囲（前後のフレーム数）。左右にドラッグかホイールで増減、クリックで打ち込み。Shiftで5ずつ";
            int id = GUIUtility.GetControlID("mtFalloffR".GetHashCode(), FocusType.Passive, r);
            bool editing = GUI.GetNameOfFocusedControl() == "mtFalloffR" && EditorGUIUtility.editingTextField;
            if (!dis && !editing && modal == null)
            {
                EditorGUIUtility.AddCursorRect(r, MouseCursor.ResizeHorizontal);
                switch (e.type)
                {
                    case EventType.MouseDown:
                        if (e.button != 0 || !r.Contains(e.mousePosition)) break;
                        GUIUtility.hotControl = id; scrubId = id; scrubX0 = e.mousePosition.x; scrubV0 = S.falloffR; scrubMoved = false;
                        e.Use();
                        break;
                    case EventType.MouseDrag:
                        if (GUIUtility.hotControl != id) break;
                        float dx = e.mousePosition.x - scrubX0;
                        if (!scrubMoved && Mathf.Abs(dx) < 3) { e.Use(); break; }
                        scrubMoved = true;
                        pg.setFalloffR(scrubV0 + Math.Truncate(dx / 6.0) * (e.shift ? 5 : 1));
                        e.Use();
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl != id) break;
                        GUIUtility.hotControl = 0;
                        if (!scrubMoved) { GUI.FocusControl("mtFalloffR"); EditorGUI.FocusTextInControl("mtFalloffR"); }
                        e.Use();
                        break;
                    case EventType.ScrollWheel:
                        if (!r.Contains(e.mousePosition)) break;
                        pg.setFalloffR(S.falloffR + (e.delta.y < 0 ? 1 : -1) * (e.shift ? 5 : 1));
                        e.Use();
                        break;
                }
            }
            GUI.SetNextControlName("mtFalloffR");
            EditorGUI.BeginDisabledGroup(dis);
            int v = EditorGUI.DelayedIntField(r, new GUIContent("", tip), (int)S.falloffR, sField);
            EditorGUI.EndDisabledGroup();
            if (v != (int)S.falloffR) pg.setFalloffR(v);
        }

        // ---------- 手のパッド ----------

        const float HP_W = 190, HP_BAR = 23;
        float HpScale => (HP_W - 2) / 214f;
        float HpH => 1 + HP_BAR + 214 * HpScale + 1;
        Rect hpRect;
        string hpHover;
        bool hpBarDrag; Vector2 hpBarStart; float hpR0, hpT0;
        int hpHot;

        (float right, float top)? HpPos
        {
            get
            {
                var s = pg.loadPref?.Invoke("mt.handPadPos");
                if (string.IsNullOrEmpty(s)) return null;
                try { var o = MtJson.Parse(s) as JObj; return o == null ? ((float, float)?)null : ((float)o.Num("right", 8), (float)o.Num("top", 8)); } catch (Exception) { return null; }
            }
        }
        [NonSerialized] bool hpPosLoaded; (float right, float top)? hpPos;

        Rect PlaceHandPad(Rect view)
        {
            if (!hpPosLoaded) { hpPos = HpPos; hpPosLoaded = true; }
            float right = 8, top = 8;
            if (hpPos != null)
            {
                right = Mathf.Clamp(hpPos.Value.right, 0, Mathf.Max(0, view.width - HP_W));
                top = Mathf.Clamp(hpPos.Value.top, 0, Mathf.Max(0, view.height - HpH));
            }
            return new Rect(view.width - right - HP_W, top, HP_W, HpH);
        }

        static readonly Vector2[] PALM = PalmPath();
        static Vector2[] PalmPath()
        {
            var pts = new List<Vector2>();
            Vector2 cur = new Vector2(42, 112);
            void Q(float cx, float cy, float x, float y) { var c = new Vector2(cx, cy); var p = new Vector2(x, y); for (int k = 1; k <= 8; k++) { float t = k / 8f; pts.Add((1 - t) * (1 - t) * cur + 2 * (1 - t) * t * c + t * t * p); } cur = p; }
            void Lto(float x, float y) { cur = new Vector2(x, y); pts.Add(cur); }
            pts.Add(cur);
            Q(40, 162, 58, 206); Lto(134, 206); Q(140, 188, 158, 174); Lto(146, 150); Q(142, 126, 140, 106); Q(100, 86, 42, 112);
            pts.RemoveAt(pts.Count - 1);
            return pts.ToArray();
        }
        sealed class HpZone { public string data; public Vector2 a, b; public bool side; public Color color; public string tip; }
        static readonly List<HpZone> HP_ZONES = BuildZones();
        static List<HpZone> BuildZones()
        {
            var o = new List<HpZone>();
            var red = Css.C("#e0453c"); var blue = Css.C("#3d8bff");
            foreach (var f in MtPage.FINGERS)
            {
                var F = MtPage.HAND_DRAW[f];
                double ax = F.t[0] - F.b[0], ay = F.t[1] - F.b[1], len = Math.Sqrt(ax * ax + ay * ay);
                double dx = ax / len, dy = ay / len;
                double ux = dy < 0 ? -dy : dy, uy = dy < 0 ? dx : -dx;
                Vector2 at(double t, double k) => new Vector2((float)(F.b[0] + ax * t + ux * k), (float)(F.b[1] + ay * t + uy * k));
                var T = f == "Thumb" ? MtPage.THUMB_T : MtPage.JOINT_T;
                foreach (var g in MtPage.JOINTS)
                {
                    double h = F.w / 2 + 1, t = T[g];
                    o.Add(new HpZone { data = f + ":" + g, a = at(t, -h), b = at(t, h), color = red, tip = $"{MtPage.FINGER_JA[f]}の{MtPage.JOINT_JA[g]}: 縦にドラッグで曲げる（Shiftで指全体）、クリックで選ぶ" });
                }
                double tt = 1 + 13 / len, h2 = F.w / 2 + 7;
                o.Add(new HpZone { data = f + ":spread", a = at(tt, -h2), b = at(tt, h2), side = true, color = blue, tip = $"{MtPage.FINGER_JA[f]}: 横にドラッグで開く・閉じる" });
            }
            return o;
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a; float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
            return (a + ab * t - p).magnitude;
        }
        static bool InPoly(Vector2 p, Vector2[] poly)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
                if ((poly[i].y > p.y) != (poly[j].y > p.y) && p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x) inside = !inside;
            return inside;
        }

        Vector2 HpOrigin => new Vector2(hpRect.x + 1, hpRect.y + 1 + HP_BAR);
        Vector2 HpToScreen(Vector2 s)
        {
            float x = pg.HP.side == "Right" ? 214 - s.x : s.x;
            return HpOrigin + new Vector2(x, s.y) * HpScale;
        }
        Vector2 HpToSvg(Vector2 m)
        {
            var s = (m - HpOrigin) / HpScale;
            if (pg.HP.side == "Right") s.x = 214 - s.x;
            return s;
        }
        string HpZoneAt(Vector2 m)
        {
            var s = HpToSvg(m);
            if (s.x < 0 || s.y < 0 || s.x > 214 || s.y > 214) return null;
            for (int k = HP_ZONES.Count - 1; k >= 0; k--)
            {
                var z = HP_ZONES[k];
                if (!pg.handZoneOk(z.data)) continue;
                if (SegDist(s, z.a, z.b) <= 7.5f) return z.data;
            }
            if (InPoly(s, PALM)) return "palm";
            return null;
        }

        /// <summary>手のパッドの入力（3D 表示の中の座標）。使ったら true</summary>
        bool HandPadInput(Event e, Vector2 mp)
        {
            if (pg.syncHandPad() == null) return false;
            hpRect = PlaceHandPad(viewRect);
            int id = GUIUtility.GetControlID("mtHandPad".GetHashCode(), FocusType.Passive);
            var barR = new Rect(hpRect.x + 1, hpRect.y + 1, hpRect.width - 2, HP_BAR);
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (!hpRect.Contains(mp)) return false;
                    if (e.button != 0) { e.Use(); return true; }
                    if (barR.Contains(mp))
                    {
                        if (HpBtnL.Contains(mp) || HpBtnR.Contains(mp)) return false; // ボタン
                        hpBarDrag = true; hpBarStart = e.mousePosition;
                        hpR0 = viewRect.width - hpRect.xMax; hpT0 = hpRect.y;
                        GUIUtility.hotControl = id; hpHot = id;
                        e.Use(); return true;
                    }
                    var z = HpZoneAt(mp);
                    if (z != null && !pg.S.playing)
                    {
                        pg.handPointerDown(z, e.mousePosition.x, e.mousePosition.y, e.shift);
                        GUIUtility.hotControl = id; hpHot = id;
                    }
                    e.Use(); return true;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl != id || hpHot != id) return false;
                    if (hpBarDrag)
                    {
                        hpPos = (hpR0 - (e.mousePosition.x - hpBarStart.x), hpT0 + (e.mousePosition.y - hpBarStart.y));
                        hpPosLoaded = true;
                    }
                    else pg.handPointerMove(e.mousePosition.x, e.mousePosition.y);
                    e.Use(); Repaint(); return true;
                case EventType.MouseUp:
                    if (GUIUtility.hotControl != id || hpHot != id) return false;
                    GUIUtility.hotControl = 0; hpHot = 0;
                    if (hpBarDrag)
                    {
                        hpBarDrag = false;
                        var placed = PlaceHandPad(viewRect);
                        hpPos = (viewRect.width - placed.xMax, placed.y);
                        var o = new JObj(); o["right"] = (double)hpPos.Value.right; o["top"] = (double)hpPos.Value.top;
                        pg.savePref?.Invoke("mt.handPadPos", MtJson.Stringify(o));
                    }
                    else { pg.endHandDrag(); UpdateTitle(); }
                    e.Use(); Repaint(); return true;
                case EventType.MouseMove:
                    if (!hpRect.Contains(mp)) { if (hpHover != null) { hpHover = null; Repaint(); } return false; }
                    var hz = barR.Contains(mp) ? null : HpZoneAt(mp);
                    if (hz != hpHover) { hpHover = hz; Repaint(); }
                    return true;
                case EventType.ScrollWheel:
                case EventType.ContextClick:
                    if (!hpRect.Contains(mp)) return false;
                    e.Use(); return true;
            }
            return false;
        }
        Rect HpBtnL => new Rect(hpRect.x + 5, hpRect.y + 4, BtnW("左手") - 4, 20);
        Rect HpBtnR => new Rect(HpBtnL.xMax + 3, hpRect.y + 4, BtnW("右手") - 4, 20);

        /// <summary>手のパッドを描く（3D 表示の中の座標）</summary>
        void HandPadDraw()
        {
            string side = pg.syncHandPad();
            if (side == null) return;
            hpRect = PlaceHandPad(viewRect);
            var e = Event.current;
            if (e.type == EventType.Repaint)
            {
                Fill(hpRect, Css.C("rgba(37,39,43,.92)"));
                Border(hpRect, Css.line);
                var tex = HandPadTexture(side);
                GUI.DrawTexture(new Rect(hpRect.x + 1, hpRect.y + 1 + HP_BAR, HP_W - 2, HP_W - 2), tex, ScaleMode.StretchToFill, true);
            }
            if (Button(HpBtnL, "左手", side == "Left")) pg.handSwitch("Left");
            if (Button(HpBtnR, "右手", side == "Right")) pg.handSwitch("Right");
            var ir = new Rect(HpBtnR.xMax + 3, hpRect.y + 4, hpRect.xMax - 5 - HpBtnR.xMax - 3, 20);
            Label(ir, pg.HP.info, Css.dim, new GUIStyle(sText) { alignment = TextAnchor.MiddleRight, clipping = TextClipping.Clip });
            var barR = new Rect(hpRect.x + 1, hpRect.y + 1, hpRect.width - 2, HP_BAR);
            EditorGUIUtility.AddCursorRect(barR, MouseCursor.MoveArrow);
            if (hpHover != null)
            {
                var z = HP_ZONES.FirstOrDefault(q => q.data == hpHover);
                EditorGUIUtility.AddCursorRect(new Rect(hpRect.x, hpRect.y + HP_BAR, hpRect.width, hpRect.height - HP_BAR), z != null && z.side ? MouseCursor.ResizeHorizontal : MouseCursor.ResizeVertical);
                GUI.Label(new Rect(hpRect.x, hpRect.y + HP_BAR, hpRect.width, hpRect.height - HP_BAR), new GUIContent("", z?.tip ?? "縦にドラッグ: 親指以外の4本をまとめて曲げる"), GUIStyle.none);
            }
        }
        static Vector2 V(double[] a) => new Vector2((float)a[0], (float)a[1]);

        // ---- 手の絵（SVG と同じ形を、距離で塗る。状態が変わったときだけ描き直す） ----
        [NonSerialized] Texture2D hpTex; [NonSerialized] string hpTexKey;

        static float SdCapsule(Vector2 p, Vector2 a, Vector2 b, float r) => SegDist(p, a, b) - r;
        static float SdPoly(Vector2 p, Vector2[] poly)
        {
            float d = float.MaxValue;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++) d = Mathf.Min(d, SegDist(p, poly[j], poly[i]));
            return InPoly(p, poly) ? -d : d;
        }

        Texture2D HandPadTexture(string side)
        {
            int N = Mathf.Max(8, Mathf.RoundToInt((HP_W - 2) * EditorGUIUtility.pixelsPerPoint));
            string dz = pg.HP.drag?.zone;
            var ok = HP_ZONES.Select(z => pg.handZoneOk(z.data) ? '1' : '0').ToArray();
            string key = $"{N}|{side}|{hpHover}|{dz}|{new string(ok)}";
            if (hpTex != null && hpTexKey == key) return hpTex;
            if (hpTex == null || hpTex.width != N)
            {
                if (hpTex != null) UnityEngine.Object.DestroyImmediate(hpTex);
                hpTex = new Texture2D(N, N, TextureFormat.RGBA32, false, false) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            }
            hpTexKey = key;
            Color fg = Css.C("#d9dbe0"), inner = Css.C("#34373d"), white = Color.white;
            // 描く順（SVG の要素の順）
            var layers = new List<(Func<Vector2, float> sd, Color c)>();
            foreach (var f in MtPage.FINGERS) { var F = MtPage.HAND_DRAW[f]; Vector2 a = V(F.b), b = V(F.t); float r = (float)(F.w + 5) / 2; layers.Add((p => SdCapsule(p, a, b, r), fg)); }
            layers.Add((p => SdPoly(p, PALM), inner));
            layers.Add((p => Mathf.Abs(SdPoly(p, PALM)) - 1.25f, fg));
            foreach (var f in MtPage.FINGERS) { var F = MtPage.HAND_DRAW[f]; Vector2 a = V(F.b), b = V(F.t); float r = (float)F.w / 2; layers.Add((p => SdCapsule(p, a, b, r), inner)); }
            bool palmHot = hpHover == "palm" || dz == "palm";
            layers.Add((p => SdCapsule(p, new Vector2(56, 150), new Vector2(132, 150), 2.25f), palmHot ? white : Css.C("#e0453c")));
            foreach (var z in HP_ZONES)
            {
                if (!pg.handZoneOk(z.data)) continue;
                var c = hpHover == z.data || dz == z.data ? white : z.color;
                Vector2 a = z.a, b = z.b;
                if (!z.side) { layers.Add((p => SdCapsule(p, a, b, 2.25f), c)); continue; }
                var u = (b - a).normalized * 5; var n = new Vector2(-u.y, u.x);
                Vector2 b1 = b - u + n, b2 = b - u - n, a1 = a + u + n, a2 = a + u - n;
                layers.Add((p => Mathf.Min(Mathf.Min(SegDist(p, a, b), Mathf.Min(SegDist(p, b1, b), SegDist(p, b, b2))), Mathf.Min(SegDist(p, a1, a), SegDist(p, a, a2))) - 1.5f, c));
            }
            float k = N / 214f;
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float sx = (x + 0.5f) / k, sy = (y + 0.5f) / k;
                    if (side == "Right") sx = 214 - sx;
                    var p = new Vector2(sx, sy);
                    float r = 0, g = 0, bl = 0, al = 0; // 乗算済み
                    foreach (var (sd, c) in layers)
                    {
                        float cov = Mathf.Clamp01(0.5f - sd(p) * k);
                        if (cov <= 0) continue;
                        r = c.r * cov + r * (1 - cov); g = c.g * cov + g * (1 - cov); bl = c.b * cov + bl * (1 - cov); al = cov + al * (1 - cov);
                    }
                    var o = al > 0 ? new Color(r / al, g / al, bl / al, al) : new Color(0, 0, 0, 0);
                    px[(N - 1 - y) * N + x] = o;
                }
            hpTex.SetPixels32(px);
            hpTex.Apply(false);
            return hpTex;
        }


        // ---------- 設定 ----------

        [NonSerialized] string keyCapture;
        Vector2 setScroll;

        void OpenSettings() { keyCapture = null; modal = "settings"; Repaint(); }
        void CloseSettings() { keyCapture = null; modal = null; Repaint(); }

        /// <summary>キーの割り当て待ちのとき、押したキーを入れる。使ったら true</summary>
        bool CaptureKey(string combo)
        {
            if (keyCapture == null) return false;
            if (combo == "Escape" && keyCapture != "deselect") { keyCapture = null; Repaint(); return true; }
            if (string.IsNullOrEmpty(combo)) return true;
            foreach (var a in Settings.ACTIONS) if (pg.CFG.keys.TryGetValue(a[0], out var k) && k == combo) pg.CFG.keys[a[0]] = "";
            pg.CFG.keys[keyCapture] = combo;
            keyCapture = null;
            pg.saveSettings();
            Repaint();
            return true;
        }

        void SettingsDraw(float W, float H)
        {
            var e = Event.current;
            var CFG = pg.CFG;
            float bw = Mathf.Min(680, W * 0.94f);
            float contentH = settingsH;
            float bh = Mathf.Min(H * 0.86f, 12 + 22 + contentH + 12);
            modalBox = new Rect((W - bw) / 2, (H - bh) / 2, bw, bh);
            if (e.type == EventType.Repaint) { Fill(modalBox, Css.panel); Border(modalBox, Css.menuLine); }
            Label(new Rect(modalBox.x + 14, modalBox.y + 12, bw - 28, 18), "設定", Css.text, new GUIStyle(sText) { fontStyle = FontStyle.Bold, fontSize = 13 });
            var area = new Rect(modalBox.x + 14, modalBox.y + 34, bw - 28, bh - 34 - 12);
            bool scroll = contentH > area.height;
            setScroll = GUI.BeginScrollView(area, setScroll, new Rect(0, 0, area.width - (scroll ? 14 : 0), contentH));
            float w = area.width - (scroll ? 14 : 0);
            float y = 0;
            var h4 = new GUIStyle(sText) { fontStyle = FontStyle.Bold };
            void H4(string t) { y += 10; Label(new Rect(0, y, w, 18), t, Css.key, h4); y += 18 + 4; }
            void Note(string t) { var st = new GUIStyle(sText) { wordWrap = true }; float h = st.CalcHeight(new GUIContent(t), w); Label(new Rect(0, y, w, h), t, Css.dim, st); y += h + 2; }
            string old = modal; modal = null; // ボタンを押せるように
            try
            {
                H4("マウス（3D表示）");
                var f = new Flow(0, y, w);
                foreach (var (name, m) in Settings.MOUSE_PRESETS)
                    if (Button(f.Next(BtnW(name)), name))
                    {
                        CFG.mouse = m.ToDictionary(kv => kv.Key, kv => kv.Value == null ? null : new Settings.MB(kv.Value.button, kv.Value.alt, kv.Value.shift, kv.Value.ctrl));
                        pg.saveSettings();
                    }
                y = f.y + BTN_H + 4;
                foreach (var (id, label) in new[] { ("orbit", "視点を回す"), ("pan", "視点をずらす"), ("zoom", "寄る・引く（ドラッグ）") })
                {
                    var cur = CFG.mouse.TryGetValue(id, out var b) ? b : null;
                    Label(new Rect(0, y, 140, BTN_H), label, Css.text);
                    int sel = cur == null ? 0 : cur.button + 1;
                    int ns = EditorGUI.Popup(new Rect(146, y + 2, 100, BTN_H - 4), sel, new[] { "なし", "左ドラッグ", "中ドラッグ", "右ドラッグ" });
                    float cx = 146 + 100 + 6;
                    bool alt = Check(new Rect(cx, y, CheckW("Alt"), BTN_H), cur?.alt ?? false, "Alt"); cx += CheckW("Alt") + 6;
                    bool sh = Check(new Rect(cx, y, CheckW("Shift"), BTN_H), cur?.shift ?? false, "Shift"); cx += CheckW("Shift") + 6;
                    bool ct = Check(new Rect(cx, y, CheckW("Ctrl"), BTN_H), cur?.ctrl ?? false, "Ctrl");
                    if (ns != sel || alt != (cur?.alt ?? false) || sh != (cur?.shift ?? false) || ct != (cur?.ctrl ?? false))
                    {
                        CFG.mouse[id] = ns == 0 ? null : new Settings.MB(ns - 1, alt, sh, ct);
                        pg.saveSettings();
                    }
                    y += BTN_H + 4;
                }
                Note("クリックで選ぶ、右クリックでメッシュを隠す、ホイールで寄る、は固定");

                H4("キー");
                float colW = (w - 18) / 2;
                for (int k = 0; k < Settings.ACTIONS.Length; k++)
                {
                    var a = Settings.ACTIONS[k];
                    float cx = k % 2 == 0 ? 0 : colW + 18;
                    float ry = y + (k / 2) * (BTN_H + 4);
                    Label(new Rect(cx, ry, 140, BTN_H), a[1], Css.text, new GUIStyle(sText) { clipping = TextClipping.Clip });
                    float kbw = Mathf.Max(90, colW - 140 - 6 - BtnW("×") - 6);
                    string kl = keyCapture == a[0] ? "キーを押す…" : Settings.comboLabel(CFG.keys.TryGetValue(a[0], out var kk) ? kk : "");
                    var kr = new Rect(cx + 146, ry, kbw, BTN_H);
                    if (Button(kr, "", keyCapture == a[0])) keyCapture = a[0];
                    Label(new Rect(kr.x + 8, kr.y, kr.width - 8, kr.height), kl, Css.text);
                    if (Button(new Rect(kr.xMax + 6, ry, BtnW("×"), BTN_H), "×", false, false, "外す")) { CFG.keys[a[0]] = ""; keyCapture = null; pg.saveSettings(); }
                }
                y += (Settings.ACTIONS.Length + 1) / 2 * (BTN_H + 4);

                H4("実験的な機能");
                bool ex = Check(new Rect(0, y, CheckW("使う"), BTN_H), pg.EXPERIMENTAL, "使う");
                if (ex != pg.EXPERIMENTAL) { pg.setExperimental(ex); if (!ex && (pop == "pair" || pop == "nat")) pop = null; UpdateTitle(); }
                y += BTN_H + 4;
                Note("相手役（2人目のアバター）。ツールバーに「相手 ▾」が出る");
                Note("動きの補正。ツールバーに「補正」が出る");

                y += 6;
                if (Button(new Rect(0, y, BtnW("初期設定に戻す"), BTN_H), "初期設定に戻す")) { pg.CFG = Settings.Defaults(); keyCapture = null; pg.saveSettings(); }
                if (Button(new Rect(BtnW("初期設定に戻す") + 6, y, BtnW("閉じる"), BTN_H), "閉じる")) { old = null; keyCapture = null; }
                y += BTN_H + 2;
            }
            finally { modal = old; }
            GUI.EndScrollView();
            if (Math.Abs(y - settingsH) > 0.5f) { settingsH = y; Repaint(); }
            if (e.type == EventType.MouseDown && !modalBox.Contains(e.mousePosition)) { CloseSettings(); e.Use(); }
        }
        float settingsH = 600;
    }
}
