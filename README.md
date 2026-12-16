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
- Paragraph style: the Style drop-down sets Normal, Title or Heading 1 to 6 (and any other style the file offers) for the paragraph. Ctrl+0 is Normal, Ctrl+1 to Ctrl+6 are the headings. Press Enter at the end of a heading and the next paragraph is Normal.
- Font and colour: pick them from the Font and Colour drop-downs. They apply to the selected text, or the whole paragraph if nothing is selected, or the whole document when everything is selected. "Default font" and "Automatic" go back to what the paragraph's style gives.
- Lists: the bullet and number buttons turn the paragraph into a list item, and turn it back when pressed again (Shift+F12 bulleted, F12 numbered). The two arrow buttons, or Alt+Shift+Right and Alt+Shift+Left, move an item in or out a level. Enter adds an item; Enter on an empty item ends the list.
- Page layout: the Page button opens paper size (Letter, A4, Legal), orientation and margins. The page on screen follows them.
- Find: Ctrl+F. Find and replace: Ctrl+H. Next match: Enter or F3. Previous: Shift+F3. Close: Esc.

## If it fails
- Copy the first line containing `error` and the lines around it.

## Status
- Opens a `.docx`, edits paragraph text, saves it back. Everything the editor doesn't touch is kept as it was.
- Editing: typing, split and join, add and delete paragraphs, clipboard, select all, find and replace, undo and redo.
- A paragraph holding a picture, a section break or a table's only paragraph can't be deleted or joined.
- Formatting: bold, italic, underline, size, alignment, font and text colour. Each paragraph is drawn in one style, so a paragraph that is only partly bold (or only partly one font or colour) shows as plain on screen; the formatting is still saved in the file. Underline isn't drawn on screen.
- Paragraph styles: headings, Title and the file's own styles are read and drawn (size, bold, italic, font, colour, alignment). Choosing a standard style the file lacks adds its definition to the file's styles. Applying a style keeps text formatting you have set yourself.
- Lists: bulleted and numbered, up to nine levels, including lists already in the file (their numbering, start values and restarts are followed). New lists use the file's numbering part, which is created if it is missing.
- Colours are drawn as saved, which assumes a white page. In the dark theme the page is dark, so a dark colour can be hard to read on screen; "Automatic" follows the theme.
- Page layout: paper size, orientation and margins for the document's last section. The editor shows one continuous page, with no page breaks, headers, footers or page numbers.
- Not yet: tables, images, character styles, highlight colour.
