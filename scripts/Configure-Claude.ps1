[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$demoRoot = Split-Path $PSScriptRoot -Parent
$server = Join-Path $demoRoot 'src/RepoTools/bin/Debug/net11.0/RepoTools.dll'
$target = Join-Path $demoRoot 'src/DemoApp/DemoApp.csproj'
if (-not (Test-Path $server)) { throw 'Zuerst scripts/Prepare.ps1 oder den Solution-Build ausfuehren.' }
Push-Location $demoRoot
try {
    & claude mcp add --env "MCP_PROJECT=$target" 'MCP_ALLOW_BUILD=true' --transport stdio --scope project repo-tools -- dotnet $server
    if ($LASTEXITCODE -ne 0) { throw 'Claude-Registrierung fehlgeschlagen.' }
} finally { Pop-Location }
