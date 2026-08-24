using UnityEngine;

namespace PowerGridIsolator
{
    /// <summary>
    /// The interactive pole-tagging mode, implemented as a real
    /// <c>BuildTool</c> subclass registered into
    /// <c>PlayerAction_Build.tools[]</c> (see <see cref="TagToolPatches"/>)
    /// rather than a bare <c>Input</c> poll in <c>Update()</c>. This
    /// matters: <c>PlayerAction_Inspect.cs:350</c> gates vanilla's own
    /// click-to-inspect on <c>actionBuild.activeTool == null</c>, so a
    /// tool that never registers as the active <c>BuildTool</c> ends up
    /// fighting vanilla's click handling for the same raw click.
    ///
    /// While active: left-click a power pole to assign it to the current
    /// group (picked via <see cref="TagWindow"/>'s button row), right-
    /// click a tagged pole clears it back to group 0 (vanilla). Works on
    /// already-built poles, not just newly placed ones - see
    /// <see cref="Tag"/>. Click-and-drag either button instead of a plain
    /// click to act on every pole in the drag area at once - see
    /// <see cref="ScanPolesInGratBox"/>. The drag area itself is a
    /// world-space lat/long box (<see cref="DragGratBox"/>), not a 2D
    /// screen rectangle - the same representation <see cref="DragBoxGridPatch"/>
    /// renders, so what's counted/tagged always matches what's shown,
    /// regardless of camera angle.
    ///
    /// Pole picking reads DSP's own always-live per-tick raycast
    /// (<c>controller.cmd.raycast.castEntity.id</c>) rather than a custom
    /// <c>Physics.Raycast</c> - it updates regardless of build-tool state.
    /// </summary>
    internal sealed class TagTool : BuildTool
    {
        /// <summary>Set by <see cref="TagToolPatches"/> on hotkey press; cleared on <see cref="_OnClose"/>.</summary>
        public bool IsEnable { get; set; }

        public int CurrentGroup { get; private set; } = 1;
        public bool IsHoveringPole { get; private set; }

        /// <summary>Normalized planet-surface direction under the cursor at the moment the current drag started - captured once in <see cref="StartDrag"/>.</summary>
        public Vector3 DragStartGroundDir { get; private set; }

        /// <summary>
        /// World-space lat/long selection box (<c>x/y/z/w</c> = min lon,
        /// min lat, max lon, max lat, matching <c>BPGratBox</c>'s layout),
        /// recomputed every tick while dragging from <see cref="DragStartGroundDir"/>
        /// and the current ground raycast. Non-null exactly while actively
        /// dragging. <see cref="DragBoxGridPatch"/> reads this directly for
        /// the visual, and <see cref="ScanPolesInGratBox"/> uses it for the
        /// actual pole matching - one box, so the two can never diverge.
        /// </summary>
        public Vector4? DragGratBox { get; private set; }

        /// <summary>Live count of poles inside <see cref="DragGratBox"/> while dragging - shown via DSP's native cursor tooltip.</summary>
        public int DragSelectionCount { get; private set; }

        // -1 = not dragging, 0 = left button, 1 = right button. Tracks a
        // single button at a time - if a second button goes down mid-drag
        // it's ignored until the first one is released.
        private int dragButton = -1;
        private Vector2 dragStartScreenPos;
        private bool isDragging;
        private const float DragThresholdPixels = 6f;

        // The live count re-scans every pole on the planet against the
        // current drag box, which is too expensive to do on every single
        // tick for a large factory - throttled to a few times a second
        // instead of every tick. Still reads as "live" to a human eye;
        // the final tag-on-release scan is untouched by this.
        private int liveCountThrottle;
        private const int LiveCountEveryNTicks = 6;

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
                DragGratBox = null;
                actionBuild.model.cursorText = "";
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

            if (isDragging)
            {
                Vector3 currentGroundDir = RaycastGroundDir();
                if (DragStartGroundDir != Vector3.zero && currentGroundDir != Vector3.zero)
                {
                    DragGratBox = BuildGratBox(DragStartGroundDir, currentGroundDir);
                }

                if (DragGratBox.HasValue)
                {
                    liveCountThrottle++;
                    if (liveCountThrottle >= LiveCountEveryNTicks)
                    {
                        liveCountThrottle = 0;
                        DragSelectionCount = ScanPolesInGratBox(DragGratBox.Value, -1);
                    }

                    // DSP's own native cursor-tooltip field. Confirmed via
                    // decompile that UIGeneralTips positions this from raw
                    // Input.mousePosition, same as any custom label -
                    // position stability is a separate, still-open issue
                    // (see the diagnostic log below), unrelated to whether
                    // the count itself is now correct.
                    actionBuild.model.cursorText = "PowerGridIsolator - " + DragSelectionCount + " pole(s) selected";
                }

                if (liveCountThrottle == 0 && PowerGridIsolatorLog.IsDebugEnabled())
                {
                    PowerGridIsolatorLog.Info("[tag] drag mousePos=" + current + " screen=" + Screen.width + "x" + Screen.height
                        + " gratBox=" + DragGratBox);
                }
            }
            else
            {
                DragGratBox = null;
            }

