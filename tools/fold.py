#!/usr/bin/env python3
"""hex fold for Alice: check, verify the version agrees everywhere, stage the DLL and pack HexiumDist/Alice-v<version>.zip.

LOCAL ONLY. This never publishes anything: uploading to hexium.gg is "hex web", done only when the owner asks for it by name
(libs-Tools/IMPLEMENTATIONS/HexiumPublishing.md). It also does not deploy to a Gale profile; that is a separate step with a
game client in mind.

Steps, each of which stops the fold with a message if it fails:
  1. tools/check.sh (tools/check.ps1 on Windows) - plain-.NET tests, a Release build with 0 warnings and 0 errors, refcheck against the game assemblies.
  2. One version everywhere: Alice.csproj <Version>, Plugin.cs ModVersion, HexiumDist/manifest.json version_number, the top
     heading of HexiumDist/CHANGELOG.md - and the built DLL must carry that version and be newer than every source file.
  3. The package files exist and look right: manifest fields, a 256x256 PNG icon (the owner's; never generated or altered here).
  4. Stage bin/Release/net472/Alice.dll into HexiumDist/plugins/ if the build's copy is not already there.
  5. Pack HexiumDist/Alice-v<version>.zip: entries written one by one with FORWARD slashes (Compress-Archive and some
     ZipFile versions write backslashes, which mod loaders read as one flat filename), every entry stamped with the BUILD
     TIME, taken once when the fold starts (owner, 2026-12-13: "The build time"; before 0.15.1 every entry carried
     1980-01-01, so an update extracted with its times kept had the same write time as the old DLL and BepInEx's plugin
     cache, keyed on path and write time, loaded the new code under the old metadata), and any superseded Alice-v*.zip
     removed (single files only; nothing is ever cleared with rm -rf).
  6. Reopen the zip and verify it: no backslash in any entry name, exactly the expected entries, every entry byte-identical
     to its source file, every entry stamped with this fold's build time, the DLL hash equal to the built DLL's.

usage: tools/fold.py [--no-check]
"""

import argparse
import datetime
import hashlib
import json
import os
import pathlib
import re
import struct
import subprocess
import sys
import zipfile

ROOT = pathlib.Path(__file__).resolve().parent.parent
DIST = ROOT / "HexiumDist"
NAME = "Alice"
BUILT_DLL = ROOT / "bin" / "Release" / "net472" / (NAME + ".dll")
BUILT_PDB = BUILT_DLL.with_suffix(".pdb")
# The build time, taken ONCE per fold and given to every entry (the zip format keeps local time to 2 s, so the seconds are made even).
_now = datetime.datetime.now().replace(microsecond=0)
BUILD_TIME = (_now.year, _now.month, _now.day, _now.hour, _now.minute, _now.second - _now.second % 2)
PACKAGE_FILES = ["manifest.json", "README.md", "CHANGELOG.md", "icon.png"]
SEMVER = re.compile(r"^\d+\.\d+\.\d+$")


def fail(message: str) -> None:
    print("fold: FAILED - " + message, file=sys.stderr)
    sys.exit(1)


def stamp_text() -> str:
    return "%04d-%02d-%02d %02d:%02d:%02d" % BUILD_TIME


def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


WINDOWS = os.name == "nt"
CHECK = ROOT / "tools" / ("check.ps1" if WINDOWS else "check.sh")


