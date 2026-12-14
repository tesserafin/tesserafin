"""The git tree id of a set of files, computed without git.

win-x64 proves that the FFmpeg source in its corresponding-source archive is
exactly the pinned fork commit by recomputing that commit's tree id from the
archive. Linux does the same with `git write-tree` (ci/ffmpeg/verify-closure.sh),
but on Windows the file modes in the archive are not git's: NTFS has no execute
bit and MSYS2 infers one from a shebang, so `configure` reads as 755 while
`tests/ref/fate/matroska-lcevc-av1-itut-t35` (100755 in git, no shebang) reads as
644. So the content comes from the archive and the modes from the list of
executable paths package.py records from the pinned checkout. That list cannot be
used to fake a match: the tree id commits to both content and modes, so only the
true list reproduces the pinned id.
"""

from __future__ import annotations

import hashlib
from typing import Iterable

REGULAR = "100644"
EXECUTABLE = "100755"


def _object_id(kind: str, payload: bytes) -> bytes:
    return hashlib.sha1(kind.encode() + b" " + str(len(payload)).encode() + b"\0" + payload).digest()


def blob_id(data: bytes) -> bytes:
    return _object_id("blob", data)


def tree_id(files: Iterable[tuple[str, str, bytes]]) -> str:
    """`files` is (posix path relative to the tree root, git mode, blob id)."""
    root: dict = {}
    for path, mode, blob in files:
        parts = path.split("/")
        node = root
        for part in parts[:-1]:
            node = node.setdefault(part, {})
            if not isinstance(node, dict):
                raise ValueError(f"{path}: a file and a directory share a name")
        if parts[-1] in node:
            raise ValueError(f"{path} appears twice")
        node[parts[-1]] = (mode, blob)

    def write(node: dict) -> bytes:
        # git orders a tree's entries by name, comparing a subtree's name as if
        # it ended in "/".
        def key(name: str) -> bytes:
            return name.encode() + (b"/" if isinstance(node[name], dict) else b"")
        payload = b""
        for name in sorted(node, key=key):
            value = node[name]
            if isinstance(value, dict):
                mode, oid = "40000", write(value)
            else:
                mode, oid = value
            payload += mode.encode() + b" " + name.encode() + b"\0" + oid
        return _object_id("tree", payload)

    return write(root).hex()
