using System;
using HarmonyLib;
using UnityEngine;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Postfix on FactorySystem.GameTickLabResearchMode - Matrix Labs in
    /// research mode (matrixServed[]/matrixIncServed[], keyed by
    /// itemId-6001 for Matrix Cube ids 6001-6006, not tied to a recipe).
    ///
    /// Unlike the assembler/lab-produce scan (see ProductionScan.cs),
    /// this stays a genuine Harmony patch: confirmed via decompile that
    /// GameTickLabResearchMode is dispatched unconditionally from
    /// GameLogic.FactorySystemLabResearchGameTick (no flag5/flag6
    /// serial/parallel split, no _parallel sibling method exists for lab
    /// research specifically) - so there is no dispatch-path risk here.
    /// </summary>
    [HarmonyPatch(typeof(FactorySystem), "GameTickLabResearchMode", new Type[] { typeof(long), typeof(bool) })]
    internal static class LabResearchSupplyPatch
    {
        // 36000 matrixServed units = 10 Matrix Cubes (each delivered cube
        // adds 3600, confirmed PlanetFactory.cs:9212) - matches the
        // game's own UpdateNeedsResearch() fill target (LabComponent.cs:514-519).
        private const int MatrixServedTarget = 36000;
        private const int MatrixServedPerCube = 3600;

        private const long LogThrottleTicks = 300L;
        private static long _lastLogTick = long.MinValue;

        private static bool[] _inserterIndex;

        private struct ScanTotals { public int total, belowCap, refilled, movedItems, noStock, skippedInserter; }

        static void Postfix(FactorySystem __instance, long time, bool isActive)
        {
            try
            {
                if (!Plugin.ProductionEnabled.Value || __instance == null) return;

                int interval = Plugin.ProductionRefillIntervalTicks.Value;
                if (interval < 1) interval = 1;
                if (time % interval != 0) return;

                PlanetFactory factory = __instance.factory;
                if (factory == null) return;

                float radius = Plugin.ProductionSupplyRadius.Value;
                bool skipInserterFed = Plugin.ProductionSkipInserterFedBuildings.Value;
                if (skipInserterFed) ProductionSourcing.BuildInserterIndex(factory, ref _inserterIndex);

                EntityData[] entityPool = factory.entityPool;
                LabComponent[] labs = __instance.labPool;
                if (labs == null) return;

                ScanTotals totals = default(ScanTotals);
                int cursor = __instance.labCursor;
                for (int l = 1; l < cursor; l++)
                {
                    if (labs[l].id != l || !labs[l].researchMode) continue;
                    ScanLab(factory, entityPool, ref labs[l], radius, skipInserterFed, ref totals);
                }

                if (!isActive || !PlanetwideSupplierLog.IsDebugEnabled()) return;

                bool verbose = Plugin.ProductionVerboseScan.Value;
                bool somethingHappened = totals.movedItems > 0 || totals.noStock > 0 || totals.skippedInserter > 0;
                if ((verbose || somethingHappened) && time - _lastLogTick >= LogThrottleTicks)
                {
                    _lastLogTick = time;
                    string msg = "[supply] planet=" + factory.planetId + " labResearch{"
                        + (verbose ? "total=" + totals.total + " belowCap=" + totals.belowCap + " " : "")
                        + "refilled=" + totals.refilled + " items=" + totals.movedItems
                        + (totals.noStock > 0 ? " noStock=" + totals.noStock : "")
                        + (totals.skippedInserter > 0 ? " skippedInserter=" + totals.skippedInserter : "") + "}";
                    PlanetwideSupplierLog.Info(msg);
                }
            }
            catch (Exception ex)
            {
                PlanetwideSupplierLog.Error("[patch] FactorySystem.GameTickLabResearchMode postfix threw: " + ex);
            }
        }

        private static void ScanLab(PlanetFactory factory, EntityData[] entityPool, ref LabComponent lab, float radius, bool skipInserterFed, ref ScanTotals totals)
        {
            if (lab.matrixServed == null) return;

            totals.total++;

            int entityId = lab.entityId;
            if (skipInserterFed && _inserterIndex != null && entityId > 0 && entityId < _inserterIndex.Length && _inserterIndex[entityId])
            {
                totals.skippedInserter++;
                return;
            }

            Vector3 pos = Vector3.zero;
            if (entityPool != null && entityId > 0 && entityId < entityPool.Length) pos = entityPool[entityId].pos;

            bool anyBelowCap = false;
            int[] matrixServed = lab.matrixServed;
            int[] matrixIncServed = lab.matrixIncServed;
            for (int i = 0; i < matrixServed.Length && i < LabComponent.matrixIds.Length && i < matrixIncServed.Length; i++)
            {
                if (matrixServed[i] >= MatrixServedTarget) continue;
                anyBelowCap = true;

                int wantCubes = (MatrixServedTarget - matrixServed[i]) / MatrixServedPerCube;
                if (wantCubes <= 0) continue;

                int itemId = LabComponent.matrixIds[i];
                int incMoved;
                int moved = ProductionSourcing.TryPullFromPlanet(factory, itemId, wantCubes, pos, radius, out incMoved);
                if (moved <= 0) { totals.noStock++; continue; }

                // matrixServed/matrixIncServed are always allocated/nulled together
                // as a pair in practice (confirmed LabComponent.cs:405-414, :285-310,
                // :376-377, :427-428) - the loop bound above still checks
                // matrixIncServed.Length too, since an IndexOutOfRange here would
                // be caught by Postfix's try/catch and silently abort this tick.
                matrixServed[i] += MatrixServedPerCube * moved;
                matrixIncServed[i] += MatrixServedPerCube * incMoved;
                totals.refilled++;
                totals.movedItems += moved;
            }

            if (anyBelowCap) totals.belowCap++;
        }
    }
}
