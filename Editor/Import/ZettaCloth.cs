using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zetta3D.Editor
{
    /// <summary>
    /// GARMENT CLOTH IN UNITY (Aryan, 2026-12-18: "import files with garment physics … drop file manually + the json config
    /// file it should work, but also importing from the library … should also automatically set up the files that do have
    /// garment"). A character dressed in zetta3d.ai's Garment Physics tab comes in with its cloth working:
    ///
    /// · FROM THE LIBRARY: <see cref="ZettaImporter"/> fetches the dressed model's outfit config, saves it beside the GLB as
    ///   <c>&lt;name&gt;.outfit.json</c>, and sets the cloth up on the model it places.
    /// · BY HAND: drop the GLB with its <c>&lt;name&gt;.unity-cloth.json</c> (zetta3d.ai's download for Unity) or
    ///   <c>&lt;name&gt;.outfit.json</c> into the project; when the model is put in a scene, its cloth is set up
    ///   (<see cref="ZettaClothAuto"/>). <b>GameObject › Zetta 3D › Set Up Garment Cloth</b> does it on demand, or with a
    ///   file picked from anywhere.
    ///
    /// From an outfit config, the garments run on zetta3d.ai's own cloth (<see cref="ZettaClothBake"/>, run by
    /// <see cref="Zetta3D.Runtime.ZettaClothRuntime"/>) and move as they do in the web preview. From a
    /// <c>.unity-cloth.json</c> alone (capsules and each point's reach, nothing more), each cloth garment gets Unity's Cloth
    /// component instead (<see cref="Apply"/>), with capsule colliders on the body's bones. Rigid and skinned garments need
    /// nothing — they arrive rigged.
    /// </summary>
    public static class ZettaCloth
    {
        public const string ColliderPrefix = "Zetta Cloth Collider";
        const string MenuPath = "GameObject/Zetta 3D/Set Up Garment Cloth";

        public sealed class Outcome
        {
            public int Parts;
            public int Colliders;
            public List<string> Notes = new List<string>();
            public bool Done => Parts > 0;

            public string Message =>
                (Done
                    ? $"Garment cloth set up on {Parts} part{(Parts == 1 ? "" : "s")} with {Colliders} body collider{(Colliders == 1 ? "" : "s")}."
                    : "No garment cloth was set up.")
                + (Notes.Count > 0 ? " " + string.Join(" ", Notes) : "");
        }

        // ─── From the library ───────────────────────────────────────────────────────

        /// <summary>
        /// Saves the outfit config of library model <paramref name="postId"/> beside <paramref name="modelPath"/> as
        /// <c>&lt;name&gt;.outfit.json</c>; returns its path, or null when the model has no outfit.
        /// </summary>
        public static async Task<string> SaveOutfitBesideAsync(long postId, string modelPath)
        {
            var config = await ZettaApi.OutfitConfigAsync(postId);
            if (config == null) return null;
            var path = Path.ChangeExtension(modelPath, null) + ZettaClothFiles.OutfitSuffix;
            Agent.AgentChanges.WillWrite(path);
            File.WriteAllText(path, config.ToString(Formatting.Indented), Encoding.UTF8);
            return path;
        }

        // ─── Setting up a model ─────────────────────────────────────────────────────

        /// <summary>The model asset <paramref name="instance"/> was placed from (a .glb, .fbx …), or null.</summary>
        public static string ModelPathOf(GameObject instance)
        {
            if (instance == null) return null;
            var root = RootOf(instance);
            var path = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
            return ZettaClothFiles.IsModelPath(path) ? path : null;
        }

        /// <summary>
        /// Sets up the cloth on a placed model from <paramref name="clothFile"/> — or, when null, from the cloth file beside
        /// the model it was placed from. Recorded for undo.
        /// </summary>
        public static Outcome SetUp(GameObject instance, string clothFile = null)
        {
            var outcome = new Outcome();
            if (instance == null) return outcome;
            var root = RootOf(instance);
            var modelPath = ModelPathOf(root);
            clothFile ??= ZettaClothFiles.FindBeside(modelPath);
            if (clothFile == null)
            {
                outcome.Notes.Add("There is no .unity-cloth.json or .outfit.json beside this model.");
                return outcome;
            }

            var (unity, outfit) = ZettaClothFiles.Read(clothFile);
            // The outfit itself: the same cloth as the website's preview (ZettaClothBake). The Unity download
            // (.unity-cloth.json) carries only capsules and each point's reach, so it is Unity's own cloth.
            if (outfit != null) return ZettaClothBake.Apply(root, outfit, modelPath, outcome);
            return Apply(root, unity, outcome);
        }

        /// <summary>Puts <paramref name="file"/>'s cloth on <paramref name="root"/>, replacing cloth colliders set up before.</summary>
        public static Outcome Apply(GameObject root, UnityClothFile file, Outcome outcome = null)
        {
            outcome ??= new Outcome();
            if (root == null || file == null) return outcome;
            if (file.Cloth.Count == 0)
            {
                outcome.Notes.Add("This outfit has no cloth garments — they follow the body as they are.");
                return outcome;
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Set Up Garment Cloth");

            // Again on a model set up before: its old colliders go, so they are never doubled.
            foreach (var old in root.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name.StartsWith(ColliderPrefix, StringComparison.Ordinal)).ToList())
                if (old != null) Undo.DestroyObjectImmediate(old.gameObject);

            var capsules = new CapsuleCollider[file.Colliders.Count];
            var missingBones = new SortedSet<string>();
            for (var i = 0; i < file.Colliders.Count; i++)
            {
                var entry = file.Colliders[i];
                var bone = FindByName(root.transform, entry.Bone);
                if (bone == null)
                {
                    missingBones.Add(entry.Bone);
                    continue;
                }
                var holder = new GameObject($"{ColliderPrefix} {i + 1}");
                holder.transform.SetParent(bone, false);
                holder.transform.localPosition = Vec3(entry.LocalPosition);
                holder.transform.localRotation = Turn(entry.LocalRotation);
                holder.transform.localScale = Vector3.one;
                var capsule = holder.AddComponent<CapsuleCollider>();
                capsule.center = Vec3(entry.Capsule.Center);
                capsule.direction = Mathf.Clamp(entry.Capsule.Direction, 0, 2);
                capsule.radius = Mathf.Max(0f, entry.Capsule.Radius);
                capsule.height = Mathf.Max(0f, entry.Capsule.Height);
                // The cloth meets it; a character controller, a ray or a rigidbody in the game does not.
                capsule.isTrigger = true;
                Undo.RegisterCreatedObjectUndo(holder, "Add cloth collider");
                capsules[i] = capsule;
                outcome.Colliders++;
            }
            if (missingBones.Count > 0)
                outcome.Notes.Add($"No bone named {string.Join(", ", missingBones.Take(4))}{(missingBones.Count > 4 ? "…" : "")} — those colliders were left out.");

            // What every garment's cloth must stay out of: the rest of the character (body, and garments that are not cloth).
            var clothRenderers = new HashSet<SkinnedMeshRenderer>(file.Cloth.Select(p => FindRenderer(root, p.Mesh)).Where(r => r != null));
            var body = BodyPoints(root, clothRenderers);
            var metre = (root.transform.lossyScale.x > 0 ? root.transform.lossyScale.x : 1f) / (file.MetersPerUnit > 0 ? file.MetersPerUnit : 1f);

            foreach (var part in file.Cloth)
            {
                var renderer = FindRenderer(root, part.Mesh);
                if (renderer == null || renderer.sharedMesh == null)
                {
                    outcome.Notes.Add($"{part.Garment ?? part.Mesh}: no skinned mesh named \"{part.Mesh}\" — it was left as it is.");
                    continue;
                }
                var cloth = renderer.GetComponent<Cloth>();
                if (cloth == null) cloth = Undo.AddComponent<Cloth>(renderer.gameObject);
                else Undo.RecordObject(cloth, "Set Up Garment Cloth");

                var s = part.Settings ?? new UnityClothFile.Settings();
                cloth.stretchingStiffness = Mathf.Clamp01(s.StretchingStiffness);
                cloth.bendingStiffness = Mathf.Clamp01(s.BendingStiffness);
                cloth.damping = Mathf.Clamp01(s.Damping);
                cloth.friction = Mathf.Clamp01(s.Friction);
                cloth.useGravity = s.UseGravity;
                cloth.externalAcceleration = Vec3(s.ExternalAcceleration);
                cloth.useTethers = s.UseTethers;
                var name = part.Garment ?? part.Mesh;
                var mesh = renderer.sharedMesh;
                var (garmentPoints, garmentNormals) = Baked(renderer, true);

                var offered = (part.CapsuleColliders ?? new List<int>())
                    .Where(i => i >= 0 && i < capsules.Length && capsules[i] != null)
                    .Select(i => capsules[i]).Distinct().ToList();
                cloth.capsuleColliders = NearestCapsules(offered, garmentPoints, metre);
                if (offered.Count > MaxCapsules)
                    outcome.Notes.Add($"{name}: Unity's cloth meets at most {MaxCapsules} capsules, so it keeps the {MaxCapsules} nearest the garment of {offered.Count}.");

                float[] maxDistance = null;
                if (part.MaxDistance == null)
                    outcome.Notes.Add($"{name}: how far each point may swing was not in the file, so Unity's defaults stand.");
                else if (part.MaxDistance.Length != mesh.vertexCount)
                    outcome.Notes.Add($"{name}: the file's points ({part.MaxDistance.Length}) and the mesh's ({mesh.vertexCount}) differ — is it the same model? Unity's defaults stand.");
                else maxDistance = part.MaxDistance;
                var backstop = Backstop(renderer, garmentPoints, garmentNormals, body, metre);
                if ((maxDistance != null || backstop != null) && !SetCoefficients(cloth, mesh, maxDistance, backstop))
                    outcome.Notes.Add($"{name}: Unity's cloth points could not be matched to the mesh, so its defaults stand. Run Set Up Garment Cloth on it again.");

                EditorUtility.SetDirty(cloth);
                PrefabUtility.RecordPrefabInstancePropertyModifications(cloth);
                outcome.Parts++;
            }

            Undo.CollapseUndoOperations(group);
            if (root.scene.IsValid()) EditorSceneManager.MarkSceneDirty(root.scene);
            return outcome;
        }

        /// <summary>
        /// Sets each cloth point's max distance and surface penetration from per-vertex values (either may be null). Unity
        /// welds a mesh's vertices that share a place into one cloth point, in the order they first appear; a point takes the
        /// smallest value of its vertices (held wins, the nearer body wins).
        /// </summary>
        static bool SetCoefficients(Cloth cloth, Mesh mesh, float[] maxDistance, float[] penetration)
        {
            var coefficients = cloth.coefficients;
            if (coefficients == null || coefficients.Length == 0) return false;
            var map = ClothPointOfVertex(cloth, mesh, coefficients.Length);
            if (map == null) return false;

            float[] Smallest(float[] perVertex)
            {
                var value = new float[coefficients.Length];
                for (var k = 0; k < value.Length; k++) value[k] = float.MaxValue;
                for (var i = 0; i < map.Length; i++)
                    if (map[i] >= 0) value[map[i]] = Mathf.Min(value[map[i]], Mathf.Max(0f, perVertex[i]));
                return value;
            }
            if (maxDistance != null)
            {
                var value = Smallest(maxDistance);
                for (var k = 0; k < coefficients.Length; k++)
                    if (value[k] < float.MaxValue) coefficients[k].maxDistance = value[k];
            }
            if (penetration != null && penetration.Length == map.Length)
            {
                // float.MaxValue is Unity's "no limit" too, so a point no body is near keeps none.
                var value = Smallest(penetration);
                for (var k = 0; k < coefficients.Length; k++) coefficients[k].collisionSphereDistance = value[k];
            }
            cloth.coefficients = coefficients;
            return true;
        }

        // ─── What the cloth stays out of ────────────────────────────────────────────

        /*
         * WHY NOT JUST THE COLLIDERS (Aryan, 2026-12-19: "the garment and the colliders is not ok" on witch #1161). On the web
         * the body is a hull per bone — its real shape — and a capsule only where a bone has none. Unity's cloth knows only
         * spheres and capsules, and at most 32 spheres, i.e. 16 capsules: the file's 28 lost their last 12 (arms, hands,
         * head) to Unity silently, and the capsules left 26% of the skin under the robe more than 3 cm outside them (40%
         * with only the first 16), so the cloth sank into the hips and chest. Two things make up for it:
         *  · the 16 capsules nearest each garment, not the first 16 in the file;
         *  · Unity's own backstop, the "surface penetration" of each cloth point: how far behind its skinned place (along
         *    its normal) it may go. It is measured here from the body as it stands, so each point may sink only to a
         *    clearance short of the skin under it — the body's shape, moving with the bones, which no capsule can give.
         */

        /// <summary>Unity's cloth: at most 32 collision spheres, two to a capsule.</summary>
        const int MaxCapsules = 16;
        /// <summary>The gap kept between cloth and skin, in metres (the website's cloth CLEAR).</summary>
        const float Clear = 0.012f;
        /// <summary>A body point further than this (metres) from a cloth point puts no backstop on it.</summary>
        const float BackstopReach = 0.25f;

        /// <summary>A skinned mesh as it stands now, in world space: its points (mesh order) and, when asked, normals.</summary>
        static (Vector3[] points, Vector3[] normals) Baked(SkinnedMeshRenderer renderer, bool withNormals)
        {
            var baked = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                renderer.BakeMesh(baked, true);
                var t = renderer.transform;
                var pose = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                var points = baked.vertices;
                for (var i = 0; i < points.Length; i++) points[i] = pose.MultiplyPoint3x4(points[i]);
                Vector3[] normals = null;
                if (withNormals)
                {
                    normals = baked.normals;
                    if (normals == null || normals.Length != points.Length) normals = null;
                    else for (var i = 0; i < normals.Length; i++) normals[i] = t.rotation * normals[i];
                }
                return (points, normals);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(baked);
            }
        }

        /// <summary>Every point of the character that is not cloth, in world space.</summary>
        static Vector3[] BodyPoints(GameObject root, HashSet<SkinnedMeshRenderer> cloths)
        {
            var all = new List<Vector3>();
            foreach (var renderer in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (renderer != null && renderer.sharedMesh != null && !cloths.Contains(renderer))
                    all.AddRange(Baked(renderer, false).points);
            return all.ToArray();
        }

        /// <summary>
        /// Each garment vertex's surface penetration in the cloth's own units: its gap to the nearest body point less
        /// <see cref="Clear"/>, where its normal faces away from that point; float.MaxValue (no limit) where it faces the body
        /// (an inner face — a backstop there would push the cloth in) or no body point is within <see cref="BackstopReach"/>.
        /// </summary>
        static float[] Backstop(SkinnedMeshRenderer garment, Vector3[] points, Vector3[] normals, Vector3[] body, float metre)
        {
            if (normals == null || body.Length == 0 || points.Length == 0) return null;
            var reach = BackstopReach * metre;
            var cell = Mathf.Max(reach / 5f, 1e-6f);
            var grid = new Dictionary<(int, int, int), List<int>>();
            (int, int, int) Cell(Vector3 p) => (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
            for (var b = 0; b < body.Length; b++)
            {
                var c = Cell(body[b]);
                if (!grid.TryGetValue(c, out var list)) grid[c] = list = new List<int>();
                list.Add(b);
            }

            var scale = Mathf.Abs(garment.transform.lossyScale.x) > 1e-9f ? Mathf.Abs(garment.transform.lossyScale.x) : 1f;
            var margin = Clear * metre;
            var rings = Mathf.CeilToInt(reach / cell);
            var output = new float[points.Length];
            for (var i = 0; i < points.Length; i++)
            {
                output[i] = float.MaxValue;
                var (cx, cy, cz) = Cell(points[i]);
                var best = -1;
                var bestSq = float.MaxValue;
                for (var ring = 0; ring <= rings; ring++)
                {
                    for (var x = cx - ring; x <= cx + ring; x++)
                    for (var y = cy - ring; y <= cy + ring; y++)
                    for (var z = cz - ring; z <= cz + ring; z++)
                    {
                        if (Math.Max(Math.Abs(x - cx), Math.Max(Math.Abs(y - cy), Math.Abs(z - cz))) != ring) continue;
                        if (!grid.TryGetValue((x, y, z), out var list)) continue;
                        foreach (var b in list)
                        {
                            var d = (body[b] - points[i]).sqrMagnitude;
                            if (d >= bestSq) continue;
                            bestSq = d;
                            best = b;
                        }
                    }
                    // Every cell not yet searched is at least ring × cell away.
                    if (best >= 0 && Mathf.Sqrt(bestSq) <= ring * cell) break;
                }
                if (best < 0) continue;
                var gap = Mathf.Sqrt(bestSq);
                if (gap > reach || Vector3.Dot(points[i] - body[best], normals[i]) <= 0f) continue;
                output[i] = Mathf.Max(0f, gap - margin) / scale;
            }
            return output;
        }

        /// <summary>The <see cref="MaxCapsules"/> capsules nearest the garment: those it lies close to first, then the closest.</summary>
        static CapsuleCollider[] NearestCapsules(List<CapsuleCollider> capsules, Vector3[] points, float metre)
        {
            if (capsules.Count <= MaxCapsules || points.Length == 0) return capsules.Take(MaxCapsules).ToArray();
            var near = 0.03f * metre;
            var ranked = capsules.Select(capsule =>
            {
                var t = capsule.transform;
                var axis = capsule.direction == 0 ? Vector3.right : capsule.direction == 2 ? Vector3.forward : Vector3.up;
                var lossy = t.lossyScale;
                var along = Mathf.Abs(capsule.direction == 0 ? lossy.x : capsule.direction == 2 ? lossy.z : lossy.y);
                var across = capsule.direction == 0 ? Mathf.Max(Mathf.Abs(lossy.y), Mathf.Abs(lossy.z))
                    : capsule.direction == 2 ? Mathf.Max(Mathf.Abs(lossy.x), Mathf.Abs(lossy.y))
                    : Mathf.Max(Mathf.Abs(lossy.x), Mathf.Abs(lossy.z));
                var radius = capsule.radius * across;
                var half = Mathf.Max(0f, capsule.height * along / 2f - radius);
                var centre = t.TransformPoint(capsule.center);
                var direction = t.TransformDirection(axis).normalized;
                var a = centre - direction * half;
                var b = centre + direction * half;
                var close = 0;
                var nearest = float.MaxValue;
                foreach (var p in points)
                {
                    var ab = b - a;
                    var s = ab.sqrMagnitude > 1e-12f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                    var d = Vector3.Distance(p, a + ab * s) - radius;
                    if (d < near) close++;
                    if (d < nearest) nearest = d;
                }
                return (capsule, close, nearest);
            });
            return ranked.OrderByDescending(r => r.close).ThenBy(r => r.nearest).Take(MaxCapsules).Select(r => r.capsule).ToArray();
        }

        /// <summary>Each mesh vertex's cloth point, or null when they cannot be matched.</summary>
        static int[] ClothPointOfVertex(Cloth cloth, Mesh mesh, int points)
        {
            var vertices = mesh.vertices;
            var map = new int[vertices.Length];

            // Unity's weld: exact places, first appearance first.
            var first = new Dictionary<Vector3, int>();
            for (var i = 0; i < vertices.Length; i++)
            {
                if (!first.TryGetValue(vertices[i], out var k))
                {
                    k = first.Count;
                    first[vertices[i]] = k;
                }
                map[i] = k;
            }
            if (first.Count == points) return map;

            // Otherwise by where Unity's cloth says its points are: each vertex to the nearest one.
            var clothPoints = cloth.vertices;
            if (clothPoints == null || clothPoints.Length != points) return null;
            var bounds = mesh.bounds;
            var cell = Mathf.Max(bounds.size.magnitude / 64f, 1e-6f);
            var grid = new Dictionary<(int, int, int), List<int>>();
            (int, int, int) Cell(Vector3 p) => (Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.y / cell), Mathf.FloorToInt(p.z / cell));
            for (var k = 0; k < clothPoints.Length; k++)
            {
                var c = Cell(clothPoints[k]);
                if (!grid.TryGetValue(c, out var list)) grid[c] = list = new List<int>();
                list.Add(k);
            }
            var tolerance = cell * 0.5f;
            for (var i = 0; i < vertices.Length; i++)
            {
                var (cx, cy, cz) = Cell(vertices[i]);
                var best = -1;
                var bestDistance = float.MaxValue;
                for (var x = cx - 1; x <= cx + 1; x++)
                for (var y = cy - 1; y <= cy + 1; y++)
                for (var z = cz - 1; z <= cz + 1; z++)
                {
                    if (!grid.TryGetValue((x, y, z), out var list)) continue;
                    foreach (var k in list)
                    {
                        var d = (clothPoints[k] - vertices[i]).sqrMagnitude;
                        if (d >= bestDistance) continue;
                        bestDistance = d;
                        best = k;
                    }
                }
                if (best < 0 || Mathf.Sqrt(bestDistance) > tolerance) return null;
                map[i] = best;
            }
            return map;
        }

        // ─── Finding things in the model ────────────────────────────────────────────

        /// <summary>The outermost prefab instance <paramref name="go"/> belongs to — the placed model — or itself.</summary>
        static GameObject RootOf(GameObject go)
        {
            var root = PrefabUtility.GetNearestPrefabInstanceRoot(go);
            return root != null ? root : go;
        }

        /// <summary>The SkinnedMeshRenderer of node <paramref name="name"/>: on it, else its first descendant with one.</summary>
        public static SkinnedMeshRenderer FindRenderer(GameObject root, string name)
        {
            var node = FindByName(root != null ? root.transform : null, name);
            if (node == null) return null;
            // Not ??: in the Editor a missing component is a "fake null" object that ?? does not see through.
            var own = node.GetComponent<SkinnedMeshRenderer>();
            return own != null ? own : node.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault();
        }

        /// <summary>A transform under <paramref name="root"/> by its GLB node name — as written, or as three.js cleans names.</summary>
        public static Transform FindByName(Transform root, string name)
        {
            if (root == null || string.IsNullOrEmpty(name)) return null;
            var all = root.GetComponentsInChildren<Transform>(true);
            var exact = all.FirstOrDefault(t => t.name == name);
            if (exact != null) return exact;
            var wanted = ZettaGlbFreedom.Sanitize(name);
            return all.FirstOrDefault(t => ZettaGlbFreedom.Sanitize(t.name) == wanted);
        }

        static Vector3 Vec3(float[] v) => v != null && v.Length >= 3 ? new Vector3(v[0], v[1], v[2]) : Vector3.zero;

        static Quaternion Turn(float[] q)
        {
            if (q == null || q.Length < 4) return Quaternion.identity;
            var length = Mathf.Sqrt(q[0] * q[0] + q[1] * q[1] + q[2] * q[2] + q[3] * q[3]);
            return length < 1e-6f ? Quaternion.identity : new Quaternion(q[0] / length, q[1] / length, q[2] / length, q[3] / length);
        }

        // ─── The menu ───────────────────────────────────────────────────────────────

        [MenuItem(MenuPath, false, 49)]
        static void SetUpSelected()
        {
            var selected = Selection.activeGameObject;
            if (selected == null) return;
            var root = RootOf(selected);
            var clothFile = ZettaClothFiles.FindBeside(ModelPathOf(root));
            if (clothFile == null)
            {
                var start = Path.GetDirectoryName(ModelPathOf(root) ?? "Assets") ?? "Assets";
                clothFile = EditorUtility.OpenFilePanel("Pick the outfit's .unity-cloth.json or .outfit.json", start, "json");
                if (string.IsNullOrEmpty(clothFile)) return;
            }
            try
            {
                var outcome = SetUp(root, clothFile);
                if (outcome.Done) Debug.Log($"[Zetta 3D] {root.name}: {outcome.Message}", root);
                else EditorUtility.DisplayDialog("Set Up Garment Cloth", outcome.Message, "OK");
            }
            catch (Exception e)
            {
                EditorUtility.DisplayDialog("Set Up Garment Cloth", e.Message, "OK");
            }
        }

        [MenuItem(MenuPath, true)]
        static bool CanSetUpSelected() =>
            Selection.activeGameObject != null && !EditorUtility.IsPersistent(Selection.activeGameObject) && !EditorApplication.isPlaying;
    }

    /// <summary>
    /// A model put into a scene — dragged from the Project window, or placed by the plugin — whose cloth file is beside it
    /// gets its garment cloth set up, once: a model that already has a Cloth component is left as it is.
    /// </summary>
    [InitializeOnLoad]
    static class ZettaClothAuto
    {
        static readonly List<GameObject> Pending = new List<GameObject>();
        static bool _scheduled;

        static ZettaClothAuto() => ObjectChangeEvents.changesPublished += OnChanges;

        static void OnChanges(ref ObjectChangeEventStream stream)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            for (var i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.CreateGameObjectHierarchy) continue;
                stream.GetCreateGameObjectHierarchyEvent(i, out var created);
                // An int id before Unity 6.3, an EntityId after (the old calls are compile errors in 6.6) — see ToolCommon.
#if UNITY_6000_3_OR_NEWER
                var placed = EditorUtility.EntityIdToObject(created.entityId) as GameObject;
#else
                var placed = EditorUtility.InstanceIDToObject(created.instanceId) as GameObject;
#endif
                if (placed != null) Pending.Add(placed);
            }
            if (Pending.Count == 0 || _scheduled) return;
            _scheduled = true;
            // Not inside the event: the scene is changed after Unity has finished publishing it.
            EditorApplication.delayCall += Flush;
        }

        static void Flush()
        {
            _scheduled = false;
            var placed = Pending.Distinct().ToList();
            Pending.Clear();
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var created in placed)
            {
                // Destroyed since (an undo), or an asset rather than something in a scene.
                if (created == null || EditorUtility.IsPersistent(created)) continue;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(created)) continue;
                if (created.GetComponentInChildren<Cloth>(true) != null || created.GetComponentInChildren<Zetta3D.Runtime.ZettaClothRuntime>(true) != null) continue;
                var modelPath = ZettaCloth.ModelPathOf(created);
                var clothFile = ZettaClothFiles.FindBeside(modelPath);
                if (clothFile == null) continue;
                try
                {
                    var outcome = ZettaCloth.SetUp(created, clothFile);
                    if (outcome.Done) Debug.Log($"[Zetta 3D] {created.name}: {outcome.Message}", created);
                    else if (outcome.Notes.Count > 0) Debug.LogWarning($"[Zetta 3D] {created.name}: {outcome.Message}", created);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Zetta 3D] {created.name}: the garment cloth could not be set up — {e.Message}", created);
                }
            }
        }
    }
}
