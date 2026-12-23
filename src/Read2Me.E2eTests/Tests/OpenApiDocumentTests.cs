using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Read2Me.App.Api;
using Read2Me.App.Live;
using Read2Me.E2eTests.Infrastructure;

namespace Read2Me.E2eTests.Tests;

/// <summary>
/// Rules over the host's OpenAPI document (#166, #168): enums go on the wire as their member names
/// only, never as integers and never with <c>null</c> as a member (a nullable property is nullable
/// where it is used, not in the enum), and a number is a number, not <c>number | string</c>.
/// </summary>
public class OpenApiDocumentTests(E2eAppFixture app) : IClassFixture<E2eAppFixture>
{
    private async Task<JsonObject> DocumentAsync() =>
        JsonNode.Parse(await OpenApiContractTests.CanonicalDocumentAsync(app.Services))!.AsObject();

    /// <summary>Every schema object in the document with its JSON path.</summary>
    private static IEnumerable<(string Path, JsonObject Schema)> Objects(JsonNode? node, string path = "$")
    {
        switch (node)
        {
            case JsonObject obj:
                yield return (path, obj);
                foreach (var (key, child) in obj)
                foreach (var found in Objects(child, $"{path}.{key}"))
                    yield return found;
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                foreach (var found in Objects(array[i], $"{path}[{i}]"))
                    yield return found;
                break;
        }
    }

    private static IEnumerable<string> Types(JsonObject schema) => schema["type"] switch
    {
        JsonValue single => [single.GetValue<string>()],
        JsonArray many => many.Select(t => t!.GetValue<string>()),
        _ => [],
    };

