using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Reflection;
using System.Text;

namespace PlanetwideCollector
{
    /// <summary>
    /// Auto-collects production output (assemblers/smelters/chemical
    /// plants/refineries, produce-mode Matrix Labs) into the planet's
    /// ILS/PLS network - the reverse of PlanetwideSupplier, which pulls
    /// FROM stations INTO buildings. Config-only, no in-game UI. Only
    /// ever credits a station slot the player has already assigned that
    /// exact item to - never claims a blank slot.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.zicarius.PlanetwideCollector";
        public const string PluginName = "PlanetwideCollector";
        public const string PluginVersion = "1.0.0";

        internal static ConfigEntry<bool> ProductionEnabled;
        internal static ConfigEntry<float> ProductionCollectRadius;
        internal static ConfigEntry<bool> ProductionNearestStationFirst;
        internal static ConfigEntry<int> ProductionCollectIntervalTicks;
        internal static ConfigEntry<bool> ProductionRequireStationDemandFlag;
        internal static ConfigEntry<bool> ProductionSkipInserterFedBuildings;
        internal static ConfigEntry<bool> ProductionVerboseScan;

        internal static ConfigEntry<bool> MiningEnabled;
        internal static ConfigEntry<float> MiningCollectRadius;
        internal static ConfigEntry<bool> MiningNearestStationFirst;
        internal static ConfigEntry<int> MiningCollectIntervalTicks;
        internal static ConfigEntry<bool> MiningRequireStationDemandFlag;
        internal static ConfigEntry<bool> MiningSkipInserterFedMiners;
        internal static ConfigEntry<bool> MiningVerboseScan;

        internal static ConfigEntry<bool> DebugLog;

        private Harmony harmony;

