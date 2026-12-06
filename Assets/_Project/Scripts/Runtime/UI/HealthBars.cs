namespace OCP
{
    // Health bar visibility truth table. Pure C# so the modes are
    // verifiable outside Unity; Unit.cs evaluates this every frame.
    public static class HealthBars
    {
        public static bool Visible(
            HealthBarMode mode, bool injured, bool hovered, bool selected)
        {
            switch (mode)
            {
                case HealthBarMode.Always:
                    return true;
                case HealthBarMode.SelectedAndHover:
                    return selected || hovered;
                default: // InjuredAndHover
                    return injured || hovered;
            }
        }
    }
}
