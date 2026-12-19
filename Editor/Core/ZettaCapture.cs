using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Zetta3D.Editor
{
    /// <summary>
    /// Pictures of the Editor for the agent's eyes and for AI tagging: the Scene view as the user
    /// sees it, the Game view's camera, or four framed shots around an object.
    /// </summary>
    public static class ZettaCapture
    {
        public class Shot
        {
            public string Label;
            public byte[] Jpeg;

            /// <summary>Screen Space - Overlay canvases drawn into a Game picture through its camera.</summary>
            public int Overlays;
        }

        /// <summary>PNG bytes of any texture, readable or not (blit through a RenderTexture).</summary>
        public static byte[] EncodeReadable(Texture texture)
        {
            var rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Graphics.Blit(texture, rt);
            var copy = Read(rt);
            RenderTexture.ReleaseTemporary(rt);
            var png = copy.EncodeToPNG();
            Object.DestroyImmediate(copy);
            return png;
        }

        static Texture2D Read(RenderTexture rt)
        {
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            return texture;
        }

        static byte[] Render(Camera camera, int width, int height)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.antiAliasing = 4;
            var target = camera.targetTexture;
            camera.targetTexture = rt;
            camera.Render();
            camera.targetTexture = target;
            var texture = Read(rt);
            RenderTexture.ReleaseTemporary(rt);
            var jpeg = texture.EncodeToJPG(82);
            Object.DestroyImmediate(texture);
            return jpeg;
        }

        static (int w, int h) Size(Camera camera, int width)
        {
            var aspect = camera != null && camera.pixelHeight > 0 ? (float)camera.pixelWidth / camera.pixelHeight : 16f / 9f;
            aspect = Mathf.Clamp(aspect, 0.5f, 2.5f);
            return (width, Mathf.Max(64, Mathf.RoundToInt(width / aspect)));
        }

        /// <summary>The Scene view from where the user is looking.</summary>
        public static Shot SceneView(int width = 768)
        {
            var view = UnityEditor.SceneView.lastActiveSceneView;
            if (view == null || view.camera == null) return null;
            var (w, h) = Size(view.camera, width);
            return new Shot { Label = "Scene view (current)", Jpeg = Render(view.camera, w, h) };
        }

        /// <summary>
        /// The main camera (or the first enabled camera) — what the player would see, HUD included.
        /// <paramref name="aspect"/> (width ÷ height) pictures another screen shape than the Game view's: 0 keeps the
        /// Game view's. With one, <paramref name="width"/> is the picture's longer side.
        /// </summary>
        public static Shot GameView(int width = 768, float aspect = 0f)
        {
            var camera = Camera.main ?? ZettaScene.All<Camera>().FirstOrDefault(c => c.enabled && c.gameObject.activeInHierarchy && c.targetTexture == null);
            if (camera == null) return null;
            int w, h;
            if (aspect > 0f)
            {
                aspect = Mathf.Clamp(aspect, 0.4f, 2.5f);
                w = aspect >= 1f ? width : Mathf.Max(64, Mathf.RoundToInt(width * aspect));
                h = aspect >= 1f ? Mathf.Max(64, Mathf.RoundToInt(width / aspect)) : width;
            }
            else
                (w, h) = Size(camera, width);
            var jpeg = RenderGame(camera, w, h, out var overlays);
            return new Shot { Label = $"Game view ({camera.name})", Jpeg = jpeg, Overlays = overlays };
        }

        /// <summary>What to tell the agent about a Game picture that has overlay canvases in it.</summary>
        public static string OverlayNote(int overlays) =>
            $"{overlays} Screen Space - Overlay canvas{(overlays == 1 ? " is" : "es are")} drawn into the picture through the camera, so the HUD is in it; " +
            "post-processing touches the HUD here, which it does not on screen. UI Toolkit panels are not in the picture.";

        /// <summary>A Screen Space - Overlay canvas as it was, while it is drawn through the camera for a picture.</summary>
        struct MovedCanvas
        {
            public Canvas Canvas;
            public Camera WorldCamera;
            public float PlaneDistance;
            public float ScaleFactor;
        }

        /// <summary>
        /// The game camera into a picture, with the HUD. A Screen Space - Overlay canvas is drawn by Unity straight onto
        /// the screen, after every camera, so a camera rendered into a texture never has it — and a HUD is most of what
        /// there is to check in a game's picture. For the one render each such canvas becomes Screen Space - Camera on
        /// this camera, just past its near plane, scaled as its CanvasScaler would scale it on a screen of the
        /// picture's shape; then everything is put back. Nothing is recorded for Undo and nothing is marked dirty.
        /// </summary>
        static byte[] RenderGame(Camera camera, int width, int height, out int overlays)
        {
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            rt.antiAliasing = 4;
            var target = camera.targetTexture;
            var mask = camera.cullingMask;
            var moved = new List<MovedCanvas>();
            Texture2D texture;
            // The texture first: a camera canvas takes its size from the camera's target.
            camera.targetTexture = rt;
            try
            {
                foreach (var canvas in ZettaScene.All<Canvas>().ToList())
                {
                    if (!canvas.isActiveAndEnabled || !canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
                    if (canvas.targetDisplay != camera.targetDisplay) continue;
                    var scale = ScaleFor(canvas, canvas.pixelRect.size, width, height);
                    moved.Add(new MovedCanvas { Canvas = canvas, WorldCamera = canvas.worldCamera, PlaneDistance = canvas.planeDistance, ScaleFactor = canvas.scaleFactor });
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = camera.nearClipPlane * 1.05f + 0.001f;
                    if (scale > 0f) canvas.scaleFactor = scale;
                    // A camera that leaves the UI layer to the overlay would draw none of it.
                    camera.cullingMask |= 1 << canvas.gameObject.layer;
                }
                if (moved.Count > 0) Canvas.ForceUpdateCanvases();
                camera.Render();
                texture = Read(rt);
            }
            finally
            {
                foreach (var m in moved)
                {
                    if (m.Canvas == null) continue;
                    m.Canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    m.Canvas.worldCamera = m.WorldCamera;
                    m.Canvas.planeDistance = m.PlaneDistance;
                    m.Canvas.scaleFactor = m.ScaleFactor;
                }
                camera.cullingMask = mask;
                camera.targetTexture = target;
                if (moved.Count > 0) Canvas.ForceUpdateCanvases();
                RenderTexture.ReleaseTemporary(rt);
            }
            overlays = moved.Count;
            var jpeg = texture.EncodeToJPG(82);
            Object.DestroyImmediate(texture);
            return jpeg;
        }

        /// <summary>
        /// The scale factor that lays a canvas out in a width × height picture the way its CanvasScaler lays it out on
        /// a screen of that shape. <paramref name="screen"/> is the real screen the canvas is on now. The same shape
        /// only shrinks what the scaler already chose; another shape (a phone held upright, pictured from a wide Game
        /// view) redoes the scaler's sum for a screen with the same longer side. UnityEngine.UI is a package this
        /// assembly does not reference, so the scaler is read through its serialized fields. 0 = leave it alone.
        /// </summary>
        static float ScaleFor(Canvas canvas, Vector2 screen, int width, int height)
        {
            if (screen.x < 1f || screen.y < 1f) return 0f;
            var longSide = Mathf.Max(screen.x, screen.y);
            var simulated = width >= height
                ? new Vector2(longSide, longSide * height / width)
                : new Vector2(longSide * width / height, longSide);
            var factor = canvas.scaleFactor;
            var sameShape = Mathf.Abs(simulated.x - screen.x) <= 1f && Mathf.Abs(simulated.y - screen.y) <= 1f;
            var scaler = sameShape ? null : canvas.GetComponent("CanvasScaler");
            if (scaler != null)
            {
                using var so = new SerializedObject(scaler);
                var mode = so.FindProperty("m_UiScaleMode");
                var reference = so.FindProperty("m_ReferenceResolution");
                var match = so.FindProperty("m_ScreenMatchMode");
                var blend = so.FindProperty("m_MatchWidthOrHeight");
                // 1 = Scale With Screen Size. Constant pixel and physical sizes do not depend on the screen's shape.
                if (mode != null && reference != null && match != null && blend != null && mode.intValue == 1 &&
                    reference.vector2Value.x > 0f && reference.vector2Value.y > 0f)
                {
                    var sx = simulated.x / reference.vector2Value.x;
                    var sy = simulated.y / reference.vector2Value.y;
                    factor = match.intValue switch
                    {
                        1 => Mathf.Min(sx, sy), // Expand
                        2 => Mathf.Max(sx, sy), // Shrink
                        _ => Mathf.Pow(2f, Mathf.Lerp(Mathf.Log(sx, 2f), Mathf.Log(sy, 2f), blend.floatValue)),
                    };
                }
            }
            return factor * height / simulated.y;
        }

        public static Bounds BoundsOf(GameObject target)
        {
            var renderers = target.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(target.transform.position, Vector3.one);
            var bounds = renderers[0].bounds;
            foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        /// <summary>Four framed shots around the target (or the whole scene), plus an optional top view.</summary>
        public static List<Shot> Around(GameObject target, int width = 640, bool topOnly = false)
        {
            var bounds = target != null ? BoundsOf(target) : SceneBounds();
            var go = new GameObject("Zetta Capture Camera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = go.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.fieldOfView = 40f;
            camera.nearClipPlane = Mathf.Max(0.01f, bounds.extents.magnitude * 0.01f);
            camera.farClipPlane = Mathf.Max(1000f, bounds.extents.magnitude * 20f);

            var angles = topOnly
                ? new[] { ("Top", 0f, 89f) }
                : new[] { ("Front-left", -35f, 20f), ("Front-right", 35f, 20f), ("Back", 180f, 20f), ("Above", 20f, 60f) };

            var shots = new List<Shot>();
            var radius = Mathf.Max(0.5f, bounds.extents.magnitude);
            var distance = radius / Mathf.Sin(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.1f;
            foreach (var (label, yaw, pitch) in angles)
            {
                var rotation = Quaternion.Euler(pitch, yaw + 180f, 0f);
                go.transform.position = bounds.center - rotation * Vector3.forward * distance;
                go.transform.rotation = rotation;
                var height = Mathf.RoundToInt(width * 0.75f);
                shots.Add(new Shot { Label = label, Jpeg = Render(camera, width, height) });
            }

            Object.DestroyImmediate(go);
            return shots;
        }

        static Bounds SceneBounds()
        {
            var renderers = ZettaScene.All<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
            if (renderers.Length == 0) return new Bounds(Vector3.zero, Vector3.one * 10f);
            var bounds = renderers[0].bounds;
            foreach (var r in renderers.Skip(1)) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        /// <summary>Framed shots of a model asset (no scene needed) via a preview scene — for tagging and rig checks.</summary>
        public static List<byte[]> AssetShots(GameObject prefab, int width = 512)
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewPreviewScene();
            try
            {
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                var lightGo = new GameObject("Light");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(lightGo, scene);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(50, -30, 0);

                var camGo = new GameObject("Camera");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(camGo, scene);
                var camera = camGo.AddComponent<Camera>();
                camera.scene = scene;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.16f, 0.15f, 0.13f);
                camera.fieldOfView = 35f;

                var bounds = BoundsOf(instance);
                var radius = Mathf.Max(0.1f, bounds.extents.magnitude);
                var distance = radius / Mathf.Sin(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.05f;
                camera.nearClipPlane = distance * 0.01f;
                camera.farClipPlane = distance * 10f;

                var result = new List<byte[]>();
                foreach (var yaw in new[] { 0f, 90f, 180f, 270f })
                {
                    var rotation = Quaternion.Euler(15f, yaw + 180f, 0f);
                    camGo.transform.position = bounds.center - rotation * Vector3.forward * distance;
                    camGo.transform.rotation = rotation;
                    result.Add(Render(camera, width, width));
                }
                return result;
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
