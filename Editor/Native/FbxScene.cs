using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MotionTool.Native
{
    /// <summary>
    /// FBXLoader r170 の parseConnections・parseDeformers・parseModels・buildSkeleton・parseScene・generateTransform を、
    /// 骨組み（MtNode）とメッシュの置き場所・シェイプキーの名前だけ写したもの。頂点やマテリアルは読まない（表示は Unity のメッシュを使う）。
    /// </summary>
    public static class FbxScene
    {
        sealed class Rel { public double ID; public object relationship; }
        sealed class Conn { public readonly List<Rel> parents = new List<Rel>(), children = new List<Rel>(); }

        sealed class TransformData
        {
            public int inheritType;
            public bool hasInherit;
            public string eulerOrder;
            public double[] translation, preRotation, rotation, postRotation, scale, scalingOffset, scalingPivot, rotationOffset, rotationPivot;
            public M4 parentMatrix, parentMatrixWorld;
        }

        public sealed class MeshInfo
        {
            public MtNode node;
            /// <summary>シェイプキーの名前（morphTargetDictionary の番号の順）。無ければ null</summary>
            public List<string> shapes;
        }

        public sealed class Result
        {
            public MtNode group;
            public List<MeshInfo> meshes = new List<MeshInfo>();
            public double unitScaleFactor = double.NaN;
        }

        static readonly Regex Reserved = new Regex("[\\[\\]\\.:\\/]");
        public static string SanitizeNodeName(string n) => Reserved.Replace(Regex.Replace(n, "\\s", "_"), "");

        static double Num(object o) => o is double d ? d : o is bool b ? (b ? 1 : 0) : double.NaN;
        static double[] Arr(object o)
        {
            if (o is object[] a) { var r = new double[a.Length]; for (int i = 0; i < a.Length; i++) r[i] = Num(a[i]); return r; }
            if (o is double[] d) return d;
            return null;
        }

        public static Result Load(byte[] bytes)
        {
            var tree = FbxReader.Parse(bytes);
            var objects = tree.Obj("Objects") ?? new JsObj();

            // parseConnections
            var connections = new Dictionary<double, Conn>();
            if (tree.Obj("Connections")?.Get("connections") is List<List<object>> raw)
            {
                foreach (var rc in raw)
                {
                    double from = Num(rc[0]), to = Num(rc[1]);
                    object rel = rc.Count > 2 ? rc[2] : null;
                    if (!connections.TryGetValue(from, out var cf)) connections[from] = cf = new Conn();
                    cf.parents.Add(new Rel { ID = to, relationship = rel });
                    if (!connections.TryGetValue(to, out var ct)) connections[to] = ct = new Conn();
                    ct.children.Add(new Rel { ID = from, relationship = rel });
                }
            }
            Conn ConnOf(double id) => connections.TryGetValue(id, out var c) ? c : new Conn();

            // parseDeformers（スキンの骨と、シェイプキーの名前）
            var skeletons = new List<KeyValuePair<string, List<double>>>(); // ID → rawBones の ID
            var morphTargets = new Dictionary<double, List<KeyValuePair<string, double>>>(); // BlendShape の ID → (名前, geoID)
            var deformers = objects.Obj("Deformer");
            if (deformers != null)
            {
                foreach (var key in deformers.Keys())
                {
                    if (!(deformers.Get(key) is JsObj dn)) continue;
                    var rels = ConnOf(double.Parse(key, System.Globalization.CultureInfo.InvariantCulture));
                    string at = dn.Get("attrType") as string;
                    if (at == "Skin")
                    {
                        var bones = new List<double>();
                        foreach (var ch in rels.children)
                        {
                            var bn = deformers.Obj(JsObj.NumKey(ch.ID));
                            if (bn == null || (bn.Get("attrType") as string) != "Cluster") continue;
                            bones.Add(ch.ID);
                        }
                        skeletons.Add(new KeyValuePair<string, List<double>>(key, bones));
                    }
                    else if (at == "BlendShape")
                    {
                        var targets = new List<KeyValuePair<string, double>>();
                        bool bad = false;
                        foreach (var ch in rels.children)
                        {
                            var mt = deformers.Obj(JsObj.NumKey(ch.ID));
                            if (mt == null) continue;
                            if ((mt.Get("attrType") as string) != "BlendShapeChannel") { bad = true; break; }
                            double geo = double.NaN;
                            foreach (var c2 in ConnOf(ch.ID).children) if (c2.relationship == null) { geo = c2.ID; break; }
                            targets.Add(new KeyValuePair<string, double>(mt.Get("attrName") as string ?? "", geo));
                        }
                        // parseMorphTargets は BlendShapeChannel でない物があると undefined を返す（rawTargets が無い）
                        morphTargets[double.Parse(key, System.Globalization.CultureInfo.InvariantCulture)] = bad ? null : targets;
                    }
                }
            }

            // 形状（メッシュのシェイプキーの名前だけ）
            var geometries = objects.Obj("Geometry");
            var modelNodes = objects.Obj("Model") ?? new JsObj();
            var geoShapes = new Dictionary<double, List<string>>();
            var geoIds = new HashSet<double>();
            if (geometries != null)
            {
                foreach (var key in geometries.Keys())
                {
                    if (!(geometries.Get(key) is JsObj gn)) continue;
                    double gid = double.Parse(key, System.Globalization.CultureInfo.InvariantCulture);
                    var rels = ConnOf(gid);
                    if ((gn.Get("attrType") as string) != "Mesh") { geoIds.Add(gid); continue; }
                    bool hasModel = false;
                    foreach (var p in rels.parents) if (modelNodes.Has(JsObj.NumKey(p.ID))) { hasModel = true; break; }
                    if (!hasModel) continue; // parseMeshGeometry が undefined を返す（geometryMap には undefined が入る）
                    geoIds.Add(gid);
                    var mts = new List<List<KeyValuePair<string, double>>>();
                    foreach (var ch in rels.children) if (morphTargets.TryGetValue(ch.ID, out var mt)) mts.Add(mt);
                    if (mts.Count == 0) continue;
                    var names = new List<string>();
                    foreach (var mt in mts)
                    {
                        if (mt == null) continue;
                        foreach (var t in mt) if (geometries.Has(JsObj.NumKey(t.Value))) names.Add(t.Key);
                    }
                    geoShapes[gid] = names;
                }
            }

            // parseModels
            var modelMap = new List<KeyValuePair<double, MtNode>>();
            var modelById = new Dictionary<double, MtNode>();
            var meshInfos = new Dictionary<MtNode, MeshInfo>();
            foreach (var key in modelNodes.Keys())
            {
                if (!(modelNodes.Get(key) is JsObj node)) continue;
                double id = ParseInt(key);
                var rels = ConnOf(id);
                string attrName = node.Get("attrName") as string;
                MtNode model = BuildSkeleton(rels, skeletons, id, attrName);
                if (model == null)
                {
                    string at = node.Get("attrType") as string;
                    switch (at)
                    {
                        case "Camera": model = new MtNode { kind = "Camera" }; break;
                        case "Light": model = new MtNode { kind = "Light" }; break;
                        case "Mesh":
                        {
                            model = new MtNode { isMesh = true, kind = "Mesh" };
                            List<string> shapes = null;
                            foreach (var ch in rels.children) if (geoShapes.TryGetValue(ch.ID, out var s)) shapes = s;
                            meshInfos[model] = new MeshInfo { node = model, shapes = shapes };
                            break;
                        }
                        case "NurbsCurve": model = new MtNode { kind = "Line" }; break;
                        case "LimbNode": case "Root": model = MtNode.Bone(); break;
                        default: model = MtNode.Group(); break;
                    }
                    model.name = !string.IsNullOrEmpty(attrName) ? SanitizeNodeName(attrName) : "";
                    model.originalName = attrName;
                    model.ID = id;
                }
                model.transformData = GetTransformData(node);
                if (!modelById.ContainsKey(id)) modelMap.Add(new KeyValuePair<double, MtNode>(id, model));
                else
                {
                    // Map.set は同じキーなら順番を変えずに中身だけ差し替える
                    int at2 = modelMap.FindIndex(kv => kv.Key == id);
                    modelMap[at2] = new KeyValuePair<double, MtNode>(id, model);
                }
                modelById[id] = model;
            }

            // parseScene
            var sceneGraph = MtNode.Group();
            foreach (var kv in modelMap)
            {
                var model = kv.Value;
                foreach (var pc in ConnOf(model.ID).parents)
                    if (modelById.TryGetValue(pc.ID, out var parent)) parent.Add(model);
                if (model.parent == null) sceneGraph.Add(model);
            }
            var gs = tree.Obj("GlobalSettings");
            var result = new Result();
            if (gs != null)
            {
                if (gs.Obj("AmbientColor") is JsObj ac)
                {
                    var c = Arr(ac.Get("value"));
                    if (c != null && (c[0] != 0 || c[1] != 0 || c[2] != 0)) sceneGraph.Add(new MtNode { kind = "AmbientLight" });
                }
                if (gs.Obj("UnitScaleFactor") is JsObj us) result.unitScaleFactor = Num(us.Get("value"));
            }
            sceneGraph.Traverse(n =>
            {
                if (n.transformData is TransformData td)
                {
                    if (n.parent != null) { td.parentMatrix = n.parent.matrix; td.parentMatrixWorld = n.parent.matrixWorld; }
                    var t = GenerateTransform(td);
                    n.ApplyMatrix4(t);
                    n.UpdateWorldMatrix(false, false);
                }
            });
            if (sceneGraph.children.Count == 1 && sceneGraph.children[0].isGroup) sceneGraph = sceneGraph.children[0];
            result.group = sceneGraph;
            sceneGraph.Traverse(n => { if (n.isMesh && meshInfos.TryGetValue(n, out var mi)) result.meshes.Add(mi); });
            return result;
        }

        static double ParseInt(string s) => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

        static MtNode BuildSkeleton(Conn rels, List<KeyValuePair<string, List<double>>> skeletons, double id, string name)
        {
            MtNode bone = null;
            foreach (var parent in rels.parents)
            {
                foreach (var sk in skeletons)
                {
                    foreach (var rawId in sk.Value)
                    {
                        if (rawId != parent.ID) continue;
                        var sub = bone;
                        bone = MtNode.Bone();
                        bone.name = !string.IsNullOrEmpty(name) ? SanitizeNodeName(name) : "";
                        bone.originalName = name;
                        bone.ID = id;
                        if (sub != null) bone.Add(sub);
                    }
                }
            }
            return bone;
        }

        static string GetEulerOrder(double order)
        {
            string[] enums = { "ZYX", "YZX", "XZY", "ZXY", "YXZ", "XYZ" };
            int o = double.IsNaN(order) ? 0 : (int)order;
            if (o == 6) return enums[0];
            return o >= 0 && o < enums.Length ? enums[o] : null;
        }

        static TransformData GetTransformData(JsObj n)
        {
            var td = new TransformData();
            double V(string k) => n.Obj(k) is JsObj p ? Num(p.Get("value")) : double.NaN;
            double[] A(string k) => n.Obj(k) is JsObj p ? Arr(p.Get("value")) : null;
            if (n.Has("InheritType")) { td.hasInherit = true; td.inheritType = (int)V("InheritType"); }
            td.eulerOrder = n.Has("RotationOrder") ? GetEulerOrder(V("RotationOrder")) : GetEulerOrder(0);
            td.translation = A("Lcl_Translation");
            td.preRotation = A("PreRotation");
            td.rotation = A("Lcl_Rotation");
            td.postRotation = A("PostRotation");
            td.scale = A("Lcl_Scaling");
            td.scalingOffset = A("ScalingOffset");
            td.scalingPivot = A("ScalingPivot");
            td.rotationOffset = A("RotationOffset");
            td.rotationPivot = A("RotationPivot");
            return td;
        }

        static Euler EulerOf(double[] deg, string order) => new Euler(MathU.DegToRad(deg[0]), MathU.DegToRad(deg[1]), MathU.DegToRad(deg[2]), order);

        static M4 GenerateTransform(TransformData td)
        {
            var lTranslationM = new M4(); var lPreRotationM = new M4(); var lRotationM = new M4(); var lPostRotationM = new M4();
            var lScalingM = new M4(); var lScalingPivotM = new M4(); var lScalingOffsetM = new M4(); var lRotationOffsetM = new M4(); var lRotationPivotM = new M4();
            var lParentGX = new M4(); var lParentLX = new M4(); var lGlobalT = new M4();
            int inheritType = td.hasInherit ? td.inheritType : 0;
            var tmp = new V3();
            if (td.translation != null) lTranslationM.SetPosition(tmp.FromArray(td.translation));
            string def = GetEulerOrder(0);
            if (td.preRotation != null) lPreRotationM.MakeRotationFromEuler(EulerOf(td.preRotation, def));
            if (td.rotation != null) lRotationM.MakeRotationFromEuler(EulerOf(td.rotation, td.eulerOrder ?? def));
            if (td.postRotation != null) { lPostRotationM.MakeRotationFromEuler(EulerOf(td.postRotation, def)); lPostRotationM.Invert(); }
            if (td.scale != null) lScalingM.Scale(tmp.FromArray(td.scale));
            if (td.scalingOffset != null) lScalingOffsetM.SetPosition(tmp.FromArray(td.scalingOffset));
            if (td.scalingPivot != null) lScalingPivotM.SetPosition(tmp.FromArray(td.scalingPivot));
            if (td.rotationOffset != null) lRotationOffsetM.SetPosition(tmp.FromArray(td.rotationOffset));
            if (td.rotationPivot != null) lRotationPivotM.SetPosition(tmp.FromArray(td.rotationPivot));
            if (td.parentMatrixWorld != null) { lParentLX.Copy(td.parentMatrix); lParentGX.Copy(td.parentMatrixWorld); }

            var lLRM = lPreRotationM.Clone().Multiply(lRotationM).Multiply(lPostRotationM);
            var lParentGRM = new M4().ExtractRotation(lParentGX);
            var lParentTM = new M4().CopyPosition(lParentGX);
            var lParentGRSM = lParentTM.Clone().Invert().Multiply(lParentGX);
            var lParentGSM = lParentGRM.Clone().Invert().Multiply(lParentGRSM);
            var lLSM = lScalingM;
            var lGlobalRS = new M4();
            if (inheritType == 0) lGlobalRS.Copy(lParentGRM).Multiply(lLRM).Multiply(lParentGSM).Multiply(lLSM);
            else if (inheritType == 1) lGlobalRS.Copy(lParentGRM).Multiply(lParentGSM).Multiply(lLRM).Multiply(lLSM);
            else
            {
                var lParentLSM = new M4().Scale(new V3().SetFromMatrixScale(lParentLX));
                var inv = lParentLSM.Clone().Invert();
                var noLocal = lParentGSM.Clone().Multiply(inv);
                lGlobalRS.Copy(lParentGRM).Multiply(lLRM).Multiply(noLocal).Multiply(lLSM);
            }
            var lRotationPivotM_inv = lRotationPivotM.Clone().Invert();
            var lScalingPivotM_inv = lScalingPivotM.Clone().Invert();
            var lTransform = lTranslationM.Clone().Multiply(lRotationOffsetM).Multiply(lRotationPivotM).Multiply(lPreRotationM).Multiply(lRotationM)
                .Multiply(lPostRotationM).Multiply(lRotationPivotM_inv).Multiply(lScalingOffsetM).Multiply(lScalingPivotM).Multiply(lScalingM).Multiply(lScalingPivotM_inv);
            var local = new M4().CopyPosition(lTransform);
            var gTrans = lParentGX.Clone().Multiply(local);
            lGlobalT.CopyPosition(gTrans);
            lTransform = lGlobalT.Clone().Multiply(lGlobalRS);
            lTransform.Premultiply(lParentGX.Invert());
            return lTransform;
        }
    }
}
