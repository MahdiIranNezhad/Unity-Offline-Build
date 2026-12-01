using UnityEngine;

namespace OfflineBuildSupport
{
    /// <summary>Console messages with a common prefix. Safe to call from background threads.</summary>
    internal static class OfflineBuildLog
    {
        private const string Prefix = "[Offline Build Support] ";

        internal static void Info(string message) => Debug.Log(Prefix + message);

        internal static void Warning(string message) => Debug.LogWarning(Prefix + message);

        internal static void Error(string message) => Debug.LogError(Prefix + message);
    }
}
