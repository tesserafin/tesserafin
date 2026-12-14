#!/usr/bin/env python3
"""Permanent negative controls for the win-x64 FFmpeg runtime (W1-A3, #236).

A gate that has never been seen to fail is a gate nobody has tested. Each
control below constructs an artifact that MUST be refused, runs the real gate
against it, and requires both a non-zero exit and the specific message that
proves the refusal came from the intended check rather than from an unrelated
failure earlier in the same script.

Every control runs on any platform: the PE fixtures are synthesised here rather
than compiled, so the wrong-architecture control does not need a Windows runner
or a second toolchain to produce a wrong-architecture binary.

Usage: negative-controls.py [--verbose]
"""

from __future__ import annotations

import argparse
import importlib.util
import json
import hashlib
import io
import re
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO_ROOT = HERE.parent.parent.parent
VERIFY_RUNTIME = HERE / "verify-runtime.py"
VERIFY_INPUTS = HERE / "verify-build-inputs.py"
ACCEPTED = json.loads((HERE / "accepted-build-inputs.json").read_text())
sys.path.insert(0, str(HERE))
import gittree  # noqa: E402

IMAGE_FILE_MACHINE_AMD64 = 0x8664
IMAGE_FILE_MACHINE_ARM64 = 0xAA64
IMAGE_FILE_MACHINE_I386 = 0x014C


# --------------------------------------------------------------------------- #
# fixtures
# --------------------------------------------------------------------------- #
DEFAULT_IMPORTS = {
    "kernel32.dll": ["CreateFileW", "GetLastError"],
    "secur32.dll": ["InitSecurityInterfaceW"],
    "ws2_32.dll": ["socket"],
}


def _import_blob(imports: dict[str, list[str]], base_rva: int) -> bytes:
    """A real import directory, laid out at base_rva.

    Synthesised rather than compiled so that the import-closure controls run on
    any host. It is also the parser's own test: a reader that mishandles the
    thunk array or the hint/name table cannot produce these names back.
    """
    n = len(imports)
    desc_size = (n + 1) * 20
    cursor = desc_size
    int_rvas: dict[str, int] = {}
    for dll, funcs in imports.items():
        int_rvas[dll] = base_rva + cursor
        cursor += (len(funcs) + 1) * 8

    strings = bytearray()
    string_base = cursor

    def put(text: bytes) -> int:
        rva = base_rva + string_base + len(strings)
        strings.extend(text)
        if len(strings) % 2:
            strings.append(0)
        return rva

    name_rvas: dict[str, int] = {}
    func_rvas: dict[str, list[int]] = {}
    for dll, funcs in imports.items():
        name_rvas[dll] = put(dll.encode() + b"\0")
        func_rvas[dll] = [put(struct.pack("<H", 0) + f.encode() + b"\0") for f in funcs]

    descriptors = bytearray()
    for dll in imports:
        descriptors += struct.pack("<IIIII", int_rvas[dll], 0, 0,
                                   name_rvas[dll], int_rvas[dll])
    descriptors += b"\0" * 20

    thunks = bytearray()
    for dll, funcs in imports.items():
        for rva in func_rvas[dll]:
            thunks += struct.pack("<Q", rva)
        thunks += struct.pack("<Q", 0)

    return bytes(descriptors) + bytes(thunks) + bytes(strings)


def _delay_blob(imports: dict[str, list[str]], base_rva: int) -> bytes:
    """A real delay-load import directory, laid out at base_rva.

    The delay descriptor is 32 bytes, not the import descriptor's 20, and its
    first field is grAttrs rather than a thunk RVA. Bit 0 of grAttrs says the
    addresses that follow are RVAs; it is set here, which is the modern layout
    pe.py reads without the image-base subtraction.

    Synthesised for the same reason as the ordinary import directory: a control
    that cannot produce a delay-loaded import cannot show that the gate reads
    one, and a delay import is exactly how a forbidden DLL arrives without
    appearing in the import table.
    """
    n = len(imports)
    desc_size = (n + 1) * 32
    cursor = desc_size
    int_rvas: dict[str, int] = {}
    for dll, funcs in imports.items():
        int_rvas[dll] = base_rva + cursor
        cursor += (len(funcs) + 1) * 8

    strings = bytearray()
    string_base = cursor

    def put(text: bytes) -> int:
        rva = base_rva + string_base + len(strings)
        strings.extend(text)
        if len(strings) % 2:
            strings.append(0)
        return rva

    name_rvas: dict[str, int] = {}
    func_rvas: dict[str, list[int]] = {}
    for dll, funcs in imports.items():
        name_rvas[dll] = put(dll.encode() + b"\0")
        func_rvas[dll] = [put(struct.pack("<H", 0) + f.encode() + b"\0") for f in funcs]

    descriptors = bytearray()
    for dll in imports:
        descriptors += struct.pack("<IIIII", 1, name_rvas[dll], 0, 0,
                                   int_rvas[dll]) + b"\0" * 12
    descriptors += b"\0" * 32

    thunks = bytearray()
    for dll, funcs in imports.items():
        for rva in func_rvas[dll]:
            thunks += struct.pack("<Q", rva)
        thunks += struct.pack("<Q", 0)

    return bytes(descriptors) + bytes(thunks) + bytes(strings)


