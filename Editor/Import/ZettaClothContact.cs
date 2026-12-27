using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Zetta3D.Runtime;

namespace Zetta3D.Editor
{
    /// <summary>
    /// WHAT A GARMENT IS WORN ON, AND WHAT IS WORN ON IT: the body in the model as two surfaces for the cloth
    /// (<see cref="ClothSkin"/>), what of it lies under the garment (skin, a shirt, boots) and what lies over it (belts,
    /// pouches, a cape: <see cref="ClothLayers"/>). A port of the website's <c>lib/outfit/cloth-worn-on.ts</c>; keep the two
    /// the same. Read off the model as it was bound, whatever pose it is in, and kept with the character's cloth
    /// (<see cref="ZettaClothData.Contact"/>).
    /// </summary>
    static class ZettaClothContact
    {
        /// <summary>How far apart the surface's points are (metres), and how many times that in the light one, for phones.</summary>
        const double Spacing = 0.015;
        const double LightTimes = 1.4;
        /// <summary>Skin further than this (metres) from the garment is left out; and what lies over it, further than this.</summary>
        const double Reach = 0.3;
        const double OverReach = 0.12;
        /// <summary>A handle is tied to skin this near it as it was made (metres), and to what lies over it this near.</summary>
        const double SkinWithin = 0.3;
        const double OverWithin = 0.06;
        /// <summary>Cloth this much an arm's is its sleeve: it is kept out of the arm. The rest is not: the arms are outside it (<see cref="ClothArms"/>).</summary>
        const double Sleeve = 0.2;

        /// <summary>A skinned mesh as the cloth reads it: its points as bound, and their bones.</summary>
        public sealed class WornMesh
        {
            public SkinnedMeshRenderer Renderer;
            public Mesh Mesh;
            public float[] Points;
            public int[] Bones;
            public float[] Shares;
            /// <summary>For a garment that is cloth itself: its place among the outfit's cloths. -1 for the rest.</summary>
            public int Cloth = -1;
        }

        /// <summary>A mesh's points and bones; null for one with no skin weights.</summary>
        public static WornMesh Read(SkinnedMeshRenderer renderer)
        {
            var mesh = renderer.sharedMesh;
            if (mesh == null || mesh.vertexCount < 3 || renderer.bones == null || renderer.bones.Length == 0) return null;
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            if (weights == null || weights.Length != vertices.Length) return null;
            var total = vertices.Length;
            var points = new float[total * 3];
            var bones = new int[total * 4];
            var shares = new float[total * 4];
            var index = new int[4];
            var share = new float[4];
            for (var i = 0; i < total; i++)
            {
                points[i * 3] = vertices[i].x;
                points[i * 3 + 1] = vertices[i].y;
                points[i * 3 + 2] = vertices[i].z;
                var w = weights[i];
                (index[0], index[1], index[2], index[3]) = (w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3);
                (share[0], share[1], share[2], share[3]) = (w.weight0, w.weight1, w.weight2, w.weight3);
                double sum = 0;
                for (var k = 0; k < 4; k++)
                {
                    var s = Math.Max(0f, share[k]);
                    bones[i * 4 + k] = s > 0 ? index[k] : 0;
                    shares[i * 4 + k] = s;
                    sum += s;
                }
                if (sum > 0)
                    for (var k = 0; k < 4; k++) shares[i * 4 + k] = (float)(shares[i * 4 + k] / sum);
                else shares[i * 4] = 1;
            }
            return new WornMesh { Renderer = renderer, Mesh = mesh, Points = points, Bones = bones, Shares = shares };
        }

