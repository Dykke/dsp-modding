using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace PlanetwideSupplier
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

        // Ray Receivers' Graviton Lens catalyst: vanilla's own pickup gate
        // stops at 72000 catalystPoint (= 20 lenses, each delivery worth
        // 3600 - confirmed PowerGeneratorComponent.cs:423, :509/:514).
        private const int CatalystTarget = 72000;
        private const int CatalystPerLens = 3600;

        private const long LogThrottleTicks = 300L;
        private static long _lastLogTick = long.MinValue;

        // Resolved once from config on first use (LDB.items isn't populated
        // yet at Plugin.Awake). Immutable afterward - the result is the same
        // regardless of which worker thread resolves it first, so a benign
        // race here (at worst one extra re-resolve) is fine, unlike the
        // per-tick scratch state below.
        private static bool _fuelNamesResolved;
        private static int[] _thermalPriorityIds = Array.Empty<int>();
        private static HashSet<int> _proliferatorIds = new HashSet<int>();
        private const string ProliferatorItemNames = "Proliferator Mk.I,Proliferator Mk.II,Proliferator Mk.III";

        // Per-thread: PowerSystem.GameTick's parallel dispatch runs different
        // planets on different worker threads concurrently, so a shared
        // instance here would corrupt across threads.
        [ThreadStatic]
        private static bool[] _servicedByInserter;

        private struct GenScan
        {
            public int total, belowCap, refilled, movedItems, noStock, skippedInserter;
            public float nearestSupply;
        }

        private struct CatalystScan
        {
            public int total, belowCap, refilled, movedItems, noStock, skippedBelt;
        }

        static void Postfix(PowerSystem __instance, long time, bool isActive, bool multithreaded, int threadOrdinal)
        {
            try
            {
                if (!Plugin.GeneratorEnabled.Value || __instance == null) return;

                if (!_fuelNamesResolved) ResolveConfiguredFuel();

                int interval = Plugin.GeneratorRefillIntervalTicks.Value;
                if (interval < 1) interval = 1;
                if (time % interval != 0) return;

                PlanetFactory factory = __instance.factory;
                if (factory == null) return;

                GenScan scan = RefillGenerators(__instance, factory, Plugin.GeneratorSupplyRadius.Value);

                CatalystScan catalystScan = default(CatalystScan);
                if (Plugin.GeneratorSupplyGravitonLens.Value)
                    catalystScan = RefillCatalyst(__instance, factory, Plugin.GeneratorSupplyRadius.Value);

                if (!isActive || !PlanetwideSupplierLog.IsDebugEnabled()) return;

                bool verbose = Plugin.GeneratorVerboseScan.Value;
                bool somethingHappened = scan.movedItems > 0 || scan.noStock > 0 || scan.skippedInserter > 0
                    || catalystScan.movedItems > 0 || catalystScan.noStock > 0 || catalystScan.skippedBelt > 0;
                if ((verbose || somethingHappened) && time - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = time;
                    string msg = "[supply] planet=" + factory.planetId + " gens{"
                        + (verbose ? "total=" + scan.total + " belowCap=" + scan.belowCap + " " : "")
                        + "refilled=" + scan.refilled + " items=" + scan.movedItems
                        + (scan.noStock > 0 ? " noStock=" + scan.noStock : "")
                        + (scan.skippedInserter > 0 ? " skippedInserter=" + scan.skippedInserter : "") + "}";
                    if (verbose)
                    {
                        float radius = Plugin.GeneratorSupplyRadius.Value;
                        msg += " radius=" + (radius <= 0f ? "planetwide" : radius.ToString("0"));
                        if (scan.belowCap > 0)
                            msg += " nearestStation=" + (scan.nearestSupply < 0f ? "none-on-planet" : scan.nearestSupply.ToString("0"));
                    }
                    if (verbose || catalystScan.movedItems > 0 || catalystScan.noStock > 0 || catalystScan.skippedBelt > 0)
                        msg += " lens{"
                            + (verbose ? "total=" + catalystScan.total + " belowCap=" + catalystScan.belowCap + " " : "")
                            + "refilled=" + catalystScan.refilled + " items=" + catalystScan.movedItems
                            + (catalystScan.noStock > 0 ? " noStock=" + catalystScan.noStock : "")
                            + (catalystScan.skippedBelt > 0 ? " skippedBelt=" + catalystScan.skippedBelt : "") + "}";
                    PlanetwideSupplierLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                PlanetwideSupplierLog.Error("[patch] PowerSystem.GameTick postfix threw: " + ex);
            }
        }

        private static void ResolveConfiguredFuel()
        {
            _thermalPriorityIds = GeneratorSourcing.ResolveItemNamesByCsv(Plugin.GeneratorThermalFuelPriority.Value);
            _proliferatorIds = new HashSet<int>(GeneratorSourcing.ResolveItemNamesByCsv(ProliferatorItemNames));
            _fuelNamesResolved = true;

            if (_thermalPriorityIds.Length > 0)
            {
                string list = "";
                for (int i = 0; i < _thermalPriorityIds.Length; i++)
                    list += (i > 0 ? ", " : "") + _thermalPriorityIds[i];
                PlanetwideSupplierLog.Info("[fuel] resolved ThermalFuelPriority -> " + list);
            }
        }

        private static GenScan RefillGenerators(PowerSystem power, PlanetFactory factory, float radius)
        {
            GenScan r = default(GenScan);

            PowerGeneratorComponent[] pool = power.genPool;
            if (pool == null) return r;

            bool skipInserterFed = Plugin.GeneratorSkipInserterFedGenerators.Value;
            if (skipInserterFed) BuildInserterIndex(factory);

            int cursor = power.genCursor;
            EntityData[] entityPool = factory.entityPool;

            bool sampleDist = Plugin.GeneratorVerboseScan.Value && PlanetwideSupplierLog.IsDebugEnabled();
            bool sampled = false;
            r.nearestSupply = -1f;

            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (!IsFuelBurner(pool[i])) continue;
                if (!IsEnabledForMask(pool[i].fuelMask)) continue;

                r.total++;
                if (pool[i].fuelCount >= FuelTarget) continue;

                int eid = pool[i].entityId;
                if (skipInserterFed && _servicedByInserter != null && eid > 0 && eid < _servicedByInserter.Length && _servicedByInserter[eid])
                {
                    r.skippedInserter++;
                    continue;
                }

                r.belowCap++;

                Vector3 pos = Vector3.zero;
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
                    if (pool[i].fuelMask == 1 && _thermalPriorityIds.Length > 0)
                        itemId = GeneratorSourcing.FindPriorityFuel(factory, _thermalPriorityIds, pos, radius);

                    if (itemId == 0)
                    {
                        HashSet<int> exclude = (pool[i].fuelMask == 1 && Plugin.GeneratorExcludeProliferatorFuel.Value) ? _proliferatorIds : null;
                        itemId = GeneratorSourcing.FindAvailableFuel(factory, pool[i].fuelMask, pos, radius, exclude);
                    }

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

        /// <summary>
        /// Tops up Ray Receivers' Graviton Lens catalyst slot
        /// (catalystId/catalystPoint/catalystIncPoint). Unlike fuel, vanilla
        /// has no inserter/station delivery path for this field - the only
        /// vanilla writer is PickFrom, pulling from whatever is
        /// belt-connected to the receiver's own port 0/1 (confirmed via
        /// decompile: InsertInto has no catalystId branch). Writes
        /// catalystPoint directly, same as every other field this mod
        /// touches.
        /// </summary>
        private static CatalystScan RefillCatalyst(PowerSystem power, PlanetFactory factory, float radius)
        {
            CatalystScan r = default(CatalystScan);

            PowerGeneratorComponent[] pool = power.genPool;
            if (pool == null) return r;

            bool skipBeltFed = Plugin.GeneratorSkipBeltFedGravitonLens.Value;
            int cursor = power.genCursor;
            EntityData[] entityPool = factory.entityPool;

            for (int i = 1; i < cursor; i++)
            {
                if (pool[i].id != i) continue;
                if (pool[i].catalystId <= 0) continue;

                r.total++;
                if (pool[i].catalystPoint >= CatalystTarget) continue;

                if (skipBeltFed && HasBeltCatalystInput(factory, pool[i].entityId))
                {
                    r.skippedBelt++;
                    continue;
                }

                r.belowCap++;

                int eid = pool[i].entityId;
                Vector3 pos = Vector3.zero;
                if (entityPool != null && eid > 0 && eid < entityPool.Length) pos = entityPool[eid].pos;

                int wantLenses = (CatalystTarget - pool[i].catalystPoint) / CatalystPerLens;
                if (wantLenses <= 0) continue;

                int incMoved;
                int moved = GeneratorSourcing.TryPullFromPlanet(factory, pool[i].catalystId, wantLenses, pos, radius, out incMoved);
                if (moved <= 0) { r.noStock++; continue; }

                pool[i].catalystPoint += CatalystPerLens * moved;
                pool[i].catalystIncPoint += CatalystPerLens * incMoved;
                r.refilled++;
                r.movedItems += moved;
            }

            return r;
        }

        /// <summary>
        /// True if a real belt is physically connected as an input to
        /// either of this entity's two connector ports - the only way
        /// vanilla itself ever feeds a Graviton Lens into a Ray Receiver
        /// (PowerGeneratorComponent.GameTick_Gamma reads both ports the
        /// same way before calling PickFrom). Not inserter-based, so the
        /// existing generator inserter-index doesn't cover this case.
        /// </summary>
        private static bool HasBeltCatalystInput(PlanetFactory factory, int entityId)
        {
            if (entityId <= 0) return false;

            bool isOutput;
            int otherObjId, otherSlot;
            factory.ReadObjectConn(entityId, 0, out isOutput, out otherObjId, out otherSlot);
            if (otherObjId > 0 && !isOutput) return true;

            factory.ReadObjectConn(entityId, 1, out isOutput, out otherObjId, out otherSlot);
            return otherObjId > 0 && !isOutput;
        }

        /// <summary>
        /// Builds a per-thread reverse index of "which entity ids currently
        /// have at least one inserter targeting them" so the generator loop
        /// can skip belt-fed generators in O(1) instead of scanning inserters
        /// per generator.
        /// </summary>
        private static void BuildInserterIndex(PlanetFactory factory)
        {
            // entityCursor (the next id to allocate), not entityPool.Length
            // (the array's over-allocated capacity) - sizing and clearing
            // against the real used range avoids paying a full-capacity
            // clear on every factory once the buffer has grown to fit the
            // largest planet seen so far.
            int entityCount = factory.entityCursor;
            if (_servicedByInserter == null || _servicedByInserter.Length < entityCount)
                _servicedByInserter = new bool[entityCount];
            else
                Array.Clear(_servicedByInserter, 0, entityCount);

            FactorySystem fs = factory.factorySystem;
            if (fs == null || fs.inserterPool == null) return;

            InserterComponent[] inserters = fs.inserterPool;
            int cursor = fs.inserterCursor;
            for (int k = 1; k < cursor; k++)
            {
                if (inserters[k].id != k) continue;
                int target = inserters[k].insertTarget;
                if (target > 0 && target < _servicedByInserter.Length) _servicedByInserter[target] = true;
            }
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
                case 1: return Plugin.GeneratorSupplyThermal.Value;
                case 2: return Plugin.GeneratorSupplyFusion.Value;
                case 4: return Plugin.GeneratorSupplyArtificialStar.Value;
                default: return false;
            }
        }
    }
}
