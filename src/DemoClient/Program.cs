using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

Console.OutputEncoding = Encoding.UTF8;
var root = FindRoot();
#if DEBUG
const string configuration = "Debug";
#else
const string configuration = "Release";
#endif
var serverDll = Path.Combine(root, "src", "RepoTools", "bin", configuration, "net11.0", "RepoTools.dll");
var project = Path.Combine(root, "src", "DemoApp", "DemoApp.csproj");
var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
var jsonOptions = new JsonSerializerOptions { WriteIndented = true };
var structuredOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web)
{
    RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
};

try
{
    if (!File.Exists(serverDll))
        throw new InvalidOperationException("Server-DLL fehlt. Zuerst die gesamte Solution bauen.");
    if (args.Contains("--smoke"))
    {
        await Smoke();
        return 0;
    }
    Console.WriteLine("RepoTools – MCP-Demo ohne Sprachmodell");
    Console.WriteLine($"Ziel: {project}");
    Console.WriteLine("Der Client startet den stdio-Server als eigenen Prozess.");
    await using var client = await Connect(project, true);
    while (true)
    {
        Console.WriteLine("\n1 Tools/Schemas | 2 Deklarationen | 3 Build Release | 4 Ungueltiger Parameter | 5 Build gesperrt | 0 Ende");
        Console.Write("> ");
        switch (Console.ReadLine()?.Trim())
        {
            case "1":
                foreach (var tool in await client.ListToolsAsync())
                {
                    Console.WriteLine($"\n{tool.Name}: {tool.Description}");
                    Console.WriteLine(JsonSerializer.Serialize(tool.ProtocolTool, jsonOptions));
                }
                break;
            case "2": Show(await Invoke(client, "get_project_declarations")); break;
            case "3": Show(await Invoke(client, "build_project", "Release")); break;
            case "4": Show(await Invoke(client, "build_project", "Anything")); break;
            case "5":
                await using (var locked = await Connect(project, false))
                    Show(await Invoke(locked, "build_project", "Release"));
                break;
            case "0": case null: return 0;
            default: Console.WriteLine("Bitte 0 bis 5 waehlen."); break;
        }
    }
}
catch (Exception exception)
{
    Console.Error.WriteLine($"FEHLER: {exception.Message}");
    return 1;
}

async Task<McpClient> Connect(string target, bool allowBuild)
{
    var transport = new StdioClientTransport(new StdioClientTransportOptions
    {
        Name = "RepoTools Demo",
        Command = dotnet,
        Arguments = [serverDll],
        WorkingDirectory = root,
        EnvironmentVariables = new Dictionary<string, string?>
        {
            ["MCP_PROJECT"] = target,
            ["MCP_ALLOW_BUILD"] = allowBuild ? "true" : "false"
        }
    });
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
    return await McpClient.CreateAsync(transport, cancellationToken: timeout.Token);
}

async Task<CallToolResult> Invoke(McpClient client, string name, string? value = null)
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(80));
    return await client.CallToolAsync(name,
        value is null ? new Dictionary<string, object?>() : new() { ["configuration"] = value },
        cancellationToken: timeout.Token);
}

void Show(CallToolResult result)
{
    Console.WriteLine($"\nMCP-Tool-Fehler: {result.IsError is true}");
    Console.WriteLine(JsonSerializer.Serialize(result, jsonOptions));
}

