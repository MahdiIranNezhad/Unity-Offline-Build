using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace OfflineBuildSupport
{
    /// <summary>How the package decides whether a build is online or offline.</summary>
    public enum NetworkMode
    {
        /// <summary>Test a TCP connection to the probe hosts before each build.</summary>
        Auto = 0,

        /// <summary>Always build online (normal Unity behaviour, mirrors are refreshed).</summary>
        Online = 1,

        /// <summary>Always build offline from the local mirrors.</summary>
        Offline = 2
    }

    /// <summary>
    /// Project settings, stored in ProjectSettings/OfflineBuildSettings.asset. Edit them in
    /// Project Settings > Offline Build Support. Environment variables override some of them
    /// (see <see cref="OfflineBuildEnvironment"/>).
    /// </summary>
    [FilePath("ProjectSettings/OfflineBuildSettings.asset", FilePathAttribute.Location.ProjectFolder)]
    public sealed class OfflineBuildSettings : ScriptableSingleton<OfflineBuildSettings>
    {
        [Tooltip("Turns all features of the package on or off for this project.")]
        public bool enabled = true;

        [Tooltip("Auto tests the probe hosts before each Android build.")]
        public NetworkMode networkMode = NetworkMode.Auto;

        [Tooltip("Hosts tested on port 443 in Auto mode. The build is online when any of them is reachable.")]
        public List<string> probeHosts = new List<string> { "dl.google.com" };

        [Tooltip("Folder of the local Maven mirror. Empty uses <user home>/.unity-offline-build/maven.")]
        public string mavenMirrorPath = string.Empty;

        [Tooltip("Folder of the local Unity package mirror. Empty uses <user home>/.unity-offline-build/upm.")]
        public string packageMirrorPath = string.Empty;

        [Tooltip("Refresh the package mirror once per Editor session in the background.")]
        public bool refreshOnEditorLoad = true;

        [Tooltip("Refresh the package mirror before each online Android build.")]
        public bool refreshBeforeBuild = true;

        [Tooltip("Git package URLs that are not in Packages/manifest.json but are added during builds " +
                 "(for example with OfflinePackages.AddPackage). They are mirrored too.")]
        public List<string> extraPackages = new List<string>();

        public void SaveSettings()
        {
            Save(true);
        }

        /// <summary>Thread-safe copy of the current values; read it on the main thread.</summary>
        public OfflineBuildSnapshot Snapshot()
        {
            return new OfflineBuildSnapshot(this);
        }
    }

    /// <summary>Immutable copy of <see cref="OfflineBuildSettings"/> that background threads can use.</summary>
    public sealed class OfflineBuildSnapshot
    {
        public readonly bool Enabled;
        public readonly NetworkMode NetworkMode;
        public readonly IReadOnlyList<string> ProbeHosts;
        public readonly string MavenMirror;
        public readonly string PackageMirror;
        public readonly bool RefreshOnEditorLoad;
        public readonly bool RefreshBeforeBuild;
        public readonly IReadOnlyList<string> ExtraPackages;
        public readonly string ProjectRoot;

        internal OfflineBuildSnapshot(OfflineBuildSettings settings)
        {
            Enabled = settings.enabled;
            NetworkMode = OfflineBuildEnvironment.NetworkModeOverride ?? settings.networkMode;
            ProbeHosts = new List<string>(settings.probeHosts ?? new List<string>()).AsReadOnly();
            MavenMirror = OfflineBuildEnvironment.ResolveMavenMirror(settings.mavenMirrorPath);
            PackageMirror = OfflineBuildEnvironment.ResolvePackageMirror(settings.packageMirrorPath);
            RefreshOnEditorLoad = settings.refreshOnEditorLoad;
            RefreshBeforeBuild = settings.refreshBeforeBuild;
            ExtraPackages = new List<string>(settings.extraPackages ?? new List<string>()).AsReadOnly();
            ProjectRoot = OfflineBuildEnvironment.ProjectRoot;
        }
    }
}
