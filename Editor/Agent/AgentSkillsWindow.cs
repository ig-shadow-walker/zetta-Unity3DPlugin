using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Zetta3D.Editor.Agent
{
    /// <summary>
    /// The skills list (<see cref="AgentSkillsList"/>) in a window of its own — the same list the Skills button in
    /// the chat box shows, for when it should stay open.
    /// </summary>
    public sealed class AgentSkillsWindow : EditorWindow
    {
        AgentSkillsList _list;

        [MenuItem("Window/Zetta 3D/Agent Skills", priority = 5)]
        public static void Open()
        {
            var window = GetWindow<AgentSkillsWindow>();
            window.titleContent = new GUIContent("Agent Skills");
            window.minSize = new Vector2(380, 320);
            window.Show();
            window.Focus();
        }

        void CreateGUI()
        {
            var root = ZettaUI.Root(rootVisualElement);
            root.style.paddingLeft = 12;
            root.style.paddingRight = 12;
            root.style.paddingTop = 10;
            root.style.paddingBottom = 12;
            _list = new AgentSkillsList();
            root.Add(_list);
        }

        void OnFocus() => _list?.Refresh();
    }
}
