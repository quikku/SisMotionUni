using System;
using System.Collections.Generic;
using System.Linq;

namespace MotionTool.Native
{
    /// <summary>タイムラインを描く先（canvas 2D の、ページが使う所だけ）。色は CSS の書き方（#rrggbb / rgba()）</summary>
    public interface ICanvas2D
    {
        void FillRect(double x, double y, double w, double h, string css);
        void Line(double x0, double y0, double x1, double y1, string css, double width = 1);
        void Poly(double[] xy, string fill, string stroke);
        void Circle(double cx, double cy, double r, string fill, string stroke);
        /// <summary>左寄せ、textBaseline = middle</summary>
        void Text(string s, double x, double y, double px, string css);
        void PushClip(double x, double y, double w, double h);
        void PopClip();
    }

    public sealed class TlRow
    {
        public string label, @ref;
        public int bone = -1;
        public string shape;
        public bool selected;
    }

    public sealed class TlHitInfo { public double d; public string id; public double f; public TlRow row; }

    public sealed class TlDrag
    {
        public string type;
        public double x0, y0, x1, y1, s0, sy0, delta;
        public TlHitInfo hit;
        public bool single, add, pushed;
        public int from;
        public OSet<string> @base;
    }

    public sealed class TimelineState
    {
        public double left = 190, rulerH = 22, rowH = 20, start = 0, ppf = 8;
        public bool fit = true;
        public OSet<string> sel = new OSet<string>();
        public TlDrag drag;
        public List<TlRow> rows = new List<TlRow>();
        public double scrollY = 0, maxScroll = 0;
        public int hoverPlus = -1;
        public bool hoverEnd = false;
        /// <summary>canvas の clientWidth / clientHeight（ウィンドウが入れる）</summary>
        public double width = 600, height = 170;
    }

    /// <summary>メニューの 1 行。null は区切り</summary>
    public sealed class MenuItem { public string label; public Action run; public MenuItem(string l, Action r) { label = l; run = r; } }

    /// <summary>表示タブに並べるメッシュ（ウィンドウの複製したアバターの Renderer）</summary>
    public sealed class ViewMesh { public string label; public bool visible = true; public object user; }

    public sealed class Marker { public V3 p; public double r, g, b; public Sel sel; }

    public partial class MtPage
    {
        public Camera camera = new Camera();
        public TransformControls gizmo;
        public OrbitControls orbit;
        public TimelineState TL = new TimelineState();
        public static readonly string[] MODE_NAMES = { "Auto", "Linear", "Constant" };
        public const double PLUS_W = 26, END_W = 9;
        /// <summary>3D 表示の大きさ（CSS の px ＝ GUI の点）</summary>
        public double viewW = 800, viewH = 600;
        public Action requestRedraw;
        /// <summary>保存の口（ウィンドウが入れる）</summary>
        public Action<bool> onSave;
        public Action onSaveProject, onOpenProject;
        /// <summary>3D 表示の体のクリック。(x, y) で当たった骨の重み（骨の番号 → 重み）を近い順に返す。無ければ空</summary>
        public Func<double, double, List<Dictionary<int, double>>> raycastBody;
        /// <summary>3D 表示の右クリックで、当たったメッシュ（viewMeshes の番号）。無ければ -1</summary>
        public Func<double, double, int> raycastMesh;
        public List<ViewMesh> viewMeshes = new List<ViewMesh>();
        public Func<string, string> loadPref;
        public Action<string, string> savePref;
        public string avatarId;

        /// <summary>オニオン: 前のキー（赤）と次のキー（緑）の骨の線。null は出さない</summary>
        public List<V3> onionPrev, onionNext;
        void updateOnionImpl()
        {
            onionPrev = onionNext = null;
            if (M == null || !S.onion) return;
            var frames = allKeyFrames();
            int? prev = null, next = null;
            for (int k = frames.Count - 1; k >= 0; k--) if (frames[k] < S.frame) { prev = frames[k]; break; }
            foreach (var f in frames) if (f > S.frame) { next = f; break; }
            var saved = savePose();
            if (prev != null) { poseAt(prev.Value); onionPrev = fillSkeleton(S.boneView == "none" ? "human" : S.boneView); }
            if (next != null) { poseAt(next.Value); onionNext = fillSkeleton(S.boneView == "none" ? "human" : S.boneView); }
            restorePose(saved);
        }

        public void InitView()
        {
            updateOnion = updateOnionImpl;
            camera.fov = 35; camera.aspect = 1; camera.near = 0.01; camera.far = 1000;
            camera.position.Set(0, 1, 4);
            camera.UpdateProjectionMatrix();
            orbit = new OrbitControls(camera);
            orbit.target.Set(0, 1, 0);
            orbit.mouseButtons = new[] { -1, -1, -1 };
            gizmo = new TransformControls(camera);
            gizmo.SetSpace("local");
            gizmo.SetMode("rotate");
            gizmo.SetSize(0.9);
            gizmo.draggingChanged += v => { orbit.enabled = !v; };
            gizmo.mouseDown += onGizmoMouseDown;
            gizmo.objectChange += onGizmoObjectChange;
            gizmo.mouseUp += onGizmoMouseUp;
            refreshKeysUI = () => requestRedraw?.Invoke();
            refreshAll = () => requestRedraw?.Invoke();
            clearTimelineSel = () => TL.sel.Clear();
            LoadLocalPrefs();
        }

        void LoadLocalPrefs()
        {
            loadSettings();
            string pin = loadPref?.Invoke("mt.pinOn");
            S.pinOn = pin != "0";
            string lim = loadPref?.Invoke("mt.limits");
            S.limits = lim != "0";
            handPad = loadPref?.Invoke("mt.handPad") != "0";
            try
            {
                var saved = MtJson.Parse(loadPref?.Invoke("mt.ikOpt") ?? "{}") as JObj;
                if (saved != null)
                    foreach (var k in IK_KINDS)
                        if (saved[k[0]] is JObj o)
                        {
                            if (o["show"] is bool sh) S.ikOpt[k[0]].show = sh;
                            if (o["pin"] is bool pn) S.ikOpt[k[0]].pin = pn;
                        }
            }
            catch (Exception) { /* 無ければ既定 */ }
        }
        void saveIkOpt()
        {
            var o = new JObj();
            foreach (var k in IK_KINDS) { var e = new JObj(); e["show"] = S.ikOpt[k[0]].show; e["pin"] = S.ikOpt[k[0]].pin; o[k[0]] = e; }
            savePref?.Invoke("mt.ikOpt", MtJson.Stringify(o));
        }

        /// <summary>w, h は clientWidth / clientHeight（カメラの縦横比と視点の移動）。rectW, rectH は getBoundingClientRect の大きさ（マウスの位置と画面の点）。ブラウザでは前が整数、後が小数になる</summary>
        public void resize(double w, double h, double rectW = -1, double rectH = -1)
        {
            viewW = rectW >= 0 ? rectW : w; viewH = rectH >= 0 ? rectH : h;
            camera.aspect = w / Math.Max(1, h);
            camera.UpdateProjectionMatrix();
            orbit.clientHeight = h;
        }

        // ================================================================
        //  選択と操作
        // ================================================================

        public void select(Sel sel)
        {
            S.sel = sel;
            attachGizmo();
            int i = selectedBone();
            if (i >= 0) tlReveal("b" + i);
            selChanged = true;
            requestRedraw?.Invoke();
        }
        /// <summary>骨の一覧を選んだ骨まで流す合図（refreshBoneListSel の scrollIntoView）</summary>
        public bool selChanged;

        public void attachGizmo()
        {
            gizmo.Detach();
            if (M == null || S.sel == null || S.playing) return;
            switch (S.sel.kind)
            {
                case "bone":
                    {
                        int i = S.sel.i;
                        bool movable = hasPos(i);
                        gizmo.SetMode(S.mode == "translate" && movable ? "translate" : "rotate");
                        gizmo.Attach(M.bones[i]);
                        break;
                    }
                case "ik": gizmo.SetMode(S.mode); gizmo.Attach(M.limbs[S.sel.limb].target); break;
                case "pole": gizmo.SetMode("translate"); gizmo.Attach(M.limbs[S.sel.limb].pole); break;
                case "look": gizmo.SetMode("translate"); gizmo.Attach(LOOK_target); break;
                case "head": gizmo.SetMode(S.mode); gizmo.Attach(HEADIK_target); break;
                case "hips": gizmo.SetMode(S.mode); gizmo.Attach(HIPSIK_target); break;
            }
            // ルートはいつもワールドの向きで動かす（ルートのローカルの軸はFBXのArmatureの軸で、寝ていることがある）
            gizmo.SetSpace(S.sel.kind == "bone" && S.sel.i == M.rootBone ? "world" : S.space);
        }

        public int selectedBone()
        {
            if (S.sel == null || M == null) return -1;
            switch (S.sel.kind)
            {
                case "bone": return S.sel.i;
                case "look": return M.H("Head") ?? -1;
                case "head": return headIkBone() ?? -1;
                case "hips": return M.hips;
            }
            return S.sel.limb >= 0 && S.sel.limb < M.limbs.Count ? M.limbs[S.sel.limb].c : -1;
        }

        void onGizmoMouseDown()
        {
            pushUndo();
            // 腰の IK: 動かし始めたときの胸の向きを保つ
            var ch = M != null && S.sel?.kind == "hips" ? spineChain() : new List<int>();
            HIPSIK_chestQ = ch.Count > 0 ? wq(M.bones[ch[ch.Count - 1]]) : null;
        }

        void onGizmoObjectChange()
        {
            if (M == null || S.sel == null) return;
            switch (S.sel.kind)
            {
                case "bone":
                    {
                        int i = S.sel.i;
                        S.edited.Add(i);
                        constrainBone(i);
                        M.bones[i].UpdateMatrixWorld(true);
                        mirrorBoneEdit(i);
                        followPins(S.sym ? new List<int> { i, partnerOf(i) } : new List<int> { i });
                        break;
                    }
                case "look":
                    solveLook();
                    followPins(new[] { M.H("Neck"), M.H("Head") }.Where(b => b != null).Select(b => b.Value).ToList(), "Look");
                    break;
                case "head":
                    solveHeadIK();
                    followPins(headChain().Concat(new[] { headIkBone().Value }).ToList(), "Head");
                    break;
                case "hips":
                    solveHipsIK();
                    followPins(new List<int> { M.hips }, "Hips");
                    break;
                default:
                    solveLimb(M.limbs[S.sel.limb]);
                    mirrorLimbEdit(M.limbs[S.sel.limb]);
                    break;
            }
            requestRedraw?.Invoke();
        }

