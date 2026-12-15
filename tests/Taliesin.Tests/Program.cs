using System.IO.Compression;
using Taliesin.Core;

const string Xml = """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:pPr><w:jc w:val="center"/><w:sectPr/></w:pPr><w:r><w:rPr><w:b/></w:rPr><w:t>One</w:t><w:tab/><w:t>Two</w:t></w:r></w:p><w:p/></w:body></w:document>""";
var folder = Directory.CreateTempSubdirectory().FullName;
var source = Path.Combine(folder, "in.docx");
var copy = Path.Combine(folder, "out.docx");
using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
{
    foreach (var (name, body) in new[] { ("word/document.xml", Xml), ("custom/unknown.bin", "keep me") })
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(body);
    }
}

var original = DocxPackage.Load(source);
original.Save(copy);
Check(original.Paragraphs().SequenceEqual(["One\tTwo", ""]), "paragraph text");
Check(original.Differences(DocxPackage.Load(copy)).Count == default, "round trip");
const string Edited = "Changed";
original.SetParagraphText(0, Edited);
var editedPath = Path.Combine(folder, "edited.docx");
original.Save(editedPath);
var reloaded = DocxPackage.Load(editedPath);
Check(reloaded.Paragraphs()[0] == Edited, "edited text saved");
Check(reloaded.Differences(DocxPackage.Load(source)).SequenceEqual(["word/document.xml"]), "only the text part changed");
using (var zipped = ZipFile.OpenRead(editedPath))
{
    using var reader = new StreamReader(zipped.GetEntry("word/document.xml")!.Open());
    Check(reader.ReadToEnd().Contains("w:b"), "formatting kept");
}
var splitPackage = DocxPackage.Load(source);
splitPackage.SplitParagraph(0, "One".Length);
var splitPath = Path.Combine(folder, "split.docx");
splitPackage.Save(splitPath);
var splitResult = DocxPackage.Load(splitPath);
Check(splitResult.Paragraphs().SequenceEqual(["One", "\tTwo", ""]), "split text");
using (var zipped = ZipFile.OpenRead(splitPath))
{
    using var reader = new StreamReader(zipped.GetEntry("word/document.xml")!.Open());
    var xml = reader.ReadToEnd();
    Check(xml.Split("<w:sectPr").Length == 2, "section break not duplicated");
    Check(xml.Split("<w:jc").Length == 3, "paragraph formatting copied");
}
Directory.Delete(folder, recursive: true);
Console.WriteLine("All checks passed.");

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
}
