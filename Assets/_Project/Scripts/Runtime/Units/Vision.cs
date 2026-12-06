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
            return map.HeightAt((int)MathF.Floor(x), (int)MathF.Floor(z)) + statureM;
        }

        // True when the segment from eye (o) to target point (t) stays above
        // every terrain cell top between them. Hills, plateaus, and narrow
        // spires block; a ray grazing exactly at a cell top reads clear.
        // Both ends are trimmed, so the eye's and target's own cells never
        // self-block, and ascending onto (or descending from) high ground
        // works. Off-map cells read clear. Endpoints should be in bounds;
        // absurdly distant ones fail open (visible) via the guard below.
        // DDA walk, same Amanatides & Woo style as DirectFire.GridShot.
        // Cost is O(cells crossed): stagger future spot checks across ticks
        // and, if that still hurts, back this with a max-height pyramid.
        public static bool HasLineOfSight(MapData map,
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
            var rdx = ex - sx;
            var rdz = ez - sz;
            if (rdx == 0f && rdz == 0f)
                return true;
            var dy = ty - oy;
            var y0 = oy + dy * trim;
            var y1 = ty - dy * trim;
            var ix = (int)MathF.Floor(sx);
            var iz = (int)MathF.Floor(sz);
            var stepX = rdx > 0f ? 1 : -1;
            var stepZ = rdz > 0f ? 1 : -1;
            var tDeltaX = rdx != 0f ? 1f / MathF.Abs(rdx) : float.PositiveInfinity;
            var tDeltaZ = rdz != 0f ? 1f / MathF.Abs(rdz) : float.PositiveInfinity;
            var distX = stepX > 0 ? ix + 1 - sx : sx - ix;
            var distZ = stepZ > 0 ? iz + 1 - sz : sz - iz;
            var tMaxX = rdx != 0f ? distX / MathF.Abs(rdx) : float.PositiveInfinity;
            var tMaxZ = rdz != 0f ? distZ / MathF.Abs(rdz) : float.PositiveInfinity;
            var t = 0f;
            var guard = map.width + map.height + 2;
            for (var iter = 0; iter < guard; iter++)
            {
                var tExit = tMaxX < tMaxZ ? tMaxX : tMaxZ;
                if (tExit > 1f)
                    tExit = 1f;
                var ya = y0 + (y1 - y0) * t;
                var yb = y0 + (y1 - y0) * tExit;
                var lowest = ya < yb ? ya : yb;
                if (map.InBounds(ix, iz) && map.HeightAt(ix, iz) > lowest)
                    return false;
                if (tExit >= 1f)
                    return true;
                t = tExit;
                if (tMaxX < tMaxZ)
                {
                    ix += stepX;
                    tMaxX += tDeltaX;
                }
                else
                {
                    iz += stepZ;
                    tMaxZ += tDeltaZ;
                }
            }
            return true;
        }
    }
}
