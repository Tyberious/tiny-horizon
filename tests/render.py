"""Encode desktop renderer output as PNGs for the README."""
from pathlib import Path
from PIL import Image

root = Path(__file__).resolve().parents[1]
for name, size in (("preview", (640, 172 * 11)), ("weather", (1352, 936))):
    raw = (root / (name + ".rgb")).read_bytes()
    Image.frombytes("RGB", size, raw).save(root / (name + ".png"))
