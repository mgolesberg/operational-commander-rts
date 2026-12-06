using UnityEngine;

namespace OCP
{
    public sealed class IndirectBurstView : MonoBehaviour
    {
        public float radius;
        float age;

        void Update()
        {
            age += Time.deltaTime;
            const float lifetime = 0.55f;
            var fraction = Mathf.Clamp01(age / lifetime);
            var size = radius * 2f * Mathf.Sqrt(fraction) * (1f - fraction);
            transform.localScale = new Vector3(size, size * 0.65f, size);
            if (age >= lifetime)
                Destroy(gameObject);
        }
    }
}
