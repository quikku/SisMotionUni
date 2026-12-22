using System;
using System.Collections.Generic;
using System.Linq;

namespace MotionTool.Native
{
    /// <summary>くっつける物: IK の手先・足先（limb）か、腰・ルート（bone）</summary>
    public sealed class ContactWhat { public int? limb, bone; }

    /// <summary>
    /// 相手役（2 人目のアバター）。置き場所を決めて、同じタイムラインで一緒に再生する。「⇄」で動かすほうを入れ替える。
    /// 動かしているほうは今までどおり M・D（と S の一部）。もう 1 体は P に置き、使うときだけ入れ替える（asPair）
    /// </summary>
    public partial class MtPage
    {
        public sealed class Place { public double x, y, z, yaw; public Place Clone() => new Place { x = x, y = y, z = z, yaw = yaw }; }
        /// <summary>相手役の読み込み元（ウィンドウが中身を決める。kind: same / unity / file）</summary>
        public sealed class PairSrc { public string kind = "file"; public string avatar; public object user; }
        /// <summary>もう 1 体の、アバターごとの状態（S と入れ替える分と、取り消しの履歴）</summary>
        public sealed class PairSt
        {
            public Sel sel; public OSet<int> edited = new OSet<int>(); public OSet<string> shapeEdited = new OSet<string>(); public string shapeSel; public string boneView;
            public string avatarId; public PairSrc src; public string unityPath; public List<ViewMesh> viewMeshes = new List<ViewMesh>();
            public List<Snapshot> undo = new List<Snapshot>(), redo = new List<Snapshot>();
        }
        public sealed class PairState
        {
            public Model M; public Doc D; public PairSt st;
            public bool show = true, ghost = false, @lock = true;
            public Place place = new Place();
            public MtNode wrap = MtNode.Group();
            public JObj pending;
            public bool restoring;
        }
        public readonly PairState P = new PairState();
        public sealed class Contact { public ContactWhat what; public int bone; public M4 off; public double from, to, step = 1; public bool rot = true, look; public Model model, me; }
        public Contact contact;
        /// <summary>2 体目を動かしている</summary>
        public bool second;
        public ContactWhat contactPick;
        /// <summary>この体（ページの外で読む）の読み込み元。同じアバターを相手役にするのに使う</summary>
        public PairSrc modelSrc;
        bool pairWrapAdded;

        public static Doc newDocData() => new Doc();

        /// <summary>fn のあいだだけ、M・D を相手役のものにする。相手役は置き場所を原点に戻して計算する</summary>
        public T asPair<T>(Func<T> fn)
        {
            var keepM = M; var keepD = D; var keepView = S.boneView;
            M = P.M; D = P.D;
            P.wrap.position.Set(0, 0, 0);
            P.wrap.quaternion.Identity();
            P.wrap.UpdateMatrixWorld(true);
            try { return fn(); }
            finally { P.M = M; P.D = D; M = keepM; D = keepD; S.boneView = keepView; placePair(); }
        }
        public void asPair(Action fn) => asPair(() => { fn(); return 0; });

        public static M4 placeMatrix(Place pl) => new M4().Compose(new V3(pl.x, pl.y, pl.z), new Q().SetFromAxisAngle(new V3(0, 1, 0), pl.yaw * Math.PI / 180), new V3(1, 1, 1));
        public static Place placeOf(M4 m)
        {
            V3 p = new V3(), sc = new V3(); var q = new Q();
            m.Decompose(p, q, sc);
            var f = new V3(0, 0, 1).ApplyQuaternion(q);
            double r3(double v) => jsRound(v * 1000) / 1000;
            return new Place { x = r3(p.x), y = r3(p.y), z = r3(p.z), yaw = jsRound(Math.Atan2(f.x, f.z) * 180 / Math.PI * 10) / 10 };
        }
        /// <summary>Math.round（.5 は大きいほうへ）</summary>
        static double jsRound(double v) => Math.Floor(v + 0.5);
        /// <summary>もう 1 体を、動かしているほうから見た置き場所</summary>
        public Place otherPlace() => second ? placeOf(placeMatrix(P.place).Invert()) : P.place.Clone();
        public void setOtherPlace(Place pl) { P.place = second ? placeOf(placeMatrix(pl).Invert()) : pl.Clone(); }

