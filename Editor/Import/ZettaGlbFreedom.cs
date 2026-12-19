using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace Zetta3D.Editor
{
    /// <summary>
    /// The cloth freedom painted on a garment in the Skin weights view (the cloth brush), read straight from the GLB.
    /// zetta3d.ai saves it as a vertex attribute, <c>_CLOTH_FREEDOM</c> (one number a point: below 1 = painted, ≤ 0.02 = held
    /// to the body), and glTFast leaves attributes it does not know out of the Unity mesh — so it is read here.
    /// Only what is needed: one attribute of one node's first primitive, and its POSITION count to check the order.
    /// Compressed buffers (meshopt, Draco) are not read: the garment then uses the held points of its rule alone.
    /// </summary>
    public sealed class ZettaGlbFreedom
    {
        const uint Magic = 0x46546C67; // "glTF"
        const uint JsonChunk = 0x4E4F534A;
        const uint BinChunk = 0x004E4942;
        static readonly string[] AttributeNames = { "_CLOTH_FREEDOM", "_cloth_freedom" };

        readonly JObject _json;
        readonly byte[] _bin;
        readonly int _binOffset;

        ZettaGlbFreedom(JObject json, byte[] bin, int binOffset)
        {
            _json = json;
            _bin = bin;
            _binOffset = binOffset;
        }

        /// <summary>Opens a .glb; null when it is not one (a .gltf, an FBX) or cannot be read.</summary>
        public static ZettaGlbFreedom Open(string path)
        {
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return null;
            try
            {
                return Parse(File.ReadAllBytes(path));
            }
            catch
            {
                return null;
            }
        }

        public static ZettaGlbFreedom Parse(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 20 || BitConverter.ToUInt32(bytes, 0) != Magic) return null;
            var offset = 12;
            JObject json = null;
            var binOffset = -1;
            while (offset + 8 <= bytes.Length)
            {
                var length = (int)BitConverter.ToUInt32(bytes, offset);
                var type = BitConverter.ToUInt32(bytes, offset + 4);
                var start = offset + 8;
                if (start + length > bytes.Length) break;
                if (type == JsonChunk && json == null) json = JObject.Parse(Encoding.UTF8.GetString(bytes, start, length));
                else if (type == BinChunk && binOffset < 0) binOffset = start;
                offset = start + length + ((4 - length % 4) % 4);
            }
            return json == null ? null : new ZettaGlbFreedom(json, bytes, binOffset);
        }

        /// <summary>
        /// The painted freedom of the mesh under node <paramref name="nodeName"/> (the node, or its first descendant with a
        /// mesh, as the website reads it), in the GLB's vertex order; null when it has none or it cannot be read.
        /// <paramref name="vertexCount"/> is that primitive's POSITION count (−1 when unknown), to check against Unity's mesh.
        /// </summary>
        public float[] Freedom(string nodeName, out int vertexCount)
        {
            vertexCount = -1;
            var mesh = MeshOfNode(nodeName);
            if (mesh == null) return null;
            var primitive = (_json["meshes"] as JArray)?[mesh.Value]?["primitives"]?[0];
            var attributes = primitive?["attributes"] as JObject;
            if (attributes == null) return null;
            if (attributes["POSITION"]?.Type == JTokenType.Integer)
                vertexCount = (int?)_json["accessors"]?[(int)attributes["POSITION"]]?["count"] ?? -1;
            foreach (var name in AttributeNames)
                if (attributes[name]?.Type == JTokenType.Integer)
                    return ReadScalars((int)attributes[name]);
            return null;
        }

        int? MeshOfNode(string nodeName)
        {
            if (!(_json["nodes"] is JArray nodes)) return null;
            var wanted = Sanitize(nodeName);
            for (var i = 0; i < nodes.Count; i++)
            {
                var name = (string)nodes[i]["name"];
                if (name == null || (name != nodeName && Sanitize(name) != wanted)) continue;
                // The node, else its first descendant with a mesh (breadth first).
                var queue = new Queue<int>();
                queue.Enqueue(i);
                var seen = new HashSet<int>();
                while (queue.Count > 0)
                {
                    var at = queue.Dequeue();
                    if (!seen.Add(at) || at < 0 || at >= nodes.Count) continue;
                    if (nodes[at]["mesh"]?.Type == JTokenType.Integer) return (int)nodes[at]["mesh"];
                    if (nodes[at]["children"] is JArray children)
                        foreach (var child in children)
                            if (child.Type == JTokenType.Integer) queue.Enqueue((int)child);
                }
                return null;
            }
            return null;
        }

        /// <summary>three.js's node-name clean-up (spaces to _, no [ ] . : /), so a name matches whichever side cleaned it.</summary>
        public static string Sanitize(string name) =>
            Regex.Replace(Regex.Replace(name ?? "", @"\s", "_"), @"[\[\]\.:/]", "");

        float[] ReadScalars(int accessorIndex)
        {
            var accessor = _json["accessors"]?[accessorIndex];
            if (accessor == null || accessor["sparse"] != null) return null;
            var count = (int?)accessor["count"] ?? 0;
            if ((string)accessor["type"] != "SCALAR" || count <= 0) return null;
            if (accessor["bufferView"]?.Type != JTokenType.Integer) return new float[count]; // No view: all zeros, by the spec.

            var view = _json["bufferViews"]?[(int)accessor["bufferView"]];
            if (view == null || view["extensions"] != null || _binOffset < 0) return null; // Compressed, or not in the BIN chunk.
            var buffer = _json["buffers"]?[(int?)view["buffer"] ?? 0];
            if (buffer?["uri"] != null || ((int?)view["buffer"] ?? 0) != 0) return null;

            var componentType = (int?)accessor["componentType"] ?? 0;
            var size = componentType switch { 5126 or 5125 => 4, 5123 or 5122 => 2, 5121 or 5120 => 1, _ => 0 };
            if (size == 0) return null;
            var normalized = (bool?)accessor["normalized"] ?? false;
            var stride = (int?)view["byteStride"] ?? size;
            var start = _binOffset + ((int?)view["byteOffset"] ?? 0) + ((int?)accessor["byteOffset"] ?? 0);
            if (start + (count - 1) * stride + size > _bin.Length) return null;

            var values = new float[count];
            for (var i = 0; i < count; i++)
            {
                var at = start + i * stride;
                values[i] = componentType switch
                {
                    5126 => BitConverter.ToSingle(_bin, at),
                    5125 => BitConverter.ToUInt32(_bin, at),
                    5123 => normalized ? BitConverter.ToUInt16(_bin, at) / 65535f : BitConverter.ToUInt16(_bin, at),
                    5122 => normalized ? Math.Max(BitConverter.ToInt16(_bin, at) / 32767f, -1f) : BitConverter.ToInt16(_bin, at),
                    5121 => normalized ? _bin[at] / 255f : _bin[at],
                    _ => normalized ? Math.Max((sbyte)_bin[at] / 127f, -1f) : (sbyte)_bin[at],
                };
            }
            return values;
        }
    }
}
