using System;
using System.Collections.Generic;
using Zetta3D.Runtime;

namespace Zetta3D.Editor
{
    /// <summary>A mesh as <see cref="ClothLayers"/> reads it.</summary>
    sealed class ClothLayerMesh
    {
        public float[] Points;
        /// <summary>Three point numbers a triangle; null when every three points are one.</summary>
        public int[] Triangles;
        /// <summary>The bone that carries most of each point, and its limb.</summary>
        public int[] Bone, Limb;
    }

    /// <summary>
    /// WHAT OF THE BODY LIES OVER A GARMENT: belts and their buckles, pouches, buttons, a cape. The garment is kept UNDER these,
    /// where it is kept out of the rest. A port of zetta3d.ai's <c>lib/outfit/cloth-layers.ts</c>; keep the two the same.
    ///
    /// BOTH WAYS ARE LOOKED: from a point in to its bone's line, and as far out the other way. Skin, and what is worn under a
    /// garment, have the garment outside them. What lies over it has it inside, and nothing of it outside. Points with both, or
    /// neither, say nothing. Then each PIECE of the mesh (what its triangles join) is as most of its points say, whole: half a
    /// belt is not under what the other half is over.
    /// </summary>
    sealed class ClothLayers
    {
        /// <summary>Metres: how far in and out a garment is looked for, and how near the line it must be.</summary>
        const double Inward = 0.12;
        const double Outward = 0.3;
        const double BesideLine = 0.009;
        /// <summary>How close the garment's points are taken to be, and the steps of a look along the line.</summary>
        const double Filled = 0.009;
        const double LookStep = 0.02;
        /// <summary>About this many points of the body are asked.</summary>
        const double Asked = 7000;
        /// <summary>With this share of its votes one way a piece is all that way; between, each point is as those near it (metres).</summary>
        const double ClearCut = 0.8;
        const double VotesNear = 0.05;

        readonly double _metre, _step, _wide;
        readonly float[] _lines;
        readonly byte[] _arms;
        /// <summary>The garment as points so close together that no line passes between them, its sleeves apart from the rest.</summary>
        readonly float[][] _cloth = new float[2][];
        readonly ClothCells[] _tables = new ClothCells[2];

        /// <summary>
        /// For each of <paramref name="body"/>'s meshes, 1 for each point that lies over <paramref name="garment"/>; null for one
        /// with none. <paramref name="lines"/>: each bone's line, six numbers (from its joint to the next one's).
        /// <paramref name="arms"/>: 1 for each limb that is an arm: a sleeve says nothing of what lies on the hips beside it.
        /// <paramref name="metre"/>: bind space units in a metre.
        /// </summary>
        public static List<byte[]> LyingOver(IReadOnlyList<ClothLayerMesh> body, ClothLayerMesh garment, float[] lines, byte[] arms, double metre)
        {
            var over = new List<byte[]>();
            var total = 0;
            foreach (var mesh in body) total += mesh.Points.Length / 3;
            var layers = new ClothLayers(garment, lines, arms, metre);
            foreach (var mesh in body) over.Add(layers.Over(mesh, total));
            return over;
        }

        ClothLayers(ClothLayerMesh garment, float[] lines, byte[] arms, double metre)
        {
            _metre = metre;
            _lines = lines;
            _arms = arms;
            var spacing = Filled * metre;
            var filled = new List<float>();
            var of = new List<int>();
            Fill(garment, spacing, filled, of);
            var every = filled.ToArray();
            var ids = ClothCells.Weld(every, 0.6 * spacing, out _);
            var body = new List<float>();
            var sleeves = new List<float>();
            for (int i = 0, kept = 0; i < of.Count; i++)
            {
                if (ids[i] != kept) continue;
                kept++;
                var to = arms[garment.Limb[of[i]]] != 0 ? sleeves : body;
                for (var k = 0; k < 3; k++) to.Add(every[i * 3 + k]);
            }
            _step = LookStep * metre;
            _wide = BesideLine * metre;
            _cloth[0] = body.ToArray();
            _cloth[1] = sleeves.ToArray();
            for (var a = 0; a < 2; a++) _tables[a] = new ClothCells(_cloth[a], _cloth[a].Length / 3, _step);
        }

