#!/usr/bin/env python3
"""Tests of the service script the win-x64 ZIP carries (tesserafin-server-service.ps1).

Every refusal that needs no Service Control Manager is driven through the real script. Each is
paired with a mutated copy that has the one check removed and must then do what the script refused.
`-Plan` prints the exact sc.exe arguments without running them, and those are compared to the
service contract in docs/distribution/W0-windows-server.md. The registration itself runs on a real
Windows in w3-windows-service-host.yml.

    python3 ci/windows/w2/service-script-controls.py
    python3 ci/windows/w2/service-script-controls.py --only M05
"""

import argparse
import hashlib
import io
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import tokenize
import zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO_ROOT = os.path.abspath(os.path.join(HERE, "..", "..", ".."))

# The one file W2-A5 adds to the production path.
SCRIPT = os.path.join(HERE, "tesserafin-server-service.ps1")

# The two files W2-A5 is authorised to change beside it, and the design record.
ASSEMBLER = os.path.join(HERE, "assemble-server-zip.ps1")

# The contract this slice implements, read rather than paraphrased.
W0_DOC = os.path.join(REPO_ROOT, "docs", "distribution", "W0-windows-server.md")

# ---------------------------------------------------------------------------
# The frozen relative path. W0 §6 requires the ZIP to CARRY the script; W2-A5
# freezes where. The top level of the package directory is not a preference: the
# script derives every path it gives the SCM from its own $PSScriptRoot, so any
# other depth would make the package root an arithmetic result rather than the
# directory the operator is standing in.
# ---------------------------------------------------------------------------
FROZEN_RELATIVE_PATH = "tesserafin-server-service.ps1"

# W0 §4, "The service contract". M07 asserts the document still says each of
# these, so that a drift in §4 fails here rather than being silently outvoted by
# this file.
SERVICE_NAME = "Tesserafin"
SERVICE_DISPLAY_NAME = "Tesserafin Server"
SERVICE_DESCRIPTION = "Tesserafin media server. Manage it at http://localhost:8096."
SERVICE_START_TYPE = "delayed-auto"
FAILURE_ACTIONS = "restart/60000/restart/60000//0"
# §4's `reset=` window: the time after which the Service Control Manager forgets
# earlier failures. Transcribed here for the same reason as the four above --
# W2-A5-R4 made it a literal in the script's argv, so M07 is what says the two
# still agree.
FAILURE_RESET_SECONDS = "86400"

VERBS = ("register", "start", "stop", "remove")


# The four state directories §6 requires to be "always given by argument".
STATE_PARAMETERS = ("-DataDir", "-ConfigDir", "-CacheDir", "-LogDir")


# Every control this suite is required to report. A control that is deleted,
# renamed or silently skipped stops appearing here, and `main` turns that into a
# RED rather than into a smaller green suite. Without this, removing an
# inconvenient control would IMPROVE the summary line.
ROSTER = {
    "M01": "four verbs, and a fifth is refused in the script's own words",
    "M02": "register requires all four state directories and defaults none",
    "M03": "a relative state directory is refused",
    "M04": "a state directory inside the package is refused",
    "M05": "the package is the script's own directory, and no location is baked in",
    "M06": "a script outside a complete package tree is refused",
    "M07": "the plan is W0 §4's service contract, and §4 still says so",
    "M08": "--service, the four directories, --webdir and --ffmpeg always; --nowebclient never",
    "M09": "--webdir and --ffmpeg point inside the package and nowhere else",
    "M10": "every SCM argument that can carry a space is quoted, and a quote is refused",
    "M11": "-Plan reaches no Service Control Manager and changes nothing",
    "M13": "no repair: register refuses a service that already exists",
    "M14": "no rollback: a failed register undoes nothing and says so",
    "M17": "remove refuses a running service and deletes no file",
    "M18": "without Windows or without administrator the verbs fail closed",
    "M20": "the packed archive carries the script at that path, with the checkout's bytes",
}


# ===========================================================================
# Reading a file for what it DOES
# ===========================================================================

def strip_commentary(path, text):
    """The executable part of a file, with comments and docstrings blanked out.

    An audit that cannot tell an invocation from a comment explaining why there
    is no invocation has two useless outcomes: it fires on the explanation, or
    it is loosened until it would miss the real thing. This file's whole subject
    is a script whose documentation says at length what it does not do, so the
    first outcome is not hypothetical here. Lines are blanked rather than
    removed, so a finding's line number still points at the real file.
    """
    suffix = os.path.splitext(path)[1].lower()
    if suffix == ".py":
        lines = text.splitlines()
        try:
            tokens = list(tokenize.generate_tokens(io.StringIO(text).readline))
        except (tokenize.TokenError, IndentationError):
            return text
        for token in tokens:
            triple = token.type == tokenize.STRING and \
                token.string.lstrip("rbuRBUf")[:3] in ('"' * 3, "'" * 3)
            if token.type == tokenize.COMMENT or triple:
                for number in range(token.start[0], token.end[0] + 1):
                    if 1 <= number <= len(lines):
                        lines[number - 1] = ""
        return "\n".join(lines)
    if suffix == ".ps1":
        lines = text.splitlines()
        inside = False
        for index, line in enumerate(lines):
            if not inside and "<#" in line:
                inside = True
            if inside:
                if "#>" in line:
                    inside = False
                lines[index] = ""
                continue
            lines[index] = re.sub(r"#.*$", "", line)
        return "\n".join(lines)
    if suffix in (".yml", ".yaml"):
        return "\n".join(re.sub(r"(^|\s)#.*$", r"\1", line) for line in text.splitlines())
    return text


