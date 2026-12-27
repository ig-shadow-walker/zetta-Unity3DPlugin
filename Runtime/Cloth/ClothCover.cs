using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>How much a <see cref="ClothCover"/> looks at: patches and edges at most, worked out in one frame of so many.</summary>
    public struct ClothCoverLimits
    {
        public int Patches, Edges, Every;

        public static readonly ClothCoverLimits Full = new ClothCoverLimits { Patches = 5000, Edges = 6000, Every = 1 };
        /// <summary>On a phone: every second frame, and what was lifted stays lifted in between.</summary>
        public static readonly ClothCoverLimits Light = new ClothCoverLimits { Patches = 1800, Edges = 1500, Every = 2 };
    }

    /// <summary>
    /// THE LAST PASS, OVER WHAT IS DRAWN. A port of zetta3d.ai's <c>lib/outfit/cloth-cover.ts</c>; keep the two the same.
    /// The solver keeps a garment's HANDLES out of the skin, and they are centimetres apart: between them a knee would still
    /// come through. So each point about to be drawn is looked at against the real skin (<see cref="ClothSkin"/>), and one that is
    /// under it is lifted to just above it. One that has come through a belt or a cape is put back under that. Between the
    /// points too: the long edges are looked at along their length. How near the skin a point may come grows with how far from
    /// it it was made, and the two faces of thick cloth (<see cref="ClothFaces"/>) are lifted by the same, whichever of them had to be,
    /// so a lining stays inside its cloth; points at one place are one point here, so a seam stays shut; a lift comes at once and
    /// goes gently.
    /// </summary>
    public sealed class ClothCover
    {
        /// <summary>A patch is this wide (metres) or wider, for no more than so many of them; an edge is looked at once for each such length.</summary>
        const double PatchWide = 0.01;
        const double EdgeLong = 0.025;
        /// <summary>How far off the skin a drawn point is kept (metres): made right on it, and made well off it.</summary>
        const double OnSkin = 0.0018;
        const double OffSkin = 0.007;
        /// <summary>
        /// A point this deep (metres) is lifted whole; twice as deep, not at all. What the solver leaves is about a centimetre: a
        /// point deeper than that is asked about the wrong fold, and lifting it would crumple cloth that lies well.
        /// </summary>
        const double Deepest = 0.012;
        /// <summary>Past the skin's edge is not over it: this many spacings aside still is, and from there to the second less and less.</summary>
        const double Aside = 1.3;
        const double Beside = 3;
        /// <summary>The same for what lies over the garment: cloth beside a belt stands out past it, as it should.</summary>
        const double AsideOver = 0.6;
        const double BesideOver = 1.4;
        /// <summary>Spacings off the skin past which a patch is not under it anywhere.</summary>
        const double ClearOf = 2.5;
        /// <summary>Passes in which a point's neighbours come up with it, so what is lifted is a swell and not a spike.</summary>
        const int Swell = 2;
        /// <summary>Seconds a lift takes to come, and to go again.</summary>
        const double Comes = 0.012;
        const double Goes = 0.08;

        const int Each = ClothTies.Each;
        const int Plane = ClothSkin.Plane;

        /// <summary>The garment over one surface: <see cref="Each"/> numbers for each patch, point or place along an edge, one for each limb.</summary>
        sealed class Layer
        {
            public ClothTies Ties;
            /// <summary>The patches, and the places along edges, with some of this surface under them.</summary>
            public int[][] PatchesOver, EdgesOver;
            /// <summary>How near the surface each point may come, and each place along an edge.</summary>
            public float[] Least, LeastBetween;
            /// <summary>The surface under each patch, how much the patch is over it (0 to 1), and how high (scene units).</summary>
            public float[] Planes, Now, High;
            /// <summary>The surface point each patch was last over.</summary>
            public int[] Last;
            /// <summary>1 where it was looked for in the frame before: it is only carried along in this one. And where it was then.</summary>
            public byte[] Known;
            public float[] Stood;
            /// <summary>The same for each place along an edge: which way it was lifted, and how far.</summary>
            public byte[] Felt;
            public float[] Found;
        }

        readonly int _drawn, _total;
        /// <summary>Which place each drawn point is at, the first point at each place, and the handle each place is drawn by.</summary>
        readonly int[] _ids, _first, _own;
        /// <summary>The patches: the point each is asked by, and all of its points.</summary>
        readonly int[] _leaders, _patch, _patchStart, _patchPoint;
        /// <summary>The places looked at along the long edges: the edge's two ends, and how far along.</summary>
        readonly int[] _ends;
        readonly float[] _along;
        readonly List<Layer> _layers = new List<Layer>();
        /// <summary>What each point is joined to.</summary>
        readonly int[] _joinStart, _joinedTo;
        readonly ClothFaces _faces;
        readonly byte[] _pressed;
        readonly double _metre;
        readonly int _every;

        readonly float[] _at, _before, _wanted, _swell;
        readonly byte[] _met;
        readonly int[] _meets;
        readonly float[] _plane = new float[Plane];
        /// <summary>What each point was lifted by the last time, in the scene; and whether that still holds.</summary>
        readonly float[] _lift;
        bool _settled;
        /// <summary>Seconds, and frames, since it was last worked out.</summary>
        double _waited;
        int _since;
        /// <summary>Which half of the patches and edges goes by what was found in the last frame.</summary>
        int _turn;

        /// <summary>
        /// <paramref name="made"/>: the garment's points as bound, and its triangles (<paramref name="index"/>).
        /// <paramref name="surfaces"/>: what its handles are tied to, the one with the last word last. <paramref name="metre"/>:
        /// bind space units in a metre. <paramref name="pressed"/>: 1 for each handle a hand presses now: what is under a hand is
        /// not lifted through it.
        /// </summary>
        public ClothCover(ClothRig rig, float[] made, int[] index, IReadOnlyList<ClothTies> surfaces, double metre, byte[] pressed, ClothCoverLimits limits)
        {
            _drawn = made.Length / 3;
            _pressed = pressed;
            _metre = metre;
            _every = limits.Every;

            /* ONE POINT FOR EACH PLACE. */
            _ids = ClothCells.Weld(made, 1e-5 * metre, out _total);
            var total = _total;
            _own = new int[total];
            _first = new int[total];
            for (var w = 0; w < total; w++) _first[w] = -1;
            var points = new float[total * 3];
            for (var i = 0; i < _drawn; i++)
            {
                var w = _ids[i];
                if (_first[w] >= 0) continue;
                _first[w] = i;
                _own[w] = rig.Own[i];
                for (var k = 0; k < 3; k++) points[w * 3 + k] = made[i * 3 + k];
            }

            /* THE PATCHES: points close together that are drawn by the same handle. */
            var low = ClothSkin.Lowest(points);
            var leaders = new List<int>();
            _patch = new int[total];
            for (var size = PatchWide * metre;; size *= 1.35)
            {
                var cells = new Dictionary<long, int>();
                leaders.Clear();
                for (var i = 0; i < total; i++)
                {
                    var cx = (long)Math.Floor((points[i * 3] - low[0]) / size);
                    var cy = (long)Math.Floor((points[i * 3 + 1] - low[1]) / size);
                    var cz = (long)Math.Floor((points[i * 3 + 2] - low[2]) / size);
                    var key = ((cx * 8192 + cy) * 8192 + cz) * rig.Count + _own[i];
                    if (!cells.TryGetValue(key, out var cell))
                    {
                        cell = leaders.Count;
                        cells.Add(key, cell);
                        leaders.Add(i);
                    }
                    _patch[i] = cell;
                }
                if (leaders.Count <= Math.Max(limits.Patches, rig.Count)) break;
            }
            var count = leaders.Count;
            _leaders = leaders.ToArray();
            _patchStart = new int[count + 1];
            for (var i = 0; i < total; i++) _patchStart[_patch[i] + 1]++;
            for (var l = 0; l < count; l++) _patchStart[l + 1] += _patchStart[l];
            _patchPoint = new int[total];
            var filled = (int[])_patchStart.Clone();
            for (var i = 0; i < total; i++) _patchPoint[filled[_patch[i]]++] = i;

            /* THE EDGES, each once. */
            var edges = new List<int>();
            var seen = new HashSet<long>();
            var corners = index != null ? index.Length : _drawn;
            for (var f = 0; f + 2 < corners; f += 3)
            for (var k = 0; k < 3; k++)
            {
                var p = _ids[index != null ? index[f + k] : f + k];
                var q = _ids[index != null ? index[f + (k + 1) % 3] : f + (k + 1) % 3];
                if (p == q) continue;
                var a = Math.Min(p, q);
                var b = Math.Max(p, q);
                if (!seen.Add((long)a * total + b)) continue;
                edges.Add(a);
                edges.Add(b);
            }
            _joinStart = new int[total + 1];
            for (var e = 0; e < edges.Count; e++) _joinStart[edges[e] + 1]++;
            for (var i = 0; i < total; i++) _joinStart[i + 1] += _joinStart[i];
            _joinedTo = new int[edges.Count];
            var joined = (int[])_joinStart.Clone();
            for (var e = 0; e < edges.Count; e += 2)
            {
                _joinedTo[joined[edges[e]]++] = edges[e + 1];
                _joinedTo[joined[edges[e + 1]]++] = edges[e];
            }

            _faces = new ClothFaces(points, _ids, index, metre);

            /* THE PLACES ALONG THE LONG ONES, the longest first. */
            var longest = new List<LongEdge>();
            for (var e = 0; e < edges.Count; e += 2)
            {
                var size = ClothSkin.SideOf(points, edges[e], edges[e + 1]);
                if (size >= EdgeLong * metre) longest.Add(new LongEdge { A = edges[e], B = edges[e + 1], Size = size });
            }
            longest.Sort((p, q) => p.Size != q.Size ? (p.Size > q.Size ? -1 : 1) : p.A != q.A ? p.A.CompareTo(q.A) : p.B.CompareTo(q.B));
            var ends = new List<int>();
            var along = new List<float>();
            foreach (var edge in longest)
            {
                var times = Math.Min(3, Math.Max(1, (int)Math.Floor(edge.Size / (EdgeLong * metre) + 0.5) - 1));
                if (along.Count + times > limits.Edges) break;
                for (var k = 1; k <= times; k++)
                {
                    ends.Add(edge.A);
                    ends.Add(edge.B);
                    along.Add((float)((double)k / (times + 1)));
                }
            }
            _ends = ends.ToArray();
            _along = along.ToArray();

            foreach (var ties in surfaces) _layers.Add(LayerOf(rig, points, ties));
            _at = new float[total * 3];
            _before = new float[total * 3];
            _wanted = new float[total * 3];
            _swell = new float[total * 3];
            _met = new byte[total];
            _meets = new int[total];
            _lift = new float[total * 3];
        }

        struct LongEdge
        {
            public int A, B;
            public double Size;
        }

        /// <summary>How far from a surface each point was made, as the handle it is drawn by knows it.</summary>
        Layer LayerOf(ClothRig rig, float[] points, ClothTies ties)
        {
            var surface = ties.Skin;
            var rest = surface.Rest;
            var restNormal = surface.RestNormal;
            var count = _leaders.Length;
            var edges = _along.Length;
            var over = new byte[count * Each];
            var layer = new Layer
            {
                Ties = ties,
                PatchesOver = new int[Each][],
                EdgesOver = new int[Each][],
                Least = new float[_total * Each],
                LeastBetween = new float[edges * Each],
                Planes = new float[count * Each * Plane],
                Now = new float[count * Each],
                High = new float[count * Each],
                Last = new int[count * Each],
                Known = new byte[count * Each],
                Stood = new float[count * Each * 6],
                Felt = new byte[edges * Each],
                Found = new float[edges * Each * 4],
            };
            for (var k = 0; k < count * Each; k++)
            {
                layer.High[k] = float.PositiveInfinity;
                layer.Last[k] = -1;
            }
            for (var slot = 0; slot < Each; slot++)
            {
                var mine = new List<int>();
                for (var l = 0; l < count; l++)
                {
                    var i = _leaders[l];
                    var o = _own[i] * Each + slot;
                    // What the bones hold moves with the skin nearest it, and is asked about that alone.
                    if (ties.Made[o] < 0 || (slot > 0 && rig.Held[_own[i]] != 0)) continue;
                    var k = l * Each + slot;
                    layer.Last[k] = surface.UnderNow(rest, restNormal, ties.Made[o], ties.Limb[o], 0, 1, points[i * 3], points[i * 3 + 1], points[i * 3 + 2], 12, layer.Planes, k * Plane);
                    over[k] = 1;
                    mine.Add(l);
                }
                layer.PatchesOver[slot] = mine.ToArray();
                for (var i = 0; i < _total; i++)
                {
                    var k = _patch[i] * Each + slot;
                    if (over[k] == 0) continue;
                    var p = k * Plane;
                    layer.Least[i * Each + slot] = (float)Nearest(ClothSkin.HeightOver(layer.Planes, p, points[i * 3], points[i * 3 + 1], points[i * 3 + 2]), layer.Planes[p + 12], _metre);
                }
                var places = new List<int>();
                for (var e = 0; e < edges; e++)
                {
                    var a = _ends[e * 2];
                    var b = _ends[e * 2 + 1];
                    var k = _patch[a] * Each + slot;
                    if (over[k] != 0 || over[_patch[b] * Each + slot] != 0) places.Add(e);
                    if (over[k] == 0) continue;
                    double t = _along[e];
                    var x = points[a * 3] + ((double)points[b * 3] - points[a * 3]) * t;
                    var y = points[a * 3 + 1] + ((double)points[b * 3 + 1] - points[a * 3 + 1]) * t;
                    var z = points[a * 3 + 2] + ((double)points[b * 3 + 2] - points[a * 3 + 2]) * t;
                    surface.UnderNow(rest, restNormal, layer.Last[k], ties.Limb[_own[a] * Each + slot], 0, 1, x, y, z, 8, _plane, 0);
                    layer.LeastBetween[e * Each + slot] = (float)Nearest(ClothSkin.HeightOver(_plane, 0, x, y, z), _plane[12], _metre);
                }
                layer.EdgesOver[slot] = places.ToArray();
            }
            return layer;
        }

        /// <summary>The cloth starts again: what each patch was over no longer holds.</summary>
        public void Forget()
        {
            _settled = false;
            foreach (var layer in _layers)
            {
                for (var k = 0; k < layer.Last.Length; k++) layer.Last[k] = -1;
                Array.Clear(layer.Known, 0, layer.Known.Length);
                Array.Clear(layer.Felt, 0, layer.Felt.Length);
            }
        }

        /// <summary>
        /// Moves the points of <paramref name="scene"/> (every drawn point there) that are under the skin or through what lies over
        /// them. <paramref name="scale"/>: scene units in one of bind space. <paramref name="dt"/>: seconds since the last time.
        /// </summary>
        public void Settle(float[] scene, double scale, double dt)
        {
            _waited += dt;
            _since++;
            if (_settled && _since < _every)
            {
                Raise(scene);
                return;
            }
            var at = _at;
            for (var w = 0; w < _total; w++)
            {
                var i = _first[w] * 3;
                at[w * 3] = scene[i];
                at[w * 3 + 1] = scene[i + 1];
                at[w * 3 + 2] = scene[i + 2];
            }
            Array.Copy(at, _before, _total * 3);
            _turn = 1 - _turn;
            for (var c = 0; c < _layers.Count; c++)
            for (var slot = 0; slot < Each; slot++)
            {
                LookUnder(_layers[c], slot, c == _layers.Count - 1, scale);
                LookBetween(_layers[c], slot, c == _layers.Count - 1, scale);
            }
            Ease(_waited);
            _waited = 0;
            _since = 0;
            Raise(scene);
        }

        void Raise(float[] scene)
        {
            for (var i = 0; i < _drawn; i++)
            {
                var w = _ids[i] * 3;
                scene[i * 3] += _lift[w];
                scene[i * 3 + 1] += _lift[w + 1];
                scene[i * 3 + 2] += _lift[w + 2];
            }
        }

        /// <summary>Each patch: the skin under the point it is asked by, and each of its points off that.</summary>
        void LookUnder(Layer layer, int slot, bool body, double scale)
        {
            var at = _at;
            var ties = layer.Ties;
            var planes = layer.Planes;
            var now = layer.Now;
            var high = layer.High;
            var known = layer.Known;
            var stood = layer.Stood;
            var least = layer.Least;
            var last = layer.Last;
            var surface = ties.Skin;
            var skinAt = surface.At;
            var skinNormal = surface.Normal;
            var deepest = Deepest * _metre * scale;
            var wide = surface.Spacing * scale;
            var over = layer.PatchesOver[slot];
            for (var n = 0; n < over.Length; n++)
            {
                var l = over[n];
                var k = l * Each + slot;
                now[k] = 0;
                high[k] = float.PositiveInfinity;
                var i = _leaders[l];
                if (_pressed[_own[i]] != 0) continue;
                var o = _own[i] * Each + slot;
                double x = at[i * 3], y = at[i * 3 + 1], z = at[i * 3 + 2];
                // From where its handle is, or from where it was itself: whichever is nearer.
                var from = ties.Now[o];
                if (last[k] >= 0 && last[k] != from && FarFrom(skinAt, last[k], x, y, z) < FarFrom(skinAt, from, x, y, z)) from = last[k];
                var h = from * 3;
                var off = (x - skinAt[h]) * skinNormal[h] + (y - skinAt[h + 1]) * skinNormal[h + 1] + (z - skinAt[h + 2]) * skinNormal[h + 2];
                if (off > ClearOf * wide)
                {
                    last[k] = from;
                    known[k] = 0;
                    continue;
                }
                var p = k * Plane;
                if (known[k] != 0 && (l & 1) == _turn && last[k] == from)
                {
                    // Looked for in the last frame: what was found then has moved with the skin.
                    for (var c = 0; c < 3; c++)
                    {
                        planes[p + c] = (float)(planes[p + c] + ((double)skinAt[h + c] - stood[k * 6 + c]));
                        planes[p + 3 + c] = (float)(planes[p + 3 + c] + ((double)skinNormal[h + c] - stood[k * 6 + 3 + c]));
                    }
                    known[k] = 0;
                }
                else
                {
                    last[k] = surface.UnderNow(skinAt, skinNormal, from, ties.Limb[o], least[i * Each + slot] * scale, scale, x, y, z, 8, planes, p);
                    known[k] = 1;
                    var to = last[k] * 3;
                    for (var c = 0; c < 3; c++)
                    {
                        stood[k * 6 + c] = skinAt[to + c];
                        stood[k * 6 + 3 + c] = skinNormal[to + c];
                    }
                }
                var dx = x - planes[p];
                var dy = y - planes[p + 1];
                var dz = z - planes[p + 2];
                var outward = dx * planes[p + 3] + dy * planes[p + 4] + dz * planes[p + 5];
                var whole = dx * dx + dy * dy + dz * dz;
                high[k] = (float)Math.Max(outward - planes[p + 12], 0);
                now[k] = outward - planes[p + 12] < 2 * wide ? (float)OverOf(whole - outward * outward, wide, body) : 0;
                if (now[k] == 0)
                {
                    high[k] = (float)Math.Sqrt(whole);
                    continue;
                }
                for (var q = _patchStart[l]; q < _patchStart[l + 1]; q++)
                {
                    var w = _patchPoint[q];
                    var v = w * 3;
                    var need = least[w * Each + slot] * scale - ClothSkin.HeightOver(planes, p, at[v], at[v + 1], at[v + 2]);
                    if (need <= 0) continue;
                    var up = now[k] * LiftFor(need, deepest);
                    at[v] = (float)(at[v] + planes[p + 3] * up);
                    at[v + 1] = (float)(at[v + 1] + planes[p + 4] * up);
                    at[v + 2] = (float)(at[v + 2] + planes[p + 5] * up);
                }
            }
        }

        /// <summary>Between the points: each place along a long edge, both ends lifted by what is missing there.</summary>
        void LookBetween(Layer layer, int slot, bool body, double scale)
        {
            var at = _at;
            var plane = _plane;
            var ties = layer.Ties;
            var planes = layer.Planes;
            var high = layer.High;
            var felt = layer.Felt;
            var found = layer.Found;
            var surface = ties.Skin;
            var deepest = Deepest * _metre * scale;
            var wide = surface.Spacing * scale;
            var over = layer.EdgesOver[slot];
            for (var n = 0; n < over.Length; n++)
            {
                var e = over[n];
                var a = _ends[e * 2];
                var b = _ends[e * 2 + 1];
                var m = e * Each + slot;
                double t = _along[e];
                if (felt[m] != 0 && (e & 1) == _turn)
                {
                    // Looked at in the last frame: the same again, and looked at anew in the next.
                    felt[m] = 0;
                    double again = found[m * 4 + 3];
                    if (again == 0) continue;
                    for (var c = 0; c < 3; c++)
                    {
                        at[a * 3 + c] = (float)(at[a * 3 + c] + found[m * 4 + c] * again * (1 - t));
                        at[b * 3 + c] = (float)(at[b * 3 + c] + found[m * 4 + c] * again * t);
                    }
                    continue;
                }
                felt[m] = 1;
                found[m * 4 + 3] = 0;
                var ka = _patch[a] * Each + slot;
                var kb = _patch[b] * Each + slot;
                var k = high[ka] <= high[kb] ? ka : kb;
                if (float.IsPositiveInfinity(high[k])) continue;
                var va = a * 3;
                var vb = b * 3;
                var ex = (double)at[vb] - at[va];
                var ey = (double)at[vb + 1] - at[va + 1];
                var ez = (double)at[vb + 2] - at[va + 2];
                // The nearer end is further off than half its length: no skin reaches the middle.
                if ((double)high[k] * high[k] > 0.25 * (ex * ex + ey * ey + ez * ez)) continue;
                var x = at[va] + ex * t;
                var y = at[va + 1] + ey * t;
                var z = at[va + 2] + ez * t;
                var need = layer.LeastBetween[m] * scale;
                // Well off the plane its nearer end is over, and a limb only falls away from that.
                if (ClothSkin.HeightOver(planes, k * Plane, x, y, z) > need + 0.5 * wide) continue;
                surface.UnderNow(surface.At, surface.Normal, layer.Last[k], ties.Limb[_own[k == ka ? a : b] * Each + slot], need, scale, x, y, z, 4, plane, 0);
                var outward = ClothSkin.HeightOver(plane, 0, x, y, z);
                if (outward >= need) continue;
                var dx = x - plane[0];
                var dy = y - plane[1];
                var dz = z - plane[2];
                var up = outward + plane[12];
                var more = OverOf(dx * dx + dy * dy + dz * dz - up * up, wide, body) * LiftFor(need - outward, deepest) / ((1 - t) * (1 - t) + t * t);
                if (more == 0) continue;
                found[m * 4] = plane[3];
                found[m * 4 + 1] = plane[4];
                found[m * 4 + 2] = plane[5];
                found[m * 4 + 3] = (float)more;
                for (var c = 0; c < 3; c++)
                {
                    at[va + c] = (float)(at[va + c] + plane[3 + c] * more * (1 - t));
                    at[vb + c] = (float)(at[vb + c] + plane[3 + c] * more * t);
                }
            }
        }

        /// <summary>The two faces of thick cloth by the same: each point at least as the face behind it, and the corners there at least as the point.</summary>
        void Together()
        {
            var wanted = _wanted;
            var backed = _faces.Backed;
            var behind = _faces.Behind;
            var share = _faces.Share;
            var round = 0;
            for (var q = 0; q < backed.Length; q++)
            {
                var i = backed[q];
                double x = wanted[i * 3], y = wanted[i * 3 + 1], z = wanted[i * 3 + 2];
                var a = behind[q * 3] * 3;
                var b = behind[q * 3 + 1] * 3;
                var c = behind[q * 3 + 2] * 3;
                double u = share[q * 3], v = share[q * 3 + 1], w = share[q * 3 + 2];
                var bx = wanted[a] * u + wanted[b] * v + wanted[c] * w;
                var by = wanted[a + 1] * u + wanted[b + 1] * v + wanted[c + 1] * w;
                var bz = wanted[a + 2] * u + wanted[b + 2] * v + wanted[c + 2] * w;
                if (bx != 0 || by != 0 || bz != 0) round = AtLeast(i, bx, by, bz, round);
                if (x == 0 && y == 0 && z == 0) continue;
                for (var k = 0; k < 3; k++)
                {
                    var of = Math.Min(1, 3.0 * share[q * 3 + k]);
                    if (of > 0) round = AtLeast(behind[q * 3 + k], x * of, y * of, z * of, round);
                }
            }
            for (var k = 0; k < round; k++)
            {
                var i = _meets[k];
                _met[i] = 0;
                for (var w = i * 3; w < i * 3 + 3; w++)
                {
                    wanted[w] = _swell[w];
                    _swell[w] = 0;
                }
            }
        }

        /// <summary>Point i is to be lifted by so much, if that is more than it was to be. Returns how many points have been asked, <paramref name="round"/> before.</summary>
        int AtLeast(int i, double x, double y, double z, int round)
        {
            var w = i * 3;
            if (_met[i] == 0)
            {
                _met[i] = 1;
                _meets[round] = i;
                round++;
                _swell[w] = _wanted[w];
                _swell[w + 1] = _wanted[w + 1];
                _swell[w + 2] = _wanted[w + 2];
            }
            if (x * x + y * y + z * z <= Squared(_swell, w)) return round;
            _swell[w] = (float)x;
            _swell[w + 1] = (float)y;
            _swell[w + 2] = (float)z;
            return round;
        }

        /// <summary>What was lifted as a swell, and over time.</summary>
        void Ease(double dt)
        {
            var wanted = _wanted;
            var swell = _swell;
            var lift = _lift;
            var comes = _settled ? 1 - Math.Exp(-dt / Comes) : 1;
            var goes = _settled ? 1 - Math.Exp(-dt / Goes) : 1;
            _settled = true;
            for (var i = 0; i < _total * 3; i++) wanted[i] = _at[i] - _before[i];
            for (var pass = 0; pass < Swell; pass++)
            {
                // Only round what is lifted: most of a garment is not.
                var round = 0;
                for (var i = 0; i < _total; i++)
                {
                    var x = wanted[i * 3];
                    var y = wanted[i * 3 + 1];
                    var z = wanted[i * 3 + 2];
                    if (x == 0 && y == 0 && z == 0) continue;
                    for (var k = _joinStart[i]; k < _joinStart[i + 1]; k++)
                    {
                        var j = _joinedTo[k];
                        if (_met[j] == 0)
                        {
                            _met[j] = 1;
                            _meets[round] = j;
                            round++;
                        }
                        swell[j * 3] += x;
                        swell[j * 3 + 1] += y;
                        swell[j * 3 + 2] += z;
                    }
                }
                for (var k = 0; k < round; k++)
                {
                    var i = _meets[k];
                    var w = i * 3;
                    double of = _joinStart[i + 1] - _joinStart[i];
                    var x = swell[w] / of;
                    var y = swell[w + 1] / of;
                    var z = swell[w + 2] / of;
                    _met[i] = 0;
                    swell[w] = 0;
                    swell[w + 1] = 0;
                    swell[w + 2] = 0;
                    if (x * x + y * y + z * z <= Squared(wanted, w)) continue;
                    wanted[w] = (float)x;
                    wanted[w + 1] = (float)y;
                    wanted[w + 2] = (float)z;
                }
            }
            Together();
            for (var w = 0; w < _total * 3; w += 3)
            {
                double x = wanted[w], y = wanted[w + 1], z = wanted[w + 2];
                var share = x * x + y * y + z * z >= Squared(lift, w) ? comes : goes;
                lift[w] = (float)(lift[w] + (x - lift[w]) * share);
                lift[w + 1] = (float)(lift[w + 1] + (y - lift[w + 1]) * share);
                lift[w + 2] = (float)(lift[w + 2] + (z - lift[w + 2]) * share);
            }
        }

        static double Squared(float[] at, int w) => (double)at[w] * at[w] + (double)at[w + 1] * at[w + 1] + (double)at[w + 2] * at[w + 2];

        /// <summary>How near the skin a point may come, by how far off it was made. <paramref name="rise"/>: how much of that is only what stands out round there.</summary>
        static double Nearest(double off, double rise, double metre)
        {
            if (off <= 0) return Math.Max(off, -rise) + OnSkin * metre;
            return OnSkin * metre + OffSkin * metre * (1 - Math.Exp(-off / (OffSkin * metre)));
        }

        /// <summary>How far a surface point is from a place, squared.</summary>
        static double FarFrom(float[] at, int j, double x, double y, double z)
        {
            var dx = x - at[j * 3];
            var dy = y - at[j * 3 + 1];
            var dz = z - at[j * 3 + 2];
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>How much of what is missing is made up.</summary>
        static double LiftFor(double need, double deepest)
        {
            if (need <= 0 || need >= 2 * deepest) return 0;
            return need <= deepest ? need : need * (2 - need / deepest);
        }

        /// <summary>How much a place so far aside of the skin's nearest (squared) is over it, 0 to 1.</summary>
        static double OverOf(double aside, double wide, bool body)
        {
            var all = body ? Aside : AsideOver;
            var none = body ? Beside : BesideOver;
            return Math.Min(1, Math.Max(0, (none - Math.Sqrt(Math.Max(0, aside)) / wide) / (none - all)));
        }
    }
}
