using System.IO.Compression;
using System.Xml.Linq;

namespace Taliesin.Core;

/// <summary>Holds every part of a .docx as raw bytes, so unmodelled content survives a save.</summary>
public sealed partial class DocxPackage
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
        using var file = File.OpenRead(path);
        return Load(file);
    }

    /// <summary>Reads a .docx held in memory (a stored version, say).</summary>
    public static DocxPackage Load(byte[] data)
    {
        using var stream = new MemoryStream(data, writable: false);
        return Load(stream);
    }

    private static DocxPackage Load(Stream source)
    {
        using var zip = new ZipArchive(source, ZipArchiveMode.Read, leaveOpen: true);
        var parts = new List<(string Name, byte[] Data)>();
        foreach (var entry in zip.Entries)
        {
            using var part = entry.Open();
            using var buffer = new MemoryStream();
            part.CopyTo(buffer);
            parts.Add((entry.FullName, buffer.ToArray()));
        }
        return parts.Any(p => p.Name == MainPart)
            ? new DocxPackage(parts)
            : throw new InvalidDataException($"Not a supported .docx: {MainPart} is missing.");
    }

    /// <summary>Marks the document as differing from the file on disk, for a document that was loaded from somewhere other than that file.</summary>
    public void MarkDirty() => IsDirty = true;

    public IReadOnlyList<string> Paragraphs() => ParagraphElements().Select(Text).ToList();

    /// <summary>One paragraph's text.</summary>
    public string ParagraphText(int index) => Text(ParagraphElements()[index]);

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

    /// <summary>Splits a paragraph at a character offset. Each run keeps its formatting; the new paragraph copies the paragraph formatting.</summary>
    public void SplitParagraph(int index, int offset)
    {
        var paragraph = ParagraphElements()[index];
        var text = Text(paragraph);
        var at = Math.Clamp(offset, default, text.Length);
        var created = new XElement(_w + "p");
        if (paragraph.Element(_w + "pPr") is { } format)
        {
            var copy = new XElement(format);
            copy.Elements(_w + "sectPr").Remove();
            // A page break stays where it was: splitting a paragraph never adds a second one.
            copy.Elements(_w + "pageBreakBefore").Remove();
            created.Add(copy);
        }
        if (paragraph.Elements().All(e => e.Name == _w + "pPr" || e.Name == _w + "r"))
        {
            SplitAt(paragraph, at);
            var first = RunSpans(paragraph).Where(s => s.End > s.Start && s.Start >= at).Select(s => s.Run).FirstOrDefault();
            var runFormat = (first ?? TextRuns(paragraph).LastOrDefault())?.Element(_w + "rPr");
            if (first is not null)
            {
                var moving = first.NodesAfterSelf().ToList();
                first.Remove();
                created.Add(first);
                foreach (var node in moving)
                {
                    node.Remove();
                    created.Add(node);
                }
            }
            else
            {
                var run = new XElement(_w + "r");
                if (runFormat is not null) run.Add(new XElement(runFormat));
                created.Add(run);
            }
            if (!paragraph.Elements(_w + "r").Any() && runFormat is not null)
                paragraph.Add(new XElement(_w + "r", new XElement(runFormat)));
        }
        else
        {
            var runFormat = TextRuns(paragraph).FirstOrDefault()?.Element(_w + "rPr");
            var run = new XElement(_w + "r");
            if (runFormat is not null) run.Add(new XElement(runFormat));
            run.Add(Content(text[at..]));
            created.Add(run);
            SetParagraphText(index, text[..at]);
        }
        paragraph.AddAfterSelf(created);
        IsDirty = true;
    }

    /// <summary>
    /// Joins a paragraph onto the one above, moving everything it holds (text, pictures, links and the like) with its formatting.
    /// Returns where the join sits in the upper paragraph's text, or null when joining isn't safe
    /// (the first paragraph, or a table or other content between the two).
    /// </summary>
    public int? MergeWithPrevious(int index)
    {
        if (index <= default(int)) return null;
        var paragraphs = ParagraphElements();
        var paragraph = paragraphs[index];
        var previous = paragraphs[index - 1];
        if (paragraph.ElementsBeforeSelf().LastOrDefault() != previous) return null;

        var joinAt = Text(previous).Length;
        JoinSections(previous, paragraph);
        previous.Add(paragraph.Elements().Where(e => e.Name != _w + "pPr"));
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
    /// Deletes the text between two places, which may be in different paragraphs: the paragraphs between go, and what is left
    /// of the last one joins the first, which keeps its paragraph formatting. Returns false, changing nothing,
    /// when that isn't safe (a picture, table or section end is in the way).
    /// </summary>
    public bool DeleteRange(int firstParagraph, int firstOffset, int lastParagraph, int lastOffset)
    {
        if (firstParagraph == lastParagraph)
        {
            ReplaceText(firstParagraph, firstOffset, lastOffset - firstOffset, string.Empty);
            return true;
        }
        var snapshot = Snapshot();
        var wasDirty = IsDirty;
        var done = false;
        try
        {
            for (var i = lastParagraph - 1; i > firstParagraph; i--)
                if (!DeleteParagraph(i)) return false;
            var next = firstParagraph + 1;
            ReplaceText(next, default, lastOffset, string.Empty);
            ReplaceText(firstParagraph, firstOffset, Text(ParagraphElements()[firstParagraph]).Length - firstOffset, string.Empty);
            done = MergeWithPrevious(next) is not null;
            return done;
        }
        finally
        {
            if (!done) Restore(snapshot, wasDirty);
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
        ReplaceText(index, start, length, lines[0]);
        if (lines.Length == 1) return (index, start + lines[0].Length);
        SplitParagraph(index, start + lines[0].Length);
        for (var k = 1; k < lines.Length; k++)
        {
            ReplaceText(index + k, default, default, lines[k]);
            if (k < lines.Length - 1) SplitParagraph(index + k, lines[k].Length);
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

    /// <summary>Replaces one stretch of text (or inserts, when length is 0). Runs outside the stretch keep their formatting.</summary>
    public void ReplaceText(int index, int start, int length, string replacement)
    {
        var paragraph = ParagraphElements()[index];
        var text = Text(paragraph);
        start = Math.Clamp(start, default, text.Length);
        length = Math.Clamp(length, default, text.Length - start);
        if (length == default && replacement.Length == default) return;
        if (!TryReplaceInOneElement(paragraph, start, length, replacement) && !TryReplaceAcrossRuns(paragraph, start, length, replacement))
            SetParagraphText(index, text[..start] + replacement + text[(start + length)..]);
        IsDirty = true;
    }

    /// <summary>Sets a paragraph's text to match what was typed, changing only the part that differs so formatting elsewhere survives.</summary>
    public void EditParagraphText(int index, string text)
    {
        var old = Text(ParagraphElements()[index]);
        if (old == text) return;
        var limit = Math.Min(old.Length, text.Length);
        var prefix = 0;
        while (prefix < limit && old[prefix] == text[prefix]) prefix++;
        var suffix = 0;
        while (suffix < limit - prefix && old[old.Length - 1 - suffix] == text[text.Length - 1 - suffix]) suffix++;
        ReplaceText(index, prefix, old.Length - prefix - suffix, text[prefix..(text.Length - suffix)]);
    }

    private bool TryReplaceAcrossRuns(XElement paragraph, int start, int length, string replacement)
    {
        if (length > default(int))
        {
            SplitAt(paragraph, start + length);
            SplitAt(paragraph, start);
            var covered = RunSpans(paragraph).Where(s => s.End > s.Start && s.Start >= start && s.End <= start + length).Select(s => s.Run).ToList();
            if (covered.Count == default) return false;
            foreach (var run in covered) run.Elements().Where(IsContent).ToList().ForEach(e => e.Remove());
            covered[0].Add(Content(replacement).ToList());
            foreach (var run in covered.Skip(replacement.Length > default(int) ? 1 : 0))
                if (run.Elements().All(e => e.Name == _w + "rPr")) run.Remove();
            return true;
        }
        SplitText(paragraph, start);
        var elements = TextRuns(paragraph).SelectMany(r => r.Elements().Where(IsContent)).ToList();
        var position = 0;
        foreach (var element in elements)
        {
            var size = element.Name == _w + "t" ? element.Value.Length : 1;
            if (size > default(int) && position + size == start)
            {
                element.AddAfterSelf(Content(replacement).ToList());
                return true;
            }
            position += size;
        }
        if (start != default || elements.Count == default) return false;
        elements[0].AddBeforeSelf(Content(replacement).ToList());
        return true;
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
        if (replacement.Contains('\n') || replacement.Contains('\t')) return false;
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
        if (IsDirty)
        {
            var at = _parts.FindIndex(p => p.Name == MainPart);
            _parts[at] = (MainPart, Serialise());
            IsDirty = false;
        }
        foreach (var name in _touched)
        {
            var data = Bytes(_docs[name]);
            var at = _parts.FindIndex(p => p.Name == name);
            if (at < default(int)) _parts.Add((name, data));
            else _parts[at] = (name, data);
        }
        _touched.Clear();
    }

    public void Save(string path)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
                Save(file);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Writes the whole .docx, including edits not yet saved, to a stream. Leaves the document's saved state alone.</summary>
    public void Save(Stream destination)
    {
        using var zip = new ZipArchive(destination, ZipArchiveMode.Create, leaveOpen: true);
        foreach (var (name, data) in _parts)
        {
            var bytes = IsDirty && name == MainPart ? Serialise() : _touched.Contains(name) ? Bytes(_docs[name]) : data;
            using var target = zip.CreateEntry(name).Open();
            target.Write(bytes);
        }
        foreach (var name in _touched.Where(n => _parts.All(p => p.Name != n)))
        {
            using var target = zip.CreateEntry(name).Open();
            target.Write(Bytes(_docs[name]));
        }
    }

    /// <summary>The whole .docx as bytes, including edits not yet saved.</summary>
    public byte[] ToBytes()
    {
        using var buffer = new MemoryStream();
        Save(buffer);
        return buffer.ToArray();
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

    // ---- Formatting ----

    private static readonly string[] RunOrder =
    [
        "rStyle", "rFonts", "b", "bCs", "i", "iCs", "caps", "smallCaps", "strike", "dstrike", "outline", "shadow", "emboss", "imprint",
        "noProof", "snapToGrid", "vanish", "webHidden", "color", "spacing", "w", "kern", "position", "sz", "szCs", "highlight", "u",
        "effect", "bdr", "shd", "fitText", "vertAlign", "rtl", "cs", "em", "lang", "eastAsianLayout", "specVanish", "oMath"
    ];

    private static readonly string[] ParagraphOrder =
    [
        "pStyle", "keepNext", "keepLines", "pageBreakBefore", "framePr", "widowControl", "numPr", "suppressLineNumbers", "pBdr", "shd", "tabs",
        "suppressAutoHyphens", "kinsoku", "wordWrap", "overflowPunct", "topLinePunct", "autoSpaceDE", "autoSpaceDN", "bidi", "adjustRightInd",
        "snapToGrid", "spacing", "ind", "contextualSpacing", "mirrorIndents", "suppressOverlap", "jc", "textDirection", "textAlignment",
        "textboxTightWrap", "outlineLvl", "divId", "cnfStyle", "rPr", "sectPr", "pPrChange"
    ];

    private static readonly string[] SectionOrder =
    [
        "headerReference", "footerReference", "footnotePr", "endnotePr", "type", "pgSz", "pgMar", "paperSrc", "pgBorders", "lnNumType",
        "pgNumType", "cols", "formProt", "vAlign", "noEndnote", "titlePg", "textDirection", "bidi", "rtlGutter", "docGrid", "printerSettings", "sectPrChange"
    ];

    /// <summary>The size assumed for text that gives none, and the limits of the sizes that can be set. Two half-points make a point.</summary>
    public const int DefaultHalfPoints = 22;
    public const int SmallestHalfPoints = 8;
    public const int LargestHalfPoints = 144;

    private static int Rank(string[] order, string name)
    {
        var at = Array.IndexOf(order, name);
        return at < default(int) ? int.MaxValue : at;
    }

    /// <summary>Adds a child in the position the file format requires, so Word accepts the result.</summary>
    private static void PutInOrder(XElement parent, XElement child, string[] order)
    {
        var rank = Rank(order, child.Name.LocalName);
        var before = parent.Elements().FirstOrDefault(e => Rank(order, e.Name.LocalName) > rank);
        if (before is null) parent.Add(child);
        else before.AddBeforeSelf(child);
    }

    private static string FormatName(RunFormat kind) => kind switch { RunFormat.Bold => "b", RunFormat.Italic => "i", _ => "u" };

    private bool IsOn(XElement e) => e.Attribute(_w + "val")?.Value is not ("0" or "false" or "off" or "none");

    /// <summary>Whether a run has the formatting, as set on the run itself or else by its paragraph's style. <paramref name="run"/> is null for text not yet typed.</summary>
    private bool Has(XElement paragraph, XElement? run, RunFormat kind) => RunProperty(paragraph, run, FormatName(kind)) is { } e && IsOn(e);

    private bool Has(XElement run, RunFormat kind) => Has(ParagraphOf(run), run, kind);

    private int? HalfPointsIn(XElement paragraph, XElement? run) =>
        int.TryParse(RunProperty(paragraph, run, "sz")?.Attribute(_w + "val")?.Value, out var value) ? value : null;

    private int? HalfPointsOf(XElement run) => HalfPointsIn(ParagraphOf(run), run);

    private XElement RunProperties(XElement run)
    {
        if (run.Element(_w + "rPr") is { } existing) return existing;
        var created = new XElement(_w + "rPr");
        run.AddFirst(created);
        return created;
    }

    /// <summary>Each run with the text offsets it covers.</summary>
    private List<(XElement Run, int Start, int End)> RunSpans(XElement paragraph)
    {
        var spans = new List<(XElement Run, int Start, int End)>();
        var position = 0;
        foreach (var run in TextRuns(paragraph))
        {
            var begin = position;
            foreach (var e in run.Elements().Where(IsContent)) position += e.Name == _w + "t" ? e.Value.Length : 1;
            spans.Add((run, begin, position));
        }
        return spans;
    }

    /// <summary>Splits a piece of text in two when the offset falls inside it.</summary>
    private void SplitText(XElement paragraph, int offset)
    {
        var position = 0;
        foreach (var element in TextRuns(paragraph).SelectMany(r => r.Elements().Where(IsContent)).ToList())
        {
            var size = element.Name == _w + "t" ? element.Value.Length : 1;
            if (element.Name == _w + "t" && offset > position && offset < position + size)
            {
                var value = element.Value;
                var cut = offset - position;
                element.Value = value[..cut];
                element.SetAttributeValue(XNamespace.Xml + "space", "preserve");
                element.AddAfterSelf(new XElement(_w + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), value[cut..]));
                return;
            }
            position += size;
        }
    }

    /// <summary>Makes the offset a run boundary, so formatting can start or stop exactly there.</summary>
    private void SplitAt(XElement paragraph, int offset)
    {
        if (offset <= default(int)) return;
        SplitText(paragraph, offset);
        var position = 0;
        foreach (var element in TextRuns(paragraph).SelectMany(r => r.Elements().Where(IsContent)).ToList())
        {
            var size = element.Name == _w + "t" ? element.Value.Length : 1;
            if (size > default(int) && position == offset)
            {
                var run = element.Parent!;
                if (element.ElementsBeforeSelf().Any(e => e.Name != _w + "rPr"))
                {
                    var created = new XElement(_w + "r", run.Attributes());
                    if (run.Element(_w + "rPr") is { } properties) created.Add(new XElement(properties));
                    var moving = element.NodesAfterSelf().ToList();
                    element.Remove();
                    created.Add(element);
                    foreach (var node in moving)
                    {
                        node.Remove();
                        created.Add(node);
                    }
                    run.AddAfterSelf(created);
                }
                return;
            }
            position += size;
        }
    }

    private (XElement Paragraph, int Start, int End) Bounds(int index, int start, int end)
    {
        var paragraph = ParagraphElements()[index];
        var total = Text(paragraph).Length;
        start = Math.Clamp(start, default, total);
        return (paragraph, start, Math.Clamp(end, start, total));
    }

    /// <summary>True when every character in the range has the formatting.</summary>
    public bool IsFormatted(int index, int start, int end, RunFormat kind)
    {
        var (paragraph, lo, hi) = Bounds(index, start, end);
        var spans = RunSpans(paragraph).Where(s => s.End > s.Start && s.Start < hi && s.End > lo).ToList();
        return spans.Count > default(int) && spans.All(s => Has(s.Run, kind));
    }

    /// <summary>Turns bold, italic or underline on or off for a range of a paragraph's text.</summary>
    public void SetFormat(int index, int start, int end, RunFormat kind, bool on)
    {
        var (paragraph, lo, hi) = Bounds(index, start, end);
        if (lo == hi) return;
        SplitAt(paragraph, hi);
        SplitAt(paragraph, lo);
        foreach (var span in RunSpans(paragraph).Where(s => s.End > s.Start && s.Start >= lo && s.End <= hi))
        {
            var properties = RunProperties(span.Run);
            properties.Element(_w + FormatName(kind))?.Remove();
            var value = on ? (kind == RunFormat.Underline ? "single" : null) : (kind == RunFormat.Underline ? "none" : "0");
            var element = new XElement(_w + FormatName(kind));
            if (value is not null) element.SetAttributeValue(_w + "val", value);
            PutInOrder(properties, element, RunOrder);
        }
        IsDirty = true;
    }

    /// <summary>Makes the text in a range bigger or smaller by a number of half-points (2 = one point).</summary>
    public void ChangeFontSize(int index, int start, int end, int deltaHalfPoints)
    {
        var (paragraph, lo, hi) = Bounds(index, start, end);
        if (lo == hi) return;
        SplitAt(paragraph, hi);
        SplitAt(paragraph, lo);
        foreach (var span in RunSpans(paragraph).Where(s => s.End > s.Start && s.Start >= lo && s.End <= hi))
        {
            var size = Math.Clamp((HalfPointsOf(span.Run) ?? DefaultHalfPoints) + deltaHalfPoints, SmallestHalfPoints, LargestHalfPoints);
            var properties = RunProperties(span.Run);
            properties.Element(_w + "sz")?.Remove();
            PutInOrder(properties, new XElement(_w + "sz", new XAttribute(_w + "val", size)), RunOrder);
        }
        IsDirty = true;
    }

    /// <summary>Sets the size of the text in a range, in half-points (24 = 12 point), within the limits.</summary>
    public void SetFontSize(int index, int start, int end, int halfPoints) => ForRuns(index, start, end, run =>
    {
        var size = Math.Clamp(halfPoints, SmallestHalfPoints, LargestHalfPoints);
        var properties = RunProperties(run);
        foreach (var name in new[] { "sz", "szCs" })
        {
            properties.Element(_w + name)?.Remove();
            PutInOrder(properties, new XElement(_w + name, new XAttribute(_w + "val", size)), RunOrder);
        }
    });

    /// <summary>Aligns a paragraph: "left", "center", "right" or "both" (justified).</summary>
    public void SetAlignment(int index, string align)
    {
        var paragraph = ParagraphElements()[index];
        var properties = paragraph.Element(_w + "pPr");
        if (properties is null)
        {
            properties = new XElement(_w + "pPr");
            paragraph.AddFirst(properties);
        }
        properties.Element(_w + "jc")?.Remove();
        var value = _w == Strict ? align switch { "left" => "start", "right" => "end", _ => align } : align;
        PutInOrder(properties, new XElement(_w + "jc", new XAttribute(_w + "val", value)), ParagraphOrder);
        IsDirty = true;
    }

    /// <summary>Starts a paragraph on a new page, or stops it doing so.</summary>
    public void SetPageBreakBefore(int index, bool on)
    {
        var paragraph = ParagraphElements()[index];
        var properties = paragraph.Element(_w + "pPr");
        if (properties is null)
        {
            if (!on) return;
            properties = new XElement(_w + "pPr");
            paragraph.AddFirst(properties);
        }
        properties.Element(_w + "pageBreakBefore")?.Remove();
        if (on) PutInOrder(properties, new XElement(_w + "pageBreakBefore"), ParagraphOrder);
        IsDirty = true;
    }

    /// <summary>How each paragraph looks as a whole, for showing it on screen.</summary>
    public IReadOnlyList<ParagraphFormat> Formats()
    {
        var paragraphs = ParagraphElements();
        var lists = ListMarkers(paragraphs);
        return paragraphs.Select((p, i) => Format(p, lists[i])).ToList();
    }

    private ParagraphFormat Format(XElement paragraph, ListMarker? list)
    {
        var runs = RunSpans(paragraph).Where(s => s.End > s.Start).Select(s => s.Run).ToList();
        // A paragraph with no text shows what text typed into it would get.
        List<XElement?> sample = runs.Count > default(int) ? [.. runs] : [paragraph.Elements(_w + "r").FirstOrDefault()];
        bool All(RunFormat kind) => sample.All(r => Has(paragraph, r, kind));
        string? Shared(Func<XElement?, string> read)
        {
            var values = sample.Select(read).Distinct().ToList();
            return values.Count == 1 ? values[default] : null;
        }

        var justification = paragraph.Element(_w + "pPr")?.Element(_w + "jc") ?? InheritedParagraphProperty(paragraph, "jc");
        var align = justification?.Attribute(_w + "val")?.Value switch
        {
            "center" => "center",
            "right" or "end" => "right",
            "both" or "distribute" => "both",
            _ => "left"
        };
        var sizes = sample.Select(r => HalfPointsIn(paragraph, r)).Distinct().ToList();
        var (styleId, styleName) = StyleOf(paragraph);
        return new ParagraphFormat(
            align, All(RunFormat.Bold), All(RunFormat.Italic), All(RunFormat.Underline), sizes.Count == 1 ? sizes[default] : null,
            styleId, styleName, Shared(r => FontIn(paragraph, r) ?? string.Empty), Shared(r => ColourIn(paragraph, r)), list, SpansOf(paragraph),
            paragraph.Element(_w + "pPr")?.Element(_w + "pageBreakBefore") is { } pageBreak && IsOn(pageBreak));
    }

    public IReadOnlyList<TextSpan> Spans(int index) => SpansOf(ParagraphElements()[index]);

    private List<TextSpan> SpansOf(XElement paragraph) => RunSpans(paragraph).Where(s => s.End > s.Start).Select(s => new TextSpan(
        s.Start, s.End - s.Start, Has(paragraph, s.Run, RunFormat.Bold), Has(paragraph, s.Run, RunFormat.Italic), Has(paragraph, s.Run, RunFormat.Underline),
        HalfPointsIn(paragraph, s.Run), FontIn(paragraph, s.Run) ?? string.Empty, ColourIn(paragraph, s.Run),
        (string?)RunProperty(paragraph, s.Run, "highlight")?.Attribute(_w + "val"))).ToList();

    public void SetHighlight(int index, int start, int end, string? name) => ForRuns(index, start, end, run =>
    {
        run.Element(_w + "rPr")?.Element(_w + "highlight")?.Remove();
        if (name is not null) PutInOrder(RunProperties(run), new XElement(_w + "highlight", new XAttribute(_w + "val", name)), RunOrder);
    });

    /// <summary>
    /// Gives a range a character style, which is one of <see cref="AvailableCharacterStyles"/>, adding its definition to
    /// the file when it lacks one. A null id takes the style off.
    /// </summary>
    public void SetCharacterStyle(int index, int start, int end, string? id)
    {
        var (_, lo, hi) = Bounds(index, start, end);
        if (lo == hi) return;
        var resolved = id is null ? null : ResolveCharacterStyle(id);
        if (id is not null && resolved is null) return;
        ForRuns(index, start, end, run =>
        {
            run.Element(_w + "rPr")?.Element(_w + "rStyle")?.Remove();
            if (resolved is not null) PutInOrder(RunProperties(run), new XElement(_w + "rStyle", new XAttribute(_w + "val", resolved)), RunOrder);
        });
    }

    // ---- Page layout ----

    /// <summary>The paper size and margins of the document's final section. Missing values read as US Letter with one-inch margins.</summary>
    public PageSetup GetPage()
    {
        var section = _main.Root!.Element(_w + "body")?.Element(_w + "sectPr");
        var size = section?.Element(_w + "pgSz");
        var margin = section?.Element(_w + "pgMar");
        int Read(XElement? e, string name, int fallback) => int.TryParse(e?.Attribute(_w + name)?.Value, out var value) ? value : fallback;
        return new PageSetup(Read(size, "w", 12240), Read(size, "h", 15840), Read(margin, "top", 1440), Read(margin, "right", 1440), Read(margin, "bottom", 1440), Read(margin, "left", 1440));
    }

    public void SetPage(PageSetup page)
    {
        var body = _main.Root!.Element(_w + "body") ?? throw new InvalidDataException("The document has no body.");
        var section = body.Element(_w + "sectPr");
        if (section is null)
        {
            section = new XElement(_w + "sectPr");
            body.Add(section);
        }
        var size = section.Element(_w + "pgSz");
        if (size is null)
        {
            size = new XElement(_w + "pgSz");
            PutInOrder(section, size, SectionOrder);
        }
        size.SetAttributeValue(_w + "w", page.Width);
        size.SetAttributeValue(_w + "h", page.Height);
        size.SetAttributeValue(_w + "orient", page.Landscape ? "landscape" : null);
        var margin = section.Element(_w + "pgMar");
        if (margin is null)
        {
            margin = new XElement(_w + "pgMar", new XAttribute(_w + "header", 720), new XAttribute(_w + "footer", 720), new XAttribute(_w + "gutter", 0));
            PutInOrder(section, margin, SectionOrder);
        }
        margin.SetAttributeValue(_w + "top", page.Top);
        margin.SetAttributeValue(_w + "right", page.Right);
        margin.SetAttributeValue(_w + "bottom", page.Bottom);
        margin.SetAttributeValue(_w + "left", page.Left);
        IsDirty = true;
    }

    // A section break is stored on the last paragraph of its section (the final section's on the body).
    // Joining must leave every section that still has text laid out as it was.
    private void JoinSections(XElement upper, XElement lower)
    {
        var above = upper.Element(_w + "pPr")?.Element(_w + "sectPr");
        var below = lower.Element(_w + "pPr")?.Element(_w + "sectPr");
        if (above is null)
        {
            // Both are in the same section, so a break on the lower paragraph moves up to the joined one.
            if (below is null) return;
            var format = upper.Element(_w + "pPr") ?? new XElement(_w + "pPr");
            if (format.Parent is null) upper.AddFirst(format);
            PutInOrder(format, new XElement(below), ParagraphOrder);
        }
        else if (below is not null)
        {
            // The lower paragraph was all of its section, so that section goes and the upper one stays as it was.
            KeepInheritedHeaders(below, SectionAfter(lower));
        }
        else if (IsLastInBody(lower))
        {
            // The final section would be left empty (a blank page in Word), so the upper section becomes the final one.
            var body = lower.Parent!;
            body.Element(_w + "sectPr")?.Remove();
            body.Add(new XElement(above));
            above.Remove();
        }
    }

    private bool IsLastInBody(XElement paragraph) => paragraph.Parent?.Name == _w + "body" && paragraph.ElementsAfterSelf().All(e =>
        e.Name.LocalName is "sectPr" or "bookmarkStart" or "bookmarkEnd" or "commentRangeStart" or "commentRangeEnd" or "proofErr" or "permStart" or "permEnd");

    private XElement? SectionAfter(XElement paragraph) =>
        paragraph.ElementsAfterSelf(_w + "p").Select(p => p.Element(_w + "pPr")?.Element(_w + "sectPr")).FirstOrDefault(s => s is not null)
        ?? paragraph.Parent?.Element(_w + "sectPr");

    /// <summary>A section without its own header or footer uses the one before it, so those of a removed section are handed on.</summary>
    private void KeepInheritedHeaders(XElement removed, XElement? next)
    {
        if (next is null) return;
        foreach (var reference in removed.Elements().Where(e => e.Name == _w + "headerReference" || e.Name == _w + "footerReference"))
        {
            var type = (string?)reference.Attribute(_w + "type");
            if (!next.Elements(reference.Name).Any(e => (string?)e.Attribute(_w + "type") == type))
                PutInOrder(next, new XElement(reference), SectionOrder);
        }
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