        void onGizmoMouseUp()
        {
            // 上限で止まった分、的の向きが手先とずれているので、動かし終えたら合わせ直す
            if (M != null && (S.sel?.kind == "ik" || S.sel?.kind == "pole"))
            {
                var L = M.limbs[S.sel.limb];
                syncLimb(L);
                string key = L.key.StartsWith("Left") ? L.key.Replace("Left", "Right") : L.key.Replace("Right", "Left");
                if (S.sym) { var R = M.limbs.FirstOrDefault(x => x.key == key); if (R != null) syncLimb(R); }
            }
            else if (M != null && S.sel?.kind == "head") syncHeadIK(true);
            if (S.autoKey && S.edited.Count > 0) keyBones(S.edited.ToList());
            else { refreshKeysUI?.Invoke(); if (S.edited.Count > 0) markDirty(); }
        }


        /// <summary>骨 i を動かしたら、反対側の骨に左右反転した回し方を入れる（親からの回し方で。体が傾いていても対称になる）</summary>
        public void mirrorBoneEdit(int i)
        {
            if (!S.sym) return;
            int j = partnerOf(i);
            if (j == i) return;
            var own = parentDelta(i).Invert().Multiply(deltaOf(i));
            setWorldQuat(M.bones[j], parentDelta(j).Multiply(mirrorQ(own)).Multiply(M.restWQ[j]));
            constrainBone(j);
            S.edited.Add(j);
        }

        /// <summary>手先・足先（またはポール）を動かしたら、反対側の手先・足先とポールを鏡の位置に置いて解く</summary>
        public void mirrorLimbEdit(Limb L)
        {
            if (!S.sym) return;
            string key = L.key.StartsWith("Left") ? ReplaceFirst(L.key, "Left", "Right") : ReplaceFirst(L.key, "Right", "Left");
            var R = M.limbs.Find(x => x.key == key);
            if (R == null) return;
            // 左右の共通の親（腕なら胸、脚なら腰）の向きの中で反転する
            int c = M.parent[L.a];
            while (c >= 0 && !isAncestor(c, R.a)) c = M.parent[c];
            var g = c >= 0 ? deltaOf(c) : new Q(); var gi = g.Clone().Invert();
            var o = c >= 0 ? wp(M.bones[c]) : new V3();
            V3 mirP(V3 pp) => o.Clone().Add(mirrorV(pp.Clone().Sub(o).ApplyQuaternion(gi)).ApplyQuaternion(g));
            R.target.position.Copy(mirP(L.target.position));
            R.pole.position.Copy(mirP(L.pole.position));
            // 手先の向き: 元のポーズからの回し方を、共通の親の中で反転
            var d = L.target.quaternion.Clone().Multiply(M.restWQ[L.c].Clone().Invert());
            R.target.quaternion.Copy(g.Clone().Multiply(mirrorQ(gi.Clone().Multiply(d).Multiply(g))).Multiply(gi).Multiply(M.restWQ[R.c]));
            R.target.UpdateMatrixWorld(true);
            R.pole.UpdateMatrixWorld(true);
            solveLimb(R);
        }
        /// <summary>JS の String.replace（最初の 1 つだけ）</summary>
        static string ReplaceFirst(string s, string a, string b) { int i = s.IndexOf(a, StringComparison.Ordinal); return i < 0 ? s : s.Substring(0, i) + b + s.Substring(i + a.Length); }

        // ---------- ポーズ（コピー・ミラー）。回転は「元のポーズからのワールドの差分」で扱う ----------

        /// <summary>親の差分を除いた、その骨だけの回し方（元のポーズの向きで表す）</summary>
        public List<Q> ownDeltas()
        {
            var G = Enumerable.Range(0, M.bones.Count).Select(deltaOf).ToList();
            return G.Select((g, i) => (M.parent[i] >= 0 ? G[M.parent[i]].Clone().Invert() : new Q()).Multiply(g)).ToList();
        }
        /// <summary>own（骨ごと）から、親から順にポーズを組む。hipsDelta はワールドの位置の差分</summary>
        public void applyOwnDeltas(List<Q> own, V3 hipsDelta)
        {
            var G = new List<Q>();
            for (int i = 0; i < M.bones.Count; i++)
            {
                var g = (M.parent[i] >= 0 ? G[M.parent[i]].Clone() : new Q()).Multiply(own[i]);
                G.Add(g);
                setWorldQuat(M.bones[i], g.Clone().Multiply(M.restWQ[i]));
                if (i == M.hips && hipsDelta != null) setWorldPos(M.bones[i], M.restWP[i].Clone().Add(hipsDelta));
            }
        }
        /// <summary>ルートを、ワールドの位置 p の左右を入れ替えた所へ置く</summary>
        void mirrorRootPos(V3 p)
        {
            if (M.rootBone < 0) return;
            setWorldPos(M.bones[M.rootBone], mirrorV(p));
            M.root.UpdateMatrixWorld(true);
        }
        List<int> changedBones(PoseSave before)
        {
            var o = new List<int>();
            for (int i = 0; i < M.bones.Count; i++)
            {
                var b = M.bones[i];
                if (Math.Abs(b.quaternion.Dot(before.bones[i].q)) < 1 - 1e-9 || b.position.DistanceToSquared(before.bones[i].p) > 1e-12) o.Add(i);
            }
            return o;
        }
        void afterPoseOp(PoseSave before)
        {
            var ch = changedBones(before);
            foreach (var i in ch) S.edited.Add(i);
            syncLimbs();
            if (S.autoKey && ch.Count > 0) keyBones(ch);
            else { refreshKeysUI?.Invoke(); markDirty(); }
        }

        /// <summary>mode: all 全身反転 / L2R 左を右へ / R2L 右を左へ / sel 選んだ骨を反対側へ</summary>
        public void mirrorPose(string mode)
        {
            if (M == null) return;
            int sel = selectedBone();
            if (mode == "sel" && sel < 0) { setStatus("骨を選んでください"); return; }
            pushUndo();
            var before = savePose();
            var own = ownDeltas();
            var o = own.Select(q => q.Clone()).ToList();
            var hd = hipsDelta();
            for (int i = 0; i < M.bones.Count; i++)
            {
                string side = sideOf(M.names[i]); int j = partnerOf(i);
                if (mode == "all") o[i] = mirrorQ(own[j]);
                else if (mode == "L2R" && side == "Right" && j != i) o[i] = mirrorQ(own[j]);
                else if (mode == "R2L" && side == "Left" && j != i) o[i] = mirrorQ(own[j]);
            }
            if (mode == "sel") { int j = partnerOf(sel); o[j] = mirrorQ(own[sel]); }
            if (mode == "all") { hd = mirrorV(hd); mirrorRootPos(wp(M.bones[Math.Max(0, M.rootBone)])); }
            applyOwnDeltas(o, hd);
            afterPoseOp(before);
            setStatus(mode == "all" ? "全身を反転" : mode == "L2R" ? "左を右へ" : mode == "R2L" ? "右を左へ" : $"{M.names[sel]} → {M.names[partnerOf(sel)]}");
        }

        sealed class PoseClip { public bool whole; public List<(string name, Q q, V3 p)> items; public List<Q> own; public V3 hips, rootPos; public string model; }
        PoseClip clipboard;
        public void copyPose()
        {
            if (M == null) return;
            int one = S.sel?.kind == "bone" ? S.sel.i : -1;
            var idx = one >= 0 ? new List<int> { one } : Enumerable.Range(0, M.bones.Count).ToList();
            clipboard = new PoseClip
            {
                whole = one < 0,
                items = idx.Select(i => (M.names[i], M.bones[i].quaternion.Clone(), M.bones[i].position.Clone())).ToList(),
                own = one < 0 ? ownDeltas() : null, hips = one < 0 ? hipsDelta() : null, model = M.name,
                rootPos = one < 0 && M.rootBone >= 0 ? wp(M.bones[M.rootBone]) : null,
            };
            lastCopy = "pose";
            setStatus(one >= 0 ? $"{M.names[one]}をコピー" : "全身をコピー");
        }
        public void pastePose(bool mirror)
        {
            if (M == null || clipboard == null) return;
            pushUndo();
            var before = savePose();
            if (mirror && clipboard.whole && clipboard.model == M.name)
            {
                if (clipboard.rootPos != null) mirrorRootPos(clipboard.rootPos);
                applyOwnDeltas(Enumerable.Range(0, M.bones.Count).Select(i => mirrorQ(clipboard.own[partnerOf(i)])).ToList(), mirrorV(clipboard.hips));
            }
            else
            {
                foreach (var it in clipboard.items)
                {
                    if (!M.byName.TryGetValue(it.name, out int i)) continue;
                    M.bones[i].quaternion.Copy(it.q);
                    if (hasPos(i)) M.bones[i].position.Copy(it.p);
                }
                M.root.UpdateMatrixWorld(true);
            }
            afterPoseOp(before);
        }

        // ---------- 骨の丸・線・IK の印 ----------

        public bool boneShown(int i)
        {
            if (S.boneView == "none" || i == M.rootBone) return false;
            if (M.limbs.Any(L => L.c == i && ikShown(L.key))) return false;
            if (i == headIkBone() && ikShown("Head") && hasHeadIK()) return false;
            if (i == M.hips && ikShown("Hips") && hasHipsIK()) return false;
            return S.boneView == "all" || M.humanSet.Contains(i);
        }

        /// <summary>updateMarkers の結果。points = 骨の丸、handles = IK とルートの四角、lines・poleLines = 線（2 点ずつ）</summary>
        public List<int> MK_list = new List<int>();
        public List<Marker> MK_points = new List<Marker>(), MK_handles = new List<Marker>();
        public List<V3> MK_lines = new List<V3>(), MK_poleLines = new List<V3>();
        public List<Sel> MK_hlist = new List<Sel>();

