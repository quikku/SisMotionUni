using System;

namespace MotionTool.Native
{
    // three.js r170 の Vector3 / Quaternion / Matrix4 / Euler を double でそのまま写したもの。
    // 書き換える形（this を返す）も元のまま。ページの式を 1:1 で移すため、Unity の型は使わない。

    public sealed class V3
    {
        public double x, y, z;
        public V3() { }
        public V3(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }
        public V3 Set(double x, double y, double z) { this.x = x; this.y = y; this.z = z; return this; }
        public V3 SetY(double v) { y = v; return this; }
        public V3 SetScalar(double s) { x = y = z = s; return this; }
        public V3 Clone() => new V3(x, y, z);
        public V3 Copy(V3 v) { x = v.x; y = v.y; z = v.z; return this; }
        public double this[int i]
        {
            get => i == 0 ? x : i == 1 ? y : z;
            set { if (i == 0) x = value; else if (i == 1) y = value; else z = value; }
        }
        public V3 Add(V3 v) { x += v.x; y += v.y; z += v.z; return this; }
        public V3 AddScalar(double s) { x += s; y += s; z += s; return this; }
        public V3 AddVectors(V3 a, V3 b) { x = a.x + b.x; y = a.y + b.y; z = a.z + b.z; return this; }
        public V3 AddScaledVector(V3 v, double s) { x += v.x * s; y += v.y * s; z += v.z * s; return this; }
        public V3 Sub(V3 v) { x -= v.x; y -= v.y; z -= v.z; return this; }
        public V3 SubVectors(V3 a, V3 b) { x = a.x - b.x; y = a.y - b.y; z = a.z - b.z; return this; }
        public V3 Multiply(V3 v) { x *= v.x; y *= v.y; z *= v.z; return this; }
        public V3 MultiplyScalar(double s) { x *= s; y *= s; z *= s; return this; }
        public V3 Divide(V3 v) { x /= v.x; y /= v.y; z /= v.z; return this; }
        public V3 DivideScalar(double s) => MultiplyScalar(1 / s);
        public V3 Min(V3 v) { x = Math.Min(x, v.x); y = Math.Min(y, v.y); z = Math.Min(z, v.z); return this; }
        public V3 Max(V3 v) { x = Math.Max(x, v.x); y = Math.Max(y, v.y); z = Math.Max(z, v.z); return this; }
        public V3 Negate() { x = -x; y = -y; z = -z; return this; }
        public double Dot(V3 v) => x * v.x + y * v.y + z * v.z;
        public double LengthSq() => x * x + y * y + z * z;
        public double Length() => Math.Sqrt(x * x + y * y + z * z);
        public V3 Normalize() { double l = Length(); return DivideScalar(l != 0 ? l : 1); }
        public V3 SetLength(double l) { double n = Length(); return Normalize().MultiplyScalar(l); }
        public V3 Lerp(V3 v, double a) { x += (v.x - x) * a; y += (v.y - y) * a; z += (v.z - z) * a; return this; }
        public V3 LerpVectors(V3 a, V3 b, double t) { x = a.x + (b.x - a.x) * t; y = a.y + (b.y - a.y) * t; z = a.z + (b.z - a.z) * t; return this; }
        public V3 Cross(V3 v) => CrossVectors(this, v);
        public V3 CrossVectors(V3 a, V3 b)
        {
            double ax = a.x, ay = a.y, az = a.z, bx = b.x, by = b.y, bz = b.z;
            x = ay * bz - az * by; y = az * bx - ax * bz; z = ax * by - ay * bx;
            return this;
        }
        public V3 ProjectOnVector(V3 v)
        {
            double d = v.LengthSq();
            if (d == 0) return Set(0, 0, 0);
            double s = v.Dot(this) / d;
            return Copy(v).MultiplyScalar(s);
        }
        public V3 ProjectOnPlane(V3 n) { var v = Clone().ProjectOnVector(n); return Sub(v); }
        public double AngleTo(V3 v)
        {
            double d = Math.Sqrt(LengthSq() * v.LengthSq());
            if (d == 0) return Math.PI / 2;
            double t = Dot(v) / d;
            return Math.Acos(MathU.Clamp(t, -1, 1));
        }
        public double DistanceTo(V3 v) => Math.Sqrt(DistanceToSquared(v));
        public double DistanceToSquared(V3 v) { double dx = x - v.x, dy = y - v.y, dz = z - v.z; return dx * dx + dy * dy + dz * dz; }
        public V3 ApplyQuaternion(Q q)
        {
            double vx = x, vy = y, vz = z, qx = q.x, qy = q.y, qz = q.z, qw = q.w;
            double tx = 2 * (qy * vz - qz * vy);
            double ty = 2 * (qz * vx - qx * vz);
            double tz = 2 * (qx * vy - qy * vx);
            x = vx + qw * tx + qy * tz - qz * ty;
            y = vy + qw * ty + qz * tx - qx * tz;
            z = vz + qw * tz + qx * ty - qy * tx;
            return this;
        }
        public V3 ApplyAxisAngle(V3 axis, double angle) => ApplyQuaternion(new Q().SetFromAxisAngle(axis, angle));
        public V3 ApplyMatrix4(M4 m)
        {
            double vx = x, vy = y, vz = z; var e = m.e;
            double w = 1 / (e[3] * vx + e[7] * vy + e[11] * vz + e[15]);
            x = (e[0] * vx + e[4] * vy + e[8] * vz + e[12]) * w;
            y = (e[1] * vx + e[5] * vy + e[9] * vz + e[13]) * w;
            z = (e[2] * vx + e[6] * vy + e[10] * vz + e[14]) * w;
            return this;
        }
        public V3 TransformDirection(M4 m)
        {
            double vx = x, vy = y, vz = z; var e = m.e;
            x = e[0] * vx + e[4] * vy + e[8] * vz;
            y = e[1] * vx + e[5] * vy + e[9] * vz;
            z = e[2] * vx + e[6] * vy + e[10] * vz;
            return Normalize();
        }
        public V3 SetFromMatrixPosition(M4 m) { x = m.e[12]; y = m.e[13]; z = m.e[14]; return this; }
        public V3 SetFromMatrixColumn(M4 m, int i) { x = m.e[i * 4]; y = m.e[i * 4 + 1]; z = m.e[i * 4 + 2]; return this; }
        public V3 SetFromMatrixScale(M4 m)
        {
            double sx = SetFromMatrixColumn(m, 0).Length(), sy = SetFromMatrixColumn(m, 1).Length(), sz = SetFromMatrixColumn(m, 2).Length();
            x = sx; y = sy; z = sz; return this;
        }
        public V3 SetFromSpherical(Spherical s) => SetFromSphericalCoords(s.radius, s.phi, s.theta);
        public V3 SetFromSphericalCoords(double r, double phi, double theta)
        {
            double sr = Math.Sin(phi) * r;
            x = sr * Math.Sin(theta); y = Math.Cos(phi) * r; z = sr * Math.Cos(theta);
            return this;
        }
        public V3 FromArray(double[] a, int o = 0) { x = a[o]; y = a[o + 1]; z = a[o + 2]; return this; }
        public double[] ToArray() => new[] { x, y, z };
        public bool EqualsV(V3 v) => v.x == x && v.y == y && v.z == z;
        public V3 Project(Camera c) => ApplyMatrix4(c.matrixWorldInverse).ApplyMatrix4(c.projectionMatrix);
        public V3 Unproject(Camera c) => ApplyMatrix4(c.projectionMatrixInverse).ApplyMatrix4(c.matrixWorld);
        public override string ToString() => $"({x}, {y}, {z})";
    }

