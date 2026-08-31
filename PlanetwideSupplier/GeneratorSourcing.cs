using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Pulls fuel items from the planet's ILS/PLS station network into
    /// fuel-burning generators. Decrements source station stock in place.
    /// </summary>
    internal static class GeneratorSourcing
    {
        private struct StationDist { public int index; public float distSqr; }

        // Per-thread: PowerSystem.GameTick's parallel dispatch runs different
        // planets on different worker threads concurrently, so a shared
        // instance here would corrupt across threads.
        [ThreadStatic]
        private static List<StationDist> _scratch;
        private static readonly Comparison<StationDist> _byDist = (a, b) => a.distSqr.CompareTo(b.distSqr);

        internal static int TryPullFromPlanet(PlanetFactory factory, int itemId, int want, Vector3 pos, float radius, out int incMoved)
        {
            incMoved = 0;
            if (factory == null || itemId <= 0 || want <= 0) return 0;

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return 0;

            bool requireSupply = Plugin.GeneratorRequireStationSupplyFlag.Value;
            bool nearestFirst = Plugin.GeneratorNearestStationFirst.Value;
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

        /// <summary>
        /// Pick a fuel item id accepted by <paramref name="fuelMask"/> that
        /// has stock on the planet. Higher item id is treated as higher tier.
        /// Item ids in <paramref name="exclude"/> (if any) are never picked.
        /// </summary>
        internal static int FindAvailableFuel(PlanetFactory factory, short fuelMask, Vector3 pos, float radius, HashSet<int> exclude = null)
        {
            if (fuelMask <= 0 || ItemProto.fuelNeeds == null || fuelMask >= ItemProto.fuelNeeds.Length) return 0;
            int[] needs = ItemProto.fuelNeeds[fuelMask];
            if (needs == null) return 0;

            if (Plugin.GeneratorPreferHighestFuelTier.Value)
            {
                for (int n = needs.Length - 1; n >= 0; n--)
                {
                    int candidate = needs[n];
                    if (candidate > 0 && (exclude == null || !exclude.Contains(candidate)) && HasStock(factory, candidate, pos, radius)) return candidate;
                }
            }
            else
            {
                for (int n = 0; n < needs.Length; n++)
                {
                    int candidate = needs[n];
                    if (candidate > 0 && (exclude == null || !exclude.Contains(candidate)) && HasStock(factory, candidate, pos, radius)) return candidate;
                }
            }
            return 0;
        }

        /// <summary>
        /// Walk a user-ordered item id list and return the first with stock
        /// on the planet, or 0 if none of them do.
        /// </summary>
        internal static int FindPriorityFuel(PlanetFactory factory, int[] priorityItemIds, Vector3 pos, float radius)
        {
            if (priorityItemIds == null) return 0;
            for (int i = 0; i < priorityItemIds.Length; i++)
            {
                int candidate = priorityItemIds[i];
                if (candidate > 0 && HasStock(factory, candidate, pos, radius)) return candidate;
            }
            return 0;
        }

        /// <summary>
        /// Resolve a comma-separated list of item names (matched against the
        /// translated display name shown in-game, i.e. Proto.name - not the
        /// raw Proto.Name lookup key) into item ids. Unmatched names are
        /// logged and skipped. LDB.items must already be loaded, so only
        /// call this once game data is up (not from Plugin.Awake).
        /// </summary>
        internal static int[] ResolveItemNamesByCsv(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv)) return Array.Empty<int>();

            string[] parts = csv.Split(',');
            List<int> ids = new List<int>(parts.Length);
            for (int p = 0; p < parts.Length; p++)
            {
                string name = parts[p].Trim();
                if (name.Length == 0) continue;

                int id = FindItemIdByName(name);
                if (id > 0) ids.Add(id);
                else PlanetwideSupplierLog.Warn("[fuel] no item found matching name: " + name);
            }
            return ids.ToArray();
        }

        private static int FindItemIdByName(string name)
        {
            ItemProto[] items = LDB.items.dataArray;
            if (items == null) return 0;
            for (int i = 0; i < items.Length; i++)
            {
                ItemProto proto = items[i];
                // Proto.Name (capital) is a pre-translation lookup key, not
                // display text - match the translated Proto.name property
                // instead, which is what the player actually sees in-game.
                if (proto != null && string.Equals(proto.name, name, StringComparison.OrdinalIgnoreCase))
                    return proto.ID;
            }
            return 0;
        }

        internal static float NearestFuelStationDistance(PlanetFactory factory, short fuelMask, int itemId, Vector3 pos)
        {
            PlanetTransport transport = factory != null ? factory.transport : null;
            if (transport == null || transport.stationPool == null) return -1f;

            bool requireSupply = Plugin.GeneratorRequireStationSupplyFlag.Value;
            EntityData[] entityPool = factory.entityPool;
            int cursor = transport.stationCursor;

            int[] needs = null;
            if (itemId <= 0)
            {
                if (fuelMask > 0 && ItemProto.fuelNeeds != null && fuelMask < ItemProto.fuelNeeds.Length)
                    needs = ItemProto.fuelNeeds[fuelMask];
            }

            float bestSqr = -1f;
            for (int s = 1; s < cursor; s++)
            {
                StationComponent station = transport.stationPool[s];
                if (station == null || station.id != s || station.storage == null) continue;

                bool has = false;
                if (itemId > 0) has = StationHasItem(station, itemId, requireSupply);
                else if (needs != null)
                {
                    for (int n = 0; n < needs.Length && !has; n++)
                        if (needs[n] > 0) has = StationHasItem(station, needs[n], requireSupply);
                }
                if (!has) continue;

                float d = 0f;
                if (entityPool != null)
                {
                    int eid = station.entityId;
                    if (eid > 0 && eid < entityPool.Length) d = (entityPool[eid].pos - pos).sqrMagnitude;
                }
                if (bestSqr < 0f || d < bestSqr) bestSqr = d;
            }
            return bestSqr < 0f ? -1f : Mathf.Sqrt(bestSqr);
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

        // Unlocked by design, not by oversight: PowerSystemSupplyPatch's
        // target (task FactoryPowerSystem = 1301) has no scheduler barrier
        // before FactoryStationInput (1321), so a worker thread can
        // concurrently write the same StationStore fields via
        // StationComponent.UpdateInputSlots (which locks storage on its
        // own side). That path only increments count/inc - the decrementing
        // paths (drone/ship dispatch) run in a task barriered against 1301
        // - so a lost update can duplicate or lose a few items but can
        // never drive count/inc negative. Re-verify this reasoning if this
        // patch's target tick ever changes.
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

        private static bool HasStock(PlanetFactory factory, int itemId, Vector3 pos, float radius)
        {
            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return false;

            bool requireSupply = Plugin.GeneratorRequireStationSupplyFlag.Value;
            float radiusSqr = (radius > 0f) ? radius * radius : 0f;
            EntityData[] entityPool = factory.entityPool;
            int cursor = transport.stationCursor;

            for (int s = 1; s < cursor; s++)
            {
                StationComponent station = transport.stationPool[s];
                if (station == null || station.id != s || station.storage == null) continue;
                if (radiusSqr > 0f && entityPool != null)
                {
                    int eid = station.entityId;
                    if (eid > 0 && eid < entityPool.Length
                        && (entityPool[eid].pos - pos).sqrMagnitude > radiusSqr) continue;
                }
                if (StationHasItem(station, itemId, requireSupply)) return true;
            }
            return false;
        }
    }
}