        /// <summary>
        /// What <paramref name="garment"/>'s handles are tied to. <paramref name="body"/>: the body's meshes;
        /// <paramref name="beneath"/>: the garments it is worn over. <paramref name="limbOf"/>: the limb of each bone of its
        /// skeleton (0 for the trunk). <paramref name="metre"/>: scene units in a metre; <paramref name="unit"/>: scene units in
        /// one of the garment's own.
        /// </summary>
        public static ZettaClothData.Contact Make(Transform root, ClothRig rig, WornMesh garment, IReadOnlyList<WornMesh> body, IReadOnlyList<WornMesh> beneath, int[] limbOf, ClothBones bones, double metre, double unit)
        {
            var contact = new ZettaClothData.Contact();
            var skeleton = garment.Renderer.bones;
            var bindposes = garment.Mesh.bindposes;
            var arms = bones.Arms(rig, skeleton, bindposes, metre, out var underArms);
            var isArm = new byte[skeleton.Length + 1];
            for (var b = 0; arms != null && b < skeleton.Length; b++)
                if (limbOf[b] > 0 && arms.IsUpperArm(bones.IndexOf(skeleton[b]))) isArm[limbOf[b]] = 1;
            metre /= unit;

            /* THE BODY as it was bound, in the garment's space. */
            var carriers = new Carriers(root);
            var parts = new List<ClothSkinPart>();
            var layers = new List<ClothLayerMesh>();
            foreach (var mesh in body)
            {
                if (!Into(mesh, skeleton, bindposes, limbOf, carriers, metre, out var part, out var layer)) continue;
                parts.Add(part);
                layers.Add(layer);
            }

            /* WHAT OF IT LIES OVER THE GARMENT, and the rest. */
            var apart = ClothLayers.LyingOver(layers, LayerOf(garment.Points, garment.Mesh.triangles, garment.Bones, garment.Shares, null, limbOf), BoneLines(skeleton, bindposes, layers), isArm, metre);
            var lying = new List<ClothSkinPart>();
            for (var m = 0; m < parts.Count; m++)
            {
                if (apart[m] == null) continue;
                var part = parts[m];
                part.Skip = apart[m];
                lying.Add(new ClothSkinPart
                {
                    Points = part.Points, Normals = part.Normals, Bones = part.Bones, Shares = part.Shares, Triangles = part.Triangles, Limb = part.Limb,
                    Skip = Array.ConvertAll(apart[m], over => over != 0 ? (byte)0 : (byte)1),
                });
            }
            foreach (var mesh in beneath)
                if (Into(mesh, skeleton, bindposes, limbOf, carriers, metre, out var part, out _)) parts.Add(part);

            /* A robe is not tied to the arms: they are outside it, and have their own say. A sleeve is, to its own. */
            var outside = new byte[rig.Count];
            for (var n = 0; n < rig.Count; n++)
            {
                double sleeve = 0;
                for (var k = n * ClothRig.Carried; k < n * ClothRig.Carried + ClothRig.Carried; k++)
                    if (rig.Shares[k] > 0 && isArm[limbOf[rig.Bones[k]]] != 0) sleeve += rig.Shares[k];
                outside[n] = underArms != null && sleeve <= Sleeve ? (byte)1 : (byte)0;
            }

            ClothContactData Surfaces(double spacing)
            {
                var data = new ClothContactData { Under = ClothSkin.Make(parts, spacing, garment.Points, Reach * metre) };
                if (data.Under == null) return data;
                data.UnderTies = new ClothTies(new ClothSkin(data.Under, _ => null), rig.Rest, SkinWithin * metre, outside, isArm).Data();
                data.Over = lying.Count > 0 ? ClothSkin.Make(lying, spacing, garment.Points, OverReach * metre, data.Under) : null;
                if (data.Over != null) data.OverTies = new ClothTies(new ClothSkin(data.Over, _ => null), rig.Rest, OverWithin * metre, outside, isArm).Data();
                return data;
            }
            var full = Surfaces(Spacing * metre);
            var light = Surfaces(Spacing * LightTimes * metre);
            carriers.Keep(new[] { full.Under, full.Over, light.Under, light.Over }, contact);
            contact.full = full.Pack();
            contact.light = light.Pack();
            return contact;
        }