def synth_pe(machine: int = IMAGE_FILE_MACHINE_AMD64, magic: int = 0x20B,
             timestamp: int = 0, payload: bytes = b"",
             imports: dict[str, list[str]] | None = None,
             delay_imports: dict[str, list[str]] | None = None) -> bytes:
    """A minimal, structurally valid PE image with one section and an import table.

    Enough for the architecture, format, timestamp and import-closure checks to
    have something real to read, and enough to carry a payload for the
    embedded-path check.
    """
    imports = DEFAULT_IMPORTS if imports is None else imports
    import_rva = 0x1000
    blob = _import_blob(imports, import_rva) if imports else b""
    delay_rva = import_rva + len(blob)
    delay = _delay_blob(delay_imports, delay_rva) if delay_imports else b""
    body = blob + delay + payload
    pad = (-len(body)) % 0x200
    section_data = body + b"\0" * (pad or 0)
    n_dirs = 16
    opt_size = (112 if magic == 0x20B else 96) + n_dirs * 8

    dos = bytearray(0x40)
    dos[0:2] = b"MZ"
    struct.pack_into("<I", dos, 0x3C, 0x40)

    coff = struct.pack("<IHHIIIHH", 0x00004550, machine, 1, timestamp, 0, 0,
                       opt_size, 0x0022)

    opt = bytearray(opt_size)
    struct.pack_into("<H", opt, 0, magic)
    opt[2] = 14  # linker major
    struct.pack_into("<I", opt, 4, len(section_data))       # SizeOfCode
    struct.pack_into("<I", opt, 16, 0x1000)                 # AddressOfEntryPoint
    struct.pack_into("<I", opt, 20, 0x1000)                 # BaseOfCode
    if magic == 0x20B:
        struct.pack_into("<Q", opt, 24, 0x140000000)        # ImageBase
        rest = 32
    else:
        struct.pack_into("<I", opt, 28, 0x400000)
        rest = 32
    struct.pack_into("<I", opt, rest, 0x1000)               # SectionAlignment
    struct.pack_into("<I", opt, rest + 4, 0x200)            # FileAlignment
    struct.pack_into("<I", opt, 56, 0x2000 + len(section_data))  # SizeOfImage
    struct.pack_into("<I", opt, 60, 0x200)                  # SizeOfHeaders
    struct.pack_into("<I", opt, 64, 0)                      # CheckSum
    struct.pack_into("<H", opt, 68, 3)                      # Subsystem: console
    struct.pack_into("<I", opt, (108 if magic == 0x20B else 92), n_dirs)
    dir_base = (112 if magic == 0x20B else 96)
    if blob:
        struct.pack_into("<II", opt, dir_base + 1 * 8, import_rva, len(blob))
    if delay:
        struct.pack_into("<II", opt, dir_base + 13 * 8, delay_rva, len(delay))

    section = struct.pack("<8sIIII12xI", b".text\0\0\0", len(section_data),
                          0x1000, len(section_data), 0x200, 0x60000020)

    headers = bytes(dos) + coff + bytes(opt) + section
    headers += b"\0" * (0x200 - len(headers))
    return headers + section_data


def _declared_component_patches() -> list[dict]:
    """The component-patch series as the packager would record it."""
    series = HERE / "patches/series.txt"
    out = []
    if series.is_file():
        for line in series.read_text().splitlines():
            line = line.strip()
            if line and not line.startswith("#"):
                parts = line.split(None, 2)
                if len(parts) >= 2:
                    out.append({
                        "component": parts[0],
                        "patch": f"ci/windows/ffmpeg/patches/{parts[1]}",
                        "sha256": hashlib.sha256(
                            (HERE / "patches" / parts[1]).read_bytes()).hexdigest(),
                        "scope": "build system only",
                        "reason": parts[2] if len(parts) > 2 else "",
                    })
    return out


# The fork's executables are not all scripts: this one has no shebang, which is
# why the gate takes modes from the manifest and not from the archive.
FIXTURE_SOURCE = {
    "configure": b"#!/bin/sh\necho configure\n",
    "libavfilter/allfilters.c": b"extern const FFFilter ff_vf_tonemapx;\n",
    "libavfilter/vf_tonemapx.c": b"/* tonemapx */\n",
    "tests/ref/fate/matroska-lcevc-av1-itut-t35": b"no shebang, still 100755\n",
}
FIXTURE_EXECUTABLES = ["configure", "tests/ref/fate/matroska-lcevc-av1-itut-t35"]


def write_source(dest: Path, files: dict[str, bytes], executables: list[str] | None,
                 ) -> None:
    """A zstd tar laid out as package.py lays out the corresponding source."""
    raw = dest.with_suffix("")
    with tarfile.open(raw, "w", format=tarfile.GNU_FORMAT) as tar:
        def add(name: str, data: bytes, mode: int = 0o644) -> None:
            info = tarfile.TarInfo("./" + name)
            info.size, info.mode = len(data), mode
            tar.addfile(info, io.BytesIO(data))
        manifest: dict = {"ffmpeg": {}}
        if executables is not None:
            manifest["ffmpegExecutables"] = sorted(executables)
        add("SOURCE-MANIFEST.json", json.dumps(manifest).encode())
        # Every mode 644, as an MSYS2 tar of a Windows checkout may record it.
        for path, data in sorted(files.items()):
            add("git/ffmpeg/" + path, data)
    subprocess.run(["zstd", "-q", "-f", "--rm", str(raw), "-o", str(dest)], check=True)


def rewrite_provenance(d: Path, edit) -> None:
    prov = json.loads((d / "provenance.json").read_text())
    edit(prov)
    (d / "provenance.json").write_text(json.dumps(prov, indent=2, sort_keys=True) + "\n")
    write_sums(d)