def run_check() -> None:
    print(f"fold: running tools/{CHECK.name} (tests, 0-warning build, refcheck) ...")
    command = ["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(CHECK)] if WINDOWS else [str(CHECK)]
    result = subprocess.run(command, cwd=str(ROOT))
    if result.returncode != 0:
        fail(f"tools/{CHECK.name} did not pass")


def read_versions() -> dict:
    csproj = (ROOT / "Alice.csproj").read_text(encoding="utf-8")
    plugin = (ROOT / "Plugin.cs").read_text(encoding="utf-8")
    m1 = re.search(r"<Version>([^<]+)</Version>", csproj)
    m2 = re.search(r'ModVersion\s*=\s*"([^"]+)"', plugin)
    manifest = json.loads((DIST / "manifest.json").read_text(encoding="utf-8"))
    changelog = (DIST / "CHANGELOG.md").read_text(encoding="utf-8")
    m3 = re.search(r"^##\s+\[?(\d+\.\d+\.\d+)\]?", changelog, re.MULTILINE)  # "## [X.Y.Z] - Title": README schema v4.1.2 rule 4
    return {
        "Alice.csproj <Version>": m1.group(1) if m1 else None,
        "Plugin.cs ModVersion": m2.group(1) if m2 else None,
        "manifest.json version_number": manifest.get("version_number"),
        "CHANGELOG.md top heading": m3.group(1) if m3 else None,
    }


def verify_versions() -> str:
    versions = read_versions()
    distinct = {v for v in versions.values()}
    if len(distinct) != 1 or None in distinct:
        lines = "\n".join(f"    {k}: {v}" for k, v in versions.items())
        fail("the version is not the same everywhere:\n" + lines)
    version = distinct.pop()
    if not SEMVER.match(version):
        fail(f"version '{version}' is not strict three-part semver")
    print(f"fold: version {version} agrees in all four places")
    return version


def verify_package_files(version: str) -> None:
    manifest = json.loads((DIST / "manifest.json").read_text(encoding="utf-8"))
    if manifest.get("name") != NAME:
        fail(f"manifest name is '{manifest.get('name')}', expected '{NAME}'")
    description = manifest.get("description", "")
    if not description or len(description) > 250:
        fail(f"manifest description must be 1-250 characters (it is {len(description)})")
    if not manifest.get("website_url"):
        fail("manifest has no website_url")
    dependencies = manifest.get("dependencies")
    if not isinstance(dependencies, list) or not dependencies:
        fail("manifest has no dependencies (BepInExPack Valheim is required)")
    for name in PACKAGE_FILES:
        path = DIST / name
        if not path.is_file() or path.stat().st_size == 0:
            fail(f"HexiumDist/{name} is missing or empty")
    header = (DIST / "icon.png").read_bytes()[:24]
    if header[:8] != b"\x89PNG\r\n\x1a\n":
        fail("HexiumDist/icon.png is not a PNG")
    width, height = struct.unpack(">II", header[16:24])
    if (width, height) != (256, 256):
        fail(f"HexiumDist/icon.png is {width}x{height}; Hexium wants 256x256 (the icon is the owner's: tell him, do not change it)")
    print(f"fold: manifest ok ({len(description)}-character description), icon.png is a 256x256 PNG")


def verify_built_dll(version: str) -> bytes:
    if not BUILT_DLL.is_file():
        fail(f"no built DLL at {BUILT_DLL}")
    dll = BUILT_DLL.read_bytes()
    if version.encode("utf-8") not in dll and version.encode("utf-16-le") not in dll:
        fail(f"the built DLL does not contain the version '{version}': it was not built from the current sources")
    newest = 0.0
    newest_file = None
    for path in list(ROOT.rglob("*.cs")) + [ROOT / "Alice.csproj"]:
        parts = path.relative_to(ROOT).parts
        if parts[0] in ("bin", "obj", "tests"):
            continue
        if path.stat().st_mtime > newest:
            newest = path.stat().st_mtime
            newest_file = path
    if newest > BUILT_DLL.stat().st_mtime + 1.0:
        fail(f"{newest_file.relative_to(ROOT)} is newer than the built DLL: rebuild")
    return dll


def pdb_documents(path):
    """The source paths a portable PDB records. pdb_match.py searches for "/home/" as one string, but these are stored
    split into parts, so a full source path gets past it: they are read out here."""
    data = pathlib.Path(path).read_bytes()
    pos = 16 + struct.unpack_from("<I", data, 12)[0]
    count = struct.unpack_from("<H", data, pos + 2)[0]
    pos += 4
    streams = {}
    for _ in range(count):
        off, size = struct.unpack_from("<II", data, pos)
        pos += 8
        end = data.index(b"\0", pos)
        streams[data[pos:end].decode("ascii")] = data[off:off + size]
        pos = (end + 4) & ~3

    blob, table = streams["#Blob"], streams["#~"]

    def compressed(i):
        x = blob[i]
        if x & 0x80 == 0:
            return x, i + 1
        if x & 0xC0 == 0x80:
            return ((x & 0x3F) << 8) | blob[i + 1], i + 2
        return ((x & 0x1F) << 24) | (blob[i + 1] << 16) | (blob[i + 2] << 8) | blob[i + 3], i + 4

    heaps = table[6]
    valid = struct.unpack_from("<Q", table, 8)[0]
    at, rows = 24, {}
    for i in range(64):
        if valid >> i & 1:
            rows[i] = struct.unpack_from("<I", table, at)[0]
            at += 4
    if not rows or min(rows) != 0x30:   # Document is the first table of a stand-alone portable PDB
        raise ValueError("no Document table")
    blob_index = 4 if heaps & 4 else 2
    guid_index = 4 if heaps & 2 else 2
    row_size = 2 * blob_index + 2 * guid_index

    names = []
    for r in range(rows[0x30]):
        index = struct.unpack_from("<I" if blob_index == 4 else "<H", table, at + r * row_size)[0]
        length, i = compressed(index)
        end = i + length
        separator = chr(blob[i]) if blob[i] else ""
        i += 1
        parts = []
        while i < end:
            part, i = compressed(i)
            if part == 0:
                parts.append("")
            else:
                n, j = compressed(part)
                parts.append(blob[j:j + n].decode("utf-8", "replace"))
        names.append(separator.join(parts))
    return names


def check_pdb() -> bytes:
    """Studio rule (2026-11-20): the package ships the PDB that matches the DLL, with no full source path in it."""
    if not BUILT_PDB.is_file():
        fail(f"no PDB at {BUILT_PDB} (DebugType portable)")
    libs = next((p for p in (ROOT.parent / "libs-Tools", ROOT.parent.parent / "libs-Tools") if (p / "pdb_match.py").is_file()), None)
    if libs is None:
        fail("libs-Tools/pdb_match.py not found")
    sys.path.insert(0, str(libs))
    from pdb_match import check as pdb_check  # noqa: E402
    ok, msg = pdb_check(str(BUILT_DLL), str(BUILT_PDB))
    if not ok:
        fail("PDB: " + msg)
    documents = pdb_documents(BUILT_PDB)
    full = [d for d in documents if d.startswith(("/", "\\")) or re.match(r"[A-Za-z]:", d)]
    if not documents or full:
        fail(f"PDB records {len(full)} of {len(documents)} source paths in full (add a <PathMap>): {full[:3]}")
    print(f"fold: {msg}; PDB source paths: 0 full paths in {len(documents)}")
    return BUILT_PDB.read_bytes()


def stage_dll(dll: bytes) -> pathlib.Path:
    staged = DIST / "plugins" / (NAME + ".dll")
    staged.parent.mkdir(parents=True, exist_ok=True)
    if not staged.is_file() or staged.read_bytes() != dll:
        staged.write_bytes(dll)
        print("fold: staged " + str(staged.relative_to(ROOT)))
    return staged


def pack(version: str, staged: pathlib.Path) -> pathlib.Path:
    out = DIST / f"{NAME}-v{version}.zip"
    entries = [(name, DIST / name) for name in PACKAGE_FILES] + [("plugins/" + staged.name, staged),
                                                              ("plugins/" + NAME + ".pdb", staged.with_suffix(".pdb"))]
    temp = out.with_suffix(".zip.tmp")
    with zipfile.ZipFile(temp, "w", zipfile.ZIP_DEFLATED) as z:
        for arcname, source in entries:
            if "\\" in arcname:
                fail(f"backslash in entry name {arcname!r}")
            info = zipfile.ZipInfo(arcname, date_time=BUILD_TIME)
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, source.read_bytes())
    temp.replace(out)
    for old in DIST.glob(f"{NAME}-v*.zip"):
        if old.name != out.name:
            old.unlink()
            print("fold: removed the superseded " + old.name)
    return out


