using System;
using System.Collections.Generic;

namespace MotionTool.Native
{
    /// <summary>three.js の MeshBasicMaterial / LineBasicMaterial のうち、色と不透明度だけ（同じ物を使い回すところも元と同じ）</summary>
    public sealed class GMat
    {
        public double r = 1, g = 1, b = 1, opacity = 1;
        public double[] _color;
        public double _opacity;
        public GMat Clone() => new GMat { r = r, g = g, b = b, opacity = opacity };
        public GMat Hex(int hex) { r = ((hex >> 16) & 255) / 255.0; g = ((hex >> 8) & 255) / 255.0; b = (hex & 255) / 255.0; return this; }
        public GMat Op(double o) { opacity = o; return this; }
    }

    /// <summary>ギズモの部品 1 つ（three.js の Mesh / Line）</summary>
    public sealed class GHandle
    {
        public string name, tag;
        public Geo geo;
        public bool isLine;
        public GMat mat;
        public V3 position = new V3(), scale = new V3(1, 1, 1);
        public Q quaternion = new Q();
        public bool visible = true;
        public M4 matrixWorld = new M4();
        public Pickable pick;
        public void UpdateMatrix() { matrixWorld.Compose(position, quaternion, scale); if (pick != null) { pick.matrixWorld.Copy(matrixWorld); pick.visible = visible; } }
    }

    public sealed class GGroup
    {
        public bool visible = true;
        public readonly List<GHandle> children = new List<GHandle>();
    }

    /// <summary>
    /// three.js r170 の TransformControls をそのまま移した物。ポインターの座標は -1〜1（getPointer と同じ）。
    /// 描くのは呼ぶ側（visible の部品を、matrixWorld で）。
    /// </summary>
    public sealed class TransformControls
    {
        public Camera camera;
        public MtNode @object;
        bool _enabled = true;
        public bool enabled { get => _enabled; set => _enabled = value; }
        public string axis;
        public string mode = "translate";
        public double? translationSnap, rotationSnap, scaleSnap;
        public string space = "world";
        public double size = 1;
        bool _dragging;
        public bool dragging { get => _dragging; set { if (_dragging != value) { _dragging = value; draggingChanged?.Invoke(value); } } }
        public bool showX = true, showY = true, showZ = true;
        public double minX = double.NegativeInfinity, maxX = double.PositiveInfinity, minY = double.NegativeInfinity, maxY = double.PositiveInfinity, minZ = double.NegativeInfinity, maxZ = double.PositiveInfinity;

        public V3 worldPosition = new V3(), worldPositionStart = new V3();
        public Q worldQuaternion = new Q(), worldQuaternionStart = new Q();
        public V3 cameraPosition = new V3();
        public Q cameraQuaternion = new Q();
        public V3 pointStart = new V3(), pointEnd = new V3(), rotationAxis = new V3();
        public double rotationAngle = 0;
        public V3 eye = new V3();

        V3 _offset = new V3(), _startNorm = new V3(), _endNorm = new V3(), _cameraScale = new V3();
        V3 _parentPosition = new V3(), _parentScale = new V3();
        Q _parentQuaternion = new Q(), _parentQuaternionInv = new Q();
        V3 _worldScaleStart = new V3(), _worldScale = new V3();
        Q _worldQuaternionInv = new Q();
        V3 _positionStart = new V3(), _scaleStart = new V3();
        Q _quaternionStart = new Q();

        public event Action mouseDown, mouseUp, objectChange, change;
        public event Action<bool> draggingChanged;

        public bool rootVisible;
        public readonly Dictionary<string, GGroup> gizmo = new Dictionary<string, GGroup>(), picker = new Dictionary<string, GGroup>(), helper = new Dictionary<string, GGroup>();
        public readonly Pickable plane;

        readonly Raycaster _raycaster = new Raycaster();
        static readonly Dictionary<string, V3> _unit = new Dictionary<string, V3> { ["X"] = new V3(1, 0, 0), ["Y"] = new V3(0, 1, 0), ["Z"] = new V3(0, 0, 1) };

        public TransformControls(Camera cam)
        {
            camera = cam;
            plane = new Pickable { name = "plane", geo = Geo.Plane(100000, 100000, 2, 2), doubleSide = true };
            BuildGizmo();
        }

        // ---------------- 形（TransformControlsGizmo の constructor） ----------------

