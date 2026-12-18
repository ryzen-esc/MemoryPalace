"""Write art/CREDITS.md from art/sources.json and art/models/manifest.json.

    python3 -I art/scripts/write_credits.py
"""
import json
import os

ART = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))


def main():
    src = json.load(open(os.path.join(ART, 'sources.json')))
    man = json.load(open(os.path.join(ART, 'models', 'manifest.json')))
    lines = [
        '# Art credits',
        '',
        'Every model in `art/models/` and where it came from. Downloaded models are CC0 1.0',
        '(public domain): no attribution is required, but we credit the authors anyway. Licences were',
        'read from each model\'s Poly Pizza page on 2026-12-17. Models marked "procedural" were built',
        'for this project by `art/scripts/procedural_models.py` and are covered by this repository\'s',
        'MIT licence. All files were cleaned by `art/scripts/clean_models.py` (Blender, headless):',
        'joined, re-scaled, re-pivoted, decimated where needed, some recoloured or given extra parts.',
        '',
        '| Key | File | Source | Author | Licence | Triangles |',
        '| --- | --- | --- | --- | --- | --- |',
    ]
    for key, m in man['objects'].items():
        s = src['objects'][key]
        if s['source'] == 'polypizza':
            where = f'[{s["title"]}]({s["page"]}) (Poly Pizza)'
            author = s['author']
            lic = '[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)'
        else:
            where = 'procedural (`art/scripts/procedural_models.py`)'
            author = 'Memory Palace project'
            lic = 'MIT (this repository)'
        lines.append(f'| {key} | `models/{m["file"]}` | {where} | {author} | {lic} | {m["triangles"]} |')
    if man.get('missing'):
        lines += ['', '## Not yet made', '']
        for k in man['missing']:
            lines.append(f'- `{k}`: {src.get("missing", {}).get(k, "no model yet")}')
    lines += [
        '',
        '## Changes made to downloaded models',
        '',
        '- all: hierarchy flattened into one mesh, transforms applied, longest side scaled to 1.0,',
        '  pivot moved to the bottom centre; exported as GLB (+Y up, front +Z).',
        '- ship, train: decimated to under 5,000 triangles.',
        '- key: stood upright, facing the front.',
        '- book: turned to show the front cover.',
        '- flask: glass recoloured green (a chemistry flask with green liquid).',
        '- lock: dark greys lightened to iron grey.',
        '- powder-keg: fuse and spark added.',
        '- seed: seed, stem added under the two leaves.',
        '- train, ship: turned for a three-quarter / side view.',
        '',
        'Downloaded originals are kept, untracked, in `art/_downloads/` (see `art/sources.json` for',
        'their exact download URLs).',
        '',
    ]
    with open(os.path.join(ART, 'CREDITS.md'), 'w') as f:
        f.write('\n'.join(lines))
    print('wrote', os.path.join(ART, 'CREDITS.md'))


if __name__ == '__main__':
    main()
