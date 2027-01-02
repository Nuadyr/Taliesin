using System.IO.Compression;
using System.Reflection;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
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
var editor = window.FindControl<DocumentEditor>("Editor")!;
const RawInputModifiers None = RawInputModifiers.None;
const RawInputModifiers Shift = RawInputModifiers.Shift;
const RawInputModifiers Ctrl = RawInputModifiers.Control;

string Text(int paragraph) => editor[paragraph].Text;
ParagraphItem Item(int paragraph) => editor[paragraph];
DocumentPosition Pos(int paragraph, int offset) => new(paragraph, offset);
void Caret(int paragraph, int at)
{
    editor.Focus();
    editor.SetCaret(Pos(paragraph, at));
    Dispatcher.UIThread.RunJobs();
}
void Choose(int fromParagraph, int fromAt, int toParagraph, int toAt)
{
    editor.Focus();
    editor.Select(Pos(fromParagraph, fromAt), Pos(toParagraph, toAt));
    Dispatcher.UIThread.RunJobs();
}
bool At(int paragraph, int at) => editor.Caret == Pos(paragraph, at) && !editor.HasSelection;
bool Chosen(int fromParagraph, int fromAt, int toParagraph, int toAt) => editor.Start == Pos(fromParagraph, fromAt) && editor.End == Pos(toParagraph, toAt);
void Press(PhysicalKey key, RawInputModifiers modifiers = Ctrl)
{
    window.KeyPressQwerty(key, modifiers);
    Dispatcher.UIThread.RunJobs();
}
void Type(PhysicalKey key, string text)
{
    // A real key press followed by the text it produces.
    window.KeyPressQwerty(key, None);
    window.KeyTextInput(text);
    Dispatcher.UIThread.RunJobs();
}
Point InWindow(DocumentPosition position)
{
    var rect = editor.CaretRect(position);
    return editor.TranslatePoint(new Point(rect.X + 1, rect.Y + (rect.Height / 2)), window)!.Value;
}
void Click(Point at)
{
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
}

Check(editor.Count == ExpectedParagraphs, "document opens");
const string Typed = "Typed";
editor.Focus();
window.KeyTextInput(Typed);
Dispatcher.UIThread.RunJobs();
Check(window.HasEdits && Text(0) == Typed + FirstParagraph, "typing edits the document");
Caret(0, Typed.Length);
window.KeyPressQwerty(PhysicalKey.Enter, None);
Dispatcher.UIThread.RunJobs();
Check(editor.Count == ExpectedParagraphs + 1, "Enter splits the paragraph");
Check(Text(1) == FirstParagraph, "text after the caret moves down");
Caret(1, 0);
window.KeyPressQwerty(PhysicalKey.Backspace, None);
Dispatcher.UIThread.RunJobs();
Check(editor.Count == ExpectedParagraphs, "Backspace joins the paragraphs");
Check(Text(0) == Typed + FirstParagraph, "joined text is in order");

Press(PhysicalKey.Z);
Check(editor.Count == ExpectedParagraphs + 1, "undo reverses the join");
Press(PhysicalKey.Z);
Check(editor.Count == ExpectedParagraphs && Text(0) == Typed + FirstParagraph, "undo reverses the split");
Press(PhysicalKey.Z);
Check(Text(0) == FirstParagraph && !window.HasEdits, "undo reverses the typing");
Press(PhysicalKey.Y);
Check(Text(0) == Typed + FirstParagraph, "redo brings the typing back");

Save();
Check(!window.HasEdits, "Save clears the unsaved mark");
Check(DocxPackage.Load(sample).Paragraphs()[default] == Typed + FirstParagraph, "Save writes into the original file");
Check(versions.List(sample).Count == 2, "opening keeps the original and saving keeps a version");

window.NewDocument();
Dispatcher.UIThread.RunJobs();
Check(editor.Count == 1 && !window.HasEdits && window.Title!.StartsWith("Untitled"), "a new document opens empty and untitled");
window.KeyTextInput("Fresh");
Dispatcher.UIThread.RunJobs();
Check(window.HasEdits && Text(0) == "Fresh", "a new document can be typed into");
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();

editor.Focus();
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
Caret(0, 0);
window.PasteText("Line one\nLine two");
Check(editor.Count == ExpectedParagraphs + 1 && Text(1).StartsWith("Line two"), "paste with a line break adds a paragraph");
Caret(0, 2);
Press(PhysicalKey.A);
Check(Chosen(0, 0, editor.Count - 1, editor.LengthOf(editor.Count - 1)), "Ctrl+A selects the whole document");
Press(PhysicalKey.Delete, None);
Check(editor.Count == 1 && Text(0) == string.Empty, "Delete clears a whole-document selection");
Press(PhysicalKey.Z);
Check(editor.Count == ExpectedParagraphs + 1 && Text(0) == "Line one", "undo brings the document back");

var find = window.FindControl<TextBox>("FindBox")!;
var replace = window.FindControl<TextBox>("ReplaceBox")!;
find.Text = "line";
Check(window.FindNext(false), "find locates a match");
Check(Chosen(0, 0, 0, "line".Length), "the match is selected");
replace.Text = "Row";
window.ReplaceCurrent();
Check(Text(0) == "Row one", "replace changes the selected match");
Check(Chosen(1, 0, 1, "line".Length), "replace moves on to the next match");
find.Text = "Row";
replace.Text = "Line";
Check(window.ReplaceAllMatches() == 1 && Text(0) == "Line one", "replace all");

