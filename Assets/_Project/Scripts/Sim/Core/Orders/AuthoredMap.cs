using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Sim.Core;
using Sim.Content;

namespace OCP
{
    // Coordinates index 5 m authoring cells. Empty cells have the CLR defaults.
    public sealed class AuthoredMap
    {
        public const int CellMeters = Heightfield.SampleCm / 100;
        public readonly struct Cell
        {
            public readonly TerrainType Ground;
            public readonly VegLevel Cover;
            public readonly short Elevation, Relief;
            public readonly string Resource;
            internal Cell(TerrainType ground, VegLevel cover, short elevation, short relief, string resource)
            {
                Ground = ground;
                Cover = cover;
                Elevation = elevation;
                Relief = relief;
                Resource = resource;
            }
        }

        readonly Cell[,] cells;
        // Version 2 references a named 10 km terrain generator. Later strokes win
        // within their own layer; unpainted layers retain the original 1 m detail.
        public string Preset { get; private set; }
        readonly List<Stroke> strokes = new List<Stroke>();
        sealed class Stroke
        {
            public int Left, Top, Right, Bottom, Layer, Value;
            public string Resource;
        }
        public int Columns => Preset == null ? cells.GetLength(0) : 2000;
        public int Rows => Preset == null ? cells.GetLength(1) : 2000;
        public Cell this[int x, int z] => Preset == null ? cells[x, z] :
            throw new InvalidOperationException("Read preset terrain from the built MapData.");

        public string ResourceAt(int x, int z)
        {
            if ((uint)x >= Columns || (uint)z >= Rows) throw new ArgumentOutOfRangeException();
            if (Preset == null) return cells[x, z].Resource;
            for (int i = strokes.Count - 1; i >= 0; i--)
            {
                var s = strokes[i];
                if (s.Layer == 4 && x >= s.Left && x <= s.Right && z >= s.Top && z <= s.Bottom)
                    return s.Resource;
            }
            return null;
        }

        AuthoredMap(int columns, int rows) { cells = new Cell[columns, rows]; }

        static int Number(string value, int min, int max, int line)
        {
            if (!int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n)
                || n < min || n > max)
                throw new FormatException($"Line {line}: expected an integer from {min} to {max}.");
            return n;
        }

        static T Category<T>(string value, int line) where T : struct, Enum
        {
            if (value == "Open" || !Enum.IsDefined(typeof(T), value))
                throw new FormatException($"Line {line}: unknown {typeof(T).Name} '{value}'.");
            return (T)Enum.Parse(typeof(T), value);
        }

        public static AuthoredMap Parse(string text)
        {
            using var reader = new StringReader(text);
            AuthoredMap map = null;
            var seen = new HashSet<int>();
            int line = 0;
            string row;
            while ((row = reader.ReadLine()) != null)
            {
                line++;
                string[] fields = row.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (fields.Length == 0) continue;
                if (map == null)
                {
                    if (fields.Length == 3 && fields[0] == "OCPMAP" && fields[1] == "2" &&
                        (fields[2] == "Crucible" || fields[2] == "Gettysburg"))
                    {
                        map = new AuthoredMap(0, 0) { Preset = fields[2] };
                        continue;
                    }
                    if (fields.Length != 4 || fields[0] != "OCPMAP" || fields[1] != "1")
                        throw new FormatException("Expected OCPMAP 1 columns rows.");
                    map = new AuthoredMap(Number(fields[2], 1, 200, line), Number(fields[3], 1, 200, line));
                    continue;
                }
                if (map.Preset != null)
                {
                    map.ParseStroke(fields, line);
                    continue;
                }
                if (fields.Length != 7) throw new FormatException($"Line {line}: expected seven cell fields.");
                int x = Number(fields[0], 0, map.Columns - 1, line);
                int z = Number(fields[1], 0, map.Rows - 1, line);
                if (!seen.Add(z * map.Columns + x)) throw new FormatException($"Line {line}: duplicate cell.");
                string resource = fields[6];
                if (resource != "-" && !Regex.IsMatch(resource, @"^[a-zA-Z][a-zA-Z0-9_-]{0,47}$"))
                    throw new FormatException($"Line {line}: invalid resource identifier.");
                map.cells[x, z] = new Cell(Category<TerrainType>(fields[2], line), Category<VegLevel>(fields[3], line),
                    (short)Number(fields[4], -3276, 3276, line), (short)Number(fields[5], -3276, 3276, line),
                    resource == "-" ? null : resource);
            }
            return map ?? throw new FormatException("Missing map header.");
        }

