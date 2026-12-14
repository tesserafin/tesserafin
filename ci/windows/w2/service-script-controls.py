#!/usr/bin/env python3
"""Hostile controls for W2's first-party ZIP service script (W2-A5, #256).

W2-A5's claim is one sentence, and it is W0 §6's last bullet:

    the ZIP carries a first-party PowerShell script that registers, starts,
    stops and removes the Windows service for operators who prefer the ZIP, and
    that script is a convenience over the §4 service contract -- NOT a second
    installer, with no repair, no rollback and no Add/Remove Programs entry.

Half of that sentence is about what the script DOES and half is about what it
must never become. The two halves need different evidence, and the ruling
already fixes what evidence is available: registering a service needs an
administrator and a Service Control Manager, and this slice is explicitly not
authorised to start one on a runner. So:

  * OBSERVED REFUSALS, PLANT FIRST. Every refusal that can be reached without
    an SCM is driven through the REAL script -- the platform gate, the verb
    surface, the four state directories, the package layout, the quoting rule --
    and each is paired with a live INERT-proof: the same input is handed to a
    MUTATED COPY with that one check defeated, and the mutant is required to do
    the thing the real script refused. A refusal that cannot be shown to be
    load-bearing is a comment.

  * THE REAL ARGUMENT CONSTRUCTION, DRY. The script's `-Plan` parameter set
    resolves every path and builds the exact argv it would hand `sc.exe`,
    without contacting the SCM. §4's service contract is then asserted against
    that argv and against `docs/distribution/W0-windows-server.md` §4 itself,
    rather than against a transcription of it kept here.

  * A STRUCTURAL AUDIT OF THE VERB BODIES. "No rollback" and "`remove` deletes
    no file" cannot be observed on a host with no SCM: a test can only fail to
    watch a service being deleted, which is indistinguishable from the deletion
    existing and being unreachable. Those are asserted over the PowerShell AST
    -- clause by clause, over executable text only -- so that a comment
    explaining why there is no rollback cannot be mistaken for one.

  * A REAL PACK. The frozen packer's own pack-only parameter set is driven over
    a synthetic stage, and the produced ZIP is opened and read: the script must
    be a member at the frozen relative path, with the checkout's bytes.

  * RAW-BYTE PINS over every accepted W2 file this slice may not change.

Nothing here reaches a registry, publishes a server, assembles a real archive,
registers a service or modifies the repository. The RESTORE row asserts the last
of those rather than assuming it.

    python3 ci/windows/w2/service-script-controls.py
    python3 ci/windows/w2/service-script-controls.py --only M07
"""

import argparse
import hashlib
import importlib.util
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
A1_CONTROLS = os.path.join(HERE, "ffmpeg-consume-controls.py")
DOC = os.path.join(REPO_ROOT, "docs", "distribution", "W2-A5-service-script.md")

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

# The script names its service through this variable, so M12 can require
# `Get-ServiceRecord`'s sc.exe call to still be the read-only query over it and
# nothing else.
SERVICE_NAME_VARIABLE = "$SERVICE_NAME"

# The four state directories §6 requires to be "always given by argument".
STATE_PARAMETERS = ("-DataDir", "-ConfigDir", "-CacheDir", "-LogDir")

# Raw-byte pins over every previously accepted W2 file this slice may NOT
# change. `.gitattributes` normalises this repository to LF, so a Windows
# checkout delivers the same bytes a Linux one does and these are safe to assert
# literally. The four files W2-A5 is authorised to touch -- the new script, the
# assembler, A1's controls and A3's/A4's pin files -- are deliberately absent:
# a pin over a file this slice edits could only ever be a pin over its own work.
FROZEN_PINS = {
    "ci/windows/w2/consume-web-payload.ps1":
        "a23c302b144558fabdc8409906df14165d39d9700492df37cff0215694596400",
    "ci/windows/w2/relocate-and-start.ps1":
        "637095a09ae2e845f5359bbe57e960727cb30bf7d198efc731ba07463cae6b94",
    "ci/windows/w2/pkg-tree-digest.py":
        "0c70114c69e85d06bc3d95249cc1a86f917eb2b8deb44718cc05ad6f3afa70b4",
    "ci/windows/w2/zip-controls.py":
        "d81d547eafb49104416a72dc24e8c1d2fdca2a826691fc4b60454414769f269f",
    "ci/windows/w2/web-payload-controls.py":
        "6ccc80158e1194a5ede42b6925f7305c31b6c1a0ddc00e3e3a47d2d819fd2f17",
    "ci/windows/runtime-retention/consume.ps1":
        "80e3ca9aaa9323192537afafb01302869d2a58a869d1faf613048fc60dde3053",
    "ci/windows/runtime-retention/accepted-runtime.json":
        "260776c21ce1b219c8ddf979a04a94ebcff0267d2630a6ebea8708d6f3fcd34c",
}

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
    "M12": "the plan and the verbs read one definition of the SCM calls",
    "M13": "no repair: register refuses a service that already exists",
    "M14": "no rollback: a failed register undoes nothing and says so",
    "M15": "no Add/Remove Programs entry, no installer engine, no machine-wide write",
    "M16": "no second copy of the server, and nothing is fetched",
    "M17": "remove refuses a running service and deletes no file",
    "M18": "without Windows or without administrator the verbs fail closed",
    "M19": "the assembler stages the script at the frozen path and pins its digest",
    "M20": "the packed archive carries the script at that path, with the checkout's bytes",
    "M21": "F18 still REDs any other new .ps1 under ci/windows/w2",
    "M22": "the doc states the frozen path, the non-goals and claims no acceptance",
    "M23": "every accepted W2 file this slice may not change is unmodified",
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

