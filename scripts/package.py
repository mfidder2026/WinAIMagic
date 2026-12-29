#!/usr/bin/env python3
"""Lays out dist\\app (the published app with its engine folder) and builds the release files.

    python scripts/package.py [--skip-publish] [--skip-setup] [--portable] [--reuse-nvidia <published NVIDIA zip>]

Layout: dist\\app\\WinAIMagic.exe, dist\\app\\engine\\{tiered\\(serve, tools, bin), python\\, cuda\\, vulkan\\, cpu\\}.
Everything the user needs comes along: no Python, Visual Studio or CUDA Toolkit on the target PC (brief §2.5).

Two files for a release, in dist\\ (one version of the app, on the owner's request):
- WinAIMagic-Setup-<v>.exe: the app without the NVIDIA engines (engine\\cuda, engine\\tiered\\bin), with
  engine\\nvidia-pack.json, which names the second file. It installs over an older version.
- WinAIMagic-NVIDIA-<v>.zip: those engines, which the app offers to download on a PC with an NVIDIA card. It must be attached to
  the release v<v>: the manifest points there.
--portable (or --zip) also builds WinAIMagic-Portable-<v>.zip: WinAIMagic Portable, for a USB drive. The folder
"WinAIMagic Portable" with the app (without the NVIDIA engines, which it offers to download like the setup does),
portable.txt and LEESMIJ.txt; everything it writes goes into WinAIMagic-data beside WinAIMagic.exe.
"""
import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import urllib.request
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DIST = ROOT / "dist"
APP = DIST / "app"
ENGINE = APP / "engine"
PY_VERSION = "3.13.14"
PY_ZIP = f"https://www.python.org/ftp/python/{PY_VERSION}/python-{PY_VERSION}-embed-amd64.zip"
PACKAGES = ["numpy", "jinja2", "regex", "pyyaml", "pillow", "psutil", "jsonschema>=4.18,<5", "tqdm", "requests"]
CUDA_BIN = Path(os.environ.get("CUDA_PATH", r"C:\Program Files\NVIDIA GPU Computing Toolkit\CUDA\v13.4")) / "bin" / "x64"
CUDA_DLLS = ["cublas64_13.dll", "cublasLt64_13.dll"]
ENGINE_NAMES = {"wam": "wam-glm", "wam-ds4": "wam-ds4", "wam-mm3": "wam-mm3"}
# llama-bench and llama-perplexity are built for measuring on the build PC, the app never runs them
LLAMA_EXES = ["llama-server.exe", "ggml-rpc-server.exe"]
REPO = "mfidder2026/WinAIMagic"
# what the portable app leaves out and the NVIDIA pack holds, relative to the engine folder
NVIDIA_FOLDERS = ["cuda", "tiered/bin"]
IMAGE_EXE = "wam-image.exe"
SPEECH_EXE = "wam-speech.exe"
ISCC = Path(os.environ["LOCALAPPDATA"]) / "Programs" / "Inno Setup 6" / "ISCC.exe"
BUILD = ROOT / "build"


def run(cmd, **kw):
    print(">", " ".join(str(c) for c in cmd), flush=True)
    subprocess.run([str(c) for c in cmd], check=True, **kw)


def publish():
    run(["dotnet", "publish", ROOT / "src/WinAIMagic.App/WinAIMagic.App.csproj", "-c", "Release", "-p:Platform=x64", "-o", APP])


