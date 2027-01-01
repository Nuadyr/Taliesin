using Avalonia.Controls;
using Avalonia.Input;
using Taliesin.Core;

namespace Taliesin.App;

// The one list of commands. Each is declared here with its shortcuts and handed to the button that runs it;
// menus are built from the same list. Where Microsoft Word has a shortcut, that is the one used;
// Google Docs and the Linux desktop fill the gaps. The README lists them all.
public partial class MainWindow
{
    private readonly List<AppCommand> _commands = [];
    private readonly Dictionary<string, AppCommand> _styleCommands = [];
    private AppCommand[] _editMenu = [];
    private AppCommand[] _fileMenu = [];

    public IReadOnlyList<AppCommand> Commands => _commands;

    private AppCommand Add(AppCommand command)
    {
        _commands.Add(command);
        return command;
    }

    private AppCommand Add(string title, CommandScope scope, Action run, params KeyGesture[] gestures) =>
        Add(new AppCommand(title, scope, run, gestures));

    private static KeyGesture G(KeyModifiers modifiers, Key key) => new(key, modifiers);

    /// <summary>Makes a button run a command. <paramref name="tip"/> also gives it the command's name and shortcuts as its tooltip.</summary>
    private static void Wire(Button button, AppCommand command, bool tip = true)
    {
        button.Click += (_, _) => command.Run();
        if (tip) ToolTip.SetTip(button, command.Tip);
    }

    private static MenuItem MenuItemFor(AppCommand command)
    {
        var item = new MenuItem { Header = command.Title, InputGesture = command.Gestures.FirstOrDefault() };
        item.Click += (_, _) => command.Run();
        return item;
    }

    private void SetUpCommands()
    {
        SetUpFileCommands();
        SetUpViewCommands();
        SetUpFindCommands();
        SetUpFormatCommands();
        SetUpEditCommands();
    }

    private void SetUpFileCommands()
    {
        Wire(NewButton, Add("New", CommandScope.Window, () => _ = StartNew(), G(Ctrl, Key.N)));
        Wire(OpenButton, Add("Open", CommandScope.Window, () => _ = ChooseAndOpen(), G(Ctrl, Key.O)));
        Wire(RecentButton, Add("Recent files", CommandScope.Window, ShowRecent, G(CtrlShift, Key.O)));
        Wire(SaveButton, Add("Save", CommandScope.Document,
            () => _ = Run("Couldn't save", "Check you can write to this folder.", SaveInPlace), G(Ctrl, Key.S)));
        Wire(SaveAsButton, Add("Save as", CommandScope.Document,
            () => _ = Run("Couldn't save", "Try another folder.", SaveAs), G(CtrlShift, Key.S), G(NoModifier, Key.F12)));
        Wire(HistoryButton, Add("Version history", CommandScope.Document,
            () => _ = Run("Couldn't open version history", "Try again.", OpenHistory), G(CtrlAltShift, Key.H)));
        Add("Reopen the previous file", CommandScope.Window,
            () => _ = Run("Couldn't reopen the file", "Try Open instead.", ReopenPrevious), G(CtrlShift, Key.T));
        _fileMenu =
        [
            Add("Open containing folder", CommandScope.Document, OpenFolder),
            Add("Copy file path", CommandScope.Document, () => _ = Run("Couldn't copy the path", "Try again.", CopyPath)),
            Add("Clear recent files", CommandScope.Window, _recent.Clear)
        ];
        Add("Close", CommandScope.Window, () => Close(), G(Ctrl, Key.W), G(Ctrl, Key.Q));
    }

    private void SetUpViewCommands()
    {
        Wire(AboutButton, Add("About Taliesin", CommandScope.Window, () => _ = ShowAbout()));
        Add("Keyboard shortcuts", CommandScope.Window,
            () => _ = ShowDialog(Tone.Brand, "Keyboard shortcuts", Shortcuts, "Close"), G(NoModifier, Key.F1));
        Add("Move between the document and the ribbon", CommandScope.Window, SwitchPane, G(NoModifier, Key.F6), G(Shift, Key.F6));
        Add("Hide or show the ribbon", CommandScope.Window, ToggleRibbon, G(Ctrl, Key.F1));
        Add("Full screen", CommandScope.Window, ToggleFullScreen, G(NoModifier, Key.F11));
        Add("Theme", CommandScope.Window, CycleTheme, G(CtrlShift, Key.M));
        Add("Zoom in", CommandScope.Window, () => SetZoom(_zoom + ZoomStep),
            G(Ctrl, Key.OemPlus), G(Ctrl, Key.Add), G(CtrlShift, Key.OemPlus), G(CtrlShift, Key.Add));
        Add("Zoom out", CommandScope.Window, () => SetZoom(_zoom - ZoomStep), G(Ctrl, Key.OemMinus), G(Ctrl, Key.Subtract));
        Add("Reset zoom", CommandScope.Window, () => SetZoom(ZoomNormal), G(Ctrl, Key.D0), G(Ctrl, Key.NumPad0));
    }

