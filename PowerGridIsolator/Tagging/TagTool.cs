using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// The interactive pole-tagging mode, implemented as a real
    /// <c>BuildTool</c> subclass - not a bare per-frame poll in
    /// <c>MonoBehaviour.Update()</c> (the original Phase 2 design).
    ///
    /// That original design worked for detecting the hovered pole, but a
    /// real in-game test showed left-clicking a pole ALSO opened DSP's own
    /// vanilla "Tesla Tower" inspect panel at the same time - both this
    /// mod's click handling and DSP's own click-to-inspect handling were
    /// reacting to the same raw click independently, since nothing told
    /// DSP the player was in a different interaction mode.
    ///
    /// Root cause, confirmed against the decompile:
    /// <c>PlayerAction_Inspect.cs:350</c> gates its own click-to-inspect
    /// eligibility on <c>actionBuild.activeTool == null</c> - i.e. vanilla
    /// inspect-click is already designed to defer to an active build tool.
    /// This mod just never registered as one. Fixed by registering as a
    /// genuine <c>BuildTool</c> (<see cref="TagToolPatches"/> hooks
    /// <c>PlayerAction_Build.Init</c> to add this to <c>tools[]</c> and
    /// <c>PlayerAction_Build.DetermineActive</c> to activate it on the
    /// hotkey), matching the proven pattern in
    /// `cursor-stuff\sample-working-mods\DSP_Mod_Support-main-Starfi5h\RateMonitor\src\Patches\SelectionTool.cs`/`SelectionTool_Patches.cs`
    /// - a published, working mod using the exact same "click a building,
    /// don't fight vanilla" mechanism, not this workspace's own guess.
    ///
    /// While active: left-click a power pole to assign it to the current
    /// group (selected via <see cref="TagWindow"/>'s button row - mouse-
    /// scroll was tried first and dropped, see below), right-click a
    /// tagged pole clears it back to group 0 (vanilla). Works on
    /// already-built poles, not just newly placed ones - see
    /// <see cref="Tag"/>.
    ///
    /// Scroll-to-cycle-group was the original design but never fired even
    /// once in-game (confirmed via log: zero `current group ->` lines
    /// across a full test session while clicks worked correctly).
    /// DSP's own camera zoom almost certainly reads the same
    /// `Input.GetAxis("Mouse ScrollWheel")` value first and consumes it,
    /// the same class of conflict `TagTool` had with vanilla click-to-
    /// inspect before it became a real `BuildTool`. Rather than chase a
    /// second raw-`Input` fight, group selection moved into
    /// <see cref="TagWindow"/> - a small IMGUI window with a button per
    /// group, matching the RateMonitor/DSPCalculator style of tool this
    /// mod was pointed at as a UX reference.
    ///
    /// Pole picking: DSP already runs a global, per-tick raycast into the
    /// world regardless of build-tool state
    /// (<c>GameMain.mainPlayer.controller.cmd.raycast</c>, a
    /// <c>RaycastLogic</c> populated every frame by the game itself). No
    /// custom <c>Physics.Raycast</c> needed; this mod just reads
    /// `raycast.castEntity.id`, the same way DSP's own
    /// `PlayerAction_Inspect` (building-panel hover) already does.
    /// </summary>
    internal sealed class TagTool : BuildTool
    {
        /// <summary>Set by <see cref="TagToolPatches"/> on hotkey press; cleared on <see cref="_OnClose"/>.</summary>
        public bool IsEnable { get; set; }

        public int CurrentGroup { get; private set; } = 1;
        public bool IsHoveringPole { get; private set; }

        /// <summary>Called from <see cref="TagWindow"/>'s button row.</summary>
        public void SetCurrentGroup(int group)
        {
            int max = Mathf.Max(1, Plugin.Config.MaxGroups.Value);
            int clamped = Mathf.Clamp(group, 1, max);
            if (clamped == CurrentGroup) return;
            CurrentGroup = clamped;
            PowerGridIsolatorLog.Info("[tag] current group -> " + CurrentGroup);
        }

        public override bool DetermineActive()
        {
            // Same guard SelectionTool.DetermineActive uses: only take
            // over as the active tool while nothing else (blueprint mode,
            // an in-progress build command) already has the player's
            // input.
            return IsEnable && actionBuild.blueprintMode == EBlueprintMode.None && controller.cmd.mode == 0;
        }

        protected override void _OnOpen()
        {
            IsHoveringPole = false;
            PowerGridIsolatorLog.Info("[tag] tag mode ON, current group=" + CurrentGroup);
        }

        protected override void _OnClose()
        {
            IsEnable = false;
            IsHoveringPole = false;
            PowerGridIsolatorLog.Info("[tag] tag mode OFF");
        }

        protected override void _OnTick(long time)
        {
            if (VFInput.escape)
            {
                IsEnable = false;
                _Close();
                return;
            }

            int hoveredEntityId = ResolveHoveredPole();
            IsHoveringPole = hoveredEntityId > 0;

            // Don't act on world clicks while the player is interacting
            // with TagWindow's own buttons - Input.GetMouseButtonDown is a
            // raw poll, unaffected by IMGUI's own button hit-testing, so
            // without this a click on a group button would also tag
            // whatever pole happens to be hovered underneath the window.
            if (TagWindow.MouseOverWindow) return;

            if (hoveredEntityId > 0)
            {
                if (Input.GetMouseButtonDown(0))
                {
                    Tag(hoveredEntityId, CurrentGroup);
                    VFInput.UseMouseLeft();
                }
                else if (Input.GetMouseButtonDown(1))
                {
                    Tag(hoveredEntityId, 0);
                    VFInput.UseMouseRight();
                }
            }
        }

        private int ResolveHoveredPole()
        {
            RaycastLogic raycast = controller.cmd.raycast;
            if (raycast == null) return 0;

            int entityId = raycast.castEntity.id;
            if (entityId <= 0) return 0;
            if (factory == null || factory.entityPool == null) return 0;
            if (entityId >= factory.entityPool.Length) return 0;

            return factory.entityPool[entityId].powerNodeId > 0 ? entityId : 0;
        }

        private void Tag(int entityId, int groupId)
        {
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

            // The wire-line MESH is a separate, dirty-flag-cached render
            // system (PowerSystemRenderer.connBuffer) - OnNodeAdded/
            // OnNodeRemoving update the logical graph (Node.lines/.conns)
            // but never touch that cache. The real construction/dismantle
            // pathway (PowerSystem.NewNodeComponent/RemoveNodeComponent)
            // additionally calls FactoryModel.RefreshPowerNodes() right
            // after - the exact same call is needed here, or the wire
            // still visually shows the old connection until something
            // else incidentally triggers a refresh (confirmed via
            // dsp-source-explorer against the decompile, not guessed).
            if (planet != null && planet.factoryModel != null)
            {
                planet.factoryModel.RefreshPowerNodes();
            }

            PowerGridIsolatorLog.Info("[tag] pole entityId=" + entityId + " planet=" + planetId
                + " group " + oldGroup + " -> " + groupId);
        }
    }
}
