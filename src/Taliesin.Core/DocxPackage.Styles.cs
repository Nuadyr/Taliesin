using System.Xml.Linq;

namespace Taliesin.Core;

// Paragraph styles: reading what a style gives a paragraph, and applying styles (adding the standard definitions when a file lacks them).
public sealed partial class DocxPackage
{
    private const string StylesPart = "word/styles.xml";
    private const string StylesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml";
    private const string NormalId = "Normal";
    private const string NormalName = "Normal";
    private const int MaxStyleDepth = 20;
    private const int HeadingPriority = 9;
    private const int TitlePriority = 10;

    private XElement? _stylesRoot;
    private bool _stylesResolved;
    private Dictionary<string, XElement>? _styleIndex;

    /// <summary>The standard styles the editor can add to a file. Word recognises them by <c>WordName</c>; the ids are the usual English ones.</summary>
    private sealed record BuiltInStyle(string Id, string WordName, string Display, int HalfPoints, bool Bold, bool Italic, int Before, int After, int Outline);

    private static readonly BuiltInStyle[] BuiltIns =
    [
        new("Title", "Title", "Title", 56, false, false, 0, 240, -1),
        new("Heading1", "heading 1", "Heading 1", 40, true, false, 360, 120, 0),
        new("Heading2", "heading 2", "Heading 2", 32, true, false, 280, 100, 1),
        new("Heading3", "heading 3", "Heading 3", 28, true, false, 240, 80, 2),
        new("Heading4", "heading 4", "Heading 4", 24, true, false, 200, 60, 3),
        new("Heading5", "heading 5", "Heading 5", 22, true, true, 200, 60, 4),
        new("Heading6", "heading 6", "Heading 6", 22, false, true, 200, 60, 5)
    ];

    /// <summary>The standard character styles the editor can add to a file.</summary>
    private sealed record BuiltInCharacterStyle(string Id, string WordName, string Display, bool Bold, bool Italic);

    private static readonly BuiltInCharacterStyle[] CharacterBuiltIns =
    [
        new("Strong", "Strong", "Strong", true, false),
        new("Emphasis", "Emphasis", "Emphasis", false, true),
        new("IntenseEmphasis", "Intense Emphasis", "Intense emphasis", true, true)
    ];

    // ---- Reading ----

    private XElement? StylesRoot()
    {
        if (_stylesResolved) return _stylesRoot;
        _stylesResolved = true;
        var root = Part(RelatedPart("styles") ?? StylesPart)?.Root;
        _stylesRoot = root is not null && root.Name == _w + "styles" ? root : null;
        return _stylesRoot;
    }

    private string StylesPartName() => RelatedPart("styles") ?? StylesPart;

    private Dictionary<string, XElement> StyleIndex() => _styleIndex ??= (StylesRoot()?.Elements(_w + "style") ?? Enumerable.Empty<XElement>())
        .Where(s => (string?)s.Attribute(_w + "styleId") is not null)
        .GroupBy(s => (string)s.Attribute(_w + "styleId")!)
        .ToDictionary(g => g.Key, g => g.First());

    private static bool IsTrue(string? value) => value is "1" or "true" or "on";

    /// <summary>The id of the style paragraphs get when they name none, or null when the file has no styles.</summary>
    private string? DefaultStyleId() => StylesRoot()?.Elements(_w + "style")
        .FirstOrDefault(s => (string?)s.Attribute(_w + "type") == "paragraph" && IsTrue((string?)s.Attribute(_w + "default")))
        ?.Attribute(_w + "styleId")?.Value;

    /// <summary>A paragraph's style followed by the styles it is based on.</summary>
    private IEnumerable<XElement> StyleChain(XElement paragraph)
    {
        var index = StyleIndex();
        var id = paragraph.Element(_w + "pPr")?.Element(_w + "pStyle")?.Attribute(_w + "val")?.Value;
        if (id is null || !index.ContainsKey(id)) id = DefaultStyleId();
        for (var depth = 0; id is not null && depth < MaxStyleDepth && index.TryGetValue(id, out var style); depth++)
        {
            yield return style;
            id = style.Element(_w + "basedOn")?.Attribute(_w + "val")?.Value;
        }
    }