        public void updateMarkers()
        {
            if (M == null) return;
            var shown = new List<int>();
            for (int i = 0; i < M.bones.Count; i++) if (boneShown(i)) shown.Add(i);
            MK_list = shown;
            MK_points.Clear();
            int selB = S.sel?.kind == "bone" ? S.sel.i : -1;
            foreach (var i in shown)
            {
                var p = wp(M.bones[i]);
                double[] c = i == selB ? new[] { 1, 0.54, 0.24 } : S.edited.Has(i) ? new[] { 1, 0.85, 0.3 } : M.humanSet.Contains(i) ? new[] { 0.92, 0.94, 1 } : new[] { 0.55, 0.62, 0.75 };
                MK_points.Add(new Marker { p = p, r = c[0], g = c[1], b = c[2] });
            }
            MK_lines = fillSkeleton(S.boneView);
            MK_handles.Clear(); MK_hlist.Clear(); MK_poleLines.Clear();
            double[] PIN = { 0.95, 0.28, 0.28 }, SEL = { 1, 0.54, 0.24 }, IKC = { 0.35, 0.8, 1 };
            void H(V3 p, double[] c, Sel s) { MK_handles.Add(new Marker { p = p.Clone(), r = c[0], g = c[1], b = c[2], sel = s }); MK_hlist.Add(s); }
            if (S.ik)
            {
                if (ikShown("Head") && hasHeadIK()) H(HEADIK_target.position, S.sel?.kind == "head" ? SEL : ikPinned("Head") ? PIN : IKC, new Sel { kind = "head" });
                if (ikShown("Hips") && hasHipsIK()) H(HIPSIK_target.position, S.sel?.kind == "hips" ? SEL : ikPinned("Hips") ? PIN : IKC, new Sel { kind = "hips" });
                for (int li = 0; li < M.limbs.Count; li++)
                {
                    var L = M.limbs[li];
                    if (!ikShown(L.key)) continue;
                    bool selT = S.sel?.kind == "ik" && S.sel.limb == li, selP = S.sel?.kind == "pole" && S.sel.limb == li;
                    H(L.target.position, selT ? SEL : ikPinned(L.key) ? PIN : IKC, new Sel { kind = "ik", limb = li });
                    H(L.pole.position, selP ? new[] { 1, 0.54, 0.24 } : new[] { 0.55, 0.55, 0.9 }, new Sel { kind = "pole", limb = li });
                    MK_poleLines.Add(wp(M.bones[L.b]));
                    MK_poleLines.Add(L.pole.position.Clone());
                }
                // 桃色 = 頭の向きの的
                if (M.H("Head") != null && ikShown("Look"))
                {
                    H(LOOK_target.position, S.sel?.kind == "look" ? SEL : ikPinned("Look") ? PIN : new[] { 0.95, 0.6, 0.9 }, new Sel { kind = "look" });
                    MK_poleLines.Add(eyePos());
                    MK_poleLines.Add(LOOK_target.position.Clone());
                }
            }
            // 緑の四角 = ルート
            if (M.rootBone >= 0 && S.boneView != "none")
                H(wp(M.bones[M.rootBone]), S.sel?.kind == "bone" && S.sel.i == M.rootBone ? new[] { 1, 0.54, 0.24 } : S.edited.Has(M.rootBone) ? new[] { 1, 0.85, 0.3 } : new[] { 0.4, 0.9, 0.5 }, new Sel { kind = "bone", i = M.rootBone });
        }

        /// <summary>骨の線（親 → 子）。人型の表示では、人型の骨どうしを、間の骨を飛ばしてつなぐ。</summary>
        public List<V3> fillSkeleton(string viewMode)
        {
            var o = new List<V3>();
            if (viewMode == "none") return o;
            for (int i = 0; i < M.bones.Count; i++)
            {
                int p = M.parent[i];
                if (viewMode == "human")
                {
                    if (!M.humanSet.Contains(i)) continue;
                    while (p >= 0 && !M.humanSet.Contains(p)) p = M.parent[p];
                }
                if (p < 0) continue;
                o.Add(wp(M.bones[p]));
                o.Add(wp(M.bones[i]));
            }
            return o;
        }

        // ---------- クリックで選ぶ ----------

        public (double x, double y, double z) screenOf(V3 p)
        {
            var v = p.Clone().Project(camera);
            return ((v.x + 1) / 2 * viewW, (1 - v.y) / 2 * viewH, v.z);
        }

        public static bool sameSel(Sel a, Sel b) => a != null && b != null && a.kind == b.kind && a.i == b.i && a.limb == b.limb;

        /// <summary>画面の (x, y) の近くにある骨の点・IK の的（無ければ null）</summary>
        public Sel markerAt(double x, double y)
        {
            Sel best = null; double bd = 0;
            void Try(V3 p, Sel sel, double radius)
            {
                var s = screenOf(p);
                if (s.z > 1) return;
                double d = MathU.Hypot(s.x - x, s.y - y);
                if (d <= radius && (best == null || d < bd)) { best = sel; bd = d; }
            }
            for (int li = 0; li < M.limbs.Count; li++)
            {
                var L = M.limbs[li];
                if (ikShown(L.key)) { Try(L.target.position, new Sel { kind = "ik", limb = li }, 10); Try(L.pole.position, new Sel { kind = "pole", limb = li }, 9); }
            }
            if (ikShown("Look") && M.H("Head") != null) Try(LOOK_target.position, new Sel { kind = "look" }, 10);
            if (ikShown("Head") && hasHeadIK()) Try(HEADIK_target.position, new Sel { kind = "head" }, 10);
            if (ikShown("Hips") && hasHipsIK()) Try(HIPSIK_target.position, new Sel { kind = "hips" }, 10);
            if (M.rootBone >= 0 && S.boneView != "none") Try(wp(M.bones[M.rootBone]), new Sel { kind = "bone", i = M.rootBone }, 10);
            if (best == null) foreach (var i in MK_list) Try(wp(M.bones[i]), new Sel { kind = "bone", i = i }, 9);
            return best;
        }

        public void pick(double x, double y)
        {
            if (contactPick != null) { pickContact(x, y); return; }
            var hit = markerAt(x, y);
            if (hit != null) { select(hit); return; }
            // 体をクリック: その点をいちばん動かしている骨
            var hits = raycastBody?.Invoke(x, y) ?? new List<Dictionary<int, double>>();
            // 相手役の体をクリックしたら、動かすほうを入れ替えてその骨を選ぶ（半透明のときは、後ろの今のアバターを優先）
            if (P.M != null && P.show && !P.@lock)
            {
                var h = raycastPair?.Invoke(x, y);
                if (h != null && (hits.Count == 0 || (!P.ghost && h.Value.dist < (raycastBodyNear?.Invoke(x, y) ?? double.PositiveInfinity))))
                {
                    switchActor();
                    int pi = boneAtHit(h.Value.acc);
                    if (pi >= 0) select(new Sel { kind = "bone", i = pi });
                    return;
                }
            }
            foreach (var acc in hits)
            {
                int i = boneAtHit(acc);
                if (i < 0) continue;
                int L = M.limbs.FindIndex(l => l.c == i && ikShown(l.key));
                if (L < 0 && i == headIkBone() && ikShown("Head") && hasHeadIK()) { select(new Sel { kind = "head" }); return; }
                if (L < 0 && i == M.hips && ikShown("Hips") && hasHipsIK()) { select(new Sel { kind = "hips" }); return; }
                select(L >= 0 ? new Sel { kind = "ik", limb = L } : new Sel { kind = "bone", i = i });
                return;
            }
        }

        /// <summary>raw: 当たった三角形の 3 頂点の重み × 重心座標を、ページの骨（人型の表示では人型の骨まで上る前）ごとに足した物</summary>
        public int boneAtHit(Dictionary<int, double> raw)
        {
            var acc = new OMap<int, double>();
            foreach (var kv in raw)
            {
                int i = kv.Key;
                if (S.boneView == "human") while (i >= 0 && !M.humanSet.Contains(i)) i = M.parent[i];
                if (i >= 0) acc.Set(i, acc.Get(i) + kv.Value);
            }
            int best = -1; double bw = 0;
            foreach (var kv in acc) if (kv.Value > bw) { bw = kv.Value; best = kv.Key; }
            return best;
        }

        public void focusSelected()
        {
            if (M == null) return;
            int i = selectedBone();
            V3 p = S.sel?.kind == "ik" ? M.limbs[S.sel.limb].target.position.Clone() : i >= 0 ? wp(M.bones[i]) : null;
            if (p == null) { frameCamera(); return; }
            double extent = M.size * 0.08;
            if (i >= 0)
            {
                var stack = new Stack<int>(); stack.Push(i);
                while (stack.Count > 0)
                {
                    int j = stack.Pop();
                    if (M.humanSet.Contains(j) || j == i) extent = Math.Max(extent, wp(M.bones[j]).DistanceTo(p));
                    foreach (var c in M.children[j]) stack.Push(c);
                }
            }
            var off = camera.position.Clone().Sub(orbit.target);
            double dist = Math.Min(M.size * 2.6, extent * 3.2);
            orbit.target.Copy(p);
            camera.position.Copy(p).Add(off.SetLength(dist));
            orbit.Update();
        }

        /// <summary>grid: 大きさと分け方（GridHelper(h * 6, 24)）</summary>
        public double gridSize = 4; public int gridDiv = 20;
        public void frameCamera()
        {
            var min = new V3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var max = new V3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            foreach (var p in M.restWP) { min.Min(p); max.Max(p); }
            var c = new V3().AddVectors(min, max).MultiplyScalar(0.5);
            double h = M.size;
            orbit.target.Copy(c);
            camera.near = h / 200;
            camera.far = h * 200;
            camera.position.Set(c.x, c.y + h * 0.05, c.z + h * 2.6);
            camera.UpdateProjectionMatrix();
            orbit.Update();
            gridSize = h * 6; gridDiv = 24;
        }

        // ---------- 3D 表示のマウス（ページの pointerdown / pointerup の順に呼ぶ） ----------

        public sealed class Press { public double x, y; public bool gizmo; public int button; }
        Press press;
        bool gizmoBack;
        public Settings CFG = Settings.Defaults();

