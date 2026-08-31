using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Pulls items from the planet's ILS/PLS station network into crafting
    /// buildings (assemblers/smelters/chemical plants/refineries/Matrix
    /// Labs). Decrements source station stock in place. Shared by both the
    /// self-driven production scan and the lab-research Harmony patch,
    /// since both need the same station-pull and whole-building
    /// inserter-fed detection.
    /// </summary>
    internal static class ProductionSourcing
    {
        private struct StationDist { public int index; public float distSqr; }

        // Not [ThreadStatic]: both callers (ProductionScan via Update(),
        // LabResearchSupplyPatch via a confirmed-serial Harmony postfix)
        // run on Unity's main thread only.
        private static List<StationDist> _scratch;
        private static readonly Comparison<StationDist> _byDist = (a, b) => a.distSqr.CompareTo(b.distSqr);

        internal static int TryPullFromPlanet(PlanetFactory factory, int itemId, int want, Vector3 pos, float radius, out int incMoved)
        {
            incMoved = 0;
            if (factory == null || itemId <= 0 || want <= 0) return 0;

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return 0;

            bool requireSupply = Plugin.ProductionRequireStationSupplyFlag.Value;
            bool nearestFirst = Plugin.ProductionNearestStationFirst.Value;
            float radiusSqr = (radius > 0f) ? radius * radius : 0f;
            EntityData[] entityPool = factory.entityPool;
            int cursor = transport.stationCursor;
            int moved = 0;

            if (nearestFirst)
            {
                if (_scratch == null) _scratch = new List<StationDist>(64);
                _scratch.Clear();
                for (int s = 1; s < cursor; s++)
                {
                    StationComponent station = transport.stationPool[s];
                    if (station == null || station.id != s || station.storage == null) continue;

                    float d = 0f;
                    if (entityPool != null)
                    {
                        int eid = station.entityId;
                        if (eid > 0 && eid < entityPool.Length)
                        {
                            d = (entityPool[eid].pos - pos).sqrMagnitude;
                            if (radiusSqr > 0f && d > radiusSqr) continue;
                        }
                    }
                    if (!StationHasItem(station, itemId, requireSupply)) continue;
                    _scratch.Add(new StationDist { index = s, distSqr = d });
                }
                _scratch.Sort(_byDist);
                for (int k = 0; k < _scratch.Count && moved < want; k++)
                    DrainStation(transport.stationPool[_scratch[k].index], itemId, want, requireSupply, ref moved, ref incMoved);
            }
            else
            {
                for (int s = 1; s < cursor && moved < want; s++)
                {
                    StationComponent station = transport.stationPool[s];
                    if (station == null || station.id != s || station.storage == null) continue;
                    if (radiusSqr > 0f && entityPool != null)
                    {
                        int eid = station.entityId;
                        if (eid > 0 && eid < entityPool.Length
                            && (entityPool[eid].pos - pos).sqrMagnitude > radiusSqr) continue;
                    }
                    DrainStation(station, itemId, want, requireSupply, ref moved, ref incMoved);
                }
            }
            return moved;
        }

        private static bool StationHasItem(StationComponent station, int itemId, bool requireSupply)
        {
            StationStore[] storage = station.storage;
            for (int j = 0; j < storage.Length; j++)
            {
                if (storage[j].itemId != itemId || storage[j].count <= 0) continue;
                if (requireSupply && storage[j].localLogic != ELogisticStorage.Supply
                    && storage[j].remoteLogic != ELogisticStorage.Supply) continue;
                return true;
            }
            return false;
        }

        // Unlocked by design, not by oversight: when called from
        // LabResearchSupplyPatch (task 1700, main thread), worker threads
        // are still running FactorySystemFacilityGameTick_Parallel (task
        // 1601, no barrier between the two) and can concurrently write the
        // same StationStore fields via PlanetFactory.InsertInto's locked
        // path. Every concurrent vanilla writer in that window only
        // increments count/inc (draining paths live in task 1751, which
        // IS barriered against 1700) - a lost update can duplicate or lose
        // a few items but can never drive count/inc negative. Re-verify
        // this reasoning if this patch's target tick ever changes.
        private static void DrainStation(StationComponent station, int itemId, int want, bool requireSupply, ref int moved, ref int incMoved)
        {
            StationStore[] storage = station.storage;
            for (int j = 0; j < storage.Length && moved < want; j++)
            {
                if (storage[j].itemId != itemId || storage[j].count <= 0) continue;
                if (requireSupply && storage[j].localLogic != ELogisticStorage.Supply
                    && storage[j].remoteLogic != ELogisticStorage.Supply) continue;

                int take = want - moved;
                if (take > storage[j].count) take = storage[j].count;

                int incTake = 0;
                if (storage[j].inc > 0)
                {
                    incTake = (int)((float)storage[j].inc * take / storage[j].count + 0.5f);
                    if (incTake > storage[j].inc) incTake = storage[j].inc;
                }

                storage[j].count -= take;
                storage[j].inc -= incTake;
                moved += take;
                incMoved += incTake;
            }
        }

        /// <summary>
        /// Builds a reverse index of "which entity ids currently have at
        /// least one inserter targeting them," so a whole-building
        /// belt-fed check is O(1) per building instead of scanning
        /// inserters per building. Not slot-granular: DSP has no per-slot
        /// "this inserter feeds item X" signal (confirmed via decompile -
        /// PlanetFactory.InsertInto matches assemblers/labs by item id
        /// only, ignoring InserterComponent.insertOffset), so a building
        /// with even one fed slot is treated as fully belt-fed. Each
        /// caller passes its own buffer - the scan and the lab-research
        /// patch run at different times and must not share mutable state.
        /// </summary>
        internal static void BuildInserterIndex(PlanetFactory factory, ref bool[] buffer)
        {
            // entityCursor (the next id to allocate), not entityPool.Length
            // (the array's over-allocated capacity) - sizing and clearing
            // against the real used range avoids paying a full-capacity
            // clear on every factory once the buffer has grown to fit the
            // largest planet seen so far.
            int entityCount = factory.entityCursor;
            if (buffer == null || buffer.Length < entityCount)
                buffer = new bool[entityCount];
            else
                Array.Clear(buffer, 0, entityCount);

            FactorySystem fs = factory.factorySystem;
            if (fs == null || fs.inserterPool == null) return;

            InserterComponent[] inserters = fs.inserterPool;
            int cursor = fs.inserterCursor;
            for (int k = 1; k < cursor; k++)
            {
                if (inserters[k].id != k) continue;
                int target = inserters[k].insertTarget;
                if (target > 0 && target < buffer.Length) buffer[target] = true;
            }
        }
    }
}