        public void placePair()
        {
            if (!pairWrapAdded) { scene.Add(P.wrap); pairWrapAdded = true; }
            var m = placeMatrix(P.place);
            if (second) m.Invert();
            m.Decompose(P.wrap.position, P.wrap.quaternion, P.wrap.scale);
            P.wrap.visible = P.show;
            P.wrap.UpdateMatrixWorld(true);
        }
        /// <summary>今の 1 体目の場所 → 描く場所（1 体目の場所）。2 体目を動かしているときは、置き場所の分</summary>
        public M4 toFirst() => second && P.M != null ? placeMatrix(P.place) : new M4();

        /// <summary>今のフレーム → 相手役のフレーム。時刻でそろえる</summary>
        public double pairFrame(double f)
        {
            double t = f / D.fps * P.D.fps; int n = P.D.frameCount;
            return P.D.loop ? ((t % n) + n) % n : clamp(t, 0, n);
        }
        /// <summary>描くたびに、相手役を今のフレームのポーズにする。戻り値は Unity の見た目に寄せる前の姿（描いた後に戻す）</summary>
        public List<(int i, Q q, V3 p)> updatePair()
        {
            if (P.M == null || !P.show) return null;
            double f = pairFrame(S.playing ? S.playT : S.frame);
            return asPair(() =>
            {
                poseAt(f, S.playing);
                return S.unityView ? applyUnityView() : null;
            });
        }
        public void afterPairRender(List<(int i, Q q, V3 p)> saved)
        {
            if (saved == null || P.M == null) return;
            asPair(() => restoreUnityView(saved));
        }

        /// <summary>相手役を入れる（FBX はウィンドウが読む）</summary>
        public bool loadPair(FbxScene.Result r, string name, JObj info, byte[] fbx, JObj body, PairSrc src)
        {
            if (M == null) return false;
            removePair(false);
            P.D = newDocData();
            string keepStatus = status; bool keepErr = statusErr;
            asPair(() =>
            {
                var fileRest = prepareGroup(r.group, fbx, body);
                setModel(r.group, name, info, r.meshes, P.wrap);
                if (M != null && fileRest != null)
                    M.fileRest = M.names.Select((n, i) => fileRest.TryGetValue(n, out var v) ? v : (M.restWP[i], M.restWQ[i])).ToArray();
                applyBodyShapes(body, true);
            });
            status = keepStatus; statusErr = keepErr;
            if (P.M == null) return false;
            P.st = new PairSt { boneView = P.M.humanSet.Count >= 10 ? "human" : "all", avatarId = src?.avatar, src = src };
            P.show = true;
            setOtherPlace(new Place());
            pairChanged();
            setStatus($"相手役: {name}");
            if (P.pending != null && P.pending.Str("model") == name) applyPairData(P.pending);
            return true;
        }
        /// <summary>相手役のメッシュの一覧（ウィンドウが複製を作った後に入れる）</summary>
        public void setPairMeshes(List<ViewMesh> list)
        {
            if (P.st == null) return;
            P.st.viewMeshes = list;
            var keep = viewMeshes; var keepId = avatarId;
            viewMeshes = list; avatarId = P.st.avatarId;
            try { asPair(() => buildMeshList()); }
            finally { viewMeshes = keep; avatarId = keepId; }
        }
        /// <summary>相手役を消したとき（ウィンドウが複製を消す）</summary>
        public Action<bool> onPairRemoved;

        /// <summary>もう 1 体を消す。2 体目を動かしていたときは、残ったほうが 1 体目になる</summary>
        public void removePair(bool clearPending = true)
        {
            if (clearPending) P.pending = null;
            if (P.M == null) return;
            foreach (var L in P.M.limbs) { scene.Remove(L.target); scene.Remove(L.pole); }
            P.wrap.Remove(P.M.root);
            P.M = null; P.D = null; P.st = null;
            bool wasSecond = second;
            second = false;
            onPairRemoved?.Invoke(wasSecond);
            pairChanged();
        }

