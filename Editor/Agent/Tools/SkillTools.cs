using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEditor;

namespace Zetta3D.Editor.Agent
{
    /// <summary>A skill installed in the project: a folder under Assets/Zetta3D/Skills with a SKILL.md and a skill.json.</summary>
    public class InstalledSkill
    {
        /// <summary>The folder's name: the skill's id.</summary>
        public string Name;
        /// <summary>skill.json's name: what the user sees.</summary>
        public string Title;
        public string Author;
        public string Description;
        public string Version;
        public string Folder => SkillTools.Root + "/" + Name;
        public string SkillFile => Folder + "/SKILL.md";
    }

    /// <summary>A skill in the Zetta skill catalog (without its files).</summary>
    public class CatalogSkill
    {
        public string Name;
        public string Title;
        public string Author;
        public string Description;
        public string Version;
        public List<string> Files = new List<string>();
    }

    /// <summary>
    /// Skills: playbooks for whole kinds of jobs, written apart from the plugin and published in the Zetta skill
    /// catalog — one folder per skill, with a skill.json (name, author, description, version), a SKILL.md and any
    /// files it points to. The Skills button in the chat box (or install_skill, when the agent does it) copies one
    /// into Assets/Zetta3D/Skills/&lt;name&gt;/, where it goes into version control with the game; the snapshot lists
    /// the installed ones, and the agent reads a skill's SKILL.md with read_file before the job it is for.
    ///
    /// The catalog is fetched over the network, so every file is checked here again before it is written: a
    /// plain-text extension (.md .txt .json .yaml .yml — never a script Unity would compile), a path inside the
    /// skill's own folder, and a size limit.
    /// </summary>
    public static class SkillTools
    {
        public const string Root = "Assets/Zetta3D/Skills";

        static readonly Regex NamePattern = new Regex("^[a-z][a-z0-9_-]{1,47}$");
        static readonly Regex FilePattern = new Regex(
            @"^(?:[A-Za-z0-9][A-Za-z0-9._-]{0,63}/){0,3}[A-Za-z0-9][A-Za-z0-9._-]{0,63}\.(?:md|txt|json|ya?ml)$");
        const int MaxFile = 100_000;
        const int MaxFiles = 30;

        public static bool IsName(string name) => !string.IsNullOrEmpty(name) && NamePattern.IsMatch(name);

        /// <summary>True when <paramref name="path"/> is a file a skill may carry (relative to its folder).</summary>
        public static bool IsSkillFile(string path) =>
            !string.IsNullOrEmpty(path) && FilePattern.IsMatch(path) && !path.Split('/').Any(part => part.StartsWith("."));

        // ─── Installed skills ───────────────────────────────────────────────────

        static List<InstalledSkill> _installed;
        static double _installedAt = -1000;

