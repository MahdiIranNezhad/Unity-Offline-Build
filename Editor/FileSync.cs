using System;
using System.IO;
using System.Linq;

namespace OfflineBuildSupport
{
    /// <summary>File helpers that never leave a half-written file under its final name.</summary>
    internal static class FileSync
    {
        internal const string PartialSuffix = ".offline-build-part";

        internal static bool IsPartial(string path) => Path.GetFileName(path).Contains(PartialSuffix);

        /// <summary>Copies source to target through a temporary file, then renames it.</summary>
        internal static void CopyAtomic(string source, string target)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string partial = target + PartialSuffix + Guid.NewGuid().ToString("N");
            File.Copy(source, partial, true);
            if (File.Exists(target))
                File.Delete(target);
            File.Move(partial, target);
        }

        /// <summary>
        /// Copies every file of source that target lacks. With overwriteChanged, a target file whose
        /// size differs is replaced too. Lock files and partial copies are skipped. Never deletes.
        /// </summary>
        internal static int CopyNewFiles(string source, string target, bool overwriteChanged)
        {
            if (!Directory.Exists(source))
                return 0;

            int copied = 0;
            string sourceRoot = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            foreach (string file in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || IsPartial(file))
                    continue;

                string destination = Path.Combine(target, file.Substring(sourceRoot.Length + 1));
                if (File.Exists(destination) &&
                    (!overwriteChanged || new FileInfo(destination).Length == new FileInfo(file).Length))
                    continue;

                CopyAtomic(file, destination);
                copied++;
            }

            return copied;
        }

        /// <summary>Deletes a folder, including read-only files (git writes pack files read-only).</summary>
        internal static void DeleteDirectory(string directory)
        {
            if (!Directory.Exists(directory))
                return;

            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(directory, true);
        }

        /// <summary>Deletes leftovers of interrupted copies or clones below root.</summary>
        internal static void DeletePartialDirectories(string root)
        {
            if (!Directory.Exists(root))
                return;

            foreach (string directory in Directory.EnumerateDirectories(root, "*" + PartialSuffix + "*", SearchOption.AllDirectories).ToList())
            {
                try
                {
                    DeleteDirectory(directory);
                }
                catch (Exception exception)
                {
                    OfflineBuildLog.Warning($"Cannot delete {directory}: {exception.Message}");
                }
            }
        }
    }
}