def build_delivered_fixture(root: Path, *,
                            exe_imports: dict[str, list[str]] | None = None,
                            exe_delay_imports: dict[str, list[str]] | None = None,
                            source_files: dict[str, bytes] | None = None,
                            executables: list[str] | None = None,
                            omit_executables: bool = False,
                            capability_overrides: dict | None = None,
                            configuration: str | None = None) -> Path:
    """A structurally complete delivered set that the gate accepts.

    Deliberately minimal but SELF-CONSISTENT: every control below breaks exactly
    one property of it, so a refusal names the property that was broken instead
    of a fixture that was never valid to begin with.
    """
    manifest = json.loads((REPO_ROOT / "ci/ffmpeg/components.json").read_text())
    win = [c for c in manifest["components"]
           if c.get("architectures") is None or "win-x64" in c["architectures"]]

    delivered = root / "delivered"
    (delivered / "bin").mkdir(parents=True)
    (delivered / "licenses").mkdir()
    (delivered / "runtime").mkdir()
    (delivered / "source").mkdir()

    (delivered / "bin/ffmpeg.exe").write_bytes(
        synth_pe(imports=exe_imports, delay_imports=exe_delay_imports))
    (delivered / "bin/ffprobe.exe").write_bytes(synth_pe())

    conf = ("--prefix=/c/tesserafin-ffmpeg --enable-gpl --enable-version3 "
            "--disable-nonfree --disable-libfdk-aac --enable-schannel "
            "--disable-openssl --disable-gnutls --enable-dxva2 --enable-d3d11va "
            "--enable-d3d12va --enable-amf --enable-libvpl --enable-ffnvcodec "
            "--enable-nvenc --enable-nvdec --enable-cuvid --enable-libx264 "
            "--enable-libx265 --enable-libsvtav1 --enable-libdav1d "
            "--enable-libvpx --enable-libzimg --enable-libass --enable-fontconfig")
    if configuration is not None:
        conf = configuration
    (delivered / "build-configuration.txt").write_text(conf + "\n")

    capability = {
        "probe": "win-x64-capability",
        "filters": ["tonemapx", "zscale", "ass", "subtitles", "scale", "overlay",
                    "alphasrc"],
        "encoders": ["libx264", "libx265", "libsvtav1", "aac", "libmp3lame",
                     "libopus"],
        "decoders": ["h264", "hevc", "av1"],
    }
    if capability_overrides:
        capability.update(capability_overrides)
    (delivered / "capability.json").write_text(json.dumps(capability, indent=2,
                                                          sort_keys=True) + "\n")

    notice_lines = ["# Third-party notices", ""]
    for c in sorted(win, key=lambda x: x["name"]):
        lic = delivered / "licenses" / f"{c['name']}-COPYING"
        lic.write_text(f"licence text for {c['name']}\n")
        digest = hashlib.sha256(lic.read_bytes()).hexdigest()
        notice_lines += [f"## {c['name']}", "",
                         f"- Licence text: `licenses/{lic.name}` (sha256 {digest})",
                         ""]
    (delivered / "THIRD-PARTY-NOTICES.md").write_text("\n".join(notice_lines))

    (delivered / "sbom.cdx.json").write_text(json.dumps({
        "bomFormat": "CycloneDX", "specVersion": "1.5", "version": 1,
        "components": [{"type": "library", "name": c["name"]} for c in win],
    }, indent=2, sort_keys=True) + "\n")

    archive = delivered / "runtime/tesserafin-ffmpeg-win-x64.zip"
    archive.write_bytes(b"PK\x05\x06" + b"\0" * 18)
    # The corresponding source: a few files standing in for the fork, with a
    # components.json beside the delivered set that pins THEIR tree id, passed
    # to the gate through --components (see Controls._pinned).
    files = dict(FIXTURE_SOURCE)
    execs = list(FIXTURE_EXECUTABLES)
    pinned = dict(manifest["ffmpeg"])
    pinned["tree"] = gittree.tree_id(
        (path, gittree.EXECUTABLE if path in execs else gittree.REGULAR,
         gittree.blob_id(data)) for path, data in files.items())
    manifest["ffmpeg"] = pinned
    (root / "components.json").write_text(json.dumps(manifest, indent=2) + "\n")
    source = delivered / "source/tesserafin-ffmpeg-win-x64-source.tar.zst"
    write_source(source,
                 source_files if source_files is not None else files,
                 None if omit_executables else
                 executables if executables is not None else execs)

    provenance = {
        "probe": "win-x64-provenance",
        "buildRevision": manifest["buildRevision"],
        "repositorySha": "0" * 40,
        "buildInputs": {
            "reference": ACCEPTED["reference"],
            "manifestDigest": ACCEPTED["manifestDigest"],
            "layerDigest": ACCEPTED["layerDigest"],
            "lockSha256": ACCEPTED["lockSha256"],
            "trustRootSha256": ACCEPTED["trustRootSha256"],
            "packageCount": ACCEPTED["packageCount"],
            "installedSetEqualsLock": True,
            "mirrorsEmptied": True,
            "upstreamConsulted": False,
            "tagUsed": False,
        },
        "ffmpeg": pinned,
        "componentPatches": _declared_component_patches(),
        "runtime": {"archive": "runtime/tesserafin-ffmpeg-win-x64.zip",
                    "sha256": hashlib.sha256(archive.read_bytes()).hexdigest()},
        "correspondingSource": {
            "archive": "source/tesserafin-ffmpeg-win-x64-source.tar.zst",
            "sha256": hashlib.sha256(source.read_bytes()).hexdigest(),
            "uncompressedSha256": "0" * 64},
    }
    (delivered / "provenance.json").write_text(json.dumps(provenance, indent=2,
                                                          sort_keys=True) + "\n")
    write_sums(delivered)
    return delivered


def write_sums(delivered: Path) -> None:
    files = sorted(p for p in delivered.rglob("*")
                   if p.is_file() and p.name != "SHA256SUMS")
    lines = []
    for p in files:
        digest = hashlib.sha256(p.read_bytes()).hexdigest()
        lines.append(f"{digest}  {p.relative_to(delivered).as_posix()}")
    (delivered / "SHA256SUMS").write_text("\n".join(lines) + "\n")


def _executable_lines(path: Path) -> list[tuple[int, str]]:
    """The lines of a file with comments and (for Python) string literals removed."""
    text = path.read_text(errors="replace")
    if path.suffix == ".py":
        import io
        import tokenize
        blanked: dict[int, list[str]] = {}
        try:
            for tok in tokenize.generate_tokens(io.StringIO(text).readline):
                if tok.type in (tokenize.COMMENT, tokenize.STRING):
                    continue
                blanked.setdefault(tok.start[0], []).append(tok.string)
        except (tokenize.TokenError, IndentationError):
            return [(i + 1, ln) for i, ln in enumerate(text.splitlines())]
        return [(n, " ".join(parts)) for n, parts in sorted(blanked.items())]

    out = []
    for i, line in enumerate(text.splitlines()):
        stripped = line.split("#", 1)[0] if path.suffix in (".sh", ".yml", ".yaml") else line
        if path.suffix == ".ps1":
            stripped = line.split("#", 1)[0]
        out.append((i + 1, stripped))
    return out


def _scan(path: Path, patterns: list[tuple[str, str]]) -> list[tuple[int, str]]:
    hits = []
    for number, line in _executable_lines(path):
        for pattern, label in patterns:
            if re.search(pattern, line):
                hits.append((number, label))
    return hits


