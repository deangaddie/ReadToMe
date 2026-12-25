using Microsoft.EntityFrameworkCore;
using Read2Me.Data;

namespace Read2Me.Services
{
    /// <summary>
    /// Opens a project's <c>project.db</c>, creating the folder and database of a new project and
    /// migrating an older one (<see cref="DatabaseMigrator"/>).
    /// </summary>
    public class ProjectDbContextProvider(DatabaseMigrator? migrator = null) : IProjectDbContextFactory
    {
        internal const string DbFileName = "project.db";

        public async Task<ProjectDbContext> CreateAsync(string folderPath)
        {
            Directory.CreateDirectory(folderPath);
            var dbPath = Path.Combine(folderPath, DbFileName);
            var options = new DbContextOptionsBuilder<ProjectDbContext>()
                .UseSqlite($"Data Source={dbPath};Pooling=false")
                .Options;
            return await (migrator ?? DatabaseMigrator.Default).OpenAsync(new ProjectDbContext(options));
        }
    }
}
