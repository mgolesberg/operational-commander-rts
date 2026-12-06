using System;

// Minimal System.MathF for harness compiles (Unity provides the real one).
// Kept in sync with what DirectFire/DirectAim/Flanking use: extend if they
// adopt new members.
namespace System
{
    public static class MathF
    {
        public const float PI = 3.14159265f;
        public static float Sqrt(float v) { return (float)Math.Sqrt(v); }
        public static float Abs(float v) { return Math.Abs(v); }
        public static float Sin(float v) { return (float)Math.Sin(v); }
        public static float Cos(float v) { return (float)Math.Cos(v); }
        public static float Log(float v) { return (float)Math.Log(v); }
        public static float Exp(float v) { return (float)Math.Exp(v); }
        public static float Atan2(float y, float x) { return (float)Math.Atan2(y, x); }
    }
}