// Formatting and page layout.
Choose(0, 0, 0, 4);
Press(PhysicalKey.B);
Check(Item(0).Weight == FontWeight.Normal, "a partly bold paragraph isn't drawn bold");
Choose(0, 0, 0, Text(0).Length);
Press(PhysicalKey.B);
Check(Item(0).Weight == FontWeight.Bold, "Ctrl+B on the whole paragraph draws it bold");
Press(PhysicalKey.E);
Check(Item(0).Align == TextAlignment.Center, "Ctrl+E centres the paragraph");
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);
Check(Item(0).Weight == FontWeight.Normal && Item(0).Align == TextAlignment.Left, "undo reverses formatting");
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
Caret(1, 0);
Press(PhysicalKey.ArrowDown, None);
Check(editor.Caret.Paragraph == 1 && editor.Caret.Offset > 30, "Down moves to the next line of a wrapped paragraph");
Press(PhysicalKey.ArrowUp, None);
Check(editor.Caret.Paragraph == 1 && editor.Caret.Offset < 10, "Up moves back to the first line");
Press(PhysicalKey.End, None);
Check(editor.Caret.Paragraph == 1 && editor.Caret.Offset > 30 && editor.Caret.Offset < Text(1).Length, "End goes to the end of the line");
Press(PhysicalKey.Home, None);
Check(At(1, 0), "Home goes back to the start of the line");
Caret(0, 0);
var plainSize = Item(0).Size;
window.ApplyStyle("Heading1");
Check(Item(0).Size > plainSize && Item(0).Weight == FontWeight.Bold && Item(1).Weight == FontWeight.Normal, "a heading style is drawn larger and bold");
Choose(0, 0, 0, Text(0).Length);
window.ApplyFont("DejaVu Serif");
Check(Item(0).Font?.Name == "DejaVu Serif", "a font is drawn");
window.ApplyColour("C00000");
Check(Item(0).TextBrush is SolidColorBrush red && red.Color == Color.Parse("#C00000"), "a colour is drawn");
Caret(1, 0);
window.ToggleList(ListKind.Bullet);
Check(Item(1).Marker == "•" && !Item(0).HasMarker, "a bullet is drawn for a list item");
window.ToggleList(ListKind.Bullet);
Check(!Item(1).HasMarker, "toggling again takes the bullet away");
window.ToggleList(ListKind.Number);
Check(Item(1).Marker == "1.", "a number is drawn for a numbered item");
Save();
var styledSave = DocxPackage.Load(sample);
Check(!window.HasEdits && styledSave.Formats()[default].StyleName == "Heading 1" && styledSave.Formats()[1].List?.Text == "1.", "styles and lists are saved with their extra parts");

// New documents use the font that comes with Taliesin, loaded from the app itself.
window.NewDocument();
window.PasteText("Readable");
Dispatcher.UIThread.RunJobs();
var bundled = Item(0).Font;
Check(bundled?.Name == DocxPackage.DefaultFont, "a new document is drawn in the default font");
Check(FontManager.Current.TryGetGlyphTypeface(new Typeface(bundled!), out var glyphs) && glyphs.FamilyName == DocxPackage.DefaultFont,
    "the bundled font loads");

// Keys and typed input, which follow Word and Google Docs.
window.NewDocument();
window.PasteText("alpha beta\ngamma");
Dispatcher.UIThread.RunJobs();
Caret(0, 10);
Press(PhysicalKey.Enter, Shift);
Check(editor.Count == 2 && Text(0) == "alpha beta", "Shift+Enter does nothing");
Press(PhysicalKey.Enter);
Check(editor.Count == 2 && Text(0) == "alpha beta\n", "Ctrl+Enter breaks the line, not the paragraph");
Check(editor.CaretRect(Pos(0, 11)).Y > editor.CaretRect(Pos(0, 0)).Y, "the caret goes down to the new line");
Press(PhysicalKey.Backspace, None);
Press(PhysicalKey.Tab, None);
Check(Text(0) == "alpha beta\t" && editor.IsFocused, "Tab types a tab");
Press(PhysicalKey.Backspace, None);

// A page break already set in a file is still drawn, and can be removed.
var broken = DocxPackage.CreateBlank(true);
broken.InsertText(0, 0, 0, "alpha\n beta\ngamma");
broken.SetPageBreakBefore(1, true);
var brokenPath = Path.Combine(data, "broken.docx");
broken.Save(brokenPath);
window.LoadDocument(brokenPath);
Dispatcher.UIThread.RunJobs();
Check(editor.Count == 3 && Item(1).HasPageBreak && !Item(2).HasPageBreak, "a page break in a file is shown");
Check(editor.PageCount == 2 && editor.PageOf(Pos(0, 0)) == 0 && editor.PageOf(Pos(1, 0)) == 1, "the text after a page break is on the second sheet");
Choose(0, 0, 1, 3);
Check(editor.SelectedText.Contains('\n'), "a selection runs across sheets");
Caret(1, 0);
Press(PhysicalKey.Backspace, None);
Check(editor.Count == 3 && !Item(1).HasPageBreak, "Backspace removes a page break first");
Press(PhysicalKey.Backspace, None);
Check(editor.Count == 2 && Text(0) == "alpha beta", "Backspace again joins the paragraphs");

Caret(0, 0);
Press(PhysicalKey.ArrowDown, None);
Check(At(1, 0), "Down moves into the next paragraph");
Press(PhysicalKey.ArrowUp, None);
Check(At(0, 0), "Up moves back");
Caret(0, "alpha beta".Length);
Press(PhysicalKey.ArrowRight, None);
Check(At(1, 0), "Right at the end moves to the next paragraph");
Press(PhysicalKey.ArrowLeft, None);
Check(At(0, "alpha beta".Length), "Left at the start moves to the previous paragraph");
Press(PhysicalKey.End);
Check(At(1, "gamma".Length), "Ctrl+End goes to the end of the document");
Press(PhysicalKey.Home);
Check(At(0, 0), "Ctrl+Home goes to the start of the document");
Press(PhysicalKey.ArrowRight);
Check(At(0, "alpha ".Length), "Ctrl+Right jumps a word");
Press(PhysicalKey.ArrowLeft);
Check(At(0, 0), "Ctrl+Left jumps back a word");