        /// <summary>3D 表示でボタンを押した。座標は 3D 表示の中の px</summary>
        public void viewPointerDown(int button, double x, double y, bool alt, bool shift, bool ctrl)
        {
            // 押したときに、設定の割り当てで視点の動かし方を決める
            string hitId = null;
            foreach (var id in Settings.MOUSE_ACTIONS)
            {
                var b = CFG.mouse.TryGetValue(id, out var bb) ? bb : null;
                if (b != null && b.button == button && b.alt == alt && b.shift == shift && b.ctrl == ctrl) { hitId = id; break; }
            }
            bool swap = ctrl || shift;
            int action = hitId == "orbit" ? (swap ? OrbitControls.PAN : OrbitControls.ROTATE) : hitId == "pan" ? (swap ? OrbitControls.ROTATE : OrbitControls.PAN) : hitId == "zoom" ? OrbitControls.DOLLY : -1;
            orbit.mouseButtons = new[] { -1, -1, -1 };
            if (button >= 0 && button <= 2) orbit.mouseButtons[button] = action;

            // ギズモより先に見る: 押した所に骨の点・IK の的があれば、ギズモを休ませる
            if (button == 0 && M != null && !S.playing && gizmo.@object != null && !(gizmo.axis != null && gizmo.axis != "XYZE"))
            {
                var hit = markerAt(x, y);
                if (hit != null && !sameSel(hit, S.sel)) { gizmo.enabled = false; gizmoBack = true; }
            }
            orbit.PointerDown(button, x, y, ctrl, shift);
            if (gizmo.enabled)
            {
                var (nx, ny) = ndc(x, y);
                gizmo.PointerHover(nx, ny);
                gizmo.PointerDown(nx, ny, button);
            }
            press = new Press { x = x, y = y, gizmo = gizmo.enabled && gizmo.axis != null && gizmo.axis != "XYZE", button = button };
        }

        public (double, double) ndc(double x, double y) => (x / viewW * 2 - 1, -(y / viewH) * 2 + 1);

        /// <summary>ボタンを押していてもいなくても。pressed = 押している最中（ギズモの pointermove は押している間だけ）</summary>
        public void viewPointerMove(double x, double y, bool pressed)
        {
            var (nx, ny) = ndc(x, y);
            if (pressed)
            {
                orbit.PointerMove(x, y);
                if (gizmo.enabled) gizmo.PointerMove(nx, ny, -1);
            }
            if (gizmo.enabled) gizmo.PointerHover(nx, ny);
        }

        /// <summary>返り値: 右クリックのメニュー（無ければ null）</summary>
        public List<MenuItem> viewPointerUp(int button, double x, double y)
        {
            if (gizmo.enabled) gizmo.PointerUp(button);
            List<MenuItem> menu = null;
            var pr = press;
            press = null;
            if (pr != null && pr.button == 2 && MathU.Hypot(x - pr.x, y - pr.y) <= 4) menu = meshMenu(x, y);
            else if (pr != null && pr.button == 0)
            {
                double moved = MathU.Hypot(x - pr.x, y - pr.y);
                if (!(moved > 4 || pr.gizmo || M == null || S.playing)) pick(x, y);
            }
            orbit.PointerUp();
            if (gizmoBack) { gizmo.enabled = true; gizmoBack = false; }
            requestRedraw?.Invoke();
            return menu;
        }

        /// <summary>ホイール。deltaY はブラウザの px（1 段 100）</summary>
        public void viewWheel(double deltaY) { orbit.Wheel(deltaY); requestRedraw?.Invoke(); }

        // ================================================================
        //  キーの操作。キー列は「b骨の番号」「sシェイプの番号」で指す
        // ================================================================

        List<int> allHumanOrAll() => (M.humanSet.Count >= 10 ? M.humanSet.ToList() : Enumerable.Range(0, M.bones.Count).ToList()).OrderBy(a => a).ToList();

        public Track trackOfRef(string @ref)
        {
            if (@ref[0] == 'b') return D.tracks.Get(int.Parse(@ref.Substring(1)));
            int k = int.Parse(@ref.Substring(1));
            var s = k >= 0 && k < M.shapes.Count ? M.shapes[k] : null;
            return s != null ? D.shapes.Get(s.id) : null;
        }
        void dropIfEmpty(string @ref)
        {
            var t = trackOfRef(@ref);
            if (t != null && t.keys.Count == 0)
            {
                if (@ref[0] == 'b') D.tracks.Delete(int.Parse(@ref.Substring(1)));
                else D.shapes.Delete(M.shapes[int.Parse(@ref.Substring(1))].id);
            }
        }
        List<string> allRefs() => D.tracks.Keys.Select(i => "b" + i).Concat(D.shapes.Keys.Select(id => "s" + M.shapeIndex[id])).ToList();
        string selectedShapeRef() => S.shapeSel != null && M.shapeIndex.ContainsKey(S.shapeSel) ? "s" + M.shapeIndex[S.shapeSel] : null;

        public void keySelected()
        {
            if (M == null) return;
            var shapes = S.shapeEdited.ToList();
            if (S.tab == "shapes" && S.shapeSel != null && !shapes.Contains(S.shapeSel)) shapes.Add(S.shapeSel);
            int i = selectedBone();
            var bones = S.edited.ToList();
            if (S.sel?.kind == "ik" || S.sel?.kind == "pole") { var L = M.limbs[S.sel.limb]; bones.Add(L.a); bones.Add(L.b); bones.Add(L.c); if (L.m != null) bones.Add(L.m.Value); }
            else if (S.sel?.kind == "look") bones.AddRange(new[] { M.H("Neck"), M.H("Head") }.Where(b => b != null).Select(b => b.Value));
            else if (S.sel?.kind == "head") { bones.AddRange(headChain()); bones.Add(headIkBone().Value); }
            else if (S.sel?.kind == "hips") { bones.Add(M.hips); bones.AddRange(spineChain()); foreach (var L in M.limbs.Where(L => !L.arm)) { bones.Add(L.a); bones.Add(L.b); bones.Add(L.c); } }
            else if (i >= 0 && S.tab == "bones") bones.Add(i);
            bones = new OSet<int>(bones).ToList();
            if (bones.Count == 0 && shapes.Count == 0) { setStatus("骨かシェイプを選んでください"); return; }
            pushUndo();
            keyBones(bones, shapes);
        }

        /// <summary>今見えているポーズ（キーの間でも）をそのままキーにする。人型の骨全部と、キーのある骨・シェイプ、動かした骨・シェイプ。</summary>
        public void keyAll()
        {
            if (M == null) return;
            pushUndo();
            var keyed = D.tracks.Where(kv => kv.Value.keys.Count > 0).Select(kv => kv.Key);
            keyBones(new OSet<int>(allHumanOrAll().Concat(keyed).Concat(S.edited)).ToList(), new OSet<string>(D.shapes.Keys.Concat(S.shapeEdited)).ToList());
        }

        /// <summary>選んだキー（タイムライン）→ [キー列, フレーム] の一覧。全体の行のキーは、そのフレームの全部のキー列。</summary>
        public List<(string @ref, double f)> expandSel(IEnumerable<string> sel = null)
        {
            var o = new List<(string, double)>();
            foreach (var id in sel ?? TL.sel)
            {
                int at = id.LastIndexOf(':');
                string r = id.Substring(0, at);
                double f = double.Parse(id.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture);
                if (r == "all") { foreach (var rr in allRefs()) if (trackOfRef(rr)?.keys.Any(k => k.f == f) == true) o.Add((rr, f)); }
                else o.Add((r, f));
            }
            return o;
        }

        public void deleteKeys()
        {
            if (M == null) return;
            var list = expandSel();
            if (list.Count == 0)
            {
                int i = selectedBone();
                if (i >= 0 && D.tracks.Get(i)?.keys.Any(k => k.f == S.frame) == true) list.Add(("b" + i, S.frame));
                var sr = selectedShapeRef();
                if (S.tab == "shapes" && sr != null && trackOfRef(sr)?.keys.Any(k => k.f == S.frame) == true) list.Add((sr, S.frame));
            }
            if (list.Count == 0) return;
            pushUndo();
            foreach (var (r, f) in list)
            {
                var t = trackOfRef(r);
                if (t == null) continue;
                t.keys = t.keys.Where(k => k.f != f).ToList();
                dropIfEmpty(r);
            }
            var left = new HashSet<int>(allKeyFrames());
            foreach (var f in D.interp.Keys.ToList()) if (!left.Contains(f)) D.interp.Delete(f);
            TL.sel.Clear();
            docVer++;
            markDirty();
            goFrame(S.frame);
        }

        /// <summary>選んだキーを delta だけ動かせる量（いちばん早いキーが 0 より前に出ないように。出ると 0 で重なって消える）</summary>
        static double clampKeyDelta(List<(string @ref, double f)> list, double delta) => Math.Max(delta, -list.Min(x => x.f));

        public void moveKeys(double delta)
        {
            var list = expandSel();
            if (list.Count == 0) return;
            delta = clampKeyDelta(list, delta);
            if (delta == 0) return;
            pushUndo();
            var moving = new OMap<string, List<Key>>();
            foreach (var (r, f) in list)
            {
                var t = trackOfRef(r);
                var k = t?.keys.FirstOrDefault(x => x.f == f);
                if (k == null) continue;
                t.keys = t.keys.Where(x => x != k).ToList();
                if (!moving.Has(r)) moving.Set(r, new List<Key>());
                moving.Get(r).Add(k);
            }
            var frames = new HashSet<double>(list.Select(x => x.f));
            var wholeFrames = TL.sel.Where(id => id.StartsWith("all:")).Select(id => double.Parse(id.Substring(4), System.Globalization.CultureInfo.InvariantCulture)).ToList();
            var interpMoved = wholeFrames.Select(f => (f, m: D.interp.TryGet((int)f, out int mm) ? (int?)mm : null)).Where(x => x.m != null).ToList();
            foreach (var f in wholeFrames) D.interp.Delete((int)f);
            foreach (var kv in moving)
            {
                var t = trackOfRef(kv.Key);
                foreach (var k in kv.Value)
                {
                    k.f += delta;
                    t.keys = t.keys.Where(x => x.f != k.f).ToList();
                    t.keys.Add(k);
                }
                t.keys = t.keys.OrderBy(a => a.f).ToList();
            }
            foreach (var (f, m) in interpMoved) D.interp.Set((int)(f + delta), m.Value);
            var left = new HashSet<int>(allKeyFrames());
            foreach (var f in D.interp.Keys.ToList()) if (!left.Contains(f)) D.interp.Delete(f);
            TL.sel = new OSet<string>(TL.sel.Select(id =>
            {
                int at = id.LastIndexOf(':');
                return $"{id.Substring(0, at)}:{MtJson.Num(double.Parse(id.Substring(at + 1), System.Globalization.CultureInfo.InvariantCulture) + delta)}";
            }));
            docVer++;
            markDirty();
            if (frames.Contains(S.frame)) S.frame += (int)delta;
            goFrame(S.frame);
        }

