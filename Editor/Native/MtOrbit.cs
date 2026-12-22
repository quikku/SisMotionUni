using System;

namespace MotionTool.Native
{
    /// <summary>
    /// three.js r170 の OrbitControls のうち、ページが使う所（マウスの回す・ずらす・寄る、ホイール、減衰なし、カーソルへのズームなし）。
    /// 座標は CSS の px（Unity の GUI の点）。clientHeight は 3D 表示の高さ
    /// </summary>
    public sealed class OrbitControls
    {
        public const int NONE = -1, ROTATE = 0, DOLLY = 1, PAN = 2;
        public readonly Camera @object;
        public bool enabled = true;
        public V3 target = new V3(), cursor = new V3();
        public double minDistance = 0, maxDistance = double.PositiveInfinity;
        public double minTargetRadius = 0, maxTargetRadius = double.PositiveInfinity;
        public double minPolarAngle = 0, maxPolarAngle = Math.PI;
        public double minAzimuthAngle = double.NegativeInfinity, maxAzimuthAngle = double.PositiveInfinity;
        public bool enableZoom = true, enableRotate = true, enablePan = true, screenSpacePanning = true;
        public double zoomSpeed = 1, rotateSpeed = 1, panSpeed = 1;
        /// <summary>LEFT, MIDDLE, RIGHT。ROTATE / DOLLY / PAN か -1</summary>
        public int[] mouseButtons = { ROTATE, DOLLY, PAN };
        public int state = NONE;
        public double clientHeight = 1;

        readonly Q _quat, _quatInverse;
        readonly Spherical _spherical = new Spherical(), _sphericalDelta = new Spherical();
        double _scale = 1;
        readonly V3 _panOffset = new V3();
        double rsx, rsy, psx, psy, dsx, dsy;
        V3 _lastPosition = new V3(), _lastTargetPosition = new V3();
        Q _lastQuaternion = new Q();
        int _pointers;
        const double EPS = 0.000001, TWO_PI = 2 * Math.PI;

        public OrbitControls(Camera cam)
        {
            @object = cam;
            _quat = new Q().SetFromUnitVectors(cam.up, new V3(0, 1, 0));
            _quatInverse = _quat.Clone().Invert();
            Update();
        }

        public bool Update()
        {
            var position = @object.position;
            var v = new V3().Copy(position).Sub(target);
            v.ApplyQuaternion(_quat);
            _spherical.SetFromVector3(v);
            _spherical.theta += _sphericalDelta.theta;
            _spherical.phi += _sphericalDelta.phi;
            double min = minAzimuthAngle, max = maxAzimuthAngle;
            if (!double.IsInfinity(min) && !double.IsInfinity(max))
            {
                if (min < -Math.PI) min += TWO_PI; else if (min > Math.PI) min -= TWO_PI;
                if (max < -Math.PI) max += TWO_PI; else if (max > Math.PI) max -= TWO_PI;
                if (min <= max) _spherical.theta = Math.Max(min, Math.Min(max, _spherical.theta));
                else _spherical.theta = _spherical.theta > (min + max) / 2 ? Math.Max(min, _spherical.theta) : Math.Min(max, _spherical.theta);
            }
            _spherical.phi = Math.Max(minPolarAngle, Math.Min(maxPolarAngle, _spherical.phi));
            _spherical.MakeSafe();
            target.Add(_panOffset);
            target.Sub(cursor);
            ClampLength(target, minTargetRadius, maxTargetRadius);
            target.Add(cursor);
            double prevRadius = _spherical.radius;
            _spherical.radius = ClampDistance(_spherical.radius * _scale);
            bool zoomChanged = prevRadius != _spherical.radius;
            v.SetFromSpherical(_spherical);
            v.ApplyQuaternion(_quatInverse);
            position.Copy(target).Add(v);
            @object.LookAt(target);
            _sphericalDelta.Set(0, 0, 0);
            _panOffset.Set(0, 0, 0);
            _scale = 1;
            if (zoomChanged || _lastPosition.DistanceToSquared(position) > EPS || 8 * (1 - _lastQuaternion.Dot(@object.quaternion)) > EPS || _lastTargetPosition.DistanceToSquared(target) > EPS)
            {
                _lastPosition.Copy(position); _lastQuaternion.Copy(@object.quaternion); _lastTargetPosition.Copy(target);
                return true;
            }
            return false;
        }

