using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Zetta3D.Editor
{
    /// <summary>
    /// <c>&lt;name&gt;.unity-cloth.json</c> — a dressed character's garments in Unity Cloth terms, as zetta3d.ai writes it
    /// when the download is for Unity (the website's <c>lib/outfit/platforms.ts › toUnity</c>). The plugin builds the same
    /// file itself from an outfit config (<see cref="ZettaClothBuild"/>), so both reach Unity the same way.
    /// </summary>
    public sealed class UnityClothFile
    {
        public const string Format = "zetta-outfit-unity";

        [JsonProperty("format")] public string FileFormat = Format;
        [JsonProperty("version")] public int Version = 1;
        /// <summary>GLB units to metres. Distances in this file are in the GLB's units, which are Unity's too.</summary>
        [JsonProperty("metersPerUnit")] public float MetersPerUnit = 1f;
        [JsonProperty("cloth")] public List<Part> Cloth = new List<Part>();
        [JsonProperty("colliders")] public List<Collider> Colliders = new List<Collider>();

        public sealed class Part
        {
            [JsonProperty("garment")] public string Garment;
            /// <summary>The part's node name in the GLB — the GameObject that holds its SkinnedMeshRenderer.</summary>
            [JsonProperty("mesh")] public string Mesh;
            [JsonProperty("settings")] public Settings Settings = new Settings();
            [JsonProperty("massKg")] public float? MassKg;
            /// <summary>Indexes into <see cref="UnityClothFile.Colliders"/>.</summary>
            [JsonProperty("capsuleColliders")] public List<int> CapsuleColliders = new List<int>();
            /// <summary>Per vertex, in the GLB's order (glTFast keeps it): how far the point may swing. 0 = moves with the body. Null when unknown.</summary>
            [JsonProperty("maxDistance")] public float[] MaxDistance;
        }

        public sealed class Settings
        {
            [JsonProperty("stretchingStiffness")] public float StretchingStiffness = 1f;
            [JsonProperty("bendingStiffness")] public float BendingStiffness;
            [JsonProperty("damping")] public float Damping;
            [JsonProperty("friction")] public float Friction = 0.5f;
            [JsonProperty("useGravity")] public bool UseGravity = true;
            [JsonProperty("externalAcceleration")] public float[] ExternalAcceleration = { 0f, 0f, 0f };
            [JsonProperty("useTethers")] public bool UseTethers = true;
        }

        /// <summary>A CapsuleCollider on a child of <see cref="Bone"/>, placed and turned in Unity's space.</summary>
        public sealed class Collider
        {
            [JsonProperty("bone")] public string Bone;
            [JsonProperty("localPosition")] public float[] LocalPosition = { 0f, 0f, 0f };
            [JsonProperty("localRotation")] public float[] LocalRotation = { 0f, 0f, 0f, 1f };
            [JsonProperty("capsule")] public Capsule Capsule = new Capsule();
        }

        public sealed class Capsule
        {
            [JsonProperty("center")] public float[] Center = { 0f, 0f, 0f };
            /// <summary>0 = X, 1 = Y, 2 = Z.</summary>
            [JsonProperty("direction")] public int Direction = 1;
            [JsonProperty("radius")] public float Radius;
            [JsonProperty("height")] public float Height;
        }
    }

    /// <summary>
    /// <c>&lt;name&gt;.outfit.json</c> — the engine-neutral outfit config the Garment Physics tab saves with a dressed model
    /// (the website's <c>lib/outfit/config.ts</c>). Only what Unity's cloth uses is read; the rest is kept in the file.
    /// </summary>
    public sealed class OutfitConfig
    {
        public const string Format = "zetta-outfit";

        [JsonProperty("format")] public string FileFormat;
        [JsonProperty("version")] public int Version;
        [JsonProperty("metersPerUnit")] public float MetersPerUnit = 1f;
        [JsonProperty("garments")] public List<Garment> Garments = new List<Garment>();
        /// <summary>Capsules (<c>shape: "capsule"</c>: bone, start, end, radius) and body hulls; Unity's cloth takes capsules only.</summary>
        [JsonProperty("colliders")] public List<JObject> Colliders = new List<JObject>();
        /// <summary>The body: its meshes and <c>trunk</c>, the bones of its trunk (what the cloth's handles count as one carrier).</summary>
        [JsonProperty("body")] public JObject Body;
        [JsonProperty("physics")] public PhysicsSettings Physics;

        public sealed class PhysicsSettings
        {
            /// <summary>Metres per second squared.</summary>
            [JsonProperty("gravity")] public float? Gravity;
            /// <summary>The ground's height above the model's root (GLB units); none when missing.</summary>
            [JsonProperty("ground")] public float? Ground;
        }

        public sealed class Garment
        {
            [JsonProperty("name")] public string Name;
            [JsonProperty("mesh")] public string Mesh;
            /// <summary>rigid, skinned or cloth — only cloth needs anything in Unity; the others arrive rigged.</summary>
            [JsonProperty("attach")] public string Attach;
            /// <summary>The garments (by mesh) this one is worn over: its cloth stays out of them too.</summary>
            [JsonProperty("over")] public List<string> Over;
            [JsonProperty("parts")] public List<GarmentPart> Parts = new List<GarmentPart>();
            [JsonProperty("cloth")] public Fabric Cloth;
        }

        public sealed class GarmentPart
        {
            [JsonProperty("mesh")] public string Mesh;
            /// <summary>Vertices (GLB order) held to the body by the garment's rule.</summary>
            [JsonProperty("pinnedVertices")] public List<int> PinnedVertices;
        }

        /// <summary>Every value 0–1 except mass (kg) and maxDistance (GLB units, 0 = no limit).</summary>
        public sealed class Fabric
        {
            [JsonProperty("mass")] public float? Mass;
            [JsonProperty("stiffness")] public float? Stiffness;
            [JsonProperty("bending")] public float? Bending;
            [JsonProperty("damping")] public float? Damping;
            [JsonProperty("friction")] public float? Friction;
            [JsonProperty("gravity")] public float? Gravity;
            [JsonProperty("maxDistance")] public float? MaxDistance;
        }
    }

    /// <summary>Finds and reads the cloth file that goes with a model.</summary>
    public static class ZettaClothFiles
    {
        public const string UnitySuffix = ".unity-cloth.json";
        public const string OutfitSuffix = ".outfit.json";

        static readonly string[] ModelExtensions = { ".glb", ".gltf", ".fbx", ".obj" };

        public static bool IsModelPath(string path) =>
            !string.IsNullOrEmpty(path) && ModelExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        public static bool IsClothFile(string path) =>
            !string.IsNullOrEmpty(path) &&
            (path.EndsWith(UnitySuffix, StringComparison.OrdinalIgnoreCase) || path.EndsWith(OutfitSuffix, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The cloth file beside <paramref name="modelPath"/>: <c>&lt;name&gt;.outfit.json</c> (the whole outfit, which runs
        /// zetta3d.ai's own cloth), else <c>&lt;name&gt;.unity-cloth.json</c>,
        /// else — when the files were renamed — the only cloth file in that folder. Null when there is none.
        /// </summary>
        public static string FindBeside(string modelPath)
        {
            if (!IsModelPath(modelPath)) return null;
            var folder = Path.GetDirectoryName(modelPath)?.Replace('\\', '/') ?? "";
            var stem = Path.GetFileNameWithoutExtension(modelPath);
            foreach (var suffix in new[] { OutfitSuffix, UnitySuffix })
            {
                var path = Join(folder, stem + suffix);
                if (File.Exists(path)) return path;
            }
            if (!Directory.Exists(folder)) return null;
            var all = Directory.GetFiles(folder).Select(p => p.Replace('\\', '/')).Where(IsClothFile).ToList();
            // A .unity-cloth.json and an .outfit.json of the same name are one outfit said twice.
            var outfits = all.Select(p => p.Substring(0, p.Length - (p.EndsWith(UnitySuffix, StringComparison.OrdinalIgnoreCase) ? UnitySuffix.Length : OutfitSuffix.Length)))
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (outfits.Count != 1) return null;
            return all.OrderBy(p => p.EndsWith(OutfitSuffix, StringComparison.OrdinalIgnoreCase) ? 0 : 1).First();
        }

        /// <summary>Reads a cloth file: one of the two, by its <c>format</c>. Throws with a plain message when it is neither.</summary>
        public static (UnityClothFile unity, OutfitConfig outfit) Read(string path)
        {
            JObject json;
            try
            {
                json = JObject.Parse(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                throw new InvalidOperationException($"{Path.GetFileName(path)} is not a JSON file ({e.Message}).");
            }
            return Parse(json, Path.GetFileName(path));
        }

        public static (UnityClothFile unity, OutfitConfig outfit) Parse(JObject json, string name = "That file")
        {
            var format = (string)json["format"];
            if (format == UnityClothFile.Format) return (json.ToObject<UnityClothFile>(), null);
            if (format == OutfitConfig.Format) return (null, json.ToObject<OutfitConfig>());
            throw new InvalidOperationException($"{name} is not a Zetta 3D outfit file (its format is \"{format ?? "missing"}\").");
        }

        static string Join(string folder, string file) => string.IsNullOrEmpty(folder) ? file : $"{folder}/{file}";
    }
}
