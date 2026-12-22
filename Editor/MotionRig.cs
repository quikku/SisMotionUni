using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MotionTool
{
    public enum RigKind { Humanoid, Generic }

    /// <summary>キーから次のキーまでのつなぎ方（そのキーの右側の区間に効く）。</summary>
    public enum KeyInterp { Auto = 0, Linear = 1, Constant = 2 }

    public class TransformState
    {
        public string path;
        public int instanceId;
        public Vector3 localPosition;
        public Quaternion localRotation;
        public Vector3 localScale;
    }

    /// <summary>
    /// 対象キャラの骨の一覧。Humanoid は人型の骨だけ、Generic は SkinnedMeshRenderer が使う骨とその親。
    /// bones は親が先に来る順（階層を上から辿った順）。
    /// hipsIndex は、Humanoid は Hips、Generic はスキンのいちばん上の骨（ページで位置も動かす骨）。
    /// </summary>
    public class MotionRig : IDisposable
    {
        public readonly GameObject root;
        public readonly Animator animator;
        public readonly RigKind kind;
        public readonly List<Transform> bones = new List<Transform>();
        /// <summary>Humanoid の骨の種類。Generic では LastBone。</summary>
        public readonly List<HumanBodyBones> humanBone = new List<HumanBodyBones>();
        public readonly Dictionary<Transform, int> indexOf = new Dictionary<Transform, int>();
        public readonly Dictionary<string, int> indexOfPath = new Dictionary<string, int>();
        public int hipsIndex { get; private set; } = -1;
        public HumanPoseHandler poseHandler;

        MotionRig(GameObject root, Animator animator, RigKind kind)
        {
            this.root = root;
            this.animator = animator;
            this.kind = kind;
        }

        public static MotionRig Create(GameObject go, out string error)
        {
            error = null;
            if (go == null) { error = "対象がありません。"; return null; }
            if (EditorUtility.IsPersistent(go)) { error = "シーンに置いたキャラを指定してください。"; return null; }
            // Animator が無いモデル（FBX の Animation Type が None）は Generic として扱う（.anim は骨のパスで効く）
            var animator = go.GetComponent<Animator>();
            var avatar = animator != null ? animator.avatar : null;
            bool human = avatar != null && avatar.isValid && avatar.isHuman;
            var rig = new MotionRig(go, animator, human ? RigKind.Humanoid : RigKind.Generic);

            var wanted = new HashSet<Transform>();
            var kindOf = new Dictionary<Transform, HumanBodyBones>();
            if (human)
            {
                for (var b = HumanBodyBones.Hips; b < HumanBodyBones.LastBone; b++)
                {
                    var t = animator.GetBoneTransform(b);
                    if (t == null || t == go.transform || !t.IsChildOf(go.transform)) continue;
                    wanted.Add(t);
                    kindOf[t] = b;
                }
            }
            else
            {
                foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    foreach (var b in smr.bones)
                    {
                        if (b == null || b == go.transform || !b.IsChildOf(go.transform)) continue;
                        for (var t = b; t != null && t != go.transform; t = t.parent) wanted.Add(t);
                    }
                }
                if (wanted.Count == 0)
                {
                    foreach (var t in go.GetComponentsInChildren<Transform>(true))
                        if (t != go.transform) wanted.Add(t);
                }
            }
            if (wanted.Count == 0) { error = "骨が見つかりません。"; return null; }

            // 階層を上から辿って、親が先に来る順にする
            var stack = new Stack<Transform>();
            stack.Push(go.transform);
            var order = new List<Transform>();
            while (stack.Count > 0)
            {
                var t = stack.Pop();
                if (wanted.Contains(t)) order.Add(t);
                for (int i = t.childCount - 1; i >= 0; i--) stack.Push(t.GetChild(i));
            }

            foreach (var t in order)
            {
                int index = rig.bones.Count;
                rig.bones.Add(t);
                string path = AnimationUtility.CalculateTransformPath(t, go.transform);
                rig.indexOf[t] = index;
                if (!rig.indexOfPath.ContainsKey(path)) rig.indexOfPath[path] = index;
                rig.humanBone.Add(kindOf.TryGetValue(t, out var hb) ? hb : HumanBodyBones.LastBone);
            }

            if (human)
            {
                var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                if (hips == null || !rig.indexOf.TryGetValue(hips, out var hipsIndex))
                {
                    error = "Humanoid の Hips が見つかりません。";
                    return null;
                }
                rig.hipsIndex = hipsIndex;
                rig.poseHandler = new HumanPoseHandler(avatar, go.transform);
            }
            else
            {
                var top = TopSkinBone(go.transform);
                if (top != null && rig.indexOf.TryGetValue(top, out var topIndex)) rig.hipsIndex = topIndex;
            }
            return rig;
        }

        /// <summary>
        /// スキンの骨（SkinnedMeshRenderer が使う骨）のうち、いちばん上の物（同じ深さなら階層で先の物）。無ければ null。
        /// 人型でないモデルでは、これをページの「腰」（ルートの下で位置も動かす骨）にする。
        /// </summary>
        public static Transform TopSkinBone(Transform root)
        {
            var skin = new HashSet<Transform>();
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var b in smr.bones)
                    if (b != null && b != root && b.IsChildOf(root)) skin.Add(b);
            Transform best = null;
            int bestDepth = int.MaxValue;
            // GetComponentsInChildren は階層を上から辿った順
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (!skin.Contains(t)) continue;
                int d = 0;
                for (var p = t; p != root; p = p.parent) d++;
                if (d < bestDepth) { best = t; bestDepth = d; }
            }
            return best;
        }

        public int Count => bones.Count;

        public int IndexOfHuman(HumanBodyBones b)
        {
            for (int i = 0; i < humanBone.Count; i++) if (humanBone[i] == b) return i;
            return -1;
        }

        /// <summary>
        /// HumanPoseHandler は GetHumanPose がワールド基準（humanScale で割った値）を返し、SetHumanPose はルートからの相対として
        /// 受け取る（Unity 2022.3 で確認）。クリップの RootT / RootQ はルートからの相対なので、呼ぶ間だけルートを
        /// ワールドの原点・無回転に置いて、両方をルート相対にそろえる。
        /// </summary>
        public void GetHumanPose(ref HumanPose pose)
        {
            var t = root.transform;
            Vector3 lp = t.localPosition;
            Quaternion lr = t.localRotation;
            t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try { poseHandler.GetHumanPose(ref pose); }
            finally { t.localPosition = lp; t.localRotation = lr; }
        }

        public void SetHumanPose(ref HumanPose pose)
        {
            var t = root.transform;
            Vector3 lp = t.localPosition;
            Quaternion lr = t.localRotation;
            t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try { poseHandler.SetHumanPose(ref pose); }
            finally { t.localPosition = lp; t.localRotation = lr; }
        }

        public void Dispose()
        {
            poseHandler?.Dispose();
            poseHandler = null;
        }

        // ----------------------------------------------------------------
        //  ポーズ（全子孫）の保存と復元
        // ----------------------------------------------------------------

        public static List<TransformState> CaptureAll(Transform root)
        {
            var list = new List<TransformState>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                list.Add(new TransformState
                {
                    path = t == root ? "" : AnimationUtility.CalculateTransformPath(t, root),
                    instanceId = t.GetInstanceID(),
                    localPosition = t.localPosition,
                    localRotation = t.localRotation,
                    localScale = t.localScale,
                });
            }
            return list;
        }

        /// <summary>保存したポーズに戻す。値が同じなら書き込まない（シーンを汚さないため）。</summary>
        public static void RestoreAll(Transform root, List<TransformState> states)
        {
            if (root == null || states == null) return;
            Dictionary<string, Transform> byPath = null;
            foreach (var s in states)
            {
                var t = EditorUtility.InstanceIDToObject(s.instanceId) as Transform;
                if (t == null || (t != root && !t.IsChildOf(root)))
                {
                    if (byPath == null)
                    {
                        byPath = new Dictionary<string, Transform>();
                        foreach (var c in root.GetComponentsInChildren<Transform>(true))
                        {
                            string p = c == root ? "" : AnimationUtility.CalculateTransformPath(c, root);
                            if (!byPath.ContainsKey(p)) byPath[p] = c;
                        }
                    }
                    byPath.TryGetValue(s.path, out t);
                }
                if (t == null) continue;
                if (t.localPosition != s.localPosition) t.localPosition = s.localPosition;
                if (t.localRotation != s.localRotation) t.localRotation = s.localRotation;
                if (t.localScale != s.localScale) t.localScale = s.localScale;
            }
        }
    }
}
