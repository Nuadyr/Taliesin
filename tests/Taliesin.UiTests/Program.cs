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
window.KeyPressQwerty(PhysicalKey.W, RawInputModifiers.Control);
Dispatcher.UIThread.RunJobs();
Check(dialog.IsVisible, "Ctrl+W closes the window, asking first when there are unsaved edits");
window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
Dispatcher.UIThread.RunJobs();
Check(!dialog.IsVisible && window.IsVisible, "Keep editing leaves the window open after Ctrl+W");

// Editing: paste, select all, find and replace.
boxes = Boxes();
boxes[default].Focus();
boxes[default].CaretIndex = default;
window.PasteText(boxes[default], "Line one\nLine two");
boxes = Boxes();
Check(boxes.Count == ExpectedParagraphs + 1 && boxes[1].Text!.StartsWith("Line two"), "paste with a line break adds a paragraph");
boxes[default].Focus();
boxes[default].CaretIndex = 2;
Press(PhysicalKey.A);
Check(boxes.All(b => b.Classes.Contains("docselected")), "Ctrl+A selects the whole document");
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
Boxes()[default].Focus();
Boxes()[default].SelectAll();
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

// Keys and typed input, which follow Word and Google Docs.
const RawInputModifiers None = RawInputModifiers.None;
const RawInputModifiers Shift = RawInputModifiers.Shift;
const RawInputModifiers Ctrl = RawInputModifiers.Control;
void Caret(int paragraph, int at)
{
    var box = Boxes()[paragraph];
    box.Focus();
    box.CaretIndex = at;
    box.Select(at, at);
    Dispatcher.UIThread.RunJobs();
}
bool At(int paragraph, int caret) => Boxes()[paragraph].IsFocused && Boxes()[paragraph].CaretIndex == caret;
ParagraphItem Item(int paragraph) => (ParagraphItem)Boxes()[paragraph].DataContext!;
void Type(PhysicalKey key, string text)
{
    // A real key press followed by the text it produces.
    window.KeyPressQwerty(key, None);
    window.KeyTextInput(text);
    Dispatcher.UIThread.RunJobs();
    boxes = Boxes();
}

window.NewDocument();
window.PasteText(Boxes()[0], "alpha beta\ngamma");
Dispatcher.UIThread.RunJobs();
Caret(0, 10);
Press(PhysicalKey.Enter, Shift);
Check(boxes.Count == 2 && boxes[0].Text == "alpha beta\n", "Shift+Enter breaks the line, not the paragraph");
Press(PhysicalKey.Backspace, None);
Press(PhysicalKey.Tab, None);
Check(boxes[0].Text == "alpha beta\t" && boxes[0].IsFocused, "Tab types a tab");
Press(PhysicalKey.Backspace, None);

Caret(0, 5);
Press(PhysicalKey.Enter);
Check(boxes.Count == 3 && Item(1).HasPageBreak && !Item(2).HasPageBreak, "Ctrl+Enter starts a new page");
Caret(1, 0);
Press(PhysicalKey.Backspace, None);
Check(boxes.Count == 3 && !Item(1).HasPageBreak, "Backspace removes a page break first");
Press(PhysicalKey.Backspace, None);
Check(boxes.Count == 2 && boxes[0].Text == "alpha beta", "Backspace again joins the paragraphs");

Caret(0, 0);
Press(PhysicalKey.ArrowDown, None);
Check(Boxes()[1].IsFocused, "Down moves into the next paragraph");
Press(PhysicalKey.ArrowUp, None);
Check(Boxes()[0].IsFocused, "Up moves back");
Caret(0, "alpha beta".Length);
Press(PhysicalKey.ArrowRight, None);
Check(At(1, 0), "Right at the end moves to the next paragraph");
Press(PhysicalKey.ArrowLeft, None);
Check(At(0, "alpha beta".Length), "Left at the start moves to the previous paragraph");
Press(PhysicalKey.End);
Check(At(1, "gamma".Length), "Ctrl+End goes to the end of the document");
Press(PhysicalKey.Home);
Check(At(0, 0), "Ctrl+Home goes to the start of the document");

Caret(1, 0);
Press(PhysicalKey.Digit1, Ctrl | RawInputModifiers.Alt);
Check(Boxes()[1].FontWeight == FontWeight.Bold, "Ctrl+Alt+1 applies Heading 1");
Press(PhysicalKey.Digit0, Ctrl | RawInputModifiers.Alt);
Check(Boxes()[1].FontWeight == FontWeight.Normal, "Ctrl+Alt+0 goes back to Normal");
Press(PhysicalKey.Digit8, Ctrl | Shift);
Check(Item(1).Marker == "•", "Ctrl+Shift+8 makes a bulleted list");
var indent = Item(1).Indent.Left;
Caret(1, 0);
Press(PhysicalKey.Tab, None);
Check(Item(1).Indent.Left > indent && Item(1).Text == "gamma", "Tab at the start of a list item moves it in");
Press(PhysicalKey.Tab, Shift);
Check(Item(1).Indent.Left == indent, "Shift+Tab moves it out");
Press(PhysicalKey.Digit7, Ctrl | Shift);
Check(Item(1).Marker == "1.", "Ctrl+Shift+7 makes a numbered list");
Caret(1, 0);
Press(PhysicalKey.Backspace, None);
Check(boxes.Count == 2 && !Item(1).HasMarker, "Backspace at the start of a list item takes it out of the list");

