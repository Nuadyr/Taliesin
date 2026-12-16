using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Taliesin.App;
using Taliesin.Core;

const string Xml = """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>The first paragraph of a test document.</w:t></w:r></w:p><w:p><w:r><w:t>The second paragraph is long enough to wrap onto another line, so the screenshot shows how text flows across the page.</w:t></w:r></w:p></w:body></w:document>""";
// The other parts every .docx has: a save is rejected without them.
const string ContentTypes = """<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""";
const string PackageRels = """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""";
const int ExpectedParagraphs = 2;
const string FirstParagraph = "The first paragraph of a test document.";

// A stuck run fails with the last check it passed, rather than running until CI gives up.
var lastPassed = "nothing yet";
new Thread(() =>
{
    Thread.Sleep(TimeSpan.FromMinutes(2));
    Console.Error.WriteLine($"UI tests hung. Last check passed: {lastPassed}");
    Environment.Exit(1);
}) { IsBackground = true }.Start();

var output = Directory.CreateDirectory(args.Length > default(int) ? args[default] : "screenshots").FullName;
var sample = Path.Combine(Directory.CreateTempSubdirectory().FullName, "sample.docx");
using (var zip = ZipFile.Open(sample, ZipArchiveMode.Create))
{
    foreach (var (name, content) in new[] { ("[Content_Types].xml", ContentTypes), ("_rels/.rels", PackageRels), ("word/document.xml", Xml) })
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHarfBuzz()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var data = Directory.CreateTempSubdirectory().FullName;
var versions = new VersionStore(Path.Combine(data, "versions"));
var window = new MainWindow(versions, new RecoveryStore(Path.Combine(data, "recovery")), offerRecovery: false);
window.Show();
window.LoadDocument(sample);
var dialog = window.FindControl<IrisDialog>("Dialog")!;
var boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs, "document opens");
const string Typed = "Typed";
boxes[default].Focus();
window.KeyTextInput(Typed);
Dispatcher.UIThread.RunJobs();
Check(window.HasEdits, "typing edits the document");
boxes[default].CaretIndex = Typed.Length;
window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs + 1, "Enter splits the paragraph");
Check(boxes[1].Text == FirstParagraph, "text after the caret moves down");
boxes[1].Focus();
boxes[1].CaretIndex = default;
window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs, "Backspace joins the paragraphs");
Check(boxes[default].Text == Typed + FirstParagraph, "joined text is in order");

void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.Control)
{
    window.KeyPressQwerty(key, modifiers);
    Dispatcher.UIThread.RunJobs();
    boxes = Boxes();
}

Press(PhysicalKey.Z);
Check(boxes.Count == ExpectedParagraphs + 1, "undo reverses the join");
Press(PhysicalKey.Z);
Check(boxes.Count == ExpectedParagraphs && boxes[default].Text == Typed + FirstParagraph, "undo reverses the split");
Press(PhysicalKey.Z);
Check(boxes[default].Text == FirstParagraph && !window.HasEdits, "undo reverses the typing");
Press(PhysicalKey.Y);
Check(boxes[default].Text == Typed + FirstParagraph, "redo brings the typing back");

Save();
Check(!window.HasEdits, "Save clears the unsaved mark");
Check(DocxPackage.Load(sample).Paragraphs()[default] == Typed + FirstParagraph, "Save writes into the original file");
Check(versions.List(sample).Count == 2, "opening keeps the original and saving keeps a version");

window.NewDocument();
Dispatcher.UIThread.RunJobs();
Check(Boxes().Count == 1 && !window.HasEdits && window.Title!.StartsWith("Untitled"), "a new document opens empty and untitled");
window.KeyTextInput("Fresh");
Dispatcher.UIThread.RunJobs();
Check(window.HasEdits && Boxes()[default].Text == "Fresh", "a new document can be typed into");
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();
boxes = Boxes();

boxes[default].Focus();
window.KeyTextInput("!");
Check(window.HasEdits && window.Title!.StartsWith('•'), "typing marks the title as unsaved");
window.Close();
Dispatcher.UIThread.RunJobs();
Check(dialog.IsVisible, "closing with unsaved edits asks first");
window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
Check(!dialog.IsVisible && window.IsVisible, "Keep editing leaves the window open");

// Editing: paste, add and delete paragraphs, select all, find and replace.
boxes = Boxes();
boxes[default].Focus();
boxes[default].CaretIndex = default;
window.PasteText(boxes[default], "Line one\nLine two");
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs + 1 && boxes[1].Text!.StartsWith("Line two"), "paste with a line break adds a paragraph");
window.AddParagraphAfter(1);
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs + 2 && boxes[2].Text == string.Empty, "a paragraph is added below");
window.DeleteParagraph(2);
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs + 1, "a paragraph is deleted");

