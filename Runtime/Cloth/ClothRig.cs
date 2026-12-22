using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// A GARMENT'S HANDLES — what the cloth is simulated on. A port of zetta3d.ai's <c>lib/outfit/cloth-rig.ts</c>
    /// (<c>buildClothRig</c>); keep the two the same.
    ///
    /// The garment itself is never simulated: a few hundred handles are spread evenly over it, a hand's width apart, each
    /// carried by the body's bones as the cloth round it is, and every drawn point follows the four handles nearest it. A
    /// handle is a bone (a place and a turn), so Unity draws the garment as the skinned mesh it is, skinned to its handles.
    /// "Near" is near in space AND carried alike (by the same limb), so a sleeve's handles do not pull the coat's side; and a
    /// point is put on its sheet before its handles are chosen, so a lining and the cloth over it cannot pass through each
    /// other. The comments of the TypeScript say why each rule is there.
    /// </summary>
    public sealed class ClothRig
    {
        /// <summary>Handles each drawn point follows.</summary>
        public const int Near = 4;
        /// <summary>Bones each handle is carried by.</summary>
        public const int Carried = 6;

        const int Pool = 16000;
        const double CarriedApartSpacings = 2.2;
        const double CarriedAlike = 0.3;
        const double Sheet = 0.25;
        const int Joined = 8;
        const double JoinedWithin = 2.8;
        const double HeldShare = 0.5;
        const double DepthMost = 0.7;

        /// <summary>How many handles.</summary>
        public int Count;
        /// <summary>Where each handle rests, in the space the points were given in (three numbers each).</summary>
        public float[] Rest;
        /// <summary>The bones each handle is carried by (<see cref="Carried"/> each, as the points' own bone indices), and each one's share.</summary>
        public int[] Bones;
        public float[] Shares;
        /// <summary>1 where a handle is held to the body.</summary>
        public byte[] Held;
        /// <summary>Pairs of handles joined in the net.</summary>
        public int[] Edges;
        /// <summary>How far along the cloth each handle is from the nearest held one (0 held; +∞ when none is).</summary>
        public float[] Along;
        /// <summary>That held handle, or -1.</summary>
        public int[] Anchor;
        /// <summary>How far each handle's own points reach off its patch, on either face: pleats, a lining. Null in a cloth set up before it was kept.</summary>
        public float[] Depth;
        /// <summary>For each drawn point: the handle whose patch it is in.</summary>
        public int[] Own;
        /// <summary>For each drawn point: its <see cref="Near"/> handles and each one's share.</summary>
        public int[] NearHandles;
        public float[] Weights;
        /// <summary>How far apart neighbouring handles are.</summary>
        public float Spacing;

        static double CarriedApartOf(double differ) => differ <= CarriedAlike ? 0 : (differ - CarriedAlike) * 2 / (2 - CarriedAlike);

        /// <summary>Unit vector along the direction a symmetric 3×3 matrix squashes most: a patch's normal.</summary>
        static bool Thinnest(double xx, double yy, double zz, double xy, double xz, double yz, float[] output)
        {
            var off = xy * xy + xz * xz + yz * yz;
            var q = (xx + yy + zz) / 3;
            var p2 = (xx - q) * (xx - q) + (yy - q) * (yy - q) + (zz - q) * (zz - q) + 2 * off;
            if (p2 < 1e-18) return false;
            var p = Math.Sqrt(p2 / 6);
            var a = (xx - q) / p;
            var b = (yy - q) / p;
            var c = (zz - q) / p;
            var d = xy / p;
            var e = xz / p;
            var f = yz / p;
            var half = Math.Min(1, Math.Max(-1, (a * (b * c - f * f) - d * (d * c - f * e) + e * (d * f - b * e)) / 2));
            var least = q + 2 * p * Math.Cos(Math.Acos(half) / 3 + 2 * Math.PI / 3);
            double[] r0 = { xx - least, xy, xz };
            double[] r1 = { xy, yy - least, yz };
            double[] r2 = { xz, yz, zz - least };
            var rows = new[] { (r0, r1), (r0, r2), (r1, r2) };
            double best = 0;
            foreach (var (u, v) in rows)
            {
                var x = u[1] * v[2] - u[2] * v[1];
                var y = u[2] * v[0] - u[0] * v[2];
                var z = u[0] * v[1] - u[1] * v[0];
                var size = x * x + y * y + z * z;
                if (size <= best) continue;
                best = size;
                output[0] = (float)x;
                output[1] = (float)y;
                output[2] = (float)z;
            }
            if (best < 1e-24) return false;
            var length = Math.Sqrt(best);
            output[0] = (float)(output[0] / length);
            output[1] = (float)(output[1] / length);
            output[2] = (float)(output[2] / length);
            return true;
        }

        /// <summary>
        /// The handles for a garment. <paramref name="points"/>: its points at rest (any space with the same measure as
        /// <paramref name="spacing"/>). <paramref name="skinIndex"/>/<paramref name="skinWeight"/>: the bones carrying each point,
        /// four each. <paramref name="pinned"/>: 1 for each point held to the body. <paramref name="trunk"/>: 1 for each bone of the
        /// body's trunk. <paramref name="carrier"/>: for each bone, what it is part of (the trunk 0, each limb its own number).
        /// </summary>
        public static ClothRig Build(float[] points, int[] skinIndex, float[] skinWeight, byte[] pinned, float spacing, int most = 640, byte[] trunk = null, int[] carrier = null)
        {
            var total = points.Length / 3;
            if (total == 0)
            {
                return new ClothRig
                {
                    Rest = new float[0], Bones = new int[0], Shares = new float[0], Held = new byte[0], Edges = new int[0], Along = new float[0],
                    Anchor = new int[0], Own = new int[0], NearHandles = new int[0], Weights = new float[0], Spacing = spacing,
                };
            }

            /* HOW EACH POINT IS CARRIED: its bones' carriers, each with its share. */
            var kinIndex = skinIndex;
            var kinWeight = skinWeight;
            if (carrier != null)
            {
                var index = new int[total * 4];
                var weight = new float[total * 4];
                for (var i = 0; i < total; i++)
                {
                    for (var k = i * 4; k < i * 4 + 4; k++)
                    {
                        if (!(skinWeight[k] > 0)) continue;
                        var of = skinIndex[k] >= 0 && skinIndex[k] < carrier.Length ? carrier[skinIndex[k]] : 0;
                        var slot = i * 4;
                        while (weight[slot] > 0 && index[slot] != of) slot++;
                        index[slot] = of;
                        weight[slot] = (float)((double)weight[slot] + skinWeight[k]);
                    }
                }
                kinIndex = index;
                kinWeight = weight;
            }

            /* WHERE THE HANDLES GO: each new one the point furthest from all the handles so far (in space and in carrying). */
            var stride = Math.Max(1, (int)Math.Ceiling(total / (double)Pool));
            var pool = (int)Math.Ceiling(total / (double)stride);
            var reach = new float[pool];
            var off = new float[pool];
            var poolSize = new float[pool];
            for (var p = 0; p < pool; p++)
            {
                reach[p] = float.PositiveInfinity;
                off[p] = float.PositiveInfinity;
                for (var k = 0; k < 4; k++)
                {
                    double w = kinWeight[p * stride * 4 + k];
                    poolSize[p] = (float)(poolSize[p] + w * w);
                }
            }
            var carriedSeed = (CarriedApartSpacings * spacing) * (CarriedApartSpacings * spacing) / 2;
            var seeds = new List<int>();
            var next = 0;
            for (var p = 1; p < pool; p++)
                if (points[p * stride * 3 + 1] > points[next * stride * 3 + 1]) next = p;
            var gap = double.PositiveInfinity;
            while (seeds.Count < most)
            {
                var seed = next * stride;
                seeds.Add(seed);
                double sx = points[seed * 3], sy = points[seed * 3 + 1], sz = points[seed * 3 + 2];
                double seedSize = poolSize[next];
                double far = -1;
                for (var p = 0; p < pool; p++)
                {
                    var i = p * stride * 3;
                    var dx = points[i] - sx;
                    var dy = points[i + 1] - sy;
                    var dz = points[i + 2] - sz;
                    var d = dx * dx + dy * dy + dz * dz;
                    if (d < reach[p])
                    {
                        var j = p * stride * 4;
                        double shared = 0;
                        for (var k = 0; k < 4; k++)
                        {
                            double share = kinWeight[j + k];
                            if (share <= 0) continue;
                            var bone = kinIndex[j + k];
                            for (var s = 0; s < 4; s++)
                                if (kinWeight[seed * 4 + s] > 0 && kinIndex[seed * 4 + s] == bone) shared += share * kinWeight[seed * 4 + s];
                        }
                        var all = d + carriedSeed * CarriedApartOf(poolSize[p] + seedSize - 2 * shared);
                        if (all < reach[p])
                        {
                            reach[p] = (float)all;
                            off[p] = (float)d;
                        }
                    }
                    if (reach[p] > far)
                    {
                        far = reach[p];
                        next = p;
                    }
                }
                gap = Math.Sqrt(Math.Max(0, far));
                if (gap < spacing) break;
            }
            var count = seeds.Count;
            double widest = 0;
            for (var p = 0; p < pool; p++)
                if (off[p] > widest) widest = off[p];
            var apart = Math.Max(spacing, Math.Min(gap, Math.Sqrt(widest)));
            var carriedApart = (CarriedApartSpacings * apart) * (CarriedApartSpacings * apart) / 2;

            var boneCount = 0;
            for (var i = 0; i < total * 4; i++)
                if (skinWeight[i] > 0 && skinIndex[i] >= boneCount) boneCount = skinIndex[i] + 1;
            boneCount = Math.Max(1, boneCount);

            var rest = new float[count * 3];
            var bones = new int[count * Carried];
            var shares = new float[count * Carried];
            var kin = new int[count * Carried];
            var kinShares = new float[count * Carried];
            var sizes = new float[count];
            void CarriedBy(int n)
            {
                var from = n * Carried;
                for (var k = from; k < from + Carried; k++) kinShares[k] = 0;
                for (var k = from; k < from + Carried; k++)
                {
                    if (!(shares[k] > 0)) continue;
                    var of = carrier != null ? (bones[k] < carrier.Length ? carrier[bones[k]] : 0) : bones[k];
                    var slot = from;
                    while (kinShares[slot] > 0 && kin[slot] != of) slot++;
                    kin[slot] = of;
                    kinShares[slot] = (float)((double)kinShares[slot] + shares[k]);
                }
                sizes[n] = 0;
                for (var k = from; k < from + Carried; k++) sizes[n] = (float)(sizes[n] + (double)kinShares[k] * kinShares[k]);
            }
            for (var n = 0; n < count; n++)
            {
                var seed = seeds[n];
                rest[n * 3] = points[seed * 3];
                rest[n * 3 + 1] = points[seed * 3 + 1];
                rest[n * 3 + 2] = points[seed * 3 + 2];
                for (var k = 0; k < 4; k++)
                {
                    bones[n * Carried + k] = skinIndex[seed * 4 + k];
                    shares[n * Carried + k] = skinWeight[seed * 4 + k];
                }
                CarriedBy(n);
            }

            /* A GRID OF THE HANDLES, to find the ones near a point without asking them all. */
            double[] lo = { double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity };
            double[] hi = { double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity };
            for (var i = 0; i < points.Length; i++)
            {
                var axis = i % 3;
                if (points[i] < lo[axis]) lo[axis] = points[i];
                if (points[i] > hi[axis]) hi[axis] = points[i];
            }
            var cell = JoinedWithin * apart;
            var nx = Math.Max(1, (int)Math.Ceiling((hi[0] - lo[0]) / cell) + 1);
            var ny = Math.Max(1, (int)Math.Ceiling((hi[1] - lo[1]) / cell) + 1);
            var nz = Math.Max(1, (int)Math.Ceiling((hi[2] - lo[2]) / cell) + 1);
            int Clamp(int v, int n) => Math.Min(n - 1, Math.Max(0, v));
            int CellOf(double x, double y, double z) =>
                Clamp((int)Math.Floor((x - lo[0]) / cell), nx) + nx * (Clamp((int)Math.Floor((y - lo[1]) / cell), ny) + ny * Clamp((int)Math.Floor((z - lo[2]) / cell), nz));
            var cells = nx * ny * nz;
            var starts = new int[cells + 1];
            var listed = new int[count];
            void Grid()
            {
                Array.Clear(starts, 0, starts.Length);
                for (var n = 0; n < count; n++) starts[CellOf(rest[n * 3], rest[n * 3 + 1], rest[n * 3 + 2]) + 1]++;
                for (var c = 0; c < cells; c++) starts[c + 1] += starts[c];
                var fill = new int[cells];
                Array.Copy(starts, fill, cells);
                for (var n = 0; n < count; n++) listed[fill[CellOf(rest[n * 3], rest[n * 3 + 1], rest[n * 3 + 2])]++] = n;
            }

            var found = new int[Joined + 1];
            var foundSq = new double[Joined + 1];
            int NearestTo(double x, double y, double z, int[] b, float[] w, int from, int slots, double size, int want, int skip)
            {
                var got = 0;
                var cx = Clamp((int)Math.Floor((x - lo[0]) / cell), nx);
                var cy = Clamp((int)Math.Floor((y - lo[1]) / cell), ny);
                var cz = Clamp((int)Math.Floor((z - lo[2]) / cell), nz);
                for (var gz = Math.Max(0, cz - 1); gz <= Math.Min(nz - 1, cz + 1); gz++)
                for (var gy = Math.Max(0, cy - 1); gy <= Math.Min(ny - 1, cy + 1); gy++)
                for (var gx = Math.Max(0, cx - 1); gx <= Math.Min(nx - 1, cx + 1); gx++)
                {
                    var c = gx + nx * (gy + ny * gz);
                    for (var at = starts[c]; at < starts[c + 1]; at++)
                    {
                        var n = listed[at];
                        if (n == skip) continue;
                        var dx = rest[n * 3] - x;
                        var dy = rest[n * 3 + 1] - y;
                        var dz = rest[n * 3 + 2] - z;
                        var d = dx * dx + dy * dy + dz * dz;
                        if (got == want && d >= foundSq[want - 1]) continue;
                        double shared = 0;
                        for (var k = 0; k < slots; k++)
                        {
                            double share = w[from + k];
                            if (share <= 0) continue;
                            var bone = b[from + k];
                            for (var s = n * Carried; s < n * Carried + Carried; s++)
                                if (kinShares[s] > 0 && kin[s] == bone) shared += share * kinShares[s];
                        }
                        d += carriedApart * CarriedApartOf(size + sizes[n] - 2 * shared);
                        if (got == want && d >= foundSq[want - 1]) continue;
                        var slot = got < want ? got++ : want - 1;
                        while (slot > 0 && foundSq[slot - 1] > d)
                        {
                            foundSq[slot] = foundSq[slot - 1];
                            found[slot] = found[slot - 1];
                            slot--;
                        }
                        foundSq[slot] = d;
                        found[slot] = n;
                    }
                }
                return got;
            }
            double SizeOf(int i)
            {
                double s = 0;
                for (var k = 0; k < 4; k++) s += (double)kinWeight[i * 4 + k] * kinWeight[i * 4 + k];
                return s;
            }

            /* EACH POINT'S HANDLE, and each handle moved to the middle of its points and carried as they are. */
            Grid();
            var own = new int[total];
            var members = new float[count];
            var middle = new double[count * 3];
            var carried = new float[count * boneCount];
            var votes = new float[count];
            for (var i = 0; i < total; i++)
            {
                var got = NearestTo(points[i * 3], points[i * 3 + 1], points[i * 3 + 2], kinIndex, kinWeight, i * 4, 4, SizeOf(i), 1, -1);
                var n = got > 0 ? found[0] : -1;
                if (n < 0)
                {
                    var best = double.PositiveInfinity;
                    for (var c = 0; c < count; c++)
                    {
                        var d = Sq(rest[c * 3] - (double)points[i * 3]) + Sq(rest[c * 3 + 1] - (double)points[i * 3 + 1]) + Sq(rest[c * 3 + 2] - (double)points[i * 3 + 2]);
                        if (d < best)
                        {
                            best = d;
                            n = c;
                        }
                    }
                }
                own[i] = n;
                members[n] += 1;
                middle[n * 3] += points[i * 3];
                middle[n * 3 + 1] += points[i * 3 + 1];
                middle[n * 3 + 2] += points[i * 3 + 2];
                votes[n] += pinned[i] != 0 ? 1 : 0;
                for (var k = 0; k < 4; k++)
                    if (skinWeight[i * 4 + k] > 0) carried[n * boneCount + skinIndex[i * 4 + k]] = (float)((double)carried[n * boneCount + skinIndex[i * 4 + k]] + skinWeight[i * 4 + k]);
            }
            var held = new byte[count];
            for (var n = 0; n < count; n++)
            {
                if (members[n] == 0) continue;
                rest[n * 3] = (float)(middle[n * 3] / members[n]);
                rest[n * 3 + 1] = (float)(middle[n * 3 + 1] / members[n]);
                rest[n * 3 + 2] = (float)(middle[n * 3 + 2] / members[n]);
                held[n] = votes[n] >= HeldShare * members[n] ? (byte)1 : (byte)0;
                var from = n * boneCount;
                double sum = 0;
                for (var k = 0; k < Carried; k++)
                {
                    var best = -1;
                    for (var b = 0; b < boneCount; b++)
                        if (carried[from + b] > 0 && (best < 0 || carried[from + b] > carried[from + best])) best = b;
                    bones[n * Carried + k] = best < 0 ? 0 : best;
                    shares[n * Carried + k] = best < 0 ? 0 : carried[from + best];
                    if (best >= 0)
                    {
                        sum += carried[from + best];
                        carried[from + best] = 0;
                    }
                }
                for (var k = n * Carried; k < n * Carried + Carried; k++) shares[k] = sum > 0 ? (float)(shares[k] / sum) : k == n * Carried ? 1 : 0;
                CarriedBy(n);
            }

            /* EACH HANDLE'S PATCH: the way through it, whether it is a sheet, and how far its points reach off it. */
            var spread = new double[count * 6];
            for (var i = 0; i < total; i++)
            {
                var n = own[i];
                var x = points[i * 3] - (double)rest[n * 3];
                var y = points[i * 3 + 1] - (double)rest[n * 3 + 1];
                var z = points[i * 3 + 2] - (double)rest[n * 3 + 2];
                spread[n * 6] += x * x;
                spread[n * 6 + 1] += y * y;
                spread[n * 6 + 2] += z * z;
                spread[n * 6 + 3] += x * y;
                spread[n * 6 + 4] += x * z;
                spread[n * 6 + 5] += y * z;
            }
            var normals = new float[count * 3];
            var flat = new byte[count];
            var sheet = new byte[count];
            var normal = new float[3];
            for (var n = 0; n < count; n++)
            {
                if (members[n] < 3) continue;
                if (!Thinnest(spread[n * 6], spread[n * 6 + 1], spread[n * 6 + 2], spread[n * 6 + 3], spread[n * 6 + 4], spread[n * 6 + 5], normal)) continue;
                normals[n * 3] = normal[0];
                normals[n * 3 + 1] = normal[1];
                normals[n * 3 + 2] = normal[2];
                flat[n] = 1;
                var through = spread[n * 6] * normal[0] * normal[0] + spread[n * 6 + 1] * normal[1] * normal[1] + spread[n * 6 + 2] * normal[2] * normal[2] +
                              2 * (spread[n * 6 + 3] * normal[0] * normal[1] + spread[n * 6 + 4] * normal[0] * normal[2] + spread[n * 6 + 5] * normal[1] * normal[2]);
                var across = (spread[n * 6] + spread[n * 6 + 1] + spread[n * 6 + 2] - through) / 2;
                if (through <= Sheet * across) sheet[n] = 1;
            }

            var depth = new float[count];
            for (var i = 0; i < total; i++)
            {
                var n = own[i];
                if (flat[n] == 0) continue;
                var reachOff = Math.Abs(
                    ((double)points[i * 3] - rest[n * 3]) * normals[n * 3] + ((double)points[i * 3 + 1] - rest[n * 3 + 1]) * normals[n * 3 + 1] + ((double)points[i * 3 + 2] - rest[n * 3 + 2]) * normals[n * 3 + 2]);
                if (reachOff > depth[n]) depth[n] = (float)reachOff;
            }
            for (var n = 0; n < count; n++) depth[n] = (float)Math.Min(depth[n], DepthMost * apart);

            /* EACH POINT'S HANDLES: the NEAR nearest to where the point is on the sheet, each with less of a say the further it is. */
            Grid();
            var near = new int[total * Near];
            var weights = new float[total * Near];
            var offMost = DepthMost * apart;
            double EdgeOf(int got) => got > Near ? Math.Sqrt(foundSq[Near]) : Math.Sqrt(foundSq[got - 1]) * 1.5 + 1e-9;
            for (var i = 0; i < total; i++)
            {
                double x = points[i * 3], y = points[i * 3 + 1], z = points[i * 3 + 2];
                var size = SizeOf(i);
                var got = NearestTo(x, y, z, kinIndex, kinWeight, i * 4, 4, size, Near + 1, -1);
                if (got > 0)
                {
                    var edge = EdgeOf(got);
                    double sum = 0, ox = 0, oy = 0, oz = 0;
                    for (var k = 0; k < Math.Min(Near, got); k++)
                    {
                        var share = Sq(Math.Max(0, 1 - Math.Sqrt(foundSq[k]) / edge));
                        sum += share;
                        var n = found[k];
                        if (sheet[n] == 0) continue;
                        var offset = (x - rest[n * 3]) * normals[n * 3] + (y - rest[n * 3 + 1]) * normals[n * 3 + 1] + (z - rest[n * 3 + 2]) * normals[n * 3 + 2];
                        var farOff = (Math.Abs(offset) / offMost - 0.5) * 2;
                        if (farOff >= 1) continue;
                        var taken = share * offset * (farOff <= 0 ? 1 : 1 - farOff * farOff * (3 - 2 * farOff));
                        ox += taken * normals[n * 3];
                        oy += taken * normals[n * 3 + 1];
                        oz += taken * normals[n * 3 + 2];
                    }
                    if (sum > 0 && (ox != 0 || oy != 0 || oz != 0))
                    {
                        x -= ox / sum;
                        y -= oy / sum;
                        z -= oz / sum;
                        got = NearestTo(x, y, z, kinIndex, kinWeight, i * 4, 4, size, Near + 1, -1);
                    }
                }
                if (got == 0)
                {
                    near[i * Near] = own[i];
                    weights[i * Near] = 1;
                    continue;
                }
                var kept = Math.Min(Near, got);
                var edgeAt = EdgeOf(got);
                double total2 = 0;
                for (var k = 0; k < kept; k++)
                {
                    var share = Sq(Math.Max(0, 1 - Math.Sqrt(foundSq[k]) / edgeAt));
                    near[i * Near + k] = found[k];
                    weights[i * Near + k] = (float)share;
                    total2 += share;
                }
                if (total2 <= 0)
                {
                    weights[i * Near] = 1;
                    total2 = 1;
                }
                for (var k = 0; k < kept; k++) weights[i * Near + k] = (float)(weights[i * Near + k] / total2);
            }

            /* THE NET: each handle joined to those near it, and every loose piece of it to the rest. */
            var pairList = new List<long>();
            var pairSet = new HashSet<long>();
            void AddPair(long key)
            {
                if (pairSet.Add(key)) pairList.Add(key);
            }
            var within = (JoinedWithin * apart) * (JoinedWithin * apart);
            for (var n = 0; n < count; n++)
            {
                var got = NearestTo(rest[n * 3], rest[n * 3 + 1], rest[n * 3 + 2], kin, kinShares, n * Carried, Carried, sizes[n], Joined, n);
                for (var k = 0; k < got; k++)
                {
                    if (foundSq[k] > within) break;
                    var other = found[k];
                    AddPair(n < other ? (long)n * count + other : (long)other * count + n);
                }
            }
            var group = new int[count];
            for (var n = 0; n < count; n++) group[n] = n;
            int Top(int n)
            {
                while (group[n] != n)
                {
                    group[n] = group[group[n]];
                    n = group[n];
                }
                return n;
            }
            foreach (var pair in pairList) group[Top((int)(pair / count))] = Top((int)(pair % count));
            for (var pass = 0; pass < count; pass++)
            {
                var first = -1;
                for (var n = 0; n < count && first < 0; n++)
                    if (Top(n) != Top(0)) first = Top(n);
                if (first < 0) break;
                var best = double.PositiveInfinity;
                int a = -1, b = -1;
                for (var n = 0; n < count; n++)
                {
                    if (Top(n) != first) continue;
                    for (var o = 0; o < count; o++)
                    {
                        if (Top(o) == first) continue;
                        var d = Sq(rest[n * 3] - (double)rest[o * 3]) + Sq(rest[n * 3 + 1] - (double)rest[o * 3 + 1]) + Sq(rest[n * 3 + 2] - (double)rest[o * 3 + 2]);
                        if (d < best)
                        {
                            best = d;
                            a = n;
                            b = o;
                        }
                    }
                }
                if (a < 0) break;
                AddPair(a < b ? (long)a * count + b : (long)b * count + a);
                group[Top(a)] = Top(b);
            }
            var edges = new int[pairList.Count * 2];
            for (var i = 0; i < pairList.Count; i++)
            {
                edges[i * 2] = (int)(pairList[i] / count);
                edges[i * 2 + 1] = (int)(pairList[i] % count);
            }

            /* HOW FAR ALONG THE CLOTH each handle is from one that is held. */
            var along = new float[count];
            var anchor = new int[count];
            for (var n = 0; n < count; n++)
            {
                along[n] = float.PositiveInfinity;
                anchor[n] = -1;
            }
            var edgeCount = edges.Length / 2;
            var lengths = new float[edgeCount];
            var linkStart = new int[count + 1];
            for (var e = 0; e < edgeCount; e++)
            {
                int a = edges[e * 2], b = edges[e * 2 + 1];
                lengths[e] = (float)ClothSolids.Hypot(rest[a * 3] - (double)rest[b * 3], rest[a * 3 + 1] - (double)rest[b * 3 + 1], rest[a * 3 + 2] - (double)rest[b * 3 + 2]);
                linkStart[a + 1]++;
                linkStart[b + 1]++;
            }
            for (var n = 0; n < count; n++) linkStart[n + 1] += linkStart[n];
            var linkFill = new int[count];
            Array.Copy(linkStart, linkFill, count);
            var linkTo = new int[edges.Length];
            var linkLength = new float[edges.Length];
            for (var e = 0; e < edgeCount; e++)
            {
                int a = edges[e * 2], b = edges[e * 2 + 1];
                linkLength[linkFill[a]] = lengths[e];
                linkTo[linkFill[a]++] = b;
                linkLength[linkFill[b]] = lengths[e];
                linkTo[linkFill[b]++] = a;
            }
            for (var n = 0; n < count; n++)
            {
                if (held[n] == 0) continue;
                along[n] = 0;
                anchor[n] = n;
            }
            var settled = new byte[count];
            for (var pass = 0; pass < count; pass++)
            {
                var at = -1;
                for (var n = 0; n < count; n++)
                    if (settled[n] == 0 && !float.IsInfinity(along[n]) && (at < 0 || along[n] < along[at])) at = n;
                if (at < 0) break;
                settled[at] = 1;
                for (var l = linkStart[at]; l < linkStart[at + 1]; l++)
                {
                    var to = linkTo[l];
                    var d = (double)along[at] + linkLength[l];
                    if (d < along[to])
                    {
                        along[to] = (float)d;
                        anchor[to] = anchor[at];
                    }
                }
            }

            return new ClothRig
            {
                Count = count,
                Rest = rest,
                Bones = bones,
                Shares = shares,
                Held = held,
                Edges = edges,
                Along = along,
                Anchor = anchor,
                Depth = depth,
                Own = own,
                NearHandles = near,
                Weights = weights,
                Spacing = (float)apart,
            };
        }

        static double Sq(double v) => v * v;
    }
}
