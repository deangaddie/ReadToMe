using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Read2Me.Services.Audio.Assembly
{
    /// <summary>
    /// ffmpeg-based implementation of <see cref="IAudiobookEncoder"/>, run through <see cref="ChildProcess"/>.
    ///
    /// Duration probing uses ffprobe (resolved as a sibling of the ffmpeg exe, or "ffprobe" on
    /// PATH when ffmpegPath is null/blank, by <see cref="FfmpegProber.ResolveFfprobe"/>).
    /// <c>IFfmpegProber</c> only runs <c>-version</c> and returns no durations.
    ///
    /// Silence files are cached per distinct ms in a <see cref="ConcurrentDictionary{TKey, TValue}"/> for the
    /// lifetime of one encoder instance (≈ one assembly run).
    /// </summary>
    public sealed class AudiobookEncoder : IAudiobookEncoder
    {
        private readonly ILogger<AudiobookEncoder> _logger;

        // Cache: ms → absolute temp path of the generated silence WAV.
        private readonly ConcurrentDictionary<int, string> _silenceCache = new();

        public AudiobookEncoder(ILogger<AudiobookEncoder> logger) => _logger = logger;

        // ── 1. Duration probe ────────────────────────────────────────────────

        public Task<TimeSpan> GetDurationAsync(string wavPath, string? ffmpegPath, CancellationToken ct = default) =>
            ReadDurationAsync(wavPath, ffmpegPath, ct);

        /// <summary>
        /// <see cref="GetDurationAsync"/> without an encoder: the file's duration as ffprobe reads it.
        /// Throws <see cref="InvalidOperationException"/> when ffprobe is absent, fails or answers no number.
        /// </summary>
        public static async Task<TimeSpan> ReadDurationAsync(string wavPath, string? ffmpegPath, CancellationToken ct = default)
        {
            var ffprobe = FfmpegProber.ResolveFfprobe(ffmpegPath);
            ProcessTextOutput result;

            try
            {
                result = await ChildProcess.RunAndCaptureTextAsync(
                    ChildProcess.StartInfo(ffprobe,
                    [
                        "-v", "error",
                        "-show_entries", "format=duration",
                        "-of", "default=noprint_wrappers=1:nokey=1",
                        wavPath
                    ]),
                    ct);
            }
            catch (Win32Exception)
            {
                throw new InvalidOperationException(
                    "ffmpeg is required to process voice audio (set the path in Audio Processing settings).");
            }

            if (result.ExitStatus.ExitCode != 0)
                throw new InvalidOperationException($"ffprobe failed: {TailStderr(result.StandardError)}");

            var raw = result.StandardOutput.Trim();
            if (double.TryParse(raw,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var secs))
                return TimeSpan.FromSeconds(secs);

            throw new InvalidOperationException(
                $"ffprobe returned unexpected duration output: '{raw}'");
        }

        // ── 2. Silence generation (cached) ───────────────────────────────────

        public async Task<string> GetSilenceAsync(int ms, string? ffmpegPath, CancellationToken ct = default)
        {
            // Fast path: already generated this run.
            if (_silenceCache.TryGetValue(ms, out var cached) && File.Exists(cached))
                return cached;

            var exe = ResolveExe(ffmpegPath);
            var outPath = TempPath("r2m-silence", "wav");
            var seconds = ms / 1000.0;
            ProcessTextOutput result;

            try
            {
                result = await ChildProcess.RunAndCaptureTextAsync(
                    ChildProcess.StartInfo(exe,
                    [
                        "-y",
                        "-f", "lavfi",
                        "-i", $"anullsrc=r=24000:cl=mono",
                        "-t", seconds.ToString("F6", System.Globalization.CultureInfo.InvariantCulture),
                        "-c:a", "pcm_s16le",
                        outPath
                    ]),
                    ct);
            }
            catch (Win32Exception)
            {
                throw new InvalidOperationException(
                    "ffmpeg is required to process voice audio (set the path in Audio Processing settings).");
            }

            if (result.ExitStatus.ExitCode != 0)
            {
                TryDelete(outPath);
                throw new InvalidOperationException(
                    $"ffmpeg silence generation failed: {TailStderr(result.StandardError)}");
            }

            _silenceCache[ms] = outPath;
            return outPath;
        }

        // ── 3. Concat-encode to m4b ──────────────────────────────────────────

        public async Task EncodeAsync(
            string concatListPath,
            string ffmetadataPath,
            string? coverImagePath,
            string outputPath,
            TimeSpan totalDuration,
            IProgress<double>? progress,
            string? ffmpegPath,
            CancellationToken ct = default)
        {
            var exe = ResolveExe(ffmpegPath);
            var args = BuildEncodeArgs(concatListPath, ffmetadataPath, coverImagePath, outputPath);

            var stderr = new StringBuilder();
            int exitCode;

            try
            {
                // ffmpeg reports encode progress on stderr; it writes nothing to stdout here.
                exitCode = await ChildProcess.RunLinesAsync(
                    ChildProcess.StartInfo(exe, args),
                    line =>
                    {
                        if (!line.StandardError)
                            return;
                        stderr.AppendLine(line.Content);
                        if (progress is null)
                            return;
                        var fraction = FfmpegProgressParser.ParseProgress(line.Content, totalDuration);
                        if (fraction.HasValue)
                            progress.Report(fraction.Value);
                    },
                    ct);
            }
            catch (Win32Exception)
            {
                throw new InvalidOperationException(
                    "ffmpeg is required to process voice audio (set the path in Audio Processing settings).");
            }

            if (exitCode != 0)
                throw new InvalidOperationException($"ffmpeg encode failed: {TailStderr(stderr.ToString())}");

            progress?.Report(1.0);
        }

        // ── Arg builder (testability + clarity) ──────────────────────────────

        internal static string[] BuildEncodeArgs(
            string concatListPath,
            string ffmetadataPath,
            string? coverImagePath,
            string outputPath)
        {
            var args = new List<string>
            {
                "-y",
                // Concat demuxer as primary audio input (index 0)
                "-f", "concat", "-safe", "0", "-i", concatListPath,
                // ffmetadata as second input (index 1)
                "-i", ffmetadataPath,
            };

            bool hasCover = !string.IsNullOrEmpty(coverImagePath);
            if (hasCover)
            {
                // Cover image as third input (index 2)
                args.AddRange(new[] { "-i", coverImagePath! });
            }

            // Map audio from concat input
            args.AddRange(new[] { "-map", "0:a" });

            if (hasCover)
            {
                // coverIndex = 2 (0=concat, 1=ffmetadata, 2=cover)
                args.AddRange(new[]
                {
                    "-map", "2:v",
                    "-c:v", "mjpeg",
                    "-disposition:v", "attached_pic",
                });
            }

            args.AddRange(new[]
            {
                // Apply global metadata from the ffmetadata input
                "-map_metadata", "1",
                // Audio encode; -f ipod = m4b/m4a container (needed when output has .tmp extension)
                "-c:a", "aac", "-b:a", "64k", "-ac", "1", "-ar", "24000",
                "-f", "ipod",
                outputPath
            });

            return args.ToArray();
        }

        // ── Path resolution ──────────────────────────────────────────────────

        private static string ResolveExe(string? ffmpegPath) =>
            string.IsNullOrWhiteSpace(ffmpegPath) ? "ffmpeg" : ffmpegPath.Trim();

        // ── Helpers ──────────────────────────────────────────────────────────

        private static string TempPath(string prefix, string ext) =>
            Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}.{ext}");

        private static string TailStderr(string stderr)
        {
            var trimmed = stderr.Trim();
            return trimmed.Length > 500 ? trimmed[^500..] : trimmed;
        }

        private void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch (Exception ex) { _logger.LogDebug(ex, "Failed to delete temp file '{Path}'", path); }
        }
    }
}
