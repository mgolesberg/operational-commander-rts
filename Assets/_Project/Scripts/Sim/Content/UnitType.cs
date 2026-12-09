using System;

namespace Sim.Content
{
    public readonly struct UnitType : IEquatable<UnitType>
    {
        public readonly ushort WidthCm, LengthCm, HeightCm, MovementProfile;
        public readonly uint Health;
        public readonly bool Grounded;

        public UnitType(ushort widthCm, ushort lengthCm, ushort heightCm, uint health,
            ushort movementProfile = 0, bool grounded = false)
        {
            if (widthCm == 0 || lengthCm == 0 || heightCm == 0 || health == 0)
                throw new ArgumentException("Unit dimensions and health must be positive.");
            WidthCm = widthCm;
            LengthCm = lengthCm;
            HeightCm = heightCm;
            Health = health;
            MovementProfile = movementProfile;
            Grounded = grounded;
        }

        public bool Equals(UnitType other) => WidthCm == other.WidthCm && LengthCm == other.LengthCm &&
            HeightCm == other.HeightCm && MovementProfile == other.MovementProfile && Health == other.Health && Grounded == other.Grounded;
        public override bool Equals(object obj) => obj is UnitType other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(WidthCm, LengthCm, HeightCm, MovementProfile, Health, Grounded);
    }
}
