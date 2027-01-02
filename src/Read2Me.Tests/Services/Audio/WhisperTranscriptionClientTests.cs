using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.AppData.Entities;
using Read2Me.Services.Audio.Transcription;
using Read2Me.Tests.Fakes;
using Xunit;

namespace Read2Me.Tests.Services.Audio
{
    public class WhisperTranscriptionClientTests
    {
        private readonly FakeHttpClientFactory _httpFactory;
        private readonly FakeAiServiceReporter _reporter = new();
        private readonly WhisperTranscriptionClient _sut;

        public WhisperTranscriptionClientTests()
        {
            _httpFactory = new FakeHttpClientFactory();
            _sut = new WhisperTranscriptionClient(_httpFactory, NullLogger<WhisperTranscriptionClient>.Instance, _reporter);
        }

        [Fact]
        public async Task ManagedServiceFailure_ReportsAndThrowsServiceUnavailable()
        {
            _reporter.Managed = true; // base URL resolves to a docker service
            _httpFactory.Response = new HttpResponseMessage(HttpStatusCode.InternalServerError);
            var config = new TranscriptionServiceConfig { SettingsJson = "{\"BaseUrl\":\"http://localhost:9000\"}" };

            await Assert.ThrowsAsync<Read2Me.Services.Health.AiServiceUnavailableException>(
                () => _sut.TranscribeAsync(config, new MemoryStream([1]), "a.wav"));

            var (baseUrl, _) = Assert.Single(_reporter.Failures);
            Assert.Equal("http://localhost:9000", baseUrl);
        }

        [Fact]
        public async Task RemoteServiceFailure_StaysSilent_PropagatesOriginal()
        {
            _reporter.Managed = false; // remote endpoint — registry miss
            _httpFactory.Response = new HttpResponseMessage(HttpStatusCode.InternalServerError);
            var config = new TranscriptionServiceConfig { SettingsJson = "{\"BaseUrl\":\"https://remote.example.com\"}" };

            await Assert.ThrowsAsync<HttpRequestException>(
                () => _sut.TranscribeAsync(config, new MemoryStream([1]), "a.wav"));
        }

        [Fact]
        public async Task Transcribe_PostsWhisperCppContract_ReturnsTrimmedJsonTranscript()
        {
            _httpFactory.Response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{ "text": "  Transcribed text  " }""")
            };

            var config = new TranscriptionServiceConfig { SettingsJson = "{\"BaseUrl\":\"http://test\"}" };
            var audio = new MemoryStream([1, 2, 3]);
            var result = await _sut.TranscribeAsync(config, audio, "test.wav");

            Assert.Equal("Transcribed text", result);
            Assert.NotNull(_httpFactory.LastRequest);
            Assert.Equal(HttpMethod.Post, _httpFactory.LastRequest.Method);
            Assert.EndsWith("/inference", _httpFactory.LastRequest.RequestUri?.ToString() ?? "");
            
            Assert.IsType<MultipartFormDataContent>(_httpFactory.LastRequest.Content);
            var strContent = _httpFactory.LastRequestContent ?? "";
            AssertWhisperCppControls(strContent, "test.wav");
        }

        private class FakeHttpClientFactory : IHttpClientFactory
        {
            public HttpResponseMessage? Response { get; set; }
            public HttpRequestMessage? LastRequest { get; private set; }
            public string? LastRequestContent { get; private set; }
            public HttpClient CreateClient(string name) => new HttpClient(new FakeHttpMessageHandler(this));

            private class FakeHttpMessageHandler(FakeHttpClientFactory factory) : HttpMessageHandler
            {
                protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                {
                    factory.LastRequest = request;
                    if (request.Content != null)
                    {
                        factory.LastRequestContent = await request.Content.ReadAsStringAsync(cancellationToken);
                    }
                    return factory.Response!;
                }
            }
        }

        private static void AssertWhisperCppControls(string content, string fileName)
        {
            Assert.Contains("name=file", content);
            Assert.Contains(fileName, content);
            Assert.Contains("name=response_format", content);
            Assert.Contains("verbose_json", content);
            Assert.Contains("name=language", content);
            Assert.Contains("en", content);
            // Word timing split the transcript into one-word segments; nothing reads it.
            Assert.DoesNotContain("token_timestamps", content);
            Assert.DoesNotContain("max_len", content);
            Assert.DoesNotContain("split_on_word", content);
        }
    }
}