    public sealed class Q
    {
        public double x, y, z, w = 1;
        public Q() { }
        public Q(double x, double y, double z, double w) { this.x = x; this.y = y; this.z = z; this.w = w; }
        public Q Set(double x, double y, double z, double w) { this.x = x; this.y = y; this.z = z; this.w = w; return this; }
        public Q Clone() => new Q(x, y, z, w);
        public Q Copy(Q q) { x = q.x; y = q.y; z = q.z; w = q.w; return this; }
        public Q Identity() => Set(0, 0, 0, 1);
        public Q Invert() => Conjugate();
        public Q Conjugate() { x = -x; y = -y; z = -z; return this; }
        public double Dot(Q q) => x * q.x + y * q.y + z * q.z + w * q.w;
        public double LengthSq() => x * x + y * y + z * z + w * w;
        public double Length() => Math.Sqrt(x * x + y * y + z * z + w * w);
        public Q Normalize()
        {
            double l = Length();
            if (l == 0) { x = 0; y = 0; z = 0; w = 1; }
            else { l = 1 / l; x *= l; y *= l; z *= l; w *= l; }
            return this;
        }
        public Q Multiply(Q q) => MultiplyQuaternions(this, q);
        public Q Premultiply(Q q) => MultiplyQuaternions(q, this);
        public Q MultiplyQuaternions(Q a, Q b)
        {
            double qax = a.x, qay = a.y, qaz = a.z, qaw = a.w, qbx = b.x, qby = b.y, qbz = b.z, qbw = b.w;
            x = qax * qbw + qaw * qbx + qay * qbz - qaz * qby;
            y = qay * qbw + qaw * qby + qaz * qbx - qax * qbz;
            z = qaz * qbw + qaw * qbz + qax * qby - qay * qbx;
            w = qaw * qbw - qax * qbx - qay * qby - qaz * qbz;
            return this;
        }
        public Q SetFromAxisAngle(V3 axis, double angle)
        {
            double h = angle / 2, s = Math.Sin(h);
            x = axis.x * s; y = axis.y * s; z = axis.z * s; w = Math.Cos(h);
            return this;
        }
        public Q SetFromEuler(Euler e)
        {
            double c1 = Math.Cos(e.x / 2), c2 = Math.Cos(e.y / 2), c3 = Math.Cos(e.z / 2);
            double s1 = Math.Sin(e.x / 2), s2 = Math.Sin(e.y / 2), s3 = Math.Sin(e.z / 2);
            switch (e.order)
            {
                case "XYZ": x = s1 * c2 * c3 + c1 * s2 * s3; y = c1 * s2 * c3 - s1 * c2 * s3; z = c1 * c2 * s3 + s1 * s2 * c3; w = c1 * c2 * c3 - s1 * s2 * s3; break;
                case "YXZ": x = s1 * c2 * c3 + c1 * s2 * s3; y = c1 * s2 * c3 - s1 * c2 * s3; z = c1 * c2 * s3 - s1 * s2 * c3; w = c1 * c2 * c3 + s1 * s2 * s3; break;
                case "ZXY": x = s1 * c2 * c3 - c1 * s2 * s3; y = c1 * s2 * c3 + s1 * c2 * s3; z = c1 * c2 * s3 + s1 * s2 * c3; w = c1 * c2 * c3 - s1 * s2 * s3; break;
                case "ZYX": x = s1 * c2 * c3 - c1 * s2 * s3; y = c1 * s2 * c3 + s1 * c2 * s3; z = c1 * c2 * s3 - s1 * s2 * c3; w = c1 * c2 * c3 + s1 * s2 * s3; break;
                case "YZX": x = s1 * c2 * c3 + c1 * s2 * s3; y = c1 * s2 * c3 + s1 * c2 * s3; z = c1 * c2 * s3 - s1 * s2 * c3; w = c1 * c2 * c3 - s1 * s2 * s3; break;
                case "XZY": x = s1 * c2 * c3 - c1 * s2 * s3; y = c1 * s2 * c3 - s1 * c2 * s3; z = c1 * c2 * s3 + s1 * s2 * c3; w = c1 * c2 * c3 + s1 * s2 * s3; break;
            }
            return this;
        }
        public Q SetFromRotationMatrix(M4 m)
        {
            var te = m.e;
            double m11 = te[0], m12 = te[4], m13 = te[8], m21 = te[1], m22 = te[5], m23 = te[9], m31 = te[2], m32 = te[6], m33 = te[10];
            double trace = m11 + m22 + m33;
            if (trace > 0)
            {
                double s = 0.5 / Math.Sqrt(trace + 1.0);
                w = 0.25 / s; x = (m32 - m23) * s; y = (m13 - m31) * s; z = (m21 - m12) * s;
            }
            else if (m11 > m22 && m11 > m33)
            {
                double s = 2.0 * Math.Sqrt(1.0 + m11 - m22 - m33);
                w = (m32 - m23) / s; x = 0.25 * s; y = (m12 + m21) / s; z = (m13 + m31) / s;
            }
            else if (m22 > m33)
            {
                double s = 2.0 * Math.Sqrt(1.0 + m22 - m11 - m33);
                w = (m13 - m31) / s; x = (m12 + m21) / s; y = 0.25 * s; z = (m23 + m32) / s;
            }
            else
            {
                double s = 2.0 * Math.Sqrt(1.0 + m33 - m11 - m22);
                w = (m21 - m12) / s; x = (m13 + m31) / s; y = (m23 + m32) / s; z = 0.25 * s;
            }
            return this;
        }
        public const double EPSILON = 2.220446049250313e-16;
        public Q SetFromUnitVectors(V3 a, V3 b)
        {
            double r = a.Dot(b) + 1;
            if (r < EPSILON)
            {
                r = 0;
                if (Math.Abs(a.x) > Math.Abs(a.z)) { x = -a.y; y = a.x; z = 0; w = r; }
                else { x = 0; y = -a.z; z = a.y; w = r; }
            }
            else
            {
                x = a.y * b.z - a.z * b.y; y = a.z * b.x - a.x * b.z; z = a.x * b.y - a.y * b.x; w = r;
            }
            return Normalize();
        }
        public double AngleTo(Q q) => 2 * Math.Acos(Math.Abs(MathU.Clamp(Dot(q), -1, 1)));
        public Q RotateTowards(Q q, double step)
        {
            double a = AngleTo(q);
            if (a == 0) return this;
            double t = Math.Min(1, step / a);
            return Slerp(q, t);
        }
        public Q Slerp(Q qb, double t)
        {
            if (t == 0) return this;
            if (t == 1) return Copy(qb);
            double x0 = x, y0 = y, z0 = z, w0 = w;
            double cosHalf = w0 * qb.w + x0 * qb.x + y0 * qb.y + z0 * qb.z;
            if (cosHalf < 0) { w = -qb.w; x = -qb.x; y = -qb.y; z = -qb.z; cosHalf = -cosHalf; }
            else Copy(qb);
            if (cosHalf >= 1.0) { w = w0; x = x0; y = y0; z = z0; return this; }
            double sqrSin = 1.0 - cosHalf * cosHalf;
            if (sqrSin <= EPSILON)
            {
                double s = 1 - t;
                w = s * w0 + t * w; x = s * x0 + t * x; y = s * y0 + t * y; z = s * z0 + t * z;
                Normalize();
                return this;
            }
            double sinHalf = Math.Sqrt(sqrSin);
            double half = Math.Atan2(sinHalf, cosHalf);
            double ra = Math.Sin((1 - t) * half) / sinHalf, rb = Math.Sin(t * half) / sinHalf;
            w = w0 * ra + w * rb; x = x0 * ra + x * rb; y = y0 * ra + y * rb; z = z0 * ra + z * rb;
            return this;
        }
        public Q SlerpQuaternions(Q a, Q b, double t) => Copy(a).Slerp(b, t);
        public Q FromArray(double[] a, int o = 0) { x = a[o]; y = a[o + 1]; z = a[o + 2]; w = a[o + 3]; return this; }
        public double[] ToArray() => new[] { x, y, z, w };
        public bool EqualsQ(Q q) => q.x == x && q.y == y && q.z == z && q.w == w;
        public override string ToString() => $"({x}, {y}, {z}, {w})";
    }