        sealed class Def
        {
            public Geo geo; public bool line; public GMat mat; public double[] p, r, s; public string tag;
            public Def(Geo g, GMat m, double[] p = null, double[] r = null, double[] s = null, string tag = null, bool line = false) { geo = g; mat = m; this.p = p; this.r = r; this.s = s; this.tag = tag; this.line = line; }
        }

        void BuildGizmo()
        {
            var gizmoMaterial = new GMat();
            var gizmoLineMaterial = new GMat();
            var matInvisible = gizmoMaterial.Clone().Op(0.15);
            var matHelper = gizmoLineMaterial.Clone().Op(0.5);
            var matRed = gizmoMaterial.Clone().Hex(0xff0000);
            var matGreen = gizmoMaterial.Clone().Hex(0x00ff00);
            var matBlue = gizmoMaterial.Clone().Hex(0x0000ff);
            var matRedTransparent = gizmoMaterial.Clone().Hex(0xff0000).Op(0.5);
            var matGreenTransparent = gizmoMaterial.Clone().Hex(0x00ff00).Op(0.5);
            var matBlueTransparent = gizmoMaterial.Clone().Hex(0x0000ff).Op(0.5);
            var matWhiteTransparent = gizmoMaterial.Clone().Op(0.25);
            var matYellowTransparent = gizmoMaterial.Clone().Hex(0xffff00).Op(0.25);
            var matYellow = gizmoMaterial.Clone().Hex(0xffff00);
            var matGray = gizmoMaterial.Clone().Hex(0x787878);

            var arrowGeometry = Geo.Cylinder(0, 0.04, 0.1, 12).Translate(0, 0.05, 0);
            var scaleHandleGeometry = Geo.Box(0.08, 0.08, 0.08).Translate(0, 0.04, 0);
            var lineGeometry = new Geo { pos = new float[] { 0, 0, 0, 1, 0, 0 } };
            var lineGeometry2 = Geo.Cylinder(0.0075, 0.0075, 0.5, 3).Translate(0, 0.25, 0);
            Geo CircleGeometry(double radius, double arc) => Geo.Torus(radius, 0.0075, 3, 64, arc * Math.PI * 2).RotateY(Math.PI / 2).RotateX(Math.PI / 2);
            Geo TranslateHelperGeometry() => new Geo { pos = new float[] { 0, 0, 0, 1, 1, 1 } };
            double PI = Math.PI;
            double[] A(params double[] v) => v;

            var gizmoTranslate = new List<(string, Def[])>
            {
                ("X", new[] { new Def(arrowGeometry, matRed, A(0.5, 0, 0), A(0, 0, -PI / 2)), new Def(arrowGeometry, matRed, A(-0.5, 0, 0), A(0, 0, PI / 2)), new Def(lineGeometry2, matRed, A(0, 0, 0), A(0, 0, -PI / 2)) }),
                ("Y", new[] { new Def(arrowGeometry, matGreen, A(0, 0.5, 0)), new Def(arrowGeometry, matGreen, A(0, -0.5, 0), A(PI, 0, 0)), new Def(lineGeometry2, matGreen) }),
                ("Z", new[] { new Def(arrowGeometry, matBlue, A(0, 0, 0.5), A(PI / 2, 0, 0)), new Def(arrowGeometry, matBlue, A(0, 0, -0.5), A(-PI / 2, 0, 0)), new Def(lineGeometry2, matBlue, null, A(PI / 2, 0, 0)) }),
                ("XYZ", new[] { new Def(Geo.Octahedron(0.1, 0), matWhiteTransparent.Clone(), A(0, 0, 0)) }),
                ("XY", new[] { new Def(Geo.Box(0.15, 0.15, 0.01), matBlueTransparent.Clone(), A(0.15, 0.15, 0)) }),
                ("YZ", new[] { new Def(Geo.Box(0.15, 0.15, 0.01), matRedTransparent.Clone(), A(0, 0.15, 0.15), A(0, PI / 2, 0)) }),
                ("XZ", new[] { new Def(Geo.Box(0.15, 0.15, 0.01), matGreenTransparent.Clone(), A(0.15, 0, 0.15), A(-PI / 2, 0, 0)) }),
            };
            Geo Cone() => Geo.Cylinder(0.2, 0, 0.6, 4);
            var pickerTranslate = new List<(string, Def[])>
            {
                ("X", new[] { new Def(Cone(), matInvisible, A(0.3, 0, 0), A(0, 0, -PI / 2)), new Def(Cone(), matInvisible, A(-0.3, 0, 0), A(0, 0, PI / 2)) }),
                ("Y", new[] { new Def(Cone(), matInvisible, A(0, 0.3, 0)), new Def(Cone(), matInvisible, A(0, -0.3, 0), A(0, 0, PI)) }),
                ("Z", new[] { new Def(Cone(), matInvisible, A(0, 0, 0.3), A(PI / 2, 0, 0)), new Def(Cone(), matInvisible, A(0, 0, -0.3), A(-PI / 2, 0, 0)) }),
                ("XYZ", new[] { new Def(Geo.Octahedron(0.2, 0), matInvisible) }),
                ("XY", new[] { new Def(Geo.Box(0.2, 0.2, 0.01), matInvisible, A(0.15, 0.15, 0)) }),
                ("YZ", new[] { new Def(Geo.Box(0.2, 0.2, 0.01), matInvisible, A(0, 0.15, 0.15), A(0, PI / 2, 0)) }),
                ("XZ", new[] { new Def(Geo.Box(0.2, 0.2, 0.01), matInvisible, A(0.15, 0, 0.15), A(-PI / 2, 0, 0)) }),
            };
            var helperTranslate = new List<(string, Def[])>
            {
                ("START", new[] { new Def(Geo.Octahedron(0.01, 2), matHelper, null, null, null, "helper") }),
                ("END", new[] { new Def(Geo.Octahedron(0.01, 2), matHelper, null, null, null, "helper") }),
                ("DELTA", new[] { new Def(TranslateHelperGeometry(), matHelper, null, null, null, "helper", true) }),
                ("X", new[] { new Def(lineGeometry, matHelper.Clone(), A(-1e3, 0, 0), null, A(1e6, 1, 1), "helper", true) }),
                ("Y", new[] { new Def(lineGeometry, matHelper.Clone(), A(0, -1e3, 0), A(0, 0, PI / 2), A(1e6, 1, 1), "helper", true) }),
                ("Z", new[] { new Def(lineGeometry, matHelper.Clone(), A(0, 0, -1e3), A(0, -PI / 2, 0), A(1e6, 1, 1), "helper", true) }),
            };
            var gizmoRotate = new List<(string, Def[])>
            {
                ("XYZE", new[] { new Def(CircleGeometry(0.5, 1), matGray, null, A(0, PI / 2, 0)) }),
                ("X", new[] { new Def(CircleGeometry(0.5, 0.5), matRed) }),
                ("Y", new[] { new Def(CircleGeometry(0.5, 0.5), matGreen, null, A(0, 0, -PI / 2)) }),
                ("Z", new[] { new Def(CircleGeometry(0.5, 0.5), matBlue, null, A(0, PI / 2, 0)) }),
                ("E", new[] { new Def(CircleGeometry(0.75, 1), matYellowTransparent, null, A(0, PI / 2, 0)) }),
            };
            var helperRotate = new List<(string, Def[])>
            {
                ("AXIS", new[] { new Def(lineGeometry, matHelper.Clone(), A(-1e3, 0, 0), null, A(1e6, 1, 1), "helper", true) }),
            };
            var pickerRotate = new List<(string, Def[])>
            {
                ("XYZE", new[] { new Def(Geo.Sphere(0.25, 10, 8), matInvisible) }),
                ("X", new[] { new Def(Geo.Torus(0.5, 0.1, 4, 24, PI * 2), matInvisible, A(0, 0, 0), A(0, -PI / 2, -PI / 2)) }),
                ("Y", new[] { new Def(Geo.Torus(0.5, 0.1, 4, 24, PI * 2), matInvisible, A(0, 0, 0), A(PI / 2, 0, 0)) }),
                ("Z", new[] { new Def(Geo.Torus(0.5, 0.1, 4, 24, PI * 2), matInvisible, A(0, 0, 0), A(0, 0, -PI / 2)) }),
                ("E", new[] { new Def(Geo.Torus(0.75, 0.1, 2, 24, PI * 2), matInvisible) }),
            };

            GGroup Setup(List<(string, Def[])> map)
            {
                var g = new GGroup();
                foreach (var (name, defs) in map)
                    for (int i = defs.Length; i-- > 0;)
                    {
                        var d = defs[i];
                        var h = new GHandle { name = name, tag = d.tag, isLine = d.line, mat = d.mat };
                        var pos = d.p != null ? new V3(d.p[0], d.p[1], d.p[2]) : new V3();
                        var q = d.r != null ? new Q().SetFromEuler(new Euler(d.r[0], d.r[1], d.r[2])) : new Q();
                        var s = d.s != null ? new V3(d.s[0], d.s[1], d.s[2]) : new V3(1, 1, 1);
                        h.geo = d.geo.Clone().ApplyMatrix4(new M4().Compose(pos, q, s));
                        if (!d.line) h.pick = new Pickable { name = name, tag = d.tag, geo = h.geo, user = h };
                        g.children.Add(h);
                    }
                return g;
            }
            gizmo["translate"] = Setup(gizmoTranslate);
            gizmo["rotate"] = Setup(gizmoRotate);
            gizmo["scale"] = new GGroup();
            picker["translate"] = Setup(pickerTranslate);
            picker["rotate"] = Setup(pickerRotate);
            picker["scale"] = new GGroup();
            helper["translate"] = Setup(helperTranslate);
            helper["rotate"] = Setup(helperRotate);
            helper["scale"] = new GGroup();
            picker["translate"].visible = false;
            picker["rotate"].visible = false;
            picker["scale"].visible = false;
        }

