using System.IO.Compression;
using Taliesin.Core;

const string Xml = """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:pPr><w:jc w:val="center"/><w:sectPr/></w:pPr><w:r><w:rPr><w:b/></w:rPr><w:t>One</w:t><w:tab/><w:t>Two</w:t></w:r></w:p><w:p/></w:body></w:document>""";
var folder = Directory.CreateTempSubdirectory().FullName;
var source = Path.Combine(folder, "in.docx");
var copy = Path.Combine(folder, "out.docx");
WriteDocx(source, Xml, ("custom/unknown.bin", "keep me"));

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
var mergePath = Path.Combine(folder, "merge.docx");
WriteDocx(mergePath, "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:rPr><w:b/></w:rPr><w:t>A</w:t></w:r></w:p><w:p><w:pPr><w:sectPr/></w:pPr><w:r><w:t>B</w:t></w:r></w:p><w:p><w:r><w:drawing/></w:r></w:p></w:body></w:document>");
var merging = DocxPackage.Load(mergePath);
Check(merging.MergeWithPrevious(0) is null, "first paragraph can't merge");
Check(merging.MergeWithPrevious(2) is null, "picture paragraph refuses to merge");
Check(merging.MergeWithPrevious(1) == "A".Length, "merge reports the join position");
Check(merging.Paragraphs().SequenceEqual(["AB", ""]), "merged text");
var mergedOut = Path.Combine(folder, "merged.docx");
merging.Save(mergedOut);
using (var zipped = ZipFile.OpenRead(mergedOut))
{
    using var reader = new StreamReader(zipped.GetEntry("word/document.xml")!.Open());
    var xml = reader.ReadToEnd();
    Check(xml.Split("<w:sectPr").Length == 2, "section break kept once");
    Check(xml.Split("<w:b />").Length == 2, "bold on the first run kept");
}
var undoable = DocxPackage.Load(source);
var history = new EditHistory(undoable);
undoable.SetParagraphText(0, "A");
history.Record(coalesce: false);
undoable.SetParagraphText(0, "AB");
history.Record(coalesce: true);
undoable.SplitParagraph(0, 1);
history.Record(coalesce: false);
Check(undoable.Paragraphs().SequenceEqual(["A", "B", ""]), "edits applied");
Check(history.Undo() && undoable.Paragraphs().SequenceEqual(["AB", ""]), "undo the split");
Check(history.Undo() && undoable.Paragraphs()[0] == "One\tTwo" && !undoable.IsDirty, "typing undoes in one step, back to clean");
Check(!history.Undo() && !history.CanUndo, "nothing left to undo");
Check(history.Redo() && history.Redo() && undoable.Paragraphs().Count == 3, "redo both steps");
Check(!history.Redo() && !history.CanRedo, "nothing left to redo");
history.Undo();
undoable.SetParagraphText(0, "New");
history.Record(coalesce: false);
Check(!history.CanRedo, "a new edit clears redo");
var saving = DocxPackage.Load(source);
var savingHistory = new EditHistory(saving);
saving.SetParagraphText(0, "A");
savingHistory.Record(coalesce: false);
var savedPath = Path.Combine(folder, "saved.docx");
saving.Save(savedPath);
saving.Commit();
savingHistory.MarkSaved();
Check(!saving.IsDirty && saving.Differences(DocxPackage.Load(savedPath)).Count == default, "commit matches the saved file");
saving.SetParagraphText(0, "AB");
savingHistory.Record(coalesce: true);
Check(savingHistory.Undo() && saving.Paragraphs()[0] == "A" && !saving.IsDirty, "undo back to the saved text is unchanged");
Check(savingHistory.Undo() && saving.IsDirty, "undo past the saved text is changed");
saving.SetParagraphText(0, "Later");
savingHistory.Record(coalesce: false);
saving.Save(savedPath);
Check(DocxPackage.Load(savedPath).Paragraphs()[0] == "Later", "second save in place");
Directory.Delete(folder, recursive: true);
Console.WriteLine("All checks passed.");

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
}

static void WriteDocx(string path, string document, params (string Name, string Body)[] extra)
{
    using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
    foreach (var (name, body) in extra.Prepend(("word/document.xml", document)))
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(body);
    }
}
