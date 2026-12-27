using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Zetta3D.Runtime
{
    /// <summary>
    /// RUNS A DRESSED CHARACTER'S GARMENT CLOTH — the same cloth as zetta3d.ai's preview (a port of its
    /// <c>lib/outfit/cloth-runtime.ts</c>), not Unity's built-in Cloth. Put on the character's root by
    /// <b>GameObject › Zetta 3D › Set Up Garment Cloth</b>, with the <see cref="ZettaClothData"/> made there.
    ///
    /// WHY NOT UNITY'S CLOTH (witch #1161, Aryan 2026-12-19: "we need to really fix this"): Unity's cloth meets at most 16
    /// capsules and pushes a point out of one by its nearest side. Capsules cover too little of a body (four in ten of the
    /// skin under the witch's robe was more than 3 cm outside the 16 nearest), and a knee lifting through the robe left the
    /// robe's front behind the thigh. This cloth keeps the garment out of the body's own shape (a hull per bone, 64 sides)
    /// and out by the side it came in by — as the preview does.
    ///
    /// THE BODY'S REAL SKIN (Aryan, 2026-12-27: "so then we prevent poking at any level"): the hulls are rounder than the body
    /// where a joint bends, and a mesh cannot be skinned to handles 3.6 cm apart without some of it cutting through a knee. So
    /// the cloth also stays on the outside of the skin itself, as it is bent now, and under what lies over it
    /// (<see cref="ClothSkin"/>), and the garment is drawn point by point, each one looked at (<see cref="ClothDraw"/>,
    /// <see cref="ClothCover"/>). How much of that is done is <see cref="skinContact"/>.
    ///
    /// Each frame, after the animation (<see cref="LateUpdate"/>): where the bones carry each of the garment's handles, one
    /// step of the solver, and the garment's copy drawn where the handles are. The garment's own renderer is hidden while
    /// this runs; turn the component off and it is back as it was.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("Zetta 3D/Zetta Garment Cloth")]
    public sealed class ZettaClothRuntime : MonoBehaviour
    {
        [Tooltip("The cloth made from the outfit by Set Up Garment Cloth.")]
        public ZettaClothData data;

        /// <summary>How closely the cloth keeps to the body's real skin, besides its solids.</summary>
        public enum SkinContact
        {
            /// <summary>Full, and Light on a phone or a tablet.</summary>
            Automatic,
            Full,
            Light,
            Off,
        }

        [Tooltip("How closely the cloth keeps to the body's real skin, to keep knees and elbows from coming through it. Automatic: Full, and Light on phones and tablets. Off is the fastest, and skin can show where a joint bends.")]
        public SkinContact skinContact = SkinContact.Automatic;

        /// <summary>What <see cref="skinContact"/> comes to on this device: Full, Light or Off.</summary>
        public SkinContact SkinInUse => skinContact != SkinContact.Automatic ? skinContact : Application.isMobilePlatform ? SkinContact.Light : SkinContact.Full;

        sealed class Running
        {
            public ZettaClothData.Part Part;
            public ClothRig Rig;
            public ClothXpbd Sim;
            public SkinnedMeshRenderer Source;
            public Transform[] Bones;
            public Matrix4x4[] Bindposes;
            public int[] Used;
            public Matrix4x4[] Skin;
            public Quaternion[] BoneTurn;
            public Transform[] SolidBones;
            public float[] Solids;
            /// <summary>The body's arms, where this cloth is kept on the body's side of them, and their probes now; null where it is not.</summary>
            public ClothArms Arms;
            public float[] ArmsNow;
            public float[] Base;
            public Quaternion[] Carried;
            public float Scale = 1f;
            public Transform Holder;
            public Renderer Drawn;

            /// <summary>What its handles are tied to: what lies over it first, the skin last. Empty without skin contact.</summary>
            public readonly List<ClothTies> Ties = new List<ClothTies>();
            /// <summary>The bones that carry that skin, and the matrix each carries it by now.</summary>
            public Transform[] SkinBones;
            public Matrix4x4[] SkinPoses;
            public float[] SkinNow;

            /// <summary>The garment drawn point by point, and the last pass over those points. Null: it is skinned to its handles.</summary>
            public ClothDraw Points;
            public ClothCover Cover;
            public float[] HandlesNow;
            public Mesh Mesh;
            public Vector3[] Vertices, Normals;
            public bool HasTangents;

            /// <summary>The handles as bones, for a garment that is skinned to them.</summary>
            public Transform[] Handles;
        }

        readonly List<Running> _running = new List<Running>();
        bool _built;
        bool _fresh;
        /// <summary>The <see cref="skinContact"/> the running cloth was made with.</summary>
        SkinContact _made;
        ClothBones _bones;

        /// <summary>How many garment parts are running.</summary>
        public int RunningParts => _running.Count;

        void OnEnable()
        {
            if (!_built) Build();
            Show(true);
            _fresh = true;
        }

        void OnDisable() => Show(false);

        void OnDestroy() => Clear();

        void Show(bool cloth)
        {
            foreach (var run in _running)
            {
                if (run.Source != null) run.Source.enabled = !cloth;
                if (run.Drawn != null) run.Drawn.enabled = cloth;
            }
        }

        void Clear()
        {
            foreach (var run in _running)
            {
                if (run.Source != null) run.Source.enabled = true;
                if (run.Holder != null)
                {
                    // Gone at the end of the frame; out of the character now, so it is not read as part of it.
                    run.Holder.gameObject.SetActive(false);
                    run.Holder.SetParent(null, false);
                    Destroy(run.Holder.gameObject);
                }
                if (run.Mesh != null) Destroy(run.Mesh);
            }
            _running.Clear();
        }

        /// <summary>Puts the cloth back on the body, hanging and still — after a teleport, or a cut to another clip.</summary>
        public void ResetCloth() => _fresh = true;

        void Build()
        {
            _built = true;
            _made = SkinInUse;
            if (data == null) return;
            _bones = new ClothBones(transform);
            // The ones worn underneath first: a garment over another meets it where it was just drawn.
            var drawnAt = new Dictionary<int, ClothDrawn>();
            foreach (var number in Order(data.parts))
            {
                var part = data.parts[number];
                if (part == null || part.count < 3 || part.drawn == null) continue;
                var source = Find(part.mesh) is Transform at ? at.GetComponent<SkinnedMeshRenderer>() : null;
                if (source == null || source.bones == null || source.bones.Length == 0)
                {
                    Debug.LogWarning($"[Zetta 3D] {name}: the garment \"{part.garment}\" was not found as it was set up ({part.mesh}) — set its cloth up again.", this);
                    continue;
                }
                var bones = source.bones;
                var bindposes = part.bindposes != null && part.bindposes.Length == bones.Length ? part.bindposes : source.sharedMesh.bindposes;
                var solids = new List<ClothSolid>();
                var kept = new List<Transform>();
                for (var c = 0; c < part.solids.Count; c++)
                {
                    var bone = Find(part.solids[c].bone);
                    if (bone == null) continue;
                    solids.Add(part.solids[c]);
                    kept.Add(bone);
                }
                var rig = part.Rig();
                var feel = new ClothFeel
                {
                    Metre = Metre(),
                    Stiffness = part.stiffness,
                    Bending = part.bending,
                    Damping = part.damping,
                    Friction = part.friction,
                    Gravity = part.gravity,
                    G = data.g,
                    MaxDistance = part.maxDistance * RootScale(),
                };
                var run = new Running
                {
                    Part = part,
                    Rig = rig,
                    Source = source,
                    Bones = bones,
                    Bindposes = bindposes,
                    Skin = new Matrix4x4[bones.Length],
                    BoneTurn = new Quaternion[bones.Length],
                    SolidBones = kept.ToArray(),
                    Solids = new float[kept.Count * 16],
                    Base = new float[rig.Count * 3],
                    Carried = new Quaternion[rig.Count],
                };
                var used = new HashSet<int>();
                for (var k = 0; k < rig.Shares.Length; k++)
                    if (rig.Shares[k] > 0 && rig.Bones[k] < bones.Length)
                        used.Add(rig.Bones[k]);
                run.Used = new List<int>(used).ToArray();
                Carry(run);
                var unit = run.Scale;
                var arms = ArmsFor(run);
                var surfaces = _made != SkinContact.Off ? SkinFor(run, drawnAt) : null;
                run.Sim = new ClothXpbd(rig, feel, solids, unit, part.freedom != null && part.freedom.Length == rig.Count ? part.freedom : null, arms, surfaces);
                if (part.madeOutside != null && kept.Count == part.solids.Count && part.madeOutside.Length == part.solids.Count * rig.Count)
                    run.Sim.SetMadeOutside(part.madeOutside);

                var holder = new GameObject($"{source.name} (Zetta cloth)") { layer = source.gameObject.layer };
                holder.transform.SetParent(transform, false);
                run.Holder = holder.transform;
                if (surfaces != null && DrawByPoints(run, Metre() / unit)) drawnAt[number] = run.Points.Scene;
                else DrawByHandles(run);
                var drawn = run.Drawn;
                drawn.sharedMaterials = source.sharedMaterials;
                drawn.shadowCastingMode = source.shadowCastingMode;
                drawn.receiveShadows = source.receiveShadows;
                drawn.lightProbeUsage = source.lightProbeUsage;
                drawn.reflectionProbeUsage = source.reflectionProbeUsage;
                drawn.renderingLayerMask = source.renderingLayerMask;
                _running.Add(run);
            }
            if (_running.Count == 0 && data.parts.Count > 0)
                Debug.LogWarning($"[Zetta 3D] {name}: no garment cloth could be started — set it up again (GameObject › Zetta 3D › Set Up Garment Cloth).", this);
        }

        /// <summary>The cloths' numbers, each after the ones it is worn over.</summary>
        static List<int> Order(List<ZettaClothData.Part> parts)
        {
            var order = new List<int>();
            var seen = new HashSet<int>();
            void Add(int number)
            {
                if (number < 0 || number >= parts.Count || !seen.Add(number)) return;
                if (parts[number]?.over != null)
                    foreach (var under in parts[number].over) Add(under);
                order.Add(number);
            }
            for (var number = 0; number < parts.Count; number++) Add(number);
            return order;
        }

        /// <summary>The skin a garment's handles stay on the outside of, as it was worked out when the cloth was set up. Null when it has none.</summary>
        ClothSurfaces SkinFor(Running run, Dictionary<int, ClothDrawn> drawnAt)
        {
            var contact = run.Part.contact;
            var kept = ClothContactData.Unpack(_made == SkinContact.Light ? contact?.light : contact?.full);
            if (kept == null || kept.UnderTies.made.Length != run.Rig.Count * ClothTies.Each) return null;
            ClothDrawn DrawnAt(int number) => drawnAt.TryGetValue(number, out var drawn) ? drawn : null;
            if (kept.Over != null) run.Ties.Add(new ClothTies(new ClothSkin(kept.Over, DrawnAt), kept.OverTies));
            run.Ties.Add(new ClothTies(new ClothSkin(kept.Under, DrawnAt), kept.UnderTies));
            run.SkinBones = Array.ConvertAll(contact.bones, Find);
            run.SkinPoses = contact.poses;
            run.SkinNow = new float[contact.bones.Length * 16];
            // Every solid of an outfit is made from the body's skin.
            var solids = new byte[run.SolidBones.Length];
            for (var c = 0; c < solids.Length; c++) solids[c] = 1;
            return new ClothSurfaces { Ties = run.Ties, Solids = solids };
        }

        /// <summary>Draws a garment point by point, and looks each point over. False for one that cannot be: a cord, with no triangle in its net.</summary>
        bool DrawByPoints(Running run, double metre)
        {
            var made = run.Part.drawn;
            if (!made.isReadable) return false;
            var points = Flat(made.vertices);
            var normals = made.HasVertexAttribute(VertexAttribute.Normal) ? Flat(made.normals) : null;
            var rig = run.Rig;
            // Its handles, the heaviest first: that one is the one it is drawn by.
            var weights = made.boneWeights;
            rig.Own = new int[weights.Length];
            rig.NearHandles = new int[weights.Length * ClothRig.Near];
            rig.Weights = new float[weights.Length * ClothRig.Near];
            for (var i = 0; i < weights.Length; i++)
            {
                var w = weights[i];
                var o = i * ClothRig.Near;
                rig.Own[i] = rig.NearHandles[o] = w.boneIndex0;
                rig.NearHandles[o + 1] = w.boneIndex1;
                rig.NearHandles[o + 2] = w.boneIndex2;
                rig.NearHandles[o + 3] = w.boneIndex3;
                rig.Weights[o] = w.weight0;
                rig.Weights[o + 1] = w.weight1;
                rig.Weights[o + 2] = w.weight2;
                rig.Weights[o + 3] = w.weight3;
            }
            run.Points = ClothDraw.Create(rig, points, normals);
            if (run.Points == null) return false;
            run.Cover = new ClothCover(rig, points, made.triangles, run.Ties, metre, run.Sim.Pressed, _made == SkinContact.Light ? ClothCoverLimits.Light : ClothCoverLimits.Full);
            run.HandlesNow = new float[rig.Count * 16];

            var mesh = Instantiate(made);
            mesh.name = made.name;
            mesh.ClearBlendShapes();
            mesh.boneWeights = null;
            mesh.bindposes = Array.Empty<Matrix4x4>();
            mesh.MarkDynamic();
            run.Mesh = mesh;
            run.Vertices = new Vector3[mesh.vertexCount];
            run.Normals = normals != null ? new Vector3[mesh.vertexCount] : null;
            run.HasTangents = mesh.HasVertexAttribute(VertexAttribute.Tangent);
            run.Holder.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var drawn = run.Holder.gameObject.AddComponent<MeshRenderer>();
            drawn.probeAnchor = run.Source.probeAnchor != null ? run.Source.probeAnchor : run.Source.rootBone;
            // What moves is the mesh, not the object: motion vectors made from the object would be wrong.
            drawn.motionVectorGenerationMode = MotionVectorGenerationMode.Camera;
            run.Drawn = drawn;
            return true;
        }

        /// <summary>Draws a garment skinned to its handles, each of them a bone.</summary>
        static void DrawByHandles(Running run)
        {
            run.Handles = new Transform[run.Rig.Count];
            for (var n = 0; n < run.Handles.Length; n++)
            {
                run.Handles[n] = new GameObject($"handle {n}").transform;
                run.Handles[n].SetParent(run.Holder, false);
            }
            var drawn = run.Holder.gameObject.AddComponent<SkinnedMeshRenderer>();
            drawn.sharedMesh = run.Part.drawn;
            drawn.bones = run.Handles;
            drawn.rootBone = run.Holder;
            drawn.quality = SkinQuality.Bone4;
            drawn.updateWhenOffscreen = true;
            run.Drawn = drawn;
        }

        static float[] Flat(Vector3[] list)
        {
            var flat = new float[list.Length * 3];
            for (var i = 0; i < list.Length; i++)
            {
                flat[i * 3] = list[i].x;
                flat[i * 3 + 1] = list[i].y;
                flat[i * 3 + 2] = list[i].z;
            }
            return flat;
        }

        void LateUpdate()
        {
            // Changed while it runs: a menu of the game's own, or the Inspector.
            if (_made != SkinInUse)
            {
                Clear();
                Build();
                Show(true);
                _fresh = true;
            }
            if (_running.Count == 0) return;
            var ground = Ground();
            var dt = Time.deltaTime;
            foreach (var run in _running)
            {
                if (run.Arms == null) continue;
                _bones.Read();
                break;
            }
            var metre = Metre();
            foreach (var run in _running)
            {
                Carry(run);
                run.Arms?.Read(_bones.Places, metre, run.ArmsNow);
                foreach (var ties in run.Ties) ties.Skin.Pose(run.SkinNow, _fresh);
                if (_fresh) run.Sim.Reset(run.Base, run.Solids, ground, run.ArmsNow);
                else run.Sim.Advance(dt, run.Base, run.Solids, ground, run.ArmsNow);
                if (_fresh) run.Cover?.Forget();
                if (run.Points != null) DrawPoints(run, _fresh ? 0 : dt);
                else DrawHandles(run);
            }
            _fresh = false;
        }

        /// <summary>The arms a garment is kept under, by where the bones were as it was made; null for a body with none, or a garment worn over them.</summary>
        ClothUnderArms ArmsFor(Running run)
        {
            var arms = _bones.Arms(run.Rig, run.Bones, run.Bindposes, Metre(), out var under);
            if (under == null) return null;
            run.Arms = arms;
            run.ArmsNow = new float[arms.Count * ClothArms.Probe];
            var solids = new byte[run.SolidBones.Length];
            for (var c = 0; c < solids.Length; c++)
            {
                var bone = _bones.IndexOf(run.SolidBones[c]);
                solids[c] = bone >= 0 && arms.IsLowerArm(bone) ? (byte)1 : (byte)0;
            }
            return new ClothUnderArms { Under = under, Solids = solids, Count = arms.Count };
        }

        /// <summary>Where the body's bones carry every handle now, and where the solids and the skin are.</summary>
        void Carry(Running run)
        {
            for (var c = 0; c < run.SolidBones.Length; c++)
            {
                var m = run.SolidBones[c].localToWorldMatrix;
                for (var i = 0; i < 16; i++) run.Solids[c * 16 + i] = m[i];
            }
            for (var b = 0; run.SkinBones != null && b < run.SkinBones.Length; b++)
            {
                var bone = run.SkinBones[b];
                var m = bone != null ? bone.localToWorldMatrix * run.SkinPoses[b] : transform.localToWorldMatrix;
                for (var i = 0; i < 16; i++) run.SkinNow[b * 16 + i] = m[i];
            }
            for (var u = 0; u < run.Used.Length; u++)
            {
                var b = run.Used[u];
                var bone = run.Bones[b];
                run.Skin[b] = bone != null ? bone.localToWorldMatrix * run.Bindposes[b] : run.Holder != null ? run.Holder.localToWorldMatrix : transform.localToWorldMatrix;
                var scale = TurnOf(run.Skin[b], out run.BoneTurn[b]);
                if (u == 0) run.Scale = scale > 1e-20f ? scale : 1f;
            }
            var rig = run.Rig;
            for (var n = 0; n < rig.Count; n++)
            {
                double rx = rig.Rest[n * 3], ry = rig.Rest[n * 3 + 1], rz = rig.Rest[n * 3 + 2];
                double x = 0, y = 0, z = 0, qx = 0, qy = 0, qz = 0, qw = 0;
                for (var k = n * ClothRig.Carried; k < n * ClothRig.Carried + ClothRig.Carried; k++)
                {
                    double share = rig.Shares[k];
                    if (share <= 0) continue;
                    var b = rig.Bones[k];
                    var e = run.Skin[b];
                    x += share * (e.m00 * rx + e.m01 * ry + e.m02 * rz + e.m03);
                    y += share * (e.m10 * rx + e.m11 * ry + e.m12 * rz + e.m13);
                    z += share * (e.m20 * rx + e.m21 * ry + e.m22 * rz + e.m23);
                    // The bones' turns, blended: each the same way round as those before it.
                    var t = run.BoneTurn[b];
                    var way = qx * t.x + qy * t.y + qz * t.z + qw * t.w < 0 ? -share : share;
                    qx += way * t.x;
                    qy += way * t.y;
                    qz += way * t.z;
                    qw += way * t.w;
                }
                var size = Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                run.Carried[n] = size > 1e-9 ? new Quaternion((float)(qx / size), (float)(qy / size), (float)(qz / size), (float)(qw / size)) : Quaternion.identity;
                run.Base[n * 3] = (float)x;
                run.Base[n * 3 + 1] = (float)y;
                run.Base[n * 3 + 2] = (float)z;
            }
        }

        /// <summary>Puts every point of the garment on the handles, and out of the skin. <paramref name="dt"/>: seconds since the last time.</summary>
        void DrawPoints(Running run, double dt)
        {
            var sim = run.Sim;
            var rest = run.Rig.Rest;
            var to = run.HandlesNow;
            double s = run.Scale;
            for (var n = 0; n < run.Rig.Count; n++)
            {
                // A handle's whole turn: as the bones carry it, then as the cloth has turned from there.
                double ax = sim.Turn[n * 4], ay = sim.Turn[n * 4 + 1], az = sim.Turn[n * 4 + 2], aw = sim.Turn[n * 4 + 3];
                var carried = run.Carried[n];
                double bx = carried.x, by = carried.y, bz = carried.z, bw = carried.w;
                var x = ax * bw + aw * bx + ay * bz - az * by;
                var y = ay * bw + aw * by + az * bx - ax * bz;
                var z = az * bw + aw * bz + ax * by - ay * bx;
                var w = aw * bw - ax * bx - ay * by - az * bz;
                var o = n * 16;
                to[o] = (float)((1 - 2 * (y * y + z * z)) * s);
                to[o + 1] = (float)(2 * (x * y + w * z) * s);
                to[o + 2] = (float)(2 * (x * z - w * y) * s);
                to[o + 4] = (float)(2 * (x * y - w * z) * s);
                to[o + 5] = (float)((1 - 2 * (x * x + z * z)) * s);
                to[o + 6] = (float)(2 * (y * z + w * x) * s);
                to[o + 8] = (float)(2 * (x * z + w * y) * s);
                to[o + 9] = (float)(2 * (y * z - w * x) * s);
                to[o + 10] = (float)((1 - 2 * (x * x + y * y)) * s);
                double rx = rest[n * 3], ry = rest[n * 3 + 1], rz = rest[n * 3 + 2];
                to[o + 12] = (float)(sim.At[n * 3] - (to[o] * rx + to[o + 4] * ry + to[o + 8] * rz));
                to[o + 13] = (float)(sim.At[n * 3 + 1] - (to[o + 1] * rx + to[o + 5] * ry + to[o + 9] * rz));
                to[o + 14] = (float)(sim.At[n * 3 + 2] - (to[o + 2] * rx + to[o + 6] * ry + to[o + 10] * rz));
                to[o + 15] = 1;
            }
            run.Points.Update(sim.At, to);
            var scene = run.Points.Scene;
            run.Cover.Settle(scene.At, s, dt);

            // From the scene into the copy's own space.
            var e = run.Holder.worldToLocalMatrix;
            var vertices = run.Vertices;
            for (var i = 0; i < vertices.Length; i++) vertices[i] = e.MultiplyPoint3x4(new Vector3(scene.At[i * 3], scene.At[i * 3 + 1], scene.At[i * 3 + 2]));
            run.Mesh.SetVertices(vertices);
            if (run.Normals != null)
            {
                var normals = run.Normals;
                for (var i = 0; i < normals.Length; i++) normals[i] = e.MultiplyVector(new Vector3(scene.Normal[i * 3], scene.Normal[i * 3 + 1], scene.Normal[i * 3 + 2])).normalized;
                run.Mesh.SetNormals(normals);
            }
            if (run.HasTangents) run.Mesh.RecalculateTangents();
            run.Mesh.RecalculateBounds();
        }

        /// <summary>Puts every handle where the solver has it: its turn as the bones carry it, then as the cloth has turned from there.</summary>
        static void DrawHandles(Running run)
        {
            var sim = run.Sim;
            var holderScale = run.Holder.lossyScale.x;
            var local = Vector3.one * (run.Scale / (Mathf.Abs(holderScale) > 1e-12f ? holderScale : 1f));
            for (var n = 0; n < run.Rig.Count; n++)
            {
                var turned = new Quaternion(sim.Turn[n * 4], sim.Turn[n * 4 + 1], sim.Turn[n * 4 + 2], sim.Turn[n * 4 + 3]) * run.Carried[n];
                var handle = run.Handles[n];
                handle.SetPositionAndRotation(new Vector3(sim.At[n * 3], sim.At[n * 3 + 1], sim.At[n * 3 + 2]), turned);
                handle.localScale = local;
            }
        }

        float RootScale()
        {
            var s = transform.lossyScale.x;
            return Mathf.Abs(s) > 1e-12f ? Mathf.Abs(s) : 1f;
        }

        double Metre() => RootScale() / (data != null && data.metersPerUnit > 0 ? data.metersPerUnit : 1.0);

        double Ground() => data != null && data.hasGround ? transform.position.y + data.ground * transform.lossyScale.y : double.NegativeInfinity;

        /// <summary>A transform by its path from this one ("" is this one).</summary>
        Transform Find(string path) => string.IsNullOrEmpty(path) ? transform : transform.Find(path);

        /// <summary>The turn of a matrix that is a turn and one scale; returns the scale (cloth-runtime.ts › turnOf).</summary>
        static float TurnOf(Matrix4x4 m, out Quaternion turn)
        {
            var det = (double)m.m00 * ((double)m.m11 * m.m22 - (double)m.m21 * m.m12)
                      - (double)m.m01 * ((double)m.m10 * m.m22 - (double)m.m20 * m.m12)
                      + (double)m.m02 * ((double)m.m10 * m.m21 - (double)m.m20 * m.m11);
            var scale = Math.Cbrt(Math.Abs(det));
            var s = scale > 1e-20 ? 1 / scale : 0;
            double m11 = m.m00 * s, m21 = m.m10 * s, m31 = m.m20 * s;
            double m12 = m.m01 * s, m22 = m.m11 * s, m32 = m.m21 * s;
            double m13 = m.m02 * s, m23 = m.m12 * s, m33 = m.m22 * s;
            var trace = m11 + m22 + m33;
            double x, y, z, w;
            if (trace > 0)
            {
                var k = 0.5 / Math.Sqrt(trace + 1);
                w = 0.25 / k;
                x = (m32 - m23) * k;
                y = (m13 - m31) * k;
                z = (m21 - m12) * k;
            }
            else if (m11 > m22 && m11 > m33)
            {
                var k = 2 * Math.Sqrt(1 + m11 - m22 - m33);
                w = (m32 - m23) / k;
                x = 0.25 * k;
                y = (m12 + m21) / k;
                z = (m13 + m31) / k;
            }
            else if (m22 > m33)
            {
                var k = 2 * Math.Sqrt(1 + m22 - m11 - m33);
                w = (m13 - m31) / k;
                x = (m12 + m21) / k;
                y = 0.25 * k;
                z = (m23 + m32) / k;
            }
            else
            {
                var k = 2 * Math.Sqrt(1 + m33 - m11 - m22);
                w = (m21 - m12) / k;
                x = (m13 + m31) / k;
                y = (m23 + m32) / k;
                z = 0.25 * k;
            }
            var size = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (size == 0) size = 1;
            turn = new Quaternion((float)(x / size), (float)(y / size), (float)(z / size), (float)(w / size));
            return (float)scale;
        }
    }
}
