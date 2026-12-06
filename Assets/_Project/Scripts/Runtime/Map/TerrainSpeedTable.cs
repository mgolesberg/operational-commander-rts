using System;

namespace OCP
{
    public sealed class TerrainSpeedTable
    {
        const int ClassCount = 5;
        readonly float[,] factors = new float[MapData.SpeedProfileCount, ClassCount];

        public TerrainSpeedTable(string csv)
        {
            var rows = csv.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (rows.Length != MapData.SpeedProfileCount + 1
                || rows[0] != "Ground,Vegetation,Soil,Moisture,Leg,Track,Wheeled,Walker,Hover")
                throw new FormatException("Invalid terrain speed table header or row count.");

            var seen = new bool[MapData.SpeedProfileCount];
            for (var row = 1; row < rows.Length; row++)
            {
                var columns = rows[row].Split(',');
                var profile = ReadProfile(columns);
                if (seen[profile])
                    throw new FormatException("Duplicate terrain speed profile: " + rows[row]);
                seen[profile] = true;
                for (var column = 0; column < ClassCount; column++)
                {
                    float factor;
                    if (!float.TryParse(columns[4 + column], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out factor)
                        || !(factor >= 0f && factor <= 1f)
                        || (profile == MapData.ImpassableProfile || profile == MapData.DeepWaterProfile
                            ? factor != 0f : factor < 0.25f))
                        throw new FormatException("Invalid terrain speed multiplier: " + rows[row]);
                    factors[profile, column] = factor;
                }
            }
        }

        static int ReadProfile(string[] columns)
        {
            TerrainType ground;
            if (columns.Length != 4 + ClassCount || !Enum.TryParse(columns[0], out ground))
                throw new FormatException("Invalid terrain speed profile.");

            if (ground == TerrainType.Impassable || ground == TerrainType.Water1m
                || ground == TerrainType.WaterDeep)
            {
                if (columns[1] != "-" || columns[2] != "-" || columns[3] != "-")
                    throw new FormatException("Water and impassable cells omit conditions.");
                return MapData.SpeedProfileIndex(ground, VegLevel.None, false, false);
            }

            VegLevel vegetation;
            switch (columns[1])
            {
                case "Clear": vegetation = VegLevel.None; break;
                case "VegLight": vegetation = VegLevel.Light; break;
                case "VegThick": vegetation = VegLevel.Thick; break;
                default: throw new FormatException("Unknown terrain vegetation.");
            }
            if ((columns[2] != "Hard" && columns[2] != "Soft")
                || (columns[3] != "Dry" && columns[3] != "Wet")
                || (ground == TerrainType.Road && vegetation != VegLevel.None))
                throw new FormatException("Invalid terrain conditions.");
            return MapData.SpeedProfileIndex(ground, vegetation, columns[2] == "Soft", columns[3] == "Wet");
        }

        public float Multiplier(int profile, LocomotionClass locomotion)
        {
            if (profile == MapData.ImpassableProfile || profile == MapData.DeepWaterProfile)
                return 0f;
            var column = (int)locomotion - 1;
            return column >= 0 && column < ClassCount ? factors[profile, column] : 1f;
        }
    }
}
