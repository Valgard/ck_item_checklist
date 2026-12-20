# Changelog

All notable changes to this mod are documented in this file. The format is
loosely based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), without strict adherence — entries describe
what shipped per release, not every commit. The topmost `## [x.y.z]` entry is
the current published version.

## [Unreleased]

### Fixed

- **Cooked dishes show their real sell value.** Almost every dish was listed
  with a flat value for its rarity; the list now adds up the value of its two
  ingredients, as the game does when you sell it. Sorting by value changes
  accordingly.
- Ancient Coins, Pumpkin Coins and Lucky Coins no longer show a value. They
  cannot be sold.

## [1.6.0] - 2026-12-17

Works with Core Keeper 1.3.1. That update had stopped the mod from loading at
all, so the checklist, its hotkey and the HUD counter were simply missing.

### Added

- **The new pets are listed**: Momo and Dave the Diver.

### Changed

- **Requires Core Keeper 1.3.1.** This version does not run on 1.3.0 any more;
  stay on 1.5.0 for a 1.3.0 game.
- The update changed how the game stores pet skins. The skins you have already
  collected stay collected.

### Fixed

- **The pet that follows you counts once.** It was counted twice, once as the
  item in your pet slot and once as the animal beside you.
- A pet whose skin the game has not loaded yet is no longer ticked as Skin 1.

## [1.5.0] - 2026-09-27

Works with Core Keeper 1.3. The update had stopped the mod from loading at all,
so the checklist, its hotkey and the HUD counter were simply missing.

### Changed

- **Requires Core Keeper 1.3.** This version does not run on 1.2 any more; stay
  on 1.4.0 for a 1.2 game.

## [1.4.0] - 2026-08-12

The accented characters in the small chrome labels ("Gewöhnlich",
"Ungewöhnlich", "Legendär") now come from the **Complete Tiny Font** mod
instead of a patch bundled with this one — the same fix, moved to a mod any
other mod can depend on too.

### Changed

- **Adds a required dependency: Complete Tiny Font.** Subscribing to Item
  Checklist on mod.io installs it automatically, so most players will not
  notice a thing. **Without it, Item Checklist does not load at all** — the
  loader silently drops it from the mod list (only a log line, no in-game
  message), so a missing font mod shows up as "the checklist disappeared",
  not an error. Re-enabling Complete Tiny Font restores it.
- Removed the mod's own glyph-injection patch. The accented characters come
  from the same hand-drawn set as before, so they look the same. The plain
  letters and digits in the chrome now come from the font mod's own build
  rather than the game's original font, which makes the digits a pixel
  flatter and a few letters — `m` and `M` most of all — slightly wider, so
  some labels sit a little differently than in 1.3.5.

## [1.3.5] - 2026-08-06

### Fixed

- Declared as client-only (`requiredOn: Client`). The mod previously declared
  itself as required on client **and** server, which made Core Keeper refuse to
  join any server that does not also have it installed — the player was offered
  only "disable the mod" or "cancel the connection". Nothing in this mod needs
  the server, so joining unmodded servers now works.

## [1.3.4] - 2026-07-31

Rebuilds the owned-item bookkeeping around one record per location instead of two
kept in step by hand. That was the common cause behind the last three rounds of
fixes, and it is what the remaining problems below all came out of.

### Fixed

- **Penned animals no longer inflate their colour counts.** A pen's colours were filed
  under whichever workbench happened to be nearest the animal, so a wandering animal
  kept moving its own entry around and the same colour could be counted twice for a
  while. Colours are now filed in one fixed place, so the numbers hold still.
- **Cattle colours and paint colours can go down again.** For those two, a count could
  only ever grow: sell the last animal of a colour, or repaint an object, and the old
  colour stayed on your owned list permanently — across restarts. It now clears once
  you are standing at the pen or the object.
- **A container the game briefly does not report no longer costs its contents.** Owned
  counts now wait for a second look before removing anything they cannot see, so a
  one-off hiccup no longer takes a chest's contents with it.
