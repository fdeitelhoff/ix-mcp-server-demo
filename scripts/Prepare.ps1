[CmdletBinding()]
param([ValidateSet('Debug','Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$demoRoot = Split-Path $PSScriptRoot -Parent
Push-Location $demoRoot
try {
    & dotnet build 'McpCSharpDemo.sln' -c $Configuration --nologo -m:1 --disable-build-servers
    if ($LASTEXITCODE -ne 0) { throw 'Build fehlgeschlagen.' }
    Write-Host 'Fertig. DemoClient in Visual Studio als Startprojekt waehlen und F5 druecken.'
} finally { Pop-Location }
