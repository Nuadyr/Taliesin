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

// Paragraph styles, fonts and colours, lists.
const string Three = "<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p><w:r><w:t>Two</w:t></w:r></w:p><w:p><w:r><w:t>Three</w:t></w:r></w:p>";
var characterStylesPath = Path.Combine(folder, "styled.docx");
WriteDocx(characterStylesPath, $"<w:document {Ns}><w:body>{Three}</w:body></w:document>");
var styling = DocxPackage.Load(characterStylesPath);
Check(styling.AvailableStyles().Select(s => s.Name).SequenceEqual(["Normal", "Title", "Heading 1", "Heading 2", "Heading 3", "Heading 4", "Heading 5", "Heading 6"]), "the standard styles are offered");
Check(!styling.PendingParts().Any(), "nothing pending before an edit");
Check(styling.SetParagraphStyle(0, "Heading1"), "a heading style is applied");
Check(styling.PendingParts().Order().SequenceEqual(["[Content_Types].xml", "word/_rels/document.xml.rels", "word/document.xml", "word/styles.xml"]), "the styles part and its entries are pending");
var headed = styling.Formats()[0];
Check(headed.StyleId == "Heading1" && headed.StyleName == "Heading 1" && headed.Bold && headed.HalfPoints == 40, "a heading reads back bold at its size");
Check(styling.Formats()[1].StyleName == "Normal" && !styling.Formats()[1].Bold, "other paragraphs stay Normal");
var stylesSaved = Path.Combine(folder, "styles-saved.docx");
styling.Save(stylesSaved);
Check(styling.Differences(DocxPackage.Load(stylesSaved)).Order().SequenceEqual(styling.PendingParts().Order()), "a save changes exactly the pending parts");
var stylesXml = PartXml(stylesSaved, "word/styles.xml");
Check(stylesXml.Contains("w:styleId=\"Heading1\"") && stylesXml.Contains("w:val=\"heading 1\"") && stylesXml.Contains("w:styleId=\"Normal\""), "the heading and Normal definitions are written");
Check(PartXml(stylesSaved, "[Content_Types].xml").Contains("/word/styles.xml") && PartXml(stylesSaved, "word/_rels/document.xml.rels").Contains("styles.xml"), "the styles part is registered");
Check(MainXml(stylesSaved).Contains("<w:pStyle w:val=\"Heading1\" />"), "the paragraph names its style");
styling.Commit();
Check(!styling.PendingParts().Any() && styling.Differences(DocxPackage.Load(stylesSaved)).Count == default, "commit matches the saved file");
var restyled = DocxPackage.Load(stylesSaved);
Check(restyled.Formats()[0].StyleName == "Heading 1" && restyled.Formats()[0].HalfPoints == 40, "a saved heading reads back");
Check(restyled.SetParagraphStyle(1, "Heading1") && restyled.SetParagraphStyle(2, "Heading2"), "a second and third heading");
Check(PartCount(restyled, "Heading1") == 1 || restyled.PendingParts().Contains("word/styles.xml"), "styles are added once");
Check(restyled.SetParagraphStyle(0, "Normal") && restyled.Formats()[0].StyleName == "Normal" && !restyled.Formats()[0].Bold, "Normal takes the heading style off");
Check(!restyled.SetParagraphStyle(0, "NoSuchStyle"), "an unknown style is refused");
restyled.ChangeFontSize(1, 0, 3, 2);
Check(restyled.Formats()[1].HalfPoints == 42, "size changes start from the heading's size");
restyled.SetFormat(1, 0, 3, RunFormat.Bold, false);
Check(!restyled.Formats()[1].Bold && !restyled.IsFormatted(1, 0, 3, RunFormat.Bold), "bold can be switched off on a bold heading");

var splitHeading = DocxPackage.Load(stylesSaved);
splitHeading.SplitParagraph(0, "One".Length);
splitHeading.ApplyNextStyle(1);
Check(splitHeading.Formats()[0].StyleName == "Heading 1" && splitHeading.Formats()[1].StyleName == "Normal", "Enter after a heading starts a Normal paragraph");

const string Styles = "<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
    "<w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii=\"Cambria\" w:hAnsi=\"Cambria\"/><w:sz w:val=\"24\"/></w:rPr></w:rPrDefault></w:docDefaults>" +
    "<w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Standard\"><w:name w:val=\"Normal\"/></w:style>" +
    "<w:style w:type=\"paragraph\" w:styleId=\"berschrift1\"><w:name w:val=\"heading 1\"/><w:basedOn w:val=\"Standard\"/><w:next w:val=\"Standard\"/><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:rPr><w:b/><w:color w:val=\"1F3864\"/><w:sz w:val=\"36\"/></w:rPr></w:style>" +
    "<w:style w:type=\"paragraph\" w:styleId=\"Quote\"><w:name w:val=\"Quote\"/><w:basedOn w:val=\"Standard\"/><w:qFormat/><w:rPr><w:i/></w:rPr></w:style>" +
    "</w:styles>";
