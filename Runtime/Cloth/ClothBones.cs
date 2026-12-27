using System.Collections.Generic;
using UnityEngine;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// A character's bones as <see cref="ClothArms"/> reads them: every transform a mesh of it is skinned to, in the
    /// hierarchy's order (parents before children), each one's name and parent, and where each is now.
    /// </summary>
    public sealed class ClothBones
    {
        /// <summary>Where each bone was at the last <see cref="Read"/>, in the scene (three numbers each).</summary>
        public readonly float[] Places;
        readonly Transform[] _nodes;
        readonly string[] _names;
        readonly int[] _parents;
        readonly Dictionary<Transform, int> _index = new Dictionary<Transform, int>();

        public ClothBones(Transform root)
        {
            var bones = new HashSet<Transform>();
            foreach (var skinned in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                foreach (var bone in skinned.bones)
                    if (bone != null) bones.Add(bone);
            var nodes = new List<Transform>();
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
                if (bones.Contains(node)) nodes.Add(node);
            _nodes = nodes.ToArray();
            Places = new float[_nodes.Length * 3];
            _names = new string[_nodes.Length];
            _parents = new int[_nodes.Length];
            for (var b = 0; b < _nodes.Length; b++) _index[_nodes[b]] = b;
            for (var b = 0; b < _nodes.Length; b++)
            {
                _names[b] = _nodes[b].name;
                _parents[b] = _nodes[b].parent != null ? IndexOf(_nodes[b].parent) : -1;
            }
            Read();
        }

        /// <summary>A bone's number here, or -1.</summary>
        public int IndexOf(Transform bone) => bone != null && _index.TryGetValue(bone, out var at) ? at : -1;

        /// <summary>Reads where every bone is now.</summary>
        public void Read()
        {
            for (var b = 0; b < _nodes.Length; b++)
            {
                if (_nodes[b] == null) continue;
                var p = _nodes[b].position;
                Places[b * 3] = p.x;
                Places[b * 3 + 1] = p.y;
                Places[b * 3 + 2] = p.z;
            }
        }

        /// <summary>
        /// The body's arms, null for a body with none. <paramref name="bones"/> and <paramref name="bindposes"/>: the garment's
        /// skeleton; <paramref name="metre"/>: scene units in a metre. <paramref name="under"/>: the garment's handles that are
        /// kept under them (<see cref="ClothArms.Under"/>), null for a garment worn over them.
        /// </summary>
        public ClothArms Arms(ClothRig rig, Transform[] bones, Matrix4x4[] bindposes, double metre, out byte[] under)
        {
            under = null;
            var boneOf = new int[bones.Length];
            for (var b = 0; b < boneOf.Length; b++) boneOf[b] = IndexOf(bones[b]);
            var arms = ClothArms.Find(_names, _parents, boneOf, Places, metre);
            under = arms?.Under(rig, boneOf, bone =>
            {
                var b = System.Array.IndexOf(boneOf, bone);
                if (b < 0) return null;
                var place = bindposes[b].inverse.GetColumn(3);
                return new double[] { place.x, place.y, place.z };
            });
            return arms;
        }
    }
}