            bool released = dragButton == 0 ? Input.GetMouseButtonUp(0) : Input.GetMouseButtonUp(1);
            if (released)
            {
                int groupForThisAction = dragButton == 0 ? CurrentGroup : 0;
                bool closeAfter = false;
                if (isDragging && DragGratBox.HasValue)
                {
                    int tagged = ScanPolesInGratBox(DragGratBox.Value, groupForThisAction);
                    PowerGridIsolatorLog.Info("[tag] drag-select: tagged " + tagged + " pole(s) to group " + groupForThisAction);
                }
                else if (hoveredEntityId > 0)
                {
                    Tag(hoveredEntityId, groupForThisAction);
                }
                else if (dragButton == 1)
                {
                    // Right-click with nothing to clear closes tag mode,
                    // same as Escape - matches vanilla's own right-click-
                    // to-cancel convention for an active tool.
                    closeAfter = true;
                }

                if (dragButton == 0) VFInput.UseMouseLeft();
                else VFInput.UseMouseRight();

                dragButton = -1;
                isDragging = false;
                DragGratBox = null;
                DragSelectionCount = 0;
                liveCountThrottle = 0;
                actionBuild.model.cursorText = "";

                if (closeAfter)
                {
                    IsEnable = false;
                    _Close();
                }
            }
        }

        private void StartDrag(int button)
        {
            dragButton = button;
            dragStartScreenPos = Input.mousePosition;
            DragStartGroundDir = RaycastGroundDir();
            isDragging = false;
        }

        /// <summary>Builds the min/max lon/lat box (matching <c>BPGratBox</c>'s x/y/z/w layout) spanning two normalized planet-surface directions.</summary>
        private static Vector4 BuildGratBox(Vector3 startDir, Vector3 currentDir)
        {
            float startLon = BlueprintUtils.GetLongitudeRad(startDir);
            float startLat = BlueprintUtils.GetLatitudeRad(startDir);
            float currentLon = BlueprintUtils.GetLongitudeRad(currentDir);
            float currentLat = BlueprintUtils.GetLatitudeRad(currentDir);
            return new Vector4(
                Mathf.Min(startLon, currentLon),
                Mathf.Min(startLat, currentLat),
                Mathf.Max(startLon, currentLon),
                Mathf.Max(startLat, currentLat));
        }

        // Water(4) | Terrain(9) | Platform(13) - lets the ground-grid highlight
        // (DragBoxGridPatch) track the cursor over foundations too, not just
        // bare terrain.
        private const int GroundLayerMask = 8720;

        /// <summary>Normalized planet-surface direction under the current mouse position, or <c>Vector3.zero</c> if nothing ground-like is under the cursor. Shared with <see cref="DragBoxGridPatch"/>.</summary>
        internal static Vector3 RaycastGroundDir()
        {
            if (Camera.main == null) return Vector3.zero;
            Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
            return Physics.Raycast(ray, out RaycastHit hit, 800f, GroundLayerMask, QueryTriggerInteraction.Collide)
                ? hit.point.normalized
                : Vector3.zero;
        }

        /// <summary>
        /// Scans every power pole whose world position falls inside the
        /// given lat/long box (<c>BPGratBox.InGratBox</c> - a world-space
        /// test, no camera/screen projection involved). Pass a
        /// non-negative <paramref name="groupIdOrCountOnly"/> to actually
        /// tag matches to that group (the final action on drag release);
        /// pass a negative value to only count matches without tagging
        /// anything (the live "N selected" readout while still dragging).
        /// Returns the match count either way.
        /// </summary>
        private int ScanPolesInGratBox(Vector4 box, int groupIdOrCountOnly)
        {
            if (factory == null || factory.entityPool == null) return 0;

            var gratBox = (BPGratBox)box;
            EntityData[] pool = factory.entityPool;
            int cursor = factory.entityCursor;
            int matched = 0;

            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue; // freed/recycled slot
                if (pool[i].powerNodeId <= 0) continue;
                if (!gratBox.InGratBox(pool[i].pos)) continue;

                if (groupIdOrCountOnly >= 0) Tag(i, groupIdOrCountOnly);
                matched++;
            }

            return matched;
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

            // Forces the game's own merge/split algorithm to re-run this
            // node under the new grouping. Safe on an already-built pole:
            // OnNodeRemoving never touches nodePool itself, only the
            // network graph.
            factory.powerSystem.OnNodeRemoving(nodeId);
            factory.powerSystem.OnNodeAdded(nodeId);

            // The wire-line mesh is a separate, dirty-flag-cached render
            // buffer (PowerSystemRenderer.connBuffer) that OnNodeAdded/
            // OnNodeRemoving never touch; only FactoryModel.RefreshPowerNodes()
            // invalidates it, same as the real construction/dismantle path.
            if (planet != null && planet.factoryModel != null)
            {
                planet.factoryModel.RefreshPowerNodes();
            }

            PowerGridIsolatorLog.Info("[tag] pole entityId=" + entityId + " planet=" + planetId
                + " group " + oldGroup + " -> " + groupId);
        }
    }
}
