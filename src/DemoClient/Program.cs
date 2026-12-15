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
var serverDll = Path.Combine(root, "src", "RepoTools", "bin", configuration, "net10.0", "RepoTools.dll");
var project = Path.Combine(root, "src", "DemoApp", "DemoApp.csproj");
var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
var jsonOptions = new JsonSerializerOptions { WriteIndented = true };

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
    void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("Test fehlgeschlagen: " + description);
        Console.WriteLine("PASS " + description);
        checks++;
    }
    await using (var client = await Connect(project, true))
    {
        var tools = await client.ListToolsAsync();
        Check(tools.Count == 2 && tools.Any(t => t.Name == "build_project") &&
            tools.Any(t => t.Name == "get_project_declarations"), "Tool-Erkennung ueber stdio");
        var declarations = await Invoke(client, "get_project_declarations");
        Check(declarations.IsError is not true &&
            JsonSerializer.Serialize(declarations).Contains("TargetFramework"), "Projektdeklarationen");
        var build = await Invoke(client, "build_project", "Release");
        Check(build.IsError is not true && ExitCode(build) == 0, "Erfolgreicher Release-Build");
        Check((await Invoke(client, "build_project", "Anything")).IsError is true, "Konfiguration abweisen");
    }
    await using (var locked = await Connect(project, false))
        Check((await Invoke(locked, "build_project", "Release")).IsError is true, "Serverseitige Build-Sperre");

    // Separate Wegwerfdateien: Die eigentliche DemoApp bleibt unveraendert.
    var temp = Path.Combine(Path.GetTempPath(), "MCP Demo " + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(temp);
    try
    {
        var broken = Path.Combine(temp, "Broken.csproj");
        await File.WriteAllTextAsync(broken,
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(temp, "Failure.cs"), "#error MCP_SMOKE_EXPECTED_ERROR\n");
        // Gleiche SDK-Auswahl wie fuer den Server, auch wenn weitere SDKs installiert sind.
        File.Copy(Path.Combine(root, "global.json"), Path.Combine(temp, "global.json"));
        await Restore(broken);
        await using var client = await Connect(broken, true);
        var result = await Invoke(client, "build_project", "Release");
        Check(result.IsError is not true && ExitCode(result) is int exit && exit != 0 &&
            JsonSerializer.Serialize(result).Contains("MCP_SMOKE_EXPECTED_ERROR"),
            "Compilerfehler als BuildReport, einschliesslich Pfad mit Leerzeichen");
    }
    finally { Directory.Delete(temp, recursive: true); }
    Console.WriteLine($"\n{checks} Integrationstests bestanden.");
}

static int? ExitCode(CallToolResult result)
{
    var element = JsonSerializer.SerializeToElement(result);
    return Find(element);
    static int? Find(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name.Equals("ExitCode", StringComparison.OrdinalIgnoreCase) &&
                    property.Value.TryGetInt32(out var value)) return value;
                if (Find(property.Value) is int nested) return nested;
            }
        if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray())
                if (Find(item) is int nested) return nested;
        return null;
    }
}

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
