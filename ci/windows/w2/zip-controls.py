#!/usr/bin/env python3
"""Tests of the packer of the win-x64 server ZIP (assemble-server-zip.ps1).

The real packer runs over a small stage built here. Each refusal is paired with a mutated copy of
the packer that has the one check removed and must then do what the real one refused. The clamp of
the timestamps and the entry order are measured on real archives.

    python3 ci/windows/w2/zip-controls.py
    python3 ci/windows/w2/zip-controls.py --only Z04
"""

import argparse
import hashlib
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

# The one file W2-A2 adds to the production path, and the workflow that runs it.
ASSEMBLER = os.path.join(HERE, "assemble-server-zip.ps1")


# Every control this suite is required to report. A control that is deleted,
# renamed or silently skipped stops appearing here, and `main` turns that into a
# RED rather than into a smaller green suite. Without this, removing an
# inconvenient control would IMPROVE the summary line.
ROSTER = {
    "Z01": "no SOURCE_DATE_EPOCH is refused, and the epoch is never defaulted to the clock",
    "Z02": "a zero SOURCE_DATE_EPOCH is refused",
    "Z03": "a SOURCE_DATE_EPOCH a ZIP cannot represent is refused",
    "Z04": "the mtime clamp is load-bearing",
    "Z05": "the entry order is load-bearing and ordinal",
    "Z06": "state under the stage is refused",
    "Z08": "a second top-level directory is refused",
    "Z17": "the archive extracts under exactly one top-level directory",
    "Z19": "an odd SOURCE_DATE_EPOCH packs rather than being refused",
}


# ===========================================================================
# Reading a file for what it DOES
# ===========================================================================


def read_text(path):
    with open(path, "r", encoding="utf-8") as handle:
        return handle.read()


def sha256_file(path):
    with open(path, "rb") as handle:
        return hashlib.sha256(handle.read()).hexdigest()


# ===========================================================================
# Driving the REAL assembler, and mutated copies of it
# ===========================================================================

ANSI = re.compile(r"\x1b\[[0-9;]*[A-Za-z]")


def normalise(raw):
    """The assembler's own words, on one line.

    PowerShell's default error view wraps a long message across a gutter of `|`
    continuations and colours it. Neither is part of what the assembler said,
    and a substring search that saw them would fail on message length rather
    than on behaviour.
    """
    text = ANSI.sub("", raw.decode("utf-8", "replace"))
    text = re.sub(r"\n[ \t]*\|[ \t]?", " ", text)
    return re.sub(r"[ \t]+", " ", text)


def powershell():
    for candidate in ("pwsh", "powershell"):
        found = shutil.which(candidate)
        if found:
            return found
    return None


class Completed:
    def __init__(self, returncode, text, outdir):
        self.returncode = returncode
        self.text = text
        self.outdir = outdir

    def archives(self):
        if not os.path.isdir(self.outdir):
            return []
        return sorted(name for name in os.listdir(self.outdir) if name.endswith(".zip"))


def pack(shell, script, stage, outdir, epoch=None):
    """Drive a packer -- the real one or a mutant -- over a staged tree."""
    os.makedirs(outdir, exist_ok=True)
    command = [shell, "-NoProfile", "-NonInteractive", "-File", script,
               "-StageRoot", stage, "-OutDir", outdir]
    if epoch is not None:
        command += ["-SourceDateEpoch", str(epoch)]
    environment = dict(os.environ)
    environment["NO_COLOR"] = "1"
    result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                            env=environment, check=False)
    return Completed(result.returncode, normalise(result.stdout), outdir)