        /// <summary>今のアバターの正面に、こちらを向けて置く。腰どうしの間は、背の高いほうの 1/4 くらい</summary>
        public void facePair()
        {
            if (M == null || P.M == null) return;
            var up = new V3(0, 1, 0);
            var fwd = modelForward();
            var pf = asPair(() => modelForward());
            double yaw = Math.Atan2(-fwd.x, -fwd.z) - Math.Atan2(pf.x, pf.z);
            var want = M.restWP[M.hips].Clone().AddScaledVector(fwd, 0.25 * Math.Max(M.size, P.M.size));
            var hips = P.M.restWP[P.M.hips].Clone().ApplyAxisAngle(up, yaw);
            setOtherPlace(placeOf(new M4().Compose(new V3(want.x - hips.x, 0, want.z - hips.z), new Q().SetFromAxisAngle(up, yaw), new V3(1, 1, 1))));
            pairChanged();
        }

        /// <summary>相手役の動きを、docData() の形の物から入れる。戻り値は使えなかった骨とシェイプの数</summary>
        public int setPairMotion(JObj obj, string name)
        {
            var rr = asPair(() => readProject(obj));
            P.D = rr.doc;
            if (!string.IsNullOrEmpty(name)) P.D.name = name;
            P.st.undo.Clear(); P.st.redo.Clear();
            pairChanged();
            return rr.missing;
        }

        public void applyPairData(JObj pd)
        {
            bool restoring = P.restoring;
            P.restoring = true;
            P.pending = null;
            var motion = pd.Obj("motion");
            if (motion != null) setPairMotion(motion, MtJson.Truthy(motion["name"]) ? motion.Str("name") : pd.Str("motionName") ?? "");
            P.show = !(pd["show"] is bool sh && !sh);
            P.ghost = MtJson.Truthy(pd["ghost"]);
            P.@lock = !(pd["lock"] is bool lk && !lk);
            var pl = pd.Obj("place");
            P.place = new Place { x = pl?.Num("x", 0) ?? 0, y = pl?.Num("y", 0) ?? 0, z = pl?.Num("z", 0) ?? 0, yaw = pl?.Num("yaw", 0) ?? 0 };
            pairChanged();
            if (pd.Num("active", 0) == 1 && !second) switchActor();
            P.restoring = restoring;
        }

        /// <summary>プロジェクトを開いたとき。同じアバターならすぐ作り直す。ほかは読み込み元をウィンドウに頼む</summary>
        public Action<JObj> requestPairLoad;
        public void restorePair(JObj pd)
        {
            if (P.M != null && P.M.name == pd.Str("model")) { applyPairData(pd); return; }
            P.pending = pd;
            if (!EXPERIMENTAL) return;
            requestPairLoad?.Invoke(pd);
        }

        static void swapLists<T>(List<T> a, List<T> b) { var t = a.ToList(); a.Clear(); a.AddRange(b); b.Clear(); b.AddRange(t); }

        /// <summary>動かすほうを入れ替える。もう 1 体が原点に来るので、カメラも同じだけ動かして見た目をそのままにする</summary>
        public void switchActor()
        {
            if (saving) return;
            if (M == null || P.M == null) return;
            if (S.playing) stopPlay();
            gizmo.Detach();
            TL.sel.Clear();
            contactPick = null;
            var toNew = P.wrap.matrix.Clone().Invert();
            (M, P.M) = (P.M, M);
            (D, P.D) = (P.D, D);
            (S.sel, P.st.sel) = (P.st.sel, S.sel);
            (S.edited, P.st.edited) = (P.st.edited, S.edited);
            (S.shapeEdited, P.st.shapeEdited) = (P.st.shapeEdited, S.shapeEdited);
            (S.shapeSel, P.st.shapeSel) = (P.st.shapeSel, S.shapeSel);
            (S.boneView, P.st.boneView) = (P.st.boneView, S.boneView);
            (avatarId, P.st.avatarId) = (P.st.avatarId, avatarId);
            (modelSrc, P.st.src) = (P.st.src, modelSrc);
            (unityPath, P.st.unityPath) = (P.st.unityPath, unityPath);
            (viewMeshes, P.st.viewMeshes) = (P.st.viewMeshes, viewMeshes);
            swapLists(undoStack, P.st.undo);
            swapLists(redoStack, P.st.redo);
            (ownWrap, P.wrap) = (P.wrap, ownWrap);
            second = !second;
            ownWrap.position.Set(0, 0, 0);
            ownWrap.quaternion.Identity();
            ownWrap.UpdateMatrixWorld(true);
            placePair();
            camera.position.ApplyMatrix4(toNew);
            orbit.target.ApplyMatrix4(toNew);
            orbit.Update();
            docVer++;
            buildBoneList();
            buildShapeList();
            TL.fit = true;
            goFrame(S.frame);
            attachGizmo();
            refreshAll?.Invoke();
            onActorSwitched?.Invoke();
            setStatus($"{(second ? "2体目" : "1体目")}を動かす: {M.name}  {D.name}");
        }
        public Action onActorSwitched;
        public bool saving;

