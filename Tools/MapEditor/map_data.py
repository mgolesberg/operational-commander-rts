"""OCPMAP 1 document model shared by the editor's file and paint actions."""
from dataclasses import dataclass, field
from pathlib import Path
import gzip
import os
import re
import tempfile

LAYERS = ("Terrain smoothness", "Terrain cover", "Elevation", "Terrain patches", "Resources")
GROUND = ("Even", "Rough", "Road", "Impassable", "Water1m", "WaterDeep")
COVER = ("None", "Light", "Thick")
DEFAULT = ("Even", "None", 0, 0, "-")


def integer(text, low, high):
    if not re.fullmatch(r"[+-]?[0-9]+", str(text)) or not low <= int(text) <= high:
        raise ValueError(f"Enter a whole number between {low} and {high}.")
    return int(text)


def layer_value(layer, value):
    if layer in (2, 3):
        return integer(value, -3276, 3276)
    if layer == 4:
        if value == "-" or re.fullmatch(r"[A-Za-z][A-Za-z0-9_-]{0,47}", value):
            return value
        raise ValueError("Use a resource ID starting with a letter (up to 48 letters, digits, _ or -).")
    choices = (GROUND, COVER)[layer]
    if value not in choices:
        raise ValueError(f"Choose one of {', '.join(choices)}.")
    return value


@dataclass
class Map:
    columns: int
    rows: int
    cells: dict = field(default_factory=dict)

    def __post_init__(self):
        self.columns = integer(self.columns, 1, 200)
        self.rows = integer(self.rows, 1, 200)

    def at(self, point):
        return self.cells.get(point, DEFAULT)

    def undo(self, changes):
        for point, cell in changes.items():
            self.set_cell(point, cell)

    def set_cell(self, point, values):
        if values == DEFAULT:
            self.cells.pop(point, None)
        else:
            self.cells[point] = values

    def paint(self, start, end, layer, value):
        value = layer_value(layer, value)
        left, right = sorted((start[0], end[0]))
        top, bottom = sorted((start[1], end[1]))
        previous = {}
        for z in range(max(0, top), min(self.rows, bottom + 1)):
            for x in range(max(0, left), min(self.columns, right + 1)):
                point = (x, z)
                cell = self.cells.get(point, DEFAULT)
                if cell[layer] != value:
                    previous[point] = cell
                    self.set_cell(point, cell[:layer] + (value,) + cell[layer + 1:])
        return previous

    @classmethod
    def load(cls, path):
        doc = None
        seen = set()
        with Path(path).open(encoding="utf-8-sig") as stream:
            for number, row in enumerate(stream, 1):
                fields = row.split()
                if not fields:
                    continue
                try:
                    if doc is None:
                        if len(fields) == 3 and fields[:2] == ["OCPMAP", "2"]:
                            doc = PresetMap(fields[2])
                            continue
                        if len(fields) != 4 or fields[:2] != ["OCPMAP", "1"]:
                            raise ValueError("Expected OCPMAP 1 columns rows.")
                        doc = cls(fields[2], fields[3])
                        continue
                    if isinstance(doc, PresetMap):
                        doc.read_stroke(fields)
                        continue
                    if len(fields) != 7:
                        raise ValueError("Expected seven cell fields.")
                    point = integer(fields[0], 0, doc.columns - 1), integer(fields[1], 0, doc.rows - 1)
                    if point in seen:
                        raise ValueError("Duplicate cell.")
                    seen.add(point)
                    doc.set_cell(point, tuple(layer_value(i, v) for i, v in enumerate(fields[2:])))
                except ValueError as error:
                    raise ValueError(f"Line {number}: {error}") from error
        if doc is None:
            raise ValueError("Missing map header.")
        return doc

    def save(self, path):
        path = Path(path)
        with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as temp:
            name = temp.name
        try:
            with open(name, "w", encoding="utf-8", newline="\n") as stream:
                self.write(stream)
            os.replace(name, path)
        finally:
            Path(name).unlink(missing_ok=True)

    def write(self, stream):
        stream.write(f"OCPMAP 1 {self.columns} {self.rows}\n")
        for (x, z), values in sorted(self.cells.items(), key=lambda item: item[0][::-1]):
            print(x, z, *values, file=stream)


PRESETS = ("Crucible", "Gettysburg")
STROKE_LAYERS = ("ground", "cover", "elevation", "relief", "resource")
# Cache channels use the simulation enum values, independent of menu ordering.
SIM_GROUND = ("Even", "Road", "Impassable", "Rough", "Water1m", "WaterDeep")


class PresetMap(Map):
    columns = rows = 2000

    def __init__(self, name):
        if name not in PRESETS:
            raise ValueError(f"Unknown map preset {name}.")
        try:
            from PIL import Image
        except ImportError as error:
            raise ValueError("Install Pillow to open large maps: python -m pip install Pillow") from error
        self.name = name
        self.strokes = []
        cache = Path(__file__).with_name("presets") / (name + ".rgb.gz")
        with gzip.open(cache, "rb") as stream:
            pixels = stream.read()
        if len(pixels) != self.columns * self.rows * 3:
            raise ValueError(f"Invalid terrain cache for {name}.")
        self.base = Image.frombytes("RGB", (self.columns, self.rows), pixels)

    def at(self, point):
        ground, cover, height = self.base.getpixel(point)
        values = [SIM_GROUND[ground], COVER[cover], height, 0, "-"]
        x, z = point
        for layer, left, top, right, bottom, value in self.strokes:
            if left <= x <= right and top <= z <= bottom:
                values[layer] = value
        return tuple(values)

    def paint(self, start, end, layer, value):
        left, right = sorted((start[0], end[0]))
        top, bottom = sorted((start[1], end[1]))
        value = layer_value(layer, value)
        self.strokes.append((layer, left, top, right, bottom, value))
        return len(self.strokes)

    def undo(self, change):
        self.strokes.pop()

    def read_stroke(self, fields):
        if len(fields) != 6 or fields[0] not in STROKE_LAYERS:
            raise ValueError("Expected layer x0 z0 x1 z1 value.")
        left = integer(fields[1], 0, self.columns-1)
        top = integer(fields[2], 0, self.rows-1)
        right = integer(fields[3], left, self.columns-1)
        bottom = integer(fields[4], top, self.rows-1)
        self.paint((left, top), (right, bottom), STROKE_LAYERS.index(fields[0]), fields[5])

    def write(self, stream):
        print("OCPMAP", 2, self.name, file=stream)
        for layer, *fields in self.strokes:
            print(STROKE_LAYERS[layer], *fields, file=stream)