        /// <summary>The skills in the project, by name. Re-read at most every few seconds.</summary>
        public static List<InstalledSkill> Installed(bool fresh = false)
        {
            if (!fresh && _installed != null && EditorApplication.timeSinceStartup - _installedAt < 5) return _installed;
            var found = new List<InstalledSkill>();
            try
            {
                var root = FileTools.Physical(Root);
                if (Directory.Exists(root))
                {
                    foreach (var dir in Directory.GetDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
                    {
                        var name = Path.GetFileName(dir);
                        if (!IsName(name) || !File.Exists(Path.Combine(dir, "SKILL.md"))) continue;
                        var meta = Meta(Path.Combine(dir, "skill.json"));
                        found.Add(new InstalledSkill
                        {
                            Name = name,
                            Title = Field(meta, "name") ?? name,
                            Author = Field(meta, "author") ?? "",
                            Description = Field(meta, "description") ?? "",
                            Version = Field(meta, "version") ?? "",
                        });
                    }
                }
            }
            catch (Exception)
            {
                // A skill folder that cannot be read is left out.
            }
            _installed = found;
            _installedAt = EditorApplication.timeSinceStartup;
            return found;
        }

        public static InstalledSkill Find(string name) => Installed().FirstOrDefault(s => s.Name == name);

        /// <summary>The snapshot's projectSkills: null when none are installed.</summary>
        public static JArray SnapshotList()
        {
            var skills = Installed();
            if (skills.Count == 0) return null;
            return new JArray(skills.Take(30).Select(s => new JObject
            {
                ["name"] = s.Name,
                ["title"] = Fmt.Short(s.Title, 80),
                ["description"] = Fmt.Short(s.Description, 300),
                ["version"] = Fmt.Short(s.Version, 20),
            }));
        }

        /// <summary>A skill's skill.json, or null when it is missing or not a JSON object.</summary>
        static JObject Meta(string file)
        {
            try
            {
                return File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        static string Field(JObject meta, string key) =>
            meta?[key]?.Type == JTokenType.String && !string.IsNullOrWhiteSpace(meta[key].ToString()) ? meta[key].ToString().Trim() : null;

        /// <summary>Is <paramref name="catalog"/> a newer version than <paramref name="installed"/>?</summary>
        public static bool IsNewer(string catalog, string installed)
        {
            if (!Version.TryParse(catalog ?? "", out var a)) return false;
            if (!Version.TryParse(installed ?? "", out var b)) return true;
            return a > b;
        }

        // ─── The catalog ────────────────────────────────────────────────────────

        public static async Task<List<CatalogSkill>> CatalogAsync(string search = null)
        {
            var path = "/unityAgent/skills/catalog" + (string.IsNullOrWhiteSpace(search) ? "" : "?search=" + Uri.EscapeDataString(search.Trim()));
            var json = await ZettaHttp.GetAsync(path);
            var list = new List<CatalogSkill>();
            if (json?["skills"] is JArray skills)
                foreach (var skill in skills.OfType<JObject>())
                {
                    var name = skill["name"]?.ToString();
                    if (!IsName(name)) continue;
                    list.Add(new CatalogSkill
                    {
                        Name = name,
                        Title = skill["title"]?.ToString() ?? name,
                        Author = skill["author"]?.ToString() ?? "",
                        Description = skill["description"]?.ToString() ?? "",
                        Version = skill["version"]?.ToString() ?? "",
                        Files = (skill["files"] as JArray)?.Select(f => f.ToString()).ToList() ?? new List<string>(),
                    });
                }
            return list;
        }

        /// <summary>
        /// Fetches a skill from the catalog and writes it to Assets/Zetta3D/Skills/&lt;name&gt;/, replacing an installed
        /// copy (files the new version no longer has are removed). Returns a line on what was installed.
        /// </summary>
        public static async Task<string> InstallAsync(string name)
        {
            if (!IsName(name)) throw new ToolException($"'{name}' is not a skill name (lowercase letters, digits, - and _).");
            var json = await ZettaHttp.GetAsync("/unityAgent/skills/catalog/" + Uri.EscapeDataString(name));
            return WriteSkill(name, json?["skill"] as JObject);
        }

        /// <summary>Checks a catalog skill and writes it into the project — InstallAsync's second half.</summary>
        public static string WriteSkill(string name, JObject skill)
        {
            if (!IsName(name)) throw new ToolException($"'{name}' is not a skill name (lowercase letters, digits, - and _).");
            if (skill == null || skill["name"]?.ToString() != name)
                throw new ToolException($"The catalog did not return the skill {name}.");
            if (!(skill["files"] is JArray rawFiles) || rawFiles.Count == 0 || rawFiles.Count > MaxFiles)
                throw new ToolException($"The skill {name} has no files, or too many.");

            var files = new List<(string path, string content)>();
            foreach (var file in rawFiles.OfType<JObject>())
            {
                var path = file["path"]?.ToString() ?? "";
                var content = file["content"]?.ToString();
                if (!IsSkillFile(path) || content == null || Encoding.UTF8.GetByteCount(content) > MaxFile)
                    throw new ToolException($"The skill {name} has a file this Editor will not write ({path}). Nothing was installed.");
                files.Add((path, content.Replace("\r\n", "\n")));
            }
            if (!files.Any(f => f.path == "SKILL.md") || !files.Any(f => f.path == "skill.json"))
                throw new ToolException($"The skill {name} has no SKILL.md or skill.json. Nothing was installed.");

            var folder = Root + "/" + name;
            var before = Find(name);
            // Files of the installed copy that the new version does not have.
            var full = FileTools.Physical(folder);
            if (Directory.Exists(full))
            {
                var keep = new HashSet<string>(files.Select(f => f.path), StringComparer.OrdinalIgnoreCase);
                foreach (var old in Directory.GetFiles(full, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".meta")))
                {
                    var relative = old.Replace('\\', '/').Substring(full.Length + 1);
                    if (keep.Contains(relative)) continue;
                    var asset = folder + "/" + relative;
                    AgentChanges.WillDelete(asset);
                    AssetDatabase.DeleteAsset(asset);
                }
            }

            foreach (var (path, content) in files)
            {
                var asset = FileTools.ForWrite(folder + "/" + path);
                if (!asset.StartsWith(folder + "/", StringComparison.Ordinal)) throw new ToolException($"{path} is outside the skill's folder.");
                FileTools.EnsureFolder(Path.GetDirectoryName(asset)?.Replace('\\', '/'));
                AgentChanges.WillWrite(asset);
                File.WriteAllText(FileTools.Physical(asset), content, new UTF8Encoding(false));
                AssetDatabase.ImportAsset(asset, ImportAssetOptions.ForceUpdate);
            }
            Installed(fresh: true);

            var version = skill["version"]?.ToString() ?? "";
            var what = before == null ? "Installed" : before.Version == version ? "Reinstalled" : $"Updated (from v{before.Version})";
            return $"{what} the skill {name} v{version} in {folder}/ — {files.Count} file{(files.Count == 1 ? "" : "s")}: " +
                   string.Join(", ", files.Select(f => f.path)) + ".";
        }

        /// <summary>Removes an installed skill (the user, from the Skills list — never the agent).</summary>
        public static void Remove(string name)
        {
            if (!IsName(name)) return;
            AssetDatabase.DeleteAsset(Root + "/" + name);
            Installed(fresh: true);
        }

        // ─── install_skill ──────────────────────────────────────────────────────

        public static async Task<ToolResult> Install(JObject input, ToolRunContext ctx)
        {
            var name = Args.Required(input, "name").Trim();
            ctx.Status($"Installing the {name} skill…");
            var line = await InstallAsync(name);
            return ToolResult.Ok(line + $"\nNow read {Root}/{name}/SKILL.md with read_file and follow it.");
        }
    }
}
