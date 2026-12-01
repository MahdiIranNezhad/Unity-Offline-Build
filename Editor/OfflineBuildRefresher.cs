using System;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace OfflineBuildSupport
{
    /// <summary>
    /// Refreshes the mirrors once per Editor session in the background and offers the menu commands
    /// under Tools > Offline Build Support.
    /// </summary>
    [InitializeOnLoad]
    public static class OfflineBuildRefresher
    {
        private const string SessionKey = "OfflineBuildSupport.Refreshed";
        private const string Menu = "Tools/Offline Build Support/";

        // Set by the background refresh; the main thread acts on it in EditorApplication.update.
        private static volatile bool _restorePending;

        static OfflineBuildRefresher()
        {
            EditorApplication.update += OnEditorUpdate;
            if (SessionState.GetBool(SessionKey, false))
                return;
            SessionState.SetBool(SessionKey, true);

            // Wait until the settings asset can be loaded.
            EditorApplication.delayCall += StartBackgroundRefresh;
        }

        private static void StartBackgroundRefresh()
        {
            OfflineBuildSnapshot settings = OfflineBuildSettings.instance.Snapshot();
            if (!settings.Enabled || !settings.RefreshOnEditorLoad || Application.isBatchMode)
                return;

            Task.Run(() =>
            {
                RefreshAll(settings);
                if (PackageMirror.MirrorDependencies(settings.ProjectRoot, settings.PackageMirror).Count > 0)
                    _restorePending = true;
            });
        }

        private static void OnEditorUpdate()
        {
            if (!_restorePending || EditorApplication.isCompiling || EditorApplication.isUpdating)
                return;

            _restorePending = false;
            RestoreRemoteSourcesIfOnline();
        }

        private static void RestoreRemoteSourcesIfOnline()
        {
            int restored = OfflinePackages.RestoreRemoteSources();
            if (restored > 0)
                OfflineBuildLog.Info($"{restored} packages added offline from the mirror now use their remote URLs again.");
        }

        /// <summary>Refreshes both mirrors synchronously. Usable with -batchmode -executeMethod.</summary>
        [MenuItem(Menu + "Refresh Mirrors")]
        public static void RefreshNow()
        {
            RefreshAll(OfflineBuildSettings.instance.Snapshot());
        }

        [MenuItem(Menu + "Restore Remote Package URLs")]
        public static void RestoreRemoteSourcesNow()
        {
            RestoreRemoteSourcesIfOnline();
        }

        [MenuItem(Menu + "Open Mirror Folder")]
        public static void OpenMirrorFolder()
        {
            string root = System.IO.Path.GetDirectoryName(OfflineBuildSettings.instance.Snapshot().MavenMirror);
            System.IO.Directory.CreateDirectory(root);
            EditorUtility.RevealInFinder(root);
        }

        [MenuItem(Menu + "Settings")]
        public static void OpenSettings()
        {
            SettingsService.OpenProjectSettings(OfflineBuildSettingsProvider.SettingsPath);
        }

        internal static void RefreshAll(OfflineBuildSnapshot settings)
        {
            try
            {
                OfflineBuildLog.Info("Package mirror: " + PackageMirror.Refresh(settings));
                OfflineBuildPipeline.SyncMaven(settings.MavenMirror);
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Mirror refresh failed: {exception.Message}");
            }
        }
    }
}
