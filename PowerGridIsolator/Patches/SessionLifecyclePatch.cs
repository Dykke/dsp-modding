using System;
using HarmonyLib;

namespace PowerGridIsolator
{
    /// <summary>
    /// GameMain.Begin() - load hook.
    ///
    /// Fires exactly once per session, for BOTH "New Game" and "Load Game",
    /// after `GameData.Import` (if any) has already completed
    /// (`GameMain.cs:451`) - the safe single place to reset stale in-memory
    /// tags from a previous session and load the current save's sidecar via
    /// <see cref="SaveIO"/>. Using this instead of a load-only hook matters:
    /// without a reset here, starting a brand new game after previously
    /// loading a tagged save would leak that save's tags into the new one.
    ///
    /// Keyed by `GameMain.data.gameName` - the same field DSP itself
    /// persists through `GameData.Export`/`Import`, used consistently on
    /// both this load side and <see cref="GameSaveHookPatch"/>'s save side
    /// so the two can never resolve to different sidecar files for the same
    /// save.
    ///
    /// Pattern confirmed against a working published mod already in this
    /// repo's reference corpus
    /// (`cursor-stuff\sample-working-mods\DysonSphereMods-main\src\VesselTrails\VesselTrails.cs`),
    /// not invented from scratch.
    /// </summary>
    [HarmonyPatch(typeof(GameMain), "Begin")]
    internal static class GameBeginHookPatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            try
            {
                GroupStore.Clear();
                string gameName = GameMain.data != null ? GameMain.data.gameName : null;
                SaveIO.TryLoad(gameName);
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("GameMain.Begin postfix threw: " + ex);
            }
        }
    }

    /// <summary>
    /// GameSave.SaveCurrentGame(string) - save hook.
    ///
    /// A Postfix runs after the save file is fully written
    /// (`GameSave.cs:10`). Only persists tags when the save actually
    /// succeeded (`__result`) - a failed write is not the moment to also
    /// overwrite the last-known-good tag sidecar. See
    /// <see cref="GameBeginHookPatch"/> for the matching load side and the
    /// `gameName` key rationale.
    /// </summary>
    [HarmonyPatch(typeof(GameSave), nameof(GameSave.SaveCurrentGame))]
    internal static class GameSaveHookPatch
    {
        [HarmonyPostfix]
        private static void Postfix(bool __result)
        {
            try
            {
                if (!__result) return;
                string gameName = GameMain.data != null ? GameMain.data.gameName : null;
                SaveIO.Save(gameName);
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("GameSave.SaveCurrentGame postfix threw: " + ex);
            }
        }
    }
}
