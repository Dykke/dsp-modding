using BepInEx.Configuration;
using BepInEx.Logging;

namespace PowerGridIsolator
{
    /// <summary>
    /// Single static log helper. All verbose lines go through here and
    /// are gated behind the "Debug log" config flag. Warnings and errors
    /// always print regardless of the gate.
    ///
    /// The gate re-reads the ConfigEntry's .Value on every call, so
    /// toggling the config takes effect immediately without a restart.
    /// </summary>
    internal static class PowerGridIsolatorLog
    {
        private static ManualLogSource logger;
        private static ConfigEntry<bool> debugEntry;

        public static void Init(ManualLogSource src, ConfigEntry<bool> debug)
        {
            logger = src;
            debugEntry = debug;
        }

        /// <summary>Verbose info. Gated by Debug log. Tag with a category in the message.</summary>
        public static void Info(string msg)
        {
            if (debugEntry != null && debugEntry.Value && logger != null)
                logger.LogInfo("[PowerGridIsolator] " + msg);
        }

        /// <summary>Warning. Always prints regardless of the gate.</summary>
        public static void Warn(string msg)
        {
            if (logger != null) logger.LogWarning("[PowerGridIsolator] " + msg);
        }

        /// <summary>Error. Always prints regardless of the gate.</summary>
        public static void Error(string msg)
        {
            if (logger != null) logger.LogError("[PowerGridIsolator] " + msg);
        }

        /// <summary>
        /// Return the current debug state. Useful for short-circuiting
        /// expensive log-string construction in patches.
        /// </summary>
        public static bool IsDebugEnabled()
        {
            return debugEntry != null && debugEntry.Value;
        }
    }
}
