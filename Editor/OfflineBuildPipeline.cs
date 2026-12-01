using System;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace OfflineBuildSupport
{
    /// <summary>
    /// Android build hooks.
    /// <list type="number">
    /// <item>Before the build: decide online/offline. Online, refresh the package mirror and copy the Gradle
    /// cache into the Maven mirror. Offline, restore the registry cache, copy the Gradle cache into the
    /// Maven mirror and fail early when the mirror is empty.</item>
    /// <item>After Unity generates the Gradle project: add the offline block to settings.gradle (offline) or
    /// make sure it is absent (online).</item>
    /// <item>After a successful online build: copy the new Gradle cache files into the Maven mirror.</item>
    /// </list>
    /// </summary>
    public sealed class OfflineBuildPipeline : IPreprocessBuildWithReport, IPostGenerateGradleAndroidProject, IPostprocessBuildWithReport
    {
        private static bool? _offlineBuild;
        private static string _mavenMirror;

        /// <summary>True while an offline Android build runs.</summary>
        public static bool IsOfflineBuild => _offlineBuild == true;

        // Late, so that other post-generate callbacks see the project before the block is added.
        public int callbackOrder => 10000;

        public void OnPreprocessBuild(BuildReport report)
        {
            _offlineBuild = null;
            if (report.summary.platform != BuildTarget.Android)
                return;

            OfflineBuildSnapshot settings = OfflineBuildSettings.instance.Snapshot();
            if (!settings.Enabled)
                return;

            bool online = NetworkProbe.IsOnline(settings.NetworkMode, settings.ProbeHosts);
            _offlineBuild = !online;
            _mavenMirror = settings.MavenMirror;

            if (online)
            {
                OfflineBuildLog.Info("Online Android build: Gradle runs normally; the mirrors are refreshed.");
                if (settings.RefreshBeforeBuild)
                    OfflineBuildLog.Info("Package mirror: " + PackageMirror.Refresh(settings));
                SyncMaven(settings.MavenMirror);
                return;
            }

            PackageMirror.SyncRegistryCache(settings.PackageMirror);
            SyncMaven(settings.MavenMirror);
            if (!MavenMirror.HasContent(settings.MavenMirror))
            {
                _offlineBuild = null;
                throw new BuildFailedException(
                    $"Offline Build Support: offline, and the local Maven mirror is empty ({settings.MavenMirror}). " +
                    "Build once with internet access first, or copy a mirror from another machine.");
            }

            OfflineBuildLog.Info($"Offline Android build: Gradle resolves from the local Maven mirror {settings.MavenMirror}.");
        }

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            if (_offlineBuild == null)
                return;

            // path is the unityLibrary module; settings.gradle is in its parent folder.
            string settingsGradle = Path.Combine(Directory.GetParent(path).FullName, "settings.gradle");
            if (!GradleOfflineScript.ApplyToFile(settingsGradle, _offlineBuild.Value, _mavenMirror))
                OfflineBuildLog.Warning($"settings.gradle not found next to {path}; the Gradle project was not changed.");
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            bool online = _offlineBuild == false;
            string mirror = _mavenMirror;
            _offlineBuild = null;
            if (!online || report.summary.platform != BuildTarget.Android)
                return;

            if (Application.isBatchMode)
                SyncMaven(mirror);
            else
                Task.Run(() => SyncMaven(mirror));
        }

        internal static void SyncMaven(string mirror)
        {
            try
            {
                int copied = MavenMirror.SyncFromGradleCache(OfflineBuildEnvironment.GradleModuleCache, mirror);
                if (copied > 0)
                    OfflineBuildLog.Info($"Maven mirror: {copied} new or changed files copied from the Gradle cache to {mirror}");
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Maven mirror refresh failed: {exception.Message}");
            }
        }
    }
}
