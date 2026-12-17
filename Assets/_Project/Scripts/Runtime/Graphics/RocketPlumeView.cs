using UnityEngine;

namespace OCP
{
    // Rocket-assist exhaust for takeoff_assist units. Lives in world space:
    // all puffs are emitted at the nozzle on the TakeoffAssist tick with a
    // staggered fuse, then drift and fade for the 2 s boost window before
    // the object destroys itself.
    public sealed class RocketPlumeView : MonoBehaviour
    {
        struct Puff
        {
            public Vector3 origin;
            public Vector3 velocity;
            public float delay;
            public float lifetime;
            public float size;
            public Color color;
        }

        Mesh mesh;
        Puff[] puffs;
        Vector3[] vertices;
        Color[] colors;
        Camera cameraView;
        float age, launchGroundY;

        internal void Initialize(Vector3 nozzle, Vector3 backward, uint seed, float rocketM, float groundY)
        {
            launchGroundY = groundY;
            nozzle.y = Mathf.Max(nozzle.y, launchGroundY + 0.15f);
            var random = new System.Random(unchecked((int)seed * 397 ^ 0x51f15e));
            int count = 40;
            puffs = new Puff[count];
            vertices = new Vector3[4 * count];
            colors = new Color[4 * count];
            var uvs = new Vector2[vertices.Length];
            var indices = new int[12 * count];
            float speed = 14f + rocketM * 6f;
            for (int i = 0; i < count; i++)
            {
                float fuse = (float)random.NextDouble() * 0.6f;
                float spread = (float)random.NextDouble();
                float cone = Mathf.Lerp(0.5f, 2.6f, spread);
                float side = ((float)random.NextDouble() - 0.5f) * 2f * cone;
                float up = ((float)random.NextDouble() - 0.5f) * 2f * cone;
                var sideways = new Vector3(-backward.z, 0f, backward.x);
                puffs[i] = new Puff
                {
                    origin = nozzle,
                    velocity = backward * speed * Mathf.Lerp(0.6f, 1.2f, (float)random.NextDouble())
                        + sideways * side + Vector3.up * (up + 1.5f),
                    delay = fuse,
                    lifetime = fuse + Mathf.Lerp(0.7f, 2.0f, (float)random.NextDouble()),
                    size = Mathf.Lerp(0.35f, 0.6f + rocketM * 0.25f, (float)random.NextDouble()),
                    color = Color.Lerp(new Color(1f, 0.55f, 0.12f, 0.9f), new Color(0.45f, 0.45f, 0.48f, 0.55f),
                        (float)random.NextDouble())
                };
                int v = i * 4, t = i * 12;
                uvs[v] = Vector2.zero;
                uvs[v + 1] = Vector2.right;
                uvs[v + 2] = Vector2.one;
                uvs[v + 3] = Vector2.up;
                indices[t] = v;
                indices[t + 1] = v + 2;
                indices[t + 2] = v + 1;
                indices[t + 3] = v;
                indices[t + 4] = v + 3;
                indices[t + 5] = v + 2;
                indices[t + 6] = v;
                indices[t + 7] = v + 1;
                indices[t + 8] = v + 2;
                indices[t + 9] = v;
                indices[t + 10] = v + 2;
                indices[t + 11] = v + 3;
            }
            mesh = new Mesh { name = "Rocket assist plume billboards" };
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = indices;
            GetComponent<MeshFilter>().sharedMesh = mesh;
            cameraView = Camera.main;
            DrawPuffs();
        }

        void LateUpdate()
        {
            age += Time.deltaTime;
            if (age >= 2.05f)
            {
                Destroy(gameObject);
                return;
            }
            if (mesh != null) DrawPuffs();
        }

        void DrawPuffs()
        {
            Vector3 right = cameraView != null ? cameraView.transform.right : Vector3.right;
            Vector3 up = cameraView != null ? cameraView.transform.up : Vector3.up;
            for (int i = 0; i < puffs.Length; i++)
            {
                var puff = puffs[i];
                float local = age - puff.delay;
                float fraction = Mathf.Clamp01(local / Mathf.Max(0.01f, puff.lifetime - puff.delay));
                float size = puff.size * Mathf.Lerp(0.5f, 2.2f, fraction);
                var center = local <= 0f ? puff.origin : puff.origin + puff.velocity * local;
                if (local > 0f)
                    center.y = Mathf.Max(launchGroundY + 0.15f, center.y + 1.2f * local);
                var a = right * size;
                var b = up * size;
                var color = puff.color;
                color.a *= local <= 0f ? 0f : 1f - fraction * fraction;
                int v = i * 4;
                vertices[v] = center - a - b;
                vertices[v + 1] = center + a - b;
                vertices[v + 2] = center + a + b;
                vertices[v + 3] = center - a + b;
                colors[v] = colors[v + 1] = colors[v + 2] = colors[v + 3] = color;
            }
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.RecalculateBounds();
        }

        void OnDestroy()
        {
            if (mesh != null) Destroy(mesh);
        }
    }
}
