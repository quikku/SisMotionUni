using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace MotionTool
{
    /// <summary>
    /// ブラウザのモーションツール（Web~/index.html）が読み書きする .motion.json。JsonUtility で読める形にしている。
    /// 向きは three.js（FBX のまま、右手系）にそろえる。Unity は FBX を読むときに X を反転するので、
    /// Unity 側で読み書きするときに反転し直す。
    /// 回転は「元のポーズからのワールドの差分」で持つ（骨ごとのローカルの軸の違いを吸収するため）。
    /// 位置の単位は rest を書いた側のもの。読む側は rest と自分の骨の位置を比べて倍率を出す。
    /// </summary>
    [Serializable]
    public class WebMotionFile
    {
        public string format = "MotionToolWeb";
        public int version = 1;
        /// <summary>FBX のファイル名。Unity はこの名前のモデルを探して変換に使う。</summary>
        public string model;
        /// <summary>
        /// モデルの種類（"Humanoid" / "Generic"）。Unity がモデルの情報に書く。無ければ Humanoid。
        /// Generic のモデルは、ページが人型の骨を推測しない（IK などは使えない）。.anim は骨ごとの回転のカーブになる。
        /// </summary>
        public string rig;
        public float fps = 30f;
        public int frameCount = 60;
        public bool loop;
        /// <summary>rest を書いた側（"three" / "unity"）。</summary>
        public string restFrom;
        public string[] restBones;
        /// <summary>restBones の元のポーズの位置（モデルのルート基準）を xyz で並べたもの。</summary>
        public float[] rest;
        /// <summary>位置を持つ骨（hipsPos が効く骨）の名前。Generic のモデルでは、スキンのいちばん上の骨。</summary>
        public string hips;
        /// <summary>poses の rot の並び。</summary>
        public string[] bones;
        /// <summary>人型の骨の対応（"LeftUpperArm:骨の名前"）。HTML 側の IK やミラーに使う。無くてもよい。</summary>
        public string[] human;
        /// <summary>人型の骨ごとの、マッスルの回転軸（HTML が回し方を Humanoid の範囲に収めるのに使う）。無くてもよい。</summary>
        public WebAxes[] axes;
        /// <summary>
        /// Avatar のねじりの分け方（upperArmTwist, lowerArmTwist, upperLegTwist, lowerLegTwist）。Unity は腕・脚のねじりを上下の骨に分けて持つ。
        /// HTML は表示のときだけ同じ分け方にする。無ければ 0.5。
        /// </summary>
        public float[] twist;
        /// <summary>
        /// 元のポーズをマッスルにして戻したときの、骨のワールドの回転の差分（three.js の向き）。指などは元のポーズそのものが Humanoid で表せず、
        /// 再生すると骨が軸まわりに少し回る（親指で 13° など）。HTML の表示をそれに合わせるのに使う。
        /// </summary>
        public WebRestRot[] unityRest;
        /// <summary>
        /// マッスルが全部 0 の姿での、骨のワールドの回転の差分（元のポーズから、three.js の向き）。
        /// Unity は上腕・太もものねじりを「この姿からの振り」を除いた残りとして測るので、HTML が同じ測り方をするのに使う。
        /// </summary>
        public WebRestRot[] zeroPose;
        /// <summary>
        /// Humanoid の再生では、人型の骨のローカルの位置が、FBX の位置から少し動く（Avatar が持つ骨の位置との差。1 本で 1 mm 弱、指先までで 3 mm ほど積み重なる）。
        /// 動く分を、元のポーズでのワールドの向き（Unity の向き）で持つ。HTML の表示がそれを足すと、再生した姿とそろう。
        /// </summary>
        public WebPlayOffset[] playOffset;
        public WebPose[] poses;
        /// <summary>シェイプキーのカーブ（値は 0〜100）。</summary>
        public WebShapeCurve[] shapeCurves;
        /// <summary>
        /// 骨の回転 → マッスルと RootT / RootQ を、Unity 無しで計算するための数値（ブラウザだけで .anim を書くときに使う）。
        /// FBX から「HTML 用に書き出す」をしたときだけ入る。
        /// </summary>
        public WebMuscleSpace muscle;
    }

    /// <summary>向きは Unity のまま（three.js の向きにはしていない）。</summary>
    [Serializable]
    public class WebMuscleSpace
    {
        public float humanScale;
        /// <summary>クリップのプロパティ名（添字は HumanTrait.MuscleName と同じ）。</summary>
        public string[] names;
        public WebMuscleBone[] bones;
        /// <summary>人型でない骨（髪・耳・しっぽなど）。元のポーズの向きだけ。</summary>
        public WebOtherBone[] others;
        /// <summary>体の向き = 4 点から作った枠 × これ。</summary>
        public float[] bodyOffset;
        /// <summary>当てはめの残り（確認用）。重心は m、体の向きは度。</summary>
        public float bodyPosError, bodyRotError;
    }

    [Serializable]
    public class WebOtherBone
    {
        public string bone;
        /// <summary>Transform の親の名前（ルートなら空）。</summary>
        public string parent;
        /// <summary>元のポーズでのワールドの回転（モデルのルート基準、Unity の向き）。xyzw。</summary>
        public float[] restRot;
    }

    [Serializable]
    public class WebMuscleBone
    {
        public string bone;
        /// <summary>HumanBodyBones の名前。</summary>
        public string human;
        /// <summary>Transform の親の名前（ルートなら空）。</summary>
        public string parent;
        /// <summary>ローカル回転 = pre × マッスルの空間の回転 × post の逆。xyzw。</summary>
        public float[] pre, post;
        /// <summary>自由度（ねじり、振り 2 つ）ごとの符号・可動範囲（度）・マッスルの番号（無ければ -1）。</summary>
        public float[] sign, min, max;
        public int[] muscle;
        /// <summary>元のポーズでのワールドの回転（モデルのルート基準）。parentRestRot は親の Transform の物。</summary>
        public float[] restRot, parentRestRot;
        public float[] restPos;
        /// <summary>重心 = 腰の位置 + Σ（骨のワールドの回転 × これ）。重心に関わらない骨は 0。</summary>
        public float[] mass;
    }

    /// <summary>1 本の骨のマッスルの回転軸。元のポーズでのワールドの向き（three.js の向き）を xyz で並べる（1〜3 本）。</summary>
    [Serializable]
    public class WebAxes
    {
        public string bone;
        public float[] axes;
    }

    [Serializable]
    public class WebPlayOffset
    {
        public string bone;
        /// <summary>動く分（m）。Unity のワールドの向き（元のポーズでの、親の向きで表した物）。</summary>
        public float[] d;
    }

    [Serializable]
    public class WebRestRot
    {
        public string bone;
        public float[] q;
    }

    [Serializable]
    public class WebShapeCurve
    {
        /// <summary>SkinnedMeshRenderer の GameObject の、モデルのルートからのパス。</summary>
        public string path;
        public string name;
        public int[] frames;
        public float[] values;
        public int[] interp;
        /// <summary>1 = キーを打ったフレーム。無ければ全部キー。</summary>
        public int[] key;
    }

    [Serializable]
    public class WebPose
    {
        public int frame;
        /// <summary>KeyInterp（このフレームから次のフレームまで）。</summary>
        public int interp;
        /// <summary>1 = HTML でキーを打ったフレーム（間引かない）。0 = キーの間を HTML が補間した姿。</summary>
        public int key = 1;
        /// <summary>bones の順に xyzw。元のポーズからのワールドの回転の差分。</summary>
        public float[] rot;
        /// <summary>hips の元の位置からのずれ（ルート基準）。</summary>
        public float[] hipsPos;
    }

    public static class WebMotionBridge
    {
        public const string LastModelKey = "MotionTool.Web.LastModel";
        /// <summary>骨の位置がこれ以上合わなければ、別のモデルとみなして止める（モデルの高さに対する割合）。</summary>
        const float RestTolerance = 0.02f;
        /// <summary>
        /// キーを間引くときの許容差。マッスル 0.0001 はおよそ 0.01°、RootT は m。
        /// 0.0005 だと、腰から指先まで積み重なって指先で 0.4 mm ずれた（間引かないときとの差）。
        /// </summary>
        const float MuscleTolerance = 0.0001f, RootTTolerance = 0.00005f, RootQTolerance = 0.00005f, ShapeTolerance = 0.05f, ExtraRotTolerance = 0.00005f;
        /// <summary>キーを間引く許容差に掛ける（検証用。0 で間引かない）。</summary>
        public static float KeyReductionScale = 1f;

        // ----------------------------------------------------------------
        //  メニュー
        // ----------------------------------------------------------------

#if SISMOTION_WEB // ブラウザ版のメニュー（MMDworld では Editor/csc.rsp で入れる。配る SisMotionUni はウィンドウ版だけ）
        [MenuItem("Assets/SisMotionTooL/HTML 用に書き出す", true)]
#endif
        static bool ToJsonValidate() => SelectedModel() != null;

        static GameObject SelectedModel()
        {
            foreach (var o in Selection.objects)
                if (o is GameObject g && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(g)) is ModelImporter) return g;
            return null;
        }

        /// <summary>
        /// FBX の隣に「FBX名.motiontool.json」を書く。人型の骨の対応、関節の軸、ねじりの分け方、再生で動く骨の位置のほか、
        /// 骨の回転からマッスルを計算する数値（muscle）が入る。公開ページ（茜犬の見本）が、これを読んで .anim をブラウザだけで書く。
        /// </summary>
        public static bool WriteModelInfo(GameObject model, out string outputPath, out string message)
        {
            string fbx = AssetDatabase.GetAssetPath(model);
            outputPath = (Path.GetDirectoryName(fbx) + "/" + Path.GetFileName(fbx) + ".motiontool.json").Replace('\\', '/');
            using (var inst = ModelInstance.Create(model, out message))
            {
                if (inst == null) return false;
                var file = ModelHeader(inst);
                // マッスルは人型のモデルだけ（人型でないモデルは、ブラウザだけでは .anim を書かない）
                if (inst.rig.kind == RigKind.Humanoid) file.muscle = MeasureMuscleSpace(inst);
                File.WriteAllText(outputPath, JsonUtility.ToJson(file));
            }
            return true;
        }

#if SISMOTION_WEB // ブラウザ版のメニュー（MMDworld では Editor/csc.rsp で入れる。配る SisMotionUni はウィンドウ版だけ）
        [MenuItem("Assets/SisMotionTooL/HTML 用に書き出す")]
#endif
        static void ToJsonMenu()
        {
            var model = SelectedModel();
            if (model == null) return;
            if (!WriteModelInfo(model, out string info, out string msg)) { EditorUtility.DisplayDialog("SisMotionTooL", msg, "OK"); return; }
            AssetDatabase.Refresh();
            Debug.Log("[SisMotionTooL] " + info);
        }

        /// <summary>Foo.motion.json → Foo.anim</summary>
        public static string OutputAnimPath(string jsonPath)
        {
            string name = Path.GetFileNameWithoutExtension(jsonPath);
            if (name.EndsWith(".motion", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - ".motion".Length);
            return (Path.GetDirectoryName(jsonPath) + "/" + name + ".anim").Replace('\\', '/');
        }

        /// <summary>Foo.anim → Foo.motion.json</summary>
        public static string OutputJsonPath(string animPath)
        {
            return (Path.GetDirectoryName(animPath) + "/" + Path.GetFileNameWithoutExtension(animPath) + ".motion.json").Replace('\\', '/');
        }

        // ----------------------------------------------------------------
        //  json → .anim
        // ----------------------------------------------------------------

        public static bool JsonToAnim(string jsonPath, GameObject model, out string outputPath, out string message)
        {
            outputPath = OutputAnimPath(jsonPath);
            WebMotionFile file;
            try { file = JsonUtility.FromJson<WebMotionFile>(File.ReadAllText(jsonPath)); }
            catch (Exception e) { message = "読めません: " + e.Message; return false; }
            return WriteClip(file, model, outputPath, out message);
        }

        /// <summary>model が null なら file.model（FBX の名前）で探す。既に .anim があれば、このツールが扱うカーブだけ差し替える。</summary>
        public static bool WriteClip(WebMotionFile file, GameObject model, string outputPath, out string message)
        {
            message = null;
            if (file == null || file.format != "MotionToolWeb") { message = "SisMotionTooL のデータではありません。"; return false; }
            if ((file.poses == null || file.poses.Length == 0) && (file.shapeCurves == null || file.shapeCurves.Length == 0)) { message = "キーがありません。"; return false; }

            if (model == null && !FindModel(file.model, out model, out message)) return false;

            using (var inst = ModelInstance.Create(model, out message))
            {
                if (inst == null) return false;
                var clip = BuildClip(file, inst, out message);
                if (clip == null) return false;
                clip.name = Path.GetFileNameWithoutExtension(outputPath);

                var existing = AssetDatabase.LoadMainAssetAtPath(outputPath);
                if (existing != null)
                {
                    if (!(existing is AnimationClip existingClip)) { Object.DestroyImmediate(clip); message = "同じ場所にクリップ以外のアセットがあります。"; return false; }
                    ClipBuilder.Overwrite(existingClip, clip, inst);
                    Object.DestroyImmediate(clip);
                }
                else
                {
                    AssetDatabase.CreateAsset(clip, outputPath);
                }
                AssetDatabase.SaveAssets();
            }
            EditorPrefs.SetString(LastModelKey, AssetDatabase.GetAssetPath(model));
            return true;
        }

        public static bool FindModel(string fileName, out GameObject model, out string message)
        {
            model = null;
            message = null;
            if (string.IsNullOrEmpty(fileName)) { message = "json にモデルの名前がありません。"; return false; }
            var found = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets(Path.GetFileNameWithoutExtension(fileName) + " t:Model"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (string.Equals(Path.GetFileName(p), fileName, StringComparison.OrdinalIgnoreCase)) found.Add(p);
            }
            if (found.Count == 0) { message = fileName + " がプロジェクトにありません。"; return false; }
            string pick = found[0];
            if (found.Count > 1)
            {
                string last = EditorPrefs.GetString(LastModelKey, "");
                if (!found.Contains(last)) { message = fileName + " が複数あります:\n" + string.Join("\n", found); return false; }
                pick = last;
            }
            model = AssetDatabase.LoadAssetAtPath<GameObject>(pick);
            return model != null;
        }

        /// <summary>
        /// 骨のポーズは Humanoid のマッスルに（人型でないモデルは骨ごとの回転のカーブに）、シェイプキーは blendShape のカーブにする。
        /// </summary>
        public static AnimationClip BuildClip(WebMotionFile file, ModelInstance inst, out string message)
        {
            message = null;
            float fps = file.fps > 0 ? file.fps : 30f;
            var bindings = new List<EditorCurveBinding>();
            var curves = new List<AnimationCurve>();
            var report = new List<string>();
            if (file.poses != null && file.poses.Length > 0)
            {
                bool ok = inst.rig.kind == RigKind.Generic
                    ? AddGenericPoseCurves(file, inst, fps, bindings, curves, report, out message)
                    : AddPoseCurves(file, inst, fps, bindings, curves, report, out message);
                if (!ok) return null;
            }
            AddShapeCurves(file, inst, fps, bindings, curves, report);
            if (bindings.Count == 0) { message = "キーがありません。"; return null; }

            var clip = new AnimationClip { frameRate = fps };
            AnimationUtility.SetEditorCurves(clip, bindings.ToArray(), curves.ToArray());
            var s = AnimationUtility.GetAnimationClipSettings(clip);
            s.loopTime = file.loop;
            ClipBuilder.BakeRootMotion(ref s);
            AnimationUtility.SetAnimationClipSettings(clip, s);
            message = string.Join("。", report);
            return clip;
        }

        static bool AddPoseCurves(WebMotionFile file, ModelInstance inst, float fps, List<EditorCurveBinding> bindings, List<AnimationCurve> curves, List<string> report, out string message)
        {
            if (!FitRest(file, inst, out float scale, out float error, out int matched, out message)) return false;
            report.Add($"骨の位置の差 最大 {error * 1000f:0.0} mm（{matched} 本で照合、倍率 {scale:0.#####}）");

            var applier = new PoseApplier(file, inst, scale);
            var poses = new List<WebPose>(file.poses);
            poses.Sort((a, b) => a.frame.CompareTo(b.frame));
            int n = poses.Count;
            int muscleCount = HumanTrait.MuscleCount;
            var times = new float[n];
            var modes = new KeyInterp[n];
            var muscles = new float[muscleCount][];
            for (int m = 0; m < muscleCount; m++) muscles[m] = new float[n];
            var rootT = new float[3][];
            var rootQ = new float[4][];
            for (int c = 0; c < 3; c++) rootT[c] = new float[n];
            for (int c = 0; c < 4; c++) rootQ[c] = new float[n];

            var hp = new HumanPose();
            Quaternion prevQ = Quaternion.identity;
            var extras = applier.extras;
            var extraRot = new Quaternion[extras.Count][];
            for (int e = 0; e < extras.Count; e++) extraRot[e] = new Quaternion[n];
            var want = new Quaternion[extras.Count];
            try
            {
                for (int fi = 0; fi < n; fi++)
                {
                    var p = poses[fi];
                    times[fi] = p.frame / fps;
                    modes[fi] = (KeyInterp)Mathf.Clamp(p.interp, 0, 2);
                    applier.Apply(p);
                    for (int e = 0; e < extras.Count; e++) want[e] = extras[e].rotation;

                    inst.rig.GetHumanPose(ref hp);
                    for (int m = 0; m < muscleCount; m++) muscles[m][fi] = hp.muscles[m];
                    for (int c = 0; c < 3; c++) rootT[c][fi] = hp.bodyPosition[c];
                    var q = hp.bodyRotation;
                    if (fi > 0 && Quaternion.Dot(q, prevQ) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prevQ = q;
                    for (int c = 0; c < 4; c++) rootQ[c][fi] = q[c];

                    if (extras.Count > 0)
                    {
                        // 再生したときの人型の骨（マッスルから組んだ姿）に対して、HTML で見えていた向きになるローカルの回転
                        inst.ApplyRest();
                        inst.rig.SetHumanPose(ref hp);
                        for (int e = 0; e < extras.Count; e++)
                        {
                            extras[e].rotation = want[e];
                            var lr = extras[e].localRotation;
                            if (fi > 0 && Quaternion.Dot(lr, extraRot[e][fi - 1]) < 0f) lr = new Quaternion(-lr.x, -lr.y, -lr.z, -lr.w);
                            extraRot[e][fi] = lr;
                        }
                    }
                }
            }
            finally
            {
                inst.ApplyRest();
            }

            // 間引かないキー: HTML でキーを打ったフレーム、両端、Constant の区間の境目
            var anchor = new bool[n];
            for (int i = 0; i < n; i++)
                anchor[i] = poses[i].key != 0 || i == 0 || i == n - 1 || modes[i] == KeyInterp.Constant || (i > 0 && modes[i - 1] == KeyInterp.Constant);

            for (int c = 0; c < 3; c++)
            {
                bindings.Add(EditorCurveBinding.FloatCurve("", typeof(Animator), HumanoidCurveNames.RootT[c]));
                curves.Add(ReducedCurve(times, rootT[c], modes, anchor, RootTTolerance));
            }
            for (int c = 0; c < 4; c++)
            {
                bindings.Add(EditorCurveBinding.FloatCurve("", typeof(Animator), HumanoidCurveNames.RootQ[c]));
                curves.Add(ReducedCurve(times, rootQ[c], modes, anchor, RootQTolerance));
            }
            var names = HumanoidCurveNames.MuscleProperty;
            for (int m = 0; m < muscleCount; m++)
            {
                bindings.Add(EditorCurveBinding.FloatCurve("", typeof(Animator), names[m]));
                curves.Add(ReducedCurve(times, muscles[m], modes, anchor, MuscleTolerance));
            }
            var values = new float[n];
            for (int e = 0; e < extras.Count; e++)
            {
                string path = AnimationUtility.CalculateTransformPath(extras[e], inst.root);
                for (int c = 0; c < 4; c++)
                {
                    for (int fi = 0; fi < n; fi++) values[fi] = extraRot[e][fi][c];
                    bindings.Add(EditorCurveBinding.FloatCurve(path, typeof(Transform), ClipBuilder.RotationProps[c]));
                    curves.Add(ReducedCurve(times, values, modes, anchor, ExtraRotTolerance));
                }
            }
            if (extras.Count > 0) report.Add($"人型でない骨 {extras.Count} 本は回転のカーブで書いた");
            if (applier.missing > 0) report.Add($"モデルに無い骨 {applier.missing} 本は無視");
            if (applier.hips == null && !string.IsNullOrEmpty(file.hips)) report.Add($"位置の骨 {file.hips} がモデルに無い");
            return true;
        }

        /// <summary>
        /// 人型でないモデル（Generic）: ポーズを骨に掛けて、骨ごとのローカルの回転のカーブにする。位置は hips（ページで位置も動かせる骨）だけ。
        /// ページはキーの間も毎フレームのポーズを書いてくるので、Unity の補間でもキーの間の形はページとそろう。
        /// </summary>
        static bool AddGenericPoseCurves(WebMotionFile file, ModelInstance inst, float fps, List<EditorCurveBinding> bindings, List<AnimationCurve> curves, List<string> report, out string message)
        {
            if (!FitRest(file, inst, out float scale, out float error, out int matched, out message)) return false;
            report.Add($"骨の位置の差 最大 {error * 1000f:0.0} mm（{matched} 本で照合、倍率 {scale:0.#####}）");

            var applier = new PoseApplier(file, inst, scale);
            var poses = new List<WebPose>(file.poses);
            poses.Sort((a, b) => a.frame.CompareTo(b.frame));
            int n = poses.Count;
            var times = new float[n];
            var modes = new KeyInterp[n];
            var bones = applier.placed;
            var rot = new Quaternion[bones.Count][];
            for (int e = 0; e < bones.Count; e++) rot[e] = new Quaternion[n];
            // 位置は、ページが動かした（キーを打った）ときだけ書く
            var hips = applier.hips != null && bones.Contains(applier.hips) ? applier.hips : null;
            var pos = hips != null ? new Vector3[n] : null;
            try
            {
                for (int fi = 0; fi < n; fi++)
                {
                    var p = poses[fi];
                    times[fi] = p.frame / fps;
                    modes[fi] = (KeyInterp)Mathf.Clamp(p.interp, 0, 2);
                    applier.Apply(p);
                    for (int e = 0; e < bones.Count; e++)
                    {
                        var lr = bones[e].localRotation;
                        if (fi > 0 && Quaternion.Dot(lr, rot[e][fi - 1]) < 0f) lr = new Quaternion(-lr.x, -lr.y, -lr.z, -lr.w);
                        rot[e][fi] = lr;
                    }
                    if (pos != null) pos[fi] = hips.localPosition;
                }
            }
            finally
            {
                inst.ApplyRest();
            }

            // 間引かないキー: HTML でキーを打ったフレーム、両端、Constant の区間の境目
            var anchor = new bool[n];
            for (int i = 0; i < n; i++)
                anchor[i] = poses[i].key != 0 || i == 0 || i == n - 1 || modes[i] == KeyInterp.Constant || (i > 0 && modes[i - 1] == KeyInterp.Constant);

            var values = new float[n];
            for (int e = 0; e < bones.Count; e++)
            {
                string path = AnimationUtility.CalculateTransformPath(bones[e], inst.root);
                for (int c = 0; c < 4; c++)
                {
                    for (int fi = 0; fi < n; fi++) values[fi] = rot[e][fi][c];
                    bindings.Add(EditorCurveBinding.FloatCurve(path, typeof(Transform), ClipBuilder.RotationProps[c]));
                    curves.Add(ReducedCurve(times, values, modes, anchor, ExtraRotTolerance));
                }
            }
            if (pos != null)
            {
                string path = AnimationUtility.CalculateTransformPath(hips, inst.root);
                // 許容差は m。ローカルの位置は親の大きさで割った値なので、許容差も割る（Armature ごと 100 倍のモデルなど）
                var ps = hips.parent != null ? hips.parent.lossyScale : Vector3.one;
                float parentScale = Mathf.Max(Mathf.Abs(ps.x), Mathf.Abs(ps.y), Mathf.Abs(ps.z), 1e-6f);
                for (int c = 0; c < 3; c++)
                {
                    for (int fi = 0; fi < n; fi++) values[fi] = pos[fi][c];
                    bindings.Add(EditorCurveBinding.FloatCurve(path, typeof(Transform), ClipBuilder.PositionProps[c]));
                    curves.Add(ReducedCurve(times, values, modes, anchor, RootTTolerance / parentScale));
                }
            }
            report.Add($"骨 {bones.Count} 本を回転のカーブで書いた" + (pos != null ? $"（{hips.name} は位置も）" : ""));
            if (applier.missing > 0) report.Add($"モデルに無い骨 {applier.missing} 本は無視");
            if (applier.hips == null && !string.IsNullOrEmpty(file.hips)) report.Add($"位置の骨 {file.hips} がモデルに無い");
            return true;
        }

        /// <summary>モデルに無いシェイプもそのまま書く（シーンのキャラの方にはあるかもしれないので）。数は報告する。</summary>
        static void AddShapeCurves(WebMotionFile file, ModelInstance inst, float fps, List<EditorCurveBinding> bindings, List<AnimationCurve> curves, List<string> report)
        {
            if (file.shapeCurves == null) return;
            int missing = 0, count = 0;
            foreach (var c in file.shapeCurves)
            {
                if (c == null || c.frames == null || c.values == null || c.frames.Length == 0 || c.values.Length < c.frames.Length) continue;
                int n = c.frames.Length;
                var times = new float[n];
                var modes = new KeyInterp[n];
                var anchor = new bool[n];
                for (int i = 0; i < n; i++)
                {
                    times[i] = c.frames[i] / fps;
                    modes[i] = (KeyInterp)Mathf.Clamp(c.interp != null && i < c.interp.Length ? c.interp[i] : 0, 0, 2);
                }
                for (int i = 0; i < n; i++)
                {
                    bool key = c.key == null || c.key.Length <= i || c.key[i] != 0;
                    anchor[i] = key || i == 0 || i == n - 1 || modes[i] == KeyInterp.Constant || (i > 0 && modes[i - 1] == KeyInterp.Constant);
                }
                var values = new float[n];
                Array.Copy(c.values, values, n);
                bindings.Add(EditorCurveBinding.FloatCurve(c.path ?? "", typeof(SkinnedMeshRenderer), "blendShape." + c.name));
                curves.Add(ReducedCurve(times, values, modes, anchor, ShapeTolerance));
                count++;
                if (!HasBlendShape(inst.root, c.path, c.name)) missing++;
            }
            if (count > 0) report.Add($"シェイプ {count} 個" + (missing > 0 ? $"（うちモデルに無いもの {missing} 個）" : ""));
        }

        public static bool HasBlendShape(Transform root, string path, string name)
        {
            var t = string.IsNullOrEmpty(path) ? root : root.Find(path);
            var smr = t != null ? t.GetComponent<SkinnedMeshRenderer>() : null;
            return smr != null && smr.sharedMesh != null && smr.sharedMesh.GetBlendShapeIndex(name) >= 0;
        }

        /// <summary>json のポーズを、モデルの骨に掛ける。回転は親から順に（子のワールドの向きは親を決めてから決める）。</summary>
        public sealed class PoseApplier
        {
            readonly ModelInstance inst;
            readonly float scale;
            readonly List<(int index, Transform t, int depth)> targets = new List<(int, Transform, int)>();
            /// <summary>回す骨（file.bones のうちモデルにある物）。親から順。</summary>
            public readonly List<Transform> placed = new List<Transform>();
            public readonly Transform hips;
            public readonly int missing;
            /// <summary>
            /// 回すけれどマッスルでは表せない骨（髪・しっぽ・耳など）。親から順。人型の骨の祖先（途中の骨）は入れない
            /// （Humanoid の再生で人型の骨の向きが二重に変わるため）。
            /// </summary>
            public readonly List<Transform> extras = new List<Transform>();

            public PoseApplier(WebMotionFile file, ModelInstance inst, float scale)
            {
                this.inst = inst;
                this.scale = scale;
                for (int i = 0; i < file.bones.Length; i++)
                {
                    if (inst.byName.TryGetValue(file.bones[i], out var t)) targets.Add((i, t, Depth(t, inst.root)));
                    else missing++;
                }
                targets.Sort((a, b) => a.depth.CompareTo(b.depth));
                var seen = new HashSet<Transform>();
                foreach (var (_, t, _) in targets) if (seen.Add(t)) placed.Add(t);
                inst.byName.TryGetValue(file.hips ?? "", out hips);
                foreach (var (_, t, _) in targets)
                {
                    if (inst.rig.indexOf.ContainsKey(t) || t == inst.root) continue;
                    bool ancestorOfHuman = false;
                    foreach (var hb in inst.rig.bones) if (hb.IsChildOf(t) && hb != t) { ancestorOfHuman = true; break; }
                    if (!ancestorOfHuman) extras.Add(t);
                }
            }

            public void Apply(WebPose p)
            {
                inst.ApplyRest();
                foreach (var (index, t, _) in targets)
                {
                    if (p.rot == null || p.rot.Length < index * 4 + 4) continue;
                    var d = MirrorQ(new Quaternion(p.rot[index * 4], p.rot[index * 4 + 1], p.rot[index * 4 + 2], p.rot[index * 4 + 3]));
                    t.rotation = Normalize(d * inst.restRot[t]);
                }
                if (hips != null && p.hipsPos != null && p.hipsPos.Length == 3)
                    hips.position = inst.restPos[hips] + MirrorV(new Vector3(p.hipsPos[0], p.hipsPos[1], p.hipsPos[2])) * scale;
            }
        }

        /// <summary>
        /// 毎フレームのキーのうち、前後のキーを直線で結んで tolerance 以内に収まるものを除く（Douglas-Peucker）。
        /// anchor のキーは必ず残す。Linear の区間だけが対象（Auto の区間は、キーの間を HTML が埋めていない）。
        /// </summary>
        public static AnimationCurve ReducedCurve(float[] times, float[] values, KeyInterp[] modes, bool[] anchor, float tolerance)
        {
            tolerance *= KeyReductionScale;
            int n = times.Length;
            var keep = new bool[n];
            int start = 0;
            for (int i = 0; i < n; i++)
            {
                if (!anchor[i] && modes[i] == KeyInterp.Linear && (i == 0 || modes[i - 1] == KeyInterp.Linear)) continue;
                keep[i] = true;
                if (i > start) Simplify(times, values, start, i, tolerance, keep);
                start = i;
            }
            var t = new List<float>();
            var v = new List<float>();
            var m = new List<KeyInterp>();
            for (int i = 0; i < n; i++)
            {
                if (!keep[i]) continue;
                t.Add(times[i]); v.Add(values[i]); m.Add(modes[i]);
            }
            return ClipBuilder.MakeCurve(t.ToArray(), v.ToArray(), m.ToArray());
        }

        static void Simplify(float[] times, float[] values, int a, int b, float tolerance, bool[] keep)
        {
            if (b - a < 2) return;
            float worst = 0f;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                float u = (times[i] - times[a]) / (times[b] - times[a]);
                float d = Mathf.Abs(values[a] + (values[b] - values[a]) * u - values[i]);
                if (d > worst) { worst = d; at = i; }
            }
            if (worst <= tolerance) return;
            keep[at] = true;
            Simplify(times, values, a, at, tolerance, keep);
            Simplify(times, values, at, b, tolerance, keep);
        }

        /// <summary>
        /// json の rest と、モデルの元のポーズの骨の位置を比べる（位置の骨からの相対）。倍率は最小二乗で出す。
        /// 合わなければ別のモデルか、向きの変換が違う。
        /// </summary>
        public static bool FitRest(WebMotionFile file, ModelInstance inst, out float scale, out float maxError, out int matched, out string message)
        {
            scale = 1f; maxError = 0f; matched = 0; message = null;
            if (file.restBones == null || file.rest == null || file.rest.Length < file.restBones.Length * 3) { message = "json に元のポーズがありません。"; return false; }
            int hipsIndex = Array.IndexOf(file.restBones, file.hips);
            Transform hipsT = null;
            if (hipsIndex < 0 || !inst.byName.TryGetValue(file.hips, out hipsT)) { hipsIndex = -1; hipsT = null; }

            Vector3 jsonOrigin = hipsIndex >= 0 ? RestAt(file, hipsIndex) : Vector3.zero;
            Vector3 unityOrigin = hipsT != null ? inst.restPos[hipsT] : Vector3.zero;
            var a = new List<Vector3>();
            var b = new List<Vector3>();
            for (int i = 0; i < file.restBones.Length; i++)
            {
                if (!inst.byName.TryGetValue(file.restBones[i], out var t)) continue;
                a.Add(MirrorV(RestAt(file, i) - jsonOrigin));
                b.Add(inst.restPos[t] - unityOrigin);
            }
            matched = a.Count;
            if (matched < 3) { message = "モデルと名前が合う骨がほとんどありません。別のモデルかもしれません。"; return false; }
            double ab = 0, aa = 0;
            for (int i = 0; i < matched; i++) { ab += Vector3.Dot(a[i], b[i]); aa += Vector3.Dot(a[i], a[i]); }
            scale = aa > 1e-12 ? (float)(ab / aa) : 1f;
            float size = 0f;
            for (int i = 0; i < matched; i++)
            {
                maxError = Mathf.Max(maxError, (a[i] * scale - b[i]).magnitude);
                size = Mathf.Max(size, b[i].magnitude);
            }
            if (scale <= 0f || maxError > size * RestTolerance)
            {
                message = $"骨の位置がモデルと合いません（最大 {maxError * 1000f:0} mm）。別のモデルかもしれません。";
                return false;
            }
            return true;
        }

        static Vector3 RestAt(WebMotionFile f, int i) => new Vector3(f.rest[i * 3], f.rest[i * 3 + 1], f.rest[i * 3 + 2]);

        static int Depth(Transform t, Transform root)
        {
            int d = 0;
            for (var p = t; p != null && p != root; p = p.parent) d++;
            return d;
        }

        // ----------------------------------------------------------------
        //  .anim → json
        // ----------------------------------------------------------------

        public static bool AnimToJson(string animPath, GameObject model, string outputPath, out string message)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(animPath);
            if (clip == null) { message = "クリップを読めません。"; return false; }
            using (var inst = ModelInstance.Create(model, out message))
            {
                if (inst == null) return false;
                var file = FromClip(clip, inst, out message);
                if (file == null) return false;
                file.model = Path.GetFileName(AssetDatabase.GetAssetPath(model));
                File.WriteAllText(outputPath, JsonUtility.ToJson(file));
            }
            EditorPrefs.SetString(LastModelKey, AssetDatabase.GetAssetPath(model));
            return true;
        }

        /// <summary>
        /// Humanoid のクリップを、キーのある時刻ごとに SetHumanPose で骨にして、元のポーズからの差分にする。
        /// ルートモーションはポーズに焼き込んだ扱い（RootT / RootQ がそのまま体の位置）。クリップのミラーなどの設定は使わない。
        /// </summary>
        public static WebMotionFile FromClip(AnimationClip clip, ModelInstance inst, out string message)
        {
            if (inst.rig.kind == RigKind.Generic) return FromGenericClip(clip, inst, out message);
            message = null;
            float fps = clip.frameRate > 0 ? clip.frameRate : 30f;
            int last = Mathf.Max(1, Mathf.RoundToInt(clip.length * fps));

            var muscleIndex = new Dictionary<string, int>();
            var names = HumanoidCurveNames.MuscleProperty;
            for (int m = 0; m < names.Length; m++) muscleIndex[names[m]] = m;
            var muscleCurves = new AnimationCurve[names.Length];
            var rootT = new AnimationCurve[3];
            var rootQ = new AnimationCurve[4];
            var frames = new SortedDictionary<int, KeyInterp>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(Animator) || b.path != "" || !HumanoidCurveNames.IsPoseCurve(b.propertyName)) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                int ti = Array.IndexOf(HumanoidCurveNames.RootT, b.propertyName);
                int qi = Array.IndexOf(HumanoidCurveNames.RootQ, b.propertyName);
                if (ti >= 0) rootT[ti] = curve;
                else if (qi >= 0) rootQ[qi] = curve;
                else if (muscleIndex.TryGetValue(b.propertyName, out int mi)) muscleCurves[mi] = curve;
                for (int k = 0; k < curve.length; k++)
                {
                    int f = Mathf.Clamp(Mathf.RoundToInt(curve.keys[k].time * fps), 0, last);
                    var mode = ModeOf(curve, k);
                    // 同じフレームに違う指定があれば Constant > Linear > Auto（ClipBuilder と同じ）
                    if (!frames.TryGetValue(f, out var m0) || (int)mode > (int)m0) frames[f] = mode;
                }
            }
            // 人型でない骨（髪・しっぽなど）の回転のカーブ
            var extraCurves = new Dictionary<Transform, AnimationCurve[]>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(Transform) || !b.propertyName.StartsWith("m_LocalRotation.")) continue;
                var t = inst.root.Find(b.path);
                if (t == null || inst.rig.indexOf.ContainsKey(t) || IsAncestorOfHuman(inst, t)) continue;
                int c = "xyzw".IndexOf(b.propertyName[b.propertyName.Length - 1]);
                if (c < 0) continue;
                if (!extraCurves.TryGetValue(t, out var arr)) extraCurves[t] = arr = new AnimationCurve[4];
                arr[c] = AnimationUtility.GetEditorCurve(clip, b);
                foreach (var k in arr[c].keys)
                {
                    int f = Mathf.Clamp(Mathf.RoundToInt(k.time * fps), 0, last);
                    if (!frames.ContainsKey(f)) frames[f] = KeyInterp.Auto;
                }
            }
            var extras = new List<Transform>(extraCurves.Keys);
            extras.Sort((a, b) => Depth(a, inst.root).CompareTo(Depth(b, inst.root)));

            var shapeCurves = ShapeCurvesOf(clip, fps, last);
            if (frames.Count == 0 && shapeCurves.Count == 0) { message = "Humanoid のカーブもシェイプキーもありません。"; return null; }

            var humanBones = new List<Transform>(inst.rig.bones);
            int humanCount = humanBones.Count;
            humanBones.AddRange(extras);
            var hipsT = inst.rig.bones[inst.rig.hipsIndex];
            var file = ModelHeader(inst);
            file.fps = fps;
            file.frameCount = last;
            file.loop = AnimationUtility.GetAnimationClipSettings(clip).loopTime;
            file.bones = new string[humanBones.Count];
            for (int i = 0; i < humanBones.Count; i++) file.bones[i] = humanBones[i].name;

            var poses = new List<WebPose>();
            var hp = new HumanPose { muscles = new float[HumanTrait.MuscleCount] };
            try
            {
                foreach (var kv in frames)
                {
                    float t = kv.Key / fps;
                    inst.ApplyRest();
                    for (int m = 0; m < hp.muscles.Length; m++) hp.muscles[m] = muscleCurves[m] != null ? muscleCurves[m].Evaluate(t) : 0f;
                    hp.bodyPosition = new Vector3(Eval(rootT[0], t, 0f), Eval(rootT[1], t, 1f), Eval(rootT[2], t, 0f));
                    hp.bodyRotation = Normalize(new Quaternion(Eval(rootQ[0], t, 0f), Eval(rootQ[1], t, 0f), Eval(rootQ[2], t, 0f), Eval(rootQ[3], t, 1f)));
                    // 再生したときの姿（ねじりを上下の骨に分けたあと）。人型でない骨の向きと、腰の位置はここから取る
                    inst.rig.SetHumanPose(ref hp);
                    foreach (var et in extras)
                    {
                        var arr = extraCurves[et];
                        var lr = et.localRotation;
                        et.localRotation = Normalize(new Quaternion(Eval(arr[0], t, lr.x), Eval(arr[1], t, lr.y), Eval(arr[2], t, lr.z), Eval(arr[3], t, lr.w)));
                    }
                    var pose = new WebPose { frame = kv.Key, interp = (int)kv.Value, rot = new float[humanBones.Count * 4] };
                    void Put(int i)
                    {
                        var tr = humanBones[i];
                        var d = MirrorQ(Normalize(tr.rotation * Quaternion.Inverse(inst.restRot[tr])));
                        pose.rot[i * 4] = d.x; pose.rot[i * 4 + 1] = d.y; pose.rot[i * 4 + 2] = d.z; pose.rot[i * 4 + 3] = d.w;
                    }
                    for (int i = humanCount; i < humanBones.Count; i++) Put(i);
                    var dp = MirrorV(hipsT.position - inst.restPos[hipsT]);
                    pose.hipsPos = new[] { dp.x, dp.y, dp.z };

                    // 人型の骨は、ねじりを分ける前の姿で渡す。分けたあとの骨を渡すと、まっすぐな腕・脚では
                    // もう一度マッスルにしたときに違う値になる（Unity 自身が往復で変わる）
                    inst.ApplyRest();
                    inst.SetIdealPose(ref hp);
                    for (int i = 0; i < humanCount; i++) Put(i);
                    poses.Add(pose);
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            file.poses = poses.ToArray();
            file.shapeCurves = shapeCurves.ToArray();
            return file;
        }

        /// <summary>
        /// 人型でないモデル（Generic）のクリップ。骨の回転（クォータニオンかオイラー角）と、hips の位置のカーブを、
        /// キーのある時刻ごとに骨に掛けて、元のポーズからの差分にする。ほかの骨の位置のカーブは読まない（ページは位置を hips だけで持つ）。
        /// </summary>
        static WebMotionFile FromGenericClip(AnimationClip clip, ModelInstance inst, out string message)
        {
            message = null;
            var rig = inst.rig;
            float fps = clip.frameRate > 0 ? clip.frameRate : 30f;
            int last = Mathf.Max(1, Mathf.RoundToInt(clip.length * fps));
            var hipsT = rig.hipsIndex >= 0 ? rig.bones[rig.hipsIndex] : null;

            var quatCurves = new Dictionary<Transform, AnimationCurve[]>();
            var eulerCurves = new Dictionary<Transform, AnimationCurve[]>();
            AnimationCurve[] posCurves = null;
            var frames = new SortedDictionary<int, KeyInterp>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(Transform) || string.IsNullOrEmpty(b.path)) continue;
                var t = inst.root.Find(b.path);
                if (t == null || !rig.indexOf.ContainsKey(t)) continue;
                string prop = b.propertyName;
                int dot = prop.LastIndexOf('.');
                int c = dot >= 0 && dot == prop.Length - 2 ? "xyzw".IndexOf(prop[prop.Length - 1]) : -1;
                if (c < 0) continue;
                string head = prop.Substring(0, dot);
                AnimationCurve[] arr;
                if (head == "m_LocalRotation")
                {
                    if (!quatCurves.TryGetValue(t, out arr)) quatCurves[t] = arr = new AnimationCurve[4];
                }
                else if (head.StartsWith("localEulerAngles") && c < 3)
                {
                    if (!eulerCurves.TryGetValue(t, out arr)) eulerCurves[t] = arr = new AnimationCurve[3];
                }
                else if (head == "m_LocalPosition" && t == hipsT && c < 3) arr = posCurves ?? (posCurves = new AnimationCurve[3]);
                else continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                if (curve == null) continue;
                arr[c] = curve;
                for (int k = 0; k < curve.length; k++)
                {
                    int f = Mathf.Clamp(Mathf.RoundToInt(curve.keys[k].time * fps), 0, last);
                    var mode = ModeOf(curve, k);
                    // 同じフレームに違う指定があれば Constant > Linear > Auto（人型のときと同じ）
                    if (!frames.TryGetValue(f, out var m0) || (int)mode > (int)m0) frames[f] = mode;
                }
            }
            var shapeCurves = ShapeCurvesOf(clip, fps, last);
            if (frames.Count == 0 && shapeCurves.Count == 0) { message = "骨のカーブもシェイプキーもありません。"; return null; }

            // 回っている骨（親から順）
            var bones = new List<Transform>();
            foreach (var t in rig.bones) if (quatCurves.ContainsKey(t) || eulerCurves.ContainsKey(t)) bones.Add(t);
            var file = ModelHeader(inst);
            file.fps = fps;
            file.frameCount = last;
            file.loop = AnimationUtility.GetAnimationClipSettings(clip).loopTime;
            file.bones = new string[bones.Count];
            for (int i = 0; i < bones.Count; i++) file.bones[i] = bones[i].name;

            var poses = new List<WebPose>();
            try
            {
                foreach (var kv in frames)
                {
                    float t = kv.Key / fps;
                    inst.ApplyRest();
                    foreach (var q in quatCurves)
                    {
                        var a = q.Value;
                        var lr = q.Key.localRotation;
                        q.Key.localRotation = Normalize(new Quaternion(Eval(a[0], t, lr.x), Eval(a[1], t, lr.y), Eval(a[2], t, lr.z), Eval(a[3], t, lr.w)));
                    }
                    foreach (var e in eulerCurves)
                    {
                        var a = e.Value;
                        var le = e.Key.localEulerAngles;
                        e.Key.localEulerAngles = new Vector3(Eval(a[0], t, le.x), Eval(a[1], t, le.y), Eval(a[2], t, le.z));
                    }
                    if (posCurves != null)
                    {
                        var lp = hipsT.localPosition;
                        hipsT.localPosition = new Vector3(Eval(posCurves[0], t, lp.x), Eval(posCurves[1], t, lp.y), Eval(posCurves[2], t, lp.z));
                    }
                    var pose = new WebPose { frame = kv.Key, interp = (int)kv.Value, rot = new float[bones.Count * 4] };
                    for (int i = 0; i < bones.Count; i++)
                    {
                        var tr = bones[i];
                        var d = MirrorQ(Normalize(tr.rotation * Quaternion.Inverse(inst.restRot[tr])));
                        pose.rot[i * 4] = d.x; pose.rot[i * 4 + 1] = d.y; pose.rot[i * 4 + 2] = d.z; pose.rot[i * 4 + 3] = d.w;
                    }
                    if (hipsT != null)
                    {
                        var dp = MirrorV(hipsT.position - inst.restPos[hipsT]);
                        pose.hipsPos = new[] { dp.x, dp.y, dp.z };
                    }
                    poses.Add(pose);
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            file.poses = poses.ToArray();
            file.shapeCurves = shapeCurves.ToArray();
            return file;
        }

        /// <summary>シェイプキーのカーブ（キーのフレームごとの値とつなぎ方）。</summary>
        static List<WebShapeCurve> ShapeCurvesOf(AnimationClip clip, float fps, int last)
        {
            var shapeCurves = new List<WebShapeCurve>();
            foreach (var b in AnimationUtility.GetCurveBindings(clip))
            {
                if (b.type != typeof(SkinnedMeshRenderer) || !b.propertyName.StartsWith("blendShape.")) continue;
                var curve = AnimationUtility.GetEditorCurve(clip, b);
                var fl = new List<int>();
                var vl = new List<float>();
                var il = new List<int>();
                for (int k = 0; k < curve.length; k++)
                {
                    int f = Mathf.Clamp(Mathf.RoundToInt(curve.keys[k].time * fps), 0, last);
                    if (fl.Count > 0 && fl[fl.Count - 1] == f) continue;
                    fl.Add(f);
                    vl.Add(curve.keys[k].value);
                    il.Add((int)ModeOf(curve, k));
                }
                shapeCurves.Add(new WebShapeCurve
                {
                    path = b.path, name = b.propertyName.Substring("blendShape.".Length),
                    frames = fl.ToArray(), values = vl.ToArray(), interp = il.ToArray(),
                });
            }
            return shapeCurves;
        }

        static float Eval(AnimationCurve c, float t, float fallback) => c != null ? c.Evaluate(t) : fallback;

        public static bool IsAncestorOfHuman(ModelInstance inst, Transform t)
        {
            foreach (var hb in inst.rig.bones) if (hb != t && hb.IsChildOf(t)) return true;
            return false;
        }

        /// <summary>
        /// モデルの情報（元のポーズの骨の位置、人型の骨の対応、マッスルの回転軸）。ポーズは入れない。
        /// 人型でないモデルは、元のポーズの骨の位置と、位置も動かす骨（hips）だけ。
        /// </summary>
        public static WebMotionFile ModelHeader(ModelInstance inst)
        {
            var rig = inst.rig;
            var file = new WebMotionFile
            {
                model = inst.modelFileName,
                rig = rig.kind.ToString(),
                restFrom = "unity",
                hips = rig.hipsIndex >= 0 ? rig.bones[rig.hipsIndex].name : "",
                bones = new string[0],
                poses = new WebPose[0],
            };
            var human = new List<string>();
            for (int i = 0; i < inst.rig.Count; i++)
                if (inst.rig.humanBone[i] != HumanBodyBones.LastBone) human.Add(inst.rig.humanBone[i] + ":" + inst.rig.bones[i].name);
            file.human = human.ToArray();

            var restBones = new List<string>();
            var rest = new List<float>();
            var seen = new HashSet<string>();
            foreach (var t in inst.all)
            {
                if (t == inst.root || !seen.Add(t.name)) continue;
                restBones.Add(t.name);
                var p = MirrorV(inst.restPos[t]);
                rest.Add(p.x); rest.Add(p.y); rest.Add(p.z);
            }
            file.restBones = restBones.ToArray();
            file.rest = rest.ToArray();
            if (rig.kind != RigKind.Humanoid) return file;
            file.axes = MeasureAxes(inst);
            var hd = inst.rig.animator.avatar.humanDescription;
            file.twist = new[] { hd.upperArmTwist, hd.lowerArmTwist, hd.upperLegTwist, hd.lowerLegTwist };
            file.unityRest = MeasureUnityRest(inst);
            file.zeroPose = MeasureZeroPose(inst);
            file.playOffset = MeasurePlayOffsets(inst);
            return file;
        }

        // ----------------------------------------------------------------
        //  骨の回転 → マッスル・RootT・RootQ の式に要る数値
        //  式は Unity の実物と比べて確かめた（README の「.anim を直接書く仕組み」）:
        //    ローカル回転 = pre × SwingTwist(符号 × マッスル × 可動範囲) × post の逆（0.000° で一致）
        //    重心 = 腰の位置 + Σ 骨の回転 × 一定のずれ（当てはめ。0.2 mm 以内）
        //    体の向き = 腰の骨の向きから、上 → 右 → 上 の順に最短の回転で合わせた枠（0.05° 以内）
        // ----------------------------------------------------------------

        static readonly System.Reflection.BindingFlags HiddenMethod =
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        static bool AvatarCall<T>(Avatar avatar, string name, int humanId, out T value)
        {
            value = default;
            var m = typeof(Avatar).GetMethod(name, HiddenMethod);
            if (m == null) return false;
            value = (T)m.Invoke(avatar, new object[] { humanId });
            return true;
        }

        static float[] Arr(Quaternion q) => new[] { q.x, q.y, q.z, q.w };
        static float[] Arr(Vector3 v) => new[] { v.x, v.y, v.z };

        /// <summary>
        /// 体の向きの枠（bodyOffset を掛ける前）。腰の骨の向き（元のポーズからの差分）から始めて、
        /// 上向き（腕の付け根の中点 − 脚の付け根の中点）→ 右向き（左右の差の和）→ 上向き、の順に最短の回転で合わせる。
        /// </summary>
        public static Quaternion BodyFrame(Quaternion hipsDelta, Vector3 leftLeg, Vector3 rightLeg, Vector3 leftArm, Vector3 rightArm)
        {
            var up = ((leftArm + rightArm) - (leftLeg + rightLeg)).normalized;
            var right = ((rightLeg - leftLeg) + (rightArm - leftArm)).normalized;
            var f = hipsDelta;
            f = Quaternion.FromToRotation(f * Vector3.up, up) * f;
            f = Quaternion.FromToRotation(f * Vector3.right, right) * f;
            f = Quaternion.FromToRotation(f * Vector3.up, up) * f;
            return f;
        }

        public static WebMuscleSpace MeasureMuscleSpace(ModelInstance inst)
        {
            var rig = inst.rig;
            var avatar = rig.animator.avatar;
            var space = new WebMuscleSpace { humanScale = rig.animator.humanScale, names = HumanoidCurveNames.MuscleProperty };
            var overrides = new Dictionary<string, HumanLimit>();
            foreach (var h in avatar.humanDescription.human) if (!h.limit.useDefaultValues) overrides[h.humanName] = h.limit;

            inst.ApplyRest();
            var list = new List<WebMuscleBone>();
            for (int i = 0; i < rig.Count; i++)
            {
                int hb = (int)rig.humanBone[i];
                var t = rig.bones[i];
                if (!AvatarCall(avatar, "GetPreRotation", hb, out Quaternion pre) || !AvatarCall(avatar, "GetPostRotation", hb, out Quaternion post)
                    || !AvatarCall(avatar, "GetLimitSign", hb, out Vector3 sign)) return null; // この Unity には無い
                Vector3 lo = Vector3.zero, hi = Vector3.zero;
                var muscle = new int[3];
                for (int d = 0; d < 3; d++)
                {
                    muscle[d] = HumanTrait.MuscleFromBone(hb, d);
                    if (muscle[d] < 0) continue;
                    lo[d] = HumanTrait.GetMuscleDefaultMin(muscle[d]);
                    hi[d] = HumanTrait.GetMuscleDefaultMax(muscle[d]);
                }
                if (overrides.TryGetValue(HumanTrait.BoneName[hb], out var lim)) { lo = lim.min; hi = lim.max; }
                list.Add(new WebMuscleBone
                {
                    bone = t.name, human = rig.humanBone[i].ToString(), parent = t.parent != null && t.parent != inst.root ? t.parent.name : "",
                    pre = Arr(pre), post = Arr(post), sign = Arr(sign), min = Arr(lo), max = Arr(hi), muscle = muscle,
                    restRot = Arr(inst.restRot[t]), parentRestRot = Arr(t.parent != null ? inst.restRot[t.parent] : Quaternion.identity),
                    restPos = Arr(inst.restPos[t]), mass = new float[3],
                });
            }
            space.bones = list.ToArray();
            var others = new List<WebOtherBone>();
            foreach (var t in inst.all)
            {
                if (t == inst.root || rig.indexOf.ContainsKey(t)) continue;
                others.Add(new WebOtherBone { bone = t.name, parent = t.parent != null && t.parent != inst.root ? t.parent.name : "", restRot = Arr(inst.restRot[t]) });
            }
            space.others = others.ToArray();
            FitBody(inst, space);
            inst.ApplyRest();
            return space;
        }

        /// <summary>乱数のポーズを Unity に組ませて、重心のずれと体の向きの一定のずれを当てはめる。</summary>
        static void FitBody(ModelInstance inst, WebMuscleSpace space)
        {
            var rig = inst.rig;
            int Idx(HumanBodyBones hb) => rig.IndexOfHuman(hb);
            int hips = rig.hipsIndex, ll = Idx(HumanBodyBones.LeftUpperLeg), rl = Idx(HumanBodyBones.RightUpperLeg), la = Idx(HumanBodyBones.LeftUpperArm), ra = Idx(HumanBodyBones.RightUpperArm);
            // 重心に関わる骨（指・目・あご・つま先は質量が無い）
            var fit = new List<int>();
            for (int i = 0; i < rig.Count; i++)
            {
                var hb = rig.humanBone[i];
                if ((hb >= HumanBodyBones.LeftThumbProximal && hb <= HumanBodyBones.RightLittleDistal) || hb == HumanBodyBones.LeftEye || hb == HumanBodyBones.RightEye
                    || hb == HumanBodyBones.Jaw || hb == HumanBodyBones.LeftToes || hb == HumanBodyBones.RightToes) continue;
                fit.Add(i);
            }
            int n = fit.Count * 3;
            var ata = new double[n, n];
            var aty = new double[n];
            const int Samples = 400;
            var rows = new List<(Quaternion[] rot, Vector3 y, Quaternion frame, Quaternion body)>();
            var rnd = new System.Random(20261002);
            float R(float a, float b) => a + (b - a) * (float)rnd.NextDouble();
            float scale = rig.animator.humanScale;
            var hipsRest = inst.restRot[rig.bones[hips]];
            for (int k = 0; k < Samples; k++)
            {
                inst.ApplyRest();
                var hp = new HumanPose();
                rig.GetHumanPose(ref hp);
                float amp = k < 80 ? 0.3f : 0.9f;
                for (int m = 0; m < hp.muscles.Length; m++) hp.muscles[m] = R(-amp, amp);
                hp.bodyPosition = new Vector3(R(-1, 1), R(0.5f, 1.5f), R(-1, 1));
                hp.bodyRotation = k % 5 == 0 ? Quaternion.identity : Normalize(new Quaternion(R(-1, 1), R(-1, 1), R(-1, 1), R(-1, 1)));
                inst.ApplyRest();
                rig.SetHumanPose(ref hp);
                var got = new HumanPose();
                rig.GetHumanPose(ref got);
                var rot = new Quaternion[fit.Count];
                for (int b = 0; b < fit.Count; b++) rot[b] = rig.bones[fit[b]].rotation;
                var y = got.bodyPosition * scale - rig.bones[hips].position;
                var frame = BodyFrame(rig.bones[hips].rotation * Quaternion.Inverse(hipsRest), rig.bones[ll].position, rig.bones[rl].position, rig.bones[la].position, rig.bones[ra].position);
                rows.Add((rot, y, frame, got.bodyRotation));
                // 1 つのポーズが 3 つの式になる（x, y, z）。未知数は骨ごとのずれ d の 3 成分
                for (int r = 0; r < 3; r++)
                {
                    var a = new double[n];
                    for (int b = 0; b < fit.Count; b++)
                    {
                        // 回転行列の r 行目 = (rot * 各軸) の r 成分
                        a[b * 3] = (rot[b] * Vector3.right)[r];
                        a[b * 3 + 1] = (rot[b] * Vector3.up)[r];
                        a[b * 3 + 2] = (rot[b] * Vector3.forward)[r];
                    }
                    for (int i = 0; i < n; i++)
                    {
                        if (a[i] == 0.0) continue;
                        aty[i] += a[i] * y[r];
                        for (int j = 0; j < n; j++) ata[i, j] += a[i] * a[j];
                    }
                }
            }
            var d = SolveLinear(ata, aty);
            for (int b = 0; b < fit.Count; b++)
                space.bones[fit[b]].mass = new[] { (float)d[b * 3], (float)d[b * 3 + 1], (float)d[b * 3 + 2] };

            // 体の向きの一定のずれ（枠の逆 × Unity の体の向き、の平均）
            var sum = Vector4.zero;
            Quaternion first = Quaternion.identity;
            for (int k = 0; k < rows.Count; k++)
            {
                var c = Quaternion.Inverse(rows[k].frame) * rows[k].body;
                if (k == 0) first = c;
                if (Quaternion.Dot(c, first) < 0f) c = new Quaternion(-c.x, -c.y, -c.z, -c.w);
                sum += new Vector4(c.x, c.y, c.z, c.w);
            }
            var offset = Normalize(new Quaternion(sum.x, sum.y, sum.z, sum.w));
            space.bodyOffset = Arr(offset);
            foreach (var row in rows)
            {
                var p = Vector3.zero;
                for (int b = 0; b < fit.Count; b++) p += row.rot[b] * new Vector3((float)d[b * 3], (float)d[b * 3 + 1], (float)d[b * 3 + 2]);
                space.bodyPosError = Mathf.Max(space.bodyPosError, Vector3.Distance(p, row.y));
                space.bodyRotError = Mathf.Max(space.bodyRotError, Quaternion.Angle(row.frame * offset, row.body));
            }
        }

        /// <summary>連立一次方程式（ガウスの消去法、部分ピボット）。</summary>
        static double[] SolveLinear(double[,] a, double[] b)
        {
            int n = b.Length;
            for (int c = 0; c < n; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[pivot, c])) pivot = r;
                if (Math.Abs(a[pivot, c]) < 1e-12) continue; // 効かない未知数は 0 のまま
                if (pivot != c)
                {
                    for (int k = 0; k < n; k++) { double t = a[c, k]; a[c, k] = a[pivot, k]; a[pivot, k] = t; }
                    double tb = b[c]; b[c] = b[pivot]; b[pivot] = tb;
                }
                for (int r = c + 1; r < n; r++)
                {
                    double f = a[r, c] / a[c, c];
                    if (f == 0.0) continue;
                    for (int k = c; k < n; k++) a[r, k] -= f * a[c, k];
                    b[r] -= f * b[c];
                }
            }
            var x = new double[n];
            for (int c = n - 1; c >= 0; c--)
            {
                if (Math.Abs(a[c, c]) < 1e-12) continue;
                double v = b[c];
                for (int k = c + 1; k < n; k++) v -= a[c, k] * x[k];
                x[c] = v / a[c, c];
            }
            return x;
        }

        /// <summary>元のポーズを GetHumanPose → SetHumanPose したときの、人型の骨のローカルの位置の動き（0.01 mm 超のもの）。腰は RootT が決めるので入れない。</summary>
        public static WebPlayOffset[] MeasurePlayOffsets(ModelInstance inst)
        {
            var list = new List<WebPlayOffset>();
            var rig = inst.rig;
            inst.ApplyRest();
            var restLocal = new Vector3[rig.Count];
            for (int i = 0; i < rig.Count; i++) restLocal[i] = rig.bones[i].localPosition;
            var hp = new HumanPose();
            rig.GetHumanPose(ref hp);
            try
            {
                rig.SetHumanPose(ref hp);
                for (int i = 0; i < rig.Count; i++)
                {
                    var t = rig.bones[i];
                    if (i == rig.hipsIndex || t.parent == null) continue;
                    var delta = t.localPosition - restLocal[i];
                    if (delta.magnitude < 0.00001f) continue;
                    list.Add(new WebPlayOffset { bone = t.name, d = Arr(inst.restRot[t.parent] * delta) });
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            return list.ToArray();
        }

        /// <summary>マッスルを全部 0 にした姿の、人型の骨の向き（元のポーズからの差分）。</summary>
        public static WebRestRot[] MeasureZeroPose(ModelInstance inst)
        {
            var list = new List<WebRestRot>();
            var rig = inst.rig;
            inst.ApplyRest();
            var hp = new HumanPose();
            rig.GetHumanPose(ref hp);
            for (int m = 0; m < hp.muscles.Length; m++) hp.muscles[m] = 0f;
            try
            {
                rig.SetHumanPose(ref hp);
                foreach (var t in rig.bones)
                {
                    var m = MirrorQ(Normalize(t.rotation * Quaternion.Inverse(inst.restRot[t])));
                    list.Add(new WebRestRot { bone = t.name, q = new[] { m.x, m.y, m.z, m.w } });
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            return list.ToArray();
        }

        /// <summary>元のポーズを GetHumanPose → SetHumanPose したときに、骨の向きが変わる分（0.05° を超えるものだけ）。</summary>
        public static WebRestRot[] MeasureUnityRest(ModelInstance inst)
        {
            var list = new List<WebRestRot>();
            var rig = inst.rig;
            inst.ApplyRest();
            var hp = new HumanPose();
            rig.GetHumanPose(ref hp);
            try
            {
                rig.SetHumanPose(ref hp);
                foreach (var t in rig.bones)
                {
                    var d = Normalize(t.rotation * Quaternion.Inverse(inst.restRot[t]));
                    if (Quaternion.Angle(d, Quaternion.identity) < 0.05f) continue;
                    var m = MirrorQ(d);
                    list.Add(new WebRestRot { bone = t.name, q = new[] { m.x, m.y, m.z, m.w } });
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            return list.ToArray();
        }

        /// <summary>
        /// 元のポーズから、マッスルを 1 つだけ少し動かして、その骨のローカルの回転の軸を測る（ワールドの向き、three.js の向き）。
        /// Humanoid の軸は Avatar の T ポーズなどから決まり、骨の形からは正確に推測できないので、実物を測る。
        /// </summary>
        public static WebAxes[] MeasureAxes(ModelInstance inst)
        {
            var list = new List<WebAxes>();
            var rig = inst.rig;
            var baseHp = new HumanPose();
            inst.ApplyRest();
            rig.GetHumanPose(ref baseHp);
            try
            {
                for (int i = 0; i < rig.Count; i++)
                {
                    var hb = rig.humanBone[i];
                    if (hb == HumanBodyBones.LastBone) continue;
                    var t = rig.bones[i];
                    var axes = new List<float>();
                    for (int dof = 0; dof < 3; dof++)
                    {
                        int m = HumanTrait.MuscleFromBone((int)hb, dof);
                        if (m < 0) continue;
                        var hp = new HumanPose { bodyPosition = baseHp.bodyPosition, bodyRotation = baseHp.bodyRotation, muscles = (float[])baseHp.muscles.Clone() };
                        inst.ApplyRest();
                        rig.SetHumanPose(ref hp);
                        var before = t.localRotation;
                        hp.muscles[m] += 0.2f;
                        inst.ApplyRest();
                        rig.SetHumanPose(ref hp);
                        (t.localRotation * Quaternion.Inverse(before)).ToAngleAxis(out _, out Vector3 axis);
                        var w = MirrorV(t.parent.rotation * axis).normalized;
                        axes.Add(w.x); axes.Add(w.y); axes.Add(w.z);
                    }
                    if (axes.Count > 0) list.Add(new WebAxes { bone = t.name, axes = axes.ToArray() });
                }
            }
            finally
            {
                inst.ApplyRest();
            }
            return list.ToArray();
        }

        static KeyInterp ModeOf(AnimationCurve curve, int k)
        {
            if (k >= curve.length - 1) return KeyInterp.Auto;
            switch (AnimationUtility.GetKeyRightTangentMode(curve, k))
            {
                case AnimationUtility.TangentMode.Linear: return KeyInterp.Linear;
                case AnimationUtility.TangentMode.Constant: return KeyInterp.Constant;
                default: return KeyInterp.Auto;
            }
        }

        // ----------------------------------------------------------------
        //  向き（Unity ⇔ three.js は X の反転）
        // ----------------------------------------------------------------

        public static Vector3 MirrorV(Vector3 v) => new Vector3(-v.x, v.y, v.z);
        public static Quaternion MirrorQ(Quaternion q) => new Quaternion(q.x, -q.y, -q.z, q.w);

        static Quaternion Normalize(Quaternion q)
        {
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return m > 1e-8f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
        }

        // ----------------------------------------------------------------
        //  変換用のモデル（プレビューシーンに置くので、開いているシーンは汚れない）
        // ----------------------------------------------------------------

        public sealed class ModelInstance : IDisposable
        {
            Scene scene;
            public GameObject go;
            public Transform root;
            public string modelFileName;
            public MotionRig rig;
            /// <summary>ルート以下の全部。親が先。</summary>
            public readonly List<Transform> all = new List<Transform>();
            /// <summary>名前 → Transform（同じ名前が複数あれば、階層で先のもの）。</summary>
            public readonly Dictionary<string, Transform> byName = new Dictionary<string, Transform>();
            public readonly Dictionary<Transform, Quaternion> restRot = new Dictionary<Transform, Quaternion>();
            public readonly Dictionary<Transform, Vector3> restPos = new Dictionary<Transform, Vector3>();
            Quaternion[] restLocalRot;
            Vector3[] restLocalPos;

            public static ModelInstance Create(GameObject model, out string error)
            {
                error = null;
                if (model == null) { error = "モデルがありません。"; return null; }
                var inst = new ModelInstance();
                inst.scene = EditorSceneManager.NewPreviewScene();
                inst.go = (GameObject)PrefabUtility.InstantiatePrefab(model, inst.scene);
                if (inst.go == null) { inst.Dispose(); error = "モデルを置けません。"; return null; }
                inst.root = inst.go.transform;
                inst.modelFileName = Path.GetFileName(AssetDatabase.GetAssetPath(model));
                inst.root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                inst.rig = MotionRig.Create(inst.go, out error);
                if (inst.rig == null) { inst.Dispose(); return null; }

                inst.all.AddRange(inst.go.GetComponentsInChildren<Transform>(true));
                inst.restLocalRot = new Quaternion[inst.all.Count];
                inst.restLocalPos = new Vector3[inst.all.Count];
                for (int i = 0; i < inst.all.Count; i++)
                {
                    var t = inst.all[i];
                    inst.restLocalRot[i] = t.localRotation;
                    inst.restLocalPos[i] = t.localPosition;
                    inst.restRot[t] = t.rotation;
                    inst.restPos[t] = t.position;
                    if (t != inst.root && !inst.byName.ContainsKey(t.name)) inst.byName[t.name] = t;
                }
                return inst;
            }

            public void ApplyRest()
            {
                for (int i = 0; i < all.Count; i++)
                {
                    all[i].localRotation = restLocalRot[i];
                    all[i].localPosition = restLocalPos[i];
                }
            }

            Avatar idealAvatar;
            HumanPoseHandler idealHandler;

            /// <summary>
            /// ねじりを上下の骨に分けない設定の Avatar で SetHumanPose する。作れなければ普通の SetHumanPose。
            /// </summary>
            public void SetIdealPose(ref HumanPose pose)
            {
                if (idealHandler == null)
                {
                    var hd = rig.animator.avatar.humanDescription;
                    // 上腕・太ももはねじりを全部自分で持ち、前腕・すねのねじりは全部手首・足首が持つ形。
                    // この形の骨は、まっすぐな腕・脚でも GetHumanPose で同じマッスルに戻る（肘・膝の所に相対のねじりが無いので、割り振りに迷わない）
                    hd.upperArmTwist = hd.upperLegTwist = 0f;
                    hd.lowerArmTwist = hd.lowerLegTwist = 1f;
                    var saved = MotionRig.CaptureAll(root);
                    idealAvatar = AvatarBuilder.BuildHumanAvatar(go, hd);
                    MotionRig.RestoreAll(root, saved);
                    if (idealAvatar != null && idealAvatar.isValid && idealAvatar.isHuman) idealHandler = new HumanPoseHandler(idealAvatar, root);
                }
                if (idealHandler == null) { rig.SetHumanPose(ref pose); return; }
                root.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                idealHandler.SetHumanPose(ref pose);
            }

            public bool HasIdealPose => idealHandler != null;

            public void Dispose()
            {
                idealHandler?.Dispose();
                idealHandler = null;
                if (idealAvatar != null) Object.DestroyImmediate(idealAvatar);
                rig?.Dispose();
                rig = null;
                if (go != null) Object.DestroyImmediate(go);
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
