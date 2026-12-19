# On-screen keyboard (design)

Text entry for the search box (and later folder or playlist names) with a 5-fret guitar, a gamepad or drums, without touching a computer keyboard. Built in Phase 4. This is Crono141's concept (sketch of 2026-12-19) with the gaps filled in; items marked **Decide** need Crono141's call before Phase 4.

YARG has no on-screen keyboard of its own (see `docs/HOOKS.md`, Text entry).

## What the keyboard receives

It listens only to YARG's **menu actions**, never to raw devices. YARG already turns every instrument into the same actions, so one keyboard works for all of them, with the player's own bindings:

| Action | 5-fret guitar | Gamepad | 4-lane pro drums | 5-lane drums |
|---|---|---|---|---|
| `Up` / `Down` | strum up / down, d-pad | stick, d-pad | **yellow pad / blue pad**, d-pad | d-pad only |
| `Left` / `Right` | d-pad (if the guitar has one) | stick, d-pad | d-pad | d-pad |
| `Green` | green fret | A | green pad, green cymbal | green pad |
| `Red` | red fret | B | red pad | red pad |
| `Yellow` | yellow fret | Y | **yellow cymbal** | yellow cymbal |
| `Blue` | blue fret | X | **blue cymbal** | blue pad |
| `Orange` | orange fret | LB | **kick** | orange cymbal, kick |
| `Start` / `Select` | Start / Select (star power) button | Start / Back | Start / Select | Start / Select |

These are YARG's default menu bindings, the same in v0.15.0 (`Assets/Script/Input/Bindings/Defaults/BindingCollection.*.cs`) and nightly (`Assets/Script/Input/Bindings/Reusable/Defaults/ReusableBindingSetDefaults.*.cs`). **MIDI drum kits have no default menu bindings**: the player binds them in YARG's profile settings. The handler gets the player with each action (`NavigationContext.Player`), so the keyboard can also tell which instrument pressed it if a layout ever needs to differ per instrument.

The useful bit for drums: on a pro kit, **yellow cymbal, blue cymbal and kick already send Yellow, Blue and Orange**, the same three column colors as the guitar frets. So no left/right is needed: the pads move up and down, the cymbals and kick pick the column. On a MIDI kit, bind two cymbals and the kick to menu Yellow, Blue and Orange (and two pads to Up and Down) and it works the same way.

## Layout

Three views, each three rows tall, matching the strum bar's up / middle / down.

```
 ROOT                    LETTERS GRID                    GROUP
                         Yellow  Blue   Orange
 > LETTERS               [ABC]   [DEF]  [GHI]            [A]
   DONE                  [JKL]   [MNO]  [PQR]     ->     [B]
   NUMBERS & SYMBOLS     [STU]   [VWX]  [YZ␣]            [C]
```

