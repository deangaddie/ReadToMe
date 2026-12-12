# .NET 11 runtime, libraries, C# 15 and Microsoft.Extensions against the solution

Research for #603 (map #600). Checked against `main` at `6a87ecc0` (Update to .NET 11, #598). The bar is the map's "what counts": a change must fix behaviour or robustness, improve security or performance, remove real code or a workaround, or move off a pattern .NET 11 deprecates or presents as the way from now on. Style-only rewrites are dropped.

## Sources

Primary Microsoft sources only:

- [What's new in .NET 11 libraries](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/libraries) ("libraries" below)
- [What's new in .NET 11 runtime](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime) ("runtime" below)
- [What's new in C# 15](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15)
- [Runtime async](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/runtime-async)
- [Breaking changes in .NET 11](https://learn.microsoft.com/en-us/dotnet/core/compatibility/11), including its Extensions and Core .NET libraries entries
- API reference: [Process.RunAndCaptureTextAsync](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.runandcapturetextasync?view=net-11.0), [Process.ReadAllLinesAsync](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.readalllinesasync?view=net-11.0), [ProcessTextOutput](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processtextoutput?view=net-11.0), [ProcessStartInfo.KillOnParentExit](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.killonparentexit?view=net-11.0)
- [dotnet/core release notes, 11.0.0](https://github.com/dotnet/core/tree/main/release-notes/11.0/11.0.0) (its `libraries.md` adds nothing beyond the Learn page for our code)

## Summary

| # | Finding | Verdict | Size | Reason |
|---|---------|---------|------|--------|
| 1 | C# 15 `closed` on the record "sum type" hierarchies | Keep | M | Robustness (a missing case becomes a compile error), removes ~18 throwing default arms |
| 2 | `Process.RunAndCaptureTextAsync` / `ReadAllLinesAsync` in `ProcessRunner` and `FfmpegProber` | Keep | S | Removes hand-rolled event wiring and locking (the pattern the API replaces) |
| 3 | `ProcessStartInfo.KillOnParentExit` for ffmpeg, ffprobe and docker child processes | Keep | M | Robustness: no orphaned ffmpeg after a host crash or a debugger stop |
| 4 | Runtime async (`<Features>runtime-async=on</Features>`) | Keep, low priority | S | Performance and diagnostics; still labelled preview |
| 5 | `IHost.Run` throws when a `BackgroundService` fails | Drop | – | Both workers catch everything; no change in behaviour |
| 6 | DI scope disposal aggregates exceptions | Drop | – | Automatic robustness gain; nothing catches disposal failures by type |
| 7 | Empty strings in chained configuration override earlier providers | Drop | – | `ConfigSources` follows the provider's own `TryGet`, so it stays consistent |
| 8 | Nine Microsoft.Extensions packages in the shared framework | Drop | – | No project references any of the nine; `Microsoft.Extensions.Http` is not one |
| 9 | Options validation (`IAsyncStartupValidator`, `Validate<TValidateOptions>`, async DataAnnotations, `[ConfigurationIgnore]`) | Drop | – | We validate no options and bind no property that needs ignoring |
| 10 | `ChangeToken.OnChange` async overloads, `PhysicalFilesWatcher` fixes | Drop | – | No `ChangeToken` use; the `/workspace` file provider doesn't watch |
| 11 | System.Text.Json: closed-type polymorphism inference, unions, PascalCase policy, `[JsonIgnore]` on types, init-only fix | Drop | – | Would change the `BookCommand` wire names; the rest is unused or source-gen only |
| 12 | Generic `[LoggerMessage]` | Drop | – | We don't use `[LoggerMessage]`; adopting it is a .NET 6 feature |
| 13 | Channels, `TimeProvider`, `BackgroundService` queueing | Drop | – | .NET 11 adds nothing to these APIs; the `ConcurrentQueue` fix arrives for free |
| 14 | HttpClient factory, resilience, HTTP features | Drop | – | Nothing new in the factory; the HTTP additions don't touch our localhost HTTP/1.1 calls |
| 15 | Compression, ZIP/TAR, in-memory stream adapters, Base64 | Drop | – | No compression or archive code; our `MemoryStream` wraps are already copy-free |
| 16 | Numerics behaviour changes (`Math.Round`, decimal conversions, saturating FP casts) | Drop | – | No affected call shapes |
| 17 | Other C# 15 features (unions, collection-expression arguments, extension indexers, labeled `break`/`continue`) | Drop | – | Style only here; no `goto` or flag loops to delete |
| 18 | .NET 11 obsoletions (SYSLIB0063, 0064, 0066) | Drop | – | None used |
| 19 | Replace CliWrap with the new `Process` APIs | Drop (triage may revisit with #3) | – | A like-for-like swap; only #3 gives it a reason |

## Kept

### 1. Mark the record "sum type" hierarchies `closed` (C# 15)

- **Source**: [What's new in C# 15, Closed hierarchies](https://learn.microsoft.com/en-us/dotnet/csharp/whats-new/csharp-15#closed-hierarchies). A `closed` class can only be derived from within its declaring assembly, so "a `switch` expression that handles each one is exhaustive and doesn't need a default arm". `closed` is implicitly `abstract` (drop the explicit `abstract`). It isn't transitive: an intermediate abstract descendant must be marked `closed` too.
- **Applies to**: every hierarchy below is an `abstract record` whose derived records all live in `Read2Me.Services` (checked with grep), and each has at least one switch that ends in a throwing default arm:

  | Base | Declared | Throwing default arms |
  |------|----------|-----------------------|
  | `BookMutationOutcome` | `src/Read2Me.Services/Mutations/BookMutationOutcome.cs:97` | `src/Read2Me.App/Api/BookCommandApiAdapter.cs:64`, `src/Read2Me.App/Api/CheckpointEndpoints.cs:77`, `src/Read2Me.App/Api/PronunciationEndpoints.cs:322` |
  | `ProjectOutcome` (and nested `NotDone`) | `src/Read2Me.Services/UseCases/ProjectOutcome.cs:9`, `:20` | `src/Read2Me.App/Api/ProjectEndpoints.cs:97`, `:236`, `src/Read2Me.Services/UseCases/ProjectUseCases.cs:202` |
  | `Plan` | `src/Read2Me.Services/Queueing/Disposition.cs:78` | `src/Read2Me.App/Audio/AudioQueueProcessor.cs:108`, `src/Read2Me.App/Characters/CharacterQueueProcessor.cs:134` |
  | `AudioGenEvent` | `src/Read2Me.Services/Audio/AudioGenBroadcaster.cs:3` | `src/Read2Me.App/Live/LiveMessageMapper.cs:77` |
  | `AssemblyEvent` | `src/Read2Me.Services/Audio/Assembly/AudiobookAssemblyBroadcaster.cs:3` | `src/Read2Me.App/Live/LiveMessageMapper.cs:87` |
  | `VoiceBatchEvent` (in App) | `src/Read2Me.App/Characters/VoiceBatchEvents.cs:5` | `src/Read2Me.App/Live/LiveMessageMapper.cs:101` |
  | `WatchdogEvent` | `src/Read2Me.Services/Health/WatchdogEvent.cs:7` | `src/Read2Me.App/Live/LiveMessageMapper.cs:110`, `:138` |
  | `EditPlanResult` | `src/Read2Me.Services/BookEdits/BookEditPlanService.cs:7` | `src/Read2Me.App/Api/BookEditEndpoints.cs:84` |
  | `AssemblyStart` | `src/Read2Me.Services/Audio/Assembly/AudiobookAssemblyService.cs:13` | `src/Read2Me.Services/Audio/Assembly/AudiobookAssemblyService.cs:118` |
  | `ConcatEntry` | `src/Read2Me.Services/Audio/Assembly/ConcatEntry.cs:3` | `src/Read2Me.Services/Audio/Assembly/AudiobookAssemblyService.cs:240` |
  | `TakeRecording` | `src/Read2Me.Services/Audio/IAudioResultRecorder.cs:28` | `src/Read2Me.Services/Audio/AudioDisposition.cs:26` |
  | `SeriesVoiceChange` | `src/Read2Me.Services/Series/SeriesVoiceReplicator.cs:283` | `src/Read2Me.Services/Series/SeriesVoiceReplicator.cs:99` |
  | `ActivityStart<T>` | `src/Read2Me.Services/History/ProjectActivity.cs:14` | `src/Read2Me.App/Characters/VoiceBatchRunner.cs:99` |

- **Size**: M (about 14 declarations, about 18 arms, all mechanical; the triage may split it per area).
- **Why it counts**: robustness and removes real code. Today a new case added to one of these hierarchies compiles and throws at run time (a live-hub mapping in `LiveMessageMapper`, a queue `Plan`, an HTTP answer). With `closed` the compiler's non-exhaustive-switch warning fires, and `TreatWarningsAsErrors` (`src/Directory.Build.props:8`) turns it into a build break, so the throwing default arms can go. The other ~25 throwing arms in the grep switch on enums, which `closed` doesn't cover, and stay.
- **Check at implementation**: whether any test project derives from one of these records (none found), and that the compiler treats a generic base (`ActivityStart<T>`) as closed for exhaustiveness. Where it doesn't, keep that arm.

### 2. Run-and-capture `Process` APIs in `ProcessRunner` and `FfmpegProber`

- **Source**: libraries, "Process API expansion": `Process.RunAndCaptureTextAsync` returns a [`ProcessTextOutput`](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processtextoutput?view=net-11.0) (`StandardOutput`, `StandardError`, `ExitStatus`), and "avoids manual `OutputDataReceived`/`ErrorDataReceived` wiring". [`ReadAllLinesAsync`](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.readalllinesasync?view=net-11.0) yields stdout and stderr lines interleaved as they arrive, as `ProcessOutputLine`. Per the [API remarks](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.runandcapturetextasync?view=net-11.0), cancelling the token kills the process. The libraries page adds that redirected stdout/stderr now use overlapped I/O on Windows ("less thread-pool blocking").
- **Applies to**:
  - `src/Read2Me.Services/Health/ProcessRunner.cs:15-73`: two `DataReceived` handlers, `BeginOutputReadLine`/`BeginErrorReadLine`, and a `lock` on a shared `StringBuilder` (`Append`, `:62-73`) to interleave the two streams. `ReadAllLinesAsync` gives the same interleaved output in an `await foreach`. That deletes the handlers, the lock and `Append`. The linked timeout CTS stays, so a timeout still becomes `TimeoutException` (`:44-49`).
  - `src/Read2Me.Services/Audio/FfmpegProber.cs:45-100`: a hand-built `ProcessStartInfo`, plus two `ReadToEndAsync` tasks awaited around `WaitForExitAsync` (`:70-74`). `RunAndCaptureTextAsync(psi, timeout.Token)` returns both texts and the exit status in one call.
- **Size**: S.
- **Why it counts**: removes real code, and it is the pattern the libraries page presents as the replacement.
- **Check at implementation**: `RunAndCaptureTextAsync` "kills the process", but the docs don't say whether it kills the whole tree. Our `TryKill` uses `Kill(entireProcessTree: true)` (`ProcessRunner.cs:81`, `FfmpegProber.cs:108`). `ffprobe -version` and the docker CLI don't fork workers, so a plain kill is enough, but say so in the PR. Where tree-kill matters, keep `ReadAllLinesAsync` with our own kill. `IProcessRunner` keeps its signature, so its fakes in `Read2Me.Tests` don't change.

### 3. `KillOnParentExit` for ffmpeg, ffprobe and docker children

- **Source**: libraries, "Fire-and-forget": `ProcessStartInfo.KillOnParentExit`. [API reference](https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.processstartinfo.killonparentexit?view=net-11.0): the OS terminates the child "regardless of whether the parent exits gracefully or crashes". It is supported on Windows (a Job Object with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`) and Linux (`PR_SET_PDEATHSIG`), and defaults to `false`.
- **Applies to**: every child process the host starts.
  - Through `Process`: `src/Read2Me.Services/Health/ProcessRunner.cs:18` (docker CLI) and `src/Read2Me.Services/Audio/FfmpegProber.cs:45`. Here it is one property.
  - Through CliWrap: `src/Read2Me.Services/Audio/Assembly/AudiobookEncoder.cs:46` (ffprobe), `:96` (silence), `:156` (the m4b encode, which runs for minutes), `src/Read2Me.Services/Audio/FfmpegAudioNormalizer.cs:163`, `:195`, `:235`, `src/Read2Me.Services/Audio/FfmpegEncodeCheck.cs:45`, `src/Read2Me.Services/Audio/FfmpegFilterRunner.cs:40`. CliWrap builds its own `ProcessStartInfo`, and I found no hook in its public API for setting this property; the triage should confirm against CliWrap 3.10.5. Adopting the property there means moving these calls onto `Process` (`RunAndCaptureTextAsync`, or `ReadAllLinesAsync` for the encode's progress lines, which `PipeTarget.ToDelegate` feeds today at `AudiobookEncoder.cs:146`). That would make CliWrap removable (`src/Directory.Packages.props`).
- **Size**: M (S for the two `Process` sites alone).
- **Why it counts**: robustness. Today, graceful shutdown cancels the token and the child is killed, but a host crash, a killed `dotnet run`, or a debugger stop leaves ffmpeg running. On Windows the orphan keeps writing its output and holds Workspace files open.
- **Proof**: a behaviour change, so it needs a test that stays, for example starting a child under a test parent process, ending the parent, and asserting the child is gone (Windows and Linux only).

### 4. Runtime async

- **Source**: runtime, ["Runtime Async"](https://learn.microsoft.com/en-us/dotnet/core/whats-new/dotnet-11/runtime#runtime-async), and [Runtime async](https://learn.microsoft.com/en-us/dotnet/csharp/asynchronous-programming/runtime-async). The runtime replaces compiler-generated async state machines. It lists lower overhead (continuation reuse, tiered async compilation, `Task.FromResult` intrinsics, skipped `ExecutionContext` restore) and real live stack traces in profilers and the debugger. The .NET 11 BCL itself is compiled with it, and the runtime page asks for throughput reports. The feature needs `<Features>runtime-async=on</Features>` and no `EnablePreviewFeatures` on `net11.0`. The conceptual page still calls it "a preview feature".
- **Applies to**: `src/Directory.Build.props:4-11` (one property for every project). The host is async from end to end: the queues, the EF Core calls, the HTTP AI clients and the live hub.
- **Size**: S (one line plus a full `pwsh scripts/check.ps1`).
- **Why it counts**: performance on Microsoft's own claims, and it is presented as the direction async is going. Low priority because of the preview label. The triage decides whether to wait for it to leave preview.

## Dropped

5. **`IHost.Run` throws when a `BackgroundService` fails** ([breaking change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/ihost-runasync-stopasync-throw-backgroundservice-failure)). Our two `BackgroundService`s catch every exception: `src/Read2Me.App/Queueing/QueueWorker.cs:35-40` and `src/Read2Me.App/Services/SetupCheck/SetupCheckAtStart.cs:18-24`. `LiveRelay` and `BackgroundRunTracker` are plain `IHostedService`s. Nothing changes. (`src/Read2Me.App/Program.cs:30-40` has `try`/`finally` with no `catch`, so a startup failure isn't logged as Fatal. That predates .NET 11 and goes to the ASP.NET Core hosting ticket #602 if anywhere.)
6. **DI scope disposal aggregates exceptions** ([breaking change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/dependency-injection-disposal-exceptions)). Every service in a scope now gets disposed after a failure, which is a free robustness gain. The only per-item scope (`QueueWorker.cs:31`) sits inside the catch-all, and nothing catches a disposal exception by type.
7. **Empty strings in chained configuration** ([breaking change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/chained-configuration-empty-string)). `Host.CreateDefaultBuilder` chains the host configuration into the app's. `src/Read2Me.App/Configuration/ConfigSources.cs:44-55` finds the winning source by calling each provider's own `TryGet`, so it follows the new rule automatically. `LocalSettings` (`src/Read2Me.App/Configuration/LocalSettings.cs:18-38`) inserts a plain JSON source and isn't chained. It only matters if someone sets a `DOTNET_`-prefixed variable to an empty string, which now clears the setting instead of being ignored. That is the intended behaviour.
8. **Microsoft.Extensions packages in the shared framework** ([breaking change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/extensions-in-shared-framework)). None of the nine packages is referenced (`src/Directory.Packages.props`). `Microsoft.Extensions.Http` (`src/Read2Me.Services/Read2Me.Services.csproj`) isn't one of them and is still needed there for `IHttpClientFactory`. No NU1510 (the build is green under `TreatWarningsAsErrors`).
9. **Options validation additions** (libraries, "Caching, configuration, and logging"; [SYSLIB0066](https://learn.microsoft.com/en-us/dotnet/core/compatibility/core-libraries/11/obsolete-apis)). Options are bound without validation (`src/Read2Me.App/Configuration/ServiceRegistrationExtensions.cs:49-50`, `:67-68`, `:246`), and the comment at `:47-48` says why for `WorkspaceOptions`. There are no `IStartupValidator`, `IValidateOptions`, DataAnnotations or `[OptionsValidator]` uses, so the async validators and the SYSLIB1205 change don't apply. The options classes have only settable, bindable properties, so `[ConfigurationIgnore]` has nothing to do.
10. **`ChangeToken.OnChange` async overloads; `PhysicalFilesWatcher` validation** ([breaking change](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/physicalfileswatcher-validates-root-path)). There is no `ChangeToken` use. `LocalSettings` reloads through the host's file provider, whose root (the content root) always exists. The `/workspace` `PhysicalFileProvider` (`src/Read2Me.App/Startup.cs:149`) serves static files and doesn't watch.
11. **System.Text.Json**. `InferClosedTypePolymorphism` (libraries, "Polymorphism") uses the simple type name as the discriminator ([polymorphism docs](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/polymorphism)), so it would emit `CreateCharacterCommand` where the wire says `CreateCharacter`. It also can't overwrite `folderId` from the route the way `src/Read2Me.App/Api/BookCommandJson.cs:50-81` does, and the OpenAPI transformer describes the current map (ADR 0017). The hand-rolled map stays. The other additions don't apply here. Unions and F# unions are unused. `JsonNamingPolicy.PascalCase` isn't needed because `ApiJson` (`src/Read2Me.App/Api/ApiJson.cs:19-23`) keeps C# names by default. There is no `[JsonIgnore]` to lift to type level. The init-only-initializer fix applies to the source generator, and we use reflection (no `JsonSerializerContext`). The `Utf8JsonWriter.Reset` reuse in `src/Read2Me.Services/Llm/OpenAiRequestBuilder.cs:26` would save one allocation per LLM request, which is negligible.
12. **Generic `[LoggerMessage]`**. There is no `[LoggerMessage]` or `LoggerMessage.Define` anywhere, and logging goes through Serilog. Moving to source-generated logging is a .NET 6 feature, so it is out of version scope.
13. **Channels, `TimeProvider`, queueing**. The .NET 11 pages add no API to `System.Threading.Channels`, `TimeProvider` or `BackgroundService`. `WorkQueue` (`src/Read2Me.Services/Queueing/WorkQueue.cs:332`) and `LiveRelay` (`src/Read2Me.App/Live/LiveRelay.cs:91-95`) need nothing. The `ConcurrentQueue<T>.TryDequeue`/`TryPeek` false-empty fix (runtime, "Reliability fixes") applies without code.
14. **HttpClient factory and resilience**. .NET 11 adds nothing to `IHttpClientFactory` or resilience. Request compression, `ShouldEvictConnection`, `InitialHttp2MaxConcurrentStreams` and the HTTP/2 Windows-auth downgrade don't fit our calls, which are localhost HTTP/1.1 requests to the Infra containers through the factory (`src/Read2Me.App/Configuration/ServiceRegistrationExtensions.cs:193`, `src/Read2Me.App/Startup.cs:54`). The observable HTTP metrics change doesn't affect us: no `MeterListener` reads them.
15. **Compression, archives, streams, Base64**. There is no `System.IO.Compression` or ZIP/TAR code (VersOne.Epub reads the EPUB). Our `MemoryStream`s over `byte[]` use `writable: false` wraps, which don't copy (for example `src/Read2Me.Services/Audio/ParagraphTts/CarrierPrefixTtsClient.cs:82`), so `ReadOnlyMemoryStream` adds nothing. The three `Convert.ToBase64String` calls are fine as they are.
16. **Numerics behaviour changes**. There are no `Math.Round` calls with a digits argument that the change affects, no decimal-to-binary floating-point conversions, no `DateOnly`/`TimeOnly.TryParse`, no `Environment.TickCount`, and no float-to-small-integer casts (WAV handling uses `BinaryPrimitives`, `src/Read2Me.Services/Audio/WavHeader.cs:34-39`). The `Math.Round(ms / 1000, 1)` at `src/Read2Me.Services/Audio/ReferenceLimit.cs:58` can only get more correct.
17. **Other C# 15 features**. There is no `goto` and no flag-to-break-outer-loop pattern for labeled `break`/`continue` to delete. `with(...)` collection arguments and extension indexers are syntax only. Union types could stand in for small result records such as `BodyRead<T>` (`src/Read2Me.App/Api/ApiJson.cs:67`), but that changes the shape without deleting code.
18. **.NET 11 obsoletions**. SYSLIB0063 (`NamedPipeClientStream`), SYSLIB0064 (`RSACryptoServiceProvider.Encrypt/Decrypt(bool)`) and SYSLIB0066 (`IStartupValidator`) are all unused.
19. **Replace CliWrap wholesale**. On its own this swaps one working process wrapper for another without deleting behaviour, and third-party package changes are out of the map's scope. It only has a reason as the way to deliver #3, which is where the triage should decide it.
