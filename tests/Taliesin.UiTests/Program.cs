using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Taliesin.App;
using Taliesin.Core;

const string Xml = """<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>The first paragraph of a test document.</w:t></w:r></w:p><w:p><w:r><w:t>The second paragraph is long enough to wrap onto another line, so the screenshot shows how text flows across the page.</w:t></w:r></w:p></w:body></w:document>""";
const int ExpectedParagraphs = 2;
const string FirstParagraph = "The first paragraph of a test document.";

var output = Directory.CreateDirectory(args.Length > default(int) ? args[default] : "screenshots").FullName;
var sample = Path.Combine(Directory.CreateTempSubdirectory().FullName, "sample.docx");
using (var zip = ZipFile.Open(sample, ZipArchiveMode.Create))
{
    using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
    writer.Write(Xml);
}

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHarfBuzz()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();

var window = new MainWindow();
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

window.SaveInPlace().GetAwaiter().GetResult();
Check(!window.HasEdits, "Save clears the unsaved mark");
Check(DocxPackage.Load(sample).Paragraphs()[default] == Typed + FirstParagraph, "Save writes into the original file");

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

Console.WriteLine($"UI checks passed. Screenshots: {output}");

List<TextBox> Boxes() =>
    window.GetVisualDescendants().OfType<TextBox>().Where(b => b.DataContext is ParagraphItem).ToList();

void Capture(string name)
{
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"No frame: {name}");
    frame.Save(Path.Combine(output, $"{name}.png"));
}

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
}
