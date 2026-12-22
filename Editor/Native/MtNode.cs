using System;
using System.Collections.Generic;

namespace MotionTool.Native
{
    /// <summary>three.js の Object3D の、骨組みに使う所だけ（位置・回転・大きさ・親子）。</summary>
    public class MtNode
    {
        public string name = "";
        public string originalName;
        public double ID = double.NaN;
        public bool isBone, isGroup, isMesh;
        public string kind = "Object3D";
        public MtNode parent;
        public readonly List<MtNode> children = new List<MtNode>();
        public V3 position = new V3(), scale = new V3(1, 1, 1);
        public Q quaternion = new Q();
        public M4 matrix = new M4(), matrixWorld = new M4();
        public bool matrixAutoUpdate = true;
        public bool visible = true;
        public object transformData;
        public object tag;

        public static MtNode Bone() => new MtNode { isBone = true, kind = "Bone" };
        public static MtNode Group() => new MtNode { isGroup = true, kind = "Group" };

        public string Name => originalName ?? name;
        public string NameOr => !string.IsNullOrEmpty(originalName) ? originalName : name;

        public MtNode Add(MtNode o)
        {
            if (o == this) return this;
            o.parent?.Remove(o);
            o.parent = this;
            children.Add(o);
            return this;
        }
        public MtNode Remove(MtNode o)
        {
            int i = children.IndexOf(o);
            if (i >= 0) { o.parent = null; children.RemoveAt(i); }
            return this;
        }
        public MtNode Attach(MtNode o)
        {
            UpdateWorldMatrix(true, false);
            var m1 = matrixWorld.Clone().Invert();
            if (o.parent != null) { o.parent.UpdateWorldMatrix(true, false); m1.Multiply(o.parent.matrixWorld); }
            o.ApplyMatrix4(m1);
            o.parent?.Remove(o);
            o.parent = this;
            children.Add(o);
            o.UpdateWorldMatrix(false, true);
            return this;
        }
        public void UpdateMatrix() => matrix.Compose(position, quaternion, scale);
        public void UpdateMatrixWorld(bool force = false)
        {
            if (matrixAutoUpdate) UpdateMatrix();
            if (parent == null) matrixWorld.Copy(matrix);
            else matrixWorld.MultiplyMatrices(parent.matrixWorld, matrix);
            for (int i = 0; i < children.Count; i++) children[i].UpdateMatrixWorld(true);
        }
        public void UpdateWorldMatrix(bool updateParents, bool updateChildren)
        {
            if (updateParents && parent != null) parent.UpdateWorldMatrix(true, false);
            if (matrixAutoUpdate) UpdateMatrix();
            if (parent == null) matrixWorld.Copy(matrix);
            else matrixWorld.MultiplyMatrices(parent.matrixWorld, matrix);
            if (updateChildren) for (int i = 0; i < children.Count; i++) children[i].UpdateWorldMatrix(false, true);
        }
        public void ApplyMatrix4(M4 m)
        {
            if (matrixAutoUpdate) UpdateMatrix();
            matrix.Premultiply(m);
            matrix.Decompose(position, quaternion, scale);
        }
        public Q GetWorldQuaternion(Q target)
        {
            UpdateWorldMatrix(true, false);
            matrixWorld.Decompose(new V3(), target, new V3());
            return target;
        }
        public V3 GetWorldPosition(V3 target)
        {
            UpdateWorldMatrix(true, false);
            return target.SetFromMatrixPosition(matrixWorld);
        }
        public V3 GetWorldScale(V3 target)
        {
            UpdateWorldMatrix(true, false);
            matrixWorld.Decompose(new V3(), new Q(), target);
            return target;
        }
        public void Traverse(Action<MtNode> f)
        {
            f(this);
            for (int i = 0, n = children.Count; i < n; i++) children[i].Traverse(f);
        }
        public MtNode GetObjectByName(string n)
        {
            if (name == n) return this;
            foreach (var c in children) { var r = c.GetObjectByName(n); if (r != null) return r; }
            return null;
        }
        public override string ToString() => $"{kind}({NameOr})";
    }
}
