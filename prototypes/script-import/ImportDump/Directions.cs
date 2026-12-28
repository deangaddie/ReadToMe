// Throwaway (#675): --openings lists the opening directions the detector finds, --sort compares the rules with kinds given by hand.
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.Services.Books;

static class Directions
{
    public static async Task OpeningsAsync(string[] files)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddScoped<TextFileReader>();
        await using var root = services.BuildServiceProvider();
        foreach (var file in files)
        {
            var content = await root.GetRequiredService<TextFileReader>().ReadAsync(file, default);
            // A direction that became a cue is no longer a part of its own, so it is listed by its cue.
            var openings = content.Volumes.SelectMany(v => v.Parts).SelectMany(p => p.Chapters).SelectMany(c => ScriptDetector.Apply(c.Paragraphs))
                .Where(p => p.Script is not null).Select(p => p.Script!.Parts)
                .Select(p => p.FirstOrDefault(x => x.Cue is not null) is { Cue: { } cue } ? (Text: cue, Cue: cue) : (Text: p[0].IsDirection ? p[0].Text : "", Cue: "-"))
                .Where(o => o.Text != "").GroupBy(o => o);
            foreach (var g in openings) Console.WriteLine($"{Path.GetFileName(file)}\t{g.Count()}\t{g.Key.Text}\t{g.Key.Cue}");
        }
    }

    public static void Sort(string[] files)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        foreach (var file in files)
        {
            var rows = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            Console.WriteLine($"== {Path.GetFileName(file)}");
            foreach (var kind in rows.GroupBy(r => r.Value).OrderBy(g => g.Key))
            {
                var cue = kind.Where(r => ScriptDirection.CueOf(r.Key) is not null).Select(r => r.Key).ToList();
                Console.WriteLine($"{kind.Key}: {cue.Count} of {kind.Count()} become a cue");
                foreach (var r in kind.Key == "delivery" ? kind.Select(r => r.Key).Except(cue) : cue)
                    Console.WriteLine($"    {(kind.Key == "delivery" ? "read aloud" : "WRONG CUE")}: {r}");
            }
        }
    }
}