boxes[default].Focus();
boxes[default].SelectAll();
Press(PhysicalKey.A);
Check(boxes.All(b => b.Classes.Contains("docselected")), "Ctrl+A twice selects the whole document");
Press(PhysicalKey.Delete, RawInputModifiers.None);
Check(boxes.Count == 1 && boxes[default].Text == string.Empty, "Delete clears a whole-document selection");
Press(PhysicalKey.Z);
Check(boxes.Count == ExpectedParagraphs + 1 && boxes[default].Text == "Line one", "undo brings the document back");

var find = window.FindControl<TextBox>("FindBox")!;
var replace = window.FindControl<TextBox>("ReplaceBox")!;
find.Text = "line";
Check(window.FindNext(false), "find locates a match");
boxes = Boxes();
Check(boxes[default].SelectionStart == default(int) && boxes[default].SelectionEnd == "line".Length, "the match is selected");
replace.Text = "Row";
window.ReplaceCurrent();
boxes = Boxes();
Check(boxes[default].Text == "Row one", "replace changes the selected match");
Check(boxes[1].SelectionEnd - boxes[1].SelectionStart == "line".Length, "replace moves on to the next match");
find.Text = "Row";
replace.Text = "Line";
Check(window.ReplaceAllMatches() == 1 && Boxes()[default].Text == "Line one", "replace all");

// Formatting and page layout.
boxes = Boxes();
boxes[default].Focus();
boxes[default].Select(default, 4);
Press(PhysicalKey.B);
Check(Boxes()[default].FontWeight == FontWeight.Normal, "a partly bold paragraph isn't drawn bold");
Boxes()[default].Focus();
Boxes()[default].SelectAll();
Press(PhysicalKey.B);
Check(Boxes()[default].FontWeight == FontWeight.Bold, "Ctrl+B on the whole paragraph draws it bold");
Press(PhysicalKey.E);
Check(Boxes()[default].TextAlignment == TextAlignment.Center, "Ctrl+E centres the paragraph");
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);
Check(Boxes()[default].FontWeight == FontWeight.Normal && Boxes()[default].TextAlignment == TextAlignment.Left, "undo reverses formatting");
var paper = window.FindControl<ComboBox>("PaperBox")!;
var orientation = window.FindControl<ComboBox>("OrientationBox")!;
var pageBorder = window.FindControl<Border>("PageBorder")!;
Check(pageBorder.MaxWidth == 816, "the page starts at Letter width");
orientation.SelectedIndex = 1;
Dispatcher.UIThread.RunJobs();
Check(pageBorder.MaxWidth == 1056 && window.HasEdits, "landscape widens the page");
paper.SelectedIndex = 1;
Dispatcher.UIThread.RunJobs();
Check(Math.Abs(pageBorder.MaxWidth - 16838 / 15.0) < 0.01, "A4 landscape sets the page width");
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);
Check(pageBorder.MaxWidth == 816 && orientation.SelectedIndex == 0, "undo reverses page layout");

// Paragraph styles, fonts, colours and lists.
window.LoadDocument(sample);
var plainSize = Boxes()[default].FontSize;
window.ApplyStyle("Heading1");
Check(Boxes()[default].FontSize > plainSize && Boxes()[default].FontWeight == FontWeight.Bold && Boxes()[1].FontWeight == FontWeight.Normal, "a heading style is drawn larger and bold");
window.ApplyFont("DejaVu Serif");
Check(Boxes()[default].FontFamily.Name == "DejaVu Serif", "a font is drawn");
window.ApplyColour("C00000");
Check(Boxes()[default].Foreground is SolidColorBrush red && red.Color == Color.Parse("#C00000"), "a colour is drawn");
Boxes()[1].Focus();
window.ToggleList(ListKind.Bullet);
Check(window.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == "•") == 1, "a bullet is drawn for a list item");
window.ToggleList(ListKind.Bullet);
Check(!window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "•"), "toggling again takes the bullet away");
Boxes()[1].Focus();
window.ToggleList(ListKind.Number);
Check(window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "1."), "a number is drawn for a numbered item");
Save();
var styledSave = DocxPackage.Load(sample);
Check(!window.HasEdits && styledSave.Formats()[default].StyleName == "Heading 1" && styledSave.Formats()[1].List?.Text == "1.", "styles and lists are saved with their extra parts");

foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
{
    var name = theme.ToString().ToLowerInvariant();
    Application.Current!.RequestedThemeVariant = theme;
    Capture($"main-{name}");

    _ = dialog.ShowAsync(Tone.Brand, "Taliesin", "A word processor for Linux desktop.", "Close");
    Dispatcher.UIThread.RunJobs();
    Capture($"dialog-{name}");

    window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
    Dispatcher.UIThread.RunJobs();
    Check(!dialog.IsVisible, $"Escape closes the dialog ({name})");
}

// A screenshot of each interaction, in both themes.
void Shot(string name)
{
    foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
    {
        Application.Current!.RequestedThemeVariant = theme;
        Dispatcher.UIThread.RunJobs();
        Capture($"{name}-{theme.ToString().ToLowerInvariant()}");
    }
}
void Pick(int paragraph, string words)
{
    var box = Boxes()[paragraph];
    box.Focus();
    var at = box.Text!.IndexOf(words, StringComparison.Ordinal);
    box.Select(at, at + words.Length);
    Dispatcher.UIThread.RunJobs();
}
T Named<T>(string name) where T : Control => window.FindControl<T>(name)!;

window.NewDocument();
window.PasteText(Boxes()[0], "Bold, italic, underlined and highlighted words\nA second paragraph");
Dispatcher.UIThread.RunJobs();
Pick(0, "Bold"); Press(PhysicalKey.B);
Pick(0, "italic"); Press(PhysicalKey.I);
Pick(0, "underlined"); Press(PhysicalKey.U);
Pick(0, "highlighted"); Named<ComboBox>("HighlightBox").SelectedIndex = 1;
Dispatcher.UIThread.RunJobs();
Shot("format");
Pick(0, "words"); Shot("selection");
foreach (var name in new[] { "FontBox", "ColourBox", "HighlightBox", "CharacterStyleBox" })
{
    Named<ComboBox>(name).IsDropDownOpen = true;
    Shot($"menu-{name}");
    Named<ComboBox>(name).IsDropDownOpen = false;
}
window.ApplyStyle("Heading2"); Shot("style");
Boxes()[1].Focus(); window.ToggleList(ListKind.Bullet); Shot("list-bullet");
window.ToggleList(ListKind.Number); Shot("list-number");
Press(PhysicalKey.E); Shot("align-centre");
Press(PhysicalKey.R); Shot("align-right");
var bold = Named<Button>("BoldButton");
window.MouseMove(bold.TranslatePoint(new Point(16, 16), window)!.Value); Shot("hover");
Boxes()[0].Focus(); Boxes()[0].SelectAll(); Press(PhysicalKey.A); Shot("select-all");
Boxes()[0].Focus(); Press(PhysicalKey.F); Shot("find");
Press(PhysicalKey.Escape, RawInputModifiers.None);
Boxes()[0].Focus(); Press(PhysicalKey.H); Shot("replace");
Press(PhysicalKey.Escape, RawInputModifiers.None);
var tabs = window.GetVisualDescendants().OfType<TabControl>().First();
tabs.SelectedIndex = 1; Shot("page-layout");
foreach (var name in new[] { "PaperBox", "OrientationBox", "MarginBox" })
{
    Named<ComboBox>(name).IsDropDownOpen = true;
    Shot($"menu-{name}");
    Named<ComboBox>(name).IsDropDownOpen = false;
}
Named<ComboBox>("OrientationBox").SelectedIndex = 1; Shot("landscape");
tabs.SelectedIndex = 0;
window.Close(); Shot("discard");
Press(PhysicalKey.Escape, RawInputModifiers.None);
window.LoadDocument(sample);
Boxes()[0].Focus();
Press(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Shift); Shot("history");

Console.WriteLine($"UI checks passed. Screenshots: {output}");

// Saving checks the file with Python, which finishes on the UI thread's queue, so keep that queue running while waiting.
void Save()
{
    var task = window.SaveInPlace();
    var started = Environment.TickCount64;
    while (!task.IsCompleted)
    {
        if (Environment.TickCount64 - started > 30_000)
            throw new InvalidOperationException($"Save never finished. Dialog open: {dialog.IsVisible}. Status: {window.FindControl<TextBlock>("Status")?.Text}");
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    task.GetAwaiter().GetResult();
}

List<TextBox> Boxes() =>
    window.GetVisualDescendants().OfType<TextBox>().Where(b => b.DataContext is ParagraphItem).ToList();

void Capture(string name)
{
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"No frame: {name}");
    frame.Save(Path.Combine(output, $"{name}.png"));
}

void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
    lastPassed = name;
    Console.WriteLine($"ok: {name}");
}
