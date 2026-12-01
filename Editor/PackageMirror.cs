using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace OfflineBuildSupport
{
    /// <summary>
    /// Local mirror of the Unity Package Manager packages of a project:
    /// <list type="bullet">
    /// <item>git/&lt;host&gt;/&lt;path&gt;: a bare mirror of every git package in Packages/manifest.json and
    /// Packages/packages-lock.json, plus the extra packages of the settings. Every commit pinned by the lock
    /// file gets a refs/offline-build-locked/&lt;hash&gt; ref; refreshes never prune, so a locked commit stays
    /// available after the upstream rewrites or deletes its branch.</item>
    /// <item>registry-cache: a copy of Unity's global registry cache (npm metadata and package tarballs).</item>
    /// </list>
    /// </summary>
    public static class PackageMirror
    {
        private const int GitTimeoutMilliseconds = 30 * 60 * 1000;
        private const string LockedRefPrefix = "refs/offline-build-locked/";
        private static readonly object Gate = new object();

        public sealed class RefreshReport
        {
            public int Refreshed;
            public int Failed;
            public int UnreachableHosts;
            public int RegistryFilesCopied;
            public readonly List<string> MissingLockedCommits = new List<string>();

            public override string ToString() =>
                $"{Refreshed} git mirrors refreshed, {Failed} failed, {UnreachableHosts} hosts unreachable, " +
                $"{RegistryFilesCopied} registry cache files copied, {MissingLockedCommits.Count} locked commits missing";
        }

        /// <summary>
        /// Refreshes the git mirrors whose host is reachable, pins locked commits and copies the registry
        /// cache in both directions (towards Unity's cache only files it lacks). Never throws.
        /// </summary>
        public static RefreshReport Refresh(OfflineBuildSnapshot settings)
        {
            lock (Gate)
            {
                var report = new RefreshReport();
                string gitRoot = Path.Combine(settings.PackageMirror, "git");
                try
                {
                    FileSync.DeletePartialDirectories(gitRoot);
                    Dictionary<string, HashSet<string>> lockedCommits = CollectLockedCommits(settings.ProjectRoot);
                    var reachable = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

                    foreach (string repository in CollectRepositories(settings.ProjectRoot, settings.ExtraPackages))
                    {
                        string host = new Uri(repository).Host;
                        if (!reachable.TryGetValue(host, out bool online))
                            reachable[host] = online = NetworkProbe.IsHostReachable(settings.NetworkMode, host);

                        if (online)
                        {
                            if (UpdateGitMirror(settings.PackageMirror, repository))
                                report.Refreshed++;
                            else
                                report.Failed++;
                        }

                        if (lockedCommits.TryGetValue(repository, out HashSet<string> commits))
                            PinLockedCommits(settings.PackageMirror, repository, commits, report);
                    }

                    report.UnreachableHosts = reachable.Count(pair => !pair.Value);
                }
                catch (Exception exception)
                {
                    OfflineBuildLog.Warning($"Package mirror refresh failed: {exception.Message}");
                    report.Failed++;
                }

                report.RegistryFilesCopied = SyncRegistryCache(settings.PackageMirror);
                return report;
            }
        }

        /// <summary>Copies new registry cache files between Unity's global cache and the mirror.</summary>
        public static int SyncRegistryCache(string packageMirror)
        {
            int copied = 0;
            try
            {
                foreach (string folder in new[] { "npm", "packages" })
                {
                    string unityFolder = Path.Combine(OfflineBuildEnvironment.UnityGlobalCache, folder);
                    string mirrorFolder = Path.Combine(packageMirror, "registry-cache", folder);
                    copied += FileSync.CopyNewFiles(unityFolder, mirrorFolder, overwriteChanged: true);
                    copied += FileSync.CopyNewFiles(mirrorFolder, unityFolder, overwriteChanged: false);
                }
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Registry cache copy failed: {exception.Message}");
            }

            return copied;
        }

        /// <summary>Repository URL of a UPM git dependency, without "git+", "?path=" and "#revision"; null for other sources.</summary>
        public static string RepositoryUrl(string dependency)
        {
            if (string.IsNullOrWhiteSpace(dependency))
                return null;

            dependency = dependency.Trim();
            bool explicitGit = dependency.StartsWith("git+", StringComparison.OrdinalIgnoreCase);
            string url = explicitGit ? dependency.Substring(4) : dependency;
            int cut = url.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
                url = url.Substring(0, cut);

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri))
                return null;
            if (uri.Scheme != "https" && uri.Scheme != "http" && uri.Scheme != "ssh" && uri.Scheme != "git")
                return null;
            if (!explicitGit && !uri.AbsolutePath.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                return null;

            return url;
        }

        /// <summary>Folder of the bare mirror of a repository URL: &lt;mirror&gt;/git/&lt;host&gt;/&lt;path&gt;.</summary>
        public static string MirrorDirectory(string packageMirror, string repository)
        {
            var uri = new Uri(repository);
            string[] segments = uri.AbsolutePath.Trim('/').Split('/');
            return Path.Combine(Path.Combine(packageMirror, "git", uri.Host), Path.Combine(segments));
        }

        /// <summary>The dependency served from the local mirror (git+file URL), or null when that mirror does not exist.</summary>
        public static string OfflineUrl(string packageMirror, string dependency)
        {
            string repository = RepositoryUrl(dependency);
            if (repository == null)
                return null;

            string directory = MirrorDirectory(packageMirror, repository);
            if (!IsBareRepository(directory))
                return null;

            string remainder = dependency.Trim();
            if (remainder.StartsWith("git+", StringComparison.OrdinalIgnoreCase))
                remainder = remainder.Substring(4);
            string suffix = remainder.Substring(repository.Length);
            string path = directory.Replace('\\', '/');
            return "git+file://" + (path.StartsWith("/", StringComparison.Ordinal) ? path : "/" + path) + suffix;
        }

        /// <summary>True for a git+file URL that points into this package mirror.</summary>
        public static bool IsMirrorUrl(string packageMirror, string dependency)
        {
            if (string.IsNullOrEmpty(dependency) || !dependency.StartsWith("git+file:", StringComparison.OrdinalIgnoreCase))
                return false;
            string root = Path.Combine(packageMirror, "git").Replace('\\', '/').TrimEnd('/') + "/";
            return dependency.Replace('\\', '/').IndexOf(root, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The original remote dependency of a mirror URL (read from the mirror's origin), or null.</summary>
        public static string RemoteUrl(string packageMirror, string mirrorDependency)
        {
            if (!IsMirrorUrl(packageMirror, mirrorDependency))
                return null;

            string url = mirrorDependency.Substring("git+file://".Length);
            int cut = url.IndexOfAny(new[] { '?', '#' });
            string suffix = cut >= 0 ? url.Substring(cut) : string.Empty;
            string directory = cut >= 0 ? url.Substring(0, cut) : url;
            if (directory.Length > 2 && directory[0] == '/' && directory[2] == ':')
                directory = directory.Substring(1);

            ProcessRunner.Result origin = ProcessRunner.Run("git", $"--git-dir \"{directory}\" config --get remote.origin.url", 30000);
            string remote = origin.Succeeded ? origin.Output.Trim() : null;
            if (string.IsNullOrEmpty(remote))
                return null;

            bool needsPrefix = !remote.EndsWith(".git", StringComparison.OrdinalIgnoreCase);
            return (needsPrefix ? "git+" : string.Empty) + remote + suffix;
        }

        /// <summary>The value of a dependency in Packages/manifest.json, or null.</summary>
        public static string ManifestDependency(string projectRoot, string packageName)
        {
            JObject manifest = ReadJson(Path.Combine(projectRoot, "Packages", "manifest.json"));
            return manifest?["dependencies"]?[packageName]?.ToString();
        }

        /// <summary>Package name -> dependency value for every manifest dependency served from the mirror.</summary>
        public static Dictionary<string, string> MirrorDependencies(string projectRoot, string packageMirror)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            JObject manifest = ReadJson(Path.Combine(projectRoot, "Packages", "manifest.json"));
            if (manifest?["dependencies"] is JObject dependencies)
            {
                foreach (JProperty property in dependencies.Properties())
                {
                    string value = property.Value.ToString();
                    if (IsMirrorUrl(packageMirror, value))
                        result[property.Name] = value;
                }
            }

            return result;
        }

        internal static List<string> CollectRepositories(string projectRoot, IEnumerable<string> extraDependencies)
        {
            var dependencies = new List<string>(extraDependencies ?? Enumerable.Empty<string>());

            JObject manifest = ReadJson(Path.Combine(projectRoot, "Packages", "manifest.json"));
            if (manifest?["dependencies"] is JObject manifestDependencies)
                dependencies.AddRange(manifestDependencies.Properties().Select(property => property.Value.ToString()));

            JObject lockFile = ReadJson(Path.Combine(projectRoot, "Packages", "packages-lock.json"));
            if (lockFile?["dependencies"] is JObject lockedDependencies)
            {
                dependencies.AddRange(lockedDependencies.Properties()
                    .Select(property => property.Value as JObject)
                    .Where(entry => entry?["source"]?.ToString() == "git")
                    .Select(entry => entry["version"]?.ToString()));
            }

            return dependencies.Select(RepositoryUrl).Where(url => url != null)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        internal static Dictionary<string, HashSet<string>> CollectLockedCommits(string projectRoot)
        {
            var commits = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            JObject lockFile = ReadJson(Path.Combine(projectRoot, "Packages", "packages-lock.json"));
            if (!(lockFile?["dependencies"] is JObject lockedDependencies))
                return commits;

            foreach (JObject entry in lockedDependencies.Properties().Select(property => property.Value as JObject))
            {
                string repository = entry?["source"]?.ToString() == "git" ? RepositoryUrl(entry["version"]?.ToString()) : null;
                string hash = entry?["hash"]?.ToString();
                if (repository == null || string.IsNullOrEmpty(hash))
                    continue;

                if (!commits.TryGetValue(repository, out HashSet<string> set))
                    commits[repository] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(hash);
            }

            return commits;
        }

        internal static bool IsBareRepository(string directory) =>
            File.Exists(Path.Combine(directory, "HEAD")) && Directory.Exists(Path.Combine(directory, "objects"));

        private static bool UpdateGitMirror(string packageMirror, string repository)
        {
            string directory = MirrorDirectory(packageMirror, repository);
            if (IsBareRepository(directory))
                return Git($"--git-dir \"{directory}\" remote update", repository);

            string partial = directory + FileSync.PartialSuffix + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(Path.GetDirectoryName(directory));
            if (!Git($"clone --mirror --quiet \"{repository}\" \"{partial}\"", repository))
            {
                TryDelete(partial);
                return false;
            }

            TryDelete(directory);
            Directory.Move(partial, directory);
            return true;
        }

        private static void PinLockedCommits(string packageMirror, string repository, IEnumerable<string> commits, RefreshReport report)
        {
            string directory = MirrorDirectory(packageMirror, repository);
            if (!IsBareRepository(directory))
                return;

            foreach (string commit in commits)
            {
                if (ProcessRunner.Run("git", $"--git-dir \"{directory}\" cat-file -e {commit}^{{commit}}", 60000).Succeeded)
                {
                    Git($"--git-dir \"{directory}\" update-ref {LockedRefPrefix}{commit} {commit}", repository);
                }
                else
                {
                    report.MissingLockedCommits.Add($"{repository}#{commit}");
                    OfflineBuildLog.Warning($"The locked commit {commit} of {repository} is in neither the mirror nor the upstream " +
                                            "repository, so that package cannot be downloaded again. Update its lock entry.");
                }
            }
        }

        private static bool Git(string arguments, string repository)
        {
            try
            {
                ProcessRunner.Result result = ProcessRunner.Run("git", arguments, GitTimeoutMilliseconds);
                if (result.Succeeded)
                    return true;

                OfflineBuildLog.Warning(result.TimedOut
                    ? $"git timed out for {repository}"
                    : $"git failed for {repository} (exit {result.ExitCode}): {result.Error.Trim()} {result.Output.Trim()}");
                return false;
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Cannot run git for {repository}: {exception.Message}");
                return false;
            }
        }

        private static void TryDelete(string directory)
        {
            try
            {
                FileSync.DeleteDirectory(directory);
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Cannot delete {directory}: {exception.Message}");
            }
        }

        private static JObject ReadJson(string path)
        {
            try
            {
                return File.Exists(path) ? JObject.Parse(File.ReadAllText(path)) : null;
            }
            catch (Exception exception)
            {
                OfflineBuildLog.Warning($"Cannot read {path}: {exception.Message}");
                return null;
            }
        }
    }
}
