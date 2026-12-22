using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace MotionTool.Native
{
    /// <summary>相手役（2 体目）の読み込みと、その複製。ページの「Unityの別のタブ…」「フォルダから…」の代わりに、シーンかプロジェクトのアバターを選ぶ</summary>
    public sealed partial class MtWindow
    {
        [NonSerialized] MotionToolLauncher.NativeModel pairNm;
        MtAvatarView pairView => view?.guest;
        /// <summary>今動かしているほうの複製</summary>
        MtAvatarView CurView => pg != null && pg.second ? pairView : view;
        MtAvatarView OtherView => pg != null && pg.second ? view : pairView;

        /// <summary>今動かしているアバターの読み込み元</summary>
        MotionToolLauncher.NativeModel CurNm => pg?.modelSrc?.user as MotionToolLauncher.NativeModel;

        void HookPair()
        {
            pg.raycastBody = (x, y) => CurView == null || CurView.Lost ? new List<Dictionary<int, double>>() : CurView.RaycastBody(pg, x, y, pg.viewMeshes);
            pg.raycastMesh = (x, y) => CurView == null || CurView.Lost ? -1 : CurView.RaycastMesh(pg, x, y, pg.viewMeshes);
            pg.raycastBodyNear = (x, y) => CurView == null || CurView.Lost ? double.PositiveInfinity : CurView.NearestHit(pg, x, y, pg.viewMeshes);
            pg.raycastPair = (x, y) =>
            {
                var ov = OtherView;
                if (ov == null || ov.Lost || pg.P.st == null) return null;
                var hits = ov.RaycastBody(pg, x, y, pg.P.st.viewMeshes);
                if (hits.Count == 0) return null;
                return (hits[0], ov.NearestHit(pg, x, y, pg.P.st.viewMeshes));
            };
            pg.weightedBones = () => CurView == null || CurView.Lost ? new HashSet<int>() : CurView.WeightedBones();
            pg.onPairRemoved = wasSecond =>
            {
                var keep = pairNm;
                if (view?.guest != null) { view.guest.Dispose(); view.guest = null; }
                pairNm = null;
                // 2 体目を動かしていたときは、残った 2 体目が 1 体目になる
                if (wasSecond && keep != null)
                {
                    curModel = keep.model; curInstance = keep.instance; modelPath = keep.modelPath; instanceId = keep.avatar; fileName = keep.fileName;
                    var v = new MtAvatarView();
                    bool built;
                    try { built = v.Build(pg, curModel, curInstance, SceneOn); } catch (Exception) { built = false; }
                    if (built) { view?.Dispose(); view = v; } else v.Dispose();
                }
            };
            pg.requestPairLoad = RequestPairLoad;
            pg.closePairPop = () => { if (pop == "pair") pop = null; };
            pg.openPairPop = () => { pop = "pair"; };
        }

        /// <summary>相手役を出す（nm: シーンかプロジェクトのアバター）</summary>
        bool LoadPair(MotionToolLauncher.NativeModel nm, string kind)
        {
            if (pg?.M == null || nm == null) return false;
            pg.setStatus("相手役を読み込み中…");
            FbxScene.Result r;
            try { r = FbxScene.Load(nm.fbx); }
            catch (Exception e) { pg.setStatus("相手役: FBXを読めません: " + e.Message, true); return false; }
            var src = new MtPage.PairSrc { kind = kind, avatar = nm.avatar, user = nm };
            if (!pg.loadPair(r, nm.fileName, (JObj)MtJson.Parse(nm.info), nm.fbx, nm.body != null ? (JObj)MtJson.Parse(nm.body) : null, src)) return false;
            pairNm = nm;
            if (!BuildPairView())
            {
                pg.removePair(false);
                return false;
            }
            Repaint();
            return true;
        }

        /// <summary>相手役の複製を作る（1 体目の絵の中に）</summary>
        bool BuildPairView()
        {
            if (view == null || pairNm == null || pg.P.M == null) return false;
            if (view.guest != null) { view.guest.Dispose(); view.guest = null; }
            var v = new MtAvatarView();
            bool built;
            string err = null;
            try { built = pg.asPair(() => v.Build(pg, pairNm.model, pairNm.instance, false, view)); }
            catch (Exception e) { built = false; err = e.Message; }
            if (!built) { v.Dispose(); pg.setStatus("相手役の表示を作れません: " + (err ?? v.error), true); return false; }
            view.guest = v;
            if (pg.P.st != null && pg.P.st.viewMeshes.Count != v.labels.Count) pg.setPairMeshes(v.labels.Select(l => new ViewMesh { label = l }).ToList());
            // 人型でないモデルの IK は、肌に効く骨が分かってから
            if (pg.P.M.generic && pg.EXPERIMENTAL) pg.asPair(() => { var keep = pg.weightedBones; pg.weightedBones = () => v.WeightedBones(); try { pg.rebuildGenericLimbs(); } finally { pg.weightedBones = keep; } });
            return true;
        }

        void PairSame()
        {
            var cur = CurNm;
            if (cur == null) return;
            var n2 = MotionToolLauncher.NativeOpen(cur.instance != null ? cur.instance : cur.model, null, out string msg);
            if (n2 == null) { pg.setStatus("相手役: " + msg, true); return; }
            LoadPair(n2, "same");
        }

        void PairFrom(GameObject go)
        {
            if (go == null) return;
            var nm = MotionToolLauncher.NativeOpen(go, null, out string msg);
            if (nm == null) { pg.setStatus("相手役: " + msg, true); return; }
            LoadPair(nm, "unity");
        }

        /// <summary>プロジェクトを開いたときの相手役。同じアバターか、覚えていたアバターが見つかれば出す</summary>
        void RequestPairLoad(JObj pd)
        {
            string kind = pd.Str("src");
            pg.P.restoring = true;
            try
            {
                if (kind == "same") { PairSame(); return; }
                string id = pd.Str("avatar");
                if (!string.IsNullOrEmpty(id) && GlobalObjectId.TryParse(id, out var gid) && GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid) is GameObject g && g != null)
                {
                    PairFrom(g);
                    return;
                }
                pg.setStatus(pg.status + $"  相手役（{pd.Str("model")}）は「相手」から同じモデルを選ぶと戻ります");
            }
            finally { pg.P.restoring = false; }
        }

        /// <summary>描く前: 相手役のポーズ・置き場所</summary>
        List<(int i, Q q, V3 p)> PairBeforeRender()
        {
            var keep = pg.updatePair();
            view.SetFirst(pg.toFirst());
            return keep;
        }
    }
}
