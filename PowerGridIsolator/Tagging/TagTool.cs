using BepInEx.Configuration;
using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// The interactive pole-tagging mode. Toggle with
    /// <c>Config.ToggleTagModeKey</c>, then while active: left-click a
    /// power pole to assign it to the current group, mouse-scroll changes
    /// the current group (1-MaxGroups), right-click a tagged pole clears
    /// it back to group 0 (vanilla). Works on already-built poles, not
    /// just newly placed ones - see <see cref="Tag"/>.
    ///
    /// Pole picking: DSP already runs a global, per-tick raycast into the
    /// world regardless of build-tool state
    /// (<c>GameMain.mainPlayer.controller.cmd.raycast</c>, a
    /// <c>RaycastLogic</c> populated every frame by the game itself - see
    /// `RaycastLogic.cs:219`'s `GameTick()`). No custom `BuildTool`
    /// subclass or raw `Physics.Raycast` needed; this mod just reads
    /// `raycast.castEntity.id`, the same way DSP's own
    /// `PlayerAction_Inspect` (building-panel hover/click) already does.
    ///
    /// Driven from <c>Plugin.Update()</c>/<c>Plugin.OnGUI()</c> - this
    /// class holds no MonoBehaviour of its own.
    /// </summary>
    internal static class TagTool
    {
        private static bool active;
        private static int currentGroup = 1;
        private static int hoveredEntityId;

        public static void Update()
        {
            if (!Plugin.Config.EnableIsolation.Value)
            {
                if (active) Deactivate();
                return;
            }

            KeyboardShortcut shortcut = Plugin.Config.ToggleTagModeKey.Value;

            // Diagnostic: fires only on an actual press of the configured
            // main key (Input.GetKeyDown is true for exactly one frame per
            // physical press, so this is not per-frame spam), regardless
            // of whether the modifier was also held. Added after a report
            // that the hotkey silently never registered - this isolates
            // "is the main key being detected at all" from "is the
            // modifier combo/KeyboardShortcut.IsDown() the problem",
            // without needing another guess-and-report round trip.
            if (PowerGridIsolatorLog.IsDebugEnabled() && Input.GetKeyDown(shortcut.MainKey))
            {
                PowerGridIsolatorLog.Info("[diag] main key '" + shortcut.MainKey + "' pressed. "
                    + "modifiersHeld=" + AllModifiersHeld(shortcut) + " shortcut.IsDown()=" + shortcut.IsDown());
            }

            if (shortcut.IsDown())
            {
                if (active) Deactivate();
                else Activate();
            }

            if (!active) return;

            hoveredEntityId = ResolveHoveredPole();

            float scroll = Input.GetAxis("Mouse ScrollWheel");
            if (scroll > 0f) CycleGroup(1);
            else if (scroll < 0f) CycleGroup(-1);

            if (hoveredEntityId > 0)
            {
                if (Input.GetMouseButtonDown(0)) Tag(hoveredEntityId, currentGroup);
                else if (Input.GetMouseButtonDown(1)) Tag(hoveredEntityId, 0);
            }
        }

        public static void DrawOverlay()
        {
            if (!active) return;

            string status = hoveredEntityId > 0 ? "pole under cursor" : "no pole under cursor";
            string label = "PowerGridIsolator - tagging group " + currentGroup + " (" + status + ")";
            GUI.Label(new Rect(Screen.width / 2f - 180f, 40f, 360f, 24f), label);
        }

        private static void Activate()
        {
            active = true;
            hoveredEntityId = 0;
            PowerGridIsolatorLog.Info("[tag] tag mode ON, current group=" + currentGroup);
        }

        private static void Deactivate()
        {
            active = false;
            hoveredEntityId = 0;
            PowerGridIsolatorLog.Info("[tag] tag mode OFF");
        }

        private static bool AllModifiersHeld(KeyboardShortcut shortcut)
        {
            foreach (KeyCode modifier in shortcut.Modifiers)
            {
                if (!Input.GetKey(modifier)) return false;
            }
            return true;
        }

        private static void CycleGroup(int delta)
        {
            int max = Mathf.Max(1, Plugin.Config.MaxGroups.Value);
            currentGroup += delta;
            if (currentGroup > max) currentGroup = 1;
            if (currentGroup < 1) currentGroup = max;
            PowerGridIsolatorLog.Info("[tag] current group -> " + currentGroup);
        }

        private static int ResolveHoveredPole()
        {
            Player player = GameMain.mainPlayer;
            if (player == null || player.controller == null) return 0;

            RaycastLogic raycast = player.controller.cmd.raycast;
            if (raycast == null) return 0;

            int entityId = raycast.castEntity.id;
            if (entityId <= 0) return 0;

            PlanetFactory factory = player.controller.cmd.factory;
            if (factory == null || factory.entityPool == null) return 0;
            if (entityId >= factory.entityPool.Length) return 0;

            return factory.entityPool[entityId].powerNodeId > 0 ? entityId : 0;
        }

        private static void Tag(int entityId, int groupId)
        {
            Player player = GameMain.mainPlayer;
            if (player == null || player.controller == null) return;

            PlanetFactory factory = player.controller.cmd.factory;
            if (factory == null || factory.entityPool == null || factory.powerSystem == null) return;
            if (entityId <= 0 || entityId >= factory.entityPool.Length) return;

            int nodeId = factory.entityPool[entityId].powerNodeId;
            if (nodeId <= 0) return;

            int planetId = factory.powerSystem.planet != null ? factory.powerSystem.planet.id : 0;
            int oldGroup = GroupStore.GetGroup(planetId, entityId);
            if (oldGroup == groupId) return;

            GroupStore.SetGroup(planetId, entityId, groupId);

            // Force the game's own merge/split algorithm to re-run this
            // node under the new grouping - safe on an already-built pole
            // because OnNodeRemoving never touches nodePool itself, only
            // the network graph (verified against the decompile; see
            // PowerNetworkPatch's class doc and the plan's Q2).
            factory.powerSystem.OnNodeRemoving(nodeId);
            factory.powerSystem.OnNodeAdded(nodeId);

            PowerGridIsolatorLog.Info("[tag] pole entityId=" + entityId + " planet=" + planetId
                + " group " + oldGroup + " -> " + groupId);
        }
    }
}