def tiered():
    src = ROOT / "engine" / "tiered"
    dst = ENGINE / "tiered"
    shutil.rmtree(dst, ignore_errors=True)
    ignore = shutil.ignore_patterns("test_*", "__pycache__", "*.pyc", "fake_*", "*_fake_*", "fixtures", "chat_golden.json")
    shutil.copytree(src / "serve", dst / "serve", ignore=ignore)
    shutil.copytree(src / "tools", dst / "tools", ignore=ignore)
    shutil.copy2(src / "VERSION", dst / "VERSION")
    gguf_py = src / "third_party" / "llama.cpp" / "gguf-py"
    shutil.copytree(gguf_py, dst / "tools" / "gguf-py", ignore=shutil.ignore_patterns("tests", "__pycache__", "examples"))
    # the licences of the models are shown on their card before the download
    for rel in ("wam.py", "LICENSE.minimax-m31", "LICENSE.qwen-community-1.0", "LICENSE.deepseek-v41", "LICENSE.mistral-5"):
        if (src / rel).exists():
            shutil.copy2(src / rel, dst / rel)
    bin_dir = dst / "bin"
    bin_dir.mkdir(parents=True, exist_ok=True)
    for name, target in ENGINE_NAMES.items():
        shutil.copy2(BUILD / "tiered-cuda" / f"{name}.exe", bin_dir / f"{target}.exe")
    # GLM's image encoder (scripts/build-vision-cuda.bat)
    shutil.copy2(BUILD / "vision-cuda" / "bin" / "wam-vision.exe", bin_dir / "wam-vision.exe")
    # cuBLAS only in engine\cuda: the main engine has that folder on its library path too (TieredLibDirs)


def llama():
    for backend in ("cuda", "vulkan", "cpu"):
        dst = ENGINE / backend
        shutil.rmtree(dst, ignore_errors=True)
        dst.mkdir(parents=True)
        for exe in LLAMA_EXES:
            shutil.copy2(BUILD / f"llama-{backend}" / "bin" / exe, dst / exe)
        if backend == "cuda":
            for dll in CUDA_DLLS:
                shutil.copy2(CUDA_BIN / dll, dst / dll)
        # the image engine, per backend (scripts/build-image.bat)
        shutil.copy2(BUILD / f"image-{backend}" / "bin" / "sd-cli.exe", dst / IMAGE_EXE)
        # the speech engine, per backend (scripts/build-speech.bat)
        shutil.copy2(BUILD / f"speech-{backend}" / "bin" / "whisper-cli.exe", dst / SPEECH_EXE)


def python():
    dst = ENGINE / "python"
    shutil.rmtree(dst, ignore_errors=True)
    cache = DIST / "cache"
    cache.mkdir(parents=True, exist_ok=True)
    z = cache / f"python-{PY_VERSION}-embed-amd64.zip"
    if not z.exists():
        urllib.request.urlretrieve(PY_ZIP, z)
    with zipfile.ZipFile(z) as f:
        f.extractall(dst)
    site = dst / "Lib" / "site-packages"
    site.mkdir(parents=True)
    run([sys.executable, "-m", "pip", "install", "--quiet", "--disable-pip-version-check", "--no-compile",
         "--python-version", PY_VERSION, "--only-binary=:all:", "--platform", "win_amd64", "--target", site, *PACKAGES])
    pth = next(dst.glob("python*._pth"))
    pth.write_text(f"{pth.stem.replace('python', 'python')}.zip\n.\nLib\\site-packages\n..\\tiered\nimport site\n", encoding="utf-8")
    for junk in site.rglob("tests"):
        if junk.is_dir():
            shutil.rmtree(junk, ignore_errors=True)


MIT = """Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files
(the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge,
publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so,
subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR
ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH
THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE."""


