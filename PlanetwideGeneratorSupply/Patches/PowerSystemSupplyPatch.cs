using System;
using HarmonyLib;
using UnityEngine;

namespace PlanetwideGeneratorSupply
{
    /// <summary>
    /// Postfix on <c>PowerSystem.GameTick</c> - scans fuel-burning generators
    /// and tops up their fuel chamber from ILS/PLS station stock.
    /// </summary>
    [HarmonyPatch(typeof(PowerSystem), "GameTick", new Type[] { typeof(long), typeof(bool), typeof(bool), typeof(int) })]
    internal static class PowerSystemSupplyPatch
    {
        // Vanilla belt/inserter insert stops at 10.
        private const int FuelTarget = 10;

        private const long LogThrottleTicks = 300L;
        private static long _lastLogTick = long.MinValue;

        private struct GenScan
        {
            public int total, belowCap, refilled, movedItems, noStock;
            public float nearestSupply;
        }

        static void Postfix(PowerSystem __instance, long time, bool isActive, bool multithreaded, int threadOrdinal)
        {
            try
            {
                if (!Plugin.Enabled.Value || __instance == null) return;
                if (multithreaded) return;

                int interval = Plugin.RefillIntervalTicks.Value;
                if (interval < 1) interval = 1;
                if (time % interval != 0) return;

                PlanetFactory factory = __instance.factory;
                if (factory == null) return;

                GenScan scan = RefillGenerators(__instance, factory, Plugin.SupplyRadius.Value);

                if (!isActive || !PlanetwideGeneratorSupplyLog.IsDebugEnabled()) return;

                bool verbose = Plugin.VerboseScan.Value;
                bool somethingHappened = scan.movedItems > 0 || scan.noStock > 0;
                if ((verbose || somethingHappened) && time - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = time;
                    string msg = "[supply] planet=" + factory.planetId + " gens{"
                        + (verbose ? "total=" + scan.total + " belowCap=" + scan.belowCap + " " : "")
                        + "refilled=" + scan.refilled + " items=" + scan.movedItems
                        + (scan.noStock > 0 ? " noStock=" + scan.noStock : "") + "}";
                    if (verbose)
                    {
                        float radius = Plugin.SupplyRadius.Value;
                        msg += " radius=" + (radius <= 0f ? "planetwide" : radius.ToString("0"));
                        if (scan.belowCap > 0)
                            msg += " nearestStation=" + (scan.nearestSupply < 0f ? "none-on-planet" : scan.nearestSupply.ToString("0"));
                    }
                    PlanetwideGeneratorSupplyLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                PlanetwideGeneratorSupplyLog.Error("[patch] PowerSystem.GameTick postfix threw: " + ex);
            }
        }

        private static GenScan RefillGenerators(PowerSystem power, PlanetFactory factory, float radius)
        {
            GenScan r = default(GenScan);

            PowerGeneratorComponent[] pool = power.genPool;
            if (pool == null) return r;

            int cursor = power.genCursor;
            EntityData[] entityPool = factory.entityPool;

            bool sampleDist = Plugin.VerboseScan.Value && PlanetwideGeneratorSupplyLog.IsDebugEnabled();
            bool sampled = false;
            r.nearestSupply = -1f;

            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!IsFuelBurner(pool[i])) continue;
                if (!IsEnabledForMask(pool[i].fuelMask)) continue;

                r.total++;
                if (pool[i].fuelCount >= FuelTarget) continue;
                r.belowCap++;

                Vector3 pos = Vector3.zero;
                int eid = pool[i].entityId;
                if (entityPool != null && eid > 0 && eid < entityPool.Length) pos = entityPool[eid].pos;

                if (sampleDist && !sampled)
                {
                    r.nearestSupply = GeneratorSourcing.NearestFuelStationDistance(
                        factory, pool[i].fuelMask, pool[i].fuelId, pos);
                    sampled = true;
                }

                int itemId = pool[i].fuelId;
                if (itemId == 0)
                {
                    itemId = GeneratorSourcing.FindAvailableFuel(factory, pool[i].fuelMask, pos, radius);
                    if (itemId == 0) { r.noStock++; continue; }
                }

                int want = FuelTarget - pool[i].fuelCount;
                int incMoved;
                int moved = GeneratorSourcing.TryPullFromPlanet(factory, itemId, want, pos, radius, out incMoved);
                if (moved <= 0) { r.noStock++; continue; }

                if (pool[i].fuelId == 0)
                    pool[i].SetNewFuel(itemId, (short)moved, (short)incMoved);
                else
                {
                    pool[i].fuelCount += (short)moved;
                    pool[i].fuelInc += (short)incMoved;
                }

                r.refilled++;
                r.movedItems += moved;
            }

            return r;
        }

        private static bool IsFuelBurner(PowerGeneratorComponent gen)
        {
            return gen.fuelMask > 0
                && !gen.photovoltaic && !gen.wind && !gen.gamma && !gen.geothermal;
        }

        private static bool IsEnabledForMask(short fuelMask)
        {
            switch (fuelMask)
            {
                case 1: return Plugin.SupplyThermal.Value;
                case 2: return Plugin.SupplyFusion.Value;
                case 4: return Plugin.SupplyArtificialStar.Value;
                default: return false;
            }
        }
    }
}
