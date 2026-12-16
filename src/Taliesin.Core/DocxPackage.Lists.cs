using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Taliesin.Core;

// Bulleted and numbered lists.
public sealed partial class DocxPackage
{
    private const string NumberingPart = "word/numbering.xml";
    private const string NumberingContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.numbering+xml";
    private const string BulletsName = "Taliesin bullets";
    private const string NumbersName = "Taliesin numbers";
    private const int ListLevels = 9;
    private const int ListIndentStep = 720;
    private const int ListHanging = 360;
    private const int FirstNumberId = 1;
    private const int LettersInAlphabet = 26;
    private const int LargestRoman = 3999;
    private static readonly string[] NumberFormats = ["decimal", "lowerLetter", "lowerRoman"];
    private static readonly string[] BulletGlyphs = ["•", "◦", "▪"];
    private static readonly (int Value, string Digits)[] RomanDigits =
        [(1000, "m"), (900, "cm"), (500, "d"), (400, "cd"), (100, "c"), (90, "xc"), (50, "l"), (40, "xl"), (10, "x"), (9, "ix"), (5, "v"), (4, "iv"), (1, "i")];

    private XElement? _numberingRoot;
    private bool _numberingResolved;

    // ---- Reading ----

    private XElement? NumberingRoot()
    {
        if (_numberingResolved) return _numberingRoot;
        _numberingResolved = true;
        var root = Part(NumberingPartName())?.Root;
        _numberingRoot = root is not null && root.Name == _w + "numbering" ? root : null;
        return _numberingRoot;
    }

    private string NumberingPartName() => RelatedPart("numbering") ?? NumberingPart;

    /// <summary>Which numbering definition and level a paragraph is in, from its own settings or its style's. Null when it isn't in a list.</summary>
    private (int NumId, int Level)? ListOf(XElement paragraph)
    {
        var own = paragraph.Element(_w + "pPr")?.Element(_w + "numPr");
        var styled = InheritedParagraphProperty(paragraph, "numPr");
        var numId = IntValue(own?.Element(_w + "numId")) ?? IntValue(styled?.Element(_w + "numId"));
        var level = IntValue(own?.Element(_w + "ilvl")) ?? IntValue(styled?.Element(_w + "ilvl")) ?? default;
        return numId is null or default(int) ? null : (numId.Value, Math.Clamp(level, default, ListLevels - 1));
    }

    private XElement? NumElement(int numId) =>
        NumberingRoot()?.Elements(_w + "num").FirstOrDefault(n => IntAttribute(n, "numId") == numId);

    private XElement? AbstractOf(int numId)
    {
        var abstractId = IntValue(NumElement(numId)?.Element(_w + "abstractNumId"));
        return abstractId is null ? null : NumberingRoot()?.Elements(_w + "abstractNum").FirstOrDefault(a => IntAttribute(a, "abstractNumId") == abstractId);
    }

    private XElement? LevelOf(XElement abstractNum, int level) =>
        abstractNum.Elements(_w + "lvl").FirstOrDefault(l => IntAttribute(l, "ilvl") == level);

    private string FormatOf(XElement? level) => level?.Element(_w + "numFmt")?.Attribute(_w + "val")?.Value ?? "decimal";

    private ListKind KindOf(int numId, int level) =>
        AbstractOf(numId) is not { } definition ? ListKind.None : FormatOf(LevelOf(definition, level)) == "bullet" ? ListKind.Bullet : ListKind.Number;

    /// <summary>Works out the marker for every paragraph, counting as Word does: a level counts on, and starts over after a higher level moves.</summary>
    private List<ListMarker?> ListMarkers(List<XElement> paragraphs)
    {
        var counters = new Dictionary<int, int?[]>();
        var seen = new HashSet<int>();
        return paragraphs.Select(p => MarkerFor(p, counters, seen)).ToList();
    }

