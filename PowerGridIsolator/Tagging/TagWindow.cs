using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// Small draggable IMGUI window shown while <see cref="TagTool"/> is
    /// active: hover status, and a button per group (1-MaxGroups) to pick
    /// which group left-clicking a pole assigns to.
    ///
    /// Replaces the original mouse-scroll-to-cycle-group design, which
    /// never worked in-game (see <see cref="TagTool"/>'s class doc) - the
    /// user pointed at RateMonitor's and DSPCalculator's own tool windows
    /// as the UX model, so this mirrors RateMonitor's
    /// `UI/UIWindow.cs` (`GUILayout.Window` + `GUI.DragWindow`, plain
    /// IMGUI, no CommonAPI dependency - consistent with this mod's
    /// existing no-CommonAPI design).
    ///
    /// Also draws <see cref="TagTool.DragSelectionRect"/> as a translucent
    /// box while the player drag-selects multiple poles at once.
    /// </summary>
    internal static class TagWindow
    {
        private const int WindowId = 872341001;
        private static Rect windowRect = new Rect(140f, 140f, 260f, 0f);

        /// <summary>True while the mouse is over this window's rect this frame - <see cref="TagTool"/> reads this to avoid double-handling a click as both a button press and a world tag.</summary>
        public static bool MouseOverWindow { get; private set; }

        private static readonly Texture2D dragBoxTexture = MakeSolidTexture(new Color(0.4f, 0.8f, 1f, 0.25f));
        private static readonly Texture2D dragBoxBorderTexture = MakeSolidTexture(new Color(0.4f, 0.8f, 1f, 0.9f));

        public static void OnGUI()
        {
            MouseOverWindow = false;

            TagTool tool = TagToolInitPatch.tool;
            if (tool == null || !tool.active) return;

            windowRect = GUILayout.Window(WindowId, windowRect, id => DrawWindow(tool), "PowerGridIsolator - Tag Mode");

            if (Event.current != null)
            {
                MouseOverWindow = windowRect.Contains(Event.current.mousePosition);
            }

            if (tool.DragSelectionRect.HasValue)
            {
                DrawDragBox(tool.DragSelectionRect.Value);
            }
        }

        private static void DrawDragBox(Rect rect)
        {
            GUI.DrawTexture(rect, dragBoxTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width, 2f), dragBoxBorderTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), dragBoxBorderTexture);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 2f, rect.height), dragBoxBorderTexture);
            GUI.DrawTexture(new Rect(rect.xMax - 2f, rect.y, 2f, rect.height), dragBoxBorderTexture);
        }

        private static Texture2D MakeSolidTexture(Color color)
        {
            var texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            return texture;
        }

        private static void DrawWindow(TagTool tool)
        {
            GUILayout.Label(tool.IsHoveringPole ? "Pole under cursor" : "No pole under cursor");

            GUILayout.Space(6f);
            GUILayout.Label("Group (left-click/drag over poles to assign):");

            int max = Mathf.Max(1, Plugin.Config.MaxGroups.Value);
            GUILayout.BeginHorizontal();
            for (int group = 1; group <= max; group++)
            {
                bool isCurrent = group == tool.CurrentGroup;
                string label = isCurrent ? "[" + group + "]" : group.ToString();
                if (GUILayout.Button(label, GUILayout.Width(28f)))
                {
                    tool.SetCurrentGroup(group);
                }
                if (group % 5 == 0 && group != max)
                {
                    GUILayout.EndHorizontal();
                    GUILayout.BeginHorizontal();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.Label("Right-click/drag over poles to clear them back to group 0.");

            GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
        }
    }
}
