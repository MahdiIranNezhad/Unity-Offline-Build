using System;
using System.IO;
using NUnit.Framework;

namespace OfflineBuildSupport.Tests
{
    public sealed class PackageMirrorTests
    {
        [TestCase("https://github.com/owner/repo.git", "https://github.com/owner/repo.git")]
        [TestCase("https://github.com/owner/repo.git?path=/Package#v1.2.0", "https://github.com/owner/repo.git")]
        [TestCase("git+https://example.com/owner/repo#main", "https://example.com/owner/repo")]
        [TestCase("ssh://git@example.com/owner/repo.git", "ssh://git@example.com/owner/repo.git")]
        public void RepositoryUrlStripsPathAndRevision(string dependency, string expected)
        {
            Assert.AreEqual(expected, PackageMirror.RepositoryUrl(dependency));
        }

        [TestCase("1.2.3")]
        [TestCase("file:../LocalPackage")]
        [TestCase("https://example.com/package.tgz")]
        [TestCase("")]
        [TestCase(null)]
        public void RepositoryUrlIgnoresNonGitSources(string dependency)
        {
            Assert.IsNull(PackageMirror.RepositoryUrl(dependency));
        }

        [Test]
        public void MirrorDirectoryFollowsHostAndPath()
        {
            string mirror = Path.Combine(Path.GetTempPath(), "mirror");
            string expected = Path.Combine(mirror, "git", "github.com", "owner", "repo.git");
            Assert.AreEqual(expected, PackageMirror.MirrorDirectory(mirror, "https://github.com/owner/repo.git"));
        }

        [Test]
        public void OfflineUrlKeepsPathAndRevisionAndRoundTrips()
        {
            using (var temp = new TempFolder())
            {
                string repository = PackageMirror.MirrorDirectory(temp.Path, "https://github.com/owner/repo.git");
                Directory.CreateDirectory(Path.Combine(repository, "objects"));
                File.WriteAllText(Path.Combine(repository, "HEAD"), "ref: refs/heads/main\n");

                string offline = PackageMirror.OfflineUrl(temp.Path, "https://github.com/owner/repo.git?path=/Package#v1");
                StringAssert.StartsWith("git+file:///", offline);
                StringAssert.EndsWith("/git/github.com/owner/repo.git?path=/Package#v1", offline);
                Assert.IsTrue(PackageMirror.IsMirrorUrl(temp.Path, offline));
                Assert.IsFalse(PackageMirror.IsMirrorUrl(temp.Path, "https://github.com/owner/repo.git"));
            }
        }

        [Test]
        public void OfflineUrlIsNullWithoutMirror()
        {
            using (var temp = new TempFolder())
                Assert.IsNull(PackageMirror.OfflineUrl(temp.Path, "https://github.com/owner/missing.git"));
        }

        [Test]
        public void CollectsManifestLockAndExtraRepositoriesOnce()
        {
            using (var temp = new TempFolder())
            {
                Directory.CreateDirectory(Path.Combine(temp.Path, "Packages"));
                File.WriteAllText(Path.Combine(temp.Path, "Packages", "manifest.json"),
                    "{\"dependencies\":{\"a\":\"https://example.com/a.git#1.0\",\"b\":\"1.0.0\",\"c\":\"file:../c\"}}");
                File.WriteAllText(Path.Combine(temp.Path, "Packages", "packages-lock.json"),
                    "{\"dependencies\":{\"a\":{\"version\":\"https://example.com/a.git#1.0\",\"source\":\"git\",\"hash\":\"abc\"}," +
                    "\"d\":{\"version\":\"https://example.com/d.git\",\"source\":\"git\",\"hash\":\"def\"}}}");

                var repositories = PackageMirror.CollectRepositories(temp.Path, new[] { "https://example.com/e.git" });
                CollectionAssert.AreEquivalent(
                    new[] { "https://example.com/a.git", "https://example.com/d.git", "https://example.com/e.git" },
                    repositories);

                var locked = PackageMirror.CollectLockedCommits(temp.Path);
                CollectionAssert.AreEquivalent(new[] { "abc" }, locked["https://example.com/a.git"]);
                CollectionAssert.AreEquivalent(new[] { "def" }, locked["https://example.com/d.git"]);
            }
        }
    }

