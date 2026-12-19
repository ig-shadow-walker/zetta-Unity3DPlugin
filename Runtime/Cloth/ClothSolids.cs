using System;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// A solid the cloth may not pass through, in its own space (a bone's): flat sides facing <see cref="ClothSolids.Directions"/>,
    /// each <see cref="Reach"/> out from the origin — the shape is what is behind all of them — and the ball it is all inside.
    /// A port of zetta3d.ai's <c>lib/outfit/cloth-sim.ts</c>; keep the two the same.
    /// </summary>
    [Serializable]
    public sealed class ClothSolid
    {
        /// <summary>The bone it is the solid of (its name in the model).</summary>
        public string bone;
        public float[] reach;
        public double centreX, centreY, centreZ;
        public double radius;
    }

    public static class ClothSolids
    {
        /// <summary>Flat sides each solid's shape is cut with.</summary>
        public const int Sides = 64;

        static float[] _directions;

        /// <summary>Directions spread evenly over a sphere: the sides a solid's shape is cut with (three numbers each).</summary>
        public static float[] Directions => _directions ??= MakeDirections(Sides);

        public static float[] MakeDirections(int count)
        {
            var output = new float[count * 3];
            var golden = Math.PI * (3 - Math.Sqrt(5));
            for (var i = 0; i < count; i++)
            {
                var y = 1 - 2.0 * (i + 0.5) / count;
                var r = Math.Sqrt(1 - y * y);
                output[i * 3] = (float)(Math.Cos(golden * i) * r);
                output[i * 3 + 1] = (float)y;
                output[i * 3 + 2] = (float)(Math.Sin(golden * i) * r);
            }
            return output;
        }

        /// <summary>A solid from points on its surface (three numbers each, its own space).</summary>
        public static ClothSolid FromPoints(string bone, float[] points, float grow = 0f)
        {
            var directions = Directions;
            var reach = new float[Sides];
            for (var s = 0; s < Sides; s++) reach[s] = float.NegativeInfinity;
            double cx = 0, cy = 0, cz = 0;
            var count = points.Length / 3;
            for (var i = 0; i < count; i++)
            {
                cx += points[i * 3];
                cy += points[i * 3 + 1];
                cz += points[i * 3 + 2];
                for (var s = 0; s < Sides; s++)
                {
                    var value = (double)points[i * 3] * directions[s * 3] + (double)points[i * 3 + 1] * directions[s * 3 + 1] + (double)points[i * 3 + 2] * directions[s * 3 + 2];
                    if (value > reach[s]) reach[s] = (float)value;
                }
            }
            cx /= Math.Max(1, count);
            cy /= Math.Max(1, count);
            cz /= Math.Max(1, count);
            double radius = 0;
            for (var i = 0; i < count; i++) radius = Math.Max(radius, Hypot(points[i * 3] - cx, points[i * 3 + 1] - cy, points[i * 3 + 2] - cz));
            for (var s = 0; s < Sides; s++) reach[s] = (float)(reach[s] + (double)grow);
            return new ClothSolid { bone = bone, reach = reach, centreX = cx, centreY = cy, centreZ = cz, radius = radius + grow };
        }

        /// <summary>A capsule as a solid: what is behind flat sides round its two ends.</summary>
        public static ClothSolid FromCapsule(string bone, float[] start, float[] end, float radius)
        {
            var directions = Directions;
            var reach = new float[Sides];
            for (var s = 0; s < Sides; s++)
            {
                var a = (double)start[0] * directions[s * 3] + (double)start[1] * directions[s * 3 + 1] + (double)start[2] * directions[s * 3 + 2];
                var b = (double)end[0] * directions[s * 3] + (double)end[1] * directions[s * 3 + 1] + (double)end[2] * directions[s * 3 + 2];
                reach[s] = (float)(Math.Max(a, b) + radius);
            }
            return new ClothSolid
            {
                bone = bone,
                reach = reach,
                centreX = ((double)start[0] + end[0]) / 2,
                centreY = ((double)start[1] + end[1]) / 2,
                centreZ = ((double)start[2] + end[2]) / 2,
                radius = Hypot((double)end[0] - start[0], (double)end[1] - start[1], (double)end[2] - start[2]) / 2 + radius,
            };
        }

        /// <summary>A solid grown to hold more points (three numbers each, its own space): what a garment worn under the cloth adds.</summary>
        public static ClothSolid With(ClothSolid solid, float[] points)
        {
            var directions = Directions;
            var reach = (float[])solid.reach.Clone();
            double radius = solid.radius;
            for (var i = 0; i + 2 < points.Length; i += 3)
            {
                for (var s = 0; s < Sides; s++)
                {
                    var value = (double)points[i] * directions[s * 3] + (double)points[i + 1] * directions[s * 3 + 1] + (double)points[i + 2] * directions[s * 3 + 2];
                    if (value > reach[s]) reach[s] = (float)value;
                }
                radius = Math.Max(radius, Hypot(points[i] - solid.centreX, points[i + 1] - solid.centreY, points[i + 2] - solid.centreZ));
            }
            return new ClothSolid { bone = solid.bone, reach = reach, centreX = solid.centreX, centreY = solid.centreY, centreZ = solid.centreZ, radius = radius };
        }

        internal static double Hypot(double x, double y, double z) => Math.Sqrt(x * x + y * y + z * z);
    }
}
