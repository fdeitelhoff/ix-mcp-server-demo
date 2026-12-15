using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;

public sealed record BuildReport(string Project, string Configuration,
    int ExitCode, string Stdout, string Stderr, bool Truncated);

public sealed partial class RepoTools
{
    [McpServerTool(Name = "build_project", ReadOnly = false,
        Destructive = true, OpenWorld = true, UseStructuredContent = true)]
    [Description("Baut das konfigurierte, vertrauenswürdige Projekt ohne " +
        "impliziten Restore. Schreibt Build-Artefakte und führt Projektlogik aus. " +
        "Nur Debug/Release; benötigt MCP_ALLOW_BUILD=true.")]
    public async Task<BuildReport> Build(
        [Description("Build-Konfiguration: exakt Debug oder Release.")]
        string configuration, CancellationToken cancellationToken)
    {
        if (!project.AllowBuild)
            throw new McpException("Builds sind serverseitig deaktiviert.");
        if (configuration is not ("Debug" or "Release"))
            throw new McpException("configuration muss Debug oder Release sein.");
        if (!await project.BuildGate.WaitAsync(0, cancellationToken))
            throw new McpException("Ein Build läuft bereits. Später erneut versuchen.");
        try
        {
            return await BuildRunner.Run(project.File, configuration,
                cancellationToken);
        }
        finally
        {
            project.BuildGate.Release();
        }
    }
}
