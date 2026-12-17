#!/usr/bin/env python3
"""Copy the design files the app needs into Unity, so design/ stays the single source.

Run from the project root:  python3 -I design/sync_app_data.py

- Validates every design/samples/*.json against palace.schema.json and checks that
  each libraryKey is in object-library.json (or "none"); stops on any error.
- Copies the samples to Assets/MemoryPalace/Palaces/ (offline palaces).
- Writes Assets/MemoryPalace/Data/:
    palace-system-prompt.txt  the "## System" section of prompt.md ({{LIBRARY_KEYS}} kept)
    palace-user-prompt.txt    the "## User" section of prompt.md ({{TOPIC}} kept)
    library-keys.txt          comma-separated keys from object-library.json
    palace-api-schema.json    palace.schema.json without the keywords structured
                              outputs reject (min/max, lengths, pattern, default, $schema, $id).
                              The app checks those limits itself after parsing.
"""
import json
import pathlib
import re
import shutil
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
DESIGN = ROOT / "design"
PALACES = ROOT / "Assets" / "MemoryPalace" / "Palaces"
DATA = ROOT / "Assets" / "MemoryPalace" / "Data"

UNSUPPORTED = {"minimum", "maximum", "exclusiveMinimum", "exclusiveMaximum", "multipleOf",
               "minLength", "maxLength", "pattern", "minItems", "maxItems", "uniqueItems",
               "default", "$schema", "$id"}


def strip_unsupported(node):
    if isinstance(node, dict):
        return {k: strip_unsupported(v) for k, v in node.items() if k not in UNSUPPORTED}
    if isinstance(node, list):
        return [strip_unsupported(v) for v in node]
    return node


def section(markdown, heading):
    match = re.search(rf"^## {heading}\s*\n(.*?)(?=^## |\Z)", markdown, re.S | re.M)
    if not match:
        sys.exit(f"prompt.md has no '## {heading}' section")
    return match.group(1).strip() + "\n"


def main():
    import jsonschema  # validation only; pip install jsonschema

    schema = json.loads((DESIGN / "palace.schema.json").read_text())
    keys = list(json.loads((DESIGN / "object-library.json").read_text())["objects"].keys())
    validator = jsonschema.Draft202012Validator(schema)

    samples = sorted((DESIGN / "samples").glob("*.json"))
    problems = []
    for path in samples:
        palace = json.loads(path.read_text())
        problems += [f"{path.name}: {e.message} at {list(e.path)}" for e in validator.iter_errors(palace)]
        for idea in palace.get("ideas", []):
            key = idea.get("object", {}).get("libraryKey")
            if key != "none" and key not in keys:
                problems.append(f"{path.name}: idea {idea.get('order')} uses unknown libraryKey '{key}'")
            if any(a != a.lower() for a in idea.get("recall", {}).get("answers", [])):
                problems.append(f"{path.name}: idea {idea.get('order')} has a recall answer that is not lower case")
        orders = sorted(i.get("order") for i in palace.get("ideas", []))
        if orders != list(range(1, len(orders) + 1)):
            problems.append(f"{path.name}: orders are {orders}, expected 1..{len(orders)}")
    if problems:
        sys.exit("Validation failed:\n  " + "\n  ".join(problems))

    PALACES.mkdir(parents=True, exist_ok=True)
    DATA.mkdir(parents=True, exist_ok=True)
    for path in samples:
        shutil.copyfile(path, PALACES / path.name)

    prompt = (DESIGN / "prompt.md").read_text()
    (DATA / "palace-system-prompt.txt").write_text(section(prompt, "System"))
    (DATA / "palace-user-prompt.txt").write_text(section(prompt, "User"))
    (DATA / "library-keys.txt").write_text(", ".join(keys) + "\n")
    (DATA / "palace-api-schema.json").write_text(json.dumps(strip_unsupported(schema), indent=2) + "\n")

    print(f"OK: {len(samples)} palaces valid and copied; {len(keys)} library keys; app data written to {DATA.relative_to(ROOT)}")


if __name__ == "__main__":
    main()
