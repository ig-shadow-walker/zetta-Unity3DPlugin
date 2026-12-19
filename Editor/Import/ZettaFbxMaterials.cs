using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zetta3D.Editor
{
    /// <summary>
    /// AN FBX'S TEXTURES AND MATERIALS, SET UP AS ON ZETTA3D.AI (2026-12-19, Aryan: "when I import an FBX file from the
    /// library to the Unity, the textures and stuff is not coming with it" — troll #1193).
    ///
    /// Our FBX files carry their pictures inside (colour, normal, roughness, metallic), but Unity's FBX import leaves
    /// embedded pictures packed until someone presses Extract Textures, and even then it only reads the colour and the
    /// normal map: an FBX material is the old Phong kind, with no place for roughness or metallic. So the model came in
    /// grey-white.
    ///
    /// This reads the FBX itself (binary FBX: its materials, which picture goes to which slot, and the pictures' bytes)
    /// and, beside the model:
    /// - Textures/&lt;model&gt;_Color, _Normal, _Emission, _Occlusion — the pictures as they were, the normal map set as one;
    /// - Textures/&lt;model&gt;_MetallicSmoothness.png — metallic in red, smoothness (1 − roughness) in alpha, occlusion in
    ///   green: what URP's and the Built-in pipeline's Lit read, and HDRP's mask map;
    /// - Materials/&lt;model&gt;.mat (&lt;model&gt; 2, 3 … when it has more than one) — the render pipeline's own Lit material with those pictures, which the FBX is then
    ///   told to use instead of the materials it makes itself. They are ordinary materials the user can change.
    ///
    /// Run on every FBX the library imports, and by <b>Assets › Zetta 3D › Set Up FBX Materials</b> on any FBX. Running
    /// it again rewrites the pictures and refills the same materials (their links stay).
    /// </summary>
    public static class ZettaFbxMaterials
    {
        public sealed class Outcome
        {
            public int Materials;
            public int Textures;
            public string Message;
        }

        enum Role { Color, Normal, Metallic, Roughness, Smoothness, Emission, Occlusion }

        sealed class Slot
        {
            public Role Role;
            public byte[] Bytes;
            public string Extension;
        }

        sealed class FbxMaterial
        {
            public long Id;
            public string Name;
            public Color Diffuse = Color.white;
            public readonly List<Slot> Slots = new List<Slot>();
        }

        enum Pipeline { BuiltIn, Universal, HighDefinition }

        const string MenuPath = "Assets/Zetta 3D/Set Up FBX Materials";

        [MenuItem(MenuPath, false, 1981)]
        static void SetUpSelected()
        {
            foreach (var path in SelectedFbx())
            {
                try
                {
                    var outcome = SetUp(path);
                    Debug.Log($"[Zetta 3D] {Path.GetFileName(path)}: {outcome.Message}", AssetDatabase.LoadMainAssetAtPath(path));
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[Zetta 3D] {Path.GetFileName(path)}: the materials could not be set up — {e.Message}");
                }
            }
        }

        [MenuItem(MenuPath, true)]
        static bool CanSetUpSelected() => SelectedFbx().Any();

        static IEnumerable<string> SelectedFbx() =>
            Selection.assetGUIDs.Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Unpacks the FBX at <paramref name="fbxPath"/>'s pictures and gives it Lit materials made from them. Does nothing
        /// (and says why) for an FBX with no pictures, or one in the text kind of FBX.
        /// </summary>
        public static Outcome SetUp(string fbxPath)
        {
            fbxPath = fbxPath.Replace('\\', '/');
            if (!(AssetImporter.GetAtPath(fbxPath) is ModelImporter importer))
                throw new ArgumentException($"{fbxPath} is not a model Unity has imported.");
            var bytes = File.ReadAllBytes(fbxPath);
            var materials = Read(bytes, Path.GetDirectoryName(Path.GetFullPath(fbxPath)));
            if (materials == null) return new Outcome { Message = "it is a text FBX, so its materials were left as Unity made them." };
            materials = materials.Where(m => m.Slots.Count > 0).ToList();
            if (materials.Count == 0) return new Outcome { Message = "it has no pictures, so its materials were left as Unity made them." };

            var folder = Path.GetDirectoryName(fbxPath)?.Replace('\\', '/');
            var textures = $"{folder}/Textures";
            var materialFolder = $"{folder}/Materials";
            ZettaImporter.EnsureFolder(textures);
            ZettaImporter.EnsureFolder(materialFolder);
            var pipeline = CurrentPipeline();
            var shader = ShaderFor(pipeline);
            var outcome = new Outcome();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (importer.materialImportMode == ModelImporterMaterialImportMode.None)
                importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;

            // Named after the model, not the FBX's own material names (older files carry a supplier's there).
            var model = Safe(Path.GetFileNameWithoutExtension(fbxPath));
            for (var index = 0; index < materials.Count; index++)
            {
                var source = materials[index];
                var stem = Unique(materials.Count == 1 ? model : $"{model} {index + 1}", used);
                Texture2D Picture(Role role, bool linear, bool normal)
                {
                    var slot = source.Slots.FirstOrDefault(s => s.Role == role);
                    if (slot == null) return null;
                    outcome.Textures++;
                    return WriteTexture($"{textures}/{stem}_{role}.{slot.Extension}", slot.Bytes, linear, normal);
                }

                var color = Picture(Role.Color, false, false);
                var normalMap = Picture(Role.Normal, true, true);
                var emission = Picture(Role.Emission, false, false);
                var occlusion = Picture(Role.Occlusion, true, false);
                var mask = WriteMask($"{textures}/{stem}_MetallicSmoothness.png", source, outcome);

                var matPath = $"{materialFolder}/{stem}.mat";
                var material = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (material == null)
                {
                    material = new Material(shader) { name = stem };
                    Agent.AgentChanges.WillWrite(matPath);
                    AssetDatabase.CreateAsset(material, matPath);
                }
                else if (material.shader != shader) material.shader = shader;
                Fill(material, pipeline, color != null ? Color.white : source.Diffuse, color, normalMap, mask, occlusion, emission);
                EditorUtility.SetDirty(material);

                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), source.Name), material);
                outcome.Materials++;
            }
            AssetDatabase.SaveAssets();
            importer.SaveAndReimport();
            outcome.Message = $"set up {outcome.Materials} material{(outcome.Materials == 1 ? "" : "s")} from its {outcome.Textures} picture{(outcome.Textures == 1 ? "" : "s")} " +
                              $"(Materials and Textures beside it).";
            return outcome;
        }

        // ─── The materials ────────────────────────────────────────────────────────────────────────────────────────────

        static Pipeline CurrentPipeline()
        {
            var asset = GraphicsSettings.currentRenderPipeline;
            if (asset == null) return Pipeline.BuiltIn;
            var type = asset.GetType().Name;
            if (type.Contains("Universal")) return Pipeline.Universal;
            if (type.Contains("HDRender") || type.Contains("HighDefinition")) return Pipeline.HighDefinition;
            return Pipeline.BuiltIn;
        }

        static Shader ShaderFor(Pipeline pipeline)
        {
            var name = pipeline switch
            {
                Pipeline.Universal => "Universal Render Pipeline/Lit",
                Pipeline.HighDefinition => "HDRP/Lit",
                _ => "Standard",
            };
            return Shader.Find(name) ?? Shader.Find("Standard");
        }

        static void Fill(Material m, Pipeline pipeline, Color tint, Texture2D color, Texture2D normal, Texture2D mask, Texture2D occlusion, Texture2D emission)
        {
            void Tex(string property, Texture value)
            {
                if (m.HasProperty(property)) m.SetTexture(property, value);
            }
            void Num(string property, float value)
            {
                if (m.HasProperty(property)) m.SetFloat(property, value);
            }
            void Col(string property, Color value)
            {
                if (m.HasProperty(property)) m.SetColor(property, value);
            }
            void Key(string keyword, bool on)
            {
                if (on) m.EnableKeyword(keyword);
                else m.DisableKeyword(keyword);
            }

            if (pipeline == Pipeline.HighDefinition)
            {
                Tex("_BaseColorMap", color);
                Col("_BaseColor", tint);
                Tex("_NormalMap", normal);
                Key("_NORMALMAP", normal != null);
                Key("_NORMALMAP_TANGENT_SPACE", true);
                Tex("_MaskMap", mask);
                Key("_MASKMAP", mask != null);
                Num("_Metallic", mask != null ? 1f : 0f);
                Num("_Smoothness", 0.5f);
                Tex("_EmissiveColorMap", emission);
                Key("_EMISSIVE_COLOR_MAP", emission != null);
                if (emission != null) Col("_EmissiveColor", Color.white);
                return;
            }

            // URP's Lit and the Built-in pipeline's Standard share most names; each reads the ones it has.
            Tex("_BaseMap", color);
            Tex("_MainTex", color);
            Col("_BaseColor", tint);
            Col("_Color", tint);
            Tex("_BumpMap", normal);
            Num("_BumpScale", 1f);
            Key("_NORMALMAP", normal != null);
            Tex("_MetallicGlossMap", mask);
            Key(pipeline == Pipeline.Universal ? "_METALLICSPECGLOSSMAP" : "_METALLICGLOSSMAP", mask != null);
            Num("_SmoothnessTextureChannel", 0f);
            if (mask != null)
            {
                // With a map, metallic comes from its red and smoothness from its alpha, times these.
                Num("_Metallic", 1f);
                Num("_Smoothness", 1f);
                Num("_GlossMapScale", 1f);
                Num("_Glossiness", 1f);
            }
            else
            {
                Num("_Metallic", 0f);
                Num("_Smoothness", 0.5f);
                Num("_Glossiness", 0.5f);
            }
            Tex("_OcclusionMap", occlusion);
            Key("_OCCLUSIONMAP", occlusion != null);
            Tex("_EmissionMap", emission);
            Key("_EMISSION", emission != null);
            if (emission != null)
            {
                Col("_EmissionColor", Color.white);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.BakedEmissive;
            }
        }

        // ─── The pictures ─────────────────────────────────────────────────────────────────────────────────────────────

        static Texture2D WriteTexture(string path, byte[] bytes, bool linear, bool normal)
        {
            Agent.AgentChanges.WillWrite(path);
            File.WriteAllBytes(path, bytes);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(path) is TextureImporter t)
            {
                t.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
                t.sRGBTexture = !linear;
                t.GetSourceTextureWidthAndHeight(out var w, out var h);
                // Unity's default is 2048: keep the picture as sharp as the website shows it.
                t.maxTextureSize = Mathf.Clamp(Mathf.NextPowerOfTwo(Mathf.Max(w, h)), 32, 8192);
                t.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        /// <summary>
        /// Metallic (red), occlusion (green), smoothness (alpha) in one picture — URP's and Standard's metallic map,
        /// HDRP's mask map. Null when the material has neither a metallic nor a roughness picture.
        /// </summary>
        static Texture2D WriteMask(string path, FbxMaterial source, Outcome outcome)
        {
            var metallic = source.Slots.FirstOrDefault(s => s.Role == Role.Metallic);
            var roughness = source.Slots.FirstOrDefault(s => s.Role == Role.Roughness);
            var smoothness = source.Slots.FirstOrDefault(s => s.Role == Role.Smoothness);
            var occlusion = source.Slots.FirstOrDefault(s => s.Role == Role.Occlusion);
            if (metallic == null && roughness == null && smoothness == null) return null;

            var decoded = new List<Texture2D>();
            Texture2D Decode(Slot slot)
            {
                if (slot == null) return null;
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                if (!t.LoadImage(slot.Bytes, false))
                {
                    UnityEngine.Object.DestroyImmediate(t);
                    return null;
                }
                decoded.Add(t);
                return t;
            }

            try
            {
                var metal = Decode(metallic);
                var gloss = Decode(smoothness ?? roughness);
                var ao = Decode(occlusion);
                var rough = smoothness == null;
                var w = decoded.Max(t => t.width);
                var h = decoded.Max(t => t.height);
                var output = new Color32[w * h];
                var metalPx = Pixels(metal, w, h);
                var glossPx = Pixels(gloss, w, h);
                var aoPx = Pixels(ao, w, h);
                for (var i = 0; i < output.Length; i++)
                {
                    var r = metalPx != null ? metalPx[i].r : (byte)0;
                    var g = aoPx != null ? aoPx[i].r : (byte)255;
                    byte a = glossPx == null ? (byte)128 : rough ? (byte)(255 - glossPx[i].r) : glossPx[i].r;
                    output[i] = new Color32(r, g, 0, a);
                }
                var packed = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
                decoded.Add(packed);
                packed.SetPixels32(output);
                packed.Apply(false);
                outcome.Textures += decoded.Count - 1;
                return WriteTexture(path, packed.EncodeToPNG(), true, false);
            }
            finally
            {
                foreach (var t in decoded) UnityEngine.Object.DestroyImmediate(t);
            }
        }

        /// <summary>The picture's pixels at <paramref name="w"/> × <paramref name="h"/> (stretched when it is another size).</summary>
        static Color32[] Pixels(Texture2D t, int w, int h)
        {
            if (t == null) return null;
            if (t.width == w && t.height == h) return t.GetPixels32();
            var output = new Color32[w * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                output[y * w + x] = t.GetPixelBilinear((x + 0.5f) / w, (y + 0.5f) / h);
            return output;
        }

        // ─── Reading the FBX ──────────────────────────────────────────────────────────────────────────────────────────

        sealed class Node
        {
            public string Name;
            public readonly List<object> Props = new List<object>();
            public readonly List<Node> Children = new List<Node>();
            public Node Child(string name) => Children.FirstOrDefault(c => c.Name == name);
            public string Text(int i) => i < Props.Count && Props[i] is string s ? s : null;
            public long Long(int i) => i < Props.Count && Props[i] is long l ? l : 0;
        }

        /// <summary>
        /// The FBX's materials with the pictures in each slot, from its own bytes (or a picture file beside it when it is
        /// not packed inside). Null for a text FBX.
        /// </summary>
        static List<FbxMaterial> Read(byte[] d, string folder)
        {
            const string magic = "Kaydara FBX Binary  ";
            if (d.Length < 27 || Encoding.ASCII.GetString(d, 0, magic.Length) != magic) return null;
            var version = BitConverter.ToUInt32(d, 23);
            var big = version >= 7500;
            var top = new List<Node>();
            var p = 27;
            while (p < d.Length)
            {
                var node = ReadNode(d, ref p, big);
                if (node == null) break;
                top.Add(node);
            }

            var objects = top.FirstOrDefault(n => n.Name == "Objects")?.Children ?? new List<Node>();
            var connections = top.FirstOrDefault(n => n.Name == "Connections")?.Children ?? new List<Node>();
            string NameOf(Node n) => (n.Text(1) ?? "").Split(new[] { "\0\u0001" }, StringSplitOptions.None)[0];

            var materials = objects.Where(n => n.Name == "Material").Select(n =>
            {
                var m = new FbxMaterial { Id = n.Long(0), Name = NameOf(n) };
                foreach (var prop in n.Child("Properties70")?.Children ?? new List<Node>())
                    if (prop.Text(0) == "DiffuseColor" && prop.Props.Count >= 7 && prop.Props[4] is double r && prop.Props[5] is double g && prop.Props[6] is double b)
                        m.Diffuse = new Color((float)r, (float)g, (float)b, 1f);
                return m;
            }).ToDictionary(m => m.Id);
            var textures = objects.Where(n => n.Name == "Texture").ToDictionary(n => n.Long(0));
            var videos = objects.Where(n => n.Name == "Video").ToDictionary(n => n.Long(0));

            // Video → Texture (the picture a texture shows), Texture → Material with the slot's name.
            var videoOf = new Dictionary<long, Node>();
            foreach (var c in connections.Where(c => c.Name == "C" && c.Text(0) == "OO"))
                if (videos.TryGetValue(c.Long(1), out var video) && textures.ContainsKey(c.Long(2)))
                    videoOf[c.Long(2)] = video;

            foreach (var c in connections.Where(c => c.Name == "C" && c.Text(0) == "OP"))
            {
                if (!textures.TryGetValue(c.Long(1), out var texture) || !materials.TryGetValue(c.Long(2), out var material)) continue;
                videoOf.TryGetValue(c.Long(1), out var video);
                var file = video?.Child("RelativeFilename")?.Text(0) ?? texture.Child("RelativeFilename")?.Text(0)
                           ?? video?.Child("Filename")?.Text(0) ?? texture.Child("FileName")?.Text(0) ?? "";
                var role = RoleOf(c.Text(3) ?? "", file);
                if (role == null || material.Slots.Any(s => s.Role == role)) continue;
                var bytes = video?.Child("Content")?.Props.FirstOrDefault() as byte[];
                if ((bytes == null || bytes.Length == 0) && !string.IsNullOrEmpty(file))
                {
                    var beside = Path.Combine(folder, Path.GetFileName(file.Replace('\\', '/')));
                    if (File.Exists(beside)) bytes = File.ReadAllBytes(beside);
                }
                var extension = ExtensionOf(bytes);
                if (extension == null) continue;
                material.Slots.Add(new Slot { Role = role.Value, Bytes = bytes, Extension = extension });
            }
            return materials.Values.ToList();
        }

        /// <summary>
        /// Which slot a picture fills: by its file's name first (ours say Color, Normal, Roughness, Metallic), then by the
        /// FBX slot it is plugged into. Null for a slot this does not use.
        /// </summary>
        static Role? RoleOf(string slot, string file)
        {
            var f = Path.GetFileNameWithoutExtension(file.Replace('\\', '/')).ToLowerInvariant();
            var s = slot.ToLowerInvariant();
            if (f.Contains("normal") || s.Contains("normal") || s == "bump") return Role.Normal;
            if (f.Contains("rough")) return Role.Roughness;
            if (f.Contains("gloss") || f.Contains("smooth")) return Role.Smoothness;
            if (f.Contains("metal")) return Role.Metallic;
            if (f.Contains("emiss")) return Role.Emission;
            if (f.Contains("occlusion") || f == "ao" || f.EndsWith("_ao")) return Role.Occlusion;
            if (f.Contains("color") || f.Contains("albedo") || f.Contains("diffuse") || f.Contains("basecolor")) return Role.Color;
            if (s.Contains("diffuse") || s.Contains("basecolor") || s.Contains("base_color")) return Role.Color;
            if (s.Contains("roughness")) return Role.Roughness;
            if (s.Contains("metal") || s == "reflectionfactor") return Role.Metallic;
            if (s.Contains("emissive")) return Role.Emission;
            return null;
        }

        static string ExtensionOf(byte[] b)
        {
            if (b == null || b.Length < 4) return null;
            if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "png";
            if (b[0] == 0xFF && b[1] == 0xD8) return "jpg";
            return null;
        }

        static Node ReadNode(byte[] d, ref int p, bool big)
        {
            long end, count;
            if (big)
            {
                end = (long)BitConverter.ToUInt64(d, p);
                count = (long)BitConverter.ToUInt64(d, p + 8);
                p += 24;
            }
            else
            {
                end = BitConverter.ToUInt32(d, p);
                count = BitConverter.ToUInt32(d, p + 4);
                p += 12;
            }
            int nameLength = d[p];
            var name = Encoding.ASCII.GetString(d, p + 1, nameLength);
            p += 1 + nameLength;
            if (end == 0) return null;

            var node = new Node { Name = name };
            for (var i = 0; i < count; i++)
            {
                var type = (char)d[p++];
                switch (type)
                {
                    case 'Y': node.Props.Add((long)BitConverter.ToInt16(d, p)); p += 2; break;
                    case 'C': node.Props.Add(d[p] != 0); p += 1; break;
                    case 'I': node.Props.Add((long)BitConverter.ToInt32(d, p)); p += 4; break;
                    case 'F': node.Props.Add((double)BitConverter.ToSingle(d, p)); p += 4; break;
                    case 'D': node.Props.Add(BitConverter.ToDouble(d, p)); p += 8; break;
                    case 'L': node.Props.Add(BitConverter.ToInt64(d, p)); p += 8; break;
                    case 'S':
                    case 'R':
                    {
                        var length = (int)BitConverter.ToUInt32(d, p);
                        p += 4;
                        if (type == 'S') node.Props.Add(Encoding.UTF8.GetString(d, p, length));
                        else
                        {
                            var raw = new byte[length];
                            Buffer.BlockCopy(d, p, raw, 0, length);
                            node.Props.Add(raw);
                        }
                        p += length;
                        break;
                    }
                    default:
                        // An array (f d l i b): its length, encoding and byte size — not needed here, so skipped.
                        p += 12 + (int)BitConverter.ToUInt32(d, p + 8);
                        node.Props.Add(null);
                        break;
                }
            }
            while (p < end)
            {
                var child = ReadNode(d, ref p, big);
                if (child == null) break;
                node.Children.Add(child);
            }
            p = (int)end;
            return node;
        }

        static string Safe(string name)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var s = new string((name ?? "").Select(c => invalid.Contains(c) || c == '/' || c == '\\' ? '_' : c).ToArray()).Trim();
            return string.IsNullOrEmpty(s) ? "Material" : s;
        }

        static string Unique(string stem, HashSet<string> used)
        {
            var name = stem;
            for (var n = 2; !used.Add(name); n++) name = $"{stem} {n}";
            return name;
        }
    }
}
