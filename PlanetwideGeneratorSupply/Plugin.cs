using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Text;

namespace PlanetwideGeneratorSupply
{
    /// <summary>
    /// Auto-refills fuel-burning power generators from the planet's ILS/PLS
    /// network, consuming real station stock. Config-only, no in-game UI.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.zicarius.PlanetwideGeneratorSupply";
        public const string PluginName = "PlanetwideGeneratorSupply";
        public const string PluginVersion = "1.0.0";

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> SupplyThermal;
        internal static ConfigEntry<bool> SupplyFusion;
        internal static ConfigEntry<bool> SupplyArtificialStar;
        internal static ConfigEntry<bool> PreferHighestFuelTier;
        internal static ConfigEntry<float> SupplyRadius;
        internal static ConfigEntry<bool> NearestStationFirst;
        internal static ConfigEntry<int> RefillIntervalTicks;
        internal static ConfigEntry<bool> RequireStationSupplyFlag;
        internal static ConfigEntry<bool> VerboseScan;
        internal static ConfigEntry<string> ThermalFuelPriority;
        internal static ConfigEntry<bool> ExcludeProliferatorFuel;
        internal static ConfigEntry<bool> SkipInserterFedGenerators;
        internal static ConfigEntry<bool> DebugLog;

        private Harmony harmony;

        private void Awake()
        {
            DebugLog = Config.Bind(
                "Diagnostics", "DebugLog", false,
                "Enable verbose diagnostic logging to the BepInEx console.");

            Enabled = Config.Bind(
                "General", "Enabled", true,
                "Master switch. If false the mod is fully inert.");
            SupplyThermal = Config.Bind(
                "General", "SupplyThermal", true,
                "Auto-refill thermal power plants (chemical fuels).");
            SupplyFusion = Config.Bind(
                "General", "SupplyFusion", true,
                "Auto-refill mini fusion power plants (deuterium fuel rods).");
            SupplyArtificialStar = Config.Bind(
                "General", "SupplyArtificialStar", true,
                "Auto-refill artificial stars (antimatter fuel rods).");
            PreferHighestFuelTier = Config.Bind(
                "General", "PreferHighestFuelTier", true,
                "When a generator's fuel chamber is empty, pick the highest available fuel tier (true) or the lowest/cheapest (false). A generator that already holds fuel keeps that item.");
            SupplyRadius = Config.Bind(
                "General", "SupplyRadius", 0f,
                "Max straight-line distance from a generator to an eligible station. 0 = planetwide.");
            NearestStationFirst = Config.Bind(
                "General", "NearestStationFirst", true,
                "Pull from the closest eligible station first (true) instead of station build order (false).");
            RefillIntervalTicks = Config.Bind(
                "General", "RefillIntervalTicks", 60,
                "Game ticks between refill scans. ~60 = 1s.");

            RequireStationSupplyFlag = Config.Bind(
                "Advanced", "RequireStationSupplyFlag", false,
                "If true, only pull from station slots set to Supply.");
            VerboseScan = Config.Bind(
                "Advanced", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");
            ThermalFuelPriority = Config.Bind(
                "Advanced", "ThermalFuelPriority", "",
                "Comma-separated item names exactly as shown in-game (e.g. \"Graphite, Coal, Wood\" - your game's current language), tried in order for Thermal Power Plants only. Falls back to the highest available tier when empty or when none of these have stock.");
            ExcludeProliferatorFuel = Config.Bind(
                "Advanced", "ExcludeProliferatorFuel", true,
                "If true, never burn Proliferator Mk.I/II/III as Thermal Power Plant fuel, whether via ThermalFuelPriority or the fallback search.");
            SkipInserterFedGenerators = Config.Bind(
                "Advanced", "SkipInserterFedGenerators", true,
                "If true, never auto-refill a generator that already has a sorter/inserter delivering fuel to it - only top up generators with no inserter connection at all.");

            PlanetwideGeneratorSupplyLog.Init(Logger, DebugLog);
            PlanetwideGeneratorSupplyLog.Info("[config] Enabled=" + Enabled.Value
                + " SupplyThermal=" + SupplyThermal.Value
                + " SupplyFusion=" + SupplyFusion.Value
                + " SupplyArtificialStar=" + SupplyArtificialStar.Value
                + " SupplyRadius=" + SupplyRadius.Value
                + " RefillIntervalTicks=" + RefillIntervalTicks.Value
                + " PreferHighestFuelTier=" + PreferHighestFuelTier.Value
                + " NearestStationFirst=" + NearestStationFirst.Value
                + " RequireStationSupplyFlag=" + RequireStationSupplyFlag.Value
                + " VerboseScan=" + VerboseScan.Value
                + " ThermalFuelPriority=" + ThermalFuelPriority.Value
                + " ExcludeProliferatorFuel=" + ExcludeProliferatorFuel.Value
                + " SkipInserterFedGenerators=" + SkipInserterFedGenerators.Value);

            harmony = new Harmony(PluginGuid);
            try
            {
                harmony.PatchAll();
                PlanetwideGeneratorSupplyLog.Info("[patch] PatchAll complete.");
            }
            catch (Exception ex)
            {
                PlanetwideGeneratorSupplyLog.Error("[patch] PatchAll failed: " + ex);
            }

            if (DebugLog.Value)
                DumpTargetMethodSignatures();

            PlanetwideGeneratorSupplyLog.Info(PluginName + " " + PluginVersion + " loaded.");
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
            PlanetwideGeneratorSupplyLog.Info(PluginName + " unloaded.");
        }

        private static void DumpTargetMethodSignatures()
        {
            string[][] methods =
            {
                new[] { "PowerSystem", "GameTick" },
            };
            foreach (var t in methods)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PlanetwideGeneratorSupplyLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    var method = AccessTools.Method(type, t[1], new[] { typeof(long), typeof(bool), typeof(bool), typeof(int) });
                    if (method == null) { PlanetwideGeneratorSupplyLog.Warn("[diag] Method not found: " + t[0] + "." + t[1]); continue; }
                    var ps = method.GetParameters();
                    var sb = new StringBuilder();
                    sb.Append("[diag] ").Append(t[0]).Append('.').Append(t[1]).Append('(');
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(ps[i].ParameterType.Name).Append(' ').Append(ps[i].Name);
                    }
                    sb.Append(')');
                    PlanetwideGeneratorSupplyLog.Info(sb.ToString());
                }
                catch (Exception ex)
                {
                    PlanetwideGeneratorSupplyLog.Error("[diag] Failed to inspect " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }

            string[][] fields =
            {
                new[] { "PowerSystem", "genPool" },
                new[] { "PowerSystem", "genCursor" },
                new[] { "PowerSystem", "factory" },
                new[] { "PlanetFactory", "transport" },
                new[] { "PlanetTransport", "stationPool" },
            };
            foreach (var t in fields)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PlanetwideGeneratorSupplyLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    var field = AccessTools.Field(type, t[1]);
                    if (field == null) { PlanetwideGeneratorSupplyLog.Warn("[diag] Field not found: " + t[0] + "." + t[1]); continue; }
                    PlanetwideGeneratorSupplyLog.Info("[diag] field " + t[0] + "." + t[1] + " : " + field.FieldType.Name);
                }
                catch (Exception ex)
                {
                    PlanetwideGeneratorSupplyLog.Error("[diag] Failed to inspect field " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }
        }
    }
}