def notices():
    parts = ["# Third party notices\n\nWinAIMagic includes the following software.\n"]
    sources = [("Local engine (fork)", ROOT / "engine/tiered/LICENSE"),
               ("llama.cpp / ggml", ROOT / "engine/llama.cpp/LICENSE"),
               ("exllamav3", ROOT / "engine/tiered/third_party/exllamav3/LICENSE"),
               ("beellama.cpp", ROOT / "engine/tiered/third_party/beellama.cpp/LICENSE"),
               ("ggml (engine)", ROOT / "engine/tiered/third_party/ggml/LICENSE"),
               ("stable-diffusion.cpp (image engine)", ROOT / "engine/image-engine/LICENSE"),
               ("ggml (image engine)", ROOT / "engine/image-engine/ggml/LICENSE"),
               ("whisper.cpp (speech engine)", ROOT / "engine/speech-engine/LICENSE"),
               ("ggml (speech engine)", ROOT / "engine/speech-engine/ggml/LICENSE"),
               ("Concentus (Opus decoder)", Path.home() / ".nuget/packages/concentus/2.2.2/LICENSE"),
               ("Python", ENGINE / "python/LICENSE.txt")]
    for name, path in sources:
        if path.exists():
            parts.append(f"\n## {name}\n\n```\n{path.read_text(encoding='utf-8', errors='replace').strip()}\n```\n")
    # what the image engine links in: each under its own licence
    third = ROOT / "engine/image-engine/thirdparty"
    for name, rel in (("darts-clone", "LICENSE.darts_clone.txt"), ("Oniguruma", "oniguruma/COPYING"), ("libwebp", "libwebp/COPYING"),
                      ("libwebm", "libwebm/LICENSE.TXT"), ("CUTLASS", "cutlass/LICENSE.txt")):
        path = third / rel
        if path.exists():
            parts.append(f"\n## {name} (image engine)\n\n```\n{path.read_text(encoding='utf-8', errors='replace').strip()}\n```\n")
    parts.append("\n## Whisper speech model\n\nThe speech model the app downloads (Whisper large-v3-turbo, in the format of the speech "
                 "engine) is published by OpenAI under the MIT licence.\n")
    parts.append("\n## Models that tell voices apart\n\nThe app downloads them when the user asks for them (the page Recordings):\n\n"
                 "- pyannote segmentation 3.0, Copyright (c) 2022 CNRS, MIT licence, in the ONNX format of the sherpa-onnx project.\n"
                 "- WeSpeaker voxceleb-resnet34-LM (https://huggingface.co/Wespeaker/wespeaker-voxceleb-resnet34-LM), by the WeSpeaker project, "
                 "under CC BY 4.0 (https://creativecommons.org/licenses/by/4.0/). It is used unchanged.\n"
                 "- Silero VAD, Copyright (c) 2020-present Silero Team, MIT licence, in the format of the speech engine.\n")
    parts.append("\n## NVIDIA CUDA Toolkit runtime libraries\n\ncuBLAS and cuBLASLt are redistributed under the NVIDIA CUDA Toolkit EULA "
                 "(Attachment A). They are used only by this application.\n")
    # online recordings: partly rewritten from its Swift code, so its whole licence goes along
    parts.append("\n## Kleoth (recording online conversations)\n\nThe list of programs and the rules for when the app offers to record an online "
                 "conversation are rewritten in C# after Kleoth (https://github.com/ofcRS/kleoth, commit "
                 f"46c3ea4), and were changed:\n\n```\n{(ROOT / 'licenses/Kleoth.txt').read_text(encoding='utf-8').strip()}\n```\n")
    # the search index over the conversations
    apache = next((ENGINE / "python/Lib/site-packages").glob("requests-*.dist-info/**/LICENSE"), None)
    parts.append("\n## SQLite (search in the conversations)\n\nSQLite is in the public domain. Microsoft.Data.Sqlite: Copyright (c) "
                 f"Microsoft Corporation, MIT licence:\n\n```\n{MIT}\n```\n\nSQLitePCLRaw: Copyright 2014-2024 SourceGear, LLC, Apache License 2.0"
                 + (f":\n\n```\n{apache.read_text(encoding='utf-8', errors='replace').strip()}\n```\n" if apache else
                    " (https://www.apache.org/licenses/LICENSE-2.0).\n"))
    parts.append("\n## Ideas of other projects\n\nNone of their code is in WinAIMagic; all are under the MIT licence.\n\n"
                 "- The files of the memory and the search index follow the design of agent-memory "
                 "(https://github.com/tigerless-labs/agent-memory), Copyright (c) 2026 Tigerless Labs.\n"
                 "- The folders with keys and passwords that commands may not name follow sandbox-shell "
                 "(https://github.com/agentic-dev3o/sandbox-shell), Copyright (c) 2026 dev3o, and osaurus "
                 "(https://github.com/osaurus-ai/osaurus), Copyright (c) 2026 Osaurus, Inc.\n"
                 "- Snapshots of the work folder around each step follow grux (https://github.com/dotcomjack/grux), Copyright (c) 2026 DotcomJack.\n")
    parts.append("\n## Python packages\n\nnumpy, jinja2, regex, pyyaml, pillow, psutil, jsonschema, tqdm, requests: "
                 "their licences are in engine\\python\\Lib\\site-packages\\*.dist-info.\n")
    (APP / "THIRD_PARTY_NOTICES.md").write_text("".join(parts), encoding="utf-8")
    (APP / "LICENSE.txt").write_text((ROOT / "LICENSE").read_text(encoding="utf-8"), encoding="utf-8")


