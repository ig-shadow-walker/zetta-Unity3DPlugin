using System;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Compilation;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// Starting a compile after the agent changed scripts, and waiting for it — and for the reload after it — without
    /// waiting forever.
    ///
    /// WHY THIS IS MORE THAN A LOOP (2026-12-08). A tester found the agent stuck on "Compiling scripts…" for as long as
    /// they watched, until they clicked another app and came back to Unity: then it finished at once. The agent locks
    /// Unity's reloads while it streams and runs tools, so a reply is not cut off halfway. A compile Unity is asked for
    /// while they are locked does not even start: Unity says it is compiling and waits (seen in Unity 6000.6: the start
    /// event comes only after the unlock). In batch mode it starts as soon as they are unlocked; in the Editor, it can
    /// sit there until something wakes it — and Unity getting focus back is such a thing. So:
    /// - while tools run, Unity does not refresh by itself (AgentRuntime), and the scripts written are imported by
    ///   name afterwards (<see cref="Start"/>) — a compile is not asked for while reloads are locked;
    /// - a compile that is still held once nothing is locked is asked for again (<see cref="Kick"/>), and a finished
    ///   compile still waiting for its reload has the reload asked for again;
    /// - if it is still at it after a while, the user is told what to do instead of being left to wonder.
    /// </summary>
    static class CompileWait
    {
        const double StartWithin = 1.5;   // seconds for a compile to start after it was asked for
        const double SettledFor = 0.6;    // seconds of quiet that count as done
        const double HeldFor = 2.0;       // seconds Unity says it compiles, with no compile running, before it is kicked
        const double KickEvery = 5.0;
        const double TellAfter = 45.0;    // seconds before the user hears it is taking long

        /// <summary>Has Unity pick up the scripts written since the last compile, and compile them.</summary>
        public static void Start()
        {
            foreach (var path in FileTools.TakeWrittenScripts())
                if (System.IO.File.Exists(FileTools.Physical(path)))
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            AssetDatabase.Refresh();
        }

        /// <summary>Unity says it is compiling, and no compile is running: one was held, or its reload is.</summary>
        static bool Held => EditorApplication.isCompiling && !EditorApplication.isUpdating && !CompileWatcher.Compiling;

        static int _kicks;

        /// <summary>
        /// Wakes a held compile: asks for the compile again — or, once it has finished, for the reload. Safe when nothing
        /// is held: it does nothing then.
        /// </summary>
        public static void Kick()
        {
            if (!Held) return;
            _kicks++;
            if (CompileWatcher.FinishedThisDomain) EditorUtility.RequestScriptReload();
            else if (_kicks % 2 == 1) CompilationPipeline.RequestScriptCompilation();
            else AssetDatabase.Refresh();
        }

        /// <summary>
        /// Waits until Unity has finished compiling and importing. False when <paramref name="wanted"/> turns false
        /// (the user stopped) or <paramref name="limitSeconds"/> passes; <paramref name="slow"/> is told once when it
        /// takes long.
        /// </summary>
        public static async Task<bool> UntilSettled(Func<bool> wanted, Action<string> slow, double limitSeconds = 0, bool expectCompile = false)
        {
            var started = DateTime.UtcNow;
            var startedBefore = CompileWatcher.LastStarted;
            double Since(DateTime t) => (DateTime.UtcNow - t).TotalSeconds;

            // A moment for the compile to start.
            while (Since(started) < StartWithin && !EditorApplication.isCompiling)
            {
                if (!wanted()) return false;
                await Tick();
            }
            // Scripts changed and nothing started: ask for the compile outright.
            if (expectCompile && !EditorApplication.isCompiling && CompileWatcher.LastStarted == startedBefore)
            {
                CompilationPipeline.RequestScriptCompilation();
                var asked = DateTime.UtcNow;
                while (Since(asked) < StartWithin && !EditorApplication.isCompiling)
                {
                    if (!wanted()) return false;
                    await Tick();
                }
            }

            var quiet = DateTime.MinValue;
            var held = DateTime.MinValue;
            var kicked = DateTime.MinValue;
            var told = false;
            while (true)
            {
                if (!wanted()) return false;
                if (!EditorApplication.isCompiling && !EditorApplication.isUpdating)
                {
                    if (quiet == DateTime.MinValue) quiet = DateTime.UtcNow;
                    else if (Since(quiet) > SettledFor) return true;
                }
                else
                {
                    quiet = DateTime.MinValue;
                    if (!Held) held = DateTime.MinValue;
                    else if (held == DateTime.MinValue) held = DateTime.UtcNow;
                    else if (Since(held) > HeldFor && Since(kicked) > KickEvery)
                    {
                        kicked = DateTime.UtcNow;
                        Kick();
                    }

                    if (!told && Since(started) > TellAfter)
                    {
                        told = true;
                        slow?.Invoke("Unity is taking a long time to finish compiling. If it looks stuck, click on another app and then back on Unity — that wakes it up.");
                    }
                }
                if (limitSeconds > 0 && Since(started) > limitSeconds) return false;
                await Tick();
            }
        }

        static async Task Tick()
        {
            // Keep the Editor's loop turning while nothing else asks it to.
            EditorApplication.QueuePlayerLoopUpdate();
            await Task.Delay(100);
        }
    }
}
