#!/usr/bin/env bash
# Rigenera i motori Windows di pacchetto/windows/motore da Linux, con MinGW-w64
# (Ubuntu: sudo apt install gcc-mingw-w64-x86-64-posix): gli stessi flag del
# Makefile di Colibri per MinGW, OpenMP collegato statico, nessuna DLL oltre a
# quelle di sistema. Due versioni: AVX2 (x86-64-v3, i kernel veloci) e base
# (x86-64-v2, per i processori senza AVX2). Uso: compila-motore.sh COMMIT
set -euo pipefail
COMMIT="${1:?commit di colibri-gemma}"
QUI="$(cd "$(dirname "$0")" && pwd)"
CC="${CC:-x86_64-w64-mingw32-gcc-posix}"
tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT
git -C "$tmp" init -q
git -C "$tmp" fetch -q --depth 1 https://github.com/PaoloPasianot/colibri-gemma "$COMMIT"
git -C "$tmp" checkout -q FETCH_HEAD
for v in avx2:x86-64-v3 base:x86-64-v2; do
    nome="${v%%:*}"; arch="${v#*:}"
    "$CC" -D_FILE_OFFSET_BITS=64 -O3 -march="$arch" -fopenmp -Wall -Wextra -Wno-unused-parameter \
        -Wno-misleading-indentation -Wno-unused-function "$tmp/c/gemma4.c" -o "$QUI/motore/gemma4-$nome.exe" \
        -lm -fopenmp -static -lpsapi
done
printf '%s\n' "$COMMIT" > "$QUI/motore/COMMIT"
(cd "$QUI/motore" && sha256sum gemma4-*.exe > SHA256SUMS)
cat "$QUI/motore/SHA256SUMS"
