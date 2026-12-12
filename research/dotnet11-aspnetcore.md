# ASP.NET Core 11 changes against the host

Research for [#601](https://github.com/deangaddie/ReadToMe/issues/601), on the map [#600](https://github.com/deangaddie/ReadToMe/issues/600).
Checked against `origin/main` at `6a87ecc0` (Update to .NET 11, #598), with `src/Read2Me.App` on `net11.0` and the
Microsoft packages at 11.0.1. Read 2026-12-13.

## Sources

Primary Microsoft sources only:

- **WN**: [What's new in ASP.NET Core in .NET 11](https://learn.microsoft.com/en-us/aspnet/core/release-notes/aspnetcore-11?view=aspnetcore-11.0)
- **BC**: [Breaking changes in ASP.NET Core 11](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/overview?view=aspnetcore-11.0) (22 entries), and the [.NET 11 breaking-changes index](https://learn.microsoft.com/en-us/dotnet/core/compatibility/11) for the hosting entries
- **MIG**: [Migrate from ASP.NET Core in .NET 10 to .NET 11](https://learn.microsoft.com/en-us/aspnet/core/migration/100-to-110?view=aspnetcore-11.0)
- **CSRF**: [Prevent CSRF attacks in ASP.NET Core, "Automatic CSRF protection"](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-11.0)
- **GH**: [.NET Generic Host in ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/generic-host?view=aspnetcore-11.0) (11.0 version, updated 2026-12-03)
- **RN**: `dotnet/core` release notes: [11.0.0 aspnetcore.md](https://github.com/dotnet/core/blob/main/release-notes/11.0/11.0.0/aspnetcore.md), the preview1 to rc3 `aspnetcore.md` files, and [cve.md](https://github.com/dotnet/core/blob/main/release-notes/11.0/cve.md)
- `dotnet/aspnetcore` pull requests, where a claim needed the code behind it: [#64539](https://github.com/dotnet/aspnetcore/pull/64539) (filters on binding failure), [#64562](https://github.com/dotnet/aspnetcore/pull/64562) (file result schemas), [#67373](https://github.com/dotnet/aspnetcore/pull/67373) (nullable enum coverage)

## Verdict

**0 keep, 29 drop.** ASP.NET Core 11 deprecates nothing the host uses. The host had already absorbed the two
breaking changes that reach it (Microsoft.OpenApi 3.x and OpenAPI 3.2 by default) in #598. The rest either
needs no code change (Kestrel, runtime-async and the 11.0.1 security fixes come free) or misses the bar
against our code.

The finding most likely to be argued at triage is the hosting model (H1). It is a **drop**: .NET 11 obsoletes
nothing in `Host.CreateDefaultBuilder` + `ConfigureWebHostDefaults` + `Startup`. The 11.0 Generic Host page
still shows that exact shape. The one .NET 11 feature that only `WebApplication` gets, automatic CSRF
protection (S1), is weaker than `RequestIsolation`, which already runs ahead of routing. A move would be a
rewrite of `Program.cs`, `Startup.cs` and the E2E fixture for style. The map's "hosting first" ordering rule
therefore has nothing to order.

## Findings

Each finding gives keep or drop, the source, the `file:line` it touches, the size the adoption would be,
and the "what counts" reason it meets or misses.

### Hosting

**H1. Move off `Host.CreateDefaultBuilder` + `ConfigureWebHostDefaults` + `Startup` to `WebApplication`: drop.**
Sources: GH; MIG; BC; the .NET 10 obsoletion [WebHostBuilder, IWebHost, and WebHost are obsolete](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/10/webhostbuilder-deprecated?view=aspnetcore-10.0).
Applies to `src/Read2Me.App/Program.cs:62-69`, `src/Read2Me.App/Startup.cs:23-135`, and
`src/Read2Me.E2eTests/Infrastructure/E2eAppFixture.cs:83-110`, which mirrors `CreateHostBuilder`. Size M.
- Not deprecated. Neither BC nor MIG has a hosting entry. .NET 10 obsoleted only `WebHostBuilder`, `IWebHost`
  and `WebHost` (ASPDEPR004/008), which the host doesn't use; the build is green under `TreatWarningsAsErrors`.
  The 11.0 Generic Host page still says: "For an HTTP workload, call the `ConfigureWebHostDefaults` method
  after the `CreateDefaultBuilder` method", with `webBuilder.UseStartup<Startup>()` as its sample.
- Not "the way from now on" as a .NET 11 change. GH says the templates create `WebApplicationBuilder` /
  `WebApplication`, but the templates have done so since .NET 6. That shift isn't .NET 11's, and the map rules
  out a .NET 10-or-earlier catch-up.
- What .NET 11 adds only to `WebApplication` is the auto-injected CSRF middleware (CSRF: "registered
  automatically by `WebApplication.CreateBuilder`"). S1 shows it adds nothing over `RequestIsolation`.
- Meets no reason: no behaviour, security or performance gain, and no code goes. It would swap one
  bootstrap shape for another across three files.

**H2. `IHost.Run` now throws when a `BackgroundService` fails: drop (no change needed).**
Source: [IHost.RunAsync and IHost.StopAsync throw when a BackgroundService fails](https://learn.microsoft.com/en-us/dotnet/core/compatibility/extensions/11/ihost-runasync-stopasync-throw-backgroundservice-failure)
(Extensions, behavioural; the affected APIs include the synchronous `Run`). Applies to `Program.cs:31-40`
(`host.Run()` inside `try`/`finally` with no `catch`), and to the two `BackgroundService`s
`Queueing/QueueWorker.cs:18` and `Services/SetupCheck/SetupCheckAtStart.cs:7`. Size S if anything.
- With the default `StopHost`, a failing `ExecuteAsync` used to stop the host with exit code 0. Now `Run`
  rethrows, so the process exits non-zero, and `finally` still flushes Serilog. Microsoft's recommended
  action is "do nothing". The host's own logger has already written the failure through Serilog.
- `E2eAppFixture.StopHostAsync` (`E2eAppFixture.cs:133`) can now throw on teardown after a background failure,
  which makes the test fail rather than pass. That is better than before.
- Overlaps #603 (Microsoft.Extensions). Recorded here only because it reaches `Program.cs`.

### Security and request isolation

**S1. Automatic CSRF protection (Fetch Metadata), "the recommended defense" going forward: drop.**
Sources: MIG "Automatic CSRF protection"; CSRF "Automatic CSRF protection in ASP.NET Core"; RN preview6.
Applies to `src/Read2Me.App/Api/RequestIsolation.cs:32-55` (the middleware) and `:136-147` (`Allows`),
`Startup.cs:83-88`. Size M if it replaced ours.
The rules look like ours (`same-origin`/`none` pass, other `Sec-Fetch-Site` values fail, `Origin` as the
fallback, neither header passes), but the built-in protection is weaker in each way that matters to a host
without authentication:
- **It enforces only on form consumers.** CSRF: "an endpoint that never reads form data runs even when the
  verdict is invalid ... a JSON API endpoint ... isn't rejected automatically." Almost every `/api` write here
  binds JSON. `RequestIsolation` refuses every non-navigation cross-site request to `/api`, `/hubs`,
  `/workspace`, `/audio-preview` and `/preview-source`, `GET` included.
- **Safe methods always pass.** `GET` into an `<object>`/`<embed>` and the hub's negotiate and WebSocket
  upgrade aren't covered. Ours refuses them.
- **Its `Origin` fallback compares against the request's own `scheme://host[:port]`.** Ours compares against
  the bound addresses plus the dev server and `RequestIsolation:AdditionalOrigins`. A rebound hostname
  matches its own `Host` header; it doesn't match our list.
- **It is auto-injected only by `WebApplication.CreateBuilder`**, so this host doesn't get it at all (H1).

Nothing to adopt. Triage may want one line in `docs/agents/api/README.md` ("Request isolation") noting that
.NET 11's automatic CSRF protection doesn't replace `RequestIsolation` and why, so nobody "simplifies" onto
it later. That is a docs call, not an implementation issue.

**S2. `.DisableAntiforgery()` now also opts out of the automatic CSRF middleware: drop.**
Source: CSRF ("Calling `.DisableAntiforgery()` ... opts that endpoint out of *both*"). Applies to
`Api/VoiceEndpoints.cs:75` and `Api/ProviderSettingsEndpoints.cs:72`. Size S.
Both handlers bind `HttpRequest` and call `ReadFormAsync` (`VoiceEndpoints.cs:166-168`,
`ProviderSettingsEndpoints.cs:147-149`, `Api/UploadedFile.cs:50`). No `IFormFile`/`[FromForm]` parameter
gives them antiforgery metadata, and the host runs no antiforgery or CSRF middleware, so both calls do
nothing today. They came in with the front-end commits `928c4bcc` and `c99177ed`, not with .NET 11.
Deleting them is a two-line cleanup that predates this map, so it falls outside its version scope. Triage
may still fold it into any issue that touches those files.

**S3. Kestrel tightens HTTP protocol compliance: drop (no change needed).**
Source: [BC: Kestrel tightens HTTP protocol compliance](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/kestrel-strict-protocol-compliance?view=aspnetcore-11.0).
The host has no Kestrel configuration (no `ConfigureKestrel` and no `Kestrel` section in `appsettings*.json`).
It serves HTTP/1.1 on loopback to browsers, curl and the Bun dev proxy (`src/Read2Me.Web/dev.ts`), and none
of them send both `Content-Length` and `Transfer-Encoding`. The request-smuggling mitigation comes free.

**S4. ASP.NET Core 11.0.1 security fixes (15 ASP.NET Core CVEs, mostly DoS): drop here, belongs to #604.**
Source: RN `cve.md`. The fixes ship in the shared framework (Microsoft.AspNetCore.App 11.0.1), which the
host gets from whatever runtime is installed. CI installs `11.0.x` (`.github/workflows/ci.yml:32-34`), and
`global.json` allows `latestFeature`. Whether dev machines and CI actually run 11.0.1 is an SDK and tooling
question (#604).

**S5. Negotiate TLS channel binding, `ITlsConnectionFeature` channel-binding tokens, HttpSys hardening,
Identity `TimeProvider`, passkeys, OIDC `max_age`, SignalR authentication refresh, Device Bound Sessions: drop.**
Source: WN "Authentication and authorization"; BC. The host has no authentication, no Identity, no HttpSys
and no TLS client authentication.

### Minimal APIs, filters and validation

**M1. Endpoint filters observe parameter-binding failures: drop (no change for us).**
Sources: WN "Endpoint filters observe parameter-binding failures"; [dotnet/aspnetcore#64539](https://github.com/dotnet/aspnetcore/pull/64539).
Applies to the filters at `Api/HistorySteps.cs:40,65`, `Api/StepReads.cs:60,138` and
`Api/SetupCheckRefusal.cs:24`.
The PR shows the pre-11 code already ran the filter pipeline on a param-check failure whenever
`FilterFactories.Count > 0` ("If filters have been registered ... do not return from the invocation to allow
the filters to run"). The change only switches that test to "a filter pipeline was built", which fixes a
factory that returns `next` unchanged. Every filter here is an `AddEndpointFilter` delegate that builds the
pipeline, so behaviour is unchanged. The handler still isn't invoked on a failure. The app runs in
Development (`Properties/launchSettings.json`), where `ThrowOnBadRequest` still throws to the exception page
before any filter runs.

**M2. Async validation (`AsyncValidationAttribute`, `IAsyncValidatableObject`), validation localization,
validation attributes no longer experimental (ASP0029): drop.**
Sources: WN "Async validation for Minimal APIs", "Validation localization is built in"; MIG "Upgrade from
the experimental `ValidatableTypeAttribute`". The host doesn't call `AddValidation()` and has no `ASP0029`
suppression. Its domain refusals answer 409/422 by Refusal kind (`docs/agents/api/README.md`, "Refused
mutations"), which a validation 400 would break. Adopting validation at all would be a .NET 10 catch-up,
which the map excludes.

**M3. `[ShortCircuit]` attribute: drop.** Source: WN. It is the attribute form of the existing
`ShortCircuit()` convention, which the host doesn't use. Nothing after routing costs enough to skip, and
`RequestIsolation`/`SecurityHeaders` run before routing (`Startup.cs:62,88,117`) whatever short-circuits.
Style only.

**M4. C# union types in JSON bodies, OpenAPI `anyOf` and the SignalR `JsonHubProtocol`: drop.**
Source: WN "C# union types". The two polymorphic contracts here are discriminated: `BookCommand` is a `oneOf`
on `type` (`Api/BookCommandContractTransformer.cs`, ADR 0017), and the live hub's families are keyed by
method (`Live/LiveContractTransformer.cs`). WN: "union cases don't carry a `$type` discriminator", so a union
would drop the discriminator the web client switches on. The `Results<...>` return types are already
compiler-checked unions of `IResult`s. No code goes.

### OpenAPI (ADR 0017)

**O1. Microsoft.OpenApi upgraded to 3.x: drop (done in #598).** Sources: BC; MIG "Microsoft.OpenApi
upgraded to 3.x". #598 already moved the three transformers to concrete `OpenApiMediaType` values
(`BookCommandContractTransformer.cs`, `ProblemResponseTransformer.cs`, `VoiceEndpoints.cs`).

**O2. `OpenApiVersion` defaults to `OpenApi3_2`: drop (done in #598).** Source:
[BC: OpenApiVersion defaults to OpenApi3_2](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/openapi-version-default-3-2?view=aspnetcore-11.0).
`src/Read2Me.Web/src/app/api/openapi.json:9217` reads `"openapi": "3.2.0"`, and #598 left `schema.d.ts`
unchanged. `OpenApiContractTests.CanonicalDocumentAsync` (`src/Read2Me.E2eTests/Tests/OpenApiContractTests.cs:45-48`)
serializes in whatever version the options carry, so nothing is pinned to undo.

**O3. File result types (`FileContentHttpResult`, `FileStreamHttpResult`, `FileStreamResult`) described as
binary: drop.** Sources: WN "Describe binary file responses", "File stream result types appear";
[#64562](https://github.com/dotnet/aspnetcore/pull/64562). Applies to `.Produces<Stream>(...)` at
`Api/AssemblyEndpoints.cs:52`, `PronunciationEndpoints.cs:108`, `SeriesEndpoints.cs:40` and
`VoiceEditorEndpoints.cs:50,59`. Both WN and the PR still need an explicit `.Produces<T>(contentType: ...)`:
the new types are only new `T`s, and `Stream` already gives `format: binary` (the `Stream` component in
`openapi.json`). The handlers return `PhysicalFileHttpResult` (`AssemblyEndpoints.cs:73`,
`SeriesEndpoints.cs:136`) or `TypedResults.Bytes`, and #64562 doesn't add `PhysicalFileHttpResult`. Swapping
`Stream` for a result type would be style.

**O4. Non-body enum parameters keep C# member names under a naming policy: drop.** Source: WN "OpenAPI
schemas better match ASP.NET Core behavior". `ApiJson` uses
`JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: false)` (`Api/ApiJson.cs:22`), so body and
non-body names were already the same PascalCase member names (ADR 0017, enums take one wire form).

**O5. `EnumSchemaTransformer` (drops `null` from a shared enum component): drop, still needed.**
`Api/EnumSchemaTransformer.cs:14-28`. Nothing in WN, BC or RN changes it. The only .NET 11 work on nullable
enums, [#67373](https://github.com/dotnet/aspnetcore/pull/67373), adds tests asserting that the enum values
*include* `null`, which is the behaviour the transformer exists to undo.

**O6. Array schema IDs (`stringArray`, `TodoArray`) and multiple `Produces` per status code: drop.**
Sources: WN; [BC: OpenAPI document includes all ProducesResponseType entries per status code](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/openapi-multiple-produces-per-status?view=aspnetcore-11.0).
No endpoint declares two `Produces` for one status. `SeriesEndpoints.cs:40` is one call with three content
types. #598's regenerated `openapi.json` changed only the version and tag order, so neither change reached the
contract.

**O7. OpenAPI server URL without a trailing slash: drop.** Source: BC. The canonical contract drops `servers`
(`OpenApiContractTests.cs:50`).

**O8. `[Obsolete]` maps to `deprecated: true`: drop.** Source: WN "OpenAPI reflects obsolete APIs". No
endpoint, DTO or property carries `[Obsolete]`. The command endpoint's two older answers (ADR 0007) are kept
behaviour, not deprecated members. Worth remembering when one is next retired.

**O9. `OpenApiGenerationEnvironment` for build-time document generation: drop.** Source: WN "Select an
environment for build-time OpenAPI document generation". ADR 0017 rejected build-time generation because it
"runs `Program.Main` and migrates the configured Workspace, and would force the web check after the .NET build
anyway". An environment name covers neither reason without extra code in `Program.cs`, and the in-proc
`OpenApiContractTests` path works.

**O10. HTTP `QUERY` operations; Server-Sent Events `itemSchema` in OpenAPI 3.2: drop.** Source: WN. The host
maps no `QUERY` endpoint, and its streaming goes over SignalR, not `TypedResults.ServerSentEvents`.

### SignalR (`Live/`, `/hubs/live`)

**R1. Cancel hub invocations from the client: drop.** Source: WN "Cancel hub invocations from the client".
The `LiveHub` methods (`Live/LiveHub.cs:40-94`: `JoinProject`, `LeaveProject`, `JoinStream`, `LeaveStream`,
`GetSnapshot`) are short and take no `CancellationToken`. Long work runs in coordinators started from
endpoints and reports over the relay. WN describes the feature for the .NET client's `InvokeAsync`; the web
app uses the TypeScript client.

**R2. Connection tokens bound to their originating hub mapping (11.0.0 fix): drop (free).** Source: RN
11.0.0 "SignalR". The host maps one hub (`Live/LiveServiceCollectionExtensions.cs:39`).

### Static files and `/app`

**F1. No ASP.NET Core 11 change to static files.** WN, BC and RN have no static-file or `MapStaticAssets`
entry. `UseStaticFiles` with `ApplySpaBundleCaching` (`Startup.cs:93-96,137-170`) and the `/workspace` mount
(`Startup.cs:143-159`) are untouched. `MapStaticAssets` (fingerprinting and cache headers) is .NET 9, so a
catch-up the map excludes. Listed so triage knows the area was checked.

### Free, nothing to do

**P1. Runtime-async in the shared-framework libraries: drop (free).** Source: WN "Runtime-async enabled for
shared framework libraries": "apps targeting `net11.0` automatically benefit". No API change.

**P2. Kestrel HTTP/1.1 parser non-throwing path, HTTP/3 early processing, trailer-header timeouts: drop
(free).** Source: WN "Performance improvements", "Kestrel applies trailer header timeouts". No code.

**P3. Zstandard compression, `Vary: Accept-Encoding` always, output-cache `IOutputCachePolicyProvider`,
rate-limiter `Retry-After`, ConcurrencyLimiter removed: drop.** Sources: WN; BC. The host uses none of
response compression, output caching, rate limiting or ConcurrencyLimiter (no `UseResponseCompression`,
`AddOutputCache`, `AddRateLimiter` in `src/Read2Me.App`). A loopback host gains nothing from compression.

**P4. Hosting emits OpenTelemetry HTTP semantic-convention tags by default: drop.** Source:
[BC: http-activity-otel-semconv](https://learn.microsoft.com/en-us/aspnet/core/breaking-changes/11/http-activity-otel-semconv?view=aspnetcore-11.0).
The host has no OpenTelemetry, no `ActivityListener` and no `UseSerilogRequestLogging`, so nothing reads the
tags.

**P5. Blazor, QuickGrid, MVC compatibility options, ImageTagHelper, `ModelMetadataIdentity`, gRPC Swagger,
WebAssembly env vars, SqlClient AD auth: drop.** Sources: WN; BC. The host has no Blazor, MVC, Razor, gRPC or
SQL Server (ADR 0014: the UI is the Bun web app).

## For triage

- Nothing here becomes a `ready-for-agent` issue on its own. If triage agrees, #605 can close with a short
  resolution pointing here, and with no hosting issue the map's hosting-first ordering rule lapses.
- Two optional low-cost items are outside the version scope, so they are triage's call: the dead
  `.DisableAntiforgery()` calls (S2), and a docs line saying why .NET 11's automatic CSRF protection doesn't
  replace `RequestIsolation` (S1).
- Hand-offs: H2 belongs to #603 (Microsoft.Extensions) and S4 to #604 (SDK, CI runtime version).
