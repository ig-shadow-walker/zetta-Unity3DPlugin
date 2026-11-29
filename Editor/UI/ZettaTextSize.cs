using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace Zetta3D.Editor
{
    /// <summary>
    /// TEXT SIZE FOR THE WHOLE PLUGIN (2026-11-28): every Zetta window and page — the Studio, My Generations, Pipelines, the
    /// agent's chat, its History and Memory, the Preferences page — reads larger or smaller together.
    ///
    /// THE STANDARD IS UNITY'S OWN. Step 0 draws the plugin at the sizes Unity draws its editor at, and Unity's UI Scaling
    /// preference scales them as it scales the editor. A step moves every size in Zetta.uss by that many points: the root
    /// of each window carries one <c>z-text-*</c> class, and the stylesheet's size variables follow it.
    ///
    /// A− / A+ sit in the window's header; ⌘− / ⌘= (Ctrl on Windows) do the same anywhere in a Zetta window, and ⌘0 goes
    /// back to the standard. Kept per machine, in EditorPrefs.
    /// </summary>
    public static class ZettaTextSize
    {
        public const int Min = -2;
        public const int Max = 8;

        /// <summary>The step changed — every open Zetta window follows.</summary>
        public static event Action Changed;

        public static int Step
        {
            get => ZettaPrefs.TextSize;
            set
            {
                var step = Math.Max(Min, Math.Min(Max, value));
                if (step == ZettaPrefs.TextSize) return;
                ZettaPrefs.TextSize = step;
                Changed?.Invoke();
            }
        }

        static string ClassFor(int step) => step == 0 ? null : step < 0 ? "z-text-m" + -step : "z-text-p" + step;

        /// <summary>Keeps <paramref name="root"/> at the chosen size while it is on screen, and answers the shortcuts in it.</summary>
        public static void Follow(VisualElement root)
        {
            ZettaUI.WhileOnScreen(root, h => Changed += h, h => Changed -= h, () => Apply(root));
            Apply(root);
            root.RegisterCallback<KeyDownEvent>(Keys, TrickleDown.TrickleDown);
        }

        static void Apply(VisualElement root)
        {
            for (var step = Min; step <= Max; step++)
            {
                var name = ClassFor(step);
                if (name != null) root.RemoveFromClassList(name);
            }
            var current = ClassFor(Step);
            if (current != null) root.AddToClassList(current);
        }

        /// <summary>⌘= / ⌘− / ⌘0 (Ctrl on Windows): larger, smaller, standard.</summary>
        static void Keys(KeyDownEvent e)
        {
            if (!e.actionKey) return;
            int? next = e.keyCode switch
            {
                KeyCode.Equals or KeyCode.Plus or KeyCode.KeypadPlus => Step + 1,
                KeyCode.Minus or KeyCode.KeypadMinus => Step - 1,
                KeyCode.Alpha0 or KeyCode.Keypad0 => 0,
                _ => null,
            };
            if (next == null) return;
            Step = next.Value;
            e.StopImmediatePropagation();
        }

        /// <summary>A− and A+, each disabled at its end of the range.</summary>
        public static VisualElement Controls()
        {
            var key = Application.platform == RuntimePlatform.OSXEditor ? "⌘" : "Ctrl+";
            var row = new VisualElement().Classes("z-row");
            var smaller = ZettaUI.Button("A−", () => Step--, "z-button--ghost", "z-button--small");
            smaller.tooltip = $"Smaller text ({key}−). {key}0 sets it back to Unity's size.";
            var larger = ZettaUI.Button("A+", () => Step++, "z-button--ghost", "z-button--small");
            larger.tooltip = $"Larger text ({key}=). {key}0 sets it back to Unity's size.";
            row.Add(smaller);
            row.Add(larger);

            void Sync()
            {
                smaller.SetEnabled(Step > Min);
                larger.SetEnabled(Step < Max);
            }

            ZettaUI.WhileOnScreen(row, h => Changed += h, h => Changed -= h, Sync);
            Sync();
            return row;
        }
    }
}
