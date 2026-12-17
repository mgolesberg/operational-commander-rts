"""Launch with python Tools/MapEditor/editor.py [map.txt]."""
import colorsys
import hashlib
import sys
import tkinter as tk
from pathlib import Path
from tkinter import filedialog, messagebox, simpledialog, ttk

from map_data import COVER, DEFAULT, GROUND, LAYERS, Map, PRESETS, SIM_GROUND, PresetMap

MAPS = Path(__file__).resolve().parents[2] / "Assets/_Project/Data/Maps"
PALETTES = (dict(zip(GROUND, ("#d6c7a0", "#a57b50", "#6c7273", "#383e43", "#90c9d3", "#41778e"))),
            dict(zip(COVER, ("#e4e4d4", "#93b789", "#456e53"))))
UNITS = ("Ground category", "Vegetation density", "Base height (m)", "Local relief (m)", "Resource ID")
HINTS = ("", "Applies on Even and Rough ground.", "Heights interpolate between 5 m samples.",
         "Positive raises a berm. Negative cuts a ditch.", "Use - to clear a marker.")


def color(layer, value):
    if layer < 2:
        return PALETTES[layer][value]
    if value == DEFAULT[layer]:
        return "#e8e6dc"
    if layer == 4:
        hue = hashlib.sha256(value.encode()).digest()[0] / 256
        rgb = colorsys.hls_to_rgb(hue, .55, .48)
    else:
        lightness = .70 - .32 * min(1, abs(value) / (25 if layer == 2 else 8))
        rgb = colorsys.hls_to_rgb(.09 if value > 0 else .56, lightness, .5)
    return "#" + "".join(f"{round(v * 255):02x}" for v in rgb)


