using System;
using System.Collections.Generic;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Shared logistics-sourcing helper. Reads the planet's station network
    /// (ILS/PLS) and pulls items into combat structures, decrementing the
    /// source station stock in place (consume model). Used by the refill patch.
    /// All calls happen on the game-tick thread (the defense ground tick is a
    /// plain sequential loop over factories, confirmed via decompile - see
    /// DefenseSystemSupplyPatch's doc comment), so the static scratch list
    /// below is safe to reuse without locking or [ThreadStatic].
    /// </summary>
    internal static class AmmoSourcing
    {
        private struct StationDist { public int index; public float distSqr; }

        private static readonly List<StationDist> _scratch = new List<StationDist>(64);
        private static readonly Comparison<StationDist> _byDist = (a, b) => a.distSqr.CompareTo(b.distSqr);

        /// <summary>
        /// Pull up to <paramref name="want"/> of <paramref name="itemId"/> from
        /// logistics stations on the planet, honoring AmmoSupplyRadius,
        /// AmmoRequireStationSupplyFlag, and AmmoNearestStationFirst. Returns the
        /// count moved and sets <paramref name="incMoved"/> (proportional
        /// proliferator points, matching the game's own math). Decrements the
        /// source <see cref="StationStore"/> in place.
        /// </summary>
        internal static int TryPullFromPlanet(PlanetFactory factory, int itemId, int want, Vector3 pos, float radius, out int incMoved)
        {
            incMoved = 0;
            if (factory == null || itemId <= 0 || want <= 0) return 0;

            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return 0;

            bool requireSupply = Plugin.AmmoRequireStationSupplyFlag.Value;
            bool nearestFirst = Plugin.AmmoNearestStationFirst.Value;
            float radiusSqr = (radius > 0f) ? radius * radius : 0f;
            EntityData[] entityPool = factory.entityPool;
            int cursor = transport.stationCursor;
            int moved = 0;

            if (nearestFirst)
            {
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
        /// Find a compatible ammo item id for <paramref name="ammoType"/> that
        /// currently has stock in the planet's logistics network (respecting
        /// radius). Returns 0 if none. Used to fill an empty turret. Compatible
        /// items come from <c>ItemProto.turretNeeds[ammoType]</c> (all ammo tiers
        /// of that type). Prefers the highest tier when
        /// <c>AmmoPreferHighestAmmoTier</c> is set, otherwise the lowest.
        /// </summary>
        internal static int FindAvailableAmmo(PlanetFactory factory, EAmmoType ammoType, Vector3 pos, float radius)
        {
            int idx = (int)ammoType;
            if (idx <= 0 || ItemProto.turretNeeds == null || idx >= ItemProto.turretNeeds.Length) return 0;
            int[] needs = ItemProto.turretNeeds[idx];
            if (needs == null) return 0;

            // needs[] is built by ItemProto.InitTurretNeeds in item-id order
            // (ascending), zero-padded at the tail. For DSP ammo, higher id ==
            // higher tier, so "prefer highest" scans from the end backward and
            // "prefer lowest/cheapest" scans forward.
            if (Plugin.AmmoPreferHighestAmmoTier.Value)
            {
                for (int n = needs.Length - 1; n >= 0; n--)
                {
                    int candidate = needs[n];
                    if (candidate > 0 && HasStock(factory, candidate, pos, radius)) return candidate;
                }
            }
            else
            {
                for (int n = 0; n < needs.Length; n++)
                {
                    int candidate = needs[n];
                    if (candidate > 0 && HasStock(factory, candidate, pos, radius)) return candidate;
                }
            }
            return 0;
        }

        /// <summary>
        /// Diagnostic only (VerboseScan). Returns the straight-line world-unit
        /// distance from <paramref name="pos"/> to the NEAREST station that holds
        /// usable ammo for this turret, IGNORING SupplyRadius - so the log can
        /// tell the user exactly how large SupplyRadius must be to reach real
        /// supply. Honors RequireStationSupplyFlag so it reflects true
        /// eligibility. If <paramref name="itemId"/> &gt; 0 that exact item is
        /// matched; otherwise any compatible tier from turretNeeds[ammoType].
        /// Returns -1 if no eligible station exists anywhere on the planet.
        /// </summary>
        internal static float NearestAmmoStationDistance(PlanetFactory factory, int itemId, EAmmoType ammoType, Vector3 pos)
        {
            PlanetTransport transport = factory != null ? factory.transport : null;
            if (transport == null || transport.stationPool == null) return -1f;

            bool requireSupply = Plugin.AmmoRequireStationSupplyFlag.Value;
            EntityData[] entityPool = factory.entityPool;
            int cursor = transport.stationCursor;

            // Resolve the set of item ids that count as "usable" for this turret.
            int[] needs = null;
            if (itemId <= 0)
            {
                int idx = (int)ammoType;
                if (idx > 0 && ItemProto.turretNeeds != null && idx < ItemProto.turretNeeds.Length)
                    needs = ItemProto.turretNeeds[idx];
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

        private static bool HasStock(PlanetFactory factory, int itemId, Vector3 pos, float radius)
        {
            PlanetTransport transport = factory.transport;
            if (transport == null || transport.stationPool == null) return false;

            bool requireSupply = Plugin.AmmoRequireStationSupplyFlag.Value;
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