var foreignPath = Path.Combine(folder, "foreign.docx");
WriteDocx(foreignPath, $"<w:document {Ns}><w:body><w:p><w:pPr><w:pStyle w:val=\"berschrift1\"/></w:pPr><w:r><w:t>Title</w:t></w:r></w:p><w:p><w:r><w:t>Body</w:t></w:r></w:p></w:body></w:document>", ("word/styles.xml", Styles));
var foreign = DocxPackage.Load(foreignPath);
var foreignFormats = foreign.Formats();
Check(foreignFormats[0].StyleId == "berschrift1" && foreignFormats[0].StyleName == "Heading 1" && foreignFormats[0].Bold && foreignFormats[0].HalfPoints == 36 && foreignFormats[0].Align == "center" && foreignFormats[0].Colour == "1F3864", "a style in another language's id is read by its name");
Check(foreignFormats[1].StyleName == "Normal" && foreignFormats[1].HalfPoints == 24 && foreignFormats[1].Font == "Cambria" && foreignFormats[1].Italic == false, "document defaults reach unstyled paragraphs");
var offered = foreign.AvailableStyles();
Check(offered.Any(s => s.Id == "berschrift1" && s.Name == "Heading 1") && offered.Any(s => s.Id == "Quote" && s.Name == "Quote") && offered.First().Id == "Standard", "the file's own styles are offered under their own ids");
Check(foreign.SetParagraphStyle(1, "Heading1") is false || foreign.Formats()[1].StyleId == "berschrift1", "the existing heading is reused, not duplicated");
Check(foreign.SetParagraphStyle(1, "Quote") && foreign.Formats()[1].Italic && foreign.PendingParts().Order().SequenceEqual(["word/document.xml"]), "an existing style needs no new parts");
Check(foreign.SetParagraphStyle(1, "Standard") && foreign.Formats()[1].StyleId == "Standard", "the default style clears the paragraph's style");

var looking = DocxPackage.Load(formatPath);
looking.SetFont(0, 0, 5, "Noto Serif");
looking.SetColour(0, 0, 5, "c00000");
var lookingFormat = looking.Formats()[0];
Check(lookingFormat.Font is null && lookingFormat.Colour is null, "mixed fonts and colours report none");
looking.SetFont(0, 0, 11, "Noto Serif");
looking.SetColour(0, 0, 11, "C00000");
Check(looking.Formats()[0].Font == "Noto Serif" && looking.Formats()[0].Colour == "C00000", "a font and colour for the whole paragraph");
Check(looking.Formats()[1].Font == "" && looking.Formats()[1].Colour == "auto", "other paragraphs are unchanged");
var lookPath = Path.Combine(folder, "look.docx");
looking.Save(lookPath);
var lookXml = MainXml(lookPath);
Check(lookXml.Contains("<w:rFonts w:ascii=\"Noto Serif\" w:hAnsi=\"Noto Serif\" w:cs=\"Noto Serif\" /><w:color w:val=\"C00000\" />"), "font and colour are written in the order Word expects");
Check(looking.Differences(DocxPackage.Load(lookPath)).SequenceEqual(["word/document.xml"]) && looking.PendingParts().SequenceEqual(["word/document.xml"]), "fonts and colours touch only the text part");
looking.SetFont(0, 0, 11, null);
looking.SetColour(0, 0, 11, "auto");
Check(looking.Formats()[0].Font == "" && looking.Formats()[0].Colour == "auto" && !MainXml(Save(looking)).Contains("w:color"), "default font and automatic colour remove the settings");
var threw = false;
try { looking.SetColour(0, 0, 5, "red"); } catch (ArgumentException) { threw = true; }
Check(threw, "a colour must be hex digits");
foreign.SetColour(0, 0, 5, "auto");
Check(foreign.Formats()[0].Colour == "AUTO".ToLowerInvariant(), "automatic colour overrides a style's colour");
const string Theme = "<a:theme xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><a:themeElements><a:fontScheme name=\"x\"><a:majorFont><a:latin typeface=\"Calibri Light\"/></a:majorFont><a:minorFont><a:latin typeface=\"Calibri\"/></a:minorFont></a:fontScheme></a:themeElements></a:theme>";
var themedPath = Path.Combine(folder, "themed.docx");
WriteDocx(themedPath, $"<w:document {Ns}><w:body><w:p><w:r><w:rPr><w:rFonts w:asciiTheme=\"majorHAnsi\"/></w:rPr><w:t>Big</w:t></w:r></w:p><w:p><w:r><w:t>Plain</w:t></w:r></w:p></w:body></w:document>", ("word/theme/theme1.xml", Theme));
var themed = DocxPackage.Load(themedPath);
Check(themed.Formats()[0].Font == "Calibri Light" && themed.FontsInUse().SequenceEqual(["Calibri Light"]), "theme fonts are looked up");

