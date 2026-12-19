using System.Collections.Generic;
using UnityEngine;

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
    /// Each frame, after the animation (<see cref="LateUpdate"/>): where the bones carry each of the garment's handles, one
    /// step of the solver, and each handle's place and turn written to a bone the garment's copy is skinned to. The
    /// garment's own renderer is hidden while this runs; turn the component off and it is back as it was.
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [DisallowMultipleComponent]
    [AddComponentMenu("Zetta 3D/Zetta Garment Cloth")]
    public sealed class ZettaClothRuntime : MonoBehaviour
    {
        [Tooltip("The cloth made from the outfit by Set Up Garment Cloth.")]
        public ZettaClothData data;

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
            public float[] Base;
            public Quaternion[] Carried;
            public float Scale = 1f;
            public Transform Holder;
            public Transform[] Handles;
            public SkinnedMeshRenderer Drawn;
        }

        readonly List<Running> _running = new List<Running>();
        bool _built;
        bool _fresh;

        /// <summary>How many garment parts are running.</summary>
        public int RunningParts => _running.Count;

        void OnEnable()
        {
            if (!_built) Build();
            foreach (var run in _running)
            {
                if (run.Source != null) run.Source.enabled = false;
                if (run.Drawn != null) run.Drawn.enabled = true;
            }
            _fresh = true;
        }

        void OnDisable()
        {
            foreach (var run in _running)
            {
                if (run.Source != null) run.Source.enabled = true;
                if (run.Drawn != null) run.Drawn.enabled = false;
            }
        }

        void OnDestroy()
        {
            foreach (var run in _running)
            {
                if (run.Source != null) run.Source.enabled = true;
                if (run.Holder != null) Destroy(run.Holder.gameObject);
            }
            _running.Clear();
        }

        /// <summary>Puts the cloth back on the body, hanging and still — after a teleport, or a cut to another clip.</summary>
        public void ResetCloth() => _fresh = true;

        void Build()
        {
            _built = true;
            if (data == null) return;
            foreach (var part in data.parts)
            {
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
                run.Sim = new ClothXpbd(rig, feel, solids, unit, part.freedom != null && part.freedom.Length == rig.Count ? part.freedom : null);
                if (part.madeOutside != null && kept.Count == part.solids.Count && part.madeOutside.Length == part.solids.Count * rig.Count)
                    run.Sim.SetMadeOutside(part.madeOutside);

                // The handles, and the garment's copy skinned to them.
                var holder = new GameObject($"{source.name} (Zetta cloth)");
                holder.transform.SetParent(transform, false);
                run.Holder = holder.transform;
                run.Handles = new Transform[rig.Count];
                for (var n = 0; n < rig.Count; n++)
                {
                    var handle = new GameObject($"handle {n}").transform;
                    handle.SetParent(run.Holder, false);
                    run.Handles[n] = handle;
                }
                var drawn = holder.AddComponent<SkinnedMeshRenderer>();
                drawn.sharedMesh = part.drawn;
                drawn.bones = run.Handles;
                drawn.rootBone = run.Holder;
                drawn.sharedMaterials = source.sharedMaterials;
                drawn.shadowCastingMode = source.shadowCastingMode;
                drawn.receiveShadows = source.receiveShadows;
                drawn.lightProbeUsage = source.lightProbeUsage;
                drawn.reflectionProbeUsage = source.reflectionProbeUsage;
                drawn.renderingLayerMask = source.renderingLayerMask;
                drawn.quality = SkinQuality.Bone4;
                drawn.updateWhenOffscreen = true;
                holder.layer = source.gameObject.layer;
                run.Drawn = drawn;
                _running.Add(run);
            }
            if (_running.Count == 0 && data.parts.Count > 0)
                Debug.LogWarning($"[Zetta 3D] {name}: no garment cloth could be started — set it up again (GameObject › Zetta 3D › Set Up Garment Cloth).", this);
        }

        void LateUpdate()
        {
            if (_running.Count == 0) return;
            var ground = Ground();
            var dt = Time.deltaTime;
            foreach (var run in _running)
            {
                Carry(run);
                if (_fresh) run.Sim.Reset(run.Base, run.Solids, ground);
                else run.Sim.Advance(dt, run.Base, run.Solids, ground);
                Draw(run);
            }
            _fresh = false;
        }

        /// <summary>Where the body's bones carry every handle now, and where the solids are.</summary>
        void Carry(Running run)
        {
            for (var c = 0; c < run.SolidBones.Length; c++)
            {
                var m = run.SolidBones[c].localToWorldMatrix;
                for (var i = 0; i < 16; i++) run.Solids[c * 16 + i] = m[i];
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
                var size = System.Math.Sqrt(qx * qx + qy * qy + qz * qz + qw * qw);
                run.Carried[n] = size > 1e-9 ? new Quaternion((float)(qx / size), (float)(qy / size), (float)(qz / size), (float)(qw / size)) : Quaternion.identity;
                run.Base[n * 3] = (float)x;
                run.Base[n * 3 + 1] = (float)y;
                run.Base[n * 3 + 2] = (float)z;
            }
        }

        /// <summary>Puts every handle where the solver has it: its turn as the bones carry it, then as the cloth has turned from there.</summary>
        void Draw(Running run)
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
            var scale = System.Math.Cbrt(System.Math.Abs(det));
            var s = scale > 1e-20 ? 1 / scale : 0;
            double m11 = m.m00 * s, m21 = m.m10 * s, m31 = m.m20 * s;
            double m12 = m.m01 * s, m22 = m.m11 * s, m32 = m.m21 * s;
            double m13 = m.m02 * s, m23 = m.m12 * s, m33 = m.m22 * s;
            var trace = m11 + m22 + m33;
            double x, y, z, w;
            if (trace > 0)
            {
                var k = 0.5 / System.Math.Sqrt(trace + 1);
                w = 0.25 / k;
                x = (m32 - m23) * k;
                y = (m13 - m31) * k;
                z = (m21 - m12) * k;
            }
            else if (m11 > m22 && m11 > m33)
            {
                var k = 2 * System.Math.Sqrt(1 + m11 - m22 - m33);
                w = (m32 - m23) / k;
                x = 0.25 * k;
                y = (m12 + m21) / k;
                z = (m13 + m31) / k;
            }
            else if (m22 > m33)
            {
                var k = 2 * System.Math.Sqrt(1 + m22 - m11 - m33);
                w = (m13 - m31) / k;
                x = (m12 + m21) / k;
                y = 0.25 * k;
                z = (m23 + m32) / k;
            }
            else
            {
                var k = 2 * System.Math.Sqrt(1 + m33 - m11 - m22);
                w = (m21 - m12) / k;
                x = (m13 + m31) / k;
                y = (m23 + m32) / k;
                z = 0.25 * k;
            }
            var size = System.Math.Sqrt(x * x + y * y + z * z + w * w);
            if (size == 0) size = 1;
            turn = new Quaternion((float)(x / size), (float)(y / size), (float)(z / size), (float)(w / size));
            return (float)scale;
        }
    }
}
