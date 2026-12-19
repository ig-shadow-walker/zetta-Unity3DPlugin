using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// THE SYSTEM CREATOR'S TOOLS (2026-12-05): the agent builds a gameplay system on its own, in a sandbox scene, tries
    /// it out, and only brings it into the user's scene when they say so (the backend's system_creator skill).
    ///
    /// <c>system_sandbox</c> opens a system's sandbox scene — noting the scenes the user had open, after Unity has asked
    /// them to save their changes — and takes them back to those scenes afterwards. <c>play_test</c> plays the open scene
    /// for a few seconds and reports what happened: the "[ZettaTest]" checks the agent's test script logs, every error
    /// and exception, and pictures of the Game view — spread over the run, and at the moments the test asks for one
    /// by logging "[ZettaTest] CAPTURE: a name" (2026-12-12).
    /// </summary>
    [InitializeOnLoad]
    static class SystemTools
    {
        /// <summary>Per project, so two projects' sandboxes don't cross.</summary>
        static string SandboxKey => "Zetta3D.Agent.Sandbox." + Application.dataPath.GetHashCode().ToString("x8");

        /// <summary>The Enter Play Mode settings a play test changed, until they are put back.</summary>
        const string RestoreKey = "Zetta3D.Agent.PlayTestRestore";

        const string TestTag = "[ZettaTest]";

        /// <summary>The most pictures one tool result carries.</summary>
        const int MaxPictures = 4;

        /// <summary>
        /// A picture the test asks for by name, at the moment it logs the line: "[ZettaTest] CAPTURE: paused", or with
        /// a screen shape, "[ZettaTest] CAPTURE 9x16: hud on a phone".
        /// </summary>
        static readonly Regex CaptureLine = new Regex(
            @"\[ZettaTest\] CAPTURE(?:\s+(\d+(?:\.\d+)?)\s*[x:/]\s*(\d+(?:\.\d+)?))?\s*:\s*(.*)$",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>The answer to a CAPTURE line, logged once the picture is taken (or refused), so a test can wait for it.</summary>
        const string CapturedTag = "[ZettaTest] CAPTURED";

        class Picture
        {
            public byte[] Jpeg;
            public string Label;
        }

        /// <summary>
        /// Playing, or on the way in or out. Both flags: right after ExitPlaymode the "will change" one already reads
        /// false while the Editor is still playing, until the next frame.
        /// </summary>
        static bool Playing => EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode;

        static SystemTools()
        {
            // A play test the Editor never finished (a crash, a reload) still gives the user their settings back.
            EditorApplication.delayCall += RestorePlayModeOptions;
        }

        // ─── system_sandbox ─────────────────────────────────────────────────────────

        [Serializable]
        class SandboxRecord
        {
            [JsonProperty("name")] public string Name;
            [JsonProperty("folder")] public string Folder;
            [JsonProperty("scene")] public string Scene;
            [JsonProperty("returnTo")] public List<OpenScene> ReturnTo = new List<OpenScene>();
        }

        [Serializable]
        class OpenScene
        {
            [JsonProperty("path")] public string Path;
            [JsonProperty("loaded")] public bool Loaded;
            [JsonProperty("active")] public bool Active;
        }

        static SandboxRecord Current
        {
            get
            {
                var json = EditorPrefs.GetString(SandboxKey, "");
                if (json.Length == 0) return null;
                try
                {
                    return JsonConvert.DeserializeObject<SandboxRecord>(json);
                }
                catch (JsonException)
                {
                    return null;
                }
            }
            set
            {
                if (value == null) EditorPrefs.DeleteKey(SandboxKey);
                else EditorPrefs.SetString(SandboxKey, JsonConvert.SerializeObject(value));
            }
        }

        public static ToolResult Sandbox(JObject input)
        {
            if (Playing)
                throw new ToolException("Exit Play mode first (play_mode exit): scenes cannot change while playing.");
            var action = Args.Required(input, "action").ToLowerInvariant();
            return action switch
            {
                "open" => OpenSandbox(input),
                "return" => ReturnFromSandbox(),
                "status" => SandboxStatus(),
                _ => throw new ToolException($"Unknown action '{action}'. Use open, return or status."),
            };
        }

        /// <summary>"telekinesis system" → "TelekinesisSystem": a name a folder, a scene and a namespace can all take.</summary>
        static string SystemName(string raw)
        {
            var words = Regex.Split(raw ?? "", "[^A-Za-z0-9]+").Where(w => w.Length > 0);
            var name = string.Concat(words.Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
            if (name.Length == 0 || !char.IsLetter(name[0])) throw new ToolException("Give the system a name that starts with a letter, like \"Telekinesis\".");
            return name.Length > 48 ? name.Substring(0, 48) : name;
        }

        static ToolResult OpenSandbox(JObject input)
        {
            var name = SystemName(Args.Required(input, "name"));
            var folder = Args.Str(input, "folder");
            folder = string.IsNullOrWhiteSpace(folder) ? $"Assets/Systems/{name}" : FileTools.ForWrite(folder).TrimEnd('/');
            var scenePath = $"{folder}/{name} Sandbox.unity";

            var record = Current;
            var active = EditorSceneManager.GetActiveScene();
            if (record != null && active.path == record.Scene && record.Scene == scenePath)
                return ToolResult.Ok($"The {name} sandbox is already open ({scenePath}). Build in {folder}/. system_sandbox return goes back to {Describe(record.ReturnTo)}.");

            // Already in another system's sandbox: the user's scenes are the ones noted then, not this sandbox.
            var inSandbox = record != null && active.path == record.Scene;
            if (!inSandbox)
            {
                // Unity's own question — Save, Don't Save or Cancel — for every scene with unsaved changes.
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                    throw new ToolException("The user kept their scene open (they cancelled saving it). Ask them whether to save it, then try again.");
                var setup = EditorSceneManager.GetSceneManagerSetup()
                    .Where(s => !string.IsNullOrEmpty(s.path))
                    .Select(s => new OpenScene { Path = s.path, Loaded = s.isLoaded, Active = s.isActive })
                    .ToList();
                record = new SandboxRecord { ReturnTo = setup };
            }
            else
            {
                var sandbox = EditorSceneManager.GetActiveScene();
                if (sandbox.isDirty) EditorSceneManager.SaveScene(sandbox);
            }

            FileTools.EnsureFolder(folder);
            string text;
            if (File.Exists(scenePath))
            {
                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                text = $"Opened the {name} sandbox again: {scenePath}.";
            }
            else
            {
                var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
                if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new ToolException($"The sandbox scene could not be saved to {scenePath}.");
                text = $"Created the {name} sandbox: {scenePath} — an empty scene with a camera and a light.";
            }

            record.Name = name;
            record.Folder = folder;
            record.Scene = scenePath;
            Current = record;
            return ToolResult.Ok(text +
                                 $"\nBuild the system in {folder}/ (Scripts/, Prefabs/, Materials/, Settings/, Sandbox/ for test-only pieces)." +
                                 $"\nsystem_sandbox return goes back to {Describe(record.ReturnTo)}.");
        }

        static ToolResult ReturnFromSandbox()
        {
            var record = Current;
            if (record == null) throw new ToolException("No sandbox is open, so there is nothing to go back to.");

            var active = EditorSceneManager.GetActiveScene();
            if (active.path == record.Scene && active.isDirty && !EditorSceneManager.SaveScene(active))
                throw new ToolException($"The sandbox could not be saved ({record.Scene}).");

            var scenes = record.ReturnTo.Where(s => File.Exists(s.Path)).ToList();
            if (scenes.Count == 0)
            {
                Current = null;
                return ToolResult.Ok($"Saved the {record.Name} sandbox. The user's scene had never been saved (or is gone), so there is no scene to reopen — the sandbox stays open. Ask which scene to open (find_assets \"t:Scene\").");
            }

            // Unity's own scene setup: the scenes as they were, which were loaded, and which was active.
            if (!scenes.Any(s => s.Active)) scenes[0].Active = true;
            var setup = scenes.Select(s => new SceneSetup { path = s.Path, isLoaded = s.Loaded || s.Active, isActive = s.Active }).ToArray();
            EditorSceneManager.RestoreSceneManagerSetup(setup);
            Current = null;
            return ToolResult.Ok($"Saved the {record.Name} sandbox and reopened {Describe(scenes)}. The sandbox stays at {record.Scene} for later changes (system_sandbox open with the same name).");
        }

        static ToolResult SandboxStatus()
        {
            var record = Current;
            if (record == null) return ToolResult.Ok("No sandbox is open.");
            var open = EditorSceneManager.GetActiveScene().path == record.Scene;
            return ToolResult.Ok($"The {record.Name} sandbox ({record.Scene}) is {(open ? "open" : "not the open scene")}. Its folder: {record.Folder}/. system_sandbox return goes back to {Describe(record.ReturnTo)}.");
        }

        static string Describe(List<OpenScene> scenes)
        {
            if (scenes == null || scenes.Count == 0) return "no saved scene (the user's scene had never been saved)";
            return string.Join(", ", scenes.Select(s => Path.GetFileNameWithoutExtension(s.Path) + (s.Active && scenes.Count > 1 ? " (active)" : "")));
        }

        // ─── play_test ─────────────────────────────────────────────────────────────

        public static async Task<ToolResult> PlayTest(JObject input, ToolRunContext ctx)
        {
            if (Playing)
                throw new ToolException("Already in Play mode. Exit it first (play_mode exit), then run play_test.");
            if (FileTools.ScriptsAwaitCompile) throw new ToolException(FileTools.PlayAfterCompile);
            if ((EditorApplication.isCompiling || EditorApplication.isUpdating) &&
                !await CompileWait.UntilSettled(() => true, ctx.Status, limitSeconds: 120))
                throw new ToolException("Scripts are still compiling after two minutes; try again in a moment.");
            if (EditorUtility.scriptCompilationFailed) throw new ToolException("Scripts have compile errors; fix them first (console_logs shows them).");

            var seconds = Mathf.Clamp(Args.ToFloat(Args.Get(input, "seconds")) ?? 8f, 1f, 60f);
            var captures = Args.Int(input, "captures", 2, 0, 4);
            var width = Args.Int(input, "width", 640, 256, 1280);
            var scene = EditorSceneManager.GetActiveScene();
            var sceneName = string.IsNullOrEmpty(scene.name) ? "the untitled scene" : scene.name;

            // Domain reload off for this run: the Editor keeps running this tool while it plays. Put back afterwards.
            var hadOptions = EditorSettings.enterPlayModeOptionsEnabled;
            var options = EditorSettings.enterPlayModeOptions;
            SessionState.SetString(RestoreKey, $"{(hadOptions ? 1 : 0)}|{(int)options}");
            EditorSettings.enterPlayModeOptionsEnabled = true;
            EditorSettings.enterPlayModeOptions = options | EnterPlayModeOptions.DisableDomainReload;

            var mark = DateTime.Now;
            var shots = new List<Picture>();
            var overlays = 0;
            var asked = 0;
            var refused = 0;
            var played = 0.0;
            var ending = "the time ran out";

            void Take(string label, float aspect)
            {
                var shot = ZettaCapture.GameView(width, aspect);
                if (shot?.Jpeg == null || shot.Jpeg.Length == 0) return;
                shots.Add(new Picture { Jpeg = shot.Jpeg, Label = label });
                overlays = Math.Max(overlays, shot.Overlays);
            }

            try
            {
                ctx.Status("Entering Play mode…");
                EditorApplication.EnterPlaymode();
                var waited = DateTime.UtcNow;
                while (!EditorApplication.isPlaying)
                {
                    if ((DateTime.UtcNow - waited).TotalSeconds > 30) throw new ToolException("Play mode did not start within 30 seconds.");
                    await Task.Delay(50);
                }

                var start = DateTime.UtcNow;
                var next = 0;
                // The pictures are spread over the run: with 2 in 8 seconds, at about 2.7 s and 5.3 s.
                double CaptureAt(int i) => seconds * (i + 1) / (captures + 1);
                while (true)
                {
                    played = (DateTime.UtcNow - start).TotalSeconds;
                    if (!EditorApplication.isPlaying)
                    {
                        ending = "Play mode was stopped";
                        break;
                    }
                    var logs = ConsoleBuffer.Since(mark);
                    var done = logs.Any(e => e.Message.Contains(TestTag + " DONE"));

                    // Pictures the test asks for by name, taken as soon as its line is seen. Each is answered with a
                    // CAPTURED line the test can wait for — which also keeps two requests with the same name apart in
                    // the console buffer (it folds a repeated message into the one before it).
                    var requests = logs.Select(e => CaptureLine.Match(e.Message)).Where(m => m.Success).ToList();
                    // The buffer holds the last 500 messages: in a very chatty run the oldest requests drop out of it.
                    if (asked > requests.Count) asked = requests.Count;
                    for (; asked < requests.Count; asked++)
                    {
                        var request = requests[asked];
                        var label = Fmt.Short(request.Groups[3].Value.Trim(), 80);
                        if (label.Length == 0) label = $"capture {asked + 1}";
                        var aspect = 0f;
                        if (request.Groups[1].Success &&
                            float.TryParse(request.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var across) &&
                            float.TryParse(request.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var down) &&
                            across > 0f && down > 0f)
                            aspect = across / down;
                        if (shots.Count >= MaxPictures)
                        {
                            refused++;
                            Debug.Log($"{CapturedTag}: {label} — not taken, {MaxPictures} pictures is the most one play test returns");
                            continue;
                        }
                        Take(aspect > 0f ? $"{label} ({request.Groups[1].Value}×{request.Groups[2].Value})" : label, aspect);
                        Debug.Log($"{CapturedTag}: {label}");
                    }

                    if (next < captures && (played >= CaptureAt(next) || done))
                    {
                        if (shots.Count < MaxPictures) Take($"at {played:0.0} s", 0f);
                        next++;
                    }
                    if (done)
                    {
                        ending = "the test logged DONE";
                        break;
                    }
                    if (played >= seconds) break;
                    ctx.Status($"Playing {sceneName}… {played:0} s of {seconds:0}");
                    await Task.Delay(50);
                }
            }
            finally
            {
                if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
                var leaving = DateTime.UtcNow;
                while (Playing && (DateTime.UtcNow - leaving).TotalSeconds < 30)
                    await Task.Delay(50);
                RestorePlayModeOptions();
            }

            return Report(sceneName, played, ending, ConsoleBuffer.Since(mark), shots, overlays, refused);
        }

        static ToolResult Report(string sceneName, double played, string ending, List<ConsoleBuffer.Logged> logs, List<Picture> shots, int overlays, int refused)
        {
            // The CAPTURE / CAPTURED lines are the pictures' own bookkeeping; the pictures are listed instead.
            var tests = logs.Where(l => l.Message.Contains(TestTag) && !l.Message.Contains(TestTag + " CAPTURE")).ToList();
            var passes = tests.Where(l => l.Message.Contains(TestTag + " PASS")).ToList();
            var fails = tests.Where(l => l.Message.Contains(TestTag + " FAIL")).ToList();
            var errors = logs.Where(l => l.Kind == "error" && !l.Message.Contains(TestTag)).ToList();
            var warnings = logs.Where(l => l.Kind == "warning").ToList();
            var others = logs.Count(l => l.Kind == "log" && !l.Message.Contains(TestTag));

            var sb = new StringBuilder();
            sb.AppendLine($"Played {sceneName} for {played:0.0} s ({ending}); back in Edit mode — changes made while playing are gone.");
            if (tests.Count == 0)
                sb.AppendLine($"No {TestTag} checks were logged.");
            else
            {
                sb.AppendLine($"Checks: {passes.Count} passed, {fails.Count} failed.");
                foreach (var line in tests.Where(l => !l.Message.Contains(TestTag + " DONE")).Take(60))
                    sb.AppendLine("  " + Fmt.Short(Tail(line.Message), 300) + (line.Count > 1 ? $" (×{line.Count})" : ""));
            }
            if (errors.Count == 0) sb.AppendLine("No errors or exceptions.");
            else
            {
                sb.AppendLine($"Errors and exceptions ({errors.Count}):");
                foreach (var e in errors.Take(20))
                    sb.AppendLine($"  {Fmt.Short(Fmt.FirstLine(e.Message), 300)}{(e.Count > 1 ? $" (×{e.Count})" : "")}{(string.IsNullOrEmpty(e.Frame) ? "" : " — " + e.Frame)}");
            }
            if (warnings.Count > 0)
            {
                sb.AppendLine($"Warnings ({warnings.Count}):");
                foreach (var w in warnings.Take(5)) sb.AppendLine("  " + Fmt.Short(Fmt.FirstLine(w.Message), 200));
            }
            if (others > 0) sb.AppendLine($"{Fmt.Plural(others, "other log line")} (console_logs shows them).");
            if (shots.Count > 0)
            {
                sb.AppendLine($"{Fmt.Plural(shots.Count, "picture")} of the Game view, in order: {string.Join("; ", shots.Select((s, i) => $"{i + 1} {s.Label}"))}.");
                if (overlays > 0) sb.AppendLine(ZettaCapture.OverlayNote(overlays));
            }
            if (refused > 0)
                sb.AppendLine($"{Fmt.Plural(refused, "more picture")} the test asked for {(refused == 1 ? "was" : "were")} not taken: {MaxPictures} is the most one play test returns. Run it again for the rest.");

            var result = ToolResult.Ok(sb.ToString().TrimEnd());
            if (shots.Count > 0) result.Images = shots.Select(s => ToolImage.Jpeg(s.Jpeg)).ToList();
            return result;
        }

        /// <summary>"[ZettaTest] PASS: grabbed it" → "PASS: grabbed it".</summary>
        static string Tail(string message)
        {
            var at = message.IndexOf(TestTag, StringComparison.Ordinal);
            return at < 0 ? message : message.Substring(at + TestTag.Length).Trim();
        }

        static void RestorePlayModeOptions()
        {
            var saved = SessionState.GetString(RestoreKey, "");
            if (saved.Length == 0 || Playing) return;
            var parts = saved.Split('|');
            if (parts.Length == 2 && int.TryParse(parts[1], out var options))
            {
                EditorSettings.enterPlayModeOptionsEnabled = parts[0] == "1";
                EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)options;
            }
            SessionState.EraseString(RestoreKey);
        }
    }
}