- **Saving is verified.** The game's file layer can fail to write a file without
  reporting an error. When that happened, the mod believed the save had landed and
  then skipped every later save that would have written the same data — so a whole
  session's changes could quietly fail to reach disk. Saves are now checked by reading
  the file back, and a failure is reported instead of assumed away.
- **A damaged tracking file is detected instead of being trusted.** A file cut short
  by a crash used to load as a smaller but valid one, and the next save made that
  permanent. Both files now notice missing content and refuse to overwrite themselves,
  and the **collected pet skins** file — the one that cannot be rebuilt from anything
  else — carries a count so even a clean cut is spotted.
- **A file saved with a text editor no longer looks damaged.** Copying your tracking
  file out and back could make the mod treat it as corrupt and stop saving.
- **"Locate" no longer talks about chests that do not exist.** The tracking data could
  not tell an item lying in a chest from the same item standing in the world, so
  tracking something you had placed — a workbench, a torch, a waypoint — offered to
  find it "in 1 chests" and pointed an arrow at the object itself. The tooltip now says
  which it is: in chests, placed in the world, or both. The arrow works for all of
  them, as before.

### Changed

- **The checklist footer says when nothing is being saved**, and which of the two files
  is affected, instead of leaving you to wonder why the numbers look wrong. The
  problem report in `possession-incidents.txt` now also covers failed saves, and no
  longer overwrites its own history when the very fault it is reporting occurs.
- **Fewer needless saves at farm bases**, because the tracking data stops changing on
  its own between saves.
- **Your tracking file is upgraded in place, not thrown away.** Earlier format changes
  discarded the old file and rebuilt it from scratch on your next base visit; this one
  keeps everything and fills in the new detail as you walk past your things. Owned
  counts stay exactly as they were throughout. Rolling back to an older version of the
  mod does still discard it (the older version cannot read the new detail), and it
  rebuilds at base as it always did.

## [1.3.3] - 2026-07-30

Hardens the owned-item tracking against several rare ways it could lose entries,
found while reviewing the 1.3.2 fix.

### Fixed

- **Stored items are no longer forgotten when only part of a tile is in view.** If a
  container shared a tile with something else — a wall torch standing on a mannequin,
  for instance — and the game had unloaded the container but not the torch, the
  remembered contents of that container were dropped. Owned counts now only go down
  when the container itself was actually seen, so the numbers stay put until you
  really take something out.
- **A failed read of your tracking data can no longer overwrite it.** If the file
  could not be read — a rare filesystem hiccup — the mod treated that as "nothing
  owned yet", and the next autosave wrote the emptiness over the good file. It now
  refuses to save over data it could not read. This mattered most for the
  **collected pet skins**, which have no other source and could not be rebuilt.
- **Penned animal colours no longer drop out right after loading a world** when a pen
  shares a tile with a chest.
- **A discarded tracking file is now reported** rather than vanishing quietly, so a
  genuinely damaged file can be told apart from the normal one-time upgrade.

### Added

- **A problem report you can actually send.** If the mod ever cannot read your tracking
  data, or loses an unusual number of entries at once, it writes that to
  `possession-incidents.txt` beside its other files instead of only to the game log,
  which is wiped every time the game restarts. The file stays absent when nothing goes
  wrong.

## [1.3.2] - 2026-07-30

Fixes owned-item counts being lost when a save is loaded away from your base.

### Fixed

- **Stored plants and cave decorations no longer drop out of your owned counts.** Items
  the game classes as world growth — stalagmites, mushrooms, grasses, cave furniture and
  the like — were being removed from the remembered contents of your containers
  every single time a world was loaded. Loading a save while standing far from your
  base therefore showed them as not owned until you walked back, and the next
  autosave wrote that loss to your save file. Near your base the periodic scan put them
  back within seconds, which is why this was easy to miss. **Nothing needs doing to
  recover:** the counts are rebuilt from your containers the next time you are at
  your base.

## [1.3.1] - 2026-07-23

Fixes missing text on the locate feature from 1.3.0.

### Fixed