// Selecting across paragraphs, as in Word and Google Docs.
Caret(0, 6);
Press(PhysicalKey.End, Ctrl | Shift);
Check(Chosen(0, 6, 1, "gamma".Length) && editor.SelectedText == "beta\ngamma", "Ctrl+Shift+End selects on into the next paragraph");
Press(PhysicalKey.ArrowLeft, Shift);
Check(Chosen(0, 6, 1, "gamm".Length), "Shift+Left shortens the selection");
Press(PhysicalKey.ArrowLeft, None);
Check(At(0, 6), "Left drops the selection at its start");
Choose(0, 6, 1, 2);
Press(PhysicalKey.Delete, None);
Check(editor.Count == 1 && Text(0) == "alpha mma", "Delete removes text across paragraphs and joins what is left");
Press(PhysicalKey.Z);
Check(editor.Count == 2 && Text(0) == "alpha beta" && Text(1) == "gamma", "undo puts the paragraphs back");
Choose(0, 6, 1, 2);
Type(PhysicalKey.X, "X");
Check(editor.Count == 1 && Text(0) == "alpha Xmma", "typing replaces a selection across paragraphs");
Press(PhysicalKey.Z);
Check(editor.Count == 2 && Text(0) == "alpha beta", "undo reverses typing over a selection");
Choose(0, 0, 1, 5);
Press(PhysicalKey.B);
Check(Item(0).Weight == FontWeight.Bold && Item(1).Weight == FontWeight.Bold, "Ctrl+B bolds every paragraph in a selection");
Press(PhysicalKey.E);
Check(Item(0).Align == TextAlignment.Center && Item(1).Align == TextAlignment.Center, "Ctrl+E centres every paragraph in a selection");
Check(Chosen(0, 0, 1, 5), "formatting keeps the selection");
Press(PhysicalKey.Z);
Press(PhysicalKey.Z);

var dragFrom = InWindow(Pos(0, 0));
var dragTo = InWindow(Pos(1, 3));
window.MouseDown(dragFrom, MouseButton.Left);
window.MouseMove(dragTo);
window.MouseUp(dragTo, MouseButton.Left);
Dispatcher.UIThread.RunJobs();
Check(Chosen(0, 0, 1, 3), "dragging the mouse selects across paragraphs");
Click(InWindow(Pos(1, 1)));
Check(At(1, 1), "clicking puts the caret there");
window.MouseDown(InWindow(Pos(0, 7)), MouseButton.Left);
window.MouseMove(InWindow(Pos(1, 1)));
window.MouseUp(InWindow(Pos(1, 1)), MouseButton.Left);
Check(Chosen(0, 7, 1, 1), "dragging down from the middle of a paragraph selects to the next");
Click(InWindow(Pos(0, 2)));
Click(InWindow(Pos(0, 2)));
Check(Chosen(0, 0, 0, "alpha".Length), "double-click selects a word");
Click(InWindow(Pos(0, 2)));
Check(Chosen(0, 0, 1, 0), "triple-click selects the paragraph");
Click(InWindow(Pos(0, 2)));
window.MouseDown(InWindow(Pos(1, 3)), MouseButton.Left, Shift);
window.MouseUp(InWindow(Pos(1, 3)), MouseButton.Left, Shift);
Dispatcher.UIThread.RunJobs();
Check(Chosen(0, 2, 1, 3), "Shift+click stretches the selection");
var contextMenu = (Avalonia.Controls.MenuFlyout)editor.ContextFlyout!;
Choose(0, 0, 0, 5);
window.MouseDown(InWindow(Pos(0, 2)), MouseButton.Right);
window.MouseUp(InWindow(Pos(0, 2)), MouseButton.Right);
Dispatcher.UIThread.RunJobs();
Check(Chosen(0, 0, 0, 5), "right-clicking inside the selection keeps it");
contextMenu.Hide();
window.MouseDown(InWindow(Pos(1, 1)), MouseButton.Right);
window.MouseUp(InWindow(Pos(1, 1)), MouseButton.Right);
Dispatcher.UIThread.RunJobs();
Check(At(1, 1), "right-clicking elsewhere moves the caret there");
contextMenu.Hide();
Dispatcher.UIThread.RunJobs();

Caret(1, 0);
Press(PhysicalKey.Digit1, Ctrl | RawInputModifiers.Alt);
Check(Item(1).Weight == FontWeight.Bold, "Ctrl+Alt+1 applies Heading 1");
Press(PhysicalKey.Digit0, Ctrl | RawInputModifiers.Alt);
Check(Item(1).Weight == FontWeight.Normal, "Ctrl+Alt+0 goes back to Normal");
Press(PhysicalKey.Digit8, Ctrl | Shift);
Check(Item(1).Marker == "•", "Ctrl+Shift+8 makes a bulleted list");
var indent = Item(1).Indent.Left;
Caret(1, 0);
Press(PhysicalKey.Tab, None);
Check(Item(1).Indent.Left > indent && Text(1) == "gamma", "Tab at the start of a list item moves it in");
Press(PhysicalKey.Tab, Shift);
Check(Item(1).Indent.Left == indent, "Shift+Tab moves it out");
Press(PhysicalKey.Digit7, Ctrl | Shift);
Check(Item(1).Marker == "1.", "Ctrl+Shift+7 makes a numbered list");
Caret(1, 0);
Press(PhysicalKey.Backspace, None);
Check(editor.Count == 2 && !Item(1).HasMarker, "Backspace at the start of a list item takes it out of the list");

Caret(1, 2);
Press(PhysicalKey.B);
Check(Item(1).Spans.All(span => span.Bold) && At(1, 2), "Ctrl+B with the caret in a word bolds the word and leaves the caret");
Caret(1, "gamma".Length);
Press(PhysicalKey.B);
Type(PhysicalKey.X, "x");
Check(Text(1) == "gammax" && !Item(1).Spans[^1].Bold, "Ctrl+B with nothing selected applies to what is typed next");

