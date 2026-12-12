"""Run python assets/link_art.py with Pillow and g++ to regenerate the Windows art."""
from pathlib import Path
from subprocess import run
from tempfile import TemporaryDirectory

from PIL import Image, ImageDraw


def icon(size):
    # Supersample a 128-unit coordinate grid. Omit fine details at tray sizes.
    scale = 4
    n = scale * 128
    image = Image.new("RGBA", (n, n))
    art = ImageDraw.Draw(image)

    def shape(points, color):
        art.polygon([(x*scale, y*scale) for x, y in points], fill=color)

    for y in range(n):
        t = min(1, y / (n * .62))
        color = tuple(round(a + (b-a)*t) for a,b in zip((66,55,146), (255,133,108)))
        art.line((0, y, n, y), fill=color)
    art.ellipse(tuple(v*scale for v in (39, 19, 91, 71)), fill="#fff0a8")
    if size >= 40:
        for x,y in [(25,25), (104,34)]:
            shape([(x-4,y), (x-1,y-1), (x,y-5), (x+1,y-1), (x+4,y),
                   (x+1,y+1), (x,y+5), (x-1,y+1)], "#ffe7ca")
    shape([(0,60), (27,38), (65,73), (95,45), (128,69),
           (128,128), (0,128)], "#604287")
    shape([(0,50), (42,74), (63,80), (93,68), (128,41),
           (128,128), (0,128)], "#151b47")
    shape([(0,82), (128,82), (128,128), (0,128)], "#3adaa9")
    shape([(0,85), (89,85), (60,92), (128,92), (128,128), (0,128)], "#27aeb4")
    shape([(0,96), (66,96), (48,102), (128,102), (128,128), (0,128)], "#257890")
    shape([(0,79), (73,112), (128,79), (128,128), (0,128)], "#131935")
    if size >= 32:
        for x, y, width in [(53,82,24), (61,88,11), (64,94,14), (69,99,5)]:
            art.line((x*scale, y*scale, (x+width)*scale, y*scale), "#fff1c5", 2*scale)
    mask = Image.new("L", image.size)
    ImageDraw.Draw(mask).rounded_rectangle((0,0,n-1,n-1), radius=30*scale, fill=255)
    image.putalpha(mask)
    return image.resize((size,size), Image.Resampling.LANCZOS)


if __name__ == "__main__":
    root = Path(__file__).resolve().parents[1]
    windows = root / "windows"
    with TemporaryDirectory() as folder:
        exe = Path(folder) / "link_art.exe"
        run(["g++", "-std=c++17", "-O2", "assets/link_art.cpp", "-o", exe], cwd=root, check=True)
        run([exe], cwd=folder, check=True)
        raw = (Path(folder) / "landscape.rgb").read_bytes()
        Image.frombytes("RGB", (640,128), raw).save(windows / "landscape.png")
    icons = [icon(size) for size in (256,128,64,48,40,32,24,20,16)]
    icons[0].save(windows / "link.ico", sizes=[im.size for im in icons], append_images=icons[1:])
