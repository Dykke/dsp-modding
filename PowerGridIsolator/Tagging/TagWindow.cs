using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// Small draggable IMGUI window (<c>GUILayout.Window</c> +
    /// <c>GUI.DragWindow</c>, no CommonAPI dependency) shown while
    /// <see cref="TagTool"/> is active: hover status, and a button per
    /// group (1-MaxGroups) to pick which group left-clicking a pole
    /// assigns to. The drag-select area itself is drawn by
    /// <see cref="DragBoxGridPatch"/> as a terrain-conforming grid
    /// highlight, and the live selection count is DSP's own native
    /// cursor-tooltip text (<c>TagTool</c> sets <c>actionBuild.model.cursorText</c>
    /// directly) rather than anything drawn by this window.
    /// </summary>
    internal static class TagWindow
    {
        private const int WindowId = 872341001;
        private static Rect windowRect = new Rect(140f, 140f, 260f, 0f);

        /// <summary>True while the mouse is over this window's rect this frame - <see cref="TagTool"/> reads this to avoid double-handling a click as both a button press and a world tag.</summary>
        public static bool MouseOverWindow { get; private set; }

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
            GUILayout.Label("Right-click/drag over poles to clear them back to group 0.\nRight-click empty ground to exit.");

            GUI.DragWindow(new Rect(0f, 0f, 10000f, 20f));
        }
    }
}
