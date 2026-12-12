# EF Core 11 and Microsoft.Data.Sqlite 11 against the data layer

Research ticket #602 for the map #600. The question: which EF Core 11 and Microsoft.Data.Sqlite 11 changes apply to `Read2Me.Data`, `Read2Me.AppData` and the services that query them, and which of them pass the map's "what counts" bar?

Checked at `origin/main` 6a87ecc0 (Update to .NET 11, #598), with EF Core 11.0.1, `Microsoft.EntityFrameworkCore.Sqlite` 11.0.1 and SQLite only. There is no SQL Server, Cosmos, compiled model, migration bundle or production interceptor in the solution.

## Sources

- **[WN]** What's New in EF Core 11: https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/whatsnew
- **[BC]** Breaking changes in EF Core 11, which includes the Microsoft.Data.Sqlite section: https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes
- **[PKG]** The `Microsoft.EntityFrameworkCore.Sqlite` 11.0.1 package's own dependency list (nuspec), as published by Microsoft: https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/11.0.1#dependencies-body-tab. Microsoft.Data.Sqlite 11 has no release-notes page of its own. Its 11.0 notes are the two pages above.
- **[GHSA]** GHSA-2m69-gcr7-jv3q, the advisory named in our override comment: https://github.com/advisories/GHSA-2m69-gcr7-jv3q

## Summary

| # | Finding | Verdict | Size | Reason |
|---|---------|---------|------|--------|
| 1 | Remove the `SQLitePCLRaw.bundle_e_sqlite3` security override | **keep** | S | removes a workaround |
| 2 | Better SQL for to-one joins | drop | – | already applies with no code change |
| 3 | No-op `CAST` stripping | drop | – | already applies with no code change |
| 4 | GroupBy translation improvements | drop | – | nothing of ours needs it |
| 5 | `MaxBy`/`MinBy` translation | drop | – | style only |
| 6 | Ordered `group_concat` (SQLite) | drop | – | no query fits it |
| 7 | `FullJoin` operator | drop | – | no use |
| 8 | Split queries throw on concurrent modification | drop | – | no split queries |
| 9 | `Migrate` throws when no migrations are found | drop | – | not affected (checked) |
| 10 | Scaffolded migration class names include the ID | drop | – | not affected now; depends on the AnalysisLevel decision |
| 11 | Latest migration ID recorded in the model snapshot | drop | – | arrives with the next `migrations add` |
| 12 | `ExcludeForeignKeyFromMigrations` | drop | – | our FK-less columns are not relationships |
| 13 | `Property` no longer configures primitive collections | drop | – | not affected; borderline adoption noted |
| 14 | Complex types / JSON columns / owned JSON obsoletion | drop | – | none in the model |
| 15 | `dotnet ef` tooling (config file, `--add`, wildcard context, offline remove) | drop | – | convenience only; repo has no ef tool workflow |
| 16 | `EFOptimizeContext` removed, tools packages drop `.Design` | drop | – | not used |
| 17 | Microsoft.Data.Sqlite: no .NET Framework, dead bundles, UWP/Xamarin, `UInt128` | drop | – | not affected |
| 18 | `ToAsyncEnumerable` analyzer | drop | – | not used |
| 19 | `ExecuteUpdate`/`ExecuteDelete`, interceptors, compiled models | drop | – | nothing new for SQLite |

1 keep, 18 drops.

## Keep

### 1. Remove the `SQLitePCLRaw.bundle_e_sqlite3` security override (S, removes a workaround)

- **Source**: [PKG]. `Microsoft.EntityFrameworkCore.Sqlite` 11.0.1 (net11.0 group) depends directly on `SQLitePCLRaw.bundle_e_sqlite3` **3.0.5** and `SQLitePCLRaw.core` 3.0.5. [BC] ("Some SQLitePCLRaw bundle packages are no longer maintained") describes the move to SQLitePCLRaw 3.x. [GHSA] lists `SQLitePCLRaw.lib.e_sqlite3 <= 2.1.11` as vulnerable.
- **Our code**: the pin and four direct references exist only to lift the transitive bundle above 2.1.11:
  - `src/Directory.Packages.props:22-23` (comment and `PackageVersion SQLitePCLRaw.bundle_e_sqlite3 3.0.5`)
  - `src/Read2Me.Data/Read2Me.Data.csproj:14-15`
  - `src/Read2Me.AppData/Read2Me.AppData.csproj:14-15`
  - `src/Read2Me.Tests/Read2Me.Tests.csproj:13-14`
  - `src/Read2Me.E2eTests/Read2Me.E2eTests.csproj:12-13`
- **Checked**: the transitive version is now the pinned version. `src/Read2Me.Data/obj/project.assets.json` resolves `bundle_e_sqlite3`, `config.e_sqlite3`, `provider.e_sqlite3` and `core` all at 3.0.5. That is what the EF dependency asks for, so removing the override leaves the resolved graph unchanged. The override protects against nothing.
- **Caveat for the issue**: ADR 0016 needs the native library's session symbols (`src/Read2Me.Services/History/SqliteSession.cs:28` onward). The native build is the same 3.0.5 either way, so nothing moves. The History tests that call `sqlite3session_*` stay the guard. A later EF patch that depended on a lower bundle would come back through NuGet audit (NU1901–NU1904 stay warnings, `src/Directory.Build.props:10`), not silently.
- **Discrepancy**: [BC] ("SQLite no longer supports UWP and classic Xamarin") says Microsoft.Data.Sqlite 11.0 references bundle 2.1.12. The shipped 11.0.1 package references 3.0.5 ([PKG]). Trust the package metadata.
- **Proof**: a pure package change, so the existing suite and `pwsh scripts/check.ps1` are enough. The PR body should show `dotnet list src/Read2Me.slnx package --include-transitive` still resolving `SQLitePCLRaw.*` 3.0.5. The PR changes a dependency file, so `scripts/check.ps1` will warn about that. Run the `review-deps` skill per AGENTS.md (removing a pin adds no new package).

## Drops

### 2. Better SQL for to-one joins ([WN] "Better SQL for to-one joins")

EF 11 prunes reference-navigation joins from split-query SQL and redundant reference keys from `ORDER BY`. Microsoft measured 22% faster for single queries. Our only collection-plus-reference include is `Paragraph → Items → Character` in `src/Read2Me.Services/ProjectReader.Book.cs:106-107`, `:131-132` and `:160-161` (single query, no `AsSplitQuery` anywhere). It gets the `ORDER BY` trim on the upgrade, with no code to write. Drop: we already have this benefit and nothing remains to adopt.

### 3. No-op `CAST` stripping ([WN] "Stripping of no-op CASTs")

This already applies, with no code change, to our value-converted properties (enums stored as text, e.g. `src/Read2Me.Data/ProjectDbContext.cs:82`, `:145-146`). Nothing to adopt.

### 4. GroupBy enhancements ([WN] "GroupBy enhancements")

Our EF-side GroupBy (`src/Read2Me.Services/ProjectReader.Characters.cs:308`) already translates. Every other `GroupBy` near a context runs in memory over loaded rows for reasons EF can't help with. For example, `src/Read2Me.Services/Characters/NarrationRelease.cs:66` groups after text rules that are C# only (`:23-24`). No workaround to remove.

### 5. `MaxBy`/`MinBy` translation ([WN] "MaxBy and MinBy")

The only `MinBy` (`src/Read2Me.Services/Series/SeriesCopyChoice.cs:61`) is LINQ to Objects. Rewriting `OrderBy(...).First()` queries as `MaxByAsync` would be style only.

### 6. Ordering in `group_concat` ([WN] SQLite, "Ordering in string aggregation")

The one place that joins items' text in order after a query, `NarrationRelease.cs:56-75`, also needs each item's id and audio flag. It also feeds C#-only speech-marker rules. Moving the join to SQL would save nothing. `EditSourceReader.cs:31-41` works on already-loaded entities.

### 7. `FullJoin` ([WN] "Support for the new .NET 11 FullJoin operator")

No query needs a full outer join.

### 8. Split queries throw `DbQueryConcurrencyException` ([BC], low)

No `AsSplitQuery` and no `UseQuerySplittingBehavior` in `src/`. Not affected.

### 9. `Migrate` throws when no migrations are found ([BC], low)

All three migrated contexts have migrations: `src/Read2Me.Data/Migrations`, `src/Read2Me.Data/Series/Migrations`, and `src/Read2Me.AppData/Migrations`. The migrate calls are `src/Read2Me.App/Services/SetupCheck/WorkspaceStart.cs:97` (startup `ApplyMigrations`, `src/Read2Me.App/Program.cs:43-60`), `src/Read2Me.Data/Series/SeriesDbContext.cs:45`, `src/Read2Me.Services/ProjectDbContextFactory.cs:18` and `src/Read2Me.Services/History/ProjectHistory.Open.cs:158`. The `:memory:` context at `ProjectHistory.Open.cs:18` and the test `EnsureCreated` bases never call `Migrate`. Checked on EF 11.0.1: `AppDbMigrationRoundTripTests`, `SeriesRegistryTests` and `ProjectDbSessionConsistencyTests` (which migrate app.db, project.db and series.db) pass, so EF 11 raises neither `MigrationsNotFound` nor `PendingModelChangesWarning` against our EF 10 snapshots. `ApplyMigrations` / `WorkspaceStart.MigrateDatabase` needs no change.

### 10. Scaffolded migration class names now include the ID ([BC], low)

The next `migrations add` will produce a class like `_20261214..._Name`. Nothing references migration classes by type. `src/Read2Me.TestUtils/PriorSchema.cs:99` goes by migration ID, which is unchanged. The [BC]-noted CA1707 failure can't happen today, because no `.editorconfig` or `AnalysisLevel` enables CA1707 (`src/Directory.Build.props`). **Cross-reference for triage**: if the SDK research (#604) leads to a higher `AnalysisLevel`, the issue that raises it must exempt `**/Migrations/*.cs` from CA1707, or the first new migration breaks the `TreatWarningsAsErrors` build.

### 11. Latest migration ID recorded in the model snapshot ([WN] Migrations)

This is useful here: parallel agent branches add migrations, and divergent trees will now produce a merge conflict in `*ModelSnapshot.cs`. It needs no action, though. The annotation is written the next time each context gets a migration. The snapshots still say `ProductVersion` 10.0.x (`Read2MeDbContextModelSnapshot.cs:17`, `ProjectDbContextModelSnapshot.cs:18`, `SeriesDbContextModelSnapshot.cs:18`). If triage wants a doc line that a snapshot conflict means divergent migrations, it belongs to the map's open "Docs and ADRs" question.

### 12. `ExcludeForeignKeyFromMigrations` ([WN] Migrations)

Our deliberately FK-less columns are `VoiceRule.FromNodeId`/`ToNodeId`, polymorphic across five tables (`src/Read2Me.Data/ProjectDbContext.cs:109-110`, ADR 0002), and `Project.NarratorCharacterId` (`src/Read2Me.Data/Entities/Project.cs:21`, ADR 0004, read only via `NarratorIdentity`). The first can't be one relationship. The second avoids a navigation on purpose. Adopting the API would add model, not remove it.

### 13. `Property` no longer configures primitive collections ([BC], low)

`ParagraphTtsServiceConfig.EnabledStepIds` (`List<string>`) is configured with `Property` plus an explicit JSON `ValueConverter` and `ValueComparer` (`src/Read2Me.AppData/Read2MeDbContext.cs:57-69`). The snapshot records it as a scalar `string` column (`Read2MeDbContextModelSnapshot.cs:243-247`). Because the converter is explicit, nothing changes in EF 11. **Borderline, for triage**: switching to `PrimitiveCollection(a => a.EnabledStepIds)` would delete the 13-line converter and comparer, and SQLite stores the same JSON-array text. But primitive collections are an EF 8 feature, and the map's version scope keeps out .NET 10-and-earlier features unless a .NET 11 change builds on them. This breaking change only clarifies configuration, so it's dropped here.

### 14. Complex types and JSON columns ([WN] Complex types; [BC] "Owned JSON collections without an explicit key are obsolete", "Assigning the same owned instance ... throws")

There are no `ComplexProperty`, `OwnsOne`/`OwnsMany`, `ToJson` or TPT/TPC in any model. The `*SettingsJson` string columns are hand-serialised text, and turning them into complex types is an EF 10 capability outside the version scope.

### 15. `dotnet ef` tooling ([WN] Migrations: `.config/dotnet-ef.json`, `database update --add`, wildcard `--context "*"`, `migrations remove --offline`/`--connection`, `-NoBuild`, logging to stderr)

The repo has no `dotnet-ef` tool manifest, script or documented migrations workflow to shorten. Design-time factories live beside each context (`src/Read2Me.Data/ProjectDbContextFactory.cs`, `SeriesDbContext.cs:139-143`). These are conveniences, not "what counts".

### 16. `EFOptimizeContext` removed; tools packages no longer reference `.Design` ([BC], low)

Neither is used. `Microsoft.EntityFrameworkCore.Design` is referenced directly (`Read2Me.Data.csproj:9`, `Read2Me.AppData.csproj:9`, `Read2Me.App.csproj:5`) and `.Tools`/`.Tasks` aren't referenced.

### 17. Microsoft.Data.Sqlite 11 breaking changes and `UInt128` ([BC] Microsoft.Data.Sqlite section; [WN] "UInt128 support")

We target net11.0 and use `bundle_e_sqlite3`, not one of the abandoned bundles, and no UWP or Xamarin. No `UInt128` values. Not affected.

### 18. `ToAsyncEnumerable` analyzer ([WN] Other improvements)

There are no `ToAsyncEnumerable`/`AsAsyncEnumerable` calls in `src/`, and the build is green under `TreatWarningsAsErrors`.

### 19. `ExecuteUpdate`/`ExecuteDelete`, interceptors, compiled models

EF 11's `ExecuteUpdate` notes are complex-type fixes only ([WN] "Stabilization and bug fixes"). Our bulk calls (e.g. `src/Read2Me.Services/Mutations/BookMutations.cs:234`, `CharacterLifecycleMutationImplementations.cs:87-326`, `SeriesRegistry.cs:282-304`) use scalar `SetProperty` and aren't touched. The only interceptor is test-only (`src/Read2Me.Tests/Services/Voice/VoiceResolverTests.cs:390`). There is no compiled model (`UseModel`) or precompiled queries. EF 11 lists nothing new for SQLite in these areas.