        public void setInterp(int mode)
        {
            var frames = new OSet<double>(expandSel().Select(x => x.f)).ToList();
            if (frames.Count == 0) frames = new List<double> { S.frame };
            pushUndo();
            foreach (var f in frames) { if (mode == 0) D.interp.Delete((int)f); else D.interp.Set((int)f, mode); }
            docVer++;
            markDirty();
            goFrame(S.frame);
        }

        public void jumpKey(int dir)
        {
            var frames = allKeyFrames();
            int? f = dir < 0 ? frames.AsEnumerable().Reverse().Cast<int?>().FirstOrDefault(x => x < S.frame) : frames.Cast<int?>().FirstOrDefault(x => x > S.frame);
            if (f != null) goFrame(f.Value);
        }

        // ---------- キーのコピー・貼り付け ----------

        sealed class ClipItem { public string bone, shape; public double f, v; public Q q; public V3 p; }
        sealed class KeyClip { public List<ClipItem> items; public double minF; public List<(double df, int m)> interp; }
        KeyClip keyClip;
        string lastCopy = "pose";

        public void copyKeys()
        {
            if (M == null) return;
            var seen = new HashSet<string>();
            var items = new List<ClipItem>();
            double minF = double.PositiveInfinity;
            foreach (var (r, f) in expandSel())
            {
                string id = $"{r}:{MtJson.Num(f)}";
                if (!seen.Add(id)) continue;
                var k = trackOfRef(r)?.keys.FirstOrDefault(v => v.f == f);
                if (k == null) continue;
                minF = Math.Min(minF, f);
                items.Add(r[0] == 'b'
                    ? new ClipItem { bone = M.names[int.Parse(r.Substring(1))], f = f, q = k.q.Clone(), p = k.p?.Clone() }
                    : new ClipItem { shape = M.shapes[int.Parse(r.Substring(1))].id, f = f, v = k.v });
            }
            if (items.Count == 0) return;
            keyClip = new KeyClip { items = items, minF = minF, interp = new OSet<double>(items.Select(it => it.f)).Select(f => (f - minF, D.interp.TryGet((int)f, out int m) ? m : 0)).ToList() };
            lastCopy = "keys";
            setStatus($"キー{items.Count}個をコピー");
        }

        /// <summary>コピーしたキーを、いちばん早いキーが今のフレームに来るように貼る。</summary>
        public void pasteKeys()
        {
            if (M == null || keyClip == null) return;
            pushUndo();
            TL.sel.Clear();
            foreach (var it in keyClip.items)
            {
                double f = S.frame + it.f - keyClip.minF;
                if (it.bone != null)
                {
                    if (!M.byName.TryGetValue(it.bone, out int i)) continue;
                    insertKey(track(i).keys, new Key { f = f, q = it.q.Clone(), p = hasPos(i) ? (it.p != null ? it.p.Clone() : M.bones[i].position.Clone()) : null });
                    TL.sel.Add($"b{i}:{MtJson.Num(f)}");
                }
                else if (M.shapeIndex.ContainsKey(it.shape))
                {
                    insertKey(shapeTrack(it.shape).keys, new Key { f = f, v = it.v });
                    TL.sel.Add($"s{M.shapeIndex[it.shape]}:{MtJson.Num(f)}");
                }
            }
            foreach (var (df, m) in keyClip.interp) if (m != 0) D.interp.Set((int)(S.frame + df), m);
            docVer++;
            markDirty();
            goFrame(S.frame);
        }

        // ================================================================
        //  タイムライン
        // ================================================================

        public List<TlRow> tlRows()
        {
            var rows = new List<TlRow> { new TlRow { label = "全体", @ref = "all" } };
            if (M == null) return rows;
            int sel = selectedBone();
            var bones = new OSet<int>(D.tracks.Where(kv => kv.Value.keys.Count > 0).Select(kv => kv.Key));
            if (sel >= 0) bones.Add(sel);
            int RootFirst(int i) => i == M.rootBone ? -1 : i;
            foreach (var i in bones.OrderBy(RootFirst)) rows.Add(new TlRow { label = M.names[i], @ref = "b" + i, bone = i, selected = i == sel });
            var shapes = new OSet<string>(D.shapes.Where(kv => kv.Value.keys.Count > 0).Select(kv => kv.Key));
            if (S.shapeSel != null) shapes.Add(S.shapeSel);
            foreach (var id in shapes.Where(v => M.shapeIndex.ContainsKey(v)).OrderBy(v => M.shapeIndex[v]))
                rows.Add(new TlRow { label = M.shapes[M.shapeIndex[id]].name, @ref = "s" + M.shapeIndex[id], shape = id, selected = id == S.shapeSel });
            return rows;
        }
        public double fx(double f) => TL.left + (f - TL.start) * TL.ppf;
        public double xf(double x) => (x - TL.left) / TL.ppf + TL.start;
        double tlHeadH() => TL.rulerH + TL.rowH;
        public double rowY(int r) => r == 0 ? TL.rulerH : tlHeadH() + (r - 1) * TL.rowH - TL.scrollY;
        public int rowAt(double y) => y < TL.rulerH ? -1 : y < tlHeadH() ? 0 : 1 + (int)Math.Floor((y - tlHeadH() + TL.scrollY) / TL.rowH);
        bool rowShown(int r, double h) => r == 0 || (rowY(r) + TL.rowH > tlHeadH() && rowY(r) < h);

        void tlFit()
        {
            double w = TL.width - TL.left - 24;
            TL.ppf = Math.Max(0.5, w / Math.Max(1, D.frameCount));
            TL.start = -0.5 * 8 / TL.ppf;
        }

        List<double> rowKeys(TlRow row)
        {
            if (row.@ref == "all") return allKeyFrames().Select(f => (double)f).ToList();
            return (trackOfRef(row.@ref)?.keys ?? new List<Key>()).Select(k => k.f).ToList();
        }

        /// <summary>その行が見える所まで縦に流す。</summary>
        public void tlReveal(string @ref)
        {
            int idx = tlRows().FindIndex(r => r.@ref == @ref);
            if (idx < 1) return;
            double area = TL.height - tlHeadH();
            double y = (idx - 1) * TL.rowH;
            if (y < TL.scrollY) TL.scrollY = y;
            else if (y + TL.rowH > TL.scrollY + area) TL.scrollY = y + TL.rowH - area;
        }

        static string KeyId(string r, double f) => $"{r}:{MtJson.Num(f)}";

        public void drawTimeline(ICanvas2D g)
        {
            double w = TL.width, h = TL.height;
            if (w <= 0 || h <= 0) return;
            if (TL.fit) tlFit();
            g.FillRect(0, 0, w, h, "#202226");
            TL.rows = tlRows();
            double headH = tlHeadH();
            TL.maxScroll = Math.Max(0, (TL.rows.Count - 1) * TL.rowH - (h - headH));
            TL.scrollY = clamp(TL.scrollY, 0, TL.maxScroll);

            int[] steps = { 1, 2, 5, 10, 20, 50, 100, 200, 500, 1000 };
            int step = steps.Cast<int?>().FirstOrDefault(s => s * TL.ppf >= 42) ?? 1000;
            int f0 = (int)Math.Max(0, Math.Floor(xf(TL.left))), f1 = (int)Math.Ceiling(xf(w));
            double drag = TL.drag?.type == "key" ? TL.drag.delta : 0;
            double endX = fx(D.frameCount), startX = fx(0);

            void DrawRow(TlRow row, int r)
            {
                double y = rowY(r);
                g.FillRect(TL.left, y, w - TL.left, TL.rowH, row.selected ? "#2a3442" : r == 0 ? "#2a2c31" : r % 2 == 1 ? "#23252a" : "#26282d");
                if (endX < w) g.FillRect(Math.Max(TL.left, endX), y, w - Math.Max(TL.left, endX), TL.rowH, "rgba(0,0,0,.3)");
                if (startX > TL.left) g.FillRect(TL.left, y, startX - TL.left, TL.rowH, "rgba(0,0,0,.3)");
                for (int f = f0 - (f0 % step); f <= f1; f += step)
                {
                    double x = MathU.Round(fx(f)) + 0.5;
                    if (x > TL.left) g.Line(x, y, x, y + TL.rowH, "#34373e");
                }
                g.PushClip(TL.left, y, w - TL.left, TL.rowH);
                // 「伝染」の効く範囲
                if (S.falloff)
                {
                    double a = MathU.Round(fx(S.frame - S.falloffR)) + 0.5, z = MathU.Round(fx(S.frame + S.falloffR)) + 0.5;
                    g.FillRect(a, y, z - a, TL.rowH, "rgba(255,170,60,.08)");
                    g.Line(a, y, a, y + TL.rowH, "rgba(255,170,60,.7)"); g.Line(z, y, z, y + TL.rowH, "rgba(255,170,60,.7)");
                    if (r == 0) g.Line(a, y + 0.5, z, y + 0.5, "rgba(255,170,60,.7)");
                    if (r == TL.rows.Count - 1) g.Line(a, y + TL.rowH - 0.5, z, y + TL.rowH - 0.5, "rgba(255,170,60,.7)");
                }
                foreach (var f in rowKeys(row))
                {
                    bool sel = TL.sel.Has(KeyId(row.@ref, f)) || (r > 0 && TL.sel.Has(KeyId("all", f)));
                    double x = fx(f + (sel ? drag : 0));
                    if (x < TL.left - 7 || x > w + 7) continue;
                    drawKeyShape(g, x, y + TL.rowH / 2, D.interp.TryGet((int)f, out int md) ? md : 0, sel, r == 0);
                }
                g.PopClip();
                // 名前の側
                g.FillRect(0, y, TL.left, TL.rowH, row.selected ? "#2b4666" : r == 0 ? "#2a2c31" : "#25272b");
                g.PushClip(0, y, TL.left - PLUS_W, TL.rowH);
                g.Text(row.label, 8, y + TL.rowH / 2 + 0.5, 11, r == 0 ? "#9aa0aa" : row.@ref[0] == 's' ? "#b9e0c0" : "#e8eaee");
                g.PopClip();
                // ＋: この行の今のフレームにキーを打つ
                double px = TL.left - PLUS_W / 2, py = y + TL.rowH / 2;
                string pc = TL.hoverPlus == r ? "#fff" : "#8a8f99";
                g.Line(px - 4.5, py, px + 4.5, py, pc, 1.5);
                g.Line(px, py - 4.5, px, py + 4.5, pc, 1.5);
            }

            g.PushClip(0, headH, w, h - headH);
            for (int r = 1; r < TL.rows.Count; r++) if (rowShown(r, h)) DrawRow(TL.rows[r], r);
            g.PopClip();
            DrawRow(TL.rows[0], 0);
            g.FillRect(0, headH - 1, w, 1, "#1b1c1f");

            // 範囲選択の枠
            if (TL.drag?.type == "box")
            {
                var b = TL.drag;
                double bx = Math.Max(TL.left, Math.Min(b.x0, b.x1)), by = Math.Max(TL.rulerH, Math.Min(b.y0, b.y1));
                double bw = Math.Max(b.x0, b.x1) - bx, bh = Math.Max(b.y0, b.y1) - by;
                g.FillRect(bx, by, bw, bh, "rgba(255,255,255,.07)");
                double rx = MathU.Round(bx) + 0.5, ry = MathU.Round(by) + 0.5, rw = MathU.Round(bw), rh = MathU.Round(bh);
                const string bc = "rgba(255,255,255,.75)";
                g.Line(rx, ry, rx + rw, ry, bc); g.Line(rx + rw, ry, rx + rw, ry + rh, bc); g.Line(rx + rw, ry + rh, rx, ry + rh, bc); g.Line(rx, ry + rh, rx, ry, bc);
            }

            // 目盛り
            g.FillRect(0, 0, w, TL.rulerH, "#2f3136");
            for (int f = f0; f <= f1; f++)
            {
                double x = MathU.Round(fx(f)) + 0.5;
                if (x < TL.left) continue;
                if (f % step == 0)
                {
                    g.Line(x, 12, x, TL.rulerH, "#5a5f69");
                    g.Text(f.ToString(), x + 3, 8, 10, "#b0b5bf");
                }
                else if (TL.ppf >= 5) g.Line(x, 17, x, TL.rulerH, "#454952");
            }
            // 終わりの印（つまんで長さを変える）
            if (endX >= TL.left && endX < w)
            {
                string ec = TL.drag?.type == "end" || TL.hoverEnd ? "#fff" : "#8a8f99";
                g.FillRect(MathU.Round(endX), 3, 2, TL.rulerH - 6, ec);
                g.FillRect(MathU.Round(endX), TL.rulerH - 11, END_W, 8, ec);
            }
            g.FillRect(0, 0, TL.left, TL.rulerH, "#2f3136");
            g.FillRect(TL.left - 1, 0, 1, h, "#1b1c1f"); g.FillRect(0, TL.rulerH - 1, w, 1, "#1b1c1f");

            // 今のフレーム
            double cx = MathU.Round(fx(S.frame)) + 0.5;
            if (cx >= TL.left)
            {
                g.Line(cx, TL.rulerH - 4, cx, h, "#ff8a3d", 1.5);
                g.Poly(new[] { cx - 6, 9, cx + 6, 9, cx + 6, 14, cx, TL.rulerH - 1, cx - 6, 14 }, "#ff8a3d", null);
            }
            // 縦の位置
            if (TL.maxScroll > 0)
            {
                double area = h - headH, bar = Math.Max(18, area * area / ((TL.rows.Count - 1) * TL.rowH));
                g.FillRect(w - 5, headH + (area - bar) * TL.scrollY / TL.maxScroll, 3, bar, "rgba(255,255,255,.25)");
            }
        }

