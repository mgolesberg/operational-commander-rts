using UnityEngine;

namespace OCP
{
    public sealed class DirtPlumeView : MonoBehaviour
    {
        struct Puff
        {
            public Vector3 velocity;
            public float lifetime, size;
            public Color color;
        }

        Mesh mesh;
        Puff[] puffs;
        Vector3[] vertices;
        Color[] colors;
        Camera cameraView;
        float age;

        internal void Initialize(float radius, ulong impactId)
        {
            var random = new System.Random(unchecked((int)impactId));
            int count = Mathf.Clamp(14 + Mathf.RoundToInt(radius * 2), 18, 48);
            puffs = new Puff[count];
            vertices = new Vector3[4 * count];
            colors = new Color[4 * count];
            var uvs = new Vector2[vertices.Length];
            var indices = new int[12 * count];
            for (int i = 0; i < count; i++)
            {
                float angle = (float)random.NextDouble() * Mathf.PI * 2f;
                float spread = Mathf.Lerp(.2f, 2.5f + radius * .22f, (float)random.NextDouble());
                puffs[i] = new Puff
                {
                    velocity = new Vector3(Mathf.Cos(angle) * spread,
                        Mathf.Lerp(2.5f + radius * .35f, 5f + radius * .75f, (float)random.NextDouble()),
                        Mathf.Sin(angle) * spread),
                    lifetime = Mathf.Lerp(.7f, 1.65f, (float)random.NextDouble()),
                    size = Mathf.Lerp(.4f, 1.1f + radius * .2f, (float)random.NextDouble()),
                    color = Color.Lerp(new Color(.31f, .22f, .14f, .85f), new Color(.65f, .49f, .30f, .75f),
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
            mesh = new Mesh { name = "Dirt plume billboards" };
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
            if (age >= 1.65f)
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
                float fraction = Mathf.Clamp01(age / puff.lifetime);
                float size = puff.size * Mathf.Lerp(.45f, 1.7f, fraction);
                var center = puff.velocity * age;
                center.y = Mathf.Max(0f, center.y - 2.35f * age * age);
                var a = right * size;
                var b = up * size;
                var color = puff.color;
                color.a *= 1f - fraction * fraction;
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
