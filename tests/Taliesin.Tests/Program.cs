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
const string Ns = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
var editPath = Path.Combine(folder, "editing.docx");
WriteDocx(editPath, $"<w:document {Ns}><w:body><w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Hello world, hello</w:t></w:r></w:p><w:p><w:r><w:t>Second</w:t></w:r></w:p><w:p><w:r><w:drawing/></w:r></w:p></w:body></w:document>");
static string MainXml(string docx)
{
    using var zipped = ZipFile.OpenRead(docx);
    using var reader = new StreamReader(zipped.GetEntry("word/document.xml")!.Open());
    return reader.ReadToEnd();
}

var searching = DocxPackage.Load(editPath);
Check(searching.Find("hello", false, 0, 0, false) == (0, 0), "find ignores case");
Check(searching.Find("hello", true, 0, 0, false) == (0, 13), "find can match case");
Check(searching.Find("hello", false, 0, 1, false) == (0, 13), "find moves past the offset");
Check(searching.Find("Second", true, 2, 0, false) == (1, 0), "find wraps round the document");
Check(searching.Find("hello", false, 0, 13, true) == (0, 0), "find backwards stops before the offset");
Check(searching.Find("hello", false, 0, 14, true) == (0, 13), "find backwards finds the later match");
Check(searching.Find("nothing", false, 0, 0, false) is null && searching.Find("", false, 0, 0, false) is null, "no match");
Check(searching.CountMatches("hello", false) == 2 && searching.CountMatches("hello", true) == 1, "match counts");

var inserting = DocxPackage.Load(editPath);
Check(inserting.InsertText(1, 0, 0, "X") == (1, 1) && inserting.Paragraphs()[1] == "XSecond", "single-line insert");
Check(inserting.InsertText(0, 5, 6, "A\nB\r\nC") == (2, 1), "multi-line insert reports where it ends");
Check(inserting.Paragraphs().SequenceEqual(["HelloA", "B", "C, hello", "XSecond", ""]), "multi-line insert makes paragraphs");
var insertedPath = Path.Combine(folder, "inserted.docx");
inserting.Save(insertedPath);
Check(MainXml(insertedPath).Split("<w:b />").Length == 4, "new paragraphs keep the formatting");

var replacing = DocxPackage.Load(editPath);
Check(replacing.ReplaceAll("zzz", "x", true) == 0 && !replacing.IsDirty, "replace all with no match changes nothing");
Check(replacing.ReplaceAll("hello", "Hi", false) == 2 && replacing.Paragraphs()[0] == "Hi world, Hi", "replace all");
var mixedPath = Path.Combine(folder, "mixed.docx");
WriteDocx(mixedPath, $"<w:document {Ns}><w:body><w:p><w:r><w:rPr><w:b/></w:rPr><w:t xml:space=\"preserve\">Bold </w:t></w:r><w:r><w:t>plain</w:t></w:r></w:p></w:body></w:document>");
var mixed = DocxPackage.Load(mixedPath);
mixed.ReplaceText(0, 5, 5, "mixed");
var mixedOut = Path.Combine(folder, "mixed-out.docx");
mixed.Save(mixedOut);
Check(mixed.Paragraphs()[0] == "Bold mixed" && MainXml(mixedOut).Split("<w:r>").Length == 3, "replacing inside one run keeps both runs");
mixed.ReplaceText(0, 3, 4, "X");
Check(mixed.Paragraphs()[0] == "BolXxed", "replacing across runs");

