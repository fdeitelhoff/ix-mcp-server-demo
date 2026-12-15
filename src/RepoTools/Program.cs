using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

var path = Environment.GetEnvironmentVariable("MCP_PROJECT");
if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
    throw new InvalidOperationException("MCP_PROJECT: Absoluten Pfad setzen.");

path = Path.GetFullPath(path);
if (!File.Exists(path) ||
    !path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
    throw new InvalidOperationException("MCP_PROJECT: Projektdatei fehlt.");

var allowBuild = string.Equals(
    Environment.GetEnvironmentVariable("MCP_ALLOW_BUILD"), "true",
    StringComparison.OrdinalIgnoreCase);

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddConsole(o =>
    o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services.AddSingleton(new ProjectContext(path, allowBuild));
builder.Services.AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<RepoTools>();

await builder.Build().RunAsync();

public sealed record ProjectContext(string File, bool AllowBuild)
{
    public SemaphoreSlim BuildGate { get; } = new(1, 1);
}