        /// <summary>丸 = Auto、ひし形 = Linear、四角 = Constant。</summary>
        static void drawKeyShape(ICanvas2D g, double x, double y, int mode, bool sel, bool summary)
        {
            string fill = sel ? "#ff8a3d" : summary ? "#a88a3f" : "#e2b340", stroke = sel ? "#fff" : "#111";
            if (mode == 1) g.Poly(new[] { x, y - 6, x + 6, y, x, y + 6, x - 6, y }, fill, stroke);
            else if (mode == 2) g.Poly(new[] { x - 4.5, y - 4.5, x + 4.5, y - 4.5, x + 4.5, y + 4.5, x - 4.5, y + 4.5 }, fill, stroke);
            else g.Circle(x, y, 5, fill, stroke);
        }

        TlHitInfo tlHit(double x, double y)
        {
            int r = rowAt(y);
            if (r < 0 || r >= TL.rows.Count || x < TL.left - 6) return null;
            var row = TL.rows[r];
            TlHitInfo best = null;
            foreach (var f in rowKeys(row))
            {
                double d = Math.Abs(fx(f) - x);
                if (d <= 7 && (best == null || d < best.d)) best = new TlHitInfo { d = d, id = KeyId(row.@ref, f), f = f, row = row };
            }
            return best;
        }
        bool tlKeySelected(TlHitInfo hit) => TL.sel.Has(hit.id) || (hit.row.@ref != "all" && TL.sel.Has(KeyId("all", hit.f)));
        bool tlOnEnd(double x, double y) => y < TL.rulerH && x >= TL.left && x >= fx(D.frameCount) && x <= fx(D.frameCount) + END_W + 2;

        /// <summary>その行の今のフレームにキーを打つ。</summary>
        void keyRow(TlRow row)
        {
            if (M == null) return;
            if (row.@ref == "all") { keyAll(); return; }
            pushUndo();
            if (row.bone >= 0) keyBones(new List<int> { row.bone });
            else keyShapes(new List<string> { row.shape });
        }
        void selectRow(TlRow row)
        {
            if (row.bone >= 0) { if (S.tab == "shapes") setTab("bones"); select(new Sel { kind = "bone", i = row.bone }); }
            else if (row.shape != null) { if (S.tab != "shapes") setTab("shapes"); selectShape(row.shape); }
        }

        /// <summary>返り値: ポインターを掴むか（setPointerCapture）</summary>
        public bool tlPointerDown(int button, double x, double y, bool add)
        {
            if (M == null) return false;
            if (button == 1) { TL.drag = new TlDrag { type = "pan", x0 = x, y0 = y, s0 = TL.start, sy0 = TL.scrollY }; return true; }
            if (button != 0) return false;
            int r = rowAt(y);
            if (x < TL.left)
            {
                if (r >= 0 && r < TL.rows.Count) { if (x >= TL.left - PLUS_W) keyRow(TL.rows[r]); else selectRow(TL.rows[r]); }
                return false;
            }
            if (y < TL.rulerH)
            {
                if (tlOnEnd(x, y)) TL.drag = new TlDrag { type = "end", from = D.frameCount };
                else { TL.drag = new TlDrag { type = "scrub" }; if (S.playing) stopPlay(); goFrame(xf(x)); }
                requestRedraw?.Invoke();
                return true;
            }
            var hit = tlHit(x, y);
            if (hit != null)
            {
                bool single = false;
                if (add) { if (TL.sel.Has(hit.id)) TL.sel.Delete(hit.id); else TL.sel.Add(hit.id); }
                else if (!tlKeySelected(hit)) { TL.sel.Clear(); TL.sel.Add(hit.id); }
                else single = true;
                TL.drag = new TlDrag { type = "key", x0 = x, delta = 0, hit = hit, single = single, add = add };
            }
            else
            {
                TL.drag = new TlDrag { type = "box", x0 = x, y0 = y, x1 = x, y1 = y, @base = new OSet<string>(add ? TL.sel : Enumerable.Empty<string>()) };
                if (!add) TL.sel.Clear();
            }
            requestRedraw?.Invoke();
            return true;
        }

        /// <summary>返り値: カーソル（"ew-resize" / "pointer" / "default"）。ドラッグ中は null</summary>
        public string tlPointerMove(double x, double y)
        {
            var d = TL.drag;
            if (d == null)
            {
                int r = rowAt(y);
                int plus = x < TL.left && x >= TL.left - PLUS_W && r >= 0 && r < TL.rows.Count ? r : -1;
                bool end = tlOnEnd(x, y);
                if (plus != TL.hoverPlus || end != TL.hoverEnd) { TL.hoverPlus = plus; TL.hoverEnd = end; requestRedraw?.Invoke(); }
                return end ? "ew-resize" : x < TL.left && r >= 0 && r < TL.rows.Count ? "pointer" : "default";
            }
            if (d.type == "scrub") { int f = (int)clamp(MathU.Round(xf(x)), 0, D.frameCount); if (f != S.frame) goFrame(f); }
            else if (d.type == "end")
            {
                int n = (int)Math.Max(1, MathU.Round(xf(x - END_W / 2)));
                if (n != D.frameCount)
                {
                    if (!d.pushed) { pushUndo(); d.pushed = true; }
                    D.frameCount = n; docVer++; TL.fit = false; goFrame(Math.Min(S.frame, n));
                }
            }
            else if (d.type == "key") { d.delta = clampKeyDelta(expandSel(), MathU.Round((x - d.x0) / TL.ppf)); }
            else if (d.type == "pan") { TL.fit = false; TL.start = d.s0 - (x - d.x0) / TL.ppf; TL.scrollY = d.sy0 - (y - d.y0); }
            else if (d.type == "box")
            {
                d.x1 = x; d.y1 = y;
                TL.sel = new OSet<string>(d.@base);
                double xa = Math.Min(d.x0, d.x1), xb = Math.Max(d.x0, d.x1), ya = Math.Min(d.y0, d.y1), yb = Math.Max(d.y0, d.y1);
                if (xb - xa > 2 || yb - ya > 2)
                {
                    double h = TL.height;
                    for (int r = 0; r < TL.rows.Count; r++)
                    {
                        var row = TL.rows[r];
                        double cy = rowY(r) + TL.rowH / 2;
                        if (cy < ya || cy > yb || !rowShown(r, h) || (r > 0 && cy < tlHeadH())) continue;
                        foreach (var f in rowKeys(row)) { double kx = fx(f); if (kx >= xa - 3 && kx <= xb + 3) TL.sel.Add(KeyId(row.@ref, f)); }
                    }
                }
            }
            requestRedraw?.Invoke();
            return null;
        }

        public void tlEndDrag(bool cancel)
        {
            var d = TL.drag;
            TL.drag = null;
            if (d == null) return;
            if (d.type == "key" && !cancel)
            {
                if (d.delta != 0) moveKeys(d.delta);
                else
                {
                    if (d.single) { TL.sel.Clear(); TL.sel.Add(d.hit.id); }
                    if (!d.add) goFrame(d.hit.f);
                }
            }
            else if (d.type == "end" && d.pushed) { markDirty(); refreshAll?.Invoke(); }
            requestRedraw?.Invoke();
        }

        public void tlPointerLeave()
        {
            if (TL.hoverPlus != -1 || TL.hoverEnd) { TL.hoverPlus = -1; TL.hoverEnd = false; requestRedraw?.Invoke(); }
        }

