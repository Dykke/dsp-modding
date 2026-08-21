using HarmonyLib;

namespace PowerGridIsolator
{
    /// <summary>
    /// Registers <see cref="TagTool"/> into <c>PlayerAction_Build.tools[]</c>
    /// and toggles it active on the configured hotkey - see
    /// <see cref="TagTool"/>'s class doc for why this (not per-frame
    /// <c>Input</c> polling in a bare <c>Update()</c>) is required.
    ///
    /// Pattern mirrors `SelectionTool_Patches.cs` from the RateMonitor
    /// reference mod already in this repo
    /// (`cursor-stuff\sample-working-mods\DSP_Mod_Support-main-Starfi5h\RateMonitor\`),
    /// simplified: no drag-select, no cold-start "activate next tick"
    /// bookkeeping - just "hotkey down while inactive -> become the active
    /// tool" / "hotkey down while already active -> deactivate".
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
            bool viaHotkey = Plugin.Config.ToggleTagModeKey.Value.IsDown();
            bool hotkeyDown = viaButton || viaHotkey;
            toggleRequested = false;

            // Diagnostic: which entry point actually fired. Both funnel
            // into the same log lines further down (tag mode ON/OFF), so
            // a report of "the icon works but the hotkey doesn't" can't
            // otherwise be distinguished from "both worked, one just went
            // unnoticed" by reading the log alone.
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
                // tick - the vanilla DetermineActive() body above (which
                // already ran, since this is a Postfix) re-derives
                // cmd.mode from player.inhandItemId every single tick, so
                // if the player still has any item selected/in-hand, it
                // gets reasserted right back next tick and this tool's own
                // DetermineActive() (controller.cmd.mode == 0) never
                // passes - the window never appears, no matter how many
                // times this Postfix runs. Also clearing the held item
                // (mirrors RateMonitor's own EscLogic()) breaks that
                // reassertion cycle for good, not just for one tick.
                __instance.player.SetHandItems(0, 0);
                __instance.player.controller.cmd.SetNoneCommand();
                tool.IsEnable = true;
                __result = true;
            }
        }
    }
}
