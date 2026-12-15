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
            // Reuse an empty run (such as the one a split copies formatting into) so its formatting isn't lost.
            var created = paragraph.Elements(_w + "r").FirstOrDefault(r => r.Elements().All(e => e.Name == _w + "rPr")) ?? new XElement(_w + "r");
            if (created.Parent is null) paragraph.Add(created);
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

    /// <summary>
    /// Removes a paragraph. Returns false when that isn't safe: it holds more than text (pictures and the like),
    /// ends a section, is a table cell's only paragraph, or is the closing paragraph a table needs.
    /// Deleting the document's only paragraph just empties it.
    /// </summary>
    public bool DeleteParagraph(int index)
    {
        var paragraphs = ParagraphElements();
        var paragraph = paragraphs[index];
        var parent = paragraph.Parent!;
        var plain = paragraph.Elements().All(e => e.Name == _w + "pPr" || (e.Name == _w + "r" && e.Elements().All(IsRunText)));
        if (!plain || paragraph.Element(_w + "pPr")?.Element(_w + "sectPr") is not null) return false;
        if (paragraphs.Count == 1)
        {
            if (Text(paragraph).Length > default(int)) SetParagraphText(index, string.Empty);
            return true;
        }
        var inBody = parent.Name == _w + "body";
        var inCell = parent.Name == _w + "tc";
        if (!inBody && !(inCell && parent.Elements(_w + "p").Count() > 1)) return false;
        var next = paragraph.ElementsAfterSelf().FirstOrDefault();
        if (inBody && paragraph.ElementsBeforeSelf().LastOrDefault()?.Name == _w + "tbl" && (next is null || next.Name == _w + "sectPr")) return false;
        paragraph.Remove();
        IsDirty = true;
        return true;
    }

    /// <summary>
    /// Deletes the paragraphs first..last (inclusive). Any that can't be removed are emptied instead,
    /// and the document always keeps at least one paragraph.
    /// </summary>
    public void DeleteParagraphs(int first, int last)
    {
        for (var i = last; i >= first; i--)
        {
            if (DeleteParagraph(i)) continue;
            if (Text(ParagraphElements()[i]).Length > default(int)) SetParagraphText(i, string.Empty);
        }
    }

    /// <summary>
    /// Replaces <paramref name="length"/> characters at <paramref name="start"/> with text; each line break in the text
    /// starts a new paragraph. Returns the paragraph and offset where the inserted text ends.
    /// </summary>
    public (int Paragraph, int Offset) InsertText(int index, int start, int length, string text)
    {
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var current = Text(ParagraphElements()[index]);
        start = Math.Clamp(start, default, current.Length);
        length = Math.Clamp(length, default, current.Length - start);
        var before = current[..start];
        var after = current[(start + length)..];
        if (lines.Length == 1)
        {
            SetParagraphText(index, before + lines[0] + after);
            return (index, before.Length + lines[0].Length);
        }
        SetParagraphText(index, before + lines[0]);
        for (var k = 1; k < lines.Length; k++)
        {
            SplitParagraph(index + k - 1, int.MaxValue);
            SetParagraphText(index + k, lines[k] + (k == lines.Length - 1 ? after : string.Empty));
        }
        return (index + lines.Length - 1, lines[^1].Length);
    }

    /// <summary>
    /// Finds the next (or, backwards, the previous) match, wrapping round the document.
    /// Forwards a match starts at or after the offset; backwards it starts before it.
    /// </summary>
    public (int Paragraph, int Start)? Find(string needle, bool matchCase, int paragraph, int offset, bool backwards)
    {
        var texts = Paragraphs();
        if (needle.Length == default || texts.Count == default) return null;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var count = texts.Count;
        paragraph = Math.Clamp(paragraph, default, count - 1);
        for (var step = 0; step <= count; step++)
        {
            if (!backwards)
            {
                var at = (paragraph + step) % count;
                var begin = step == default ? Math.Clamp(offset, default, texts[at].Length) : default;
                var found = texts[at].IndexOf(needle, begin, comparison);
                if (found >= default(int)) return (at, found);
            }
            else
            {
                var at = ((paragraph - step) % count + count) % count;
                var region = step == default ? Math.Min(texts[at].Length, Math.Max(offset, 0) - 1 + needle.Length) : texts[at].Length;
                if (region < needle.Length) continue;
                var found = texts[at][..region].LastIndexOf(needle, comparison);
                if (found >= default(int)) return (at, found);
            }
        }
        return null;
    }

    public int CountMatches(string needle, bool matchCase)
    {
        if (needle.Length == default) return default;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var total = 0;
        foreach (var text in Paragraphs())
            for (var at = text.IndexOf(needle, comparison); at >= default(int); at = text.IndexOf(needle, at + needle.Length, comparison)) total++;
        return total;
    }

    /// <summary>Replaces one stretch of text. When it sits inside a single piece of text its run keeps its formatting.</summary>
    public void ReplaceText(int index, int start, int length, string replacement)
    {
        var paragraph = ParagraphElements()[index];
        var text = Text(paragraph);
        start = Math.Clamp(start, default, text.Length);
        length = Math.Clamp(length, default, text.Length - start);
        if (!TryReplaceInOneElement(paragraph, start, length, replacement))
            SetParagraphText(index, text[..start] + replacement + text[(start + length)..]);
        IsDirty = true;
    }

    /// <summary>Replaces every match and returns how many there were.</summary>
    public int ReplaceAll(string needle, string replacement, bool matchCase)
    {
        if (needle.Length == default) return default;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var texts = Paragraphs();
        var total = 0;
        for (var p = 0; p < texts.Count; p++)
        {
            var hits = new List<int>();
            for (var at = texts[p].IndexOf(needle, comparison); at >= default(int); at = texts[p].IndexOf(needle, at + needle.Length, comparison)) hits.Add(at);
            for (var h = hits.Count - 1; h >= default(int); h--) ReplaceText(p, hits[h], needle.Length, replacement);
            total += hits.Count;
        }
        return total;
    }

    private bool TryReplaceInOneElement(XElement paragraph, int start, int length, string replacement)
    {
        if (length == default || replacement.Contains('\n') || replacement.Contains('\t')) return false;
        var offset = 0;
        foreach (var element in TextRuns(paragraph).SelectMany(r => r.Elements().Where(IsContent)))
        {
            var size = element.Name == _w + "t" ? element.Value.Length : 1;
            if (element.Name == _w + "t" && start >= offset && start + length <= offset + size)
            {
                var value = element.Value;
                element.Value = value[..(start - offset)] + replacement + value[(start - offset + length)..];
                element.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                return true;
            }
            offset += size;
        }
        return false;
    }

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