        // ---------------- 操作（TransformControls） ----------------

        public void Attach(MtNode o) { @object = o; rootVisible = true; }
        public void Detach() { @object = null; axis = null; rootVisible = false; }
        public void SetMode(string m) => mode = m;
        public void SetSpace(string s) => space = s;
        public void SetSize(double s) => size = s;

        static Hit IntersectObjectWithRay(IEnumerable<Pickable> objs, Raycaster rc, bool includeInvisible)
        {
            foreach (var h in rc.Intersect(objs)) if (h.obj.visible || includeInvisible) return h;
            return null;
        }
        IEnumerable<Pickable> Pickers(string m) { foreach (var h in picker[m].children) if (h.pick != null) yield return h.pick; }

        public void PointerHover(double? px, double? py)
        {
            if (@object == null || dragging) return;
            if (px != null) _raycaster.SetFromCamera(px.Value, py.Value, camera);
            var hit = IntersectObjectWithRay(Pickers(mode), _raycaster, false);
            axis = hit != null ? hit.obj.name : null;
        }

        public void PointerDown(double? px, double? py, int button)
        {
            if (@object == null || dragging || (px != null && button != 0)) return;
            if (axis != null)
            {
                if (px != null) _raycaster.SetFromCamera(px.Value, py.Value, camera);
                var planeIntersect = IntersectObjectWithRay(new[] { plane }, _raycaster, true);
                if (planeIntersect != null)
                {
                    @object.UpdateMatrixWorld();
                    @object.parent.UpdateMatrixWorld();
                    _positionStart.Copy(@object.position);
                    _quaternionStart.Copy(@object.quaternion);
                    _scaleStart.Copy(@object.scale);
                    @object.matrixWorld.Decompose(worldPositionStart, worldQuaternionStart, _worldScaleStart);
                    pointStart.Copy(planeIntersect.point).Sub(worldPositionStart);
                }
                dragging = true;
                mouseDown?.Invoke();
            }
        }