def read_text(path):
    with open(path, "r", encoding="utf-8") as handle:
        return handle.read()


def executable_text(path, text=None):
    return strip_commentary(path, read_text(path) if text is None else text)


def sha256_file(path):
    digest = hashlib.sha256()
    with open(path, "rb") as handle:
        for block in iter(lambda: handle.read(1 << 20), b""):
            digest.update(block)
    return digest.hexdigest()


def scan_for(text, pattern):
    """Every (line number, line) a pattern matches in already-stripped text."""
    compiled = re.compile(pattern, re.IGNORECASE)
    return ["%d: %s" % (number, line.strip())
            for number, line in enumerate(text.splitlines(), 1)
            if compiled.search(line)]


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


POWERSHELL = None


def find_powershell():
    for candidate in ("pwsh", "pwsh.exe", "powershell.exe"):
        found = shutil.which(candidate)
        if found:
            return found
    return None


# ===========================================================================
# Driving the REAL script, and mutated copies of it
# ===========================================================================

class Package:
    """A synthetic extracted package with a copy of the script inside it.

    The script resolves the package from its own `$PSScriptRoot`, so a control
    that wants to ask it about a different package does not pass a path -- it
    puts the script somewhere else. That is also what makes "no baked install
    location" observable rather than asserted: the same bytes in two directories
    must plan two different binary paths.
    """

    def __init__(self, root, script_text=None, exe=True, web=True, ffmpeg=True):
        self.root = root
        os.makedirs(root, exist_ok=True)
        if exe:
            with open(os.path.join(root, "tesserafin.exe"), "wb") as handle:
                handle.write(b"MZ\x90\x00")
        if web:
            os.makedirs(os.path.join(root, "web"), exist_ok=True)
            with open(os.path.join(root, "web", "index.html"), "w", encoding="utf-8") as handle:
                handle.write('<script src="main.tesserafin.0123456789ab.bundle.js"></script>')
        if ffmpeg:
            os.makedirs(os.path.join(root, "ffmpeg", "bin"), exist_ok=True)
            with open(os.path.join(root, "ffmpeg", "bin", "ffmpeg.exe"), "wb") as handle:
                handle.write(b"MZ\x90\x00")
        self.script = os.path.join(root, FROZEN_RELATIVE_PATH)
        if script_text is None:
            shutil.copyfile(SCRIPT, self.script)
        else:
            with open(self.script, "w", encoding="utf-8", newline="\n") as handle:
                handle.write(script_text)

    def run(self, *arguments, timeout=180):
        command = [POWERSHELL, "-NoProfile", "-NonInteractive", "-File", self.script]
        command += [str(argument) for argument in arguments]
        completed = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                   text=True, timeout=timeout, cwd=self.root)
        return completed

    def plan(self, verb="register", state=None, extra=()):
        """Run `-Plan` and return (completed, parsed-or-None)."""
        arguments = [verb, "-Plan"]
        if state is None:
            state = self.default_state()
        for name, value in state.items():
            arguments += [name, value]
        arguments += list(extra)
        completed = self.run(*arguments)
        document = None
        if completed.returncode == 0:
            try:
                document = json.loads(completed.stdout)
            except ValueError:
                document = None
        return completed, document

    def default_state(self):
        # Deliberately OUTSIDE the package, and rooted: those are two of the
        # rules under test, and a helper that quietly satisfied them would make
        # M03 and M04 untestable.
        base = os.path.join(os.path.dirname(self.root.rstrip(os.sep)), "state")
        return {
            "-DataDir": os.path.join(base, "data"),
            "-ConfigDir": os.path.join(base, "config"),
            "-CacheDir": os.path.join(base, "cache"),
            "-LogDir": os.path.join(base, "log"),
        }


def mutate(text, replacements):
    """Defeat one check. Returns (text, applied) where `applied` counts each."""
    applied = []
    for old, new in replacements:
        count = text.count(old)
        applied.append(count)
        if count:
            text = text.replace(old, new)
    return text, applied


def refusal(completed, category):
    """The named refusal this script writes, on stderr, with a non-zero exit."""
    return completed.returncode != 0 and ("W2-A5 DENY [%s]" % category) in completed.stderr


def expect_refusal(report, name, completed, category, description):
    if refusal(completed, category):
        return True
    report.record(name, "RED", "%s was not refused with [%s]: exit %d, %s"
                  % (description, category, completed.returncode,
                     (completed.stderr or completed.stdout).strip()[:200]))
    return False