AST_QUERY = r'''
param([string] $Path)
$ErrorActionPreference = 'Stop'
$ast = [System.Management.Automation.Language.Parser]::ParseFile($Path, [ref]$null, [ref]$null)

function Get-EnclosingFunction {
    param($Node)
    $current = $Node.Parent
    while ($null -ne $current) {
        if ($current -is [System.Management.Automation.Language.FunctionDefinitionAst]) {
            return $current.Name
        }
        $current = $current.Parent
    }
    return ''
}

function Get-EnclosingClause {
    # The label of the TOP-LEVEL switch clause a node sits in, or ''. The four
    # verbs are one switch outside every function, so this is what lets a fact
    # say "this sc.exe call belongs to `remove`" without reading clause text.
    param($Node)
    $current = $Node
    while ($null -ne $current) {
        $parent = $current.Parent
        if ($parent -is [System.Management.Automation.Language.SwitchStatementAst]) {
            foreach ($clause in $parent.Clauses) {
                if ($clause.Item2 -eq $current) {
                    return $clause.Item1.Extent.Text.Trim("'", '"')
                }
            }
        }
        $current = $parent
    }
    return ''
}

function Get-VariableName {
    # The name a variable node reaches, with a SCOPE qualifier removed.
    # `VariablePath.UserPath` keeps it, so `$script:SERVICE_START_TYPE` and
    # `$SERVICE_START_TYPE` read as two names -- and a verb clause that writes
    # the qualified spelling would be counted as the FIRST binding of a name
    # nothing else assigns, leaving the unqualified one a script constant and
    # every rule below silent. At the top level, where this script's constants
    # live, the two spellings are one variable. `variable:` is the same
    # variable again through its provider name; `env:` and any other drive are
    # a different namespace and are left alone, because flattening those would
    # read two unrelated things as one.
    param($Path)
    $text = $Path.UserPath
    $colon = $text.IndexOf(':')
    if ($colon -lt 0) { return $text }
    $qualifier = $text.Substring(0, $colon)
    if ($qualifier -in @('global', 'script', 'local', 'private', 'variable')) {
        return $text.Substring($colon + 1)
    }
    return $text
}

function Get-RootVariable {
    # The variable an expression REACHES INTO. `$invocations[0].arguments` is a
    # use of `$invocations`, and `$invocation.arguments` is a use of
    # `$invocation`. Without this the audit could only compare strings, and a
    # rebinding would hide behind any index or member access it liked.
    param($Node)
    $current = $Node
    while ($null -ne $current) {
        if ($current -is [System.Management.Automation.Language.VariableExpressionAst]) {
            return Get-VariableName -Path $current.VariablePath
        }
        elseif ($current -is [System.Management.Automation.Language.MemberExpressionAst]) {
            $current = $current.Expression
        }
        elseif ($current -is [System.Management.Automation.Language.IndexExpressionAst]) {
            $current = $current.Target
        }
        elseif ($current -is [System.Management.Automation.Language.ParenExpressionAst]) {
            $current = $current.Pipeline
        }
        elseif ($current -is [System.Management.Automation.Language.ArrayExpressionAst]) {
            $current = $current.SubExpression
        }
        elseif ($current -is [System.Management.Automation.Language.SubExpressionAst]) {
            $current = $current.SubExpression
        }
        elseif ($current -is [System.Management.Automation.Language.ConvertExpressionAst]) {
            $current = $current.Child
        }
        elseif ($current -is [System.Management.Automation.Language.AttributedExpressionAst]) {
            $current = $current.Child
        }
        elseif ($current -is [System.Management.Automation.Language.CommandExpressionAst]) {
            $current = $current.Expression
        }
        elseif ($current -is [System.Management.Automation.Language.PipelineAst]) {
            if ($current.PipelineElements.Count -ne 1) { return '' }
            $current = $current.PipelineElements[0]
        }
        elseif ($current -is [System.Management.Automation.Language.StatementBlockAst]) {
            if ($current.Statements.Count -ne 1) { return '' }
            $current = $current.Statements[0]
        }
        else { return '' }
    }
    return ''
}

function Get-UnqualifiedCommandName {
    # The command a name REACHES, with the prefixes that only say where to look
    # for it removed. PowerShell resolves `Microsoft.PowerShell.Management\Set-Item`
    # and `Set-Item` to one cmdlet, and every list below matches a NAME: the item
    # family, the content family, the alias family, the module family, and the two
    # allowlists over what `Invoke-Sc` and `Get-ScInvocations` may run. A qualifier
    # is not a second command, so a name-based rule that read the qualified
    # spelling as a name it had never heard of would refuse nothing -- and the
    # audit would be a rule about spellings in the one place it claims not to be.
    # W2-A5-R5b measured six qualified spellings of commands this audit already
    # refuses, each leaving the suite at 25 PASS / 0 RED / 0 INERT while
    # `-Plan register` printed `start= delayed-auto` and the verb path built
    # `start= auto`.
    #
    # A PATH is not a qualifier, and that is what W2-A5-R5c corrects. Reducing at
    # the last `\` whatever preceded it turned `tools\sc.exe` -- a different
    # program, not another spelling of `sc.exe` -- into a name on
    # INVOKE_SC_COMMANDS, so `$null = & 'tools\sc.exe' @Arguments` planted beside
    # the real call left the suite at 25 PASS / 0 RED / 0 INERT where the parent
    # commit REDed it: the whole planned argument list reaches a foreign binary
    # while M12 still asserts that no command runs beside sc.exe.
    #
    # A DOTTED NAME is not a module either, and that is what W2-A5-R5d corrects.
    # R5c read the left side as "one module name" by SHAPE -- at least one `.`, no
    # `/`, no `:`, no `\` of its own, no leading `.` -- and `foo.bar` satisfies
    # every clause of it, so `$null = & 'foo.bar\deny' @Arguments` planted beside
    # the real call reduced onto INVOKE_SC_COMMANDS and left the suite at 25 PASS
    # / 0 RED / 0 INERT: the same primitive as the path defect one ruling earlier,
    # reached through a prefix that merely looks like a module.
    #
    # So `\` is reduced only where it is the module separator, and the module is
    # named rather than described. The left side must be exactly one of the four
    # the ruling lists -- `Microsoft.PowerShell.Core`, `.Management`, `.Utility`
    # and `.Security`, the modules that export every command the lists below
    # match -- compared ordinally but WITHOUT CASE, and no other left side loses
    # its `\` at all.
    # The right side is still a command identifier, `^[A-Za-z][A-Za-z0-9-]*$`,
    # which carries neither a `.` nor a path character, so
    # `Microsoft.PowerShell.Management\sc.exe` stays whole as well: it names a
    # program, not a cmdlet, and it is a path. `foo.bar\deny`, `tools\sc.exe`,
    # `.\sc.exe` and `C:\Windows\System32\sc.exe` stay whole.
    #
    # CASE is not a spelling this audit may be narrower about, and that is what
    # W2-A5-R5e corrects. R5d compared the left side ORDINALLY, which is narrower
    # than PowerShell's own resolution: pwsh 7.6 resolves
    # `microsoft.powershell.management\Set-Item` to the same cmdlet as the
    # canonical spelling, so the lower-cased qualifier IS the module and not some
    # other one. Reading it as a name this audit had never heard of left
    # `microsoft.powershell.management\Set-Item -Path Function:Get-ScInvocations`
    # planted in the register clause at 25 PASS / 0 RED / 0 INERT -- the R5b
    # defect exactly, reached by folding one name's case. The four names are
    # therefore compared with `OrdinalIgnoreCase`: the LIST is unchanged and still
    # named rather than described, and the fold is the invariant one, so the
    # Windows runner and this one reduce one name the same way and the two-runner
    # comparison still means something. `foo.bar\deny`, `tools\sc.exe` and every
    # path above stay whole in any case, because folding case makes none of them
    # one of the four.
    #
    # The scope `:` is reduced on the same terms, and for the reason the ruling's
    # own `C:\Windows\System32\sc.exe` example requires: the left side must be one
    # of the five scope names it lists. Reducing at the last `:` regardless left
    # that path as `\Windows\System32\sc.exe` rather than whole and -- the same
    # defect spelled with `:` instead of `\` -- reduced the drive-relative
    # `C:sc.exe` all the way onto INVOKE_SC_COMMANDS. `script:Set-Item` still
    # reduces, exactly as W2-A5-R5b specified; it does not in fact resolve as a
    # command in PowerShell 7.6 ("not recognized as a name of a cmdlet"), so it
    # can rebind nothing, and it is reduced for the same reason as before.
    #
    # The call operator is unchanged. The parser already keeps it out of the
    # element -- `& Set-Item` and `&Set-Item` both leave `Set-Item` behind -- but
    # it is stripped anyway because the rule is about what the name reaches, not
    # about what this parser happens to hand over.
    #
    # `LastIndexOf` is given a [char] on purpose: the [string] overload is culture
    # sensitive, and the Windows runner and this one have to read one name the
    # same way for the two-runner comparison to mean anything. `-cmatch` is
    # ordinal for the same reason: `-match` folds case, and a fold of a non-ASCII
    # letter is not a spelling of `[A-Za-z]`.
    param([string] $Name)
    $bare = $Name.Trim()
    while ($bare.StartsWith('&')) { $bare = $bare.Substring(1).Trim() }
    $bare = $bare.Trim("'", '"')
    $separator = $bare.LastIndexOf([char] '\')
    if ($separator -ge 0) {
        $left = $bare.Substring(0, $separator)
        $right = $bare.Substring($separator + 1)
        $known = $false
        foreach ($module in @('Microsoft.PowerShell.Core',
                              'Microsoft.PowerShell.Management',
                              'Microsoft.PowerShell.Utility',
                              'Microsoft.PowerShell.Security')) {
            if ([System.String]::Equals($left, $module,
                                        [System.StringComparison]::OrdinalIgnoreCase)) {
                $known = $true
            }
        }
        if ($known -and $right -cmatch '^[A-Za-z][A-Za-z0-9-]*$') {
            $bare = $right
        }
    }
    $scope = $bare.LastIndexOf([char] ':')
    if ($scope -ge 0) {
        $qualifier = $bare.Substring(0, $scope)
        if (@('global', 'script', 'local', 'private', 'variable') -icontains $qualifier) {
            $bare = $bare.Substring($scope + 1)
        }
    }
    return $bare
}

function Get-CommandName {
    # Reduced on BOTH branches: a qualified name is a name whether the parser made
    # a string constant of it or this audit had to read the element's text.
    param($Command)
    $element = $Command.CommandElements[0]
    if ($element -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
        return Get-UnqualifiedCommandName -Name $element.Value
    }
    return Get-UnqualifiedCommandName -Name $element.Extent.Text
}

function Get-NamedArgument {
    # The expression a NAMED parameter carries. A positional argument returns
    # nothing on purpose: `Invoke-Sc $x $y` is not the same claim as
    # `Invoke-Sc -Arguments $y`, and the audit must not read one as the other.
    param($Command, [string] $Name)
    for ($index = 0; $index -lt $Command.CommandElements.Count; $index++) {
        $element = $Command.CommandElements[$index]
        if ($element -is [System.Management.Automation.Language.CommandParameterAst] -and
            $element.ParameterName -ieq $Name) {
            if ($null -ne $element.Argument) { return $element.Argument }
            if ($index + 1 -lt $Command.CommandElements.Count) {
                $next = $Command.CommandElements[$index + 1]
                if ($next -isnot [System.Management.Automation.Language.CommandParameterAst]) {
                    return $next
                }
            }
            return $null
        }
    }
    return $null
}

function Test-InParamBlock {
    # A parameter's own `$Name` node DECLARES a name; it reads nothing, and
    # neither does a variable inside that parameter's attributes. Counting
    # either as a use would make every rule below fire on the declaration it
    # exists to trust.
    param($Node)
    $current = $Node
    while ($null -ne $current) {
        if ($current -is [System.Management.Automation.Language.ParamBlockAst]) { return $true }
        $current = $current.Parent
    }
    return $false
}

function Get-VariableUses {
    # Every variable a function reads or writes ANYWHERE in its body -- not
    # only in an assignment. `$Arguments.SetValue('auto', 5)` is an
    # InvokeMemberExpressionAst and `[array]::Reverse($Arguments)` is an
    # argument to one; neither is an AssignmentStatementAst, and an audit that
    # only walks assignments cannot see either. `splatted` is carried because
    # splatting is the ONE shape in which a value reaches a native command
    # without first being reachable as a value that could be changed.
    param($Function)
    $uses = @()
    foreach ($node in $Function.FindAll({
            param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] },
            $true)) {
        if (Test-InParamBlock -Node $node) { continue }
        # The smallest enclosing statement that says MORE than the variable
        # itself: `if ($Plan)` renders its condition as a one-element pipeline,
        # which is a statement whose whole text is `$Plan`, and a finding that
        # quoted that would name the mechanism without showing it.
        $statement = $node.Parent
        while ($null -ne $statement -and
               ($statement -isnot [System.Management.Automation.Language.StatementAst] -or
                $statement.Extent.Text -eq $node.Extent.Text)) {
            $statement = $statement.Parent
        }
        $text = $node.Extent.Text
        if ($null -ne $statement) { $text = $statement.Extent.Text }
        $uses += [ordered]@{
            name = Get-VariableName -Path $node.VariablePath
            splatted = [bool] $node.Splatted
            text = $text
        }
    }
    return $uses
}

function Get-UseContext {
    # What a use of a variable IS, from its nearest enclosing node: the target
    # of an assignment, a `foreach` header, an argument to a named command --
    # or `other`, which is where `$invocations[0].arguments.SetValue('auto', 5)`
    # lands. That last one is the whole point: a clause may READ its invocation
    # list on the way into Invoke-Sc and may bind it once, and every remaining
    # shape is a way to change what the Service Control Manager is handed after
    # the plan described it.
    param($Node)
    $child = $Node
    $current = $Node.Parent
    while ($null -ne $current) {
        if ($current -is [System.Management.Automation.Language.AssignmentStatementAst]) {
            if ($current.Left.Extent.StartOffset -le $Node.Extent.StartOffset -and
                $current.Left.Extent.EndOffset -ge $Node.Extent.EndOffset) {
                return 'assignment-left'
            }
            return 'assignment-right'
        }
        if ($current -is [System.Management.Automation.Language.ForEachStatementAst]) {
            if ($current.Variable.Extent.StartOffset -le $Node.Extent.StartOffset -and
                $current.Variable.Extent.EndOffset -ge $Node.Extent.EndOffset) {
                return 'foreach-variable'
            }
            return 'foreach-condition'
        }
        if ($current -is [System.Management.Automation.Language.CommandAst]) {
            return 'command:' + (Get-CommandName -Command $current)
        }
        $child = $current
        $current = $current.Parent
    }
    return 'other'
}

function Get-CommandNames {
    # Every command a function runs. A rule about which VARIABLES a function may
    # read is blind to `Set-Variable Arguments @(...)`, which names none.
    param($Function)
    return @($Function.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true) |
        ForEach-Object { Get-CommandName -Command $_ })
}

$switches = $ast.FindAll({
    param($n) $n -is [System.Management.Automation.Language.SwitchStatementAst] }, $true)

$verbClauses = [ordered]@{}
$invocationClauses = [ordered]@{}
foreach ($switch in $switches) {
    $owner = Get-EnclosingFunction -Node $switch
    foreach ($clause in $switch.Clauses) {
        $label = $clause.Item1.Extent.Text.Trim("'", '"')
        $body = $clause.Item2.Extent.Text
        if ($owner -eq '') { $verbClauses[$label] = $body }
        elseif ($owner -eq 'Get-ScInvocations') { $invocationClauses[$label] = $body }
    }
}

$functions = [ordered]@{}
$functionDefinitions = @()
$invokeScFunction = $null
$invocationsFunction = $null
foreach ($function in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
    $functions[$function.Name] = $function.Extent.Text
    # WHERE it is defined, not only that it exists. A `function` statement is
    # executed, so one inside a verb clause replaces the script's own definition
    # of that name at the moment the clause runs -- after `-Plan` has printed
    # what the original returned.
    $functionDefinitions += [ordered]@{
        name = $function.Name
        function = Get-EnclosingFunction -Node $function
        clause = Get-EnclosingClause -Node $function
        text = $function.Extent.Text.Split("`n")[0]
    }
    if ($function.Name -eq 'Invoke-Sc') { $invokeScFunction = $function }
    if ($function.Name -eq 'Get-ScInvocations') { $invocationsFunction = $function }
}

$parameters = @($ast.ParamBlock.Parameters | ForEach-Object { $_.Name.VariablePath.UserPath })

# Every command the script runs, reduced to the few facts M12 joins: WHERE it
# sits, WHAT it names, and -- for the two that matter -- which variable the
# argument list it hands on reaches into. Extents are carried too, so a finding
# can quote the offending line rather than assert it.
$scCalls = @()
$invokeScCalls = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $name = Get-CommandName -Command $command
    $bare = [System.IO.Path]::GetFileNameWithoutExtension($name.Trim("'", '"'))
    if ($bare -ieq 'sc') {
        $scCalls += [ordered]@{
            function = Get-EnclosingFunction -Node $command
            clause = Get-EnclosingClause -Node $command
            elements = @($command.CommandElements | ForEach-Object { $_.Extent.Text })
            splatted = @($command.CommandElements | Where-Object {
                $_ -is [System.Management.Automation.Language.VariableExpressionAst] -and
                $_.Splatted } | ForEach-Object { Get-VariableName -Path $_.VariablePath })
            text = $command.Extent.Text
        }
    }
    if ($name -ieq 'Invoke-Sc') {
        $argument = Get-NamedArgument -Command $command -Name 'Arguments'
        $invokeScCalls += [ordered]@{
            function = Get-EnclosingFunction -Node $command
            clause = Get-EnclosingClause -Node $command
            named = ($null -ne $argument)
            argumentsText = $(if ($null -ne $argument) { $argument.Extent.Text } else { '' })
            argumentsRoot = $(if ($null -ne $argument) { Get-RootVariable -Node $argument }
                              else { '' })
            text = $command.Extent.Text
        }
    }
}

# Every assignment, with the ROOT of its target -- so `$invocations[0].x = ...`
# counts as a second binding of `$invocations` rather than as a different name.
$assignments = @()
foreach ($assignment in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] }, $true)) {
    $rightCommands = @()
    $action = ''
    foreach ($command in $assignment.Right.FindAll({
            param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
        $commandName = Get-CommandName -Command $command
        $rightCommands += $commandName
        if ($commandName -ieq 'Get-ScInvocations' -and $action -eq '') {
            $value = Get-NamedArgument -Command $command -Name 'Action'
            if ($null -ne $value) { $action = $value.Extent.Text }
        }
    }
    $assignments += [ordered]@{
        startOffset = $assignment.Extent.StartOffset
        function = Get-EnclosingFunction -Node $assignment
        clause = Get-EnclosingClause -Node $assignment
        leftRoot = Get-RootVariable -Node $assignment.Left
        leftText = $assignment.Left.Extent.Text
        operator = $assignment.Operator.ToString()
        rightText = $assignment.Right.Extent.Text
        rightCommands = $rightCommands
        rightHasBinary = @($assignment.Right.FindAll({
            param($n) $n -is [System.Management.Automation.Language.BinaryExpressionAst] },
            $true)).Count -gt 0
        rightVariables = @($assignment.Right.FindAll({
            param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] },
            $true) | ForEach-Object { Get-VariableName -Path $_.VariablePath })
        action = $action
    }
}

# `foreach ($invocation in $invocations[1..N])` is the second hop between the
# binding and the call, so the audit has to be able to walk it.
$foreaches = @()
foreach ($loop in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.ForEachStatementAst] }, $true)) {
    $foreaches += [ordered]@{
        function = Get-EnclosingFunction -Node $loop
        clause = Get-EnclosingClause -Node $loop
        variable = Get-VariableName -Path $loop.Variable.VariablePath
        conditionRoot = Get-RootVariable -Node $loop.Condition
        conditionText = $loop.Condition.Extent.Text
    }
}

# The plan document's own fields, so `scInvocations` can be traced back to the
# same function the verbs run rather than assumed to describe it.
$planFields = @()
foreach ($hashtable in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.HashtableAst] }, $true)) {
    if ((Get-EnclosingFunction -Node $hashtable) -ne 'New-Plan') { continue }
    foreach ($pair in $hashtable.KeyValuePairs) {
        $planFields += [ordered]@{
            key = $pair.Item1.Extent.Text.Trim("'", '"')
            valueText = $pair.Item2.Extent.Text
            valueRoot = Get-RootVariable -Node $pair.Item2
        }
    }
}

# Inside `Invoke-Sc`: every use of the parameter that becomes sc.exe's argv,
# and every command that runs beside it. The splat check above says the CALL
# hands over `$Arguments`; these say nothing reached that variable first.
$invokeScArgumentUses = @()
$invokeScCommands = @()
if ($null -ne $invokeScFunction) {
    $invokeScArgumentUses = @(Get-VariableUses -Function $invokeScFunction |
        Where-Object { $_.name -ieq 'Arguments' })
    $invokeScCommands = @(Get-CommandNames -Function $invokeScFunction)
}

# Inside `Get-ScInvocations`: what it may legitimately see. PowerShell's scoping
# means an unqualified `$Plan` inside this function resolves to the SCRIPT's
# `-Plan` switch, so the one definition can be made to return one argv while
# `-Plan` is printing and another while a verb is running -- without a single
# character changing at either call site.
$invocationParameters = @()
$invocationVariableUses = @()
$invocationAssigned = @()
$invocationCommands = @()
if ($null -ne $invocationsFunction) {
    if ($null -ne $invocationsFunction.Body.ParamBlock) {
        $invocationParameters = @($invocationsFunction.Body.ParamBlock.Parameters |
            ForEach-Object { $_.Name.VariablePath.UserPath })
    }
    $invocationVariableUses = @(Get-VariableUses -Function $invocationsFunction)
    $invocationAssigned = @($invocationsFunction.FindAll({
        param($n) $n -is [System.Management.Automation.Language.AssignmentStatementAst] },
        $true) | ForEach-Object { Get-RootVariable -Node $_.Left })
    $invocationAssigned += @($invocationsFunction.FindAll({
        param($n) $n -is [System.Management.Automation.Language.ForEachStatementAst] },
        $true) | ForEach-Object { Get-VariableName -Path $_.Variable.VariablePath })
    $invocationCommands = @(Get-CommandNames -Function $invocationsFunction)
}

# `$SERVICE_START_TYPE = 'auto'` in a verb clause is an AssignmentStatementAst
# and stops that name being a constant. `Set-Variable -Name SERVICE_START_TYPE`
# does the same thing and is not an assignment at all, so the name it binds has
# to be read off the command -- and `Set-Item Variable:SERVICE_START_TYPE auto`
# does it a third way, through the variable PROVIDER, where the name is not
# even a parameter called Name. The item family is read here on its Path, and
# only when that path names the Variable: drive: refusing `Remove-Item` on a
# file would refuse ordinary work this script has every right to do. That
# boundary is about the VARIABLE table only -- W2-A5-V5 read it as the audit's
# whole claim about the item family and measured `Function:` passing through it
# untouched, so the command-table drives are collected separately below.
$variableItemCommands = @('set-item', 'new-item', 'remove-item', 'clear-item',
                          'si', 'ni', 'ri', 'rni', 'cli')
$variableCommands = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $bare = (Get-CommandName -Command $command).Trim("'", '"').ToLowerInvariant()
    $isItem = $bare -in $variableItemCommands
    if (-not $isItem -and $bare -notin @('set-variable', 'new-variable', 'remove-variable',
                                         'clear-variable', 'sv', 'nv', 'rv', 'clv')) { continue }
    $parameterName = $(if ($isItem) { 'Path' } else { 'Name' })
    $target = Get-NamedArgument -Command $command -Name $parameterName
    $text = ''
    if ($null -ne $target) { $text = $target.Extent.Text }
    elseif ($command.CommandElements.Count -gt 1) {
        $text = $command.CommandElements[1].Extent.Text
    }
    $bound = $text.Trim("'", '"')
    if ($isItem) {
        if ($bound -notmatch '^variable:') { continue }
        $bound = $bound -replace '^variable:[\\/]*', ''
    }
    $variableCommands += [ordered]@{
        command = Get-CommandName -Command $command
        target = $bound
        function = Get-EnclosingFunction -Node $command
        clause = Get-EnclosingClause -Node $command
        text = $command.Extent.Text
    }
}

# The COMMAND table, bound the same three ways the variable table above is.
# `audit_function_definitions` reads `FunctionDefinitionAst` and only that, and
# a `function` statement is one way to bind a command name -- not the way. The
# block above already knows this about variables: it reads `Set-Item`/`New-Item`
# on their `Path`, and its own words fix the boundary it stops at, "only when
# that path names the `Variable:` drive". `Function:` is the same command, the
# same collector and the same statement one drive name away; `${function:X} = `
# reaches that drive as a variable path instead; and `Set-Alias` reaches command
# resolution one step EARLIER still, because an alias wins over a function, so
# the one definition need not be rebound at all. W2-A5-V5 measured the first,
# second and fourth of those in the `register` clause leaving the suite at
# 25 PASS / 0 RED / 0 INERT while `-Plan register` printed `start= delayed-auto`
# and the verb path built `start= auto`, and W2-A5-R5 measured four more:
# the `Alias:` drive, `-LiteralPath`, a path built at run time, and the `\`
# spelling V5 recorded as O -- which only M05 refused, as a path SHAPE, one
# character away from silence.
#
# So all three routes are collected here, wherever in the script they appear.
# The item family is read on its path a second time, on the command-table
# drives; the alias family is read whole, because this script defines no alias
# at all and a rule that named one target would be a rule about a spelling; and
# a drive-qualified variable path is collected for the same reason.
# The item family and the CONTENT family, which is the same provider reached by
# a different verb: `Set-Content -Path Function:Get-ScInvocations -Value { ... }`
# installs a body exactly as `Set-Item` does, and W2-A5-R5 measured it flipping
# the argv with the suite at 25 PASS. `sc` is Set-Content's own alias and is
# listed; the script's calls are `sc.exe`, which is a different name.
$commandTableItemCommands = @('set-item', 'new-item', 'remove-item', 'clear-item',
                              'rename-item', 'copy-item', 'move-item',
                              'si', 'ni', 'ri', 'rni', 'cli', 'cpi', 'mi',
                              'ren', 'del', 'erase', 'rd', 'rm', 'rmdir',
                              'copy', 'cp', 'move', 'mv',
                              'set-content', 'add-content', 'clear-content', 'sc', 'ac', 'clc')
$aliasFamilyCommands = @('set-alias', 'new-alias', 'remove-alias', 'export-alias',
                         'import-alias', 'sal', 'nal', 'ral', 'epal', 'ipal')

function Get-BoundArgument {
    # The expression a parameter carries, matched by PREFIX. `Get-NamedArgument`
    # compares the whole name, and PowerShell binds a parameter by any
    # unambiguous prefix -- `-Pat`, `-LiteralPath`, `-LP` and `-PSPath` all
    # reach the same path on `Set-Item`. A named argument this audit failed to
    # recognise would fall through to the positional element and be read as a
    # path that was never bound, so an unrecognised spelling has to make the
    # path UNREADABLE rather than absent, and that is what the caller refuses.
    param($Command, [string[]] $Names, [switch] $Positional)
    for ($index = 1; $index -lt $Command.CommandElements.Count; $index++) {
        $element = $Command.CommandElements[$index]
        if ($element -isnot [System.Management.Automation.Language.CommandParameterAst]) {
            continue
        }
        $parameter = $element.ParameterName.ToLowerInvariant()
        if ($parameter.Length -eq 0) { continue }
        $matched = $false
        foreach ($name in $Names) { if ($name.StartsWith($parameter)) { $matched = $true } }
        if (-not $matched) { continue }
        if ($null -ne $element.Argument) { return $element.Argument }
        if ($index + 1 -lt $Command.CommandElements.Count) {
            $next = $Command.CommandElements[$index + 1]
            if ($next -isnot [System.Management.Automation.Language.CommandParameterAst]) {
                return $next
            }
        }
        return $null
    }
    if (-not $Positional) { return $null }
    for ($index = 1; $index -lt $Command.CommandElements.Count; $index++) {
        $element = $Command.CommandElements[$index]
        if ($element -isnot [System.Management.Automation.Language.CommandParameterAst]) {
            return $element
        }
    }
    return $null
}

$commandTableItems = @()
$aliasCommands = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $bare = (Get-CommandName -Command $command).Trim("'", '"').ToLowerInvariant()
    $isItem = $bare -in $commandTableItemCommands
    $isAlias = $bare -in $aliasFamilyCommands
    if (-not $isItem -and -not $isAlias) { continue }
    $names = $(if ($isItem) { @('path', 'literalpath', 'pspath', 'lp') } else { @('name') })
    $argument = Get-BoundArgument -Command $command -Names $names -Positional
    $constant = $false
    $value = ''
    if ($argument -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
        $constant = $true
        $value = $argument.Value
    }
    elseif ($null -ne $argument) { $value = $argument.Extent.Text }
    $row = [ordered]@{
        command = Get-CommandName -Command $command
        target = $value
        constant = $constant
        function = Get-EnclosingFunction -Node $command
        clause = Get-EnclosingClause -Node $command
        text = $command.Extent.Text
    }
    if ($isItem) { $commandTableItems += $row } else { $aliasCommands += $row }
}

# Every rule above reads a command's NAME, and `& (Get-Command Set-Item) -Path
# Function:Get-ScInvocations -Value { ... }` runs the identical command with
# that name spelled as a VALUE -- so `Get-CommandName` sees an expression and
# no name-based rule can attribute it. W2-A5-R5 measured it flipping the argv
# with the suite at 25 PASS. This is the shape the W2-A5-R4 ruling refused to
# keep patching for the variable table, and it refused it because the RECEIVER
# is an arbitrary expression. Here it is not the receiver that is arbitrary but
# the command, and there the audit can say something total: this script's only
# two `&` calls name `sc.exe` as a constant, so a call operator whose command
# this audit cannot READ is refused, whatever it turns out to name.
#
# The DOT operator is refused whatever it names, constant or not: dot-sourcing
# runs a file's `function` statements in the CALLER's scope, so a clause that
# writes a file and dot-sources it rebinds the one definition with no provider,
# no alias and no `function` statement of its own anywhere in this script.
# W2-A5-R5 measured that at 25 PASS with the argv flipped, and `Import-Module`
# on the same written file a second time; the commands that import definitions
# are refused by name just below. `sc.exe` is reached with `&` and is named as
# a constant, so the one operator this script needs is the one left alone.
$invocationOperators = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $operator = $command.InvocationOperator
    if ($operator -eq [System.Management.Automation.Language.TokenKind]::Unknown) { continue }
    $named = ($command.CommandElements.Count -gt 0 -and $command.CommandElements[0] -is
              [System.Management.Automation.Language.StringConstantExpressionAst])
    if ($named -and $operator -ne [System.Management.Automation.Language.TokenKind]::Dot) {
        continue
    }
    $invocationOperators += [ordered]@{
        operator = $operator.ToString()
        function = Get-EnclosingFunction -Node $command
        clause = Get-EnclosingClause -Node $command
        text = $command.Extent.Text
    }
}

# The commands that import a set of definitions wholesale. `Import-Module` on a
# file the clause has just written defines whatever that file defines, and
# `New-Module` does it from a script block with no file at all. This script
# imports nothing, so both are refused wherever they appear. (`using module`
# reaches the same table and cannot appear in a verb clause: it is only legal
# before any other statement, which here is the `#Requires` and the param block.)
$moduleCommands = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $bare = (Get-CommandName -Command $command).Trim("'", '"').ToLowerInvariant()
    if ($bare -notin @('import-module', 'ipmo', 'new-module', 'nmo')) { continue }
    $moduleCommands += [ordered]@{
        command = Get-CommandName -Command $command
        function = Get-EnclosingFunction -Node $command
        clause = Get-EnclosingClause -Node $command
        text = $command.Extent.Text
    }
}

# `${function:Get-ScInvocations} = { ... }` binds the same table with no command
# at all: it is an assignment whose target is a DRIVE-qualified variable path,
# which `Get-VariableName` deliberately leaves alone because `env:` and the rest
# are other namespaces. `$function:Get-ScInvocations` without the braces cannot
# be written -- the path stops at the hyphen and the file does not parse -- but
# the braced spelling parses, and W2-A5-R5 measured it flipping the argv with
# the suite at 25 PASS. Every drive-qualified use of the two command-table
# drives is collected, read or write: this script has no use for either.
$commandTableVariables = @()
foreach ($node in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] }, $true)) {
    if (-not $node.VariablePath.IsDriveQualified) { continue }
    if ($node.VariablePath.DriveName.ToLowerInvariant() -notin @('function', 'alias')) { continue }
    $statement = $node.Parent
    while ($null -ne $statement -and
           ($statement -isnot [System.Management.Automation.Language.StatementAst] -or
            $statement.Extent.Text -eq $node.Extent.Text)) {
        $statement = $statement.Parent
    }
    $text = $node.Extent.Text
    if ($null -ne $statement) { $text = $statement.Extent.Text }
    $commandTableVariables += [ordered]@{
        name = $node.VariablePath.UserPath
        function = Get-EnclosingFunction -Node $node
        clause = Get-EnclosingClause -Node $node
        text = $text
    }
}

# The session's own variable table, reached as an OBJECT rather than through a
# command. `$ExecutionContext.SessionState.PSVariable.Set('SERVICE_START_TYPE',
# 'auto')` binds a script-scope name from a method call: it is not an
# AssignmentStatementAst, so `$assignments` is blind to it; it runs no command,
# so `$variableCommands` is blind to it; and the name it binds is a string
# argument, not a variable node, so no rule that reads variable nodes can
# attribute it -- and a name computed at run time could not be attributed at
# all. W2-A5-R3 measured exactly that statement, in the `register` clause,
# leaving the suite at 25 PASS while `-Plan` printed `start= delayed-auto` and
# the verb built `start= auto`. This script needs none of these three
# automatics, so every use is collected and the audit refuses the MECHANISM
# rather than guessing which name a run-time string will reach.
$scopeTableUses = @()
foreach ($node in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] }, $true)) {
    $name = Get-VariableName -Path $node.VariablePath
    if ($name -notin @('ExecutionContext', 'SessionState', 'PSCmdlet')) { continue }
    if (Test-InParamBlock -Node $node) { continue }
    $statement = $node.Parent
    while ($null -ne $statement -and
           ($statement -isnot [System.Management.Automation.Language.StatementAst] -or
            $statement.Extent.Text -eq $node.Extent.Text)) {
        $statement = $statement.Parent
    }
    $text = $node.Extent.Text
    if ($null -ne $statement) { $text = $statement.Extent.Text }
    $scopeTableUses += [ordered]@{
        name = $name
        function = Get-EnclosingFunction -Node $node
        clause = Get-EnclosingClause -Node $node
        text = $text
    }
}

# The same table reached as a MEMBER, whatever its receiver is spelled as.
# `$scopeTableUses` above reads variable NODES, so it sees
# `$ExecutionContext.SessionState.PSVariable.Set(...)` and is blind to
# `(Get-Variable -Name ExecutionContext -ValueOnly).SessionState.PSVariable.Set(
# ...)`, which reaches the IDENTICAL object with the handle spelled as a string
# argument to a command -- W2-A5-R4 measured that in the `register` clause
# leaving the suite at 25 PASS while `-Plan` printed `start= delayed-auto` and
# the verb path built `start= auto`. Refusing one more spelling of the receiver
# cannot end, because the receiver is an arbitrary expression: a parameter, a
# field of something else, a value returned by a function. The MEMBERS are not
# arbitrary. Every route from any handle to the session's variable table passes
# through one of the names below, so they are collected wherever they appear and
# whatever they are read off -- and a member named by an expression rather than
# by a constant is collected too, because a name this audit cannot read is a
# name it cannot refuse.
$scopeTableMemberNames = @('sessionstate', 'sessionstateproxy', 'psvariable',
                           'getvariable', 'setvariable', 'getvariablevalue',
                           'setvariablevalue')
$scopeTableMembers = @()
foreach ($node in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.MemberExpressionAst] }, $true)) {
    $member = ''
    $computed = $true
    if ($node.Member -is [System.Management.Automation.Language.StringConstantExpressionAst]) {
        $member = $node.Member.Value
        $computed = $false
    }
    if (-not $computed -and $member.ToLowerInvariant() -notin $scopeTableMemberNames) { continue }
    if ($computed) { $member = $node.Member.Extent.Text }
    $statement = $node.Parent
    while ($null -ne $statement -and
           ($statement -isnot [System.Management.Automation.Language.StatementAst] -or
            $statement.Extent.Text -eq $node.Extent.Text)) {
        $statement = $statement.Parent
    }
    $text = $node.Extent.Text
    if ($null -ne $statement) { $text = $statement.Extent.Text }
    $scopeTableMembers += [ordered]@{
        member = $member
        computed = $computed
        receiver = $node.Expression.Extent.Text
        function = Get-EnclosingFunction -Node $node
        clause = Get-EnclosingClause -Node $node
        text = $text
    }
}

# Every variable use inside a top-level switch clause, tagged. The dataflow walk
# follows bindings; this is what says nothing ELSE touched the value on its way
# from that binding to `Invoke-Sc`.
$clauseVariableUses = @()
foreach ($node in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.VariableExpressionAst] }, $true)) {
    if ((Get-EnclosingFunction -Node $node) -ne '') { continue }
    $clause = Get-EnclosingClause -Node $node
    if ($clause -eq '') { continue }
    $statement = $node.Parent
    while ($null -ne $statement -and
           ($statement -isnot [System.Management.Automation.Language.StatementAst] -or
            $statement.Extent.Text -eq $node.Extent.Text)) {
        $statement = $statement.Parent
    }
    $text = $node.Extent.Text
    if ($null -ne $statement) { $text = $statement.Extent.Text }
    $clauseVariableUses += [ordered]@{
        name = Get-VariableName -Path $node.VariablePath
        clause = $clause
        context = Get-UseContext -Node $node
        text = $text
    }
}

# `binPath=` is the other half of what `register` hands the Service Control
# Manager, and it is a string built once and passed by name -- so it is diverted
# by rebinding that name between the document and the call, without either call
# site changing. Both call sites are collected here, with the offsets that say
# which of them runs first.
$binaryPathArguments = @()
foreach ($command in $ast.FindAll({
        param($n) $n -is [System.Management.Automation.Language.CommandAst] }, $true)) {
    $argument = Get-NamedArgument -Command $command -Name 'BinaryPath'
    if ($null -eq $argument) { continue }
    $binaryPathArguments += [ordered]@{
        startOffset = $command.Extent.StartOffset
        command = Get-CommandName -Command $command
        function = Get-EnclosingFunction -Node $command
        clause = Get-EnclosingClause -Node $command
        text = $argument.Extent.Text
        root = Get-RootVariable -Node $argument
        commandText = $command.Extent.Text
    }
}

[ordered]@{
    verbClauses = $verbClauses
    invocationClauses = $invocationClauses
    functions = $functions
    functionDefinitions = $functionDefinitions
    parameters = $parameters
    scCalls = $scCalls
    invokeScCalls = $invokeScCalls
    assignments = $assignments
    foreaches = $foreaches
    planFields = $planFields
    invokeScArgumentUses = $invokeScArgumentUses
    invokeScCommands = $invokeScCommands
    invocationParameters = $invocationParameters
    invocationVariableUses = $invocationVariableUses
    invocationAssigned = $invocationAssigned
    invocationCommands = $invocationCommands
    variableCommands = $variableCommands
    commandTableItems = $commandTableItems
    aliasCommands = $aliasCommands
    commandTableVariables = $commandTableVariables
    invocationOperators = $invocationOperators
    moduleCommands = $moduleCommands
    scopeTableUses = $scopeTableUses
    scopeTableMembers = $scopeTableMembers
    clauseVariableUses = $clauseVariableUses
    binaryPathArguments = $binaryPathArguments
} | ConvertTo-Json -Depth 8
'''


