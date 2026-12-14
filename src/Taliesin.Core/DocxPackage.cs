using System.IO.Compression;
using System.Xml.Linq;

namespace Taliesin.Core;

/// <summary>Holds every part of a .docx as raw bytes, so unmodelled content survives a save.</summary>
public sealed class DocxPackage
{
    private const string MainPart = "word/document.xml";
    private const string CompatibilityNs = "http://schemas.openxmlformats.org/markup-compatibility/2006";
    private static readonly XNamespace Transitional = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Strict = "http://purl.oclc.org/ooxml/wordprocessingml/main";

    private readonly List<(string Name, byte[] Data)> _parts;

    private DocxPackage(List<(string, byte[])> parts) => _parts = parts;

    public static DocxPackage Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var parts = new List<(string, byte[])>();
        foreach (var entry in zip.Entries)
        {
            using var source = entry.Open();
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            parts.Add((entry.FullName, buffer.ToArray()));
        }
        var package = new DocxPackage(parts);
        return package._parts.Any(p => p.Name == MainPart)
            ? package
            : throw new InvalidDataException($"Not a supported .docx: {MainPart} is missing.");
    }

    public IReadOnlyList<string> Paragraphs()
    {
        using var stream = new MemoryStream(_parts.First(p => p.Name == MainPart).Data);
        var root = XDocument.Load(stream, LoadOptions.PreserveWhitespace).Root!;
        var w = root.Name.Namespace == Strict ? Strict : Transitional;
        root.Descendants(XName.Get("Fallback", CompatibilityNs)).Remove();
        return root.Descendants(w + "p").Select(p => Text(p, w)).ToList();
    }

    public void Save(string path)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                foreach (var (name, data) in _parts)
                {
                    using var target = zip.CreateEntry(name).Open();
                    target.Write(data);
                }
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Names of parts that are missing, added or changed between two packages.</summary>
    public IReadOnlyList<string> Differences(DocxPackage other)
    {
        var mine = _parts.ToDictionary(p => p.Name, p => p.Data);
        var theirs = other._parts.ToDictionary(p => p.Name, p => p.Data);
        return mine.Keys.Union(theirs.Keys)
            .Where(n => !mine.TryGetValue(n, out var a) || !theirs.TryGetValue(n, out var b) || !a.SequenceEqual(b))
            .ToList();
    }

    private static string Text(XElement paragraph, XNamespace w) => string.Concat(
        paragraph.Descendants()
            .Where(e => e.Ancestors(w + "p").First() == paragraph && e.Parent?.Name == w + "r")
            .Select(e => e.Name == w + "t" ? e.Value
                : e.Name == w + "tab" ? "\t"
                : e.Name == w + "br" ? "\n"
                : string.Empty));
}