        public void PointerMove(double? px, double? py, int button)
        {
            string ax = axis, md = mode, sp = space;
            var obj = @object;
            if (md == "scale") sp = "local";
            else if (ax == "E" || ax == "XYZE" || ax == "XYZ") sp = "world";
            if (obj == null || ax == null || !dragging || (px != null && button != -1)) return;
            if (px != null) _raycaster.SetFromCamera(px.Value, py.Value, camera);
            var planeIntersect = IntersectObjectWithRay(new[] { plane }, _raycaster, true);
            if (planeIntersect == null) return;
            pointEnd.Copy(planeIntersect.point).Sub(worldPositionStart);
            var tmpV = new V3(); var tmpQ = new Q();
            if (md == "translate")
            {
                _offset.Copy(pointEnd).Sub(pointStart);
                if (sp == "local" && ax != "XYZ") _offset.ApplyQuaternion(_worldQuaternionInv);
                if (ax.IndexOf('X') == -1) _offset.x = 0;
                if (ax.IndexOf('Y') == -1) _offset.y = 0;
                if (ax.IndexOf('Z') == -1) _offset.z = 0;
                if (sp == "local" && ax != "XYZ") _offset.ApplyQuaternion(_quaternionStart).Divide(_parentScale);
                else _offset.ApplyQuaternion(_parentQuaternionInv).Divide(_parentScale);
                obj.position.Copy(_offset).Add(_positionStart);
                // 刻み（translationSnap）は使わない（ページは設定しない）
                obj.position.x = Math.Max(minX, Math.Min(maxX, obj.position.x));
                obj.position.y = Math.Max(minY, Math.Min(maxY, obj.position.y));
                obj.position.z = Math.Max(minZ, Math.Min(maxZ, obj.position.z));
            }
            else if (md == "rotate")
            {
                _offset.Copy(pointEnd).Sub(pointStart);
                double ROTATION_SPEED = 20 / worldPosition.DistanceTo(tmpV.SetFromMatrixPosition(camera.matrixWorld));
                bool inPlane = false;
                if (ax == "XYZE")
                {
                    rotationAxis.Copy(_offset).Cross(eye).Normalize();
                    rotationAngle = _offset.Dot(tmpV.Copy(rotationAxis).Cross(eye)) * ROTATION_SPEED;
                }
                else if (ax == "X" || ax == "Y" || ax == "Z")
                {
                    rotationAxis.Copy(_unit[ax]);
                    tmpV.Copy(_unit[ax]);
                    if (sp == "local") tmpV.ApplyQuaternion(worldQuaternion);
                    tmpV.Cross(eye);
                    if (tmpV.Length() == 0) inPlane = true;
                    else rotationAngle = _offset.Dot(tmpV.Normalize()) * ROTATION_SPEED;
                }
                if (ax == "E" || inPlane)
                {
                    rotationAxis.Copy(eye);
                    rotationAngle = pointEnd.AngleTo(pointStart);
                    _startNorm.Copy(pointStart).Normalize();
                    _endNorm.Copy(pointEnd).Normalize();
                    rotationAngle *= _endNorm.Cross(_startNorm).Dot(eye) < 0 ? 1 : -1;
                }
                if (rotationSnap != null) rotationAngle = Math.Round(rotationAngle / rotationSnap.Value) * rotationSnap.Value;
                if (sp == "local" && ax != "E" && ax != "XYZE")
                {
                    obj.quaternion.Copy(_quaternionStart);
                    obj.quaternion.Multiply(tmpQ.SetFromAxisAngle(rotationAxis, rotationAngle)).Normalize();
                }
                else
                {
                    rotationAxis.ApplyQuaternion(_parentQuaternionInv);
                    obj.quaternion.Copy(tmpQ.SetFromAxisAngle(rotationAxis, rotationAngle));
                    obj.quaternion.Multiply(_quaternionStart).Normalize();
                }
            }
            change?.Invoke();
            objectChange?.Invoke();
        }