        /// <summary>deltaY・deltaX はブラウザの px（1 段 100）。zoomKey = Ctrl / Cmd / Alt</summary>
        public void tlWheel(double x, double y, double deltaY, double deltaX, bool shift, bool zoomKey)
        {
            if (shift) { TL.fit = false; TL.start += (deltaY != 0 ? deltaY : deltaX) / TL.ppf * 0.5; }
            else if (zoomKey || y < TL.rulerH)
            {
                double ax = Math.Max(x, TL.left), f = xf(ax);
                TL.fit = false;
                TL.ppf = clamp(TL.ppf * (deltaY < 0 ? 1.2 : 1 / 1.2), 0.3, 80);
                TL.start = f - (ax - TL.left) / TL.ppf;
            }
            else TL.scrollY += Math.Sign(deltaY) * TL.rowH * 2;
            requestRedraw?.Invoke();
        }

        public void tlDblClick(double x, double y)
        {
            if (M == null) return;
            if (x < TL.left) return;
            if (y < TL.rulerH) { TL.fit = true; requestRedraw?.Invoke(); return; }
            int r = rowAt(y);
            if (r < 0 || r >= TL.rows.Count || tlHit(x, y) != null) return;
            goFrame(xf(x));
            keyRow(TL.rows[r]);
        }

        public List<MenuItem> tlContextMenu(double x, double y)
        {
            if (M == null) return null;
            if (x < TL.left || y < TL.rulerH) return null;
            var hit = tlHit(x, y);
            if (hit != null && !tlKeySelected(hit)) { TL.sel.Clear(); TL.sel.Add(hit.id); requestRedraw?.Invoke(); }
            var items = new List<MenuItem>();
            var paste = keyClip != null ? new List<MenuItem> { new MenuItem("貼り付け" + keyHint("paste"), pasteKeys) } : new List<MenuItem>();
            if (hit != null)
            {
                items.Add(new MenuItem("コピー" + keyHint("copy"), copyKeys));
                items.AddRange(paste);
                items.Add(null);
                for (int m = 0; m < MODE_NAMES.Length; m++) { int mm = m; items.Add(new MenuItem(MODE_NAMES[m], () => setInterp(mm))); }
                items.Add(null);
                items.Add(new MenuItem("削除" + keyHint("deleteKey"), deleteKeys));
            }
            else items.AddRange(paste);
            return items.Count > 0 ? items : null;
        }

        // ================================================================
        //  一覧（骨・シェイプ・表示）
        // ================================================================

        public readonly HashSet<int> collapsed = new HashSet<int>();
        public readonly HashSet<string> openMeshes = new HashSet<string>();
        public string filter = "";

        public void buildBoneList()
        {
            collapsed.Clear();
            for (int i = 0; i < M.bones.Count; i++) if (!M.humanSet.Contains(i) && M.children[i].Count > 0 && i != M.rootBone) collapsed.Add(i);
        }

        public void buildShapeList()
        {
            openMeshes.Clear();
            var byMesh = new OMap<string, List<Shape>>();
            foreach (var s in M.shapes) { if (!byMesh.Has(s.path)) byMesh.Set(s.path, new List<Shape>()); byMesh.Get(s.path).Add(s); }
            string biggest = null;
            foreach (var kv in byMesh) if (biggest == null || kv.Value.Count > byMesh.Get(biggest).Count) biggest = kv.Key;
            if (biggest != null) openMeshes.Add(biggest);
        }

        public void selectShape(string id)
        {
            S.shapeSel = id;
            if (M != null && M.shapeIndex.ContainsKey(id)) tlReveal("s" + M.shapeIndex[id]);
            requestRedraw?.Invoke();
        }

        public void setTab(string tab) { S.tab = tab; filter = ""; requestRedraw?.Invoke(); }

        string avatarKey() => avatarId ?? M.name;
        public void buildMeshList()
        {
            try
            {
                var hidden = new HashSet<string>((MtJson.Parse(loadPref?.Invoke("motiontool.hidden:" + avatarKey()) ?? "[]") as List<object> ?? new List<object>()).OfType<string>());
                foreach (var m in viewMeshes) if (hidden.Contains(m.label)) m.visible = false;
            }
            catch (Exception) { /* 覚えていなければ全部表示 */ }
        }
        public void setMeshesVisible(Func<ViewMesh, int, bool> fn)
        {
            if (M == null) return;
            for (int k = 0; k < viewMeshes.Count; k++) viewMeshes[k].visible = fn(viewMeshes[k], k);
            savePref?.Invoke("motiontool.hidden:" + avatarKey(), MtJson.Stringify(viewMeshes.Where(m => !m.visible).Select(m => (object)m.label).ToList()));
            requestRedraw?.Invoke();
        }
        public string meshTabLabel() { int n = viewMeshes.Count(m => !m.visible); return n > 0 ? $"表示({n}隠)" : "表示"; }

        /// <summary>3D 表示で右クリックした所のメッシュを隠すメニュー。</summary>
        List<MenuItem> meshMenu(double x, double y)
        {
            if (M == null) return null;
            int k = raycastMesh?.Invoke(x, y) ?? -1;
            var items = new List<MenuItem>();
            if (k >= 0)
            {
                items.Add(new MenuItem("隠す: " + viewMeshes[k].label, () => setMeshesVisible((m, kk) => kk == k ? false : m.visible)));
                items.Add(new MenuItem("これ以外を隠す", () => setMeshesVisible((m, kk) => kk == k)));
            }
            if (viewMeshes.Any(m => !m.visible)) items.Add(new MenuItem("全部表示", () => setMeshesVisible((m, kk) => true)));
            return items.Count > 0 ? items : null;
        }

        public string unkeyedText() { int n = S.edited.Count + S.shapeEdited.Count; return n > 0 ? $"キー無しの変更{n}" : ""; }

        // ================================================================
        //  再生
        // ================================================================

        public void startPlay()
        {
            if (M == null) return;
            S.playing = true;
            S.playT = S.frame;
            gizmo.Detach();
            requestRedraw?.Invoke();
        }
        public void stopPlay()
        {
            S.playing = false;
            goFrame(Math.Floor(S.playT));
            attachGizmo();
            requestRedraw?.Invoke();
        }

        /// <summary>ループ（tick）の、描く前まで。dt は秒</summary>
        public void tick(double dt)
        {
            dt = Math.Min(0.1, dt);
            if (S.playing && M != null)
            {
                S.playT += dt * D.fps;
                if (S.playT > D.frameCount)
                {
                    if (D.loop) S.playT %= D.frameCount;
                    else { S.playT = D.frameCount; stopPlay(); }
                }
            }
            if (S.playing && M != null)
            {
                poseAt(S.playT, true);
                syncLimbs();
                int f = (int)Math.Floor(S.playT);
                if (f != S.frame) S.frame = f;
            }
            scene.UpdateMatrixWorld();
            gizmo.UpdateMatrixWorld();
            if (M != null) updateMarkers();
            // 描くのは Unity の見た目に直したポーズ。ページは scene.matrixWorldAutoUpdate = false なので、ギズモは直す前の値のまま。カメラだけ render の中で更新される
            unityViewSaved = M != null && S.unityView ? applyUnityView() : null;
            camera.UpdateMatrixWorld();
        }
        List<(int i, Q q, V3 p)> unityViewSaved;
        /// <summary>描いた後（restoreUnityView）。描くときに Unity の見た目のポーズが要るので、tick と分けてある</summary>
        public void afterRender() { restoreUnityView(unityViewSaved); unityViewSaved = null; }

        // ================================================================
        //  ボタン
        // ================================================================

        public void setMode(string mode) { S.mode = mode; attachGizmo(); requestRedraw?.Invoke(); }
        public void toggleSpace() { S.space = S.space == "local" ? "world" : "local"; gizmo.SetSpace(S.space); requestRedraw?.Invoke(); }
        public void toggleIK()
        {
            S.ik = !S.ik;
            if (!S.ik) leaveHiddenIk();
            syncLimbs();
            requestRedraw?.Invoke();
        }
        /// <summary>選んでいる IK がしまわれた（か IK を切った）ら、その骨を選ぶ</summary>
        void leaveHiddenIk()
        {
            string k = ikKeyOfSel();
            if (k == null || ikShown(k)) return;
            select(new Sel { kind = "bone", i = S.sel.kind == "look" ? M.H("Head").Value : S.sel.kind == "head" ? headIkBone().Value : S.sel.kind == "hips" ? M.hips : M.limbs[S.sel.limb].c });
        }
        /// <summary>このモデルにある IK の種類か</summary>
        public bool ikExists(string k)
        {
            if (M == null) return true;
            return k == "Head" ? hasHeadIK() : k == "Hips" ? hasHipsIK() : k == "Look" ? M.H("Head") != null : M.limbs.Any(L => L.key == k);
        }
        public void togglePin() { S.pinOn = !S.pinOn; savePref?.Invoke("mt.pinOn", S.pinOn ? "1" : "0"); requestRedraw?.Invoke(); }
        public void setIkOpt(string k, string what, bool v)
        {
            if (what == "show") S.ikOpt[k].show = v; else S.ikOpt[k].pin = v;
            saveIkOpt();
            if (M != null && what == "show") { leaveHiddenIk(); syncLimbs(); }
            requestRedraw?.Invoke();
        }
        public void setAllIk(string what, bool v)
        {
            foreach (var k in IK_KINDS) { if (what == "show") S.ikOpt[k[0]].show = v; else S.ikOpt[k[0]].pin = v; }
            setIkOpt("Head", what, v);
        }
        public void toggleAuto() { S.autoKey = !S.autoKey; requestRedraw?.Invoke(); }
        public void toggleBones()
        {
            bool human = M == null || M.humanSet.Count >= 10;
            S.boneView = S.boneView == "human" ? "all" : S.boneView == "all" ? "none" : human ? "human" : "all";
            updateOnion?.Invoke();
            requestRedraw?.Invoke();
        }
        public void toggleLimits() { S.limits = !S.limits; savePref?.Invoke("mt.limits", S.limits ? "1" : "0"); requestRedraw?.Invoke(); }

        public string boneViewLabel() => "骨: " + (S.boneView == "human" ? "人型" : S.boneView == "all" ? "すべて" : "なし");

        /// <summary>ウィンドウが確認を出す（confirm）</summary>
        public Func<string, bool> confirm;

