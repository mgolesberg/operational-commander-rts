namespace OCP
{
    public enum HealthBarMode
    {
        InjuredAndHover,
        Always,
        SelectedAndHover
    }

    public static class HealthBars
    {
        public static bool Visible(
            HealthBarMode mode, bool injured, bool hovered, bool selected)
        {
            return selected || hovered || mode == HealthBarMode.Always
                || (mode == HealthBarMode.InjuredAndHover && injured);
        }

        public static float Fraction(float health, float maximum)
        {
            return maximum > 0f ? System.Math.Max(0f, System.Math.Min(1f, health / maximum)) : 0f;
        }

        public static int ColorIndex(float fraction)
        {
            if (fraction > 0.5f)
                return 2;
            return fraction > 0.25f ? 1 : 0;
        }
    }
}
