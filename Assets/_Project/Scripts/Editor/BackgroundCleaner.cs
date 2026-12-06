using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace OCP.Editor
{
    // Removes the dirt backdrop from the Marine stand-in: flood fills from
    // the image borders through dirt-colored pixels and clears their alpha.
    // Connectivity-gated, so dark pixels INSIDE the marine survive. Writes
    // Marine_sc2_clean.png next to the original; the original is untouched.
    public static class BackgroundCleaner
    {
        const string SourceAssetName = "Marine_sc2";
        const string CleanFileName = "Marine_sc2_clean.png";

        // Normalized-RGB distance to the corner palette that counts as dirt.
        const float DirtThreshold = 0.15f;

        [MenuItem("OCP/Clean Marine Background")]
        public static void CleanMarineBackground()
        {
            var sourcePath = FindAssetPath(SourceAssetName);
            if (sourcePath == null)
            {
                Debug.LogWarning("OCP: texture not found: " + SourceAssetName);
                return;
            }
            var absoluteSource = Path.Combine(
                Application.dataPath, sourcePath.Substring("Assets".Length + 1));
            var texture = new Texture2D(2, 2);
            texture.LoadImage(File.ReadAllBytes(absoluteSource));
            KeyBorderBackground(texture, DirtThreshold);
            var png = texture.EncodeToPNG();
            var absoluteDest = Path.Combine(Path.GetDirectoryName(absoluteSource), CleanFileName);
            File.WriteAllBytes(absoluteDest, png);
            AssetDatabase.Refresh();
            Debug.Log("OCP: wrote " + CleanFileName
                + " (" + texture.width + "x" + texture.height + ")");
        }

        static string FindAssetPath(string assetName)
        {
            var guids = AssetDatabase.FindAssets(assetName);
            foreach (var guid in guids)
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".png"))
                    return path;
            }
            return null;
        }

        static void KeyBorderBackground(Texture2D texture, float threshold)
        {
            var w = texture.width;
            var h = texture.height;
            var pixels = texture.GetPixels32();
            var palette = new[]
            {
                pixels[0], pixels[w - 1],
                pixels[(h - 1) * w], pixels[h * w - 1],
            };
            var visited = new bool[w * h];
            var keyed = new bool[w * h];
            var stack = new Stack<int>();
            for (var x = 0; x < w; x++)
            {
                stack.Push(x);
                stack.Push((h - 1) * w + x);
            }
            for (var y = 0; y < h; y++)
            {
                stack.Push(y * w);
                stack.Push(y * w + w - 1);
            }
            while (stack.Count > 0)
            {
                var i = stack.Pop();
                if (visited[i])
                    continue;
                visited[i] = true;
                if (!IsDirt(pixels[i], palette, threshold))
                    continue;
                keyed[i] = true;
                var x = i % w;
                var y = i / w;
                if (x > 0) stack.Push(i - 1);
                if (x < w - 1) stack.Push(i + 1);
                if (y > 0) stack.Push(i - w);
                if (y < h - 1) stack.Push(i + w);
            }
            for (var i = 0; i < pixels.Length; i++)
            {
                if (keyed[i])
                    pixels[i].a = 0;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
        }

        static bool IsDirt(Color32 pixel, Color32[] palette, float threshold)
        {
            foreach (var sample in palette)
            {
                var dr = (pixel.r - sample.r) / 255f;
                var dg = (pixel.g - sample.g) / 255f;
                var db = (pixel.b - sample.b) / 255f;
                var distance = Mathf.Sqrt(dr * dr + dg * dg + db * db) / 1.732f;
                if (distance <= threshold)
                    return true;
            }
            return false;
        }
    }
}