    public sealed class Euler
    {
        public double x, y, z;
        public string order = "XYZ";
        public Euler() { }
        public Euler(double x, double y, double z, string order = "XYZ") { this.x = x; this.y = y; this.z = z; this.order = order; }
        public Euler Set(double x, double y, double z, string order) { this.x = x; this.y = y; this.z = z; this.order = order; return this; }
        public Euler SetFromRotationMatrix(M4 m, string ord = null)
        {
            ord ??= order;
            var te = m.e;
            double m11 = te[0], m12 = te[4], m13 = te[8], m21 = te[1], m22 = te[5], m23 = te[9], m31 = te[2], m32 = te[6], m33 = te[10];
            switch (ord)
            {
                case "XYZ":
                    y = Math.Asin(MathU.Clamp(m13, -1, 1));
                    if (Math.Abs(m13) < 0.9999999) { x = Math.Atan2(-m23, m33); z = Math.Atan2(-m12, m11); } else { x = Math.Atan2(m32, m22); z = 0; }
                    break;
                case "YXZ":
                    x = Math.Asin(-MathU.Clamp(m23, -1, 1));
                    if (Math.Abs(m23) < 0.9999999) { y = Math.Atan2(m13, m33); z = Math.Atan2(m21, m22); } else { y = Math.Atan2(-m31, m11); z = 0; }
                    break;
                case "ZXY":
                    x = Math.Asin(MathU.Clamp(m32, -1, 1));
                    if (Math.Abs(m32) < 0.9999999) { y = Math.Atan2(-m31, m33); z = Math.Atan2(-m12, m22); } else { y = 0; z = Math.Atan2(m21, m11); }
                    break;
                case "ZYX":
                    y = Math.Asin(-MathU.Clamp(m31, -1, 1));
                    if (Math.Abs(m31) < 0.9999999) { x = Math.Atan2(m32, m33); z = Math.Atan2(m21, m11); } else { x = 0; z = Math.Atan2(-m12, m22); }
                    break;
                case "YZX":
                    z = Math.Asin(MathU.Clamp(m21, -1, 1));
                    if (Math.Abs(m21) < 0.9999999) { x = Math.Atan2(-m23, m22); y = Math.Atan2(-m31, m11); } else { x = 0; y = Math.Atan2(m13, m33); }
                    break;
                case "XZY":
                    z = Math.Asin(-MathU.Clamp(m12, -1, 1));
                    if (Math.Abs(m12) < 0.9999999) { x = Math.Atan2(m32, m22); y = Math.Atan2(m13, m11); } else { x = Math.Atan2(-m23, m33); y = 0; }
                    break;
            }
            order = ord;
            return this;
        }
        public Euler SetFromQuaternion(Q q, string ord = null) => SetFromRotationMatrix(new M4().MakeRotationFromQuaternion(q), ord);
    }