Choose(0, 0, 0, "alpha".Length);
Press(PhysicalKey.C);
Caret(0, "alpha beta".Length);
Press(PhysicalKey.Insert, Shift);
Check(Text(0) == "alpha betaalpha", "Shift+Insert pastes");
Choose(0, 6, 1, 2);
Press(PhysicalKey.X);
Check(editor.Count == 1 && Text(0) == "alpha mmax", "Ctrl+X cuts across paragraphs");
Press(PhysicalKey.V);
Check(editor.Count == 2 && Text(0) == "alpha betaalpha" && Text(1) == "gammax", "Ctrl+V pastes them back as paragraphs");

Caret(0, 0);
Press(PhysicalKey.F);
window.FindControl<TextBox>("FindBox")!.Text = "gam";
Press(PhysicalKey.Enter, None);
Check(window.FindControl<TextBox>("FindBox")!.IsFocused && Chosen(1, 0, 1, 3) && editor.Count == 2,
    "Enter in the find box keeps focus there, with the match selected");
Press(PhysicalKey.Escape, None);
Check(editor.IsFocused && Chosen(1, 0, 1, 3), "Escape closes the find bar and leaves the match selected");

Caret(0, 0);
Press(PhysicalKey.PageDown, None);
Check(At(1, Text(1).Length), "Page Down at the end goes to the end of the document");
Press(PhysicalKey.PageUp, None);
Check(At(0, 0), "Page Up goes back to the start");

Caret(0, 0);
Press(PhysicalKey.F6, None);
Check(!editor.IsFocused, "F6 moves from the document to the ribbon");
Press(PhysicalKey.F6, None);
Check(editor.IsFocused, "F6 moves back to the document");

Choose(0, 0, 0, "alpha".Length);
Press(PhysicalKey.C);
Caret(0, 0);
Press(PhysicalKey.V, Ctrl | Shift);
Check(Text(0).StartsWith("alphaalpha"), "Ctrl+Shift+V pastes");

var menu = (Avalonia.Controls.MenuFlyout)editor.ContextFlyout!;
var menuItems = menu.Items.OfType<MenuItem>().ToList();
Check(string.Join(",", menuItems.Select(i => i.Header)) == "Undo,Redo,Cut,Copy,Paste,Select all", "right-click offers the usual edit menu");
menuItems[^1].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
Check(Chosen(0, 0, editor.Count - 1, editor.LengthOf(editor.Count - 1)), "Select all in the menu selects the whole document");
Press(PhysicalKey.Escape, None);
Check(!editor.HasSelection, "Escape drops a selection");

Caret(0, 0);
Press(PhysicalKey.A);
Type(PhysicalKey.N, "N");
Check(editor.Count == 1 && Text(0) == "N", "typing replaces a whole-document selection");
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();

// Shortcuts, buttons and menus share one list of commands.
var gestures = window.Commands.SelectMany(command => command.Gestures).Select(g => (g.Key, g.KeyModifiers)).ToList();
Check(gestures.Distinct().Count() == gestures.Count, "no shortcut belongs to two commands");
string? Tip(Control control) => ToolTip.GetTip(control) as string;
foreach (var (name, tip) in new[]
{
    ("NewButton", "New (Ctrl+N)"), ("OpenButton", "Open (Ctrl+O)"), ("RecentButton", "Recent files (Ctrl+Shift+O)"), ("SaveButton", "Save (Ctrl+S)"),
    ("SaveAsButton", "Save as (Ctrl+Shift+S or F12)"), ("HistoryButton", "Version history (Ctrl+Alt+Shift+H)"), ("AboutButton", "About Taliesin"),
    ("LargerButton", "Larger text (Ctrl+Shift+> or Ctrl+])"), ("SmallerButton", "Smaller text (Ctrl+Shift+< or Ctrl+[)"),
    ("BoldButton", "Bold (Ctrl+B)"), ("ItalicButton", "Italic (Ctrl+I)"), ("UnderlineButton", "Underline (Ctrl+U)"),
    ("BulletsButton", "Bulleted list (Ctrl+Shift+L or Ctrl+Shift+8)"), ("NumbersButton", "Numbered list (Ctrl+Shift+7)"),
    ("OutdentButton", "Move out one list level (Shift+Tab or Alt+Shift+Left)"), ("IndentButton", "Move in one list level (Tab or Alt+Shift+Right)"),
    ("LeftButton", "Align left (Ctrl+L)"), ("CenterButton", "Centre (Ctrl+E)"), ("RightButton", "Align right (Ctrl+R)"), ("JustifyButton", "Justify (Ctrl+J)"),
    ("FindButton", "Find (Ctrl+F) and replace (Ctrl+H)")
})
    Check(Tip(window.FindControl<Button>(name)!) == tip, $"{name} says \"{tip}\"");
var styleTips = window.FindControl<WrapPanel>("StyleGallery")!.Children.OfType<Button>().Select(Tip).ToList();
Check(styleTips.Contains("Normal (Ctrl+Alt+0)") && styleTips.Contains("Heading 1 (Ctrl+Alt+1)"), "style buttons name their shortcuts");

void Push(string name)
{
    window.FindControl<Button>(name)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    Dispatcher.UIThread.RunJobs();
}
var findBar = window.FindControl<Border>("FindBar")!;
// A file of its own, so the buttons start from plain text whatever the checks above left in the sample.
var commandsPath = Path.Combine(data, "commands.docx");
var plain = DocxPackage.CreateBlank(true);
plain.InsertText(0, 0, 0, "Plain words");
plain.Save(commandsPath);
window.LoadDocument(commandsPath);
Dispatcher.UIThread.RunJobs();
Choose(0, 0, 0, Text(0).Length);
Check(Item(0).Weight == FontWeight.Normal && Item(0).Align == TextAlignment.Left, "the text starts plain");
Push("BoldButton");
Check(Item(0).Weight == FontWeight.Bold, "the Bold button runs the bold command");
Push("CenterButton");
Check(Item(0).Align == TextAlignment.Center, "the Centre button runs the centre command");
Push("FindButton");
Check(findBar.IsVisible, "the Find button opens the find bar");
Press(PhysicalKey.J);
Check(Item(0).Align == TextAlignment.Center, "formatting shortcuts do nothing while typing in the find box");
Push("CloseFindButton");
Check(!findBar.IsVisible && editor.IsFocused, "Close shuts the find bar");
Press(PhysicalKey.S);
var saveStarted = Environment.TickCount64;
while (window.HasEdits && Environment.TickCount64 - saveStarted < 30_000)
{
    Dispatcher.UIThread.RunJobs();
    Thread.Sleep(10);
}
Check(!window.HasEdits && DocxPackage.Load(commandsPath).Formats()[0].Bold, "Ctrl+S saves");
Press(PhysicalKey.N);
Check(window.Title!.StartsWith("Untitled"), "Ctrl+N starts a new document");
window.LoadDocument(commandsPath);
Push("NewButton");
Check(window.Title!.StartsWith("Untitled"), "the New button starts a new document");
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();