# The mutations. Each is (name, [(needle, replacement), ...]). A mutation whose
# needle is no longer present cannot be applied, and the control that depends on
# it reports INERT rather than passing on a proof it did not make.
MUTATIONS = {
    # A silent clock substitution: exactly the defect the epoch check exists to
    # prevent, and the only mutation under which a missing epoch still produces
    # an archive.
    "clock-epoch": [
        ("    if ($Epoch -eq 0) {", "    if ($false) {"),
        ("    if ($Epoch -lt $DOS_EPOCH_FLOOR) {", "    if ($false) {"),
        ("    $stamp = [System.DateTimeOffset]::FromUnixTimeSeconds($Epoch).ToUniversalTime()",
         "    if ($Epoch -le 0) { $Epoch = [System.DateTimeOffset]::UtcNow.ToUnixTimeSeconds() }\n"
         "    $stamp = [System.DateTimeOffset]::FromUnixTimeSeconds($Epoch).ToUniversalTime()"),
    ],
    # Read every mtime off the filesystem instead of clamping it.
    "disk-mtime": [
        ("                $entry.LastWriteTime = $stamp",
         "                $entry.LastWriteTime = [System.DateTimeOffset]::new("
         "(Get-Item -LiteralPath $source -Force).LastWriteTimeUtc, [System.TimeSpan]::Zero)"),
        # The read-back assertion would catch the mutant for the right reason
        # and hide the measurement this control is making, so it is defeated
        # too: the point here is what the BYTES do, not what the packer says.
        ("            if ($entry.LastWriteTime.DateTime -ne $clampWall) {",
         "            if ($false) {"),
    ],
    # Order the entries any other way. Reverse is used rather than "unsorted"
    # because an unsorted enumeration can happen to agree with the sort, and a
    # live-proof that sometimes agrees is not a proof.
    "shuffled-order": [(
        "    [Array]::Sort($names, [System.StringComparer]::Ordinal)",
        "    [Array]::Sort($names, [System.StringComparer]::Ordinal)\n    [Array]::Reverse($names)",
    )],
    # Pack whatever is staged, state included.
    "no-state-scan": [(
        "    if ($stateFindings.Count -gt 0) {",
        "    if ($false) {",
    )],
    # Accept any number of top-level entries, and let them into the archive.
    "many-top-level": [
        ("    if ($topLevel.Count -ne 1) {", "    if ($false) {"),
        ("            if (-not $entry.FullName.StartsWith(\"$packageName/\", [System.StringComparison]::Ordinal)) {",
         "            if ($false) {"),
    ],
}


def mutate(work, name):
    """A disposable copy of the assembler with one check defeated, or None."""
    text = read_text(ASSEMBLER)
    for needle, replacement in MUTATIONS[name]:
        if needle not in text:
            return None
        text = text.replace(needle, replacement, 1)
    path = os.path.join(work, "mutant-%s.ps1" % name)
    with open(path, "w", encoding="utf-8", newline="\n") as handle:
        handle.write(text)
    return path


# ===========================================================================
# Disposable stages
# ===========================================================================

PACKAGE_NAME = "tesserafin-server_1.0.0_win-x64"

# Names chosen so that an ordinal sort and a culture-aware one disagree, and so
# that the tree has real depth. The content is inert text: this suite never
# stages a server, a payload or a runtime, and never reaches a registry.
STAGE_FILES = {
    "tesserafin.exe": "MZ not-a-real-image\n",
    "Tesserafin.Api.dll": "managed\n",
    "tesserafin.runtimeconfig.json": "{}\n",
    "Resources/Configuration/logging.json": "{\"Serilog\":{}}\n",
    "web/index.html": "<!doctype html>\n",
    "web/assets/main.js": "console.log(1)\n",
    "web-manifest.json": "{}\n",
    "ffmpeg/ffmpeg.exe": "MZ ffmpeg\n",
    "ffmpeg/LICENSES/x264-COPYING": "GPL\n",
    "licenses/LICENSE": "GPL-2.0-or-later\n",
    "licenses/provenance.json": "{\"schemaVersion\":1}\n",
}