var listing = DocxPackage.Load(characterStylesPath);
Check(listing.SetList([0, 1], ListKind.Bullet), "bullets are applied");
Check(listing.Formats()[0].List is { Kind: ListKind.Bullet, Level: 0, Text: "•" } && listing.Formats()[1].List?.Text == "•" && listing.Formats()[2].List is null, "bullets read back");
Check(listing.Formats()[0].List!.LeftTwips == 720 && listing.Formats()[0].List!.HangingTwips == 360, "a bullet has a hanging indent");
Check(listing.PendingParts().Order().SequenceEqual(["[Content_Types].xml", "word/_rels/document.xml.rels", "word/document.xml", "word/numbering.xml"]), "the numbering part and its entries are pending");
Check(listing.SetList([2], ListKind.Number) && listing.Formats()[2].List?.Text == "1.", "numbering starts at 1");
Check(listing.SetList([1], ListKind.Number) && listing.Formats()[1].List?.Text == "1." && listing.Formats()[2].List?.Text == "2.", "a numbered paragraph above continues the list");
Check(listing.SetList([0], ListKind.None) && listing.Formats()[0].List is null && listing.Formats()[1].List?.Text == "1.", "a list can be removed");
Check(listing.ChangeListLevel([2], 1) && listing.Formats()[2].List is { Level: 1, Text: "a." }, "moving in makes a nested level with its own style");
Check(!listing.ChangeListLevel([0], 1), "a plain paragraph can't move in a list");
Check(listing.ChangeListLevel([2], -1) && listing.Formats()[2].List?.Text == "2." && !listing.ChangeListLevel([2], -1), "moving out, and not past the first level");
var listPath = Path.Combine(folder, "list.docx");
listing.Save(listPath);
Check(listing.Differences(DocxPackage.Load(listPath)).Order().SequenceEqual(listing.PendingParts().Order()), "a list save changes exactly the pending parts");
var numberingXml = PartXml(listPath, "word/numbering.xml");
Check(numberingXml.Contains("<w:numFmt w:val=\"bullet\" />") && numberingXml.Contains("w:val=\"lowerLetter\"") && numberingXml.Contains("<w:startOverride"), "the numbering definitions are written");
Check(numberingXml.IndexOf("<w:abstractNum ", StringComparison.Ordinal) < numberingXml.IndexOf("<w:num ", StringComparison.Ordinal) && numberingXml.LastIndexOf("<w:abstractNum ", StringComparison.Ordinal) < numberingXml.IndexOf("<w:num ", StringComparison.Ordinal), "abstract definitions come before numbered ones");
Check(MainXml(listPath).Contains("<w:numPr><w:ilvl w:val=\"0\" /><w:numId w:val=\"2\" /></w:numPr>"), "a paragraph names its list");
Check(DocxPackage.Load(listPath).Formats()[2].List?.Text == "2.", "a saved list reads back");

var restarting = DocxPackage.Load(characterStylesPath);
restarting.SetList([0, 1], ListKind.Number);
restarting.SetList([2], ListKind.Number);
Check(restarting.Formats().Select(f => f.List?.Text).SequenceEqual(["1.", "2.", "3."]), "adjacent numbered paragraphs form one list");
restarting.SetList([1], ListKind.None);
restarting.SetList([1], ListKind.None);
Check(restarting.Formats().Select(f => f.List?.Text).SequenceEqual(["1.", null, "2."]), "a list continues after a gap until restarted");
var separate = DocxPackage.Load(characterStylesPath);
separate.SetList([0], ListKind.Number);
separate.SetList([2], ListKind.Number);
Check(separate.Formats().Select(f => f.List?.Text).SequenceEqual(["1.", null, "1."]), "a separate numbered list starts again at 1");
Check(separate.SetList([0, 2], ListKind.Number) && separate.Formats()[0].List?.Text == "1.", "applying the same kind again changes nothing");
separate.SetList([0, 2], ListKind.Bullet);
Check(separate.Formats().Select(f => f.List?.Text).SequenceEqual(["•", null, "•"]), "numbers can switch to bullets");
var again = separate.PendingParts().Count;
separate.SetList([1], ListKind.Bullet);
Check(separate.PendingParts().Count == again && separate.Formats()[1].List?.Text == "•", "bullets share one definition");

const string Numbering = "<w:numbering xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
    "<w:abstractNum w:abstractNumId=\"7\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"3\"/><w:numFmt w:val=\"upperRoman\"/><w:lvlText w:val=\"(%1)\"/><w:pPr><w:ind w:left=\"1000\" w:hanging=\"500\"/></w:pPr></w:lvl>" +
    "<w:lvl w:ilvl=\"1\"><w:numFmt w:val=\"decimal\"/><w:lvlText w:val=\"%1.%2\"/></w:lvl></w:abstractNum>" +
    "<w:abstractNum w:abstractNumId=\"8\"><w:lvl w:ilvl=\"0\"><w:numFmt w:val=\"bullet\"/><w:lvlText w:val=\"&#xF0B7;\"/></w:lvl></w:abstractNum>" +
    "<w:num w:numId=\"4\"><w:abstractNumId w:val=\"7\"/></w:num><w:num w:numId=\"5\"><w:abstractNumId w:val=\"8\"/></w:num>" +
    "<w:num w:numId=\"6\"><w:abstractNumId w:val=\"7\"/><w:lvlOverride w:ilvl=\"0\"><w:startOverride w:val=\"1\"/></w:lvlOverride></w:num></w:numbering>";