    private ListMarker? MarkerFor(XElement paragraph, Dictionary<int, int?[]> counters, HashSet<int> seen)
    {
        if (ListOf(paragraph) is not var (numId, level) || AbstractOf(numId) is not { } definition) return null;
        var abstractId = IntAttribute(definition, "abstractNumId") ?? default;
        if (!counters.TryGetValue(abstractId, out var counts)) counters[abstractId] = counts = new int?[ListLevels];
        if (seen.Add(numId)) ApplyRestarts(numId, counts);

        var spec = LevelOf(definition, level);
        counts[level] = counts[level] is { } before ? before + 1 : IntValue(spec?.Element(_w + "start")) ?? 1;
        for (var deeper = level + 1; deeper < ListLevels; deeper++) counts[deeper] = null;

        var bullet = FormatOf(spec) == "bullet";
        var pattern = (string?)spec?.Element(_w + "lvlText")?.Attribute(_w + "val");
        var text = bullet ? BulletGlyph(pattern) : NumberText(definition, counts, pattern ?? $"%{level + 1}.");
        var (left, hanging) = IndentOf(paragraph, spec);
        return new ListMarker(bullet ? ListKind.Bullet : ListKind.Number, level, text, left, hanging);
    }

    /// <summary>A list that was started over (a numbering definition with a start-at override) begins again at that number.</summary>
    private void ApplyRestarts(int numId, int?[] counts)
    {
        foreach (var restart in NumElement(numId)?.Elements(_w + "lvlOverride") ?? Enumerable.Empty<XElement>())
        {
            var level = IntAttribute(restart, "ilvl");
            var start = IntValue(restart.Element(_w + "startOverride"));
            if (level is not { } at || start is not { } number || at < default(int) || at >= ListLevels) continue;
            counts[at] = number - 1;
            for (var deeper = at + 1; deeper < ListLevels; deeper++) counts[deeper] = null;
        }
    }

    private (int Left, int Hanging) IndentOf(XElement paragraph, XElement? spec)
    {
        int Read(params string[] names)
        {
            foreach (var source in new[] { paragraph.Element(_w + "pPr")?.Element(_w + "ind"), spec?.Element(_w + "pPr")?.Element(_w + "ind") })
            {
                var text = names.Select(n => (string?)source?.Attribute(_w + n)).FirstOrDefault(v => v is not null);
                if (int.TryParse(text, out var twips)) return twips;
            }
            return default;
        }
        return (Read("left", "start"), Read("hanging"));
    }

    private static string BulletGlyph(string? pattern) => pattern switch
    {
        null or "" => BulletGlyphs[default],
        "o" => BulletGlyphs[1],
        // Word draws these from its Symbol and Wingdings fonts, which most desktops lack.
        ['', ..] => BulletGlyphs[2],
        [>= '' and <= '', ..] => BulletGlyphs[default],
        _ => pattern
    };