    [Fact]
    public async Task No_enum_is_integer_valued()
    {
        var offenders = Objects(await DocumentAsync())
            .Where(o => o.Schema["enum"] is JsonArray values
                        && (Types(o.Schema).Contains("integer")
                            || values.Any(v => v is JsonValue value && value.GetValueKind() == System.Text.Json.JsonValueKind.Number)))
            .Select(o => o.Path)
            .ToList();

        Assert.True(offenders.Count == 0, "Integer-valued enums:\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public async Task No_enum_component_includes_null()
    {
        var schemas = (await DocumentAsync())["components"]?["schemas"]?.AsObject() ?? [];
        var offenders = schemas
            .Where(s => s.Value?["enum"] is JsonArray values && values.Any(v => v is null))
            .Select(s => s.Key)
            .ToList();

        Assert.True(offenders.Count == 0, "Enum components with a null member:\n  " + string.Join("\n  ", offenders));
    }

    [Fact]
    public async Task No_number_also_reads_as_a_string()
    {
        var offenders = Objects(await DocumentAsync())
            .Where(o => Types(o.Schema).ToList() is var types
                        && (types.Contains("integer") || types.Contains("number"))
                        && types.Contains("string"))
            .Select(o => o.Path)
            .ToList();

        Assert.True(offenders.Count == 0, "Numbers that also read as strings:\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// A property that isn't a constructor parameter is on every answer, so the document makes it required
    /// (#175, #176), not optional as it would be by default: a computed get-only one, and every property of
    /// a settable class such as a settings entity, nullable or not.
    /// </summary>
    [Theory]
    [InlineData("ProjectSummary", "audioPercent")]
    [InlineData("AttributionQueueSnapshot", "isBusy")]
    [InlineData("LlmConfigRequest", "baseUrl")]
    [InlineData("LlmConfigRequest", "temperature")]
    [InlineData("AppTheme", "background")]
    public async Task An_always_written_property_is_required(string component, string property)
    {
        var schema = (await DocumentAsync())["components"]!["schemas"]![component]!;

        Assert.NotNull(schema["properties"]?[property]);
        Assert.Contains(property, schema["required"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    /// <summary>
    /// A response record's constructor parameters carry no defaults, so every field the serializer writes
    /// reads required (#168, #177), nullable or not; a <c>= null</c> default would make it optional.
    /// </summary>
    [Theory]
    [InlineData("SettingsFieldDto", "min")]
    [InlineData("SettingsFieldDto", "options")]
    [InlineData("SettingsFieldDto", "default")]
    [InlineData("SettingsFieldDto", "help")]
    [InlineData("SettingsOptionDto", "label")]
    [InlineData("StepCatalogEntryDto", "defaults")]
    [InlineData("SetupCheckReport", "fullRun")]
    [InlineData("SetupCheckRow", "rerun")]
    [InlineData("SetupFixHint", "link")]
    [InlineData("SetupFixHint", "copy")]
    [InlineData("SetupCheckReport", "putBack")]
    public async Task A_response_field_is_required(string component, string property)
    {
        var schema = (await DocumentAsync())["components"]!["schemas"]![component]!;

        Assert.NotNull(schema["properties"]?[property]);
        Assert.Contains(property, schema["required"]!.AsArray().Select(r => r!.GetValue<string>()));
    }

    /// <summary>
    /// Every <c>/api/</c> operation states the failure rule: a <c>default</c> response of
    /// <c>ProblemDetails</c> as <c>application/problem+json</c> (#168).
    /// </summary>
    [Fact]
    public async Task Every_api_operation_has_a_default_problem_response()
    {
        var offenders = Operations(await DocumentAsync())
            .Where(o => o.Operation["responses"]?["default"]?["content"]?["application/problem+json"]?["schema"]?["$ref"]
                ?.GetValue<string>() != "#/components/schemas/ProblemDetails")
            .Select(o => o.Key)
            .ToList();

        Assert.True(offenders.Count == 0, "Operations without a default problem response:\n  " + string.Join("\n  ", offenders));
    }

    /// <summary>
    /// A 2xx answer under <c>/api/</c> declares its content (#168): a JSON body from a <c>Results&lt;&gt;</c>
    /// union, or a file's content type. Only a 204, or a bare 202, has no body by design;
    /// an untyped <c>IResult</c> handler shows as a 200 with no content, and fails here.
    /// </summary>
    [Fact]
    public async Task Every_2xx_api_response_declares_its_content()
    {
        var undeclared = Operations(await DocumentAsync())
            .Where(o => o.Operation["responses"]?.AsObject() is { } responses
                        && responses.Any(r => r.Key.StartsWith('2') && r.Key is not ("202" or "204") && r.Value?["content"] is null))
            .Select(o => o.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.True(undeclared.Count == 0,
            "Operations answering 2xx with undeclared content (return a Results<> union):\n  " + string.Join("\n  ", undeclared));
    }

    /// <summary>
    /// The hub's contract is in the document (#238): every <see cref="ILiveClient"/> payload and every
    /// <see cref="LiveHub"/> answer is a component, and <c>LiveMessageMap</c> maps exactly the
    /// <c>[HubMethodName]</c> families to their payloads.
    /// </summary>
    [Fact]
    public async Task Every_hub_payload_and_answer_is_a_component()
    {
        var schemas = (await DocumentAsync())["components"]!["schemas"]!.AsObject();

        var missing = HubPayloads().Concat(HubAnswers()).Select(t => t.Name).Where(n => !schemas.ContainsKey(n)).ToList();

        Assert.True(missing.Count == 0, "Hub types with no component:\n  " + string.Join("\n  ", missing));
    }

    [Fact]
    public async Task The_live_message_map_lists_exactly_the_hub_families()
    {
        var map = (await DocumentAsync())["components"]!["schemas"]!["LiveMessageMap"]!["properties"]!.AsObject();

        var expected = typeof(ILiveClient).GetMethods().ToDictionary(
            m => m.GetCustomAttribute<HubMethodNameAttribute>()!.Name,
            m => $"#/components/schemas/{m.GetParameters().Single().ParameterType.Name}");
        Assert.Equal(
            expected.OrderBy(e => e.Key, StringComparer.Ordinal),
            map.Select(p => KeyValuePair.Create(p.Key, p.Value!["$ref"]!.GetValue<string>())).OrderBy(e => e.Key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_hub_method_enum_lists_the_methods_a_client_invokes()
    {
        var methods = (await DocumentAsync())["components"]!["schemas"]!["LiveHubMethod"]!["enum"]!.AsArray()
            .Select(m => m!.GetValue<string>());

        Assert.Equal(["GetSnapshot", "JoinProject", "JoinStream", "LeaveProject", "LeaveStream"], methods.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Every book command is in the document (#328): the commands operation's body is <c>BookCommand</c>,
    /// a <c>oneOf</c> over exactly the names <see cref="BookCommandJson"/> binds, each member carrying its
    /// own <c>type</c> as a single-value enum and no <c>folderId</c> (the route owns it).
    /// </summary>
    [Fact]
    public async Task The_book_command_union_lists_exactly_the_bound_commands()
    {
        var document = await DocumentAsync();
        var schemas = document["components"]!["schemas"]!.AsObject();

        var body = document["paths"]!["/api/projects/{folder}/commands"]!["post"]!["requestBody"]!["content"]!["application/json"]!["schema"]!;
        Assert.Equal("#/components/schemas/BookCommand", body["$ref"]!.GetValue<string>());

        var union = schemas["BookCommand"]!;
        Assert.Equal("type", union["discriminator"]!["propertyName"]!.GetValue<string>());
        var members = union["oneOf"]!.AsArray().Select(m => m!["$ref"]!.GetValue<string>()["#/components/schemas/".Length..]).ToList();
        var mapping = union["discriminator"]!["mapping"]!.AsObject()
            .ToDictionary(m => m.Key, m => m.Value!.GetValue<string>()["#/components/schemas/".Length..]);

        Assert.Equal(BookCommandJson.Names.Order(StringComparer.Ordinal), mapping.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(members.Order(StringComparer.Ordinal), mapping.Values.Order(StringComparer.Ordinal));

        foreach (var (name, component) in mapping)
        {
            var member = schemas[component]!;
            Assert.Equal([name], member["properties"]!["type"]!["enum"]!.AsArray().Select(v => v!.GetValue<string>()));
            Assert.Contains("type", member["required"]!.AsArray().Select(r => r!.GetValue<string>()));
            Assert.Null(member["properties"]!["folderId"]);
        }
    }

    /// <summary>
    /// A command parameter without a default is required, nullable or not; one with a default is optional
    /// (#328), as <see cref="BookCommandJson"/> binds them.
    /// </summary>
    [Theory]
    [InlineData("SetItemCharacterCommand", "characterId", true)]
    [InlineData("SetParagraphCharacterCommand", "characterId", true)]
    [InlineData("SetParagraphCharacterCommand", "voiceInstructions", false)]
    [InlineData("ItemAttribution", "voiceInstructions", true)]
    [InlineData("CreateVoiceCommand", "isGenerated", false)]
    [InlineData("InsertNodeCommand", "title", false)]
    [InlineData("SplitAtPartCommand", "newVolumeTitle", true)]
    public async Task A_command_field_is_required_unless_it_has_a_default(string component, string property, bool required)
    {
        var schema = (await DocumentAsync())["components"]!["schemas"]![component]!;

        Assert.NotNull(schema["properties"]?[property]);
        var names = schema["required"]?.AsArray().Select(r => r!.GetValue<string>()) ?? [];
        Assert.Equal(required, names.Contains(property));
    }

    private static IEnumerable<Type> HubPayloads() =>
        typeof(ILiveClient).GetMethods().Select(m => m.GetParameters().Single().ParameterType);

    /// <summary>What <see cref="LiveHub"/>'s client-invoked methods answer with (<c>Task&lt;T&gt;</c> or <c>T</c>).</summary>
    private static IEnumerable<Type> HubAnswers() =>
        typeof(LiveHub).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(m => m.ReturnType)
            .Select(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(Task<>) ? t.GetGenericArguments()[0] : t)
            .Where(t => t != typeof(Task) && t != typeof(void));

    /// <summary>
    /// The request and response types the endpoints declare, the hub's payloads and answers, the book commands, and every type
    /// they reach, have distinct short names (#168, #238): the document names its components by the short CLR name, so two types sharing one would
    /// share one component. The fix is to rename the type that goes on the wire.
    /// </summary>
    [Fact]
    public void No_two_wire_types_share_a_short_name()
    {
        var roots = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText?.StartsWith("/api/", StringComparison.Ordinal) == true)
            .SelectMany(e => e.Metadata.OfType<IProducesResponseTypeMetadata>().Select(m => m.Type)
                .Concat(e.Metadata.OfType<IAcceptsMetadata>().Select(m => m.RequestType)))
            .OfType<Type>()
            .Concat(HubPayloads())
            .Concat(HubAnswers())
            .Concat(BookCommandJson.Commands.Values);

        var seen = new HashSet<Type>();
        foreach (var root in roots)
            Walk(root, seen);

        var collisions = seen
            .GroupBy(t => t.Name, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(t => t.FullName))}")
            .ToList();

        Assert.True(collisions.Count == 0, "Wire types sharing a short name:\n  " + string.Join("\n  ", collisions));
    }

    /// <summary>
    /// Adds <paramref name="type"/> and the types its public properties, elements and type arguments reach.
    /// System types are leaves and aren't recorded; framework types are recorded but not walked.
    /// </summary>
    private static void Walk(Type type, HashSet<Type> seen)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            type = underlying;
        if (type.IsArray)
        {
            Walk(type.GetElementType()!, seen);
            return;
        }
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
                Walk(argument, seen);
            if (InNamespace(type, "System"))
                return;
        }
        if (type.IsPrimitive || InNamespace(type, "System") || !seen.Add(type))
            return;
        if (!InNamespace(type, "Read2Me") || type.IsEnum)
            return;
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            Walk(property.PropertyType, seen);
    }

    private static bool InNamespace(Type type, string root) =>
        type.Namespace?.StartsWith(root, StringComparison.Ordinal) == true;

    /// <summary>Every <c>/api/</c> operation, keyed <c>"GET /api/…"</c>.</summary>
    private static IEnumerable<(string Key, JsonObject Operation)> Operations(JsonObject document) =>
        from path in document["paths"]!.AsObject()
        where path.Key.StartsWith("/api/", StringComparison.Ordinal)
        from operation in path.Value!.AsObject()
        where operation.Value is JsonObject { } op && op.ContainsKey("responses")
        select ($"{operation.Key.ToUpperInvariant()} {path.Key}", operation.Value!.AsObject());
}
