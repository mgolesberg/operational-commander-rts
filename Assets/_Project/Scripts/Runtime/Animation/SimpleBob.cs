using UnityEngine;

namespace OCP
{
    // Placeholder idle motion for blockout rigs: a gentle vertical bob so
    // static boxes and cylinders read as alive. Replaced by real animation.
    public sealed class SimpleBob : MonoBehaviour
    {
        public float amplitude = 0.05f;
        public float speed = 3f;

        float baseY;

        void Start()
        {
            baseY = transform.position.y;
        }

        void Update()
        {
            var p = transform.position;
            p.y = baseY + Mathf.Sin(Time.time * speed) * amplitude;
            transform.position = p;
        }
    }
}
