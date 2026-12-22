using System;
using System.Collections.Generic;
using System.Linq;

namespace MotionTool.Native
{
    /// <summary>
    /// three.js r170 の BufferGeometry（位置だけ）。位置は Float32BufferAttribute と同じく float に丸めて持つ。
    /// 作り方（頂点と三角形の順）は BoxGeometry・PlaneGeometry・CylinderGeometry・TorusGeometry・SphereGeometry・PolyhedronGeometry と同じ
    /// </summary>
    public sealed class Geo
    {
        public float[] pos;
        /// <summary>三角形の頂点の番号。null なら 3 つずつ並んだ頂点（PolyhedronGeometry）</summary>
        public int[] index;

        public int VertexCount => pos.Length / 3;
        public V3 Vertex(int i, V3 o) => o.Set(pos[i * 3], pos[i * 3 + 1], pos[i * 3 + 2]);
        public int TriangleCount => (index != null ? index.Length : VertexCount) / 3;
        public void Triangle(int t, out int a, out int b, out int c)
        {
            if (index != null) { a = index[t * 3]; b = index[t * 3 + 1]; c = index[t * 3 + 2]; }
            else { a = t * 3; b = t * 3 + 1; c = t * 3 + 2; }
        }

        public Geo Clone() => new Geo { pos = (float[])pos.Clone(), index = index != null ? (int[])index.Clone() : null };

        public Geo ApplyMatrix4(M4 m)
        {
            var v = new V3();
            for (int i = 0; i < VertexCount; i++)
            {
                Vertex(i, v).ApplyMatrix4(m);
                pos[i * 3] = (float)v.x; pos[i * 3 + 1] = (float)v.y; pos[i * 3 + 2] = (float)v.z;
            }
            return this;
        }
        public Geo Translate(double x, double y, double z) => ApplyMatrix4(new M4().MakeTranslation(x, y, z));
        public Geo RotateX(double a) { double c = Math.Cos(a), s = Math.Sin(a); return ApplyMatrix4(new M4().Set(1, 0, 0, 0, 0, c, -s, 0, 0, s, c, 0, 0, 0, 0, 1)); }
        public Geo RotateY(double a) { double c = Math.Cos(a), s = Math.Sin(a); return ApplyMatrix4(new M4().Set(c, 0, s, 0, 0, 1, 0, 0, -s, 0, c, 0, 0, 0, 0, 1)); }

        static Geo Of(List<double> v, List<int> idx)
        {
            var g = new Geo { pos = new float[v.Count], index = idx?.ToArray() };
            for (int i = 0; i < v.Count; i++) g.pos[i] = (float)v[i];
            return g;
        }

        public static Geo Box(double width, double height, double depth)
        {
            var v = new List<double>(); var idx = new List<int>();
            int nv = 0;
            void Plane(int u, int vv, int w, double udir, double vdir, double wd, double ht, double dp)
            {
                const int gridX = 1, gridY = 1;
                double sw = wd / gridX, sh = ht / gridY, wh = wd / 2, hh = ht / 2, dh = dp / 2;
                int gx1 = gridX + 1, gy1 = gridY + 1, cnt = 0;
                var vec = new double[3];
                for (int iy = 0; iy < gy1; iy++)
                {
                    double y = iy * sh - hh;
                    for (int ix = 0; ix < gx1; ix++)
                    {
                        double x = ix * sw - wh;
                        vec[u] = x * udir; vec[vv] = y * vdir; vec[w] = dh;
                        v.Add(vec[0]); v.Add(vec[1]); v.Add(vec[2]);
                        cnt++;
                    }
                }
                for (int iy = 0; iy < gridY; iy++)
                    for (int ix = 0; ix < gridX; ix++)
                    {
                        int a = nv + ix + gx1 * iy, b = nv + ix + gx1 * (iy + 1), c = nv + (ix + 1) + gx1 * (iy + 1), d = nv + (ix + 1) + gx1 * iy;
                        idx.Add(a); idx.Add(b); idx.Add(d);
                        idx.Add(b); idx.Add(c); idx.Add(d);
                    }
                nv += cnt;
            }
            const int X = 0, Y = 1, Z = 2;
            Plane(Z, Y, X, -1, -1, depth, height, width);
            Plane(Z, Y, X, 1, -1, depth, height, -width);
            Plane(X, Z, Y, 1, 1, width, depth, height);
            Plane(X, Z, Y, 1, -1, width, depth, -height);
            Plane(X, Y, Z, 1, -1, width, height, depth);
            Plane(X, Y, Z, -1, -1, width, height, -depth);
            return Of(v, idx);
        }