        public void PointerUp(int button, bool hasPointer = true)
        {
            if (hasPointer && button != 0) return;
            if (dragging && axis != null) mouseUp?.Invoke();
            dragging = false;
            axis = null;
        }

        // ---------------- 毎フレームの更新（Root・Gizmo・Plane の updateMatrixWorld） ----------------

        public void UpdateMatrixWorld()
        {
            if (@object != null)
            {
                @object.UpdateMatrixWorld();
                @object.parent.matrixWorld.Decompose(_parentPosition, _parentQuaternion, _parentScale);
                @object.matrixWorld.Decompose(worldPosition, worldQuaternion, _worldScale);
                _parentQuaternionInv.Copy(_parentQuaternion).Invert();
                _worldQuaternionInv.Copy(worldQuaternion).Invert();
            }
            camera.UpdateMatrixWorld();
            camera.matrixWorld.Decompose(cameraPosition, cameraQuaternion, _cameraScale);
            eye.Copy(cameraPosition).Sub(worldPosition).Normalize();
            UpdateGizmo();
            UpdatePlane();
        }

        void UpdateGizmo()
        {
            var identity = new Q();
            string sp = mode == "scale" ? "local" : space;
            var quaternion = sp == "local" ? worldQuaternion : identity;
            gizmo["translate"].visible = mode == "translate";
            gizmo["rotate"].visible = mode == "rotate";
            gizmo["scale"].visible = mode == "scale";
            helper["translate"].visible = mode == "translate";
            helper["rotate"].visible = mode == "rotate";
            helper["scale"].visible = mode == "scale";
            var handles = new List<GHandle>();
            handles.AddRange(picker[mode].children);
            handles.AddRange(gizmo[mode].children);
            handles.AddRange(helper[mode].children);
            var unitX = new V3(1, 0, 0); var unitY = new V3(0, 1, 0); var unitZ = new V3(0, 0, 1); var zero = new V3();
            var align = new V3(); var tmpQ = new Q(); var tmpQ2 = new Q(); var tmpV = new V3(); var look = new M4();
            foreach (var handle in handles)
            {
                handle.visible = true;
                handle.quaternion.Identity();
                handle.position.Copy(worldPosition);
                double factor = worldPosition.DistanceTo(cameraPosition) * Math.Min(1.9 * Math.Tan(Math.PI * camera.fov / 360) / camera.zoom, 7);
                handle.scale.Set(1, 1, 1).MultiplyScalar(factor * size / 4);
                if (handle.tag == "helper")
                {
                    handle.visible = false;
                    if (handle.name == "AXIS")
                    {
                        handle.visible = axis != null;
                        if (axis == "X")
                        {
                            tmpQ.SetFromEuler(new Euler(0, 0, 0));
                            handle.quaternion.Copy(quaternion).Multiply(tmpQ);
                            if (Math.Abs(align.Copy(unitX).ApplyQuaternion(quaternion).Dot(eye)) > 0.9) handle.visible = false;
                        }
                        if (axis == "Y")
                        {
                            tmpQ.SetFromEuler(new Euler(0, 0, Math.PI / 2));
                            handle.quaternion.Copy(quaternion).Multiply(tmpQ);
                            if (Math.Abs(align.Copy(unitY).ApplyQuaternion(quaternion).Dot(eye)) > 0.9) handle.visible = false;
                        }
                        if (axis == "Z")
                        {
                            tmpQ.SetFromEuler(new Euler(0, Math.PI / 2, 0));
                            handle.quaternion.Copy(quaternion).Multiply(tmpQ);
                            if (Math.Abs(align.Copy(unitZ).ApplyQuaternion(quaternion).Dot(eye)) > 0.9) handle.visible = false;
                        }
                        if (axis == "XYZE")
                        {
                            tmpQ.SetFromEuler(new Euler(0, Math.PI / 2, 0));
                            align.Copy(rotationAxis);
                            handle.quaternion.SetFromRotationMatrix(look.LookAt(zero, align, unitY));
                            handle.quaternion.Multiply(tmpQ);
                            handle.visible = dragging;
                        }
                        if (axis == "E") handle.visible = false;
                    }
                    else if (handle.name == "START") { handle.position.Copy(worldPositionStart); handle.visible = dragging; }
                    else if (handle.name == "END") { handle.position.Copy(worldPosition); handle.visible = dragging; }
                    else if (handle.name == "DELTA")
                    {
                        handle.position.Copy(worldPositionStart);
                        handle.quaternion.Copy(worldQuaternionStart);
                        tmpV.Set(1e-10, 1e-10, 1e-10).Add(worldPositionStart).Sub(worldPosition).MultiplyScalar(-1);
                        tmpV.ApplyQuaternion(worldQuaternionStart.Clone().Invert());
                        handle.scale.Copy(tmpV);
                        handle.visible = dragging;
                    }
                    else
                    {
                        handle.quaternion.Copy(quaternion);
                        if (dragging) handle.position.Copy(worldPositionStart); else handle.position.Copy(worldPosition);
                        if (axis != null) handle.visible = axis.IndexOf(handle.name, StringComparison.Ordinal) != -1;
                    }
                    handle.UpdateMatrix();
                    continue;
                }
                handle.quaternion.Copy(quaternion);
                if (mode == "translate" || mode == "scale")
                {
                    const double AXIS_HIDE = 0.99, PLANE_HIDE = 0.2;
                    void Hide() { handle.scale.Set(1e-10, 1e-10, 1e-10); handle.visible = false; }
                    if (handle.name == "X" && Math.Abs(align.Copy(unitX).ApplyQuaternion(quaternion).Dot(eye)) > AXIS_HIDE) Hide();
                    if (handle.name == "Y" && Math.Abs(align.Copy(unitY).ApplyQuaternion(quaternion).Dot(eye)) > AXIS_HIDE) Hide();
                    if (handle.name == "Z" && Math.Abs(align.Copy(unitZ).ApplyQuaternion(quaternion).Dot(eye)) > AXIS_HIDE) Hide();
                    if (handle.name == "XY" && Math.Abs(align.Copy(unitZ).ApplyQuaternion(quaternion).Dot(eye)) < PLANE_HIDE) Hide();
                    if (handle.name == "YZ" && Math.Abs(align.Copy(unitX).ApplyQuaternion(quaternion).Dot(eye)) < PLANE_HIDE) Hide();
                    if (handle.name == "XZ" && Math.Abs(align.Copy(unitY).ApplyQuaternion(quaternion).Dot(eye)) < PLANE_HIDE) Hide();
                }
                else if (mode == "rotate")
                {
                    tmpQ2.Copy(quaternion);
                    align.Copy(eye).ApplyQuaternion(tmpQ.Copy(quaternion).Invert());
                    if (handle.name.IndexOf('E') != -1) handle.quaternion.SetFromRotationMatrix(look.LookAt(eye, zero, unitY));
                    if (handle.name == "X") { tmpQ.SetFromAxisAngle(unitX, Math.Atan2(-align.y, align.z)); tmpQ.MultiplyQuaternions(tmpQ2, tmpQ); handle.quaternion.Copy(tmpQ); }
                    if (handle.name == "Y") { tmpQ.SetFromAxisAngle(unitY, Math.Atan2(align.x, align.z)); tmpQ.MultiplyQuaternions(tmpQ2, tmpQ); handle.quaternion.Copy(tmpQ); }
                    if (handle.name == "Z") { tmpQ.SetFromAxisAngle(unitZ, Math.Atan2(align.y, align.x)); tmpQ.MultiplyQuaternions(tmpQ2, tmpQ); handle.quaternion.Copy(tmpQ); }
                }
                handle.visible = handle.visible && (handle.name.IndexOf('X') == -1 || showX);
                handle.visible = handle.visible && (handle.name.IndexOf('Y') == -1 || showY);
                handle.visible = handle.visible && (handle.name.IndexOf('Z') == -1 || showZ);
                handle.visible = handle.visible && (handle.name.IndexOf('E') == -1 || (showX && showY && showZ));
                var m = handle.mat;
                m._color = m._color ?? new[] { m.r, m.g, m.b };
                m._opacity = m._opacity != 0 ? m._opacity : m.opacity;
                m.r = m._color[0]; m.g = m._color[1]; m.b = m._color[2];
                m.opacity = m._opacity;
                if (enabled && axis != null)
                {
                    bool hl = handle.name == axis;
                    if (!hl) foreach (char a in axis) if (handle.name == a.ToString()) { hl = true; break; }
                    if (hl) { m.r = 1; m.g = 1; m.b = 0; m.opacity = 1.0; }
                }
                handle.UpdateMatrix();
            }
        }