async Task Smoke()
{
    int checks = 0;
    void Check(bool condition, string description, string expected, string actual)
    {
        if (!condition)
            throw new InvalidOperationException($"Test fehlgeschlagen: {description}\n  Soll: {expected}\n  Ist:  {actual}");
        Console.WriteLine("PASS " + description);
        checks++;
    }
    // Veroeffentlichte Ausgabeschemas; strukturierte Ergebnisse muessen ihnen entsprechen.
    var schemas = new Dictionary<string, JsonElement>();
    await using (var client = await Connect(project, true))
    {
        string[] toolNames = ["build_project", "get_project_declarations"];
        var listed = await client.ListToolsAsync();
        foreach (var tool in listed)
            schemas[tool.Name] = JsonSerializer.SerializeToElement(tool.ProtocolTool.OutputSchema);
        var tools = listed.Select(t => t.Name).Order().ToArray();
        Check(tools.SequenceEqual(toolNames), "Tool-Erkennung ueber stdio",
            string.Join(", ", toolNames), string.Join(", ", tools));

        // Reihenfolge egal, Anzahl und Bedingungen exakt: zweimal Nullable, einmal mit Gruppenbedingung.
        string[] expected = [
            Describe(new("OutputType", "Exe", null, null)),
            Describe(new("TargetFramework", "net11.0", null, null)),
            Describe(new("LangVersion", "15.0", null, null)),
            Describe(new("Nullable", "enable", null, null)),
            Describe(new("Nullable", "enable", null, "'$(Configuration)' == 'Release'"))];
        var declarations = await Invoke(client, "get_project_declarations");
        string[] actual = declarations.IsError is true ? [] :
            Structured<DeclarationsDto>(declarations).Properties.Select(Describe).Order().ToArray();
        var declarationErrors = SchemaErrors(schemas, "get_project_declarations", declarations);
        Check(declarations.IsError is not true && actual.SequenceEqual(expected.Order()) && declarationErrors.Length == 0,
            "Projektdeklarationen", string.Join("; ", expected.Order()) + " | schemakonform",
            declarations.IsError is true ? Error(declarations) : string.Join("; ", actual) + Listed(declarationErrors));

        var build = await Invoke(client, "build_project", "Release");
        var report = build.IsError is true ? null : Structured<BuildReportDto>(build);
        var buildErrors = SchemaErrors(schemas, "build_project", build);
        Check(report is { ExitCode: 0 } && buildErrors.Length == 0, "Erfolgreicher Release-Build",
            "isError=false, BuildReport.ExitCode=0, schemakonform", Summary(build, report) + Listed(buildErrors));

        var invalid = await Invoke(client, "build_project", "Anything");
        Check(invalid.IsError is true && Text(invalid).Contains("configuration muss Debug oder Release sein."),
            "Konfiguration abweisen", "isError=true, Meldung 'configuration muss Debug oder Release sein.'", Error(invalid));
    }
    await using (var locked = await Connect(project, false))
    {
        var denied = await Invoke(locked, "build_project", "Release");
        Check(denied.IsError is true && Text(denied).Contains("Builds sind serverseitig deaktiviert."),
            "Serverseitige Build-Sperre", "isError=true, Meldung 'Builds sind serverseitig deaktiviert.'", Error(denied));
    }

    // Separate Wegwerfdateien: Die eigentliche DemoApp bleibt unveraendert.
    var temp = Path.Combine(Path.GetTempPath(), "MCP Demo " + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        var broken = Path.Combine(temp, "Broken.csproj");
        await File.WriteAllTextAsync(broken,
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net11.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(temp, "Failure.cs"), "#error MCP_SMOKE_EXPECTED_ERROR\n");
        // Gleiche SDK-Auswahl wie fuer den Server, auch wenn weitere SDKs installiert sind.
        File.Copy(Path.Combine(root, "global.json"), Path.Combine(temp, "global.json"));
        await Restore(broken);
        await using var client = await Connect(broken, true);
        var result = await Invoke(client, "build_project", "Release");
        var report = result.IsError is true ? null : Structured<BuildReportDto>(result);
        // CS1029 ist die Kennung fuer #error; Code und Marker muessen in derselben Diagnosezeile stehen.
        var resultErrors = SchemaErrors(schemas, "build_project", result);
        Check(report is { ExitCode: not 0 } && resultErrors.Length == 0 && (report.Stdout + "\n" + report.Stderr).Split('\n')
                .Any(line => line.Contains("CS1029") && line.Contains("MCP_SMOKE_EXPECTED_ERROR")),
            "Compilerfehler als BuildReport, einschliesslich Pfad mit Leerzeichen",
            "isError=false, BuildReport.ExitCode!=0, Diagnose CS1029 mit MCP_SMOKE_EXPECTED_ERROR, schemakonform",
            Summary(result, report) + Listed(resultErrors) + (report is null ? "" : "\n" + report.Stdout + report.Stderr));
    }
    finally { Directory.Delete(temp, recursive: true); }
    if (checks != 6) throw new InvalidOperationException($"Erwartet 6 Integrationstests, ausgefuehrt {checks}.");
    Console.WriteLine($"\n{checks} Integrationstests bestanden.");

    static string Describe(DeclarationDto d) =>
        $"{d.Name}={d.Value} [Condition={d.Condition ?? "-"}, Gruppe={d.GroupCondition ?? "-"}]";
    static string Text(CallToolResult result) =>
        string.Join("\n", result.Content.OfType<TextContentBlock>().Select(t => t.Text));
    static string Error(CallToolResult result) => $"isError={result.IsError?.ToString() ?? "-"}, Text='{Text(result)}'";
    static string Summary(CallToolResult result, BuildReportDto? report) => report is null
        ? Error(result) : $"isError={result.IsError?.ToString() ?? "-"}, BuildReport.ExitCode={report.ExitCode}";
    static string Listed(string[] errors) => errors.Length == 0 ? "" : " | Schemaverstoesse: " + string.Join("; ", errors);
}

