[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$demoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $demoRoot
try {
    & dotnet build 'McpCSharpDemo.sln' -c Debug --nologo -m:1 --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }
    & dotnet run --project src/DemoClient --no-build -- --smoke
    if ($LASTEXITCODE -ne 0) { throw 'Smoke-Test fehlgeschlagen.' }
} finally { Pop-Location }
