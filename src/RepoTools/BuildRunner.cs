using System.Diagnostics;
using System.Text;
using ModelContextProtocol;

public static class BuildRunner
{
    public static async Task<BuildReport> Run(string file, string configuration,
        CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(file)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in new[] { "build", file, "--no-restore", "--nologo",
            "--tl:off", "--disable-build-servers", "-v:minimal",
            "-c", configuration })
            start.ArgumentList.Add(arg);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        using var process = Process.Start(start)
            ?? throw new McpException("Build-Prozess konnte nicht starten.");
        var stdout = Drain(process.StandardOutput, deadline.Token);
        var stderr = Drain(process.StandardError, deadline.Token);
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(deadline.Token),
                stdout, stderr);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* Bereits beendet. */ }
            cancellationToken.ThrowIfCancellationRequested();
            throw new McpException("Build nach 60 Sekunden abgebrochen.");
        }
        var output = await stdout;
        var error = await stderr;
        return new(Path.GetFileName(file), configuration, process.ExitCode,
            output.Text, error.Text, output.Truncated || error.Truncated);
    }

    private static async Task<(string Text, bool Truncated)> Drain(
        StreamReader reader, CancellationToken cancellationToken)
    {
        const int limit = 6000;
        var text = new StringBuilder();
        var buffer = new char[2048];
        var truncated = false;
        int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(),
            cancellationToken)) != 0)
        {
            int keep = Math.Min(count, limit - text.Length);
            text.Append(buffer, 0, keep);
            truncated |= keep < count;
        }
        return (text.ToString(), truncated);
    }
}
