using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// HANDS STAY OUT OF THE CLOTH — a port of zetta3d.ai's <c>lib/outfit/cloth-arms.ts</c>; keep the two the same.
    ///
    /// An arm is always OUTSIDE a robe, a skirt or a coat's tails: the cloth is between it and the body. As solids, a hand
    /// put cloth out by its nearest side, which was as often over the hand as under it, and fingers went between the handles.
    /// So the arms are a few PROBES — the forearm, the palm, each finger's knuckle and tip — each with the way out of the body
    /// where it is, and <see cref="ClothXpbd"/> keeps cloth near one on the body's side of it. Not a sleeve (what the arm
    /// itself carries), and nothing of a garment worn OVER the arm (a closed cloak): those keep the arm's solids.
    ///
    /// Read off the skeleton when the cloth starts, so characters set up before this have it too. Bones are numbers here:
    /// their names, each one's parent (-1 for none), and their places (three numbers each).
    /// </summary>
    public sealed class ClothArms
    {
        /// <summary>Numbers a probe is each frame: where it is (3), the way out of the body there (3), how thick the arm is there (1).</summary>
        public const int Probe = 7;

        const RegexOptions Loose = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        static readonly Regex HandName = new Regex("hand|wrist", Loose);
        static readonly Regex FingerName = new Regex(@"index|middle|mid\d|ring|pinky|little|thumb|finger", Loose);
        static readonly Regex TwistName = new Regex("twist|roll|share|helper", Loose);
        static readonly Regex HeadName = new Regex("head", Loose);
        static readonly Regex HeadEnd = new Regex("top|end|tip", Loose);
        static readonly Regex FootName = new Regex("foot|ankle", Loose);
        static readonly Regex ToeName = new Regex("toe|ball", Loose);

        // Half as thick as a palm, a finger, a wrist and an elbow are, of an adult's 1.8 m (metres).
        const double Palm = 0.018;
        const double Tip = 0.01;
        const double Wrist = 0.03;
        const double Elbow = 0.042;
        /// <summary>Cloth this much an arm's is its sleeve.</summary>
        const double Sleeve = 0.2;
        /// <summary>A garment lies over an arm when this share of its cloth beside the forearm is on the far side from the body.</summary>
        const double Over = 0.5;

        /// <summary>A place between two bones (or past the first, away from its parent, when To is -1), and how thick the arm is there.</summary>
        struct Place
        {
            public int From, To;
            public double Along, Radius;
        }

        sealed class Arm
        {
            public int Upper, Lower, Hand;
            public bool[] Bones;
            public readonly List<Place> Probes = new List<Place>();
        }

        readonly List<Arm> _arms = new List<Arm>();
        /// <summary>The body's core, that "out" is measured from: pairs of bones (each thigh, each shin, hips to head last).</summary>
        readonly List<(int a, int b)> _core = new List<(int, int)>();
        readonly int[] _parents;

        /// <summary>How many probes there are.</summary>
        public int Count { get; private set; }
        public int ArmCount => _arms.Count;

        ClothArms(int[] parents) => _parents = parents;

        /// <summary>
        /// The arms of a skeleton. <paramref name="order"/>: the bones to look for hands and feet among, in the skeleton's order;
        /// <paramref name="places"/>: where each bone is now; <paramref name="metre"/>: scene units in a metre. Null where no arm
        /// or no core can be read. A bone's children are taken in the order of their numbers.
        /// </summary>
        public static ClothArms Find(IReadOnlyList<string> names, int[] parents, IReadOnlyList<int> order, float[] places, double metre)
        {
            var arms = new ClothArms(parents);
            var children = new List<int>[parents.Length];
            for (var b = 0; b < parents.Length; b++) children[b] = new List<int>();
            for (var b = 0; b < parents.Length; b++)
                if (parents[b] >= 0) children[parents[b]].Add(b);

            // The bone above, past the ones that only spread a twist.
            int Above(int bone)
            {
                var parent = parents[bone];
                while (parent >= 0 && TwistName.IsMatch(names[parent])) parent = parents[parent];
                return parent;
            }
            // The end bones a pattern names, the top-most of each limb only.
            List<int> Ends(Regex pattern, Regex not)
            {
                var found = new List<int>();
                foreach (var bone in order)
                {
                    if (bone < 0 || !pattern.IsMatch(names[bone]) || not.IsMatch(names[bone]) || TwistName.IsMatch(names[bone])) continue;
                    var top = true;
                    for (var up = Above(bone); up >= 0 && top; up = Above(up))
                        if (pattern.IsMatch(names[up]) && !not.IsMatch(names[up])) top = false;
                    if (top && !found.Contains(bone)) found.Add(bone);
                }
                return found;
            }

            foreach (var hand in Ends(HandName, FingerName))
            {
                var lower = Above(hand);
                var upper = lower >= 0 ? Above(lower) : -1;
                if (lower < 0 || upper < 0) continue;
                var arm = new Arm { Upper = upper, Lower = lower, Hand = hand, Bones = new bool[parents.Length] };
                void Mark(int bone)
                {
                    arm.Bones[bone] = true;
                    foreach (var child in children[bone]) Mark(child);
                }
                Mark(upper);
                // As large as the arm is: a child's hand is not an adult's.
                var forearm = Math.Sqrt(
                    Sq((double)places[lower * 3] - places[hand * 3]) + Sq((double)places[lower * 3 + 1] - places[hand * 3 + 1]) + Sq((double)places[lower * 3 + 2] - places[hand * 3 + 2]));
                var size = Math.Min(1.6, Math.Max(0.4, forearm / (0.25 * metre))) * metre;
                void Add(int from, int to, double along, double radius) => arm.Probes.Add(new Place { From = from, To = to, Along = along, Radius = radius * size });
                Add(lower, hand, 0.35, Elbow);
                Add(lower, hand, 0.7, 0.5 * (Elbow + Wrist));
                Add(lower, hand, 1, Wrist);
                // Each finger: the bone it starts at, half way along it, and its end.
                var roots = new List<int>();
                void Gather(int bone)
                {
                    foreach (var child in children[bone])
                    {
                        if (FingerName.IsMatch(names[child])) roots.Add(child);
                        else Gather(child);
                    }
                }
                Gather(hand);
                foreach (var root in roots)
                {
                    var chain = new List<int> { root };
                    for (var at = root; children[at].Count > 0;)
                    {
                        at = children[at][0];
                        chain.Add(at);
                    }
                    Add(hand, root, 0.6, Palm);
                    Add(chain[Math.Min(1, chain.Count - 1)], -1, 0, Tip);
                    // The last joint is a knuckle short of the tip: as far again past it as half the bone before it.
                    Add(chain[chain.Count - 1], -1, 0.6, Tip);
                }
                // A hand with no fingers: the palm runs on past the wrist, a third of the forearm.
                if (roots.Count == 0)
                {
                    Add(hand, -1, 0.17, Palm);
                    Add(hand, -1, 0.34, Palm);
                }
                arms._arms.Add(arm);
                arms.Count += arm.Probes.Count;
            }
            if (arms._arms.Count == 0) return null;

            /* THE CORE: down each leg, and from the bone the legs hang from to the head. */
            var firstThigh = -1;
            foreach (var foot in Ends(FootName, ToeName))
            {
                var shin = Above(foot);
                var thigh = shin >= 0 ? Above(shin) : -1;
                if (shin < 0 || thigh < 0) continue;
                arms._core.Add((thigh, shin));
                arms._core.Add((shin, foot));
                if (firstThigh < 0) firstThigh = thigh;
            }
            var heads = Ends(HeadName, HeadEnd);
            var hips = firstThigh >= 0 ? Above(firstThigh) : -1;
            if (heads.Count > 0 && hips >= 0) arms._core.Add((hips, heads[0]));
            return arms._core.Count == 0 ? null : arms;
        }

        /// <summary>Fills <see cref="Probe"/> numbers a probe, with the bones at <paramref name="places"/>.</summary>
        public void Read(float[] places, double metre, float[] into)
        {
            var o = 0;
            foreach (var arm in _arms)
            {
                foreach (var probe in arm.Probes)
                {
                    int f = probe.From * 3;
                    double px = places[f], py = places[f + 1], pz = places[f + 2];
                    if (probe.To >= 0)
                    {
                        var t = probe.To * 3;
                        px += (places[t] - px) * probe.Along;
                        py += (places[t + 1] - py) * probe.Along;
                        pz += (places[t + 2] - pz) * probe.Along;
                    }
                    else if (probe.Along > 0 && _parents[probe.From] >= 0)
                    {
                        var u = _parents[probe.From] * 3;
                        px += (px - places[u]) * probe.Along;
                        py += (py - places[u + 1]) * probe.Along;
                        pz += (pz - places[u + 2]) * probe.Along;
                    }
                    // OUT: away from the core. Each part of it has a say, the nearest nearly all of it, so the way turns
                    // smoothly as a hand passes from the hip to the thigh.
                    double sx = 0, sy = 0, sz = 0, nx = 0, ny = 0, nz = 0, least = double.PositiveInfinity;
                    foreach (var (a, b) in _core)
                    {
                        double ax = places[a * 3], ay = places[a * 3 + 1], az = places[a * 3 + 2];
                        double lx = places[b * 3] - ax, ly = places[b * 3 + 1] - ay, lz = places[b * 3 + 2] - az;
                        double ox = px - ax, oy = py - ay, oz = pz - az;
                        var t = Math.Min(1, Math.Max(0, (ox * lx + oy * ly + oz * lz) / Math.Max(1e-20, lx * lx + ly * ly + lz * lz)));
                        ox -= lx * t;
                        oy -= ly * t;
                        oz -= lz * t;
                        var far = Math.Sqrt(ox * ox + oy * oy + oz * oz);
                        if (far < 1e-9) continue;
                        if (far < least)
                        {
                            least = far;
                            nx = ox / far;
                            ny = oy / far;
                            nz = oz / far;
                        }
                        var say = 1 / (far * Math.Pow(far / metre + 0.01, 6));
                        sx += ox * say;
                        sy += oy * say;
                        sz += oz * say;
                    }
                    var size = Math.Sqrt(sx * sx + sy * sy + sz * sz);
                    // Between the two legs they cancel out: the nearest alone.
                    if (size > 1e-9 && sx * nx + sy * ny + sz * nz > 0.3 * size)
                    {
                        nx = sx / size;
                        ny = sy / size;
                        nz = sz / size;
                    }
                    into[o] = (float)px;
                    into[o + 1] = (float)py;
                    into[o + 2] = (float)pz;
                    into[o + 3] = (float)nx;
                    into[o + 4] = (float)ny;
                    into[o + 5] = (float)nz;
                    into[o + 6] = (float)probe.Radius;
                    o += Probe;
                }
            }
        }

        /// <summary>
        /// Which handles the arms keep on the body's side of them: 1 for each that is no sleeve's, null for a garment worn over an
        /// arm. <paramref name="boneOf"/>: the garment's bones as numbers here (-1 for none); <paramref name="restOf"/>: where a
        /// bone was as the garment was made, in the space the handles rest in (null for none).
        /// </summary>
        public byte[] Under(ClothRig rig, int[] boneOf, Func<int, double[]> restOf)
        {
            var ofArm = new bool[boneOf.Length];
            for (var b = 0; b < boneOf.Length; b++)
                foreach (var arm in _arms)
                    if (boneOf[b] >= 0 && arm.Bones[boneOf[b]]) ofArm[b] = true;
            var under = new byte[rig.Count];
            var any = false;
            for (var n = 0; n < rig.Count; n++)
            {
                double sleeve = 0;
                for (var k = n * ClothRig.Carried; k < n * ClothRig.Carried + ClothRig.Carried; k++)
                    if (rig.Shares[k] > 0 && rig.Bones[k] < ofArm.Length && ofArm[rig.Bones[k]]) sleeve += rig.Shares[k];
                if (sleeve > Sleeve || rig.Held[n] != 0) continue;
                under[n] = 1;
                any = true;
            }
            if (!any) return null;
            foreach (var arm in _arms)
                if (Covers(rig, under, arm, restOf)) return null;
            return under;
        }

        /// <summary>Whether a garment's cloth (not its sleeves) lies over the lower half of an arm as it was made: a closed cloak.</summary>
        bool Covers(ClothRig rig, byte[] under, Arm arm, Func<int, double[]> restOf)
        {
            var elbow = restOf(arm.Lower);
            var wrist = restOf(arm.Hand);
            var spine = restOf(_core[_core.Count - 1].a);
            if (elbow == null || wrist == null || spine == null || restOf(_core[_core.Count - 1].b) == null) return false;
            double lx = wrist[0] - elbow[0], ly = wrist[1] - elbow[1], lz = wrist[2] - elbow[2];
            var length = Math.Sqrt(lx * lx + ly * ly + lz * lz);
            if (length < 1e-12) return false;
            var sq = length * length;
            int beside = 0, over = 0;
            for (var n = 0; n < rig.Count; n++)
            {
                if (under[n] == 0) continue;
                double x = rig.Rest[n * 3], y = rig.Rest[n * 3 + 1], z = rig.Rest[n * 3 + 2];
                var t = ((x - elbow[0]) * lx + (y - elbow[1]) * ly + (z - elbow[2]) * lz) / sq;
                if (t < 0 || t > 1.2) continue;
                double ox = elbow[0] + lx * t, oy = elbow[1] + ly * t, oz = elbow[2] + lz * t;
                double dx = x - ox, dy = y - oy, dz = z - oz;
                if (Math.Sqrt(dx * dx + dy * dy + dz * dz) > 0.45 * length) continue;
                beside++;
                // Out of the body from the arm there: across the forearm, away from the spine, or above it.
                double wx = ox - spine[0], wy = oy - spine[1], wz = oz - spine[2];
                var along = (wx * lx + wy * ly + wz * lz) / sq;
                wx -= lx * along;
                wy -= ly * along;
                wz -= lz * along;
                if (dx * wx + dy * wy + dz * wz > 0) over++;
            }
            return beside >= 6 && over > Over * beside;
        }

        /// <summary>Whether a bone is one an arm begins at.</summary>
        public bool IsUpperArm(int bone)
        {
            foreach (var arm in _arms)
                if (arm.Upper == bone) return true;
            return false;
        }

        /// <summary>Whether a bone is part of an arm below the elbow: the solids that probes stand in for.</summary>
        public bool IsLowerArm(int bone)
        {
            foreach (var arm in _arms)
            {
                for (var up = bone; up >= 0; up = _parents[up])
                {
                    if (up == arm.Lower) return true;
                    if (up == arm.Upper) break;
                }
            }
            return false;
        }

        static double Sq(double v) => v * v;
    }

    /// <summary>The arms, to a garment's solver: the handles they stay outside of, the solids that are theirs (which those handles then leave alone), and how many probes there are.</summary>
    public sealed class ClothUnderArms
    {
        public byte[] Under;
        public byte[] Solids;
        public int Count;
    }
}
