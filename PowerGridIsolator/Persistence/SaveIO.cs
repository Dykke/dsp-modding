using System;
using System.IO;
using System.Text;

namespace PowerGridIsolator
{
    /// <summary>
    /// Reads/writes <see cref="GroupStore"/>'s tags to a per-save sidecar
    /// file, keyed by <c>GameMain.data.gameName</c> - the same field DSP
    /// itself round-trips through <c>GameData.Export</c>/<c>Import</c>, so
    /// it stays stable across load/save cycles for a given save.
    ///
    /// Deliberately NOT the vanilla save format: no spare field exists on
    /// any power struct to piggyback a group id on without breaking
    /// <c>Export</c>/<c>Import</c>'s binary layout (see <see cref="GroupStore"/>'s
    /// doc comment). A flat text file next to BepInEx's own config is a much
    /// lower-risk place to keep this mod's own data.
    ///
    /// Format: one line per tag, "planetId,entityId,groupId". No JSON
    /// library is referenced anywhere in this workspace's mods; a
    /// dependency-free text format avoids adding one just for this.
    /// </summary>
    internal static class SaveIO
    {
        private static string SaveDir =>
            Path.Combine(BepInEx.Paths.ConfigPath, "PowerGridIsolator", "saves");

        /// <summary>Loads the sidecar for this save name into <see cref="GroupStore"/>, if one exists. Missing file is a normal, silent no-op (fresh save, or a save never tagged).</summary>
        public static void TryLoad(string gameName)
        {
            try
            {
                string path = PathFor(gameName);
                if (!File.Exists(path))
                {
                    PowerGridIsolatorLog.Info("[save] no sidecar for '" + gameName + "' - starting untagged.");
                    return;
                }

                int loaded = 0;
                foreach (string line in File.ReadAllLines(path))
                {
                    if (string.IsNullOrEmpty(line)) continue;
                    string[] parts = line.Split(',');
                    if (parts.Length != 3) continue;

                    int planetId, entityId, groupId;
                    if (!int.TryParse(parts[0], out planetId)) continue;
                    if (!int.TryParse(parts[1], out entityId)) continue;
                    if (!int.TryParse(parts[2], out groupId)) continue;

                    GroupStore.SetGroup(planetId, entityId, groupId);
                    loaded++;
                }

                PowerGridIsolatorLog.Info("[save] loaded " + loaded + " group tag(s) for '" + gameName + "'.");
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("[save] failed to load tags for '" + gameName + "': " + ex);
            }
        }

        /// <summary>Writes every currently-tagged pole to this save's sidecar. Overwrites the previous file whole (no incremental diffing needed - tag counts are small).</summary>
        public static void Save(string gameName)
        {
            try
            {
                Directory.CreateDirectory(SaveDir);

                var sb = new StringBuilder();
                int written = 0;
                foreach (var tag in GroupStore.ExportAll())
                {
                    sb.Append(tag.planetId).Append(',').Append(tag.entityId).Append(',').Append(tag.groupId).Append('\n');
                    written++;
                }

                File.WriteAllText(PathFor(gameName), sb.ToString());
                PowerGridIsolatorLog.Info("[save] wrote " + written + " group tag(s) for '" + gameName + "'.");
            }
            catch (Exception ex)
            {
                PowerGridIsolatorLog.Error("[save] failed to write tags for '" + gameName + "': " + ex);
            }
        }

        private static string PathFor(string gameName)
        {
            return Path.Combine(SaveDir, Sanitize(gameName) + ".txt");
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name)) return "unnamed";

            char[] invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }
            return sb.ToString();
        }
    }
}