    /// <summary>Fills a level's text pattern ("%1.%2.") with the current counts, each in its own number style.</summary>
    private string NumberText(XElement definition, int?[] counts, string pattern)
    {
        var text = new StringBuilder();
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] == '%' && i + 1 < pattern.Length && pattern[i + 1] is >= '1' and <= '9')
            {
                var at = pattern[i + 1] - '1';
                var spec = LevelOf(definition, at);
                text.Append(FormatNumber(counts[at] ?? IntValue(spec?.Element(_w + "start")) ?? 1, FormatOf(spec)));
                i++;
            }
            else text.Append(pattern[i]);
        }
        return text.ToString();
    }

    private static string FormatNumber(int value, string format)
    {
        var plain = value.ToString(CultureInfo.InvariantCulture);
        if (value < 1) return plain;
        switch (format)
        {
            case "decimalZero": return value.ToString("00", CultureInfo.InvariantCulture);
            case "lowerLetter": return new string((char)('a' + ((value - 1) % LettersInAlphabet)), ((value - 1) / LettersInAlphabet) + 1);
            case "upperLetter": return new string((char)('A' + ((value - 1) % LettersInAlphabet)), ((value - 1) / LettersInAlphabet) + 1);
            case "lowerRoman" when value <= LargestRoman: return Roman(value);
            case "upperRoman" when value <= LargestRoman: return Roman(value).ToUpperInvariant();
            case "none": return string.Empty;
            default: return plain;
        }
    }

    private static string Roman(int value)
    {
        var text = new StringBuilder();
        foreach (var (size, digits) in RomanDigits)
            for (; value >= size; value -= size) text.Append(digits);
        return text.ToString();
    }

    // ---- Changing ----

    /// <summary>
    /// Puts paragraphs in a list of the given kind, or takes them out of one (<see cref="ListKind.None"/>).
    /// Paragraphs already in a list of that kind are left alone. A numbered paragraph next to a numbered list joins it; otherwise numbering starts at 1.
    /// Returns false when the file can't take a list.
    /// </summary>
    public bool SetList(IReadOnlyList<int> indices, ListKind kind)
    {
        var paragraphs = ParagraphElements();
        if (kind == ListKind.None)
        {
            foreach (var index in indices) RemoveList(paragraphs[index]);
            IsDirty = true;
            return true;
        }
        var root = EnsureNumberingRoot();
        if (root is null) return false;
        foreach (var index in indices.Distinct().Order())
        {
            var paragraph = paragraphs[index];
            var current = ListOf(paragraph);
            if (current is { } now && KindOf(now.NumId, now.Level) == kind) continue;
            int numId;
            if (kind == ListKind.Bullet) numId = BulletListId(root);
            else
            {
                var above = index > default(int) && paragraph.ElementsBeforeSelf().LastOrDefault() == paragraphs[index - 1] ? ListOf(paragraphs[index - 1]) : null;
                var below = index + 1 < paragraphs.Count && paragraph.ElementsAfterSelf().FirstOrDefault() == paragraphs[index + 1] ? ListOf(paragraphs[index + 1]) : null;
                numId = NumberedNeighbour(above) ?? NumberedNeighbour(below) ?? NewNumberedListId(root);
            }
            SetNumbering(paragraph, numId, current?.Level ?? default);
        }
        IsDirty = true;
        return true;
    }

    /// <summary>The numbering definition of a neighbouring paragraph's list, when that list is numbered (a new numbered paragraph joins it).</summary>
    private int? NumberedNeighbour((int NumId, int Level)? neighbour) =>
        neighbour is { } list && KindOf(list.NumId, list.Level) == ListKind.Number ? list.NumId : null;

    /// <summary>Moves list paragraphs in (positive) or out (negative) by levels. Returns false when none of them could move.</summary>
    public bool ChangeListLevel(IReadOnlyList<int> indices, int delta)
    {
        var paragraphs = ParagraphElements();
        var moved = false;
        foreach (var index in indices)
        {
            if (ListOf(paragraphs[index]) is not var (numId, level)) continue;
            var next = Math.Clamp(level + delta, default, ListLevels - 1);
            if (next == level) continue;
            SetNumbering(paragraphs[index], numId, next);
            moved = true;
        }
        if (moved) IsDirty = true;
        return moved;
    }

    private void SetNumbering(XElement paragraph, int numId, int level)
    {
        var properties = paragraph.Element(_w + "pPr");
        if (properties is null)
        {
            properties = new XElement(_w + "pPr");
            paragraph.AddFirst(properties);
        }
        properties.Element(_w + "numPr")?.Remove();
        PutInOrder(properties, new XElement(_w + "numPr",
            new XElement(_w + "ilvl", new XAttribute(_w + "val", level)),
            new XElement(_w + "numId", new XAttribute(_w + "val", numId))), ParagraphOrder);
    }

    private void RemoveList(XElement paragraph)
    {
        paragraph.Element(_w + "pPr")?.Element(_w + "numPr")?.Remove();
        // A list the paragraph's style brings has to be switched off explicitly: numbering definition 0 means none.
        if (ListOf(paragraph) is not null) SetNumbering(paragraph, default, default);
    }

    private XElement? EnsureNumberingRoot()
    {
        if (NumberingRoot() is { } known) return known;
        var created = EnsurePart("numbering", NumberingPart, NumberingContentType,
            () => new XElement(_w + "numbering", new XAttribute(XNamespace.Xmlns + "w", _w.NamespaceName)));
        if (created?.Root is not { } root || root.Name != _w + "numbering") return null;
        _numberingRoot = root;
        _numberingResolved = true;
        return root;
    }

    private int NextId(XElement root, string element, string attribute, int first) =>
        Math.Max(first, root.Elements(_w + element).Select(e => IntAttribute(e, attribute)).OfType<int>().DefaultIfEmpty(first - 1).Max() + 1);

    private XElement ListLevel(int level, bool bullet) => new(_w + "lvl",
        new XAttribute(_w + "ilvl", level),
        new XElement(_w + "start", new XAttribute(_w + "val", 1)),
        new XElement(_w + "numFmt", new XAttribute(_w + "val", bullet ? "bullet" : NumberFormats[level % NumberFormats.Length])),
        new XElement(_w + "lvlText", new XAttribute(_w + "val", bullet ? BulletGlyphs[level % BulletGlyphs.Length] : $"%{level + 1}.")),
        new XElement(_w + "lvlJc", new XAttribute(_w + "val", "left")),
        new XElement(_w + "pPr", new XElement(_w + "ind", new XAttribute(_w + "left", ListIndentStep * (level + 1)), new XAttribute(_w + "hanging", ListHanging))));

    /// <summary>The numbering definition for our bullets or numbers (nine levels), added to the file the first time it is needed.</summary>
    private int AbstractFor(XElement root, bool bullet)
    {
        var name = bullet ? BulletsName : NumbersName;
        var found = root.Elements(_w + "abstractNum").FirstOrDefault(a => a.Element(_w + "name")?.Attribute(_w + "val")?.Value == name);
        if (found is not null && IntAttribute(found, "abstractNumId") is { } known) return known;

        var id = NextId(root, "abstractNum", "abstractNumId", default);
        var definition = new XElement(_w + "abstractNum", new XAttribute(_w + "abstractNumId", id),
            new XElement(_w + "multiLevelType", new XAttribute(_w + "val", "hybridMultilevel")),
            new XElement(_w + "name", new XAttribute(_w + "val", name)));
        for (var level = 0; level < ListLevels; level++) definition.Add(ListLevel(level, bullet));
        // Every abstractNum has to come before the first num.
        if (root.Elements(_w + "abstractNum").LastOrDefault() is { } last) last.AddAfterSelf(definition);
        else if (root.Elements(_w + "num").FirstOrDefault() is { } firstNum) firstNum.AddBeforeSelf(definition);
        else root.Add(definition);
        Touch(NumberingPartName());
        return id;
    }

    private void AddNum(XElement root, XElement num)
    {
        if (root.Element(_w + "numIdMacAtCleanup") is { } cleanup) cleanup.AddBeforeSelf(num);
        else root.Add(num);
        Touch(NumberingPartName());
    }

    private int BulletListId(XElement root)
    {
        var abstractId = AbstractFor(root, bullet: true);
        var existing = root.Elements(_w + "num").FirstOrDefault(n => IntValue(n.Element(_w + "abstractNumId")) == abstractId);
        if (existing is not null && IntAttribute(existing, "numId") is { } known) return known;
        var id = NextId(root, "num", "numId", FirstNumberId);
        AddNum(root, new XElement(_w + "num", new XAttribute(_w + "numId", id), new XElement(_w + "abstractNumId", new XAttribute(_w + "val", abstractId))));
        return id;
    }

    /// <summary>A new numbered list that starts at 1 even if other lists use the same definition.</summary>
    private int NewNumberedListId(XElement root)
    {
        var abstractId = AbstractFor(root, bullet: false);
        var id = NextId(root, "num", "numId", FirstNumberId);
        AddNum(root, new XElement(_w + "num", new XAttribute(_w + "numId", id),
            new XElement(_w + "abstractNumId", new XAttribute(_w + "val", abstractId)),
            new XElement(_w + "lvlOverride", new XAttribute(_w + "ilvl", 0), new XElement(_w + "startOverride", new XAttribute(_w + "val", 1)))));
        return id;
    }
}
