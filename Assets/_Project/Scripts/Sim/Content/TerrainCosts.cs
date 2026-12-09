using System;

namespace Sim.Content
{
    public enum GroundKind : byte { Even, Rough, Road, Impassable, Water1m, WaterDeep }
    public enum Vegetation : byte { Clear, VegLight, VegThick }
    public enum Locomotion : byte { Leg, Track, Wheeled, Walker, Hover }

    public readonly struct TerrainProfile : IEquatable<TerrainProfile>
    {
        public readonly GroundKind Ground;
        public readonly Vegetation Vegetation;
        public readonly bool Soft, Wet;

        public TerrainProfile(GroundKind ground, Vegetation vegetation = Vegetation.Clear,
            bool soft = false, bool wet = false)
        {
            if ((uint)ground > (uint)GroundKind.WaterDeep || (uint)vegetation > (uint)Vegetation.VegThick ||
                (ground >= GroundKind.Road && vegetation != Vegetation.Clear) ||
                (ground >= GroundKind.Impassable && (soft || wet)))
                throw new ArgumentException("Invalid terrain profile.");
            Ground = ground;
            Vegetation = vegetation;
            Soft = soft;
            Wet = wet;
        }

        internal int Index
        {
            get
            {
                int condition = (Soft ? 2 : 0) + (Wet ? 1 : 0);
                switch (Ground)
                {
                    case GroundKind.Even: return (int)Vegetation * 4 + condition;
                    case GroundKind.Rough: return 12 + (int)Vegetation * 4 + condition;
                    case GroundKind.Road: return 24 + condition;
                    default: return 25 + (int)Ground;
                }
            }
        }

        public bool Equals(TerrainProfile other) => Index == other.Index;
        public override bool Equals(object obj) => obj is TerrainProfile other && Equals(other);
        public override int GetHashCode() => Index;
    }

    public sealed class TerrainCosts
    {
        public const int ProfileCount = 31;
        public const int LocomotionCount = 5;
        private readonly byte[,] percentages = new byte[ProfileCount, LocomotionCount];

        public TerrainCosts(string csv)
        {
            string[] rows = csv.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (rows.Length != ProfileCount + 1 ||
                rows[0] != "Ground,Vegetation,Soil,Moisture,Leg,Track,Wheeled,Walker,Hover")
                throw new FormatException("Invalid terrain table header or row count.");
            var seen = new bool[ProfileCount];
            for (int i = 1; i < rows.Length; i++)
            {
                string[] columns = rows[i].Split(',');
                TerrainProfile profile = ReadProfile(columns);
                bool blocked = profile.Ground == GroundKind.Impassable || profile.Ground == GroundKind.WaterDeep;
                if (seen[profile.Index]) throw new FormatException("Duplicate terrain table profile.");
                seen[profile.Index] = true;
                for (int j = 0; j < LocomotionCount; j++)
                {
                    int speed = ParsePercent(columns[4 + j]);
                    if (blocked ? speed != 0 : speed < 25 || speed > 100)
                        throw new FormatException("Invalid terrain speed percentage.");
                    percentages[profile.Index, j] = (byte)speed;
                }
            }
        }

        private static int ParsePercent(string value)
        {
            if (value.Length != 4 || (value[0] != '0' && value[0] != '1') || value[1] != '.' ||
                value[2] < '0' || value[2] > '9' || value[3] < '0' || value[3] > '9')
                throw new FormatException("Terrain speed requires a factor with two decimal places.");
            return (value[0] - '0') * 100 + (value[2] - '0') * 10 + value[3] - '0';
        }

        private static TerrainProfile ReadProfile(string[] columns)
        {
            if (columns.Length != 4 + LocomotionCount || !Enum.TryParse(columns[0], out GroundKind ground) ||
                ground.ToString() != columns[0])
                throw new FormatException("Invalid terrain table row.");
            if (ground >= GroundKind.Impassable)
            {
                if (columns[1] != "-" || columns[2] != "-" || columns[3] != "-")
                    throw new FormatException("Water and impassable rows omit terrain conditions.");
                return new TerrainProfile(ground);
            }
            if (!Enum.TryParse(columns[1], out Vegetation vegetation) || vegetation.ToString() != columns[1] ||
                (columns[2] != "Soft" && columns[2] != "Hard") || (columns[3] != "Dry" && columns[3] != "Wet"))
                throw new FormatException("Invalid terrain conditions.");
            return new TerrainProfile(ground, vegetation, columns[2] == "Soft", columns[3] == "Wet");
        }

        public byte SpeedPercent(TerrainProfile terrain, Locomotion movement) =>
            percentages[terrain.Index, (int)movement];

        // Integer cost is proportional to travel time, rounded up. Zero denotes blocked.
        public ushort EntryCost(TerrainProfile terrain, Locomotion movement)
        {
            int speed = SpeedPercent(terrain, movement);
            return speed == 0 ? (ushort)0 : (ushort)((10000 + speed - 1) / speed);
        }
    }
}