    public sealed class M4
    {
        public readonly double[] e = { 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1 };
        public M4() { }
        public M4 Set(double n11, double n12, double n13, double n14, double n21, double n22, double n23, double n24,
            double n31, double n32, double n33, double n34, double n41, double n42, double n43, double n44)
        {
            e[0] = n11; e[4] = n12; e[8] = n13; e[12] = n14;
            e[1] = n21; e[5] = n22; e[9] = n23; e[13] = n24;
            e[2] = n31; e[6] = n32; e[10] = n33; e[14] = n34;
            e[3] = n41; e[7] = n42; e[11] = n43; e[15] = n44;
            return this;
        }
        public M4 Identity() => Set(1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1);
        public M4 Clone() { var m = new M4(); Array.Copy(e, m.e, 16); return m; }
        public M4 Copy(M4 m) { Array.Copy(m.e, e, 16); return this; }
        public M4 CopyPosition(M4 m) { e[12] = m.e[12]; e[13] = m.e[13]; e[14] = m.e[14]; return this; }
        public M4 FromArray(double[] a, int o = 0) { Array.Copy(a, o, e, 0, 16); return this; }
        public M4 FromArray(float[] a, int o = 0) { for (int i = 0; i < 16; i++) e[i] = a[o + i]; return this; }
        public M4 MakeBasis(V3 xa, V3 ya, V3 za) => Set(xa.x, ya.x, za.x, 0, xa.y, ya.y, za.y, 0, xa.z, ya.z, za.z, 0, 0, 0, 0, 1);
        public M4 ExtractRotation(M4 m)
        {
            var me = m.e; var v = new V3();
            double sx = 1 / v.SetFromMatrixColumn(m, 0).Length(), sy = 1 / v.SetFromMatrixColumn(m, 1).Length(), sz = 1 / v.SetFromMatrixColumn(m, 2).Length();
            e[0] = me[0] * sx; e[1] = me[1] * sx; e[2] = me[2] * sx; e[3] = 0;
            e[4] = me[4] * sy; e[5] = me[5] * sy; e[6] = me[6] * sy; e[7] = 0;
            e[8] = me[8] * sz; e[9] = me[9] * sz; e[10] = me[10] * sz; e[11] = 0;
            e[12] = 0; e[13] = 0; e[14] = 0; e[15] = 1;
            return this;
        }
        public M4 MakeRotationFromEuler(Euler eu)
        {
            var te = e;
            double x = eu.x, y = eu.y, z = eu.z;
            double a = Math.Cos(x), b = Math.Sin(x), c = Math.Cos(y), d = Math.Sin(y), ee = Math.Cos(z), f = Math.Sin(z);
            if (eu.order == "XYZ")
            {
                double ae = a * ee, af = a * f, be = b * ee, bf = b * f;
                te[0] = c * ee; te[4] = -c * f; te[8] = d;
                te[1] = af + be * d; te[5] = ae - bf * d; te[9] = -b * c;
                te[2] = bf - ae * d; te[6] = be + af * d; te[10] = a * c;
            }
            else if (eu.order == "YXZ")
            {
                double ce = c * ee, cf = c * f, de = d * ee, df = d * f;
                te[0] = ce + df * b; te[4] = de * b - cf; te[8] = a * d;
                te[1] = a * f; te[5] = a * ee; te[9] = -b;
                te[2] = cf * b - de; te[6] = df + ce * b; te[10] = a * c;
            }
            else if (eu.order == "ZXY")
            {
                double ce = c * ee, cf = c * f, de = d * ee, df = d * f;
                te[0] = ce - df * b; te[4] = -a * f; te[8] = de + cf * b;
                te[1] = cf + de * b; te[5] = a * ee; te[9] = df - ce * b;
                te[2] = -a * d; te[6] = b; te[10] = a * c;
            }
            else if (eu.order == "ZYX")
            {
                double ae = a * ee, af = a * f, be = b * ee, bf = b * f;
                te[0] = c * ee; te[4] = be * d - af; te[8] = ae * d + bf;
                te[1] = c * f; te[5] = bf * d + ae; te[9] = af * d - be;
                te[2] = -d; te[6] = b * c; te[10] = a * c;
            }
            else if (eu.order == "YZX")
            {
                double ac = a * c, ad = a * d, bc = b * c, bd = b * d;
                te[0] = c * ee; te[4] = bd - ac * f; te[8] = bc * f + ad;
                te[1] = f; te[5] = a * ee; te[9] = -b * ee;
                te[2] = -d * ee; te[6] = ad * f + bc; te[10] = ac - bd * f;
            }
            else if (eu.order == "XZY")
            {
                double ac = a * c, ad = a * d, bc = b * c, bd = b * d;
                te[0] = c * ee; te[4] = -f; te[8] = d * ee;
                te[1] = ac * f + bd; te[5] = a * ee; te[9] = ad * f - bc;
                te[2] = bc * f - ad; te[6] = b * ee; te[10] = bd * f + ac;
            }
            te[3] = 0; te[7] = 0; te[11] = 0; te[12] = 0; te[13] = 0; te[14] = 0; te[15] = 1;
            return this;
        }
        public M4 MakeRotationFromQuaternion(Q q) => Compose(new V3(0, 0, 0), q, new V3(1, 1, 1));
        public M4 LookAt(V3 eye, V3 target, V3 up)
        {
            var z = new V3().SubVectors(eye, target);
            if (z.LengthSq() == 0) z.z = 1;
            z.Normalize();
            var x = new V3().CrossVectors(up, z);
            if (x.LengthSq() == 0)
            {
                if (Math.Abs(up.z) == 1) z.x += 0.0001; else z.z += 0.0001;
                z.Normalize();
                x.CrossVectors(up, z);
            }
            x.Normalize();
            var y = new V3().CrossVectors(z, x);
            e[0] = x.x; e[4] = y.x; e[8] = z.x;
            e[1] = x.y; e[5] = y.y; e[9] = z.y;
            e[2] = x.z; e[6] = y.z; e[10] = z.z;
            return this;
        }
        public M4 Multiply(M4 m) => MultiplyMatrices(this, m);
        public M4 Premultiply(M4 m) => MultiplyMatrices(m, this);
        public M4 MultiplyMatrices(M4 a, M4 b)
        {
            var ae = a.e; var be = b.e;
            double a11 = ae[0], a12 = ae[4], a13 = ae[8], a14 = ae[12];
            double a21 = ae[1], a22 = ae[5], a23 = ae[9], a24 = ae[13];
            double a31 = ae[2], a32 = ae[6], a33 = ae[10], a34 = ae[14];
            double a41 = ae[3], a42 = ae[7], a43 = ae[11], a44 = ae[15];
            double b11 = be[0], b12 = be[4], b13 = be[8], b14 = be[12];
            double b21 = be[1], b22 = be[5], b23 = be[9], b24 = be[13];
            double b31 = be[2], b32 = be[6], b33 = be[10], b34 = be[14];
            double b41 = be[3], b42 = be[7], b43 = be[11], b44 = be[15];
            var te = e;
            te[0] = a11 * b11 + a12 * b21 + a13 * b31 + a14 * b41;
            te[4] = a11 * b12 + a12 * b22 + a13 * b32 + a14 * b42;
            te[8] = a11 * b13 + a12 * b23 + a13 * b33 + a14 * b43;
            te[12] = a11 * b14 + a12 * b24 + a13 * b34 + a14 * b44;
            te[1] = a21 * b11 + a22 * b21 + a23 * b31 + a24 * b41;
            te[5] = a21 * b12 + a22 * b22 + a23 * b32 + a24 * b42;
            te[9] = a21 * b13 + a22 * b23 + a23 * b33 + a24 * b43;
            te[13] = a21 * b14 + a22 * b24 + a23 * b34 + a24 * b44;
            te[2] = a31 * b11 + a32 * b21 + a33 * b31 + a34 * b41;
            te[6] = a31 * b12 + a32 * b22 + a33 * b32 + a34 * b42;
            te[10] = a31 * b13 + a32 * b23 + a33 * b33 + a34 * b43;
            te[14] = a31 * b14 + a32 * b24 + a33 * b34 + a34 * b44;
            te[3] = a41 * b11 + a42 * b21 + a43 * b31 + a44 * b41;
            te[7] = a41 * b12 + a42 * b22 + a43 * b32 + a44 * b42;
            te[11] = a41 * b13 + a42 * b23 + a43 * b33 + a44 * b43;
            te[15] = a41 * b14 + a42 * b24 + a43 * b34 + a44 * b44;
            return this;
        }
        public double Determinant()
        {
            var te = e;
            double n11 = te[0], n12 = te[4], n13 = te[8], n14 = te[12];
            double n21 = te[1], n22 = te[5], n23 = te[9], n24 = te[13];
            double n31 = te[2], n32 = te[6], n33 = te[10], n34 = te[14];
            double n41 = te[3], n42 = te[7], n43 = te[11], n44 = te[15];
            return n41 * (+n14 * n23 * n32 - n13 * n24 * n32 - n14 * n22 * n33 + n12 * n24 * n33 + n13 * n22 * n34 - n12 * n23 * n34)
                + n42 * (+n11 * n23 * n34 - n11 * n24 * n33 + n14 * n21 * n33 - n13 * n21 * n34 + n13 * n24 * n31 - n14 * n23 * n31)
                + n43 * (+n11 * n24 * n32 - n11 * n22 * n34 - n14 * n21 * n32 + n12 * n21 * n34 + n14 * n22 * n31 - n12 * n24 * n31)
                + n44 * (-n13 * n22 * n31 - n11 * n23 * n32 + n11 * n22 * n33 + n13 * n21 * n32 - n12 * n21 * n33 + n12 * n23 * n31);
        }
        public M4 Transpose()
        {
            var te = e; double t;
            t = te[1]; te[1] = te[4]; te[4] = t;
            t = te[2]; te[2] = te[8]; te[8] = t;
            t = te[6]; te[6] = te[9]; te[9] = t;
            t = te[3]; te[3] = te[12]; te[12] = t;
            t = te[7]; te[7] = te[13]; te[13] = t;
            t = te[11]; te[11] = te[14]; te[14] = t;
            return this;
        }
        public M4 SetPosition(V3 v) { e[12] = v.x; e[13] = v.y; e[14] = v.z; return this; }
        public M4 Invert()
        {
            var te = e;
            double n11 = te[0], n21 = te[1], n31 = te[2], n41 = te[3],
                n12 = te[4], n22 = te[5], n32 = te[6], n42 = te[7],
                n13 = te[8], n23 = te[9], n33 = te[10], n43 = te[11],
                n14 = te[12], n24 = te[13], n34 = te[14], n44 = te[15];
            double t11 = n23 * n34 * n42 - n24 * n33 * n42 + n24 * n32 * n43 - n22 * n34 * n43 - n23 * n32 * n44 + n22 * n33 * n44,
                t12 = n14 * n33 * n42 - n13 * n34 * n42 - n14 * n32 * n43 + n12 * n34 * n43 + n13 * n32 * n44 - n12 * n33 * n44,
                t13 = n13 * n24 * n42 - n14 * n23 * n42 + n14 * n22 * n43 - n12 * n24 * n43 - n13 * n22 * n44 + n12 * n23 * n44,
                t14 = n14 * n23 * n32 - n13 * n24 * n32 - n14 * n22 * n33 + n12 * n24 * n33 + n13 * n22 * n34 - n12 * n23 * n34;
            double det = n11 * t11 + n21 * t12 + n31 * t13 + n41 * t14;
            if (det == 0) return Set(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
            double d = 1 / det;
            te[0] = t11 * d;
            te[1] = (n24 * n33 * n41 - n23 * n34 * n41 - n24 * n31 * n43 + n21 * n34 * n43 + n23 * n31 * n44 - n21 * n33 * n44) * d;
            te[2] = (n22 * n34 * n41 - n24 * n32 * n41 + n24 * n31 * n42 - n21 * n34 * n42 - n22 * n31 * n44 + n21 * n32 * n44) * d;
            te[3] = (n23 * n32 * n41 - n22 * n33 * n41 - n23 * n31 * n42 + n21 * n33 * n42 + n22 * n31 * n43 - n21 * n32 * n43) * d;
            te[4] = t12 * d;
            te[5] = (n13 * n34 * n41 - n14 * n33 * n41 + n14 * n31 * n43 - n11 * n34 * n43 - n13 * n31 * n44 + n11 * n33 * n44) * d;
            te[6] = (n14 * n32 * n41 - n12 * n34 * n41 - n14 * n31 * n42 + n11 * n34 * n42 + n12 * n31 * n44 - n11 * n32 * n44) * d;
            te[7] = (n12 * n33 * n41 - n13 * n32 * n41 + n13 * n31 * n42 - n11 * n33 * n42 - n12 * n31 * n43 + n11 * n32 * n43) * d;
            te[8] = t13 * d;
            te[9] = (n14 * n23 * n41 - n13 * n24 * n41 - n14 * n21 * n43 + n11 * n24 * n43 + n13 * n21 * n44 - n11 * n23 * n44) * d;
            te[10] = (n12 * n24 * n41 - n14 * n22 * n41 + n14 * n21 * n42 - n11 * n24 * n42 - n12 * n21 * n44 + n11 * n22 * n44) * d;
            te[11] = (n13 * n22 * n41 - n12 * n23 * n41 - n13 * n21 * n42 + n11 * n23 * n42 + n12 * n21 * n43 - n11 * n22 * n43) * d;
            te[12] = t14 * d;
            te[13] = (n13 * n24 * n31 - n14 * n23 * n31 + n14 * n21 * n33 - n11 * n24 * n33 - n13 * n21 * n34 + n11 * n23 * n34) * d;
            te[14] = (n14 * n22 * n31 - n12 * n24 * n31 - n14 * n21 * n32 + n11 * n24 * n32 + n12 * n21 * n34 - n11 * n22 * n34) * d;
            te[15] = (n12 * n23 * n31 - n13 * n22 * n31 + n13 * n21 * n32 - n11 * n23 * n32 - n12 * n21 * n33 + n11 * n22 * n33) * d;
            return this;
        }
        public M4 Scale(V3 v)
        {
            double x = v.x, y = v.y, z = v.z;
            e[0] *= x; e[4] *= y; e[8] *= z;
            e[1] *= x; e[5] *= y; e[9] *= z;
            e[2] *= x; e[6] *= y; e[10] *= z;
            e[3] *= x; e[7] *= y; e[11] *= z;
            return this;
        }
        public double GetMaxScaleOnAxis()
        {
            double sx = e[0] * e[0] + e[1] * e[1] + e[2] * e[2];
            double sy = e[4] * e[4] + e[5] * e[5] + e[6] * e[6];
            double sz = e[8] * e[8] + e[9] * e[9] + e[10] * e[10];
            return Math.Sqrt(Math.Max(sx, Math.Max(sy, sz)));
        }
        public M4 MakeTranslation(double x, double y, double z) => Set(1, 0, 0, x, 0, 1, 0, y, 0, 0, 1, z, 0, 0, 0, 1);
        public M4 Compose(V3 p, Q q, V3 s)
        {
            var te = e;
            double x = q.x, y = q.y, z = q.z, w = q.w;
            double x2 = x + x, y2 = y + y, z2 = z + z;
            double xx = x * x2, xy = x * y2, xz = x * z2, yy = y * y2, yz = y * z2, zz = z * z2, wx = w * x2, wy = w * y2, wz = w * z2;
            double sx = s.x, sy = s.y, sz = s.z;
            te[0] = (1 - (yy + zz)) * sx; te[1] = (xy + wz) * sx; te[2] = (xz - wy) * sx; te[3] = 0;
            te[4] = (xy - wz) * sy; te[5] = (1 - (xx + zz)) * sy; te[6] = (yz + wx) * sy; te[7] = 0;
            te[8] = (xz + wy) * sz; te[9] = (yz - wx) * sz; te[10] = (1 - (xx + yy)) * sz; te[11] = 0;
            te[12] = p.x; te[13] = p.y; te[14] = p.z; te[15] = 1;
            return this;
        }
        public M4 Decompose(V3 position, Q quaternion, V3 scale)
        {
            var te = e; var v = new V3();
            double sx = v.Set(te[0], te[1], te[2]).Length();
            double sy = v.Set(te[4], te[5], te[6]).Length();
            double sz = v.Set(te[8], te[9], te[10]).Length();
            double det = Determinant();
            if (det < 0) sx = -sx;
            position.x = te[12]; position.y = te[13]; position.z = te[14];
            var m1 = Clone();
            double ix = 1 / sx, iy = 1 / sy, iz = 1 / sz;
            m1.e[0] *= ix; m1.e[1] *= ix; m1.e[2] *= ix;
            m1.e[4] *= iy; m1.e[5] *= iy; m1.e[6] *= iy;
            m1.e[8] *= iz; m1.e[9] *= iz; m1.e[10] *= iz;
            quaternion.SetFromRotationMatrix(m1);
            scale.x = sx; scale.y = sy; scale.z = sz;
            return this;
        }
        public M4 MakePerspective(double left, double right, double top, double bottom, double near, double far)
        {
            var te = e;
            double x = 2 * near / (right - left), y = 2 * near / (top - bottom);
            double a = (right + left) / (right - left), b = (top + bottom) / (top - bottom);
            double c = -(far + near) / (far - near), d = (-2 * far * near) / (far - near);
            te[0] = x; te[4] = 0; te[8] = a; te[12] = 0;
            te[1] = 0; te[5] = y; te[9] = b; te[13] = 0;
            te[2] = 0; te[6] = 0; te[10] = c; te[14] = d;
            te[3] = 0; te[7] = 0; te[11] = -1; te[15] = 0;
            return this;
        }
    }

