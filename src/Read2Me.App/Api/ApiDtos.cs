using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using Read2Me.Services.Series;

namespace Read2Me.App.Api
{
    public sealed record CreateProjectResponse(string FolderName);

    /// <summary>A 202 answer for work the host started in the background: progress goes over the live hub.</summary>
    public sealed record StartedResponse(bool Started);

    /// <param name="Reread">Clears existing content first.</param>
    /// <param name="DetectScripts">Whether to look for scripts, remembered for later imports. Null or left out: the book's own setting.</param>
    public sealed record ImportRequest(bool Reread = false, bool? DetectScripts = null);

    /// <summary><c>PATCH /api/projects/{folder}</c> body: every field optional; an omitted or null field is left as it is.</summary>
    public sealed record UpdateProjectRequest(string? Title = null, string? BookTitle = null, string? Author = null);

    public sealed record NarratorOnlyModeRequest(bool Enabled);

    public sealed record CoverImageResponse(string CoverImage);

    /// <summary>
    /// Who narrates the book, projected from <see cref="NarratorIdentity"/> — the raw link
    /// column never goes on the wire. Unlinked serialises as
    /// <see cref="NarratorIdentity.Unlinked"/> (the seed row's id, "Narrator", false), so
    /// there is no null case at either end.
    /// </summary>
    public sealed record NarratorDto(Guid CharacterId, string DisplayName, bool IsLinked)
    {
        public static NarratorDto From(NarratorIdentity n) => new(n.CharacterId, n.DisplayName, n.IsLinked);
    }

    /// <param name="ScriptFound">What the last import found when it read a script; null for an ordinary book.</param>
    /// <param name="DetectScripts">Whether imports of this book look for scripts.</param>
    public sealed record ProjectDetailDto(
        string FolderName,
        string Title,
        string BookTitle,
        string Author,
        string Filename,
        BookFileType FileType,
        string? CoverImage,
        bool NarratorOnlyMode,
        NarratorDto Narrator,
        ProjectSeries? Series,
        ScriptFound? ScriptFound,
        bool DetectScripts)
    {
        public static ProjectDetailDto From(string folderName, Project p, NarratorIdentity narrator, ProjectSeries? series) => new(
            folderName, p.Title, p.BookTitle, p.Author, p.DisplayFilename,
            p.Type, p.CoverImage, p.NarratorOnlyMode, NarratorDto.From(narrator), series,
            p.ScriptFound, !p.ScriptDetectionOff);
    }
}