        public static Geo Plane(double width, double height, int wSeg, int hSeg)
        {
            var v = new List<double>(); var idx = new List<int>();
            double wh = width / 2, hh = height / 2;
            int gx = wSeg, gy = hSeg, gx1 = gx + 1, gy1 = gy + 1;
            double sw = width / gx, sh = height / gy;
            for (int iy = 0; iy < gy1; iy++)
            {
                double y = iy * sh - hh;
                for (int ix = 0; ix < gx1; ix++) { double x = ix * sw - wh; v.Add(x); v.Add(-y); v.Add(0); }
            }
            for (int iy = 0; iy < gy; iy++)
                for (int ix = 0; ix < gx; ix++)
                {
                    int a = ix + gx1 * iy, b = ix + gx1 * (iy + 1), c = (ix + 1) + gx1 * (iy + 1), d = (ix + 1) + gx1 * iy;
                    idx.Add(a); idx.Add(b); idx.Add(d);
                    idx.Add(b); idx.Add(c); idx.Add(d);
                }
            return Of(v, idx);
        }

        public static Geo Cylinder(double rTop, double rBottom, double height, int radialSegments, int heightSegments = 1)
        {
            var v = new List<double>(); var idx = new List<int>();
            int index = 0;
            double halfHeight = height / 2, thetaStart = 0, thetaLength = Math.PI * 2;
            var rows = new List<List<int>>();
            for (int y = 0; y <= heightSegments; y++)
            {
                var row = new List<int>();
                double vv = (double)y / heightSegments;
                double radius = vv * (rBottom - rTop) + rTop;
                for (int x = 0; x <= radialSegments; x++)
                {
                    double u = (double)x / radialSegments;
                    double theta = u * thetaLength + thetaStart;
                    v.Add(radius * Math.Sin(theta)); v.Add(-vv * height + halfHeight); v.Add(radius * Math.Cos(theta));
                    row.Add(index++);
                }
                rows.Add(row);
            }
            for (int x = 0; x < radialSegments; x++)
                for (int y = 0; y < heightSegments; y++)
                {
                    int a = rows[y][x], b = rows[y + 1][x], c = rows[y + 1][x + 1], d = rows[y][x + 1];
                    if (rTop > 0 || y != 0) { idx.Add(a); idx.Add(b); idx.Add(d); }
                    if (rBottom > 0 || y != heightSegments - 1) { idx.Add(b); idx.Add(c); idx.Add(d); }
                }
            void Cap(bool top)
            {
                int cs = index;
                double radius = top ? rTop : rBottom, sign = top ? 1 : -1;
                for (int x = 1; x <= radialSegments; x++) { v.Add(0); v.Add(halfHeight * sign); v.Add(0); index++; }
                int ce = index;
                for (int x = 0; x <= radialSegments; x++)
                {
                    double u = (double)x / radialSegments, theta = u * thetaLength + thetaStart;
                    v.Add(radius * Math.Sin(theta)); v.Add(halfHeight * sign); v.Add(radius * Math.Cos(theta));
                    index++;
                }
                for (int x = 0; x < radialSegments; x++)
                {
                    int c = cs + x, i = ce + x;
                    if (top) { idx.Add(i); idx.Add(i + 1); idx.Add(c); }
                    else { idx.Add(i + 1); idx.Add(i); idx.Add(c); }
                }
            }
            if (rTop > 0) Cap(true);
            if (rBottom > 0) Cap(false);
            return Of(v, idx);
        }

