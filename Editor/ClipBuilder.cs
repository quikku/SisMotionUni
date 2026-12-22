using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace MotionTool
{
    /// <summary>カーブの作成と、既にあるクリップへの上書き。</summary>
    public static class ClipBuilder
    {
        public static readonly string[] RotationProps = { "m_LocalRotation.x", "m_LocalRotation.y", "m_LocalRotation.z", "m_LocalRotation.w" };
        public static readonly string[] PositionProps = { "m_LocalPosition.x", "m_LocalPosition.y", "m_LocalPosition.z" };

        static AnimationUtility.TangentMode ToTangent(KeyInterp m)
        {
            switch (m)
            {
                case KeyInterp.Linear: return AnimationUtility.TangentMode.Linear;
                case KeyInterp.Constant: return AnimationUtility.TangentMode.Constant;
                default: return AnimationUtility.TangentMode.ClampedAuto;
            }
        }

        /// <summary>modes[i] はキー i から次のキーまでの区間のつなぎ方。</summary>
        public static AnimationCurve MakeCurve(float[] times, float[] values, KeyInterp[] modes)
        {
            var frames = new Keyframe[times.Length];
            for (int i = 0; i < times.Length; i++) frames[i] = new Keyframe(times[i], values[i]);
            var curve = new AnimationCurve(frames);
            for (int i = 0; i < times.Length; i++)
            {
                var right = ToTangent(modes[i]);
                var left = i > 0 ? ToTangent(modes[i - 1]) : right;
                AnimationUtility.SetKeyBroken(curve, i, left != right);
                AnimationUtility.SetKeyLeftTangentMode(curve, i, left);
                AnimationUtility.SetKeyRightTangentMode(curve, i, right);
            }
            // 片側が Auto のキーは、Unity がもう片側（Linear / Constant）の接線まで Auto で書き換えてしまうので、
            // Linear と Constant の側は自分で入れ直す
            var keys = curve.keys;
            for (int i = 0; i < keys.Length; i++)
            {
                if (i > 0)
                {
                    var m = modes[i - 1];
                    if (m == KeyInterp.Linear) keys[i].inTangent = Slope(keys[i - 1], keys[i]);
                    else if (m == KeyInterp.Constant) keys[i].inTangent = float.PositiveInfinity;
                }
                if (i + 1 < keys.Length)
                {
                    var m = modes[i];
                    if (m == KeyInterp.Linear) keys[i].outTangent = Slope(keys[i], keys[i + 1]);
                    else if (m == KeyInterp.Constant) keys[i].outTangent = float.PositiveInfinity;
                }
            }
            curve.keys = keys;
            return curve;
        }

        static float Slope(Keyframe a, Keyframe b)
        {
            float dt = b.time - a.time;
            return dt > 1e-8f ? (b.value - a.value) / dt : 0f;
        }

        /// <summary>
        /// ルートモーションを全部ポーズに焼き込み（Bake Into Pose、Based Upon = Original）、ポーズを変える設定
        /// （ミラー・向きと高さのオフセット・サイクルのずれ）を外す。
        /// こうすると Humanoid の体は RootT / RootQ のとおりの位置に置かれ、GameObject は動かない。
        /// 作ったポーズがそのまま再生される（見たまま）ことを優先している。
        /// </summary>
        public static void BakeRootMotion(ref AnimationClipSettings s)
        {
            s.loopBlendOrientation = true;
            s.loopBlendPositionY = true;
            s.loopBlendPositionXZ = true;
            s.keepOriginalOrientation = true;
            s.keepOriginalPositionY = true;
            s.keepOriginalPositionXZ = true;
            s.heightFromFeet = false;
            s.mirror = false;
            s.orientationOffsetY = 0f;
            s.level = 0f;
            s.cycleOffset = 0f;
        }

        // ----------------------------------------------------------------
        //  上書き保存: このツールが扱うカーブだけを差し替え、ほかのカーブは残す
        //  扱うカーブは、開いたときにページへ渡すもの（WebMotionBridge.FromClip）と同じ。
        //  ページで消したトラックが、前の保存のカーブとして残らないようにする
        // ----------------------------------------------------------------

        public static bool IsOwned(EditorCurveBinding b, WebMotionBridge.ModelInstance inst)
        {
            var rig = inst.rig;
            if (b.isPPtrCurve) return false;
            if (b.type == typeof(Animator)) return rig.kind == RigKind.Humanoid && b.path == "" && HumanoidCurveNames.IsOwned(b.propertyName);
            // 人型でないモデル: 骨の回転（オイラー角のカーブも。残すと書いた回転とぶつかる）と、位置も動かす骨の位置。
            // ほかの骨の位置はページが読まないので残す
            if (b.type == typeof(Transform) && rig.kind == RigKind.Generic)
            {
                if (!rig.indexOfPath.TryGetValue(b.path, out int index)) return false;
                if (b.propertyName.StartsWith("m_LocalPosition.")) return index == rig.hipsIndex;
                return b.propertyName.StartsWith("m_LocalRotation.") || b.propertyName.StartsWith("localEulerAngles");
            }
            // 人型でない骨（髪・しっぽなど）の回転
            if (b.type == typeof(Transform) && rig.kind == RigKind.Humanoid && b.propertyName.StartsWith("m_LocalRotation."))
            {
                var t = inst.root.Find(b.path);
                return t != null && !rig.indexOf.ContainsKey(t) && !WebMotionBridge.IsAncestorOfHuman(inst, t);
            }
            // シェイプキー（モデルに無いものはページが読まないので残す）
            if (b.type == typeof(SkinnedMeshRenderer) && b.propertyName.StartsWith("blendShape."))
                return WebMotionBridge.HasBlendShape(inst.root, b.path, b.propertyName.Substring("blendShape.".Length));
            return false;
        }

        public static void Overwrite(AnimationClip dest, AnimationClip src, WebMotionBridge.ModelInstance inst)
        {
            var rig = inst.rig;
            Undo.RegisterCompleteObjectUndo(dest, "モーションを上書き保存");
            foreach (var b in AnimationUtility.GetCurveBindings(dest))
                if (IsOwned(b, inst)) AnimationUtility.SetEditorCurve(dest, b, null);

            var add = AnimationUtility.GetCurveBindings(src);
            var curves = new AnimationCurve[add.Length];
            for (int i = 0; i < add.Length; i++) curves[i] = AnimationUtility.GetEditorCurve(src, add[i]);
            if (add.Length > 0) AnimationUtility.SetEditorCurves(dest, add, curves);
            if (rig.kind == RigKind.Generic) dest.EnsureQuaternionContinuity();

            dest.frameRate = src.frameRate;
            // ミラーなどポーズを変える設定は外す（作ったポーズがそのまま再生されるように）
            var s = AnimationUtility.GetAnimationClipSettings(dest);
            s.loopTime = AnimationUtility.GetAnimationClipSettings(src).loopTime;
            BakeRootMotion(ref s);
            AnimationUtility.SetAnimationClipSettings(dest, s);
            EditorUtility.SetDirty(dest);
        }
    }
}