// Paging through several sheets in the smallest window, where one jump is shorter than the space between two sheets' text.
var fullHeight = window.Height;
window.Height = window.MinHeight;
window.PasteText(string.Join('\n', Enumerable.Range(1, 120).Select(i => $"Line {i}")));
Dispatcher.UIThread.RunJobs();
Caret(0, 0);
for (var presses = 0; editor.Caret.Paragraph < editor.Count - 1 && presses < editor.Count; presses++) Press(PhysicalKey.PageDown, None);
Check(editor.PageCount > 1 && editor.Caret.Paragraph == editor.Count - 1, "Page Down gets through every sheet in the smallest window");
window.Height = fullHeight;
window.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();

// Version history, with the usual keys for a list.
var history = window.FindControl<HistoryPanel>("HistoryPanel")!;
editor.Focus();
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
    var at = Text(paragraph).IndexOf(words, StringComparison.Ordinal);
    Choose(paragraph, at, paragraph, at + words.Length);
}
T Named<T>(string name) where T : Control => window.FindControl<T>(name)!;

window.NewDocument();
window.PasteText("Bold, italic, underlined and highlighted words\nA second paragraph");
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
Caret(1, 0); window.ToggleList(ListKind.Bullet); Shot("list-bullet");
window.ToggleList(ListKind.Number); Shot("list-number");
Press(PhysicalKey.E); Shot("align-centre");
Press(PhysicalKey.R); Shot("align-right");
var bold = Named<Button>("BoldButton");
window.MouseMove(bold.TranslatePoint(new Point(16, 16), window)!.Value); Shot("hover");
// Move off the button, so its tooltip and hover look don't carry into later screenshots.
window.MouseMove(new Point());
Caret(0, 0); Press(PhysicalKey.A);
// The word count updates on a short delay.
Thread.Sleep(TimeSpan.FromMilliseconds(500));
Shot("select-all");
Caret(0, 0); Press(PhysicalKey.F); Shot("find");
Press(PhysicalKey.Escape, RawInputModifiers.None);
Caret(0, 0); Press(PhysicalKey.H); Shot("replace");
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
editor.Focus();
Press(PhysicalKey.H, RawInputModifiers.Control | RawInputModifiers.Alt | RawInputModifiers.Shift); Shot("history");

// A file changed by another program is not overwritten without asking. A window of its own keeps this apart from the checks above.
var shared = Path.Combine(data, "shared.docx");
File.Copy(sample, shared);
var second = new MainWindow(versions, new RecoveryStore(Path.Combine(data, "recovery-shared")), offerRecovery: false);
second.Show();
second.LoadDocument(shared);
second.FindControl<DocumentEditor>("Editor")!.Focus();
second.KeyTextInput("Mine");
Dispatcher.UIThread.RunJobs();
var outside = DocxPackage.Load(shared);
outside.SetParagraphText(1, "Changed elsewhere");
outside.Save(shared);
var theirs = FileStamp.Read(shared);
var question = second.FindControl<IrisDialog>("Dialog")!;

// Saves, answers the question if one is expected, and says whether one appeared.
bool SaveShared(string? answer)
{
    var task = second.SaveInPlace();
    var asked = false;
    var started = Environment.TickCount64;
    while (!task.IsCompleted)
    {
        if (question.IsVisible && answer is not null)
        {
            asked = true;
            question.FindControl<Button>(answer)!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        }
        if (Environment.TickCount64 - started > 30_000)
            throw new InvalidOperationException($"Save never finished. Dialog open: {question.IsVisible}.");
        Dispatcher.UIThread.RunJobs();
        Thread.Sleep(10);
    }
    task.GetAwaiter().GetResult();
    return asked;
}

// "Action" is the dialog's safe first button (Don't save); "Secondary" is Overwrite.
Check(SaveShared("Action") && second.HasEdits && FileStamp.Read(shared) == theirs, "declining keeps the other program's changes and your edits");
Check(SaveShared("Secondary") && !second.HasEdits && FileStamp.Read(shared) != theirs, "Overwrite saves over the changed file");
Check(!SaveShared(answer: null), "saving again after that doesn't ask");
second.Close();

// Keyboard and assistive technology.
var third = new MainWindow(versions, new RecoveryStore(Path.Combine(data, "recovery-keys")), offerRecovery: false);
third.Show();
third.LoadDocument(sample);
Dispatcher.UIThread.RunJobs();
T Part<T>(string name) where T : Control => third.FindControl<T>(name)!;
void Key(PhysicalKey key, RawInputModifiers modifiers)
{
    third.KeyPressQwerty(key, modifiers);
    Dispatcher.UIThread.RunJobs();
}
var page = Part<DocumentEditor>("Editor");
page.Focus();

Key(PhysicalKey.H, Ctrl);
Check(Part<TextBox>("FindBox").IsFocused, "Ctrl+H starts in Find when there is nothing to find yet");
Part<CheckBox>("MatchCase").Focus(NavigationMethod.Tab);
Key(PhysicalKey.Escape, None);
Check(!Part<Border>("FindBar").IsVisible, "Escape closes the find bar from Match case");
Part<TextBox>("FindBox").Text = "paragraph";
Key(PhysicalKey.H, Ctrl);
Check(Part<TextBox>("ReplaceBox").IsFocused, "Ctrl+H starts in Replace with when Find is filled");
Key(PhysicalKey.Escape, None);

