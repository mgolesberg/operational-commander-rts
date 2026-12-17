using System;
using System.Collections.Generic;

namespace OCP
{
    internal static class CrucibleBattle
    {
        internal const int Center = 5000;
        internal const int Width = 10000, Overlap = 2000, Rear = 1000;
        internal const int CommonCount = 5000 + 200 + 100 + 40 + 30 + 10;
        internal const int PlayerCount = CommonCount + 20 + 10;
        internal const int Capacity = CommonCount + PlayerCount;
        internal const int SmallDivisor = 5;
        internal const int SmallCapacity = Capacity / SmallDivisor;

        internal enum UnitKind { Infantry, BigBrother, Buggy, IronCurtain, Mortar, Sovereign, Battlestar }

        internal static void Deploy(uint seed, int player, Action<UnitKind, int, float, float> spawn, int divisor = 1, int width = Width)
        {
            const int spacing = 10;
            var random = new Random(unchecked((int)seed));
            var occupied = new HashSet<(int X, int Z)>();
            int overlapMin = Center - Overlap / 2;
            int overlapMax = Center + Overlap / 2;
            for (int side = 0; side < 2; side++)
            {
                int rearMin = side == player ? overlapMin - Rear : overlapMax;
                int min = Math.Min(rearMin, overlapMin);
                int max = Math.Max(rearMin + Rear, overlapMax);
                Place(UnitKind.Infantry, 5000, overlapMin, overlapMax);
                Place(UnitKind.BigBrother, 200, overlapMin, overlapMax);
                Place(UnitKind.Buggy, 100, min, max);
                Place(UnitKind.IronCurtain, 40, min, max);
                Place(UnitKind.Mortar, 30, rearMin, rearMin + Rear);
                Place(UnitKind.Sovereign, side == player ? 20 : 10, rearMin, rearMin + Rear);
                if (side == player)
                    Place(UnitKind.Battlestar, 20, min, max);

                void Place(UnitKind kind, int count, int from, int to)
                {
                    for (int i = 0; i < count / divisor; i++)
                    {
                        int x, z;
                        do
                        {
                            x = random.Next((Center - width / 2) / spacing, (Center + width / 2) / spacing);
                            z = random.Next(from / spacing, to / spacing);
                        } while (!occupied.Add((x, z)));
                        spawn(kind, side, x * spacing + spacing / 2f, z * spacing + spacing / 2f);
                    }
                }
            }
        }
    }
}
