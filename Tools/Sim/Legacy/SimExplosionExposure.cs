using System;

namespace Sim.Core
{
    public readonly struct SimExplosionExposure
    {
        public const int FullShadowDepthCm = 200;
        public static SimExplosionExposure Open => new SimExplosionExposure(SimFixed.OneQ30, SimFixed.OneQ30, false);

        public readonly long BlastQ30, FragmentsQ30;
        public readonly bool FrontArmor;

        private SimExplosionExposure(long blastQ30, long fragmentsQ30, bool frontArmor)
        {
            BlastQ30 = blastQ30;
            FragmentsQ30 = fragmentsQ30;
            FrontArmor = frontArmor;
        }

        // Obstruction reports depth in centimeters, capped at FullShadowDepthCm.
        public static SimExplosionExposure Sample(PointCm burst, PointCm feet,
            int height, int width, int length, long forwardX, long forwardY,
            bool infantry, bool frontalArmor, int maximumElevation,
            Func<PointCm, PointCm, int, int> obstruction)
        {
            int high = feet.Z + height * 3 / 4;
            if (infantry)
            {
                int depth = obstruction(burst, new PointCm(feet.X, feet.Y, high), FullShadowDepthCm);
                return new SimExplosionExposure(Transmission(depth), depth > 0 ? 0 : SimFixed.OneQ30, false);
            }

            int low = feet.Z + height / 4;
            if (burst.Z >= maximumElevation && low >= maximumElevation)
                return Open;

            long blast = 0;
            int frontClear = 0, otherClear = 0;
            for (int face = 0; face < 4; face++)
            {
                // Offsets are 45% of the full hull dimensions.
                int forward = face == 0 ? length : face == 2 ? -length : 0;
                int right = face == 1 ? width : face == 3 ? -width : 0;
                int x = feet.X + FaceOffset(forwardX * forward + forwardY * right);
                int y = feet.Y + FaceOffset(forwardY * forward - forwardX * right);
                for (int level = 0; level < 2; level++)
                {
                    int depth = obstruction(burst, new PointCm(x, y, level == 0 ? low : high), FullShadowDepthCm);
                    blast += Transmission(depth);
                    if (depth > 0) continue;
                    if (face == 0) frontClear++;
                    else otherClear++;
                }
            }
            bool front = frontalArmor && frontClear > 0 && otherClear == 0 &&
                SimDirectFire.SimIsFrontal(((long)burst.X - feet.X) * 10_000,
                    ((long)burst.Y - feet.Y) * 10_000, forwardX, forwardY);
            return new SimExplosionExposure(blast / 8, (frontClear + otherClear) * (SimFixed.OneQ30 / 8), front);
        }

        private static long Transmission(int obstructionCm) =>
            SimDamage.BlastTransmissionQ30(Math.Clamp(obstructionCm, 0, FullShadowDepthCm) * 10_000L);

        private static int FaceOffset(long valueQ30) =>
            (int)(valueQ30 * 45 / (100 * SimFixed.OneQ30));
    }
}