- **Letters:** `ABC DEF GHI / JKL MNO PQR / STU VWX YZ␣`. (The sketch's `FGI` should be `GHI`.) `YZ` has a free third slot, so space goes there.
- **Numbers and symbols** (proposed; the sketch left it open). These are the characters that turn up in song titles, artists and charter names:

  ```
  [1 2 3]  [4 5 6]  [7 8 9]
  [0 . ,]  [' - &]  [! ? :]
  [( ) /]  [+ # @]  [␣ _ $]
  ```

  **Decide:** keep this, or a phone-style grid where each digit carries symbols (the sketch's `1 ! ,` cell).

## Controls

The same in every view:

| Input | Does |
|---|---|
| `Up` / `Down` | Move the row highlight. Each view opens with the **middle row** highlighted, so any row is at most one strum away. No wrap-around, so an extra strum is harmless. |
| `Green` | Activate the highlighted cell: open a view, pick a character, or Done. |
| `Yellow` / `Blue` / `Orange` | In a grid: open that column's cell in the highlighted row (the sketch's "strum + colored fret"). In a group: pick the first / second / third character directly (optional shortcut; strum + Green also works). |
| `Left` / `Right` | Move a column highlight (gamepads, guitars with a d-pad). `Green` then opens the highlighted cell. The column highlight starts in the middle. |
| `Red` | Back one view. At the root: cancel and restore the text as it was. |
| `Select` | Backspace, from any view. (On a computer keyboard, YARG's default menu binding for Select is already Backspace.) |
| `Start` | Done, from any view. |

**After a character is picked, the keyboard goes back to the grid, not the root**, so the next letter takes two steps: row + color, then row + Green. That's 2 to 4 inputs per character. For example, `M` is: Blue (middle row is already highlighted, opens `MNO`), then strum up and Green (or just Yellow with the shortcut).

Devices with only `Up`, `Down`, `Green` and `Red` (a drum kit without cymbals and no face buttons bound) can still type: `Green` opens the highlighted cell in the middle column, and the kick (`Orange`) opens the right column. **Decide** whether that's enough, or whether those kits get a flat list mode (all nine groups in one column).

**Case.** Rhythmverse search ignores case, so search needs no Shift. For names: capitalize the first letter and the letter after each space. **Decide:** add a Shift toggle (e.g. `Orange` at the root, where the colors are otherwise unused).

**Live results.** While typing a search, the results list updates after a pause of about 0.6 s, so the player rarely needs to press Done. That's still one request per pause, never per keypress, and at most one list request at a time (the handoff's etiquette rules).

## A computer keyboard still works

If a computer keyboard is connected, the player can type into the search box directly. In nightly, YARG blocks menu navigation while a text field has focus, except for schemes pushed with `Navigator.PushTextInputScheme`. YARG's own music-library search uses it so the player can leave the search field. Stable uses a `TextFieldNavigationDisabler` component instead.

## How it will be built (Phase 4)

- `TextEntryModel` holds the current view, row, column and text, and turns a `MenuAction` into a state change. It has no Unity or YARG references and lives outside `src/Game` and `src/UI`, so the whole input logic can be unit-tested with saved action sequences.
- The view is built from YARG's own widgets. On nightly, `RuntimeNavigatable.Attach` gives runtime-created cells YARG's selection visuals; on stable, rows are cloned from the Profiles page like the rest of the browse page.
- While open, it pushes its own `NavigationScheme` with one entry per action above, and pops it on close. The help bar then shows the labels.
- It's one reusable component: the browse page's search box opens it now, and later text fields reuse it.

## Upstreaming it into YARG

Every text field in YARG (music-library search, profile names) would benefit, so the keyboard is worth offering to YARG itself. The plan:

1. **Ask first.** YARG's `CONTRIBUTING.md` strongly recommends discussing a large change on their Discord before a PR ("If you make a large change without discussing it with the maintainers first, your PR may be denied"). Someone may already be on it, or it may be on their YouTrack board. Crono141 asks, since he'd be the submitter.
2. **Prove it in the plugin first** (Phase 4). The plugin needs a keyboard anyway for as long as YARG has none, and testing it on real guitars and drums gives the design, and the video their PR template asks for, before anyone writes Unity prefabs.
3. **If they're interested:** fork `YARC-Official/YARG`, branch from **`dev`** (PRs on `master` are refused), and port it as YARG code: `TextEntryModel` plus a prefab, attached to YARG's text fields. Prefab work needs the Unity editor (6000.3.5f2, available for Linux) on Crono141's machine; there's no Unity in the cloud sandbox. The upstream work lives in that fork, not in a separate repo, and nothing here needs a separate repo either: the plugin keeps its own copy until YARG ships one.
4. **YARG's rules on AI-assisted PRs** (`CONTRIBUTING.md`, "AI Coding Assistants"): AI-written code is allowed, but the submitter must understand and be able to defend all of it, and **all human-facing text must be written by a human**: code comments, documentation, user-facing strings, commit messages, and the PR title and description. So in the upstream port, Claude writes the code with no comments, and Crono141 writes every comment, UI string, commit message and the PR description. Assets (sprites, sounds) must not be AI-generated either; reuse YARG's existing UI pieces.
5. **License:** the keyboard code here is MIT and our own, so it can go into YARG (LGPL-3.0) as a contribution.

Once YARG has its own keyboard, the plugin uses YARG's and drops its copy.
