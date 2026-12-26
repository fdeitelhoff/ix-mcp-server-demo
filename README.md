# Eigene MCP-Tools mit C# entwickeln

Dieses Beispiel zum iX-Artikel „MCP: Eigene KI-Tools für Coding-Agenten bauen“ zeigt, wie ein lokaler MCP-Server eine Projektdatei liest und einen Build startet. Der Konsolenclient startet den Server als eigenen Prozess und kommuniziert über `stdio`. Für den ersten Versuch brauchst du weder ein Sprachmodell noch einen API-Schlüssel.

## In drei Schritten zum ersten Build

Du brauchst ein stabiles .NET-11-SDK ab 11.0.100 und beim ersten Restore Zugriff auf NuGet.org. Öffne ein Terminal im Verzeichnis der Datei `McpCSharpDemo.sln` und führe die Befehle nacheinander aus.

```sh
dotnet restore McpCSharpDemo.sln --locked-mode -m:1 --disable-build-servers
dotnet build McpCSharpDemo.sln -c Debug --no-restore -m:1 --disable-build-servers
dotnet run --project src/DemoClient -c Debug --no-build
```

Wähle im Menü zuerst `2`. Der Server liest die Deklarationen der [DemoApp](src/DemoApp/DemoApp.csproj) direkt aus der XML-Datei. Deshalb enthält die Antwort beide Einträge für `Nullable`, einschließlich der Bedingung für Release. Der Server wertet weder Bedingungen noch Imports aus. Mit `3` startest du anschließend den Release-Build der DemoApp. Ein Exitcode von 0 zeigt den erfolgreichen Build an.

### Alternative mit Visual Studio

Öffne [McpCSharpDemo.sln](McpCSharpDemo.sln) in Visual Studio 2026 ab Version 18.12 mit installiertem .NET-11-SDK (11.0.1xx). Erstelle die Projektmappe, lege **DemoClient** als Startprojekt fest und wähle das Profil **Demo interaktiv**. Starte die Demo mit **F5**. Der Client startet RepoTools, setzt den Projektpfad und gibt die DemoApp für Builds frei.

## Welche Datei gehört zu welchem Listing?

| Artikel | Datei | Aufgabe |
| --- | --- | --- |
| Listing 1 | [Prepare.ps1](scripts/Prepare.ps1) | Projektmappe mit PowerShell erstellen |
| Listing 2 | [Program.cs](src/RepoTools/Program.cs) | Host einrichten, Logmeldungen auf `stderr` ausgeben und Tools registrieren |
| Listing 3 | [RepoTools.cs](src/RepoTools/RepoTools.cs) | Mit `get_project_declarations` die Projektdatei lesen |
| Listing 4 | [RepoTools.Build.cs](src/RepoTools/RepoTools.Build.cs) | In `build_project` Freigabe, Konfiguration und parallele Aufrufe prüfen |
| Ergänzung zu Listing 4 | [BuildRunner.cs](src/RepoTools/BuildRunner.cs) | `dotnet build` starten, Ausgaben lesen und das Ergebnis zurückgeben |
| Listing 5 | [Configure-Claude.ps1](scripts/Configure-Claude.ps1) | Die gezeigte Claude-Code-Konfiguration mit lokalen Pfaden erzeugen |

Die beiden Dateien `RepoTools.cs` und `RepoTools.Build.cs` enthalten Teile derselben Klasse. Der [DemoClient](src/DemoClient/Program.cs) ruft beide Tools auf und enthält die Integrationstests.

## Das Menü des DemoClient

| Taste | Was passiert? |
| --- | --- |
| `1` | Der Client zeigt Namen, Beschreibungen und Schemas beider Tools. |
| `2` | Der Server liest die Projektdeklarationen aus `DemoApp.csproj`. |
| `3` | Der Server baut die DemoApp in der Konfiguration `Release`. |
| `4` | Der Client übergibt `Anything`. Der Server lässt nur `Debug` und `Release` zu. |
| `5` | Der Client startet eine zweite Serverinstanz mit `MCP_ALLOW_BUILD=false`. Sie lehnt den Release-Build ab. |
| `0` | Der Client beendet die Demo. |

### Toolfehler und Compilerfehler unterscheiden