def observed(report, name, work, description, drive, mutation, mutant_ok):
    """One observed refusal, paired with a live INERT-proof.

    `drive(package)` runs the input under test. The real script must refuse it;
    a copy with `mutation` applied must then NOT refuse it in the same way, or
    the refusal is not load-bearing and this reports INERT rather than a
    smaller green suite.
    """
    real = Package(os.path.join(work, name, "real", "tesserafin-server_1.0.0_win-x64"))
    if not drive(real):
        return None
    text, applied = mutate(read_text(SCRIPT), mutation)
    if not all(applied):
        report.record(name, "INERT",
                      "the mutation no longer applies (%s); the rule it defeats has moved"
                      % ", ".join("%dx" % count for count in applied))
        return None
    mutant = Package(os.path.join(work, name, "mutant", "tesserafin-server_1.0.0_win-x64"),
                     script_text=text)
    if not mutant_ok(mutant):
        report.record(name, "INERT",
                      "the mutated copy refused the same input, so the check under test is not "
                      "the one that fired")
        return None
    report.record(name, "PASS", description)
    return True


# ===========================================================================
# The PowerShell AST, clause by clause
# ===========================================================================


def verb_clauses(text):
    """The body of each verb of the script's switch, by its indentation."""
    clauses = dict(re.findall(r"^ {8}'(\w+)' \{\n(.*?)^ {8}\}", text[text.index("switch ($action) {"):],
                              re.MULTILINE | re.DOTALL))
    if set(clauses) != set(VERBS):
        raise RuntimeError("the script's switch holds %s" % sorted(clauses))
    return clauses


def clause_code(clause_text):
    """A switch clause's executable text, with its comments blanked."""
    return strip_commentary("x.ps1", clause_text)


# ===========================================================================
# The controls
# ===========================================================================

