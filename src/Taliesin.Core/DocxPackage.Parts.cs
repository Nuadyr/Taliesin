using System.Xml;
using System.Xml.Linq;

namespace Taliesin.Core;

// Parts other than the document text (styles, numbering, the package's own bookkeeping).
// They are read when needed, and only the parts an edit actually changes are written back differently.
public sealed partial class DocxPackage
{
    private const string ContentTypesPart = "[Content_Types].xml";
    private const string DocumentRelsPart = "word/_rels/document.xml.rels";
    private const string WordFolder = "word/";
    private const string DocumentContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml";
    private const string RelationshipTypeBase = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
    private static readonly XNamespace ContentTypesNs = "http://schemas.openxmlformats.org/package/2006/content-types";
    private static readonly XNamespace RelationshipsNs = "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly Dictionary<string, XDocument> _docs = [];
    private readonly HashSet<string> _touched = [];

    /// <summary>Names of the parts a save writes differently from the file as it was loaded (or last saved).</summary>
    public IReadOnlyList<string> PendingParts()
    {
        var names = new List<string>();
        if (IsDirty) names.Add(MainPart);
        names.AddRange(_touched);
        return names;
    }

    private bool HasPart(string name) => _docs.ContainsKey(name) || _parts.Any(p => p.Name == name);

    /// <summary>The XML of a part, or null when the part is missing or isn't well-formed. Changes only count once the part is passed to <see cref="Touch"/>.</summary>
    private XDocument? Part(string name)
    {
        if (_docs.TryGetValue(name, out var known)) return known;
        var at = _parts.FindIndex(p => p.Name == name);
        if (at < default(int)) return null;
        try
        {
            using var stream = new MemoryStream(_parts[at].Data);
            return _docs[name] = XDocument.Load(stream, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private void Touch(string name) => _touched.Add(name);

    private static byte[] Bytes(XDocument document)
    {
        using var buffer = new MemoryStream();
        document.Save(buffer, SaveOptions.DisableFormatting);
        return buffer.ToArray();
    }

    /// <summary>The part the document points to for a kind of content ("styles", "numbering", "theme"), or null when it points to none.</summary>
    private string? RelatedPart(string kind)
    {
        var target = Part(DocumentRelsPart)?.Root?.Elements()
            .Where(e => ((string?)e.Attribute("Type"))?.EndsWith("/" + kind, StringComparison.Ordinal) == true)
            .Select(e => (string?)e.Attribute("Target"))
            .FirstOrDefault();
        if (string.IsNullOrEmpty(target)) return null;
        return target.StartsWith('/') ? target[1..] : WordFolder + target;
    }

    /// <summary>
    /// The XML of a part of the given kind, adding an empty one (and the package entries that point to it) when the file has none.
    /// Null when that can't be done safely: the part exists but can't be read, or the file uses the strict flavour of the format.
    /// </summary>
    private XDocument? EnsurePart(string kind, string defaultName, string contentType, Func<XElement> root)
    {
        var name = RelatedPart(kind) ?? defaultName;
        if (HasPart(name)) return Part(name);
        if (_w != Transitional || !Register(name, contentType, kind)) return null;
        var created = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root());
        _docs[name] = created;
        Touch(name);
        return created;
    }

    /// <summary>Adds the content type and the document relationship a new part needs. False when the package's own bookkeeping can't be read.</summary>
    private bool Register(string partName, string contentType, string kind)
    {
        if ((HasPart(ContentTypesPart) && Part(ContentTypesPart) is null) || (HasPart(DocumentRelsPart) && Part(DocumentRelsPart) is null)) return false;
        var types = Part(ContentTypesPart) ?? NewContentTypes();
        var relationships = Part(DocumentRelsPart) ?? NewRelationships();
        if (types.Root is not { } typesRoot || relationships.Root is not { } relationshipsRoot) return false;

        var absolute = "/" + partName;
        if (!typesRoot.Elements().Any(e => e.Name.LocalName == "Override" && (string?)e.Attribute("PartName") == absolute))
        {
            typesRoot.Add(new XElement(typesRoot.Name.Namespace + "Override", new XAttribute("PartName", absolute), new XAttribute("ContentType", contentType)));
            Touch(ContentTypesPart);
        }

        var target = partName.StartsWith(WordFolder, StringComparison.Ordinal) ? partName[WordFolder.Length..] : absolute;
        var linked = relationshipsRoot.Elements().Any(e => (string?)e.Attribute("Target") == target || (string?)e.Attribute("Target") == absolute);
        if (!linked)
        {
            var used = relationshipsRoot.Elements().Select(e => (string?)e.Attribute("Id")).OfType<string>().ToHashSet();
            var number = 1;
            while (used.Contains($"rId{number}")) number++;
            relationshipsRoot.Add(new XElement(relationshipsRoot.Name.Namespace + "Relationship",
                new XAttribute("Id", $"rId{number}"), new XAttribute("Type", RelationshipTypeBase + kind), new XAttribute("Target", target)));
            Touch(DocumentRelsPart);
        }
        return true;
    }

    private XDocument NewContentTypes()
    {
        var created = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(ContentTypesNs + "Types",
                new XElement(ContentTypesNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(ContentTypesNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(ContentTypesNs + "Override", new XAttribute("PartName", "/" + MainPart), new XAttribute("ContentType", DocumentContentType))));
        _docs[ContentTypesPart] = created;
        Touch(ContentTypesPart);
        return created;
    }

    private XDocument NewRelationships()
    {
        var created = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), new XElement(RelationshipsNs + "Relationships"));
        _docs[DocumentRelsPart] = created;
        Touch(DocumentRelsPart);
        return created;
    }

    /// <summary>The number in an element's w:val attribute, or null when there isn't one.</summary>
    private int? IntValue(XElement? element) =>
        int.TryParse((string?)element?.Attribute(_w + "val"), out var value) ? value : null;

    /// <summary>The number in one of an element's attributes, or null when there isn't one.</summary>
    private int? IntAttribute(XElement element, string name) =>
        int.TryParse((string?)element.Attribute(_w + name), out var value) ? value : null;
}
