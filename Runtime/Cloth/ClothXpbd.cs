using System;
using System.Collections.Generic;

namespace Zetta3D.Runtime
{
    /// <summary>How a cloth behaves: the config's fabric (each 0–1), in the scene's measure (<c>ClothFeel</c> in cloth-sim.ts).</summary>
    public struct ClothFeel
    {
        /// <summary>Scene units in a metre.</summary>
        public double Metre;
        public double Stiffness;
        public double Bending;
        public double Damping;
        public double Friction;
        /// <summary>1 is normal gravity; 0 floats.</summary>
        public double Gravity;
        /// <summary>Metres per second squared.</summary>
        public double G;
        /// <summary>How far (scene units) any handle may swing from where it hangs; 0 for no limit but the cloth's own.</summary>
        public double MaxDistance;
    }

    /// <summary>What a cloth stays on the outside of (the one with the last word last), and which of its solids stand for that skin.</summary>
    public sealed class ClothSurfaces
    {
        public IReadOnlyList<ClothTies> Ties;
        /// <summary>1 for each solid made from the skin.</summary>
        public byte[] Solids;
    }

    /// <summary>
    /// THE CLOTH ENGINE — extended position-based dynamics on a garment's handles, the method game engines use for cloth.
    /// A port of zetta3d.ai's <c>lib/outfit/cloth-xpbd.ts</c> (and <c>freedomPull</c> of cloth-freedom.ts); keep the two
    /// the same. Every handle is a small mass that falls, swings and is held by the cloth around it, several small steps a
    /// frame: STRETCH (neighbours keep their length, may buckle closer), BEND (pairs two apart, softly), TETHER (never further
    /// from the handle that holds it than the cloth between), ANCHOR (never further from where the bones carry it than a reach
    /// that grows down the cloth), and SOLIDS LAST — out of a limb or the trunk BY THE SIDE IT CAME IN BY, so a knee lifting
    /// through a robe never leaves the robe behind the leg. A hand is not a side to come in by: cloth stays under it (<see cref="ClothArms"/>).
    /// And THE REAL SKIN after them (<see cref="ClothSkin"/>): each handle knows which skin it lies over and stays on the outside
    /// of it, as it is bent now, and on the inside of what lies over the garment. Where a handle has skin under it, the solids
    /// are only a backstop. Plain arrays, no allocation while it runs.
    /// </summary>
    public sealed class ClothXpbd
    {
        const double Step = 1.0 / 240;
        const int StepsMost = 8;
        const double LongestFrame = 0.1;
        const double StretchSoft = 4e-6;
        const double StretchStiff = 0;
        const double BendSoft = 4e-4;
        const double BendStiff = 2e-6;
        const double Buckle = 0.8;
        const double Tether = 1;
        const double Free = 0.9;
        const double DragLeast = 0.6;
        const double DragMost = 9;
        const double Air = 0.15;
        const double Clear = 0.012;
        const double Grip = 0.6;
        /// <summary>
        /// Cloth further out of the body than an arm by this much (metres) is not what lies over it: with a hand on a crossed
        /// knee, "out" there points at the other hip, and the robe behind it was pulled through the body.
        /// </summary>
        const double ArmBeyond = 0.15;
        /// <summary>The most an arm moves cloth in one small step (metres): cloth it takes hold of comes under it over a frame or two, never in a jump.</summary>
        const double ArmPush = 0.01;
        /// <summary>A hand may press cloth this far (metres) into a solid: a solid is a convex hull, fuller than the body in its hollows.</summary>
        const double ArmGive = 0.02;
        const double Jump = 0.75;
        const int TurnPasses = 3;
        /// <summary>
        /// How far off the real skin cloth stays (metres), less where it was made nearer, and no less than the second. Closer than
        /// off a solid: skin has no hollows a hull would bridge.
        /// </summary>
        const double SkinClear = 0.008;
        const double SkinLeast = 0.002;
        /// <summary>The most the skin moves cloth that is under it in one small step (metres).</summary>
        const double SkinPush = 0.02;
        /// <summary>Skin whose nearest place is this many spacings aside of a handle is under it all the same; from there to the second, less and less.</summary>
        const double SkinAside = 1.5;
        const double SkinBeside = 4;
        /// <summary>The same for what lies over the garment: cloth beside a belt stands out past it, as it should.</summary>
        const double OverAside = 0.8;
        const double OverBeside = 2;
        /// <summary>
        /// How far into a solid (metres) cloth over known skin may be. Without that much between them, the solid and the skin push
        /// by turns and slow cloth trembles.
        /// </summary>
        const double SolidSpare = 0.008;
        /// <summary>freedomPull: per second, at freedom ½.</summary>
        const double PullRate = 6;
        const double FreedomHeld = 0.02;

        /// <summary>Where each handle is (scene space, three numbers each).</summary>
        public readonly float[] At;
        /// <summary>How each handle has turned from where the body carries it: a quaternion each (x, y, z, w).</summary>
        public readonly float[] Turn;
        /// <summary>1 for each handle a hand pressed in the last step.</summary>
        public readonly byte[] Pressed;

        readonly ClothRig _rig;
        readonly ClothFeel _feel;
        readonly IReadOnlyList<ClothSolid> _shapes;
        readonly float[] _freedom;
        readonly float[] _directions = ClothSolids.Directions;
        readonly int _count;
        readonly double _metre;
        readonly double _unit;
        readonly float[] _prev, _speed, _baseBefore, _baseNow, _baseStepBefore, _moved;
        readonly byte[] _touched;
        readonly byte[] _held;
        bool _started;

        readonly int _edgeCount;
        readonly float[] _edgeRest;
        readonly int[] _bends;
        readonly float[] _bendRest;
        readonly int[] _neighbourStart, _neighbourList;
        readonly double _stretchAlpha, _bendAlpha, _drag, _grip, _fall;

        readonly int _solidCount;
        readonly float[] _solidsBefore, _solidsStep, _solidsStepBefore, _madeOutside, _solidScene;
        double _scale;

