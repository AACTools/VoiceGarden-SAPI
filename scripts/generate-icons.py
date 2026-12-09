#!/usr/bin/env python3
"""Regenerate VoiceGarden-SAPI's icon set from the brand SVG.

Source of truth: assets/VoiceGarden-icon.svg - the full homepage artwork
(orange flower surrounded by speech bubbles on a teal tile) that
VoiceGarden-AVSynth also ships as its app icon. The pre-rendered PNG
masters in assets/ come from that SVG; everything else is derived here
so app, installer and docs share one icon.

Usage:  python scripts\\generate-icons.py        (needs Pillow)
"""
from __future__ import annotations

import struct
import sys
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parents[1]
ASSETS = ROOT / "assets"
MASTERS = {n: ASSETS / f"VoiceGarden-icon-{n}.png" for n in (16, 32, 64, 128, 256, 512, 1024)}


def load(n: int) -> Image.Image:
    return Image.open(MASTERS[n]).convert("RGBA")


def derive(n: int) -> Image.Image:
    """Nearest larger master, Lanczos-downsampled (for sizes without a master)."""
    if n in MASTERS:
        return load(n)
    src = min((m for m in MASTERS if m > n), default=1024)
    return load(src).resize((n, n), Image.LANCZOS)


def write_ico(path: Path, sizes: tuple[int, ...]) -> None:
    """Multi-size ICO with PNG-compressed frames (Vista+), each frame the
    hand-tuned master where one exists rather than one master resized."""
    frames = []
    for n in sizes:
        img = derive(n)
        buf = path.with_suffix(".frame.png")
        img.save(buf, format="PNG", optimize=True)
        frames.append((n, buf.read_bytes()))
        buf.unlink()
    with path.open("wb") as f:
        f.write(struct.pack("<HHH", 0, 1, len(frames)))  # reserved, type=icon, count
        offset = 6 + 16 * len(frames)
        for n, blob in frames:
            f.write(struct.pack("<BBBBHHII", n % 256, n % 256, 0, 0, 1, 32, len(blob), offset))
            offset += len(blob)
        for _, blob in frames:
            f.write(blob)


def save_png(img: Image.Image, path: Path) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    img.save(path, format="PNG", optimize=True)


def main() -> int:
    missing = [p.name for p in MASTERS.values() if not p.exists()]
    if missing:
        print(f"missing masters in {ASSETS}: {', '.join(missing)}", file=sys.stderr)
        return 1

    # App + installer icon. 16..256 covers Explorer (list/details),
    # taskbar, alt-tab, shortcuts and the 256 "extra large" view.
    ico_sizes = (16, 24, 32, 48, 64, 128, 256)
    write_ico(ROOT / "VoiceGarden.UI" / "Assets" / "app.ico", ico_sizes)
    write_ico(ROOT / "SetupLauncher" / "setup.ico", ico_sizes)

    # In-app logos
    save_png(load(512), ROOT / "VoiceGarden.UI" / "Assets" / "logo.png")
    save_png(load(256), ROOT / "VoiceGarden.UI" / "Assets" / "logo-small.png")

    # README / docs hero
    save_png(load(1024), ROOT / "VoiceGarden.png")
    save_png(load(1024), ROOT / "docs" / "assets" / "logo.png")

    print("icons regenerated from", ASSETS)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
