import tempfile
import tkinter as tk
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch

from editor import Editor, LAYERS, MAPS
from map_data import DEFAULT, Map


class MapEditorChecks(unittest.TestCase):
    def test_both_large_maps(self):
        root = tk.Tk()
        root.withdraw()
        self.addCleanup(root.destroy)
        editor = Editor(root)
        with tempfile.TemporaryDirectory() as folder:
            for name, point, height in (("Crucible", (1000, 1000), 0), ("Gettysburg", (920, 1900), 55)):
                editor.open(MAPS / "Resources" / "OcpMaps" / (name + ".txt"))
                self.assertEqual(editor.doc.at(point)[2], height)
                self.assertEqual(editor.layer_image.size, (2000, 2000))
                editor.zoom(4)
                root.update_idletasks()
                self.assertIsNotNone(editor.photo)
                # Paint a single action spanning the entire map, including the last cell.
                for layer, value in enumerate(("Road", "Thick", -5, 2, "Deposit")):
                    editor.layer.set(LAYERS[layer])
                    editor.select_layer()
                    change = editor.doc.paint((0, 0), (1999, 1999), layer, value)
                    editor.history.append(change)
                editor.draw()
                editor.undo()
                self.assertEqual(editor.doc.at((1999, 1999)), ("Road", "Thick", -5, 2, "-"))
                path = Path(folder) / (name + ".txt")
                with patch("editor.filedialog.asksaveasfilename", return_value=str(path)):
                    self.assertTrue(editor.save(True))
                editor.open(path)
                self.assertEqual(editor.doc.at(point), ("Road", "Thick", -5, 2, "-"))
                self.assertEqual(len(path.read_text().splitlines()), 5)
                root.update_idletasks()

    def test_editor_roundtrip(self):
        root = tk.Tk()
        root.withdraw()
        self.addCleanup(root.destroy)
        editor = Editor(root)
        editor.replace(Map(3, 2), None)

        def stroke(layer, value, x, z, end_x=None):
            editor.layer.set(LAYERS[layer])
            editor.select_layer()
            editor.value.set(str(value))
            first = SimpleNamespace(x=x * editor.scale + 2, y=z * editor.scale + 2)
            last = SimpleNamespace(x=(x if end_x is None else end_x) * editor.scale + 2, y=first.y)
            editor.press(first)
            editor.drag(last)
            editor.release(last)

        stroke(0, "Rough", 1, 0, 2)
        stroke(0, "Road", 2, 0)
        stroke(1, "Light", 1, 0)
        stroke(1, "Thick", 2, 0)
        stroke(2, 2, 1, 0)
        stroke(3, 1, 1, 0)
        stroke(4, "Deposit", 1, 0)
        stroke(2, -1, 0, 1)
        stroke(3, -2, 0, 1)
        stroke(4, "Temporary", 0, 0)
        editor.undo()
        self.assertEqual(editor.doc.cells.get((0, 0), DEFAULT), DEFAULT)
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "edited.txt"
            with patch("editor.filedialog.asksaveasfilename", return_value=str(path)):
                self.assertTrue(editor.save(True))
            fixture = Path(__file__).parent / "tests/roundtrip.txt"
            self.assertEqual(path.read_text().splitlines(), fixture.read_text().splitlines())
            editor.open(path)
            self.assertEqual(editor.doc, Map.load(fixture))
            self.assertFalse(editor.dirty)

    def test_invalid_file_and_brush(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "bad.txt"
            for data in ("OCPMAP 2 1 1", "OCPMAP 1 0 10", "OCPMAP 1 1 1\n0 1 Even None 0 0 -",
                         "OCPMAP 1 1 1\n0 0 Even None 0 0 -\n0 0 Even None 0 0 -"):
                path.write_text(data)
                with self.assertRaises(ValueError):
                    Map.load(path)
        doc = Map(1, 1)
        for layer, value in ((0, "Bog"), (1, "Dense"), (2, 3277), (3, -3277), (4, "two words")):
            with self.assertRaises(ValueError):
                doc.paint((0, 0), (0, 0), layer, value)
        self.assertEqual(doc.cells, {})


if __name__ == "__main__":
    unittest.main()