        static readonly string[] Layers = { "ground", "cover", "elevation", "relief", "resource" };

        void ParseStroke(string[] fields, int line)
        {
            if (fields.Length != 6) throw new FormatException($"Line {line}: expected layer x0 z0 x1 z1 value.");
            var s = new Stroke { Layer = Array.IndexOf(Layers, fields[0]) };
            s.Left = Number(fields[1], 0, Columns - 1, line);
            s.Top = Number(fields[2], 0, Rows - 1, line);
            s.Right = Number(fields[3], s.Left, Columns - 1, line);
            s.Bottom = Number(fields[4], s.Top, Rows - 1, line);
            string v = fields[5];
            switch (s.Layer)
            {
                case 0: s.Value = (int)Category<TerrainType>(v, line); break;
                case 1: s.Value = (int)Category<VegLevel>(v, line); break;
                case 2: case 3: s.Value = Number(v, -3276, 3276, line); break;
                case 4:
                    if (v != "-" && !Regex.IsMatch(v, @"^[a-zA-Z][a-zA-Z0-9_-]{0,47}$"))
                        throw new FormatException($"Line {line}: invalid resource identifier.");
                    s.Resource = v == "-" ? null : v;
                    break;
                default: throw new FormatException($"Line {line}: unknown layer.");
            }
            strokes.Add(s);
        }

        // Resolve strokes on a single row so wide rectangle fills use bounded memory.
        bool ResolveRow(int row, int?[][] layers, int firstLayer, int lastLayer)
        {
            for (int i = firstLayer; i <= lastLayer; i++) Array.Clear(layers[i], 0, Columns);
            bool changed = false;
            foreach (var s in strokes)
            {
                if (s.Layer < firstLayer || s.Layer > lastLayer || row < s.Top || row > s.Bottom) continue;
                changed = true;
                for (int x = s.Left; x <= s.Right; x++) layers[s.Layer][x] = s.Value;
            }
            return changed;
        }

        public Simulation Build(uint seed, out MapData paint, MapData presetTerrain = null, int capacity = 1)
        {
            if ((Preset == null) != (presetTerrain == null) ||
                (presetTerrain != null && (presetTerrain.Width != Columns * CellMeters || presetTerrain.Height != Rows * CellMeters)))
                throw new ArgumentException("Supply the matching generated terrain for preset maps.");
            paint = presetTerrain ?? new MapData(Columns * CellMeters, Rows * CellMeters);
            var layers = new int?[4][];
            for (int i = 0; i < layers.Length; i++) layers[i] = new int?[Columns];
            if (Preset == null)
            {
                for (int z = 0; z < paint.Height; z++)
                for (int x = 0; x < paint.Width; x++)
                {
                    var cell = cells[x / CellMeters, z / CellMeters];
                    Paint(paint, x, z, cell.Ground, cell.Cover, cell.Elevation);
                }
            }
            else ApplyPresetPaint(paint, layers);

            var field = SimTerrainQueries.SampleHeightfield(paint);
            var world = new Simulation(capacity, field.WidthCm, field.HeightCm, seed, new[] { new UnitType(1, 1, 1, 1) }, field);
            var patches = new List<SurfacePatch>();
            if (Preset != null)
                BuildPresetPatches(field, layers, patches);
            else
                for (int z = 0; z < Rows; z++)
                for (int x = 0; x < Columns; x++)
                    if (cells[x, z].Relief != 0)
                        patches.Add(MakePatch(field, x, z, x + 1, z + 1, cells[x, z].Relief));
            if (!world.TryConstructTerrain(patches.ToArray())) throw new InvalidDataException("Terrain patches could not be placed.");
            world.PublishNavigation(world.TerrainRevision);
            return world;
        }