def run_controls(work, report, only=None):
    def selected(name):
        return only is None or name in only

    code = executable_text(SCRIPT)
    assembler_code = executable_text(ASSEMBLER)
    tree = None
    if any(selected(name) for name in ("M12", "M13", "M14", "M17", "M18")):
        clauses = verb_clauses(read_text(SCRIPT))

    # --- M01: the verb surface ------------------------------------------------
    if selected("M01"):
        def drive(package):
            # Every real verb must be accepted as a verb; only the fifth is not.
            for verb in VERBS:
                completed, _ = package.plan(verb=verb)
                if completed.returncode != 0 and refusal(completed, "verb"):
                    report.record("M01", "RED", "'%s' is one of the four verbs and was refused"
                                  % verb)
                    return False
            completed, _ = package.plan(verb="install")
            if not expect_refusal(report, "M01", completed, "verb", "the verb 'install'"):
                return False
            if "is not one of the four verbs" not in completed.stderr:
                report.record("M01", "RED", "the refusal does not name the four verbs")
                return False
            return True

        def mutant_ok(package):
            completed, _ = package.plan(verb="install")
            return "is not one of the four verbs" not in completed.stderr

        observed(report, "M01", work,
                 "register, start, stop and remove are accepted; 'install' is refused in the "
                 "script's own words, next to the list, rather than as a parameter-binding error",
                 drive, [("if ($VERBS -notcontains $action) {", "if ($false) {")], mutant_ok)

    # --- M02: the four state directories are required -------------------------
    if selected("M02"):
        def drive(package):
            completed, _ = package.plan(state={})
            if not expect_refusal(report, "M02", completed, "state-directories",
                                  "register with no state directory at all"):
                return False
            for missing in STATE_PARAMETERS:
                state = package.default_state()
                del state[missing]
                completed, _ = package.plan(state=state)
                if not refusal(completed, "state-directories"):
                    report.record("M02", "RED", "register was accepted without %s" % missing)
                    return False
                if missing not in completed.stderr:
                    report.record("M02", "RED", "the refusal does not name %s" % missing)
                    return False
            # And the complete set is accepted, so the rule is not "always no".
            completed, document = package.plan()
            if completed.returncode != 0 or document is None:
                report.record("M02", "RED", "the four directories together were not accepted: %s"
                              % completed.stderr.strip()[:200])
                return False
            return True

        def mutant_ok(package):
            # Message-specific, not exit-specific: with the required-directories
            # check defeated the four values are empty strings, and an empty
            # string is refused a line later as a relative path. That is a
            # DIFFERENT rule firing, and an inert-proof that accepted it would
            # be reporting the wrong check as load-bearing.
            completed, _ = package.plan(state={})
            return "required" not in completed.stderr

        observed(report, "M02", work,
                 "each of -DataDir, -ConfigDir, -CacheDir and -LogDir is required by name and "
                 "none is defaulted; the archive supplies no location for state",
                 drive, [("if ($missing.Count -gt 0) {", "if ($false) {")], mutant_ok)

    # --- M03: a relative state directory --------------------------------------
    if selected("M03"):
        # The script runs with the package as its working directory, so a plain
        # relative path would ALSO resolve inside the package and be refused by
        # the containment rule instead. `../../` resolves outside it, which
        # leaves relativity as the only thing wrong with the input.
        relative = os.path.join("..", "..", "m03-state", "data")

        def drive(package):
            state = package.default_state()
            state["-DataDir"] = relative
            completed, _ = package.plan(state=state)
            if not expect_refusal(report, "M03", completed, "state-directories",
                                  "a relative -DataDir"):
                return False
            if "is relative" not in completed.stderr:
                report.record("M03", "RED", "the refusal does not say the path is relative")
                return False
            return True

        def mutant_ok(package):
            state = package.default_state()
            state["-DataDir"] = relative
            completed, _ = package.plan(state=state)
            return "is relative" not in completed.stderr

        observed(report, "M03", work,
                 "a relative state directory is refused: the SCM starts a service with a working "
                 "directory this script does not choose",
                 drive, [("if (-not [System.IO.Path]::IsPathRooted($value)) {", "if ($false) {")],
                 mutant_ok)

    # --- M04: state inside the package ----------------------------------------
    if selected("M04"):
        def drive(package):
            for leaf in ("data", os.path.join("web", "state")):
                state = package.default_state()
                state["-DataDir"] = os.path.join(package.root, leaf)
                completed, _ = package.plan(state=state)
                if not refusal(completed, "state-directories"):
                    report.record("M04", "RED", "a -DataDir at %s inside the package was accepted"
                                  % leaf)
                    return False
            # A sibling directory whose name merely STARTS with the package path
            # is not inside it, and must still be accepted.
            state = package.default_state()
            state["-DataDir"] = package.root.rstrip(os.sep) + "-state"
            completed, _ = package.plan(state=state)
            if completed.returncode != 0:
                report.record("M04", "RED",
                              "a sibling directory sharing the package's name prefix was refused, "
                              "so the rule is a string prefix rather than containment")
                return False
            return True

        def mutant_ok(package):
            state = package.default_state()
            state["-DataDir"] = os.path.join(package.root, "data")
            completed, _ = package.plan(state=state)
            return completed.returncode == 0

        observed(report, "M04", work,
                 "state inside the package directory is refused, at the top level and nested, "
                 "because the package is replaced wholesale on upgrade; a sibling that only "
                 "shares the name prefix is still accepted",
                 drive, [("if ($inside) {", "if ($false) {")], mutant_ok)

    # --- M05: the package is $PSScriptRoot, and nothing is baked in -----------
    if selected("M05"):
        shallow = Package(os.path.join(work, "M05", "a", "tesserafin-server_1.0.0_win-x64"))
        deep = Package(os.path.join(work, "M05", "b", "one", "two", "three",
                                    "tesserafin-server_1.0.0_win-x64"))
        findings = []
        documents = []
        for package in (shallow, deep):
            completed, document = package.plan()
            if document is None:
                findings.append("no plan from %s: %s" % (package.root,
                                                         completed.stderr.strip()[:160]))
                continue
            documents.append(document)
            if os.path.normcase(document["packageRoot"]) != os.path.normcase(package.root):
                findings.append("packageRoot %s is not the script's own directory"
                                % document["packageRoot"])
            if package.root not in document["binaryPath"]:
                findings.append("the binary path does not name %s" % package.root)
        if len(documents) == 2 and documents[0]["binaryPath"] == documents[1]["binaryPath"]:
            findings.append("two packages at different depths planned the same binary path")
        # And no absolute machine location anywhere in the executable text.
        planted = "$INSTALL_ROOT = 'C:\\Program Files\\Tesserafin\\Server'\n"
        location = r"([A-Za-z]:\\|%ProgramFiles%|%ProgramData%|\$env:ProgramFiles|\$env:ProgramData)"
        if not scan_for(planted, location):
            report.record("M05", "INERT", "the baked-location scanner does not detect a planted one")
        elif findings:
            report.record("M05", "RED", "; ".join(findings[:3]))
        else:
            hits = scan_for(code, location)
            if hits:
                report.record("M05", "RED", "the script names a machine location: %s" % hits[:3])
            else:
                report.record("M05", "PASS",
                              "the same bytes at two depths plan two binary paths, each rooted at "
                              "the script's own directory, and the executable text names no "
                              "install location at all")

    # --- M06: the package must be a package -----------------------------------
    if selected("M06"):
        def drive(package):
            for kwargs, what in (({"exe": False}, "tesserafin.exe"),
                                 ({"web": False}, "web/"),
                                 ({"ffmpeg": False}, "ffmpeg/bin/ffmpeg.exe")):
                partial = Package(os.path.join(work, "M06", what.replace("/", "-"),
                                               "tesserafin-server_1.0.0_win-x64"), **kwargs)
                completed, _ = partial.plan()
                if not refusal(completed, "package"):
                    report.record("M06", "RED", "a package missing %s was accepted" % what)
                    return False
            return True

        def mutant_ok(package):
            partial = Package(os.path.join(work, "M06", "mutant-partial",
                                           "tesserafin-server_1.0.0_win-x64"), exe=False,
                              script_text=read_text(package.script))
            completed, _ = partial.plan()
            return completed.returncode == 0

        observed(report, "M06", work,
                 "a directory missing tesserafin.exe, web/ or ffmpeg/bin/ffmpeg.exe is refused: a "
                 "loose copy of the script is not a package and cannot say where the server is",
                 drive,
                 [("if (-not [System.IO.File]::Exists($paths.serverExe)) {", "if ($false) {"),
                  ("if (-not [System.IO.Directory]::Exists($paths.webDir)) {", "if ($false) {"),
                  ("if (-not [System.IO.File]::Exists($paths.ffmpegExe)) {", "if ($false) {")],
                 mutant_ok)

    # --- M07: the plan IS W0 §4's service contract ----------------------------
    if selected("M07"):
        w0 = read_text(W0_DOC) if os.path.isfile(W0_DOC) else ""
        section = ""
        start = w0.find("### The service contract")
        if start >= 0:
            end = w0.find("\n## ", start)
            section = w0[start:end if end > 0 else len(w0)]
        findings = []
        if not section:
            findings.append("W0 §4's service-contract table could not be read")
        else:
            for expected, what in ((SERVICE_NAME, "the service name"),
                                   (SERVICE_DISPLAY_NAME, "the display name"),
                                   (SERVICE_DESCRIPTION, "the description"),
                                   ("Automatic (Delayed Start)", "the startup mode"),
                                   ("restart after 60 s on first and second failure",
                                    "the recovery policy")):
                if expected not in section:
                    findings.append("W0 §4 no longer states %s (%r)" % (what, expected))
        package = Package(os.path.join(work, "M07", "tesserafin-server_1.0.0_win-x64"))
        completed, document = package.plan()
        if document is None:
            findings.append("no plan: %s" % completed.stderr.strip()[:160])
        else:
            for key, expected in (("serviceName", SERVICE_NAME),
                                  ("displayName", SERVICE_DISPLAY_NAME),
                                  ("description", SERVICE_DESCRIPTION),
                                  ("startType", SERVICE_START_TYPE),
                                  ("failureActions", FAILURE_ACTIONS)):
                if document.get(key) != expected:
                    findings.append("the plan's %s is %r, §4 requires %r"
                                    % (key, document.get(key), expected))
            create = [invocation for invocation in document["scInvocations"]
                      if invocation["arguments"][0] == "create"]
            if len(create) != 1:
                findings.append("register plans %d sc.exe create calls" % len(create))
            else:
                arguments = create[0]["arguments"]
                for token, value in (("start=", SERVICE_START_TYPE),
                                     ("DisplayName=", SERVICE_DISPLAY_NAME)):
                    if token not in arguments or arguments[arguments.index(token) + 1] != value:
                        findings.append("sc.exe create does not pass %s %r" % (token, value))
            # W2-A5-R4 made every §4 token in the argv a literal inside
            # Get-ScInvocations, so the plan's own fields are no longer the same
            # objects the Service Control Manager is handed. That is what stops
            # a verb clause diverting the argv, and it is exactly why the two
            # have to be compared HERE, on the real bytes: nothing else in this
            # suite would notice the literals and the §4 constants drifting
            # apart. Every argument of the other two calls is asserted, not just
            # the ones `create` carries.
            for action, expected in (("description",
                                      ["description", SERVICE_NAME, SERVICE_DESCRIPTION]),
                                     ("failure",
                                      ["failure", SERVICE_NAME,
                                       "reset=", FAILURE_RESET_SECONDS,
                                       "actions=", FAILURE_ACTIONS])):
                planned = [invocation for invocation in document["scInvocations"]
                           if invocation["arguments"][0] == action]
                if len(planned) != 1:
                    findings.append("register plans %d sc.exe %s calls" % (len(planned), action))
                elif planned[0]["arguments"] != expected:
                    findings.append("sc.exe %s is %r, §4 requires %r"
                                    % (action, planned[0]["arguments"], expected))
            if [invocation["arguments"][0] for invocation in document["scInvocations"]] != \
                    ["create", "description", "failure"]:
                findings.append("register does not plan create, description and failure in order")
        if findings:
            report.record("M07", "RED", "; ".join(findings[:3]))
        else:
            report.record("M07", "PASS",
                          "the planned registration is §4's table -- name, display name, "
                          "description, delayed-auto and the 60 s/60 s/none recovery policy -- "
                          "and §4 itself still states each of them")

    # --- M08: the argument list §4 requires -----------------------------------
    if selected("M08"):
        package = Package(os.path.join(work, "M08", "tesserafin-server_1.0.0_win-x64"))
        state = package.default_state()
        completed, document = package.plan(state=state)
        findings = []
        if document is None:
            findings.append("no plan: %s" % completed.stderr.strip()[:160])
        else:
            arguments = document["serviceArguments"]
            if "--service" not in arguments:
                findings.append("--service is not passed")
            if "--nowebclient" in arguments:
                findings.append("--nowebclient is passed, and §4 says it is never used")
            for flag, expected in (("--datadir", state["-DataDir"]),
                                   ("--configdir", state["-ConfigDir"]),
                                   ("--cachedir", state["-CacheDir"]),
                                   ("--logdir", state["-LogDir"]),
                                   ("--webdir", document["webDirectory"]),
                                   ("--ffmpeg", document["ffmpegExecutable"])):
                if flag not in arguments:
                    findings.append("%s is not passed" % flag)
                elif arguments[arguments.index(flag) + 1] != expected:
                    findings.append("%s is not %r" % (flag, expected))
            if arguments.count("--webdir") != 1 or arguments.count("--ffmpeg") != 1:
                findings.append("--webdir or --ffmpeg is passed more than once")
        if findings:
            report.record("M08", "RED", "; ".join(findings[:3]))
        else:
            report.record("M08", "PASS",
                          "--service, the four operator directories, and --webdir and --ffmpeg "
                          "explicitly, exactly as §4 requires so the service can never fall back "
                          "to a PATH encoder or a stale web directory; --nowebclient never")

    # --- M09: --webdir and --ffmpeg are inside the package --------------------
    if selected("M09"):
        package = Package(os.path.join(work, "M09", "tesserafin-server_1.0.0_win-x64"))
        completed, document = package.plan()
        findings = []
        if document is None:
            findings.append("no plan: %s" % completed.stderr.strip()[:160])
        else:
            root = os.path.normcase(os.path.abspath(document["packageRoot"]))
            for key in ("serverExecutable", "webDirectory", "ffmpegExecutable"):
                value = os.path.normcase(os.path.abspath(document[key]))
                if not value.startswith(root + os.sep):
                    findings.append("%s (%s) is outside the package" % (key, document[key]))
            for key, relative in (("webDirectory", "web"),
                                  ("ffmpegExecutable", os.path.join("ffmpeg", "bin", "ffmpeg.exe"))):
                if os.path.normcase(os.path.abspath(document[key])) != \
                        os.path.normcase(os.path.join(root, relative)):
                    findings.append("%s is not the frozen relative path %r" % (key, relative))
        if findings:
            report.record("M09", "RED", "; ".join(findings[:3]))
        else:
            report.record("M09", "PASS",
                          "the server, the Web payload and the encoder are all named inside the "
                          "package, at the relative layout the frozen assembler stages; nothing "
                          "is borrowed from the machine")

    # --- M10: quoting ---------------------------------------------------------
    if selected("M10"):
        def drive(package):
            state = package.default_state()
            spaced = os.path.join(os.path.dirname(package.root.rstrip(os.sep)),
                                  "état — 状態 dir", "data")
            state["-DataDir"] = spaced
            completed, document = package.plan(state=state)
            if document is None:
                report.record("M10", "RED", "a state directory with spaces was refused: %s"
                              % completed.stderr.strip()[:200])
                return False
            binary = document["binaryPath"]
            if ('"' + spaced + '"') not in binary:
                report.record("M10", "RED", "the spaced state directory is not quoted in binPath")
                return False
            if ('"' + document["serverExecutable"] + '"') not in binary:
                report.record("M10", "RED", "the executable is not quoted in binPath")
                return False
            if '"--service"' in binary:
                report.record("M10", "RED", "a switch is quoted as if it were a path")
                return False
            state["-DataDir"] = os.path.join(os.path.dirname(package.root.rstrip(os.sep)),
                                             'quo"te', "data")
            completed, _ = package.plan(state=state)
            return expect_refusal(report, "M10", completed, "service-arguments",
                                  "a state directory containing a double quote")

        def mutant_ok(package):
            state = package.default_state()
            state["-DataDir"] = os.path.join(os.path.dirname(package.root.rstrip(os.sep)),
                                             'quo"te', "data")
            completed, _ = package.plan(state=state)
            return completed.returncode == 0

        observed(report, "M10", work,
                 "spaces, accented Latin, an em dash and CJK survive into binPath quoted, "
                 "switches are not quoted as if they were paths, and a path carrying a double "
                 "quote is refused rather than passed to a command line that cannot express it",
                 drive, [("if ($piece.Contains('\"')) {", "if ($false) {")], mutant_ok)

    # --- M11: -Plan reaches no SCM --------------------------------------------
    if selected("M11"):
        package = Package(os.path.join(work, "M11", "tesserafin-server_1.0.0_win-x64"))
        before = sorted(os.walk(package.root).__next__()[2])
        completed, document = package.plan()
        after = sorted(os.walk(package.root).__next__()[2])
        state_root = os.path.dirname(package.default_state()["-DataDir"])
        findings = []
        if document is None:
            findings.append("no plan: %s" % completed.stderr.strip()[:160])
        if before != after:
            findings.append("the plan wrote into the package: %s"
                            % sorted(set(after) - set(before)))
        if os.path.exists(state_root):
            findings.append("the plan created the state directories at %s" % state_root)
        # The early exit must come BEFORE the first SCM query, or a host with an
        # SCM would be touched by a document that claims to touch nothing.
        plan_exit = code.find("if ($Plan) {")
        first_query = code.find("$existing = Get-ServiceRecord")
        if plan_exit < 0 or first_query < 0:
            findings.append("the plan exit or the first SCM query could not be located")
        elif plan_exit > first_query:
            findings.append("the plan exit comes after the first sc.exe query")
        # Only the MAIN BODY, not the function definitions above it: defining
        # Get-ServiceRecord is not reaching the Service Control Manager, and a
        # scan that could not tell the two apart would have to be loosened until
        # it missed a real call.
        body_start = code.find("$action = $Verb.Trim()")
        if body_start < 0:
            findings.append("the main body could not be located")
        elif plan_exit > body_start and scan_for(code[body_start:plan_exit], r"\bsc\.exe\b"):
            findings.append("sc.exe is reached before the plan exit")
        if findings:
            report.record("M11", "RED", "; ".join(findings[:3]))
        else:
            report.record("M11", "PASS",
                          "-Plan resolved the whole registration and exited before the first "
                          "sc.exe query; the package is byte-for-byte unchanged and no state "
                          "directory was created")


    # --- M13: no repair -------------------------------------------------------
    if selected("M13"):
        register = clause_code(clauses.get("register", ""))
        findings = []
        guard = re.search(r"if \(\$null -ne \$existing\) \{\s*\n\s*Deny 'register'", register)
        if not guard:
            findings.append("register does not refuse an already-registered service first")
        else:
            create = register.find("Invoke-Sc")
            if create >= 0 and guard.start() > create:
                findings.append("the already-registered refusal comes after the first sc.exe call")
        if not re.search(r"already registered", clauses.get("register", "")):
            findings.append("the refusal does not say the service is already registered")
        for pattern, what in ((r"sc\.exe\s+config", "sc.exe config"),
                              (r"'config'", "an sc.exe config argument"),
                              (r"Set-Service", "Set-Service")):
            if scan_for(register, pattern):
                findings.append("register reconfigures an existing service with %s" % what)
        planted = "if ($null -ne $existing) { $null = Invoke-Sc -What 'x' -Arguments @('config') }"
        if not scan_for(planted, r"'config'"):
            report.record("M13", "INERT", "the reconfigure scanner does not detect a planted one")
        elif findings:
            report.record("M13", "RED", "; ".join(findings[:3]))
        else:
            report.record("M13", "PASS",
                          "register refuses an existing registration before it calls sc.exe at "
                          "all, and reconfigures nothing: rewriting a registration in place is "
                          "repair, and §6 gives this script none")

    # --- M14: no rollback -----------------------------------------------------
    if selected("M14"):
        register = clause_code(clauses.get("register", ""))
        findings = []
        for pattern, what in ((r"'delete'", "an sc.exe delete argument"),
                              (r"Remove-Service", "Remove-Service"),
                              (r"Remove-Item", "Remove-Item"),
                              (r"Directory\]::Delete", "a directory delete"),
                              (r"File\]::Delete", "a file delete")):
            if scan_for(register, pattern):
                findings.append("register undoes its own work with %s" % what)
        if "has no rollback" not in clauses.get("register", ""):
            findings.append("the partial-registration refusal does not say there is no rollback")
        if not re.search(r"WAS created", clauses.get("register", "")):
            findings.append("the partial-registration refusal does not say what exists")
        planted = "} catch { $null = Invoke-Sc -What 'x' -Arguments @('delete', $SERVICE_NAME) }"
        if not scan_for(planted, r"'delete'"):
            report.record("M14", "INERT", "the rollback scanner does not detect a planted one")
        elif findings:
            report.record("M14", "RED", "; ".join(findings[:3]))
        else:
            report.record("M14", "PASS",
                          "a register that fails after sc.exe create deletes nothing and names "
                          "what exists; §6 calls rollback a property of the format that no "
                          "script can add, and a half-performed one is worse than none")


    # --- M17: remove refuses a running service and deletes no file ------------
    if selected("M17"):
        remove = clause_code(clauses.get("remove", ""))
        raw = clauses.get("remove", "")
        findings = []
        if not re.search(r"if \(\$existing\.state -ne 'STOPPED'\) \{\s*\n(\s*#[^\n]*\n)*\s*Deny 'remove'",
                         raw):
            findings.append("remove does not refuse a service that is not STOPPED")
        else:
            guard = raw.find("-ne 'STOPPED'")
            delete = remove.find("Invoke-Sc")
            if delete >= 0 and guard > raw.find("Invoke-Sc"):
                findings.append("the running-service refusal comes after sc.exe delete")
        for pattern, what in ((r"Remove-Item", "Remove-Item"),
                              (r"Directory\]::Delete", "a directory delete"),
                              (r"File\]::Delete", "a file delete"),
                              (r"Directory\]::CreateDirectory", "a directory create")):
            if scan_for(remove, pattern):
                findings.append("remove touches the filesystem with %s" % what)
        planted = "if ($existing.state -ne 'STOPPED') { Remove-Item -Recurse $state.DataDir }"
        if not scan_for(planted, r"Remove-Item"):
            report.record("M17", "INERT", "the deletion scanner does not detect a planted one")
        elif findings:
            report.record("M17", "RED", "; ".join(findings[:3]))
        else:
            report.record("M17", "PASS",
                          "remove refuses a service that is not STOPPED -- §4's point that an "
                          "orphan holding the database is worse than a clean failure -- and "
                          "deletes the registration only: no file, and none of the operator's "
                          "state directories")

    # --- M18: fail closed without Windows and without administrator -----------
    if selected("M18"):
        def drive(package):
            for verb in VERBS:
                completed = package.run(verb, "-DataDir", "/w2a5/data", "-ConfigDir",
                                        "/w2a5/config", "-CacheDir", "/w2a5/cache",
                                        "-LogDir", "/w2a5/log")
                if not refusal(completed, "platform"):
                    report.record("M18", "RED",
                                  "'%s' was not refused on a host with no Service Control "
                                  "Manager: exit %d, %s"
                                  % (verb, completed.returncode,
                                     (completed.stderr or completed.stdout).strip()[:160]))
                    return False
            return True

        def mutant_ok(package):
            completed = package.run("register", "-DataDir", "/w2a5/data", "-ConfigDir",
                                    "/w2a5/config", "-CacheDir", "/w2a5/cache",
                                    "-LogDir", "/w2a5/log")
            return not refusal(completed, "platform")

        # The elevation gate cannot be reached on a host with no SCM, so it is
        # asserted structurally: it must be called for every verb, on the same
        # branch as the platform gate, and never on the -Plan branch.
        gate = re.search(r"if \(-not \$Plan\) \{\s*\n\s*Assert-Windows\s*\n\s*"
                         r"Assert-Administrator\s*\n\s*\}", code)
        if not gate:
            report.record("M18", "RED",
                          "the platform and privilege gates are not both run, in that order, on "
                          "the non-plan branch")
        elif len(re.findall(r"Assert-Administrator", code)) != 2:
            report.record("M18", "RED",
                          "Assert-Administrator is defined or called more than once, so which "
                          "paths are gated is not decidable here")
        elif "IsInRole" not in code:
            report.record("M18", "RED", "the privilege gate does not test an administrator role")
        else:
            observed(report, "M18", work,
                     "every verb refuses on a host with no Service Control Manager, naming the "
                     "platform, and the elevation check runs for every verb on that same branch "
                     "and never for -Plan; nothing is attempted before either",
                     drive, [("if (-not $Plan) {", "if ($false) {")], mutant_ok)


    # --- M20: the packed archive carries it, at that path ---------------------
    if selected("M20"):
        report_m20 = _pack_control(work, report)
        del report_m20


