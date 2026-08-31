using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetwideCollector
{
    /// <summary>
    /// Pushes completed output items from crafting buildings (assemblers/
    /// smelters/chemical plants/refineries/produce-mode Matrix Labs) into
    /// the planet's ILS/PLS station network. Credits destination station
    /// stock in place. Only ever credits a station slot the player has
    /// already assigned that exact item to (StationStore.itemId already
    /// matches) - never claims a blank/unconfigured slot.
    /// </summary>
    internal static class ProductionSourcing
    {
        private struct StationDist { public int index; public float distSqr; }

        // Not [ThreadStatic]: the only caller (ProductionScan via
        // Update()) runs on Unity's main thread only.
        private static List<StationDist> _scratch;
        private static readonly Comparison<StationDist> _byDist = (a, b) => a.distSqr.CompareTo(b.distSqr);

        internal static int TryPushToPlanet(PlanetFactory factory, int itemId, int want, Vector3 pos, float radius)
        {
            if (factory == null || itemId <= 0 || want <= 0) return 0;

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return 0;

            bool requireDemand = Plugin.ProductionRequireStationDemandFlag.Value;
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
                    if (!StationHasAssignedSlot(station, itemId, requireDemand)) continue;
                    _scratch.Add(new StationDist { index = s, distSqr = d });
                }
                _scratch.Sort(_byDist);
                for (int k = 0; k < _scratch.Count && moved < want; k++)
                    CreditStation(transport.stationPool[_scratch[k].index], itemId, want, requireDemand, ref moved);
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
                    CreditStation(station, itemId, want, requireDemand, ref moved);
                }
            }
            return moved;
        }

        private static bool StationHasAssignedSlot(StationComponent station, int itemId, bool requireDemand)
        {
            StationStore[] storage = station.storage;
            for (int j = 0; j < storage.Length; j++)
            {
                if (storage[j].itemId != itemId) continue;
                if (requireDemand && storage[j].localLogic != ELogisticStorage.Demand
                    && storage[j].remoteLogic != ELogisticStorage.Demand) continue;
                return true;
            }
            return false;
        }

        // No inc/proliferator handling: collected production output
        // always carries inc=0 (confirmed via decompile - AssemblerComponent
        // has no producedInc[] counter), so crediting only ever touches
        // count. Leaving the destination slot's existing inc untouched
        // when adding un-proliferated count is correct - it's the same
        // dilution vanilla itself produces when an inserter delivers
        // unproliferated stock into a slot that already holds some.
        private static void CreditStation(StationComponent station, int itemId, int want, bool requireDemand, ref int moved)
        {
            StationStore[] storage = station.storage;
            for (int j = 0; j < storage.Length && moved < want; j++)
            {
                if (storage[j].itemId != itemId) continue;
                if (requireDemand && storage[j].localLogic != ELogisticStorage.Demand
                    && storage[j].remoteLogic != ELogisticStorage.Demand) continue;

                int room = storage[j].max - storage[j].count;
                if (room <= 0) continue;

                int give = want - moved;
                if (give > room) give = room;

                storage[j].count += give;
                moved += give;
            }
        }

        /// <summary>
        /// Builds a reverse index of "which entity ids currently have at
        /// least one inserter picking up FROM them" - the pick-side mirror
        /// of PlanetwideSupplier\ProductionSourcing.cs's own
        /// BuildInserterIndex (which keys off insertTarget, the deliver-to
        /// side). Not slot-granular, same reasoning as that method: DSP
        /// has no per-slot "this inserter picks item X" signal, so a
        /// building with even one belt-picked output slot is treated as
        /// fully belt-fed.
        /// </summary>
        internal static void BuildInserterIndex(PlanetFactory factory, ref bool[] buffer)
        {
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
                int target = inserters[k].pickTarget;
                if (target > 0 && target < buffer.Length) buffer[target] = true;
            }
        }
    }
}
