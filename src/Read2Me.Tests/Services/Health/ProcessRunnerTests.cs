using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Read2Me.Services.Health;
using Read2Me.Tests.Services.Audio;
using Xunit;

namespace Read2Me.Tests.Services.Health;

/// <summary>
/// The real <see cref="ProcessRunner"/>, run against the real ffmpeg (<see cref="TestFfmpeg.Require"/>):
/// ffmpeg writes to both streams, exits non-zero on demand, and runs forever on a generated source.
/// </summary>
public class ProcessRunnerTests
{
    // An endless generated tone, decoded to nowhere: runs until killed.
    private const string Endless = "-hide_banner -f lavfi -i sine -f null -";

    [Fact]
    public async Task Output_holds_stdout_and_stderr_together()
    {
        var ffmpeg = TestFfmpeg.Require();

        // framemd5 writes its hash lines to stdout; ffmpeg reports the input on stderr.
        var (exitCode, output) = await new ProcessRunner().RunAsync(
            ffmpeg, "-hide_banner -f lavfi -i sine=duration=0.1 -f framemd5 -",
            TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(0, exitCode);
        Assert.Contains("#format: frame checksums", output); // stdout
        Assert.Contains("Input #0, lavfi", output); // stderr
        Assert.Equal(output.TrimEnd(), output);
    }

    [Fact]
    public async Task A_failing_process_returns_its_exit_code_and_its_error_text()
    {
        var ffmpeg = TestFfmpeg.Require();
        var missing = $"no-such-input-{Guid.NewGuid():N}.wav";

        var (exitCode, output) = await new ProcessRunner().RunAsync(
            ffmpeg, $"-hide_banner -i {missing}", TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.NotEqual(0, exitCode);
        Assert.Contains(missing, output);
    }

    [Fact]
    public async Task A_process_past_its_timeout_is_stopped_and_reported_as_a_timeout()
    {
        var ffmpeg = TestFfmpeg.Require();
        var clock = Stopwatch.StartNew();

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => new ProcessRunner().RunAsync(
            ffmpeg, Endless, TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken));

        Assert.Contains("did not exit within 1s", ex.Message);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task Caller_cancellation_stops_the_process_and_propagates()
    {
        var ffmpeg = TestFfmpeg.Require();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(1));
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(
            ffmpeg, Endless, TimeSpan.FromMinutes(5), cts.Token));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_missing_executable_throws()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => new ProcessRunner().RunAsync(
            TestFfmpeg.BogusPath(), "-version", TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
    }
}
