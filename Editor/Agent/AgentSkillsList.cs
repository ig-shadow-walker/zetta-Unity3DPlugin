using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// The skills list: every skill in the Zetta skill catalog for Unity, each with its name, author and description,
    /// and Add to project, Update or Remove. Skills that are only in this project (removed from the catalog, or
    /// written here by hand) come after. Shown by the Skills button in the chat box and by the Agent Skills window.
    /// </summary>
    public sealed class AgentSkillsList : VisualElement
    {
        readonly VisualElement _list;
        readonly TextField _search;
        List<CatalogSkill> _catalog;
        string _error;
        bool _loading;
        readonly HashSet<string> _busy = new HashSet<string>();
        readonly Dictionary<string, string> _failed = new Dictionary<string, string>();
        IVisualElementScheduledItem _searchDelay;

        /// <param name="openWindow">When set, a button that opens the list in its own window.</param>
        public AgentSkillsList(Action openWindow = null)
        {
            style.flexGrow = 1;

            var head = ZettaUI.Row();
            head.Add(ZettaUI.Title("Skills"));
            head.Add(ZettaUI.Spacer());
            var refresh = ZettaUI.Button("↻", () => _ = Load(), "z-button--ghost", "z-button--small");
            refresh.tooltip = "Load the catalog again";
            head.Add(refresh);
            if (openWindow != null)
            {
                var pop = ZettaUI.Button("⧉", openWindow, "z-button--ghost", "z-button--small");
                pop.tooltip = "Open in a window";
                head.Add(pop);
            }
            Add(head);

            Add(ZettaUI.Hint("Playbooks the agent follows for whole kinds of jobs. Added skills go into " +
                             SkillTools.Root + ", with your game's files."));

            _search = ZettaUI.TextInput("Search skills…", "", 120);
            _search.style.marginTop = 6;
            _search.style.marginBottom = 6;
            _search.RegisterValueChangedCallback(evt =>
            {
                _searchDelay?.Pause();
                _searchDelay = _search.schedule.Execute(() => _ = Load()).StartingIn(350);
            });
            Add(_search);

            var scroll = new ScrollView();
            scroll.style.flexGrow = 1;
            _list = new VisualElement();
            scroll.Add(_list);
            Add(scroll);

            Render();
            // Loads the catalog when the list is shown, and again when the user signs in or out.
            ZettaUI.WhileOnScreen(this, h => ZettaAuth.Changed += h, h => ZettaAuth.Changed -= h, () => _ = Load());
        }

        /// <summary>Reads the installed skills again and redraws (the window calls it when it gets focus).</summary>
        public void Refresh()
        {
            SkillTools.Installed(fresh: true);
            Render();
        }

        async Task Load()
        {
            if (!ZettaAuth.IsSignedIn)
            {
                Render();
                return;
            }
            _loading = true;
            Render();
            try
            {
                _catalog = await SkillTools.CatalogAsync(_search.value);
                _error = null;
            }
            catch (ZettaApiException e)
            {
                _error = e.Message;
            }
            catch (Exception e)
            {
                _error = "The catalog could not be loaded: " + e.Message;
            }
            _loading = false;
            Render();
        }

        void Render()
        {
            _list.Clear();
            var installed = SkillTools.Installed();

            if (!ZettaAuth.IsSignedIn)
                _list.Add(ZettaUI.Hint("Sign in to Zetta 3D to see the skills you can add."));
            else if (_loading && _catalog == null)
                _list.Add(ZettaUI.Hint("Loading…"));
            else if (_error != null)
                _list.Add(new Label(_error).Classes("z-error"));
            else if (_catalog == null || _catalog.Count == 0)
                _list.Add(ZettaUI.Hint(string.IsNullOrWhiteSpace(_search.value) ? "There are no skills yet." : "No skill matches that search."));
            else
                foreach (var skill in _catalog)
                    _list.Add(CatalogCard(skill, installed.FirstOrDefault(s => s.Name == skill.Name)));

            // Installed here but not in the catalog list: removed from it, written by hand, or hidden by the search.
            var words = (_search.value ?? "").ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var only = installed
                .Where(s => _catalog == null || _catalog.All(c => c.Name != s.Name))
                .Where(s => _catalog == null || words.Length == 0 ||
                            words.All(w => $"{s.Name} {s.Title} {s.Author} {s.Description}".ToLowerInvariant().Contains(w)))
                .ToList();
            if (only.Count > 0)
            {
                var title = ZettaUI.Title(_catalog == null ? "In this project" : "Only in this project");
                title.style.marginTop = 10;
                _list.Add(title);
                foreach (var skill in only) _list.Add(InstalledCard(skill));
            }
        }

        VisualElement CatalogCard(CatalogSkill skill, InstalledSkill installed)
        {
            var card = Card(skill.Title, skill.Author, skill.Version, skill.Description);
            var buttons = ZettaUI.Row();
            if (_busy.Contains(skill.Name))
            {
                var wait = ZettaUI.Button(installed == null ? "Adding…" : "Updating…", null, "z-button--small");
                wait.SetEnabled(false);
                buttons.Add(wait);
            }
            else if (installed == null)
                buttons.Add(ZettaUI.Button("Add to project", () => _ = Install(skill.Name), "z-button--primary", "z-button--small"));
            else
            {
                if (SkillTools.IsNewer(skill.Version, installed.Version))
                    buttons.Add(ZettaUI.Button($"Update to v{skill.Version}", () => _ = Install(skill.Name), "z-button--primary", "z-button--small"));
                else
                    buttons.Add(ZettaUI.Chip("In your project", "success"));
                AddInstalledButtons(buttons, installed);
            }
            card.Add(buttons);
            if (_failed.TryGetValue(skill.Name, out var failed))
                card.Add(new Label(failed).Classes("z-error"));
            return card;
        }

        VisualElement InstalledCard(InstalledSkill skill)
        {
            var card = Card(skill.Title, skill.Author, skill.Version, skill.Description);
            var buttons = ZettaUI.Row();
            AddInstalledButtons(buttons, skill);
            card.Add(buttons);
            return card;
        }

        void AddInstalledButtons(VisualElement buttons, InstalledSkill skill)
        {
            buttons.Add(ZettaUI.Spacer());
            var open = ZettaUI.Button("Open", () =>
            {
                var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(skill.SkillFile);
                if (asset == null) return;
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                AssetDatabase.OpenAsset(asset);
            }, "z-button--ghost", "z-button--small");
            open.tooltip = "Open its SKILL.md";
            buttons.Add(open);
            buttons.Add(ZettaUI.Button("Remove", () =>
            {
                if (!EditorUtility.DisplayDialog("Remove skill",
                        $"Remove the skill \"{skill.Title}\" from this project?\n\n{skill.Folder} is deleted. Changes you made to it are lost.",
                        "Remove", "Cancel")) return;
                SkillTools.Remove(skill.Name);
                Render();
            }, "z-button--ghost", "z-button--small"));
        }

        async Task Install(string name)
        {
            _busy.Add(name);
            _failed.Remove(name);
            Render();
            try
            {
                await SkillTools.InstallAsync(name);
            }
            catch (Exception e) when (e is ZettaApiException || e is ToolException)
            {
                _failed[name] = e.Message;
            }
            catch (Exception e)
            {
                _failed[name] = "Not added: " + e.Message;
            }
            _busy.Remove(name);
            Render();
        }

        static VisualElement Card(string title, string author, string version, string description)
        {
            var card = ZettaUI.Card();
            card.style.marginBottom = 6;
            var head = ZettaUI.Row();
            head.Add(ZettaUI.Text(title, "z-section-title"));
            head.Add(ZettaUI.Spacer());
            if (!string.IsNullOrEmpty(version)) head.Add(ZettaUI.Hint("v" + version));
            card.Add(head);
            if (!string.IsNullOrEmpty(author)) card.Add(ZettaUI.Hint("by " + author));
            if (!string.IsNullOrEmpty(description))
            {
                var about = ZettaUI.Text(description);
                about.style.whiteSpace = WhiteSpace.Normal;
                about.style.marginTop = 4;
                about.style.marginBottom = 4;
                card.Add(about);
            }
            return card;
        }
    }

    /// <summary>The Skills button's popup in the chat box: the skills list, anchored to the button.</summary>
    sealed class AgentSkillsPopup : PopupWindowContent
    {
        public static void Show(Rect activator) => UnityEditor.PopupWindow.Show(activator, new AgentSkillsPopup());

        public override Vector2 GetWindowSize() => new Vector2(400, 480);

        public override void OnGUI(Rect rect) { }

        public override void OnOpen()
        {
            var root = ZettaUI.Root(editorWindow.rootVisualElement);
            root.style.paddingLeft = 10;
            root.style.paddingRight = 10;
            root.style.paddingTop = 8;
            root.style.paddingBottom = 8;
            root.Add(new AgentSkillsList(() =>
            {
                editorWindow.Close();
                AgentSkillsWindow.Open();
            }));
        }
    }
}
