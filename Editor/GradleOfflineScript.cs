using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace OfflineBuildSupport
{
    /// <summary>
    /// The Groovy block added to the generated settings.gradle of an offline build. It switches Gradle to
    /// offline mode, removes every non-file repository from pluginManagement and
    /// dependencyResolutionManagement, and puts the local Maven mirror first. File repositories of the
    /// project (local m2repository folders, mavenLocal, flatDir) stay. Online builds get no block.
    /// </summary>
    public static class GradleOfflineScript
    {
        public const string StartMarker = "// Offline Build Support Start";
        public const string EndMarker = "// Offline Build Support End";

        // Includes the separator line that Apply writes before the block.
        private static readonly Regex BlockPattern = new Regex(
            @"(?:\r?\n)?" + Regex.Escape(StartMarker) + ".*?" + Regex.Escape(EndMarker) + @"\r?\n?",
            RegexOptions.Singleline | RegexOptions.Compiled);

        public static string Build(string mavenMirror)
        {
            string mirror = Path.GetFullPath(mavenMirror).Replace('\\', '/').Replace("'", "\\'");
            var script = new StringBuilder();
            script.Append(StartMarker).Append('\n');
            script.Append("// Added by Offline Build Support because this build runs without internet access.\n");
            script.Append("def offlineBuildMirror = new File('").Append(mirror).Append("')\n");
            script.Append("gradle.startParameter.offline = true\n");
            script.Append("gradle.startParameter.refreshDependencies = false\n");
            script.Append("[settings.pluginManagement.repositories, settings.dependencyResolutionManagement.repositories].each { RepositoryHandler repositories ->\n");
            script.Append("    repositories.removeAll(repositories.findAll { it instanceof UrlArtifactRepository && it.url?.scheme != 'file' })\n");
            script.Append("    def mirrorRepository = repositories.maven {\n");
            script.Append("        name = 'OfflineBuildMavenMirror'\n");
            script.Append("        url = offlineBuildMirror.toURI()\n");
            script.Append("    }\n");
            script.Append("    repositories.remove(mirrorRepository)\n");
            script.Append("    repositories.addFirst(mirrorRepository)\n");
            script.Append("}\n");
            script.Append("logger.lifecycle(\"Offline Build Support: offline build; resolving from the local Maven mirror ${offlineBuildMirror}\")\n");
            script.Append(EndMarker).Append('\n');
            return script.ToString();
        }

        /// <summary>Returns settings with the block appended (offline) or removed (online). Idempotent.</summary>
        public static string Apply(string settings, bool offline, string mavenMirror)
        {
            string newline = settings.Contains("\r\n") ? "\r\n" : "\n";
            string withoutBlock = BlockPattern.Replace(settings, string.Empty);
            if (!offline)
                return withoutBlock;

            if (withoutBlock.Length > 0 && !withoutBlock.EndsWith("\n", StringComparison.Ordinal))
                withoutBlock += newline;
            return withoutBlock + newline + Build(mavenMirror).Replace("\n", newline);
        }

        public static bool Contains(string settings) => BlockPattern.IsMatch(settings);

        /// <summary>Applies the block to a settings.gradle file. Returns false when the file does not exist.</summary>
        public static bool ApplyToFile(string settingsGradle, bool offline, string mavenMirror)
        {
            if (!File.Exists(settingsGradle))
                return false;

            string current = File.ReadAllText(settingsGradle);
            string updated = Apply(current, offline, mavenMirror);
            if (updated != current)
                File.WriteAllText(settingsGradle, updated, new UTF8Encoding(false));
            return true;
        }
    }
}
