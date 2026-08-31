using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Reflection;
using System.Text;

namespace PlanetwideSupplier
{
    /// <summary>
    /// Auto-refills fuel-burning power generators (and, in a later phase,
    /// combat defense ammo) from the planet's ILS/PLS network, consuming
    /// real station stock. Config-only, no in-game UI. Absorbs
    /// PlanetwideGeneratorSupply's functionality under a namespaced
    /// "Generator" config section so a future "Ammo" section can be added
    /// without a config-key collision.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.zicarius.PlanetwideSupplier";
        public const string PluginName = "PlanetwideSupplier";
        public const string PluginVersion = "1.0.0";

        // GUIDs of the two single-purpose predecessor mods this mod's
        // functionality overlaps with. Both stay independently published -
        // a player could plausibly have either installed alongside this
        // mod, which would double-service the same generators/turrets
        // (wasteful, not unsafe - see Start()).
        private const string GeneratorSupplyGuid = "com.zicarius.PlanetwideGeneratorSupply";
        private const string AmmoSupplyGuid = "com.zicarius.PlanetwideAmmoSupply";

        internal static ConfigEntry<bool> GeneratorEnabled;
        internal static ConfigEntry<bool> GeneratorSupplyThermal;
        internal static ConfigEntry<bool> GeneratorSupplyFusion;
        internal static ConfigEntry<bool> GeneratorSupplyArtificialStar;
        internal static ConfigEntry<bool> GeneratorPreferHighestFuelTier;
        internal static ConfigEntry<float> GeneratorSupplyRadius;
        internal static ConfigEntry<bool> GeneratorNearestStationFirst;
        internal static ConfigEntry<int> GeneratorRefillIntervalTicks;
        internal static ConfigEntry<bool> GeneratorRequireStationSupplyFlag;
        internal static ConfigEntry<bool> GeneratorVerboseScan;
        internal static ConfigEntry<string> GeneratorThermalFuelPriority;
        internal static ConfigEntry<bool> GeneratorExcludeProliferatorFuel;
        internal static ConfigEntry<bool> GeneratorSkipInserterFedGenerators;
        internal static ConfigEntry<bool> GeneratorSupplyGravitonLens;
        internal static ConfigEntry<bool> GeneratorSkipBeltFedGravitonLens;

        internal static ConfigEntry<bool> AmmoEnabled;
        internal static ConfigEntry<bool> AmmoSupplyTurrets;
        internal static ConfigEntry<bool> AmmoSupplyBattleBases;
        internal static ConfigEntry<bool> AmmoPreferHighestAmmoTier;
        internal static ConfigEntry<float> AmmoSupplyRadius;
        internal static ConfigEntry<bool> AmmoNearestStationFirst;
        internal static ConfigEntry<int> AmmoRefillIntervalTicks;
        internal static ConfigEntry<bool> AmmoRequireStationSupplyFlag;
        internal static ConfigEntry<string> AmmoFighterItemFilter;
        internal static ConfigEntry<bool> AmmoVerboseScan;

        internal static ConfigEntry<bool> ProductionEnabled;
        internal static ConfigEntry<float> ProductionSupplyRadius;
        internal static ConfigEntry<bool> ProductionNearestStationFirst;
        internal static ConfigEntry<int> ProductionRefillIntervalTicks;
        internal static ConfigEntry<bool> ProductionRequireStationSupplyFlag;
        internal static ConfigEntry<bool> ProductionSkipInserterFedBuildings;
        internal static ConfigEntry<bool> ProductionVerboseScan;

        internal static ConfigEntry<bool> LaunchEnabled;
        internal static ConfigEntry<bool> LaunchSupplyEjectors;
        internal static ConfigEntry<bool> LaunchSupplySilos;
        internal static ConfigEntry<float> LaunchSupplyRadius;
        internal static ConfigEntry<bool> LaunchNearestStationFirst;
        internal static ConfigEntry<int> LaunchRefillIntervalTicks;
        internal static ConfigEntry<bool> LaunchRequireStationSupplyFlag;
        internal static ConfigEntry<bool> LaunchSkipInserterFedBuildings;
        internal static ConfigEntry<bool> LaunchVerboseScan;

        internal static ConfigEntry<bool> DebugLog;

        private Harmony harmony;

