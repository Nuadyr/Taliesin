# craft-libs dependency: inventory and plan

Measured from this repository at craft-libs revision `0b8bbaf4c842da2d47de7b3fddd7170ba6115541`.

## How large the dependency is

- The workspace pulls in 93 craft-libs crates, about 1.07 million lines of Rust. This repository's own crates hold about 370 thousand.
- 86 of those crates are in `crates/`, and 7 are vendored third-party crates in `vendor/` (krilla, the hayro family and linesweeper). They are carried through `[patch.crates-io]`.
- `crates/ui-egui` alone makes about 1,790 references to craft. Every other crate together makes about 550. Outside the `craft::` facade, the most used crates are `craft_zip` (401 references) and `craft_wordmodel` (116).
- egui and winit are also storytold forks, pinned by git in `[patch.crates-io]`. They are a separate dependency and are not touched by this plan.

## What it is used for

| Group | Main crates (lines) | Where used | Replaceable? |
| --- | --- | --- | --- |
| UI framework | ui-contract (110k), ui-widgets (50k), ui-patterns (45k), ui-canvas (24k), ui-panels (24k), behavior (22k), menu (14k), theme (11k), ui-shell, pages, color-ui | `crates/ui-egui`, most of its 1,790 references | Only by rewriting most of the 92k-line `ui-egui`. Months of work |
| File formats | wordmodel (22k), docx (27k), odf (32k), doc-binary (16k), rtf (10k), html, markdown, latex, xlsx, xls, ods, metafile | `docx`, `docbin`, `formats`, `render`, `layout` | Slowly, one format at a time |
| PDF | pdf (22k) over krilla (26k), hayro-* (70k) | `crates/pdf` | Not sensibly. Keep vendored |
| Images | imaging (51k), image-codecs (30k), jpeg, tiff, dds | `geom`, `validate`, `formats` | Partly, with the `image` crate |
| Text and proofing | proof (20k), text (21k), font-manager (11k), font-store, font-catalog | `engine`, `layout`, `ui-egui` | Keep, then wrap |
| Small utilities | zip (4.5k), xml (3k), mime (4k), codepage, cfb, atomic, time, settings, keymap | everywhere | Yes, soon. Ordinary crates cover them |

## Plan

1. **Bring it in-tree (this change).** `scripts/vendor-craft-libs.sh` copies craft-libs at the pinned revision into `third_party/craft-libs`. `Cargo.toml` and `crates/ui-egui/Cargo.toml` then use path dependencies, and the root workspace excludes that directory. Nothing else changes, so behaviour should be identical. From here every craft-libs file can be amended in this repository, including the toolbar widgets for the WCAG 2.2 AA work.
2. **Put one seam in front of it.** Add a workspace crate that re-exports exactly what this repository uses (for example `wordcraft_kit::zip`, `wordcraft_kit::model`, `wordcraft_kit::ui`), then change imports to go through it. After that, replacing a piece means changing one crate, not about 2,300 call sites. Do the small utilities first (zip, xml, mime, codepage).
3. **Replace the leaves.** Swap each small utility for an ordinary crate behind the seam, one per change, with the existing tests as the guard.
4. **Replace the toolbar first in the UI layer.** Build the ribbon and toolbar directly on egui with the accessibility requirements met, behind the seam. Keep the rest of the framework until each part has a replacement.
5. **Formats last.** Replace a format crate only when a test corpus shows the replacement round-trips the same documents.

## Licence

craft-libs is MIT OR Apache-2.0, the same as this repository. Keep its `LICENSE-MIT`, `LICENSE-APACHE` and `NOTICE` files with the copy, and keep its copyright notices.

## Verified only by reading

None of this has been compiled by the author of this note. After step 1, run `cargo build -p wordcraft` and `cargo test -p wordcraft-ui-egui` before building on it.
