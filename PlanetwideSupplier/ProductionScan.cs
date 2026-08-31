using System;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Self-driven scan covering assemblers/smelters/chemical
    /// plants/refineries (FactorySystem.assemblerPool) and Matrix Labs in
    /// production mode (FactorySystem.labPool, !researchMode) - both
    /// share an identical served[]/needs[]/recipeExecuteData shape.
    ///
    /// Not a Harmony patch: confirmed via decompile that
    /// FactorySystem.GameTick and FactorySystem.GameTickLabProduceMode
    /// are only called from the game's SERIAL factory-tick dispatch
    /// (GameLogic.FactorySystemFacilityGameTick), which itself only runs
    /// when the game's worker-thread count is capped to 1. On the
    /// default setting on any real multi-core machine, the game instead
    /// runs a genuinely separate parallel dispatch
    /// (GameLogic.FactorySystemFacilityGameTick_Parallel) that
    /// reimplements the same loop inline via a private
    /// _assembler_parallel/_lab_produce_parallel method - never calling
    /// FactorySystem.GameTick/GameTickLabProduceMode at all. A Harmony
    /// patch on either method would be dead code on most players'
    /// machines. Driving our own scan off GameMain.gameTick sidesteps
    /// the ambiguity entirely - it doesn't depend on which vanilla
    /// dispatch path is active.
    /// </summary>
    internal static class ProductionScan
    {
        private const long LogThrottleTicks = 300L;
        private static long _lastScannedTick = -1L;
        private static long _lastLogTick = long.MinValue;
        private static float _lastErrorLogRealtime = float.NegativeInfinity;

        private struct ScanTotals { public int total, belowCap, refilled, movedItems, noStock, skippedInserter; }

        /// <summary>
        /// Call once per Update() frame. Throttles itself internally
        /// against GameMain.gameTick, so calling more often than the
        /// configured interval is cheap (a single integer comparison).
        /// </summary>
        internal static void Tick()
        {
            try
            {
                if (!Plugin.ProductionEnabled.Value) return;
                if (GameMain.data == null || GameMain.data.factories == null) return;

                long tick = GameMain.gameTick;
                int interval = Plugin.ProductionRefillIntervalTicks.Value;
                if (interval < 1) interval = 1;

                if (tick < _lastScannedTick)
                {
                    // GameMain.gameTick can go backward/reset relative to our
                    // last-seen value across a save reload - rebase onto the
                    // current tick (not a sentinel like long.MinValue, which
                    // would overflow the subtraction below and silently stall
                    // the scan forever) so scanning resumes on this same call.
                    _lastScannedTick = tick - interval;
                    _lastLogTick = tick - LogThrottleTicks;
                }

                if (tick - _lastScannedTick < interval) return;

                _lastScannedTick = tick;

                float radius = Plugin.ProductionSupplyRadius.Value;
                ScanTotals totals = default(ScanTotals);

                foreach (PlanetFactory factory in GameMain.data.factories)
                {
                    if (factory == null || factory.factorySystem == null) continue;
                    ScanFactory(factory, radius, ref totals);
                }

                if (!PlanetwideSupplierLog.IsDebugEnabled()) return;

                bool verbose = Plugin.ProductionVerboseScan.Value;
                bool somethingHappened = totals.movedItems > 0 || totals.noStock > 0 || totals.skippedInserter > 0;
                if ((verbose || somethingHappened) && tick - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = tick;
                    string msg = "[supply] production{"
                        + (verbose ? "total=" + totals.total + " belowCap=" + totals.belowCap + " " : "")
                        + "refilled=" + totals.refilled + " items=" + totals.movedItems
                        + (totals.noStock > 0 ? " noStock=" + totals.noStock : "")
                        + (totals.skippedInserter > 0 ? " skippedInserter=" + totals.skippedInserter : "") + "}";
                    PlanetwideSupplierLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                // Tick() runs from Update() (potentially many times per
                // second), unlike every other patch in this mod which is
                // bounded by the simulation tick rate - throttle so a
                // persistent upstream failure can't flood the log.
                float now = Time.realtimeSinceStartup;
                if (now - _lastErrorLogRealtime >= 5f)
                {
                    _lastErrorLogRealtime = now;
                    PlanetwideSupplierLog.Error("[patch] ProductionScan.Tick threw: " + ex);
                }
            }
        }

        private static bool[] _inserterIndex;

        private static void ScanFactory(PlanetFactory factory, float radius, ref ScanTotals totals)
        {
            FactorySystem fs = factory.factorySystem;

            // Most planets in a save have neither an assembler-family
            // building nor a produce-mode lab - skip the inserter-index
            // build (an O(inserterCursor) walk plus a full buffer clear)
            // entirely rather than paying for it on every factory
            // regardless of whether this scan will use it.
            if (fs.assemblerCursor <= 1 && fs.labCursor <= 1) return;

            bool skipInserterFed = Plugin.ProductionSkipInserterFedBuildings.Value;
            if (skipInserterFed) ProductionSourcing.BuildInserterIndex(factory, ref _inserterIndex);

            EntityData[] entityPool = factory.entityPool;

            AssemblerComponent[] assemblers = fs.assemblerPool;
            if (assemblers != null)
            {
                int cursor = fs.assemblerCursor;
                for (int j = 1; j < cursor; j++)
                {
                    if (assemblers[j].id != j) continue;
                    if (assemblers[j].recipeId == 0) continue;
                    ScanRequires(factory, entityPool, assemblers[j].entityId,
                        assemblers[j].recipeExecuteData, assemblers[j].served, assemblers[j].incServed,
                        assemblers[j].needs, radius, skipInserterFed, assemblers[j].speedOverride, false, ref totals);
                }
            }

            LabComponent[] labs = fs.labPool;
            if (labs != null)
            {
                int cursor = fs.labCursor;
                for (int l = 1; l < cursor; l++)
                {
                    if (labs[l].id != l) continue;
                    if (labs[l].researchMode) continue; // research mode handled by LabResearchSupplyPatch
                    if (labs[l].recipeId == 0) continue;
                    ScanRequires(factory, entityPool, labs[l].entityId,
                        labs[l].recipeExecuteData, labs[l].served, labs[l].incServed,
                        labs[l].needs, radius, skipInserterFed, labs[l].speedOverride, true, ref totals);
                }
            }
        }

        /// <summary>
        /// Shared per-building slot scan for both AssemblerComponent and
        /// LabComponent (produce mode) - identical served[]/needs[]/
        /// recipeExecuteData shape, confirmed via decompile
        /// (PlanetFactory.InsertInto's assembler and lab-produce-mode
        /// branches read/write the same fields the same way).
        /// </summary>
        private static void ScanRequires(
            PlanetFactory factory, EntityData[] entityPool, int entityId,
            RecipeExecuteData recipeExecuteData, int[] served, int[] incServed, int[] needs,
            float radius, bool skipInserterFed, int speedOverride, bool isLab, ref ScanTotals totals)
        {
            if (recipeExecuteData == null || needs == null || served == null) return;

            totals.total++;

            if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
            {
                totals.skippedInserter++;
                return;
            }

            int[] requireCounts = recipeExecuteData.requireCounts;
            if (requireCounts == null) return;

            Vector3 pos = Vector3.zero;
            if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

            // Buffer target replicated from the game's own fill-target
            // formulas, not just "one recipe batch" - assemblers scale
            // per-slot by requireCounts[i] (AssemblerComponent.cs:436-452),
            // labs in produce mode use a flat, differently-shaped target
            // that is NOT multiplied by requireCounts[i] (LabComponent.cs:498-509).
            int bufferBatches;
            if (isLab)
            {
                bufferBatches = (recipeExecuteData.timeSpend > 5400000)
                    ? 6
                    : (3 * ((speedOverride + 5001) / 10000) + 3);
            }
            else
            {
                bufferBatches = speedOverride * 180 / recipeExecuteData.timeSpend + 1;
                if (bufferBatches < 2) bufferBatches = 2;
            }

            bool anyBelowCap = false;
            for (int i = 0; i < needs.Length && i < requireCounts.Length && i < served.Length && i < incServed.Length; i++)
            {
                int itemId = needs[i];
                if (itemId == 0) continue;

                int target = isLab ? bufferBatches : requireCounts[i] * bufferBatches;
                int want = target - served[i];
                if (want <= 0) continue;

                anyBelowCap = true;

                int incMoved;
                int moved = ProductionSourcing.TryPullFromPlanet(factory, itemId, want, pos, radius, out incMoved);
                if (moved <= 0) { totals.noStock++; continue; }

                // served/incServed are always allocated as an equal-length
                // pair in practice (confirmed AssemblerComponent.cs:408-409,
                // LabComponent.cs equivalent allocation sites) - the loop
                // bound above still checks incServed.Length too, since an
                // IndexOutOfRange here would be caught by Tick()'s try/catch
                // and silently abort the rest of this scan pass.
                served[i] += moved;
                incServed[i] += incMoved;
                totals.refilled++;
                totals.movedItems += moved;
            }

            if (anyBelowCap) totals.belowCap++;
        }
    }
}