class Editor:
    def __init__(self, root):
        self.root = root
        self.doc = Map(40, 40)
        self.pending_view = None
        self.layer_image = None
        self.path = None
        self.history = []
        self.dirty = False
        self.start = None
        self.scale = 16
        self.layer = tk.StringVar(value=LAYERS[0])
        self.brushes = ["Rough", "Light", "1", "-1", "Deposit"]
        self.value = tk.StringVar()
        self.status = tk.StringVar()

        bar = ttk.Frame(root, padding=8)
        bar.pack(fill="x")
        for name, action in (("New", self.new), ("Open", self.open), ("Save", self.save),
                             ("Save as", lambda: self.save(True)), ("Undo", self.undo),
                             ("Zoom −", lambda: self.zoom(-4)), ("Zoom +", lambda: self.zoom(4))):
            ttk.Button(bar, text=name, command=action).pack(side="left", padx=2)
        side = ttk.Frame(root, padding=12)
        side.pack(side="left", fill="y")
        ttk.Label(side, text="Map layers", font=("TkDefaultFont", 13, "bold")).pack(anchor="w", pady=6)
        for name in LAYERS:
            ttk.Radiobutton(side, text=name, value=name, variable=self.layer,
                            command=self.select_layer).pack(anchor="w", pady=3)
        ttk.Separator(side).pack(fill="x", pady=8)
        for preset in PRESETS:
            ttk.Button(side, text=f"Open {preset}", command=lambda n=preset:
                       self.open(MAPS / "Resources" / "OcpMaps" / (n + ".txt"))).pack(fill="x", pady=2)
        self.label = ttk.Label(side)
        self.label.pack(anchor="w", pady=(20, 4))
        self.brush = ttk.Combobox(side, textvariable=self.value, width=22)
        self.brush.pack(anchor="w")
        self.hint = ttk.Label(side, wraplength=175)
        self.hint.pack(anchor="w", pady=8)
        ttk.Label(side, text="Click a cell or drag a rectangle to paint. Right-click to sample.",
                  wraplength=175).pack(anchor="w", pady=12)

        panel = ttk.Frame(root)
        panel.pack(fill="both", expand=True)
        self.canvas = tk.Canvas(panel, background="#303b3e", highlightthickness=0)
        canvas = self.canvas
        h = ttk.Scrollbar(panel, orient="horizontal", command=canvas.xview)
        v = ttk.Scrollbar(panel, orient="vertical", command=canvas.yview)
        def scrolled(bar, lo, hi):
            bar.set(lo, hi)
            self.schedule_view()

        canvas.configure(xscrollcommand=lambda a,b: scrolled(h, a, b),
                         yscrollcommand=lambda a,b: scrolled(v, a, b))
        canvas.bind("<Configure>", lambda _: self.schedule_view())
        canvas.grid(row=0, column=0, sticky="nsew")
        v.grid(row=0, column=1, sticky="ns")
        h.grid(row=1, column=0, sticky="ew")
        ttk.Label(panel, textvariable=self.status, padding=5).grid(row=2, column=0, sticky="w")
        panel.rowconfigure(0, weight=1)
        panel.columnconfigure(0, weight=1)
        canvas.bind("<Button-1>", self.press)
        canvas.bind("<B1-Motion>", self.drag)
        canvas.bind("<ButtonRelease-1>", self.release)
        canvas.bind("<Motion>", self.inspect)
        canvas.bind("<Button-3>", self.sample)
        root.protocol("WM_DELETE_WINDOW", self.close)
        root.bind("<Control-s>", lambda _: self.save())
        root.bind("<Control-z>", lambda _: self.undo())
        self.index = 0
        self.value.set(self.brushes[0])
        self.select_layer()

    def select_layer(self):
        self.brushes[self.index] = self.value.get()
        self.index = LAYERS.index(self.layer.get())
        choices = (GROUND, COVER)[self.index] if self.index < 2 else ()
        self.brush.configure(values=choices, state="readonly" if choices else "normal")
        self.value.set(self.brushes[self.index])
        self.label.configure(text=UNITS[self.index])
        self.hint.configure(text=HINTS[self.index])
        self.draw()

    def draw(self):
        c, s = self.canvas, self.scale
        w, h = self.doc.columns * s, self.doc.rows * s
        c.delete("all")
        c.configure(scrollregion=(0, 0, w, h))
        c.create_rectangle(0, 0, w, h, fill=color(self.index, DEFAULT[self.index]), outline="")
        if isinstance(self.doc, PresetMap):
            self.layer_image = self.preset_layer()
            self.schedule_view()
        else:
            self.layer_image = None
            for (x, z), cell in self.doc.cells.items():
                value = cell[self.index]
                if value != DEFAULT[self.index]:
                    c.create_rectangle(x*s, z*s, (x+1)*s, (z+1)*s, fill=color(self.index, value), outline="")
            if s >= 8:
                for x in range(0, w+1, s):
                    c.create_line(x, 0, x, h, fill="#a9aa98")
                for z in range(0, h+1, s):
                    c.create_line(0, z, w, z, fill="#a9aa98")
        name = self.path.name if self.path else "Untitled"
        self.root.title(f"{'*' if self.dirty else ''}{name} — OCP Map Editor")
        self.status.set(f"{self.doc.columns * 5} × {self.doc.rows * 5} m   ·   5 m per cell")

    def preset_layer(self):
        from PIL import Image, ImageColor
        doc, layer = self.doc, self.index
        if layer < 3:
            colors = (SIM_GROUND, COVER, range(256))[layer]
            palette = [channel for v in colors for channel in ImageColor.getrgb(color(layer, v))]
            image = doc.base.getchannel(layer).convert("P")
            image.putpalette(palette + [0] * (768 - len(palette)))
            image = image.convert("RGB")
        else:
            image = Image.new("RGB", doc.base.size, color(layer, DEFAULT[layer]))
        for index, left, top, right, bottom, value in doc.strokes:
            if index == layer:
                image.paste(color(layer, value), (left, top, right+1, bottom+1))
        return image

    def schedule_view(self):
        if self.layer_image is not None and self.pending_view is None:
            self.pending_view = self.root.after_idle(self.render_view)

    def render_view(self):
        from PIL import Image, ImageTk
        self.pending_view = None
        if self.layer_image is None:
            return
        c, s = self.canvas, self.scale
        x0 = max(0, int(c.canvasx(0)))
        y0 = max(0, int(c.canvasy(0)))
        x1 = min(int(self.doc.columns*s), int(c.canvasx(c.winfo_width())) + 1)
        y1 = min(int(self.doc.rows*s), int(c.canvasy(c.winfo_height())) + 1)
        if x1 <= x0 or y1 <= y0:
            return
        view = self.layer_image.resize((x1-x0, y1-y0), Image.Resampling.NEAREST,
                                       box=(x0/s, y0/s, x1/s, y1/s))
        self.photo = ImageTk.PhotoImage(view)
        c.delete("viewport")
        c.create_image(x0, y0, anchor="nw", image=self.photo, tags="viewport")
        if s >= 8:
            step = int(s)
            for x in range(x0 - x0 % step, x1, step):
                c.create_line(x, y0, x, y1, fill="#a9aa98", tags="viewport")
            for y in range(y0 - y0 % step, y1, step):
                c.create_line(x0, y, x1, y, fill="#a9aa98", tags="viewport")
        c.tag_raise("selection")

    def zoom(self, delta):
        if isinstance(self.doc, PresetMap):
            c = self.canvas
            cx = c.canvasx(c.winfo_width()/2) / self.scale
            cz = c.canvasy(c.winfo_height()/2) / self.scale
            self.scale = max(.125, min(32, self.scale * (2 if delta > 0 else .5)))
            self.draw()
            c.xview_moveto((cx - c.winfo_width()/(2*self.scale)) / self.doc.columns)
            c.yview_moveto((cz - c.winfo_height()/(2*self.scale)) / self.doc.rows)
        else:
            self.scale = max(4, min(48, self.scale + delta))
            self.draw()

    def point(self, event, clamp=False):
        x = int(self.canvas.canvasx(event.x) // self.scale)
        z = int(self.canvas.canvasy(event.y) // self.scale)
        if clamp:
            return max(0, min(x, self.doc.columns-1)), max(0, min(z, self.doc.rows-1))
        if 0 <= x < self.doc.columns and 0 <= z < self.doc.rows:
            return x, z

    def inspect(self, event):
        p = self.point(event)
        if p is not None:
            values = self.doc.at(p)
            self.status.set(f"X {p[0]*5} m   Z {p[1]*5} m   ·   {values[0]} / {values[1]}   ·   "
                            f"Elevation {values[2]} m   ·   Patch {values[3]:+} m   ·   Resource {values[4]}")

    def sample(self, event):
        p = self.point(event)
        if p is not None:
            self.value.set(self.doc.at(p)[self.index])

    def press(self, event):
        self.start = self.point(event)
        self.drag(event)

    def drag(self, event):
        if self.start is None:
            return
        x, z = self.point(event, True)
        a, b = self.start
        s = self.scale
        self.canvas.delete("selection")
        self.canvas.create_rectangle(min(a,x)*s, min(b,z)*s, (max(a,x)+1)*s, (max(b,z)+1)*s,
                                     outline="#172f47", width=3, tags="selection")
        self.inspect(event)

    def release(self, event):
        if self.start is None:
            return
        start, self.start = self.start, None
        self.canvas.delete("selection")
        try:
            changes = self.doc.paint(start, self.point(event, True), self.index, self.value.get())
        except ValueError as error:
            messagebox.showerror("Brush value", str(error))
            return
        if changes:
            self.history.append(changes)
            self.dirty = True
            self.draw()
            self.inspect(event)

    def undo(self):
        if self.history:
            self.doc.undo(self.history.pop())
            self.dirty = True
            self.draw()

    def leave(self):
        if not self.dirty:
            return True
        answer = messagebox.askyesnocancel("Unsaved map", "Save changes before continuing?")
        return answer is False or (answer is True and self.save())

    def close(self):
        if self.leave():
            self.root.destroy()

    def replace(self, doc, path):
        self.doc, self.path, self.dirty = doc, path, False
        self.scale = .25 if isinstance(doc, PresetMap) else 16
        self.history.clear()
        self.canvas.xview_moveto(0)
        self.canvas.yview_moveto(0)
        self.draw()

    def new(self):
        size = simpledialog.askstring("New map", "Columns × rows (5 m cells, 1–200 per axis)", initialvalue="40 x 40")
        if size is None:
            return
        try:
            cols, rows = size.lower().replace("×", "x").split("x")
            doc = Map(cols.strip(), rows.strip())
        except ValueError:
            messagebox.showerror("New map", "Enter dimensions such as 40 x 32, from 1 to 200 per axis.")
            return
        if self.leave():
            self.replace(doc, None)

    def open(self, path=None):
        path = path or filedialog.askopenfilename(initialdir=MAPS, filetypes=[("OCP maps", "*.txt")])
        if path:
            try:
                doc = Map.load(path)
            except (ValueError, OSError) as error:
                messagebox.showerror("Open map", str(error))
                return
            if self.leave():
                self.replace(doc, Path(path))

    def save(self, choose=False):
        path = self.path
        if choose or not path:
            path = filedialog.asksaveasfilename(initialdir=self.path.parent if self.path else MAPS,
                                                defaultextension=".txt", filetypes=[("OCP maps", "*.txt")])
        if not path:
            return False
        try:
            self.doc.save(path)
        except OSError as error:
            messagebox.showerror("Save map", str(error))
            return False
        self.path, self.dirty = Path(path), False
        self.draw()
        return True


if __name__ == "__main__":
    root = tk.Tk()
    root.geometry("1000x720")
    app = Editor(root)
    app.open(sys.argv[1] if len(sys.argv) > 1 else MAPS / "Meadow.txt")
    root.mainloop()