# --------------------------------------------------------------------------- #
# harness
# --------------------------------------------------------------------------- #
class Controls:
    def __init__(self, verbose: bool) -> None:
        self.verbose = verbose
        self.passed = 0
        self.failed = 0

    @staticmethod
    def _pinned(argv: list[str]) -> list[str]:
        """verify-runtime runs against the fixture's own components.json."""
        if argv[0] != str(VERIFY_RUNTIME) or "--components" in argv:
            return argv
        delivered = Path(argv[argv.index("--delivered") + 1])
        return [*argv, "--components", str(delivered.parent / "components.json")]

    def expect_refusal(self, name: str, argv: list[str], expected: str) -> None:
        proc = subprocess.run([sys.executable, *self._pinned(argv)],
                              capture_output=True, text=True)
        output = (proc.stdout or "") + (proc.stderr or "")
        if self.verbose:
            print(f"--- {name} ---\n{output}")
        if proc.returncode == 0:
            print(f"  CONTROL FAILED: {name} was ACCEPTED (exit 0)", file=sys.stderr)
            self.failed += 1
        elif expected.lower() not in output.lower():
            print(f"  CONTROL FAILED: {name} was refused, but not for the "
                  f"expected reason. Wanted {expected!r} in:\n{output}", file=sys.stderr)
            self.failed += 1
        else:
            print(f"  refused: {name}")
            self.passed += 1

    def expect_acceptance(self, name: str, argv: list[str]) -> None:
        proc = subprocess.run([sys.executable, *self._pinned(argv)],
                              capture_output=True, text=True)
        if proc.returncode != 0:
            print(f"  CONTROL FAILED: the positive control '{name}' was REFUSED:\n"
                  f"{proc.stdout}{proc.stderr}", file=sys.stderr)
            self.failed += 1
        else:
            print(f"  accepted: {name}")
            self.passed += 1

    def assert_true(self, name: str, condition: bool, detail: str = "") -> None:
        if condition:
            print(f"  ok  : {name}")
            self.passed += 1
        else:
            print(f"  CONTROL FAILED: {name}. {detail}", file=sys.stderr)
            self.failed += 1