def _pack_control(work, report):
    """M20: the REAL packer, over a synthetic stage, and the ZIP is opened."""
    root = os.path.join(work, "M20")
    findings = []
    listings = {}
    for label, with_script in (("with", True), ("without", False)):
        stage = os.path.join(root, label, "stage")
        package_name = "tesserafin-server_1.0.0_win-x64"
        package_root = os.path.join(stage, package_name)
        Package(package_root, script_text=None if with_script else "")
        if not with_script:
            os.remove(os.path.join(package_root, FROZEN_RELATIVE_PATH))
        os.makedirs(os.path.join(package_root, "licenses"), exist_ok=True)
        with open(os.path.join(package_root, "licenses", "provenance.json"), "w",
                  encoding="utf-8") as handle:
            handle.write('{"schemaVersion": 1}\n')
        out = os.path.join(root, label, "out")
        os.makedirs(out, exist_ok=True)
        completed = subprocess.run(
            [POWERSHELL, "-NoProfile", "-NonInteractive", "-File", ASSEMBLER,
             "-StageRoot", stage, "-OutDir", out, "-SourceDateEpoch", "1756900000"],
            stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=600)
        if completed.returncode != 0:
            findings.append("the packer refused the %s-script stage: %s"
                            % (label, (completed.stderr or completed.stdout).strip()[:200]))
            continue
        archives = [name for name in sorted(os.listdir(out)) if name.endswith(".zip")]
        if len(archives) != 1:
            findings.append("the %s-script stage produced %d archives" % (label, len(archives)))
            continue
        with zipfile.ZipFile(os.path.join(out, archives[0])) as archive:
            listings[label] = archive.namelist()
            if with_script:
                member = "%s/%s" % (package_name, FROZEN_RELATIVE_PATH)
                if member not in listings[label]:
                    findings.append("the archive does not carry %s" % member)
                else:
                    if archive.read(member) != open(SCRIPT, "rb").read():
                        findings.append("the archived script is not the checkout's bytes")
                    tops = {name.split("/")[0] for name in listings[label]}
                    if tops != {package_name}:
                        findings.append("the archive has top-level entries %s" % sorted(tops))

    member = "%s/%s" % ("tesserafin-server_1.0.0_win-x64", FROZEN_RELATIVE_PATH)
    if "without" in listings and member in listings["without"]:
        report.record("M20", "INERT",
                      "the listing check reports the script even when it was never staged")
    elif findings:
        report.record("M20", "RED", "; ".join(findings[:3]))
    else:
        report.record("M20", "PASS",
                      "the frozen packer, driven over a synthetic stage, produced one top-level "
                      "directory carrying %s with the checkout's exact bytes; a stage without it "
                      "produced a listing without it" % member)


