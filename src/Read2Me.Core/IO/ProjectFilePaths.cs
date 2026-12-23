using Read2Me.Core.Models;

namespace Read2Me.Core.IO
{
    /// <summary>
    /// Turning a project-relative reference into a path on disk.
    /// <para>
    /// Persisted Book data stores forward-slashed, project-relative references — <c>audio/{item}.wav</c>,
    /// <c>voices/{character}/{voice}.wav</c> — so that a workspace can move. Every reader of one has to
    /// undo the same two steps, and doing it by hand is how a separator survives into a path on
    /// Windows.
    /// </para>
    /// </summary>
    public static class ProjectFilePaths
    {
        /// <exception cref="ArgumentException">
        /// The reference leaves the project folder (<c>..</c>, an absolute path) or names the folder itself.
        /// </exception>
        public static string ProjectFilePath(this IFileSystem fs, ProjectFolderId folder, string relativePath)
        {
            var native = relativePath.Replace('/', Path.DirectorySeparatorChar);
            var projectFolder = fs.GetProjectFolderPath(folder.Value);

            // Resolved as the OS will resolve it, so no spelling of ".." or a root gets past.
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(".", projectFolder)));
            var resolved = Path.GetFullPath(Path.Combine(root, native));
            if (!resolved.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new ArgumentException($"'{relativePath}' is not a file inside the project folder.", nameof(relativePath));

            return Path.Combine(projectFolder, native);
        }

        /// <summary>Removes a project-relative file if it is there. Callers that must not fail catch.</summary>
        public static void DeleteProjectFile(this IFileSystem fs, ProjectFolderId folder, string relativePath)
        {
            var path = fs.ProjectFilePath(folder, relativePath);
            if (fs.FileExists(path)) fs.DeleteFile(path);
        }
    }
}
