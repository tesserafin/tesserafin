#!/usr/bin/env python3
"""Remove the debug instructions from a SPIR-V module, in place.

FFmpeg 9.1 compiles its Vulkan shaders at build time and embeds the SPIR-V in
the binary. glslang names every function in the module (OpName), and the name of
a function taking an array whose size is a specialisation-constant expression
carries the ADDRESS of that expression's node: glslang/MachineIndependent/
SymbolTable.cpp writes `snprintf(buf, maxSize, "s%p", arraySizes->getDimNode(i))`.
With address-space randomisation that address differs on every run, so two
builds of the same source embed different shaders and the runtime is not
reproducible (#340: the FFV1 Vulkan encoder's `put_isymbol(struct-RCStates-u1
[s0x558912c]1;...)`).

glslang's own `-g0` would strip them, but this glslang aborts on it ("Invalid
opcode: 331"). Nothing reads the names at run time: FFmpeg binds descriptors by
set and binding and enters through OpEntryPoint, which is not a debug
instruction. So the debug section is dropped here, which is also what makes the
embedded shaders independent of whatever else glslang chooses to name.

Usage: spirv-strip-debug.py <module.spv>
"""

from __future__ import annotations

import struct
import sys

MAGIC = 0x07230203
HEADER_WORDS = 5
# The debug instructions of the SPIR-V logical layout (sections 7a-7c), plus the
# line-information instructions that may appear in function bodies.
DEBUG_OPCODES = {
    2,    # OpSourceContinued
    3,    # OpSource
    4,    # OpSourceExtension
    5,    # OpName
    6,    # OpMemberName
    7,    # OpString
    8,    # OpLine
    317,  # OpNoLine
    330,  # OpModuleProcessed
}


def strip(module: bytes) -> bytes:
    if len(module) % 4 or len(module) < HEADER_WORDS * 4:
        raise ValueError("not a SPIR-V module: length is not a whole number of words")
    (magic,) = struct.unpack_from("<I", module, 0)
    if magic != MAGIC:
        raise ValueError(f"not a little-endian SPIR-V module: magic {magic:#010x}")
    words = struct.unpack(f"<{len(module) // 4}I", module)
    out = list(words[:HEADER_WORDS])
    i = HEADER_WORDS
    while i < len(words):
        count, opcode = words[i] >> 16, words[i] & 0xFFFF
        if count == 0 or i + count > len(words):
            raise ValueError(f"malformed instruction at word {i}")
        if opcode not in DEBUG_OPCODES:
            out.extend(words[i:i + count])
        i += count
    return struct.pack(f"<{len(out)}I", *out)


def main(argv: list[str]) -> int:
    if len(argv) != 2:
        print(__doc__.strip().splitlines()[-1], file=sys.stderr)
        return 2
    path = argv[1]
    with open(path, "rb") as f:
        module = f.read()
    with open(path, "wb") as f:
        f.write(strip(module))
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv))
