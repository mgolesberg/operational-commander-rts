"""Pack the design vault's monochrome SVGs. Requires PyQt5 and Pillow."""

import argparse
import io
import json
from pathlib import Path
import xml.etree.ElementTree as ET

from PIL import Image
from PyQt5.QtCore import QByteArray, QBuffer, QIODevice, QRectF, Qt
from PyQt5.QtGui import QGuiApplication, QImage, QPainter
from PyQt5.QtSvg import QSvgRenderer


PROJECT = Path(__file__).resolve().parents[1]
CELL_SIZE = 128
ART_SIZE = 120


def rasterize(path):
    svg = path.read_bytes()
    if any(element.tag.rsplit("}", 1)[-1] == "text" for element in ET.fromstring(svg).iter()):
        raise ValueError(f"Convert SVG text to paths before packing the atlas: {path}")
    renderer = QSvgRenderer(QByteArray(svg))
    if not renderer.isValid():
        raise ValueError(f"Invalid SVG: {path}")
    size = renderer.defaultSize()
    scale = ART_SIZE / max(size.width(), size.height())
    width, height = round(size.width() * scale), round(size.height() * scale)
    image = QImage(width, height, QImage.Format_ARGB32_Premultiplied)
    image.fill(Qt.transparent)
    painter = QPainter(image)
    painter.setRenderHint(QPainter.Antialiasing)
    renderer.render(painter, QRectF(0, 0, width, height))
    painter.end()
    buffer = QBuffer()
    buffer.open(QIODevice.WriteOnly)
    image.save(buffer, "PNG")
    pixels = Image.open(io.BytesIO(bytes(buffer.data()))).convert("RGBA")
    return pixels.crop(pixels.getchannel("A").getbbox())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=PROJECT.parent / "docs-rts" / "symbols")
    args = parser.parse_args()
    friendly = {file.stem for file in (args.source / "friendly").glob("*.svg")}
    hostile = {file.stem for file in (args.source / "hostile").glob("*.svg")}
    if not friendly or friendly != hostile:
        parser.error("Expected matching friendly and hostile SVGs.")

    application = QGuiApplication(["build_symbol_atlas", "-platform", "offscreen"])
    output = PROJECT / "Assets/_Project/Art/Icons/Resources/StrategicSymbols"
    output.mkdir(parents=True, exist_ok=True)
    columns = 8
    rows = (len(friendly) + columns - 1) // columns
    atlas = Image.new("RGBA", (columns * CELL_SIZE, rows * 2 * CELL_SIZE))
    entries = []
    for side, affiliation in enumerate(("friendly", "hostile")):
        for index, name in enumerate(sorted(friendly)):
            sprite = rasterize(args.source / affiliation / f"{name}.svg")
            x = (index % columns) * CELL_SIZE + (CELL_SIZE - sprite.width) // 2
            y = (side * rows + index // columns) * CELL_SIZE + (CELL_SIZE - sprite.height) // 2
            atlas.paste(sprite, (x, y))
            entries.append(dict(name=name, friendly=side == 0, x=x, y=atlas.height - y - sprite.height,
                                width=sprite.width, height=sprite.height))
    atlas.save(output / "Atlas.png")
    (output / "Layout.json").write_text(json.dumps({"entries": entries}, indent=2) + "\n", encoding="utf-8")
    application.quit()


if __name__ == "__main__":
    main()
