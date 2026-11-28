"""Generated blocks for README.src.md (called by libs-Tools/readme-forge/forge_readme.py).

Every number on the page that lives in Alice's code is read from AliceConfig.cs, so the store page shows what the DLL
ships with. A default that cannot be found stops the forge. The 8 m chest hand-over range is Wonderland's
(AliceLinkOpenRange, the server's), mirrored here from Containers/QuickStack.cs DefaultOpenRange.
"""
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))

# What each rune seals on this page (the rune legend's last column).
RUNE_SEALS = {
    "ᚱ": "the name: the rune on Alice's brow, the road down the rabbit hole",
    "ᛞ": "what is new",
    "ᚾ": "what you need to know first",
    "ᚲ": "the fires: production",
    "ᛜ": "the chests",
    "ᛒ": "building and crafting from chests",
    "ᚺ": "the vacuum's storm",
    "ᚨ": "the message: sharing with the server's bot",
    "ᚠ": "the toolbox",
    "ᚷ": "multiplayer: with and without Alice",
    "ᛗ": "compatibility",
    "ᛚ": "the settings",
    "ᛟ": "the credits",
}


def _read(name):
    with open(os.path.join(HERE, name), encoding="utf-8-sig") as fh:
        return fh.read()


def _float_default(key):
    m = re.search(r'Bind\("[^"]+",\s*"%s",\s*([0-9.]+)f' % re.escape(key), _read("AliceConfig.cs"))
    if not m:
        raise SystemExit(f"readme_gen: no numeric default for {key!r} in AliceConfig.cs")
    v = float(m.group(1))
    return f"{v:g}"


def _open_range():
    m = re.search(r"DefaultOpenRange\s*=\s*([0-9.]+)f", _read(os.path.join("Containers", "QuickStack.cs")))
    if not m:
        raise SystemExit("readme_gen: DefaultOpenRange not found in Containers/QuickStack.cs")
    return f"{float(m.group(1)):g}"


def bulk_radius(forge):
    return _float_default("BulkRadius") + " m"


def panel_radius(forge):
    return _float_default("PanelRadius") + " m"


def stack_range(forge):
    return _float_default("QuickStackRange") + " m"


def open_range(forge):
    return _open_range() + " m"