        private void Awake()
        {
            DebugLog = Config.Bind(
                "Diagnostics", "DebugLog", false,
                "Enable verbose diagnostic logging to the BepInEx console.");

            ProductionEnabled = Config.Bind(
                "Production", "Enabled", true,
                "Master switch for crafting-building output collection (smelters, assemblers, chemical plants, refineries, produce-mode Matrix Labs). If false this module is fully inert.");
            ProductionCollectRadius = Config.Bind(
                "Production", "CollectRadius", 0f,
                "Max straight-line distance from a producer to an eligible station. 0 = planetwide.");
            ProductionNearestStationFirst = Config.Bind(
                "Production", "NearestStationFirst", true,
                "Credit the closest eligible station first (true) instead of station build order (false).");
            ProductionCollectIntervalTicks = Config.Bind(
                "Production", "CollectIntervalTicks", 60,
                "Game ticks between collection scans. ~60 = 1s.");
            ProductionRequireStationDemandFlag = Config.Bind(
                "Production", "RequireStationDemandFlag", false,
                "If true, only credit station slots set to Demand.");
            ProductionSkipInserterFedBuildings = Config.Bind(
                "Production", "SkipInserterFedBuildings", true,
                "If true, never auto-collect from a producer whose output is already being picked up by a sorter/inserter - only collect from producers with no outbound inserter connection at all.");
            ProductionVerboseScan = Config.Bind(
                "Production", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");

            MiningEnabled = Config.Bind(
                "Mining", "Enabled", true,
                "Master switch for standalone-miner output collection (Mining Machines, Oil Extractors not already claimed by a station's own vein-collector mode). If false this module is fully inert.");
            MiningCollectRadius = Config.Bind(
                "Mining", "CollectRadius", 0f,
                "Max straight-line distance from a miner to an eligible station. 0 = planetwide.");
            MiningNearestStationFirst = Config.Bind(
                "Mining", "NearestStationFirst", true,
                "Credit the closest eligible station first (true) instead of station build order (false).");
            MiningCollectIntervalTicks = Config.Bind(
                "Mining", "CollectIntervalTicks", 60,
                "Game ticks between collection scans. ~60 = 1s.");
            MiningRequireStationDemandFlag = Config.Bind(
                "Mining", "RequireStationDemandFlag", false,
                "If true, only credit station slots set to Demand.");
            MiningSkipInserterFedMiners = Config.Bind(
                "Mining", "SkipInserterFedMiners", true,
                "If true, never auto-collect from a miner whose output is already being picked up by a sorter/inserter.");
            MiningVerboseScan = Config.Bind(
                "Mining", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");

            PlanetwideCollectorLog.Init(Logger, DebugLog);
            PlanetwideCollectorLog.Info("[config] Production.Enabled=" + ProductionEnabled.Value
                + " CollectRadius=" + ProductionCollectRadius.Value
                + " CollectIntervalTicks=" + ProductionCollectIntervalTicks.Value
                + " NearestStationFirst=" + ProductionNearestStationFirst.Value
                + " RequireStationDemandFlag=" + ProductionRequireStationDemandFlag.Value
                + " SkipInserterFedBuildings=" + ProductionSkipInserterFedBuildings.Value
                + " VerboseScan=" + ProductionVerboseScan.Value);
            PlanetwideCollectorLog.Info("[config] Mining.Enabled=" + MiningEnabled.Value
                + " CollectRadius=" + MiningCollectRadius.Value
                + " CollectIntervalTicks=" + MiningCollectIntervalTicks.Value
                + " NearestStationFirst=" + MiningNearestStationFirst.Value
                + " RequireStationDemandFlag=" + MiningRequireStationDemandFlag.Value
                + " SkipInserterFedMiners=" + MiningSkipInserterFedMiners.Value
                + " VerboseScan=" + MiningVerboseScan.Value);

            harmony = new Harmony(PluginGuid);
            try
            {
                harmony.PatchAll();
                PlanetwideCollectorLog.Info("[patch] PatchAll complete.");
            }
            catch (Exception ex)
            {
                PlanetwideCollectorLog.Error("[patch] PatchAll failed: " + ex);
            }

            if (DebugLog.Value)
                DumpTargetMethodSignatures();

            PlanetwideCollectorLog.Info(PluginName + " " + PluginVersion + " loaded.");
        }

        private void Update()
        {
            ProductionScan.Tick();
            MiningScan.Tick();
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
            PlanetwideCollectorLog.Info(PluginName + " unloaded.");
        }

        private static void DumpTargetMethodSignatures()
        {
            string[][] fields =
            {
                new[] { "PlanetFactory", "transport" },
                new[] { "PlanetTransport", "stationPool" },
                new[] { "StationComponent", "storage" },
                new[] { "FactorySystem", "assemblerPool" },
                new[] { "FactorySystem", "assemblerCursor" },
                new[] { "FactorySystem", "labPool" },
                new[] { "FactorySystem", "labCursor" },
                new[] { "AssemblerComponent", "produced" },
                new[] { "AssemblerComponent", "recipeExecuteData" },
                new[] { "LabComponent", "produced" },
                new[] { "LabComponent", "researchMode" },
                new[] { "FactorySystem", "inserterPool" },
                new[] { "FactorySystem", "inserterCursor" },
                new[] { "InserterComponent", "pickTarget" },
                new[] { "InserterComponent", "insertTarget" },
                new[] { "FactorySystem", "minerPool" },
                new[] { "FactorySystem", "minerCursor" },
                new[] { "MinerComponent", "productId" },
                new[] { "MinerComponent", "productCount" },
                new[] { "MinerComponent", "entityId" },
                new[] { "StationComponent", "minerId" },
                new[] { "StationComponent", "isVeinCollector" },
            };
            foreach (var t in fields)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PlanetwideCollectorLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    var field = AccessTools.Field(type, t[1]);
                    if (field == null) { PlanetwideCollectorLog.Warn("[diag] Field not found: " + t[0] + "." + t[1]); continue; }
                    PlanetwideCollectorLog.Info("[diag] field " + t[0] + "." + t[1] + " : " + field.FieldType.Name);
                }
                catch (Exception ex)
                {
                    PlanetwideCollectorLog.Error("[diag] Failed to inspect field " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }
        }
    }
}