        /// <summary>The bones that carry the skin, each with what takes the garment's space, as bound, to its own: a mesh may be bound in another space than the garment.</summary>
        sealed class Carriers
        {
            readonly Transform _root;
            readonly List<(Transform bone, Matrix4x4 pose)> _all = new List<(Transform, Matrix4x4)>();

            public Carriers(Transform root) => _root = root;

            public int Add(Transform bone, Matrix4x4 pose)
            {
                for (var at = 0; at < _all.Count; at++)
                    if (_all[at].bone == bone && Alike(_all[at].pose, pose)) return at;
                _all.Add((bone, pose));
                return _all.Count - 1;
            }

            static bool Alike(Matrix4x4 a, Matrix4x4 b)
            {
                double most = 0, apart = 0;
                for (var k = 0; k < 16; k++)
                {
                    most = Math.Max(most, Math.Abs(a[k]));
                    apart = Math.Max(apart, Math.Abs((double)a[k] - b[k]));
                }
                return apart <= most * 1e-5;
            }

            /// <summary>Numbers the ones the surfaces use from 0, and keeps those alone.</summary>
            public void Keep(ClothSkinData[] surfaces, ZettaClothData.Contact contact)
            {
                var number = Enumerable.Repeat(-1, _all.Count).ToArray();
                var kept = new List<int>();
                foreach (var surface in surfaces)
                {
                    if (surface == null) continue;
                    for (var k = 0; k < surface.cornerBone.Length; k++)
                    {
                        if (surface.cornerShare[k] <= 0)
                        {
                            surface.cornerBone[k] = 0;
                            continue;
                        }
                        var at = surface.cornerBone[k];
                        if (number[at] < 0)
                        {
                            number[at] = kept.Count;
                            kept.Add(at);
                        }
                        surface.cornerBone[k] = number[at];
                    }
                }
                contact.bones = kept.Select(at => AnimationUtility.CalculateTransformPath(_all[at].bone, _root)).ToArray();
                contact.poses = kept.Select(at => _all[at].pose).ToArray();
            }
        }

        /// <summary>A mesh in the garment's own space, its bones numbered among <paramref name="carriers"/>. False for one that shares no bone with the garment.</summary>
        static bool Into(WornMesh mesh, Transform[] skeleton, Matrix4x4[] bindposes, int[] limbOf, Carriers carriers, double metre, out ClothSkinPart part, out ClothLayerMesh layer)
        {
            part = null;
            layer = null;
            var bones = mesh.Renderer.bones;
            var poses = mesh.Mesh.bindposes;
            // The way from what it was bound in to what the garment was: read off a bone they share.
            Matrix4x4? shared = null;
            for (var b = 0; b < bones.Length && b < poses.Length && shared == null; b++)
            {
                var at = bones[b] != null ? Array.IndexOf(skeleton, bones[b]) : -1;
                if (at >= 0 && at < bindposes.Length) shared = bindposes[at].inverse * poses[b];
            }
            if (shared == null) return false;
            var into = shared.Value;
            var points = (float[])mesh.Points.Clone();
            var own = mesh.Mesh.normals;
            var normals = new float[points.Length];
            if (own != null && own.Length == points.Length / 3)
            {
                for (var i = 0; i < own.Length; i++)
                {
                    normals[i * 3] = own[i].x;
                    normals[i * 3 + 1] = own[i].y;
                    normals[i * 3 + 2] = own[i].z;
                }
            }
            else normals = ClothSkin.NormalsOf(points, mesh.Mesh.triangles);
            if (IsNothing(into, metre)) into = Matrix4x4.identity;
            else
            {
                for (var i = 0; i < points.Length; i += 3)
                {
                    var p = into.MultiplyPoint3x4(new Vector3(points[i], points[i + 1], points[i + 2]));
                    var n = into.MultiplyVector(new Vector3(normals[i], normals[i + 1], normals[i + 2])).normalized;
                    (points[i], points[i + 1], points[i + 2]) = (p.x, p.y, p.z);
                    (normals[i], normals[i + 1], normals[i + 2]) = (n.x, n.y, n.z);
                }
            }
            var back = into.inverse;
            var remap = new int[bones.Length];
            var carrier = new int[bones.Length];
            for (var b = 0; b < bones.Length; b++)
            {
                remap[b] = bones[b] != null ? Array.IndexOf(skeleton, bones[b]) : -1;
                if (remap[b] < 0 && bones[b] != null) remap[b] = Array.FindIndex(skeleton, bone => bone != null && bone.name == bones[b].name);
                if (remap[b] < 0) remap[b] = 0;
                carrier[b] = bones[b] != null && b < poses.Length ? carriers.Add(bones[b], poses[b] * back) : carriers.Add(mesh.Renderer.transform, back);
            }
            var triangles = mesh.Mesh.triangles;
            layer = LayerOf(points, triangles, mesh.Bones, mesh.Shares, remap, limbOf);
            part = new ClothSkinPart
            {
                Points = points, Normals = normals, Triangles = triangles, Limb = layer.Limb, Shares = mesh.Shares, Drawn = mesh.Cloth,
                Bones = Array.ConvertAll(mesh.Bones, bone => bone < carrier.Length ? carrier[bone] : 0),
            };
            return true;
        }