// Prueft StructuredContent gegen das veroeffentlichte outputSchema des Tools.
// Abgedeckt sind die Schluesselwoerter, die der Server erzeugt: type, required, properties, items.
static string[] SchemaErrors(Dictionary<string, JsonElement> schemas, string tool, CallToolResult result)
{
    if (!schemas.TryGetValue(tool, out var schema) || schema.ValueKind != JsonValueKind.Object)
        return [$"{tool}: kein outputSchema veroeffentlicht"];
    return Validate(schema, JsonSerializer.SerializeToElement(result.StructuredContent), "$").ToArray();

    static IEnumerable<string> Validate(JsonElement schema, JsonElement value, string path)
    {
        if (schema.TryGetProperty("type", out var type))
        {
            string[] types = type.ValueKind == JsonValueKind.Array
                ? type.EnumerateArray().Select(t => t.GetString()!).ToArray() : [type.GetString()!];
            if (!types.Any(t => Matches(t, value)))
            {
                yield return $"{path}: {value.ValueKind} statt {string.Join("|", types)}";
                yield break;
            }
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray().Select(r => r.GetString()!))
                    if (!value.TryGetProperty(name, out _)) yield return $"{path}.{name}: Pflichtfeld fehlt";
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var property in properties.EnumerateObject())
                    if (value.TryGetProperty(property.Name, out var child))
                        foreach (var error in Validate(property.Value, child, $"{path}.{property.Name}"))
                            yield return error;
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            int index = 0;
            foreach (var item in value.EnumerateArray())
                foreach (var error in Validate(items, item, $"{path}[{index++}]"))
                    yield return error;
        }
    }

    static bool Matches(string type, JsonElement value) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number,
        "null" => value.ValueKind == JsonValueKind.Null,
        _ => true
    };
}

// Liest StructuredContent direkt. Fehlende Felder fuehren zu einer Ausnahme statt zu Standardwerten.
T Structured<T>(CallToolResult result) =>
    JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToElement(result.StructuredContent), structuredOptions)
        ?? throw new InvalidOperationException("StructuredContent fehlt.");

async Task Restore(string path)
{
    var start = new ProcessStartInfo(dotnet)
    {
        WorkingDirectory = Path.GetDirectoryName(path)!,
        UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
    };
    foreach (var arg in new[] { "restore", path, "--configfile", Path.Combine(root, "NuGet.Config"), "--nologo" })
        start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var output = process.StandardOutput.ReadToEndAsync();
    var error = process.StandardError.ReadToEndAsync();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
    try { await process.WaitForExitAsync(timeout.Token); }
    catch (OperationCanceledException) { process.Kill(true); throw; }
    await Task.WhenAll(output, error);
    if (process.ExitCode != 0) throw new InvalidOperationException(await output + await error);
}

static string FindRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "McpCSharpDemo.sln"))) return dir.FullName;
    throw new InvalidOperationException("McpCSharpDemo.sln nicht gefunden. Client innerhalb des entpackten Projekts starten.");
}

sealed record DeclarationDto(string Name, string Value, string? Condition = null, string? GroupCondition = null);
sealed record DeclarationsDto(string Project, DeclarationDto[] Properties);
sealed record BuildReportDto(string Project, string Configuration, int ExitCode, string Stdout, string Stderr, bool Truncated);