    public sealed class MavenMirrorTests
    {
        [Test]
        public void SyncCreatesMavenLayoutMetadataAndModuleAliases()
        {
            using (var temp = new TempFolder())
            {
                string cache = Path.Combine(temp.Path, "files-2.1");
                string version = Path.Combine(cache, "com.example.lib", "lib-android", "1.0");
                Write(Path.Combine(version, "hash1", "lib-android-1.0.pom"), "<project/>");
                Write(Path.Combine(version, "hash2", "lib-release.aar"), "aar-bytes");
                Write(Path.Combine(version, "hash3", "lib-android-1.0.module"),
                    "{\"variants\":[{\"name\":\"releaseRuntimeElements\",\"files\":[{\"name\":\"lib-release.aar\",\"url\":\"lib-android-1.0.aar\"}]}]}");
                Write(Path.Combine(cache, "com.example.lib", "lib-android", "2.0", "hash4", "lib-android-2.0.pom"), "<project/>");

                string mirror = Path.Combine(temp.Path, "maven");
                int copied = MavenMirror.SyncFromGradleCache(cache, mirror);

                string module = Path.Combine(mirror, "com", "example", "lib", "lib-android");
                Assert.AreEqual(5, copied);
                Assert.IsTrue(File.Exists(Path.Combine(module, "1.0", "lib-android-1.0.pom")));
                Assert.IsTrue(File.Exists(Path.Combine(module, "1.0", "lib-release.aar")));
                Assert.AreEqual("aar-bytes", File.ReadAllText(Path.Combine(module, "1.0", "lib-android-1.0.aar")));
                string metadata = File.ReadAllText(Path.Combine(module, "maven-metadata.xml"));
                StringAssert.Contains("<groupId>com.example.lib</groupId>", metadata);
                StringAssert.Contains("<version>1.0</version>", metadata);
                StringAssert.Contains("<version>2.0</version>", metadata);

                Assert.AreEqual(0, MavenMirror.SyncFromGradleCache(cache, mirror), "A second sync copies nothing.");
                Assert.IsTrue(MavenMirror.HasContent(mirror));
            }
        }

        [Test]
        public void SyncOfMissingCacheCopiesNothing()
        {
            using (var temp = new TempFolder())
            {
                Assert.AreEqual(0, MavenMirror.SyncFromGradleCache(Path.Combine(temp.Path, "none"), Path.Combine(temp.Path, "maven")));
                Assert.IsFalse(MavenMirror.HasContent(Path.Combine(temp.Path, "maven")));
            }
        }

        private static void Write(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
        }
    }

    public sealed class GradleOfflineScriptTests
    {
        private const string Settings = "pluginManagement {\n    repositories {\n        google()\n    }\n}\ninclude ':launcher', ':unityLibrary'\n";

        [Test]
        public void OfflineAppendsOneBlockAndIsIdempotent()
        {
            string mirror = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "maven");
            string once = GradleOfflineScript.Apply(Settings, true, mirror);
            string twice = GradleOfflineScript.Apply(once, true, mirror);

            Assert.AreEqual(once, twice);
            StringAssert.StartsWith(Settings, once);
            StringAssert.Contains("gradle.startParameter.offline = true", once);
            StringAssert.Contains("new File('" + System.IO.Path.GetFullPath(mirror).Replace('\\', '/') + "')", once);
            Assert.AreEqual(1, Count(once, GradleOfflineScript.StartMarker));
        }

        [Test]
        public void OnlineRemovesTheBlock()
        {
            string offline = GradleOfflineScript.Apply(Settings, true, "/tmp/maven");
            Assert.AreEqual(Settings, GradleOfflineScript.Apply(offline, false, "/tmp/maven"));
            Assert.AreEqual(Settings, GradleOfflineScript.Apply(Settings, false, "/tmp/maven"));
        }

        [Test]
        [Platform("Win")]
        public void KeepsWindowsLineEndingsAndUsesForwardSlashes()
        {
            string settings = Settings.Replace("\n", "\r\n");
            string offline = GradleOfflineScript.Apply(settings, true, @"C:\Users\me\maven");
            StringAssert.Contains("new File('C:/Users/me/maven')", offline);
            Assert.IsFalse(offline.Replace("\r\n", string.Empty).Contains("\n"));
        }

        private static int Count(string text, string value)
        {
            int count = 0;
            for (int index = text.IndexOf(value, StringComparison.Ordinal); index >= 0; index = text.IndexOf(value, index + 1, StringComparison.Ordinal))
                count++;
            return count;
        }
    }

    public sealed class NetworkProbeTests
    {
        [Test]
        public void FixedModesDoNotProbe()
        {
            Assert.IsTrue(NetworkProbe.IsOnline(NetworkMode.Online, new string[0]));
            Assert.IsFalse(NetworkProbe.IsOnline(NetworkMode.Offline, new[] { "localhost" }));
        }

        [Test]
        public void AutoWithoutReachableHostIsOffline()
        {
            string proxy = Environment.GetEnvironmentVariable("HTTPS_PROXY");
            string proxyLower = Environment.GetEnvironmentVariable("https_proxy");
            try
            {
                Environment.SetEnvironmentVariable("HTTPS_PROXY", null);
                Environment.SetEnvironmentVariable("https_proxy", null);
                Assert.IsFalse(NetworkProbe.IsOnline(NetworkMode.Auto, new[] { "host.invalid" }));
            }
            finally
            {
                Environment.SetEnvironmentVariable("HTTPS_PROXY", proxy);
                Environment.SetEnvironmentVariable("https_proxy", proxyLower);
            }
        }
    }

    internal sealed class TempFolder : IDisposable
    {
        internal readonly string Path;

        internal TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "offline-build-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
                Directory.Delete(Path, true);
        }
    }
}
