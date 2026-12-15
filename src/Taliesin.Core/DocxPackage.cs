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
    private XDocument _main;
    private readonly XNamespace _w;

    private DocxPackage(List<(string Name, byte[] Data)> parts)
    {
        _parts = parts;
        using var stream = new MemoryStream(parts.First(p => p.Name == MainPart).Data);
        _main = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        _w = _main.Root!.Name.Namespace == Strict ? Strict : Transitional;
    }

    public bool IsDirty { get; private set; }

    public byte[] Snapshot() => Serialise();

    /// <summary>Puts the document text back to a snapshot. <paramref name="dirty"/> says whether it differs from the file on disk.</summary>
    public void Restore(byte[] snapshot, bool dirty)
    {
        using var stream = new MemoryStream(snapshot);
        _main = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        IsDirty = dirty;
    }

    public static DocxPackage Load(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var parts = new List<(string Name, byte[] Data)>();
        foreach (var entry in zip.Entries)
        {
            using var source = entry.Open();
            using var buffer = new MemoryStream();
            source.CopyTo(buffer);
            parts.Add((entry.FullName, buffer.ToArray()));
        }
        return parts.Any(p => p.Name == MainPart)
            ? new DocxPackage(parts)
            : throw new InvalidDataException($"Not a supported .docx: {MainPart} is missing.");
    }

    public IReadOnlyList<string> Paragraphs() => ParagraphElements().Select(Text).ToList();

    /// <summary>Replaces a paragraph's text. Paragraph properties and the first text run's formatting are kept.</summary>
    public void SetParagraphText(int index, string text)
    {
        var paragraph = ParagraphElements()[index];
        var runs = TextRuns(paragraph);
        if (runs.Count == default)
        {
            var created = new XElement(_w + "r");
            paragraph.Add(created);
            runs.Add(created);
        }
        foreach (var run in runs)
        {
            run.Elements().Where(IsContent).Remove();
            if (run != runs[0] && !run.HasElements) run.Remove();
        }
        runs[0].Add(Content(text));
        IsDirty = true;
    }

    /// <summary>Splits a paragraph at a character offset. The new paragraph copies the paragraph and first-run formatting.</summary>
    public void SplitParagraph(int index, int offset)
    {
        var paragraph = ParagraphElements()[index];
        var text = Text(paragraph);
        var at = Math.Clamp(offset, default, text.Length);
        var runFormat = TextRuns(paragraph).FirstOrDefault()?.Element(_w + "rPr");
        var created = new XElement(_w + "p");
        if (paragraph.Element(_w + "pPr") is { } format)
        {
            var copy = new XElement(format);
            copy.Elements(_w + "sectPr").Remove();
            created.Add(copy);
        }
        var run = new XElement(_w + "r");
        if (runFormat is not null) run.Add(new XElement(runFormat));
        run.Add(Content(text[at..]));
        created.Add(run);
        SetParagraphText(index, text[..at]);
        paragraph.AddAfterSelf(created);
        IsDirty = true;
    }

    /// <summary>
    /// Joins a paragraph onto the one above, keeping every run's formatting.
    /// Returns where the join sits in the upper paragraph's text, or null when joining isn't safe
    /// (first paragraph, a table or other content between them, or non-text content such as pictures).
    /// </summary>
    public int? MergeWithPrevious(int index)
    {
        if (index <= default(int)) return null;
        var paragraphs = ParagraphElements();
        var paragraph = paragraphs[index];
        var previous = paragraphs[index - 1];
        var plain = paragraph.Elements().All(e => e.Name == _w + "pPr" || (e.Name == _w + "r" && e.Elements().All(IsRunText)));
        if (!plain || paragraph.ElementsBeforeSelf().LastOrDefault() != previous) return null;

        var joinAt = Text(previous).Length;
        if (paragraph.Element(_w + "pPr")?.Element(_w + "sectPr") is { } section)
        {
            var format = previous.Element(_w + "pPr") ?? new XElement(_w + "pPr");
            if (format.Parent is null) previous.AddFirst(format);
            format.Elements(_w + "sectPr").Remove();
            format.Add(new XElement(section));
        }
        previous.Add(paragraph.Elements(_w + "r"));
        paragraph.Remove();
        IsDirty = true;
        return joinAt;
    }

    private bool IsRunText(XElement e) => e.Name == _w + "rPr" || IsContent(e);

    /// <summary>Marks the current text as what is on disk, so later comparisons start from here.</summary>
    public void Commit()
    {
        if (!IsDirty) return;
        var at = _parts.FindIndex(p => p.Name == MainPart);
        _parts[at] = (MainPart, Serialise());
        IsDirty = false;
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
                    var bytes = IsDirty && name == MainPart ? Serialise() : data;
                    using var target = zip.CreateEntry(name).Open();
                    target.Write(bytes);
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

    private byte[] Serialise()
    {
        using var buffer = new MemoryStream();
        _main.Save(buffer, SaveOptions.DisableFormatting);
        return buffer.ToArray();
    }

    private List<XElement> ParagraphElements() => _main.Root!.Descendants(_w + "p")
        .Where(p => !p.Ancestors(XName.Get("Fallback", CompatibilityNs)).Any()).ToList();

    private List<XElement> TextRuns(XElement paragraph) => paragraph.Descendants(_w + "r")
        .Where(r => r.Ancestors(_w + "p").First() == paragraph && r.Elements().Any(IsContent)).ToList();

    private bool IsContent(XElement e) => e.Name == _w + "t" || e.Name == _w + "tab" || e.Name == _w + "br";

    private IEnumerable<XElement> Content(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > default(int)) yield return new XElement(_w + "br");
            var tabs = lines[i].Split('\t');
            for (var j = 0; j < tabs.Length; j++)
            {
                if (j > default(int)) yield return new XElement(_w + "tab");
                if (tabs[j].Length > default(int))
                    yield return new XElement(_w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), tabs[j]);
            }
        }
    }

    private string Text(XElement paragraph) => string.Concat(
        TextRuns(paragraph).SelectMany(r => r.Elements().Where(IsContent))
            .Select(e => e.Name == _w + "t" ? e.Value : e.Name == _w + "tab" ? "\t" : "\n"));
}
