#!/bin/sh
# Fetches llama.cpp for the second engine and applies engine/llama-patches. The commit is release b12828 (2026-11-28): v1.1.0 brought
# Inkling 2 Mini (its looped layers), b12828 its later fixes; the Mac pinned ddf48f8 until then. The patches were rebased onto it: 0001 (DeepSeek's
# split Engram) and 0002 (expert streaming: the Mac's rebase on 2cbe0ec, its guessed read-ahead kept on top of upstream's new
# lookup, with the Windows prefetch that was 0003). The Ctrl-Break handler that was 0004 is upstream's own now. 0003 is now Qwen4
# (Qwen4-35B-A3B): the engine part of upstream 74e7f4465, which b12828 does not have; drop it when the engine moves past that commit.
# 0004 is Mistral 5 (nemochonk), the Mac's patch as it is: upstream #35028, #35052 and #35206; drop it when the engine moves past those.
set -e
COMMIT=2881150433e320c3167fd54745d37b993863da2c
BUILD=12828
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DEST="$ROOT/engine/llama.cpp"
[ -f "$DEST/CMakeLists.txt" ] && { echo "already there: $DEST"; exit 0; }
TMP="$(mktemp -d)"
curl -fsSL "https://github.com/ggml-org/llama.cpp/archive/$COMMIT.zip" -o "$TMP/llama.zip"
unzip -q "$TMP/llama.zip" -d "$TMP"
mv "$TMP/llama.cpp-$COMMIT" "$DEST"
rm -rf "$TMP"
cd "$DEST"
for p in "$ROOT"/engine/llama-patches/*.patch; do patch -p1 --binary < "$p"; done
# the zip has no git, so the engine's build would report the commit of the WinAIMagic checkout around it: build-llama.bat
# passes the release number and commit from this file instead
echo "$BUILD $(echo "$COMMIT" | cut -c1-7)" > "$DEST/BUILD-INFO.txt"
echo "fetched and patched: $DEST"