    private XElement? DocumentDefaults(string group, string properties, string name) =>
        StylesRoot()?.Element(_w + "docDefaults")?.Element(_w + group)?.Element(_w + properties)?.Element(_w + name);

    /// <summary>A run property as the paragraph's style (or the document's defaults) gives it.</summary>
    private XElement? InheritedRunProperty(XElement paragraph, string name)
    {
        foreach (var style in StyleChain(paragraph))
            if (style.Element(_w + "rPr")?.Element(_w + name) is { } found) return found;
        return DocumentDefaults("rPrDefault", "rPr", name);
    }

    /// <summary>A paragraph property as the paragraph's style (or the document's defaults) gives it.</summary>
    private XElement? InheritedParagraphProperty(XElement paragraph, string name)
    {
        foreach (var style in StyleChain(paragraph))
            if (style.Element(_w + "pPr")?.Element(_w + name) is { } found) return found;
        return DocumentDefaults("pPrDefault", "pPr", name);
    }

    /// <summary>A run property as the run itself sets it, or else as its paragraph's style gives it. <paramref name="run"/> is null for text not yet typed.</summary>
    private XElement? RunProperty(XElement paragraph, XElement? run, string name) =>
        run?.Element(_w + "rPr")?.Element(_w + name)
        ?? CharacterChain(run).Select(s => s.Element(_w + "rPr")?.Element(_w + name)).FirstOrDefault(e => e is not null)
        ?? InheritedRunProperty(paragraph, name);

    private XElement ParagraphOf(XElement run) => run.Ancestors(_w + "p").First();

    private static string Capitalised(string text) => text.Length == default ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>The name a person sees for a style: our wording for the standard ones, else the file's name with a capital.</summary>
    private string DisplayName(XElement style)
    {
        var wordName = style.Element(_w + "name")?.Attribute(_w + "val")?.Value ?? (string?)style.Attribute(_w + "styleId") ?? NormalName;
        var built = BuiltIns.FirstOrDefault(b => string.Equals(b.WordName, wordName, StringComparison.OrdinalIgnoreCase));
        return built?.Display ?? Capitalised(wordName);
    }

    private (string Id, string Name) StyleOf(XElement paragraph)
    {
        var index = StyleIndex();
        var direct = paragraph.Element(_w + "pPr")?.Element(_w + "pStyle")?.Attribute(_w + "val")?.Value;
        var id = direct is not null && index.ContainsKey(direct) ? direct : DefaultStyleId() ?? NormalId;
        return (id, index.TryGetValue(id, out var style) ? DisplayName(style) : NormalName);
    }

    private string? StyleIdByName(string wordName) => StylesRoot()?.Elements(_w + "style")
        .FirstOrDefault(s => (string?)s.Attribute(_w + "type") == "paragraph"
            && string.Equals(s.Element(_w + "name")?.Attribute(_w + "val")?.Value, wordName, StringComparison.OrdinalIgnoreCase))
        ?.Attribute(_w + "styleId")?.Value;

    /// <summary>
    /// The styles to offer: Normal, Title and Heading 1 to 6 (whether or not the file defines them yet),
    /// then any other paragraph style the file marks for the style gallery or uses.
    /// </summary>
    private IEnumerable<XElement> CharacterChain(XElement? run)
    {
        var id = (string?)run?.Element(_w + "rPr")?.Element(_w + "rStyle")?.Attribute(_w + "val");
        for (var depth = 0; id is not null && depth < MaxStyleDepth && StyleIndex().TryGetValue(id, out var style); depth++)
        {
            yield return style;
            id = (string?)style.Element(_w + "basedOn")?.Attribute(_w + "val");
        }
    }

    public IReadOnlyList<ParagraphStyle> CharacterStyles() => (StylesRoot()?.Elements(_w + "style") ?? Enumerable.Empty<XElement>())
        .Where(s => (string?)s.Attribute(_w + "type") == "character" && s.Attribute(_w + "styleId") is not null && s.Element(_w + "semiHidden") is null)
        .Select(s => new ParagraphStyle((string)s.Attribute(_w + "styleId")!, DisplayName(s))).ToList();

