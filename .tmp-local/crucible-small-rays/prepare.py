from pathlib import Path

here = Path(__file__).resolve().parent
core = here.parents[1] / "Assets/_Project/Scripts/Sim/Core"

def replace(source, old, new, count=1):
    if source.count(old) != count:
        raise ValueError(f"Expected {count} matches for {old!r}, got {source.count(old)}")
    return source.replace(old, new)

name = "Simulation.GameplayPositions.cs"
text = (core / name).read_text(encoding="utf-8-sig")
text = replace(text, "private readonly SpatialIndex index = new SpatialIndex();",
    """private readonly SpatialIndex index = new SpatialIndex();
            internal readonly SpatialIndex BenchBlockers = global::RayBench.Mode == 0 ? null : new SpatialIndex();""")
text = replace(text, "index.Remove((uint)id + 1);",
    """index.Remove((uint)id + 1);
                BenchBlockers?.Remove((uint)id + 1);""")
text = replace(text, """if (SlotOf(id) >= 0)
                        index.Upsert((uint)id + 1, Around(world.x[id], world.y[id], radiusCm[id]));""",
    """if (SlotOf(id) >= 0)
                    {
                        index.Upsert((uint)id + 1, Around(world.x[id], world.y[id], radiusCm[id]));
                        if (BenchBlockers != null)
                        {
                            var units = world.gameplayOrders;
                            // Include rotated extents, exterior riders, 0.5 m friendly padding
                            // in both local axes, and integer-ray rounding margin.
                            long halfSumMm = units.hitboxHalfWidthMm[id] + units.hitboxHalfLengthMm[id];
                            int reach = (int)((Math.Max(1000L, halfSumMm) + 1029L) / 10);
                            BenchBlockers.Upsert((uint)id + 1, Around(world.x[id], world.y[id], reach));
                        }
                    }""")
(here / name).write_text(text, encoding="utf-8")

name = "Simulation.GameplayTargeting.cs"
text = (core / name).read_text(encoding="utf-8-sig")
text = replace(text, "bool hull, out bool obscured, uint targetBuilding = 0)",
    "bool hull, out bool obscured, uint targetBuilding = 0, bool upperRay = false)")
text = replace(text, "obscured = true;",
    """obscured = true;
                if (global::RayBench.Counts)
                {
                    global::RayBench.Rays++;
                    if (upperRay) global::RayBench.UpperRays++;
                }""")
if "--phase-timing" in __import__("sys").argv:
    old = text[text.index("                if (nativeShotTerrain != null)"):text.index("                if (airWorld.buildingRayBoxes != null)")]
    text = replace(text, old, """                long terrainStart = global::RayBench.StartPhase();
                try
                {
""" + "\n".join("    " + line if line else line for line in old.rstrip().splitlines()) +
        """
                }
                finally { global::RayBench.EndPhase(terrainStart, ref global::RayBench.TerrainTime); }

""")
start = text.index("                int found = tracker.Query((muzzle.X")
end = text.index("                obscured = false;", start)
original = text[start:end]
body = original[original.index("                    int b = unit.id;"):]
body = body[:body.rindex("                }")]
body = body.replace(" continue;", " return false;").replace("                    return false;\n","                    return true;\n")
body = "\n".join(line[4:] for line in body.splitlines())
new = """                bool blocked;
                if (global::RayBench.Counts) global::RayBench.BodyRays++;
                if (global::RayBench.Mode != 0)
                {
                    blocked = BenchBlockersHit(id, target, point, targetBuilding, ray, upperRay);
                }
                else
                {
                    blocked = false;
                    int found = tracker.Query((muzzle.X + point.X) / 2000000f, (muzzle.Z + point.Z) / 2000000f,
                        (float)(horizontal / 2000000d) + blockerExtent, obstructionQuery, maxUnits);
                    if (global::RayBench.Counts)
                    {
                        global::RayBench.Queries++;
                        global::RayBench.Gathered += found;
                    }
                    for (int k = 0; k < found; k++)
                    {
                        if (!BenchTestBody(id, target, point, targetBuilding, ray, tracker.Slot(obstructionQuery[k])))
                            continue;
                        blocked = true;
                        break;
                    }
                }
                if (blocked) return false;
"""
if "--phase-timing" in __import__("sys").argv:
    new = new.replace("                bool blocked;", """                long bodyStart = global::RayBench.StartPhase();
                if (global::RayBench.Counts && upperRay) global::RayBench.UpperBodyRays++;
                bool blocked;""").replace("                if (blocked) return false;",
        """                global::RayBench.EndPhase(bodyStart, ref global::RayBench.BodyTime);
                if (blocked) return false;""")
text = text[:start] + new + text[end:]
marker = "            bool FriendlyBuilding(int shooter, uint id) =>"
text = replace(text, marker, """            bool BenchTestBody(int id, int target, WeaponPoint point, uint targetBuilding, SimShot ray, TrackedUnit unit)
            {
                if (global::RayBench.Counts) global::RayBench.BodyTests++;
""" + body + "\n            }\n\n" + marker)
text = replace(text, "if (ClearSample(id, slot, -1, shooter, muzzle, aim, hull, building.Id)) return true;",
    "if (ClearSample(id, slot, -1, shooter, muzzle, aim, hull, out _, building.Id, upperRay: true)) return true;")
for setup, loop, make_point, invoke in [
    ("UpperSamples(points, upper);", "foreach (int index in upper)",
     "new WeaponPoint(box.x * 1000 + p.X * 9900L, y * 1000 + p.Z * 9900L, box.z * 1000 + p.Y * 9900L)",
     "if (ClearSample(id, slot, -1, shooter, muzzle, aim, hull, out _, building.Id, upperRay: true)) return true;"),
    ("if (preferred > 0) (upper[0], upper[preferred]) = (upper[preferred], upper[0]);", "foreach (int pointIndex in upper)",
     "new WeaponPoint(origin.X + (p.X * cos + p.Y * sin) * 10000 / q, cy + p.Z * 10000L, origin.Z + (p.Y * cos - p.X * sin) * 10000 / q)",
     "if (ClearSample(id, slot, target, shooter, muzzle, aim, hull, out _, upperRay: true))")
]:
    block_start = text.index("                " + loop, text.index(setup))
    call_start = text.index("                    if (ClearSample", block_start)
    point_index = "index" if "building.Id" in invoke else "pointIndex"
    block = f"""                Span<WeaponPoint> upperAims = stackalloc WeaponPoint[3];
                for (int rank = 0; rank < upper.Length; rank++)
                {{
                    var p = points[upper[rank]];
                    upperAims[rank] = {make_point};
                }}
                if (global::RayBench.Mode == 2) BenchSetUpper(upperAims);
                for (int rank = 0; rank < upperAims.Length; rank++)
                {{
                    int {point_index} = upper[rank];
                    aim = upperAims[rank];
                    {invoke}"""
    text = text[:block_start] + block + text[text.index("\n", call_start):]
(here / name).write_text(text, encoding="utf-8")