string Item(int numId, int level, string text) => $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"{level}\"/><w:numId w:val=\"{numId}\"/></w:numPr><w:ind w:left=\"1200\"/></w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";
var ownListPath = Path.Combine(folder, "own-list.docx");
WriteDocx(ownListPath, $"<w:document {Ns}><w:body>{Item(4, 0, "a")}{Item(4, 0, "b")}{Item(4, 1, "c")}{Item(5, 0, "d")}{Item(6, 0, "e")}</w:body></w:document>", ("word/numbering.xml", Numbering));
var ownList = DocxPackage.Load(ownListPath);
Check(ownList.Formats().Select(f => f.List?.Text).SequenceEqual(["(III)", "(IV)", "IV.1", "•", "(I)"]), "a file's own numbering is counted: start values, roman, nested text, symbol bullets, restarts");
Check(ownList.Formats()[0].List is { LeftTwips: 1200, HangingTwips: 500 } && ownList.Formats()[3].List?.Kind == ListKind.Bullet, "a paragraph's own indent beats the level's");
Check(ownList.SetList([4], ListKind.Bullet) && ownList.Formats()[4].List?.Text == "•" && ownList.PendingParts().Order().SequenceEqual(["word/document.xml", "word/numbering.xml"]), "new definitions go into the file's own numbering part");
var ownSaved = Path.Combine(folder, "own-list-saved.docx");
ownList.Save(ownSaved);
Check(DocxPackage.Load(ownSaved).Formats().Select(f => f.List?.Text).SequenceEqual(["(III)", "(IV)", "IV.1", "•", "•"]), "the file's lists survive the edit");
Check(!PartXml(ownSaved, "word/numbering.xml").Contains("w:abstractNumId=\"7\" w:abstractNumId"), "existing definitions are kept");
var ended = DocxPackage.Load(ownListPath);
ended.SetList([0, 1, 2, 3, 4], ListKind.None);
Check(ended.Formats().All(f => f.List is null), "all of a file's lists can be removed");

const string StyledList = "<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/></w:style>" +
    "<w:style w:type=\"paragraph\" w:styleId=\"ListBullet\"><w:name w:val=\"List Bullet\"/><w:basedOn w:val=\"Normal\"/><w:pPr><w:numPr><w:numId w:val=\"5\"/></w:numPr></w:pPr></w:style></w:styles>";
var styleListPath = Path.Combine(folder, "style-list.docx");
WriteDocx(styleListPath, $"<w:document {Ns}><w:body><w:p><w:pPr><w:pStyle w:val=\"ListBullet\"/></w:pPr><w:r><w:t>x</w:t></w:r></w:p></w:body></w:document>", ("word/styles.xml", StyledList), ("word/numbering.xml", Numbering));
var styleList = DocxPackage.Load(styleListPath);
Check(styleList.Formats()[0].List?.Text == "•", "a list that comes from a style is recognised");
styleList.SetList([0], ListKind.None);
Check(styleList.Formats()[0].List is null && MainXml(Save(styleList)).Contains("<w:numId w:val=\"0\" />"), "a style's list is switched off with numbering 0");

var strictPath = Path.Combine(folder, "strict.docx");
WriteDocx(strictPath, "<w:document xmlns:w=\"http://purl.oclc.org/ooxml/wordprocessingml/main\"><w:body><w:p><w:r><w:t>S</w:t></w:r></w:p></w:body></w:document>");
var strict = DocxPackage.Load(strictPath);
Check(!strict.SetList([0], ListKind.Bullet) && !strict.SetParagraphStyle(0, "Heading1") && !strict.PendingParts().Any(), "strict files are refused without being changed");
Check(strict.SetParagraphStyle(0, "Normal"), "Normal needs no new parts");

var brokenPath = Path.Combine(folder, "broken.docx");
WriteDocx(brokenPath, $"<w:document {Ns}><w:body>{Three}</w:body></w:document>", ("word/styles.xml", "not xml"));
var broken = DocxPackage.Load(brokenPath);
Check(broken.Formats().Count == 3 && !broken.SetParagraphStyle(0, "Heading1"), "a styles part that can't be read is left alone");

string Save(DocxPackage package)
{
    var path = Path.Combine(folder, $"{Guid.NewGuid():N}.docx");
    package.Save(path);
    return path;
}

static string PartXml(string docx, string part)
{
    using var zipped = ZipFile.OpenRead(docx);
    using var reader = new StreamReader(zipped.GetEntry(part)!.Open());
    return reader.ReadToEnd();
}

static int PartCount(DocxPackage package, string text) => package.AvailableStyles().Count(s => s.Id == text);