    public sealed class Spherical
    {
        public double radius = 1, phi, theta;
        public Spherical Set(double r, double p, double t) { radius = r; phi = p; theta = t; return this; }
        public Spherical MakeSafe() { const double EPS = 0.000001; phi = MathU.Clamp(phi, EPS, Math.PI - EPS); return this; }
        public Spherical SetFromVector3(V3 v) => SetFromCartesianCoords(v.x, v.y, v.z);
        public Spherical SetFromCartesianCoords(double x, double y, double z)
        {
            radius = Math.Sqrt(x * x + y * y + z * z);
            if (radius == 0) { theta = 0; phi = 0; }
            else { theta = Math.Atan2(x, z); phi = Math.Acos(MathU.Clamp(y / radius, -1, 1)); }
            return this;
        }
    }

    public static class MathU
    {
        public const double DEG2RAD = Math.PI / 180, RAD2DEG = 180 / Math.PI;
        public static double Clamp(double v, double a, double b) => Math.Max(a, Math.Min(b, v));
        public static double DegToRad(double d) => d * DEG2RAD;
        public static double RadToDeg(double r) => r * RAD2DEG;
        public static double Lerp(double a, double b, double t) => (1 - t) * a + t * b;
        public static double EuclideanModulo(double n, double m) => ((n % m) + m) % m;
        public static double Hypot(params double[] v) { double s = 0; foreach (var x in v) s += x * x; return Math.Sqrt(s); }
        /// <summary>JS の Math.round（.5 は +∞ 側）</summary>
        public static double Round(double v) => Math.Floor(v + 0.5);
        /// <summary>JS の Number.prototype.toFixed に近い形（表示用）</summary>
        public static string Fixed(double v, int d) => v.ToString("F" + d, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>three.js の PerspectiveCamera の、行列まわりだけ</summary>
    public sealed class Camera
    {
        public double fov = 35, aspect = 1, near = 0.01, far = 1000, zoom = 1;
        public V3 position = new V3(), up = new V3(0, 1, 0);
        public Q quaternion = new Q();
        public M4 matrix = new M4(), matrixWorld = new M4(), matrixWorldInverse = new M4(), projectionMatrix = new M4(), projectionMatrixInverse = new M4();
        public void UpdateProjectionMatrix()
        {
            double top = near * Math.Tan(MathU.DEG2RAD * 0.5 * fov) / zoom;
            double height = 2 * top, width = aspect * height, left = -0.5 * width;
            projectionMatrix.MakePerspective(left, left + width, top, top - height, near, far);
            projectionMatrixInverse.Copy(projectionMatrix).Invert();
        }
        /// <summary>Object3D.lookAt と同じ（先に今の向きのまま行列を更新し、向きだけ変える。行列は次の UpdateMatrixWorld まで古いまま）</summary>
        public void LookAt(V3 target)
        {
            UpdateMatrixWorld();
            var eye = new V3().SetFromMatrixPosition(matrixWorld);
            var m = new M4().LookAt(eye, target, up);
            quaternion.SetFromRotationMatrix(m);
        }
        public void UpdateMatrixWorld()
        {
            matrix.Compose(position, quaternion, new V3(1, 1, 1));
            matrixWorld.Copy(matrix);
            matrixWorldInverse.Copy(matrixWorld).Invert();
        }
        public V3 GetWorldDirection(V3 o) { var e = matrixWorld.e; return o.Set(-e[8], -e[9], -e[10]).Normalize(); }
    }
}
