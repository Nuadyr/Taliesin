using System.Globalization;
using System.Text;

namespace Taliesin.Core;

// Making a new, empty document from nothing. The result is an ordinary package, so it behaves exactly like one opened from a file.
public sealed partial class DocxPackage
{
    private const string PackageRelationshipTypeBase = "http://schemas.openxmlformats.org/package/2006/relationships/";
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string XmlHeader = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    /// <summary>The font new documents are set in. Taliesin ships it, under the SIL Open Font License.</summary>
    public const string DefaultFont = "Atkinson Hyperlegible Next";

    private const int LetterWidth = 12240;
    private const int LetterHeight = 15840;
    private const int A4Width = 11906;
    private const int A4Height = 16838;
    private const int OneInch = 1440;
    private const int HeaderFooterGap = 720;

    private static readonly string[] LetterRegions = ["US", "CA", "MX", "PH", "CL", "CO", "VE", "CR", "GT", "PA", "DO", "PR"];

    /// <summary>True when a country normally uses US Letter paper rather than A4.</summary>
    public static bool UsesLetterPaper(string? regionCode) =>
        regionCode is not null && Array.Exists(LetterRegions, r => string.Equals(r, regionCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A new document with one empty paragraph, the standard styles (Normal, Title, Heading 1 to 6), one-inch margins and
    /// the given paper. It is not dirty: nothing differs from an empty document until something is typed.
    /// </summary>
    public static DocxPackage CreateBlank(bool letterPaper = false)
    {
        var (width, height) = letterPaper ? (LetterWidth, LetterHeight) : (A4Width, A4Height);
        var created = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var parts = new List<(string Name, byte[] Data)>
        {
            (ContentTypesPart, Utf8(ContentTypesXml)),
            ("_rels/.rels", Utf8(PackageRelationshipsXml)),
            (MainPart, Utf8(DocumentXml(width, height))),
            (DocumentRelsPart, Utf8(DocumentRelationshipsXml)),
            (StylesPart, Utf8(StylesXml)),
            ("docProps/core.xml", Utf8(CorePropertiesXml(created))),
            ("docProps/app.xml", Utf8(AppPropertiesXml))
        };
        var package = new DocxPackage(parts);
        // Add the standard heading styles through the same code that adds them to an opened file, then fold them into the parts.
        foreach (var built in BuiltIns) package.ResolveStyle(built.Id);
        package.Commit();
        return package;
    }

    private static byte[] Utf8(string text) => new UTF8Encoding(false).GetBytes(text);

    private static readonly string ContentTypesXml = XmlHeader +
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/word/document.xml\" ContentType=\"" + DocumentContentType + "\"/>" +
        "<Override PartName=\"/word/styles.xml\" ContentType=\"" + StylesContentType + "\"/>" +
        "<Override PartName=\"/docProps/core.xml\" ContentType=\"application/vnd.openxmlformats-package.core-properties+xml\"/>" +
        "<Override PartName=\"/docProps/app.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.extended-properties+xml\"/>" +
        "</Types>";

    private static readonly string PackageRelationshipsXml = XmlHeader +
        "<Relationships xmlns=\"" + RelationshipsNamespace + "\">" +
        "<Relationship Id=\"rId1\" Type=\"" + RelationshipTypeBase + "officeDocument\" Target=\"word/document.xml\"/>" +
        "<Relationship Id=\"rId2\" Type=\"" + PackageRelationshipTypeBase + "metadata/core-properties\" Target=\"docProps/core.xml\"/>" +
        "<Relationship Id=\"rId3\" Type=\"" + RelationshipTypeBase + "extended-properties\" Target=\"docProps/app.xml\"/>" +
        "</Relationships>";

    private static readonly string DocumentRelationshipsXml = XmlHeader +
        "<Relationships xmlns=\"" + RelationshipsNamespace + "\">" +
        "<Relationship Id=\"rId1\" Type=\"" + RelationshipTypeBase + "styles\" Target=\"styles.xml\"/>" +
        "</Relationships>";

    private static string DocumentXml(int width, int height) => XmlHeader +
        "<w:document xmlns:w=\"" + WordNamespace + "\"><w:body><w:p/>" +
        $"<w:sectPr><w:pgSz w:w=\"{width}\" w:h=\"{height}\"/>" +
        $"<w:pgMar w:top=\"{OneInch}\" w:right=\"{OneInch}\" w:bottom=\"{OneInch}\" w:left=\"{OneInch}\" w:header=\"{HeaderFooterGap}\" w:footer=\"{HeaderFooterGap}\" w:gutter=\"0\"/>" +
        "</w:sectPr></w:body></w:document>";

    // The standard headings are added afterwards by CreateBlank; this holds the document defaults and the styles every file needs.
    private static readonly string StylesXml = XmlHeader +
        "<w:styles xmlns:w=\"" + WordNamespace + "\">" +
        "<w:docDefaults>" +
        "<w:rPrDefault><w:rPr><w:rFonts w:ascii=\"" + DefaultFont + "\" w:hAnsi=\"" + DefaultFont + "\" w:eastAsia=\"Calibri\" w:cs=\"Calibri\"/><w:sz w:val=\"22\"/><w:szCs w:val=\"22\"/></w:rPr></w:rPrDefault>" +
        "<w:pPrDefault><w:pPr><w:spacing w:after=\"160\" w:line=\"259\" w:lineRule=\"auto\"/></w:pPr></w:pPrDefault>" +
        "</w:docDefaults>" +
        "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/><w:qFormat/></w:style>" +
        "<w:style w:type=\"character\" w:default=\"1\" w:styleId=\"DefaultParagraphFont\"><w:name w:val=\"Default Paragraph Font\"/><w:uiPriority w:val=\"1\"/><w:semiHidden/><w:unhideWhenUsed/></w:style>" +
        "<w:style w:type=\"table\" w:default=\"1\" w:styleId=\"TableNormal\"><w:name w:val=\"Normal Table\"/><w:uiPriority w:val=\"99\"/><w:semiHidden/><w:unhideWhenUsed/>" +
        "<w:tblPr><w:tblInd w:w=\"0\" w:type=\"dxa\"/><w:tblCellMar><w:top w:w=\"0\" w:type=\"dxa\"/><w:left w:w=\"108\" w:type=\"dxa\"/><w:bottom w:w=\"0\" w:type=\"dxa\"/><w:right w:w=\"108\" w:type=\"dxa\"/></w:tblCellMar></w:tblPr></w:style>" +
        "<w:style w:type=\"numbering\" w:default=\"1\" w:styleId=\"NoList\"><w:name w:val=\"No List\"/><w:uiPriority w:val=\"99\"/><w:semiHidden/><w:unhideWhenUsed/></w:style>" +
        "</w:styles>";

    private static string CorePropertiesXml(string created) => XmlHeader +
        "<cp:coreProperties xmlns:cp=\"http://schemas.openxmlformats.org/package/2006/metadata/core-properties\" " +
        "xmlns:dc=\"http://purl.org/dc/elements/1.1/\" xmlns:dcterms=\"http://purl.org/dc/terms/\" " +
        "xmlns:dcmitype=\"http://purl.org/dc/dcmitype/\" xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\">" +
        $"<dcterms:created xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:created>" +
        $"<dcterms:modified xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:modified>" +
        "</cp:coreProperties>";

    private static readonly string AppPropertiesXml = XmlHeader +
        "<Properties xmlns=\"http://schemas.openxmlformats.org/officeDocument/2006/extended-properties\"><Application>Taliesin</Application></Properties>";
}
