using System.ComponentModel;
using System.Xml;
using System.Xml.Linq;
using ModelContextProtocol;
using ModelContextProtocol.Server;

public sealed record Declaration(
    string Name, string Value, string? Condition = null, string? GroupCondition = null);
public sealed record ProjectDeclarations(
    string Project, Declaration[] Properties);

[McpServerToolType]
public sealed partial class RepoTools(ProjectContext project)
{
    [McpServerTool(Name = "get_project_declarations",
        ReadOnly = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Liest direkte XML-Projektdeklarationen samt Bedingungen. " +
        "Keine MSBuild-Auswertung; Imports und Standardwerte fehlen.")]
    public ProjectDeclarations GetDeclarations()
    {
        using var reader = XmlReader.Create(project.File,
            new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 1_000_000
            });
        var document = XDocument.Load(reader);
        var root = document.Root
            ?? throw new McpException("Projektdatei enthält kein XML-Element.");
        XNamespace ns = root.Name.Namespace;
        string[] names = ["TargetFramework", "TargetFrameworks",
            "Nullable", "LangVersion", "OutputType"];

        var properties = root.Elements(ns + "PropertyGroup")
            .SelectMany(g => g.Elements()
                .Where(e => names.Contains(e.Name.LocalName))
                .Select(e => new Declaration(e.Name.LocalName, e.Value,
                    (string?)e.Attribute("Condition"),
                    (string?)g.Attribute("Condition"))))
            .ToArray();
        return new(Path.GetFileName(project.File), properties);
    }
}
