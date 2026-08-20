using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using System;

namespace PowerGridIsolator
{
    /// <summary>
    /// BepInEx plugin entry point. Replace `PowerGridIsolator` placeholders with the
    /// mod name (this is done automatically by tools\new-mod.cmd).
    ///
    /// Lifecycle:
    ///   Awake      - read Config, init Harmony, apply patches, log loaded
    ///   Start      - post-init, after all plugins loaded
    ///   Update     - per-frame logic, hotkey polling
    ///   OnDestroy  - cleanup, Harmony.UnpatchSelf
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public sealed class Plugin : BaseUnityPlugin
    {
        // -- Plugin identity -------------------------------------------------
        public const string PluginGuid = "com.zicarius.PowerGridIsolator";
        public const string PluginName = "PowerGridIsolator";
        public const string PluginVersion = "1.0.0";

        // -- Config ----------------------------------------------------------
        // All user-facing settings live in BepInEx config, NOT inside an
        // in-game window. See the standing rules in cursor-stuff/new-chat.md.
        private ConfigEntry<bool> debugLog;
        private ConfigEntry<bool> enableFeature;
        private ConfigEntry<KeyboardShortcut> featureHotkey;

        // -- Harmony ---------------------------------------------------------
        private Harmony harmony;

        private void Awake()
        {
            // Diagnostics: one debug gate, off by default.
            debugLog = Config.Bind(
                "Diagnostics",
                "DebugLog",
                false,
                "Enable verbose diagnostic logging to BepInEx console.");

            // Feature flag example. Replace with real settings.
            enableFeature = Config.Bind(
                "General",
                "EnableFeature",
                true,
                "Master switch for the mod's main feature.");

            featureHotkey = Config.Bind(
                "Hotkeys",
                "FeatureHotkey",
                new KeyboardShortcut(UnityEngine.KeyCode.F9),
                "Hotkey that triggers the mod's main action.");

            // Init logging helper.
            PowerGridIsolatorLog.Init(Logger, debugLog);

            // Patch.
            harmony = new Harmony(PluginGuid);
            try
            {
                harmony.PatchAll();
                PowerGridIsolatorLog.Info("Patches applied.");
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("PatchAll failed: " + ex);
            }

            PowerGridIsolatorLog.Info(PluginName + " " + PluginVersion + " loaded.");
        }

        private void Start()
        {
            // Post-init. Safe to talk to other plugins / game state here.
        }

        private void Update()
        {
            // Per-frame: only do work when the hotkey fires.
            if (featureHotkey.Value.IsDown())
            {
                PowerGridIsolatorLog.Info("Feature hotkey pressed. enableFeature=" + enableFeature.Value);
                // TODO: feature action.
            }
        }

        private void OnDestroy()
        {
            if (harmony != null)
            {
                harmony.UnpatchSelf();
                harmony = null;
            }
            PowerGridIsolatorLog.Info(PluginName + " unloaded.");
        }
    }

    /// <summary>
    /// Single static log helper. All verbose lines go through here and are
    /// gated behind the "Debug log" config flag. Warnings and errors always
    /// print regardless of the gate.
    /// </summary>
    internal static class PowerGridIsolatorLog
    {
        private static ManualLogSource logger;
        private static bool debugEnabled;

        public static void Init(ManualLogSource src, ConfigEntry<bool> debug)
        {
            logger = src;
            debugEnabled = debug.Value;
            // Re-read on every call so toggling the config takes effect immediately.
            debug.SettingChanged += (_, __) => debugEnabled = debug.Value;
        }

        public static void Info(string msg)
        {
            if (debugEnabled && logger != null) logger.LogInfo("[PowerGridIsolator] " + msg);
        }

        public static void Warn(string msg)
        {
            if (logger != null) logger.LogWarning("[PowerGridIsolator] " + msg);
        }

        public static void Error(string msg)
        {
            if (logger != null) logger.LogError("[PowerGridIsolator] " + msg);
        }
    }
}