        public static Geo Torus(double radius, double tube, int radialSegments, int tubularSegments, double arc)
        {
            var v = new List<double>(); var idx = new List<int>();
            for (int j = 0; j <= radialSegments; j++)
                for (int i = 0; i <= tubularSegments; i++)
                {
                    double u = (double)i / tubularSegments * arc, vv = (double)j / radialSegments * Math.PI * 2;
                    v.Add((radius + tube * Math.Cos(vv)) * Math.Cos(u));
                    v.Add((radius + tube * Math.Cos(vv)) * Math.Sin(u));
                    v.Add(tube * Math.Sin(vv));
                }
            for (int j = 1; j <= radialSegments; j++)
                for (int i = 1; i <= tubularSegments; i++)
                {
                    int a = (tubularSegments + 1) * j + i - 1, b = (tubularSegments + 1) * (j - 1) + i - 1, c = (tubularSegments + 1) * (j - 1) + i, d = (tubularSegments + 1) * j + i;
                    idx.Add(a); idx.Add(b); idx.Add(d);
                    idx.Add(b); idx.Add(c); idx.Add(d);
                }
            return Of(v, idx);
        }

        public static Geo Sphere(double radius, int widthSegments, int heightSegments)
        {
            widthSegments = Math.Max(3, widthSegments); heightSegments = Math.Max(2, heightSegments);
            double phiStart = 0, phiLength = Math.PI * 2, thetaStart = 0, thetaLength = Math.PI;
            double thetaEnd = Math.Min(thetaStart + thetaLength, Math.PI);
            var v = new List<double>(); var idx = new List<int>();
            int index = 0;
            var grid = new List<List<int>>();
            for (int iy = 0; iy <= heightSegments; iy++)
            {
                var row = new List<int>();
                double vv = (double)iy / heightSegments;
                for (int ix = 0; ix <= widthSegments; ix++)
                {
                    double u = (double)ix / widthSegments;
                    v.Add(-radius * Math.Cos(phiStart + u * phiLength) * Math.Sin(thetaStart + vv * thetaLength));
                    v.Add(radius * Math.Cos(thetaStart + vv * thetaLength));
                    v.Add(radius * Math.Sin(phiStart + u * phiLength) * Math.Sin(thetaStart + vv * thetaLength));
                    row.Add(index++);
                }
                grid.Add(row);
            }
            for (int iy = 0; iy < heightSegments; iy++)
                for (int ix = 0; ix < widthSegments; ix++)
                {
                    int a = grid[iy][ix + 1], b = grid[iy][ix], c = grid[iy + 1][ix], d = grid[iy + 1][ix + 1];
                    if (iy != 0 || thetaStart > 0) { idx.Add(a); idx.Add(b); idx.Add(d); }
                    if (iy != heightSegments - 1 || thetaEnd < Math.PI) { idx.Add(b); idx.Add(c); idx.Add(d); }
                }
            return Of(v, idx);
        }

        public static Geo Octahedron(double radius, int detail)
        {
            double[] vs = { 1, 0, 0, -1, 0, 0, 0, 1, 0, 0, -1, 0, 0, 0, 1, 0, 0, -1 };
            int[] ids = { 0, 2, 4, 0, 4, 3, 0, 3, 5, 0, 5, 2, 1, 2, 5, 1, 5, 3, 1, 3, 4, 1, 4, 2 };
            var buf = new List<double>();
            void Push(V3 p) { buf.Add(p.x); buf.Add(p.y); buf.Add(p.z); }
            for (int i = 0; i < ids.Length; i += 3)
            {
                var a = new V3().FromArray(vs, ids[i] * 3);
                var b = new V3().FromArray(vs, ids[i + 1] * 3);
                var c = new V3().FromArray(vs, ids[i + 2] * 3);
                int cols = detail + 1;
                var grid = new V3[cols + 1][];
                for (int ii = 0; ii <= cols; ii++)
                {
                    var aj = a.Clone().Lerp(c, (double)ii / cols);
                    var bj = b.Clone().Lerp(c, (double)ii / cols);
                    int rows = cols - ii;
                    grid[ii] = new V3[rows + 1];
                    for (int j = 0; j <= rows; j++) grid[ii][j] = j == 0 && ii == cols ? aj : aj.Clone().Lerp(bj, (double)j / rows);
                }
                for (int ii = 0; ii < cols; ii++)
                    for (int j = 0; j < 2 * (cols - ii) - 1; j++)
                    {
                        int k = j / 2;
                        if (j % 2 == 0) { Push(grid[ii][k + 1]); Push(grid[ii + 1][k]); Push(grid[ii][k]); }
                        else { Push(grid[ii][k + 1]); Push(grid[ii + 1][k + 1]); Push(grid[ii + 1][k]); }
                    }
            }
            var t = new V3();
            for (int i = 0; i < buf.Count; i += 3)
            {
                t.Set(buf[i], buf[i + 1], buf[i + 2]).Normalize().MultiplyScalar(radius);
                buf[i] = t.x; buf[i + 1] = t.y; buf[i + 2] = t.z;
            }
            return Of(buf, null);
        }
    }

