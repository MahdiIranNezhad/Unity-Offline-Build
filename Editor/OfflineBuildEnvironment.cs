using System;
using System.IO;
using System.Runtime.InteropServices;

namespace OfflineBuildSupport
{
    /// <summary>Folders and environment variables used by the package, for Windows, macOS and Linux.</summary>
    public static class OfflineBuildEnvironment
    {
        /// <summary>auto | online | offline. Overrides the network mode of the project settings.</summary>
        public const string NetworkVariable = "UNITY_OFFLINE_BUILD_NETWORK";

        /// <summary>Folder of the local Maven mirror. Overrides the project settings.</summary>
        public const string MavenMirrorVariable = "UNITY_OFFLINE_BUILD_MAVEN_MIRROR";

        /// <summary>Folder of the local Unity package mirror. Overrides the project settings.</summary>
        public const string PackageMirrorVariable = "UNITY_OFFLINE_BUILD_UPM_MIRROR";

        /// <summary>Unity project folder (the Editor's working directory).</summary>
        public static string ProjectRoot => Directory.GetCurrentDirectory();

        public static string UserHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static string DefaultRoot => Path.Combine(UserHome, ".unity-offline-build");

        public static NetworkMode? NetworkModeOverride
        {
            get
            {
                string value = Environment.GetEnvironmentVariable(NetworkVariable);
                switch (value?.Trim().ToLowerInvariant())
                {
                    case "online": return NetworkMode.Online;
                    case "offline": return NetworkMode.Offline;
                    case "auto": return NetworkMode.Auto;
                    default: return null;
                }
            }
        }

        public static string ResolveMavenMirror(string configured) =>
            ResolveFolder(MavenMirrorVariable, configured, Path.Combine(DefaultRoot, "maven"));

        public static string ResolvePackageMirror(string configured) =>
            ResolveFolder(PackageMirrorVariable, configured, Path.Combine(DefaultRoot, "upm"));

        /// <summary>GRADLE_USER_HOME, or ~/.gradle.</summary>
        public static string GradleUserHome
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("GRADLE_USER_HOME");
                return Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? Path.Combine(UserHome, ".gradle") : configured);
            }
        }

        /// <summary>Gradle's dependency cache: &lt;Gradle user home&gt;/caches/modules-2/files-2.1.</summary>
        public static string GradleModuleCache => Path.Combine(GradleUserHome, "caches", "modules-2", "files-2.1");

        /// <summary>Unity Package Manager global cache (UPM_CACHE_ROOT, or the platform default).</summary>
        public static string UnityGlobalCache
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("UPM_CACHE_ROOT");
                if (!string.IsNullOrWhiteSpace(configured))
                    return Path.GetFullPath(configured);

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Unity", "cache");
                if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                    return Path.Combine(UserHome, "Library", "Unity", "cache");

                string configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
                if (string.IsNullOrWhiteSpace(configHome))
                    configHome = Path.Combine(UserHome, ".config");
                return Path.Combine(configHome, "unity3d", "cache");
            }
        }

        private static string ResolveFolder(string variable, string configured, string fallback)
        {
            string value = Environment.GetEnvironmentVariable(variable);
            if (string.IsNullOrWhiteSpace(value))
                value = configured;
            if (string.IsNullOrWhiteSpace(value))
                value = fallback;

            value = value.Trim();
            if (value.StartsWith("~", StringComparison.Ordinal))
                value = UserHome + value.Substring(1);
            return Path.GetFullPath(value);
        }
    }
}
