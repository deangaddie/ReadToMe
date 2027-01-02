using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Read2Me.AppData.Entities;
using Read2Me.Services.Audio.Transcription.Settings;
using Read2Me.Services.Health;

namespace Read2Me.Services.Audio.Transcription
{
    /// <summary>
    /// Transcription client for <see cref="TranscriptionServiceType.LocalWhisper"/>,
    /// targeting the pinned Whisper.CPP server. POSTs audio to
    /// <c>/inference</c> using the Whisper.CPP verbose-JSON multipart contract.
    /// Reads its base URL from the config's <see cref="LocalWhisperSettings"/> blob.
    /// </summary>
    public sealed class WhisperTranscriptionClient(
        IHttpClientFactory httpClientFactory,
        ILogger<WhisperTranscriptionClient> logger,
        IAiServiceReporter reporter) : ITranscriptionClient
    {
        public async Task<string> TranscribeAsync(
            TranscriptionServiceConfig config,
            Stream audio,
            string fileName,
            CancellationToken ct = default)
        {
            using var doc = await PostInferenceAsync(config, audio, fileName, ct);
            return GetTranscript(doc.RootElement).Trim();
        }

        private async Task<JsonDocument> PostInferenceAsync(
            TranscriptionServiceConfig config,
            Stream audio,
            string fileName,
            CancellationToken ct)
        {
            var settings = JsonSerializer.Deserialize<LocalWhisperSettings>(config.SettingsJson)
                ?? new LocalWhisperSettings();

            logger.LogDebug("Sending {File} to Whisper at {Url}", fileName, settings.BaseUrl);

            var http = httpClientFactory.CreateClient();
            var sw = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                using var content = new MultipartFormDataContent();
                var fileContent = new StreamContent(audio);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue(GetMimeType(fileName));
                content.Add(fileContent, "file", fileName);
                content.Add(new StringContent("verbose_json"), "response_format");
                content.Add(new StringContent("en"), "language");

                var url = settings.BaseUrl.TrimEnd('/') + "/inference";
                var response = await http.PostAsync(url, content, ct);
                response.EnsureSuccessStatusCode();

                var body = await response.Content.ReadAsStringAsync(ct);
                sw.Stop();
                logger.LogDebug("Whisper responded for {File} in {Ms} ms ({Chars} chars)",
                    fileName, sw.ElapsedMilliseconds, body.Length);
                reporter.ReportSuccess(settings.BaseUrl);
                return JsonDocument.Parse(body);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (reporter.ReportFailure(settings.BaseUrl, ex))
                    throw new AiServiceUnavailableException(settings.BaseUrl, ex);
                throw;
            }
        }

        private static string GetTranscript(JsonElement root) =>
            root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
                ? text.GetString() ?? string.Empty
                : string.Empty;

        private static string GetMimeType(string fileName) =>
            System.IO.Path.GetExtension(fileName).ToLowerInvariant() switch
            {
                ".wav" => "audio/wav",
                ".aac" => "audio/aac",
                ".mp3" => "audio/mpeg",
                _ => "application/octet-stream",
            };
    }
}