def scan():
    """Brief §2.2: the upstream name is only in the notices, licence files and download URLs of the catalog."""
    hits = []
    allowed = ("THIRD_PARTY_NOTICES.md", "LICENSE")
    # a whole word: compressed GPU code holds random letters, and the CUDA build of b12828 had "MaYaK" in it
    pattern = re.compile(rb"(?<![A-Za-z])maya(?![A-Za-z])", re.I)
    for p in APP.rglob("*"):
        if not p.is_file() or p.name.startswith(allowed):
            continue
        if pattern.search(p.name.encode()):
            hits.append(("name", p))
        rel = p.relative_to(APP).as_posix()
        # the image engine is another project: the word only occurs in the vocabularies of its text models, among
        # thousands of others, and never as the name the brief keeps out
        if rel.startswith("engine/python/Lib") or p.name in (IMAGE_EXE, SPEECH_EXE):
            continue
        if p.suffix.lower() in (".py", ".json", ".txt", ".md", ".jinja", ".pdb", ".exe"):
            data = p.read_bytes()
            for m in pattern.finditer(data):
                ctx = data[max(0, m.start() - 14):m.end() + 6]
                if b"Flash-Maya" not in ctx:
                    hits.append(("text", p, ctx))
                    break
    for h in hits:
        print("NAME FOUND:", h)
    return hits


def nvidia_pack():
    """The NVIDIA zip, and the manifest in dist\\app\\engine that tells the app where it is published."""
    v = version()
    pack = DIST / f"WinAIMagic-NVIDIA-{v}.zip"
    print(">", pack.name, flush=True)
    items = [(p, p.relative_to(ENGINE).as_posix()) for folder in NVIDIA_FOLDERS for p in sorted((ENGINE / folder).rglob("*")) if p.is_file()]
    zip_tree(pack, items)
    manifest = {"version": v, "url": f"https://github.com/{REPO}/releases/download/v{v}/{pack.name}",
                "size": pack.stat().st_size, "sha256": sha256(pack)}
    (ENGINE / "nvidia-pack.json").write_text(json.dumps(manifest, indent=1), encoding="utf-8")
    print(f"  {pack.name}: {pack.stat().st_size / 1e6:.0f} MB, sha256 {manifest['sha256']}")
    return pack


def reused_pack(given):
    """An NVIDIA zip that is already published, byte for byte, instead of a new one (--reuse-nvidia).

    A zip built again always gets a new sha256 (file dates, a rebuilt engine), and the app then downloads it again on
    every NVIDIA PC. With the same sha256 an update keeps the engines already there. dist\\app\\engine gets that zip's
    engines, so it holds what an NVIDIA PC runs. Use it when the CUDA engines did not really change: compare the two
    zips per file by CRC first."""
    v = version()
    pack = DIST / f"WinAIMagic-NVIDIA-{v}.zip"
    print(">", pack.name, "from", given, flush=True)
    if Path(given).resolve() != pack.resolve():
        shutil.copy2(given, pack)
    for folder in NVIDIA_FOLDERS:
        shutil.rmtree(ENGINE / folder, ignore_errors=True)
    with zipfile.ZipFile(pack) as z:
        z.extractall(ENGINE)
    manifest = {"version": v, "url": f"https://github.com/{REPO}/releases/download/v{v}/{pack.name}",
                "size": pack.stat().st_size, "sha256": sha256(pack)}
    (ENGINE / "nvidia-pack.json").write_text(json.dumps(manifest, indent=1), encoding="utf-8")
    print(f"  {pack.name}: {pack.stat().st_size / 1e6:.0f} MB, sha256 {manifest['sha256']} (reused)")
    return pack


