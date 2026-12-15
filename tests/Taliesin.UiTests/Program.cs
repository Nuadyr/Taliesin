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
var boxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
Check(boxes.Count == ExpectedParagraphs, "document opens");
const string Typed = "Typed";
boxes[default].Focus();
window.KeyTextInput(Typed);
Dispatcher.UIThread.RunJobs();
Check(window.HasEdits, "typing edits the document");
boxes[default].CaretIndex = Typed.Length;
window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
boxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
Check(boxes.Count == ExpectedParagraphs + 1, "Enter splits the paragraph");
Check(boxes[1].Text == FirstParagraph, "text after the caret moves down");
boxes[1].Focus();
boxes[1].CaretIndex = default;
window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
boxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
Check(boxes.Count == ExpectedParagraphs, "Backspace joins the paragraphs");
Check(boxes[default].Text == Typed + FirstParagraph, "joined text is in order");

void Press(PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.Control)
{
    window.KeyPressQwerty(key, modifiers);
    Dispatcher.UIThread.RunJobs();
    boxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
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
var dialog = window.FindControl<IrisDialog>("Dialog")!;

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

void Capture(string name)
{
    using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"No frame: {name}");
    frame.Save(Path.Combine(output, $"{name}.png"));
}

static void Check(bool passed, string name)
{
    if (!passed) throw new InvalidOperationException($"Failed: {name}");
}