        void UpdatePlane()
        {
            string sp = space;
            var identity = new Q();
            if (mode == "scale") sp = "local";
            var wq = sp == "local" ? worldQuaternion : identity;
            var v1 = new V3(1, 0, 0).ApplyQuaternion(wq);
            var v2 = new V3(0, 1, 0).ApplyQuaternion(wq);
            var v3 = new V3(0, 0, 1).ApplyQuaternion(wq);
            var align = new V3().Copy(v2);
            var dir = new V3();
            switch (mode)
            {
                case "translate":
                case "scale":
                    switch (axis)
                    {
                        case "X": align.Copy(eye).Cross(v1); dir.Copy(v1).Cross(align); break;
                        case "Y": align.Copy(eye).Cross(v2); dir.Copy(v2).Cross(align); break;
                        case "Z": align.Copy(eye).Cross(v3); dir.Copy(v3).Cross(align); break;
                        case "XY": dir.Copy(v3); break;
                        case "YZ": dir.Copy(v1); break;
                        case "XZ": align.Copy(v3); dir.Copy(v2); break;
                        case "XYZ":
                        case "E": dir.Set(0, 0, 0); break;
                    }
                    break;
                default:
                    dir.Set(0, 0, 0);
                    break;
            }
            var q = new Q();
            if (dir.Length() == 0) q.Copy(cameraQuaternion);
            else q.SetFromRotationMatrix(new M4().LookAt(new V3(), dir, align));
            plane.matrixWorld.Compose(worldPosition, q, new V3(1, 1, 1));
        }
    }
}