        readonly ClothUnderArms _arms;
        readonly int _probes;
        readonly float[] _armsBefore, _armsStep;
        readonly int[] _underArms;

        /// <summary>The cloth over one surface: how near each handle may come, the skin under it, and how much it is under it, not beside it (0 to 1; negative before the first look).</summary>
        sealed class Hug
        {
            public ClothTies Ties;
            public float[] Least, Planes, Over;
        }

        readonly List<Hug> _hugs = new List<Hug>();
        readonly byte[] _ofSkin;
        /// <summary>1 for a handle some skin is known under: it may be a little inside the solids that stand for that skin.</summary>
        readonly byte[] _onSkin;
        readonly float[] _old = new float[ClothSkin.Plane];

        /// <param name="arms">The arms (<see cref="ClothArms"/>), for a garment they are kept out of; null for none.</param>
        /// <param name="surfaces">The skin it stays on the outside of; null for the solids alone.</param>
        public ClothXpbd(ClothRig rig, ClothFeel feel, IReadOnlyList<ClothSolid> shapes, double unit, float[] freedom = null, ClothUnderArms arms = null, ClothSurfaces surfaces = null)
        {
            _rig = rig;
            _feel = feel;
            _shapes = shapes;
            _freedom = freedom;
            _count = rig.Count;
            _metre = feel.Metre;
            _unit = unit;
            At = new float[_count * 3];
            Turn = new float[_count * 4];
            for (var n = 0; n < _count; n++) Turn[n * 4 + 3] = 1;
            _prev = new float[_count * 3];
            _speed = new float[_count * 3];
            _baseBefore = new float[_count * 3];
            _baseNow = new float[_count * 3];
            _baseStepBefore = new float[_count * 3];
            _touched = new byte[_count];
            Pressed = new byte[_count];
            _moved = new float[_count];
            _held = rig.Held;

            /* THE NET: neighbours (stretch), pairs two apart (bend), and each handle's neighbours for its turn. */
            _edgeCount = rig.Edges.Length / 2;
            _edgeRest = new float[_edgeCount];
            var linked = new List<int>[_count];
            for (var n = 0; n < _count; n++) linked[n] = new List<int>();
            for (var e = 0; e < _edgeCount; e++)
            {
                int a = rig.Edges[e * 2], b = rig.Edges[e * 2 + 1];
                _edgeRest[e] = (float)RestOf(a, b);
                linked[a].Add(b);
                linked[b].Add(a);
            }
            var near = new HashSet<long>();
            for (var e = 0; e < _edgeCount; e++)
                near.Add((long)Math.Min(rig.Edges[e * 2], rig.Edges[e * 2 + 1]) * _count + Math.Max(rig.Edges[e * 2], rig.Edges[e * 2 + 1]));
            var bendPairs = new List<int>();
            var seen = new HashSet<long>();
            for (var b = 0; b < _count; b++)
            {
                var around = linked[b];
                for (var i = 0; i < around.Count; i++)
                for (var j = i + 1; j < around.Count; j++)
                {
                    var a = Math.Min(around[i], around[j]);
                    var c = Math.Max(around[i], around[j]);
                    var key = (long)a * _count + c;
                    if (near.Contains(key) || seen.Contains(key)) continue;
                    seen.Add(key);
                    bendPairs.Add(a);
                    bendPairs.Add(c);
                }
            }
            _bends = bendPairs.ToArray();
            _bendRest = new float[_bends.Length / 2];
            for (var k = 0; k < _bendRest.Length; k++) _bendRest[k] = (float)RestOf(_bends[k * 2], _bends[k * 2 + 1]);
            _neighbourStart = new int[_count + 1];
            for (var n = 0; n < _count; n++) _neighbourStart[n + 1] = _neighbourStart[n] + linked[n].Count;
            _neighbourList = new int[_neighbourStart[_count]];
            for (int n = 0, k = 0; n < _count; n++)
                foreach (var m in linked[n]) _neighbourList[k++] = m;

            _stretchAlpha = StretchSoft + (StretchStiff - StretchSoft) * Clamp01(feel.Stiffness);
            _bendAlpha = BendSoft + (BendStiff - BendSoft) * Clamp01(feel.Bending);
            _drag = DragLeast + (DragMost - DragLeast) * Clamp01(feel.Damping);
            _grip = Grip * Clamp01(feel.Friction);
            _fall = (double)feel.G * feel.Gravity * _metre;

            _solidCount = shapes.Count;
            _solidsBefore = new float[_solidCount * 16];
            _solidsStep = new float[_solidCount * 16];
            _solidsStepBefore = new float[_solidCount * 16];
            _madeOutside = new float[_solidCount * _count];
            for (var i = 0; i < _madeOutside.Length; i++) _madeOutside[i] = float.PositiveInfinity;
            _solidScene = new float[_solidCount * 4];
            _scale = unit;

            _arms = arms;
            _probes = arms != null ? arms.Count : 0;
            _armsBefore = new float[_probes * ClothArms.Probe];
            _armsStep = new float[_probes * ClothArms.Probe];
            var under = new List<int>();
            if (arms != null)
                for (var n = 0; n < _count; n++)
                    if (arms.Under[n] == 1 && _held[n] == 0) under.Add(n);
            _underArms = under.ToArray();

            /* THE SKIN. */
            _onSkin = new byte[_count];
            _ofSkin = new byte[_solidCount];
            if (surfaces == null || surfaces.Ties.Count == 0) return;
            Array.Copy(surfaces.Solids, _ofSkin, _solidCount);
            foreach (var ties in surfaces.Ties)
            {
                var hug = new Hug { Ties = ties, Least = new float[_count * ClothTies.Each], Planes = new float[_count * ClothTies.Each * ClothSkin.Plane], Over = new float[_count * ClothTies.Each] };
                var most = SkinClear * _metre / unit;
                var few = SkinLeast * _metre / unit;
                for (var o = 0; o < hug.Least.Length; o++)
                {
                    hug.Least[o] = (float)Math.Max(few - ties.Rise[o], Math.Min(most, ties.Off[o]));
                    hug.Over[o] = -1;
                }
                _hugs.Add(hug);
            }
            var skin = _hugs[_hugs.Count - 1].Ties;
            for (var n = 0; n < _count; n++)
                if (skin.Made[n * ClothTies.Each] >= 0) _onSkin[n] = 1;
        }

