# Taliesin

A simple, fast word processor for the Linux desktop. Taliesin writes and reads Word (`.docx`) files, so what you make opens in Word, LibreOffice and anywhere else that handles them.

## Getting started

- **Start a new document:** press Ctrl+N, or choose New. You get an empty page ready to type on. Taliesin picks A4 or Letter to suit your country.
- **Open a document:** press Ctrl+O and choose a `.docx` file. Documents from Word or LibreOffice are edited just like ones you made in Taliesin.
- **Save:** press Ctrl+S. A new document asks for a name the first time. Ctrl+Shift+S saves a copy under another name.

Anything Taliesin can't edit yet, such as pictures, tables and headers, is left exactly as it was when you save.

## Writing

- Type in any paragraph. Enter starts a new one. Backspace at the start of a paragraph, or Delete at the end, joins it to its neighbour.
- Ctrl+Enter adds a paragraph below. Ctrl+Shift+Delete removes the current one.
- Cut, copy and paste work as usual. Pasting text with line breaks makes new paragraphs.
- Press Ctrl+A twice to select the whole document. Then you can copy, cut, replace or clear all of it.
- Undo is Ctrl+Z. Redo is Ctrl+Y or Ctrl+Shift+Z.

## Formatting

| What | How |
| --- | --- |
| Bold, italic, underline | Ctrl+B, Ctrl+I, Ctrl+U |
| Smaller or larger text | Ctrl+[ and Ctrl+] |
| Align left, centre, right, justify | Ctrl+L, Ctrl+E, Ctrl+R, Ctrl+J |
| Paragraph style | The Style box, or Ctrl+0 for Normal and Ctrl+1 to Ctrl+6 for headings |
| Bulleted or numbered list | The list buttons, or Shift+F12 and F12 |
| Move a list item in or out | The arrow buttons, or Alt+Shift+Right and Alt+Shift+Left |
| Font and colour | The Font and Colour boxes |

Formatting applies to the selected text. With nothing selected it applies to the whole paragraph, and with everything selected it applies to the whole document. Pressing the same shortcut again switches it off.

In a list, Enter adds an item, and Enter on an empty item ends the list. Press Enter at the end of a heading and the next paragraph is Normal.

The **Page layout** tab sets paper size (Letter, A4, Legal), orientation and margins.

## Find and replace

Ctrl+F finds and Ctrl+H finds and replaces. Press Enter or F3 for the next match, Shift+F3 for the previous one, and Esc to close.

## Version history

Every time you save, Taliesin keeps a copy. The file as you first opened it is kept too.

Press Ctrl+Shift+H, or choose History, to see them. Pick a version to see what has changed since then, with additions in green and removals in red, or to read its text on its own. From there you can:

- **Restore** a version. Your current unsaved text is kept as a version first, and the file only changes when you save.
- **Name** a version, for example "Sent to client", or choose "Save as named version" to save and name in one step.
- **Delete** a version you don't need.

Up to 200 automatic versions are kept for each document. Named versions are never removed automatically.

History follows the file's location. If you move or rename a file outside Taliesin, its history stays with the old name. Save as gives the new file a copy of the history.

## Recovery

While a document has unsaved changes, Taliesin keeps a recovery copy every 30 seconds. If Taliesin closes before you save, it offers to bring that work back the next time you start it.

## Safe saving

When you save, Taliesin writes the file beside the original and checks it before replacing anything. If the check fails it tries again, up to three times. If it still fails, your existing file is left untouched and your changes stay open on screen.

The check uses Python 3. If Python isn't installed, saving still works and the status bar tells you the file wasn't checked.

## What isn't supported yet

- Tables, pictures, headers, footers and page numbers can't be edited. They are kept in the file but not shown.
- Highlight colour and character styles.
- Text that is only partly bold, or partly one font or colour, is shown as plain on screen. The formatting is still saved in the file.
- Underline isn't drawn on screen, though it is saved.
- The page is shown as one continuous sheet without page breaks.
- Colours are drawn as saved, which assumes a white page. In the dark theme a dark text colour can be hard to read; "Automatic" follows the theme.
- A paragraph holding a picture or a section break can't be deleted or joined to another.
