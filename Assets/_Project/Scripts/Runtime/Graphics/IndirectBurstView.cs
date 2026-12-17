using UnityEngine;

namespace OCP
{
    public sealed class IndirectBurstView : MonoBehaviour
    {
        const float BurstLifetime = 0.55f;
        const float FlashLifetime = 0.6f;
        const float DebrisLifetime = 3f;
        const float Gravity = 9.81f;

        static readonly (Vector3 offset, Vector3 size)[] Pieces =
        {
            (new Vector3(0f, 0f, 0.29f), new Vector3(0.40f, 0.62f, 0.34f)),
            (new Vector3(0f, 0.05f, -0.26f), new Vector3(0.34f, 0.48f, 0.33f)),
            (new Vector3(-0.32f, -0.08f, 0f), new Vector3(0.34f, 0.22f, 0.40f)),
            (new Vector3(0.32f, -0.08f, 0.04f), new Vector3(0.34f, 0.19f, 0.32f)),
            (new Vector3(0.13f, -0.15f, -0.42f), new Vector3(0.22f, 0.34f, 0.17f))
        };

        struct Fragment
        {
            internal Transform view;
            internal Vector3 origin, velocity, spin;
            internal Quaternion rotation;
            internal bool settled;
        }

        public float radius;
        Fragment[] fragments;
        Transform flash;
        TerrainSnapshots terrain;
        Vector3 flashOrigin, flashVelocity;
        float flashSize, age;

        internal void InitializeAircraftBreakup(AirEvent death, UnitDef def, Material hull, Material fire, TerrainSnapshots map)
        {
            terrain = map;
            var rotation = Quaternion.Euler(-death.pitch * Mathf.Rad2Deg, death.yaw * Mathf.Rad2Deg,
                death.roll * Mathf.Rad2Deg);
            var velocity = new Vector3(death.vx, death.vy, death.vz);
            var direction = velocity.sqrMagnitude > 0.01f ? velocity.normalized : rotation * Vector3.forward;
            var size = new Vector3(def.widthM, def.heightM, def.lengthM);
            flashSize = Mathf.Max(0.5f, size.x, size.z);
            var center = new Vector3(death.x, death.y, death.z) + Vector3.up * (size.y * 0.5f);
            flashOrigin = center + direction * (flashSize * 0.18f);
            flashVelocity = velocity + direction * flashSize;
            flash = Visual(PrimitiveType.Sphere, "Fireball", fire);
            flash.SetPositionAndRotation(flashOrigin, Quaternion.LookRotation(direction));
            flash.localScale = Vector3.one * (flashSize * 0.25f);

            fragments = new Fragment[Pieces.Length];
            var random = new System.Random(death.unitId);
            for (int i = 0; i < fragments.Length; i++)
            {
                var part = Pieces[i];
                var offset = rotation * Vector3.Scale(part.offset, size);
                var piece = Visual(PrimitiveType.Cube, "Aircraft fragment", hull);
                var spin = new Vector3(Spin(random), Spin(random), Spin(random));
                var pose = rotation * Quaternion.Euler(spin * 0.09f);
                piece.SetPositionAndRotation(center + offset, pose);
                piece.localScale = Vector3.Scale(part.size, size);
                fragments[i] = new Fragment
                {
                    view = piece, origin = piece.position, rotation = pose, spin = spin,
                    velocity = velocity + offset * 2f + Vector3.up * flashSize * 0.3f
                };
            }
        }

        static float Spin(System.Random random) => (float)(random.NextDouble() * 540d - 270d);

        Transform Visual(PrimitiveType type, string label, Material material)
        {
            var visual = GameObject.CreatePrimitive(type);
            visual.name = label;
            visual.transform.SetParent(transform, false);
            var collider = visual.GetComponent<Collider>();
            collider.enabled = false;
            Destroy(collider);
            if (material != null)
                visual.GetComponent<Renderer>().sharedMaterial = material;
            return visual.transform;
        }

        void Update()
        {
            age += Time.deltaTime;
            if (fragments != null)
            {
                if (age >= DebrisLifetime)
                    Destroy(gameObject);
                else
                    UpdateAircraftBreakup();
                return;
            }

            var fraction = Mathf.Clamp01(age / BurstLifetime);
            var size = radius * 2f * Mathf.Sqrt(fraction) * (1f - fraction);
            transform.localScale = new Vector3(size, size * 0.65f, size);
            if (age >= BurstLifetime)
                Destroy(gameObject);
        }

        void UpdateAircraftBreakup()
        {
            if (flash != null && flash.gameObject.activeSelf)
            {
                if (age >= FlashLifetime)
                    flash.gameObject.SetActive(false);
                else
                {
                    var progress = age / FlashLifetime;
                    var diameter = flashSize * (0.25f + 6f * progress) * (1f - progress);
                    flash.position = flashOrigin + flashVelocity * age;
                    flash.localScale = new Vector3(diameter, diameter, diameter * (1f + progress));
                }
            }

            for (int i = 0; i < fragments.Length; i++)
            {
                ref var fragment = ref fragments[i];
                if (fragment.settled)
                    continue;
                var position = fragment.origin + fragment.velocity * age;
                position.y -= Gravity * age * age * 0.5f;
                int x = Mathf.FloorToInt(position.x), z = Mathf.FloorToInt(position.z);
                if (terrain != null && x >= 0 && x < terrain.Width && z >= 0 && z < terrain.Height)
                {
                    var ground = terrain.Read(x, z).Elevation + fragment.view.localScale.y * 0.5f;
                    if (position.y <= ground)
                    {
                        position.y = ground;
                        fragment.settled = true;
                    }
                }
                fragment.view.SetPositionAndRotation(position, fragment.rotation * Quaternion.Euler(fragment.spin * age));
            }
        }
    }
}
