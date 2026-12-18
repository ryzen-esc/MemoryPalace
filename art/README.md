# Art: object library models

`models/<key>.glb` holds one model per key in `design/object-library.json`, ready for import:
one mesh, at most 5,000 triangles, longest side 1.0, pivot at the bottom centre, +Y up,
front facing +Z (the side `PalaceBuilder` turns toward the player), textures at most 1024 px.
`models/manifest.json` maps each key to its file, triangle count and size;
`CREDITS.md` lists each model's source, author and licence; `contact-sheet.png` shows them all.

## Rebuild

Run from the repository root (Blender 5.3, headless):

```bash
blender -b --factory-startup -P art/scripts/procedural_models.py
blender -b --factory-startup -P art/scripts/clean_models.py
blender -b --factory-startup -P art/scripts/verify_models.py -- art/models/*.glb
blender -b --factory-startup -P art/scripts/contact_sheet.py
python3 -I art/scripts/write_credits.py
```

`clean_models.py` reads `sources.json`. Downloaded CC0 originals live in `_downloads/` and
procedural intermediates in `_build/`; both are untracked. To fetch the downloads again, use
the `download` URLs in `sources.json`. Pass keys after `--` to rebuild only some models.
