using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Zetta3D.Editor.Studio;
using Object = UnityEngine.Object;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// THE LIBRARY BESIDE THE CHAT (as Agent 3D has it on zetta3d.ai): the user's 3D models and pictures, on two tabs.
    /// Drag one into the chat — or pick several and drag them together — and it goes along with the next message as a
    /// tag the agent works on by its id: a picture to edit or build 3D from, a model to import or finish. A model also
    /// drops straight into the Scene view or the Hierarchy, as from the 3D Studio's library.
    /// </summary>
    public class AgentLibraryPanel : VisualElement
    {
        /// <summary>The library items on a drag (a List of <see cref="AgentMention"/>), read by the chat.</summary>
        public const string DragKey = "Zetta3D.AgentLibrary";
        const int PageSize = 24;
        /// <summary>Shown again after this long, the library asks the server for what is new.</summary>
        static readonly TimeSpan Stale = TimeSpan.FromSeconds(60);

        /// <summary>Items to tag in the message box (double-click, the menu, or Add to chat).</summary>
        public event Action<List<AgentMention>> AddToChat;
        /// <summary>The ✕ in the header.</summary>
        public event Action CloseRequested;
        /// <summary>A short note for the user: an import done, a picture saved, something that went wrong.</summary>
        public event Action<string> Notified;

        readonly Button _modelsTab;
        readonly Button _imagesTab;
        readonly TextField _search;
        readonly ScrollView _scroll;
        readonly VisualElement _grid;
        readonly Label _status;
        readonly Button _more;
        readonly VisualElement _pickBar;
        readonly Label _pickCount;

        string _tab = ZettaPrefs.AgentLibraryTab == "images" ? "images" : "models";
        int _page;
        int _request;
        DateTime _loadedAt = DateTime.MinValue;
        IVisualElementScheduledItem _searchDelay;

        /// <summary>What is picked, in the order it was picked — dragged and added together.</summary>
        readonly List<AgentMention> _picked = new List<AgentMention>();
        /// <summary>The library rows behind the tiles, by tag key: a model's import and Scene drop need the row.</summary>
        readonly Dictionary<string, Generation> _models = new Dictionary<string, Generation>();
        readonly Dictionary<string, ImagePost> _pictures = new Dictionary<string, ImagePost>();

        public AgentLibraryPanel()
        {
            AddToClassList("z-agent-side");
            AddToClassList("z-agent-library");

            var head = new VisualElement().Classes("z-agent-side-head");
            head.Add(new Label("Library").Classes("z-section-title", "z-grow"));
            var refresh = ZettaUI.Button("↻", () => Reload(), "z-button--ghost", "z-button--small");
            refresh.tooltip = "Look for new models and pictures";
            head.Add(refresh);
            var close = ZettaUI.Button("✕", () => CloseRequested?.Invoke(), "z-button--ghost", "z-button--small");
            close.tooltip = "Hide the library";
            head.Add(close);
            Add(head);

            var tabs = new VisualElement().Classes("z-agent-lib-tabs");
            _modelsTab = ZettaUI.Button("3D models", () => ShowTab("models"), "z-agent-lib-tab");
            _imagesTab = ZettaUI.Button("Pictures", () => ShowTab("images"), "z-agent-lib-tab");
            tabs.Add(_modelsTab);
            tabs.Add(_imagesTab);
            Add(tabs);

            _search = ZettaUI.TextInput("Search", "", 120);
            _search.AddToClassList("z-agent-lib-search");
            _search.RegisterValueChangedCallback(_ =>
            {
                // Asked once the typing stops, not on every key.
                _searchDelay?.Pause();
                _searchDelay = schedule.Execute(() => Reload());
                _searchDelay.ExecuteLater(350);
            });
            Add(_search);

            Add(ZettaUI.Hint("Drag into the chat. Click to pick several; double-click adds one.").Classes("z-agent-lib-hint"));

            _pickBar = new VisualElement().Classes("z-agent-lib-pickbar").Visible(false);
            _pickCount = new Label().Classes("z-grow");
            _pickBar.Add(_pickCount);
            _pickBar.Add(ZettaUI.Button("Add to chat", () => SendToChat(_picked.ToList()), "z-button--small"));
            _pickBar.Add(ZettaUI.Button("Clear", ClearPicked, "z-button--ghost", "z-button--small"));
            Add(_pickBar);

            _scroll = new ScrollView(ScrollViewMode.Vertical).Classes("z-agent-lib-scroll");
            _grid = new VisualElement().Classes("z-agent-lib-grid");
            _scroll.Add(_grid);
            _status = ZettaUI.Hint("").Classes("z-agent-lib-status");
            _scroll.Add(_status);
            _more = ZettaUI.Button("Load more", () => _ = Load(_page + 1), "z-button--small", "z-agent-lib-more").Visible(false);
            _scroll.Add(_more);
            Add(_scroll);

            SyncTabs();
        }

        /// <summary>The library came into view: load it the first time, or again when what it shows is old.</summary>
        public void Shown()
        {
            if (DateTime.UtcNow - _loadedAt > Stale) Reload();
        }

        /// <summary>Loads the first page again — after a search, a tab change, a refresh, or something new was made.</summary>
        public void Reload()
        {
            _page = 0;
            _ = Load(1);
        }

        void ShowTab(string tab)
        {
            if (tab == _tab) return;
            _tab = tab;
            ZettaPrefs.AgentLibraryTab = tab;
            SyncTabs();
            Reload();
        }

        void SyncTabs()
        {
            _modelsTab.EnableInClassList("z-agent-lib-tab--active", _tab == "models");
            _imagesTab.EnableInClassList("z-agent-lib-tab--active", _tab == "images");
        }

        async Task Load(int page)
        {
            var request = ++_request;
            var models = _tab == "models";
            _more.SetEnabled(false);
            if (page == 1)
            {
                _grid.Clear();
                _models.Clear();
                _pictures.Clear();
                _status.text = "Loading your library…";
                _status.RemoveFromClassList("z-error");
            }
            try
            {
                var search = string.IsNullOrWhiteSpace(_search.value) ? null : _search.value.Trim();
                int total, received;
                if (models)
                {
                    // Finished models only: one still being made can't be imported or finished yet.
                    var result = await ZettaApi.ListGenerationsAsync(page, PageSize, search, null, new[] { "success" });
                    if (request != _request) return;
                    total = result.Total;
                    received = result.Items.Count;
                    // A Gaussian splat is not supported in Unity, so it is not offered here.
                    foreach (var generation in result.Items.Where(g => !g.IsSplat))
                    {
                        var mention = AgentMention.Model(generation);
                        if (mention == null || _models.ContainsKey(mention.Key)) continue;
                        _models[mention.Key] = generation;
                        _grid.Add(Tile(mention));
                    }
                }
                else
                {
                    var result = await ZettaApi.ListImagesAsync(page, PageSize, search);
                    if (request != _request) return;
                    total = result.Total;
                    received = result.Items.Count;
                    foreach (var post in result.Items.Where(p => p.Images.Count > 0))
                    {
                        var mention = AgentMention.Picture(post);
                        if (mention == null || _pictures.ContainsKey(mention.Key)) continue;
                        _pictures[mention.Key] = post;
                        _grid.Add(Tile(mention));
                    }
                }
                _page = page;
                _loadedAt = DateTime.UtcNow;
                var shown = _grid.childCount;
                _status.text = shown > 0 ? "" : search != null
                    ? "Nothing matches that search."
                    : models ? "Models you make with Zetta 3D appear here." : "Pictures you make with Zetta 3D appear here.";
                _more.Visible((page - 1) * PageSize + received < total);
            }
            catch (ZettaApiException e)
            {
                if (request != _request) return;
                _status.text = "Your library could not be loaded. " + ZettaCatalog.Explain(e);
                _status.AddToClassList("z-error");
            }
            finally
            {
                if (request == _request) _more.SetEnabled(true);
            }
        }

        // ─── Tiles ───────────────────────────────────────────────────────────────────

        VisualElement Tile(AgentMention item)
        {
            var tile = new VisualElement().Classes("z-agent-lib-tile");
            tile.userData = item.Key;
            var image = new VisualElement().Classes("z-agent-lib-image");
            // The same cache keys as the 3D Studio's library, so a picture loaded there is not fetched again.
            if (item.Kind == "model") ZettaUI.ThumbnailInto(image, item.ThumbUrl, "gen-" + item.Id, item.Feature);
            else ZettaUI.LoadInto(image, item.ThumbUrl, "img-" + item.Id);
            image.Add(new Label("✓").Classes("z-agent-lib-check"));
            tile.Add(image);
            tile.Add(new Label(item.Path).Classes("z-agent-lib-title"));
            tile.tooltip = item.Path + (item.Kind == "model"
                ? "\nDrag into the chat, the Scene view or the Hierarchy. Right-click for more."
                : "\nDrag into the chat. Right-click for more.");
            tile.EnableInClassList("z-agent-lib-tile--picked", IsPicked(item));

            Vector2? pressed = null;
            tile.RegisterCallback<MouseDownEvent>(e =>
            {
                if (e.button != 0) return;
                if (e.clickCount == 2)
                {
                    pressed = null;
                    // The first click picked it; adding it is what the double-click meant.
                    Unpick(item);
                    SendToChat(new List<AgentMention> { item });
                    return;
                }
                pressed = e.mousePosition;
            });
            tile.RegisterCallback<MouseMoveEvent>(e =>
            {
                if (pressed == null || (e.pressedButtons & 1) == 0) return;
                if ((e.mousePosition - pressed.Value).sqrMagnitude < 36) return;
                pressed = null;
                BeginDrag(item);
            });
            // A quick drag leaves the tile before a move is seen inside it.
            tile.RegisterCallback<MouseLeaveEvent>(e =>
            {
                if (pressed != null && (e.pressedButtons & 1) != 0) BeginDrag(item);
                pressed = null;
            });
            tile.RegisterCallback<MouseUpEvent>(e =>
            {
                if (e.button == 1)
                {
                    ShowMenu(item);
                    return;
                }
                if (e.button != 0 || pressed == null) return;
                pressed = null;
                TogglePick(item);
            });
            return tile;
        }

        bool IsPicked(AgentMention item) => _picked.Any(p => p.Key == item.Key);

        void TogglePick(AgentMention item)
        {
            if (IsPicked(item)) Unpick(item);
            else
            {
                _picked.Add(item);
                SyncPicked();
            }
        }

        void Unpick(AgentMention item)
        {
            _picked.RemoveAll(p => p.Key == item.Key);
            SyncPicked();
        }

        void ClearPicked()
        {
            _picked.Clear();
            SyncPicked();
        }

        void SyncPicked()
        {
            foreach (var tile in _grid.Children())
                tile.EnableInClassList("z-agent-lib-tile--picked", tile.userData is string key && _picked.Any(p => p.Key == key));
            _pickCount.text = $"{_picked.Count} picked";
            _pickBar.Visible(_picked.Count > 0);
        }

        /// <summary>What a press on this tile acts on: everything picked when it is one of them, otherwise itself.</summary>
        List<AgentMention> Acting(AgentMention item) =>
            IsPicked(item) ? _picked.ToList() : new List<AgentMention> { item };

        void SendToChat(List<AgentMention> items)
        {
            if (items.Count == 0) return;
            AddToChat?.Invoke(items);
            ClearPicked();
        }

        void BeginDrag(AgentMention item)
        {
            var items = Acting(item);
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = Array.Empty<Object>();
            DragAndDrop.paths = Array.Empty<string>();
            DragAndDrop.SetGenericData(DragKey, items);
            // One model also drops into the Scene view or the Hierarchy (see LibraryDrag), placed where it lands.
            if (items.Count == 1 && items[0].Kind == "model" && _models.TryGetValue(items[0].Key, out var generation))
                DragAndDrop.SetGenericData(LibraryDrag.DataKey, generation);
            DragAndDrop.StartDrag(items.Count == 1 ? items[0].Path : $"{items.Count} library items");
        }

        void ShowMenu(AgentMention item)
        {
            var items = Acting(item);
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent(items.Count == 1 ? "Add to chat" : $"Add {items.Count} to chat"), false, () => SendToChat(items));
            menu.AddSeparator("");
            if (item.Kind == "model" && _models.TryGetValue(item.Key, out var generation))
            {
                menu.AddItem(new GUIContent("Import into the project"), false, () => _ = Import(generation, false));
                menu.AddItem(new GUIContent("Place in the scene"), false, () => _ = Import(generation, true));
            }
            else if (item.Kind == "picture" && _pictures.TryGetValue(item.Key, out var post))
            {
                menu.AddItem(new GUIContent("Save into the project"), false, () => _ = Save(post));
            }
            menu.ShowAsContext();
        }

        // ─── Import, save ────────────────────────────────────────────────────────────

        async Task Import(Generation generation, bool place)
        {
            try
            {
                var existing = StudioAssets.FindImported(generation.Id);
                if (existing != null)
                {
                    // Already in the project: nothing to download again.
                    if (place) ZettaImporter.Place(generation, new List<string> { AssetDatabase.GetAssetPath(existing) }, new ZettaImporter.Placement());
                    else EditorGUIUtility.PingObject(existing);
                    return;
                }
                Notify($"Importing {generation.DisplayTitle}…");
                var result = await ZettaImporter.ImportAsync(generation, null, place ? new ZettaImporter.Placement() : null);
                if (!place && result.MainAssetPath != null) EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(result.MainAssetPath));
                Notify("Imported " + generation.DisplayTitle);
            }
            catch (ZettaApiException e)
            {
                Notify(ZettaCatalog.Explain(e));
            }
            catch (Exception e)
            {
                Notify("Could not import the model: " + e.Message);
            }
        }

        async Task Save(ImagePost post)
        {
            var stored = post.Images.FirstOrDefault();
            if (stored == null) return;
            try
            {
                var bytes = await ZettaHttp.DownloadAsync(stored.Url);
                var path = StudioAssets.SaveImage(bytes, stored.ContentType, string.IsNullOrWhiteSpace(post.Prompt) ? $"image-{post.Id}" : post.Prompt, "default");
                EditorGUIUtility.PingObject(AssetDatabase.LoadMainAssetAtPath(path));
                Notify("Saved to " + path);
            }
            catch (ZettaApiException e)
            {
                Notify(ZettaCatalog.Explain(e));
            }
            catch (Exception e)
            {
                Notify("Could not save the picture: " + e.Message);
            }
        }

        void Notify(string message) => Notified?.Invoke(message);
    }
}