def run_controls(c: Controls, tmp: Path) -> None:
    verify = str(VERIFY_RUNTIME)
    inputs = str(VERIFY_INPUTS)

    # ── positive control: the fixture as built must be accepted ─────────────
    base = build_delivered_fixture(tmp / "base")
    c.expect_acceptance("an intact delivered set",
                        [verify, "--delivered", str(base)])

    def fresh(tag: str) -> Path:
        root = tmp / tag
        if root.exists():
            shutil.rmtree(root)
        return build_delivered_fixture(root)

    def fresh_pe(tag: str, **kwargs) -> Path:
        """A fresh delivered set whose ffmpeg.exe was synthesised differently."""
        root = tmp / tag
        if root.exists():
            shutil.rmtree(root)
        return build_delivered_fixture(root, **kwargs)

    # ── 1. the delivered path set ──────────────────────────────────────────
    d = fresh("missing")
    (d / "capability.json").unlink()
    c.expect_refusal("a MISSING delivered path", [verify, "--delivered", str(d)],
                     "which was not delivered")

    d = fresh("added")
    (d / "licenses/unexpected-extra.txt").write_text("not in the manifest\n")
    c.expect_refusal("an ADDED delivered path", [verify, "--delivered", str(d)],
                     "is not in SHA256SUMS")

    d = fresh("renamed")
    (d / "provenance.json").rename(d / "provenance-renamed.json")
    c.expect_refusal("a RENAMED delivered path", [verify, "--delivered", str(d)],
                     "which was not delivered")

    d = fresh("corrupted")
    blob = d / "runtime/tesserafin-ffmpeg-win-x64.zip"
    blob.write_bytes(blob.read_bytes() + b"\x00")
    c.expect_refusal("a CORRUPTED delivered path", [verify, "--delivered", str(d)],
                     "does not match")

    # A component patch is a source modification, so the provenance must
    # describe the exact bytes that ran. These two controls are what stops
    # "patched" in a provenance file from meaning "some patch, once".
    d = fresh("patch-digest")
    prov = json.loads((d / "provenance.json").read_text())
    if prov["componentPatches"]:
        prov["componentPatches"][0]["sha256"] = "9" * 64
        (d / "provenance.json").write_text(json.dumps(prov, indent=2, sort_keys=True) + "\n")
        write_sums(d)
        c.expect_refusal("a component patch digest that is not the tree's",
                         [verify, "--delivered", str(d)], "provenance records")

        d = fresh("patch-missing")
        prov = json.loads((d / "provenance.json").read_text())
        prov["componentPatches"] = []
        (d / "provenance.json").write_text(json.dumps(prov, indent=2, sort_keys=True) + "\n")
        write_sums(d)
        c.expect_refusal("a build that dropped a declared component patch",
                         [verify, "--delivered", str(d)], "component patches")

    # ── 1b. the FFmpeg source is the pinned fork tree ─────────────────────
    # Every platform builds one commit; what win-x64 must prove is that its
    # corresponding source is that commit, and that its provenance says so.
    def resource(tag: str, **kwargs) -> Path:
        root = tmp / tag
        if root.exists():
            shutil.rmtree(root)
        d = build_delivered_fixture(root, **kwargs)
        # The provenance digest is regenerated, as an attacker would: the tree
        # id is what must catch it.
        src = d / "source/tesserafin-ffmpeg-win-x64-source.tar.zst"
        rewrite_provenance(d, lambda p: p["correspondingSource"].update(
            sha256=hashlib.sha256(src.read_bytes()).hexdigest()))
        return d

    altered = dict(FIXTURE_SOURCE)
    altered["libavfilter/vf_tonemapx.c"] = b"/* tonemapx, edited after the pin */\n"
    c.expect_refusal("corresponding source whose FFmpeg file DIFFERS from the pinned tree",
                     [verify, "--delivered", str(resource("src-altered", source_files=altered))],
                     "has tree")

    missing = {k: v for k, v in FIXTURE_SOURCE.items() if k != "libavfilter/vf_tonemapx.c"}
    c.expect_refusal("corresponding source MISSING a file of the pinned tree",
                     [verify, "--delivered", str(resource("src-missing", source_files=missing))],
                     "has tree")

    c.expect_refusal("an executable recorded as a regular file",
                     [verify, "--delivered",
                      str(resource("src-mode", executables=["configure"]))],
                     "has tree")

    c.expect_refusal("corresponding source with no executable list",
                     [verify, "--delivered", str(resource("src-nomodes", omit_executables=True))],
                     "executable paths")

    d = fresh("prov-ffmpeg")
    rewrite_provenance(d, lambda p: p["ffmpeg"].update(commit="5a76eb11eeb39ad3ce7253d74bea43df530ac7c8"))
    c.expect_refusal("provenance naming a different FFmpeg commit",
                     [verify, "--delivered", str(d)], "pins")

    # The gate's tree hash is only as good as its agreement with git, so it is
    # checked against git itself on a tree with the cases that matter: an
    # executable without a shebang, and names that sort differently as a file
    # and as a directory ("a.c" before "a/" in git's order).
    git = shutil.which("git")
    if git:
        repo = tmp / "gittree-oracle"
        files = {"a.c": b"1\n", "a/b.c": b"2\n", "a-b": b"3\n", "tool": b"x\n",
                 "z/y/x.txt": b"4\n"}
        for path, data in files.items():
            (repo / path).parent.mkdir(parents=True, exist_ok=True)
            (repo / path).write_bytes(data)
        env = {"GIT_CONFIG_GLOBAL": "/dev/null", "GIT_CONFIG_NOSYSTEM": "1", "PATH": "/usr/bin:/bin"}
        subprocess.run([git, "init", "-q", str(repo)], check=True, env=env)
        subprocess.run([git, "-C", str(repo), "add", "-A"], check=True, env=env)
        subprocess.run([git, "-C", str(repo), "update-index", "--chmod=+x", "tool"],
                       check=True, env=env)
        expected = subprocess.run([git, "-C", str(repo), "write-tree"], check=True,
                                  env=env, capture_output=True, text=True).stdout.strip()
        got = gittree.tree_id((p, gittree.EXECUTABLE if p == "tool" else gittree.REGULAR,
                               gittree.blob_id(data)) for p, data in files.items())
        c.assert_true("gittree.py computes the tree id git computes", got == expected,
                      f"gittree {got}, git {expected}")

    # FDK back in the flags, the encoders or the decoders: three separate
    # routes, so a control that only checked one of them would pass a runtime
    # that reintroduced FDK through the other two.
    d = fresh_pe("fdk-flag", configuration=(
        "--prefix=/c/tesserafin-ffmpeg --enable-gpl --enable-version3 "
        "--enable-nonfree --enable-libfdk-aac --enable-schannel "
        "--disable-openssl --disable-gnutls"))
    write_sums(d)
    c.expect_refusal("FDK AAC reintroduced in the CONFIGURE LINE",
                     [verify, "--delivered", str(d)], "fdk")

    d = fresh_pe("fdk-encoder", capability_overrides={
        "encoders": ["libx264", "libfdk_aac", "aac"]})
    write_sums(d)
    c.expect_refusal("FDK AAC reintroduced as an ENCODER",
                     [verify, "--delivered", str(d)], "fdk")

    d = fresh_pe("fdk-decoder", capability_overrides={
        "decoders": ["h264", "libfdk_aac"]})
    write_sums(d)
    c.expect_refusal("FDK AAC reintroduced as a DECODER",
                     [verify, "--delivered", str(d)], "fdk")

    # The component gate accepts the win-x64 flag set.
    comp_gate = subprocess.run(
        [str(REPO_ROOT / "ci/ffmpeg/verify-components.sh"),
         "--platform", "win-x64",
         "--flags", str(HERE / "ffmpeg-configure.win-x64.txt")],
        capture_output=True, text=True)
    c.assert_true("the component gate accepts the win-x64 configuration",
                  comp_gate.returncode == 0,
                  f"exit {comp_gate.returncode}: {comp_gate.stdout[-400:]}{comp_gate.stderr[-400:]}")

    # ── 2. wrong-architecture and non-deterministic PE ─────────────────────
    for tag, machine, label in (("arm64", IMAGE_FILE_MACHINE_ARM64, "arm64"),
                                ("i386", IMAGE_FILE_MACHINE_I386, "x86")):
        d = fresh(f"pe-{tag}")
        (d / "bin/ffmpeg.exe").write_bytes(synth_pe(machine=machine))
        write_sums(d)
        c.expect_refusal(f"a WRONG-ARCHITECTURE PE ({label})",
                         [verify, "--delivered", str(d)], "not PE32+ x86-64")

    d = fresh("pe32")
    (d / "bin/ffmpeg.exe").write_bytes(synth_pe(magic=0x10B))
    write_sums(d)
    c.expect_refusal("a 32-bit PE32 image", [verify, "--delivered", str(d)],
                     "not PE32+ x86-64")

    d = fresh("timestamped")
    (d / "bin/ffmpeg.exe").write_bytes(synth_pe(timestamp=1786557931))
    write_sums(d)
    c.expect_refusal("a PE carrying a link timestamp",
                     [verify, "--delivered", str(d)], "link timestamp")

    # ── 3. an embedded build-host path, in both encodings ──────────────────
    for tag, encoding, label in (("leak-utf8", "utf-8", "UTF-8"),
                                 ("leak-utf16", "utf-16-le", "UTF-16LE")):
        d = fresh(tag)
        (d / "bin/ffmpeg.exe").write_bytes(
            synth_pe(payload=b"harmless" + "D:\\a\\tesserafin".encode(encoding)))
        write_sums(d)
        c.expect_refusal(f"an embedded build-host path ({label})",
                         [verify, "--delivered", str(d)], "build-host path")

    # ── 4. the build-input reference ───────────────────────────────────────
    tagged = f"{ACCEPTED['registry']}/{ACCEPTED['package']}:latest"
    c.expect_refusal("a TAGGED build-input reference",
                     [inputs, "--reference", tagged], "not digest-pinned")
    c.expect_refusal("a bare package name with no digest",
                     [inputs, "--reference",
                      f"{ACCEPTED['registry']}/{ACCEPTED['package']}"],
                     "not digest-pinned")
    c.expect_refusal("a digest-pinned reference to ANOTHER package",
                     [inputs, "--reference",
                      f"ghcr.io/someone-else/windows-ffmpeg-build-inputs@"
                      f"{ACCEPTED['manifestDigest']}"],
                     "not the authorised package")
    c.expect_refusal("a different manifest digest",
                     [inputs, "--reference",
                      f"{ACCEPTED['registry']}/{ACCEPTED['package']}@sha256:{'1' * 64}"],
                     "not the accepted")

    # ── 5. wrong manifest / layer / lock / trust root / signer ─────────────
    good = {
        "reference": ACCEPTED["reference"],
        "manifestDigest": ACCEPTED["manifestDigest"],
        "layerDigest": ACCEPTED["layerDigest"],
        "lockSha256": ACCEPTED["lockSha256"],
        "trustRootSha256": ACCEPTED["trustRootSha256"],
        "signaturesVerified": ACCEPTED["signaturesRequired"],
        "acceptedFingerprints": [ACCEPTED["acceptedSigner"]],
        "packageCount": ACCEPTED["packageCount"],
        "installedPackages": ACCEPTED["packageCount"],
        "installedSetEqualsLock": True,
        # The real consumer reports the LIST of mirrorlist files it emptied, so
        # the fixture reports one too. A fixture that used a boolean here would
        # have let a gate that only accepts booleans pass every control and then
        # refuse the first real build — which is exactly what happened.
        "mirrorsEmptied": ["mirrorlist.mingw", "mirrorlist.msys"],
        "upstreamConsulted": False,
        "tagUsed": False,
        "pacmanMode": "pacman -U over local files only",
    }
    evidence_dir = tmp / "evidence"
    evidence_dir.mkdir(exist_ok=True)

    def evidence(name: str, **overrides) -> str:
        doc = dict(good)
        doc.update(overrides)
        p = evidence_dir / f"{name}.json"
        p.write_text(json.dumps(doc, indent=2, sort_keys=True))
        return str(p)

    c.expect_acceptance("the accepted build inputs",
                        [inputs, "--consume-evidence", evidence("good")])
    # The decisive positive control: not a fixture this file invented, but the
    # consume.json a real hosted Windows runner wrote while pulling the accepted
    # digest. Every synthetic control above agrees with whatever shape this file
    # imagines; only this one disagrees with the consumer when the two drift.
    c.expect_acceptance("build-input evidence observed on a hosted runner",
                        [inputs, "--consume-evidence",
                         str(HERE / "testdata/consume-observed.json")])
    c.expect_refusal("a WRONG LAYER digest",
                     [inputs, "--consume-evidence",
                      evidence("layer", layerDigest="sha256:" + "2" * 64)],
                     "layerDigest is")
    c.expect_refusal("a WRONG LOCK digest",
                     [inputs, "--consume-evidence",
                      evidence("lock", lockSha256="3" * 64)],
                     "lockSha256 is")
    c.expect_refusal("a WRONG TRUST ROOT",
                     [inputs, "--consume-evidence",
                      evidence("trust", trustRootSha256="4" * 64)],
                     "trustRootSha256 is")
    c.expect_refusal("a WRONG MANIFEST digest in the evidence",
                     [inputs, "--consume-evidence",
                      evidence("manifest", manifestDigest="sha256:" + "5" * 64)],
                     "manifestDigest is")
    c.expect_refusal("a package count below the lock",
                     [inputs, "--consume-evidence",
                      evidence("count", installedPackages=245)],
                     "245 packages were installed")
    c.expect_refusal("an unverified signature",
                     [inputs, "--consume-evidence",
                      evidence("signatures", signaturesVerified=245)],
                     "245 signatures verified")
    c.expect_refusal("an unrecognised signer",
                     [inputs, "--consume-evidence",
                      evidence("signer", acceptedFingerprints=["DEADBEEF"])],
                     "accepted signer")

    # ── 6. live pacman resolution, in evidence and in the tree ─────────────
    c.expect_refusal("mirrors that were NOT emptied",
                     [inputs, "--consume-evidence",
                      evidence("mirrors", mirrorsEmptied=False)],
                     "mirrors were not emptied")
    c.expect_refusal("an EMPTY list of emptied mirrors",
                     [inputs, "--consume-evidence",
                      evidence("mirrors-empty", mirrorsEmptied=[])],
                     "mirrors were not emptied")
    c.expect_refusal("upstream having been consulted",
                     [inputs, "--consume-evidence",
                      evidence("upstream", upstreamConsulted=True)],
                     "upstream was consulted")
    c.expect_refusal("an installed set that is not the locked set",
                     [inputs, "--consume-evidence",
                      evidence("set", installedSetEqualsLock=False)],
                     "not exactly the locked set")
    c.expect_refusal("a tag used during acquisition",
                     [inputs, "--consume-evidence", evidence("tag", tagUsed=True)],
                     "a tag was used")
    c.expect_refusal("pacman -S instead of pacman -U",
                     [inputs, "--consume-evidence",
                      evidence("pacman", pacmanMode="pacman -S from a live mirror")],
                     "only `pacman -U`")

    # ── 7. the dual-runner comparator ─────────────────────────────────────────
    #
    # The same four path defects again, but between two HOSTS rather than inside
    # one delivered set. A comparator that only compares archive bytes would
    # report every one of these as "the archives differ", which is true and
    # useless; these controls require it to name the path.
    compare = str(HERE / "compare-hosts.py")

    def runner_evidence(tag: str, *, runner_name: str, node: str,
                        image_version: str = "20260818.207.1") -> str:
        """An evidence bundle carrying just the runner record the comparator reads."""
        root = tmp / f"evidence-{tag}"
        (root / "inputs").mkdir(parents=True, exist_ok=True)
        (root / "inputs/runner.json").write_text(json.dumps({
            "probe": "winx64-runner",
            "imageOs": "win25-vs2026",
            "imageVersion": image_version,
            "runnerArch": "X64",
            "runnerName": runner_name,
            "node": node,
        }, indent=2, sort_keys=True) + "\n")
        return str(root)

    ev_a = runner_evidence("a", runner_name="GitHub Actions 1", node="runnervm-1")
    ev_b = runner_evidence("b", runner_name="GitHub Actions 2", node="runnervm-2")
    ev_same_node = runner_evidence("same-node", runner_name="GitHub Actions 2",
                                   node="runnervm-1")
    ev_same_alloc = runner_evidence("same-alloc", runner_name="GitHub Actions 1",
                                    node="runnervm-1")

    host_a = fresh("host-a")
    host_b = fresh("host-b")
    c.expect_acceptance("two allocations that agree",
                        [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                         "--evidence-a", ev_a, "--evidence-b", ev_b,
                         "--report", str(tmp / "cmp-good.json")])

    # The naming ruling, enforced rather than documented. Same node must be
    # recorded as dual-runner with no independence claim; distinct nodes may say
    # two-host. A comparator that reported the same topology for both is exactly
    # what let "two-host" be claimed for two allocations on one machine.
    two_host = json.loads((tmp / "cmp-good.json").read_text())
    c.assert_true("two distinct nodes are recorded as a two-host topology",
                  two_host.get("topology") == "two-host-same-image"
                  and two_host.get("sameNode") is False,
                  f"topology={two_host.get('topology')} sameNode={two_host.get('sameNode')}")

    c.expect_acceptance("two allocations on the SAME node still agree",
                        [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                         "--evidence-a", ev_a, "--evidence-b", ev_same_node,
                         "--report", str(tmp / "cmp-same-node.json")])
    same_node_report = json.loads((tmp / "cmp-same-node.json").read_text())
    c.assert_true(
        "the same node is recorded as dual-runner with NO independence claim",
        same_node_report.get("topology") == "dual-runner"
        and same_node_report.get("sameNode") is True
        and same_node_report.get("independenceClaim", "").startswith("none:")
        and "two-host" not in same_node_report.get("verdict", ""),
        f"topology={same_node_report.get('topology')} "
        f"claim={same_node_report.get('independenceClaim')!r} "
        f"verdict={same_node_report.get('verdict')!r}")

    c.expect_refusal("ONE allocation compared against itself",
                     [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                      "--evidence-a", ev_a, "--evidence-b", ev_same_alloc,
                      "--report", str(tmp / "cmp-same-alloc.json")],
                     "same runner allocation")

    host_b = fresh("host-b-missing")
    (host_b / "capability.json").unlink()
    c.expect_refusal("a path host b did not deliver",
                     [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                      "--evidence-a", ev_a, "--evidence-b", ev_b,
                      "--report", str(tmp / "cmp-missing.json")],
                     "different sets of paths")

    host_b = fresh("host-b-added")
    (host_b / "licenses/extra-on-b.txt").write_text("only on b\n")
    c.expect_refusal("a path only host b delivered",
                     [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                      "--evidence-a", ev_a, "--evidence-b", ev_b,
                      "--report", str(tmp / "cmp-added.json")],
                     "delivered by host b only")

    host_b = fresh("host-b-corrupt")
    target = host_b / "runtime/tesserafin-ffmpeg-win-x64.zip"
    target.write_bytes(target.read_bytes() + b"\x01")
    write_sums(host_b)
    c.expect_refusal("hosts that disagree on the runtime archive",
                     [compare, "--host-a", str(host_a), "--host-b", str(host_b),
                      "--evidence-a", ev_a, "--evidence-b", ev_b,
                      "--report", str(tmp / "cmp-corrupt.json")],
                     "delivered paths differ between the two hosts")

    # A tree control, not an evidence control: the scripts and the workflow this
    # work owns must not CONTAIN a live-resolution or precompiled-runtime
    # acquisition in the first place.
    forbidden = [
        (r"pacman\s+-S(?![a-zA-Z])", "pacman -S (live resolution)"),
        (r"pacman\s+-Sy", "pacman -Sy (database refresh)"),
        (r"pacman\s+-Syu", "pacman -Syu (live upgrade)"),
        (r"\bchoco\s+install", "Chocolatey"),
        (r"\bwinget\s+install", "winget"),
        (r"\bvcpkg\b", "vcpkg"),
        (r"jellyfin-ffmpeg[_-][0-9].*\.zip", "a Jellyfin release asset"),
        (r"releases/download/.*ffmpeg", "a precompiled FFmpeg release asset"),
    ]
    owned = sorted([*(HERE.glob("*.sh")), *(HERE.glob("*.ps1")), *(HERE.glob("*.py")),
                    REPO_ROOT / ".github/workflows/w1-windows-ffmpeg-runtime.yml"])
    hits = []
    for path in owned:
        if not path.is_file() or path.resolve() == Path(__file__).resolve():
            continue
        # Comments and docstrings are stripped before the scan. Not to be
        # lenient: this file's own prose says "pacman -S is forbidden", and a
        # control that reads its own explanation as a violation would have to be
        # weakened until it stopped noticing real ones.
        for line, label in _scan(path, forbidden):
            hits.append(f"{path.name}:{line}: {label}")
    c.assert_true("no live-resolution or precompiled-runtime acquisition in the "
                  f"{len(owned)} owned files", not hits, "; ".join(hits))

    # ── 8. Windows Python writes CRLF ──────────────────────────────────────
    #
    # Python on Windows translates '\n' to '\r\n' on text stdout, and `$(...)`
    # strips trailing NEWLINES but not the carriage return in front of them. The
    # first native build read every component name as "zlib<CR>", matched none of
    # them against its own recipe list, and reported that it had no recipe for
    # any of the 21 components it builds. The same contamination would have put a
    # carriage return in the staging directory's name.
    #
    # This is a class, not an incident: it applies to every command substitution
    # that captures Python output in a shell that runs on the runner. A local
    # control can catch it, and only a local control can — the failure is
    # invisible on Linux.
    crlf_scanned = [HERE / "build-win-x64.sh", HERE / "record-toolchain.sh",
                    REPO_ROOT / ".github/workflows/w1-windows-ffmpeg-runtime.yml"]
    unguarded = []
    for path in crlf_scanned:
        if not path.is_file():
            continue
        text = path.read_text(errors="replace")
        for m in re.finditer(r"[$<]\(python3?\b", text):
            window = text[m.start(): m.start() + 400]
            if "tr -d" not in window:
                line = text[: m.start()].count("\n") + 1
                unguarded.append(f"{path.name}:{line}")
    c.assert_true(
        "every Python command substitution that runs on Windows strips CR",
        not unguarded,
        "unguarded at " + ", ".join(unguarded))

    # The other half of the same class. ci/ffmpeg/fetch-sources.sh reads a Python
    # table and this work may not edit it, so the only defence is the shim being on
    # PATH in the step that calls it. Without that, the last mirror of every
    # component carries a carriage return and curl rejects the URL — invisible
    # until a primary host fails, which is exactly when the mirror is needed.
    workflow = REPO_ROOT / ".github/workflows/w1-windows-ffmpeg-runtime.yml"
    shimmed = True
    detail = ""
    if workflow.is_file():
        text = workflow.read_text()
        for m in re.finditer(r"\./ci/ffmpeg/fetch-sources\.sh", text):
            line_start = text.rfind("\n", 0, m.start()) + 1
            if text[line_start:m.start()].lstrip().startswith("#"):
                continue  # the prose explaining the shim is not an invocation
            # Only the enclosing STEP counts, not a fixed window of characters:
            # each step is a fresh shell, so a PATH export in the step above does
            # not reach this one. A 600-character lookback accepted exactly that
            # and made this control inert.
            step_start = max(text.rfind("\n      - name:", 0, m.start()),
                             text.rfind("\n      - uses:", 0, m.start()))
            block = text[step_start if step_start > 0 else 0: m.start()]
            if "/c/tf-shims" not in block:
                shimmed = False
                detail = (f"fetch-sources.sh is called at line "
                          f"{text[:m.start()].count(chr(10)) + 1} without the "
                          f"python shim on PATH")
    c.assert_true("the Linux-owned fetcher runs with the LF python shim on PATH",
                  shimmed, detail)


    # ── 8b. A forbidden DLL, by either route into the image ────────────────
    #
    # verify-runtime.py refuses a DLL that is neither a declared system DLL nor
    # delivered beside the binary, and refuses the MSYS2/MinGW runtime and the
    # TLS and nonfree substrings outright. Nothing proved the gate was reached.
    #
    # Both routes are controlled, because they are different directories in the
    # image and a reader that handles one can miss the other entirely. A delay
    # import is exactly how a forbidden DLL arrives without ever appearing in
    # the import table — `all_dlls()` merges the two, and this is what shows it.
    d = fresh_pe("import-openssl", exe_imports={
        **DEFAULT_IMPORTS, "libssl-3-x64.dll": ["SSL_new"]})
    c.expect_refusal("a forbidden DLL reached by ORDINARY import",
                     [verify, "--delivered", str(d)],
                     "libssl")

    d = fresh_pe("delay-openssl", exe_delay_imports={
        "libcrypto-3-x64.dll": ["EVP_EncryptInit_ex"]})
    c.expect_refusal("a forbidden DLL reached by DELAY import",
                     [verify, "--delivered", str(d)],
                     "libcrypto")

    d = fresh_pe("delay-msys", exe_delay_imports={
        "msys-2.0.dll": ["cygwin_internal"]})
    c.expect_refusal("the MSYS2 runtime reached by DELAY import",
                     [verify, "--delivered", str(d)],
                     "msys-2.0.dll")

    d = fresh_pe("delay-undeclared", exe_delay_imports={
        "notarealsystem.dll": ["Nope"]})
    c.expect_refusal("an undeclared DLL reached by DELAY import",
                     [verify, "--delivered", str(d)],
                     "neither a declared system")

    # ── 9. A bare program name is not a program on Windows ─────────────────
    #
    # CPython on Windows spawns through CreateProcess with a NULL application
    # name, and that API searches the SYSTEM DIRECTORY BEFORE PATH. Windows
    # ships C:\Windows\System32\bash.exe — the WSL launcher — so
    # subprocess.run(["bash", ...]) reaches WSL and not the MSYS2 bash of the
    # surrounding shell. Measured on a hosted runner: it wrote "Windows
    # Subsystem for Linux has no installed distributions." to stdout in UTF-16LE
    # and exited 1, while `bash -c` in the same step exited 0. That cost twelve
    # dispatches, because the caller captured the output and reported only the
    # exit code.
    #
    # shutil.which() cannot see this: it searches PATH only, and answered
    # C:\msys64\usr\bin\bash.EXE for the same name in the same process. So the
    # rule is a source rule — no string literal may be argv[0] in a file that
    # runs on the runner — and only a source control can hold it, because a
    # behavioural test on Linux resolves the name correctly every time.
    windows_python = [HERE / "package.py", HERE / "verify-runtime.py", HERE / "pe.py"]
    bare = []
    for path in windows_python:
        if not path.is_file():
            continue
        text = path.read_text(errors="replace")
        for m in re.finditer(r"subprocess\.(?:run|Popen|call|check_output|check_call)\("
                             r"\s*\[\s*(['\"])([^'\"]+)\1", text):
            argv0 = m.group(2)
            if "/" in argv0 or "\\" in argv0:
                continue  # an absolute or explicit path is not a bare name
            line = text[: m.start()].count("\n") + 1
            bare.append(f"{path.name}:{line}: {argv0!r}")
    c.assert_true(
        "no external program is spawned by bare name from a file that runs on "
        "Windows",
        not bare,
        "; ".join(bare))


    # ── 10. A capability read as empty is a parser failure ─────────────────
    #
    # `ffmpeg -encoders` and `-decoders` print a legend, a rule of dashes, then
    # their rows. `-filters` prints its legend and goes straight into rows with
    # NO rule between them. One parser was written for all three, waiting for a
    # rule that -filters never prints, so it reported that the binary had no
    # filters at all — and the verifier then reported `scale` and `overlay`
    # absent from a working FFmpeg, alongside five others, on both hosts.
    #
    # Measured off-runner against a stock ffmpeg: -encoders 225 names,
    # -decoders 537, -filters 0.
    #
    # The control feeds a recorded -filters listing to the real parser through a
    # stub binary. A parser that waits for the rule of dashes returns nothing
    # here, which is what makes this load-bearing rather than a restatement.
    spec = importlib.util.spec_from_file_location("winx64_package", HERE / "package.py")
    package = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(package)

    fixture = HERE / "testdata/ffmpeg-filters.txt"
    stub = tmp / "stub-ffmpeg"
    stub.write_text(
        "#!/usr/bin/env python3\n"
        "import sys\n"
        f"sys.stdout.write(open({str(fixture)!r}, encoding='utf-8').read())\n",
        encoding="utf-8")
    stub.chmod(0o755)

    required = ["tonemapx", "zscale", "ass", "subtitles", "scale", "overlay", "alphasrc"]
    try:
        parsed = package._filters(stub)
    except SystemExit as exc:
        parsed, detail = [], f"the parser refused: {exc}"
    else:
        missing = [name for name in required if name not in parsed]
        detail = (f"parsed {len(parsed)} filter(s), missing "
                  + ", ".join(missing)) if missing else ""
    if not parsed:
        detail = detail or "the parser read zero filters from a listing that has them"
    c.assert_true(
        "every required filter is read back from a recorded -filters listing",
        bool(parsed) and all(name in parsed for name in required),
        detail)

    # The other half: an empty listing must be refused, not recorded as a
    # capability of nothing. Without this, the parser above could be replaced by
    # one that returns [] and the delivered capability.json would simply say the
    # runtime has no filters.
    empty_stub = tmp / "stub-empty"
    empty_stub.write_text("#!/usr/bin/env python3\n", encoding="utf-8")
    empty_stub.chmod(0o755)
    refused = False
    try:
        package._filters(empty_stub)
    except SystemExit:
        refused = True
    c.assert_true("an empty capability listing is refused, not recorded as empty",
                  refused, "the parser returned a capability set for no output")


def main(argv: list[str] | None = None) -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--verbose", action="store_true")
    args = ap.parse_args(argv)

    c = Controls(args.verbose)
    with tempfile.TemporaryDirectory(prefix="winx64-controls-") as tmpdir:
        run_controls(c, Path(tmpdir))

    print()
    if c.failed:
        print(f"WIN-X64 NEGATIVE CONTROLS: FAIL — {c.failed} of "
              f"{c.passed + c.failed} did not behave as required", file=sys.stderr)
        return 1
    print(f"WIN-X64 NEGATIVE CONTROLS: PASS — {c.passed} controls")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
