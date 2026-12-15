using System;

namespace OCP
{
    // Ballistic FLIGHT equation. Deliberately separate from
    // ExplosionEquations.cs: this file only moves a projectile to an impact
    // point. Point mass, gravity + quadratic drag, semi-implicit Euler at a
    // fixed step. Pure C#, deterministic, headless-capable. C# 5 only
    // (harness compiler). Guided seekers arrive later; they steer the
    // velocity this file integrates, they do not touch the damage equation.
    public static class Ballistics
    {
        public const float Gravity = 9.81f;

        public static void Step(float px, float py, float pz,
            float vx, float vy, float vz, float drag, float dt,
            out float nx, out float ny, out float nz,
            out float nvx, out float nvy, out float nvz)
        {
            var speed = MathF.Sqrt(vx * vx + vy * vy + vz * vz);
            nvx = vx - drag * speed * vx * dt;
            nvy = vy - (Gravity + drag * speed * vy) * dt;
            nvz = vz - drag * speed * vz * dt;
            nx = px + nvx * dt;
            ny = py + nvy * dt;
            nz = pz + nvz * dt;
        }

        // Simulates until y drops to groundY. Returns flight time; impact
        // point in ix/iz (linear interpolation of the crossing step).
        public static float TimeToImpact(float ox, float oy, float oz,
            float vx, float vy, float vz, float drag, float groundY,
            out float ix, out float iz)
        {
            const float dt = 0.02f;
            var px = ox;
            var py = oy;
            var pz = oz;
            var t = 0f;
            ix = ox;
            iz = oz;
            for (var i = 0; i < 20000; i++)
            {
                float nx, ny, nz, nvx, nvy, nvz;
                Step(px, py, pz, vx, vy, vz, drag, dt,
                    out nx, out ny, out nz, out nvx, out nvy, out nvz);
                t += dt;
                if (ny <= groundY && py > groundY)
                {
                    var denom = py - ny;
                    var f = denom > 1e-9f ? (py - groundY) / denom : 0f;
                    ix = px + (nx - px) * f;
                    iz = pz + (nz - pz) * f;
                    return t;
                }
                px = nx;
                py = ny;
                pz = nz;
                vx = nvx;
                vy = nvy;
                vz = nvz;
            }
            ix = px;
            iz = pz;
            return t;
        }

        // Picks a launch velocity of the given speed that lands nearest the
        // target: find the first elevation bracket that reaches the range.
        // Negative angles allow close shots from an elevated launch point.
        public static void SolveLaunch(float ox, float oy, float oz,
            float tx, float tz, float groundY, float speed, float drag,
            out float vx, out float vy, out float vz)
        {
            var dx = tx - ox;
            var dz = tz - oz;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            var azx = 1f;
            var azz = 0f;
            if (dist > 1e-6f)
            {
                azx = dx / dist;
                azz = dz / dist;
            }
            vx = 0f;
            vy = 0f;
            vz = 0f;
            var best = float.MaxValue;
            var previousRange = 0f;
            for (var deg = -89f; deg <= 89f; deg += 2f)
            {
                var el = deg * MathF.PI / 180f;
                var cx = speed * MathF.Cos(el);
                var cy = speed * MathF.Sin(el);
                var wx = cx * azx;
                var wz = cx * azz;
                float ix, iz;
                TimeToImpact(ox, oy, oz, wx, cy, wz, drag, groundY, out ix, out iz);
                var along = (ix - ox) * azx + (iz - oz) * azz;
                if (deg > -89f && previousRange < dist && along >= dist)
                {
                    var low = deg - 2f;
                    var high = deg;
                    for (var i = 0; i < 14; i++)
                    {
                        el = (low + high) * 0.5f * MathF.PI / 180f;
                        cx = speed * MathF.Cos(el);
                        vy = speed * MathF.Sin(el);
                        vx = cx * azx;
                        vz = cx * azz;
                        TimeToImpact(ox, oy, oz, vx, vy, vz, drag, groundY, out ix, out iz);
                        along = (ix - ox) * azx + (iz - oz) * azz;
                        if (along < dist)
                            low = (low + high) * 0.5f;
                        else
                            high = (low + high) * 0.5f;
                    }
                    return;
                }
                previousRange = along;
                var ex = ix - tx;
                var ez = iz - tz;
                var miss = ex * ex + ez * ez;
                if (miss < best)
                {
                    best = miss;
                    vx = wx;
                    vy = cy;
                    vz = wz;
                }
            }
        }
    }
}