var deleting = DocxPackage.Load(editPath);
Check(!deleting.DeleteParagraph(2), "a picture paragraph can't be deleted");
Check(deleting.DeleteParagraph(1) && deleting.Paragraphs().SequenceEqual(["Hello world, hello", ""]), "a text paragraph is deleted");
deleting.DeleteParagraphs(0, 1);
Check(deleting.Paragraphs().Count == 1 && !deleting.Paragraphs()[0].Contains('H'), "deleting everything leaves the picture paragraph, emptied");
var cellPath = Path.Combine(folder, "cell.docx");
WriteDocx(cellPath, $"<w:document {Ns}><w:body><w:tbl><w:tr><w:tc><w:p><w:r><w:t>Only</w:t></w:r></w:p></w:tc></w:tr></w:tbl><w:p/></w:body></w:document>");
var cell = DocxPackage.Load(cellPath);
Check(!cell.DeleteParagraph(0) && !cell.DeleteParagraph(1), "a table cell's only paragraph and the paragraph closing a table stay");
var lone = DocxPackage.Load(mergePath);
lone.DeleteParagraphs(0, 2);
Check(lone.Paragraphs().Count == 2, "paragraphs that can't go are kept");
const string Section = "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr>";
var formatPath = Path.Combine(folder, "format.docx");
WriteDocx(formatPath, $"<w:document {Ns}><w:body><w:p><w:r><w:t>Hello world</w:t></w:r></w:p><w:p><w:r><w:rPr><w:sz w:val=\"20\"/></w:rPr><w:t>Small</w:t></w:r></w:p>{Section}</w:body></w:document>");
var formatting = DocxPackage.Load(formatPath);
formatting.SetFormat(0, 6, 11, RunFormat.Bold, true);
Check(formatting.Paragraphs()[0] == "Hello world", "formatting leaves the text alone");
Check(formatting.IsFormatted(0, 6, 11, RunFormat.Bold) && !formatting.IsFormatted(0, 0, 11, RunFormat.Bold) && !formatting.IsFormatted(0, 0, 5, RunFormat.Bold), "bold applies to the range only");
Check(!formatting.Formats()[0].Bold, "a partly bold paragraph isn't shown bold");
var boldPath = Path.Combine(folder, "bold.docx");
formatting.Save(boldPath);
Check(MainXml(boldPath).Split("<w:b />").Length == 2, "one bold run saved");
formatting.SetFormat(0, 0, 11, RunFormat.Bold, true);
Check(formatting.Formats()[0].Bold, "whole paragraph bold");
formatting.SetFormat(0, 0, 11, RunFormat.Bold, false);
Check(!formatting.Formats()[0].Bold && !formatting.IsFormatted(0, 0, 11, RunFormat.Bold), "bold turned off");
formatting.SetFormat(1, 0, 5, RunFormat.Underline, true);
formatting.SetFormat(1, 0, 5, RunFormat.Bold, true);
Check(formatting.Formats()[1].Underline && formatting.Formats()[1].Bold, "underline and bold");
formatting.Save(boldPath);
Check(MainXml(boldPath).Contains("<w:b /><w:sz"), "properties are written in the order Word expects");
formatting.ChangeFontSize(1, 0, 5, 2);
Check(formatting.Formats()[1].HalfPoints == 22, "font size grows by a point");
formatting.ChangeFontSize(0, 0, 5, 2);
Check(formatting.Formats()[0].HalfPoints is null, "mixed sizes report none");

var typing = DocxPackage.Load(formatPath);
typing.SetFormat(0, 6, 11, RunFormat.Bold, true);
typing.EditParagraphText(0, "Hello worlds");
Check(typing.Paragraphs()[0] == "Hello worlds" && typing.IsFormatted(0, 6, 12, RunFormat.Bold) && !typing.IsFormatted(0, 0, 5, RunFormat.Bold), "typing keeps formatting elsewhere");
typing.EditParagraphText(0, "Hi worlds");
Check(typing.Paragraphs()[0] == "Hi worlds" && typing.IsFormatted(0, 3, 9, RunFormat.Bold) && !typing.IsFormatted(0, 0, 2, RunFormat.Bold), "deleting keeps formatting elsewhere");
typing.SplitParagraph(0, 3);
Check(typing.Paragraphs().Take(2).SequenceEqual(["Hi ", "worlds"]) && typing.IsFormatted(1, 0, 6, RunFormat.Bold) && !typing.IsFormatted(0, 0, 3, RunFormat.Bold), "splitting keeps each run's formatting");

var aligning = DocxPackage.Load(formatPath);
aligning.SetAlignment(0, "center");
var alignedPath = Path.Combine(folder, "aligned.docx");
aligning.Save(alignedPath);
Check(aligning.Formats()[0].Align == "center" && aligning.Formats()[1].Align == "left", "alignment");
Check(MainXml(alignedPath).Contains("<w:p><w:pPr><w:jc w:val=\"center\" /></w:pPr>"), "alignment is stored in the paragraph properties");

var paging = DocxPackage.Load(formatPath);
Check(paging.GetPage() == new PageSetup(12240, 15840, 1440, 1440, 1440, 1440) && !paging.GetPage().Landscape, "page read");
paging.SetPage(new PageSetup(15840, 12240, 720, 720, 720, 720));
var pagedPath = Path.Combine(folder, "paged.docx");
paging.Save(pagedPath);
var pagedXml = MainXml(pagedPath);
var repaged = DocxPackage.Load(pagedPath);
Check(repaged.GetPage() == new PageSetup(15840, 12240, 720, 720, 720, 720) && repaged.GetPage().Landscape, "page saved");
Check(pagedXml.Contains("w:orient=\"landscape\"") && pagedXml.Contains("w:header=\"720\""), "orientation set and other margin settings kept");
paging.SetPage(new PageSetup(12240, 15840, 1440, 1440, 1440, 1440));
paging.Save(pagedPath);
Check(!MainXml(pagedPath).Contains("w:orient"), "portrait removes the orientation");
var unsectioned = DocxPackage.Load(editPath);
Check(unsectioned.GetPage() == new PageSetup(12240, 15840, 1440, 1440, 1440, 1440), "default page when the file has none");
unsectioned.SetPage(new PageSetup(11906, 16838, 1440, 1440, 1440, 1440));
var unsectionedPath = Path.Combine(folder, "unsectioned.docx");
unsectioned.Save(unsectionedPath);
Check(DocxPackage.Load(unsectionedPath).GetPage().Width == 11906 && MainXml(unsectionedPath).EndsWith("</w:sectPr></w:body></w:document>"), "a section is created at the end of the body");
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
