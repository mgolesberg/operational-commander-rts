using UnityEngine;

namespace OCP
{
    public sealed class ProjectileInventory
    {
        public int Capacity { get; }
        public int Rounds { get; private set; }

        public ProjectileInventory(int capacity)
        {
            Capacity = Mathf.Max(0, capacity);
            Rounds = Capacity;
        }

        public bool TrySpend()
        {
            if (Rounds == 0)
                return false;
            Rounds--;
            return true;
        }

        public int Refill(int amount)
        {
            var added = Mathf.Clamp(amount, 0, Capacity - Rounds);
            Rounds += added;
            return added;
        }
    }

    public sealed class ProjectileCadence
    {
        float next;
        float last = float.NegativeInfinity;
        float window;

        public bool Ready(float now) => now >= next;

        public void Fired(float now, PropelledWeaponDef weapon)
        {
            if (now - last >= 60f)
                window = now;
            last = now;
            if (weapon.reloadPerTubeS > 0f)
                next = now + weapon.reloadPerTubeS;
            else
            {
                var rapid = weapon.secondsPerShot;
                var sustained = Mathf.Max(rapid, weapon.sustainedSecondsPerShot);
                next = now + (now - window + rapid < 60f ? rapid : sustained);
            }
        }
    }
}