        public void pairChanged()
        {
            placePair();
            if (contact != null && !(contact.me == M && contact.model == P.M)) contact = null;
            requestRedraw?.Invoke();
            if (M == null) return;
            if (!P.restoring) markDirty();
        }

        public string pairName() => P.M != null
            ? $"相手役（{(second ? "1体目" : "2体目")}）: {P.M.name}　動き: {P.D.name}（{P.D.frameCount}F・{MtJson.Num(P.D.fps)}fps{(P.D.loop ? "・ループ" : "")}）"
            : P.pending != null ? $"相手役なし（{P.pending.Str("model")} を選ぶと、保存してあった置き場所と動きが戻ります）" : "相手役なし";
        /// <summary>Unity は X が逆。1 体目を原点・回転 0 に置いたときの 2 体目</summary>
        public string pairUnityText()
        {
            if (P.M == null) return "";
            var u = P.place;
            double n(double v) => jsRound(v * 1000) / 1000 + 0;
            double uy = ((-u.yaw % 360) + 540) % 360 - 180;
            if (double.IsNaN(uy) || uy == 0) uy = 0;
            return $"Unityでは: 1体目を原点・回転0に置き、2体目を 位置 ({MtJson.Num(n(-u.x))}, {MtJson.Num(n(u.y))}, {MtJson.Num(n(u.z))})・回転Y {MtJson.Num(n(uy == -180 ? 180 : uy))}° に置く";
        }
        public void setPairPlaceValue(string k, double v)
        {
            if (P.M == null || double.IsNaN(v) || double.IsInfinity(v)) return;
            var pl = otherPlace();
            if (k == "x") pl.x = v; else if (k == "y") pl.y = v; else if (k == "z") pl.z = v; else pl.yaw = v;
            setOtherPlace(pl);
            pairChanged();
        }
        public void copyToPair()
        {
            if (P.M == null) return;
            int missing = setPairMotion(docData(), $"{D.name}の写し");
            setStatus("今の動きを相手役に写しました" + (missing > 0 ? $"  相手のモデルに無い骨・シェイプ {missing}個" : ""));
        }
        public void pairStill() { if (P.M != null) { P.D = newDocData(); P.st.undo.Clear(); P.st.redo.Clear(); pairChanged(); } }
        public void setPairLock(bool v) { P.@lock = v; if (P.@lock && contactPick != null) { contactPick = null; attachGizmo(); } pairChanged(); }

        /// <summary>保存する中身。2 体いるときは、1 体目を今までどおりの形で、2 体目を pair に入れる</summary>
        public JObj projectData()
        {
            var mine = docData();
            if (P.M == null && P.pending == null) return mine;
            if (P.M == null) { mine["pair"] = P.pending; return mine; }
            var other = asPair(() => docData());
            var (first, sec) = second ? (other, mine) : (mine, other);
            sec.Remove("frame");
            var st = second ? new PairSt { src = modelSrc } : P.st;
            var o = new JObj();
            foreach (var kv in first) o[kv.Key] = kv.Value;
            o["frame"] = (double)S.frame;
            var pd = new JObj();
            pd["src"] = st.src?.kind ?? "file";
            if (st.src?.avatar != null) pd["avatar"] = st.src.avatar;
            pd["model"] = sec["model"]; pd["show"] = P.show; pd["ghost"] = P.ghost; pd["lock"] = P.@lock;
            var pl = new JObj(); pl["x"] = P.place.x; pl["y"] = P.place.y; pl["z"] = P.place.z; pl["yaw"] = P.place.yaw;
            pd["place"] = pl; pd["active"] = second ? 1.0 : 0.0; pd["motion"] = sec;
            o["pair"] = pd;
            return o;
        }

        // ---------- くっつける: 手先・足先を、相手の骨に付けたままキーを打つ ----------