// ---- New documents ----
var blank = DocxPackage.CreateBlank();
Check(!blank.IsDirty && blank.Paragraphs().SequenceEqual([""]), "a blank document has one empty paragraph and is unchanged");
Check(blank.AvailableStyles().Select(s => s.Name).Take(3).SequenceEqual(["Normal", "Title", "Heading 1"]), "a blank document offers the standard styles");
Check(PartCount(blank, "Heading1") == 1 && PartCount(blank, "Title") == 1, "standard styles are defined in the blank document");
Check(blank.GetPage() is { Width: 11906, Height: 16838, Top: 1440 }, "a blank document is A4 with one-inch margins");
Check(DocxPackage.CreateBlank(letterPaper: true).GetPage() is { Width: 12240, Height: 15840 }, "a blank document can be Letter");
Check(DocxPackage.UsesLetterPaper("us") && !DocxPackage.UsesLetterPaper("GB") && !DocxPackage.UsesLetterPaper(null), "Letter paper regions");
var blankPath = Path.Combine(folder, "blank.docx");
blank.Save(blankPath);
using (var zipped = ZipFile.OpenRead(blankPath))
{
    foreach (var required in new[] { "[Content_Types].xml", "_rels/.rels", "word/document.xml", "word/_rels/document.xml.rels", "word/styles.xml", "docProps/core.xml", "docProps/app.xml" })
        Check(zipped.GetEntry(required) is not null, $"blank document has {required}");
}
var reopenedBlank = DocxPackage.Load(blankPath);
Check(reopenedBlank.Paragraphs().SequenceEqual([""]) && reopenedBlank.Differences(blank).Count == default, "a blank document saves and reopens unchanged");
reopenedBlank.SetParagraphText(0, "Hello");
reopenedBlank.SplitParagraph(0, 5);
Check(reopenedBlank.SetParagraphStyle(0, "Heading1") && reopenedBlank.SetList([1], ListKind.Bullet), "a blank document takes styles and lists like any other");
var editedBlank = Path.Combine(folder, "blank-edited.docx");
reopenedBlank.Save(editedBlank);
var editedReload = DocxPackage.Load(editedBlank);
Check(editedReload.Paragraphs().SequenceEqual(["Hello", ""]) && editedReload.Formats()[default].StyleName == "Heading 1" && editedReload.Formats()[1].List?.Kind == ListKind.Bullet, "edits to a new document survive a save");
Check(PartXml(editedBlank, "[Content_Types].xml").Contains("numbering"), "lists add the numbering part to a new document");
var bytes = reopenedBlank.ToBytes();
Check(DocxPackage.Load(bytes).Paragraphs().SequenceEqual(["Hello", ""]), "a document can be written to and read from memory");

// ---- Version history ----
var store = new VersionStore(Path.Combine(folder, "versions"));
var doc = Path.Combine(folder, "history.docx");
Check(!store.HasHistory(doc) && store.List(doc).Count == default, "no history to begin with");
var first = store.Add(doc, [1, 2, 3], kind: VersionKind.Original);
Check(store.Add(doc, [1, 2, 3]).Id == first.Id && store.List(doc).Count == 1, "identical content isn't stored twice");
Thread.Sleep(5);
var second = store.Add(doc, [4, 5, 6]);
Check(store.List(doc).Select(v => v.Id).SequenceEqual([second.Id, first.Id]), "versions list newest first");
Check(store.Read(doc, first.Id).SequenceEqual(new byte[] { 1, 2, 3 }), "a version reads back exactly");
store.Add(doc, [4, 5, 6], "Sent to client");
Check(store.List(doc)[default].Label == "Sent to client" && store.List(doc).Count == 2, "naming the newest version names it in place");
store.Add(doc, [4, 5, 6], "Second name");
Check(store.List(doc).Count == 3 && store.List(doc).Select(v => v.Label).Contains("Sent to client") && store.List(doc)[default].Label == "Second name", "naming an already named version keeps the first name");
store.Delete(doc, store.List(doc)[default].Id);
store.Rename(doc, first.Id, "  Start ");
Check(store.List(doc).Any(v => v.Label == "Start"), "rename trims");
store.Rename(doc, first.Id, "");
Check(store.List(doc).All(v => v.Id != first.Id || v.Label is null), "an empty name clears it");
var copy2 = Path.Combine(folder, "copy.docx");
store.CopyHistory(doc, copy2);
Check(store.List(copy2).Count == 2 && store.Read(copy2, second.Id).SequenceEqual(new byte[] { 4, 5, 6 }), "Save as copies the history");
store.Delete(doc, first.Id);
Check(store.List(doc).Count == 1 && store.List(copy2).Count == 2, "deleting a version leaves the copy's history alone");
var rejected = false;
try { store.Read(doc, "../x"); } catch (ArgumentException) { rejected = true; }
Check(rejected, "version ids can't escape the folder");
var many = Path.Combine(folder, "many.docx");
for (var i = 0; i < 205; i++) store.Add(many, BitConverter.GetBytes(i));
Check(store.List(many).Count == 200, "automatic versions are capped at 200");
Check(store.Read(many, store.List(many)[default].Id).SequenceEqual(BitConverter.GetBytes(204)), "the cap drops the oldest, not the newest");

