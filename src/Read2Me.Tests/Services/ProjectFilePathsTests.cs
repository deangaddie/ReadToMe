using Microsoft.Extensions.Options;
using Read2Me.Core.Configuration;
using Read2Me.Core.IO;
using Read2Me.Services.IO;
using Xunit;

namespace Read2Me.Tests.Services;

public sealed class ProjectFilePathsTests
{
    private static readonly string Workspace = Path.Combine(Path.GetTempPath(), "r2m-paths");
    private readonly FileSystemService _fs = new(Options.Create(new WorkspaceOptions { FolderPath = Workspace }));

    [Theory]
    [InlineData("source.epub")]
    [InlineData("audio/item.wav")]
    [InlineData("audio/../cover.png")]
    public void A_reference_inside_the_project_folder_is_a_path_in_it(string reference) =>
        Assert.StartsWith(Path.Combine(Workspace, "moby-dick") + Path.DirectorySeparatorChar,
            _fs.ProjectFilePath("moby-dick", reference));

    [Theory]
    [InlineData("../ent/victim.txt")]
    [InlineData("audio/../../ent/victim.txt")]
    [InlineData("../moby-dick-2/victim.txt")] // a sibling whose name starts with this one's
    [InlineData("/ent/victim.txt")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("")]
    public void A_reference_that_leaves_it_or_names_the_folder_itself_is_refused(string reference) =>
        Assert.Throws<ArgumentException>(() => _fs.ProjectFilePath("moby-dick", reference));
}