        /// <summary>相手役のキーの時刻を、今のアバターのフレームにした物</summary>
        public List<double> pairKeyTicks()
        {
            if (P.M == null || P.D == null || M == null) return new List<double>();
            var keys = asPair(() => allKeyFrames());
            double k = D.fps / P.D.fps, n = P.D.frameCount * k;
            var o = new List<double>();
            for (int lap = 0; lap * n <= D.frameCount + 1e-9; lap++)
            {
                foreach (var f in keys) { double t = lap * n + f * k; if (t <= D.frameCount + 1e-9) o.Add(t); }
                if (!P.D.loop || n <= 0) break;
            }
            return o.Distinct().ToList();
        }

        /// <summary>相手役の骨 i の、フレーム f での行列（今動かしているほうのワールド）</summary>
        public M4 pairBoneWorld(int i, double f)
        {
            var m = asPair(() =>
            {
                poseAt(pairFrame(f), true);
                if (S.unityView) applyUnityView();
                return M.bones[i].matrixWorld.Clone();
            });
            return P.wrap.matrix.Clone().Multiply(m);
        }
        public V3 pairEyeWorld(double f)
        {
            var v = asPair(() =>
            {
                poseAt(pairFrame(f), true);
                if (S.unityView) applyUnityView();
                return M.H("Head") != null ? eyePos() : null;
            });
            return v?.ApplyMatrix4(P.wrap.matrix);
        }

        string whatLabel(ContactWhat w) => w.limb != null ? M.limbs[w.limb.Value].label : M.names[w.bone.Value];
        int whatBone(ContactWhat w) => w.limb != null ? M.limbs[w.limb.Value].c : w.bone.Value;

        public void startContactPick()
        {
            if (M == null || P.M == null) return;
            var sel = S.sel;
            ContactWhat what = sel?.kind == "ik" || sel?.kind == "pole" ? new ContactWhat { limb = sel.limb } : sel?.kind == "hips" ? new ContactWhat { bone = M.hips } : sel?.kind == "bone" && hasPos(sel.i) ? new ContactWhat { bone = sel.i } : null;
            if (what == null) { setStatus("先に、IKの手先・足先か、腰（ルート）を選んでください", true); return; }
            if (P.@lock) { setStatus("相手役がロックされています", true); return; }
            contactPick = what;
            gizmo.Detach();
            closePairPop?.Invoke();
            setStatus($"{whatLabel(what)}をくっつける所を、相手の体でクリック（Escでやめる）");
        }
        public Action closePairPop, openPairPop;

        /// <summary>くっつける相手の骨をクリックで選ぶ（pick から）</summary>
        void pickContact(double x, double y)
        {
            var what = contactPick;
            contactPick = null;
            attachGizmo();
            if (P.M == null) return;
            var h = P.show && !P.@lock ? raycastPair?.Invoke(x, y) : null;
            if (h == null) { setStatus("相手の体に当たりませんでした。もう一度「選んだ手足・腰 → 相手の体…」から", true); return; }
            int bone = asPair(() => boneAtHit(h.Value.acc));
            if (bone < 0) { setStatus("相手の骨が見つかりませんでした", true); return; }
            var hand = M.bones[whatBone(what)].matrixWorld.Clone();
            var off = pairBoneWorld(bone, S.frame).Invert().Multiply(hand);
            var keys = allKeyFrames();
            contact = new Contact { what = what, bone = bone, off = off, from = 0, to = D.frameCount, step = 1, rot = true, model = P.M, me = M };
            if (keys.Count > 1) { contact.from = Math.Min(S.frame, keys[0]); contact.to = Math.Max(S.frame, keys[keys.Count - 1]); }
            openPairPop?.Invoke();
            setStatus($"{whatLabel(what)} → 相手の {P.M.names[bone]}。範囲を決めて「キーを打つ」");
        }
        /// <summary>相手役の体に当たった所（骨ごとの重みと、近さ）</summary>
        public Func<double, double, (Dictionary<int, double> acc, double dist)?> raycastPair;
        /// <summary>今のアバターの体のいちばん近い当たり（無ければ +∞）</summary>
        public Func<double, double, double> raycastBodyNear;

        public bool contactOk() => contact != null && contact.me == M && contact.model == P.M;
        public string contactInfo() => !contactOk() ? "" : contact.look ? "視線 → 相手の顔" : $"{whatLabel(contact.what)} → 相手の {P.M.names[contact.bone]}";

