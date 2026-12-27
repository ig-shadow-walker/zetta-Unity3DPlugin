using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// DRAWING A GARMENT FROM ITS HANDLES. Each point is tied to the TRIANGLES of handles under it (where in the triangle it lies
    /// and how far off it) and put back there each frame. Skinned to its nearest handles instead, cloth creases wherever two
    /// neighbours' guessed turns differ, and the handles show as dents. A point takes up to three triangles, blended by how near;
    /// one with no triangle near follows its handles' own turns. A port of zetta3d.ai's <c>lib/outfit/cloth-draw.ts</c>; keep the two the same.
    /// </summary>
    public sealed class ClothDraw
    {
        const int Triangles = 3;
        /// <summary>A triangle with a corner sharper than this (degrees) is not used: it turns too much.</summary>
        const double Sharpest = 18;
        /// <summary>A triangle is near a point within this many spacings of its edge.</summary>
        const double NearWithin = 0.75;

        /// <summary>The drawn points and normals in the scene, written by <see cref="Update"/>.</summary>
        public readonly ClothDrawn Scene;

        readonly ClothRig _rig;
        readonly float[] _points, _normals;
        readonly int[] _triangles;
        readonly int _triCount;
        readonly double[] _restFrame;
        readonly int[] _slots;
        readonly float[] _across, _shares;
        readonly double[] _corner, _sides, _lift, _turn;
        readonly double[] _frame = new double[10];

        struct Placed
        {
            public int Triangle;
            public double U, V, Off, Score;
        }

        /// <summary>Null when the net has no triangle (a strap, a cord).</summary>
        public static ClothDraw Create(ClothRig rig, float[] points, float[] normals)
        {
            var triangles = NetTriangles(rig);
            return triangles.Length == 0 ? null : new ClothDraw(rig, points, normals, triangles);
        }

        ClothDraw(ClothRig rig, float[] points, float[] normals, int[] triangles)
        {
            _rig = rig;
            _points = points;
            _normals = normals;
            _triangles = triangles;
            _triCount = triangles.Length / 3;
            var total = points.Length / 3;
            var r = rig.Rest;

            /* EACH TRIANGLE AT REST: its frame and its size. */
            _restFrame = new double[_triCount * 9];
            var restSize = new double[_triCount];
            var byHandle = new List<int>[rig.Count];
            for (var n = 0; n < rig.Count; n++) byHandle[n] = new List<int>();
            for (var t = 0; t < _triCount; t++)
            {
                int a = triangles[t * 3], b = triangles[t * 3 + 1], c = triangles[t * 3 + 2];
                FrameOf(r[a * 3], r[a * 3 + 1], r[a * 3 + 2], r[b * 3], r[b * 3 + 1], r[b * 3 + 2], r[c * 3], r[c * 3 + 1], r[c * 3 + 2], _frame);
                for (var k = 0; k < 9; k++) _restFrame[t * 9 + k] = _frame[k];
                restSize[t] = _frame[9];
                byHandle[a].Add(t);
                byHandle[b].Add(t);
                byHandle[c].Add(t);
            }

            /* EACH POINT ON ITS TRIANGLES: where in each, how far off it, and its share. */
            _slots = new int[total * Triangles];
            for (var i = 0; i < _slots.Length; i++) _slots[i] = -1;
            _across = new float[total * Triangles * 3];
            _shares = new float[total * Triangles];
            var near = NearWithin * rig.Spacing;
            // Scores this close are the same one, but for rounding.
            var alike = 1e-6 * rig.Spacing;
            var seen = new HashSet<int>();
            var best = new List<Placed>();
            var handles = new List<int>();
            for (var i = 0; i < total; i++)
            {
                seen.Clear();
                best.Clear();
                handles.Clear();
                handles.Add(rig.Own[i]);
                for (var k = i * 4; k < i * 4 + 4; k++)
                    if (rig.Weights[k] > 0) handles.Add(rig.NearHandles[k]);
                foreach (var h in handles)
                foreach (var t in byHandle[h])
                {
                    if (!seen.Add(t)) continue;
                    if (!PlaceOn(points[i * 3], points[i * 3 + 1], points[i * 3 + 2], r, triangles[t * 3], triangles[t * 3 + 1], triangles[t * 3 + 2], out var u, out var v, out var off, out var outside)) continue;
                    if (outside > near) continue;
                    var score = outside + Math.Abs(off) * 0.35;
                    // Kept in order, best first; of two alike (a point that is a triangle's corner touches many), the one found first.
                    var at = best.Count;
                    while (at > 0 && best[at - 1].Score > score + alike) at--;
                    best.Insert(at, new Placed { Triangle = t, U = u, V = v, Off = off, Score = score });
                }
                if (best.Count == 0) continue;
                double sum = 0;
                var kept = Math.Min(Triangles, best.Count);
                for (var k = 0; k < kept; k++)
                {
                    var slot = i * Triangles + k;
                    var d = best[k].Score + 0.25 * rig.Spacing;
                    var share = 1 / (d * d);
                    _slots[slot] = best[k].Triangle;
                    _across[slot * 3] = (float)best[k].U;
                    _across[slot * 3 + 1] = (float)best[k].V;
                    _across[slot * 3 + 2] = (float)(best[k].Off / restSize[best[k].Triangle]);
                    _shares[slot] = (float)share;
                    sum += share;
                }
                for (var k = 0; k < kept; k++) _shares[i * Triangles + k] = (float)(_shares[i * Triangles + k] / sum);
            }

            _corner = new double[_triCount * 3];
            _sides = new double[_triCount * 6];
            _lift = new double[_triCount * 3];
            _turn = new double[_triCount * 9];
            Scene = new ClothDrawn { At = new float[total * 3], Normal = normals != null ? new float[total * 3] : null };
        }

        /// <summary>Triangles of the net: three handles each joined to the other two, well shaped.</summary>
        internal static int[] NetTriangles(ClothRig rig)
        {
            var linked = new List<int>[rig.Count];
            var isLinked = new HashSet<long>();
            for (var n = 0; n < rig.Count; n++) linked[n] = new List<int>();
            for (var e = 0; e < rig.Edges.Length; e += 2)
            {
                int a = rig.Edges[e], b = rig.Edges[e + 1];
                linked[a].Add(b);
                linked[b].Add(a);
                isLinked.Add((long)a * rig.Count + b);
                isLinked.Add((long)b * rig.Count + a);
            }
            var r = rig.Rest;
            var cosSharpest = Math.Cos(Sharpest * Math.PI / 180);
            double Corner(int a, int b, int c)
            {
                double ux = (double)r[b * 3] - r[a * 3], uy = (double)r[b * 3 + 1] - r[a * 3 + 1], uz = (double)r[b * 3 + 2] - r[a * 3 + 2];
                double vx = (double)r[c * 3] - r[a * 3], vy = (double)r[c * 3 + 1] - r[a * 3 + 1], vz = (double)r[c * 3 + 2] - r[a * 3 + 2];
                var lu = Math.Sqrt(ux * ux + uy * uy + uz * uz);
                var lv = Math.Sqrt(vx * vx + vy * vy + vz * vz);
                return lu > 1e-12 && lv > 1e-12 ? (ux * vx + uy * vy + uz * vz) / (lu * lv) : 1;
            }
            var to = new List<int>();
            for (var a = 0; a < rig.Count; a++)
            foreach (var b in linked[a])
            {
                if (b <= a) continue;
                foreach (var c in linked[b])
                {
                    if (c <= b || !isLinked.Contains((long)a * rig.Count + c)) continue;
                    if (Corner(a, b, c) > cosSharpest || Corner(b, c, a) > cosSharpest || Corner(c, a, b) > cosSharpest) continue;
                    to.Add(a);
                    to.Add(b);
                    to.Add(c);
                }
            }
            return to.ToArray();
        }

        /// <summary>
        /// Writes every point of <see cref="Scene"/>. <paramref name="at"/>: each handle now. <paramref name="handles"/>: each
        /// handle's rest-to-scene matrix.
        /// </summary>
        public void Update(float[] at, float[] handles)
        {
            var frame = _frame;
            for (var t = 0; t < _triCount; t++)
            {
                int a = _triangles[t * 3] * 3, b = _triangles[t * 3 + 1] * 3, c = _triangles[t * 3 + 2] * 3;
                double ax = at[a], ay = at[a + 1], az = at[a + 2];
                double bx = at[b], by = at[b + 1], bz = at[b + 2];
                double cx = at[c], cy = at[c + 1], cz = at[c + 2];
                _corner[t * 3] = ax;
                _corner[t * 3 + 1] = ay;
                _corner[t * 3 + 2] = az;
                _sides[t * 6] = bx - ax;
                _sides[t * 6 + 1] = by - ay;
                _sides[t * 6 + 2] = bz - az;
                _sides[t * 6 + 3] = cx - ax;
                _sides[t * 6 + 4] = cy - ay;
                _sides[t * 6 + 5] = cz - az;
                FrameOf(ax, ay, az, bx, by, bz, cx, cy, cz, frame);
                _lift[t * 3] = frame[6] * frame[9];
                _lift[t * 3 + 1] = frame[7] * frame[9];
                _lift[t * 3 + 2] = frame[8] * frame[9];
                if (Scene.Normal == null) continue;
                var q = t * 9;
                for (var row = 0; row < 3; row++)
                for (var col = 0; col < 3; col++)
                    _turn[q + col * 3 + row] = frame[row] * _restFrame[q + col] + frame[3 + row] * _restFrame[q + 3 + col] + frame[6 + row] * _restFrame[q + 6 + col];
            }
            var total = _points.Length / 3;
            for (var i = 0; i < total; i++)
            {
                double x = 0, y = 0, z = 0, nx = 0, ny = 0, nz = 0, rx = 0, ry = 0, rz = 0;
                if (_normals != null)
                {
                    rx = _normals[i * 3];
                    ry = _normals[i * 3 + 1];
                    rz = _normals[i * 3 + 2];
                }
                if (_slots[i * Triangles] < 0)
                {
                    double sx = _points[i * 3], sy = _points[i * 3 + 1], sz = _points[i * 3 + 2];
                    for (var k = i * 4; k < i * 4 + 4; k++)
                    {
                        double w = _rig.Weights[k];
                        if (w <= 0) continue;
                        var o = _rig.NearHandles[k] * 16;
                        x += w * (handles[o] * sx + handles[o + 4] * sy + handles[o + 8] * sz + handles[o + 12]);
                        y += w * (handles[o + 1] * sx + handles[o + 5] * sy + handles[o + 9] * sz + handles[o + 13]);
                        z += w * (handles[o + 2] * sx + handles[o + 6] * sy + handles[o + 10] * sz + handles[o + 14]);
                        nx += w * (handles[o] * rx + handles[o + 4] * ry + handles[o + 8] * rz);
                        ny += w * (handles[o + 1] * rx + handles[o + 5] * ry + handles[o + 9] * rz);
                        nz += w * (handles[o + 2] * rx + handles[o + 6] * ry + handles[o + 10] * rz);
                    }
                }
                else
                {
                    for (var slot = i * Triangles; slot < i * Triangles + Triangles; slot++)
                    {
                        var t = _slots[slot];
                        if (t < 0) break;
                        double w = _shares[slot], u = _across[slot * 3], v = _across[slot * 3 + 1], off = _across[slot * 3 + 2];
                        x += w * (_corner[t * 3] + u * _sides[t * 6] + v * _sides[t * 6 + 3] + off * _lift[t * 3]);
                        y += w * (_corner[t * 3 + 1] + u * _sides[t * 6 + 1] + v * _sides[t * 6 + 4] + off * _lift[t * 3 + 1]);
                        z += w * (_corner[t * 3 + 2] + u * _sides[t * 6 + 2] + v * _sides[t * 6 + 5] + off * _lift[t * 3 + 2]);
                        if (Scene.Normal == null) continue;
                        var q = t * 9;
                        nx += w * (_turn[q] * rx + _turn[q + 3] * ry + _turn[q + 6] * rz);
                        ny += w * (_turn[q + 1] * rx + _turn[q + 4] * ry + _turn[q + 7] * rz);
                        nz += w * (_turn[q + 2] * rx + _turn[q + 5] * ry + _turn[q + 8] * rz);
                    }
                }
                Scene.At[i * 3] = (float)x;
                Scene.At[i * 3 + 1] = (float)y;
                Scene.At[i * 3 + 2] = (float)z;
                if (Scene.Normal == null) continue;
                Scene.Normal[i * 3] = (float)nx;
                Scene.Normal[i * 3 + 1] = (float)ny;
                Scene.Normal[i * 3 + 2] = (float)nz;
            }
        }

        /// <summary>Points and normals taken from the scene into another space: <paramref name="e"/> is the matrix there.</summary>
        internal static void CarryInto(double[] e, ClothDrawn scene, float[] position, float[] normal)
        {
            for (var i = 0; i < position.Length; i += 3)
            {
                double x = scene.At[i], y = scene.At[i + 1], z = scene.At[i + 2];
                position[i] = (float)(e[0] * x + e[4] * y + e[8] * z + e[12]);
                position[i + 1] = (float)(e[1] * x + e[5] * y + e[9] * z + e[13]);
                position[i + 2] = (float)(e[2] * x + e[6] * y + e[10] * z + e[14]);
                if (normal == null) continue;
                double nx = scene.Normal[i], ny = scene.Normal[i + 1], nz = scene.Normal[i + 2];
                var ox = e[0] * nx + e[4] * ny + e[8] * nz;
                var oy = e[1] * nx + e[5] * ny + e[9] * nz;
                var oz = e[2] * nx + e[6] * ny + e[10] * nz;
                var size = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                if (size == 0) size = 1;
                normal[i] = (float)(ox / size);
                normal[i + 1] = (float)(oy / size);
                normal[i + 2] = (float)(oz / size);
            }
        }

        /// <summary>A triangle's frame (first side, across, normal: three columns), and as a tenth number its size, the root of twice its area.</summary>
        static void FrameOf(double ax, double ay, double az, double bx, double by, double bz, double cx, double cy, double cz, double[] to)
        {
            double ux = bx - ax, uy = by - ay, uz = bz - az, vx = cx - ax, vy = cy - ay, vz = cz - az;
            var nx = uy * vz - uz * vy;
            var ny = uz * vx - ux * vz;
            var nz = ux * vy - uy * vx;
            var twice = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (twice < 1e-20)
            {
                for (var k = 0; k < 10; k++) to[k] = 0;
                to[0] = to[4] = to[8] = 1;
                return;
            }
            nx /= twice;
            ny /= twice;
            nz /= twice;
            var lu = Math.Sqrt(ux * ux + uy * uy + uz * uz);
            double tx = ux / lu, ty = uy / lu, tz = uz / lu;
            to[0] = tx;
            to[1] = ty;
            to[2] = tz;
            to[3] = ny * tz - nz * ty;
            to[4] = nz * tx - nx * tz;
            to[5] = nx * ty - ny * tx;
            to[6] = nx;
            to[7] = ny;
            to[8] = nz;
            to[9] = Math.Sqrt(twice);
        }

        /// <summary>Where a point lies on triangle a b c: two coordinates along its sides from a, how far off its face, how far outside its edge. False for a triangle with no area.</summary>
        static bool PlaceOn(double x, double y, double z, float[] rest, int a, int b, int c, out double u, out double v, out double off, out double outside)
        {
            u = v = off = outside = 0;
            double ax = rest[a * 3], ay = rest[a * 3 + 1], az = rest[a * 3 + 2];
            double ux = rest[b * 3] - ax, uy = rest[b * 3 + 1] - ay, uz = rest[b * 3 + 2] - az;
            double vx = rest[c * 3] - ax, vy = rest[c * 3 + 1] - ay, vz = rest[c * 3 + 2] - az;
            var nx = uy * vz - uz * vy;
            var ny = uz * vx - ux * vz;
            var nz = ux * vy - uy * vx;
            var twice = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (twice < 1e-20) return false;
            nx /= twice;
            ny /= twice;
            nz /= twice;
            double px = x - ax, py = y - ay, pz = z - az;
            off = px * nx + py * ny + pz * nz;
            double qx = px - off * nx, qy = py - off * ny, qz = pz - off * nz;
            var uu = ux * ux + uy * uy + uz * uz;
            var uv = ux * vx + uy * vy + uz * vz;
            var vv = vx * vx + vy * vy + vz * vz;
            var qu = qx * ux + qy * uy + qz * uz;
            var qv = qx * vx + qy * vy + qz * vz;
            var det = uu * vv - uv * uv;
            if (Math.Abs(det) < 1e-30) return false;
            u = (vv * qu - uv * qv) / det;
            v = (uu * qv - uv * qu) / det;
            var w = 1 - u - v;
            outside = Math.Max(Math.Max(0, -u), Math.Max(-v, -w)) * Math.Sqrt(twice);
            return true;
        }
    }
}
