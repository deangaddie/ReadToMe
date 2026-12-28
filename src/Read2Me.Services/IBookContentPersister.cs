using Read2Me.Core.Models;
using Read2Me.Data;
using Read2Me.Data.Entities;

namespace Read2Me.Services
{
    /// <param name="Rows">How many rows were staged.</param>
    /// <param name="Script">What the content's speeches are, or null when it has none.</param>
    public sealed record PersistedContent(int Rows, ScriptFound? Script);

    /// <summary>
    /// Turns read Book content into rows on <c>db</c>'s change tracker.
    /// <para>
    /// It stages only: no <c>SaveChanges</c>, no transaction, no commit. The import mutation that
    /// calls it is already inside <see cref="Mutations.BookMutations"/>' transaction, and a Book that
    /// saved itself half-way through would be the intermediate state the whole replacement exists to
    /// prevent (ADR 0007).
    /// </para>
    /// </summary>
    public interface IBookContentPersister
    {
        /// <summary>Stages the content.</summary>
        Task<PersistedContent> PersistAsync(ProjectDbContext db, BookContent content, CancellationToken cancellationToken = default);
    }
}
