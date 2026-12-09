# Maps: The Crucible and Gettysburg (1863 terrain)

Implementation: `Assets/_Project/Scripts/Runtime/Map/LargeMapPresets.cs`
(pure C#, headless-verifiable). Scenes: `OCP/Build Crucible Scene` and
`OCP/Build Gettysburg Scene` (`Test_Crucible.unity`, `Test_Gettysburg.unity`).
Gameplay runs on the full 1m grid; visuals are decimated (20m Crucible,
40m Gettysburg) and presentation-only.

## The Crucible (10km x 10km)

Bowl for close-quarters pain. Rim rises to ~35m at the map edge
(smootherstep from r=3000m, +/-1m deterministic tooth past r=3000 so the rim
is not a glass table). Vegetation thickens outward: clear inside r=2800m,
light r=2800-3600m, thick beyond r=3600m, with rough footing mixed into the
r=3600-4700m band. Center (r<2800m) is flat (0m) and clear. No roads, no
water, nothing impassable — the bowl does the work: short sight lines
attacking uphill, exposure defending downhill.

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
