using System;
using UnityEngine;

namespace PlanetwideCollector
{
    /// <summary>
    /// Self-driven scan covering standalone Mining Machines and Oil
    /// Extractors (FactorySystem.minerPool) - free-standing miners NOT
    /// built into a station's own vein-collector slot. A miner built
    /// directly into an ILS/PLS in vein-collector mode is already
    /// auto-collected by vanilla's own StationComponent.UpdateVeinCollection
    /// (confirmed via decompile: gated only on isVeinCollector, no
    /// isStellar restriction - works for local/PLS stations too, not just
    /// stellar ILS) - this scan explicitly excludes those (see
    /// MiningSourcing.BuildClaimedMinerIndex) so it never double-drains a
    /// miner vanilla already services.
    ///
    /// Not a Harmony patch, same reasoning as ProductionScan.cs: the
    /// miner tick loop lives inside FactorySystem's serial dispatch path,
    /// bypassed by the game's own parallel dispatch on any multi-core
    /// machine. A self-driven Update()-throttled scan sidesteps that
    /// ambiguity entirely.
    /// </summary>
    internal static class MiningScan
    {
        private const long LogThrottleTicks = 300L;
        private static long _lastScannedTick = -1L;
        private static long _lastLogTick = long.MinValue;
        private static float _lastErrorLogRealtime = float.NegativeInfinity;

        private struct ScanTotals { public int total, collected, movedItems, noSlot, skippedInserter, skippedClaimed; }

        internal static void Tick()
        {
            try
            {
                if (!Plugin.MiningEnabled.Value) return;
                if (GameMain.data == null || GameMain.data.factories == null) return;

                long tick = GameMain.gameTick;
                int interval = Plugin.MiningCollectIntervalTicks.Value;
                if (interval < 1) interval = 1;

                if (tick < _lastScannedTick)
                {
                    // Same save-reload guard as ProductionScan.cs: rebase
                    // onto the current tick, never a long.MinValue
                    // sentinel (which would overflow the next subtraction
                    // and silently stall the scan forever).
                    _lastScannedTick = tick - interval;
                    _lastLogTick = tick - LogThrottleTicks;
                }

                if (tick - _lastScannedTick < interval) return;

                _lastScannedTick = tick;

                float radius = Plugin.MiningCollectRadius.Value;
                ScanTotals totals = default(ScanTotals);

                foreach (PlanetFactory factory in GameMain.data.factories)
                {
                    if (factory == null || factory.factorySystem == null) continue;
                    ScanFactory(factory, radius, ref totals);
                }

                if (!PlanetwideCollectorLog.IsDebugEnabled()) return;

                bool verbose = Plugin.MiningVerboseScan.Value;
                bool somethingHappened = totals.movedItems > 0 || totals.noSlot > 0 || totals.skippedInserter > 0;
                if ((verbose || somethingHappened) && tick - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = tick;
                    string msg = "[collect] mining{"
                        + (verbose ? "total=" + totals.total + " claimed=" + totals.skippedClaimed + " " : "")
                        + "collected=" + totals.collected + " items=" + totals.movedItems
                        + (totals.noSlot > 0 ? " noSlot=" + totals.noSlot : "")
                        + (totals.skippedInserter > 0 ? " skippedInserter=" + totals.skippedInserter : "") + "}";
                    PlanetwideCollectorLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                float now = Time.realtimeSinceStartup;
                if (now - _lastErrorLogRealtime >= 5f)
                {
                    _lastErrorLogRealtime = now;
                    PlanetwideCollectorLog.Error("[scan] MiningScan.Tick threw: " + ex);
                }
            }
        }

        private static bool[] _inserterIndex;
        private static bool[] _claimedMinerIndex;

        private static void ScanFactory(PlanetFactory factory, float radius, ref ScanTotals totals)
        {
            FactorySystem fs = factory.factorySystem;
            if (fs.minerCursor <= 1) return;

            MinerComponent[] miners = fs.minerPool;
            if (miners == null) return;

            MiningSourcing.BuildClaimedMinerIndex(factory, ref _claimedMinerIndex);

            bool skipInserterFed = Plugin.MiningSkipInserterFedMiners.Value;
            // Reuses ProductionSourcing.BuildInserterIndex - identical
            // general-purpose "which entity ids does an inserter pick
            // from" logic, not Production-specific (reads no Production.*
            // config), so sharing it avoids duplicating the same walk
            // over fs.inserterPool.
            if (skipInserterFed) ProductionSourcing.BuildInserterIndex(factory, ref _inserterIndex);

            EntityData[] entityPool = factory.entityPool;
            int cursor = fs.minerCursor;

            for (int m = 1; m < cursor; m++)
            {
                if (miners[m].id != m) continue;

                totals.total++;

                if (_claimedMinerIndex != null && m < _claimedMinerIndex.Length && _claimedMinerIndex[m])
                {
                    totals.skippedClaimed++;
                    continue;
                }

                int entityId = miners[m].entityId;

                if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
                {
                    totals.skippedInserter++;
                    continue;
                }

                int itemId = miners[m].productId;
                if (itemId == 0) continue;

                int avail = miners[m].productCount;
                if (avail <= 0) continue;

                Vector3 pos = Vector3.zero;
                if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

                int credited = MiningSourcing.TryPushToPlanet(factory, itemId, avail, pos, radius);
                if (credited <= 0) { totals.noSlot++; continue; }

                miners[m].productCount -= credited;
                totals.collected++;
                totals.movedItems += credited;
            }
        }
    }
}
