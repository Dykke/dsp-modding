using System;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;

namespace PowerGridIsolator
{
    /// <summary>
    /// PowerGridIsolator - BepInEx entry point.
    ///
    /// Lets a player tag power poles into a numbered isolation group so
    /// tagged poles never auto-merge into a different group's
    /// PowerNetwork - including the main grid - even when physically
    /// within wire/wireless range. Vanilla DSP has exactly one flavour of
    /// power network, merged purely by physical distance; this closes
    /// that gap for a player who wants a dedicated grid (e.g. a coal
    /// power plant + a handful of consumers) that stays powered
    /// independently of whatever happens to the rest of the planet's
    /// grid.
    ///
    /// Phase 1: the merge-time group filter (<see cref="PowerNetworkPatch"/>).
    /// With nothing tagged, every pole is group 0, so the patch alone is a
    /// complete no-op - bit-identical to vanilla.
    ///
    /// Phase 2: the hotkey tagging tool (<see cref="TagTool"/>, a real
    /// <c>BuildTool</c> registered/activated via
    /// <see cref="TagToolInitPatch"/>/<see cref="TagToolActivatePatch"/> -
    /// not per-frame <c>Input</c> polling in <c>Update()</c>, see
    /// <see cref="TagTool"/>'s class doc for why) and cross-save
    /// persistence (<see cref="SaveIO"/>, driven from
    /// <see cref="GameBeginHookPatch"/>/<see cref="GameSaveHookPatch"/>).
    /// See <c>cursor-stuff\plans\PowerGridIsolator-v1.0.0-initial.md</c>
    /// for the full design.
    /// </summary>
    [BepInPlugin(GUID, NAME, VERSION)]
    [BepInProcess("DSPGAME.exe")]
    public sealed class Plugin : BaseUnityPlugin
    {
        // ----- mod identity -------------------------------------------------
        public const string GUID = "com.zicarius.PowerGridIsolator";
        public const string NAME = "PowerGridIsolator";
        public const string VERSION = "1.0.0";

        // ----- shared state ------------------------------------------------
        // 'new' because BaseUnityPlugin.Config is the inherited BepInEx
        // ConfigFile property; our typed wrapper has the same name.
        internal static new PluginConfig Config;
        private static Harmony _harmony;

        // ----- lifecycle ---------------------------------------------------
        private void Awake()
        {
            // 1. Read config. base.Config is the inherited BepInEx ConfigFile;
            //    Config (the field below) is our typed wrapper.
            Config = new PluginConfig(base.Config);

            // 2. Wire the log helper BEFORE any patch can log.
            PowerGridIsolatorLog.Init(Logger, Config.DebugLog);

            PowerGridIsolatorLog.Info("[config] Loaded with config: enableIsolation=" + Config.EnableIsolation.Value
                + ", maxGroups=" + Config.MaxGroups.Value
                + ", toggleTagModeKey=" + Config.ToggleTagModeKey.Value
                + ", debug=" + Config.DebugLog.Value);

            // 3. Apply Harmony patches.
            try
            {
                _harmony = new Harmony(GUID);
                _harmony.PatchAll(typeof(Plugin).Assembly);
                PowerGridIsolatorLog.Info("[patch] Applied Harmony patches: PowerNetworkPatch, GameBeginHookPatch, "
                    + "GameSaveHookPatch, TagToolInitPatch, TagToolActivatePatch, QuickBarButtonPatch.");
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("Harmony PatchAll failed: " + ex);
            }

            // 4. DIAGNOSTIC: log the actual parameter list of the patched
            //    target. Harmony binds patch parameters by type, not name -
            //    a mismatched signature causes a patch to silently no-op
            //    with no error. Gated by DebugLog so it doesn't spam normal
            //    sessions.
            DumpTargetMethodSignatures();
        }

        private static void DumpTargetMethodSignatures()
        {
            string[][] targets = {
                new[] { "PowerSystem", "OnNodeAdded" },
                new[] { "GameMain", "Begin" },
                new[] { "GameSave", "SaveCurrentGame" },
                new[] { "PlayerAction_Build", "Init" },
                new[] { "PlayerAction_Build", "DetermineActive" },
                new[] { "GameMain", "Start" },
            };
            foreach (var t in targets)
            {
                try
                {
                    var type = AccessTools.TypeByName(t[0]);
                    if (type == null) { PowerGridIsolatorLog.Warn("[diag] Type not found: " + t[0]); continue; }
                    var method = AccessTools.Method(type, t[1]);
                    if (method == null) { PowerGridIsolatorLog.Warn("[diag] Method not found: " + t[0] + "." + t[1]); continue; }
                    var ps = method.GetParameters();
                    var sb = new StringBuilder();
                    sb.Append("[diag] ").Append(t[0]).Append(".").Append(t[1]).Append("(");
                    for (int i = 0; i < ps.Length; i++)
                    {
                        if (i > 0) sb.Append(", ");
                        sb.Append(ps[i].ParameterType.Name).Append(" ").Append(ps[i].Name);
                    }
                    sb.Append(")");
                    PowerGridIsolatorLog.Info(sb.ToString());
                }
                catch (Exception ex)
                {
                    PowerGridIsolatorLog.Error("[diag] Failed to inspect " + t[0] + "." + t[1] + ": " + ex.Message);
                }
            }
        }

        private void OnGUI()
        {
            TagWindow.OnGUI();
        }

        private void OnDestroy()
        {
            _harmony?.UnpatchSelf();
            _harmony = null;
        }
    }
}
