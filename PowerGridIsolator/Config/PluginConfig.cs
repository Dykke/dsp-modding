using BepInEx.Configuration;

namespace PowerGridIsolator
{
    /// <summary>
    /// BepInEx config surface for PowerGridIsolator. All settings live
    /// here as typed ConfigEntry bindings; the entry point reads them
    /// once on Awake and the patches read them live via <c>Plugin.Config</c>.
    ///
    /// Per the workspace standing rule (Rule 1: Settings Placement), no
    /// in-game window is exposed for these toggles. The .cfg file BepInEx
    /// auto-creates at first run is the source of truth.
    ///
    /// Per Rule 2: Diagnostics.DebugLog is always present.
    /// </summary>
    internal sealed class PluginConfig
    {
        // -- General -------------------------------------------------------
        public readonly ConfigEntry<bool> EnableIsolation;
        public readonly ConfigEntry<int> MaxGroups;

        // -- Diagnostics ---------------------------------------------------
        public readonly ConfigEntry<bool> DebugLog;

        public PluginConfig(ConfigFile config)
        {
            EnableIsolation = config.Bind(
                "General",
                "EnableIsolation",
                true,
                "Master switch for the power-grid isolation filter. " +
                "When true, poles tagged into different isolation groups never " +
                "merge into the same PowerNetwork, even if physically in range. " +
                "When false, the patch short-circuits and vanilla merge behaviour " +
                "applies regardless of any tags.");

            MaxGroups = config.Bind(
                "General",
                "MaxGroups",
                9,
                "Highest selectable isolation group id (1-9 by default). " +
                "Group 0 is always \"ungrouped / vanilla\" and is not counted " +
                "against this limit.");

            // Rule 2: always present, off by default, gated + detailed.
            DebugLog = config.Bind(
                "Diagnostics",
                "DebugLog",
                false,
                "Enable verbose diagnostic logging. " +
                "Off by default; toggle on for first-run verification. " +
                "Prints category-tagged lines ([config], [patch], [merge]) to the BepInEx console.");
        }
    }
}