def _repository_fingerprint():
    fingerprint = {}
    paths = [SCRIPT, ASSEMBLER, os.path.abspath(__file__)]
    for path in paths:
        if os.path.isfile(path):
            fingerprint[os.path.relpath(path, REPO_ROOT)] = sha256_file(path)
    return fingerprint


def main(argv):
    global POWERSHELL
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--only", action="append", help="run only the named control(s)")
    args = parser.parse_args(argv)

    POWERSHELL = find_powershell()
    if not POWERSHELL:
        # Not a skip. Every observed refusal in this suite is driven through the
        # real script, so without an interpreter the suite proves nothing and
        # must say so rather than reporting a smaller green run.
        print("W2-A5 hostile controls")
        print("  SETUP RED   no PowerShell on PATH, so the real decision functions cannot be "
              "driven; install pwsh 7 or newer")
        return 1

    work = tempfile.mkdtemp(prefix="w2a5-controls-")
    try:
        before = _repository_fingerprint()
        print("W2-A5 hostile controls")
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
        print("W2-A5 controls: %d PASS, %d RED, %d INERT in %.1fs"
              % (totals["PASS"], totals["RED"], totals["INERT"], time.time() - started))
        return 0 if (totals["RED"] == 0 and totals["INERT"] == 0) else 1
    finally:
        shutil.rmtree(work, ignore_errors=True)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