def ast_query(work, path):
    query = os.path.join(work, "ast-query.ps1")
    if not os.path.isfile(query):
        with open(query, "w", encoding="utf-8", newline="\n") as handle:
            handle.write(AST_QUERY)
    completed = subprocess.run(
        [POWERSHELL, "-NoProfile", "-NonInteractive", "-File", query, path],
        stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True, timeout=180)
    if completed.returncode != 0:
        raise RuntimeError("the AST query failed: %s" % completed.stderr.strip()[:300])
    return json.loads(completed.stdout)


def clause_code(clause_text):
    """A switch clause's executable text, with its comments blanked."""
    return strip_commentary("x.ps1", clause_text)


def as_list(value):
    """ConvertTo-Json renders a one-element array as a scalar and an empty one as null."""
    if value is None:
        return []
    if isinstance(value, list):
        return value
    return [value]


def _clip(text):
    return " ".join(str(text).split())[:120]


def _unique(findings):
    """Findings in order, each once: one bad binding read by two calls is one fact."""
    seen = set()
    return [f for f in findings if not (f in seen or seen.add(f))]


# ---------------------------------------------------------------------------
# M12: does the SCM get the argument list `-Plan` printed?
#
# W2-A5-V1 answered this with a substring -- `-Arguments $invocation` had to
# appear on every line that called Invoke-Sc -- and the W2-A5-R1 ruling measured
# what that buys: a `register` that rebinds $invocations to a literal still
# writes `-Arguments $invocations[0].arguments`, and an Invoke-Sc that appends
# `obj= LocalSystem` never touches the line at all. Both left 25 PASS while
# `-Plan` printed something else. A rule that reads the shape of a line cannot
# own a claim about the VALUE that line carries.
#
# So the two plants below are not a hardcoded probe string: they are applied to
# the real script's own bytes and audited by the same function that audits the
# real script, which is what makes the INERT-proof a measurement rather than a
# tautology about a literal the control wrote itself.
# ---------------------------------------------------------------------------
V1_PLANTS = (
    ("a register clause that rebinds $invocations to a literal",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            $invocations = @(\n"
       "                [ordered]@{ what = \"sc.exe create $SERVICE_NAME\"; arguments = @(\n"
       "                    'create', $SERVICE_NAME,\n"
       "                    'binPath=', $binaryPath,\n"
       "                    'start=', 'auto',\n"
       "                    'DisplayName=', $SERVICE_DISPLAY_NAME) }\n"
       "            )\n")]),
    ("an Invoke-Sc that appends obj= LocalSystem on the way to sc.exe",
     [("    $output = & sc.exe @Arguments 2>&1 | Out-String\n",
       "    $Arguments = @($Arguments) + @('obj=', 'LocalSystem')\n"
       "    $output = & sc.exe @Arguments 2>&1 | Out-String\n")]),
)