        private void Awake()
        {
            DebugLog = Config.Bind(
                "Diagnostics", "DebugLog", false,
                "Enable verbose diagnostic logging to the BepInEx console.");

            GeneratorEnabled = Config.Bind(
                "Generator", "Enabled", true,
                "Master switch for generator fuel supply. If false this module is fully inert.");
            GeneratorSupplyThermal = Config.Bind(
                "Generator", "SupplyThermal", true,
                "Auto-refill thermal power plants (chemical fuels).");
            GeneratorSupplyFusion = Config.Bind(
                "Generator", "SupplyFusion", true,
                "Auto-refill mini fusion power plants (deuterium fuel rods).");
            GeneratorSupplyArtificialStar = Config.Bind(
                "Generator", "SupplyArtificialStar", true,
                "Auto-refill artificial stars (antimatter fuel rods).");
            GeneratorPreferHighestFuelTier = Config.Bind(
                "Generator", "PreferHighestFuelTier", true,
                "When a generator's fuel chamber is empty, pick the highest available fuel tier (true) or the lowest/cheapest (false). A generator that already holds fuel keeps that item.");
            GeneratorSupplyRadius = Config.Bind(
                "Generator", "SupplyRadius", 0f,
                "Max straight-line distance from a generator to an eligible station. 0 = planetwide.");
            GeneratorNearestStationFirst = Config.Bind(
                "Generator", "NearestStationFirst", true,
                "Pull from the closest eligible station first (true) instead of station build order (false).");
            GeneratorRefillIntervalTicks = Config.Bind(
                "Generator", "RefillIntervalTicks", 60,
                "Game ticks between refill scans. ~60 = 1s.");

            GeneratorRequireStationSupplyFlag = Config.Bind(
                "Generator", "RequireStationSupplyFlag", false,
                "If true, only pull from station slots set to Supply.");
            GeneratorVerboseScan = Config.Bind(
                "Generator", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");
            GeneratorThermalFuelPriority = Config.Bind(
                "Generator", "ThermalFuelPriority", "",
                "Comma-separated item names exactly as shown in-game (e.g. \"Graphite, Coal, Wood\" - your game's current language), tried in order for Thermal Power Plants only. Falls back to the highest available tier when empty or when none of these have stock.");
            GeneratorExcludeProliferatorFuel = Config.Bind(
                "Generator", "ExcludeProliferatorFuel", true,
                "If true, never burn Proliferator Mk.I/II/III as Thermal Power Plant fuel, whether via ThermalFuelPriority or the fallback search.");
            GeneratorSkipInserterFedGenerators = Config.Bind(
                "Generator", "SkipInserterFedGenerators", true,
                "If true, never auto-refill a generator that already has a sorter/inserter delivering fuel to it - only top up generators with no inserter connection at all.");
            GeneratorSupplyGravitonLens = Config.Bind(
                "Generator", "SupplyGravitonLens", true,
                "Auto-refill Ray Receivers' Graviton Lens catalyst slot from the planet's logistics network. Vanilla only ever fills this via a belt physically connected to the receiver's own port - this setting adds a station-sourced alternative.");
            GeneratorSkipBeltFedGravitonLens = Config.Bind(
                "Generator", "SkipBeltFedGravitonLens", true,
                "If true, never auto-refill a Ray Receiver that already has a belt physically connected to its catalyst input port - only top up receivers with no belt connection there at all.");

            AmmoEnabled = Config.Bind(
                "Ammo", "Enabled", true,
                "Master switch for defense ammo supply. If false this module is fully inert (vanilla belt supply unchanged).");
            AmmoSupplyTurrets = Config.Bind(
                "Ammo", "SupplyTurrets", true,
                "Auto-refill turret ammo from the planet's logistics stations.");
            AmmoSupplyBattleBases = Config.Bind(
                "Ammo", "SupplyBattleBases", true,
                "Auto-refill battle-base ammo and fighters from the planet's logistics stations.");
            AmmoPreferHighestAmmoTier = Config.Bind(
                "Ammo", "PreferHighestAmmoTier", true,
                "When auto-filling an EMPTY turret, pick the highest available ammo tier (true) or the lowest/cheapest (false). A turret that already holds an ammo item keeps that item's tier - this only chooses the first fill.");
            AmmoSupplyRadius = Config.Bind(
                "Ammo", "SupplyRadius", 0f,
                "Max straight-line distance (metres) from a structure to an eligible station. 0 = planetwide (recommended). A standard planet is ~200m radius (~400m across).");
            AmmoNearestStationFirst = Config.Bind(
                "Ammo", "NearestStationFirst", true,
                "Pull from the closest eligible station first (true) instead of station build order (false). Pairs naturally with SupplyRadius.");
            AmmoRefillIntervalTicks = Config.Bind(
                "Ammo", "RefillIntervalTicks", 60,
                "Game ticks between refill scans (throttle). ~60 = 1s. Higher = cheaper, lower = more responsive.");
            AmmoRequireStationSupplyFlag = Config.Bind(
                "Ammo", "RequireStationSupplyFlag", false,
                "If true, only pull from station slots set to 'Supply' (never 'Demand'/'Storage'). False = pull from any slot holding the ammo.");
            AmmoFighterItemFilter = Config.Bind(
                "Ammo", "FighterItemFilter", "",
                "Optional: restrict which fighter/ammo items battle bases pull (empty = everything the base already accepts).");
            AmmoVerboseScan = Config.Bind(
                "Ammo", "VerboseScan", false,
                "Debug aid (needs DebugLog on): log a periodic scan heartbeat on the active planet (~1 per 5s) showing total/belowCap/refilled/noStock even when nothing moved. Off = only log when ammo actually moves.");

            ProductionEnabled = Config.Bind(
                "Production", "Enabled", true,
                "Master switch for crafting-building supply (smelters, assemblers, chemical plants, refineries, Matrix Labs). If false this module is fully inert.");
            ProductionSupplyRadius = Config.Bind(
                "Production", "SupplyRadius", 0f,
                "Max straight-line distance from a building to an eligible station. 0 = planetwide.");
            ProductionNearestStationFirst = Config.Bind(
                "Production", "NearestStationFirst", true,
                "Pull from the closest eligible station first (true) instead of station build order (false).");
            ProductionRefillIntervalTicks = Config.Bind(
                "Production", "RefillIntervalTicks", 60,
                "Game ticks between refill scans. ~60 = 1s.");
            ProductionRequireStationSupplyFlag = Config.Bind(
                "Production", "RequireStationSupplyFlag", false,
                "If true, only pull from station slots set to Supply.");
            ProductionSkipInserterFedBuildings = Config.Bind(
                "Production", "SkipInserterFedBuildings", true,
                "If true, never auto-refill a building that already has any sorter/inserter delivering to it - only top up buildings with no inserter connection at all. Whole-building, not per-slot: a multi-input building with even one fed slot is left alone entirely.");
            ProductionVerboseScan = Config.Bind(
                "Production", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");

            LaunchEnabled = Config.Bind(
                "Launch", "Enabled", true,
                "Master switch for EM-Rail Ejector / Vertical Launching Silo supply. If false this module is fully inert.");
            LaunchSupplyEjectors = Config.Bind(
                "Launch", "SupplyEjectors", true,
                "Auto-refill EM-Rail Ejectors with whatever item they're already loaded to launch.");
            LaunchSupplySilos = Config.Bind(
                "Launch", "SupplySilos", true,
                "Auto-refill Vertical Launching Silos with whatever item they're already loaded to launch.");
            LaunchSupplyRadius = Config.Bind(
                "Launch", "SupplyRadius", 0f,
                "Max straight-line distance from an ejector/silo to an eligible station. 0 = planetwide.");
            LaunchNearestStationFirst = Config.Bind(
                "Launch", "NearestStationFirst", true,
                "Pull from the closest eligible station first (true) instead of station build order (false).");
            LaunchRefillIntervalTicks = Config.Bind(
                "Launch", "RefillIntervalTicks", 60,
                "Game ticks between refill scans. ~60 = 1s.");
            LaunchRequireStationSupplyFlag = Config.Bind(
                "Launch", "RequireStationSupplyFlag", false,
                "If true, only pull from station slots set to Supply.");
            LaunchSkipInserterFedBuildings = Config.Bind(
                "Launch", "SkipInserterFedBuildings", true,
                "If true, never auto-refill an ejector/silo that already has a sorter/inserter delivering to it - only top up ones with no inserter connection at all.");
            LaunchVerboseScan = Config.Bind(
                "Launch", "VerboseScan", false,
                "Debug aid (needs DebugLog on): periodic scan heartbeat even when nothing moved.");

            PlanetwideSupplierLog.Init(Logger, DebugLog);
            PlanetwideSupplierLog.Info("[config] Generator.Enabled=" + GeneratorEnabled.Value
                + " SupplyThermal=" + GeneratorSupplyThermal.Value
                + " SupplyFusion=" + GeneratorSupplyFusion.Value
                + " SupplyArtificialStar=" + GeneratorSupplyArtificialStar.Value
                + " SupplyRadius=" + GeneratorSupplyRadius.Value
                + " RefillIntervalTicks=" + GeneratorRefillIntervalTicks.Value
                + " PreferHighestFuelTier=" + GeneratorPreferHighestFuelTier.Value
                + " NearestStationFirst=" + GeneratorNearestStationFirst.Value
                + " RequireStationSupplyFlag=" + GeneratorRequireStationSupplyFlag.Value
                + " VerboseScan=" + GeneratorVerboseScan.Value
                + " ThermalFuelPriority=" + GeneratorThermalFuelPriority.Value
                + " ExcludeProliferatorFuel=" + GeneratorExcludeProliferatorFuel.Value
                + " SkipInserterFedGenerators=" + GeneratorSkipInserterFedGenerators.Value
                + " SupplyGravitonLens=" + GeneratorSupplyGravitonLens.Value
                + " SkipBeltFedGravitonLens=" + GeneratorSkipBeltFedGravitonLens.Value);
            PlanetwideSupplierLog.Info("[config] Ammo.Enabled=" + AmmoEnabled.Value
                + " SupplyTurrets=" + AmmoSupplyTurrets.Value
                + " SupplyBattleBases=" + AmmoSupplyBattleBases.Value
                + " SupplyRadius=" + AmmoSupplyRadius.Value
                + " RefillIntervalTicks=" + AmmoRefillIntervalTicks.Value
                + " RequireStationSupplyFlag=" + AmmoRequireStationSupplyFlag.Value
                + " PreferHighestAmmoTier=" + AmmoPreferHighestAmmoTier.Value
                + " NearestStationFirst=" + AmmoNearestStationFirst.Value
                + " FighterItemFilter=" + AmmoFighterItemFilter.Value
                + " VerboseScan=" + AmmoVerboseScan.Value);
            PlanetwideSupplierLog.Info("[config] Production.Enabled=" + ProductionEnabled.Value
                + " SupplyRadius=" + ProductionSupplyRadius.Value
                + " RefillIntervalTicks=" + ProductionRefillIntervalTicks.Value
                + " RequireStationSupplyFlag=" + ProductionRequireStationSupplyFlag.Value
                + " NearestStationFirst=" + ProductionNearestStationFirst.Value
                + " SkipInserterFedBuildings=" + ProductionSkipInserterFedBuildings.Value
                + " VerboseScan=" + ProductionVerboseScan.Value);
            PlanetwideSupplierLog.Info("[config] Launch.Enabled=" + LaunchEnabled.Value
                + " SupplyEjectors=" + LaunchSupplyEjectors.Value
                + " SupplySilos=" + LaunchSupplySilos.Value
                + " SupplyRadius=" + LaunchSupplyRadius.Value
                + " RefillIntervalTicks=" + LaunchRefillIntervalTicks.Value
                + " RequireStationSupplyFlag=" + LaunchRequireStationSupplyFlag.Value
                + " NearestStationFirst=" + LaunchNearestStationFirst.Value
                + " SkipInserterFedBuildings=" + LaunchSkipInserterFedBuildings.Value
                + " VerboseScan=" + LaunchVerboseScan.Value);

            harmony = new Harmony(PluginGuid);
            try
            {
                harmony.PatchAll();
                PlanetwideSupplierLog.Info("[patch] PatchAll complete.");
            }
            catch (Exception ex)
            {
                PlanetwideSupplierLog.Error("[patch] PatchAll failed: " + ex);
            }

            if (DebugLog.Value)
                DumpTargetMethodSignatures();

            PlanetwideSupplierLog.Info(PluginName + " " + PluginVersion + " loaded.");
        }

        private void Start()
        {
            WarnIfPredecessorModsPresent();
        }

        private void Update()
        {
            ProductionScan.Tick();
            LaunchScan.Tick();
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
            PlanetwideSupplierLog.Info(PluginName + " unloaded.");
        }

        /// <summary>
        /// One-time warning if either single-purpose predecessor mod is
        /// also loaded, since both stay independently published (see the
        /// PlanetwideSupplier plan's Open Question 1/3) - a generator or
        /// turret could be serviced by two mods in the same tick. Not
        /// dangerous (both use the same real-consume drain model), just
        /// wasteful, so this is a Warn, not an Error, and never blocks
        /// this mod's own patches from applying. Checked from Start(),
        /// not Awake(): BepInEx loads plugins alphabetically, so a
        /// later-alphabetical predecessor mod may not be loaded yet at
        /// this mod's own Awake().
        /// </summary>
        private static void WarnIfPredecessorModsPresent()
        {
            try
            {
                if (Chainloader.PluginInfos == null) return;

                bool hasGeneratorSupply = Chainloader.PluginInfos.ContainsKey(GeneratorSupplyGuid);
                bool hasAmmoSupply = Chainloader.PluginInfos.ContainsKey(AmmoSupplyGuid);

                if (hasGeneratorSupply)
                    PlanetwideSupplierLog.Warn("[compat] PlanetwideGeneratorSupply is also installed - its generator fuel supply overlaps with this mod's own. Not harmful, but wasteful; consider running only one.");
                if (hasAmmoSupply)
                    PlanetwideSupplierLog.Warn("[compat] PlanetwideAmmoSupply is also installed - its ammo supply overlaps with this mod's own. Not harmful, but wasteful; consider running only one.");
            }
            catch (Exception ex)
            {
                PlanetwideSupplierLog.Warn("[compat] predecessor-mod detection failed: " + ex.Message);
            }
        }

        private static void DumpTargetMethodSignatures()
        {
            string[][] methods =
            {
                new[] { "PowerSystem", "GameTick" },
                new[] { "DefenseSystem", "GameTick" },
                new[] { "StorageComponent", "AddItem" },
                new[] { "FactorySystem", "GameTickLabResearchMode" },
            };
            foreach (var t in methods)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PlanetwideSupplierLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    MethodInfo method;
                    if (t[0] == "PowerSystem" && t[1] == "GameTick")
                        method = AccessTools.Method(type, t[1], new[] { typeof(long), typeof(bool), typeof(bool), typeof(int) });
                    else if (t[0] == "DefenseSystem" && t[1] == "GameTick")
                        method = AccessTools.Method(type, t[1], new[] { typeof(long), typeof(bool) });
                    else if (t[0] == "FactorySystem" && t[1] == "GameTickLabResearchMode")
                        method = AccessTools.Method(type, t[1], new[] { typeof(long), typeof(bool) });
                    else if (t[0] == "StorageComponent" && t[1] == "AddItem")
                        // StorageComponent.AddItem has 6 overloads sharing that name - an
                        // unqualified lookup throws "Ambiguous match". This is the one
                        // this mod actually calls: AddItem(int, int, int, out int, bool).
                        method = AccessTools.Method(type, t[1], new[] { typeof(int), typeof(int), typeof(int), typeof(int).MakeByRefType(), typeof(bool) });
                    else
                        method = AccessTools.Method(type, t[1]);
                    if (method == null) { PlanetwideSupplierLog.Warn("[diag] Method not found: " + t[0] + "." + t[1]); continue; }
                    var ps = method.GetParameters();
                    var sb = new StringBuilder();
                    sb.Append("[diag] ").Append(t[0]).Append('.').Append(t[1]).Append('(');
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(ps[i].ParameterType.Name).Append(' ').Append(ps[i].Name);
                    }
                    sb.Append(')');
                    PlanetwideSupplierLog.Info(sb.ToString());
                }
                catch (Exception ex)
                {
                    PlanetwideSupplierLog.Error("[diag] Failed to inspect " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }

            string[][] fields =
            {
                new[] { "PowerSystem", "genPool" },
                new[] { "PowerSystem", "genCursor" },
                new[] { "PowerSystem", "factory" },
                new[] { "PlanetFactory", "transport" },
                new[] { "PlanetTransport", "stationPool" },
                new[] { "DefenseSystem", "turrets" },
                new[] { "DefenseSystem", "battleBases" },
                new[] { "BattleBaseComponent", "storage" },
                new[] { "StationComponent", "storage" },
                new[] { "FactorySystem", "assemblerPool" },
                new[] { "FactorySystem", "assemblerCursor" },
                new[] { "FactorySystem", "labPool" },
                new[] { "FactorySystem", "labCursor" },
                new[] { "AssemblerComponent", "served" },
                new[] { "AssemblerComponent", "needs" },
                new[] { "LabComponent", "matrixServed" },
                new[] { "FactorySystem", "ejectorPool" },
                new[] { "FactorySystem", "ejectorCursor" },
                new[] { "FactorySystem", "siloPool" },
                new[] { "FactorySystem", "siloCursor" },
                new[] { "EjectorComponent", "bulletId" },
                new[] { "SiloComponent", "bulletId" },
            };
            foreach (var t in fields)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PlanetwideSupplierLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    var field = AccessTools.Field(type, t[1]);
                    if (field == null) { PlanetwideSupplierLog.Warn("[diag] Field not found: " + t[0] + "." + t[1]); continue; }
                    PlanetwideSupplierLog.Info("[diag] field " + t[0] + "." + t[1] + " : " + field.FieldType.Name);
                }
                catch (Exception ex)
                {
                    PlanetwideSupplierLog.Error("[diag] Failed to inspect field " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }
        }
    }
}
