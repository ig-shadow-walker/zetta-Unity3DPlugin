using System;

namespace Zetta3D.Runtime
{
    /// <summary>Points in a table by the cell they are in, for finding the ones round a place. A port of zetta3d.ai's <c>lib/outfit/cloth-skin.ts</c>; keep the two the same.</summary>
    public sealed class ClothCells
    {
        /// <summary>What <see cref="Round"/> found: the points, and how far off each is (squared).</summary>
        public readonly int[] Found;
        public readonly double[] Apart;
        readonly float[] _points;
        readonly int _count;
        readonly double _cell;
        readonly int[] _head, _next;
        readonly int _mask;
        double _wide = 1;

        /// <summary><paramref name="points"/>: three numbers each. <paramref name="cell"/>: how wide a cell is, the furthest <see cref="Round"/> can look.</summary>
        public ClothCells(float[] points, int count, double cell)
        {
            var size = 64;
            while (size < count * 2) size *= 2;
            _points = points;
            _count = count;
            _cell = cell;
            _head = new int[size];
            _next = new int[count];
            _mask = size - 1;
            Found = new int[count];
            Apart = new double[count];
            Fill(1);
        }

        /// <summary>Reads the points again, where they are now. <paramref name="scale"/>: how much larger the cells are than they were made.</summary>
        public void Fill(double scale)
        {
            var p = _points;
            var wide = _cell * scale;
            _wide = wide;
            for (var s = 0; s < _head.Length; s++) _head[s] = -1;
            for (var i = 0; i < _count; i++)
            {
                var s = Hash((int)Math.Floor(p[i * 3] / wide), (int)Math.Floor(p[i * 3 + 1] / wide), (int)Math.Floor(p[i * 3 + 2] / wide)) & _mask;
                _next[i] = _head[s];
                _head[s] = i;
            }
        }

        /// <summary>Finds every point within <paramref name="within"/> (a cell at most) of a place. Returns how many.</summary>
        public int Round(double x, double y, double z, double within)
        {
            var p = _points;
            var wide = _wide;
            var most = within * within;
            var x1 = (int)Math.Floor((x + within) / wide);
            var y1 = (int)Math.Floor((y + within) / wide);
            var z1 = (int)Math.Floor((z + within) / wide);
            var count = 0;
            for (var cx = (int)Math.Floor((x - within) / wide); cx <= x1; cx++)
            for (var cy = (int)Math.Floor((y - within) / wide); cy <= y1; cy++)
            for (var cz = (int)Math.Floor((z - within) / wide); cz <= z1; cz++)
            for (var i = _head[Hash(cx, cy, cz) & _mask]; i >= 0; i = _next[i])
            {
                double px = p[i * 3], py = p[i * 3 + 1], pz = p[i * 3 + 2];
                // Two cells may share a slot: a point is answered for its own.
                if ((int)Math.Floor(px / wide) != cx || (int)Math.Floor(py / wide) != cy || (int)Math.Floor(pz / wide) != cz) continue;
                var dx = px - x;
                var dy = py - y;
                var dz = pz - z;
                var far = dx * dx + dy * dy + dz * dz;
                if (far > most) continue;
                Found[count] = i;
                Apart[count] = far;
                count++;
            }
            return count;
        }

        /// <summary>A number for a cell, to find it in a table by.</summary>
        public static int Hash(int x, int y, int z) => unchecked((x * 73856093) ^ (y * 19349663) ^ (z * 83492791));

        /// <summary>
        /// Which points of a mesh are one point: a UV seam splits a corner into several. Returns each point's place, numbered in
        /// the order they are first met; <paramref name="count"/> is how many places. <paramref name="within"/>: how near counts as the same.
        /// </summary>
        public static int[] Weld(float[] points, double within, out int count)
        {
            var total = points.Length / 3;
            var ids = new int[total];
            var size = 16;
            while (size < total * 2) size *= 2;
            var table = new int[size];
            for (var s = 0; s < size; s++) table[s] = -1;
            count = 0;
            for (var i = 0; i < total; i++)
            {
                var x = (int)Math.Floor(points[i * 3] / within + 0.5);
                var y = (int)Math.Floor(points[i * 3 + 1] / within + 0.5);
                var z = (int)Math.Floor(points[i * 3 + 2] / within + 0.5);
                var slot = Hash(x, y, z) & (size - 1);
                while (true)
                {
                    var first = table[slot];
                    if (first < 0)
                    {
                        table[slot] = i;
                        ids[i] = count;
                        count++;
                        break;
                    }
                    if ((int)Math.Floor(points[first * 3] / within + 0.5) == x && (int)Math.Floor(points[first * 3 + 1] / within + 0.5) == y && (int)Math.Floor(points[first * 3 + 2] / within + 0.5) == z)
                    {
                        ids[i] = ids[first];
                        break;
                    }
                    slot = (slot + 1) & (size - 1);
                }
            }
            return ids;
        }
    }
}