Key(PhysicalKey.F10, Shift);
Check(third.CaretMenu is { IsOpen: true, VerticalOffset: > 0 }, "Shift+F10 opens the menu below the caret");
third.CaretMenu!.Hide();
page.Focus();
page.RaiseEvent(new ContextRequestedEventArgs());
Dispatcher.UIThread.RunJobs();
Check(third.CaretMenu is { IsOpen: true }, "the Menu key's request opens the menu at the caret");
third.CaretMenu!.Hide();

var styles = Part<WrapPanel>("StyleGallery");
Check(styles.Children[3].Bounds.Y == styles.Children[0].Bounds.Y, "the scroll bar leaves room for four styles in a row");

var logo = third.GetVisualDescendants().OfType<Decorative>().Single();
var peer = Avalonia.Automation.Peers.ControlAutomationPeer.CreatePeerForElement(logo);
Check(peer.GetName() == string.Empty && peer.GetClassName() == string.Empty && peer.GetChildren().Count == 0, "the logo is not offered to assistive technology");
Check(Part<ComboBox>("ColourBox").PlaceholderText == "Text colour" && Part<ComboBox>("HighlightBox").PlaceholderText == "Highlight colour", "the colour controls' text has a real name");
// Typing in a drop-down looks through its list. It must not choose anything, or hand the keyboard back to the
// document, where the next letter would replace the selected text.
const string Fox = "The quick brown fox.";
var fontSample = Path.Combine(Directory.CreateTempSubdirectory().FullName, "fonts.docx");
using (var zip = ZipFile.Open(fontSample, ZipArchiveMode.Create))
{
    // The second paragraph names C059, so the Font list holds it whether or not it is installed.
    var xml = $"""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>{Fox}</w:t></w:r></w:p><w:p><w:r><w:rPr><w:rFonts w:ascii="C059" w:hAnsi="C059"/></w:rPr><w:t>Another font.</w:t></w:r></w:p></w:body></w:document>""";
    foreach (var (name, content) in new[] { ("[Content_Types].xml", ContentTypes), ("_rels/.rels", PackageRels), ("word/document.xml", xml) })
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
        writer.Write(content);
    }
}
third.LoadDocument(fontSample);
Dispatcher.UIThread.RunJobs();

void Letters(string text)
{
    foreach (var letter in text)
    {
        // Space is the one character here that a list item would act on as a key.
        if (letter == ' ') third.KeyPressQwerty(PhysicalKey.Space, None);
        else third.KeyTextInput(letter.ToString());
        Dispatcher.UIThread.RunJobs();
    }
}
void SelectBrown()
{
    page.Focus();
    page.Select(Pos(0, Fox.IndexOf("brown")), Pos(0, Fox.IndexOf("brown") + "brown".Length));
    Dispatcher.UIThread.RunJobs();
}
void ClickOn(Control control)
{
    var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), third)!.Value;
    third.MouseDown(at, MouseButton.Left);
    third.MouseUp(at, MouseButton.Left);
    Dispatcher.UIThread.RunJobs();
}
bool Untouched() => page[0].Text == Fox && !third.HasEdits;
string? Highlighted() => third.FocusManager?.GetFocusedElement() is ComboBoxItem item
    ? Avalonia.Automation.AutomationProperties.GetName(item) ?? item.Content?.ToString()
    : null;

var fonts = Part<ComboBox>("FontBox");
SelectBrown();
ClickOn(fonts);
var shown = fonts.SelectedItem;
Check(fonts.IsDropDownOpen, "clicking the Font box opens its list");
Letters("c");
Check(Untouched() && fonts.IsDropDownOpen && fonts.SelectedItem == shown, "typing a letter in the Font list applies nothing");
Letters("o");
Check(Untouched() && fonts.IsDropDownOpen && fonts.SelectedItem == shown, "typing on in the Font list leaves the document alone");
Key(PhysicalKey.Escape, None);
Check(!fonts.IsDropDownOpen && Untouched(), "Escape leaves the Font list with nothing changed");

fonts.Focus();
Letters("c05");
Check(fonts.IsDropDownOpen && Highlighted() == "C059" && fonts.SelectedItem == shown && Untouched(), "typing in the closed Font box opens the list at the match");
Key(PhysicalKey.Enter, None);
Check(!fonts.IsDropDownOpen && Part<TextBlock>("Status").Text == "C059 for the selection." && page[0].Text == Fox && third.HasEdits, "Enter applies the highlighted font");

third.LoadDocument(fontSample);
Dispatcher.UIThread.RunJobs();
SelectBrown();
ClickOn(fonts);
shown = fonts.SelectedItem;
// Typed far enough to tell it from the original Atkinson Hyperlegible, where that is installed.
Letters("atkinson hyperlegible n");
Check(fonts.IsDropDownOpen && Highlighted() == DocxPackage.DefaultFont && fonts.SelectedItem == shown && Untouched(), "a space while typing is part of the font name");
ClickOn((Control)third.FocusManager!.GetFocusedElement()!);
Check(!fonts.IsDropDownOpen && Part<TextBlock>("Status").Text == $"{DocxPackage.DefaultFont} for the selection." && page[0].Text == Fox, "clicking the match applies it");
third.LoadDocument(fontSample);
Dispatcher.UIThread.RunJobs();

foreach (var (box, letters, match) in new[] { ("ColourBox", "bla", "Black"), ("HighlightBox", "ye", "Yellow"), ("CharacterStyleBox", "n", "No text style") })
{
    var list = Part<ComboBox>(box);
    SelectBrown();
    ClickOn(list);
    Letters(letters);
    Check(list.IsDropDownOpen && Highlighted() == match && Untouched(), $"typing in {box} only searches it");
    Key(PhysicalKey.Escape, None);
}

