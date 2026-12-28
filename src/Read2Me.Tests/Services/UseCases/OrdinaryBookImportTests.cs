using System.Security.Cryptography;
using System.Text;
using Read2Me.Core.Models;
using Read2Me.Tests.Infrastructure;
using Read2Me.TestUtils;
using Xunit;

namespace Read2Me.Tests.Services.UseCases;

/// <summary>
/// An ordinary book imports exactly as its baseline says (#690). Script import (#689) must not change one.
/// <para>
/// A baseline holds digests: one line for the book itself (its counts are 0), then one per chapter: a
/// hash, the paragraph and item counts, and the title. To see what changed, diff the full dump each run writes to
/// <c>ImportDumps/</c> in the test output folder against the same file from a run on main.
/// </para>
/// <para>
/// <b>Local books.</b> <c>R2M_IMPORT_LOCAL_BOOKS</c> names a list file, one book path per line, <c>#</c> for a
/// comment. The books in it are private: the test reports list positions and counts only. Everything it
/// writes goes beside the list: the baseline <c>&lt;list&gt;.import-digests.txt</c>, and full dumps in
/// <c>&lt;list&gt;.import-dumps/baseline</c> and <c>/now</c>.
/// </para>
/// <para>
/// <b>Updating.</b> <c>R2M_IMPORT_UPDATE_BASELINE=1</c> rewrites the baselines instead of comparing, and the
/// tests report as skipped. Right only for a deliberate change to how ordinary books import (such as #681
/// or #682), in the PR that makes it. Never for script work: there, a difference is the bug. The one
/// exception is a local book that holds a real script section, where that section should differ.
/// </para>
/// </summary>
public sealed class OrdinaryBookImportTests : ProjectDbTestBase
{
    private const string UpdateVariable = "R2M_IMPORT_UPDATE_BASELINE";
    private const string LocalBooksVariable = "R2M_IMPORT_LOCAL_BOOKS";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private static bool Updating => Environment.GetEnvironmentVariable(UpdateVariable) == "1";

    [Theory, MemberData(nameof(EpubImportLimitTests.BundledBooks), MemberType = typeof(EpubImportLimitTests))]
    public async Task ABundledBook_ImportsAsItsBaselineSays(string file)
    {
        var dump = await ImportDump.OfFileAsync(Path.Combine(AppContext.BaseDirectory, "BundledBooks", file));
        var dumpPath = Path.Combine(AppContext.BaseDirectory, "ImportDumps", file + ".dump");
        await WriteAsync(dumpPath, dump.FullText);

        var now = dump.Digests(withTitles: true);
        var baselinePath = Path.Combine(
            SourceTree.Root, "Read2Me.Tests", "Services", "UseCases", "ImportBaselines", file + ".txt");
        if (Updating)
        {
            await WriteAsync(baselinePath, string.Concat(now.Select(line => line + "\n")));
            Assert.Skip($"{UpdateVariable} is set: baseline rewritten, nothing compared");
        }

        Assert.True(File.Exists(baselinePath), $"{file} has no baseline. Write one with {UpdateVariable}=1.");
        var differences = Differences(await File.ReadAllLinesAsync(baselinePath), now);
        Assert.True(differences.Count == 0,
            $"{file} imports differently:\n{string.Join("\n", differences)}\nFull dump: {dumpPath}");
    }

    /// <summary>
    /// A reread with split rules (#696). The digests in <c>ImportBaselines/reread</c> were made by the import
    /// from before scripts were detected.
    /// </summary>
    [Theory, MemberData(nameof(EpubImportLimitTests.BundledBooks), MemberType = typeof(EpubImportLimitTests))]
    public async Task ABundledBook_RereadWithSplitRules_ReadsAsItsBaselineSays(string file)
    {
        var rules = new ManualReadOptions(HasVolumes: false, HasParts: true, VolumeRule: null,
            PartRule: new SectionSplitRule(SplitDetectionMode.RomanNumeral, null),
            ChapterRule: new SectionSplitRule(SplitDetectionMode.Prefix, "Chapter"));
        var dump = await ImportDump.OfFileAsync(Path.Combine(AppContext.BaseDirectory, "BundledBooks", file), rules);
        var dumpPath = Path.Combine(AppContext.BaseDirectory, "ImportDumps", "reread", file + ".dump");
        await WriteAsync(dumpPath, dump.FullText);
        var now = dump.Digests(withTitles: true);
        await WriteAsync(dumpPath + ".digests", string.Concat(now.Select(line => line + "\n")));

        var differences = Differences(await File.ReadAllLinesAsync(Path.Combine(
            SourceTree.Root, "Read2Me.Tests", "Services", "UseCases", "ImportBaselines", "reread", file + ".txt")), now);
        Assert.True(differences.Count == 0,
            $"{file} rereads differently:\n{string.Join("\n", differences)}\nFull dump: {dumpPath}");
    }

