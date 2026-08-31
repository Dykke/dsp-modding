using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetwideCollector
{
    /// <summary>
    /// Pushes output from standalone Mining Machines/Oil Extractors into
    /// the planet's ILS/PLS station network. Same station-credit shape as
    /// ProductionSourcing.TryPushToPlanet (assigned-slot-only match,
    /// self-enforced max cap) - kept as an independent copy rather than a
    /// shared helper, mirroring PlanetwideSupplier's own convention of
    /// keeping GeneratorSourcing/AmmoSourcing/ProductionSourcing/
    /// LaunchSourcing as separate files even though structurally similar,
    /// since each reads its own module's config entries
    /// (Mining.NearestStationFirst/RequireStationDemandFlag, not
    /// Production's).
    /// </summary>
    internal static class MiningSourcing
    {
        private struct StationDist { public int index; public float distSqr; }

        private static List<StationDist> _scratch;
        private static readonly Comparison<StationDist> _byDist = (a, b) => a.distSqr.CompareTo(b.distSqr);

        internal static int TryPushToPlanet(PlanetFactory factory, int itemId, int want, Vector3 pos, float radius)
        {
            if (factory == null || itemId <= 0 || want <= 0) return 0;

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return 0;

            bool requireDemand = Plugin.MiningRequireStationDemandFlag.Value;
            bool nearestFirst = Plugin.MiningNearestStationFirst.Value;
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

        // Mined/pumped output carries no inc/proliferator value - only
        // count is touched, same reasoning as ProductionSourcing.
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
        /// Builds the set of miner ids already claimed by a station's own
        /// vein-collector mode (StationComponent.isVeinCollector ->
        /// minerId). Confirmed via decompile that vanilla's own
        /// StationComponent.UpdateVeinCollection services these every
        /// tick with no belt needed, for both stellar and local stations
        /// - this mod must never double-drain a miner vanilla (or
        /// EndlessResources) is already servicing that way. Indexed by
        /// miner id (MinerComponent.id / minerPool array index), NOT by
        /// entity id - a different id-space from BuildInserterIndex's
        /// buffer.
        /// </summary>
        internal static void BuildClaimedMinerIndex(PlanetFactory factory, ref bool[] buffer)
        {
            FactorySystem fs = factory.factorySystem;
            int minerCount = (fs != null) ? fs.minerCursor : 0;
            if (buffer == null || buffer.Length < minerCount)
                buffer = new bool[minerCount];
            else
                Array.Clear(buffer, 0, minerCount);

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return;

            StationComponent[] stations = transport.stationPool;
            int cursor = transport.stationCursor;
            for (int s = 1; s < cursor; s++)
            {
                StationComponent station = stations[s];
                if (station == null || station.id != s || !station.isVeinCollector) continue;
                int minerId = station.minerId;
                if (minerId > 0 && minerId < buffer.Length) buffer[minerId] = true;
            }
        }
    }
}
