using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>Where a garment that is cloth itself was last drawn, in the scene.</summary>
    public sealed class ClothDrawn
    {
        public float[] At;
        /// <summary>Or null.</summary>
        public float[] Normal;
    }

    /// <summary>A mesh a surface is made of, in the garment's bind space.</summary>
    public sealed class ClothSkinPart
    {
        /// <summary>Its points and normals (three numbers each), and four bones and shares a point.</summary>
        public float[] Points;
        public float[] Normals;
        public int[] Bones;
        public float[] Shares;
        /// <summary>Three point numbers a triangle; null when every three points are one.</summary>
        public int[] Triangles;
        /// <summary>The limb each point is part of, 0 for the trunk.</summary>
        public int[] Limb;
        /// <summary>1 for each point left out; null for none.</summary>
        public byte[] Skip;
        /// <summary>For a garment that is cloth itself: which of the outfit's cloths it is. It is met where it is drawn; where the bones have it, when that one does not run. -1 for the rest.</summary>
        public int Drawn = -1;
    }

    /// <summary>
    /// A surface as it is kept in a character's cloth (<see cref="ClothContactData"/>), made by <see cref="ClothSkin.Make"/>.
    /// </summary>
    public sealed class ClothSkinData
    {
        /// <summary>1 for what the garment lies on, -1 for what lies on the garment: that is met from its inner side.</summary>
        public int way = 1;
        public double spacing;
        /// <summary>Each point, its normal and its limb, and the points beside point i: beside[start[i]] to beside[start[i + 1]].</summary>
        public float[] rest, normal;
        public int[] limb, start, beside;
        /// <summary>The three corners each point lies between, and how much of each.</summary>
        public int[] between;
        public float[] share;
        /// <summary>The corners, a mesh after another: which point of its mesh each is, where, and the four bones that carry it.</summary>
        public int[] cornerPoint, cornerBone;
        public float[] cornerRest, cornerShare;
        /// <summary>Where each mesh's corners end, and which of the outfit's cloths it is (-1 for none).</summary>
        public int[] rangeTo, rangeDrawn;
    }

    /// <summary>Where each handle of a garment lies over a surface, as it is kept with it (<see cref="ClothTies"/>).</summary>
    public sealed class ClothTiesData
    {
        public int[] made, limb;
        public float[] off, rise;
    }

    /// <summary>
    /// THE REAL SKIN, as cloth meets it: points about every centimetre and a half over the body's meshes, each with its way out,
    /// carried by the bones as the skin itself is. A port of zetta3d.ai's <c>lib/outfit/cloth-skin.ts</c>; keep the two the same.
    /// A hull bridges every hollow; this bends with the knee.
    ///
    /// Every handle REMEMBERS which skin it lies over (<see cref="ClothTies"/>) and only walks from there along the skin, so
    /// it always knows which side of a leg it belongs on. What lies OVER a garment (a belt, a cape) is the same thing turned
    /// inside out.
    /// </summary>
    public sealed class ClothSkin
    {
        /// <summary>
        /// Numbers a plane is: a place on the skin (3), the way out there (3), how much each moves over the frame (6), and how
        /// high the skin round there stands out of it (1): a cuff, a fold of trousers.
        /// </summary>
        public const int Plane = 13;
        /// <summary>Surface points each one is beside, at most.</summary>
        const int BesideMost = 12;
        /// <summary>Two points are beside each other within this many spacings, when they face alike by this much (a cosine).</summary>
        const double BesideWithin = 1.9;
        const double FacingAlike = 0.25;
        /// <summary>Skin shut in on nearly every side within this many spacings (the leg inside a boot) meets no cloth.</summary>
        const double ShutIn = 4;
        /// <summary>How far round a handle nearer skin is looked for each frame, in spacings.</summary>
        public const double SeekWithin = 4;

        public readonly int Count;
        /// <summary>How far apart its points are, about, in bind space.</summary>
        public readonly double Spacing;
        /// <summary>Each point and its normal, as bound.</summary>
        public readonly float[] Rest;
        public readonly float[] RestNormal;
        /// <summary>The same in the scene, now and the frame before.</summary>
        public readonly float[] At;
        public readonly float[] Normal;
        public readonly float[] AtBefore;
        public readonly float[] NormalBefore;
        /// <summary>The limb each point is part of: 0 for the trunk.</summary>
        public readonly int[] Limb;
        /// <summary>The points beside point i: Beside[Start[i]] to Beside[Start[i + 1]].</summary>
        public readonly int[] Start;
        public readonly int[] Beside;
        /// <summary>The points where they are now: filled by <see cref="ClothTies.Seek"/>.</summary>
        public readonly ClothCells Table;

        struct Range
        {
            public int From, To;
            public ClothDrawn Drawn;
        }

        readonly int _way;
        /// <summary>The corners of the meshes that are used, a mesh after another; each point lies between three of them.</summary>
        readonly List<Range> _ranges = new List<Range>();
        readonly int[] _cornerPoint, _cornerBone, _between;
        readonly float[] _cornerRest, _cornerShare, _cornerAt, _share;
        /// <summary>The points whose normal each corner turns: those it is the first of.</summary>
        readonly int[] _turnStart, _turned;
        /// <summary>How much of a say each point beside the one asked about has.</summary>
        readonly float[] _say = new float[BesideMost];

        /// <summary>Every place the meshes are sampled at: its three corners, their shares, and its part.</summary>
        sealed class Places
        {
            public readonly List<float> At = new List<float>();
            public readonly List<double> Facing = new List<double>();
            public readonly List<int> From = new List<int>();
            public readonly List<double> Shares = new List<double>();
            public readonly List<int> Whose = new List<int>();

            public void Add(ClothSkinPart part, int s, NearCells close, int way, int a, int b, int c, double u, double v, double w)
            {
                var points = part.Points;
                var normals = part.Normals;
                var x = points[a * 3] * u + points[b * 3] * v + points[c * 3] * w;
                var y = points[a * 3 + 1] * u + points[b * 3 + 1] * v + points[c * 3 + 1] * w;
                var z = points[a * 3 + 2] * u + points[b * 3 + 2] * v + points[c * 3 + 2] * w;
                if (!close.Has(x, y, z)) return;
                var nx = normals[a * 3] * u + normals[b * 3] * v + normals[c * 3] * w;
                var ny = normals[a * 3 + 1] * u + normals[b * 3 + 1] * v + normals[c * 3 + 1] * w;
                var nz = normals[a * 3 + 2] * u + normals[b * 3 + 2] * v + normals[c * 3 + 2] * w;
                var size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (!(size > 1e-6)) return;
                At.Add((float)x);
                At.Add((float)y);
                At.Add((float)z);
                Facing.Add(way * nx / size);
                Facing.Add(way * ny / size);
                Facing.Add(way * nz / size);
                From.Add(a);
                From.Add(b);
                From.Add(c);
                Shares.Add(u);
                Shares.Add(v);
                Shares.Add(w);
                Whose.Add(s);
            }
        }

        /// <summary>
        /// The surface of <paramref name="parts"/>, a point about every <paramref name="spacing"/>. What is further than
        /// <paramref name="reach"/> from every one of <paramref name="near"/> (the garment's points) is left out: cloth never gets
        /// there. Null when nothing is left. <paramref name="outerOver"/>: for what lies over the garment, the surface it lies
        /// over. Only its outer face is taken.
        /// </summary>
        public static ClothSkinData Make(IReadOnlyList<ClothSkinPart> parts, double spacing, float[] near, double reach, ClothSkinData outerOver = null)
        {
            var way = outerOver != null ? -1 : 1;
            /* EVERY CORNER, and more inside each triangle too large to be known by its corners: up to three corners and their shares. */
            var places = new Places();
            var close = new NearCells(near, reach);
            for (var s = 0; s < parts.Count; s++)
            {
                var part = parts[s];
                var points = part.Points;
                var index = part.Triangles;
                var skip = part.Skip;
                var total = points.Length / 3;
                var corners = index != null ? index.Length : total;
                var taken = new byte[total];
                for (var f = 0; f + 2 < corners; f += 3)
                {
                    var a = index != null ? index[f] : f;
                    var b = index != null ? index[f + 1] : f + 1;
                    var c = index != null ? index[f + 2] : f + 2;
                    if (skip != null && (skip[a] != 0 || skip[b] != 0 || skip[c] != 0)) continue;
                    for (var k = 0; k < 3; k++)
                    {
                        var i = k == 0 ? a : k == 1 ? b : c;
                        if (taken[i] != 0) continue;
                        taken[i] = 1;
                        places.Add(part, s, close, way, i, i, i, 1, 0, 0);
                    }
                    var longest = Math.Max(Math.Max(SideOf(points, a, b), SideOf(points, b, c)), SideOf(points, a, c));
                    var steps = (int)Math.Min(48, Math.Ceiling(longest / spacing));
                    for (var i = 0; steps > 1 && i <= steps; i++)
                    for (var j = 0; j <= steps - i; j++)
                    {
                        var k = steps - i - j;
                        if (i == steps || j == steps || k == steps) continue;
                        places.Add(part, s, close, way, a, b, c, (double)i / steps, (double)j / steps, (double)k / steps);
                    }
                }
            }
            var many = places.Whose.Count;
            if (many == 0) return null;

            /*
             * ONE FOR EACH CELL AND EACH WAY SKIN FACES IN IT: the two faces of a shirt tail are millimetres apart and must not
             * become one. The point kept is the one furthest out, so no skin of the cell stands outside the surface. Its normal
             * is the cell's.
             */
            var spots = places.At.ToArray();
            var low = Lowest(spots);
            var groups = new Dictionary<long, int>();
            var group = new int[many];
            var sum = new List<double>();
            for (var i = 0; i < many; i++)
            {
                var nx = places.Facing[i * 3];
                var ny = places.Facing[i * 3 + 1];
                var nz = places.Facing[i * 3 + 2];
                var ax = Math.Abs(nx);
                var ay = Math.Abs(ny);
                var az = Math.Abs(nz);
                var facet = ax >= ay && ax >= az ? (nx > 0 ? 0 : 1) : ay >= az ? (ny > 0 ? 2 : 3) : nz > 0 ? 4 : 5;
                var cx = (long)Math.Floor((spots[i * 3] - low[0]) / spacing);
                var cy = (long)Math.Floor((spots[i * 3 + 1] - low[1]) / spacing);
                var cz = (long)Math.Floor((spots[i * 3 + 2] - low[2]) / spacing);
                var key = ((cx * 8192 + cy) * 8192 + cz) * 6 + facet;
                if (!groups.TryGetValue(key, out var g))
                {
                    g = groups.Count;
                    groups.Add(key, g);
                    for (var k = 0; k < 3; k++) sum.Add(0);
                }
                group[i] = g;
                sum[g * 3] += nx;
                sum[g * 3 + 1] += ny;
                sum[g * 3 + 2] += nz;
            }
            var cells = groups.Count;
            var best = new int[cells];
            var far = new double[cells];
            for (var g = 0; g < cells; g++) far[g] = double.NegativeInfinity;
            for (var i = 0; i < many; i++)
            {
                var g = group[i];
                var outward = spots[i * 3] * sum[g * 3] + spots[i * 3 + 1] * sum[g * 3 + 1] + spots[i * 3 + 2] * sum[g * 3 + 2];
                if (outward > far[g])
                {
                    far[g] = outward;
                    best[g] = i;
                }
            }
            var first = new float[cells * 3];
            var firstNormal = new float[cells * 3];
            for (var g = 0; g < cells; g++)
            {
                var size = Math.Sqrt(sum[g * 3] * sum[g * 3] + sum[g * 3 + 1] * sum[g * 3 + 1] + sum[g * 3 + 2] * sum[g * 3 + 2]);
                if (size == 0) size = 1;
                for (var k = 0; k < 3; k++)
                {
                    first[g * 3 + k] = spots[best[g] * 3 + k];
                    firstNormal[g * 3 + k] = (float)(sum[g * 3 + k] / size);
                }
            }
            var open = outerOver != null ? OuterFace(first, firstNormal, outerOver) : OpenToCloth(first, firstNormal, spacing);
            var kept = new List<int>();
            for (var g = 0; g < cells; g++)
            {
                if (open[g] == 0) continue;
                kept.Add(best[g]);
                kept.Add(g);
            }
            return kept.Count == 0 ? null : Made(parts, spacing, way, first, firstNormal, kept, places);
        }

        /// <summary><paramref name="kept"/>: for each point, the place it was taken from and its cell.</summary>
        static ClothSkinData Made(IReadOnlyList<ClothSkinPart> parts, double spacing, int way, float[] first, float[] firstNormal, List<int> kept, Places places)
        {
            var count = kept.Count / 2;
            var rest = new float[count * 3];
            var restNormal = new float[count * 3];
            for (var i = 0; i < count; i++)
            for (var k = 0; k < 3; k++)
            {
                rest[i * 3 + k] = first[kept[i * 2 + 1] * 3 + k];
                restNormal[i * 3 + k] = firstNormal[kept[i * 2 + 1] * 3 + k];
            }

            /* WHAT IS BESIDE WHAT: near, and facing alike. So a walk goes along the skin and never to its other face, or to the other leg. */
            var reach = BesideWithin * spacing;
            var table = new ClothCells(rest, count, reach);
            var start = new int[count + 1];
            var beside = new List<int>();
            var near = new int[BesideMost];
            var nearApart = new double[BesideMost];
            for (var i = 0; i < count; i++)
            {
                var found = table.Round(rest[i * 3], rest[i * 3 + 1], rest[i * 3 + 2], reach);
                var have = 0;
                for (var f = 0; f < found; f++)
                {
                    var j = table.Found[f];
                    if (j == i) continue;
                    var alike = (double)restNormal[i * 3] * restNormal[j * 3] + (double)restNormal[i * 3 + 1] * restNormal[j * 3 + 1] + (double)restNormal[i * 3 + 2] * restNormal[j * 3 + 2];
                    if (!(alike > FacingAlike)) continue;
                    // Kept in order, nearest first; of two as near, the lower number.
                    var apart = table.Apart[f];
                    var slot = have;
                    while (slot > 0 && (nearApart[slot - 1] > apart || (nearApart[slot - 1] == apart && near[slot - 1] > j))) slot--;
                    if (slot >= BesideMost) continue;
                    for (var k = Math.Min(have, BesideMost - 1); k > slot; k--)
                    {
                        near[k] = near[k - 1];
                        nearApart[k] = nearApart[k - 1];
                    }
                    near[slot] = j;
                    nearApart[slot] = apart;
                    if (have < BesideMost) have++;
                }
                for (var k = 0; k < have; k++) beside.Add(near[k]);
                start[i + 1] = beside.Count;
            }

            /* WHAT MOVES EACH POINT: the corners that are used, posed once each, and the points put between them. */
            var limb = new int[count];
            var between = new int[count * 3];
            var share = new float[count * 3];
            var cornerPoint = new List<int>();
            var cornerRest = new List<float>();
            var cornerBone = new List<int>();
            var cornerShare = new List<float>();
            var rangeTo = new List<int>();
            var rangeDrawn = new List<int>();
            for (var s = 0; s < parts.Count; s++)
            {
                var part = parts[s];
                var known = new int[part.Points.Length / 3];
                for (var i = 0; i < known.Length; i++) known[i] = -1;
                var begin = cornerPoint.Count;
                for (var i = 0; i < count; i++)
                {
                    var p = kept[i * 2];
                    if (places.Whose[p] != s) continue;
                    limb[i] = part.Limb[places.From[p * 3]];
                    for (var k = 0; k < 3; k++)
                    {
                        var corner = places.From[p * 3 + k];
                        if (known[corner] < 0)
                        {
                            known[corner] = cornerPoint.Count;
                            cornerPoint.Add(corner);
                            for (var c = 0; c < 3; c++) cornerRest.Add(part.Points[corner * 3 + c]);
                            for (var c = corner * 4; c < corner * 4 + 4; c++)
                            {
                                var weight = part.Shares[c];
                                cornerBone.Add(weight > 0 ? part.Bones[c] : 0);
                                cornerShare.Add(weight);
                            }
                        }
                        between[i * 3 + k] = known[corner];
                        share[i * 3 + k] = (float)places.Shares[p * 3 + k];
                    }
                }
                if (cornerPoint.Count == begin) continue;
                rangeTo.Add(cornerPoint.Count);
                rangeDrawn.Add(part.Drawn);
            }
            return new ClothSkinData
            {
                way = way, spacing = spacing, rest = rest, normal = restNormal, limb = limb, start = start, beside = beside.ToArray(), between = between, share = share,
                cornerPoint = cornerPoint.ToArray(), cornerRest = cornerRest.ToArray(), cornerBone = cornerBone.ToArray(), cornerShare = cornerShare.ToArray(),
                rangeTo = rangeTo.ToArray(), rangeDrawn = rangeDrawn.ToArray(),
            };
        }

        /// <summary>A surface to be posed and walked on. <paramref name="drawn"/>: where each of the outfit's cloths is drawn, by its number; null for one that does not run, which is met where the bones have it.</summary>
        public ClothSkin(ClothSkinData data, Func<int, ClothDrawn> drawn)
        {
            var count = data.rest.Length / 3;
            Count = count;
            Spacing = data.spacing;
            _way = data.way;
            Rest = data.rest;
            RestNormal = data.normal;
            Limb = data.limb;
            Start = data.start;
            Beside = data.beside;
            _between = data.between;
            _share = data.share;
            _cornerPoint = data.cornerPoint;
            _cornerRest = data.cornerRest;
            _cornerBone = data.cornerBone;
            _cornerShare = data.cornerShare;
            var corners = _cornerPoint.Length;
            _cornerAt = new float[corners * 3];
            for (var r = 0; r < data.rangeTo.Length; r++)
                _ranges.Add(new Range { From = r > 0 ? data.rangeTo[r - 1] : 0, To = data.rangeTo[r], Drawn = data.rangeDrawn[r] >= 0 ? drawn(data.rangeDrawn[r]) : null });
            _turnStart = new int[corners + 1];
            for (var i = 0; i < count; i++) _turnStart[_between[i * 3] + 1]++;
            for (var c = 0; c < corners; c++) _turnStart[c + 1] += _turnStart[c];
            _turned = new int[count];
            var filled = (int[])_turnStart.Clone();
            for (var i = 0; i < count; i++) _turned[filled[_between[i * 3]]++] = i;

            At = new float[count * 3];
            Normal = new float[count * 3];
            AtBefore = new float[count * 3];
            NormalBefore = new float[count * 3];
            Table = new ClothCells(At, count, SeekWithin * data.spacing);
        }

        /// <summary>Puts every point where the bones carry it now. <paramref name="matrices"/>: each bone's bind-to-scene matrix. <paramref name="anew"/>: nothing was before.</summary>
        public void Pose(float[] matrices, bool anew)
        {
            var count = Count;
            var at = At;
            var normal = Normal;
            var cornerAt = _cornerAt;
            var turnStart = _turnStart;
            var turned = _turned;
            if (!anew)
            {
                Array.Copy(at, AtBefore, count * 3);
                Array.Copy(normal, NormalBefore, count * 3);
            }
            foreach (var range in _ranges)
            {
                if (range.Drawn != null)
                {
                    var drawnAt = range.Drawn.At;
                    var drawnNormal = range.Drawn.Normal;
                    for (var c = range.From; c < range.To; c++)
                    {
                        var v = _cornerPoint[c] * 3;
                        for (var k = 0; k < 3; k++) cornerAt[c * 3 + k] = drawnAt[v + k];
                        for (var q = turnStart[c]; q < turnStart[c + 1]; q++)
                        {
                            var i = turned[q] * 3;
                            if (drawnNormal == null)
                            {
                                for (var k = 0; k < 3; k++) normal[i + k] = RestNormal[i + k];
                                continue;
                            }
                            var size = Math.Sqrt((double)drawnNormal[v] * drawnNormal[v] + (double)drawnNormal[v + 1] * drawnNormal[v + 1] + (double)drawnNormal[v + 2] * drawnNormal[v + 2]);
                            if (size == 0) size = 1;
                            for (var k = 0; k < 3; k++) normal[i + k] = (float)(_way * drawnNormal[v + k] / size);
                        }
                    }
                    continue;
                }
                for (var c = range.From; c < range.To; c++)
                {
                    double x = _cornerRest[c * 3], y = _cornerRest[c * 3 + 1], z = _cornerRest[c * 3 + 2];
                    double m0 = 0, m1 = 0, m2 = 0, m4 = 0, m5 = 0, m6 = 0, m8 = 0, m9 = 0, m10 = 0, m12 = 0, m13 = 0, m14 = 0;
                    for (var k = c * 4; k < c * 4 + 4; k++)
                    {
                        double w = _cornerShare[k];
                        if (!(w > 0)) continue;
                        var b = _cornerBone[k] * 16;
                        m0 += w * matrices[b];
                        m1 += w * matrices[b + 1];
                        m2 += w * matrices[b + 2];
                        m4 += w * matrices[b + 4];
                        m5 += w * matrices[b + 5];
                        m6 += w * matrices[b + 6];
                        m8 += w * matrices[b + 8];
                        m9 += w * matrices[b + 9];
                        m10 += w * matrices[b + 10];
                        m12 += w * matrices[b + 12];
                        m13 += w * matrices[b + 13];
                        m14 += w * matrices[b + 14];
                    }
                    cornerAt[c * 3] = (float)(m0 * x + m4 * y + m8 * z + m12);
                    cornerAt[c * 3 + 1] = (float)(m1 * x + m5 * y + m9 * z + m13);
                    cornerAt[c * 3 + 2] = (float)(m2 * x + m6 * y + m10 * z + m14);
                    for (var q = turnStart[c]; q < turnStart[c + 1]; q++)
                    {
                        var i = turned[q] * 3;
                        double nx = RestNormal[i], ny = RestNormal[i + 1], nz = RestNormal[i + 2];
                        var tx = m0 * nx + m4 * ny + m8 * nz;
                        var ty = m1 * nx + m5 * ny + m9 * nz;
                        var tz = m2 * nx + m6 * ny + m10 * nz;
                        var size = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                        if (size == 0) size = 1;
                        normal[i] = (float)(tx / size);
                        normal[i + 1] = (float)(ty / size);
                        normal[i + 2] = (float)(tz / size);
                    }
                }
            }
            for (var i = 0; i < count; i++)
            {
                var a = _between[i * 3] * 3;
                var b = _between[i * 3 + 1] * 3;
                var c = _between[i * 3 + 2] * 3;
                double u = _share[i * 3], v = _share[i * 3 + 1], w = _share[i * 3 + 2];
                for (var k = 0; k < 3; k++) at[i * 3 + k] = (float)(cornerAt[a + k] * u + cornerAt[b + k] * v + cornerAt[c + k] * w);
            }
            if (!anew) return;
            Array.Copy(at, AtBefore, count * 3);
            Array.Copy(normal, NormalBefore, count * 3);
        }

        /// <summary>
        /// THE SKIN UNDER A PLACE, AS A PLANE. From point <paramref name="from"/>, a walk along the trunk and
        /// <paramref name="limb"/> to the point nearest (x, y, z), <paramref name="t"/> of the way from the last frame to this one,
        /// <paramref name="most"/> steps at most. Then the surface there, its points blended by how near they are, so cloth
        /// sliding over it feels no steps. Written to <paramref name="to"/> at <paramref name="o"/> (<see cref="Plane"/>). Returns
        /// the point walked to.
        ///
        /// <paramref name="least"/>: how far out the cloth is to be. A place nearer than that, or inside, is looked for from where
        /// it will be put out at. <paramref name="scale"/>: how much larger the points are than in bind space.
        /// </summary>
        public int Under(int from, int limb, double least, double scale, double x, double y, double z, double t, int most, float[] to, int o)
        {
            var at = At;
            var atBefore = AtBefore;
            var normal = Normal;
            var normalBefore = NormalBefore;
            var start = Start;
            var beside = Beside;
            var limbs = Limb;
            var say = _say;
            var u = 1 - t;
            var here = from;
            var qx = x;
            var qy = y;
            var qz = z;
            for (var step = 0; step < most; step++)
            {
                var g = here * 3;
                var hx = atBefore[g] * u + at[g] * t;
                var hy = atBefore[g + 1] * u + at[g + 1] * t;
                var hz = atBefore[g + 2] * u + at[g + 2] * t;
                var ax = normalBefore[g] * u + normal[g] * t;
                var ay = normalBefore[g + 1] * u + normal[g + 1] * t;
                var az = normalBefore[g + 2] * u + normal[g + 2] * t;
                var lift = Math.Max(0, least - ((x - hx) * ax + (y - hy) * ay + (z - hz) * az));
                qx = x + ax * lift;
                qy = y + ay * lift;
                qz = z + az * lift;
                var near = (hx - qx) * (hx - qx) + (hy - qy) * (hy - qy) + (hz - qz) * (hz - qz);
                var next = -1;
                for (var k = start[here]; k < start[here + 1]; k++)
                {
                    var other = beside[k];
                    if (limbs[other] != 0 && limbs[other] != limb) continue;
                    var j = other * 3;
                    var dx = atBefore[j] * u + at[j] * t - qx;
                    var dy = atBefore[j + 1] * u + at[j + 1] * t - qy;
                    var dz = atBefore[j + 2] * u + at[j + 2] * t - qz;
                    var apart = dx * dx + dy * dy + dz * dz;
                    if (apart < near)
                    {
                        near = apart;
                        next = other;
                    }
                }
                if (next < 0) break;
                here = next;
            }

            /* The surface round there: each point's say falls to nothing two spacings off, past the nearest's own distance. */
            var h = here * 3;
            var first = start[here];
            var end = start[here + 1];
            var reach = 2 * Spacing * scale;
            double nearest = 0, sum = 0, px = 0, py = 0, pz = 0, nx = 0, ny = 0, nz = 0, mx = 0, my = 0, mz = 0, rx = 0, ry = 0, rz = 0;
            for (var k = first - 1; k < end; k++)
            {
                // The point itself first.
                var j = k < first ? h : beside[k] * 3;
                var jx = atBefore[j] * u + at[j] * t;
                var jy = atBefore[j + 1] * u + at[j + 1] * t;
                var jz = atBefore[j + 2] * u + at[j + 2] * t;
                var apart = Math.Sqrt((jx - qx) * (jx - qx) + (jy - qy) * (jy - qy) + (jz - qz) * (jz - qz));
                if (k < first) nearest = apart;
                var near = 1 - Math.Max(0, apart - nearest) / reach;
                if (k >= first) say[k - first] = (float)near;
                if (near <= 0) continue;
                var w = near * near * near;
                sum += w;
                px += w * jx;
                py += w * jy;
                pz += w * jz;
                nx += w * (normalBefore[j] * u + normal[j] * t);
                ny += w * (normalBefore[j + 1] * u + normal[j + 1] * t);
                nz += w * (normalBefore[j + 2] * u + normal[j + 2] * t);
                mx += w * ((double)at[j] - atBefore[j]);
                my += w * ((double)at[j + 1] - atBefore[j + 1]);
                mz += w * ((double)at[j + 2] - atBefore[j + 2]);
                rx += w * ((double)normal[j] - normalBefore[j]);
                ry += w * ((double)normal[j + 1] - normalBefore[j + 1]);
                rz += w * ((double)normal[j + 2] - normalBefore[j + 2]);
            }
            px /= sum;
            py /= sum;
            pz /= sum;
            var size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (size == 0) size = 1;
            nx /= size;
            ny /= size;
            nz /= size;
            double rise = 0;
            for (var k = first - 1; k < end; k++)
            {
                double near = k < first ? 1 : say[k - first];
                if (near <= 0) continue;
                var j = k < first ? h : beside[k] * 3;
                var high = ((atBefore[j] * u + at[j] * t - px) * nx + (atBefore[j + 1] * u + at[j + 1] * t - py) * ny + (atBefore[j + 2] * u + at[j + 2] * t - pz) * nz) * near;
                if (high > rise) rise = high;
            }
            to[o] = (float)px;
            to[o + 1] = (float)py;
            to[o + 2] = (float)pz;
            to[o + 3] = (float)nx;
            to[o + 4] = (float)ny;
            to[o + 5] = (float)nz;
            to[o + 6] = (float)(mx / sum);
            to[o + 7] = (float)(my / sum);
            to[o + 8] = (float)(mz / sum);
            to[o + 9] = (float)(rx / size);
            to[o + 10] = (float)(ry / size);
            to[o + 11] = (float)(rz / size);
            to[o + 12] = (float)rise;
            return here;
        }

        /// <summary>
        /// <see cref="Under"/> with the points at <paramref name="at"/> and <paramref name="normal"/> (the end of the frame, or as
        /// bound), without what moves: a third of the work, for what is asked of thousands of points.
        /// </summary>
        public int UnderNow(float[] at, float[] normal, int from, int limb, double least, double scale, double x, double y, double z, int most, float[] to, int o)
        {
            var start = Start;
            var beside = Beside;
            var limbs = Limb;
            var say = _say;
            var here = from;
            var qx = x;
            var qy = y;
            var qz = z;
            for (var step = 0;; step++)
            {
                var g = here * 3;
                var lift = Math.Max(0, least - ((x - at[g]) * normal[g] + (y - at[g + 1]) * normal[g + 1] + (z - at[g + 2]) * normal[g + 2]));
                qx = x + normal[g] * lift;
                qy = y + normal[g + 1] * lift;
                qz = z + normal[g + 2] * lift;
                if (step >= most) break;
                var near = (at[g] - qx) * (at[g] - qx) + (at[g + 1] - qy) * (at[g + 1] - qy) + (at[g + 2] - qz) * (at[g + 2] - qz);
                var next = -1;
                for (var k = start[here]; k < start[here + 1]; k++)
                {
                    var other = beside[k];
                    var dx = at[other * 3] - qx;
                    var dy = at[other * 3 + 1] - qy;
                    var dz = at[other * 3 + 2] - qz;
                    var apart = dx * dx + dy * dy + dz * dz;
                    if (apart < near && (limbs[other] == 0 || limbs[other] == limb))
                    {
                        near = apart;
                        next = other;
                    }
                }
                if (next < 0) break;
                here = next;
            }
            var h = here * 3;
            var first = start[here];
            var end = start[here + 1];
            var reach = 2 * Spacing * scale;
            var nearest = Math.Sqrt((at[h] - qx) * (at[h] - qx) + (at[h + 1] - qy) * (at[h + 1] - qy) + (at[h + 2] - qz) * (at[h + 2] - qz));
            double sum = 1, px = at[h], py = at[h + 1], pz = at[h + 2], nx = normal[h], ny = normal[h + 1], nz = normal[h + 2];
            for (var k = first; k < end; k++)
            {
                var j = beside[k] * 3;
                var dx = at[j] - qx;
                var dy = at[j + 1] - qy;
                var dz = at[j + 2] - qz;
                var near = 1 - Math.Max(0, Math.Sqrt(dx * dx + dy * dy + dz * dz) - nearest) / reach;
                say[k - first] = (float)near;
                if (near <= 0) continue;
                var w = near * near * near;
                sum += w;
                px += w * at[j];
                py += w * at[j + 1];
                pz += w * at[j + 2];
                nx += w * normal[j];
                ny += w * normal[j + 1];
                nz += w * normal[j + 2];
            }
            px /= sum;
            py /= sum;
            pz /= sum;
            var size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (size == 0) size = 1;
            nx /= size;
            ny /= size;
            nz /= size;
            var rise = Math.Max(0, (at[h] - px) * nx + (at[h + 1] - py) * ny + (at[h + 2] - pz) * nz);
            for (var k = first; k < end; k++)
            {
                double near = say[k - first];
                if (near <= 0) continue;
                var j = beside[k] * 3;
                var high = ((at[j] - px) * nx + (at[j + 1] - py) * ny + (at[j + 2] - pz) * nz) * near;
                if (high > rise) rise = high;
            }
            to[o] = (float)px;
            to[o + 1] = (float)py;
            to[o + 2] = (float)pz;
            to[o + 3] = (float)nx;
            to[o + 4] = (float)ny;
            to[o + 5] = (float)nz;
            to[o + 12] = (float)rise;
            return here;
        }

        /// <summary>How far a place is out of the plane at <paramref name="o"/>, off what stands highest round there.</summary>
        public static double HeightOver(float[] plane, int o, double x, double y, double z) =>
            (x - plane[o]) * plane[o + 3] + (y - plane[o + 1]) * plane[o + 4] + (z - plane[o + 2]) * plane[o + 5] - plane[o + 12];

        /// <summary>How far apart two points of a mesh are.</summary>
        public static double SideOf(float[] points, int a, int b)
        {
            var dx = (double)points[a * 3] - points[b * 3];
            var dy = (double)points[a * 3 + 1] - points[b * 3 + 1];
            var dz = (double)points[a * 3 + 2] - points[b * 3 + 2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>The lowest corner of a cloud of points.</summary>
        public static double[] Lowest(float[] points)
        {
            var low = new double[3];
            for (var k = 0; k < 3; k++) low[k] = double.PositiveInfinity;
            for (var i = 0; i < points.Length; i += 3)
            for (var k = 0; k < 3; k++) low[k] = Math.Min(low[k], points[i + k]);
            return low;
        }

        /// <summary>A mesh's normals worked out from its triangles, for one that has none.</summary>
        public static float[] NormalsOf(float[] points, int[] index)
        {
            var sum = new double[points.Length];
            var corners = index != null ? index.Length : points.Length / 3;
            for (var f = 0; f + 2 < corners; f += 3)
            {
                var a = (index != null ? index[f] : f) * 3;
                var b = (index != null ? index[f + 1] : f + 1) * 3;
                var c = (index != null ? index[f + 2] : f + 2) * 3;
                var ux = (double)points[b] - points[a];
                var uy = (double)points[b + 1] - points[a + 1];
                var uz = (double)points[b + 2] - points[a + 2];
                var vx = (double)points[c] - points[a];
                var vy = (double)points[c + 1] - points[a + 1];
                var vz = (double)points[c + 2] - points[a + 2];
                for (var k = 0; k < 3; k++)
                {
                    var i = k == 0 ? a : k == 1 ? b : c;
                    sum[i] += uy * vz - uz * vy;
                    sum[i + 1] += uz * vx - ux * vz;
                    sum[i + 2] += ux * vy - uy * vx;
                }
            }
            var to = new float[points.Length];
            for (var i = 0; i < to.Length; i += 3)
            {
                var size = Math.Sqrt(sum[i] * sum[i] + sum[i + 1] * sum[i + 1] + sum[i + 2] * sum[i + 2]);
                if (size == 0) size = 1;
                for (var k = 0; k < 3; k++) to[i + k] = (float)(sum[i + k] / size);
            }
            return to;
        }

        /// <summary>Whether a place is within reach of any of some points: by cells of that size, near enough.</summary>
        sealed class NearCells
        {
            readonly double[] _low;
            readonly double _reach;
            readonly HashSet<long> _wide = new HashSet<long>();

            public NearCells(float[] points, double reach)
            {
                _low = Lowest(points);
                _reach = reach;
                var cells = new HashSet<long>();
                for (var i = 0; i < points.Length; i += 3)
                {
                    var cx = Cell(points[i], 0);
                    var cy = Cell(points[i + 1], 1);
                    var cz = Cell(points[i + 2], 2);
                    if (!cells.Add(Key(cx, cy, cz))) continue;
                    for (var x = cx - 1; x <= cx + 1; x++)
                    for (var y = cy - 1; y <= cy + 1; y++)
                    for (var z = cz - 1; z <= cz + 1; z++) _wide.Add(Key(x, y, z));
                }
            }

            static long Key(long x, long y, long z) => (x * 8192 + y) * 8192 + z;

            long Cell(double v, int axis) => (long)Math.Floor((v - _low[axis]) / _reach) + 1;

            public bool Has(double x, double y, double z)
            {
                var cx = Cell(x, 0);
                var cy = Cell(y, 1);
                var cz = Cell(z, 2);
                return cx >= 0 && cy >= 0 && cz >= 0 && cx < 8192 && cy < 8192 && cz < 8192 && _wide.Contains(Key(cx, cy, cz));
            }
        }

        /// <summary>
        /// 1 for each point cloth could come to. The leg inside a boot, the wall inside a body where a part was cut out: looking
        /// out from there, straight and to four sides, other skin is met at once. A thigh beside the other one still sees out to
        /// the front and the back.
        /// </summary>
        static byte[] OpenToCloth(float[] points, float[] normals, double spacing)
        {
            var count = points.Length / 3;
            var open = new byte[count];
            var table = new ClothCells(points, count, spacing);
            var within = 0.75 * spacing;
            for (var i = 0; i < count; i++)
            {
                double nx = normals[i * 3], ny = normals[i * 3 + 1], nz = normals[i * 3 + 2];
                // Two ways across the normal.
                double ax = Math.Abs(nx) < 0.8 ? 1 : 0;
                var ay = 1 - ax;
                var along = ax * nx + ay * ny;
                ax -= along * nx;
                ay -= along * ny;
                var az = -along * nz;
                var size = Math.Sqrt(ax * ax + ay * ay + az * az);
                if (size == 0) size = 1;
                ax /= size;
                ay /= size;
                az /= size;
                var bx = ny * az - nz * ay;
                var by = nz * ax - nx * az;
                var bz = nx * ay - ny * ax;
                var shut = 0;
                for (var way = 0; way < 5; way++)
                {
                    double u = way == 1 ? 1 : way == 2 ? -1 : 0;
                    double v = way == 3 ? 1 : way == 4 ? -1 : 0;
                    var c = way == 0 ? 1 : 0.64;
                    var s = way == 0 ? 0 : 0.77;
                    var dx = c * nx + s * (u * ax + v * bx);
                    var dy = c * ny + s * (u * ay + v * by);
                    var dz = c * nz + s * (u * az + v * bz);
                    var met = false;
                    for (var step = 2; step * 0.75 <= ShutIn && !met; step++)
                    {
                        var far = step * 0.75 * spacing;
                        var found = table.Round(points[i * 3] + dx * far, points[i * 3 + 1] + dy * far, points[i * 3 + 2] + dz * far, within);
                        for (var f = 0; f < found && !met; f++)
                        {
                            var j = table.Found[f] * 3;
                            met = normals[j] * dx + normals[j + 1] * dy + normals[j + 2] * dz < -0.1;
                        }
                    }
                    if (met) shut++;
                    // One way open already: it sees out.
                    if (way - shut >= 1) break;
                }
                open[i] = shut >= 4 ? (byte)0 : (byte)1;
            }
            return open;
        }

        /// <summary>1 for each point of the outer face of what lies over <paramref name="body"/>: the skin under it faces the same way. <paramref name="inward"/>: its normals, turned inside out.</summary>
        static byte[] OuterFace(float[] points, float[] inward, ClothSkinData body)
        {
            var outer = new byte[points.Length / 3];
            var close = new ClothCells(body.rest, body.rest.Length / 3, 3 * body.spacing);
            var wide = new ClothCells(body.rest, body.rest.Length / 3, 12 * body.spacing);
            for (var i = 0; i < outer.Length; i++)
            {
                var best = double.PositiveInfinity;
                var under = -1;
                for (var t = 0; t < 2 && under < 0; t++)
                {
                    var table = t == 0 ? close : wide;
                    var found = table.Round(points[i * 3], points[i * 3 + 1], points[i * 3 + 2], (t == 0 ? 3 : 12) * body.spacing);
                    for (var f = 0; f < found; f++)
                    {
                        if (table.Apart[f] >= best) continue;
                        best = table.Apart[f];
                        under = table.Found[f];
                    }
                }
                if (under < 0) continue;
                var u = under * 3;
                if ((double)inward[i * 3] * body.normal[u] + (double)inward[i * 3 + 1] * body.normal[u + 1] + (double)inward[i * 3 + 2] * body.normal[u + 2] < -0.2) outer[i] = 1;
            }
            return outer;
        }
    }

    /// <summary>Where each handle of a garment is over a surface, <see cref="Each"/> places each.</summary>
    public sealed class ClothTies
    {
        /// <summary>The places a handle keeps on a surface: one for each of the two limbs nearest it.</summary>
        public const int Each = 2;
        /// <summary>How near a skin's face a handle must be to be tied to it on the way, in spacings.</summary>
        const double Touch = 1;

        public readonly ClothSkin Skin;
        /// <summary>The surface point under each handle as it was made, and now: -1 for none.</summary>
        public readonly int[] Made;
        public readonly int[] Now;
        /// <summary>The limb each may walk along, with the trunk.</summary>
        public readonly int[] Limb;
        /// <summary>How far out of the skin each was made (negative: inside it), in bind space, off what stands highest round there.</summary>
        public readonly float[] Off;
        /// <summary>And how high that stood: a handle made lower than it, but over the skin itself, is let be.</summary>
        public readonly float[] Rise;

        /// <summary>
        /// WHERE EACH HANDLE WAS MADE OVER THE SURFACE, none further than <paramref name="within"/> from it.
        /// <paramref name="points"/>: the handles as bound. <paramref name="outside"/>: 1 for each that is not kept out of the
        /// limbs in <paramref name="arms"/> (an arm, for a robe).
        ///
        /// The nearest that FACES the handle, not the nearest: cloth lying on a thin sleeve is as near its inner face, and tied to
        /// that one it would belong inside the arm.
        /// </summary>
        public ClothTies(ClothSkin surface, float[] points, double within, byte[] outside = null, byte[] arms = null)
        {
            var count = points.Length / 3;
            var rest = surface.Rest;
            var restNormal = surface.RestNormal;
            var spacing = surface.Spacing;
            Skin = surface;
            Made = new int[count * Each];
            for (var o = 0; o < Made.Length; o++) Made[o] = -1;
            Limb = new int[count * Each];
            Off = new float[count * Each];
            Rise = new float[count * Each];
            var plane = new float[ClothSkin.Plane];
            // Looked for near by first, and further off only where nothing was found.
            var steps = new List<double>();
            var tables = new List<ClothCells>();
            for (var k = 0; k < 3; k++)
            {
                var step = k == 0 ? 2 * spacing : k == 1 ? Math.Min(within, 7 * spacing) : within;
                if (steps.Count > 0 && step <= steps[steps.Count - 1]) continue;
                steps.Add(step);
                tables.Add(new ClothCells(rest, surface.Count, step));
            }
            var limbs = 1;
            for (var j = 0; j < surface.Count; j++) limbs = Math.Max(limbs, surface.Limb[j] + 1);
            // For each limb: the nearest that faces the handle and the nearest of any, and how far (squared).
            var facing = new int[limbs];
            var facingApart = new double[limbs];
            var any = new int[limbs];
            var anyApart = new double[limbs];
            for (var i = 0; i < count; i++)
            {
                double x = points[i * 3], y = points[i * 3 + 1], z = points[i * 3 + 2];
                for (var l = 0; l < limbs; l++)
                {
                    facing[l] = -1;
                    facingApart[l] = double.PositiveInfinity;
                    any[l] = -1;
                    anyApart[l] = double.PositiveInfinity;
                }
                for (var t = 0; t < steps.Count; t++)
                {
                    var table = tables[t];
                    var found = table.Round(x, y, z, steps[t]);
                    for (var f = 0; f < found; f++)
                    {
                        var j = table.Found[f];
                        var apart = table.Apart[f];
                        var l = surface.Limb[j];
                        if (apart >= facingApart[l] && apart >= anyApart[l]) continue;
                        if (outside != null && arms != null && outside[i] != 0 && arms[l] != 0) continue;
                        if (apart < anyApart[l])
                        {
                            anyApart[l] = apart;
                            any[l] = j;
                        }
                        var outward = (x - rest[j * 3]) * restNormal[j * 3] + (y - rest[j * 3 + 1]) * restNormal[j * 3 + 1] + (z - rest[j * 3 + 2]) * restNormal[j * 3 + 2];
                        // Straight out of it, more or less: not one it only stands beside.
                        if (outward <= 0 || outward * outward < 0.25 * apart || apart >= facingApart[l]) continue;
                        facingApart[l] = apart;
                        facing[l] = j;
                    }
                    var known = 0;
                    for (var l = 1; l < limbs; l++)
                        if (facing[l] >= 0) known++;
                    if (known >= Each) break;
                }
                var last = -1;
                for (var slot = 0; slot < Each; slot++)
                {
                    var l = -1;
                    for (var next = 1; next < limbs; next++)
                        if (next != last && any[next] >= 0 && (l < 0 || anyApart[next] < anyApart[l])) l = next;
                    if (l < 0)
                    {
                        // No limb near: the trunk alone.
                        if (slot > 0) break;
                        l = 0;
                    }
                    // The place on the trunk or on the limb, whichever is nearer.
                    var f = l > 0 && facingApart[l] < facingApart[0] ? l : 0;
                    var a = l > 0 && anyApart[l] < anyApart[0] ? l : 0;
                    var j = facing[f];
                    // Skin it lies just inside of, much nearer than any that faces it: there it was made.
                    if (any[a] >= 0 && (j < 0 || anyApart[a] * 9 < facingApart[f])) j = any[a];
                    if (j >= 0)
                    {
                        var o = i * Each + slot;
                        Made[o] = j;
                        Limb[o] = l;
                        surface.UnderNow(rest, restNormal, j, l, 0, 1, x, y, z, 0, plane, 0);
                        Rise[o] = plane[12];
                        Off[o] = (float)ClothSkin.HeightOver(plane, 0, x, y, z);
                    }
                    if (l == 0) break;
                    last = l;
                }
            }
            Now = (int[])Made.Clone();
        }

        /// <summary>The same, read back from a character's cloth.</summary>
        public ClothTies(ClothSkin surface, ClothTiesData data)
        {
            Skin = surface;
            Made = data.made;
            Limb = data.limb;
            Off = data.off;
            Rise = data.rise;
            Now = (int[])Made.Clone();
        }

        public ClothTiesData Data() => new ClothTiesData { made = Made, limb = Limb, off = Off, rise = Rise };

        /// <summary>
        /// SKIN THAT COMES TO THE CLOTH FROM ELSEWHERE. A walk along the skin follows cloth that slides over it, and stays where it
        /// is when a leg folds: the calf that swings up under a robe is a hand's breadth away and half a metre along the skin. So
        /// once a frame each handle looks round itself for skin that is nearer at the END of the frame than what it is tied to, and
        /// that it was on the outside of at the START.
        ///
        /// Only skin that is about to touch it and is plainly nearer is taken: between two folds as near as each other a handle
        /// stays with the one it knows.
        ///
        /// After <see cref="ClothSkin.Pose"/>, before the frame's steps. <paramref name="at"/>: the handles. <paramref name="baseNow"/>
        /// and <paramref name="baseBefore"/>: where the bones carry each, now and the frame before. <paramref name="scale"/>: scene
        /// units in one of bind space.
        /// </summary>
        public void Seek(float[] at, float[] baseNow, float[] baseBefore, double scale)
        {
            var end = Skin.At;
            var from = Skin.AtBefore;
            var normal = Skin.Normal;
            var facing = Skin.NormalBefore;
            var limbs = Skin.Limb;
            var table = Skin.Table;
            table.Fill(scale);
            var furthest = ClothSkin.SeekWithin * Skin.Spacing * scale;
            var touch = Touch * Skin.Spacing * scale;
            for (var o = 0; o < Now.Length; o++)
            {
                if (Now[o] < 0) continue;
                var i = o / Each * 3;
                double x = at[i], y = at[i + 1], z = at[i + 2];
                var h = Now[o] * 3;
                // Under the skin it is tied to: it is on its way out there, and nothing else is asked.
                if ((x - from[h]) * facing[h] + (y - from[h + 1]) * facing[h + 1] + (z - from[h + 2]) * facing[h + 2] < 0) continue;
                var ex = x + ((double)baseNow[i] - baseBefore[i]);
                var ey = y + ((double)baseNow[i + 1] - baseBefore[i + 1]);
                var ez = z + ((double)baseNow[i + 2] - baseBefore[i + 2]);
                var best = 0.5 * ((ex - end[h]) * (ex - end[h]) + (ey - end[h + 1]) * (ey - end[h + 1]) + (ez - end[h + 2]) * (ez - end[h + 2]));
                var found = table.Round(ex, ey, ez, Math.Min(furthest, Math.Sqrt(best)));
                for (var f = 0; f < found; f++)
                {
                    var j = table.Found[f];
                    if (table.Apart[f] >= best || (limbs[j] != 0 && limbs[j] != Limb[o])) continue;
                    var v = j * 3;
                    if ((ex - end[v]) * normal[v] + (ey - end[v + 1]) * normal[v + 1] + (ez - end[v + 2]) * normal[v + 2] > touch) continue;
                    var dx = x - from[v];
                    var dy = y - from[v + 1];
                    var dz = z - from[v + 2];
                    var outward = dx * facing[v] + dy * facing[v + 1] + dz * facing[v + 2];
                    if (outward <= 0 || outward * outward < 0.25 * (dx * dx + dy * dy + dz * dz)) continue;
                    best = table.Apart[f];
                    Now[o] = j;
                }
            }
        }
    }
}
