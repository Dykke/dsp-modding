using System;
using HarmonyLib;

namespace EndlessResources
{
    /// <summary>
    /// One-shot heal on <c>GameMain.Begin</c> (new game + load).
    ///
    /// Older EndlessResources builds restored <c>localOrder</c> /
    /// <c>remoteOrder</c> after <c>DetermineDispatch</c>, which could
    /// leave Demand-side slots deeply negative in the save. Negative
    /// orders on Demand keep remote demand permanently open and break
    /// the slot UI. Negative orders on Supply are normal outbound
    /// bookings and must not be cleared.
    ///
    /// When <see cref="PluginConfig.HealNegativeStationOrders"/> is on,
    /// only Demand-logic slots with a negative order are clamped to 0.
    /// Count / max are left alone.
    /// </summary>
    [HarmonyPatch(typeof(GameMain), "Begin")]
    internal static class StationOrderHealPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                if (Plugin.Config == null || !Plugin.Config.HealNegativeStationOrders.Value)
                    return;
                if (GameMain.data == null || GameMain.data.factories == null)
                    return;

                int healedSlots = 0;
                int healedStations = 0;

                foreach (var factory in GameMain.data.factories)
                {
                    if (factory == null || factory.transport == null)
                        continue;
                    var transport = factory.transport;
                    var pool = transport.stationPool;
                    if (pool == null)
                        continue;

                    int cursor = transport.stationCursor;
                    if (cursor > pool.Length)
                        cursor = pool.Length;

                    for (int s = 1; s < cursor; s++)
                    {
                        var station = pool[s];
                        if (station == null || station.id != s || station.storage == null)
                            continue;

                        bool stationTouched = false;
                        for (int i = 0; i < station.storage.Length; i++)
                        {
                            bool fixedLocal = false;
                            bool fixedRemote = false;

                            if (station.storage[i].localLogic == ELogisticStorage.Demand
                                && station.storage[i].localOrder < 0)
                            {
                                station.storage[i].localOrder = 0;
                                fixedLocal = true;
                            }
                            if (station.storage[i].remoteLogic == ELogisticStorage.Demand
                                && station.storage[i].remoteOrder < 0)
                            {
                                station.storage[i].remoteOrder = 0;
                                fixedRemote = true;
                            }

                            if (fixedLocal || fixedRemote)
                            {
                                healedSlots++;
                                stationTouched = true;
                                if (EndlessResourcesLog.IsDebugEnabled())
                                {
                                    EndlessResourcesLog.Info(
                                        "[heal] station gid=" + station.gid
                                        + " slot=" + i
                                        + " itemId=" + station.storage[i].itemId
                                        + " cleared local=" + fixedLocal
                                        + " remote=" + fixedRemote);
                                }
                            }
                        }
                        if (stationTouched)
                            healedStations++;
                    }
                }

                if (healedSlots > 0)
                {
                    EndlessResourcesLog.Warn(
                        "[heal] Cleared negative Demand In-Transit orders on "
                        + healedSlots + " slot(s) across "
                        + healedStations + " station(s). "
                        + "Set General > HealNegativeStationOrders = false to disable.");
                }
                else if (EndlessResourcesLog.IsDebugEnabled())
                {
                    EndlessResourcesLog.Info("[heal] No negative Demand station orders found.");
                }
            }
            catch (Exception ex)
            {
                EndlessResourcesLog.Error("[heal] Station order heal threw: " + ex);
            }
        }
    }
}
