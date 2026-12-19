# Maps

## Edit an authored map

From the Unity project folder, run `python Tools/MapEditor/editor.py` with Python 3 and Tkinter. The editor opens Meadow, a 180 × 120 m example. Pass a map filename to open another map at startup.

Choose a layer and brush value. Click to paint one 5 m cell, drag to fill a rectangle, or right-click to copy the value under the pointer. Hover to inspect all five values. Use Undo to revert a stroke and Save As to create a variant. New accepts rectangular maps from 1 to 200 cells per axis.

Save the text file in `Assets/_Project/Data/Maps`. In Unity choose **OCP → Preview Authored Map**, select the file and enter Play Mode. The scene builds its terrain from the selected asset each time Play Mode starts. The resource layer holds named placements for future gameplay. See the [map format](../../docs-rts/Maps.md) for layer semantics.

Pure C# callers use `AuthoredMap.Parse(text)` to inspect the five layers by cell coordinate. `Build(seed, out paint)` creates the simulation terrain and its matching material grid. Run `dotnet run --project Tools/Sim -- authored-map` and `python Tools/MapEditor/test_editor.py` to check the shared file contract and editor.

## Procedural maps

Implementation: `Assets/_Project/Scripts/Runtime/Map/LargeMapPresets.cs`
(pure C#, headless-verifiable). Scenes: `OCP/Build Crucible Scene` and
`OCP/Build Gettysburg Scene` (`Test_Crucible.unity`, `Test_Gettysburg.unity`).
Gameplay runs on the full 1m grid; visuals are decimated (20m Crucible,
40m Gettysburg) and presentation-only.

## The Crucible (10km x 10km)

Bowl for close-quarters pain. A circular rim at 150m starts declining 100m in
from each wall midpoint and falls over 500m into a flat 0m bowl (smootherstep,
+/-1m deterministic tooth on rim and slope so neither is a glass table).
Each corner holds a rounded 2000m square cutout (200m corner radius) at 0m,
set 100m off the edges so a rim strip stays behind it and reaching into the
flat bowl, with an abrupt cliff where it meets high ground, ringed there by a
2m impassable lip 2m below the high ground: units above can see and shoot over
the lip but cannot path down the cliff (Sim movement queries honor the
paint). Where a cutout meets the flat there is no lip and the passage is open.
Low walls (neighboring ground at or below 40m) get a 12m graded ramp instead
of a cliff, so units can walk between the low slope and the cutout floor;
the 40m line is judgement for where a bank stops reading as climbable.
Smooth hills (60 patches, 80-250m radius, 5-20m high) and gullies (80 patches,
40-150m radius, 2-5m deep) scatter across the flat bowl only, from the same
fixed seed; rim, slope, lips, cutouts, and the map center stay as painted.
Ten ridges (100-700m long, 40-120m wide, 5-20m high, random angles) join them
under the same cap and confinement.
Base ground is Even, clear, soft, dry everywhere. Deterministic patches then
scatter light vegetation (250 patches, 40-140m radius) and dense vegetation
(170 patches, 30-110m radius), followed by rough-footing patches (220 patches,
35-130m radius) that may overlap vegetation. The rim top (r >= 4900m) is then
forced to light vegetation, with 80 rim-confined rough patches (35-130m radius)
scattered along it keeping that light veg, while the slope below (4400m <= r
< 4900m) is cleared of vegetation. Fixed LCG seed, so every paint is
identical. No roads, no water, nothing impassable — the bowl does the work:
short sight lines attacking uphill, exposure defending downhill.

## Gettysburg and vicinity, 1863 (10km x 10km, terrain only)

Approximated from `docs-rts/images/Gettysburg Map` (ACW35a, 36b, 37a, 37b —
same ground at four battle times). 10km window on the sheets, true scale:
sheet coords x in [5000, 15000], z in [5900, 15900]; town datum at map
(5000, 4100), 900m north of map center. +X east, +Z south, map north (-Z)
matches sheet north. Elevations are relief
meters above town datum, read off the 520/560/600/640ft overprint:
Seminary/McPherson/Herr ridges 10-14m, Cemetery Hill 16m, Cemetery Ridge
14m, Culp's Hill 22m, Benner Hill 18m, Wolf Hill 28m, Little Round Top 38m,
Round Top 55m (both Rough), Devil's Den 12m Rough. Rock Creek, Willoughby
Run, Stevens Run, and Plum Run are uniform shallow (Water1m, 6-10m wide).
Eleven 1863 roads plus the town street grid are Road cells (~4m); roads
painted after streams, so crossings read as fords. Woodlots (McPherson's,
Herbst, Pitzer, Round Tops, Culp's, Spangler's Spring, Wolf, Benner,
Trostle) are veg overlays from the green overprint. No troop
concentrations: the scenes carry only a friendly probe force (5 infantry,
buggy, tank, mortar carrier, all Idle, squad leader selected).

### Uncertain areas (set clear flat 0m, Even, no veg)

1. Everything beyond ~7km of town (map corners and far edges) — outside
   reliable sheet coverage at a usable scale.
2. Farmland micro-relief between named ridges — real 1863 farmland
   undulates a few meters; set 0 pending better sources.
3. Exact 1863 tree lines and orchard extents — boundaries approximate;
   orchards read as clear (no orchard terrain type yet).
4. Stream widths, depths, and fords — uniform Water1m; no deep water and no
   impassable banks anywhere on this battlefield.
5. The unfinished-railroad cut west of town — shown as Road at grade; not
   carved (see SCRATCHPAD open question on cuts at fine resolution).
6. Town buildings — road grid only, clear flat; no building footprints.
7. Absolute elevations — datum-relative relief only, not feet above sea.

### Not modeled (deferred, not uncertain)

- Dynamic destruction / craters (construction-only per D-068).
- Troop concentrations (per request: terrain only).