// ---- Comparing versions ----
var diff = TextDiff.Compare(["a", "b", "c", "d"], ["a", "c", "x", "d"]);
Check(string.Join("|", diff.Select(d => $"{d.Kind}:{d.Text}")) == "Same:a|Removed:b|Same:c|Added:x|Same:d", "diff finds removed and added paragraphs");
Check(TextDiff.Compare(["a"], ["a"]).All(d => d.Kind == DiffKind.Same), "identical text has no changes");
Check(TextDiff.Compare([], ["a"]).Single().Kind == DiffKind.Added && TextDiff.Compare(["a"], []).Single().Kind == DiffKind.Removed, "diff against empty");

// ---- Noticing outside changes ----
var stamped = Path.Combine(folder, "stamped.bin");
Check(FileStamp.Read(stamped) is null, "a missing file has no stamp");
File.WriteAllBytes(stamped, [1, 2, 3]);
var stamp = FileStamp.Read(stamped);
Check(stamp == FileStamp.Of([1, 2, 3]), "a file and its bytes have the same stamp");
var writtenAt = File.GetLastWriteTimeUtc(stamped);
File.WriteAllBytes(stamped, [1, 2, 4]);
File.SetLastWriteTimeUtc(stamped, writtenAt);
Check(FileStamp.Read(stamped) != stamp, "a change is seen even with the same size and time");

// ---- Saying why a file won't open ----
string Why(string file, byte[]? content)
{
    var target = Path.Combine(folder, file);
    if (content is not null) File.WriteAllBytes(target, content);
    try
    {
        DocxPackage.Load(File.ReadAllBytes(target));
    }
    catch (Exception error)
    {
        return OpenProblem.Describe(target, error);
    }
    return string.Empty;
}
Check(Why("missing.docx", null).Contains("wasn't found"), "a missing file is named as missing");
Check(Why("empty.docx", []).Contains("is empty"), "an empty file is named as empty");
Check(Why("text.docx", "plain text"u8.ToArray()).Contains("isn't a Word"), "a text file is not called a Word document");
Check(Why("locked.docx", [0xD0, 0xCF, 0x11, 0xE0, 0]).Contains("password protected"), "a protected or old file is named");
Check(Why("broken.docx", "PK broken"u8.ToArray()).Contains("damaged"), "a damaged file is named as damaged");
Check(OpenProblem.Describe(folder, new UnauthorizedAccessException()).Contains("is a folder"), "a folder is named as one");

// ---- Crash recovery ----
var recovery = new RecoveryStore(Path.Combine(folder, "recovery"));
var id = RecoveryStore.NewId();
recovery.Write(id, "/tmp/x.docx", "x.docx", bytes, FileStamp.Of(bytes));
Check(File.ReadAllText(Path.Combine(folder, "recovery", id + ".json")).Contains(FileStamp.Of(bytes)), "a recovery copy keeps the file's stamp");
Check(recovery.Abandoned().Count == default, "this session's own copy isn't offered back");
Check(DocxPackage.Load(recovery.Read(id)).Paragraphs().SequenceEqual(["Hello", ""]), "a recovery copy reads back");
var stale = RecoveryStore.NewId();
File.WriteAllBytes(Path.Combine(folder, "recovery", stale + ".docx"), bytes);
File.WriteAllText(Path.Combine(folder, "recovery", stale + ".json"), $$"""{"Id":"{{stale}}","OriginalPath":null,"Title":"Untitled","SavedUtc":"2020-01-01T00:00:00Z","ProcessId":{{int.MaxValue}},"ProcessStartTicks":1}""");
Check(recovery.Abandoned().Select(e => e.Id).SequenceEqual([stale]), "a copy from a session that has ended is offered back");
recovery.Delete(stale);
recovery.Delete(id);
Check(recovery.Abandoned().Count == default, "deleted copies are gone");

// ---- Checking a saved file with Python ----
var checkedGood = SaveValidator.ValidateAsync(blankPath).GetAwaiter().GetResult();
if (checkedGood.Outcome == ValidationOutcome.Unavailable) Console.WriteLine("Python not found: skipping the save-check tests.");
else
{
    Check(checkedGood.Outcome == ValidationOutcome.Valid, "a good document passes the Python check");
    var junk = Path.Combine(folder, "junk.docx");
    File.WriteAllText(junk, "not a zip");
    Check(SaveValidator.ValidateAsync(junk).GetAwaiter().GetResult().Outcome == ValidationOutcome.Invalid, "a damaged file fails the Python check");
    var cut = Path.Combine(folder, "cut.docx");
    WriteDocx(cut, "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>");
    Check(SaveValidator.ValidateAsync(cut).GetAwaiter().GetResult().Outcome == ValidationOutcome.Invalid, "a file with broken XML fails the Python check");
}

// ---- Page breaks ----
var breaking = DocxPackage.Load(source);
breaking.SetPageBreakBefore(1, true);
Check(breaking.Formats()[1].PageBreakBefore && !breaking.Formats()[0].PageBreakBefore && breaking.IsDirty, "a page break is set on one paragraph");
breaking.SplitParagraph(1, 0);
Check(breaking.Formats()[1].PageBreakBefore && !breaking.Formats()[2].PageBreakBefore, "splitting doesn't duplicate a page break");
var breakingPath = Path.Combine(folder, "page-break.docx");
breaking.Save(breakingPath);
var breakingReopened = DocxPackage.Load(breakingPath);
Check(breakingReopened.Formats()[1].PageBreakBefore, "a page break is saved");
breakingReopened.SetPageBreakBefore(1, false);
Check(!breakingReopened.Formats()[1].PageBreakBefore, "a page break can be removed");

