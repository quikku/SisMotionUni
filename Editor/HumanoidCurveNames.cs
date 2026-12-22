using System.Collections.Generic;
using UnityEngine;

namespace MotionTool
{
    /// <summary>
    /// HumanTrait.MuscleName（HumanPose.muscles の並び）と、Humanoid クリップのプロパティ名の対応。
    /// 体のマッスルは同じ名前だが、指だけ表記が違う:
    ///   "Left Thumb 1 Stretched" → "LeftHand.Thumb.1 Stretched"
    ///   "Left Index Spread"      → "LeftHand.Index.Spread"
    /// 対応が正しいかは自己テスト（実際のクリップのバインディングと照合）で確かめている。
    /// </summary>
    public static class HumanoidCurveNames
    {
        public static readonly string[] RootT = { "RootT.x", "RootT.y", "RootT.z" };
        public static readonly string[] RootQ = { "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };

        static string[] muscleProperty;
        static HashSet<string> owned;

        static readonly string[] Fingers = { "Thumb", "Index", "Middle", "Ring", "Little" };
        static readonly string[] Sides = { "Left", "Right" };
        // IK ゴールなど、マッスルから導かれるので書き出し時に古いものを消すカーブ
        static readonly string[] Derived = { "LeftFoot", "RightFoot", "LeftHand", "RightHand", "Motion" };

        /// <summary>添字は HumanTrait.MuscleName と同じ。</summary>
        public static string[] MuscleProperty
        {
            get
            {
                if (muscleProperty == null)
                {
                    var names = HumanTrait.MuscleName;
                    muscleProperty = new string[names.Length];
                    for (int i = 0; i < names.Length; i++) muscleProperty[i] = ToClipName(names[i]);
                }
                return muscleProperty;
            }
        }

        public static string ToClipName(string muscleName)
        {
            foreach (var side in Sides)
            {
                foreach (var finger in Fingers)
                {
                    string prefix = side + " " + finger + " ";
                    if (!muscleName.StartsWith(prefix)) continue;
                    string rest = muscleName.Substring(prefix.Length); // "1 Stretched" / "Spread"
                    return side + "Hand." + finger + "." + rest;
                }
            }
            return muscleName;
        }

        /// <summary>このツールが書き出す（上書きのときに置き換える）Animator カーブか。</summary>
        public static bool IsOwned(string property)
        {
            if (owned == null)
            {
                owned = new HashSet<string>(MuscleProperty);
                foreach (var p in RootT) owned.Add(p);
                foreach (var p in RootQ) owned.Add(p);
                foreach (var d in Derived)
                {
                    foreach (var c in new[] { "x", "y", "z" }) owned.Add(d + "T." + c);
                    foreach (var c in new[] { "x", "y", "z", "w" }) owned.Add(d + "Q." + c);
                }
            }
            return owned.Contains(property);
        }

        /// <summary>Humanoid の姿勢を決めるカーブか（読み込み時にキーの時刻を集める対象）。</summary>
        public static bool IsPoseCurve(string property)
        {
            if (property.StartsWith("RootT.") || property.StartsWith("RootQ.")) return true;
            return System.Array.IndexOf(MuscleProperty, property) >= 0;
        }
    }
}
