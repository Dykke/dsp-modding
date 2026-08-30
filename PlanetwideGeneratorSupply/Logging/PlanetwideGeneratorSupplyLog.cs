using BepInEx.Configuration;
using BepInEx.Logging;

namespace PlanetwideGeneratorSupply
{
    /// <summary>
    /// Single static log helper. Verbose lines are gated behind DebugLog;
    /// warnings and errors always print.
    /// </summary>
    internal static class PlanetwideGeneratorSupplyLog
    {
        private const string Tag = "[PlanetwideGeneratorSupply] ";

        private static ManualLogSource logger;
        private static ConfigEntry<bool> debugGate;

        public static void Init(ManualLogSource src, ConfigEntry<bool> debug)
        {
            logger = src;
            debugGate = debug;
        }

        public static bool IsDebugEnabled()
        {
            return debugGate != null && debugGate.Value;
        }

        public static void Info(string msg)
        {
            if (logger != null && IsDebugEnabled()) logger.LogInfo(Tag + msg);
        }

        public static void Warn(string msg)
        {
            if (logger != null) logger.LogWarning(Tag + msg);
        }

        public static void Error(string msg)
        {
            if (logger != null) logger.LogError(Tag + msg);
        }
    }
}