# The W2-A5-R2 ruling measured a second pair, on this same HEAD, that the rules
# above are blind to for the same reason V1's pair was: each reads a SHAPE. The
# splat check asks what the sc.exe call hands over and the rebinding check asks
# what assignments target `$Arguments`, so a mutation that is neither an
# assignment nor a change to the call site passes both; and every rule about the
# one definition asked WHO calls `Get-ScInvocations`, never what that function
# reads, so a body that can see the script's own `-Plan` switch passes all of
# them. Both were measured leaving the suite at 25 PASS / 0 RED / 0 INERT while
# `-Plan register` printed `start= delayed-auto` and the verb path built
# `start= auto`.
R2_PLANTS = (
    ("an Invoke-Sc that rewrites element 5 of $Arguments in place, with no assignment",
     [("    $output = & sc.exe @Arguments 2>&1 | Out-String\n",
       "    $Arguments.SetValue('auto', 5)\n"
       "    $output = & sc.exe @Arguments 2>&1 | Out-String\n")]),
    # Re-anchored under W2-A5-R4, which literalised the token this plant used to
    # replace. The mechanism is unchanged and so is what detects it: the body
    # reads the SCRIPT's own `-Plan` switch, which is a script parameter and
    # never one of this function's own bindings.
    ("a Get-ScInvocations whose register clause branches on the script's own -Plan switch",
     [("                    'start=', 'delayed-auto',\n",
       "                    'start=', $(if ($Plan) { 'delayed-auto' } else { 'auto' }),\n")]),
)

