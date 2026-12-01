using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace OfflineBuildSupport
{
    /// <summary>
    /// Copies Gradle's dependency cache into a Maven repository layout that an offline Gradle build
    /// can read. files-2.1/&lt;group&gt;/&lt;module&gt;/&lt;version&gt;/&lt;hash&gt;/&lt;file&gt; becomes
    /// &lt;group path&gt;/&lt;module&gt;/&lt;version&gt;/&lt;file&gt;, with a maven-metadata.xml per module.
    /// Copying is incremental and never deletes, so the mirror also keeps artifacts that Gradle's
    /// own cache cleanup removes later.
    /// </summary>
    public static class MavenMirror
    {
        private static readonly object Gate = new object();

        /// <summary>Copies new or changed files from the Gradle cache into the mirror. Returns the number of files copied.</summary>
        public static int SyncFromGradleCache(string gradleModuleCache, string mirror)
        {
            lock (Gate)
            {
                if (!Directory.Exists(gradleModuleCache))
                    return 0;

                int copied = 0;
                foreach (string groupDirectory in Directory.EnumerateDirectories(gradleModuleCache))
                {
                    string group = Path.GetFileName(groupDirectory);
                    foreach (string moduleDirectory in Directory.EnumerateDirectories(groupDirectory))
                    {
                        string module = Path.GetFileName(moduleDirectory);
                        string moduleMirror = Path.Combine(mirror, Path.Combine(group.Split('.')), module);
                        bool changed = false;

                        foreach (string versionDirectory in Directory.EnumerateDirectories(moduleDirectory))
                        {
                            string versionMirror = Path.Combine(moduleMirror, Path.GetFileName(versionDirectory));
                            foreach (KeyValuePair<string, string> entry in PublishedFiles(versionDirectory))
                            {
                                string target = Path.Combine(versionMirror, entry.Key);
                                if (File.Exists(target) && new FileInfo(target).Length == new FileInfo(entry.Value).Length)
                                    continue;

                                FileSync.CopyAtomic(entry.Value, target);
                                copied++;
                                changed = true;
                            }
                        }

                        string metadata = Path.Combine(moduleMirror, "maven-metadata.xml");
                        if (Directory.Exists(moduleMirror) && (changed || !File.Exists(metadata)))
                            WriteMetadata(moduleMirror, group, module);
                    }
                }

                return copied;
            }
        }

        /// <summary>True when the mirror contains at least one module.</summary>
        public static bool HasContent(string mirror) =>
            Directory.Exists(mirror) && Directory.EnumerateFileSystemEntries(mirror).Any();

        /// <summary>
        /// File name in the repository -> newest cached file. Gradle caches a file under its Gradle Module
        /// Metadata "name", but a Maven repository serves it under the metadata "url"
        /// (for example x-release.aar is served as x-1.0.aar), so both names are published.
        /// </summary>
        internal static Dictionary<string, string> PublishedFiles(string versionDirectory)
        {
            var newest = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string hashDirectory in Directory.EnumerateDirectories(versionDirectory))
            {
                foreach (string file in Directory.EnumerateFiles(hashDirectory))
                {
                    string name = Path.GetFileName(file);
                    if (!newest.TryGetValue(name, out string existing) ||
                        File.GetLastWriteTimeUtc(file) > File.GetLastWriteTimeUtc(existing))
                        newest[name] = file;
                }
            }

            var published = new Dictionary<string, string>(newest, StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> moduleFile in newest.Where(pair => pair.Key.EndsWith(".module", StringComparison.Ordinal)))
            {
                try
                {
                    JObject metadata = JObject.Parse(File.ReadAllText(moduleFile.Value));
                    foreach (JToken file in metadata["variants"]?.SelectMany(variant => variant["files"] ?? new JArray()) ?? Enumerable.Empty<JToken>())
                    {
                        string name = file["name"]?.ToString();
                        string url = file["url"]?.ToString();
                        if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url) && name != url &&
                            url.IndexOf('/') < 0 && newest.TryGetValue(name, out string source))
                            published[url] = source;
                    }
                }
                catch (Exception exception)
                {
                    OfflineBuildLog.Warning($"Cannot read Gradle module metadata {moduleFile.Value}: {exception.Message}");
                }
            }

            return published;
        }

        internal static void WriteMetadata(string moduleMirror, string group, string module)
        {
            List<string> versions = Directory.EnumerateDirectories(moduleMirror)
                .Select(Path.GetFileName)
                .Where(name => !FileSync.IsPartial(name))
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToList();

            var xml = new StringBuilder();
            xml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
            xml.Append("<metadata>\n");
            xml.Append("  <groupId>").Append(Escape(group)).Append("</groupId>\n");
            xml.Append("  <artifactId>").Append(Escape(module)).Append("</artifactId>\n");
            xml.Append("  <versioning>\n    <versions>\n");
            foreach (string version in versions)
                xml.Append("      <version>").Append(Escape(version)).Append("</version>\n");
            xml.Append("    </versions>\n");
            xml.Append("    <lastUpdated>").Append(DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)).Append("</lastUpdated>\n");
            xml.Append("  </versioning>\n</metadata>\n");

            string target = Path.Combine(moduleMirror, "maven-metadata.xml");
            string partial = target + FileSync.PartialSuffix + Guid.NewGuid().ToString("N");
            File.WriteAllText(partial, xml.ToString(), new UTF8Encoding(false));
            if (File.Exists(target))
                File.Delete(target);
            File.Move(partial, target);
        }

        private static string Escape(string value) =>
            value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }
}