        static void Paint(MapData paint, int x, int z, TerrainType ground, VegLevel cover, short height)
        {
            paint.SetCell(x, z, ground, height);
            if (cover != VegLevel.None)
                paint.SetOverlays(x, z, ground == TerrainType.Rough, cover, false);
        }

        void ApplyPresetPaint(MapData paint, int?[][] layers)
        {
            for (int row = 0; row < Rows; row++)
            {
                if (!ResolveRow(row, layers, 0, 2)) continue;
                for (int col = 0; col < Columns; col++)
                {
                    int? ground = layers[0][col], cover = layers[1][col], height = layers[2][col];
                    if (ground == null && cover == null && height == null) continue;
                    for (int z = row * CellMeters; z < (row + 1) * CellMeters; z++)
                    for (int x = col * CellMeters; x < (col + 1) * CellMeters; x++)
                        Paint(paint, x, z, (TerrainType)(ground ?? (int)paint.TerrainAt(x, z)),
                            (VegLevel)(cover ?? (int)paint.VegAt(x, z)), (short)(height ?? paint.HeightAt(x, z)));
                }
            }
        }

        // Merge identical horizontal relief runs across consecutive rows. A map-wide
        // stroke becomes one feature and overlapping edits get disjoint geometry.
        void BuildPresetPatches(Heightfield field, int?[][] layers, List<SurfacePatch> patches)
        {
            var active = new Dictionary<(int left, int end, int relief), int>();
            var next = new Dictionary<(int left, int end, int relief), int>();
            for (int row = 0; row <= Rows; row++)
            {
                if (row < Rows && ResolveRow(row, layers, 3, 3))
                {
                    for (int x = 0; x < Columns;)
                    {
                        int left = x;
                        int value = layers[3][x++] ?? 0;
                        if (value == 0) continue;
                        while (x < Columns && layers[3][x] == value) x++;
                        var key = (left, x, value);
                        next.Add(key, active.TryGetValue(key, out var top) ? top : row);
                    }
                }
                foreach (var run in active)
                    if (!next.ContainsKey(run.Key))
                        patches.Add(MakePatch(field, run.Key.left, run.Value, run.Key.end, row, run.Key.relief));
                active.Clear();
                (active, next) = (next, active);
            }
        }

        SurfacePatch MakePatch(Heightfield field, int x, int z, int endX, int endZ, int relief)
        {
            int left = x * Heightfield.SampleCm, bottom = z * Heightfield.SampleCm;
            int right = endX * Heightfield.SampleCm, top = endZ * Heightfield.SampleCm;
            // Narrow patches need interior vertices within a single 5 m cell.
            int spacing = endX - x >= 3 && endZ - z >= 3 ? Heightfield.SampleCm : 100;
            int columns = (right - left) / spacing + 1, rows = (top - bottom) / spacing + 1;
            var heights = new int[columns * rows];
            for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
            {
                int height = field.BoundaryElevationCm(left + i * spacing, bottom + j * spacing);
                bool interior = i > 0 && i < columns - 1 && j > 0 && j < rows - 1;
                heights[j * columns + i] = height + (interior ? relief * 100 : 0);
            }
            return new SurfacePatch((uint)(1 + z * Columns + x), relief > 0 ? FeatureKind.Berm : FeatureKind.Ditch,
                0, 0, SurfaceFlags.BlocksVision | SurfaceFlags.BlocksRays, left, bottom, right, top, spacing, heights);
        }
    }
}