// A closed drop-down that still has the keyboard changes nothing on an arrow key or the scroll wheel.
third.LoadDocument(fontSample);
Dispatcher.UIThread.RunJobs();
SelectBrown();
foreach (var name in new[] { "FontBox", "ColourBox", "PaperBox" })
{
    var list = Part<ComboBox>(name);
    // The Page layout tab holds PaperBox.
    if (name == "PaperBox") Part<TabControl>("RibbonTabs").SelectedIndex = 1;
    Dispatcher.UIThread.RunJobs();
    list.Focus(NavigationMethod.Tab);
    var before = list.SelectedItem;
    var over = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height / 2), third)!.Value;
    third.MouseWheel(over, new Vector(0, -1));
    third.MouseWheel(over, new Vector(0, 1));
    Dispatcher.UIThread.RunJobs();
    Check(list.IsFocused && !list.IsDropDownOpen && list.SelectedItem == before && Untouched(), $"scrolling over the closed {name} changes nothing");
    Key(PhysicalKey.ArrowDown, None);
    Check(list.IsDropDownOpen && list.SelectedItem == before && Untouched(), $"Down opens {name} without choosing");
    Key(PhysicalKey.ArrowDown, None);
    Check(list.IsDropDownOpen && list.SelectedItem == before && Untouched(), $"arrows move through {name} without choosing");
    Key(PhysicalKey.Escape, None);
    list.Focus(NavigationMethod.Tab);
    Key(PhysicalKey.ArrowUp, None);
    Check(list.IsDropDownOpen && list.SelectedItem == before && Untouched(), $"Up opens {name} without choosing");
    Key(PhysicalKey.Escape, None);
}
Part<TabControl>("RibbonTabs").SelectedIndex = 0;
Dispatcher.UIThread.RunJobs();

// The font and colour boxes follow the selected text and the caret, not the paragraph as a whole.
string? FontShown() => (Part<ComboBox>("FontBox").SelectedItem as ComboBoxItem)?.Tag as string;
string? ColourShown() => (Part<ComboBox>("ColourBox").SelectedItem as ComboBoxItem)?.Tag as string;
void Put(int from, int? to = null)
{
    page.Select(Pos(0, from), Pos(0, to ?? from));
    Dispatcher.UIThread.RunJobs();
}
SelectBrown();
var ownFont = FontShown();
third.ApplyFont("C059");
third.ApplyColour("C00000");
Dispatcher.UIThread.RunJobs();
Check(FontShown() == "C059" && ColourShown() == "C00000", "after choosing for one word the boxes show the choice");
Put(0, 3);
Check(FontShown() == ownFont && ownFont != "C059" && ColourShown() == DocxPackage.AutomaticColour, "other text shows its own font and colour");
Put(0, Fox.Length);
Check(FontShown() is null && ColourShown() is null, "a mixed selection leaves the boxes empty");
Put(Fox.IndexOf("brown") + 2);
Check(FontShown() == "C059" && ColourShown() == "C00000", "the caret in a word shows its font and colour");
Put(Fox.IndexOf("brown"));
Check(FontShown() == ownFont, "at a change of font the boxes show the text before the caret");
Put(Fox.Length);
third.ApplyFont("C059");
Dispatcher.UIThread.RunJobs();
Check(FontShown() == "C059" && page[0].Text == Fox, "a font waiting for typed text is the one shown");
third.KeyTextInput("!");
Dispatcher.UIThread.RunJobs();
Check(FontShown() == "C059" && page[0].Text == Fox + "!", "the typed text has that font and the box still says so");

// An exact font size can be typed or picked, and applies only when asked for.
void Reload()
{
    third.LoadDocument(fontSample);
    Dispatcher.UIThread.RunJobs();
}
string Said() => Part<TextBlock>("Status").Text ?? string.Empty;
Reload();
var sizeBox = Part<TextBox>("SizeBox");
int? SizeAt(int offset) => page[0].Spans.First(s => s.Start <= offset && offset < s.Start + s.Length).HalfPoints;
void IntoSizeBox()
{
    sizeBox.Focus(NavigationMethod.Tab);
    Dispatcher.UIThread.RunJobs();
}
SelectBrown();
Check(sizeBox.Text == "11", "the size box shows the size of the selection");
Part<ComboBox>("FontBox").Focus(NavigationMethod.Tab);
Key(PhysicalKey.Tab, None);
var afterFont = third.FocusManager!.GetFocusedElement();
Key(PhysicalKey.Tab, None);
Check(afterFont == sizeBox && third.FocusManager!.GetFocusedElement() == Part<Button>("SizeListButton"), "Tab goes from Font to the size box, then its list");
IntoSizeBox();
Letters("13.5");
Check(sizeBox.Text == "13.5" && Untouched(), "typing a size applies nothing until Enter");
Key(PhysicalKey.Enter, None);
Check(page[0].Text == Fox && SizeAt(10) == 27 && page.IsFocused && Said() == "13.5 point text for the selection.", "Enter sets the exact size and returns to the document");
IntoSizeBox();
Letters("200");
Key(PhysicalKey.Enter, None);
Check(sizeBox.IsFocused && SizeAt(10) == 27 && Said().StartsWith("Type a size"), "a size out of range is refused");
Key(PhysicalKey.Escape, None);
Check(page.IsFocused && sizeBox.Text == "13.5", "Escape puts the size back");
((MenuFlyout)Part<Button>("SizeListButton").Flyout!).Items.OfType<MenuItem>().Single(i => (string?)i.Header == "24")
    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
Dispatcher.UIThread.RunJobs();
Check(SizeAt(10) == 48 && sizeBox.Text == "24" && page.IsFocused, "a size can be picked from the list");
Put(Fox.Length);
IntoSizeBox();
Letters("40");
Key(PhysicalKey.Enter, None);
Check(sizeBox.Text == "40" && page[0].Text == Fox, "a size waiting for typed text is the one shown");
third.Commands.Single(c => c.Title == "Larger text").Run();
Dispatcher.UIThread.RunJobs();
Check(sizeBox.Text == "41", "Larger text adds to a waiting size");
third.KeyTextInput("!");
Dispatcher.UIThread.RunJobs();
Check(SizeAt(Fox.Length) == 82 && sizeBox.Text == "41", "typed text takes the waiting size");