    private void SetUpFindCommands()
    {
        var find = Add("Find", CommandScope.Document, () => OpenFind(false), G(Ctrl, Key.F));
        var replace = Add("Find and replace", CommandScope.Document, () => OpenFind(true), G(Ctrl, Key.H));
        Wire(FindButton, find, tip: false);
        ToolTip.SetTip(FindButton, $"{find.Tip} and replace ({replace.Shortcut})");
        Wire(FindNextButton, Add("Next match", CommandScope.Document, () => FindAgain(false), G(NoModifier, Key.F3), G(Ctrl, Key.G)), tip: false);
        Wire(FindPreviousButton, Add("Previous match", CommandScope.Document, () => FindAgain(true), G(Shift, Key.F3), G(CtrlShift, Key.G)), tip: false);
        Wire(ReplaceButton, Add("Replace", CommandScope.Document, ReplaceCurrent), tip: false);
        Wire(ReplaceAllButton, Add("Replace all", CommandScope.Document, () => ReplaceAllMatches()), tip: false);
        var close = Add(new AppCommand("Close the find bar", CommandScope.Document, CloseFind, G(NoModifier, Key.Escape))
        {
            // Anywhere in the find bar (its check box and buttons too), or in the document.
            When = () => FindBar.IsVisible && (InDocument || InFindBar)
        });
        Wire(CloseFindButton, close, tip: false);
    }

    private void SetUpFormatCommands()
    {
        Wire(BoldButton, Add("Bold", CommandScope.Body, () => ToggleFormat(RunFormat.Bold), G(Ctrl, Key.B)));
        Wire(ItalicButton, Add("Italic", CommandScope.Body, () => ToggleFormat(RunFormat.Italic), G(Ctrl, Key.I)));
        Wire(UnderlineButton, Add("Underline", CommandScope.Body, () => ToggleFormat(RunFormat.Underline), G(Ctrl, Key.U)));
        Wire(LargerButton, Add("Larger text", CommandScope.Body, () => ChangeSize(SizeStep), G(CtrlShift, Key.OemPeriod), G(Ctrl, Key.OemCloseBrackets)));
        Wire(SmallerButton, Add("Smaller text", CommandScope.Body, () => ChangeSize(-SizeStep), G(CtrlShift, Key.OemComma), G(Ctrl, Key.OemOpenBrackets)));
        Wire(LeftButton, Add("Align left", CommandScope.Body, () => Align("left"), G(Ctrl, Key.L)));
        Wire(CenterButton, Add("Centre", CommandScope.Body, () => Align("center"), G(Ctrl, Key.E)));
        Wire(RightButton, Add("Align right", CommandScope.Body, () => Align("right"), G(Ctrl, Key.R)));
        Wire(JustifyButton, Add("Justify", CommandScope.Body, () => Align("both"), G(Ctrl, Key.J)));
        Wire(BulletsButton, Add("Bulleted list", CommandScope.Body, () => ToggleList(ListKind.Bullet), G(CtrlShift, Key.L), G(CtrlShift, Key.D8)));
        Wire(NumbersButton, Add("Numbered list", CommandScope.Body, () => ToggleList(ListKind.Number), G(CtrlShift, Key.D7)));
        Wire(OutdentButton, Add(new AppCommand("Move out one list level", CommandScope.Body, () => MoveInList(-1), G(AltShift, Key.Left)) { AlsoKey = "Shift+Tab" }));
        Wire(IndentButton, Add(new AppCommand("Move in one list level", CommandScope.Body, () => MoveInList(1), G(AltShift, Key.Right)) { AlsoKey = "Tab" }));

        // The style gallery is filled per document; its buttons take their shortcut from these.
        _styleCommands["Normal"] = Add("Normal", CommandScope.Body, () => ApplyNamedStyle("Normal"), G(CtrlAlt, Key.D0), G(CtrlShift, Key.N));
        for (var level = 1; level <= 6; level++)
        {
            var name = $"{HeadingPrefix} {level}";
            _styleCommands[name] = Add(name, CommandScope.Body, () => ApplyNamedStyle(name), G(CtrlAlt, Key.D0 + level));
        }
    }

    private void SetUpEditCommands()
    {
        var undo = Add("Undo", CommandScope.Body, () => Step(undo: true), G(Ctrl, Key.Z));
        var redo = Add("Redo", CommandScope.Body, () => Step(undo: false), G(Ctrl, Key.Y), G(CtrlShift, Key.Z));
        var cut = Add(new AppCommand("Cut", CommandScope.Text, () => _ = Run("Couldn't cut", "Try again.", CutSelection),
            G(Ctrl, Key.X), G(Shift, Key.Delete))
        {
            // With nothing selected, Shift+Delete deletes forwards like Delete.
            When = () => Editor.HasSelection
        });
        var copy = Add("Copy", CommandScope.Text, () => _ = Run("Couldn't copy", "Try again.", CopySelection), G(Ctrl, Key.C), G(Ctrl, Key.Insert));
        var paste = Add("Paste", CommandScope.Text, () => _ = Run("Couldn't paste", "Try again.", PasteFromClipboard),
            G(Ctrl, Key.V), G(CtrlShift, Key.V), G(Shift, Key.Insert));
        var selectAll = Add("Select all", CommandScope.Body, SelectAllText, G(Ctrl, Key.A));
        _editMenu = [undo, redo, cut, copy, paste, selectAll];
        Add("Line break", CommandScope.Text, () => ReplaceSelection("\n", literal: true), G(Ctrl, Key.Enter));
        Add("Insert today's date", CommandScope.Text, () => InsertStamp(DateTime.Now.ToString("d MMMM yyyy"), "Inserted today's date."), G(AltShift, Key.D));
        Add("Insert the time", CommandScope.Text, () => InsertStamp(DateTime.Now.ToString("HH:mm"), "Inserted the time."), G(AltShift, Key.T));
    }
}
