# .NET 11 SDK, MSBuild, NuGet, testing and the breaking-changes index

Research ticket #604 for the map #600. The question: which .NET 11 SDK, MSBuild, NuGet and testing changes apply to our tooling, and which entries in the full .NET 11 breaking-changes and obsoletion index hit our code, in any area?

Checked at `origin/main` 6a87ecc0 (Update to .NET 11, #598), with SDK 11.0.101 / runtime 11.0.1 on the dev machine. Tooling in scope: `global.json`, `src/Directory.Build.props`, `src/Directory.Packages.props`, `nuget.config`, `.github/workflows/ci.yml` (disabled, mirrors the gate), `scripts/check.ps1`, `scripts/api-types.ps1`, the in-proc E2E host (`src/Read2Me.E2eTests/Infrastructure/E2eAppFixture.cs`, a real `Host.CreateDefaultBuilder` + Kestrel on port 0, not `WebApplicationFactory`).

## Sources

- **[SDK]** What's new in the SDK and tooling for .NET 11: https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/sdk
- **[BC]** Breaking changes in .NET 11 (the full index, every area): https://learn.microsoft.com/en-us/dotnet/core/compatibility/11
- **[BC-ASP]** Breaking changes in ASP.NET Core 11: https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/overview
- **[BC-EF]** Breaking changes in EF Core 11 (with the Microsoft.Data.Sqlite section): https://learn.microsoft.com/en-us/ef/core/what-is-new/ef-core-11.0/breaking-changes
- **[OBS]** .NET 11 obsoletions: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/obsolete-apis and https://learn.microsoft.com/en-us/dotnet/core/compatibility/cryptography/11/obsolete-apis
- **[ZIP]** CRC32 validation when reading ZIP entries: https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/ziparchive-entry-crc32-validation
- **[AGE]** NuGet minimum package publish age: https://learn.microsoft.com/en-us/nuget/consume-packages/minimum-package-publish-age
- **[CA2026]** https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2026 and **[CA2027]** https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2027 (both "Enabled by default in .NET 10: No / in .NET 11: As suggestion")
- **[REL]** dotnet/core release notes: https://github.com/dotnet/core/blob/main/release-notes/11.0/11.0.1/11.0.1.md and https://github.com/dotnet/core/blob/main/release-notes/11.0/cve.md

## Summary

| # | Finding | Verdict | Size | Reason |
|---|---------|---------|------|--------|
| 1 | A corrupt EPUB (ZIP CRC mismatch) now throws `InvalidDataException`; classify it as an invalid book, not an unexpected failure | **keep** | S | fixes behaviour |
| 2 | `global.json` floor to 11.0.101 (the first SDK carrying the 11.0.1 security runtime) | **keep** | S | security |
| 3 | `minPublishAgeHours` on nuget.org in `nuget.config` (the NuGet counterpart of the Bun/npm release-age guards) | **keep** | S | security |
| 4 | Test code: `JsonDocument.Parse(...).RootElement[.Clone()]` → `JsonElement.Parse` (CA2026, new in .NET 11) | **keep** | M | pattern .NET 11 now flags; removes real code; performance |
| 5 | Test code: `Task.WhenAny(x, Task.Delay(t))` → `WaitAsync(t)` (CA2027, new in .NET 11) | **keep** | S | pattern .NET 11 now flags; robustness |
| 6 | Remove the `SQLitePCLRaw.bundle_e_sqlite3` security override | **keep (duplicate of #602 finding 1)** | S | removes a workaround |
| 7 | `dotnet test --timeout` in place of `check.ps1`'s own hang kill | drop | – | would lose the hang dumps |
| 8 | `dotnet test --maximum-failed-tests`, `--results-directory-layout`, `--artifacts-path`, `--no-dependencies`, `DOTNET_TEST_RUNNER` | drop | – | nothing of ours needs them |
| 9 | MSBuild server on by default | drop | – | not affected (checked) |
| 10 | `Configuration` environment variable defaults `-c` | drop | – | not affected: every call passes `-c` |
| 11 | `AnalysisLevel=latest` now really means .NET 11 rules | drop | – | repo doesn't set `AnalysisLevel` |
| 12 | Raise `AnalysisLevel` to `latest-all` | drop | – | 10,110 warnings, almost all style or not-for-apps rules (see probe) |
| 13 | Solution filter CLI, file-based app changes, `dotnet watch`, faster globbing, AOT CLI host, launch-settings notice on stderr | drop | – | no use, or free with no change |
| 14 | Breaking changes with no hit, area by area (table below) | drop | – | checked against the code |

6 keeps (one of them a duplicate of #602's), 8 drops, plus the per-entry breaking-change check below.

## Keep

### 1. Corrupt EPUB: CRC32 validation now throws — classify it as an invalid book

- **Source**: [ZIP]. "Starting in .NET 11, the library verifies the integrity of ZIP entries during read operations. If the computed CRC32 checksum doesn't match ... an `InvalidDataException` is thrown." Affected API: `ZipArchiveEntry.Open()`.
- **Applies to**: `src/Read2Me.Services/Books/EpubFileReader.cs:16` and `src/Read2Me.Services/BookReadingService.cs:51` (`EpubReader.ReadBookAsync`). VersOne.Epub reads content through `ZipArchiveEntry.Open()` with no catch (`Source/VersOne.Epub/Content/Loaders/EpubLocalContentLoader.cs:30,40` upstream), so the exception reaches `src/Read2Me.Services/UseCases/BookUseCases.cs:84-106`. There, `InvalidDataException` falls into the generic `catch (Exception)` at line 103 and the import answers `Unexpected()` (logged as a warning), while the `when (ex is InvalidOperationException or NotSupportedException)` filter at line 99 is where "a thing about this project no retry will change" goes.
- **Change**: before .NET 11 a corrupted entry was read silently, so the Book got garbage text. Now it throws; the robust answer is `BookImportFailure.Invalid` with the message. Add `InvalidDataException` to the filter at `BookUseCases.cs:99`.
- **Proof**: a test in `src/Read2Me.Tests/Services/UseCases/BookUseCasesTests.cs` that writes an EPUB from `BuildEpub` (line 314) with one byte of a compressed entry flipped (or the CRC field in the central directory changed) and expects `BookImportOutcome.Failed(BookImportFailure.Invalid, ...)`.
- **Size**: S. **Reason**: fixes behaviour (a corrupt file is the user's input problem, not an unexpected server failure).

### 2. Raise the `global.json` SDK floor to 11.0.101

- **Source**: [REL]. 11.0.1 (2026-12-08) fixes 24 CVEs (cve.md), several in ASP.NET Core (denial of service, elevation of privilege). "11.0 SDKs that include 11.0.1 runtimes: 11.0.101."
- **Applies to**: `global.json:3-4` pins `"version": "11.0.100"` with `"rollForward": "latestFeature"`, so a machine with only SDK 11.0.100 (runtime 11.0.0) still builds and runs the host. CI already takes the latest (`ci.yml:34`, `11.0.x`); the dev machine has 11.0.101.
- **Change**: `"version": "11.0.101"`. A build on an unpatched SDK then fails with a clear SDK-not-found message instead of running the host on a vulnerable runtime.
- **Size**: S. **Reason**: security. Triage should decide whether the floor follows every patch Tuesday or only security ones.

### 3. `minPublishAgeHours` for nuget.org

- **Source**: [SDK] "Configure minimum package publication age from the CLI"; [AGE]: "available starting with NuGet 8.0, .NET SDK 11.0.100". Syntax: `<add key="nuget.org" value="https://api.nuget.org/v3/index.json" minPublishAgeHours="72" />` plus an empty `<minPublishAgeExceptions />` so inherited exceptions can't bypass it.
- **Applies to**: `nuget.config:14-16`. The repo already enforces a 7-day release age for Bun and npm in `bunfig.toml` / `.npmrc`, which `scripts/review-deps.ps1:41` "backs up"; NuGet has had no equivalent until .NET 11.
- **Change**: `minPublishAgeHours="168"` on the nuget.org source and an empty `<minPublishAgeExceptions />`. Add a line to the file's header comment.
- **Limits (from [AGE])**: it filters only versions that `dotnet package add` / `dotnet package update` choose; "Ordinary package restore doesn't check minimum publish age", transitive dependencies included, and Dependabot has its own settings. So it is a first guard for a hand `dotnet package add`, and `review-deps` stays the real gate. No floating versions exist in `src/Directory.Packages.props`, so NU1020 can't fire.
- **Size**: S. **Reason**: security.

### 4. `JsonElement.Parse` in test code (CA2026)

- **Source**: [CA2026]. New in .NET 11, on by default "As suggestion" (so the default build doesn't show it). "`JsonElement.Parse` is more efficient than calling `JsonDocument.Parse().RootElement`. The `JsonDocument` type implements `IDisposable` and rents arrays from the `ArrayPool<T>`, which can lead to memory leaks or increased GC pressure if you don't properly dispose the document." and "Don't suppress warnings from this rule."
- **Applies to**: 107 sites, all in test projects (E2eTests 100, Tests 7), for example `src/Read2Me.E2eTests/Tests/Api/AudioProcessingApiTests.cs:25`. Many are `JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone()` helpers (`CastApiTests.cs:20`, `ProjectApiTests.cs:107`, `ReaderApiTests.cs:25`, `SelectionApiTests.cs:26`, `SeriesSeed.cs:175`, ...), where `JsonElement.Parse(...)` drops both the undisposed document and the `.Clone()`. Production code always disposes its documents (`using var doc = ...`) and isn't flagged.
- **Change**: replace the flagged sites; optionally set `dotnet_diagnostic.CA2026.severity = warning` (an `.editorconfig` or `.globalconfig` under `src/`; the repo has none yet) so it can't come back.
- **Size**: M (mechanical, many files). **Reason**: moves off a pattern .NET 11 now flags; removes real code; performance.

### 5. `WaitAsync` instead of `WhenAny` + `Task.Delay` in tests (CA2027)

- **Source**: [CA2027]. New in .NET 11, on "As suggestion". "When another task completes first, a noncancelable delay continues to run until its timeout expires." Fix: `Task.WaitAsync(TimeSpan)`.
- **Applies to**: 11 sites, all in `Read2Me.Tests`, for example `src/Read2Me.Tests/App/Audio/AudioQueueWorkerTests.cs:51`. Production `src/Read2Me.App/Live/LiveRelay.cs:306` passes a token to `Task.Delay` and isn't flagged.
- **Change**: `await task.WaitAsync(timeout)` (with the existing failure assertion), optionally `CA2027` severity warning as in 4.
- **Size**: S. **Reason**: moves off a pattern .NET 11 now flags; robustness (timers left running across a large parallel test run).

### 6. Remove the `SQLitePCLRaw.bundle_e_sqlite3` override (duplicate of #602)

Found independently while checking [BC-EF]'s Microsoft.Data.Sqlite section; #602 (`research/dotnet11-efcore`) already keeps it as its finding 1, so triage should take it once. `dotnet nuget why src/Read2Me.Tests/Read2Me.Tests.csproj SQLitePCLRaw.bundle_e_sqlite3` shows `Microsoft.EntityFrameworkCore.Sqlite@11.0.1` itself requires `SQLitePCLRaw.bundle_e_sqlite3 (>= 3.0.5)`, the same version the override pins. Sites: `src/Directory.Packages.props:22-23`, `src/Read2Me.AppData/Read2Me.AppData.csproj:14-15`, `src/Read2Me.Data/Read2Me.Data.csproj:14-15`, `src/Read2Me.Tests/Read2Me.Tests.csproj:13-14`, `src/Read2Me.E2eTests/Read2Me.E2eTests.csproj:12-13`. It changes dependency files, so the PR runs `review-deps`. S, removes a workaround.

## Drop

### 7. `dotnet test --timeout` for the E2E hang guard

[SDK] "dotnet test run-level policy options": `--timeout 90s` stops the run (exit code 3) and "counts time only while at least one test application is running". `scripts/check.ps1:188-228` (`Invoke-E2e`) starts `dotnet test` itself, waits `-E2eTimeoutMinutes`, and on a hang saves the process table and `dotnet-dump` heaps of `dotnet test` and the test apps (`Save-HungE2eRun`, `check.ps1:157-185`). That diagnostic capture is the point of the code (see `.scratch/e2e-gate-hang`), and a hang in `dotnet test` itself after the apps exit wouldn't count against `--timeout`. Dropped: it would delete code but lose behaviour.

### 8. Other new `dotnet test` (MTP) options

`--maximum-failed-tests`, `--results-directory-layout per-module`, `--artifacts-path`, `--no-dependencies`, `--ucr`, `DOTNET_TEST_RUNNER` [SDK]. Each run starts one test app (`check.ps1:264`, `check.ps1:205-207`, `api-types.ps1:49`), every call after the build stage already passes `--no-build`, and `global.json:6-8` already selects `Microsoft.Testing.Platform`. Nothing to fix or remove.

### 9. MSBuild server enabled by default

[SDK] "MSBuild server enabled by default ... To opt out, set `DOTNET_CLI_USE_MSBUILD_SERVER=false` or `MSBUILDUSESERVER=0`." Checked: `scripts/review-deps.ps1:809` already runs its restore with `--disable-build-servers`. `check.ps1` builds once and then uses `--no-build`. Nothing to change. (Worth knowing: a warm MSBuild server process now outlives `check.ps1`; `dotnet build-server shutdown` clears it if a file lock ever shows up.)

### 10. `Configuration` environment variable supplies `-c`

[SDK] "Other CLI improvements". Every `dotnet build`/`dotnet test` in `check.ps1:255,264,206`, `api-types.ps1:49` and `ci.yml:37,51,61,66` passes `--configuration` explicitly, which "still takes precedence". Not affected.

### 11. `AnalysisLevel=latest` corrected

[SDK] "Projects with `AnalysisLevel=latest` were incorrectly using .NET 9 analyzer rules." `src/Directory.Build.props` doesn't set `AnalysisLevel`. Not affected.

### 12. Raising `AnalysisLevel` to `latest-all` permanently

See the probe below: 10,110 warnings over 66 rules, no ASP or EF diagnostics. The top rules are naming in tests (CA1707), `ConfigureAwait` (CA2007, not needed in an ASP.NET Core app with no synchronization context), CA1062 (redundant under `<Nullable>enable</Nullable>`), CA1515, CA1848/CA1873 (LoggerMessage; .NET 6/.NET 10 rules, not .NET 11). Turning it on under `TreatWarningsAsErrors` is a large style sweep. The only rules new in .NET 11 that fire are CA2026 and CA2027 (keeps 4 and 5): enabling just those two as warnings is the recommendation for the map's open question "AnalysisLevel for real". If `CA1707` is ever enabled, [BC-EF]'s "Scaffolded migration class names now include the migration ID" (`_20261118152232_AddBlog`) needs `[Migrations/*.cs] dotnet_diagnostic.CA1707.severity = none`.

### 13. Other SDK items with no use here

Solution-filter CLI (`dotnet sln *.slnf`), file-based app directives, `dotnet run -e`, launch-profile property expansion, `dotnet watch` crash recovery, launch-settings notice on stderr (no script captures `dotnet run` output), faster wildcard evaluation and the NativeAOT `dotnet` host (free, no change), container and Static Web Assets items (no container publish, no Razor class library) [SDK]. Style or no use.

## Breaking-change index, checked entry by entry

Every entry in [BC], [BC-ASP] and [BC-EF] was checked. Entries for MAUI, Cosmos, SQL Server, Blazor, Identity, Http.sys, QuickGrid, WMI, Tensor, CBOR, TAR, named pipes, mutexes, `PackagePart`, Native AOT, Japanese calendar and macOS/Linux-only crypto have no counterpart in the solution (grep for each type finds nothing) and aren't listed one by one.

| Area | Entry | Hit? | Where / why |
|------|-------|------|-------------|
| ASP.NET Core | `OpenApiVersion` defaults to `OpenApi3_2` | hit, absorbed | `src/Read2Me.Web/src/app/api/openapi.json:9217` is already `"openapi": "3.2.0"`, regenerated in #598 |
| ASP.NET Core | Microsoft.OpenApi upgraded to 3.x (source incompatible) | hit, absorbed | transformers at `src/Read2Me.App/Startup.cs:45-51` compile under #598 |
| ASP.NET Core | OpenAPI server URL trailing slash; all `ProducesResponseType` per status | no | `openapi.json` has no `servers`; no `[ProducesResponseType]` in `Read2Me.App` |
| ASP.NET Core | Kestrel tightens HTTP protocol compliance | no action | applies to the host and E2E fixture (`E2eAppFixture.cs:99`); clients are browsers, HttpClient and SignalR. Left to the ASP.NET Core ticket |
| ASP.NET Core | Hosting emits OTel semconv tags; response compression `Vary`; `ConcurrencyLimiter` removed; MVC compat options | no | no OpenTelemetry listener, no response compression, no MVC |
| EF Core | Scaffolded migration class names include the ID | latent | next `dotnet ef migrations add`; only matters with CA1707 (item 12). `PriorSchema.cs:95-101` keys migrations by ID, not class name |
| EF Core | `Migrate` throws when no migrations found | no | all three contexts have migrations (`Read2Me.AppData/Migrations`, `Read2Me.Data/Migrations`, `Read2Me.Data/Series/Migrations`) |
| EF Core | `Property` no longer configures primitive collections | no | `Read2MeDbContext.cs:57` maps `EnabledStepIds` through an explicit value converter, a scalar by intent |
| EF Core | Split queries throw; owned JSON collections without key; shared owned instances | no | no `AsSplitQuery`, `OwnsMany`, `OwnsOne` or `ToJson` |
| EF Core | Microsoft.Data.Sqlite: bundle packages, .NET Framework, UWP/Xamarin | hit | keep 6 (override now redundant); the rest n/a |
| Runtime + libs | CRC32 validation when reading ZIP entries | **hit** | keep 1 |
| Runtime + libs | Some Microsoft.Extensions packages in the shared framework (NU1510) | no | `Microsoft.Extensions.Http` (`Read2Me.Services.csproj:16`) isn't one of the nine; the build shows no NU1510 |
| Runtime + libs | `IHost.RunAsync`/`StopAsync` throw when a `BackgroundService` fails | no | both services catch everything: `QueueWorker.cs:36`, `SetupCheckAtStart.cs:21`; `Program.cs:35` `host.Run()` |
| Runtime + libs | Empty strings in chained configuration override earlier providers | no | `ConfigSources.cs:50` reads `ChainedConfigurationProvider.TryGet`, but the chained host configuration sits first, under every file and variable; `appsettings.json:26` sets `Workspace:FolderPath` itself |
| Runtime + libs | DI scope disposal aggregates exceptions | no action | disposal failures in `QueueWorker.cs:31` scope are caught at line 36 either way; every service now gets disposed, which only helps |
| Runtime + libs | `PhysicalFilesWatcher` validates root | no | `Startup.cs:149` `PhysicalFileProvider(workspacePath)` for static files; full path, no custom watcher |
| Runtime + libs | `ChangeToken.OnChange` async overloads; `FileConfigurationProvider` reload token / `OnLoadException` | no | not used; `LocalSettings.cs:35` `ReloadOnChange` has no `OnLoadException` |
| Runtime + libs | Uri parsing and `UriBuilder.Host` validation | no | `DockerAiServiceRegistry.cs:42` parses configured `http://host:port` URLs; no IPv6 literals, no `UriBuilder` |
| Runtime + libs | `Math.Round` correctly rounded | no action | `ReferenceLimit.cs:58` (display, 1 digit), `AudiobookAssemblyService.cs:141` (progress %) |
| Runtime + libs | FP → small integer conversions saturate | no | only test WAV writers cast in-range values (`WorkspaceSeeder.cs:310`, `FfmpegAudioNormalizerTests.cs:86`) |
| Runtime + libs | `Environment.TickCount`, `GetCommandLineArgs()[0]`, `DateOnly/TimeOnly.TryParse`, Deflate/GZip empty payload, `runtimeconfig.dev.json` precedence, HttpClient metrics counters, SslStream AIA | no | none used |
| Runtime + libs | Obsoletions SYSLIB0063, 0064, 0065, 0066 | no | none used; the build is clean under `TreatWarningsAsErrors` |
| SDK | Restore doesn't search the global packages folder for a higher version | no | CPM pins exact versions that exist on nuget.org |
| SDK | `dnx` bypasses `global.json`; NativeAOT CLI default; template signing; NU1703; NU5052; mono launch target | no | no `dnx`, no templates, no packing, no Mono |
| SDK | VSTest drops Newtonsoft.Json; containers need a writable VSTest artifacts dir | no | the tests run on MTP (`global.json:7`), no Newtonsoft in the graph, CI isn't containerised |
| SDK | NuGet locks directory moved on Linux | no | nothing reads it |

Hits per area: **ASP.NET Core** 2, both absorbed by #598, 0 open. **EF Core** 1 open (the Sqlite override, = #602) plus 1 latent (migration class names). **Runtime + libraries** (core libs, extensions, networking, JIT, crypto, deployment) 1 open (ZIP CRC32). **SDK and MSBuild** 0.

## Analyzer probe

How: in the research worktree, `src/Directory.Build.props` got `<AnalysisLevel>latest-all</AnalysisLevel>` and `<TreatWarningsAsErrors>false</TreatWarningsAsErrors>`, then `dotnet build src/Read2Me.slnx --no-incremental` (SDK 11.0.101). The change was reverted with `git checkout -- src/Directory.Build.props` and never committed. The same build at the default level is clean (0 warnings). Warnings were de-duplicated by file, line, column and rule, excluding `obj/` and `Migrations/*.Designer.cs`.

Result: **10,110 warnings over 66 rules. No ASP0xxx and no EF diagnostics.** "Prod" counts the five non-test projects (App, Services, Core, Data, AppData). **New in .NET 11**: CA2026, CA2027 (both "As suggestion" by default). **Changed in .NET 11**: CA1873 (fewer false positives, now Information level and below only, message gives the reason) [SDK].

| Rule | Count | Prod | Example |
|------|------:|-----:|---------|
| [CA1707](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1707) | 3461 | 0 | `src/Read2Me.E2eTests/Tests/AudioPreviewEndpointTests.cs:17` |
| [CA2007](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2007) | 3322 | 1868 | `src/Read2Me.Data/NarratorIdentity.cs:28` |
| [CA1062](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1062) | 572 | 534 | `src/Read2Me.Core/Models/NameSanitizer.cs:14` |
| [CA1307](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1307) | 485 | 30 | `src/Read2Me.AppData/Read2MeDbContext.cs:68` |
| [CA1515](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1515) | 398 | 351 | `src/Read2Me.App/Api/AgentApiEndpoints.cs:12` |
| [CA1848](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1848) | 316 | 316 | `src/Read2Me.Services/Audio/VoicePreviewRenderer.cs:55` |
| [CA2234](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2234) | 301 | 10 | `src/Read2Me.Services/Audio/AudioCpp/AudioCppGate.cs:59` |
| [CA1873](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1873) (changed in 11) | 161 | 161 | `src/Read2Me.Services/Audio/AudioCpp/AudioCppClient.cs:90` |
| [CA2000](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2000) | 156 | 18 | `src/Read2Me.Services/Health/AiServiceProbe.cs:27` |
| [CA1034](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1034) | 110 | 101 | `src/Read2Me.TestUtils/PriorSchema.cs:19` |
| [CA2026](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2026) (new in 11) | 107 | 0 | `src/Read2Me.E2eTests/Tests/Api/AudioProcessingApiTests.cs:25` |
| [CA1031](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1031) | 82 | 75 | `src/Read2Me.Services/Audio/Assembly/AudiobookEncoder.cs:246` |
| [CA1816](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1816) | 68 | 2 | `src/Read2Me.Services/ProjectDbSession.cs:92` |
| [CA1859](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1859) | 66 | 33 | `src/Read2Me.TestUtils/PriorSchema.cs:95` |
| [CA1861](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1861) | 54 | 8 | `src/Read2Me.AppData/Migrations/20260624071956_AddTextSubstitutionSteps.cs:37` |
| [CA1308](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1308) | 39 | 35 | `src/Read2Me.Core/Models/NameSanitizer.cs:14` |
| [CA1002](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1002) | 37 | 18 | `src/Read2Me.Core/Models/BookContent.cs:9` |
| [CA1063](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1063) | 32 | 0 | `src/Read2Me.E2eTests/Tests/Api/NoWorkspaceApiTests.cs:17` |
| [CA1305](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1305) | 30 | 17 | `src/Read2Me.Services/Audio/WerComparer.cs:62` |
| [CA1849](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1849) | 30 | 4 | `src/Read2Me.Services/History/HistoryCapture.cs:171` |
| [CA1054](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1054) | 25 | 17 | `src/Read2Me.Core/Exceptions/Read2MeExceptions.cs:72` |
| [CA1056](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1056) | 21 | 20 | `src/Read2Me.Core/Exceptions/Read2MeExceptions.cs:67` |
| [CA1812](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1812) | 21 | 0 | `src/Read2Me.E2eTests/Tests/Web/ProjectsSeriesLayoutTests.cs:83` |
| [CA1003](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1003) | 19 | 19 | `src/Read2Me.Services/AudioProcessingSettingsService.cs:62` |
| [CA1822](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1822) | 18 | 7 | `src/Read2Me.Services/BookReadingService.cs:73` |
| [CA1819](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1819) | 16 | 14 | `src/Read2Me.Services/BookReadingService.cs:11` |
| [CA2100](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2100) | 14 | 8 | `src/Read2Me.TestUtils/PriorSchema.cs:81` |
| [CA1032](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1032) | 12 | 12 | `src/Read2Me.Core/Exceptions/Read2MeExceptions.cs:21` |
| [CA1725](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1725) | 12 | 10 | `src/Read2Me.Services/Audio/AudioItemPipeline.cs:37` |
| [CA1001](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1001) | 12 | 10 | `src/Read2Me.Services/Health/AiServiceHealthMonitor.cs:18` |
| [CA2027](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2027) (new in 11) | 11 | 0 | `src/Read2Me.Tests/App/Audio/AudioQueueWorkerTests.cs:51` |
| [CA1852](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1852) | 10 | 0 | `src/Read2Me.Tests/Services/Audio/WhisperTranscriptionClientTests.cs:184` |
| [CA2227](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2227) | 8 | 8 | `src/Read2Me.AppData/Entities/ParagraphTtsServiceConfig.cs:14` |
| [CA1508](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1508) | 8 | 7 | `src/Read2Me.Services/Books/ParagraphSplitter.cs:39` |
| [CA5392](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca5392) | 7 | 7 | `src/Read2Me.Services/History/SqliteSession.cs:135` |
| [CA2213](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2213) | 6 | 1 | `src/Read2Me.App/Live/LiveRelay.cs:110` |
| [CA1310](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1310) | 6 | 0 | `src/Read2Me.Tests/Api/BookCommandJsonTests.cs:27` |
| [CA1711](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1711) | 5 | 4 | `src/Read2Me.Services/Audio/IAudioQueue.cs:21` |
| [CA2101](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2101) | 4 | 4 | `src/Read2Me.Services/History/SqliteSession.cs:136` |
| [CA2225](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2225) | 3 | 3 | `src/Read2Me.Core/Models/ProjectFolderId.cs:8` |
| [CA1869](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1869) | 3 | 1 | `src/Read2Me.Services/Audio/VoiceDesign/Settings/VoiceDesignSettingsMerge.cs:33` |
| [CA1309](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1309) | 3 | 3 | `src/Read2Me.Services/History/StepSummary.cs:77` |
| [CA1820](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1820) | 3 | 1 | `src/Read2Me.Services/ProjectReader.Characters.cs:232` |
| [CA1802](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1802) | 3 | 0 | `src/Read2Me.Tests/Services/Audio/AudiobookAssemblyServiceTests.cs:727` |
| [CA1000](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1000) | 2 | 2 | `src/Read2Me.Core/Models/Result.cs:27` |
| [CA1805](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1805) | 2 | 2 | `src/Read2Me.AppData/Entities/AppSettings.cs:34` |
| [CA1716](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1716) | 2 | 2 | `src/Read2Me.Services/AudioProcessingSettingsService.cs:196` |
| [CA1065](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1065) | 2 | 2 | `src/Read2Me.Services/Characters/CharacterAttributionService.cs:134` |
| [CA1860](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1860) | 2 | 2 | `src/Read2Me.Services/ThemeService.cs:162` |
| [CA2025](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2025) | 2 | 2 | `src/Read2Me.Services/Llm/ModelLoadGate.cs:90` |
| [CA1826](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1826) | 2 | 2 | `src/Read2Me.Services/Series/SeriesSnapshot.cs:174` |
| [CA1724](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1724) | 2 | 2 | `src/Read2Me.Services/Audio/Assembly/ConcatEntry.cs:5` |
| [CA2208](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2208) | 2 | 2 | `src/Read2Me.App/Audio/AudioQueueProcessor.cs:108` |
| [CA1836](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1836) | 2 | 0 | `src/Read2Me.E2eTests/Tests/Api/LiveHubTests.cs:101` |
| [CA5399](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca5399) | 2 | 0 | `src/Read2Me.E2eTests/Tests/Api/SecurityHeadersApiTests.cs:22` |
| [CA1040](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1040) | 1 | 1 | `src/Read2Me.Data/Entities/IBookEntity.cs:8` |
| [CA1721](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1721) | 1 | 1 | `src/Read2Me.Services/Audio/AudioPostProcessStepConfig.cs:14` |
| [CA1720](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1720) | 1 | 1 | `src/Read2Me.Services/Llm/ILlmCompletionRunner.cs:12` |
| [CA1815](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1815) | 1 | 1 | `src/Read2Me.Services/Series/SeriesRefusal.cs:86` |
| [CA1036](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1036) | 1 | 1 | `src/Read2Me.Services/Voice/StoryPosition.cs:7` |
| [CA5394](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca5394) | 1 | 1 | `src/Read2Me.Services/Audio/AudioCpp/AudioCppSeed.cs:13` |
| [CA1870](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1870) | 1 | 1 | `src/Read2Me.Services/Audio/FfmpegProber.cs:118` |
| [CA1052](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1052) | 1 | 1 | `src/Read2Me.App/Program.cs:17` |
| [CA3003](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca3003) | 1 | 1 | `src/Read2Me.App/Startup.cs:230` |
| [CA1030](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca1030) | 1 | 0 | `src/Read2Me.Tests/Fakes/FakeParagraphQueueProbe.cs:32` |
| [CA2201](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/quality-rules/ca2201) | 1 | 0 | `src/Read2Me.Tests/Services/Audio/AudioDispositionTests.cs:90` |

What the probe says about patterns .NET 11 discourages: only **CA2026** and **CA2027** are new .NET 11 rules, and both fire only in test code (keeps 4 and 5). The other 64 rules predate .NET 11. Some of them may point at real issues worth a look outside this map (CA2213 `LiveRelay._cts` never disposed, CA1001 `AiServiceHealthMonitor`, CA2025 in `ModelLoadGate.cs:90`, where the comment says the trigger is detached on purpose), but they aren't .NET 11 changes, so they're out of the map's version scope.