def verify_zip(zip_path: pathlib.Path, dll: bytes) -> None:
    expected = {name: (DIST / name).read_bytes() for name in PACKAGE_FILES}
    expected["plugins/" + NAME + ".dll"] = dll
    expected["plugins/" + NAME + ".pdb"] = BUILT_PDB.read_bytes()
    with zipfile.ZipFile(zip_path) as z:
        if z.testzip() is not None:
            fail("the zip failed its own integrity test")
        names = z.namelist()
        if any("\\" in n for n in names):
            fail("a zip entry name contains a backslash")
        if sorted(names) != sorted(expected):
            fail(f"zip entries are {sorted(names)}, expected {sorted(expected)}")
        for name, data in expected.items():
            if z.read(name) != data:
                fail(f"zip entry {name} differs from its source file")
        stamps = sorted({info.date_time for info in z.infolist()})
        if stamps != [BUILD_TIME]:
            fail(f"zip entries are stamped {stamps}, expected only this fold's build time {BUILD_TIME}")
        print(f"fold: {zip_path.name} verified - {len(names)} entries, forward slashes, every entry equals its source")
        for info in sorted(z.infolist(), key=lambda i: i.filename):
            print(f"        {info.filename:<22} {info.file_size:>9} bytes")


# Windows (2026-12-13): heavy.ps1, the port of heavy.sh, run through PowerShell; os.execv has no exec-in-place there, so the fold waits for it.
HEAVY = pathlib.Path.home() / "valheim-testbed" / ("heavy.ps1" if os.name == "nt" else "heavy.sh")


