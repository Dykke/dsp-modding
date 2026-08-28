using System;
using HarmonyLib;

namespace EndlessResources
{
    /// <summary>
    /// Patch D - <c>StationComponent.DetermineDispatch</c>.
    ///
    /// This is the RISKIEST patch in the mod. <c>DetermineDispatch</c>
    /// is a long function (~400 lines) that walks the entire
    /// station network, deciding which source station dispatches
    /// which item to which destination. The source station's
    /// <c>storage[i].count</c> is decremented at multiple points
    /// inside the function (when the function commits to
    /// shipping an item).
    ///
    /// Strategy: snapshot the source station's storage in the
    /// prefix; restore it in the postfix. The Harmony priority
    /// is High so our postfix runs after any other mods' postfixes.
    /// The function's body may be refactored by DSP across
    /// versions, but the postfix is position-stable (it runs
    /// after the function returns), so the patch continues to
    /// work even if the body changes.
    ///
    /// Snapshot captures per storage slot: count and inc only.
    /// localOrder and remoteOrder are in-transit accounting on this
    /// station and on paired remote receivers; restoring them desyncs
    /// the UI (negative In Transit, count above max on import routes).
    /// The other StationStore fields (itemId, max, keepMode, etc.) are
    /// configuration that does not change during dispatch.
    /// </summary>
    [HarmonyPatch(typeof(StationComponent), nameof(StationComponent.DetermineDispatch))]
    internal static class StationDispatchPatch
    {
        internal sealed class Snapshot
        {
            public int[] count;
            public int[] inc;
        }

        private static bool firstFireLogged = true;

        [HarmonyPriority(Priority.High)]
        static void Prefix(
            StationComponent __instance,
            float shipSailSpeed,
            float shipWarpSpeed,
            int shipCarries,
            int priorityIndex,
            StationComponent[] gStationPool,
            FactoryProductionStat[] factoryStatPool,
            PlanetFactory[] factories,
            GalaxyData galaxy,
            TrafficStatistics tstat,
            ref Snapshot __state)
        {
            try
            {
                if (!Plugin.Config.EnableILSSourceFlag.Value) return;
                if (__instance == null || __instance.storage == null) return;

                var src = __instance.storage;
                int n = src.Length;
                var countSnap = new int[n];
                var incSnap = new int[n];
                for (int i = 0; i < n; i++)
                {
                    countSnap[i] = src[i].count;
                    incSnap[i] = src[i].inc;
                }
                __state = new Snapshot { count = countSnap, inc = incSnap };
            }
            catch (Exception ex)
            {
                EndlessResourcesLog.Error("Patch D (Station dispatch) prefix threw: " + ex);
            }
        }

        [HarmonyPriority(Priority.High)]
        static void Postfix(
            StationComponent __instance,
            float shipSailSpeed,
            float shipWarpSpeed,
            int shipCarries,
            int priorityIndex,
            StationComponent[] gStationPool,
            FactoryProductionStat[] factoryStatPool,
            PlanetFactory[] factories,
            GalaxyData galaxy,
            TrafficStatistics tstat,
            ref Snapshot __state)
        {
            try
            {
                if (__state == null || __state.count == null || __state.inc == null) return;
                if (!Plugin.Config.EnableILSSourceFlag.Value) return;
                if (__instance == null || __instance.storage == null) return;

                var countSnap = __state.count;
                var incSnap = __state.inc;
                if (__instance.storage.Length != countSnap.Length ||
                    __instance.storage.Length != incSnap.Length) return;

                bool anyChanged = false;
                for (int i = 0; i < countSnap.Length; i++)
                {
                    if (__instance.storage[i].count != countSnap[i] ||
                        __instance.storage[i].inc != incSnap[i])
                    {
                        __instance.storage[i].count = countSnap[i];
                        __instance.storage[i].inc = incSnap[i];
                        anyChanged = true;
                    }
                }

                if (anyChanged && firstFireLogged && EndlessResourcesLog.IsDebugEnabled())
                {
                    EndlessResourcesLog.Info("[patch] Patch D (Station dispatch) fired: first count/inc restoration. slots=" + countSnap.Length);
                    firstFireLogged = false;
                }
            }
            catch (Exception ex)
            {
                EndlessResourcesLog.Error("Patch D (Station dispatch) postfix threw: " + ex);
            }
        }
    }
}