        static void ClampLength(V3 v, double min, double max)
        {
            double l = v.Length();
            v.DivideScalar(l != 0 ? l : 1).MultiplyScalar(Math.Max(min, Math.Min(max, l)));
        }
        double ClampDistance(double d) => Math.Max(minDistance, Math.Min(maxDistance, d));
        double GetZoomScale(double delta) => Math.Pow(0.95, zoomSpeed * Math.Abs(delta * 0.01));
        void RotateLeft(double a) => _sphericalDelta.theta -= a;
        void RotateUp(double a) => _sphericalDelta.phi -= a;
        void PanLeft(double distance, M4 m) { var v = new V3().SetFromMatrixColumn(m, 0); v.MultiplyScalar(-distance); _panOffset.Add(v); }
        void PanUp(double distance, M4 m)
        {
            var v = new V3();
            if (screenSpacePanning) v.SetFromMatrixColumn(m, 1);
            else { v.SetFromMatrixColumn(m, 0); v.CrossVectors(@object.up, v); }
            v.MultiplyScalar(distance);
            _panOffset.Add(v);
        }
        void Pan(double dx, double dy)
        {
            var v = new V3().Copy(@object.position).Sub(target);
            double td = v.Length() * Math.Tan(@object.fov / 2 * Math.PI / 180.0);
            PanLeft(2 * dx * td / clientHeight, @object.matrix);
            PanUp(2 * dy * td / clientHeight, @object.matrix);
        }
        void DollyOut(double s) => _scale /= s;
        void DollyIn(double s) => _scale *= s;

        /// <summary>onPointerDown → onMouseDown。修飾キーは Ctrl（または Cmd）と Shift</summary>
        public void PointerDown(int button, double x, double y, bool ctrlOrMeta, bool shift)
        {
            if (!enabled) return;
            _pointers++;
            int action = button >= 0 && button <= 2 ? mouseButtons[button] : -1;
            bool mod = ctrlOrMeta || shift;
            switch (action)
            {
                case DOLLY:
                    if (!enableZoom) return;
                    dsx = x; dsy = y; state = DOLLY; break;
                case ROTATE:
                    if (mod) { if (!enablePan) return; psx = x; psy = y; state = PAN; }
                    else { if (!enableRotate) return; rsx = x; rsy = y; state = ROTATE; }
                    break;
                case PAN:
                    if (mod) { if (!enableRotate) return; rsx = x; rsy = y; state = ROTATE; }
                    else { if (!enablePan) return; psx = x; psy = y; state = PAN; }
                    break;
                default: state = NONE; break;
            }
        }

        public void PointerMove(double x, double y)
        {
            if (!enabled || _pointers == 0) return;
            switch (state)
            {
                case ROTATE:
                    if (!enableRotate) return;
                    {
                        double ddx = (x - rsx) * rotateSpeed, ddy = (y - rsy) * rotateSpeed;
                        RotateLeft(TWO_PI * ddx / clientHeight);
                        RotateUp(TWO_PI * ddy / clientHeight);
                        rsx = x; rsy = y;
                        Update();
                    }
                    break;
                case DOLLY:
                    if (!enableZoom) return;
                    {
                        double ddy = y - dsy;
                        if (ddy > 0) DollyOut(GetZoomScale(ddy)); else if (ddy < 0) DollyIn(GetZoomScale(ddy));
                        dsx = x; dsy = y;
                        Update();
                    }
                    break;
                case PAN:
                    if (!enablePan) return;
                    {
                        double ddx = (x - psx) * panSpeed, ddy = (y - psy) * panSpeed;
                        Pan(ddx, ddy);
                        psx = x; psy = y;
                        Update();
                    }
                    break;
            }
        }

        public void PointerUp()
        {
            if (_pointers > 0) _pointers--;
            if (_pointers == 0) state = NONE;
        }

        /// <summary>deltaY はブラウザの px（Chrome は 1 段 100）。ctrl は、つまんでいる（Ctrl を押していないのに ctrl が付く）ときだけ 10 倍にするための物</summary>
        public void Wheel(double deltaY, bool pinch = false)
        {
            if (!enabled || !enableZoom || state != NONE) return;
            if (pinch) deltaY *= 10;
            if (deltaY < 0) DollyIn(GetZoomScale(deltaY));
            else if (deltaY > 0) DollyOut(GetZoomScale(deltaY));
            Update();
        }
    }
}