// ---- Deleting across paragraphs ----
var ranged = DocxPackage.CreateBlank(true);
ranged.InsertText(0, 0, 0, "alpha beta\ngamma delta\nepsilon zeta");
Check(ranged.DeleteRange(0, 2, 2, 3), "a range across paragraphs can be deleted");
Check(ranged.Paragraphs().SequenceEqual(["alilon zeta"]), "deleting across paragraphs joins what is left");
var within = DocxPackage.CreateBlank(true);
within.InsertText(0, 0, 0, "alpha beta");
Check(within.DeleteRange(0, 1, 0, 4) && within.Paragraphs()[0] == "aa beta", "deleting within one paragraph works");

// ---- Undo baseline for restored or recovered work ----
var restored = DocxPackage.Load(bytes);
restored.MarkDirty();
var restoredHistory = new EditHistory(restored, startsSaved: false);
restored.SetParagraphText(0, "Changed");
restoredHistory.Record(coalesce: false);
Check(restoredHistory.Undo() && restored.IsDirty, "undoing back to restored text still counts as unsaved");

// ---- Joining across pictures and section breaks ----
static string Sect(int width, string references = "") => $"<w:sectPr>{references}<w:pgSz w:w=\"{width}\" w:h=\"15840\"/></w:sectPr>";
static string Para(string text, string section = "") => $"<w:p><w:pPr>{section}</w:pPr><w:r><w:t>{text}</w:t></w:r></w:p>";
DocxPackage Sectioned(string body)
{
    var path = Path.Combine(folder, $"{Guid.NewGuid():N}.docx");
    WriteDocx(path, $"<w:document {Ns} xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><w:body>{body}</w:body></w:document>");
    return DocxPackage.Load(path);
}
string Body(DocxPackage package) => MainXml(Save(package));
// The page width each section break gives, in document order.
string Widths(DocxPackage package) => string.Join(",", System.Text.RegularExpressions.Regex.Matches(Body(package), "w:pgSz w:w=\"(\\d+)\"").Select(m => m.Groups[1].Value));

var pictured = Sectioned($"{Para("A")}<w:p><w:r><w:drawing/></w:r><w:r><w:rPr><w:i/></w:rPr><w:t>B</w:t></w:r><w:r><w:drawing/></w:r></w:p>");
Check(pictured.MergeWithPrevious(1) == 1 && pictured.Paragraphs().SequenceEqual(["AB"]), "a paragraph holding pictures can be joined");
Check(Body(pictured).Split("<w:drawing").Length == 3 && Body(pictured).Contains("<w:i />"), "joining keeps pictures and formatting");

var linked = Sectioned($"{Para("A")}<w:p><w:bookmarkStart w:id=\"0\" w:name=\"here\"/><w:hyperlink w:anchor=\"here\"><w:r><w:t>link</w:t></w:r></w:hyperlink><w:bookmarkEnd w:id=\"0\"/></w:p>");
Check(linked.MergeWithPrevious(1) == 1 && linked.Paragraphs().SequenceEqual(["Alink"]) && Body(linked).Contains("<w:hyperlink"), "joining keeps links and bookmarks");

var tabled = Sectioned($"{Para("A")}<w:tbl><w:tr><w:tc>{Para("cell")}</w:tc></w:tr></w:tbl>{Para("B")}");
Check(tabled.MergeWithPrevious(2) is null && tabled.MergeWithPrevious(1) is null && !tabled.IsDirty, "paragraphs aren't joined across a table's edge");

var within2 = Sectioned($"{Para("A")}{Para("B", Sect(1000))}{Para("C")}{Sect(3000)}");
Check(within2.MergeWithPrevious(1) == 1 && Widths(within2) == "1000,3000", "a section's last paragraph takes its break with it");

var across = Sectioned($"{Para("A", Sect(1000))}{Para("B")}{Para("C")}{Sect(3000)}");
Check(across.MergeWithPrevious(1) == 1 && Widths(across) == "1000,3000" && across.GetPage().Width == 3000, "joining across a break leaves both sections' layout");
Check(across.Paragraphs().SequenceEqual(["AB", "C"]) && Body(across).IndexOf("<w:sectPr", StringComparison.Ordinal) < Body(across).IndexOf(">C<", StringComparison.Ordinal), "the break stays after the joined paragraph");

var middle = Sectioned($"{Para("X")}{Para("A", Sect(1000, "<w:headerReference w:type=\"default\" r:id=\"rId1\"/>"))}{Para("B", Sect(2000, "<w:headerReference w:type=\"default\" r:id=\"rId2\"/><w:footerReference w:type=\"default\" r:id=\"rId3\"/>"))}{Para("C")}{Sect(3000)}");
Check(middle.MergeWithPrevious(2) == 1 && Widths(middle) == "1000,3000", "emptying a section keeps the layout of the one above");
Check(Body(middle).Contains("r:id=\"rId1\"") && Body(middle).Split("r:id=\"rId2\"").Length == 2 && Body(middle).IndexOf("rId2", StringComparison.Ordinal) > Body(middle).IndexOf(">C<", StringComparison.Ordinal),
    "the next section keeps the header it was inheriting");