def write_sums(files):
    """<file>.sha256 beside each release file, as the release carries them: "<hash>  <name>"."""
    for f in files:
        if f.exists():
            (f.parent / (f.name + ".sha256")).write_bytes(f"{sha256(f)}  {f.name}\n".encode())


def setup():
    run([ISCC, f"/DSource={APP}", f"/DOut={DIST}", ROOT / "installer/WinAIMagic.iss"])
    v = version()
    # Inno names it after the four-part file version; the release uses the app's own
    for f in DIST.glob(f"WinAIMagic-Setup-{v}.*.exe"):
        f.replace(DIST / f"WinAIMagic-Setup-{v}.exe")
    out = DIST / f"WinAIMagic-Setup-{v}.exe"
    print(f"  {out.name}: {out.stat().st_size / 1e6:.0f} MB, sha256 {sha256(out)}")


def version():
    return re.search(r"<Version>([^<]+)</Version>", (ROOT / "Directory.Build.props").read_text(encoding="utf-8")).group(1)


def zip_tree(out, items):
    """items: (path on disk, name in the zip). Deflate: what .NET's ZipFile and Windows' Explorer both unpack."""
    tmp = out.with_suffix(".tmp")
    with zipfile.ZipFile(tmp, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for path, name in items:
            z.write(path, name)
    tmp.replace(out)


def sha256(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def portable(pack):
    v = version()

    out = DIST / f"WinAIMagic-Portable-{v}.zip"
    print(">", out.name, flush=True)
    folder = "WinAIMagic Portable/"
    left_out = [ENGINE / f for f in NVIDIA_FOLDERS]
    files = [p for p in sorted(APP.rglob("*")) if p.is_file() and not any(p.is_relative_to(d) for d in left_out)]
    stage = DIST / "portable-extra"
    shutil.rmtree(stage, ignore_errors=True)
    stage.mkdir(parents=True)
    (stage / "portable.txt").write_text(
        "WinAIMagic Portable\r\n\r\n"
        "This file keeps everything WinAIMagic writes in the folder WinAIMagic-data next to WinAIMagic.exe:\r\n"
        "settings, conversations, models, the work folder, documents and pictures. See LEESMIJ.txt.\r\n", encoding="utf-8")
    items = [(p, folder + p.relative_to(APP).as_posix()) for p in files]
    items += [(stage / "portable.txt", folder + "portable.txt"), (ROOT / "installer/portable/LEESMIJ.txt", folder + "LEESMIJ.txt")]
    zip_tree(out, items)
    shutil.rmtree(stage, ignore_errors=True)
    print(f"  {out.name}: {out.stat().st_size / 1e6:.0f} MB, sha256 {sha256(out)}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--skip-publish", action="store_true")
    ap.add_argument("--skip-setup", action="store_true")
    ap.add_argument("--portable", "--zip", dest="zip", action="store_true", help="also build WinAIMagic Portable as a zip")
    ap.add_argument("--reuse-nvidia", metavar="ZIP", help="publish this NVIDIA zip again, byte for byte, instead of building one")
    a = ap.parse_args()
    APP.mkdir(parents=True, exist_ok=True)
    if not a.skip_publish:
        publish()
    tiered()
    llama()
    python()
    notices()
    pack = reused_pack(a.reuse_nvidia) if a.reuse_nvidia else nvidia_pack()
    if scan():
        print("the upstream name is still in the package: see above")
    if not a.skip_setup:
        setup()
    if a.zip:
        portable(pack)
    v = version()
    write_sums([pack, DIST / f"WinAIMagic-Setup-{v}.exe", DIST / f"WinAIMagic-Portable-{v}.zip"])
    print("done:", DIST)
