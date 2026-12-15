namespace OCP
{
    public struct ExplosionExposure
    {
        public float blast;
        public float fragments;
        public bool frontArmor;

        public static ExplosionExposure Sample(IExplosionTerrain map, float bx, float by, float bz,
            float x, float y, float z, float height, float width, float length,
            float fx, float fz, bool infantry, bool frontalArmor)
        {
            var exposure = new ExplosionExposure();
            var highY = y + height * 0.75f;
            if (infantry)
            {
                var obstruction = map.TerrainObstruction(bx, by, bz, x, highY, z,
                    ExplosiveDamage.FullShadowDepthM);
                exposure.blast = ExplosiveDamage.BlastTransmission(obstruction);
                exposure.fragments = obstruction > 0f ? 0f : 1f;
                return exposure;
            }

            var lowY = y + height * 0.25f;
            if (by >= map.MaximumElevationM && lowY >= map.MaximumElevationM)
            {
                exposure.blast = 1f;
                exposure.fragments = 1f;
                return exposure;
            }

            var frontClear = 0;
            var otherClear = 0;
            // Front, right, rear, and left, each sampled at two heights.
            for (var face = 0; face < 4; face++)
            {
                var forward = face == 0 ? length * 0.45f : face == 2 ? -length * 0.45f : 0f;
                var right = face == 1 ? width * 0.45f : face == 3 ? -width * 0.45f : 0f;
                var sx = x + fx * forward + fz * right;
                var sz = z + fz * forward - fx * right;
                for (var level = 0; level < 2; level++)
                {
                    var obstruction = map.TerrainObstruction(bx, by, bz, sx,
                        level == 0 ? lowY : highY, sz, ExplosiveDamage.FullShadowDepthM);
                    exposure.blast += ExplosiveDamage.BlastTransmission(obstruction);
                    if (obstruction > 0f)
                        continue;
                    if (face == 0)
                        frontClear++;
                    else
                        otherClear++;
                }
            }
            exposure.blast *= 0.125f;
            exposure.fragments = (frontClear + otherClear) * 0.125f;
            exposure.frontArmor = frontalArmor && frontClear > 0 && otherClear == 0
                && DirectFire.IsFrontal(bx - x, bz - z, fx, fz);
            return exposure;
        }
    }
}
