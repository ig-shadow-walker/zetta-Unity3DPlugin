using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zetta3D.Runtime;

namespace Zetta3D.Editor
{
    /// <summary>
    /// CHARACTERS SET UP WITH AN EARLIER VERSION OF THE PLUGIN, brought up to date by themselves: what their cloth lacks (the
    /// body's real skin, since 1.2.0) is worked out from the model and the outfit file beside it and added to the
    /// <c>.cloth.asset</c> they already use. Everything else in it stays, fabric values changed by hand too, and so do the
    /// scenes and prefabs that use it.
    ///
    /// Looked for once when a project is opened (or the plugin updated in it), and when a cloth asset comes into the project.
    /// One that cannot be brought up to date runs as it did before.
    /// </summary>
    [InitializeOnLoad]
    static class ZettaClothUpgrade
    {
        static readonly string Looked = "Zetta3D.ClothUpgrade." + ZettaClothData.Latest;

        static ZettaClothUpgrade()
        {
            if (SessionState.GetBool(Looked, false)) return;
            EditorApplication.delayCall += LookOnce;
        }

        static void LookOnce()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += LookOnce;
                return;
            }
            SessionState.SetBool(Looked, true);
            Upgrade(AssetDatabase.FindAssets("t:" + nameof(ZettaClothData), new[] { "Assets" }).Select(AssetDatabase.GUIDToAssetPath));
        }

        sealed class Arrivals : AssetPostprocessor
        {
            static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
            {
                var cloths = imported.Where(path => path.EndsWith(ZettaClothBake.Suffix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (cloths.Count == 0) return;
                // Not inside the import: its model may come in with it.
                EditorApplication.delayCall += () =>
                {
                    if (!EditorApplication.isPlayingOrWillChangePlaymode) Upgrade(cloths);
                };
            }
        }

        /// <summary>Brings the cloths at <paramref name="paths"/> up to date; returns how many were.</summary>
        internal static int Upgrade(IEnumerable<string> paths)
        {
            var old = paths.Distinct().Where(File.Exists).Select(path => (path, data: AssetDatabase.LoadAssetAtPath<ZettaClothData>(path)))
                .Where(found => found.data != null && found.data.version < ZettaClothData.Latest && found.data.parts.Count > 0).ToList();
            var done = new List<string>();
            try
            {
                for (var i = 0; i < old.Count; i++)
                {
                    var (path, data) = old[i];
                    EditorUtility.DisplayProgressBar("Zetta 3D", $"Bringing garment cloth up to date: {Path.GetFileName(path)}", (i + 0.5f) / old.Count);
                    try
                    {
                        var why = Upgrade(data, path);
                        if (why == null) done.Add(path);
                        else Debug.Log($"[Zetta 3D] {path}: made with an earlier version of the plugin, it runs as it did before. {why} For cloth that also keeps to the body's skin, run GameObject › Zetta 3D › Set Up Garment Cloth on the character.", data);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning($"[Zetta 3D] {path}: the garment cloth could not be brought up to date, so it runs as it did before — {e.Message}", data);
                    }
                }
            }
            finally
            {
                if (old.Count > 0) EditorUtility.ClearProgressBar();
            }
            if (done.Count > 0) Debug.Log($"[Zetta 3D] Garment cloth now keeps to the body's skin on {done.Count} character{(done.Count == 1 ? "" : "s")} set up before: {string.Join(", ", done.Select(Path.GetFileName))}.");
            return done.Count;
        }

        /// <summary>Null when it is done, or why it was not.</summary>
        static string Upgrade(ZettaClothData data, string path)
        {
            var modelPath = ModelBeside(path);
            var model = modelPath != null ? AssetDatabase.LoadAssetAtPath<GameObject>(modelPath) : null;
            if (model == null) return "Its model is not beside it.";
            var clothFile = ZettaClothFiles.FindBeside(modelPath);
            var outfit = clothFile != null ? ZettaClothFiles.Read(clothFile).outfit : null;
            if (outfit == null) return "The model's .outfit.json is not beside it.";

            var scene = EditorSceneManager.NewPreviewScene();
            ZettaClothData made = null;
            try
            {
                var root = (GameObject)UnityEngine.Object.Instantiate(model);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                made = ZettaClothBake.Make(root, outfit, modelPath, new ZettaCloth.Outcome());
                // Only onto the very cloth it was made with: every number of it counts that one's handles.
                if (made == null || !IsSame(made, data)) return "The model or its outfit has changed since.";
                for (var p = 0; p < data.parts.Count; p++)
                {
                    data.parts[p].over = made.parts[p].over;
                    data.parts[p].contact = made.parts[p].contact;
                }
                data.version = ZettaClothData.Latest;
                EditorUtility.SetDirty(data);
                AssetDatabase.SaveAssetIfDirty(data);
                return null;
            }
            finally
            {
                if (made != null)
                {
                    foreach (var part in made.parts) UnityEngine.Object.DestroyImmediate(part.drawn);
                    UnityEngine.Object.DestroyImmediate(made);
                }
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        static bool IsSame(ZettaClothData made, ZettaClothData data)
        {
            if (made.parts.Count != data.parts.Count) return false;
            for (var p = 0; p < made.parts.Count; p++)
            {
                var a = made.parts[p];
                var b = data.parts[p];
                if (a.mesh != b.mesh || a.count != b.count || b.rest == null || a.rest.Length != b.rest.Length || b.drawn == null || a.drawn.vertexCount != b.drawn.vertexCount) return false;
                for (var k = 0; k < a.rest.Length; k++)
                    if (!(Mathf.Abs(a.rest[k] - b.rest[k]) <= 0.01f * a.spacing)) return false;
            }
            return true;
        }

        /// <summary>The model a cloth asset was saved beside: <c>name.glb</c> for <c>name.cloth.asset</c>.</summary>
        static string ModelBeside(string path)
        {
            var stem = path.Substring(0, path.Length - ZettaClothBake.Suffix.Length);
            return path.EndsWith(ZettaClothBake.Suffix, StringComparison.OrdinalIgnoreCase) ? new[] { ".glb", ".gltf", ".fbx", ".obj" }.Select(ext => stem + ext).FirstOrDefault(File.Exists) : null;
        }
    }
}
