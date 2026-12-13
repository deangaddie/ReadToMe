using System.Diagnostics;
using Read2Me.Services;
using Xunit;

namespace Read2Me.Tests.Services;

/// <summary>
/// Every child the host starts goes through <see cref="ChildProcess.StartInfo(string, IEnumerable{string})"/>,
/// which asks the OS to end the child when the host ends, however it ends. Read2Me.ChildProcessParent
/// stands in for the host: it starts a child through that start info, then the test kills the parent
/// alone (not its tree) and the child must go with it.
/// </summary>
public class ChildProcessKillOnParentExitTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task A_child_ends_when_its_parent_is_killed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() || OperatingSystem.IsLinux(),
            "KillOnParentExit is supported on Windows and Linux only");
        var ct = TestContext.Current.CancellationToken;

        // Started by hand, not through ChildProcess: the parent is the process the test kills, so it
        // must not itself be tied to the test's lifetime.
        using var parent = Process.Start(new ProcessStartInfo
        {
            FileName = Path.Combine(AppContext.BaseDirectory,
                OperatingSystem.IsWindows() ? "Read2Me.ChildProcessParent.exe" : "Read2Me.ChildProcessParent"),
            ArgumentList = { "parent" },
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        Process? child = null;
        try
        {
            var line = await parent.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(Patience, ct);
            child = Process.GetProcessById(int.Parse(line!));
            // The thread that started the child has exited by now; the child must not have gone with it.
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            Assert.False(child.HasExited, "the child should be running while its parent is");

            parent.Kill(entireProcessTree: false);
            await parent.WaitForExitAsync(ct).WaitAsync(Patience, ct);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Patience);
            try
            {
                await child.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Assert.Fail($"the child was still running {Patience.TotalSeconds}s after its parent was killed");
            }
        }
        finally
        {
            // Never leave either behind, whatever the outcome.
            Kill(parent);
            if (child is not null)
            {
                Kill(child);
                child.Dispose();
            }
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill();
        }
        catch (InvalidOperationException)
        {
            // Exited between the check and the kill.
        }
    }
}