- **The locate tooltips now show proper text.** The "Click to locate", "Click to
  stop locating" and "You are carrying it" lines on item rows were showing an
  internal placeholder instead of the translated line; they now read correctly in
  English and German. The "stop locating" keybind name under Options → Controls →
  Item Checklist is corrected the same way.

## [1.3.0] - 2026-07-20

Adds a way to find **where an item is stored** in your base.

### Added

- **Locate an owned item.** Left-click any item row in the F1 checklist to track
  it: a HUD arrow then points to each container in your base that holds it, so you
  can walk straight to it instead of opening every chest. Left-click the row again
  to stop. The row's tooltip shows the action ("Click to locate (in N chests)"),
  and an item you are only carrying says so instead of pointing anywhere.
- **A rebindable "stop locating" hotkey** under Options → Controls → Item Checklist
  (unbound by default — assign any key) clears tracking without reopening the
  checklist.

The arrows stay visible at any distance and disappear on their own once the item
is gone from all its containers. Only discovered items you actually own can be
located.

## [1.2.1] - 2026-07-17

Fixes the **Owned** counter drifting as you move away from your base.

### Fixed

- **The Owned counter now stays stable everywhere.** With the counter set to
  **Owned** (Options → Mod Settings → Counter mode), the count no longer drops
  as you walk away from your base and jump back up when you return — it reflects
  "own at least one of every item, wherever it's stored" from anywhere in the world.
- **Stored pets, penned/caged animals and placed painted furniture stay counted
  while you're away too**, the same way chest-stored items already did.

## [1.2.0] - 2026-07-14

Adds an in-game master toggle to enable or disable the whole mod without
uninstalling — a follow-up to the 1.1.0 settings work.

### Added

- **Enable or disable the whole mod in-game.** A master **Enabled** toggle
  (**Options → Mod Settings**) turns Item Checklist off — HUD counter, the F1
  window, and background scanning all stop — without uninstalling. Applies live.

## [1.1.0] - 2026-07-13

A feature release: in-game mod settings, a discovered/owned counter toggle,
and a batch of catalog-accuracy fixes.

### Added

- **Settings moved into the game's options menu.** The possession anchor
  radius, the possession-scan interval, and the diagnostics toggle are now
  live controls under **Options → Mod Settings** instead of hand-edited config
  files.
- **Switch the counter between discovered and owned.** A new setting flips
  **both** the top-right HUD counter and the window footer between the
  discovery count (`N / M`) and how many of every item you actually own
  (`K / M`).
- **Choose how often possession is scanned.** A scan-interval preset
  (1–30 seconds) lets you trade how fresh the owned counts are against how
  often the scan runs.
- **The open key has its own rebinding section.** The checklist toggle now
  appears under a named **"Item Checklist"** heading in Controls, instead of a
  loose row with no label.

### Changed

- **New required dependency: Mod Settings Menu.** ItemChecklist now uses the
  "Mod Settings Menu" mod for its in-game settings; it is added automatically
  as a dependency on mod.io, so subscribing pulls it in.

### Fixed

- **Cooked dishes no longer count twice.** A cooked dish could add two to your
  discovery total instead of one — it now counts once.
- **100 % is attainable again.** "Epic" cooked-dish rows that can never
  actually be cooked were being shown as undiscovered forever, making the total
  impossible to complete. Those unreachable rows are no longer listed.
- **Cooked dishes count as craftable.** The Craftable filter now includes
  cooked dishes — you do produce them (by cooking), so they belong there.
- **Items from other mods show a readable name.** A term-less item from another
  mod used to show a raw number in the row and a `missing:` tooltip; it now
  derives a readable name. Internal workbench "pages" that other mods fold into
  a base workbench are hidden from the list.

## [1.0.3] - 2026-06-29

A possession-accuracy and performance patch.

### Fixed

- **Possession now counts only your real base, not half the world.** "Owned"
  base storage is anchored on your **workbenches** (and the crafting stations
  standing next to them). Previously any cluster of crafting stations counted as
  a base — including the ones the game itself places in world structures — so
  loot in abandoned camps, vaults and ruins, and items inside unopened world
  chests you merely walked past, were wrongly counted as yours. The game never
  puts a workbench in a world structure, so only your actual base counts now.
  Your owned numbers will drop to reflect what you genuinely have.