    public sealed class Ray
    {
        public V3 origin = new V3(), direction = new V3(0, 0, -1);
        public Ray Copy(Ray r) { origin.Copy(r.origin); direction.Copy(r.direction); return this; }
        public V3 At(double t, V3 o) => o.Copy(origin).AddScaledVector(direction, t);
        public Ray ApplyMatrix4(M4 m)
        {
            origin.ApplyMatrix4(m);
            direction.TransformDirection(m);
            return this;
        }

        /// <summary>three.js の Ray.intersectTriangle と同じ</summary>
        public V3 IntersectTriangle(V3 a, V3 b, V3 c, bool backfaceCulling, V3 target)
        {
            var e1 = new V3().SubVectors(b, a);
            var e2 = new V3().SubVectors(c, a);
            var n = new V3().CrossVectors(e1, e2);
            double DdN = direction.Dot(n);
            double sign;
            if (DdN > 0) { if (backfaceCulling) return null; sign = 1; }
            else if (DdN < 0) { sign = -1; DdN = -DdN; }
            else return null;
            var diff = new V3().SubVectors(origin, a);
            double DdQxE2 = sign * direction.Dot(e2.CrossVectors(diff, e2));
            if (DdQxE2 < 0) return null;
            double DdE1xQ = sign * direction.Dot(e1.Cross(diff));
            if (DdE1xQ < 0) return null;
            if (DdQxE2 + DdE1xQ > DdN) return null;
            double QdN = -sign * diff.Dot(n);
            if (QdN < 0) return null;
            return At(QdN / DdN, target);
        }
    }

    /// <summary>当てる物。matrixWorld は呼ぶ側が決める（three.js の Mesh と同じ）</summary>
    public sealed class Pickable
    {
        public string name, tag;
        public Geo geo;
        public M4 matrixWorld = new M4();
        public bool visible = true;
        /// <summary>FrontSide なら裏からは当たらない（three.js の既定）</summary>
        public bool doubleSide;
        public object user;
    }

    public sealed class Hit
    {
        public double distance;
        public V3 point;
        public Pickable obj;
    }

    public sealed class Raycaster
    {
        public Ray ray = new Ray();
        public double near = 0, far = double.PositiveInfinity;

        /// <summary>three.js の Raycaster.setFromCamera（透視投影）</summary>
        public void SetFromCamera(double x, double y, Camera cam)
        {
            ray.origin.SetFromMatrixPosition(cam.matrixWorld);
            ray.direction.Set(x, y, 0.5).Unproject(cam).Sub(ray.origin).Normalize();
        }

        /// <summary>近い順（同じ距離なら並べた順。JS の sort は安定）</summary>
        public List<Hit> Intersect(IEnumerable<Pickable> objs)
        {
            var hits = new List<Hit>();
            var a = new V3(); var b = new V3(); var c = new V3(); var p = new V3();
            foreach (var o in objs)
            {
                var inv = o.matrixWorld.Clone().Invert();
                var r = new Ray().Copy(ray).ApplyMatrix4(inv);
                int n = o.geo.TriangleCount;
                for (int t = 0; t < n; t++)
                {
                    o.geo.Triangle(t, out int ia, out int ib, out int ic);
                    o.geo.Vertex(ia, a); o.geo.Vertex(ib, b); o.geo.Vertex(ic, c);
                    if (r.IntersectTriangle(a, b, c, !o.doubleSide, p) == null) continue;
                    var world = p.Clone().ApplyMatrix4(o.matrixWorld);
                    double d = ray.origin.DistanceTo(world);
                    if (d < near || d > far) continue;
                    hits.Add(new Hit { distance = d, point = world, obj = o });
                }
            }
            // 安定な並べ替え
            return hits.Select((h, k) => (h, k)).OrderBy(x => x.h.distance).ThenBy(x => x.k).Select(x => x.h).ToList();
        }
    }
}