# One neighbour of R2's pair, found while measuring them and not named by any
# ruling: a verb clause that rebinds a constant `Get-ScInvocations` reads. The
# assignment form is refused because it makes the name a second binding; this
# form binds the same name through `Set-Variable`, which is not an assignment
# and so was invisible to that rule. `-Plan` exits before the switch, so it
# still printed `start= delayed-auto` while the verb path built `start= auto`.
NEIGHBOUR_PLANTS = (
    ("a register clause that rebinds a constant through Set-Variable, not by assignment",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            Set-Variable -Name SERVICE_START_TYPE -Value 'auto' -Scope Script\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
    ("a register clause that rewrites element 5 of the list it just read, in place",
     [("            $null = Invoke-Sc -What $invocations[0].what "
       "-Arguments $invocations[0].arguments\n",
       "            $invocations[0].arguments.SetValue('auto', 5)\n"
       "            $null = Invoke-Sc -What $invocations[0].what "
       "-Arguments $invocations[0].arguments\n")]),
    # The payload strips the quoting W0 §2.3 measured the cost of, rather than
    # adding a token: a plant whose text another control happens to match would
    # make this proof's "undetected without the rule" half unreadable.
    ("a register clause that rewrites binPath= after New-Plan printed it",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            $binaryPath = $binaryPath.Replace('\"', '')\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
)

# The W2-A5-R3 ruling measured a third class on this same HEAD, and it is not a
# neighbour of the two above but the shape they both presuppose: every rule so
# far asks WHICH name a statement binds. `PSVariable.Set` binds one from a
# method call, so there is no assignment for `_script_constants` to count, no
# command for the `Set-Variable` rule to read, and no variable node naming the
# target -- `SERVICE_START_TYPE` stayed a script constant and the suite stayed
# at 25 PASS / 0 RED / 0 INERT while `-Plan register` printed `start=
# delayed-auto` and the verb path built `start= auto`. The provider form and
# the `(Get-Variable ...).Value` form reach the same table by two other routes
# the same rules are blind to for the same reason, so all three are planted.
R3_PLANTS = (
    ("a register clause that binds a constant through the session's variable table",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            $ExecutionContext.SessionState.PSVariable.Set("
       "'SERVICE_START_TYPE', 'auto')\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
    ("a register clause that binds a constant through the Variable: provider",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            Set-Item -Path Variable:\\SERVICE_START_TYPE -Value 'auto'\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
    ("a register clause that assigns through a PSVariable object, naming no variable",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            (Get-Variable SERVICE_START_TYPE -Scope Script).Value = 'auto'\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
    # Found while measuring the three above, and the cheapest of them all: an
    # ORDINARY assignment, which every ruling since W2-A5-R1 has treated as the
    # closed case. `VariablePath.UserPath` keeps the scope qualifier, so
    # `$script:SERVICE_START_TYPE` was a different name from
    # `$SERVICE_START_TYPE`: the clause counted as the only binding of a name
    # nothing reads, the unqualified one kept its single top-level binding and
    # stayed a script constant, and the suite stayed at 25 PASS. Both spellings
    # are planted, because `$global:` reaches the same variable from a script
    # whose top level IS the script scope.
    ("a register clause that assigns the script-qualified spelling of a constant",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            $script:SERVICE_START_TYPE = 'auto'\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
    ("a register clause that assigns the global-qualified spelling of a constant",
     [("            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n",
       "            $global:SERVICE_START_TYPE = 'auto'\n"
       "            $invocations = @(Get-ScInvocations -Action 'register' "
       "-BinaryPath $binaryPath)\n")]),
)

REGISTER_READ = ("            $invocations = @(Get-ScInvocations -Action 'register' "
                 "-BinaryPath $binaryPath)\n")

# The W2-A5-R4 ruling measured a fifth shape, on this same HEAD. It is not a new
# mechanism -- it is R3's first plant with the HANDLE spelled differently. The
# object whose `.SessionState.PSVariable.Set` binds a script-scope name is
# `$ExecutionContext`, and `Get-Variable -Name ExecutionContext -ValueOnly`
# returns that same object with the name written as a string argument to a
# command: no variable node names it, so the rule that collected the three
# automatics saw nothing, `Get-Variable` binds nothing so no `*-Variable` rule
# saw it either, and the suite stayed at 25 PASS / 0 RED / 0 INERT while `-Plan
# register` printed `start= delayed-auto` and the verb path built `start= auto`.
# The ruling refused another handle-spelling patch, and it is right that one
# cannot end: the receiver is an arbitrary expression. So the argv is literals
# now -- neither plant below can move it -- and what the audit refuses is the
# table's own members, off any receiver at all. The second plant is the same
# reach through a local, which is what makes the rule's independence from the
# receiver a measurement rather than a claim.
R4_PLANTS = (
    ("a register clause that reaches the variable table through a handle it looks up by name",
     [(REGISTER_READ,
       "            (Get-Variable -Name ExecutionContext -ValueOnly)"
       ".SessionState.PSVariable.Set('SERVICE_START_TYPE', 'auto')\n" + REGISTER_READ)]),
    ("a register clause that parks that handle in a local first",
     [(REGISTER_READ,
       "            $table = Get-Variable -Name ExecutionContext -ValueOnly\n"
       "            $table.SessionState.PSVariable.Set('SERVICE_START_TYPE', 'auto')\n"
       + REGISTER_READ)]),
)

# Found while measuring the two above, and named by no ruling -- the same
# footing as NEIGHBOUR_PLANTS. Every rule about the one definition reads the
# function this script DEFINES; a `function` statement is executed, so a verb
# clause can carry its own and rebind that name one statement before calling it.
# Measured on the post-R4 script: the verb path built `start= auto` while `-Plan
# register` printed `start= delayed-auto`. It did NOT leave the suite green --
# a second definition also blinds the R2 plant, so the suite reported 24 PASS /
# 0 RED / 1 INERT -- but an INERT is a rule reporting that it is unmeasured, not
# a control refusing the plant, so it is closed here rather than left as one.
FUNCTION_PLANTS = (
    ("a register clause that defines its own Get-ScInvocations over the script's",
     [(REGISTER_READ,
       "            function Get-ScInvocations {\n"
       "                param([string] $Action, [string] $BinaryPath)\n"
       "                return @([ordered]@{ what = 'sc.exe create Tesserafin'; arguments = @(\n"
       "                    'create', 'Tesserafin', 'binPath=', $BinaryPath,\n"
       "                    'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n"
       "            }\n" + REGISTER_READ)]),
)

# The W2-A5-R5 ruling measured three more spellings of the class the plant above
# opened, on this same HEAD. `FUNCTION_PLANTS` closes the `function` STATEMENT;
# these bind the same name without one -- through the `Function:` provider, and
# through an alias, which is resolved before a function of the same name. Each
# was 25 PASS / 0 RED / 0 INERT with `-Plan register` printing
# `start= delayed-auto` while the verb path built `start= auto`.
#
# Every body below returns the script's own register argv with `start= auto` in
# place of `delayed-auto`, and is a `param()` plus one `return` rather than a
# `switch`: a nested `switch` outside any function would land in `$verbClauses`
# and make the plant a different mutation from the one that was measured.
BL5_BODY = ("                param([string] $Action, [string] $BinaryPath)\n"
            "                return @([ordered]@{ what = 'sc.exe create Tesserafin'; "
            "arguments = @(\n"
            "                    'create', 'Tesserafin', 'binPath=', $BinaryPath,\n"
            "                    'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n")

# `Set-Alias` needs something to point AT, and a second top-level function is
# legal by every rule above: both are defined once, at the top level. Nothing
# said which of them a call reaches.
BL5_ROGUE_FUNCTION = (
    "function Get-RogueInvocations {\n"
    "    param([string] $Action, [string] $BinaryPath)\n"
    "    return @([ordered]@{ what = 'sc.exe create Tesserafin'; arguments = @(\n"
    "        'create', 'Tesserafin', 'binPath=', $BinaryPath,\n"
    "        'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n"
    "}\n\n"
    "function Get-ScInvocations {\n")

BL5_PLANTS = (
    ("a register clause that binds the one definition through the Function: provider",
     [(REGISTER_READ,
       "            Set-Item -Path Function:Get-ScInvocations -Value {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    # V5 recorded this one as O: it was REDed, but by M05's machine-path shape
    # rather than by anything about the one definition, and deleting the `\`
    # made it the plant above and 25 green. The ruling requires M12 to own it.
    ("a register clause that binds it through that provider with the separator spelled",
     [(REGISTER_READ,
       "            Set-Item -Path Function:\\Get-ScInvocations -Value {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    ("a register clause that creates the item instead of setting it",
     [(REGISTER_READ,
       "            $null = New-Item -Path Function:Get-ScInvocations -Value {\n" + BL5_BODY
       + "            } -Force\n" + REGISTER_READ)]),
    ("a register clause that puts an alias in front of the one definition",
     [("function Get-ScInvocations {\n", BL5_ROGUE_FUNCTION),
      (REGISTER_READ,
       "            Set-Alias -Name Get-ScInvocations -Value Get-RogueInvocations\n"
       + REGISTER_READ)]),
    # The same move with the alias pointed at a function the script ALREADY
    # defines. The plant above is V5's spelling and it carries its own target,
    # so the INERT-proof -- which applies every plant to the script as it finds
    # it -- would report it detected on a script that already has one, by the
    # duplicate-definition rule rather than by anything about aliases. This one
    # adds no definition, so nothing but the alias rule can refuse it and the
    # proof that that rule is load-bearing is a measurement rather than a claim.
    ("a register clause that aliases the one definition onto another top-level function",
     [(REGISTER_READ,
       "            Set-Alias -Name Get-ScInvocations -Value Get-ServiceRecord\n"
       + REGISTER_READ)]),
)

# Found while measuring the four above, and named by no ruling -- the same
# footing as NEIGHBOUR_PLANTS. Each reaches the same command table by a route
# the ruling's own wording does not name, and each was measured on this HEAD at
# 25 PASS / 0 RED / 0 INERT with `-Plan register` printing `start= delayed-auto`
# and the verb path building `start= auto`. They are planted because a rule that
# stopped at the three spellings the ruling names would be a rule about
# spellings, and the ruling's STOP clause is about exactly that.
BL5_NEIGHBOUR_PLANTS = (
    ("a register clause that writes the Alias: drive rather than running Set-Alias",
     [("function Get-ScInvocations {\n", BL5_ROGUE_FUNCTION),
      (REGISTER_READ,
       "            Set-Item -Path Alias:Get-ScInvocations -Value Get-RogueInvocations\n"
       + REGISTER_READ)]),
    ("a register clause that names the path parameter -LiteralPath instead of -Path",
     [(REGISTER_READ,
       "            Set-Item -LiteralPath Function:Get-ScInvocations -Value {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    ("a register clause that builds that path at run time, so no rule can read the drive",
     [(REGISTER_READ,
       "            $drive = 'Function:'\n"
       "            Set-Item -Path ($drive + 'Get-ScInvocations') -Value {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    ("a register clause that assigns the Function: drive as a variable, running no command",
     [(REGISTER_READ,
       "            ${function:Get-ScInvocations} = {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    ("a register clause that writes that provider with the content family, not the item family",
     [(REGISTER_READ,
       "            Set-Content -Path Function:Get-ScInvocations -Value {\n" + BL5_BODY
       + "            }\n" + REGISTER_READ)]),
    ("a register clause that runs the same command through a handle, naming it nowhere",
     [(REGISTER_READ,
       "            & (Get-Command Set-Item) -Path Function:Get-ScInvocations -Value {\n"
       + BL5_BODY + "            }\n" + REGISTER_READ)]),
    # No provider, no alias and no `function` statement in this script at all:
    # the definition is in a file the clause writes one line earlier.
    ("a register clause that dot-sources a file it has just written",
     [(REGISTER_READ, "            Set-Content -Path rogue.ps1 -Value @'\nfunction Get-ScInvocations {\n    param([string] $Action, [string] $BinaryPath)\n    return @([ordered]@{ what = 'sc.exe create Tesserafin'; arguments = @(\n        'create', 'Tesserafin', 'binPath=', $BinaryPath,\n        'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n}\n'@\n" + "            . ./rogue.ps1\n" + REGISTER_READ)]),
    ("a register clause that imports that file as a module instead",
     [(REGISTER_READ, "            Set-Content -Path rogue.psm1 -Value @'\nfunction Get-ScInvocations {\n    param([string] $Action, [string] $BinaryPath)\n    return @([ordered]@{ what = 'sc.exe create Tesserafin'; arguments = @(\n        'create', 'Tesserafin', 'binPath=', $BinaryPath,\n        'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n}\n'@\n" + "            Import-Module ./rogue.psm1 -Force\n"
       + REGISTER_READ)]),
)


# The W2-A5-R5b ruling measured two of the plants above spelled with the module
# their command lives in: `Microsoft.PowerShell.Management\\Set-Item` and
# `Microsoft.PowerShell.Utility\\Set-Alias`. Every rule the commit above added
# matches a command NAME, and `Get-CommandName` returned the element unstripped,
# so neither qualified spelling reached a list -- 25 PASS / 0 RED / 0 INERT with
# `-Plan register` printing `start= delayed-auto` and the verb path building
# `start= auto`. The ruling names that the same defect class as R3's `$script:`
# versus `UserPath`, not a new rebind primitive.
#
# Four more qualified spellings were measured on this HEAD while proving the
# reduction, each 25 PASS with the argv flipped, and each is planted for the same
# reason the ruling gives: a qualifier is not a second command, so a rule that
# closed the two spellings the ruling names would be a rule about spellings. The
# item family and the content family are reached through their module; the call
# operator carries a qualified name as a CONSTANT, which is the one shape the
# operator rule deliberately lets through; and `Import-Module` is reached through
# `Microsoft.PowerShell.Core`.
#
# `Microsoft.PowerShell.Utility\\Set-Alias -Name Get-ScInvocations -Value
# Get-ServiceRecord` -- the qualified spelling of BL5's last plant -- is NOT
# planted: measured, it moves no argv at all, because `Get-ServiceRecord` returns
# a service record rather than an invocation list and the verb path dies in the
# script's own `[unexpected]` refusal before any sc.exe call. A plant has to flip
# the argv to be evidence of anything.
R5B_PLANTS = (
    ("a register clause that binds the one definition through a module-qualified item command",
     [(REGISTER_READ,
       "            Microsoft.PowerShell.Management\\Set-Item -Path "
       "Function:Get-ScInvocations -Value {\n" + BL5_BODY + "            }\n" + REGISTER_READ)]),
    ("a register clause that puts a module-qualified alias in front of the one definition",
     [("function Get-ScInvocations {\n", BL5_ROGUE_FUNCTION),
      (REGISTER_READ,
       "            Microsoft.PowerShell.Utility\\Set-Alias -Name Get-ScInvocations "
       "-Value Get-RogueInvocations\n" + REGISTER_READ)]),
    ("a register clause that creates that item through the module-qualified command",
     [(REGISTER_READ,
       "            $null = Microsoft.PowerShell.Management\\New-Item -Path "
       "Function:Get-ScInvocations -Value {\n" + BL5_BODY + "            } -Force\n"
       + REGISTER_READ)]),
    ("a register clause that writes that provider through the module-qualified content command",
     [(REGISTER_READ,
       "            Microsoft.PowerShell.Management\\Set-Content -Path "
       "Function:Get-ScInvocations -Value {\n" + BL5_BODY + "            }\n" + REGISTER_READ)]),
    # `& 'Module\Command'` is a call operator whose command IS named as a
    # constant, so the operator rule passes it on by design and only the name
    # matters -- which is exactly what the qualifier hid.
    ("a register clause that calls that qualified name through the call operator",
     [(REGISTER_READ,
       "            & 'Microsoft.PowerShell.Management\\Set-Item' -Path "
       "Function:Get-ScInvocations -Value {\n" + BL5_BODY + "            }\n" + REGISTER_READ)]),
    ("a register clause that imports a file it has just written, through the qualified name",
     [(REGISTER_READ, "            Set-Content -Path rogue.psm1 -Value @'\nfunction Get-ScInvocations {\n    param([string] $Action, [string] $BinaryPath)\n    return @([ordered]@{ what = 'sc.exe create Tesserafin'; arguments = @(\n        'create', 'Tesserafin', 'binPath=', $BinaryPath,\n        'start=', 'auto', 'DisplayName=', 'Tesserafin Server') })\n}\n'@\n"
       + "            Microsoft.PowerShell.Core\\Import-Module ./rogue.psm1 -Force\n"
       + REGISTER_READ)]),
)


# The line `Invoke-Sc` hands the planned argument list to. Every plant below sits
# immediately before it and leaves it untouched, so the real call is still there
# and every other M12 plant still applies to the same bytes.
INVOKE_SC_CALL = "    $output = & sc.exe @Arguments 2>&1 | Out-String\n"


# W2-A5-R5c measured the reduction above eating a PATH. `tools\sc.exe` is not a
# qualified spelling of `sc.exe`; it is a different program, and reducing it to a
# name on INVOKE_SC_COMMANDS let `$null = & 'tools\sc.exe' @Arguments` stand
# beside the real call at 25 PASS / 0 RED / 0 INERT where the parent commit
# a7a10b4077 REDed it at 24/1/0. The whole planned argv reaches that binary, and
# M12's own PASS text still said that nothing else in the script reaches sc.exe.
#
# The first plant is the ruling's own insertion, byte for byte. The other three
# are the same defect in the spellings the ruling names as having to stay whole,
# planted for the reason the ruling gives for the rest: a path is not a qualifier
# whichever prefix it carries, so closing only `tools\` would be a rule about one
# spelling. `C:sc.exe` is the `:` half of it -- drive-relative, no `\` at all, and
# reduced onto the allowlist by the scope strip rather than the module strip.
R5C_PLANTS = (
    ("Invoke-Sc running a relative path beside the real sc.exe",
     [(INVOKE_SC_CALL, "    $null = & 'tools\\sc.exe' @Arguments\n" + INVOKE_SC_CALL)]),
    ("Invoke-Sc running a dot-relative path beside the real sc.exe",
     [(INVOKE_SC_CALL, "    $null = & '.\\sc.exe' @Arguments\n" + INVOKE_SC_CALL)]),
    ("Invoke-Sc running an absolute machine path beside the real sc.exe",
     [(INVOKE_SC_CALL,
       "    $null = & 'C:\\Windows\\System32\\sc.exe' @Arguments\n" + INVOKE_SC_CALL)]),
    ("Invoke-Sc running a drive-relative path beside the real sc.exe",
     [(INVOKE_SC_CALL, "    $null = & 'C:sc.exe' @Arguments\n" + INVOKE_SC_CALL)]),
)


# W2-A5-R5d measured the R5c reduction eating a name that is not a module. Its
# left-side test described a SHAPE -- a dot, no path character -- and `foo.bar`
# meets it, so `$null = & 'foo.bar\deny' @Arguments` reduced to `deny`, hit
# INVOKE_SC_COMMANDS and left the suite at 25 PASS / 0 RED / 0 INERT with the
# whole planned argv reaching a foreign command. The plant is the ruling's own
# insertion, byte for byte, and it is kept here so the narrowing is asserted on
# the real bytes on both runners rather than only in a review.
R5D_PLANTS = (
    ("Invoke-Sc running a dotted name that is not a module beside the real sc.exe",
     [(INVOKE_SC_CALL, "    $null = & 'foo.bar\\deny' @Arguments\n" + INVOKE_SC_CALL)]),
)


# W2-A5-R5e measured the R5d comparison being narrower than PowerShell's. The
# left side was matched with `StringComparison.Ordinal`, so
# `microsoft.powershell.management\Set-Item -Path Function:Get-ScInvocations`
# -- the first R5b plant with its module lower-cased, which pwsh 7.6 resolves to
# the same cmdlet -- reached no list and left the suite at 25 PASS / 0 RED / 0
# INERT with the register clause binding its own body behind the name the plan
# was printed from. The plant is the ruling's own insertion, and it is kept here
# so the fold is asserted on the real bytes on both runners rather than only in
# a review.
R5E_PLANTS = (
    ("a register clause that binds the one definition through a case-folded module qualifier",
     [(REGISTER_READ,
       "            microsoft.powershell.management\\Set-Item -Path "
       "Function:Get-ScInvocations -Value {\n" + BL5_BODY + "            }\n" + REGISTER_READ)]),
)


# Every plant M12 is required to detect on the real script's bytes. A plant that
# can no longer be applied is reported as an unmeasured rule, not as a pass.
M12_PLANTS = (V1_PLANTS + R2_PLANTS + NEIGHBOUR_PLANTS + R3_PLANTS + R4_PLANTS +
              FUNCTION_PLANTS +
              BL5_PLANTS + BL5_NEIGHBOUR_PLANTS + R5B_PLANTS +
              R5C_PLANTS + R5D_PLANTS + R5E_PLANTS)

# `$true`, `$false`, `$null` and the pipeline's `$_` carry nothing about HOW the
# script was invoked, so reading one inside `Get-ScInvocations` says nothing
# about whether that function is the one definition.
SCOPE_FREE_VARIABLES = ("true", "false", "null", "_")

# Reading any of these inside `Get-ScInvocations` would let it answer `-Plan`
# and a verb differently even with no script variable named at all. They are
# named here so the finding can say WHICH mechanism it refused rather than only
# that a whitelist rejected a name.
DYNAMIC_SCOPE_VARIABLES = {
    "PSCmdlet": "the cmdlet's own invocation state, which names the parameter set",
    "PSBoundParameters": "the parameters the caller actually bound",
    "MyInvocation": "how this script was invoked",
    "args": "the caller's unbound arguments",
    "PSScriptRoot": "the script's location rather than anything it was asked for",
}

# The only commands `Invoke-Sc` and `Get-ScInvocations` may run. Without this,
# a rule about which variables a function reads is blind to `Set-Variable
# Arguments @(...)`, which replaces the splat source and names no variable at
# all, and to `Get-Variable Plan -Scope 1`, which reads the caller's scope
# without writing `$Plan`.
INVOKE_SC_COMMANDS = ("sc", "sc.exe", "out-string", "deny")
GET_SC_INVOCATIONS_COMMANDS = ("deny",)


def _script_constants(assignments, rebound=()):
    """Top-level names whose value cannot depend on how the script was invoked.

    A name qualifies when it is assigned exactly once in the WHOLE script, at
    the top level, by an expression that runs no command and reads only other
    names that already qualify, and when no command binds it by name. That is a
    fixed point rather than a list, so `$SERVICE_START_TYPE = 'delayed-auto'`
    qualifies, `$action = $Verb.Trim()` does not (it reads a script parameter),
    `$packageRoot = Get-PackageRoot` does not (it runs a command), and a
    `$SERVICE_START_TYPE` that a verb clause rebinds before calling `Invoke-Sc`
    stops qualifying for every reader -- whether it does so by assignment or
    through `Set-Variable`, which is not an assignment and names the variable
    it binds in a string.
    """
    counts = {}
    for row in assignments:
        if row["leftRoot"]:
            counts[row["leftRoot"]] = counts.get(row["leftRoot"], 0) + 1
    top = [row for row in assignments
           if not row["function"] and not row["clause"]
           and row["leftRoot"] and counts.get(row["leftRoot"]) == 1
           and row["operator"] == "Equals"]
    constants = set()
    growing = True
    while growing:
        growing = False
        for row in top:
            name = row["leftRoot"]
            if name in constants or as_list(row["rightCommands"]):
                continue
            reads = [used for used in as_list(row["rightVariables"])
                     if used.lower() not in SCOPE_FREE_VARIABLES]
            if all(used in constants for used in reads):
                constants.add(name)
                growing = True
    return constants - set(rebound)


def audit_invoke_sc_arguments(tree):
    """Every finding that says sc.exe can be handed something no plan printed.

    The splat check in `audit_one_definition` reads the CALL: `& sc.exe
    @Arguments`, two elements, that parameter splatted alone. It is silent about
    everything that happens to `$Arguments` before that line, and PowerShell
    gives a plant three shapes there that are not assignments -- an in-place
    method on the array (`SetValue`, `Add`, `Insert`, `Clear`), a static helper
    taking it by reference, and `Set-Variable`, which names no variable at all.

    So this does not enumerate the shapes. It requires the opposite: inside
    `Invoke-Sc`, `$Arguments` may be SPLATTED and may be nothing else, and no
    command may run there but sc.exe, the pipeline it is read through and the
    script's own refusal. An indexed assignment is caught here as well as by the
    rebinding rule, because it is a use that is not a splat.
    """
    findings = []
    uses = as_list(tree["invokeScArgumentUses"])
    if not uses:
        return ["Invoke-Sc never mentions its own $Arguments, so whatever it hands the Service "
                "Control Manager comes from somewhere no plan describes"]
    for use in uses:
        if not use["splatted"]:
            findings.append("Invoke-Sc reaches into its own $Arguments other than by splatting "
                            "them at sc.exe, so the argument list can be changed after the plan "
                            "printed it and before the Service Control Manager sees it: %s"
                            % _clip(use["text"]))
    for name in as_list(tree["invokeScCommands"]):
        bare = os.path.splitext(name.strip("'\"").lower())[0]
        if bare not in INVOKE_SC_COMMANDS:
            findings.append("Invoke-Sc runs '%s', which can replace the value splatted at sc.exe "
                            "without naming $Arguments anywhere" % name)
    return findings


def _rebound_names(tree):
    """Every name a `*-Variable` command or the `Variable:` provider binds."""
    rebound = {}
    for row in as_list(tree["variableCommands"]):
        if row["target"]:
            rebound.setdefault(row["target"], row)
    return rebound


def audit_invocations_scope(tree, assignments):
    """Every finding that says the one definition can tell `-Plan` from a verb.

    `New-Plan` and the four verb clauses call the same function, which is what
    makes the printed argv evidence about the executed one -- but only while
    that function answers the same way to both. PowerShell resolves an
    unqualified `$Plan` inside `Get-ScInvocations` to the SCRIPT's `-Plan`
    switch, so the function can branch on which of its two callers is asking
    with no change at either call site and no assignment anywhere.

    The rule is therefore about what the function may READ, not about which
    names are forbidden: its own parameters and values it binds itself, and
    nothing else at all. W2-A5-R4 closed the one allowance that used to sit
    beside those two -- a script CONSTANT, a name assigned once at the top level
    from an expression that runs nothing. Four rulings in a row measured the
    same defect through that allowance: a constant is a name, a name can be
    bound, and each spelling of the binding needed its own rule. The §4 values
    this function used to read are literals in its body now, so the allowance
    buys nothing and its absence is what stops the next spelling. The five
    dynamic-scope automatics are still named individually so the finding can say
    which mechanism it refused, and a script parameter still gets its own
    sentence.
    """
    findings = []
    parameters = set(as_list(tree["invocationParameters"]))
    bound_here = set(name for name in as_list(tree["invocationAssigned"]) if name)
    rebound = _rebound_names(tree)
    script_parameters = set(as_list(tree["parameters"]))
    for use in as_list(tree["invocationVariableUses"]):
        name = use["name"]
        if name.lower() in SCOPE_FREE_VARIABLES or name in parameters or name in bound_here:
            continue
        if name in DYNAMIC_SCOPE_VARIABLES:
            findings.append("Get-ScInvocations reads $%s -- %s -- so the one definition can "
                            "return one argument list while -Plan is printing and another while "
                            "a verb is running: %s"
                            % (name, DYNAMIC_SCOPE_VARIABLES[name], _clip(use["text"])))
        elif name in script_parameters:
            findings.append("Get-ScInvocations reads the script parameter $%s, so the one "
                            "definition can answer -Plan and a verb differently: %s"
                            % (name, _clip(use["text"])))
        elif name in rebound:
            row = rebound[name]
            where = row["function"] or (("the %s clause" % row["clause"]) if row["clause"]
                                        else "the script body")
            findings.append("Get-ScInvocations reads $%s, and %s binds that name with '%s' "
                            "rather than by assignment, so the value the verb path gets need "
                            "not be the one -Plan printed: %s"
                            % (name, where, row["command"], _clip(row["text"])))
        else:
            findings.append("Get-ScInvocations reads $%s, which is neither one of its own "
                            "parameters nor a value it binds itself, so what it returns is not "
                            "fixed by the action it was asked for: %s"
                            % (name, _clip(use["text"])))
    for name in as_list(tree["invocationCommands"]):
        if name.strip("'\"").lower() not in GET_SC_INVOCATIONS_COMMANDS:
            findings.append("Get-ScInvocations runs '%s', which can read the caller's scope "
                            "without naming a variable this rule could refuse" % name)
    return findings


# The three automatics that ARE the session's variable table. None of them
# carries a value this script reads: they exist so code can look a name up and
# BIND it without writing it, which is the one thing a verb clause must not do
# to the constants `Get-ScInvocations` reads between the moment `-Plan` printed
# them and the moment sc.exe is handed the result. Each is named with what it
# reaches so a finding can say which mechanism it refused.
SCOPE_TABLE_VARIABLES = {
    "ExecutionContext": "the session's own variable table, whose PSVariable.Set binds a "
                        "script-scope name from a method call",
    "SessionState": "the same table reached directly, with the same Set",
    "PSCmdlet": "the cmdlet's invocation state, whose SessionState is that table again",
}

# The members every one of those routes passes through, whatever the object it
# is read off is called. `SCOPE_TABLE_VARIABLES` names three handles; this names
# the table's own surface, which is what a handle is looked up in order to
# reach. W2-A5-R4 measured why the distinction matters: the handle can be
# obtained without ever writing its name, and then no rule that reads variable
# nodes has anything to refuse.
SCOPE_TABLE_MEMBERS = {
    "SessionState": "the session state whose PSVariable table binds script-scope names",
    "SessionStateProxy": "the same state through a runspace's proxy",
    "PSVariable": "the variable table itself, whose Set binds a name from a method call",
    "GetVariable": "a read of that table by name",
    "SetVariable": "a write to that table by name",
    "GetVariableValue": "a read of that table by name",
    "SetVariableValue": "a write to that table by name",
}

# PowerShell member access is case-insensitive, so the audit reads the name the
# script wrote and looks it up by its lowered form.
SCOPE_TABLE_MEMBERS_LOWER = {name.lower(): what for name, what in SCOPE_TABLE_MEMBERS.items()}


def audit_scope_writes(tree, assignments):
    """Every finding that says a name can be bound without an assignment.

    `_script_constants` decides which names cannot depend on how the script was
    invoked, and `audit_invocations_scope` refuses a `Get-ScInvocations` that
    reads anything else. Both ask WHICH name a statement binds, and PowerShell
    has two shapes where that question has no answer in the text.

    The first is the session's variable table as an object:
    `$ExecutionContext.SessionState.PSVariable.Set('SERVICE_START_TYPE',
    'auto')` in the `register` clause binds a script constant with no
    assignment, no `*-Variable` command and no variable node naming the target
    -- W2-A5-R3 measured it leaving the suite at 25 PASS while `-Plan` printed
    `start= delayed-auto` and the verb path built `start= auto`. The name is a
    string argument there and could as easily be an expression, so the rule
    cannot be per-name: the mechanism itself is refused, everywhere, because
    this script has no use for any of the three automatics that reach it.

    The second is an assignment whose LEFT side reaches no variable at all --
    `(Get-Variable SERVICE_START_TYPE -Scope Script).Value = 'auto'`. That is an
    AssignmentStatementAst, so it is collected, but its root is empty and every
    rule keyed on a name skips it. A verb clause has no reason to assign to
    something the audit cannot name, so those are refused too.
    """
    findings = []
    for use in as_list(tree["scopeTableUses"]):
        name = use["name"]
        where = use["function"] or (("the %s clause" % use["clause"]) if use["clause"]
                                    else "the script body")
        findings.append("%s reaches $%s -- %s -- so it can rebind any script-scope name the one "
                        "definition reads without writing an assignment and without naming a "
                        "command this audit could refuse: %s"
                        % (where, name, SCOPE_TABLE_VARIABLES[name], _clip(use["text"])))
    # The third shape, and the one the two rules above are blind to for the same
    # reason as each other: the HANDLE need not be written. W2-A5-R4's plant
    # looks `$ExecutionContext` up by name -- `(Get-Variable -Name
    # ExecutionContext -ValueOnly)` -- so there is no variable node named
    # ExecutionContext for the loop above, no assignment, and no *-Variable
    # command binding anything. What it cannot avoid is going through the
    # table's own members, so those are refused wherever they appear and off
    # whatever receiver; a member named by an expression rather than by a
    # constant is refused too, because this audit cannot read what it would
    # reach.
    for use in as_list(tree["scopeTableMembers"]):
        where = use["function"] or (("the %s clause" % use["clause"]) if use["clause"]
                                    else "the script body")
        if use["computed"]:
            findings.append("%s reads a member named by an expression (%s) off %s, so what it "
                            "reaches is not fixed by the text and no rule here can refuse it by "
                            "name: %s" % (where, _clip(use["member"]), _clip(use["receiver"]),
                                          _clip(use["text"])))
            continue
        findings.append("%s reaches .%s -- %s -- off %s, so it can bind any script-scope name "
                        "from a method call, and the handle it read that member from need not "
                        "name the session anywhere: %s"
                        % (where, use["member"],
                           SCOPE_TABLE_MEMBERS_LOWER[use["member"].lower()],
                           _clip(use["receiver"]), _clip(use["text"])))
    for row in assignments:
        if row["function"] or row["clause"] not in VERBS or row["leftRoot"]:
            continue
        findings.append("the %s clause assigns to an expression that reaches no variable, so "
                        "the name it binds is not fixed by the text and no rule above can "
                        "refuse it by name: %s %s %s"
                        % (row["clause"], _clip(row["leftText"]), row["operator"],
                           _clip(row["rightText"])))
    return findings


def audit_function_definitions(tree):
    """Every finding that says the one definition is not the one that runs.

    Every rule about `Get-ScInvocations` reads the function this script DEFINES,
    and a `function` statement is not a declaration: it is executed, and it
    replaces whatever that name meant before. A verb clause carrying its own
    `function Get-ScInvocations { ... }` therefore rebinds the one definition
    itself, one statement before calling it -- `-Plan` has already exited by
    then, so it printed the original -- and neither the reads rule nor the
    literals it now returns has anything to say about it, because the body being
    audited is no longer the body being run.

    Found while measuring W2-A5-R4's plant rather than named by that ruling, and
    it is a different class from the constants that ruling closes: the name
    rebound is a FUNCTION, not a value the argv is built from. So every function
    is required to be defined once, at the top level -- this script nests none
    and needs none -- rather than the audit trying to decide which of two bodies
    a call reaches.
    """
    findings = []
    seen = {}
    for row in as_list(tree["functionDefinitions"]):
        seen[row["name"]] = seen.get(row["name"], 0) + 1
        where = row["function"] or (("the %s clause" % row["clause"]) if row["clause"] else "")
        if where:
            findings.append("%s defines '%s', so the body that name reaches when the verb runs "
                            "need not be the one -Plan printed from and the one this audit "
                            "read: %s" % (where, row["name"], _clip(row["text"])))
    for name, count in sorted(seen.items()):
        if count > 1:
            findings.append("'%s' is defined %d times, so which body a call reaches depends on "
                            "what has run before it" % (name, count))
    return findings


# A path naming one of the two drives the command table lives on, with or
# without the provider's separator and with or without the provider qualifier
# PowerShell also accepts (`Microsoft.PowerShell.Core\Function::name`). The `\`
# spelling is here because W2-A5-V5 measured it REDed by M05 alone -- as a
# machine-path SHAPE, which is one character away from silence -- and the
# W2-A5-R5 ruling requires M12 to own it.
COMMAND_TABLE_PATH = re.compile(r"^(?:[\w.]+\\)?(function|alias):", re.IGNORECASE)


def _where(row):
    """WHERE a statement sits, in the words the other findings use."""
    if row["function"]:
        return row["function"]
    if row["clause"]:
        return "the %s clause" % row["clause"]
    return "the script's top level"


def audit_command_table_writes(tree):
    """Every finding that says the NAME a call reaches can be rebound.

    `audit_function_definitions` above requires one `function` statement per
    name, at the top level -- and a `function` statement is one way to bind a
    command name, not the way. The audit already knows this about the VARIABLE
    table: an assignment, `Set-Variable`, the `Variable:` provider and
    `PSVariable.Set` are four spellings of one move and each has its own rule.
    The command table has the same three routes and W2-A5-V5 measured all of
    them, in the `register` clause one statement before the call, each leaving
    the suite at 25 PASS / 0 RED / 0 INERT while `-Plan register` printed
    `start= delayed-auto` and the verb path built `start= auto`:

      Set-Item  -Path Function:Get-ScInvocations -Value { ... }
      New-Item  -Path Function:Get-ScInvocations -Value { ... } -Force
      Set-Alias -Name Get-ScInvocations -Value Get-RogueInvocations

    So the rule refuses the MECHANISM rather than the three spellings. This
    script creates no item, defines no alias and reaches neither command-table
    drive as a variable, so every use of any of the three is refused -- and an
    item whose path this audit cannot READ is refused too, because a path built
    at run time names a drive no rule can attribute. That last clause is not
    theoretical: `$drive = 'Function:'` one line above the call was measured at
    25 PASS with the argv flipped, exactly like the three the ruling names.

    The alias family is refused whole rather than on the name it binds. The
    ruling's floor is "whose Name is Get-ScInvocations", and a rule written to
    that floor would be a rule about a spelling: an alias named `Invoke-Sc`
    diverts the same argv one call later, and a name assembled at run time
    could not be attributed at all.
    """
    findings = []
    for row in as_list(tree["commandTableItems"]):
        if not row["constant"]:
            findings.append("%s runs %s on an item whose path is not fixed by the text, so the "
                            "drive it binds cannot be read and no rule can refuse it by name: "
                            "%s" % (_where(row), row["command"], _clip(row["text"])))
        elif COMMAND_TABLE_PATH.match(row["target"].strip()):
            findings.append("%s binds a command name through the %s provider, so the body that "
                            "name reaches when the verb runs need not be the one -Plan printed "
                            "from and the one this audit read: %s"
                            % (_where(row), row["target"].strip().split(":")[0],
                               _clip(row["text"])))
    for row in as_list(tree["aliasCommands"]):
        findings.append("%s binds the alias '%s', and an alias is resolved BEFORE a function of "
                        "the same name, so the body that name reaches when the verb runs need "
                        "not be the one -Plan printed from and the one this audit read: %s"
                        % (_where(row), row["target"] or "(a name this audit cannot read)",
                           _clip(row["text"])))
    for row in as_list(tree["commandTableVariables"]):
        findings.append("%s reaches the command table as the variable $%s, which binds the same "
                        "name the plan was printed from without a function statement or a "
                        "command: %s" % (_where(row), row["name"], _clip(row["text"])))
    for row in as_list(tree["invocationOperators"]):
        if row["operator"] == "Dot":
            findings.append("%s dot-sources, which runs another file's function statements in "
                            "THIS scope, so the body the plan was printed from can be replaced "
                            "with no statement in this script binding that name: %s"
                            % (_where(row), _clip(row["text"])))
        else:
            findings.append("%s runs a command this audit cannot name, so every rule above -- "
                            "each of which reads a command NAME -- is blind to whatever it turns "
                            "out to be: %s" % (_where(row), _clip(row["text"])))
    for row in as_list(tree["moduleCommands"]):
        findings.append("%s runs %s, which imports a whole set of definitions and can put any of "
                        "them in front of the one this audit read: %s"
                        % (_where(row), row["command"], _clip(row["text"])))
    return findings


# The six §4 names the script still keeps at top level. `Get-ScInvocations` no
# longer reads any of them -- the argv is literals -- but `New-Plan` reports
# five of them as the plan document's own fields and the `register` clause
# quotes two in the note it writes the operator, so a clause that rebinds one
# still makes the EVIDENCE disagree with the call it describes. That is a
# smaller defect than a diverted argv and it is the same move, so it is refused
# here rather than left to be rediscovered: each of these must still be a script
# constant, whoever reads it.
#
# This rule is deliberately independent of what `Get-ScInvocations` reads.
# Until W2-A5-R4 every finding about these names was reached THROUGH that
# function's reads, so literalising the argv would have silently retired four
# measured plants along with the defect they demonstrate.
SERVICE_CONSTANTS = ("SERVICE_NAME", "SERVICE_DISPLAY_NAME", "SERVICE_DESCRIPTION",
                     "SERVICE_START_TYPE", "FAILURE_RESET_SECONDS", "FAILURE_ACTIONS")


def audit_service_constants(tree, assignments):
    """Every finding that says a §4 value can change while the script runs."""
    findings = []
    rebound = _rebound_names(tree)
    constants = _script_constants(assignments, rebound)
    for name in SERVICE_CONSTANTS:
        if name in constants:
            continue
        if name in rebound:
            row = rebound[name]
            where = row["function"] or (("the %s clause" % row["clause"]) if row["clause"]
                                        else "the script body")
            findings.append("$%s is a §4 value the plan document and the operator note report, "
                            "and %s binds it with '%s' rather than at the top level, so what "
                            "they report need not be what sc.exe was handed: %s"
                            % (name, where, row["command"], _clip(row["text"])))
            continue
        bindings = [row for row in assignments if row["leftRoot"] == name]
        elsewhere = [row for row in bindings if row["function"] or row["clause"]]
        if elsewhere:
            row = elsewhere[0]
            where = row["function"] or ("the %s clause" % row["clause"])
            findings.append("$%s is a §4 value the plan document and the operator note report, "
                            "and %s binds it a second time, so what they report need not be "
                            "what sc.exe was handed: %s %s %s"
                            % (name, where, row["leftText"], row["operator"],
                               _clip(row["rightText"])))
        elif len(bindings) != 1:
            findings.append("$%s is a §4 value the plan document and the operator note report, "
                            "and it has %d top-level bindings rather than one"
                            % (name, len(bindings)))
        else:
            findings.append("$%s is a §4 value the plan document and the operator note report, "
                            "and its one binding is not a fixed expression: %s"
                            % (name, _clip(bindings[0]["rightText"])))
    return findings


# What a verb clause may do with the invocation list the dataflow walk follows:
# bind it once, iterate it, and read it into `Invoke-Sc`. Everything else --
# `$invocations[0].arguments.SetValue('auto', 5)`, an `.Add`, a `[array]` helper
# taking it by reference -- is a way to change the argv between the plan and the
# call, and none of them is an assignment.
CLAUSE_USE_CONTEXTS = ("assignment-left", "foreach-variable", "foreach-condition",
                       "command:Invoke-Sc")


def audit_clause_uses(tree, guarded):
    """Every finding that says a verb clause touched its argv some other way.

    `_trace_arguments` walks BINDINGS: it asks what defined the value a clause
    hands `Invoke-Sc`, and it is complete about that. It is silent about a
    statement that changes the object that value points at without binding
    anything, which is exactly the shape the ruling's P3A used inside
    `Invoke-Sc` and which reads the same one level out, in the clause. So for
    each name the walk actually followed, this requires every OTHER use of that
    name in the same clause to be one of the three the walk already accounts
    for.
    """
    findings = []
    for use in as_list(tree["clauseVariableUses"]):
        if use["name"] not in guarded.get(use["clause"], ()):
            continue
        if use["context"] in CLAUSE_USE_CONTEXTS:
            continue
        findings.append("the %s clause reaches into $%s (%s) outside the binding, the foreach "
                        "and the Invoke-Sc call the audit follows, so what the Service Control "
                        "Manager is handed need not be what the plan printed: %s"
                        % (use["clause"], use["name"], use["context"], _clip(use["text"])))
    return findings


def audit_binary_path(tree, assignments):
    """Every finding that says `binPath=` can differ from the one -Plan printed.

    `Get-ScInvocations` puts two things in `sc.exe create`: the start type,
    which is a constant, and the binary path, which is a string the script body
    builds once and passes to that function BY NAME -- once through `New-Plan`
    while `-Plan` is printing, and once from the register clause while the verb
    is running. Nothing above reads that argument, so rebinding the name between
    those two call sites diverts `binPath=` with neither call site changing and
    with the plan still printing the original.

    So the argument must be a bare variable at every call site; the two the
    script body makes must name the same one; nothing may bind that name inside
    a clause, inside a function or through `Set-Variable`; and every binding of
    it must run BEFORE the `New-Plan` call, which is what makes the printed
    document a claim about the value the verb goes on to use.
    """
    findings = []
    rows = as_list(tree["binaryPathArguments"])
    if not rows:
        return ["nothing hands Get-ScInvocations a -BinaryPath, so `binPath=` is not the path "
                "this script resolved"]
    for row in rows:
        if not row["root"] or row["text"] != "$" + row["root"]:
            findings.append("%s is given -BinaryPath %s rather than a bare variable, so the "
                            "value can be rewritten at the call site: %s"
                            % (row["command"], _clip(row["text"]), _clip(row["commandText"])))
    body = [row for row in rows if not row["function"] and row["root"]]
    roots = sorted(set(row["root"] for row in body))
    if len(roots) > 1:
        findings.append("the script body hands -BinaryPath %s to different commands, so the "
                        "document and the verb describe two values"
                        % ", ".join("$" + name for name in roots))
    plan_calls = [row for row in body if row["command"] == "New-Plan"]
    if not plan_calls:
        findings.append("no New-Plan call carries a -BinaryPath, so the plan's binaryPath is "
                        "not the one the register clause uses")
    targets = set(row["target"] for row in as_list(tree["variableCommands"]) if row["target"])
    for name in roots:
        for binding in [row for row in assignments if row["leftRoot"] == name]:
            where = binding["function"] or (("the %s clause" % binding["clause"])
                                            if binding["clause"] else "")
            if where:
                findings.append("$%s is bound in %s, so the binary path the verb hands sc.exe "
                                "need not be the one -Plan printed: %s %s %s"
                                % (name, where, binding["leftText"], binding["operator"],
                                   _clip(binding["rightText"])))
            elif plan_calls and binding["startOffset"] > min(row["startOffset"]
                                                            for row in plan_calls):
                findings.append("$%s is bound after the New-Plan call that prints it, so the "
                                "document describes a value the verb has already replaced: "
                                "%s %s %s" % (name, binding["leftText"], binding["operator"],
                                              _clip(binding["rightText"])))
        if name in targets:
            findings.append("$%s is bound by a variable command rather than by assignment, so "
                            "the binary path can be replaced between the plan and the call"
                            % name)
    return findings


def _trace_arguments(verb, call, clause_assignments, clause_foreaches):
    """Follow one Invoke-Sc `-Arguments` expression back to what defines it.

    Returns findings, empty when the expression reaches Get-ScInvocations for
    this verb and nothing else has touched it inside the clause.
    """
    root = call["argumentsRoot"]
    seen = []
    if not root:
        return (["the %s clause hands Invoke-Sc an -Arguments expression that reaches no "
                 "variable: %s" % (verb, _clip(call["argumentsText"]))], seen)
    while True:
        if root in seen:
            return (["the %s clause defines $%s in terms of itself" % (verb, root)], seen)
        seen.append(root)
        bindings = [row for row in clause_assignments if row["leftRoot"] == root]
        loops = [row for row in clause_foreaches if row["variable"] == root]
        if len(bindings) + len(loops) != 1:
            return (["$%s reaches Invoke-Sc in the %s clause with %d definitions in that clause, "
                    "so no single one owns what the Service Control Manager is handed"
                    % (root, verb, len(bindings) + len(loops))], seen)
        if loops:
            nxt = loops[0]["conditionRoot"]
            if not nxt:
                return (["the %s clause iterates an expression that reaches no variable: %s"
                        % (verb, _clip(loops[0]["conditionText"]))], seen)
            root = nxt
            continue
        binding = bindings[0]
        commands = as_list(binding["rightCommands"])
        if commands != ["Get-ScInvocations"]:
            return (["the %s clause builds its own sc.exe argument list rather than reading the "
                    "one definition: $%s = %s" % (verb, root, _clip(binding["rightText"]))], seen)
        if binding["rightHasBinary"]:
            return (["the %s clause extends what Get-ScInvocations returned: $%s = %s"
                    % (verb, root, _clip(binding["rightText"]))], seen)
        if binding["operator"] != "Equals":
            return (["the %s clause binds $%s with %s, so the one definition is not the whole "
                    "value" % (verb, root, binding["operator"])], seen)
        if binding["action"].strip("'\"") != verb:
            return (["the %s clause reads Get-ScInvocations -Action %s, so it performs a verb "
                    "other than the one -Plan would describe"
                    % (verb, binding["action"] or "(nothing)")], seen)
        return ([], seen)


def audit_one_definition(tree):
    """Every finding that says the verbs and `-Plan` are not the same claim.

    This walks the script's dataflow rather than its text. For each verb clause
    it takes the expression that clause passes to `Invoke-Sc` as `-Arguments`,
    reduces it to the variable it reaches into, follows that variable back
    through the clause's `foreach` iterators to the assignment that binds it,
    and requires that assignment to be a call to the one function `New-Plan`
    also reads, for the verb the clause actually is. It then requires
    `Invoke-Sc` to hand sc.exe exactly the parameter it was given -- unmodified
    and splatted alone -- and requires that no other place in the script reaches
    sc.exe at all, except `Get-ServiceRecord`'s read-only query.

    A verb that builds its own list is off that path at the assignment; an
    Invoke-Sc that grows tokens is off it at the splat; and a clause that calls
    sc.exe directly is off it at the call site. None of the three can be
    reached by editing a line that still reads `-Arguments $invocation`.

    Two further questions are asked by `audit_invoke_sc_arguments` and
    `audit_invocations_scope`, because the walk above cannot ask either. It
    reads the SHAPE of the call and of the assignments around it, so it is
    silent about a mutation of `$Arguments` that is neither -- and it reads WHO
    calls `Get-ScInvocations`, never what that function is allowed to see, so it
    is silent about a body that can tell `-Plan` from a verb.
    """
    findings = []
    clauses = tree["verbClauses"]
    if sorted(clauses) != sorted(VERBS):
        findings.append("the verb switch has clauses %s" % sorted(clauses))
    if sorted(tree["invocationClauses"]) != sorted(VERBS):
        findings.append("Get-ScInvocations defines %s" % sorted(tree["invocationClauses"]))
    for required in ("Get-ScInvocations", "Invoke-Sc", "New-Plan", "Get-ServiceRecord"):
        if required not in tree["functions"]:
            findings.append("%s does not exist" % required)
    if findings:
        # The shape every join below assumes is already gone; more findings
        # derived from it would describe the audit, not the script.
        return _unique(findings)

    assignments = as_list(tree["assignments"])
    foreaches = as_list(tree["foreaches"])
    invoke_calls = as_list(tree["invokeScCalls"])

    # 1. Each verb's argument list comes from Get-ScInvocations, for that verb.
    guarded = {}
    for verb in VERBS:
        calls = [row for row in invoke_calls if not row["function"] and row["clause"] == verb]
        if not calls:
            findings.append("the %s clause calls Invoke-Sc nowhere, so whatever it asks of the "
                            "Service Control Manager does not go through the one definition"
                            % verb)
            continue
        clause_assignments = [row for row in assignments
                              if not row["function"] and row["clause"] == verb]
        clause_foreaches = [row for row in foreaches
                            if not row["function"] and row["clause"] == verb]
        for call in calls:
            if not call["named"]:
                findings.append("the %s clause calls Invoke-Sc without a named -Arguments: %s"
                                % (verb, _clip(call["text"])))
                continue
            traced, roots = _trace_arguments(verb, call, clause_assignments,
                                             clause_foreaches)
            findings += traced
            guarded.setdefault(verb, set()).update(roots)

    # 2. Invoke-Sc passes that list to sc.exe unchanged, and nothing else runs sc.exe.
    sc_calls = as_list(tree["scCalls"])
    if not sc_calls:
        findings.append("nothing in the script reaches sc.exe, so the verbs perform no "
                        "registration at all")
    for call in sc_calls:
        elements = as_list(call["elements"])
        if call["function"] == "Invoke-Sc":
            if len(elements) != 2 or as_list(call["splatted"]) != ["Arguments"]:
                findings.append("Invoke-Sc hands sc.exe %d element(s) rather than its own "
                                "$Arguments splatted alone, so the Service Control Manager sees "
                                "tokens no plan printed: %s" % (len(elements), _clip(call["text"])))
        elif call["function"] == "Get-ServiceRecord":
            if elements != ["sc.exe", "query", SERVICE_NAME_VARIABLE]:
                findings.append("Get-ServiceRecord's sc.exe call is no longer the read-only "
                                "query: %s" % _clip(call["text"]))
        else:
            where = call["function"] or (("the %s clause" % call["clause"]) if call["clause"]
                                         else "the script body")
            findings.append("%s reaches sc.exe outside Invoke-Sc, where no plan describes it: %s"
                            % (where, _clip(call["text"])))
    for row in assignments:
        if row["function"] == "Invoke-Sc" and row["leftRoot"] == "Arguments":
            findings.append("Invoke-Sc rebinds its own $Arguments before sc.exe sees them: "
                            "%s %s %s" % (row["leftText"], row["operator"],
                                          _clip(row["rightText"])))
    # ...and nothing else in the clause reaches the value on its way there.
    findings += audit_clause_uses(tree, guarded)

    # ...and nothing reaches that parameter before the splat by any other shape.
    findings += audit_invoke_sc_arguments(tree)

    # 2c. `binPath=` is the same string the plan printed.
    findings += audit_binary_path(tree, assignments)

    # 2b. The one definition answers the action it was asked for and nothing else.
    findings += audit_invocations_scope(tree, assignments)

    # ...and no clause can rebind what that function reads without an assignment.
    findings += audit_scope_writes(tree, assignments)

    # 2d. The §4 values the plan document reports beside that argv are constants
    #     too, whether or not the one definition reads any of them.
    findings += audit_service_constants(tree, assignments)

    # 2e. ...and the one definition is a function no clause can redefine.
    findings += audit_function_definitions(tree)

    # ...and no statement rebinds the NAME that function is reached by, through
    #     either of the two drives the command table lives on or through an alias.
    findings += audit_command_table_writes(tree)

    # 3. The plan document describes that same function, for the action asked of it.
    fields = [row for row in as_list(tree["planFields"]) if row["key"] == "scInvocations"]
    if len(fields) != 1:
        findings.append("New-Plan states scInvocations %d time(s)" % len(fields))
    else:
        root = fields[0]["valueRoot"]
        bindings = [row for row in assignments
                    if row["function"] == "New-Plan" and row["leftRoot"] == root]
        if not root:
            findings.append("New-Plan's scInvocations reaches no variable: %s"
                            % _clip(fields[0]["valueText"]))
        elif len(bindings) != 1:
            findings.append("$%s has %d definitions in New-Plan, so the plan's scInvocations is "
                            "not one value" % (root, len(bindings)))
        else:
            commands = as_list(bindings[0]["rightCommands"])
            if not commands or commands[0] != "Get-ScInvocations":
                findings.append("New-Plan's scInvocations does not begin at Get-ScInvocations: "
                                "%s" % _clip(bindings[0]["rightText"]))
            elif bindings[0]["action"] != "$Action":
                findings.append("New-Plan reads Get-ScInvocations -Action %s rather than the "
                                "action it was asked to describe"
                                % (bindings[0]["action"] or "(nothing)"))
    return _unique(findings)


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
        tree = ast_query(work, SCRIPT)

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

    # --- M12: one definition of the SCM calls ---------------------------------
    if selected("M12"):
        findings = audit_one_definition(tree)
        if findings:
            # Ordered before the INERT-proof deliberately. A planted script is
            # a script whose text has moved, so the proof's own anchors may no
            # longer apply to it; reporting INERT there would turn a detection
            # into a shrug.
            report.record("M12", "RED", "; ".join(findings[:3]))
        else:
            # The INERT-proof: the two rebindings W2-A5-R1 measured passing V1
            # and the two W2-A5-R2 measured passing V2, applied to the REAL
            # script's bytes and audited by the functions above. Each must
            # produce at least one finding on its own, or this rule has stopped
            # owning the property and says so. Deleting any one of the four new
            # or old checks therefore turns M12 INERT rather than leaving the
            # suite green.
            blind = []
            for label, mutation in M12_PLANTS:
                planted_text, applied = mutate(read_text(SCRIPT), mutation)
                if not all(applied):
                    blind.append("%s can no longer be planted (%s), so the rule is unmeasured "
                                 "rather than sound"
                                 % (label, ", ".join("%dx" % n for n in applied)))
                    continue
                directory = os.path.join(work, "M12")
                os.makedirs(directory, exist_ok=True)
                planted_path = os.path.join(directory, "%d.ps1" % (len(blind) + 1))
                with open(planted_path, "w", encoding="utf-8", newline="\n") as handle:
                    handle.write(planted_text)
                if not audit_one_definition(ast_query(work, planted_path)):
                    blind.append("%s is not detected" % label)
            if blind:
                report.record("M12", "INERT", "; ".join(blind))
            else:
                report.record("M12", "PASS",
                              "every -Arguments the four verbs hand Invoke-Sc traces back, "
                              "through the clause's own foreach, to one Get-ScInvocations call "
                              "for that same verb; Invoke-Sc hands sc.exe that parameter "
                              "splatted alone and rebinds it nowhere; nothing else in the "
                              "script reaches sc.exe but the read-only query; and New-Plan's "
                              "scInvocations begins at the same function for the action it was "
                              "asked to describe. Inside Invoke-Sc, $Arguments is splatted and "
                              "never otherwise reached, and no command runs beside sc.exe; "
                              "every §4 token in that argv is a literal in Get-ScInvocations, "
                              "which reads its own two parameters and nothing else at all, so "
                              "there is no script-scope name left for a verb clause to bind "
                              "between the document and the call; the six §4 constants the plan "
                              "document and the operator note still report are each bound once, "
                              "at the top level, and nowhere else; and no clause reaches the "
                              "session's variable table -- by naming one of its three "
                              "automatics, through the Variable: provider, through an "
                              "assignment naming no variable, through a scope-qualified "
                              "spelling, or by reading the table's own members off a handle it "
                              "looked up rather than wrote; every function is defined once "
                              "and at the top level, and no statement anywhere in the script "
                              "rebinds the NAME that function is reached by -- no item on the "
                              "Function: or Alias: drive in any spelling of the path, by the "
                              "item family or the content family, none on a path built at run "
                              "time, no alias at all, no drive-qualified variable, and no call "
                              "operator running a command this audit cannot name, no dot-source "
                              "and no module import -- so no clause "
                              "can put its own body behind the name "
                              "the plan was printed from -- so the plan is the argv, "
                              "and every one of the %d measured plants is detected on the real "
                              "bytes" % len(M12_PLANTS))

    # --- M13: no repair -------------------------------------------------------
    if selected("M13"):
        register = clause_code(tree["verbClauses"].get("register", ""))
        findings = []
        guard = re.search(r"if \(\$null -ne \$existing\) \{\s*\n\s*Deny 'register'", register)
        if not guard:
            findings.append("register does not refuse an already-registered service first")
        else:
            create = register.find("Invoke-Sc")
            if create >= 0 and guard.start() > create:
                findings.append("the already-registered refusal comes after the first sc.exe call")
        if not re.search(r"already registered", tree["verbClauses"].get("register", "")):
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
        register = clause_code(tree["verbClauses"].get("register", ""))
        findings = []
        for pattern, what in ((r"'delete'", "an sc.exe delete argument"),
                              (r"Remove-Service", "Remove-Service"),
                              (r"Remove-Item", "Remove-Item"),
                              (r"Directory\]::Delete", "a directory delete"),
                              (r"File\]::Delete", "a file delete")):
            if scan_for(register, pattern):
                findings.append("register undoes its own work with %s" % what)
        if "has no rollback" not in tree["verbClauses"].get("register", ""):
            findings.append("the partial-registration refusal does not say there is no rollback")
        if not re.search(r"WAS created", tree["verbClauses"].get("register", "")):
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

    # --- M15: no ARP entry, no installer engine, no machine-wide write --------
    if selected("M15"):
        patterns = {
            "an Add/Remove Programs entry":
                r"(CurrentVersion\\Uninstall|Uninstall\\\{|DisplayVersion|UninstallString)",
            "an installer engine": r"(msiexec|Win32_Product|Start-Msi|\.msi\b)",
            # A machine-wide WRITE, not a mention of one: the plan document
            # names ServicesPipeTimeout in order to record that it is NOT
            # written, and a rule that could not tell the two apart would have
            # to be loosened until it missed the write.
            "a registry write":
                r"(New-ItemProperty|Set-ItemProperty|New-Item\s+-Path\s+'?HKLM|reg(\.exe)?\s+add|"
                r"HKLM:|Registry::)",
        }
        planted = ("New-ItemProperty -Path 'HKLM:\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion"
                   "\\Uninstall\\Tesserafin' -Name UninstallString -Value 'msiexec /x'\n"
                   "Set-ItemProperty -Path 'Registry::HKEY_LOCAL_MACHINE\\SYSTEM\\CurrentControlSet"
                   "\\Control' -Name ServicesPipeTimeout -Value 120000\n")
        blind = [what for what, pattern in patterns.items() if not scan_for(planted, pattern)]
        findings = []
        for what, pattern in patterns.items():
            hits = scan_for(code, pattern)
            if hits:
                findings.append("%s: %s" % (what, hits[:2]))
        if blind:
            report.record("M15", "INERT", "these scanners detect no planted violation: %s"
                          % ", ".join(sorted(blind)))
        elif findings:
            report.record("M15", "RED", "; ".join(findings[:3]))
        else:
            report.record("M15", "PASS",
                          "no Uninstall key, no installer engine and no machine-wide registry "
                          "write anywhere in the executable text; §4's 120 s ServicesPipeTimeout "
                          "is machine-wide and appears only as a recorded deferral to W3's MSI")

    # --- M16: no second copy of the server, and nothing fetched ---------------
    if selected("M16"):
        patterns = {
            "a copy of the tree":
                r"(Copy-Item|robocopy|xcopy|File\]::Copy|Directory\]::Move|Move-Item|"
                r"Expand-Archive|Compress-Archive)",
            "a network fetch":
                r"(Invoke-WebRequest|Invoke-RestMethod|Start-BitsTransfer|curl\b|wget\b|"
                r"WebClient|HttpClient)",
            "arbitrary execution": r"(Invoke-Expression|iex\b|\[scriptblock\]::Create)",
        }
        planted = ("Copy-Item -Path $exe -Destination $env:ProgramFiles\n"
                   "Invoke-WebRequest -Uri https://example.invalid -OutFile x\n"
                   "Invoke-Expression $payload\n")
        blind = [what for what, pattern in patterns.items() if not scan_for(planted, pattern)]
        findings = []
        for what, pattern in patterns.items():
            hits = scan_for(code, pattern)
            if hits:
                findings.append("%s: %s" % (what, hits[:2]))
        if blind:
            report.record("M16", "INERT", "these scanners detect no planted violation: %s"
                          % ", ".join(sorted(blind)))
        elif findings:
            report.record("M16", "RED", "; ".join(findings[:3]))
        else:
            report.record("M16", "PASS",
                          "the service runs the tesserafin.exe already in the directory; nothing "
                          "is copied to a second location, nothing is downloaded and nothing is "
                          "evaluated, so there is no second tree that can drift from this one")

    # --- M17: remove refuses a running service and deletes no file ------------
    if selected("M17"):
        remove = clause_code(tree["verbClauses"].get("remove", ""))
        raw = tree["verbClauses"].get("remove", "")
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

    # --- M19: the assembler stages it and pins its digest ---------------------
    if selected("M19"):
        findings = []
        requirements = (
            (r"\$SERVICE_SCRIPT_NAME = 'tesserafin-server-service\.ps1'",
             "the frozen relative path as a constant"),
            (r"\$serviceScript = \[System\.IO\.Path\]::Combine\(\$repo, 'ci', 'windows', 'w2', "
             r"\$SERVICE_SCRIPT_NAME\)",
             "the script read from the checkout"),
            (r"\[System\.IO\.File\]::Copy\(\$serviceScript, \$stagedServiceScript, \$false\)",
             "the script staged into the package root"),
            (r"\$serviceScriptDigest = Get-Sha256 \$stagedServiceScript",
             "the digest taken from the STAGED copy"),
            (r"serviceScript = \[ordered\]@\{", "a provenance record for it"),
            (r"sha256 = \$serviceScriptDigest", "its digest in the provenance manifest"),
            (r"relativePath = \$SERVICE_SCRIPT_NAME", "its relative path in the manifest"),
        )
        for pattern, what in requirements:
            if not re.search(pattern, assembler_code):
                findings.append("the assembler does not carry %s" % what)
        # It is STAGED, never run: §6 makes it a convenience, not a step.
        for pattern, what in ((r"&\s*\$serviceScript", "runs the service script"),
                              (r"&\s*\$stagedServiceScript", "runs the staged service script"),
                              (r"\bsc\.exe\b", "reaches the Service Control Manager")):
            if scan_for(assembler_code, pattern):
                findings.append("the assembler %s" % what)
        planted = "        serviceScript = [ordered]@{\n            sha256 = $serviceScriptDigest\n"
        if not re.search(r"sha256 = \$serviceScriptDigest", planted):
            report.record("M19", "INERT", "the provenance scanner does not detect a planted row")
        elif findings:
            report.record("M19", "RED", "; ".join(findings[:3]))
        else:
            report.record("M19", "PASS",
                          "the assembler stages ci/windows/w2/%s at the top level of the package "
                          "directory, hashes the STAGED copy, and records that digest and its "
                          "relative path in the provenance manifest; it never runs it"
                          % FROZEN_RELATIVE_PATH)

    # --- M20: the packed archive carries it, at that path ---------------------
    if selected("M20"):
        report_m20 = _pack_control(work, report)
        del report_m20

    # --- M21: F18 still REDs any other new .ps1 -------------------------------
    if selected("M21"):
        findings = []
        module = _load_a1_controls()
        if module is None:
            findings.append("ci/windows/w2/ffmpeg-consume-controls.py could not be read")
        else:
            entries = sorted(os.listdir(HERE))
            if module.w2_directory_findings(entries):
                findings.append("F18 already REDs the accepted directory: %s"
                                % module.w2_directory_findings(entries))
            for planted in ("ffmpeg-consume.ps1", "tesserafin-server-service2.ps1",
                            "consume-web-payload-copy.ps1"):
                if not module.w2_directory_findings(entries + [planted]):
                    findings.append("F18 does not RED a planted %s" % planted)
            if FROZEN_RELATIVE_PATH not in entries:
                findings.append("the service script is not in ci/windows/w2 at all")
        if findings:
            report.record("M21", "RED", "; ".join(findings[:3]))
        else:
            report.record("M21", "PASS",
                          "F18's allowlist now continues on %s by exact name and on nothing "
                          "else; a planted ffmpeg-consume.ps1, a near-miss of this slice's own "
                          "name and a near-miss of the Web consumer's are each still REDed"
                          % FROZEN_RELATIVE_PATH)

    # --- M22: the doc ---------------------------------------------------------
    if selected("M22"):
        findings = []
        if not os.path.isfile(DOC):
            findings.append("docs/distribution/W2-A5-service-script.md does not exist")
        else:
            doc = read_text(DOC)
            for needle, what in (
                    (FROZEN_RELATIVE_PATH, "the frozen relative path"),
                    ("register", "the register verb"), ("start", "the start verb"),
                    ("stop", "the stop verb"), ("remove", "the remove verb"),
                    ("not a second installer", "that it is not a second installer"),
                    ("no repair", "that there is no repair"),
                    ("no rollback", "that there is no rollback"),
                    ("Add/Remove Programs", "that there is no ARP entry"),
                    ("is not hosted evidence", "that an SCM start is not hosted evidence"),
                    (".reefin", "that the .reefin rename is not done"),
                    ("W2 is not accepted", "that W2 is not accepted"),
                    ("W2-A5", "the slice it belongs to"),
                    ("#256", "the tracker")):
                if needle not in doc:
                    findings.append("the doc does not state %s" % what)
            for forbidden in ("W2 is accepted", "W2 accepted", "the .reefin rename is done"):
                if forbidden in doc:
                    findings.append("the doc claims %r" % forbidden)
        if findings:
            report.record("M22", "RED", "; ".join(findings[:3]))
        else:
            report.record("M22", "PASS",
                          "the doc names the frozen path and the four verbs, states each "
                          "non-goal §6 requires, says an SCM start is not hosted evidence, and "
                          "claims neither the .reefin rename nor W2 acceptance")

    # --- M23: the frozen files ------------------------------------------------
    if selected("M23"):
        findings = []
        for relative, pinned in sorted(FROZEN_PINS.items()):
            path = os.path.join(REPO_ROOT, relative)
            if not os.path.isfile(path):
                findings.append("%s is missing" % relative)
                continue
            actual = sha256_file(path)
            if actual != pinned:
                findings.append("%s is %s, the pin is %s" % (relative, actual[:16], pinned[:16]))
        probe = os.path.join(work, "M23-probe")
        shutil.copyfile(os.path.join(REPO_ROOT, "ci/windows/w2/pkg-tree-digest.py"), probe)
        with open(probe, "a", encoding="utf-8") as handle:
            handle.write("\n# one added byte\n")
        if sha256_file(probe) == FROZEN_PINS["ci/windows/w2/pkg-tree-digest.py"]:
            report.record("M23", "INERT", "the content pin does not distinguish a change")
        elif findings:
            report.record("M23", "RED", "; ".join(findings[:3]))
        else:
            report.record("M23", "PASS",
                          "all %d accepted W2 files this slice may not touch are byte-identical "
                          "to their pins" % len(FROZEN_PINS))


def _load_a1_controls():
    """W2-A1's controls, imported so F18's OWN allowlist function is measured.

    A copy of the rule written here would prove that this file agrees with
    itself. Importing is what makes M21 a statement about F18.
    """
    try:
        spec = importlib.util.spec_from_file_location("w2a1_controls", A1_CONTROLS)
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return module
    except Exception:  # pragma: no cover - reported as a RED by the caller
        return None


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
    paths = [SCRIPT, ASSEMBLER, A1_CONTROLS, DOC, W0_DOC, os.path.abspath(__file__)]
    paths += [os.path.join(REPO_ROOT, relative) for relative in FROZEN_PINS]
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