var ending = Sectioned($"{Para("A", Sect(1000))}{Para("B")}{Sect(3000)}");
Check(ending.MergeWithPrevious(1) == 1 && Widths(ending) == "1000" && ending.GetPage().Width == 1000, "emptying the last section leaves no blank one behind");

var inheriting = Sectioned($"{Para("A", Sect(1000))}{Para("B")}{Sect(3000, "<w:footerReference w:type=\"default\" r:id=\"rId9\"/>")}");
inheriting.MergeWithPrevious(1);
Check(!Body(inheriting).Contains("rId9"), "a removed last section takes its own footer with it");

var spanning = Sectioned($"{Para("alpha")}<w:p><w:r><w:t>beta</w:t></w:r><w:r><w:drawing/></w:r></w:p>");
Check(spanning.DeleteRange(0, 2, 1, 2) && spanning.Paragraphs().SequenceEqual(["alta"]) && Body(spanning).Contains("<w:drawing"), "deleting into a picture paragraph keeps the picture");

var undone = Sectioned($"{Para("A", Sect(1000))}{Para("B")}{Sect(3000)}");
var undoneHistory = new EditHistory(undone);
undone.MergeWithPrevious(1);
undoneHistory.Record(coalesce: false);
Check(undoneHistory.Undo() && Widths(undone) == "1000,3000" && undone.Paragraphs().SequenceEqual(["A", "B"]), "undo brings the section back");

// ---- The default font of a new document ----
var fresh = DocxPackage.CreateBlank(true);
fresh.SetParagraphText(0, "Text");
Check(fresh.Formats()[0].Font == DocxPackage.DefaultFont && fresh.FontsInUse().SequenceEqual([DocxPackage.DefaultFont]), "a new document uses the default font");

// ---- Pages of a fixed height ----
static PageBlock Lines(int count, bool breakBefore = false) => new(Enumerable.Repeat(10.0, count).ToArray(), 5, breakBefore);
var flowed = Paginator.Flow([Lines(3), Lines(4)], 50);
Check(flowed[0].Single() == new PageSegment(0, 0, 3, 0, 0, 30), "a short paragraph stays on the first page");
Check(flowed[1].SequenceEqual([new PageSegment(0, 0, 1, 0, 35, 10), new PageSegment(1, 1, 3, 10, 0, 30)]), "a paragraph runs over onto the next page");
Check(Paginator.Flow([Lines(5)], 50)[0].Single().Page == 0, "lines that exactly fill a page stay on it");
Check(Paginator.Flow([Lines(1), Lines(1, true)], 50)[1].Single() == new PageSegment(1, 0, 1, 0, 0, 10), "a page break starts a new page");
Check(Paginator.Flow([Lines(1, true)], 50)[0].Single().Page == 0, "a break before the first paragraph adds no blank page");
Check(Paginator.Flow([Lines(5), Lines(1, true)], 50)[1].Single().Page == 1, "a break after a full page adds only one page");
Check(Paginator.Flow([Lines(5), Lines(1)], 50)[1].Single() == new PageSegment(1, 0, 1, 0, 0, 10), "a full page sends the next paragraph on with no gap above it");
Check(Paginator.Flow([Lines(12)], 50)[0].Select(s => (s.Page, s.LineCount)).SequenceEqual([(0, 5), (1, 5), (2, 2)]), "a long paragraph covers several pages");
Check(Paginator.Flow([new PageBlock([80, 80], 0, false)], 50)[0].Select(s => s.Page).SequenceEqual([0, 1]), "a line taller than the page gets its own");

// Exact sizes, and the standard character styles added to a file that lacks them.
var styled = DocxPackage.CreateBlank();
styled.EditParagraphText(0, "Size and style");
styled.SetFontSize(0, 0, 4, 27);
styled.SetFontSize(0, 5, 8, 999);
Check(styled.Spans(0).Any(s => s.HalfPoints == 27) && styled.Spans(0).Any(s => s.HalfPoints == DocxPackage.LargestHalfPoints), "an exact size is kept and held to the limits");
Check(styled.AvailableCharacterStyles().Select(s => s.Name).SequenceEqual(["Strong", "Emphasis", "Intense emphasis"]), "standard character styles are offered");
styled.SetCharacterStyle(0, 9, 14, "Strong");
styled.SetCharacterStyle(0, 0, 4, "Emphasis");
var standardStylesPath = Path.Combine(folder, "styled.docx");
styled.Save(standardStylesPath);
var restyledBack = DocxPackage.Load(standardStylesPath);
Check(restyledBack.IsFormatted(0, 9, 14, RunFormat.Bold) && restyledBack.IsFormatted(0, 0, 4, RunFormat.Italic), "character styles survive saving");
Check(restyledBack.AvailableCharacterStyles().Count == 3, "a style added to the file isn't offered twice");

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
