using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;
using Read2Me.Data.Enums;
using ProjectEntity = Read2Me.Data.Entities.Project;

namespace Read2Me.Services
{
    /// <summary>
    /// Read-side query facade over a project's SQLite DB.
    /// Split by area: catalog (this file), ProjectReader.Book.cs,
    /// ProjectReader.Characters.cs, ProjectReader.Audio.cs.
    /// </summary>
    public partial class ProjectReader : IProjectReader
    {
        private readonly ProjectDbSession _session;
        private readonly ILogger<ProjectReader> _logger;

        public ProjectReader(ProjectDbSession session, ILogger<ProjectReader> logger)
        {
            _session = session;
            _logger = logger;
        }

        public IReadOnlyList<string> GetProjects()
        {
            var folders = _session.FileSystem.ListProjectFolders();
            _logger.LogDebug("Found {Count} project(s) in workspace", folders.Count);
            return folders;
        }

        public async Task<IReadOnlyList<ProjectSummary>> GetProjectSummariesAsync()
        {
            var folders = GetProjects();
            var summaries = new List<ProjectSummary>(folders.Count);
            foreach (var folder in folders)
            {
                try
                {
                    summaries.Add(await SummariseAsync(folder));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // One project that can't be read must not take the rest of the list with it (#649).
                    _logger.LogWarning(ex, "Project '{Folder}' could not be read; it is listed as unreadable", folder);
                    summaries.Add(ProjectSummary.Unreadable(folder));
                }
            }
            return summaries;
        }

        private async Task<ProjectSummary> SummariseAsync(string folder)
        {
            var project = await GetProjectAsync(folder);
            if (project is null)
                return ProjectSummary.Unreadable(folder);

            var db = await _session.OpenAsync(folder);
            var counts = await db.ParagraphItems
                .Where(ParagraphItemKinds.IsSpeechExpression)
                .GroupBy(_ => 1)
                .Select(g => new { Total = g.Count(), Done = g.Count(i => i.AudioFileName != null) })
                .SingleOrDefaultAsync();

            return new ProjectSummary(
                folder,
                project.Title,
                string.IsNullOrWhiteSpace(project.Author) ? null : project.Author,
                project.CoverImage,
                counts?.Total ?? 0,
                counts?.Done ?? 0,
                project.Type);
        }

        public async Task<ProjectEntity?> GetProjectAsync(ProjectFolderId folderId)
        {
            var dbPath = Path.Combine(_session.FileSystem.GetProjectFolderPath(folderId), "project.db");
            if (!_session.FileSystem.FileExists(dbPath))
            {
                _logger.LogWarning("GetProjectAsync: no DB found for folder '{Folder}'", folderId);
                return null;
            }

            var db = await _session.OpenAsync(folderId);
            return await db.Projects.SingleOrDefaultAsync();
        }

        public async Task<NarratorIdentity> GetNarratorAsync(ProjectFolderId folderId, CancellationToken ct = default)
        {
            var db = await _session.OpenAsync(folderId);
            return await NarratorIdentity.LoadAsync(db, ct);
        }

        public async Task<IReadOnlyList<StepCheckpoint>> GetStepCheckpointsAsync(
            ProjectFolderId folderId, CancellationToken ct = default)
        {
            var dbPath = Path.Combine(_session.FileSystem.GetProjectFolderPath(folderId), "project.db");
            if (!_session.FileSystem.FileExists(dbPath))
                return [];

            var db = await _session.OpenAsync(folderId);
            // Ordered here, not in SQL: the step is stored as text, which would sort alphabetically.
            var rows = await db.StepCheckpoints.AsNoTracking().ToListAsync(ct);
            return rows.OrderBy(r => r.Step).ToList();
        }
    }
}