// Bold, italic and underline show when they are on.
Reload();
var toggles = new[] { "BoldButton", "ItalicButton", "UnderlineButton" }.Select(name => Part<ToggleButton>(name)).ToArray();
bool All(bool on) => toggles.All(t => t.IsChecked == on);
SelectBrown();
Check(All(false), "plain text shows bold, italic and underline off");
Key(PhysicalKey.B, Ctrl);
Key(PhysicalKey.I, Ctrl);
Key(PhysicalKey.U, Ctrl);
Check(All(true) && page[0].Text == Fox, "Ctrl+B, Ctrl+I and Ctrl+U show their buttons as on");
Check(ControlAutomationPeer.CreatePeerForElement(toggles[0]).GetProvider<IToggleProvider>()?.ToggleState == ToggleState.On, "assistive technology is told that Bold is on");
Put(0, 3);
Check(All(false), "other text shows them off");
SelectBrown();
ClickOn(toggles[0]);
Check(toggles[0].IsChecked == false && toggles[1].IsChecked == true, "clicking Bold turns it off");
Put(Fox.Length);
Key(PhysicalKey.B, Ctrl);
Check(toggles[0].IsChecked == true && page[0].Text == Fox, "bold waiting for typed text shows as on");

// Text style offers styles in a file that has none of its own.
Reload();
var textStyle = Part<ComboBox>("CharacterStyleBox");
Check(textStyle.Items.OfType<ComboBoxItem>().Select(i => (string)i.Content!).SequenceEqual(["No text style", "Strong", "Emphasis", "Intense emphasis"]), "Text style offers styles");
SelectBrown();
ClickOn(textStyle);
Letters("str");
Key(PhysicalKey.Enter, None);
Check(toggles[0].IsChecked == true && page[0].Text == Fox, "Strong makes the selection bold");

// Any text colour can be chosen.
Reload();
var colourList = Part<ComboBox>("ColourBox");
var popup = Part<IrisDialog>("Dialog");
ColourPicker Custom()
{
    SelectBrown();
    colourList.SelectedItem = colourList.Items.OfType<ComboBoxItem>().Single(i => (string?)i.Tag == "custom");
    Dispatcher.UIThread.RunJobs();
    return popup.GetVisualDescendants().OfType<ColourPicker>().Single();
}
string? ColourAt(int offset) => page[0].Spans.First(s => s.Start <= offset && offset < s.Start + s.Length).Colour;
var picker = Custom();
Check(popup.IsVisible && picker.Hex == "000000" && picker.HexBox.IsFocused, "Custom colour opens a picker, ready for digits");
Letters("#336699");
Check(picker.Hex == "336699" && Untouched(), "typed digits set the picker's colour");
Key(PhysicalKey.Enter, None);
Check(!popup.IsVisible && ColourAt(10) == "336699" && page[0].Text == Fox && page.IsFocused, "Enter applies the custom colour");
Check(Part<Border>("ColourBar").Background is ISolidColorBrush used && used.Color == Color.Parse("#336699"), "the bar under the A shows it");
picker = Custom();
picker.GetVisualDescendants().OfType<Slider>().First().Value = 255;
Dispatcher.UIThread.RunJobs();
Check(picker.HexBox.Text == "#FF6699", "the sliders and the digits agree");
Key(PhysicalKey.Escape, None);
Check(!popup.IsVisible && ColourAt(10) == "336699", "Escape leaves the colour as it was");

// About gives the version, and F1 the editing shortcuts.
string Opened(string command)
{
    third.Commands.Single(c => c.Title == command).Run();
    Dispatcher.UIThread.RunJobs();
    var text = popup.FindControl<TextBlock>("Body")!.Text!;
    Key(PhysicalKey.Escape, None);
    return text;
}
var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
Check(Opened("About Taliesin").StartsWith($"Version {version}\n"), "About shows the version");
var help = Opened("Keyboard shortcuts");
Check(new[] { "Ctrl+A select all", "Ctrl+X cut", "Ctrl+C copy", "Ctrl+V paste" }.All(help.Contains), "F1 lists select all, cut, copy and paste");

// With no document the formatting controls are all off, and the ribbon starts on one row.
var empty = new MainWindow(versions, new RecoveryStore(Path.Combine(data, "recovery-empty")), offerRecovery: false) { Width = 960, Height = 720 };
empty.Show();
Dispatcher.UIThread.RunJobs();
Control[] Formatting() =>
[
    empty.FindControl<ComboBox>("FontBox")!, empty.FindControl<TextBox>("SizeBox")!, empty.FindControl<Button>("BoldButton")!,
    empty.FindControl<ComboBox>("ColourBox")!, empty.FindControl<ComboBox>("HighlightBox")!, empty.FindControl<ComboBox>("CharacterStyleBox")!,
    .. empty.GetVisualDescendants().OfType<StackPanel>().Where(panel => panel.Classes.Contains("face"))
];
Check(Formatting() is { Length: 8 } off && off.All(c => !c.IsEffectivelyEnabled) && off[^1].Opacity < 1, "with no document the formatting controls are off and look it");
Check(!empty.FindControl<WrapPanel>("PageBar")!.IsEnabled, "page layout is off with no document");
empty.LoadDocument(fontSample);
Dispatcher.UIThread.RunJobs();
Check(Formatting().All(c => c.IsEffectivelyEnabled) && empty.FindControl<WrapPanel>("PageBar")!.IsEnabled, "a document turns them on");
var rows = empty.GetVisualDescendants().OfType<RibbonGroup>().Where(group => group.IsEffectivelyVisible)
    .Select(group => group.TranslatePoint(default, empty)!.Value.Y).ToList();
Check(rows.Count == 4 && rows.Distinct().Count() == 1, "at the starting size the Home ribbon is one row");
empty.Close();
third.LoadDocument(sample);
third.Close();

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
