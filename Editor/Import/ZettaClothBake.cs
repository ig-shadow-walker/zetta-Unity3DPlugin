using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Zetta3D.Runtime;

namespace Zetta3D.Editor
{
    /// <summary>
    /// MAKES A DRESSED CHARACTER'S CLOTH FROM ITS OUTFIT CONFIG — the same cloth as zetta3d.ai's preview, run by
    /// <see cref="ZettaClothRuntime"/>. A port of the set-up half of the website's <c>lib/outfit/cloth-runtime.ts</c>
    /// (<c>createClothRuntime</c>): the body's solids (a hull per bone, a capsule only where a bone has none, small first),
    /// each cloth garment's handles (<see cref="ClothRig"/>), how far inside each solid each handle was made, and the
    /// garment's mesh skinned to its handles; and the body's real skin round each garment
    /// (<see cref="ZettaClothContact"/>). Saved beside the model as <c>&lt;name&gt;.cloth.asset</c>.
    ///
    /// It works on the model as Unity imported it. glTFast keeps a primitive's vertex order (so <c>pinnedVertices</c> and the
    /// painted freedom count the same points) and mirrors X: a point of the config (x, y, z) in a bone's own space is
    /// (−x, y, z) in Unity's — the hulls and capsules are mirrored as they are read.
    /// </summary>
    public static class ZettaClothBake
    {
        /// <summary>How far apart the handles are (metres).</summary>
        const float Spacing = 0.036f;
        const int HandlesMost = 640;
        const float FreedomHeld = 0.02f;
        const float FreedomFull = 0.995f;

        static readonly Regex TrunkName = new Regex("hips|pelvis|spine|chest|torso|waist|neck|head|root", RegexOptions.IgnoreCase);
        static readonly Regex LimbName = new Regex("arm|leg|hand|foot|toe|finger|thumb|thigh|calf|shin|knee|elbow|wrist|ankle|shoulder|clavicle", RegexOptions.IgnoreCase);

        public const string Suffix = ".cloth.asset";

        sealed class Worn
        {
            public ZettaClothContact.WornMesh Read;
            public SkinnedMeshRenderer Renderer => Read.Renderer;
            public Mesh Mesh => Read.Mesh;
            public float[] Points => Read.Points;
            public int[] Bones => Read.Bones;
            public float[] Shares => Read.Shares;
            public float Unit;
            public int[] Limbs;
            public ClothRig Rig;
            public float[] PointFreedom;
        }

        sealed class Found
        {
            public Transform Bone;
            public ClothSolid Shape;
            public double Size;
        }