def forge_readme() -> None:
    """README schema v4.1 (pictures recorded in screenshots/shots.json): HexiumDist/README.md is forged from README.src.md every fold (never edited by hand)."""
    forge = None
    for libs in (ROOT.parent / "libs-Tools", ROOT.parent.parent / "libs-Tools"):
        if (libs / "readme-forge" / "forge_readme.py").is_file():
            forge = libs / "readme-forge" / "forge_readme.py"
            break
    if forge is None:
        fail("libs-Tools/readme-forge/forge_readme.py not found beside or above the project")
    # -X utf8: the forge prints rune characters; a Windows console or pipe defaults to cp1252 and would fail on them.
    result = subprocess.run([sys.executable, "-X", "utf8", "-I", "-B", str(forge), str(ROOT / "README.src.md"), str(DIST / "README.md"),
                             "--manifest", str(DIST / "manifest.json"), "--code-root", str(ROOT), "--schema", "4", *(["--check-badges"] if "--check-badges" in sys.argv else [])], cwd=str(ROOT))
    if result.returncode != 0:
        fail("the README did not forge (see above)")
    # The forge writes LF; the checkout writes CRLF (.gitattributes, 2026-12-13): written as a checkout would, so the chain's step 1a stays green.
    readme = DIST / "README.md"
    raw = readme.read_bytes()
    crlf = raw.replace(b"\r\n", b"\n").replace(b"\n", b"\r\n")
    if crlf != raw:
        readme.write_bytes(crlf)
    if "<!-- README schema v4.1 -->" not in (DIST / "README.md").read_text(encoding="utf-8").splitlines()[:4]:
        fail("HexiumDist/README.md does not carry the schema v4.1 marker")
    texts = subprocess.run([sys.executable, "-X", "utf8", "-I", "-B", str(forge.parent / "check_store_texts.py"), str(DIST)])
    if texts.returncode != 0:
        fail("README.md or CHANGELOG.md breaks README schema v4.1.2 (see above)")


def enter_the_memory_gate() -> None:
    """THE MEMORY GATE (the owner, 2026-10-11: "use the memory gate").

    A fold builds and tests, which is a heavy job on this shared machine: it re-runs itself through ~/valheim-testbed/heavy.sh (one heavy job at a
    time machine-wide, waits for cap + 8 GB of free RAM, memory-capped, logged to heavy.log). ALICE_GATED marks "already inside the gate", so the
    tools/check.sh it calls does not take the lock a second time (that would wait for itself for ever).
    """
    if os.name == "nt":
        if os.environ.get("ALICE_GATED") or not HEAVY.is_file():
            return
        os.environ["ALICE_GATED"] = "1"
        gated = subprocess.run(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", str(HEAVY), os.environ.get("ALICE_GATE_CAP", "4G"),
                                "alice-fold", sys.executable, "-I", str(pathlib.Path(__file__).resolve()), *sys.argv[1:]])
        sys.exit(gated.returncode)
    if os.environ.get("ALICE_GATED") or not os.access(HEAVY, os.X_OK):
        return
    os.environ["ALICE_GATED"] = "1"
    os.execv(str(HEAVY), [str(HEAVY), os.environ.get("ALICE_GATE_CAP", "4G"), "alice-fold", sys.executable, "-I", str(pathlib.Path(__file__).resolve()), *sys.argv[1:]])


def main() -> int:
    enter_the_memory_gate()
    parser = argparse.ArgumentParser(description="hex fold for Alice (local only; never publishes)")
    parser.add_argument("--no-check", action="store_true", help="skip tools/check.sh (use only right after a green check)")
    parser.add_argument("--check-badges", action="store_true", help="have the forge fetch every badge (200 and SVG wanted)")
    args = parser.parse_args()

    if not args.no_check:
        run_check()
    version = verify_versions()
    forge_readme()
    verify_package_files(version)
    dll = verify_built_dll(version)
    pdb = check_pdb()
    staged = stage_dll(dll)
    staged_pdb = staged.with_suffix(".pdb")
    if not staged_pdb.is_file() or staged_pdb.read_bytes() != pdb:
        staged_pdb.write_bytes(pdb)
    zip_path = pack(version, staged)
    verify_zip(zip_path, dll)
    print(f"fold: DLL sha256 {sha256(dll)}")
    print(f"fold: zip sha256 {sha256(zip_path.read_bytes())}, every entry stamped {stamp_text()} (the build time)")
    print("fold: done (local only: nothing was published, nothing was deployed to a game profile)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