        /// <summary>The nearest cloth along a line from a place, as far as <paramref name="most"/>.</summary>
        double Look(int arm, double x, double y, double z, double dx, double dy, double dz, double most)
        {
            var points = _cloth[arm];
            var table = _tables[arm];
            var nearest = double.PositiveInfinity;
            for (var k = 0; k * _step <= most && double.IsPositiveInfinity(nearest); k++)
            {
                var s = k * _step;
                var found = table.Round(x + dx * s, y + dy * s, z + dz * s, _step);
                for (var f = 0; f < found; f++)
                {
                    var j = table.Found[f] * 3;
                    var gx = points[j] - x;
                    var gy = points[j + 1] - y;
                    var gz = points[j + 2] - z;
                    var along = gx * dx + gy * dy + gz * dz;
                    if (along <= 0 || along >= nearest || gx * gx + gy * gy + gz * gz - along * along > _wide * _wide) continue;
                    nearest = along;
                }
            }
            return nearest;
        }

        /// <summary>What a point says: 1 over, -1 under, 0 nothing.</summary>
        int Ask(ClothLayerMesh mesh, int i)
        {
            var lines = _lines;
            double x = mesh.Points[i * 3], y = mesh.Points[i * 3 + 1], z = mesh.Points[i * 3 + 2];
            var b = mesh.Bone[i] * 6;
            var ex = (double)lines[b + 3] - lines[b];
            var ey = (double)lines[b + 4] - lines[b + 1];
            var ez = (double)lines[b + 5] - lines[b + 2];
            var size = ex * ex + ey * ey + ez * ez;
            var t = size > 1e-18 ? Math.Min(1, Math.Max(0, ((x - lines[b]) * ex + (y - lines[b + 1]) * ey + (z - lines[b + 2]) * ez) / size)) : 0;
            var dx = lines[b] + ex * t - x;
            var dy = lines[b + 1] + ey * t - y;
            var dz = lines[b + 2] + ez * t - z;
            var far = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (far < 0.01 * _metre) return 0;
            dx /= far;
            dy /= far;
            dz /= far;
            var arm = _arms[mesh.Limb[i]] != 0 ? 1 : 0;
            var outward = Look(arm, x, y, z, -dx, -dy, -dz, Outward * _metre);
            var inward = Look(arm, x, y, z, dx, dy, dz, Math.Min(far, Inward * _metre));
            var isIn = !double.IsPositiveInfinity(inward);
            var isOut = !double.IsPositiveInfinity(outward);
            if (isIn && isOut)
            {
                // Cloth on both sides: only right against it, and then whichever is plainly nearer.
                if (Math.Min(inward, outward) > 0.02 * _metre) return 0;
                return inward * 3 < outward ? 1 : outward * 3 < inward ? -1 : 0;
            }
            return isIn ? 1 : isOut ? -1 : 0;
        }

