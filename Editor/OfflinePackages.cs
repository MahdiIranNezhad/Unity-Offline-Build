using System.Collections.Generic;
using System.Threading;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;

namespace OfflineBuildSupport
{
    /// <summary>
    /// Adds Unity packages in a way that also works offline. Use it instead of
    /// <see cref="Client.Add(string)"/> in build scripts that add git packages during a build.
    /// Online, the package is added from its remote URL exactly as Client.Add would. Offline, it is
    /// added from the local package mirror (a git+file URL), and the next online
    /// <see cref="RestoreRemoteSources"/> (run automatically when the Editor opens online) puts the
    /// remote URL back into Packages/manifest.json.
    /// </summary>
    public static class OfflinePackages
    {
        /// <summary>Adds a package synchronously. Returns true on success.</summary>
        public static bool AddPackage(string dependency)
        {
            OfflineBuildSnapshot settings = OfflineBuildSettings.instance.Snapshot();
            string source = ResolveSource(settings, dependency, out string error);
            if (source == null)
            {
                OfflineBuildLog.Error(error);
                return false;
            }

            return Wait(Client.Add(source), $"add {source}");
        }

        /// <summary>
        /// The source to add for a dependency: the dependency itself when online or when it is not a git
        /// package, the mirror URL when offline. Returns null with an error when offline and the package
        /// is not mirrored.
        /// </summary>
        public static string ResolveSource(OfflineBuildSnapshot settings, string dependency, out string error)
        {
            error = null;
            string repository = PackageMirror.RepositoryUrl(dependency);
            if (!settings.Enabled || repository == null)
                return dependency;

            string host = new System.Uri(repository).Host;
            if (NetworkProbe.IsHostReachable(settings.NetworkMode, host))
                return dependency;

            string offlineUrl = PackageMirror.OfflineUrl(settings.PackageMirror, dependency);
            if (offlineUrl == null)
            {
                error = $"Offline, and {repository} is not in the local package mirror ({settings.PackageMirror}). " +
                        "Open the project once with internet access, or add the URL to the extra packages in " +
                        "Project Settings > Offline Build Support.";
                return null;
            }

            OfflineBuildLog.Info($"Offline: adding {repository} from the local package mirror.");
            return offlineUrl;
        }

        /// <summary>
        /// Replaces every manifest dependency that an offline build added from the mirror with its remote
        /// URL, when the remote host is reachable. Returns the number of packages restored.
        /// </summary>
        public static int RestoreRemoteSources()
        {
            OfflineBuildSnapshot settings = OfflineBuildSettings.instance.Snapshot();
            if (!settings.Enabled)
                return 0;

            int restored = 0;
            foreach (KeyValuePair<string, string> dependency in PackageMirror.MirrorDependencies(settings.ProjectRoot, settings.PackageMirror))
            {
                string remote = PackageMirror.RemoteUrl(settings.PackageMirror, dependency.Value);
                string repository = PackageMirror.RepositoryUrl(remote);
                if (repository == null || !NetworkProbe.IsHostReachable(settings.NetworkMode, new System.Uri(repository).Host))
                    continue;

                if (Wait(Client.Add(remote), $"restore {dependency.Key} from {remote}"))
                    restored++;
            }

            return restored;
        }

        private static bool Wait(Request request, string action)
        {
            while (!request.IsCompleted)
                Thread.Sleep(200);

            if (request.Status == StatusCode.Success)
                return true;

            OfflineBuildLog.Error($"Package Manager could not {action}: {request.Error?.message}");
            return false;
        }
    }
}
