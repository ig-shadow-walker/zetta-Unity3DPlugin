using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// A dressed character's cloth, made once from its outfit config when it is set up in the Editor (GameObject › Zetta 3D ›
    /// Set Up Garment Cloth) and saved beside the model: each cloth garment's handles, the body's solids, and the garment's
    /// mesh skinned to its handles. <see cref="ZettaClothRuntime"/> runs it. Nothing here needs the model's meshes to be readable.
    /// </summary>
    public sealed class ZettaClothData : ScriptableObject
    {
        /// <summary>Metres in one of the model's units (the config's metersPerUnit).</summary>
        public double metersPerUnit = 1;
        /// <summary>Metres per second squared.</summary>
        public double g = 9.81;
        public bool hasGround;
        /// <summary>The ground's height, in the model's units above its root.</summary>
        public double ground;
        public List<Part> parts = new List<Part>();

        [Serializable]
        public sealed class Part
        {
            /// <summary>The garment's name, and its skinned mesh: the path from the model's root to it.</summary>
            public string garment;
            public string mesh;
            /// <summary>The bind poses of that mesh (mesh space to each bone's), kept so the mesh need not be readable.</summary>
            public Matrix4x4[] bindposes;
            /// <summary>The garment's mesh as it is, skinned to its handles (handle n is bone n; its bind pose puts it at its rest).</summary>
            public Mesh drawn;

            public double stiffness, bending, damping, friction, gravity = 1;
            /// <summary>Model units; 0 for no limit.</summary>
            public double maxDistance;

            public int count;
            public float[] rest;
            public int[] bones;
            public float[] shares;
            public byte[] held;
            public int[] edges;
            /// <summary>Unity cannot keep +∞: a handle nothing holds is saved as <see cref="Unreached"/>.</summary>
            public float[] along;
            public int[] anchor;
            /// <summary>Each handle's painted freedom (0–1), or empty when none was painted.</summary>
            public float[] freedom;
            public float spacing;
            /// <summary>How far each handle's own points reach off its patch; empty in a cloth set up before it was kept.</summary>
            public float[] depth;

            /// <summary>
            /// How far outside each solid each handle was made (solid by solid, a handle each, the solid's own units): a
            /// handle made inside one may stay as deep as it was made.
            /// </summary>
            public float[] madeOutside;

            /// <summary>The solids this garment stays out of, smallest first (each one's bone as a path from the model's root).</summary>
            public List<ClothSolid> solids = new List<ClothSolid>();

            public const float Unreached = 1e30f;

            public ClothRig Rig() => new ClothRig
            {
                Count = count,
                Rest = rest,
                Bones = bones,
                Shares = shares,
                Held = held,
                Edges = edges,
                Along = Array.ConvertAll(along, a => a >= Unreached ? float.PositiveInfinity : a),
                Anchor = anchor,
                Spacing = spacing,
                Depth = depth,
            };
        }
    }
}