        byte[] Over(ClothLayerMesh mesh, int total)
        {
            var points = mesh.Points;
            var index = mesh.Triangles;
            var count = points.Length / 3;
            /* ITS PIECES: the points its triangles join. */
            var ids = ClothCells.Weld(points, 1e-4 * _metre, out var welded);
            var root = new int[welded];
            for (var i = 0; i < welded; i++) root[i] = i;
            var corners = index != null ? index.Length : count;
            for (var f = 0; f + 2 < corners; f += 3)
            {
                var a = Top(root, ids[index != null ? index[f] : f]);
                for (var k = 1; k < 3; k++) root[Top(root, ids[index != null ? index[f + k] : f + k])] = a;
            }
            var size = new int[welded];
            var piece = new int[count];
            for (var i = 0; i < count; i++)
            {
                piece[i] = Top(root, ids[i]);
                size[piece[i]]++;
            }

            /* A few points of each piece are asked: more of a large one, and enough of a small one. */
            var met = new int[welded];
            var yes = new int[welded];
            var no = new int[welded];
            var asked = new List<float>();
            var said = new List<int>();
            var ofPiece = new List<int>();
            for (var i = 0; i < count; i++)
            {
                var p = piece[i];
                var each = (int)Math.Max(1, Math.Floor(size[p] / Math.Max(16, Asked * size[p] / total)));
                met[p]++;
                if (met[p] % each != 0) continue;
                var vote = Ask(mesh, i);
                if (vote == 0) continue;
                if (vote > 0) yes[p]++;
                else no[p]++;
                for (var k = 0; k < 3; k++) asked.Add(points[i * 3 + k]);
                said.Add(vote);
                ofPiece.Add(p);
            }

            var near = VotesNear * _metre;
            var votes = new ClothCells(asked.ToArray(), said.Count, near);
            var over = new byte[count];
            var any = false;
            for (var i = 0; i < count; i++)
            {
                var p = piece[i];
                var all = yes[p] + no[p];
                if (yes[p] == 0) continue;
                if (yes[p] >= ClearCut * all) over[i] = 1;
                else if (no[p] < ClearCut * all)
                {
                    // One piece of both: a body made in one with its belt. Each point as those of the piece near it said.
                    double sum = 0;
                    var found = votes.Round(points[i * 3], points[i * 3 + 1], points[i * 3 + 2], near);
                    for (var f = 0; f < found; f++)
                        if (ofPiece[votes.Found[f]] == p) sum += said[votes.Found[f]] * (1 - Math.Sqrt(votes.Apart[f]) / near);
                    if (sum > 0) over[i] = 1;
                }
                if (over[i] != 0) any = true;
            }
            return any ? over : null;
        }

        static int Top(int[] root, int from)
        {
            var i = from;
            while (root[i] != i)
            {
                root[i] = root[root[i]];
                i = root[i];
            }
            return i;
        }

        /// <summary>A mesh's points, and more inside each triangle with a side longer than <paramref name="spacing"/>. <paramref name="of"/>: the point of the mesh nearest each.</summary>
        static void Fill(ClothLayerMesh mesh, double spacing, List<float> at, List<int> of)
        {
            var points = mesh.Points;
            var index = mesh.Triangles;
            var total = points.Length / 3;
            for (var i = 0; i < total; i++)
            {
                for (var k = 0; k < 3; k++) at.Add(points[i * 3 + k]);
                of.Add(i);
            }
            var corners = index != null ? index.Length : total;
            for (var f = 0; f + 2 < corners && of.Count < total + 400000; f += 3)
            {
                var a = index != null ? index[f] : f;
                var b = index != null ? index[f + 1] : f + 1;
                var c = index != null ? index[f + 2] : f + 2;
                var longest = Math.Max(Math.Max(ClothSkin.SideOf(points, a, b), ClothSkin.SideOf(points, b, c)), ClothSkin.SideOf(points, a, c));
                var steps = (int)Math.Min(64, Math.Ceiling(longest / spacing));
                for (var i = 0; steps > 1 && i <= steps; i++)
                for (var j = 0; j <= steps - i; j++)
                {
                    var k = steps - i - j;
                    if (i == steps || j == steps || k == steps) continue;
                    var u = (double)i / steps;
                    var v = (double)j / steps;
                    var w = (double)k / steps;
                    for (var r = 0; r < 3; r++) at.Add((float)(points[a * 3 + r] * u + points[b * 3 + r] * v + points[c * 3 + r] * w));
                    of.Add(u >= v && u >= w ? a : v >= w ? b : c);
                }
            }
        }
    }
}
