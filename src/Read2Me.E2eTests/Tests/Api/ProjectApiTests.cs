using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Read2Me.E2eTests.Infrastructure;
using Read2Me.TestUtils;

namespace Read2Me.E2eTests.Tests.Api;

/// <summary>
/// Vertical slice of the agent-facing API: project list/create/detail/delete,
/// import, patch and cover. The queue status polls are proven by every test that drains a queue.
/// </summary>
public class ProjectApiTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private static readonly HttpClient Http = new();

    private static MultipartFormDataContent CreateForm(string title, string fileName = "book.txt",
        string bookTitle = "A Book", string author = "An Author",
        string text = "Chapter 1\n\nIt was a dark and stormy night.\n\n“Hello,” she said.")
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(title), "title" },
            { new StringContent(bookTitle), "bookTitle" },
            { new StringContent(author), "author" },
        };
        var file = new ByteArrayContent(Encoding.UTF8.GetBytes(text));
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        form.Add(file, "file", fileName);
        return form;
    }

    [Fact]
    public async Task Create_import_detail_roundtrip()
    {
        var title = $"api-rt-{Guid.NewGuid():N}";

        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm(title));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = JsonElement.Parse(await create.Content.ReadAsStringAsync());
        var folder = created.GetProperty("folderName").GetString();
        Assert.False(string.IsNullOrEmpty(folder));

        var import = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/import", new { reread = false });
        Assert.Equal(HttpStatusCode.NoContent, import.StatusCode);

        var detail = await Http.GetAsync($"{app.BaseUrl}/api/projects/{folder}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var project = JsonElement.Parse(await detail.Content.ReadAsStringAsync());
        Assert.Equal("A Book", project.GetProperty("bookTitle").GetString());
        Assert.Equal(folder, project.GetProperty("folderName").GetString());
    }

    [Fact]
    public async Task The_list_answers_with_corrupt_and_locked_projects_as_unreadable_rows()
    {
        var id = Guid.NewGuid().ToString("N");
        var (good, corrupt, locked) = ($"api-list-good-{id}", $"api-list-corrupt-{id}", $"api-list-locked-{id}");
        await app.SeedProjectAsync(good, "Good Book", "An Author");
        await app.SeedProjectAsync(corrupt, "Corrupt Book", "An Author");
        await app.SeedProjectAsync(locked, "Locked Book", "An Author");
        string DbOf(string folder) => Path.Combine(app.WorkspaceDir, folder, "project.db");
        File.Delete(DbOf(corrupt) + "-wal");
        await File.WriteAllTextAsync(DbOf(corrupt), new string('x', 8192));
        // Needs a migration, and another host seems to be running it (dated ahead, so it stays young).
        await PriorSchema.MigrateAsync(DbOf(locked));
        await MigrationLock.LeaveAsync(DbOf(locked), DateTimeOffset.UtcNow.AddMinutes(5));

        var response = await Http.GetAsync($"{app.BaseUrl}/api/projects");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = JsonElement.Parse(await response.Content.ReadAsStringAsync()).EnumerateArray()
            .ToDictionary(p => p.GetProperty("folderName").GetString()!);
        Assert.Equal("Good Book", rows[good].GetProperty("title").GetString());
        Assert.NotEqual(JsonValueKind.Null, rows[good].GetProperty("fileType").ValueKind);
        foreach (var folder in new[] { corrupt, locked })
        {
            Assert.Equal(folder, rows[folder].GetProperty("title").GetString());
            Assert.Equal(JsonValueKind.Null, rows[folder].GetProperty("fileType").ValueKind);
        }
    }

    /// <summary>Script labels and speakers through the whole import (#696). Which lines are speeches is ScriptDetectorTests'.</summary>
    [Fact]
    public async Task Importing_a_script_gives_its_lines_their_labels_and_speakers()
    {
        // The Importance of Being Earnest, with a sound added, then two lines of a trial's kind.
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm($"api-script-{Guid.NewGuid():N}", text: """
            Morning-room in Algernon’s flat.

            ALGERNON. Did you hear what I was playing, Lane?

            LANE. I didn’t think it polite to listen, sir.

            ALGERNON. [Languidly.] I don’t know [Coughs.] that I am much interested
            in your family life, Lane.

            LANE. [To Algernon.] No, sir; it is not a very interesting subject.

            Q. Who came in?

            A. Mr. Ernest Worthing.
            """));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("folderName").GetString()!;

        var import = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/import", new { reread = false });

        Assert.Equal(HttpStatusCode.NoContent, import.StatusCode);
        var characters = (await GetJsonAsync($"/api/projects/{folder}/characters")).EnumerateArray()
            .ToDictionary(c => c.GetProperty("id").GetString()!, c => c.GetProperty("name").GetString());
        Assert.Equal(["Algernon", "Lane", "Narrator"], characters.Values.Order());
        var items = (await FirstChapterItemsAsync(folder)).Select(i => (
                Speaker: i.GetProperty("characterId").GetString() is { } id ? characters[id] : null,
                Text: i.GetProperty("text").GetString(),
                Label: i.GetProperty("scriptLabel").GetString(),
                Protected: i.GetProperty("speakerProtected").GetBoolean(),
                Cue: i.GetProperty("voiceInstructions").GetString(),
                CueProtected: i.GetProperty("cueProtected").GetBoolean()));
        Assert.Equal(
            [
                ("Narrator", "Morning-room in Algernon’s flat.", null, false, null, false),
                ("Algernon", "Did you hear what I was playing, Lane?", "ALGERNON.", true, null, false),
                ("Lane", "I didn’t think it polite to listen, sir.", "LANE.", true, null, false),
                ("Algernon", "I don’t know [Coughs.] that I am much interested in your family life, Lane.", "ALGERNON.", true, "Languidly", true),
                ("Narrator", "[To Algernon.]", null, false, null, false),
                ("Lane", "No, sir; it is not a very interesting subject.", "LANE.", true, null, false),
                (null, "Who came in?", "Q.", false, null, false),
                (null, "Mr. Ernest Worthing.", "A.", false, null, false),
            ],
            items);
    }

    /// <summary>What is counted is ScriptImportMutationTests'; this is the wire, and the setting's way through both imports (#699).</summary>
    [Fact]
    public async Task Detect_scripts_is_remembered_and_what_import_found_is_read_back()
    {
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm($"api-detect-{Guid.NewGuid():N}", text: """
            ALGERNON. Did you hear what I was playing, Lane?

            LANE. I didn’t think it polite to listen, sir.

            ALGERNON. [Languidly.] I don’t know that I am much interested in your family life, Lane.

            LANE. [To Algernon.] No, sir; it is not a very interesting subject.

            Q. Who came in?

            A. Mr. Ernest Worthing.
            """));
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("folderName").GetString()!;
        Assert.Equal((JsonValueKind.Null, true), await StateAsync());

        await ImportAsync("import", new { reread = false });
        var found = (await DetailAsync(folder)).GetProperty("scriptFound").GetProperty("chapters");
        var chapter = Assert.Single(found.EnumerateArray());
        Assert.Equal((6, 2, 1, 1), (Count("speeches"), Count("unattributed"), Count("cues"), Count("narratedDirections")));
        Assert.True(chapter.TryGetProperty("id", out _) && chapter.TryGetProperty("title", out _) && chapter.TryGetProperty("partTitle", out _));
        Assert.Equal(
            [("ALGERNON.", 2, "Algernon"), ("LANE.", 2, "Lane"), ("Q.", 1, null), ("A.", 1, null)],
            chapter.GetProperty("labels").EnumerateArray().Select(l =>
                (l.GetProperty("label").GetString()!, l.GetProperty("count").GetInt32(), l.GetProperty("speaker").GetString())));

        // Off puts the labels back, and holds for both rereads that don't say.
        var manual = new { hasMultipleVolumes = false, hasMultipleParts = false, chapter = new { mode = "Roman" } };
        foreach (var (route, body) in new (string, object)[]
            { ("import", new { reread = true, detectScripts = false }), ("import", new { reread = true }), ("import/manual", manual) })
        {
            await ImportAsync(route, body);
            Assert.Equal((JsonValueKind.Null, false), await StateAsync());
            Assert.Contains("LANE. I didn’t think it polite to listen, sir.", await FirstChapterTextsAsync(folder));
        }

        // A failed import changes neither value.
        var source = Path.Combine(app.WorkspaceDir, folder, "source.txt");
        File.Move(source, source + ".away");
        var failed = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/import", new { reread = true, detectScripts = true });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, failed.StatusCode);
        Assert.Equal((JsonValueKind.Null, false), await StateAsync());
        File.Move(source + ".away", source);

        await ImportAsync("import", new { reread = true, detectScripts = true });
        Assert.Equal((JsonValueKind.Object, true), await StateAsync());
        Assert.Contains("I didn’t think it polite to listen, sir.", await FirstChapterTextsAsync(folder));
        await ImportAsync("import/manual", manual);
        Assert.Equal((JsonValueKind.Object, true), await StateAsync());

        int Count(string name) => chapter.GetProperty(name).GetInt32();

        async Task ImportAsync(string route, object body) =>
            Assert.Equal(HttpStatusCode.NoContent, (await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/{route}", body)).StatusCode);

        async Task<(JsonValueKind Found, bool Detects)> StateAsync()
        {
            var detail = await DetailAsync(folder);
            return (detail.GetProperty("scriptFound").ValueKind, detail.GetProperty("detectScripts").GetBoolean());
        }
    }

    /// <summary>A Fountain file from upload to both rereads (#702). What each element becomes is FountainReaderTests'.</summary>
    [Fact]
    public async Task A_fountain_file_is_always_read_as_a_script()
    {
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm($"api-fountain-{Guid.NewGuid():N}", "Loaf.Fountain", text: """
            # Before dawn

            INT. BAKERY - DAY #1#

            The sign says "OPEN".

            BRAM (CONT'D)
            Are you open?

            # Later

            INT. STREET - DAY

            NELL
            No.
            """));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("folderName").GetString()!;
        Assert.True(File.Exists(Path.Combine(app.WorkspaceDir, folder, "source.fountain")));
        var created = await DetailAsync(folder);
        Assert.Equal(("Fountain", "Loaf.Fountain"), (created.GetProperty("fileType").GetString(), created.GetProperty("filename").GetString()));

        string?[] whole = ["INT. BAKERY - DAY", "The sign says \"OPEN\".", "Are you open?"];
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync("import", new { reread = false })).StatusCode);
        Assert.Equal(whole, await FirstChapterTextsAsync(folder));
        Assert.Equal("BRAM (CONT'D)", (await FirstChapterItemsAsync(folder)).Last().GetProperty("scriptLabel").GetString());
        var chapters = (await DetailAsync(folder)).GetProperty("scriptFound").GetProperty("chapters").EnumerateArray();
        Assert.Equal(["Before dawn", "Later"], chapters.Select(c => c.GetProperty("title").GetString()));

        var ordinary = await PostAsync("import", new { reread = true, detectScripts = false });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ordinary.StatusCode);
        Assert.Contains(".txt", JsonElement.Parse(await ordinary.Content.ReadAsStringAsync()).GetProperty("detail").GetString());
        Assert.Equal(whole, await FirstChapterTextsAsync(folder));
        Assert.True((await DetailAsync(folder)).GetProperty("detectScripts").GetBoolean());

        var rules = new { hasMultipleVolumes = false, hasMultipleParts = false, chapter = new { mode = "Prefix", prefix = "INT." } };
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync("import/manual", rules)).StatusCode);
        Assert.Equal(whole[1..], await FirstChapterTextsAsync(folder));

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync("import", new { reread = true })).StatusCode);
        Assert.Equal(whole, await FirstChapterTextsAsync(folder));

        Task<HttpResponseMessage> PostAsync(string route, object body) =>
            Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/{route}", body);
    }

    /// <summary>
    /// The manual reread binds its form and answers 204. How the rules split the book is
    /// ManualBookReaderTests'; the form's parsing is ManualImportRequestTests'.
    /// </summary>
    [Fact]
    public async Task Manual_import_answers_204_and_the_book_has_content()
    {
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm($"api-manual-{Guid.NewGuid():N}",
            text: "I\n\nThe first chapter.\n\nII\n\nThe second chapter."));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync())
            .GetProperty("folderName").GetString()!;

        var manual = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/import/manual", new
        {
            hasMultipleVolumes = false,
            hasMultipleParts = false,
            chapter = new { mode = "Roman" },
        });
        Assert.Equal(HttpStatusCode.NoContent, manual.StatusCode);

        Assert.True((await BookAsync(folder)).GetProperty("hasContent").GetBoolean());
    }

    [Fact]
    public async Task Manual_import_rejects_a_bad_form_and_an_unknown_project()
    {
        var folder = await CreateProjectAsync("api-manual-bad");

        var blankPrefix = await Http.PostAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}/import/manual", new
        {
            hasMultipleVolumes = true,
            hasMultipleParts = false,
            volume = new { mode = "Prefix", prefix = "  " },
            chapter = new { mode = "Arabic" },
        });
        Assert.Equal(HttpStatusCode.BadRequest, blankPrefix.StatusCode);
        Assert.Equal("application/problem+json", blankPrefix.Content.Headers.ContentType?.MediaType);
        Assert.False((await BookAsync(folder)).GetProperty("hasContent").GetBoolean());

        var missing = await Http.PostAsJsonAsync(
            $"{app.BaseUrl}/api/projects/no-such-project-xyz/import/manual",
            new { hasMultipleVolumes = false, hasMultipleParts = false, chapter = new { mode = "Roman" } });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    private async Task<IEnumerable<JsonElement>> FirstChapterItemsAsync(string folder)
    {
        var volume = (await BookAsync(folder)).GetProperty("volumes")[0].GetProperty("id").GetString();
        var part = (await GetJsonAsync($"/api/projects/{folder}/nodes/Volume/{volume}/children")).GetProperty("parts")[0].GetProperty("id").GetString();
        var chapter = (await GetJsonAsync($"/api/projects/{folder}/nodes/Part/{part}/children")).GetProperty("chapters")[0].GetProperty("id").GetString();
        return (await GetJsonAsync($"/api/projects/{folder}/nodes/Chapter/{chapter}/children")).GetProperty("paragraphs").EnumerateArray()
            .SelectMany(p => p.GetProperty("items").EnumerateArray());
    }

    private async Task<IEnumerable<string?>> FirstChapterTextsAsync(string folder) =>
        (await FirstChapterItemsAsync(folder)).Select(i => i.GetProperty("text").GetString());

    private Task<JsonElement> BookAsync(string folder) => GetJsonAsync($"/api/projects/{folder}/book");

    private async Task<JsonElement> GetJsonAsync(string path)
    {
        var response = await Http.GetAsync($"{app.BaseUrl}{path}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonElement.Parse(await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Create_duplicate_title_is_409()
    {
        var title = $"api-dup-{Guid.NewGuid():N}";
        var first = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm(title));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var second = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm(title));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json",
            second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Create_stores_the_book_under_its_own_name_and_shows_the_uploaded_one()
    {
        var ent = Path.Combine(app.WorkspaceDir, "ent");
        Directory.CreateDirectory(ent);
        await File.WriteAllTextAsync(Path.Combine(ent, "victim.txt"), "Call me Ishmael.");

        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects",
            CreateForm($"api-traversal-{Guid.NewGuid():N}", "../ent/victim.txt"));

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal("Call me Ishmael.", await File.ReadAllTextAsync(Path.Combine(ent, "victim.txt")));
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync()).GetProperty("folderName").GetString()!;
        Assert.True(File.Exists(Path.Combine(app.WorkspaceDir, folder, "source.txt")));
        Assert.Equal("victim.txt", (await DetailAsync(folder)).GetProperty("filename").GetString());
    }

    [Theory]
    [InlineData("project.db")]
    [InlineData("page.html")]
    [InlineData("book")]
    public async Task Create_refuses_a_file_that_is_no_book_and_makes_no_project(string fileName)
    {
        var title = $"api-type-{Guid.NewGuid():N}";

        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm(title, fileName));

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Equal("application/problem+json", create.Content.Headers.ContentType?.MediaType);
        Assert.False(Directory.Exists(Path.Combine(app.WorkspaceDir, title)));
    }

    /// <summary>The web app offers books up to 100 MB; Kestrel's own cap is 30 MB.</summary>
    [Theory]
    [InlineData(40 * 1024 * 1024, HttpStatusCode.Created)]
    [InlineData(100 * 1024 * 1024 + 1, HttpStatusCode.BadRequest)]
    public async Task Create_takes_a_book_of_up_to_100_MB(int bytes, HttpStatusCode status)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent($"api-size-{Guid.NewGuid():N}"), "title" },
            { new ByteArrayContent(new byte[bytes]), "file", "book.txt" },
        };

        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", form);

        Assert.Equal(status, create.StatusCode);
        if (status == HttpStatusCode.BadRequest)
            Assert.Contains("100 MB or smaller", await create.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_project_detail_is_404()
    {
        var response = await Http.GetAsync($"{app.BaseUrl}/api/projects/no-such-project-xyz");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Traversal_folder_name_is_404()
    {
        var response = await Http.GetAsync($"{app.BaseUrl}/api/projects/..%2F..%2Fsecrets");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Delete_project_removes_it()
    {
        var title = $"api-del-{Guid.NewGuid():N}";
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm(title));
        var folder = JsonElement.Parse(await create.Content.ReadAsStringAsync())
            .GetProperty("folderName").GetString();

        var delete = await Http.DeleteAsync($"{app.BaseUrl}/api/projects/{folder}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var detail = await Http.GetAsync($"{app.BaseUrl}/api/projects/{folder}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
    }

    private async Task<string> CreateProjectAsync(string prefix)
    {
        var create = await Http.PostAsync($"{app.BaseUrl}/api/projects", CreateForm($"{prefix}-{Guid.NewGuid():N}"));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return JsonElement.Parse(await create.Content.ReadAsStringAsync())
            .GetProperty("folderName").GetString()!;
    }

    private async Task<JsonElement> DetailAsync(string folder)
    {
        var detail = await Http.GetAsync($"{app.BaseUrl}/api/projects/{folder}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        return JsonElement.Parse(await detail.Content.ReadAsStringAsync());
    }

    private static MultipartFormDataContent CoverForm(string fileName, int bytes = 16)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(new byte[bytes]);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        form.Add(file, "file", fileName);
        return form;
    }

    [Fact]
    public async Task Patch_updates_only_the_fields_sent()
    {
        var folder = await CreateProjectAsync("api-patch");

        var patch = await Http.PatchAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}", new { title = " Renamed ", author = "New Author" });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = JsonElement.Parse(await patch.Content.ReadAsStringAsync());
        Assert.Equal("Renamed", body.GetProperty("title").GetString());
        Assert.Equal("New Author", body.GetProperty("author").GetString());
        Assert.Equal("A Book", body.GetProperty("bookTitle").GetString());
        Assert.Equal(folder, body.GetProperty("folderName").GetString());

        var detail = await DetailAsync(folder);
        Assert.Equal("Renamed", detail.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Patch_blank_title_is_400_and_unknown_project_404()
    {
        var folder = await CreateProjectAsync("api-patch-blank");

        var blank = await Http.PatchAsJsonAsync($"{app.BaseUrl}/api/projects/{folder}", new { title = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);

        var missing = await Http.PatchAsJsonAsync(
            $"{app.BaseUrl}/api/projects/no-such-project-xyz", new { title = "x" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Narrator_only_mode_round_trips()
    {
        var folder = await CreateProjectAsync("api-nom");
        Assert.False((await DetailAsync(folder)).GetProperty("narratorOnlyMode").GetBoolean());

        var on = await Http.PutAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/narrator-only-mode", new { enabled = true });
        Assert.Equal(HttpStatusCode.NoContent, on.StatusCode);
        Assert.True((await DetailAsync(folder)).GetProperty("narratorOnlyMode").GetBoolean());

        var off = await Http.PutAsJsonAsync(
            $"{app.BaseUrl}/api/projects/{folder}/narrator-only-mode", new { enabled = false });
        Assert.Equal(HttpStatusCode.NoContent, off.StatusCode);
        Assert.False((await DetailAsync(folder)).GetProperty("narratorOnlyMode").GetBoolean());
    }

    [Fact]
    public async Task Cover_upload_shows_on_detail_and_shelf_then_delete_clears_it()
    {
        var folder = await CreateProjectAsync("api-cover");

        var upload = await Http.PutAsync($"{app.BaseUrl}/api/projects/{folder}/cover", CoverForm("cover.png"));
        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        var body = JsonElement.Parse(await upload.Content.ReadAsStringAsync());
        Assert.Equal("cover.png", body.GetProperty("coverImage").GetString());

        Assert.Equal("cover.png", (await DetailAsync(folder)).GetProperty("coverImage").GetString());

        var list = await Http.GetAsync($"{app.BaseUrl}/api/projects");
        var summaries = JsonElement.Parse(await list.Content.ReadAsStringAsync());
        var mine = summaries.EnumerateArray().Single(p => p.GetProperty("folderName").GetString() == folder);
        Assert.Equal("cover.png", mine.GetProperty("coverImage").GetString());
        Assert.Equal("Text", mine.GetProperty("fileType").GetString());

        var served = await Http.GetAsync($"{app.BaseUrl}/workspace/{folder}/cover.png");
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);

        var delete = await Http.DeleteAsync($"{app.BaseUrl}/api/projects/{folder}/cover");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await DetailAsync(folder)).GetProperty("coverImage").ValueKind);
    }

    /// <summary>
    /// The cover's 400s. No unit test pins them: wrong type and over 10 MB are the endpoint's own
    /// checks, and no file and not a form are its binding.
    /// </summary>
    [Theory]
    [InlineData("wrong type")]
    [InlineData("over 10 MB")]
    [InlineData("no file")]
    [InlineData("not a form")]
    public async Task Cover_rejects_a_bad_form_and_saves_nothing(string form)
    {
        var folder = await CreateProjectAsync("api-cover-bad");
        HttpContent content = form switch
        {
            "wrong type" => CoverForm("cover.gif"),
            "over 10 MB" => CoverForm("cover.png", 10 * 1024 * 1024 + 1),
            "no file" => new MultipartFormDataContent { { new StringContent("x"), "note" } },
            "not a form" => JsonContent.Create(new { file = "x" }),
            _ => throw new ArgumentOutOfRangeException(nameof(form), form, "No such form row."),
        };

        var response = await Http.PutAsync($"{app.BaseUrl}/api/projects/{folder}/cover", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(JsonValueKind.Null, (await DetailAsync(folder)).GetProperty("coverImage").ValueKind);
    }

    [Fact]
    public async Task Cover_of_an_unknown_project_is_404()
    {
        var missing = await Http.PutAsync(
            $"{app.BaseUrl}/api/projects/no-such-project-xyz/cover", CoverForm("cover.png"));

        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
