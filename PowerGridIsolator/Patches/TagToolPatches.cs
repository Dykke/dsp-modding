using HarmonyLib;
using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// Registers <see cref="TagTool"/> into <c>PlayerAction_Build.tools[]</c>
    /// and toggles it active on the configured hotkey - see
    /// <see cref="TagTool"/>'s class doc for why this (not per-frame
    /// <c>Input</c> polling in a bare <c>Update()</c>) is required.
    /// </summary>
    [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.Init))]
    internal static class TagToolInitPatch
    {
        internal static TagTool tool;

        [HarmonyPostfix]
        private static void Postfix(PlayerAction_Build __instance)
        {
            BuildTool[] existing = __instance.tools;
            if (existing == null) return;

            BuildTool[] extended = new BuildTool[existing.Length + 1];
            existing.CopyTo(extended, 0);
            tool = new TagTool();
            extended[extended.Length - 1] = tool;
            __instance.tools = extended;

            PowerGridIsolatorLog.Info("[tag] TagTool registered into PlayerAction_Build.tools. Total: " + extended.Length);
        }
    }

    [HarmonyPatch(typeof(PlayerAction_Build), nameof(PlayerAction_Build.DetermineActive))]
    internal static class TagToolActivatePatch
    {
        // Set by QuickBarButtonPatch's onClick handler so a mouse click on
        // the in-game icon toggles tag mode through the exact same path
        // as the hotkey - one toggle implementation, two entry points.
        private static bool toggleRequested;

        // DetermineActive() can run more than once within a single rendered
        // Unity frame (e.g. a catch-up burst of simulation ticks right as a
        // save finishes loading), but KeyboardShortcut.IsDown() stays true
        // for the whole frame - without this guard that reads as several
        // separate presses and the toggle nets back to where it started.
        // Time.frameCount only advances once per rendered frame regardless
        // of how many simulation ticks land inside it, so it's a safe key
        // to dedupe on.
        private static int hotkeyConsumedFrame = -1;

        public static void RequestToggle()
        {
            toggleRequested = true;
        }

        [HarmonyPostfix]
        private static void Postfix(PlayerAction_Build __instance, ref bool __result)
        {
            TagTool tool = TagToolInitPatch.tool;
            if (tool == null || !Plugin.Config.EnableIsolation.Value)
            {
                toggleRequested = false;
                return;
            }

            bool viaButton = toggleRequested;
            bool viaHotkey = false;
            if (Plugin.Config.ToggleTagModeKey.Value.IsDown() && Time.frameCount != hotkeyConsumedFrame)
            {
                viaHotkey = true;
                hotkeyConsumedFrame = Time.frameCount;
            }
            bool hotkeyDown = viaButton || viaHotkey;
            toggleRequested = false;

            // Which entry point fired - the ON/OFF lines further down don't
            // distinguish the two on their own.
            if (hotkeyDown && PowerGridIsolatorLog.IsDebugEnabled())
            {
                PowerGridIsolatorLog.Info("[tag] toggle triggered via " + (viaButton ? "quick-bar button" : "hotkey"));
            }

            if (tool.IsEnable && __instance.activeTool == tool)
            {
                if (hotkeyDown)
                {
                    // Next tick, this tool's own DetermineActive() (which
                    // reads IsEnable) returns false, and the engine's own
                    // tool-lifecycle management closes it - no need to
                    // call _Close() ourselves from outside the tool.
                    tool.IsEnable = false;
                    return;
                }
                __result = true;
                return;
            }

            if (hotkeyDown && __instance.blueprintMode == EBlueprintMode.None && VFInput.readyToBuild)
            {
                // SetNoneCommand() alone only resets cmd.mode for this one
                // tick - vanilla's own DetermineActive() body (which
                // already ran, since this is a Postfix) re-derives
                // cmd.mode from player.inhandItemId every tick, so it gets
                // reasserted right back next tick if an item is still
                // selected. Clearing the held item too breaks that cycle
                // for good, not just for one tick.
                __instance.player.SetHandItems(0, 0);
                __instance.player.controller.cmd.SetNoneCommand();
                tool.IsEnable = true;
                __result = true;
            }
        }
    }
}