        /// <summary>How many handles move (not held).</summary>
        public int FreeCount
        {
            get
            {
                var free = 0;
                for (var n = 0; n < _count; n++)
                    if (_held[n] == 0) free++;
                return free;
            }
        }

        double RestOf(int a, int b)
        {
            var r = _rig.Rest;
            var dx = (double)r[a * 3] - r[b * 3];
            var dy = (double)r[a * 3 + 1] - r[b * 3 + 1];
            var dz = (double)r[a * 3 + 2] - r[b * 3 + 2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        double OutsideOf(ClothSolid solid, double x, double y, double z, out int which)
        {
            var reach = solid.reach;
            var most = double.NegativeInfinity;
            which = 0;
            for (var s = 0; s < reach.Length; s++)
            {
                var value = x * _directions[s * 3] + y * _directions[s * 3 + 1] + z * _directions[s * 3 + 2] - reach[s];
                if (value > most)
                {
                    most = value;
                    which = s;
                }
            }
            return most;
        }

        /// <summary>The face by which the path from a to b (the solid's own space) came into it, standing <paramref name="least"/> off it; -1 when it did not.</summary>
        int EntryFace(ClothSolid solid, double ax, double ay, double az, double bx, double by, double bz, double least, bool through)
        {
            var reach = solid.reach;
            var enter = double.NegativeInfinity;
            var leave = double.PositiveInfinity;
            var inFace = -1;
            var outFace = -1;
            for (var f = 0; f < reach.Length; f++)
            {
                double fx = _directions[f * 3], fy = _directions[f * 3 + 1], fz = _directions[f * 3 + 2];
                var va = ax * fx + ay * fy + az * fz - reach[f] - least;
                var vb = bx * fx + by * fy + bz * fz - reach[f] - least;
                if (va >= 0)
                {
                    if (vb >= 0) return -1;
                    var t = va / (va - vb);
                    if (t > enter)
                    {
                        enter = t;
                        inFace = f;
                    }
                }
                else if (vb >= 0)
                {
                    var t = va / (va - vb);
                    if (t < leave)
                    {
                        leave = t;
                        outFace = f;
                    }
                }
            }
            if (inFace < 0 || enter > leave) return -1;
            if (through)
            {
                if (outFace < 0) return -1;
                int i = inFace * 3, o = outFace * 3;
                if (_directions[i] * _directions[o] + _directions[i + 1] * _directions[o + 1] + _directions[i + 2] * _directions[o + 2] >= 0) return -1;
            }
            return inFace;
        }

        double ScaleNow(float[] baseNow)
        {
            double made = 0, now = 0;
            for (var e = 0; e < _edgeCount; e += 4)
            {
                int a = _rig.Edges[e * 2] * 3, b = _rig.Edges[e * 2 + 1] * 3;
                made += _edgeRest[e];
                now += Math.Sqrt(Sq((double)baseNow[a] - baseNow[b]) + Sq((double)baseNow[a + 1] - baseNow[b + 1]) + Sq((double)baseNow[a + 2] - baseNow[b + 2]));
            }
            return made > 1e-12 ? now / made : _unit;
        }

        /// <summary><paramref name="first"/>: the first time in a small step, or at a reset. Handles over known skin are asked only then: the skin has the say from there.</summary>
        void PushOutOfSolids(float[] solids, float[] before, double ground, bool first)
        {
            var at = At;
            if (before != null)
            {
                for (var n = 0; n < _count; n++)
                {
                    var i = n * 3;
                    _moved[n] = (float)Math.Sqrt(Sq((double)at[i] - _prev[i]) + Sq((double)at[i + 1] - _prev[i + 1]) + Sq((double)at[i + 2] - _prev[i + 2]));
                }
            }
            for (var c = 0; c < _solidCount; c++)
            {
                var m = c * 16;
                var s = ScaleOf(solids, m);
                if (!(s > 1e-12)) continue;
                var sb = before != null ? ScaleOf(before, m) : 0;
                var from = before ?? solids;
                var came = before != null && sb > 1e-12;
                var invBefore = came ? 1 / (sb * sb) : 0;
                var shape = _shapes[c];
                double cx = shape.centreX, cy = shape.centreY, cz = shape.centreZ;
                _solidScene[c * 4] = (float)(solids[m] * cx + solids[m + 4] * cy + solids[m + 8] * cz + solids[m + 12]);
                _solidScene[c * 4 + 1] = (float)(solids[m + 1] * cx + solids[m + 5] * cy + solids[m + 9] * cz + solids[m + 13]);
                _solidScene[c * 4 + 2] = (float)(solids[m + 2] * cx + solids[m + 6] * cy + solids[m + 10] * cz + solids[m + 14]);
                var clear = Clear * _metre / s;
                var ball = (shape.radius + clear) * s;
                var inv = 1 / (s * s);
                var ofArm = _arms != null && _arms.Solids[c] == 1;
                var ofSkin = _ofSkin[c] == 1;
                var spare = SolidSpare * _metre / s;
                for (var n = 0; n < _count; n++)
                {
                    if (_held[n] != 0 || (ofArm && _arms.Under[n] != 0)) continue;
                    var spared = ofSkin && _onSkin[n] == 1;
                    if (spared && !first) continue;
                    double px = at[n * 3], py = at[n * 3 + 1], pz = at[n * 3 + 2];
                    var dx = px - _solidScene[c * 4];
                    var dy = py - _solidScene[c * 4 + 1];
                    var dz = pz - _solidScene[c * 4 + 2];
                    var far = dx * dx + dy * dy + dz * dz;
                    if (far > ball * ball)
                    {
                        // Not near it now; but a handle that went clean past it this step was near it on the way.
                        if (!came || far > Sq(ball + _moved[n])) continue;
                        var ex = px - _prev[n * 3];
                        var ey = py - _prev[n * 3 + 1];
                        var ez = pz - _prev[n * 3 + 2];
                        var length = ex * ex + ey * ey + ez * ez;
                        if (length < 1e-12) continue;
                        var t = Math.Min(1, Math.Max(0, -(dx * ex + dy * ey + dz * ez) / length + 1));
                        var qx = dx - ex * (1 - t);
                        var qy = dy - ey * (1 - t);
                        var qz = dz - ez * (1 - t);
                        if (qx * qx + qy * qy + qz * qz > ball * ball) continue;
                    }
                    // Into the solid's own space: its matrix is a turn and one scale.
                    var ox = px - solids[m + 12];
                    var oy = py - solids[m + 13];
                    var oz = pz - solids[m + 14];
                    var lx = (solids[m] * ox + solids[m + 1] * oy + solids[m + 2] * oz) * inv;
                    var ly = (solids[m + 4] * ox + solids[m + 5] * oy + solids[m + 6] * oz) * inv;
                    var lz = (solids[m + 8] * ox + solids[m + 9] * oy + solids[m + 10] * oz) * inv;
                    var value = OutsideOf(shape, lx, ly, lz, out var nearestSide);
                    // A handle made inside the solid may stay as deep as it was made.
                    var least = Math.Min(clear, _madeOutside[c * _count + n] - clear) - (spared ? spare : 0);
                    var face = -1;
                    if (came)
                    {
                        var rx = (double)_prev[n * 3] - from[m + 12];
                        var ry = (double)_prev[n * 3 + 1] - from[m + 13];
                        var rz = (double)_prev[n * 3 + 2] - from[m + 14];
                        face = EntryFace(
                            shape,
                            (from[m] * rx + from[m + 1] * ry + from[m + 2] * rz) * invBefore,
                            (from[m + 4] * rx + from[m + 5] * ry + from[m + 6] * rz) * invBefore,
                            (from[m + 8] * rx + from[m + 9] * ry + from[m + 10] * rz) * invBefore,
                            lx, ly, lz, least, value >= least);
                    }
                    if (face < 0)
                    {
                        if (value >= least) continue;
                        face = nearestSide;
                    }
                    var d = face * 3;
                    var push = least - (lx * _directions[d] + ly * _directions[d + 1] + lz * _directions[d + 2] - shape.reach[face]);
                    if (!(push > 0)) continue;
                    var wx = _directions[d] * push;
                    var wy = _directions[d + 1] * push;
                    var wz = _directions[d + 2] * push;
                    at[n * 3] = (float)(at[n * 3] + (solids[m] * wx + solids[m + 4] * wy + solids[m + 8] * wz));
                    at[n * 3 + 1] = (float)(at[n * 3 + 1] + (solids[m + 1] * wx + solids[m + 5] * wy + solids[m + 9] * wz));
                    at[n * 3 + 2] = (float)(at[n * 3 + 2] + (solids[m + 2] * wx + solids[m + 6] * wy + solids[m + 10] * wz));
                    _touched[n] = 1;
                }
            }
            if (!double.IsNegativeInfinity(ground) && !double.IsNaN(ground))
            {
                var floor = ground + Clear * _metre;
                for (var n = 0; n < _count; n++)
                {
                    if (_held[n] == 0 && at[n * 3 + 1] < floor)
                    {
                        at[n * 3 + 1] = (float)floor;
                        _touched[n] = 1;
                    }
                }
            }
        }

        /// <summary>
        /// THE ARMS: cloth near a probe is no further out of the body than the probe's inner side. The bound is a bowl round the
        /// way out — lowest at the probe, rising as the square of how far to the side — so it takes hold of nothing suddenly,
        /// and it is as wide as the handles are apart. No handle is moved more than <paramref name="push"/>.
        /// </summary>
        void KeepUnderArms(double push)
        {
            var at = At;
            var wide = _rig.Spacing * _scale;
            var beyond = ArmBeyond * _metre;
            var depth = _rig.Depth != null && _rig.Depth.Length == _count ? _rig.Depth : null;
            for (var c = 0; c < _probes; c++)
            {
                var o = c * ClothArms.Probe;
                double px = _armsStep[o], py = _armsStep[o + 1], pz = _armsStep[o + 2];
                double dx = _armsStep[o + 3], dy = _armsStep[o + 4], dz = _armsStep[o + 5];
                var least = _armsStep[o + 6] + Clear * _metre;
                for (var u = 0; u < _underArms.Length; u++)
                {
                    var i = _underArms[u] * 3;
                    var vx = at[i] - px;
                    var vy = at[i + 1] - py;
                    var vz = at[i + 2] - pz;
                    var outward = vx * dx + vy * dy + vz * dz;
                    var thick = least + (depth != null ? depth[_underArms[u]] * _scale : 0);
                    // Under the bowl's lowest point already, or so far out that it is not this arm's to press.
                    if (outward <= -thick || outward > beyond) continue;
                    var aside = vx * vx + vy * vy + vz * vz - outward * outward;
                    var most = aside / (2 * Math.Max(thick, wide)) - thick;
                    if (outward <= most) continue;
                    var back = Math.Min(push, outward - most);
                    at[i] = (float)(at[i] - dx * back);
                    at[i + 1] = (float)(at[i + 1] - dy * back);
                    at[i + 2] = (float)(at[i + 2] - dz * back);
                    _touched[_underArms[u]] = 1;
                    Pressed[_underArms[u]] = 1;
                }
            }
        }

        /// <summary>
        /// THE SKIN under every handle (<see cref="ClothSkin"/>), <paramref name="t"/> of the way through the frame, as a plane that
        /// moves with it: looked up once or twice a frame, and in the small steps between only the plane is asked.
        /// <paramref name="since"/>: how much of a frame ago it was last looked for; negative: never. What is found is met half way
        /// from what was known: a handle at the edge between two folds would be over one and the other by turns, and tremble.
        /// </summary>
        void FindSkin(double t, int most, double since)
        {
            var at = At;
            var old = _old;
            for (var g = 0; g < _hugs.Count; g++)
            {
                var ties = _hugs[g].Ties;
                var least = _hugs[g].Least;
                var planes = _hugs[g].Planes;
                var over = _hugs[g].Over;
                var isSkin = g == _hugs.Count - 1;
                var wide = ties.Skin.Spacing * _scale;
                var all = isSkin ? SkinAside : OverAside;
                var none = isSkin ? SkinBeside : OverBeside;
                for (var o = 0; o < over.Length; o++)
                {
                    if (ties.Now[o] < 0) continue;
                    var p = o * ClothSkin.Plane;
                    var i = o / ClothTies.Each * 3;
                    double x = at[i], y = at[i + 1], z = at[i + 2];
                    var known = since >= 0 && over[o] >= 0;
                    if (known)
                    {
                        for (var c = 0; c < 6; c++) old[c] = (float)(planes[p + c] + planes[p + c + 6] * since);
                    }
                    ties.Now[o] = ties.Skin.Under(ties.Now[o], ties.Limb[o], least[o] * _scale, _scale, x, y, z, t, most, planes, p);
                    var dx = x - planes[p];
                    var dy = y - planes[p + 1];
                    var dz = z - planes[p + 2];
                    double nx = planes[p + 3], ny = planes[p + 4], nz = planes[p + 5];
                    var high = dx * nx + dy * ny + dz * nz;
                    var aside = Math.Sqrt(Math.Max(0, dx * dx + dy * dy + dz * dz - high * high)) / wide;
                    var share = Math.Min(1, Math.Max(0, (none - aside) / (none - all)));
                    over[o] = (float)(known ? (over[o] + share) / 2 : share);
                    high -= planes[p + 12];
                    if (known)
                    {
                        var size = Math.Sqrt((double)old[3] * old[3] + (double)old[4] * old[4] + (double)old[5] * old[5]);
                        if (size == 0) size = 1;
                        var ox = old[3] / size;
                        var oy = old[4] / size;
                        var oz = old[5] / size;
                        var was = (x - old[0]) * ox + (y - old[1]) * oy + (z - old[2]) * oz;
                        if (nx * ox + ny * oy + nz * oz > 0.5 && Math.Abs(was - high) < SkinPush * _metre)
                        {
                            nx += ox;
                            ny += oy;
                            nz += oz;
                            var both = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                            nx /= both;
                            ny /= both;
                            nz /= both;
                            high = (high + was) / 2;
                        }
                    }
                    // The plane by that way out and that height, as it was at the start of the frame.
                    planes[p] = (float)(x - nx * high - planes[p + 6] * t);
                    planes[p + 1] = (float)(y - ny * high - planes[p + 7] * t);
                    planes[p + 2] = (float)(z - nz * high - planes[p + 8] * t);
                    planes[p + 3] = (float)(nx - planes[p + 9] * t);
                    planes[p + 4] = (float)(ny - planes[p + 10] * t);
                    planes[p + 5] = (float)(nz - planes[p + 11] * t);
                }
            }
        }

        /// <summary>
        /// Puts every handle that is under its skin back outside it, <paramref name="t"/> of the way through the frame,
        /// <paramref name="part"/> of which is this small step. The skin stops what comes at it and carries what it runs into, and
        /// no more: a push that gave the cloth speed of its own would have it trembling over skin it should lie on.
        /// </summary>
        void KeepOffSkin(double t, double part, double most)
        {
            var at = At;
            for (var g = 0; g < _hugs.Count; g++)
            {
                var least = _hugs[g].Least;
                var planes = _hugs[g].Planes;
                var over = _hugs[g].Over;
                for (var o = 0; o < over.Length; o++)
                {
                    var n = o / ClothTies.Each;
                    if (over[o] <= 0 || _held[n] != 0) continue;
                    var i = n * 3;
                    var p = o * ClothSkin.Plane;
                    var dx = (double)at[i] - planes[p] - planes[p + 6] * t;
                    var dy = (double)at[i + 1] - planes[p + 1] - planes[p + 7] * t;
                    var dz = (double)at[i + 2] - planes[p + 2] - planes[p + 8] * t;
                    var nx = planes[p + 3] + planes[p + 9] * t;
                    var ny = planes[p + 4] + planes[p + 10] * t;
                    var nz = planes[p + 5] + planes[p + 11] * t;
                    var size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    if (size < 1e-6) continue;
                    var need = least[o] * _scale - (dx * nx + dy * ny + dz * nz) / size;
                    if (need <= 0) continue;
                    var push = over[o] * Math.Min(need, most) / size;
                    // How fast it came at the skin over this step, over what the skin did itself.
                    var into = -(((double)at[i] - _prev[i] - planes[p + 6] * part) * nx + ((double)at[i + 1] - _prev[i + 1] - planes[p + 7] * part) * ny + ((double)at[i + 2] - _prev[i + 2] - planes[p + 8] * part) * nz) / (size * size);
                    var quiet = push - Math.Min(push, Math.Max(0, into));
                    at[i] = (float)(at[i] + nx * push);
                    at[i + 1] = (float)(at[i + 1] + ny * push);
                    at[i + 2] = (float)(at[i + 2] + nz * push);
                    _prev[i] = (float)(_prev[i] + nx * quiet);
                    _prev[i + 1] = (float)(_prev[i + 1] + ny * quiet);
                    _prev[i + 2] = (float)(_prev[i + 2] + nz * quiet);
                    _touched[n] = 1;
                }
            }
        }

        void Pair(int a, int b, double rest, double alpha, bool buckle, double h2)
        {
            double wa = _held[a] != 0 ? 0 : 1, wb = _held[b] != 0 ? 0 : 1;
            if (wa + wb == 0) return;
            var at = At;
            int ia = a * 3, ib = b * 3;
            var dx = (double)at[ia] - at[ib];
            var dy = (double)at[ia + 1] - at[ib + 1];
            var dz = (double)at[ia + 2] - at[ib + 2];
            var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length < 1e-12) return;
            var c = length - rest;
            if (buckle && c < 0)
            {
                c = length - rest * Buckle;
                if (c >= 0) return;
            }
            var lambda = -c / (wa + wb + alpha / h2);
            var k = lambda / length;
            at[ia] = (float)(at[ia] + wa * k * dx);
            at[ia + 1] = (float)(at[ia + 1] + wa * k * dy);
            at[ia + 2] = (float)(at[ia + 2] + wa * k * dz);
            at[ib] = (float)(at[ib] - wb * k * dx);
            at[ib + 1] = (float)(at[ib + 1] - wb * k * dy);
            at[ib + 2] = (float)(at[ib + 2] - wb * k * dz);
        }

        /// <summary>One small step, the body moving from <paramref name="fromBase"/> to <paramref name="toBase"/> over it, to <paramref name="t"/> of the frame; <paramref name="part"/> of the frame is this step.</summary>
        void Substep(double h, float[] fromBase, float[] toBase, float[] solidsFrom, float[] solids, double ground, double t, double part)
        {
            var at = At;
            var h2 = h * h;
            var keepBody = Math.Exp(-_drag * h);
            var keepAir = Math.Exp(-Air * h);
            for (var n = 0; n < _count; n++)
            {
                var i = n * 3;
                if (_held[n] != 0)
                {
                    _prev[i] = at[i];
                    _prev[i + 1] = at[i + 1];
                    _prev[i + 2] = at[i + 2];
                    at[i] = toBase[i];
                    at[i + 1] = toBase[i + 1];
                    at[i + 2] = toBase[i + 2];
                    continue;
                }
                var bx = ((double)toBase[i] - fromBase[i]) / h;
                var by = ((double)toBase[i + 1] - fromBase[i + 1]) / h;
                var bz = ((double)toBase[i + 2] - fromBase[i + 2]) / h;
                var vx = (bx + (_speed[i] - bx) * keepBody) * keepAir;
                var vy = (by + (_speed[i + 1] - by) * keepBody) * keepAir - _fall * h;
                var vz = (bz + (_speed[i + 2] - bz) * keepBody) * keepAir;
                _prev[i] = at[i];
                _prev[i + 1] = at[i + 1];
                _prev[i + 2] = at[i + 2];
                at[i] = (float)(at[i] + vx * h);
                at[i + 1] = (float)(at[i + 1] + vy * h);
                at[i + 2] = (float)(at[i + 2] + vz * h);
            }

            // SOLIDS first too: the cloth's own limits then work from outside the body.
            PushOutOfSolids(solids, solidsFrom, ground, true);
            KeepOffSkin(t, part, SkinPush * _metre);

            for (var e = 0; e < _edgeCount; e++) Pair(_rig.Edges[e * 2], _rig.Edges[e * 2 + 1], _edgeRest[e] * _scale, _stretchAlpha, true, h2);
            for (var k = 0; k < _bendRest.Length; k++) Pair(_bends[k * 2], _bends[k * 2 + 1], _bendRest[k] * _scale, _bendAlpha, false, h2);

            // TETHER to the handle that holds it, and ANCHOR near where the bones carry it.
            var cap = _feel.MaxDistance > 0 ? _feel.MaxDistance : double.PositiveInfinity;
            for (var n = 0; n < _count; n++)
            {
                if (_held[n] != 0) continue;
                var i = n * 3;
                var along = _rig.Along[n] * _scale;
                var anchor = _rig.Anchor[n];
                var finite = !double.IsInfinity(along) && !double.IsNaN(along);
                if (anchor >= 0 && finite)
                {
                    var j = anchor * 3;
                    ClampWithin(at, i, at[j], at[j + 1], at[j + 2], along * Tether);
                }
                if (_freedom != null && _freedom[n] < 1)
                {
                    var pull = FreedomPull(_freedom[n], h);
                    at[i] = (float)(at[i] + (toBase[i] - (double)at[i]) * pull);
                    at[i + 1] = (float)(at[i + 1] + (toBase[i + 1] - (double)at[i + 1]) * pull);
                    at[i + 2] = (float)(at[i + 2] + (toBase[i + 2] - (double)at[i + 2]) * pull);
                }
                var reach = Math.Min(cap, finite ? along * Free : cap) * (_freedom != null ? _freedom[n] : 1);
                if (!double.IsInfinity(reach) && !double.IsNaN(reach)) ClampWithin(at, i, toBase[i], toBase[i + 1], toBase[i + 2], reach);
            }

            // THE ARMS, then the SOLIDS and the SKIN, then the arms again a little: cloth pressed by a hand stops at the skin.
            Array.Clear(_touched, 0, _touched.Length);
            if (_probes > 0) KeepUnderArms(ArmPush * _metre);
            PushOutOfSolids(solids, solidsFrom, ground, false);
            KeepOffSkin(t, part, SkinPush * _metre);
            if (_probes > 0) KeepUnderArms(ArmGive * _metre);

            for (var n = 0; n < _count; n++)
            {
                var i = n * 3;
                _speed[i] = (float)(((double)at[i] - _prev[i]) / h);
                _speed[i + 1] = (float)(((double)at[i + 1] - _prev[i + 1]) / h);
                _speed[i + 2] = (float)(((double)at[i + 2] - _prev[i + 2]) / h);
                if (_touched[n] != 0 && _grip > 0)
                {
                    var bx = ((double)toBase[i] - fromBase[i]) / h;
                    var by = ((double)toBase[i + 1] - fromBase[i + 1]) / h;
                    var bz = ((double)toBase[i + 2] - fromBase[i + 2]) / h;
                    _speed[i] = (float)(bx + (_speed[i] - bx) * (1 - _grip));
                    _speed[i + 1] = (float)(by + (_speed[i + 1] - by) * (1 - _grip));
                    _speed[i + 2] = (float)(bz + (_speed[i + 2] - bz) * (1 - _grip));
                }
            }
        }

        /// <summary>Each handle's turn from where the bones carry it: the rotation that best takes its neighbours there to where they are.</summary>
        void TurnAll(float[] baseNow)
        {
            var at = At;
            var turn = Turn;
            for (var n = 0; n < _count; n++)
            {
                var q = n * 4;
                if (_held[n] != 0)
                {
                    turn[q] = 0;
                    turn[q + 1] = 0;
                    turn[q + 2] = 0;
                    turn[q + 3] = 1;
                    continue;
                }
                double a00 = 0, a01 = 0, a02 = 0, a10 = 0, a11 = 0, a12 = 0, a20 = 0, a21 = 0, a22 = 0;
                var i = n * 3;
                for (var k = _neighbourStart[n]; k < _neighbourStart[n + 1]; k++)
                {
                    var j = _neighbourList[k] * 3;
                    var cx = (double)at[j] - at[i];
                    var cy = (double)at[j + 1] - at[i + 1];
                    var cz = (double)at[j + 2] - at[i + 2];
                    var bx = (double)baseNow[j] - baseNow[i];
                    var by = (double)baseNow[j + 1] - baseNow[i + 1];
                    var bz = (double)baseNow[j + 2] - baseNow[i + 2];
                    a00 += cx * bx;
                    a01 += cx * by;
                    a02 += cx * bz;
                    a10 += cy * bx;
                    a11 += cy * by;
                    a12 += cy * bz;
                    a20 += cz * bx;
                    a21 += cz * by;
                    a22 += cz * bz;
                }
                double x = turn[q], y = turn[q + 1], z = turn[q + 2], w = turn[q + 3];
                for (var pass = 0; pass < TurnPasses; pass++)
                {
                    var r00 = 1 - 2 * (y * y + z * z);
                    var r10 = 2 * (x * y + w * z);
                    var r20 = 2 * (x * z - w * y);
                    var r01 = 2 * (x * y - w * z);
                    var r11 = 1 - 2 * (x * x + z * z);
                    var r21 = 2 * (y * z + w * x);
                    var r02 = 2 * (x * z + w * y);
                    var r12 = 2 * (y * z - w * x);
                    var r22 = 1 - 2 * (x * x + y * y);
                    var ox = r10 * a20 - r20 * a10 + (r11 * a21 - r21 * a11) + (r12 * a22 - r22 * a12);
                    var oy = r20 * a00 - r00 * a20 + (r21 * a01 - r01 * a21) + (r22 * a02 - r02 * a22);
                    var oz = r00 * a10 - r10 * a00 + (r01 * a11 - r11 * a01) + (r02 * a12 - r12 * a02);
                    var dot = Math.Abs(r00 * a00 + r10 * a10 + r20 * a20 + r01 * a01 + r11 * a11 + r21 * a21 + r02 * a02 + r12 * a12 + r22 * a22);
                    var wx = ox / (dot + 1e-20);
                    var wy = oy / (dot + 1e-20);
                    var wz = oz / (dot + 1e-20);
                    var angle = Math.Sqrt(wx * wx + wy * wy + wz * wz);
                    if (angle < 1e-7) break;
                    var half = Math.Min(angle, Math.PI / 2) / 2;
                    var s = Math.Sin(half) / angle;
                    var dx = wx * s;
                    var dy = wy * s;
                    var dz = wz * s;
                    var dw = Math.Cos(half);
                    var nx = dw * x + dx * w + dy * z - dz * y;
                    var ny = dw * y + dy * w + dz * x - dx * z;
                    var nz = dw * z + dz * w + dx * y - dy * x;
                    var nw = dw * w - dx * x - dy * y - dz * z;
                    var size = Math.Sqrt(nx * nx + ny * ny + nz * nz + nw * nw);
                    if (size == 0) size = 1;
                    x = nx / size;
                    y = ny / size;
                    z = nz / size;
                    w = nw / size;
                }
                turn[q] = (float)x;
                turn[q + 1] = (float)y;
                turn[q + 2] = (float)z;
                turn[q + 3] = (float)w;
            }
        }

        /// <summary>Puts the cloth on the body, hanging and still. <paramref name="ground"/>: −∞ for none; <paramref name="armsNow"/>: as <see cref="Advance"/>.</summary>
        public void Reset(float[] baseNow, float[] solids, double ground, float[] armsNow = null)
        {
            _scale = ScaleNow(baseNow);
            Array.Copy(baseNow, At, _count * 3);
            Array.Copy(baseNow, _prev, _count * 3);
            Array.Clear(_speed, 0, _speed.Length);
            Array.Copy(baseNow, _baseBefore, _count * 3);
            Array.Copy(solids, _solidsBefore, _solidCount * 16);
            for (var n = 0; n < _count; n++)
            {
                Turn[n * 4] = 0;
                Turn[n * 4 + 1] = 0;
                Turn[n * 4 + 2] = 0;
                Turn[n * 4 + 3] = 1;
            }
            Array.Clear(Pressed, 0, _count);
            var withArms = armsNow != null && _probes > 0;
            if (withArms)
            {
                Array.Copy(armsNow, _armsBefore, _armsBefore.Length);
                Array.Copy(armsNow, _armsStep, _armsStep.Length);
                KeepUnderArms(double.PositiveInfinity);
            }
            PushOutOfSolids(solids, null, ground, true);
            // Over the skin it was made over, wherever that is in this pose.
            foreach (var hug in _hugs) Array.Copy(hug.Ties.Made, hug.Ties.Now, hug.Ties.Made.Length);
            for (var pass = 0; pass < 3 && _hugs.Count > 0; pass++)
            {
                FindSkin(1, 24, -1);
                KeepOffSkin(1, 0, double.PositiveInfinity);
            }
            if (withArms) KeepUnderArms(ArmGive * _metre);
            // Where it is put is where it starts: no speed from being put there.
            if (_hugs.Count > 0 || withArms) Array.Copy(At, _prev, _count * 3);
            _started = true;
        }

        /// <summary>
        /// Advances the cloth <paramref name="dt"/> seconds to a new pose. <paramref name="baseNow"/>: where the bones carry each
        /// handle now; <paramref name="solids"/>: each solid's own-space-to-scene matrix now (16 numbers each, column-major);
        /// <paramref name="ground"/>: how high the ground is (−∞ for none); <paramref name="armsNow"/>: the arms' probes now
        /// (<see cref="ClothArms.Read"/>), null where the cloth was made without them. The surfaces it is tied to are posed before it.
        /// </summary>
        public void Advance(double dt, float[] baseNow, float[] solids, double ground, float[] armsNow = null)
        {
            if (!_started)
            {
                Reset(baseNow, solids, ground, armsNow);
                return;
            }
            if (!(dt > 0)) return;
            double jumped = 0;
            for (var i = 0; i < _count * 3; i += 3)
                jumped = Math.Max(jumped, Sq((double)baseNow[i] - _baseBefore[i]) + Sq((double)baseNow[i + 1] - _baseBefore[i + 1]) + Sq((double)baseNow[i + 2] - _baseBefore[i + 2]));
            if (Math.Sqrt(jumped) > Jump * _metre)
            {
                Reset(baseNow, solids, ground, armsNow);
                return;
            }
            _scale = ScaleNow(baseNow);
            var span = Math.Min(dt, LongestFrame);
            var steps = Math.Min(StepsMost, Math.Max(1, (int)Math.Ceiling(span / Step - 1e-6)));
            var h = span / steps;
            Array.Clear(Pressed, 0, _count);
            foreach (var hug in _hugs) hug.Ties.Seek(At, baseNow, _baseBefore, _scale);
            for (var k = 1; k <= steps; k++)
            {
                var t = (double)k / steps;
                Array.Copy(_baseNow, _baseStepBefore, _count * 3);
                for (var i = 0; i < _count * 3; i++) _baseNow[i] = (float)(_baseBefore[i] + (baseNow[i] - (double)_baseBefore[i]) * t);
                if (k == 1) Array.Copy(_baseBefore, _baseStepBefore, _count * 3);
                Array.Copy(k == 1 ? _solidsBefore : _solidsStep, _solidsStepBefore, _solidCount * 16);
                for (var i = 0; i < _solidCount * 16; i++) _solidsStep[i] = (float)(_solidsBefore[i] + (solids[i] - (double)_solidsBefore[i]) * t);
                if (armsNow != null)
                    for (var i = 0; i < _armsStep.Length; i++) _armsStep[i] = (float)(_armsBefore[i] + (armsNow[i] - (double)_armsBefore[i]) * t);
                // The skin under each handle: at the start of the frame, and again half way through a long one.
                if (_hugs.Count > 0 && (k == 1 || (steps >= 6 && k == (steps >> 1) + 1))) FindSkin((double)(k - 1) / steps, 8, k == 1 ? 1 : (double)(k - 1) / steps);
                Substep(h, _baseStepBefore, _baseNow, _solidsStepBefore, _solidsStep, ground, t, 1.0 / steps);
            }
            Array.Copy(baseNow, _baseBefore, _count * 3);
            Array.Copy(solids, _solidsBefore, _solidCount * 16);
            if (armsNow != null) Array.Copy(armsNow, _armsBefore, _armsBefore.Length);
            TurnAll(baseNow);
        }

        /// <summary>How far outside each solid each handle was made (<see cref="ZettaClothData.Part.madeOutside"/>), worked out when the cloth was set up.</summary>
        public void SetMadeOutside(float[] made)
        {
            if (made == null || made.Length != _madeOutside.Length) return;
            Array.Copy(made, _madeOutside, made.Length);
        }

        /// <summary>How far outside <paramref name="solid"/> a point of its own space is (negative inside).</summary>
        public static float Outside(ClothSolid solid, float x, float y, float z)
        {
            var directions = ClothSolids.Directions;
            var most = double.NegativeInfinity;
            for (var s = 0; s < solid.reach.Length; s++)
                most = Math.Max(most, (double)x * directions[s * 3] + (double)y * directions[s * 3 + 1] + (double)z * directions[s * 3 + 2] - solid.reach[s]);
            return (float)most;
        }

        /// <summary>Tells the solver where each handle was FITTED against solid <paramref name="solid"/>: the handles in its own space, as the garment was made.</summary>
        public void Fit(int solid, float[] places)
        {
            if (solid < 0 || solid >= _solidCount) return;
            var shape = _shapes[solid];
            for (var n = 0; n < _count; n++) _madeOutside[solid * _count + n] = (float)OutsideOf(shape, places[n * 3], places[n * 3 + 1], places[n * 3 + 2], out _);
        }

        /// <summary>The one scale of the turn-and-scale matrix at <paramref name="m"/> (column-major): the cube root of its volume.</summary>
        public static double ScaleOf(float[] e, int m) =>
            Math.Cbrt(
                Math.Abs(
                    e[m] * ((double)e[m + 5] * e[m + 10] - (double)e[m + 6] * e[m + 9]) -
                    e[m + 4] * ((double)e[m + 1] * e[m + 10] - (double)e[m + 2] * e[m + 9]) +
                    e[m + 8] * ((double)e[m + 1] * e[m + 6] - (double)e[m + 2] * e[m + 5])));

        /// <summary>How hard a partly held point is pulled back to the body over <paramref name="dt"/> (cloth-freedom.ts).</summary>
        public static double FreedomPull(double freedom, double dt)
        {
            if (freedom >= 1) return 0;
            if (freedom <= FreedomHeld) return 1;
            var rate = PullRate * (1 - freedom) / freedom;
            return 1 - Math.Exp(-rate * dt);
        }

        static double Clamp01(double value) => double.IsNaN(value) || double.IsInfinity(value) ? 0 : Math.Min(1, Math.Max(0, value));

        static double Sq(double v) => v * v;

        static void ClampWithin(float[] at, int i, double x, double y, double z, double most)
        {
            var dx = at[i] - x;
            var dy = at[i + 1] - y;
            var dz = at[i + 2] - z;
            var length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length <= most || length < 1e-12) return;
            var k = most / length;
            at[i] = (float)(x + dx * k);
            at[i + 1] = (float)(y + dy * k);
            at[i + 2] = (float)(z + dz * k);
        }
    }
}
