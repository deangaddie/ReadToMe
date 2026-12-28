using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Read2Me.AppData.Entities;
using Read2Me.Core.Models;
using Read2Me.Data.Entities;
using Read2Me.Services;
using Read2Me.Services.Characters;
using Read2Me.Services.Characters.ChapterPass;
using Read2Me.Services.Llm;
using Read2Me.Tests.Fakes;
using Read2Me.Tests.Infrastructure;
using Xunit;

namespace Read2Me.Tests.Services.Characters.Cues
{
    /// <summary>
    /// The requests ordinary lines are asked with, pinned byte for byte in every style: the cue-only
    /// question was added beside them and must not change them (#693). The hashes were taken before it
    /// was. A deliberate prompt change updates them, with a measured run of its own.
    /// </summary>
    public class OrdinaryLinePromptTests : AppDbTestBase
    {
        private static readonly ProjectFolderId Folder = new("the-ferry");
        private static readonly Guid ChapterId = Guid.NewGuid();

        private static ChapterParagraph Para(params (string Text, string Type, string Speaker)[] items) =>
            new(Guid.NewGuid(), [.. items.Select(i => new ContextItem(Guid.NewGuid(), i.Text, i.Type, i.Speaker))]);

        private static readonly IReadOnlyList<ChapterParagraph> Chapter =
        [
            Para(("The ferry bumped the jetty.", AttributionWire.Narration, AttributionWire.Narrator)),
            Para(("“Mind the rope,”", AttributionWire.Dialog, "Ada Crane"), ("called Ada.", AttributionWire.Narration, AttributionWire.Narrator)),
            Para(("“Which rope?”", AttributionWire.Dialog, AttributionWire.Unknown), ("said Toby.", AttributionWire.Narration, AttributionWire.Narrator)),
            Para(("“That one.”", AttributionWire.Dialog, AttributionWire.Unknown)),
            Para(("He minded it.", AttributionWire.Narration, AttributionWire.Narrator)),
        ];

        private sealed class Reader : ProjectReaderFakeBase
        {
            public override Task<Project?> GetProjectAsync(ProjectFolderId f) =>
                Task.FromResult<Project?>(new Project { BookTitle = "The Ferry", Author = "Test" });

            public override Task<List<Character>> GetCharactersWithAliasesAsync(ProjectFolderId f) =>
                Task.FromResult<List<Character>>(
                [
                    new() { Id = Guid.NewGuid(), Name = "Ada Crane", Aliases = [new CharacterAlias { Name = "Ada" }] },
                    new() { Id = Guid.NewGuid(), Name = "Toby Finch", Aliases = [new CharacterAlias { Name = "Toby" }] },
                ]);

            public override Task<IReadOnlyList<ChapterParagraph>> GetChapterParagraphsForAttributionAsync(
                ProjectFolderId f, Guid chapterId) => Task.FromResult(Chapter);

            public override Task<ParagraphBatchContext?> GetParagraphBatchContextAsync(
                ProjectFolderId f, Guid c, IReadOnlyList<Guid> ids, int b, int a) =>
                Task.FromResult<ParagraphBatchContext?>(new ParagraphBatchContext(
                    [.. Chapter.Select(p => new BatchContextEntry(
                        string.Join(" ", p.Items.Select(i => i.Text)), p.Items,
                        ids.ToList().IndexOf(p.ParagraphId) is >= 0 and var at ? at : null))],
                    ids, []));
        }

        private sealed class NoCreate() : CharacterResolver(null!, null!);

        [Theory]
        [InlineData(AttributionPromptStyle.Full, 1, "19CD61BD585F8CF3")]
        [InlineData(AttributionPromptStyle.Full, 2, "33336E217D74A498")]
        [InlineData(AttributionPromptStyle.Simple, 1, "1AE15293DE2EF9B1")]
        [InlineData(AttributionPromptStyle.Simple, 2, "B237EC3F30A64EC6")]
        [InlineData(AttributionPromptStyle.Chapter, 1, "18182622D4FEF2EF")]
        public async Task An_ordinary_line_is_asked_exactly_as_before(AttributionPromptStyle style, int batch, string expected)
        {
            var llm = new SequenceCompletionRunner().ForConfig("llm", style == AttributionPromptStyle.Chapter ? "Unknown |" : "not json");
            var reader = new Reader();
            IChainStep step = new StyleRoutedChainStep(
                new CharacterAttributionService(llm,
                    new AttributionRequestBuilder(new LlmPromptService(Factory, NullLogger<LlmPromptService>.Instance), reader),
                    NullLogger<CharacterAttributionService>.Instance),
                new ChapterAttributionStep(llm, reader, new NoCreate(), NullLogger<ChapterAttributionStep>.Instance));
            var queued = new[] { 2, 3 }.Select(k => new QueuedParagraph(
                Folder, Chapter[k].ParagraphId, "", ChapterId, Guid.NewGuid(), Guid.NewGuid())).ToList();
            var opts = new ChainStepOptions(
                new LlmServerConfig { Name = "llm", AttributionBatchSize = batch }, IsFinal: false, SelfConsistency: false, Style: style);

            await foreach (var _ in step.RunAsync(queued, opts, callbacks: null, TestContext.Current.CancellationToken))
            {
            }

            var requests = string.Join("\n\n", llm.Requests.Select(r => JsonSerializer.Serialize(
                new { r.SystemPrompt, r.Prompt, r.Grammar, r.JsonSchema, r.DisableThinking, r.Overrides })
                .Replace("\\r\\n", "\\n")));
            Assert.Equal(expected, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(requests)))[..16]);
        }
    }
}