    [Fact]
    public async Task TheLocalBooks_ImportAsTheirBaselineSays()
    {
        var list = Environment.GetEnvironmentVariable(LocalBooksVariable);
        if (string.IsNullOrEmpty(list))
            Assert.Skip($"{LocalBooksVariable} is not set (a file listing local books)");

        var files = (await File.ReadAllLinesAsync(list))
            .Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();
        Assert.True(files.Count > 0, "The list names no books.");
        var beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(list))!, Path.GetFileNameWithoutExtension(list));
        var baselinePath = beside + ".import-digests.txt";
        var dumpFolder = Path.Combine(beside + ".import-dumps", Updating ? "baseline" : "now");

        var books = new (string Key, List<string> Digests)[files.Count];
        var problems = new List<string>[files.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, files.Count), new ParallelOptions { MaxDegreeOfParallelism = 4 },
            async (i, _) =>
            {
                problems[i] = [];
                try
                {
                    // The key is the content's hash: the list may be reordered, and it names nothing.
                    var key = Convert.ToHexStringLower(SHA256.HashData(await File.ReadAllBytesAsync(files[i])))[..16];
                    var dump = await ImportDump.OfFileAsync(files[i]);
                    await WriteAsync(Path.Combine(dumpFolder, key + ".dump"), dump.FullText);
                    books[i] = (key, dump.Digests(withTitles: false));
                }
                catch (Exception e)
                {
                    // Its message may name the book.
                    problems[i].Add($"could not be read or imported ({e.GetType().Name})");
                }
            });

        if (Updating)
        {
            FailOnProblems();
            await WriteAsync(baselinePath, string.Concat(
                books.DistinctBy(b => b.Key).Select(b => $"book {b.Key}\n" + string.Concat(b.Digests.Select(d => d + "\n")))));
            Assert.Skip($"{UpdateVariable} is set: baseline rewritten for {files.Count} books, nothing compared");
        }

        Assert.True(File.Exists(baselinePath), $"The local books have no baseline. Write one with {UpdateVariable}=1.");
        var baselines = ReadLocalBaselines(await File.ReadAllLinesAsync(baselinePath));
        for (var i = 0; i < files.Count; i++)
        {
            if (problems[i].Count > 0) continue;
            problems[i] = baselines.TryGetValue(books[i].Key, out var baseline)
                ? Differences(baseline, books[i].Digests)
                : ["not in the baseline"];
            if (problems[i].Count > 0) problems[i].Add($"full dumps: {books[i].Key}.dump");
        }
        FailOnProblems();
        TestContext.Current.TestOutputHelper?.WriteLine($"{files.Count} books, no difference");

        void FailOnProblems()
        {
            var failed = Enumerable.Range(0, files.Count).Where(i => problems[i].Count > 0).ToList();
            Assert.True(failed.Count == 0, $"{failed.Count} of {files.Count} local books:\n" + string.Join("\n",
                failed.Select(i => $"book {i + 1} in the list:\n" + string.Join("\n", problems[i]))));
        }
    }

    // ── the harness itself ───────────────────────────────────────────────

    [Fact]
    public async Task ADump_ShowsAColumnNobodyListed()
    {
        await new BookHierarchyBuilder(OpenDbAsync)
            .AddVolume("v1", v => v.AddChapter("c1", c => c.AddParagraph("pg1", g => g.AddNarration("i1", "Call me Ishmael."))))
            .AddHierarchyAsync();
        var before = await DumpAsync();
        await using (var db = await OpenDbAsync())
        {
            db.ParagraphItems.Single().VoiceInstructions = "wearily";
            db.Pronunciations.Add(new Data.Entities.Pronunciation { WrittenForm = "Queequeg", SpokenForm = "Kwee-kweg" });
            await db.SaveChangesAsync();
        }

        var after = await DumpAsync();

        Assert.DoesNotContain("VoiceInstructions", before.FullText);
        Assert.Contains("{VoiceInstructions=wearily}", after.FullText);
        Assert.Contains("WrittenForm=Queequeg", after.FullText);
        Assert.Equal(2, Differences(before.Digests(withTitles: true), after.Digests(withTitles: true)).Count);

        async Task<ImportDump> DumpAsync()
        {
            await using var db = await OpenDbAsync();
            return await ImportDump.OfBookAsync(db);
        }
    }

    [Fact]
    public void Differences_NameTheChapters()
    {
        string[] baseline = ["b\t0\t0\t(the book itself)", "1\t1\t2\tLoomings", "2\t1\t2\tThe Carpet-Bag", "3\t1\t2\tThe Spouter-Inn"];

        Assert.Empty(Differences(baseline, baseline));
        Assert.Equal(
            ["chapter 2, The Carpet-Bag: was 1 paragraphs, 2 items; now 1 paragraphs, 4 items"],
            Differences(baseline, ["b\t0\t0\t(the book itself)", "1\t1\t2\tLoomings", "9\t1\t4\tThe Carpet-Bag", "3\t1\t2\tThe Spouter-Inn"]));
        Assert.Equal(
            ["chapter 2, The Carpet-Bag: gone, had 1 paragraphs, 2 items"],
            Differences(baseline, ["b\t0\t0\t(the book itself)", "1\t1\t2\tLoomings", "3\t1\t2\tThe Spouter-Inn"]));
        Assert.Equal(
            ["the book itself (project, characters, volumes, parts or another table)"],
            Differences(baseline, ["c\t0\t0\t(the book itself)", .. baseline[1..]]));
        Assert.Equal(
            ["the same chapters, in another order"],
            Differences(baseline, ["b\t0\t0\t(the book itself)", "2\t1\t2\tThe Carpet-Bag", "1\t1\t2\tLoomings", "3\t1\t2\tThe Spouter-Inn"]));
    }

    // ── comparing ────────────────────────────────────────────────────────

    /// <summary>One line per section that differs. It shows a title only when the digests hold one.</summary>
    private static List<string> Differences(IReadOnlyList<string> baseline, IReadOnlyList<string> now)
    {
        if (baseline.SequenceEqual(now)) return [];

        // Matched by content, not position, so one added chapter does not report every chapter after it.
        var was = Unmatched(baseline, now);
        var became = Unmatched(now, baseline);
        if (was.Count == 0 && became.Count == 0) return ["the same chapters, in another order"];

        // The same number of chapters changed on both sides: pair them up in order.
        if (was.Count == became.Count)
            return [.. was.Zip(became, (a, b) => b == 0 ? Name(b, now) : $"{Name(b, now)}: was {Counts(baseline[a])}; now {Counts(now[b])}")];
        return [.. was.Select(a => $"{Name(a, baseline)}: gone, had {Counts(baseline[a])}"),
            .. became.Select(b => $"{Name(b, now)}: new, has {Counts(now[b])}")];

        static List<int> Unmatched(IReadOnlyList<string> lines, IReadOnlyList<string> others)
        {
            var left = others.CountBy(l => l).ToDictionary();
            var unmatched = new List<int>();
            for (var i = 0; i < lines.Count; i++)
            {
                if (left.GetValueOrDefault(lines[i]) > 0) left[lines[i]]--;
                else unmatched.Add(i);
            }
            return unmatched;
        }

        static string Name(int index, IReadOnlyList<string> lines) => index == 0
            ? "the book itself (project, characters, volumes, parts or another table)"
            : $"chapter {index}" + (lines[index].Split('\t') is [_, _, _, var title] ? $", {title}" : "");

        static string Counts(string line) =>
            line.Split('\t') is [_, var paragraphs, var items, ..] ? $"{paragraphs} paragraphs, {items} items" : "an unreadable line";
    }

    private static Dictionary<string, List<string>> ReadLocalBaselines(IEnumerable<string> lines)
    {
        var books = new Dictionary<string, List<string>>();
        List<string> current = [];
        foreach (var line in lines)
        {
            if (line.StartsWith("book ", StringComparison.Ordinal)) books[line["book ".Length..]] = current = [];
            else current.Add(line);
        }
        return books;
    }

    private static async Task WriteAsync(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, Utf8);
    }
}