Caret(1, 2);
Press(PhysicalKey.B);
Check(Item(1).Spans.All(span => span.Bold) && At(1, 2), "Ctrl+B with the caret in a word bolds the word and leaves the caret");
Caret(1, "gamma".Length);
Press(PhysicalKey.B);
Type(PhysicalKey.X, "x");
Check(boxes[1].Text == "gammax" && !Item(1).Spans[^1].Bold, "Ctrl+B with nothing selected applies to what is typed next");

Caret(0, "alpha".Length);
boxes[0].Select(0, "alpha".Length);
Press(PhysicalKey.C);
Caret(0, "alpha beta".Length);
Press(PhysicalKey.Insert, Shift);
Check(boxes[0].Text == "alpha betaalpha", "Shift+Insert pastes");

Caret(0, 0);
Press(PhysicalKey.F);
window.FindControl<TextBox>("FindBox")!.Text = "gam";
Press(PhysicalKey.Enter, None);
Check(window.FindControl<TextBox>("FindBox")!.IsFocused && boxes[1].SelectionEnd - boxes[1].SelectionStart == 3 && boxes.Count == 2,
    "Enter in the find box keeps focus there, with the match selected");
Press(PhysicalKey.Escape, None);
Check(Boxes()[1].IsFocused && Boxes()[1].SelectionEnd - Boxes()[1].SelectionStart == 3, "Escape closes the find bar and leaves the match selected");

Caret(0, 0);
Press(PhysicalKey.PageDown, None);
Check(At(1, 0), "Page Down moves down a screenful");
Press(PhysicalKey.PageDown, None);
Check(At(1, Boxes()[1].Text!.Length), "Page Down at the end goes to the end of the document");
Press(PhysicalKey.PageUp, None);
Check(At(0, 0), "Page Up moves up a screenful");

Caret(0, 0);
Press(PhysicalKey.F6, None);
Check(!Boxes().Any(b => b.IsFocused), "F6 moves from the document to the ribbon");
Press(PhysicalKey.F6, None);
Check(Boxes().Any(b => b.IsFocused), "F6 moves back to the document");

boxes[0].Select(0, "alpha".Length);
Press(PhysicalKey.C);
Caret(0, 0);
Press(PhysicalKey.V, Ctrl | Shift);
Check(boxes[0].Text!.StartsWith("alphaalpha"), "Ctrl+Shift+V pastes");

var menu = (Avalonia.Controls.MenuFlyout)Boxes()[0].ContextFlyout!;
var menuItems = menu.Items.OfType<MenuItem>().ToList();
Check(string.Join(",", menuItems.Select(i => i.Header)) == "Undo,Redo,Cut,Copy,Paste,Select all", "right-click offers the usual edit menu");
menuItems[^1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
Check(Boxes().All(b => b.Classes.Contains("docselected")), "Select all in the menu selects the whole document");
Press(PhysicalKey.Escape, None);
Check(!Boxes().Any(b => b.Classes.Contains("docselected")), "Escape drops a whole-document selection");

Caret(0, 0);
Press(PhysicalKey.A);
Type(PhysicalKey.N, "N");
Check(boxes.Count == 1 && boxes[0].Text == "N", "typing replaces a whole-document selection");
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();

// Version history, with the usual keys for a list.
var history = window.FindControl<HistoryPanel>("HistoryPanel")!;
Boxes()[0].Focus();
Press(PhysicalKey.H, Ctrl | RawInputModifiers.Alt | Shift);
Dispatcher.UIThread.RunJobs();
Check(history.IsVisible, "Ctrl+Alt+Shift+H opens version history");
var versionList = history.FindControl<ListBox>("Versions")!;
versionList.SelectedIndex = 0;
Dispatcher.UIThread.RunJobs();
((ListBoxItem)versionList.SelectedItem!).Focus();
window.KeyPressQwerty(PhysicalKey.F2, None);
Dispatcher.UIThread.RunJobs();
var versionName = history.FindControl<TextBox>("NameBox")!;
Check(versionName.IsFocused, "F2 on a version moves to its name");
versionName.Text = "Named with the keyboard";
window.KeyPressQwerty(PhysicalKey.Enter, None);
Dispatcher.UIThread.RunJobs();
Check(versions.List(sample).Any(v => v.Label == "Named with the keyboard"), "Enter keeps the new name");
((ListBoxItem)versionList.SelectedItem!).Focus();
window.KeyPressQwerty(PhysicalKey.Delete, None);
Dispatcher.UIThread.RunJobs();
Check(history.FindControl<Button>("DeleteButton")!.Content as string == "Press again to delete", "Delete on a version asks for confirmation");
window.KeyPressQwerty(PhysicalKey.Escape, None);
Dispatcher.UIThread.RunJobs();
Check(!history.IsVisible, "Escape closes version history");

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
Press(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Alt | RawInputModifiers.Shift); Shot("history");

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