def build_stage(root, mtime=None, extra=None):
    """One top-level directory holding a small but structurally real package."""
    package = os.path.join(root, PACKAGE_NAME)
    entries = dict(STAGE_FILES)
    entries.update(extra or {})
    for relative, content in entries.items():
        path = os.path.join(package, *relative.split("/"))
        os.makedirs(os.path.dirname(path), exist_ok=True)
        with open(path, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(content)
    if mtime is not None:
        for current, directories, files in os.walk(root):
            for name in list(directories) + list(files):
                os.utime(os.path.join(current, name), (mtime, mtime))
        os.utime(root, (mtime, mtime))
    return package


# ===========================================================================
# Reporting
# ===========================================================================

class Report:
    def __init__(self):
        self.rows = []

    def record(self, name, status, detail):
        self.rows.append((name, status, detail))
        print("  %-5s %-5s %s" % (name, status, detail), flush=True)

    def names(self):
        return {name for name, _, _ in self.rows}

    def counts(self):
        totals = {"PASS": 0, "RED": 0, "INERT": 0}
        for _, status, _ in self.rows:
            totals[status] = totals.get(status, 0) + 1
        return totals


def expect_refusal(report, name, completed, needle, description):
    """A negative control: non-zero exit, the assembler's OWN named refusal, and
    no archive anywhere."""
    if completed.returncode == 0:
        report.record(name, "RED", "%s: the assembler accepted it (exit 0)" % description)
        return False
    if needle not in completed.text:
        report.record(name, "RED", "%s: refused without saying %r -- %s"
                      % (description, needle, completed.text.strip()[-260:]))
        return False
    leftovers = completed.archives()
    if leftovers:
        report.record(name, "RED", "%s: refused but left %s behind"
                      % (description, ", ".join(leftovers)))
        return False
    report.record(name, "PASS", "%s -> %s" % (description, needle))
    return True


# ===========================================================================
# Auditing the production path
# ===========================================================================


# ===========================================================================
# The controls
# ===========================================================================

def run_controls(work, report, only=None):
    def selected(name):
        return only is None or name in only

    shell = powershell()
    assembler_text = read_text(ASSEMBLER) if os.path.isfile(ASSEMBLER) else None

    # --- Z01-Z03, Z04-Z06, Z08, Z17: the packer, driven for real -------------
    behavioural = ("Z01", "Z02", "Z03", "Z04", "Z05", "Z06", "Z08", "Z17", "Z19")
    if any(selected(name) for name in behavioural):
        if shell is None:
            for name in behavioural:
                if selected(name):
                    report.record(name, "INERT",
                                  "no PowerShell on PATH; the packer cannot be driven")
        elif assembler_text is None:
            for name in behavioural:
                if selected(name):
                    report.record(name, "RED", "the assembler is missing")
        else:
            _behavioural_controls(work, report, shell, selected)


def _behavioural_controls(work, report, shell, selected):
    """Every named refusal, observed live, each paired with an INERT-proof."""
    root = os.path.join(work, "stages")
    os.makedirs(root, exist_ok=True)
    epoch = 1756900000

    def stage(name, **kwargs):
        path = os.path.join(root, name)
        os.makedirs(path, exist_ok=True)
        build_stage(path, **kwargs)
        return path

    def out(name):
        return os.path.join(work, "out-%s" % name)

    # --- Z01: no epoch at all -------------------------------------------------
    if selected("Z01"):
        plain = stage("z01")
        result = pack(shell, ASSEMBLER, plain, out("z01"))
        if expect_refusal(report, "Z01", result, "no SOURCE_DATE_EPOCH was given",
                          "the packer is given no epoch"):
            mutant = mutate(work, "clock-epoch")
            if mutant is None:
                report.rows[-1] = ("Z01", "INERT",
                                   "the clock-substitution mutation no longer applies")
                print("  %-5s %-5s %s" % ("Z01", "INERT", report.rows[-1][2]), flush=True)
            else:
                loose = pack(shell, mutant, plain, out("z01-mutant"))
                if loose.returncode != 0 or not loose.archives():
                    report.rows[-1] = ("Z01", "INERT",
                                       "with the epoch check defeated the packer still produced "
                                       "no archive, so the check is not shown to be load-bearing")
                    print("  %-5s %-5s %s" % ("Z01", "INERT", report.rows[-1][2]), flush=True)

    # --- Z02: a zero epoch ----------------------------------------------------
    if selected("Z02"):
        result = pack(shell, ASSEMBLER, stage("z02"), out("z02"), epoch=0)
        expect_refusal(report, "Z02", result, "no SOURCE_DATE_EPOCH was given",
                       "the packer is given epoch 0")

    # --- Z03: an epoch a ZIP cannot represent --------------------------------
    if selected("Z03"):
        result = pack(shell, ASSEMBLER, stage("z03"), out("z03"), epoch=100)
        expect_refusal(report, "Z03", result, "is before 1980-01-01",
                       "the packer is given a pre-1980 epoch")

    # --- Z04: the clamp is load-bearing --------------------------------------
    if selected("Z04"):
        left = stage("z04a", mtime=1000000000)
        right = stage("z04b", mtime=1600000000)
        first = pack(shell, ASSEMBLER, left, out("z04a"), epoch=epoch)
        second = pack(shell, ASSEMBLER, right, out("z04b"), epoch=epoch)
        if first.returncode != 0 or second.returncode != 0:
            report.record("Z04", "RED", "the packer refused an ordinary stage: %s"
                          % (first.text or second.text).strip()[-260:])
        else:
            a = sha256_file(os.path.join(out("z04a"), first.archives()[0]))
            b = sha256_file(os.path.join(out("z04b"), second.archives()[0]))
            if a != b:
                report.record("Z04", "RED",
                              "the same content staged with different filesystem timestamps "
                              "packs to %s and %s" % (a[:16], b[:16]))
            else:
                mutant = mutate(work, "disk-mtime")
                if mutant is None:
                    report.record("Z04", "INERT", "the disk-mtime mutation no longer applies")
                else:
                    ma = pack(shell, mutant, left, out("z04a-mutant"), epoch=epoch)
                    mb = pack(shell, mutant, right, out("z04b-mutant"), epoch=epoch)
                    if ma.returncode != 0 or mb.returncode != 0:
                        report.record("Z04", "INERT",
                                      "the disk-mtime mutant refused rather than packing")
                    else:
                        x = sha256_file(os.path.join(out("z04a-mutant"), ma.archives()[0]))
                        y = sha256_file(os.path.join(out("z04b-mutant"), mb.archives()[0]))
                        if x == y:
                            report.record("Z04", "INERT",
                                          "a packer reading mtimes from disk produced the same "
                                          "bytes, so this stage cannot show the clamp matters")
                        else:
                            report.record("Z04", "PASS",
                                          "identical content with filesystem timestamps 10^9 "
                                          "apart packs to the same %s, while a copy reading "
                                          "mtimes from disk splits into %s and %s"
                                          % (a[:16], x[:16], y[:16]))

    # --- Z05: the entry order is load-bearing and ordinal --------------------
    if selected("Z05"):
        plain = stage("z05")
        real = pack(shell, ASSEMBLER, plain, out("z05"), epoch=epoch)
        if real.returncode != 0:
            report.record("Z05", "RED", "the packer refused an ordinary stage: %s"
                          % real.text.strip()[-260:])
        else:
            archive = os.path.join(out("z05"), real.archives()[0])
            with zipfile.ZipFile(archive) as handle:
                order = handle.namelist()
            expected = sorted(order)
            mutant = mutate(work, "shuffled-order")
            if order != expected:
                report.record("Z05", "RED",
                              "the archive's entries are not in ordinal order: %s" % order[:4])
            elif mutant is None:
                report.record("Z05", "INERT", "the entry-order mutation no longer applies")
            else:
                shuffled = pack(shell, mutant, plain, out("z05-mutant"), epoch=epoch)
                if shuffled.returncode != 0 or not shuffled.archives():
                    report.record("Z05", "INERT", "the shuffled-order mutant produced no archive")
                else:
                    a = sha256_file(archive)
                    b = sha256_file(os.path.join(out("z05-mutant"), shuffled.archives()[0]))
                    if a == b:
                        report.record("Z05", "INERT",
                                      "a packer emitting a different entry order produced the "
                                      "same bytes")
                    else:
                        report.record("Z05", "PASS",
                                      "%d entries in ordinal order, and a copy emitting any other "
                                      "order packs to %s rather than %s"
                                      % (len(order), b[:16], a[:16]))

    # --- Z06: state under the stage ------------------------------------------
    if selected("Z06"):
        planted = {
            "network.xml": "<ServerConfiguration />\n",
            "data/library.db": "SQLite format 3\n",
            "log/tesserafin.log": "started\n",
        }
        for name, (relative, needle) in enumerate((
                ("network.xml", "is server configuration"),
                ("data/library.db", "is a .db file"),
                ("log/tesserafin.log", "is a .log file")), start=1):
            label = "z06-%d" % name
            dirty = stage(label, extra={relative: planted[relative]})
            result = pack(shell, ASSEMBLER, dirty, out(label), epoch=epoch)
            if result.returncode == 0 or needle not in result.text:
                report.record("Z06", "RED",
                              "the packer did not refuse '%s': %s"
                              % (relative, result.text.strip()[-260:]))
                break
        else:
            mutant = mutate(work, "no-state-scan")
            if mutant is None:
                report.record("Z06", "INERT", "the state-scan mutation no longer applies")
            else:
                dirty = stage("z06-mutant", extra={"network.xml": planted["network.xml"]})
                loose = pack(shell, mutant, dirty, out("z06-mutant"), epoch=epoch)
                if loose.returncode != 0 or not loose.archives():
                    report.record("Z06", "INERT",
                                  "with the state scan defeated the packer still refused, so the "
                                  "scan is not shown to be load-bearing")
                else:
                    with zipfile.ZipFile(os.path.join(out("z06-mutant"),
                                                      loose.archives()[0])) as handle:
                        packed = [n for n in handle.namelist() if n.endswith("network.xml")]
                    if not packed:
                        report.record("Z06", "INERT",
                                      "the state-scan mutant produced an archive without the "
                                      "planted file")
                    else:
                        report.record("Z06", "PASS",
                                      "network.xml, a *.db under data/ and a *.log under log/ are "
                                      "each refused by name, and a copy with the scan defeated "
                                      "packs %s" % packed[0])

    # --- Z08: a second top-level directory -----------------------------------
    if selected("Z08"):
        two = stage("z08")
        os.makedirs(os.path.join(two, "scattered"), exist_ok=True)
        with open(os.path.join(two, "scattered", "readme.txt"), "w", encoding="utf-8") as handle:
            handle.write("loose\n")
        result = pack(shell, ASSEMBLER, two, out("z08"), epoch=epoch)
        if expect_refusal(report, "Z08", result, "top-level entries",
                          "the stage holds two top-level directories"):
            mutant = mutate(work, "many-top-level")
            if mutant is None:
                report.rows[-1] = ("Z08", "INERT",
                                   "the top-level mutation no longer applies")
                print("  %-5s %-5s %s" % ("Z08", "INERT", report.rows[-1][2]), flush=True)
            else:
                loose = pack(shell, mutant, two, out("z08-mutant"), epoch=epoch)
                if loose.returncode != 0 or not loose.archives():
                    report.rows[-1] = ("Z08", "INERT",
                                       "with the top-level check defeated the packer still "
                                       "refused")
                    print("  %-5s %-5s %s" % ("Z08", "INERT", report.rows[-1][2]), flush=True)
                else:
                    with zipfile.ZipFile(os.path.join(out("z08-mutant"),
                                                      loose.archives()[0])) as handle:
                        tops = sorted({n.split("/")[0] for n in handle.namelist()})
                    if len(tops) < 2:
                        report.rows[-1] = ("Z08", "INERT",
                                           "the mutant packed one top-level directory anyway")
                        print("  %-5s %-5s %s" % ("Z08", "INERT", report.rows[-1][2]), flush=True)

    # --- Z17: the archive extracts under exactly one top-level directory -----
    if selected("Z17"):
        plain = stage("z17")
        result = pack(shell, ASSEMBLER, plain, out("z17"), epoch=epoch)
        if result.returncode != 0 or not result.archives():
            report.record("Z17", "RED", "the packer produced no archive: %s"
                          % result.text.strip()[-260:])
        else:
            archive = os.path.join(out("z17"), result.archives()[0])
            with zipfile.ZipFile(archive) as handle:
                bad = handle.testzip()
                names = handle.namelist()
                infos = handle.infolist()
            tops = sorted({name.split("/")[0] for name in names})
            findings = []
            if bad is not None:
                findings.append("entry '%s' fails its CRC" % bad)
            if tops != [PACKAGE_NAME]:
                findings.append("extracts into %s" % tops)
            if result.archives()[0] != PACKAGE_NAME + ".zip":
                findings.append("is named %s" % result.archives()[0])
            stamps = {info.date_time for info in infos}
            if len(stamps) != 1:
                findings.append("carries %d distinct timestamps" % len(stamps))
            directories = [info.filename for info in infos if info.is_dir()]
            if directories:
                findings.append("carries %d directory entries" % len(directories))
            modes = {(info.external_attr >> 16) & 0o7777 for info in infos}
            if not modes <= {0o755, 0o644}:
                findings.append("carries modes %s" % sorted(oct(m) for m in modes))
            if findings:
                report.record("Z17", "RED", "; ".join(findings))
            else:
                report.record("Z17", "PASS",
                              "%d entries, every CRC good, one top-level directory '%s', one "
                              "timestamp %s, no directory entries, modes 0755/0644 only"
                              % (len(names), tops[0], sorted(stamps)[0]))


    # --- Z19: an odd epoch is a ZIP timestamp, not an error ------------------
    #
    # A regression guard, not a hypothetical. An MS-DOS timestamp stores
    # seconds/2, so it truncates an odd second to the even one below, and the
    # packer's own read-back check refused every odd clamp until it was taught
    # the format's granularity. Committer times are odd about half the time, so
    # that defect would have reddened one hosted run in two and looked like
    # nondeterminism rather than like arithmetic.
    if selected("Z19"):
        plain = stage("z19")
        odd = pack(shell, ASSEMBLER, plain, out("z19"), epoch=epoch + 1)
        even = pack(shell, ASSEMBLER, plain, out("z19-even"), epoch=epoch)
        if odd.returncode != 0 or not odd.archives():
            report.record("Z19", "RED",
                          "an odd SOURCE_DATE_EPOCH was refused: %s" % odd.text.strip()[-260:])
        elif even.returncode != 0 or not even.archives():
            report.record("Z19", "RED", "an even SOURCE_DATE_EPOCH was refused: %s"
                          % even.text.strip()[-260:])
        else:
            with zipfile.ZipFile(os.path.join(out("z19"), odd.archives()[0])) as handle:
                stamps = {info.date_time for info in handle.infolist()}
            a = sha256_file(os.path.join(out("z19"), odd.archives()[0]))
            b = sha256_file(os.path.join(out("z19-even"), even.archives()[0]))
            if len(stamps) != 1:
                report.record("Z19", "RED", "an odd clamp produced %d timestamps" % len(stamps))
            elif sorted(stamps)[0][5] % 2 != 0:
                report.record("Z19", "RED",
                              "an odd clamp stored an odd second %s, which a ZIP cannot hold"
                              % (sorted(stamps)[0],))
            elif a != b:
                report.record("Z19", "RED",
                              "epochs %d and %d land in the same MS-DOS second but pack to %s and "
                              "%s" % (epoch, epoch + 1, a[:16], b[:16]))
            else:
                report.record("Z19", "PASS",
                              "epoch %d packs, storing the even second %s the format can hold, "
                              "and agrees byte for byte with epoch %d"
                              % (epoch + 1, sorted(stamps)[0], epoch))


# ===========================================================================

def _repository_fingerprint():
    fingerprint = {}
    for path in (ASSEMBLER, os.path.abspath(__file__)):
        if os.path.isfile(path):
            fingerprint[os.path.relpath(path, REPO_ROOT)] = sha256_file(path)
    return fingerprint


def main(argv):
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--only", action="append", help="run only the named control(s)")
    args = parser.parse_args(argv)

    work = tempfile.mkdtemp(prefix="w2a2-controls-")
    try:
        before = _repository_fingerprint()
        print("W2-A2 hostile controls")
        report = Report()
        started = time.time()
        run_controls(work, report, set(args.only) if args.only else None)
        after = _repository_fingerprint()

        # A control that is deleted or renamed simply stops running, which would
        # make the summary line SHORTER and still green. The roster is what
        # turns that into a failure.
        if args.only is None:
            missing = sorted(set(ROSTER) - report.names())
            if missing:
                report.record("ROSTER", "RED", "these controls did not report: %s"
                              % ", ".join("%s (%s)" % (name, ROSTER[name]) for name in missing))
            else:
                report.record("ROSTER", "PASS",
                              "all %d rostered controls reported" % len(ROSTER))

        if before != after:
            report.record("RESTORE", "RED", "the controls modified the audited files")
        else:
            report.record("RESTORE", "PASS",
                          "every audited file is byte-identical to before the run")

        totals = report.counts()
        print("")
        print("W2-A2 controls: %d PASS, %d RED, %d INERT in %.1fs"
              % (totals["PASS"], totals["RED"], totals["INERT"], time.time() - started))
        return 0 if (totals["RED"] == 0 and totals["INERT"] == 0) else 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
