using System;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Self-driven scan covering EM-Rail Ejectors and Vertical Launching
    /// Silos (FactorySystem.ejectorPool/siloPool) - both a single
    /// bulletId/bulletCount/bulletInc slot, structurally identical to
    /// TurretComponent's ammo slot.
    ///
    /// Not a Harmony patch, for the same reason as ProductionScan: confirmed
    /// via decompile that FactorySystem.GameTick's ejector/silo loop is only
    /// reached from the game's SERIAL factory-tick dispatch
    /// (GameLogic.FactorySystemFacilityGameTick). On the default multi-core
    /// setting, GameLogic.FactorySystemFacilityGameTick_Parallel runs
    /// instead and services ejectors/silos via its own
    /// _ejector_parallel/_silo_parallel methods, never calling
    /// FactorySystem.GameTick at all. Driving our own scan off
    /// GameMain.gameTick sidesteps the dispatch-path ambiguity entirely.
    /// </summary>
    internal static class LaunchScan
    {
        // Vanilla's own fill target: EjectorComponent/SiloComponent both
        // set needs[0] = 0 once bulletCount >= 20 (EjectorComponent.cs:210,
        // SiloComponent.cs:155), and the player-hand insertion logic aims
        // for the same 20 (PlanetFactory.cs:11181-11182, :11202-11203).
        private const int BulletTarget = 20;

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
                if (!Plugin.LaunchEnabled.Value) return;
                if (GameMain.data == null || GameMain.data.factories == null) return;

                long tick = GameMain.gameTick;
                int interval = Plugin.LaunchRefillIntervalTicks.Value;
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

                float radius = Plugin.LaunchSupplyRadius.Value;
                ScanTotals totals = default(ScanTotals);

                foreach (PlanetFactory factory in GameMain.data.factories)
                {
                    if (factory == null || factory.factorySystem == null) continue;
                    ScanFactory(factory, radius, ref totals);
                }

                if (!PlanetwideSupplierLog.IsDebugEnabled()) return;

                bool verbose = Plugin.LaunchVerboseScan.Value;
                bool somethingHappened = totals.movedItems > 0 || totals.noStock > 0 || totals.skippedInserter > 0;
                if ((verbose || somethingHappened) && tick - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = tick;
                    string msg = "[supply] launch{"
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
                    PlanetwideSupplierLog.Error("[patch] LaunchScan.Tick threw: " + ex);
                }
            }
        }

        private static bool[] _inserterIndex;

        private static void ScanFactory(PlanetFactory factory, float radius, ref ScanTotals totals)
        {
            FactorySystem fs = factory.factorySystem;

            // Most planets in a save have neither an ejector nor a silo -
            // skip the inserter-index build (an O(inserterCursor) walk plus
            // a full buffer clear) entirely rather than paying for it on
            // every factory regardless of whether this scan will use it.
            if (fs.ejectorCursor <= 1 && fs.siloCursor <= 1) return;

            bool skipInserterFed = Plugin.LaunchSkipInserterFedBuildings.Value;
            if (skipInserterFed) LaunchSourcing.BuildInserterIndex(factory, ref _inserterIndex);

            EntityData[] entityPool = factory.entityPool;

            if (Plugin.LaunchSupplyEjectors.Value)
            {
                EjectorComponent[] ejectors = fs.ejectorPool;
                if (ejectors != null)
                {
                    int cursor = fs.ejectorCursor;
                    for (int j = 1; j < cursor; j++)
                    {
                        if (ejectors[j].id != j) continue;
                        if (ejectors[j].bulletId <= 0) continue; // no item configured yet - nothing to pull

                        totals.total++;
                        int entityId = ejectors[j].entityId;
                        if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
                        {
                            totals.skippedInserter++;
                            continue;
                        }

                        int want = BulletTarget - ejectors[j].bulletCount;
                        if (want <= 0) continue;
                        totals.belowCap++;

                        Vector3 pos = Vector3.zero;
                        if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

                        int incMoved;
                        int moved = LaunchSourcing.TryPullFromPlanet(factory, ejectors[j].bulletId, want, pos, radius, out incMoved);
                        if (moved <= 0) { totals.noStock++; continue; }

                        ejectors[j].bulletCount += moved;
                        ejectors[j].bulletInc += incMoved;
                        totals.refilled++;
                        totals.movedItems += moved;
                    }
                }
            }

            if (Plugin.LaunchSupplySilos.Value)
            {
                SiloComponent[] silos = fs.siloPool;
                if (silos != null)
                {
                    int cursor = fs.siloCursor;
                    for (int l = 1; l < cursor; l++)
                    {
                        if (silos[l].id != l) continue;
                        if (silos[l].bulletId <= 0) continue; // no item configured yet - nothing to pull

                        totals.total++;
                        int entityId = silos[l].entityId;
                        if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
                        {
                            totals.skippedInserter++;
                            continue;
                        }

                        int want = BulletTarget - silos[l].bulletCount;
                        if (want <= 0) continue;
                        totals.belowCap++;

                        Vector3 pos = Vector3.zero;
                        if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

                        int incMoved;
                        int moved = LaunchSourcing.TryPullFromPlanet(factory, silos[l].bulletId, want, pos, radius, out incMoved);
                        if (moved <= 0) { totals.noStock++; continue; }

                        silos[l].bulletCount += moved;
                        silos[l].bulletInc += incMoved;
                        totals.refilled++;
                        totals.movedItems += moved;
                    }
                }
            }
        }
    }
}
