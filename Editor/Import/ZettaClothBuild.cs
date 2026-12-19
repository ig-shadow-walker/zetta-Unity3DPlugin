using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Zetta3D.Editor
{
    /// <summary>
    /// Turns an outfit config (<c>&lt;name&gt;.outfit.json</c>, or the one the library keeps with a dressed model) into the same
    /// <see cref="UnityClothFile"/> zetta3d.ai writes when a download is for Unity. A port of the website's
    /// <c>lib/outfit/platforms.ts</c> (<c>toUnity</c> and <c>maxDistances</c>) — keep the two the same.
    ///
    /// It works on the model as Unity imported it: glTFast keeps a primitive's vertex order, so a point's index here is its
    /// index in the GLB (what <c>pinnedVertices</c> and the painted freedom count in); its positions are mirrored in X,
    /// which changes no distance along the garment.
    /// </summary>
    public static class ZettaClothBuild
    {
        /// <summary>How far a free point may hang from its nearest held point, as a share of the way it is measured.</summary>
        const float Reach = 0.9f;
        const float Gravity = 9.81f;
        /// <summary>A point painted at or below this is held to the body (the website's FREEDOM_HELD).</summary>
        const float FreedomHeld = 0.02f;
        /// <summary>A point painted at or above this is fully free (FREEDOM_FULL).</summary>
        const float FreedomFull = 0.995f;

        /// <summary>
        /// The Unity cloth file for <paramref name="config"/> on the model <paramref name="root"/>. <paramref name="glbPath"/>,
        /// when it is the model's .glb, gives the painted freedom; without it each garment is held where its rule holds it.
        /// What could not be done goes into <paramref name="notes"/>.
        /// </summary>
        public static UnityClothFile FromOutfit(OutfitConfig config, GameObject root, string glbPath, List<string> notes)
        {
            var glb = ZettaGlbFreedom.Open(glbPath);
            var colliders = (config.Colliders ?? new List<JObject>()).Select(UnityCollider).Where(c => c != null).ToList();
            var file = new UnityClothFile { MetersPerUnit = config.MetersPerUnit > 0 ? config.MetersPerUnit : 1f, Colliders = colliders };

            foreach (var garment in config.Garments ?? new List<OutfitConfig.Garment>())
            {
                if (garment.Attach != "cloth") continue;
                var fabric = garment.Cloth ?? new OutfitConfig.Fabric();
                var gravity = fabric.Gravity ?? 1f;
                foreach (var part in garment.Parts ?? new List<OutfitConfig.GarmentPart>())
                {
                    var entry = new UnityClothFile.Part
                    {
                        Garment = garment.Name,
                        Mesh = part.Mesh,
                        Settings = new UnityClothFile.Settings
                        {
                            StretchingStiffness = fabric.Stiffness ?? 1f,
                            BendingStiffness = fabric.Bending ?? 0f,
                            Damping = fabric.Damping ?? 0f,
                            Friction = fabric.Friction ?? 0.5f,
                            UseGravity = gravity > 0,
                            // Unity's cloth knows only full gravity or none: the rest is made up by a push upwards (m/s²).
                            ExternalAcceleration = new[] { 0f, gravity > 0 ? (1f - gravity) * Gravity : 0f, 0f },
                            UseTethers = true,
                        },
                        MassKg = fabric.Mass,
                        CapsuleColliders = Enumerable.Range(0, colliders.Count).ToList(),
                    };

                    var renderer = ZettaCloth.FindRenderer(root, part.Mesh);
                    var mesh = renderer != null ? renderer.sharedMesh : null;
                    if (mesh == null)
                    {
                        notes?.Add($"{garment.Name}: no skinned mesh named \"{part.Mesh}\" in the model.");
                        file.Cloth.Add(entry);
                        continue;
                    }

                    float[] freedom = null;
                    if (glb != null)
                    {
                        freedom = glb.Freedom(part.Mesh, out var glbCount);
                        if (freedom != null && (glbCount != mesh.vertexCount || freedom.Length != mesh.vertexCount))
                        {
                            notes?.Add($"{garment.Name}: the painted cloth freedom was left out — the GLB's points and Unity's do not line up.");
                            freedom = null;
                        }
                    }
                    entry.MaxDistance = MaxDistances(mesh.vertices, mesh.triangles, freedom, part.PinnedVertices, fabric.MaxDistance ?? 0f);
                    file.Cloth.Add(entry);
                }
            }
            return file;
        }

        static bool IsPainted(float value) => value < 1f;

        static bool HeldPoint(float[] freedom, int i, bool rule)
        {
            if (freedom == null || !IsPainted(freedom[i])) return rule;
            return freedom[i] <= FreedomHeld;
        }

        static float FreedomNow(float[] freedom, int i, bool rule)
        {
            if (freedom == null || !IsPainted(freedom[i])) return rule ? 0f : 1f;
            return freedom[i] >= FreedomFull ? 1f : Mathf.Max(0f, freedom[i]);
        }

        /// <summary>
        /// Each point's max distance (mesh units, mesh order): 0 where held, else its distance along the garment from the
        /// nearest held point × <see cref="Reach"/> × its freedom, capped by <paramref name="cap"/> (0: no cap). Points that no
        /// held point reaches, and every point when nothing is held, get <paramref name="cap"/> — or the garment's size with no cap.
        /// </summary>
        public static float[] MaxDistances(Vector3[] positions, int[] triangles, float[] freedom, IList<int> pinned, float cap)
        {
            var count = positions.Length;
            var output = new float[count];
            if (count == 0) return output;

            // One node per place: a seam's two copies of a point are one point of the cloth.
            var bounds = new Bounds(positions[0], Vector3.zero);
            foreach (var p in positions) bounds.Encapsulate(p);
            var size = bounds.size.magnitude;
            if (size <= 0f) size = 1f;
            var grain = size * 1e-5;
            var node = new int[count];
            var where = new Dictionary<(long, long, long), int>();
            for (var i = 0; i < count; i++)
            {
                var p = positions[i];
                var key = ((long)Math.Round(p.x / grain), (long)Math.Round(p.y / grain), (long)Math.Round(p.z / grain));
                if (!where.TryGetValue(key, out var n))
                {
                    n = where.Count;
                    where[key] = n;
                }
                node[i] = n;
            }
            var nodes = where.Count;
            var at = new Vector3[nodes];
            for (var i = 0; i < count; i++) at[node[i]] = positions[i];

            var links = new List<int>[nodes];
            for (var n = 0; n < nodes; n++) links[n] = new List<int>();
            void Link(int a, int b)
            {
                if (a == b) return;
                links[a].Add(b);
                links[b].Add(a);
            }
            if (triangles != null && triangles.Length >= 3)
            {
                for (var t = 0; t + 2 < triangles.Length; t += 3)
                {
                    var a = node[triangles[t]];
                    var b = node[triangles[t + 1]];
                    var c = node[triangles[t + 2]];
                    Link(a, b);
                    Link(b, c);
                    Link(c, a);
                }
            }

            // Held: by the garment's rule unless painted, and painted Hold — painted Free lets go of the rule.
            var rule = new bool[count];
            if (pinned != null)
                foreach (var i in pinned)
                    if (i >= 0 && i < count) rule[i] = true;
            var held = new bool[nodes];
            var anyHeld = false;
            for (var i = 0; i < count; i++)
            {
                if (!HeldPoint(freedom, i, rule[i])) continue;
                held[node[i]] = true;
                anyHeld = true;
            }

            var far = cap > 0f ? cap : size;
            if (!anyHeld)
            {
                for (var i = 0; i < count; i++) output[i] = far;
                return output;
            }

            // Distance along the garment from the nearest held point (Dijkstra from every held point at once).
            var dist = new double[nodes];
            var heap = new MinHeap();
            for (var n = 0; n < nodes; n++)
            {
                dist[n] = double.PositiveInfinity;
                if (!held[n]) continue;
                dist[n] = 0;
                heap.Push(0, n);
            }
            while (heap.Count > 0)
            {
                var (d, n) = heap.Pop();
                if (d > dist[n]) continue;
                foreach (var m in links[n])
                {
                    var next = d + Vector3.Distance(at[m], at[n]);
                    if (next >= dist[m]) continue;
                    dist[m] = next;
                    heap.Push(next, m);
                }
            }

            for (var i = 0; i < count; i++)
            {
                var n = node[i];
                if (held[n]) continue;
                var reach = double.IsInfinity(dist[n]) ? far : (float)(dist[n] * Reach);
                output[i] = Mathf.Min(far, reach) * FreedomNow(freedom, i, false);
            }
            return output;
        }

        /*
         * UNITY'S SPACE: glTFast mirrors X to turn glTF's right hand into Unity's left — a point (x, y, z) becomes (−x, y, z)
         * and a turn (x, y, z, w) becomes (x, −y, −z, w); a bone's own space is mirrored the same way. Units stay the GLB's.
         */
        static Vector3 UnityPoint(JToken point) =>
            point is JArray a && a.Count >= 3 ? new Vector3(-(float)a[0], (float)a[1], (float)a[2]) : Vector3.zero;

        /// <summary>A capsule collider of the config, as a child of its bone holding a CapsuleCollider along its own Y. Hulls are left out.</summary>
        static UnityClothFile.Collider UnityCollider(JObject collider)
        {
            if (collider == null || (string)collider["shape"] != "capsule") return null;
            var bone = (string)collider["bone"];
            if (string.IsNullOrEmpty(bone)) return null;
            var start = UnityPoint(collider["start"]);
            var end = UnityPoint(collider["end"]);
            var radius = (float?)collider["radius"] ?? 0f;
            var centre = (start + end) / 2f;
            var length = Vector3.Distance(start, end);

            // The turn that points the capsule's Y axis from start to end.
            var turn = Quaternion.identity;
            if (length > 1e-9f)
            {
                var u = (end - start) / length;
                var w = 1f + u.y;
                var q = w < 1e-9f ? new Vector4(1, 0, 0, 0) : new Vector4(u.z, 0, -u.x, w);
                q /= q.magnitude;
                turn = new Quaternion(q.x, q.y, q.z, q.w);
            }
            return new UnityClothFile.Collider
            {
                Bone = bone,
                LocalPosition = new[] { centre.x, centre.y, centre.z },
                LocalRotation = new[] { turn.x, turn.y, turn.z, turn.w },
                Capsule = new UnityClothFile.Capsule { Direction = 1, Radius = radius, Height = length + 2f * radius },
            };
        }

        sealed class MinHeap
        {
            readonly List<(double d, int n)> _items = new List<(double, int)>();
            public int Count => _items.Count;

            public void Push(double d, int n)
            {
                _items.Add((d, n));
                var i = _items.Count - 1;
                while (i > 0)
                {
                    var up = (i - 1) >> 1;
                    if (_items[up].d <= _items[i].d) break;
                    (_items[up], _items[i]) = (_items[i], _items[up]);
                    i = up;
                }
            }

            public (double d, int n) Pop()
            {
                var top = _items[0];
                var last = _items[_items.Count - 1];
                _items.RemoveAt(_items.Count - 1);
                if (_items.Count == 0) return top;
                _items[0] = last;
                var i = 0;
                for (;;)
                {
                    var l = i * 2 + 1;
                    var r = l + 1;
                    var m = i;
                    if (l < _items.Count && _items[l].d < _items[m].d) m = l;
                    if (r < _items.Count && _items[r].d < _items[m].d) m = r;
                    if (m == i) break;
                    (_items[m], _items[i]) = (_items[i], _items[m]);
                    i = m;
                }
                return top;
            }
        }
    }
}
