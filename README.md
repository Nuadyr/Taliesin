# Taliesin

A word processor for Linux desktop, written in C#.

## Build it (first time)
1. Unzip the file.
2. Open a terminal in the `Taliesin` folder.
3. Run `sh build.sh` while online.
4. Run `./dist/Taliesin`.

## Use it
- Open: Ctrl+O. Save: Ctrl+S. Save as: Ctrl+Shift+S.
- Type in any paragraph. Enter splits it, Backspace at the start (or Delete at the end) joins it to its neighbour.
- Undo: Ctrl+Z. Redo: Ctrl+Y or Ctrl+Shift+Z.
- Add a paragraph below: Ctrl+Enter. Delete the paragraph: Ctrl+Shift+Delete.
- Cut, copy and paste work as usual inside a paragraph. Pasting text with line breaks makes new paragraphs.
- Select everything: press Ctrl+A twice. Then Ctrl+C copies the whole document; Ctrl+X, Ctrl+V, Delete or typing replace it.
- Find: Ctrl+F. Find and replace: Ctrl+H. Next match: Enter or F3. Previous: Shift+F3. Close: Esc.

## If it fails
- Copy the first line containing `error` and the lines around it.

## Status
- Opens a `.docx`, edits paragraph text, saves it back. Everything the editor doesn't touch is kept as it was.
- Editing: typing, split and join, add and delete paragraphs, clipboard, select all, find and replace, undo and redo.
- A paragraph holding a picture, a section break or a table's only paragraph can't be deleted or joined.
- No text formatting tools or page layout yet.
