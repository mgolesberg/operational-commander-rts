using UnityEngine;

namespace OCP
{
    [RequireComponent(typeof(RtsCamera))]
    public sealed class AuthoredMapPreview : MonoBehaviour
    {
        public TextAsset mapFile;
        public Material[] materials;
        GameObject ground;

        void Awake()
        {
            var map = AuthoredMap.Parse(mapFile.text);
            var world = LargeMapPresets.BuildAuthored(map, 1234, 1, out var paint);
            var terrain = new TerrainSnapshots(world, paint.Width, paint.Height, paint);
            var cameraRig = GetComponent<RtsCamera>();
            cameraRig.Terrain = terrain;
            cameraRig.minX = cameraRig.minZ = 0;
            cameraRig.maxX = paint.Width;
            cameraRig.maxZ = paint.Height;
            var center = terrain.Read(paint.Width / 2, paint.Height / 2);
            cameraRig.focus = new Vector3(paint.Width * 0.5f, center.Elevation, paint.Height * 0.5f);
            cameraRig.distance = Mathf.Max(10, paint.Width, paint.Height);
            cameraRig.maxDistance = cameraRig.distance * 3;
            ground = new GameObject(mapFile.name);
            const int quads = 50;
            int stride = map.Preset == "Crucible" ? 20 : map.Preset == "Gettysburg" ? 40 : 1;
            int chunkSize = quads * stride;
            for (int z = 0; z * chunkSize < paint.Height; z++)
            for (int x = 0; x * chunkSize < paint.Width; x++)
            {
                var chunk = new GameObject($"Chunk_{x}_{z}");
                chunk.transform.SetParent(ground.transform, false);
                chunk.AddComponent<MeshFilter>().sharedMesh = MapView.BuildChunkDecimated(terrain, x, z, quads, stride);
                chunk.AddComponent<MeshRenderer>().sharedMaterials = materials;
            }
        }

        void OnDestroy()
        {
            if (ground == null) return;
            foreach (var chunk in ground.GetComponentsInChildren<MeshFilter>())
                Destroy(chunk.sharedMesh);
            Destroy(ground);
        }
    }
}
