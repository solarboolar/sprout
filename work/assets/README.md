# Sprout art

Original pixel art for Sprout: a small clay pot with a face and a plant growing out
of it. Drawn for this project. It does not copy or imitate any other app's mascot.

See everything at once in [`contact-sheet.png`](contact-sheet.png).

## What's here

| Path | What |
|---|---|
| `sprites/pack.json` | The manifest that makes `sprites/` a sprite pack (see "Swapping the art"). |
| `sprites/<stage>/<mood>.svg` + `.png` | Character sprites, 32×32. Stages: `seed`, `sprout`, `sapling`, `bloom`. Moods: `thriving`, `wilted`, `scorched`, `drowsy`, `rootbound`. 20 in all. |
| `sprites/tray/light/<mood>-<size>.svg` + `.png` | Tray icons for **light** taskbars (dark edge), at 16, 20, 24 and 32 px. |
| `sprites/tray/dark/<mood>-<size>.svg` + `.png` | Tray icons for **dark** taskbars (pale edge), same sizes. |
| `sprites/tray/<light or dark>/<mood>.ico` | The four sizes of one mood in a single `.ico`, ready for a tray icon. |
| `sprites/cosmetics/<unlock>.svg` + `.png` | What each streak unlock looks like, on the Thriving Bloom sprite. |
| `app/sprout.ico` | The app's own icon: `Sprout.exe`, its shortcuts and the installer. The healthy Sprout-stage plant at 16 to 256 px. It is compiled into the program, so it is not part of the sprite pack. |
| `contact-sheet.png` | Everything side by side, on light and dark backgrounds. |
| `tools/make_sprites.py` | The script that draws all of the above. Not part of the .NET solution. |

The SVGs are the editable sources: one `<g>` per part (`pot`, `face`, `plant`,
`flower`, `roots`, `extras`, `outline`), one `<path>` per colour, one unit per pixel.
Each PNG is an exact export of the same pixels.

## How each mood reads

| Mood | Face | Plant | Extra |
|---|---|---|---|
| Thriving | open eyes, smile | upright, bright green | sparkles |
| Wilted | worried eyes, small frown | stem sags, leaves hang, olive | none |
| Scorched | squeezed eyes, red cheeks | leaf tips singed orange, clay glows | sweat drops, heat shimmer |
| Drowsy | half-closed eyes | leaves lowered, colours dimmed | z z |
| Root-bound | wide eyes | no room left: pot pushed up off the ground | roots out of the bottom and through cracks |

The tray icons use shape as well as colour, so moods can be told apart without
relying on colour alone.

## Swapping the art

The art is a **sprite pack**: a folder of images plus an optional `pack.json`. The app
never hard-codes a file name. It asks `SpriteLibrary` (in `work/src/Sprout.Core/Growth/`)
for "the sprite for Sapling, Wilted" and gets back a file path. Changing the art means
changing files in a folder. No code changes, no rebuild, no restart.

**Swap one sprite.** Put a file with the same relative name in your own folder:

```
%LocalAppData%\Sprout\sprites\sapling\wilted.png
```

That one sprite is now yours; everything else still comes from the built-in art.
Delete the file to get the original back.

**Swap everything.** Copy `work/assets/sprites/` to `%LocalAppData%\Sprout\sprites\`
and redraw what you like. Anything you leave out falls back to the built-in art.

**Use your own layout.** Add a `pack.json` and describe where your files are:

```jsonc
{
  "formatVersion": 1,
  "name": "Cactus",
  "author": "You",
  "spriteSize": 48,                              // shown at whole-number scales
  "sprite": "{mood}/{stage}.png",                // {stage}: seed sprout sapling bloom
  "tray": "tray/{taskbar}/{mood}-{size}.png",    // {mood}: thriving wilted scorched drowsy rootbound
  "trayIcon": null,                              // null: this pack has none, use the next pack's
  "traySizes": [16, 24, 32],                     // {taskbar}: light dark
  "cosmetic": "cosmetics/{unlock}.png"           // {unlock}: pot-speckled, leaf-mint, ...
}
```

Fields you leave out keep the built-in layout. Paths must stay inside the pack folder;
anything else is ignored and reported.

How it behaves:

- Packs are asked in order, user folder first, built-in second. The first one that has
  the file wins.
- Nothing is cached, so a replaced file is found on the next lookup.
  `SpriteLibrary.Fingerprint()` changes when any file is added, removed or edited (it looks
  at names, sizes and modified times, never contents), so the UI knows when to reload.
- A broken pack (bad JSON, unknown format version) is skipped and explained by
  `SpriteLibrary.Problems()`. Sprout keeps showing the built-in art.
- `SpriteLibrary.Missing()` lists any mood, stage or tray size no pack covers. A test
  checks the built-in pack has none missing.

Still to do in Phase 3 (`Sprout.App`, not part of this folder): copy `work/assets/sprites/`
next to `Sprout.exe`, create `new SpriteLibrary(SpriteLibrary.UserFolder, builtInFolder)`,
load images through it, and check `Fingerprint()` on a slow timer (once a minute at most)
or when the flyout opens. Until then nothing on screen uses the pack.

## Using them in the app

- Show sprites at whole-number scales (2×, 3×, 4×) with nearest-neighbour scaling
  (`RenderOptions.BitmapScalingMode="NearestNeighbor"` in WPF) so pixels stay sharp.
- Pick the tray folder from the taskbar theme (`SystemUsesLightTheme` in the registry),
  not the app theme.
- Windows picks the tray size from the display scale: 16 px at 100%, 20 px at 125%,
  24 px at 150%, 32 px at 200%. The `.ico` files hold all four.
- Unlock ids in `sprites/cosmetics/` match `GrowthRules.Unlocks` in
  `work/src/Sprout.Core/Growth/GrowthRules.cs`: `pot.speckled`, `pot.striped`,
  `leaf.mint`, `leaf.amber`, `flower.daisy`. Only the Thriving Bloom preview is
  exported for each. `make_sprite(stage, mood, pot=..., leaf_kind=..., flower_kind=...)`
  in the script draws any combination when the app needs the full set.

## Changing the art

```
python3 work/assets/tools/make_sprites.py
```

Needs Python 3.9+ and Pillow 10.1+ (`pip install pillow`). It rewrites every file
under `sprites/`, the app icon and the contact sheet. The same script and Pillow version always
write the same bytes.

Two ways to change a sprite:

1. Edit the script (palette at the top, then one function per part) and re-run it.
2. Redraw an SVG by hand, for example in Inkscape or by importing the PNG into
   Aseprite, and export the PNG beside it. A re-run of the script would overwrite
   that file, so take the sprite out of the script's export list when you do.

To try new art without touching this folder at all, use your own pack folder as
described in "Swapping the art".

## Not done yet

- No animation frames (idle sway, petting, mood transitions). These are single
  still sprites; animation belongs with the app UI in Phase 3.
- Nothing here has been seen on a real Windows taskbar. Check the tray icons at
  100%, 125%, 150% and 200% scaling on light and dark taskbars.
