"""Rebuild the Windows icons for automatic shading and all screens on.

Developer setup (Python 3.10+):
    python -m pip install resvg-py==0.5.0 Pillow==12.3.0
    python icon-design/build_icons.py
"""

from io import BytesIO
from pathlib import Path
import struct

from PIL import Image
from resvg_py import svg_to_bytes


DESIGN = Path(__file__).resolve().parent
DESTINATION = DESIGN.parent / "src" / "MonitorShade" / "Icons"
SIZES = (16, 20, 24, 32, 40, 48, 64, 128, 256)
MASTERS = {
    "MoonPointer": ("candidates/1-moon-pointer.svg", "all-on/MoonPointer.svg"),
    "DeskLamp": ("candidates/2-desk-lamp.svg", "all-on/DeskLamp.svg"),
    "Shutters": ("candidates/3-shutters.svg", "all-on/Shutters.svg"),
    "Blink": ("proposals/privacy/1-blink-auto.svg", "proposals/privacy/1-blink-on.svg"),
    "PrivacyCover": ("proposals/privacy/2-cover-auto.svg", "proposals/privacy/2-cover-on.svg"),
    "HiddenEye": ("proposals/privacy/3-hide-auto.svg", "proposals/privacy/3-hide-on.svg"),
}


def dib(image):
    """A 32-bit bottom-up XOR bitmap and its DWORD-aligned, 1-bit AND mask."""
    width, height = image.size
    color = image.tobytes("raw", "BGRA", 0, -1)
    opacity = image.getchannel("A").load()
    stride = ((width + 31) // 32) * 4
    mask = bytearray(stride * height)
    for y in range(height):
        dest_row = (height - 1 - y) * stride
        for x in range(width):
            if opacity[x, y] == 0:
                mask[dest_row + x // 8] |= 0x80 >> (x % 8)
    # ICO counts both bitmaps in biHeight. The color bitmap is uncompressed BI_RGB.
    header = struct.pack("<IiiHHIIiiII", 40, width, height * 2, 1, 32, 0, len(color), 0, 0, 0, 0)
    return header + color + mask


def make_icon(source):
    # Render once at 4x the largest size. Each frame is resampled directly from
    # that same source, so the smallest tray sizes never inherit scaling errors.
    side = 4 * max(SIZES)
    rendered = svg_to_bytes(svg_path=str(source), width=side, height=side, skip_system_fonts=True)
    with Image.open(BytesIO(rendered)) as rendered_image:
        if rendered_image.size != (side, side):
            raise ValueError(f"Expected a square SVG: {source}")
        master = rendered_image.convert("RGBA")

    frames = []
    entries = []
    offset = 6 + len(SIZES) * 16
    for size in SIZES:
        image = master.resize((size, size), Image.Resampling.LANCZOS)
        if size == 256:
            png = BytesIO()
            image.save(png, format="PNG")
            frame = png.getvalue()
        else:
            frame = dib(image)
        # ICO encodes 256 as zero in its one-byte dimensions.
        dimension = size % 256
        entries.append(struct.pack("<BBBBHHII", dimension, dimension, 0, 0, 1, 32, len(frame), offset))
        frames.append(frame)
        offset += len(frame)
    return struct.pack("<HHH", 0, 1, len(frames)) + b"".join(entries + frames)


def main():
    icons = {}
    for name, (active_svg, all_on_svg) in MASTERS.items():
        icons[f"{name}.active.ico"] = make_icon(DESIGN / active_svg)
        icons[f"{name}.allon.ico"] = make_icon(DESIGN / all_on_svg)

    DESTINATION.mkdir(parents=True, exist_ok=True)
    for filename, data in icons.items():
        path = DESTINATION / filename
        if not path.exists() or path.read_bytes() != data:
            path.write_bytes(data)
        print(path.relative_to(DESIGN.parent))


if __name__ == "__main__":
    main()