        public void newDoc()
        {
            if (hasKeys() && !(confirm?.Invoke("キーを全部消して最初からにしますか？（取り消しで戻せます）") ?? true)) return;
            pushUndo();
            D.tracks.Clear();
            D.shapes.Clear();
            D.interp.Clear();
            D.name = "NewMotion";
            D.fps = 30; D.frameCount = 60; D.loop = true; D.breath = Doc.NewBreath(); D.natural = natDefaults();
            docVer++;
            unityPath = null;
            S.dirty = false;
            TL.sel.Clear();
            TL.fit = true;
            goFrame(0);
            onDirty?.Invoke();
            refreshAll?.Invoke();
            setStatus("新規にしました");
        }

        /// <summary>保存先の .anim（まだ無ければ null）と、候補のフォルダ（S.unity）</summary>
        public string unityPath, unityDir = "Assets";

        public void setFrames(double v)
        {
            pushUndo();
            D.frameCount = (int)Math.Max(1, MathU.Round(double.IsNaN(v) || v == 0 ? 1 : v));
            docVer++; markDirty(); TL.fit = true; goFrame(Math.Min(S.frame, D.frameCount));
        }
        public void setFps(double v) { pushUndo(); D.fps = clamp(double.IsNaN(v) || v == 0 ? 30 : v, 1, 240); markDirty(); refreshAll?.Invoke(); }
        public void setLoop(bool v) { pushUndo(); D.loop = v; docVer++; markDirty(); goFrame(S.frame); }

        // ================================================================
        //  キーの割り当て
        // ================================================================

        public string keyHint(string id) => CFG.keys.TryGetValue(id, out var k) && !string.IsNullOrEmpty(k) ? $" ({Settings.comboLabel(k)})" : "";

        public void resetPose()
        {
            if (M == null) return;
            pushUndo();
            var before = savePose();
            int sel = selectedBone();
            if (sel >= 0 && S.sel.kind == "bone") { M.bones[sel].quaternion.Copy(M.restQ[sel]); M.bones[sel].position.Copy(M.restP[sel]); M.root.UpdateMatrixWorld(true); }
            else applyRest();
            afterPoseOp(before);
        }

        // ---------- 呼吸の画面（refreshBreathUI は窓が毎回読む） ----------
        public string breathNote() { var c = breathCycle(); return D.loop ? $"ループで{c.count}回" : ""; }
        public void changeBreath(Action fn)
        {
            fn();
            docVer++;
            markDirty();
            requestRedraw?.Invoke();
        }
        public void setBreathOn(bool on) => changeBreath(() => D.breath["on"] = on);
        public void setBreathPeriod(double v) => changeBreath(() => D.breath["period"] = clamp(double.IsNaN(v) || v == 0 ? 4 : v, 0.5, 60));
        public void setBreathAmp(double v) => changeBreath(() => D.breath["amp"] = clamp(double.IsNaN(v) ? 0 : v, 0, 500));

        public void toggleFalloff() { S.falloff = !S.falloff; requestRedraw?.Invoke(); }
        public void setFalloffR(double v) { double r = Math.Round(v); S.falloffR = Math.Max(1, double.IsNaN(r) || r == 0 ? 10 : r); requestRedraw?.Invoke(); }
        public void toggleOnion() { S.onion = !S.onion; updateOnion?.Invoke(); requestRedraw?.Invoke(); }
        public void toggleSym() { S.sym = !S.sym; requestRedraw?.Invoke(); }

        public Dictionary<string, Action> RUN()
        {
            return new Dictionary<string, Action>
            {
                ["move"] = () => setMode("translate"), ["rotate"] = () => setMode("rotate"), ["space"] = toggleSpace,
                ["key"] = keySelected, ["keyAll"] = keyAll, ["deleteKey"] = deleteKeys,
                ["prevFrame"] = () => goFrame(S.frame - 1), ["nextFrame"] = () => goFrame(S.frame + 1), ["prevKey"] = () => jumpKey(-1), ["nextKey"] = () => jumpKey(1),
                ["play"] = () => { if (S.playing) stopPlay(); else startPlay(); }, ["focus"] = focusSelected,
                ["deselect"] = () => { if (contactPick != null) { contactPick = null; attachGizmo(); setStatus("くっつけるのをやめました"); return; } TL.sel.Clear(); select(null); },
                ["undo"] = undo, ["redo"] = redo,
                ["copy"] = () => { if (TL.sel.Count > 0) copyKeys(); else copyPose(); }, ["paste"] = () => { if (lastCopy == "keys") pasteKeys(); else pastePose(false); }, ["pasteMirror"] = () => pastePose(true),
                ["save"] = () => onSave?.Invoke(false), ["saveAs"] = () => onSave?.Invoke(true), ["saveProj"] = () => onSaveProject?.Invoke(), ["openProj"] = () => onOpenProject?.Invoke(), ["newDoc"] = newDoc,
                ["ik"] = toggleIK, ["pin"] = togglePin, ["falloff"] = toggleFalloff, ["autoKey"] = toggleAuto,
                ["onion"] = toggleOnion, ["boneView"] = toggleBones,
                ["mirrorAll"] = () => mirrorPose("all"), ["mirrorSel"] = () => mirrorPose("sel"),
                ["swapActor"] = switchActor,
            };
        }
    }

    /// <summary>マウスとキーの割り当て（ページの CFG）。設定の画面は手順 3。今は初期の割り当て</summary>
    public sealed class Settings
    {
        public sealed class MB { public int button; public bool alt, shift, ctrl; public MB(int b, bool a = false, bool s = false, bool c = false) { button = b; alt = a; shift = s; ctrl = c; } }

        public static readonly string[][] ACTIONS =
        {
            new[] { "move", "移動", "KeyW" }, new[] { "rotate", "回転", "KeyE" }, new[] { "space", "ローカル / ワールド", "KeyX" },
            new[] { "key", "キー", "KeyK" }, new[] { "keyAll", "全身キー", "Shift+KeyK" }, new[] { "deleteKey", "キーを消す", "Delete" },
            new[] { "prevFrame", "前のフレーム", "Comma" }, new[] { "nextFrame", "次のフレーム", "Period" },
            new[] { "prevKey", "前のキー", "Shift+Comma" }, new[] { "nextKey", "次のキー", "Shift+Period" },
            new[] { "play", "再生 / 停止", "Space" }, new[] { "focus", "選んだ骨に寄る", "KeyF" }, new[] { "deselect", "選択を外す", "Escape" },
            new[] { "undo", "取り消し", "Ctrl+KeyZ" }, new[] { "redo", "やり直し", "Ctrl+KeyY" },
            new[] { "copy", "コピー", "Ctrl+KeyC" }, new[] { "paste", "貼り付け", "Ctrl+KeyV" }, new[] { "pasteMirror", "反転して貼り付け", "Ctrl+Shift+KeyV" },
            new[] { "save", ".anim保存", "Ctrl+KeyS" }, new[] { "saveAs", ".anim別名保存", "Ctrl+Shift+KeyS" },
            new[] { "saveProj", "プロジェクト保存", "Ctrl+Alt+KeyS" }, new[] { "openProj", "開く", "Ctrl+KeyO" }, new[] { "newDoc", "新規", "" },
            new[] { "ik", "IKの入 / 切", "" }, new[] { "pin", "固定の入 / 切", "" }, new[] { "falloff", "伝染の入 / 切", "" }, new[] { "autoKey", "自動キーの入 / 切", "" },
            new[] { "onion", "オニオンの入 / 切", "" }, new[] { "boneView", "骨の表示を切り替え", "" },
            new[] { "mirrorAll", "全身を反転", "" }, new[] { "mirrorSel", "選んだ骨を反対側へ", "" },
            new[] { "swapActor", "動かすアバターを入れ替え（相手役）", "KeyQ" },
        };
        public static readonly HashSet<string> WHILE_TYPING = new HashSet<string> { "save", "saveAs", "saveProj", "openProj" };
        public static readonly string[] MOUSE_ACTIONS = { "orbit", "pan", "zoom" };
        public static readonly (string name, Dictionary<string, MB> m)[] MOUSE_PRESETS =
        {
            ("右ドラッグで回す", new Dictionary<string, MB> { ["orbit"] = new MB(2), ["pan"] = new MB(1), ["zoom"] = null }),
            ("Unity風", new Dictionary<string, MB> { ["orbit"] = new MB(0, true), ["pan"] = new MB(1), ["zoom"] = new MB(2, true) }),
            ("Blender風", new Dictionary<string, MB> { ["orbit"] = new MB(1), ["pan"] = new MB(1, false, true), ["zoom"] = new MB(1, false, false, true) }),
            ("左ドラッグで回す", new Dictionary<string, MB> { ["orbit"] = new MB(0), ["pan"] = new MB(2), ["zoom"] = null }),
        };

        public Dictionary<string, MB> mouse;
        public Dictionary<string, string> keys;
        public bool savePicker;
        public static Settings Defaults()
        {
            var s = new Settings { mouse = new Dictionary<string, MB>(), keys = new Dictionary<string, string>() };
            foreach (var kv in MOUSE_PRESETS[0].m) s.mouse[kv.Key] = kv.Value == null ? null : new MB(kv.Value.button, kv.Value.alt, kv.Value.shift, kv.Value.ctrl);
            foreach (var a in ACTIONS) s.keys[a[0]] = a[2];
            return s;
        }

        static readonly Dictionary<string, string> CODE_LABEL = new Dictionary<string, string>
        {
            ["Comma"] = ",", ["Period"] = ".", ["Slash"] = "/", ["Semicolon"] = ";", ["Quote"] = "'", ["BracketLeft"] = "[", ["BracketRight"] = "]", ["Backslash"] = "\\", ["Minus"] = "-", ["Equal"] = "=", ["Backquote"] = "`",
            ["ArrowLeft"] = "←", ["ArrowRight"] = "→", ["ArrowUp"] = "↑", ["ArrowDown"] = "↓", ["Escape"] = "Esc",
        };
        public static string comboLabel(string combo)
        {
            if (string.IsNullOrEmpty(combo)) return "なし";
            return string.Join("+", combo.Split('+').Select(p => CODE_LABEL.TryGetValue(p, out var l) ? l : System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(p, "^Key", ""), "^Digit", ""), "^Numpad", "テンキー ")));
        }
        /// <summary>keyToAction（同じキーなら後の操作）</summary>
        public string actionOf(string combo) { string r = null; foreach (var a in ACTIONS) if (keys.TryGetValue(a[0], out var k) && !string.IsNullOrEmpty(k) && k == combo) r = a[0]; return r; }
    }
}
