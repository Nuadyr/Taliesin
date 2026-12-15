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
- Format the selected text, or the whole paragraph if nothing is selected: Bold Ctrl+B, Italic Ctrl+I, Underline Ctrl+U, smaller Ctrl+[, larger Ctrl+]. With everything selected they apply to the whole document. A second press switches the style off again.
- Align the paragraph: left Ctrl+L, centre Ctrl+E, right Ctrl+R, justify Ctrl+J. The same buttons are in the format bar.
- Page layout: the Page button opens paper size (Letter, A4, Legal), orientation and margins. The page on screen follows them.
- Find: Ctrl+F. Find and replace: Ctrl+H. Next match: Enter or F3. Previous: Shift+F3. Close: Esc.

## If it fails
- Copy the first line containing `error` and the lines around it.

## Status
- Opens a `.docx`, edits paragraph text, saves it back. Everything the editor doesn't touch is kept as it was.
- Editing: typing, split and join, add and delete paragraphs, clipboard, select all, find and replace, undo and redo.
- A paragraph holding a picture, a section break or a table's only paragraph can't be deleted or joined.
- Formatting: bold, italic, underline, size and alignment. Each paragraph is drawn in one style, so a paragraph that is only partly bold shows as plain on screen; the formatting is still saved in the file. Underline isn't drawn on screen.
- Page layout: paper size, orientation and margins for the document's last section. The editor shows one continuous page, with no page breaks, headers, footers or page numbers.
- Not yet: fonts and colours, paragraph styles (headings), lists, tables, images.