        public void startLook()
        {
            if (M == null || P.M == null) return;
            if (M.H("Head") == null || P.M.H("Head") == null) { setStatus("頭の骨が見つかりません", true); return; }
            var keys = allKeyFrames();
            contact = new Contact { look = true, from = 0, to = D.frameCount, step = 1, model = P.M, me = M };
            if (keys.Count > 1) { contact.from = keys[0]; contact.to = keys[keys.Count - 1]; }
            setStatus("視線を相手の顔へ。範囲を決めて「キーを打つ」");
        }

        List<int> contactFrames()
        {
            int from = (int)clamp(jsRound(contact.from), 0, D.frameCount), to = (int)clamp(jsRound(contact.to), from, D.frameCount);
            double sr = jsRound(contact.step);
            int step = (int)Math.Max(1, sr == 0 || double.IsNaN(sr) ? 1 : sr);
            var frames = new List<int>();
            for (int f = from; f <= to; f += step) frames.Add(f);
            if (frames[frames.Count - 1] != to) frames.Add(to);
            return frames;
        }

        void bakeLook()
        {
            var frames = contactFrames();
            var bones = new[] { M.H("Neck"), M.H("Head") }.Where(i => i != null).Select(i => i.Value).ToList();
            pushUndo();
            var o = new List<(int f, List<(int i, Q q)>)>();
            foreach (var f in frames)
            {
                poseAt(f);
                var eye = pairEyeWorld(f);
                if (eye == null) continue;
                LOOK_target.position.Copy(eye);
                LOOK_target.UpdateMatrixWorld(true);
                solveLook();
                o.Add((f, bones.Select(i => (i, M.bones[i].quaternion.Clone())).ToList()));
            }
            foreach (var (f, list) in o) foreach (var (i, q) in list) insertKey(track(i).keys, new Key { f = f, q = q, p = null });
            docVer++;
            markDirty();
            goFrame(S.frame);
            setStatus($"視線を相手の顔に向けて、{o.Count}フレームにキーを打ちました");
        }

        public void bakeContact()
        {
            if (!contactOk()) return;
            if (contact.look) { bakeLook(); return; }
            var w = contact.what;
            var L = w.limb != null ? M.limbs[w.limb.Value] : null;
            var frames = contactFrames();
            pushUndo();
            var o = new List<(int f, List<(int i, Q q, V3 p)>)>();
            V3 p = new V3(), sc = new V3(); var q = new Q();
            double miss = 0; int missAt = -1;
            foreach (var f in frames)
            {
                poseAt(f);
                pairBoneWorld(contact.bone, f).Multiply(contact.off).Decompose(p, q, sc);
                if (L == null)
                {
                    var b = M.bones[w.bone.Value];
                    setWorldPos(b, p);
                    if (contact.rot) setWorldQuat(b, q);
                    o.Add((f, new List<(int, Q, V3)> { (w.bone.Value, b.quaternion.Clone(), b.position.Clone()) }));
                    continue;
                }
                L.target.position.Copy(p);
                L.target.quaternion.Copy(contact.rot ? q : wq(M.bones[L.c]));
                L.target.UpdateMatrixWorld(true);
                L.pole.position.Copy(defaultPole(L));
                L.pole.UpdateMatrixWorld(true);
                solveLimb(L);
                double d = wp(M.bones[L.c]).DistanceTo(p);
                if (d > miss) { miss = d; missAt = f; }
                o.Add((f, new[] { L.a, L.b, L.c }.Select(i => (i, M.bones[i].quaternion.Clone(), M.bones[i].position.Clone())).ToList()));
            }
            foreach (var (f, list) in o) foreach (var (i, bq, bp) in list) insertKey(track(i).keys, new Key { f = f, q = bq, p = hasPos(i) ? bp : null });
            docVer++;
            markDirty();
            goFrame(S.frame);
            bool shortOf = miss > M.size * 0.005;
            setStatus($"{whatLabel(w)}を相手の {P.M.names[contact.bone]} にくっつけて、{frames.Count}フレームにキーを打ちました" +
                (shortOf ? $"  届かないフレームがあります（{missAt}Fで{(miss / M.size * 100).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)}%（背の高さに対して）足りない。体を近づけてから打ち直してください）" : ""), shortOf);
        }
    }
}
