using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace OfflineBuildSupport
{
    /// <summary>Runs command-line tools (git) with a timeout and without prompting the user.</summary>
    internal static class ProcessRunner
    {
        internal readonly struct Result
        {
            internal readonly int ExitCode;
            internal readonly string Output;
            internal readonly string Error;
            internal readonly bool TimedOut;

            internal Result(int exitCode, string output, string error, bool timedOut)
            {
                ExitCode = exitCode;
                Output = output;
                Error = error;
                TimedOut = timedOut;
            }

            internal bool Succeeded => !TimedOut && ExitCode == 0;
        }

        internal static Result Run(string fileName, string arguments, int timeoutMilliseconds)
        {
            var startInfo = new ProcessStartInfo(fileName, arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";

            using (Process process = Process.Start(startInfo))
            {
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                Task<string> error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(timeoutMilliseconds))
                {
                    KillTree(process);
                    return new Result(-1, string.Empty, "timed out", true);
                }

                process.WaitForExit();
                return new Result(process.ExitCode, output.Result, error.Result, false);
            }
        }

        // git starts helper processes (git-remote-https, index-pack) that keep pack files open.
        private static void KillTree(Process process)
        {
            try
            {
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                {
                    RunQuietly("taskkill", $"/T /F /PID {process.Id}");
                }
                else
                {
                    RunQuietly("pkill", $"-TERM -P {process.Id}");
                    process.Kill();
                }
            }
            catch (Exception)
            {
                // The process already exited.
            }
        }

        private static void RunQuietly(string fileName, string arguments)
        {
            using (Process process = Process.Start(new ProcessStartInfo(fileName, arguments)
                   {
                       UseShellExecute = false,
                       CreateNoWindow = true
                   }))
            {
                process?.WaitForExit(30000);
            }
        }
    }
}
