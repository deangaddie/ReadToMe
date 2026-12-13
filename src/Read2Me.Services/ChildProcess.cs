using System.Diagnostics;
using System.Text;

namespace Read2Me.Services
{
    /// <summary>
    /// How the host starts every child process (ffmpeg, ffprobe, the docker CLI), on the .NET 11
    /// <see cref="Process"/> APIs. Stdout and stderr are redirected and read as UTF-8, stdin is empty
    /// (an ffmpeg never reads keystrokes from the host's console), no window opens, and on Windows and
    /// Linux the OS ends the child when the host ends, crash included (KillOnParentExit). A missing
    /// executable throws <see cref="System.ComponentModel.Win32Exception"/> from either run method.
    /// </summary>
    internal static class ChildProcess
    {
        /// <summary>Start info for <paramref name="fileName"/>, each argument escaped through <see cref="ProcessStartInfo.ArgumentList"/>.</summary>
        public static ProcessStartInfo StartInfo(string fileName, IEnumerable<string> arguments)
        {
            var psi = StartInfo(fileName);
            foreach (var argument in arguments)
                psi.ArgumentList.Add(argument);
            return psi;
        }

        /// <summary>Start info for <paramref name="fileName"/> with a command line already quoted by the caller.</summary>
        public static ProcessStartInfo StartInfo(string fileName, string arguments)
        {
            var psi = StartInfo(fileName);
            psi.Arguments = arguments;
            return psi;
        }

        private static ProcessStartInfo StartInfo(string fileName)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // The OS ends the child when the host ends, crash or hard stop included, so an orphaned
            // ffmpeg can't keep writing to or holding open Workspace files. Windows and Linux only.
            if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux())
                psi.KillOnParentExit = true;
            return psi;
        }

        /// <summary>
        /// Runs to exit and returns stdout, stderr and the exit status. Cancelling <paramref name="ct"/>
        /// kills the process (the runtime kills the process itself, not its tree) and throws
        /// <see cref="OperationCanceledException"/>.
        /// </summary>
        public static async Task<ProcessTextOutput> RunAndCaptureTextAsync(ProcessStartInfo psi, CancellationToken ct)
        {
            using var stdin = File.OpenNullHandle();
            psi.StandardInputHandle = stdin;
            return await Process.RunAndCaptureTextAsync(psi, ct);
        }

        /// <summary>
        /// Runs to exit, handing <paramref name="onLine"/> each stdout and stderr line, interleaved as they
        /// arrive, and returns the exit code. Cancelling <paramref name="ct"/> kills the process tree and
        /// throws <see cref="OperationCanceledException"/>: <see cref="Process.ReadAllLinesAsync"/> stops
        /// reading on cancel but leaves the process running. Anything <paramref name="onLine"/> throws
        /// kills the tree the same way and propagates.
        /// </summary>
        public static async Task<int> RunLinesAsync(
            ProcessStartInfo psi, Action<ProcessOutputLine> onLine, CancellationToken ct)
        {
            using var stdin = File.OpenNullHandle();
            psi.StandardInputHandle = stdin;
            using var process = Process.Start(psi)!;
            try
            {
                await foreach (var line in process.ReadAllLinesAsync(ct))
                    onLine(line);
                await process.WaitForExitAsync(ct);
                return process.ExitCode;
            }
            catch
            {
                TryKillTree(process);
                throw;
            }
        }

        private static void TryKillTree(Process process)
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch
            {
                // Best effort: it may have exited between the check and the kill.
            }
        }
    }
}
