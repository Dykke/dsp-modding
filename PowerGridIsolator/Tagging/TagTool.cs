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
    /// <see cref="Tag"/>. Click-and-drag either button instead of a plain
    /// click to act on every pole under the drag rectangle at once - see
    /// <see cref="TagAllInScreenRect"/>.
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

        /// <summary>Non-null while the player is actively drag-selecting - <see cref="TagWindow"/> draws this as a translucent box.</summary>
        public Rect? DragSelectionRect { get; private set; }

        // -1 = not dragging, 0 = left button, 1 = right button. Tracks a
        // single button at a time - if a second button goes down mid-drag
        // it's ignored until the first one is released.
        private int dragButton = -1;
        private Vector2 dragStartScreenPos;
        private bool isDragging;
        private const float DragThresholdPixels = 6f;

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
            if (TagWindow.MouseOverWindow)
            {
                DragSelectionRect = null;
                return;
            }

            if (dragButton == -1)
            {
                if (Input.GetMouseButtonDown(0)) StartDrag(0);
                else if (Input.GetMouseButtonDown(1)) StartDrag(1);
            }

            if (dragButton == -1) return;

            Vector2 current = Input.mousePosition;
            if (!isDragging && (current - dragStartScreenPos).magnitude > DragThresholdPixels)
            {
                isDragging = true;
            }
            DragSelectionRect = isDragging ? MakeScreenRect(dragStartScreenPos, current) : (Rect?)null;

            bool released = dragButton == 0 ? Input.GetMouseButtonUp(0) : Input.GetMouseButtonUp(1);
            if (released)
            {
                int groupForThisAction = dragButton == 0 ? CurrentGroup : 0;
                if (isDragging)
                {
                    TagAllInScreenRect(DragSelectionRect.Value, groupForThisAction);
                }
                else if (hoveredEntityId > 0)
                {
                    Tag(hoveredEntityId, groupForThisAction);
                }

                if (dragButton == 0) VFInput.UseMouseLeft();
                else VFInput.UseMouseRight();

                dragButton = -1;
                isDragging = false;
                DragSelectionRect = null;
            }
        }

        private void StartDrag(int button)
        {
            dragButton = button;
            dragStartScreenPos = Input.mousePosition;
            isDragging = false;
        }

        /// <summary>Screen-space rectangle from two Input.mousePosition points (bottom-up Y) into GUI/Rect space (top-down Y).</summary>
        private static Rect MakeScreenRect(Vector2 a, Vector2 b)
        {
            float aY = Screen.height - a.y;
            float bY = Screen.height - b.y;
            float xMin = Mathf.Min(a.x, b.x);
            float xMax = Mathf.Max(a.x, b.x);
            float yMin = Mathf.Min(aY, bY);
            float yMax = Mathf.Max(aY, bY);
            return new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        /// <summary>
        /// Tags every power pole whose on-screen position falls inside the
        /// drag rectangle. Deliberately a simple screen-space projection
        /// (Camera.WorldToScreenPoint per candidate pole) rather than
        /// porting DSP's own spherical-coordinate BPGratBox area-select
        /// math (the technique RateMonitor's SelectionTool uses) - that
        /// math is intricate and planet-curvature-aware, and this mod's
        /// use case (select a visible cluster of poles on screen) doesn't
        /// need that precision. Runs once per completed drag, not
        /// per-frame, so a full scan of the planet's entities is cheap
        /// enough.
        /// </summary>
        private void TagAllInScreenRect(Rect screenRect, int groupId)
        {
            if (factory == null || factory.entityPool == null) return;

            Camera cam = Camera.main;
            if (cam == null) return;

            EntityData[] pool = factory.entityPool;
            int cursor = factory.entityCursor;
            int tagged = 0;

            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue; // freed/recycled slot
                if (pool[i].powerNodeId <= 0) continue;

                Vector3 screenPos = cam.WorldToScreenPoint(pool[i].pos);
                if (screenPos.z <= 0f) continue; // behind the camera

                var guiPoint = new Vector2(screenPos.x, Screen.height - screenPos.y);
                if (!screenRect.Contains(guiPoint)) continue;

                Tag(i, groupId);
                tagged++;
            }

            PowerGridIsolatorLog.Info("[tag] drag-select: tagged " + tagged + " pole(s) to group " + groupId);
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