- **No more peaks that build up the longer you play, or away from your base.**
  World-generated nature near a base (bushes, grass, kelp, stalagmites, ore
  deposits) was being remembered as "owned" and steadily bloating the save file,
  so each autosave hitched more and more over a session — even far from home.
  Wild nature is no longer counted as a placed possession (it still counts when
  actually stored in a chest or carried), and autosaves now skip rewriting the
  possession data when nothing has changed.

### Changed

- **Your possession data rebuilds itself once, cleanly.** On the first load
  after this update the stored possession ledger — which had collected world
  content from everywhere you had explored — is discarded and rebuilt from your
  real base. This is automatic and one-time; your owned counts will settle to
  your actual base contents.

## [1.0.2] - 2026-06-27

A performance patch.

### Fixed

- **No more occasional stutter in your base.** The possession tracker recounts
  what you own every few seconds, and in a built-up base that recount could
  briefly hitch the frame rate each time it ran. It now reads the world far more
  efficiently — the recount is roughly twice as fast and its worst case no longer
  overruns a single frame, so the periodic stutter is gone. Your possession
  counts are unchanged.

## [1.0.1] - 2026-06-26

A bug-fix patch for the scrollable filter introduced in 1.0.0.

### Fixed

- **The filter popup no longer cuts off its top and bottom rows.** With the
  taller filter list shown in 1.0.0, the first and last entries were clipped and
  the scrollbar didn't match the visible area. The popup now sizes its visible
  window and scrollbar to the row limit, so every entry is fully visible and the
  scrollbar fills and travels the whole list.

## [1.0.0] - 2026-06-26

The 1.0 milestone. The checklist is now feature-complete on three axes —
**discovery**, **possession**, and **collection** of pets, critters and farm
animals — with native item tooltips, a scrollable filter, and original
pixel-art throughout. Everything in 0.9.x is carried forward; the headline
additions below are all new since the 0.9 series.

### Added

- **Possession tracking.** Each row now shows how many of that item you
  currently **own** — your carried inventory plus the contents of storage and
  display furniture around your base. The checkbox tints **blue** when you own
  at least one, and a new **"in / not in possession"** filter lets you hunt
  down what you've discovered but don't actually have. Items stored at a remote
  base stay counted while you're away. Spoiler-safe: an undiscovered (`???`)
  row never reveals possession.
- **Pet, critter and farm-animal collection.** Tamed pets are tracked **per
  skin** — each colour variant of a pet is its own collectible row with its own
  recoloured icon. Catchable critters (including fireflies) and farm livestock
  now get rows too, under new **Pets**, **Critters** and **Cattle** filter
  categories.
- **Per-colour tracking for cattle and paintable items.** Farm animals get one
  row per colour (five colour slots each), and paintable furniture and rugs get
  a row per paint colour, labelled with the real colour name (e.g. "(Red)").
  Where the game counts a placed object's colour, the owned count is per-colour
  too.
- **Row-hover tooltips.** Hover any row to see Core Keeper's native item
  tooltip — name, description and stats — plus an inventory-slot hover
  highlight. Discovered rows show the full tooltip; undiscovered rows highlight
  but reveal only a minimal `??? - not yet discovered`, so there are no
  spoilers.
- **Scrollable, collapsible filter.** The filter popup now scrolls (mouse wheel + 
  draggable scrollbar) instead of overflowing, and each section can be folded
  by clicking its header — sections fold independently and all start open.

### Changed

- **Original pixel-art throughout.** Every remaining placeholder sprite was
  replaced with original art, including a dedicated "unknown object" icon for
  undiscovered rows; item icons now render at their native size with the game's
  per-item offset.
- **The discovery counter can reach 100 %.** Collecting pet skins now counts
  toward the `N / M` total (footer and HUD), the **Discovered** filter shows
  collected skins, and "· N shown" counts them — so a full collection actually
  reads as complete.
