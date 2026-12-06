using UnityEngine;

namespace OCP
{
    internal static class TerrainSpeedData
    {
        static TerrainSpeedTable table;

        public static TerrainSpeedTable Load()
        {
            if (table == null)
            {
                var asset = Resources.Load<TextAsset>("TerrainSpeed");
                if (asset == null)
                    throw new System.InvalidOperationException("Missing TerrainSpeed.csv game data.");
                table = new TerrainSpeedTable(asset.text);
            }
            return table;
        }
    }
}
