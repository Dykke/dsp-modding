using System;
using UnityEngine;

namespace PlanetwideCollector
{
    /// <summary>
    /// Self-driven scan covering assemblers/smelters/chemical
    /// plants/refineries (FactorySystem.assemblerPool) and Matrix Labs in
    /// produce mode (FactorySystem.labPool, !researchMode) - both share
    /// an identical recipeExecuteData.products[]/produced[] output shape.
    /// Reverse of PlanetwideSupplier\ProductionScan.cs: pushes completed
    /// output INTO stations instead of pulling needs FROM them.
    ///
    /// Not a Harmony patch, same reasoning as PlanetwideSupplier's own
    /// Production/Launch modules: FactorySystem.GameTick and
    /// GameTickLabProduceMode are only called from the game's SERIAL
    /// factory-tick dispatch, which itself only runs when the game's
    /// worker-thread count is capped to 1. On the default setting on any
    /// real multi-core machine, a genuinely separate parallel dispatch
    /// reimplements the same loop inline via private methods, never
    /// calling through the patchable methods at all. Driving our own
    /// scan off GameMain.gameTick sidesteps the ambiguity entirely.
    /// </summary>
    internal static class ProductionScan
    {
        private const long LogThrottleTicks = 300L;
        private static long _lastScannedTick = -1L;
        private static long _lastLogTick = long.MinValue;
        private static float _lastErrorLogRealtime = float.NegativeInfinity;

        private struct ScanTotals { public int total, collected, movedItems, noSlot, skippedInserter; }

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
                int interval = Plugin.ProductionCollectIntervalTicks.Value;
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

                float radius = Plugin.ProductionCollectRadius.Value;
                ScanTotals totals = default(ScanTotals);

                foreach (PlanetFactory factory in GameMain.data.factories)
                {
                    if (factory == null || factory.factorySystem == null) continue;
                    ScanFactory(factory, radius, ref totals);
                }

                if (!PlanetwideCollectorLog.IsDebugEnabled()) return;

                bool verbose = Plugin.ProductionVerboseScan.Value;
                bool somethingHappened = totals.movedItems > 0 || totals.noSlot > 0 || totals.skippedInserter > 0;
                if ((verbose || somethingHappened) && tick - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = tick;
                    string msg = "[collect] production{"
                        + (verbose ? "total=" + totals.total + " " : "")
                        + "collected=" + totals.collected + " items=" + totals.movedItems
                        + (totals.noSlot > 0 ? " noSlot=" + totals.noSlot : "")
                        + (totals.skippedInserter > 0 ? " skippedInserter=" + totals.skippedInserter : "") + "}";
                    PlanetwideCollectorLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                // Tick() runs from Update() (potentially many times per
                // second), unlike a bounded simulation-tick patch -
                // throttle so a persistent upstream failure can't flood
                // the log.
                float now = Time.realtimeSinceStartup;
                if (now - _lastErrorLogRealtime >= 5f)
                {
                    _lastErrorLogRealtime = now;
                    PlanetwideCollectorLog.Error("[scan] ProductionScan.Tick threw: " + ex);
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
                    ScanProduced(factory, entityPool, assemblers[j].entityId,
                        assemblers[j].recipeExecuteData, assemblers[j].produced,
                        radius, skipInserterFed, ref totals);
                }
            }

            LabComponent[] labs = fs.labPool;
            if (labs != null)
            {
                int cursor = fs.labCursor;
                for (int l = 1; l < cursor; l++)
                {
                    if (labs[l].id != l) continue;
                    if (labs[l].researchMode) continue; // research mode uses matrixServed[], not this pattern - out of scope
                    if (labs[l].recipeId == 0) continue;
                    ScanProduced(factory, entityPool, labs[l].entityId,
                        labs[l].recipeExecuteData, labs[l].produced,
                        radius, skipInserterFed, ref totals);
                }
            }
        }

        /// <summary>
        /// Shared per-building output scan for both AssemblerComponent and
        /// LabComponent (produce mode) - identical
        /// recipeExecuteData.products[]/produced[] shape, confirmed via
        /// decompile (PlanetFactory.PickFrom's assembler and lab branches
        /// read/decrement produced[] the same way).
        /// </summary>
        private static void ScanProduced(
            PlanetFactory factory, EntityData[] entityPool, int entityId,
            RecipeExecuteData recipeExecuteData, int[] produced,
            float radius, bool skipInserterFed, ref ScanTotals totals)
        {
            if (recipeExecuteData == null || produced == null) return;

            totals.total++;

            if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
            {
                totals.skippedInserter++;
                return;
            }

            int[] products = recipeExecuteData.products;
            if (products == null) return;

            Vector3 pos = Vector3.zero;
            if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

            for (int i = 0; i < products.Length && i < produced.Length; i++)
            {
                int itemId = products[i];
                if (itemId == 0) continue;

                int avail = produced[i];
                if (avail <= 0) continue;

                int credited = ProductionSourcing.TryPushToPlanet(factory, itemId, avail, pos, radius);
                if (credited <= 0) { totals.noSlot++; continue; }

                produced[i] -= credited;
                totals.collected++;
                totals.movedItems += credited;
            }
        }
    }
}
