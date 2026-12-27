using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// THE TWO FACES OF THICK CLOTH. A port of zetta3d.ai's <c>lib/outfit/cloth-faces.ts</c>; keep the two the same.
    /// A garment made as a shell has a lining some millimetres inside it, with points of its own. Moved each by itself, the
    /// lining would come out through the cloth, so the last pass moves the two together (<see cref="ClothCover"/>), and here is which
    /// goes with which: for each point, the triangle of the other face straight behind it. Cloth that is one sheet has none.
    /// </summary>
    public sealed class ClothFaces
    {
        /// <summary>Two faces no further apart than this (metres) are the two sides of one cloth, and how nearly they must face away from each other.</summary>
        const double Thick = 0.025;
        const double Facing = 0.3;
        /// <summary>So much past a triangle's side is still in it (shares): a lining is often made point behind point, and no line may pass between two.</summary>
        const double Loose = 1e-4;

        /// <summary>The points with the cloth's other face behind them, the three corners of the triangle there, and how much of each.</summary>
        public readonly int[] Backed, Behind;
        public readonly float[] Share;

        readonly float[] _points;
        readonly double _thick, _cell;
        /// <summary>Each triangle's corners and which way it faces, and which way each point does.</summary>
        readonly int[] _tri;
        readonly double[] _facing, _normal;
        /// <summary>The triangles by the cells they reach into.</summary>
        readonly int[] _head;
        readonly List<int> _next = new List<int>();
        readonly List<int> _held = new List<int>();
        /// <summary>What <see cref="Look"/> found: the shares of the triangle's second and third corner.</summary>
        double _second, _third;

        /// <summary>
        /// <paramref name="points"/>: one for each place. <paramref name="ids"/>: which of them each corner of the mesh is.
        /// <paramref name="metre"/>: their units in a metre.
        /// </summary>
        public ClothFaces(float[] points, int[] ids, int[] index, double metre)
        {
            _points = points;
            _thick = Thick * metre;
            var total = points.Length / 3;
            var count = (index != null ? index.Length : ids.Length) / 3;
            _tri = new int[count * 3];
            _facing = new double[count * 3];
            _normal = new double[total * 3];
            for (var f = 0; f < count; f++)
            {
                for (var k = 0; k < 3; k++) _tri[f * 3 + k] = ids[index != null ? index[f * 3 + k] : f * 3 + k];
                var a = _tri[f * 3] * 3;
                var b = _tri[f * 3 + 1] * 3;
                var c = _tri[f * 3 + 2] * 3;
                var ux = (double)points[b] - points[a];
                var uy = (double)points[b + 1] - points[a + 1];
                var uz = (double)points[b + 2] - points[a + 2];
                var vx = (double)points[c] - points[a];
                var vy = (double)points[c + 1] - points[a + 1];
                var vz = (double)points[c + 2] - points[a + 2];
                var nx = uy * vz - uz * vy;
                var ny = uz * vx - ux * vz;
                var nz = ux * vy - uy * vx;
                _facing[f * 3] = nx;
                _facing[f * 3 + 1] = ny;
                _facing[f * 3 + 2] = nz;
                for (var k = 0; k < 3; k++)
                {
                    var w = _tri[f * 3 + k] * 3;
                    _normal[w] += nx;
                    _normal[w + 1] += ny;
                    _normal[w + 2] += nz;
                }
            }

            /* THE TRIANGLES BY THE CELLS THEY REACH INTO, a cell as wide as most of them. */
            var widths = 0.0;
            for (var f = 0; f < count; f++) widths += Math.Max(High(f, 0) - Low(f, 0), Math.Max(High(f, 1) - Low(f, 1), High(f, 2) - Low(f, 2)));
            _cell = Math.Max(_thick, widths / Math.Max(1, count));
            var size = 64;
            while (size < count * 2) size *= 2;
            _head = new int[size];
            for (var s = 0; s < size; s++) _head[s] = -1;
            for (var f = 0; f < count; f++)
            {
                int x1 = CellOf(High(f, 0)), y1 = CellOf(High(f, 1)), z1 = CellOf(High(f, 2));
                for (var x = CellOf(Low(f, 0)); x <= x1; x++)
                for (var y = CellOf(Low(f, 1)); y <= y1; y++)
                for (var z = CellOf(Low(f, 2)); z <= z1; z++)
                {
                    var slot = ClothCells.Hash(x, y, z) & (size - 1);
                    _next.Add(_head[slot]);
                    _head[slot] = _held.Count;
                    _held.Add(f);
                }
            }

            // Which way in is, by where a few hundred of the points find one: a mesh may be wound either way.
            var each = Math.Max(1, total / 500);
            var against = 0;
            for (var i = 0; i < total; i += each) against += (Look(i, -1) >= 0 ? 1 : 0) - (Look(i, 1) >= 0 ? 1 : 0);
            var way = against >= 0 ? -1 : 1;

            var backed = new List<int>();
            var behind = new List<int>();
            var share = new List<float>();
            for (var i = 0; i < total; i++)
            {
                var f = Look(i, way);
                if (f < 0) continue;
                backed.Add(i);
                for (var k = 0; k < 3; k++) behind.Add(_tri[f * 3 + k]);
                share.Add((float)(1 - _second - _third));
                share.Add((float)_second);
                share.Add((float)_third);
            }
            Backed = backed.ToArray();
            Behind = behind.ToArray();
            Share = share.ToArray();
        }

        int CellOf(double v) => (int)Math.Floor(v / _cell);
        double Low(int f, int k) => Math.Min(_points[_tri[f * 3] * 3 + k], Math.Min(_points[_tri[f * 3 + 1] * 3 + k], _points[_tri[f * 3 + 2] * 3 + k]));
        double High(int f, int k) => Math.Max(_points[_tri[f * 3] * 3 + k], Math.Max(_points[_tri[f * 3 + 1] * 3 + k], _points[_tri[f * 3 + 2] * 3 + k]));

        /// <summary>The nearest face behind point i, <paramref name="way"/> along its normal: the triangle, or -1.</summary>
        int Look(int i, int way)
        {
            var points = _points;
            var length = Math.Sqrt(_normal[i * 3] * _normal[i * 3] + _normal[i * 3 + 1] * _normal[i * 3 + 1] + _normal[i * 3 + 2] * _normal[i * 3 + 2]);
            if (length == 0) return -1;
            var dx = _normal[i * 3] / length * way;
            var dy = _normal[i * 3 + 1] / length * way;
            var dz = _normal[i * 3 + 2] / length * way;
            double x = points[i * 3], y = points[i * 3 + 1], z = points[i * 3 + 2];
            var nearest = _thick;
            var found = -1;
            var x1 = CellOf(Math.Max(x, x + dx * _thick));
            var y1 = CellOf(Math.Max(y, y + dy * _thick));
            var z1 = CellOf(Math.Max(z, z + dz * _thick));
            for (var cx = CellOf(Math.Min(x, x + dx * _thick)); cx <= x1; cx++)
            for (var cy = CellOf(Math.Min(y, y + dy * _thick)); cy <= y1; cy++)
            for (var cz = CellOf(Math.Min(z, z + dz * _thick)); cz <= z1; cz++)
            for (var e = _head[ClothCells.Hash(cx, cy, cz) & (_head.Length - 1)]; e >= 0; e = _next[e])
            {
                var f = _held[e];
                if (_tri[f * 3] == i || _tri[f * 3 + 1] == i || _tri[f * 3 + 2] == i) continue;
                var nx = _facing[f * 3];
                var ny = _facing[f * 3 + 1];
                var nz = _facing[f * 3 + 2];
                var whole = nx * nx + ny * ny + nz * nz;
                var all = nx * dx + ny * dy + nz * dz;
                // Come out of, not into: it is the far side of the same cloth.
                if (all * -way <= Facing * Math.Sqrt(whole)) continue;
                var a = _tri[f * 3] * 3;
                var b = _tri[f * 3 + 1] * 3;
                var c = _tri[f * 3 + 2] * 3;
                var ax = points[a] - x;
                var ay = points[a + 1] - y;
                var az = points[a + 2] - z;
                var far = (ax * nx + ay * ny + az * nz) / all;
                if (far <= 0 || far > nearest || (far == nearest && f > found)) continue;
                // Where it goes through.
                var px = dx * far - ax;
                var py = dy * far - ay;
                var pz = dz * far - az;
                var ex = (double)points[b] - points[a];
                var ey = (double)points[b + 1] - points[a + 1];
                var ez = (double)points[b + 2] - points[a + 2];
                var gx = (double)points[c] - points[a];
                var gy = (double)points[c + 1] - points[a + 1];
                var gz = (double)points[c + 2] - points[a + 2];
                var second = ((py * gz - pz * gy) * nx + (pz * gx - px * gz) * ny + (px * gy - py * gx) * nz) / whole;
                var third = ((ey * pz - ez * py) * nx + (ez * px - ex * pz) * ny + (ex * py - ey * px) * nz) / whole;
                if (second < -Loose || third < -Loose || second + third > 1 + Loose) continue;
                nearest = far;
                found = f;
                _second = second;
                _third = third;
            }
            return found;
        }
    }
}
