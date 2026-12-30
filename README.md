# Taliesin

A simple, fast word processor for the Linux desktop. Taliesin writes and reads Word (`.docx`) files, so what you make opens in Word, LibreOffice and anywhere else that handles them.

## Install

Copy the commands for your distribution into a terminal. They install the latest release and add Taliesin to the application menu.

### Debian | Ubuntu, Linux Mint, LMDE

Use the same commands on both Linux Mint (Ubuntu based) and LMDE (Linux Mint Debian Edition).

```sh
sudo apt update && sudo apt install curl
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

### Fedora | Fedora, RHEL

```sh
sudo dnf install curl python3 libicu fontconfig libX11 libICE libSM libxkbcommon libwayland-client
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

### Fedora Atomic | Bazzite, Silverblue

No packages to install first.

```sh
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

### Arch | CachyOS, Arch Linux

```sh
sudo pacman -Syu --needed curl python icu fontconfig libx11 libice libsm libxkbcommon wayland
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

### openSUSE | Tumbleweed, Leap

```sh
sudo zypper install curl python3 libicu fontconfig libX11-6 libICE6 libSM6 libxkbcommon0 libwayland-client0
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

### Void (glibc) | Void Linux

```sh
sudo xbps-install -S curl python3 icu-libs fontconfig libX11 libICE libSM libxkbcommon wayland
curl -fsSLO https://raw.githubusercontent.com/Nuadyr/Taliesin/main/install/install.sh
sh install.sh
```

To remove it, run `sh install.sh remove`.

Where this doesn't work:

- **ARM processors:** releases are x86_64 only. Build from source.
- **Alpine, Void (musl) and other musl systems:** the release needs glibc.
- **NixOS:** the release won't run unpatched.
- **SteamOS and openSUSE MicroOS:** the package commands above don't apply. `sh install.sh` installs to your home folder, but needs the libraries to be there already.

To install by hand, download a file from the [latest release](https://github.com/Nuadyr/Taliesin/releases/latest), then run the matching command in the download folder:

- `.deb`: `sudo apt install ./taliesin_*_amd64.deb`
- `.AppImage`: `chmod +x Taliesin-x86_64.AppImage && ./Taliesin-x86_64.AppImage` (if it reports a FUSE error, add `--appimage-extract-and-run`)

To build from source you need git and the .NET 10 SDK. `build.sh` tries to install the SDK with apt, dnf, pacman or zypper. On [Debian and LMDE](https://learn.microsoft.com/en-us/dotnet/core/install/linux-debian) and [openSUSE Leap](https://learn.microsoft.com/en-us/dotnet/core/install/linux-opensuse), add Microsoft's package repository first. A source build does not add Taliesin to the application menu.

```sh
git clone https://github.com/Nuadyr/Taliesin
cd Taliesin
sh build.sh
./dist/Taliesin
```

## Getting started

- **Start a new document:** press Ctrl+N, or choose New. You get an empty page ready to type on. Taliesin picks A4 or Letter to suit your country.
- **Open a document:** press Ctrl+O and choose a `.docx` file. Documents from Word or LibreOffice are edited just like ones you made in Taliesin.
- **Save:** press Ctrl+S. A new document asks for a name the first time. Ctrl+Shift+S or F12 saves a copy under another name.
- **Close:** press Ctrl+W or Ctrl+Q. If there are unsaved changes, Taliesin asks first.

The shortcuts are the ones Microsoft Word uses. Where Word has none for something, such as the numbered list or version history, Taliesin uses Google Docs'. Hover over a button to see its shortcut.

Anything Taliesin can't edit yet, such as pictures, tables and headers, is left exactly as it was when you save.

## Handy extras

- Drag a `.docx` file onto the window to open it.
- The word count is at the bottom right.
- Recent, or Ctrl+Shift+O, lists the last eight files.
- Zoom with Ctrl+Plus, Ctrl+Minus or Ctrl+scroll. Ctrl+0 resets it.
- F11 switches full screen on and off.
- With text selected, the word count shows how many words are selected.
- Alt+Shift+D inserts today's date.
- Ctrl+F1 hides or shows the ribbon. F6 brings it back too.
- A new document's suggested file name comes from its first line.
- The word count includes an estimated reading time.
- The Recent menu can open the current file's folder or clear the list.
- Zoom level and ribbon visibility are remembered.
- Ctrl+Shift+T reopens the previous file.
- Ctrl+Shift+M switches between the system, light and dark themes.
- Alt+Shift+T inserts the time.
- The Recent menu can copy the current file's path.
- The status bar shows when you last saved.
- Press F1 for a list of shortcuts.
- Taliesin remembers its window size and the folder you last used.

## Writing

- Text is laid out on separate pages of the paper size and margins you chose, and flows from one page to the next. You can still select, copy, delete and type over text that runs across paragraphs and pages. Enter starts a new paragraph. Shift+Enter breaks the line without starting a new paragraph, and Tab types a tab.
- Ctrl+Enter starts a new page. The new page is marked "Page break" in its top margin. Backspace at the start of that paragraph takes the break away again.
- Backspace at the start of a paragraph, or Delete at the end, joins it to its neighbour. At the start of a list item, Backspace takes it out of the list first.
- Cut, copy and paste are Ctrl+X, Ctrl+C and Ctrl+V, or Shift+Delete, Ctrl+Insert and Shift+Insert. Pasting text with line breaks makes new paragraphs, however you paste. Right-click for the edit menu.
- Select with the mouse by dragging, double-clicking a word or triple-clicking a paragraph, and Shift+click stretches the selection. From the keyboard, hold Shift with any of the movement keys below. Ctrl+A selects everything. Esc or an arrow key lets go.
- Undo is Ctrl+Z. Redo is Ctrl+Y or Ctrl+Shift+Z.

## Moving around

| What | How |
| --- | --- |
| Character, line | Left, Right, Up and Down. They carry on into the next or previous paragraph |
| Start or end of the line | Home and End |
| Start of the paragraph, start of the next | Ctrl+Up and Ctrl+Down |
| Start or end of the document | Ctrl+Home and Ctrl+End |
| A screenful up or down | Page Up and Page Down |
| Word by word | Ctrl+Left and Ctrl+Right (Ctrl+Backspace and Ctrl+Delete delete a word) |
| Between the document and the ribbon | F6, since Tab types a tab in the document |

## Formatting

| What | How |
| --- | --- |
| Bold, italic, underline | Ctrl+B, Ctrl+I, Ctrl+U |
| Smaller or larger text | Ctrl+Shift+< and Ctrl+Shift+>, or Ctrl+[ and Ctrl+] |
| Align left, centre, right, justify | Ctrl+L, Ctrl+E, Ctrl+R, Ctrl+J |
| Paragraph style | The Style box, or Ctrl+Shift+N for Normal and Ctrl+Alt+1 to Ctrl+Alt+6 for headings |
| Bulleted list | The list button, or Ctrl+Shift+L or Ctrl+Shift+8 |
| Numbered list | The list button, or Ctrl+Shift+7 |
| Move a list item in or out | Tab and Shift+Tab, the arrow buttons, or Alt+Shift+Right and Alt+Shift+Left |
| Font and colour | The Font and Colour boxes |

Character formatting (bold, italic, underline, size, font, colour and highlight) applies to the selected text. With nothing selected it applies to the word the caret is in. If the caret is between words, it applies to what you type next. Pressing the same shortcut again switches it off. A selection that runs across paragraphs is formatted in each of them. Alignment, style and lists apply to the whole of every paragraph the selection touches.

In a list, Enter adds an item. Enter on an empty item moves out a level, or ends the list from the first level. Press Enter at the end of a heading and the next paragraph is Normal.

The **Page layout** tab sets paper size (Letter, A4, Legal), orientation and margins.

## Find and replace

Ctrl+F finds and Ctrl+H finds and replaces. Press Enter, F3 or Ctrl+G for the next match, and Shift+Enter, Shift+F3 or Ctrl+Shift+G for the previous one. Focus stays in the find box while you step through, so you can keep pressing Enter. Esc closes the bar and leaves the match selected.

## Version history

Every time you save, Taliesin keeps a copy. The file as you first opened it is kept too.

Press Ctrl+Alt+Shift+H, or choose History, to see them. Pick a version to see what has changed since then, with additions in green and removals in red, or to read its text on its own. From there you can:

- **Restore** a version. Your current unsaved text is kept as a version first, and the file only changes when you save.
- **Name** a version, for example "Sent to client", or choose "Save as named version" to save and name in one step.
- **Delete** a version you don't need.

In the list of versions, F2 renames the selected one (Enter keeps the new name), and Delete removes it after asking you to press again.

Up to 200 automatic versions are kept for each document. Named versions are never removed automatically.

History follows the file's location. If you move or rename a file outside Taliesin, its history stays with the old name. Save as gives the new file a copy of the history.

## Recovery

While a document has unsaved changes, Taliesin keeps a recovery copy every 30 seconds. If Taliesin closes before you save, it offers to bring that work back the next time you start it.

## Safe saving

When you save, Taliesin writes the file beside the original and checks it before replacing anything. If the check fails it tries again, up to three times. If it still fails, your existing file is left untouched and your changes stay open on screen.

The check uses Python 3. If Python isn't installed, saving still works and the status bar tells you the file wasn't checked.

## What isn't supported yet

- Tables, pictures, headers, footers and page numbers can't be edited. They are kept in the file but not shown.
- Where pages end may differ from Word or LibreOffice. Page breaks made in other programs are kept in the file but show as line breaks.
- Typing with an input method (for Chinese, Japanese or Korean, say) hasn't been tested. Composed text may show in the input method's own window instead of on the page.
- Selected text can't be dragged to move it. Cut and paste it instead.
- A paragraph holding a picture or a section break can't be joined to another.
