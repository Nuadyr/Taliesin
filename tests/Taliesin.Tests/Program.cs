using System.IO.Compression;
using Taliesin.Core;

const string Xml = """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>One</w:t><w:tab/><w:t>Two</w:t></w:r></w:p><w:p/></w:body></w:document>""";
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
Directory.Delete(folder, recursive: true);
Console.WriteLine("All checks passed.");

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
}
