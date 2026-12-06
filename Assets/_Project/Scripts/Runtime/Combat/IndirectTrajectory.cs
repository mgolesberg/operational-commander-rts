using UnityEngine;

namespace OCP
{
    // Stylized in-game flight. Impact and timing are fixed at launch.
    public readonly struct IndirectTrajectory
    {
        public readonly Vector3 launch;
        public readonly Vector3 impact;
        public readonly float duration;
        public readonly float height;

        public IndirectTrajectory(Vector3 launch, Vector3 impact, float duration, float height)
        {
            this.launch = launch;
            this.impact = impact;
            this.duration = duration;
            this.height = height;
        }

        public Vector3 Position(float fraction)
        {
            var t = Mathf.Clamp01(fraction);
            var position = Vector3.Lerp(launch, impact, t);
            position.y += 4f * height * t * (1f - t);
            return position;
        }

        public static float Duration(float range, float maximumRange, bool highArc)
        {
            var nominalRange = maximumRange > 0f ? maximumRange : 500f;
            var normalized = Mathf.Clamp01(range / nominalRange);
            return (1f + 5f * Mathf.Sqrt(normalized)) * (highArc ? 1.5f : 1f);
        }

        public static Vector3 Lead(Vector3 origin, Vector3 target, Vector3 velocity,
            float maximumRange, bool highArc)
        {
            velocity.y = 0f;
            var aim = target;
            for (var i = 0; i < 4; i++)
            {
                var time = Duration(PlanarRange(origin, aim), maximumRange, highArc);
                aim = target + velocity * time;
            }
            return aim;
        }

        public static float Cep(float range, float maximumRange, float minimumCep,
            float maximumCep, float exponent, float correction)
        {
            var fraction = maximumRange > 0f ? Mathf.Clamp01(range / maximumRange) : 0f;
            var floor = Mathf.Max(0f, minimumCep);
            var uncorrected = Mathf.Lerp(floor, Mathf.Max(floor, maximumCep),
                Mathf.Pow(fraction, Mathf.Max(0.01f, exponent)));
            return Mathf.Max(floor, uncorrected * (1f - Mathf.Clamp01(correction)));
        }

        public static float ProbabilityRadius(float cep, float probability)
        {
            return cep * Mathf.Sqrt(Mathf.Log(Mathf.Max(1e-7f, 1f - probability)) / Mathf.Log(0.5f));
        }

        public static Vector3 Scatter(Vector3 origin, Vector3 aim, float cep,
            float ovalRatio, ref XorShift rng)
        {
            var axis = aim - origin;
            axis.y = 0f;
            axis = axis.sqrMagnitude > 0f ? axis.normalized : Vector3.forward;
            var cross = new Vector3(axis.z, 0f, -axis.x);
            var aspect = Mathf.Sqrt(Mathf.Max(1f, ovalRatio));
            var angle = 2f * Mathf.PI * rng.NextUnit();
            // Box-Muller radius normalized so half the samples lie inside the CEP ellipse.
            var radius = ProbabilityRadius(cep, rng.NextUnit());
            return aim + axis * (radius * Mathf.Cos(angle) * aspect)
                + cross * (radius * Mathf.Sin(angle) / aspect);
        }

        public static float PlanarRange(Vector3 a, Vector3 b)
        {
            var x = b.x - a.x;
            var z = b.z - a.z;
            return Mathf.Sqrt(x * x + z * z);
        }
    }
}