Bei `4` und `5` meldet das Tool `isError: true`, bevor es einen Build startet. Für einen Compilerfehler lässt du den Client geöffnet. Entferne in [Program.cs der DemoApp](src/DemoApp/Program.cs) die Kommentarzeichen vor `#error`, speichere die Datei und drücke erneut `3`. Der Server liefert einen `BuildReport` mit der Compilerdiagnose und einem Exitcode ungleich 0. Der Toolaufruf selbst war erfolgreich. Kommentiere die Zeile anschließend wieder aus und wiederhole den Build.

### Sechs Integrationstests ausführen

Nach dem Debug-Build kannst du die Tests im Terminal starten.

```sh
dotnet run --project src/DemoClient -c Debug --no-build -- --smoke
```

Alternativ erledigt [Verify.ps1](scripts/Verify.ps1) Build und Testlauf in einem Schritt. In Visual Studio gibt es dafür das Startprofil **Smoke-Test**. Die Tests prüfen die Tool-Erkennung über `stdio`, die Projektdeklarationen, den Release-Build, die ungültige Konfiguration, die fehlende Freigabe und einen Compilerfehler. Für den letzten Test legt der Client ein temporäres Projekt in einem Pfad mit Leerzeichen an. Die DemoApp bleibt unverändert.

## Einen Coding-Agenten anbinden

Prüfe vor der Freigabe die Projektdateien und Skripte. Ein Build kann Projektlogik mit den Rechten deines Benutzerkontos ausführen. Die folgenden Beispiele erlauben Builds der mitgelieferten DemoApp. Für reine Lesezugriffe entfernst du `MCP_ALLOW_BUILD` oder setzt die Variable auf `false`.

### Claude Code

Führe nach dem Debug-Build im Stammverzeichnis mit installierter Claude-Code-CLI das folgende PowerShell-Skript aus.

```powershell
./scripts/Configure-Claude.ps1
```

Das Skript registriert `repo-tools` für das Projekt. Die lokale Datei `.mcp.json` enthält absolute Pfade und bleibt außerhalb der Versionsverwaltung. Prüfe den Eintrag und die Freigabe in Claude Code mit `/mcp`. Falls bereits ein Eintrag mit diesem Namen existiert, prüfe zuerst dessen Konfiguration.

### VS Code

Öffne den Ordner mit der Solution in VS Code. Kopiere nach dem Debug-Build die [Vorlage](.vscode/mcp.json.example) nach `.vscode/mcp.json`, prüfe die Einstellungen und starte den Server in VS Code. Die Vorlage nutzt `${workspaceFolder}` und verweist auf die DemoApp.

Probiere anschließend diese beiden Anweisungen einzeln aus.

> Lies mit repo-tools die Projektdeklarationen der DemoApp. Welche Einträge hängen von einer Bedingung ab?

> Baue das Projekt mit repo-tools in der Konfiguration Release und erläutere das Ergebnis.

## Betrieb und Grenzen

| Einstellung | Bedeutung |
| --- | --- |
| `MCP_PROJECT` | Absoluter Pfad zu einer vorhandenen `.csproj`-Datei. Der Server prüft den Pfad beim Start. |
| `MCP_ALLOW_BUILD` | Nur der Wert `true` erlaubt Builds. Der Vergleich ignoriert Groß- und Kleinschreibung. |
| `DOTNET_HOST_PATH` | Optionaler Pfad zum dotnet-Host. Ohne diese Variable verwendet die Demo `dotnet` aus dem Suchpfad. |

Der MCP-Server liest Anfragen über `stdin`, sendet Antworten über `stdout` und schreibt Logmeldungen auf `stderr`. Der Build läuft in einem separaten Prozess. Der Server liest dessen beide Ausgabekanäle parallel und übernimmt jeweils die ersten 6000 Zeichen in den Bericht. `Truncated` zeigt an, ob er Ausgaben gekürzt hat.

Pro Serverinstanz kann nur ein Build gleichzeitig laufen. Nach 60 Sekunden versucht der Server, den Prozessbaum zu beenden. Der Aufruf verwendet `--no-restore`. Falls du ein anderes Zielprojekt einträgst, führe dafür zuerst `dotnet restore` aus. Der Server isoliert den Build nicht vom Betriebssystem.

## Weitere Informationen

- [MCP und der stdio-Transport](https://modelcontextprotocol.io/specification/2026-07-28/basic/transports/stdio)
- [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk)
- [ModelContextProtocol 2.2.0 auf NuGet](https://www.nuget.org/packages/ModelContextProtocol/2.2.0)
- [MCP in VS Code](https://code.visualstudio.com/docs/agent-customization/mcp-servers)
- [MCP in Claude Code](https://code.claude.com/docs/en/mcp)