    private string? CharacterStyleIdByName(string wordName) => StylesRoot()?.Elements(_w + "style")
        .FirstOrDefault(s => (string?)s.Attribute(_w + "type") == "character"
            && string.Equals(s.Element(_w + "name")?.Attribute(_w + "val")?.Value, wordName, StringComparison.OrdinalIgnoreCase))
        ?.Attribute(_w + "styleId")?.Value;

    /// <summary>The character styles to offer: Strong, Emphasis and Intense emphasis (whether or not the file defines them yet), then the file's others.</summary>
    public IReadOnlyList<ParagraphStyle> AvailableCharacterStyles()
    {
        var offered = CharacterBuiltIns.Select(b => new ParagraphStyle(CharacterStyleIdByName(b.WordName) ?? b.Id, b.Display)).ToList();
        var known = offered.Select(s => s.Id).ToHashSet();
        offered.AddRange(CharacterStyles().Where(s => !known.Contains(s.Id)));
        return offered;
    }

    /// <summary>The id to put on a run for a character style. Null when the style is unknown or the file can't take new styles.</summary>
    private string? ResolveCharacterStyle(string id)
    {
        var root = EnsureStylesRoot();
        if (root is null) return null;
        bool IsCharacter(string key) => StyleIndex().TryGetValue(key, out var style) && (string?)style.Attribute(_w + "type") == "character";
        if (IsCharacter(id)) return id;
        var built = CharacterBuiltIns.FirstOrDefault(b => b.Id == id);
        if (built is null) return null;
        if (CharacterStyleIdByName(built.WordName) is { } existing) return existing;
        // Another kind of style may already have the id.
        var free = built.Id;
        while (StyleIndex().ContainsKey(free) && !IsCharacter(free)) free += "Char";
        if (IsCharacter(free)) return free;
        var run = new XElement(_w + "rPr");
        if (built.Bold) run.Add(new XElement(_w + "b"), new XElement(_w + "bCs"));
        if (built.Italic) run.Add(new XElement(_w + "i"), new XElement(_w + "iCs"));
        AddStyle(root, new XElement(_w + "style",
            new XAttribute(_w + "type", "character"), new XAttribute(_w + "styleId", free),
            new XElement(_w + "name", new XAttribute(_w + "val", built.WordName)),
            new XElement(_w + "qFormat"),
            run));
        return free;
    }

    public IReadOnlyList<ParagraphStyle> AvailableStyles()
    {
        var offered = new List<ParagraphStyle> { new(DefaultStyleId() ?? NormalId, NormalName) };
        offered.AddRange(BuiltIns.Select(b => new ParagraphStyle(StyleIdByName(b.WordName) ?? b.Id, b.Display)));
        var known = offered.Select(s => s.Id).ToHashSet();
        var used = ParagraphElements()
            .Select(p => p.Element(_w + "pPr")?.Element(_w + "pStyle")?.Attribute(_w + "val")?.Value)
            .OfType<string>().ToHashSet();
        foreach (var style in StylesRoot()?.Elements(_w + "style") ?? Enumerable.Empty<XElement>())
        {
            var id = (string?)style.Attribute(_w + "styleId");
            if (id is null || (string?)style.Attribute(_w + "type") != "paragraph" || known.Contains(id)) continue;
            if (style.Element(_w + "qFormat") is null && !used.Contains(id)) continue;
            known.Add(id);
            offered.Add(new ParagraphStyle(id, DisplayName(style)));
        }
        return offered;
    }

    // ---- Applying ----

    private XElement NormalStyle() => new(_w + "style",
        new XAttribute(_w + "type", "paragraph"), new XAttribute(_w + "default", 1), new XAttribute(_w + "styleId", NormalId),
        new XElement(_w + "name", new XAttribute(_w + "val", NormalName)),
        new XElement(_w + "qFormat"));