- **Small UI labels render accents and umlauts correctly.** The sort/filter
  and header/footer labels use Core Keeper's small font, which ships without
  accented letters; the mod now supplies its own, so German (and other
  Western/Eastern-European) text reads correctly at that size.
- **Tidier combobox header** with a better-aligned search caret.

### Fixed

- **Typing in the search field no longer spams errors.** A latent Core Keeper
  word-wrap bug threw an exception every frame while typing in the search box;
  the field is now kept off that path.
- **A rebound toggle key now fully takes effect.** Previously F1 kept opening
  the checklist even after you rebound the toggle to another key; only the bound
  key opens it now.

### Known limitations

- After the list refreshes, the **search field** may not register the first
  keystrokes until you click it again (or click another widget first). It's a
  focus-timing quirk with no crash — a fix is tracked for a later release.
- **Per-colour possession** is counted only for placeable furniture, not for
  floors or walls (those are map tiles, not objects, so they show "—").
- **Non-paintable design variants** (e.g. the different Stalagmite shapes) are
  still tracked as a single row rather than one row per variant.
- **Cooked-food Rare/Epic tiers** are included but not yet verified against live
  cooking events; any unreachable tier simply stays greyed out.

## [0.9.1] - 2026-06-07

### Fixed

- The always-on HUD counter no longer shows up on the world-loading screen
  when you enter a world, and no longer lingers during the fade-out when you
  leave to the main menu. Opening the checklist with F1 is likewise blocked
  while either loading screen is up.

## [0.9.0] - 2026-06-05

First public release — a deliberate pre-1.0 version. The feature set is
complete; what remains for 1.0 is cosmetic (real pixel-art) and internal
cleanup.

### Added

- **Discovery checklist window (F1).** A scrollable, near-fullscreen window
  listing every discoverable item — vanilla and mod-added alike — each with its
  icon, localized name and discovered/undiscovered state. Undiscovered items are
  spoiler-hidden (shown as `???`). Discovery is tracked per world × per player
  and auto-checked on pickup or initial container scan.
- **Always-on HUD counter.** A permanent readout in the top-right corner (above
  the minimap) shows `N / M (p.p%)` discovered during gameplay and updates live.
  It hides automatically while an inventory, a menu, or the checklist window is
  open, and during the world-load screen.
- **Sorting.** Sort the list by **name**, **rarity**, **level** or **value**,
  each ascending or descending.
- **Faceted filtering.** A multi-select filter across four dimensions —
  **discovery** (discovered / undiscovered), **category** (weapons, armor &
  accessories, tools, food, placeables, materials, valuables, key items,
  instruments, other), **rarity** (Poor … Epic) and **craftability**. Options
  are OR within a dimension and AND across dimensions; a "Clear all" action
  resets every dimension at once.
- **Name search.** Filter the list by typing; matches the localized name in your
  game's language (a search in German finds German names). Undiscovered matches
  still appear as `???`.
- **Per-row Level and Value columns.** Each row shows the item's level (`Lv N`)
  and its sell value in Ancient Coins (with the coin glyph). Both show `—` for
  undiscovered rows and for items that have no level or no sell value.
- **Rarity colouring.** Item names are tinted by rarity, and Uncommon-and-above
  items get a rarity-coloured border around their icon — applied to undiscovered
  rows too, so an unfound Legendary is already distinguishable.
- **Per-permutation cooked-food tracking.** Each concrete `(ingredient1,
  ingredient2)` cooking permutation is tracked separately (e.g. Mushroom Soup ≠
  Tomato Soup), across the Base/Rare/Epic tiers, mirroring Core Keeper's own
  per-permutation discovery. The catalog totals ~10,800 entries.
- **Localisation (English + German).** All checklist UI text follows the game
  language and ships in English and German — including the F1 keybind name in the
  game's Controls menu. Switching the game language updates the checklist live.
  More languages can be added later as data.
- **Functional scrollbar.** A draggable, proportionally-sized scrollbar using
  Core Keeper's native widget, with mouse-wheel support.