        static bool IsNothing(Matrix4x4 m, double size)
        {
            for (var k = 0; k < 16; k++)
                if (!(Math.Abs(m[k] - (k % 5 == 0 ? 1 : 0)) < (k >= 12 && k < 15 ? 1e-4 * size : 1e-4))) return false;
            return true;
        }

        static ClothLayerMesh LayerOf(float[] points, int[] triangles, int[] bones, float[] shares, int[] remap, int[] limbOf)
        {
            var bone = new int[points.Length / 3];
            var limb = new int[bone.Length];
            for (var i = 0; i < bone.Length; i++)
            {
                var lead = i * 4;
                for (var k = i * 4 + 1; k < i * 4 + 4; k++)
                    if (shares[k] > shares[lead]) lead = k;
                bone[i] = remap == null ? bones[lead] : bones[lead] < remap.Length ? remap[bones[lead]] : 0;
                limb[i] = bone[i] < limbOf.Length ? limbOf[bone[i]] : 0;
            }
            return new ClothLayerMesh { Points = points, Triangles = triangles, Bone = bone, Limb = limb };
        }

        /// <summary>Each bone's line as bound: from its joint to the next one's, or to the middle of what it carries where it has no one next.</summary>
        static float[] BoneLines(Transform[] skeleton, Matrix4x4[] bindposes, List<ClothLayerMesh> meshes)
        {
            var count = skeleton.Length;
            var places = new Vector3[count];
            for (var b = 0; b < count; b++) places[b] = b < bindposes.Length ? (Vector3)bindposes[b].inverse.GetColumn(3) : Vector3.zero;
            var middle = new double[count * 4];
            foreach (var mesh in meshes)
            {
                for (var i = 0; i < mesh.Bone.Length; i++)
                {
                    var b = mesh.Bone[i] * 4;
                    for (var k = 0; k < 3; k++) middle[b + k] += mesh.Points[i * 3 + k];
                    middle[b + 3] += 1;
                }
            }
            var lines = new float[count * 6];
            for (var b = 0; b < count; b++)
            {
                int children = 0, next = -1;
                for (var c = 0; c < count; c++)
                {
                    if (skeleton[c] == null || skeleton[b] == null || skeleton[c].parent != skeleton[b]) continue;
                    children++;
                    next = c;
                }
                var end = places[b];
                if (children == 1) end = places[next];
                else if (middle[b * 4 + 3] > 0) end = new Vector3((float)(middle[b * 4] / middle[b * 4 + 3]), (float)(middle[b * 4 + 1] / middle[b * 4 + 3]), (float)(middle[b * 4 + 2] / middle[b * 4 + 3]));
                for (var k = 0; k < 3; k++)
                {
                    lines[b * 6 + k] = places[b][k];
                    lines[b * 6 + 3 + k] = end[k];
                }
            }
            return lines;
        }
    }
}
