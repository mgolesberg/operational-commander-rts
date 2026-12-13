// Vision windows: each unit sees through up to 5 directional arcs. A
// window is fixed to the hull by default, or slaved to a weapon slot's
// traverse (sensors that look where the gun points). Detection mechanics
// consume WindowFacing; the arcs themselves are data on UnitDef. Pure C#.
//
// Line of sight is shadowed by terrain: hills, plateaus, and single-cell
// spires block. When detection/fog is switched on, every spot check must
// gate on HasLineOfSight. Nothing calls it yet: vision stays off until
// that system is built.
using System;

namespace OCP
{
    // No Unity attributes here: this file must compile standalone for
    // headless verification. Comments serve as the inspector tooltips.
    [Serializable]
    public struct VisionWindow
    {
        public float facingDeg; // degrees clockwise from hull forward
        public float widthDeg; // full arc width in degrees
        public bool traverseWithWeapon; // adds the weapon slot's traverse
        public int weaponSlot; // used only when traversing
    }

    public static class Vision
    {
        public const int MaxWindows = 5;

        public static float WindowFacing(
            float hullYawDeg, VisionWindow window, float weaponTraverseDeg)
        {
            var facing = hullYawDeg + window.facingDeg;
            if (window.traverseWithWeapon)
                facing += weaponTraverseDeg;
            return facing;
        }

        // Eye (or aim-point) height for a unit standing on the terrain.
        public static float EyeY(MapData map, float x, float z, float statureM)
        {
            return EyeY((ITerrainQueries)map, x, z, statureM);
        }

        public static float EyeY(ITerrainQueries map, float x, float z, float statureM)
        {
            return map.HeightAt((int)Math.Floor(x), (int)Math.Floor(z)) + statureM;
        }

        // Detection and direct fire use the same stepped terrain and grazing
        // convention. Vision preserves its short trim at both segment ends.
        public static bool HasLineOfSight(MapData map,
            float ox, float oy, float oz, float tx, float ty, float tz)
        {
            return HasLineOfSight((ITerrainQueries)map, ox, oy, oz, tx, ty, tz);
        }

        public static bool HasLineOfSight(ITerrainQueries map,
            float ox, float oy, float oz, float tx, float ty, float tz)
        {
            var dx = tx - ox;
            var dz = tz - oz;
            if (dx == 0f && dz == 0f)
                return true; // same column: nothing between
            const float trim = 1e-3f;
            var sx = ox + dx * trim;
            var sz = oz + dz * trim;
            var ex = tx - dx * trim;
            var ez = tz - dz * trim;
            var dy = ty - oy;
            var heightAtStart = oy + dy * trim;
            return float.IsPositiveInfinity(map.FirstTerrainContact(sx, heightAtStart, sz,
                ex - sx, dy * (1f - 2f * trim), ez - sz, 1f));
        }
    }
}