        /// <summary>
        /// Makes the cloth of <paramref name="config"/> for the placed model <paramref name="root"/> (from
        /// <paramref name="modelPath"/>), saves it, and puts <see cref="ZettaClothRuntime"/> on the model in place of any
        /// Unity Cloth set up before. Recorded for undo.
        /// </summary>
        public static ZettaCloth.Outcome Apply(GameObject root, OutfitConfig config, string modelPath, ZettaCloth.Outcome outcome)
        {
            outcome ??= new ZettaCloth.Outcome();
            var data = Make(root, config, modelPath, outcome);
            if (data == null) return outcome;

            /* SAVED beside the model, and run by the component on its root. */
            var assetPath = AssetPathFor(root, modelPath);
            Agent.AgentChanges.WillWrite(assetPath);
            data = Save(data, assetPath);

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Set Up Garment Cloth");
            // Unity's own cloth, set up on this model before (and its colliders), would fight this one.
            foreach (var cloth in root.GetComponentsInChildren<UnityEngine.Cloth>(true).ToList())
                if (cloth != null) Undo.DestroyObjectImmediate(cloth);
            foreach (var old in root.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name.StartsWith(ZettaCloth.ColliderPrefix, StringComparison.Ordinal)).ToList())
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);
            var runtime = root.GetComponent<ZettaClothRuntime>();
            if (runtime == null) runtime = Undo.AddComponent<ZettaClothRuntime>(root);
            else Undo.RecordObject(runtime, "Set Up Garment Cloth");
            runtime.data = data;
            EditorUtility.SetDirty(runtime);
            Undo.CollapseUndoOperations(group);
            return outcome;
        }

        /// <summary>
        /// Saves a cloth at <paramref name="path"/>. Over one that is there it is written INTO it: every other copy of the
        /// character, in this scene or another, uses that same asset, and would be left with none.
        /// </summary>
        static ZettaClothData Save(ZettaClothData data, string path)
        {
            var drawn = data.parts.Select(part => part.drawn).ToList();
            var there = AssetDatabase.LoadAssetAtPath<ZettaClothData>(path);
            if (there == null)
            {
                if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(path) != null) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(data, path);
                there = data;
            }
            else
            {
                foreach (var old in AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToList()) UnityEngine.Object.DestroyImmediate(old, true);
                var name = there.name;
                EditorUtility.CopySerialized(data, there);
                there.name = name;
                UnityEngine.Object.DestroyImmediate(data);
            }
            foreach (var mesh in drawn) AssetDatabase.AddObjectToAsset(mesh, there);
            EditorUtility.SetDirty(there);
            AssetDatabase.SaveAssets();
            return there;
        }

        /// <summary>
        /// The cloth of <paramref name="config"/> for the model <paramref name="root"/>, not saved: nothing in the scene or the
        /// project is changed. Null, with a note why, when there is none to make.
        /// </summary>
        internal static ZettaClothData Make(GameObject root, OutfitConfig config, string modelPath, ZettaCloth.Outcome outcome)
        {
            if (root == null || config == null) return null;
            var clothGarments = (config.Garments ?? new List<OutfitConfig.Garment>()).Where(g => g.Attach == "cloth").ToList();
            if (clothGarments.Count == 0)
            {
                outcome.Notes.Add("This outfit has no cloth garments — they follow the body as they are.");
                return null;
            }

            var rootScale = Mathf.Abs(root.transform.lossyScale.x) > 1e-12f ? Mathf.Abs(root.transform.lossyScale.x) : 1f;
            var metersPerUnit = config.MetersPerUnit > 0 ? config.MetersPerUnit : 1f;
            var metre = rootScale / metersPerUnit;
            var glb = ZettaGlbFreedom.Open(modelPath);

            /* THE SOLIDS: each bone's hull, and a capsule only for a bone that has no hull; the small ones first. */
            var colliders = config.Colliders ?? new List<JObject>();
            var hulled = new HashSet<string>(colliders.Where(c => (string)c["shape"] == "hull").Select(c => (string)c["bone"]));
            var found = new List<Found>();
            var missingBones = new SortedSet<string>();
            foreach (var collider in colliders)
            {
                var shape = (string)collider["shape"];
                var boneName = (string)collider["bone"];
                if (shape == "capsule" && hulled.Contains(boneName)) continue;
                var bone = ZettaCloth.FindByName(root.transform, boneName);
                if (bone == null)
                {
                    if (!string.IsNullOrEmpty(boneName)) missingBones.Add(boneName);
                    continue;
                }
                ClothSolid solid = null;
                if (shape == "hull" && collider["points"] is JArray points && points.Count > 0)
                {
                    var flat = new float[points.Count * 3];
                    for (var i = 0; i < points.Count; i++)
                    {
                        var p = UnityPoint(points[i]);
                        flat[i * 3] = p.x;
                        flat[i * 3 + 1] = p.y;
                        flat[i * 3 + 2] = p.z;
                    }
                    solid = ClothSolids.FromPoints(PathOf(root.transform, bone), flat);
                }
                else if (shape == "capsule")
                {
                    var start = UnityPoint(collider["start"]);
                    var end = UnityPoint(collider["end"]);
                    solid = ClothSolids.FromCapsule(PathOf(root.transform, bone), new[] { start.x, start.y, start.z }, new[] { end.x, end.y, end.z }, (float?)collider["radius"] ?? 0f);
                }
                if (solid == null) continue;
                found.Add(new Found { Bone = bone, Shape = solid, Size = solid.radius * Mathf.Abs(bone.lossyScale.x) });
            }
            found = found.OrderBy(f => f.Size).ToList();
            if (missingBones.Count > 0) outcome.Notes.Add($"No bone named {string.Join(", ", missingBones)} in the model: its body shape was left out.");

            var trunkNames = config.Body?["trunk"] is JArray trunkList ? new HashSet<string>(trunkList.Select(t => ZettaGlbFreedom.Sanitize((string)t))) : null;
            bool OfTrunk(Transform bone) =>
                bone != null && (trunkNames != null ? trunkNames.Contains(ZettaGlbFreedom.Sanitize(bone.name)) : TrunkName.IsMatch(bone.name) && !LimbName.IsMatch(bone.name));

            /* WHAT IS WORN: every cloth garment's meshes, and those of the garments one of them is worn over. */
            var under = new HashSet<string>(clothGarments.SelectMany(g => g.Over ?? new List<string>()));
            var worn = new Dictionary<string, List<Worn>>();
            var hung = new Dictionary<string, List<MeshFilter>>();
            foreach (var garment in config.Garments)
            {
                var isCloth = garment.Attach == "cloth";
                if (!isCloth && !under.Contains(garment.Mesh)) continue;
                if (!isCloth)
                {
                    var node = ZettaCloth.FindByName(root.transform, garment.Mesh);
                    hung[garment.Mesh] = node != null ? node.GetComponentsInChildren<MeshFilter>(true).Where(f => f.sharedMesh != null).ToList() : new List<MeshFilter>();
                }
                var meshes = new List<(SkinnedMeshRenderer renderer, IList<int> pins, string named)>();
                var seen = new HashSet<SkinnedMeshRenderer>();
                foreach (var part in garment.Parts ?? new List<OutfitConfig.GarmentPart>())
                {
                    var node = ZettaCloth.FindByName(root.transform, part.Mesh);
                    if (node == null) continue;
                    var first = true;
                    foreach (var renderer in node.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    {
                        if (!seen.Add(renderer)) continue;
                        meshes.Add((renderer, first ? (IList<int>)part.PinnedVertices ?? Array.Empty<int>() : Array.Empty<int>(), part.Mesh));
                        first = false;
                    }
                }
                var whole = ZettaCloth.FindByName(root.transform, garment.Mesh);
                if (whole != null)
                    foreach (var renderer in whole.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        if (seen.Add(renderer))
                            meshes.Add((renderer, Array.Empty<int>(), null));

                var list = new List<Worn>();
                foreach (var (renderer, pins, named) in meshes)
                {
                    var mesh = renderer.sharedMesh;
                    if (mesh == null || mesh.vertexCount < 3 || renderer.bones == null || renderer.bones.Length == 0) continue;
                    var read = ZettaClothContact.Read(renderer);
                    if (read == null)
                    {
                        if (isCloth) outcome.Notes.Add($"{garment.Name}: \"{renderer.name}\" has no skin weights, so it was left as it is.");
                        continue;
                    }
                    var total = mesh.vertexCount;
                    var points = read.Points;
                    var bones = read.Bones;
                    var shares = read.Shares;

                    // Scene units in one of the garment's own: what its bones scale it by.
                    var lead = 0;
                    for (var k = 1; k < 4; k++)
                        if (shares[k] > shares[lead]) lead = k;
                    var unit = ScaleOf(SkinOf(renderer, bones[lead]));
                    if (!(unit > 1e-12f)) unit = 1f;

                    var item = new Worn { Read = read, Unit = unit };
                    if (isCloth)
                    {
                        var pinned = new byte[total];
                        foreach (var i in pins)
                            if (i >= 0 && i < total) pinned[i] = 1;
                        float[] freedom = null;
                        if (glb != null)
                        {
                            var glbCount = 0;
                            foreach (var candidate in new[] { named, renderer.name, mesh.name })
                            {
                                if (string.IsNullOrEmpty(candidate)) continue;
                                freedom = glb.Freedom(candidate, out glbCount);
                                if (freedom != null) break;
                            }
                            if (freedom != null && (glbCount != total || freedom.Length != total))
                            {
                                outcome.Notes.Add($"{garment.Name}: the painted cloth freedom was left out — the GLB's points and Unity's do not line up.");
                                freedom = null;
                            }
                        }
                        if (freedom != null)
                            for (var i = 0; i < total; i++) pinned[i] = HeldPoint(freedom[i], pinned[i] == 1) ? (byte)1 : (byte)0;
                        var skeleton = renderer.bones;
                        var trunk = skeleton.Select(b => OfTrunk(b) ? (byte)1 : (byte)0).ToArray();
                        item.Limbs = CarriersOf(skeleton, trunk);
                        var rig = ClothRig.Build(points, bones, shares, pinned, Spacing * metre / unit, HandlesMost, trunk, item.Limbs);
                        var anyFree = rig.Held.Any(h => h == 0);
                        if (rig.Count >= 3 && anyFree)
                        {
                            item.Rig = rig;
                            item.PointFreedom = freedom;
                        }
                        else if (rig.Count >= 3) outcome.Notes.Add($"{garment.Name}: every point of \"{renderer.name}\" is held to the body, so it stays skinned.");
                    }
                    list.Add(item);
                }
                worn[garment.Mesh ?? garment.Name] = list;
            }

            /* THE CLOTHS. */
            var data = ScriptableObject.CreateInstance<ZettaClothData>();
            data.name = root.name + " cloth";
            data.version = ZettaClothData.Latest;
            data.metersPerUnit = metersPerUnit;
            data.g = config.Physics?.Gravity ?? 9.81f;
            data.hasGround = config.Physics?.Ground != null;
            data.ground = config.Physics?.Ground ?? 0f;
            // Each cloth's number, before any is made: one may be worn over a later one.
            var number = 0;
            foreach (var garment in clothGarments)
                if (worn.TryGetValue(garment.Mesh ?? garment.Name, out var items))
                    foreach (var item in items)
                        if (item.Rig != null) item.Read.Cloth = number++;
            var body = BodyOf(root, config);
            var skeletonNow = new ClothBones(root.transform);
            foreach (var garment in clothGarments)
            {
                var fabric = garment.Cloth ?? new OutfitConfig.Fabric();
                var solids = garment.Over != null && garment.Over.Count > 0 ? ShapesOver(found, garment.Over, worn, hung) : found.Select(f => f.Shape).ToList();
                if (!worn.TryGetValue(garment.Mesh ?? garment.Name, out var list)) continue;
                foreach (var item in list)
                {
                    var rig = item.Rig;
                    if (rig == null) continue;
                    var renderer = item.Renderer;
                    var bindposes = item.Mesh.bindposes;

                    // Where each handle was made against each solid: both as the body was bound.
                    var made = new float[found.Count * rig.Count];
                    for (var c = 0; c < found.Count; c++)
                    {
                        var at = Array.IndexOf(renderer.bones, found[c].Bone);
                        // A solid on a bone this garment's skeleton does not have: as the two stand now.
                        var into = at >= 0 ? bindposes[at] : found[c].Bone.worldToLocalMatrix;
                        for (var n = 0; n < rig.Count; n++)
                        {
                            var p = new Vector3(rig.Rest[n * 3], rig.Rest[n * 3 + 1], rig.Rest[n * 3 + 2]);
                            if (at < 0)
                            {
                                var world = Vector3.zero;
                                for (var k = n * ClothRig.Carried; k < n * ClothRig.Carried + ClothRig.Carried; k++)
                                    if (rig.Shares[k] > 0)
                                        world += rig.Shares[k] * SkinOf(renderer, rig.Bones[k]).MultiplyPoint3x4(p);
                                p = world;
                            }
                            var place = into.MultiplyPoint3x4(p);
                            made[c * rig.Count + n] = ClothXpbd.Outside(solids[c], place.x, place.y, place.z);
                        }
                    }

                    /* THE COPY THAT IS DRAWN: the garment's own mesh, skinned to its handles. */
                    var drawn = UnityEngine.Object.Instantiate(item.Mesh);
                    drawn.name = item.Mesh.name + " (cloth)";
                    var total = drawn.vertexCount;
                    var weights = new BoneWeight[total];
                    for (var i = 0; i < total; i++)
                    {
                        var pairs = Enumerable.Range(0, ClothRig.Near)
                            .Select(k => (index: rig.NearHandles[i * ClothRig.Near + k], weight: rig.Weights[i * ClothRig.Near + k]))
                            .OrderByDescending(x => x.weight)
                            .ToArray();
                        weights[i] = new BoneWeight
                        {
                            boneIndex0 = pairs[0].index, weight0 = pairs[0].weight,
                            boneIndex1 = pairs[1].index, weight1 = pairs[1].weight,
                            boneIndex2 = pairs[2].index, weight2 = pairs[2].weight,
                            boneIndex3 = pairs[3].index, weight3 = pairs[3].weight,
                        };
                    }
                    var handlePoses = new Matrix4x4[rig.Count];
                    for (var n = 0; n < rig.Count; n++) handlePoses[n] = Matrix4x4.Translate(new Vector3(-rig.Rest[n * 3], -rig.Rest[n * 3 + 1], -rig.Rest[n * 3 + 2]));
                    drawn.bindposes = handlePoses;
                    drawn.boneWeights = weights;

                    /* THE SKIN IT LIES ON, AND WHAT LIES ON IT. */
                    var beneath = (garment.Over ?? new List<string>()).Where(worn.ContainsKey).SelectMany(name => worn[name]).Select(other => other.Read).Where(other => other != item.Read).ToList();
                    var contact = ZettaClothContact.Make(root.transform, rig, item.Read, body, beneath, item.Limbs, skeletonNow, metre, item.Unit);

                    data.parts.Add(new ZettaClothData.Part
                    {
                        garment = garment.Name,
                        mesh = PathOf(root.transform, renderer.transform),
                        bindposes = bindposes,
                        drawn = drawn,
                        stiffness = fabric.Stiffness ?? 1f,
                        bending = fabric.Bending ?? 0f,
                        damping = fabric.Damping ?? 0f,
                        friction = fabric.Friction ?? 0.5f,
                        gravity = fabric.Gravity ?? 1f,
                        maxDistance = fabric.MaxDistance ?? 0f,
                        count = rig.Count,
                        rest = rig.Rest,
                        bones = rig.Bones,
                        shares = rig.Shares,
                        held = rig.Held,
                        edges = rig.Edges,
                        along = rig.Along.Select(a => float.IsInfinity(a) || float.IsNaN(a) ? ZettaClothData.Part.Unreached : a).ToArray(),
                        anchor = rig.Anchor,
                        freedom = HandleFreedom(rig, item.PointFreedom) ?? Array.Empty<float>(),
                        spacing = rig.Spacing,
                        depth = rig.Depth,
                        madeOutside = made,
                        solids = solids,
                        over = beneath.Where(other => other.Cloth >= 0).Select(other => other.Cloth).Distinct().ToArray(),
                        contact = contact,
                    });
                }
            }
            if (data.parts.Count == 0)
            {
                UnityEngine.Object.DestroyImmediate(data);
                outcome.Notes.Add("None of the outfit's cloth garments was found in the model with free cloth on it.");
                return null;
            }
            outcome.Parts = data.parts.Count;
            outcome.Colliders = found.Count;
            return data;
        }

        /// <summary>The body's meshes: those the outfit names, or where it names none that are there every skinned mesh that is no garment's.</summary>
        static List<ZettaClothContact.WornMesh> BodyOf(GameObject root, OutfitConfig config)
        {
            var garments = new HashSet<SkinnedMeshRenderer>();
            foreach (var name in config.Garments.SelectMany(g => (g.Parts ?? new List<OutfitConfig.GarmentPart>()).Select(p => p.Mesh).Append(g.Mesh)))
            {
                var node = ZettaCloth.FindByName(root.transform, name);
                if (node != null) garments.UnionWith(node.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            }
            var named = (config.Body?["meshes"] is JArray names ? names.Select(name => ZettaCloth.FindByName(root.transform, (string)name)) : Enumerable.Empty<Transform>())
                .Where(node => node != null).SelectMany(node => node.GetComponentsInChildren<SkinnedMeshRenderer>(true)).Where(r => !garments.Contains(r)).Distinct().ToList();
            if (named.Count == 0) named = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => !garments.Contains(r)).ToList();
            return named.Select(ZettaClothContact.Read).Where(mesh => mesh != null).ToList();
        }

        /// <summary>
        /// The solids grown by the garments a cloth garment is worn over: the points of each that the body holds — all of
        /// one that is skinned, the held part of one that is cloth, the whole of one hung from a bone — added to the solid of
        /// the bone that carries each most (or the nearest above it that has one).
        /// </summary>
        static List<ClothSolid> ShapesOver(List<Found> found, IEnumerable<string> names, Dictionary<string, List<Worn>> worn, Dictionary<string, List<MeshFilter>> hung)
        {
            var solidOf = new Dictionary<Transform, int>();
            for (var c = 0; c < found.Count; c++)
                if (!solidOf.ContainsKey(found[c].Bone)) solidOf[found[c].Bone] = c;
            var more = found.Select(_ => new List<float>()).ToList();
            foreach (var name in names)
            {
                if (worn.TryGetValue(name, out var list))
                {
                    foreach (var item in list)
                    {
                        var skeleton = item.Renderer.bones;
                        var bindposes = item.Mesh.bindposes;
                        var into = new Dictionary<int, (int solid, Matrix4x4 e)?>();
                        var count = item.Points.Length / 3;
                        for (var i = 0; i < count; i++)
                        {
                            if (item.Rig != null)
                            {
                                var held = true;
                                for (var k = i * ClothRig.Near; k < i * ClothRig.Near + ClothRig.Near; k++)
                                    if (item.Rig.Weights[k] > 0 && item.Rig.Held[item.Rig.NearHandles[k]] == 0) held = false;
                                if (!held) continue;
                            }
                            var lead = i * 4;
                            for (var k = i * 4 + 1; k < i * 4 + 4; k++)
                                if (item.Shares[k] > item.Shares[lead]) lead = k;
                            if (!into.TryGetValue(item.Bones[lead], out var to))
                            {
                                var bone = item.Bones[lead] < skeleton.Length ? skeleton[item.Bones[lead]] : null;
                                while (bone != null && !solidOf.ContainsKey(bone)) bone = bone.parent;
                                var at = bone != null ? Array.IndexOf(skeleton, bone) : -1;
                                to = bone != null && at >= 0 && at < bindposes.Length ? (solidOf[bone], bindposes[at]) : ((int, Matrix4x4)?)null;
                                into[item.Bones[lead]] = to;
                            }
                            if (to == null) continue;
                            var p = to.Value.e.MultiplyPoint3x4(new Vector3(item.Points[i * 3], item.Points[i * 3 + 1], item.Points[i * 3 + 2]));
                            more[to.Value.solid].AddRange(new[] { p.x, p.y, p.z });
                        }
                    }
                }
                if (hung.TryGetValue(name, out var filters))
                {
                    foreach (var filter in filters)
                    {
                        var bone = filter.transform.parent;
                        while (bone != null && !solidOf.ContainsKey(bone)) bone = bone.parent;
                        if (bone == null) continue;
                        var e = bone.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                        var target = more[solidOf[bone]];
                        foreach (var v in filter.sharedMesh.vertices)
                        {
                            var p = e.MultiplyPoint3x4(v);
                            target.AddRange(new[] { p.x, p.y, p.z });
                        }
                    }
                }
            }
            return found.Select((f, c) => more[c].Count > 0 ? ClothSolids.With(f.Shape, more[c].ToArray()) : f.Shape).ToList();
        }

        /// <summary>What each bone of a skeleton is part of: 0 for the trunk, and for every other bone the limb it hangs in, by the bone it begins at.</summary>
        static int[] CarriersOf(Transform[] skeleton, byte[] trunk)
        {
            var at = new Dictionary<Transform, int>();
            for (var n = 0; n < skeleton.Length; n++)
                if (skeleton[n] != null && !at.ContainsKey(skeleton[n])) at[skeleton[n]] = n;
            var output = new int[skeleton.Length];
            for (var n = 0; n < skeleton.Length; n++)
            {
                if (trunk[n] != 0 || skeleton[n] == null) continue;
                var top = n;
                for (var up = skeleton[n].parent; up != null; up = up.parent)
                {
                    if (!at.TryGetValue(up, out var above) || trunk[above] != 0) break;
                    top = above;
                }
                output[n] = top + 1;
            }
            return output;
        }

        /// <summary>Each handle's freedom: the mean of its own points'. Null when nothing is held back.</summary>
        static float[] HandleFreedom(ClothRig rig, float[] freedom)
        {
            if (freedom == null || rig.Count == 0 || !freedom.Any(f => f < FreedomFull - 1e-4f)) return null;
            var sum = new float[rig.Count];
            var members = new int[rig.Count];
            var total = Math.Min(rig.Own.Length, freedom.Length);
            for (var i = 0; i < total; i++)
            {
                sum[rig.Own[i]] += freedom[i] >= FreedomFull ? 1f : freedom[i];
                members[rig.Own[i]]++;
            }
            for (var n = 0; n < rig.Count; n++) sum[n] = members[n] > 0 ? sum[n] / members[n] : 1f;
            return sum;
        }

        static bool HeldPoint(float value, bool rule) => value < 1f ? value <= FreedomHeld : rule;

        static Matrix4x4 SkinOf(SkinnedMeshRenderer renderer, int bone)
        {
            var bones = renderer.bones;
            var bindposes = renderer.sharedMesh.bindposes;
            if (bone < 0 || bone >= bones.Length || bones[bone] == null || bone >= bindposes.Length) return renderer.transform.localToWorldMatrix;
            return bones[bone].localToWorldMatrix * bindposes[bone];
        }

        static float ScaleOf(Matrix4x4 m) => Mathf.Pow(Mathf.Abs(m.determinant), 1f / 3f);

        static Vector3 UnityPoint(JToken point) =>
            point is JArray a && a.Count >= 3 ? new Vector3(-(float)a[0], (float)a[1], (float)a[2]) : Vector3.zero;

        static string PathOf(Transform root, Transform node) => AnimationUtility.CalculateTransformPath(node, root);

        static string AssetPathFor(GameObject root, string modelPath)
        {
            if (!string.IsNullOrEmpty(modelPath) && modelPath.StartsWith("Assets/", StringComparison.Ordinal))
                return Path.ChangeExtension(modelPath, null).Replace('\\', '/') + Suffix;
            const string folder = "Assets/Zetta3D/Cloth";
            if (!AssetDatabase.IsValidFolder("Assets/Zetta3D")) AssetDatabase.CreateFolder("Assets", "Zetta3D");
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/Zetta3D", "Cloth");
            var safe = string.Concat(root.name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
            return AssetDatabase.GenerateUniqueAssetPath($"{folder}/{safe}{Suffix}");
        }
    }
}