    private XElement StyleDefinition(BuiltInStyle built, string baseId)
    {
        var paragraph = new XElement(_w + "pPr");
        var heading = built.Outline >= default(int);
        if (heading) paragraph.Add(new XElement(_w + "keepNext"), new XElement(_w + "keepLines"));
        paragraph.Add(new XElement(_w + "spacing", new XAttribute(_w + "before", built.Before), new XAttribute(_w + "after", built.After)));
        if (heading) paragraph.Add(new XElement(_w + "outlineLvl", new XAttribute(_w + "val", built.Outline)));

        var run = new XElement(_w + "rPr");
        if (built.Bold) run.Add(new XElement(_w + "b"), new XElement(_w + "bCs"));
        if (built.Italic) run.Add(new XElement(_w + "i"), new XElement(_w + "iCs"));
        run.Add(new XElement(_w + "sz", new XAttribute(_w + "val", built.HalfPoints)), new XElement(_w + "szCs", new XAttribute(_w + "val", built.HalfPoints)));

        return new XElement(_w + "style",
            new XAttribute(_w + "type", "paragraph"), new XAttribute(_w + "styleId", built.Id),
            new XElement(_w + "name", new XAttribute(_w + "val", built.WordName)),
            new XElement(_w + "basedOn", new XAttribute(_w + "val", baseId)),
            new XElement(_w + "next", new XAttribute(_w + "val", baseId)),
            new XElement(_w + "uiPriority", new XAttribute(_w + "val", heading ? HeadingPriority : TitlePriority)),
            new XElement(_w + "qFormat"),
            paragraph, run);
    }

    private XElement? EnsureStylesRoot()
    {
        if (StylesRoot() is { } known) return known;
        var created = EnsurePart("styles", StylesPart, StylesContentType,
            () => new XElement(_w + "styles", new XAttribute(XNamespace.Xmlns + "w", _w.NamespaceName), NormalStyle()));
        if (created?.Root is not { } root || root.Name != _w + "styles") return null;
        _stylesRoot = root;
        _stylesResolved = true;
        _styleIndex = null;
        return root;
    }

    private void AddStyle(XElement root, XElement style)
    {
        root.Add(style);
        Touch(StylesPartName());
        _styleIndex = null;
    }

    /// <summary>
    /// The id to put in a paragraph for a style the person picked, adding the standard definition to the file when it lacks one.
    /// Null when the style is unknown or the file can't take new styles.
    /// </summary>
    private string? ResolveStyle(string id)
    {
        var root = EnsureStylesRoot();
        if (root is null) return null;
        if (StyleIndex().ContainsKey(id)) return id;
        var built = BuiltIns.FirstOrDefault(b => b.Id == id);
        if (built is null) return null;
        // A file made in another language may already hold the style under a different id.
        if (StyleIdByName(built.WordName) is { } existing) return existing;
        var baseId = DefaultStyleId();
        if (baseId is null)
        {
            baseId = NormalId;
            if (!StyleIndex().ContainsKey(NormalId)) AddStyle(root, NormalStyle());
        }
        AddStyle(root, StyleDefinition(built, baseId));
        return built.Id;
    }

    /// <summary>
    /// Gives a paragraph a style, which is one of <see cref="AvailableStyles"/>. Returns false when the file can't take it.
    /// The paragraph's own character formatting is kept.
    /// </summary>
    public bool SetParagraphStyle(int index, string id)
    {
        var paragraph = ParagraphElements()[index];
        var normal = DefaultStyleId() ?? NormalId;
        var resolved = id == normal ? normal : ResolveStyle(id);
        if (resolved is null) return false;
        var properties = paragraph.Element(_w + "pPr");
        properties?.Element(_w + "pStyle")?.Remove();
        if (resolved != (DefaultStyleId() ?? NormalId))
        {
            if (properties is null)
            {
                properties = new XElement(_w + "pPr");
                paragraph.AddFirst(properties);
            }
            PutInOrder(properties, new XElement(_w + "pStyle", new XAttribute(_w + "val", resolved)), ParagraphOrder);
        }
        IsDirty = true;
        return true;
    }

    /// <summary>Gives a paragraph the style its own style says follows it (a heading is followed by Normal). Used for the paragraph made by pressing Enter at the end of one.</summary>
    public void ApplyNextStyle(int index)
    {
        var paragraph = ParagraphElements()[index];
        var current = StyleOf(paragraph).Id;
        var next = StyleIndex().TryGetValue(current, out var style) ? style.Element(_w + "next")?.Attribute(_w + "val")?.Value : null;
        if (next is not null && next != current && StyleIndex().ContainsKey(next)) SetParagraphStyle(index, next);
    }
}
