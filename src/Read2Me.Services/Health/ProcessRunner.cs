using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Read2Me.Services.Health;

/// <summary>
/// Real <see cref="IProcessRunner"/> over <see cref="ChildProcess"/>. Captures stdout and stderr
/// interleaved into a single string; a timeout kills the process tree and throws.
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    public async Task<(int ExitCode, string Output)> RunAsync(
        string fileName, string arguments, TimeSpan timeout, CancellationToken ct)
    {
        var output = new StringBuilder();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);

        try
        {
            var exitCode = await ChildProcess.RunLinesAsync(
                ChildProcess.StartInfo(fileName, arguments),
                line => output.AppendLine(line.Content),
                timeoutCts.Token);
            return (exitCode, output.ToString().TrimEnd());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException(
                $"Process '{fileName} {arguments}' did not exit within {timeout.TotalSeconds:0}s.");
        }
    }
}
