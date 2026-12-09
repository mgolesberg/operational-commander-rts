using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    public sealed class IndirectBattery
    {
        public sealed class Mount
        {
            public readonly PropelledWeaponDef weapon;
            public readonly ProjectileInventory ammo;
            public readonly ProjectileCadence cadence = new();

            public Mount(PropelledWeaponDef weapon, int capacity)
            {
                this.weapon = weapon;
                ammo = new ProjectileInventory(capacity);
            }
        }

        sealed class Round
        {
            public PropelledWeaponDef weapon;
            public IndirectTrajectory path;
            public float firedAt;
            public int team;
            public int target;
            public GameObject marker;
        }

        readonly ITerrainQueries map;
        readonly IExplosionTerrain coverTerrain;
        readonly UnitTracker tracker;
        readonly OrderBook orders;
        readonly Unit[] units;
        readonly Mount[,] mounts;
        readonly Vector3[] previous;
        readonly Vector3[] velocities;
        readonly int[] candidates;
        readonly List<Round> rounds = new();
        readonly IndirectFireCorrection correction = new();
        readonly Material shellMaterial;
        readonly Material burstMaterial;
        readonly List<GameObject> flashes = new();
        XorShift rng;
        bool havePositions;
        public int LaunchCount { get; private set; }
        public int ImpactCount { get; private set; }

        public IndirectBattery(ITerrainQueries map, UnitTracker tracker, OrderBook orders, Unit[] units, uint seed, IExplosionTerrain coverTerrain = null)
        {
            this.map = map;
            this.coverTerrain = coverTerrain ?? (IExplosionTerrain)map;
            this.tracker = tracker;
            this.orders = orders;
            this.units = units;
            mounts = new Mount[units.Length, OrderBook.MaxSlots];
            previous = new Vector3[units.Length];
            velocities = new Vector3[units.Length];
            candidates = new int[units.Length];
            rng = new XorShift(seed ^ 0xA531F17Bu);
            var shader = Shader.Find("Sprites/Default");
            shellMaterial = new Material(shader) { color = new Color(1f, 0.8f, 0.25f) };
            burstMaterial = new Material(shader) { color = new Color(1f, 0.45f, 0.1f) };
        }

        public void Install(int id, int slot, PropelledWeaponDef weapon, int capacity)
        {
            if (weapon.flight == PropelledFlight.Ballistic)
                mounts[id, slot] = new Mount(weapon, capacity);
        }

        public Mount At(int id, int slot) => mounts[id, slot];

        public bool Forecast(int id, Mount mount, Vector3 point, int target,
            out Vector3 origin, out Vector3 aim, out float cep)
        {
            origin = default;
            aim = point;
            cep = 0f;
            if (!tracker.TryGet(id, out var shooter))
                return false;
            var weapon = mount.weapon;
            origin = new Vector3(shooter.x, orders.BaseY(id) + units[id].def.heightM, shooter.z);
            var visible = target >= 0 && orders.IsAlive(target) && !orders.IsInside(target);
            if (visible && tracker.TryGet(target, out var tracked))
            {
                point = new Vector3(tracked.x, orders.BaseY(target), tracked.z);
                aim = IndirectTrajectory.Lead(origin, point, velocities[target],
                    weapon.maximumRangeM, weapon.highArc);
            }
            var range = IndirectTrajectory.PlanarRange(origin, aim);
            var bonus = correction.Bonus(units[id].side, target, visible, 0.1f, 0.6f);
            cep = IndirectTrajectory.Cep(range, weapon.maximumRangeM, weapon.minimumCepM,
                weapon.maximumCepM, weapon.dispersionExponent, bonus);
            return range <= weapon.maximumRangeM;
        }

        public void Tick(float now, float dt)
        {
            for (var id = 0; id < units.Length; id++)
            {
                if (units[id] == null || !tracker.TryGet(id, out var tracked))
                    continue;
                var position = new Vector3(tracked.x, 0f, tracked.z);
                if (havePositions && dt > 0f)
                    velocities[id] = (position - previous[id]) / dt;
                previous[id] = position;
            }
            havePositions = true;

            var rebuilt = false;
            for (var i = 0; i < rounds.Count;)
            {
                var round = rounds[i];
                var elapsed = now - round.firedAt;
                if (elapsed < round.path.duration)
                {
                    round.marker.transform.position = round.path.Position(elapsed / round.path.duration);
                    i++;
                    continue;
                }
                Object.Destroy(round.marker);
                if (!rebuilt)
                {
                    tracker.Rebuild();
                    rebuilt = true;
                }
                Impact(round);
                rounds.RemoveAt(i);
            }

            for (var id = 0; id < units.Length; id++)
            {
                if (units[id] == null || !orders.IsAlive(id) || orders.IsRiding(id))
                    continue;
                var order = orders.GetOrderState(id);
                var target = order.order == UnitOrder.Chase ? order.targetId : -1;
                if (order.order != UnitOrder.AttackGround && target < 0)
                    continue;
                var point = new Vector3(order.attackX, 0f, order.attackZ);
                for (var slot = 0; slot < OrderBook.MaxSlots; slot++)
                {
                    var mount = At(id, slot);
                    if (mount == null || mount.ammo.Rounds == 0 || !mount.cadence.Ready(now)
                        || !Forecast(id, mount, point, target, out var origin, out var aim, out var cep))
                        continue;
                    var weapon = mount.weapon;
                    var range = IndirectTrajectory.PlanarRange(origin, aim);
                    var impact = IndirectTrajectory.Scatter(origin, aim, cep, weapon.alongToCrossRatio, ref rng);
                    impact.y = Ground(impact) + weapon.burstHeightM;
                    var height = weapon.highArc ? 0.65f * range + 8f : 0.18f * range + 4f;
                    var duration = IndirectTrajectory.Duration(range, weapon.maximumRangeM, weapon.highArc);
                    var path = new IndirectTrajectory(origin, impact, duration, height);
                    var marker = Primitive(shellMaterial, origin, 1.2f);
                    var line = marker.AddComponent<LineRenderer>();
                    line.sharedMaterial = shellMaterial;
                    line.widthMultiplier = 0.25f;
                    line.positionCount = 33;
                    for (var n = 0; n < line.positionCount; n++)
                        line.SetPosition(n, path.Position(n / 32f));

                    mount.ammo.TrySpend();
                    mount.cadence.Fired(now, weapon);
                    rounds.Add(new Round { weapon = weapon, path = path, firedAt = now,
                        team = units[id].side, target = target, marker = marker });
                    LaunchCount++;
                }
            }
        }

        public float Ground(Vector3 point) => map.HeightAt(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.z));

        void Impact(Round round)
        {
            ImpactCount++;
            var burst = round.path.impact;
            if (round.target >= 0)
                correction.Observe(round.team, round.target, orders.IsAlive(round.target));
            if (!map.InBounds(Mathf.FloorToInt(burst.x), Mathf.FloorToInt(burst.z)))
                return;

            var weapon = round.weapon;
            var flash = Primitive(burstMaterial, burst, 1f);
            flashes.RemoveAll(existing => existing == null);
            flashes.Add(flash);
            var animation = flash.AddComponent<IndirectBurstView>();
            animation.radius = Mathf.Max(2f, weapon.lethalRadiusM);
            var radius = Mathf.Max(weapon.craterRadiusM, weapon.casualtyRadiusM);
            // Beyond four casualty radii the prototype skips the diffuse damage tail.
            var count = tracker.Query(burst.x, burst.z, radius * 4f, candidates, candidates.Length);
            for (var i = 0; i < count; i++)
            {
                var id = candidates[i];
                if (!orders.IsAlive(id) || orders.IsInside(id) || !tracker.TryGet(id, out var target))
                    continue;
                var def = units[id].def;
                var point = new Vector3(target.x, orders.BaseY(id), target.z);
                var distance = IndirectTrajectory.PlanarRange(burst, point);
                var exposure = orders.IsExteriorRider(id) || distance <= weapon.craterRadiusM
                    ? new ExplosionExposure { blast = 1f, fragments = 1f }
                    : ExplosionExposure.Sample(coverTerrain, burst.x, burst.y, burst.z, point.x, point.y, point.z,
                        def.heightM, def.widthM, def.lengthM, Mathf.Sin(target.yaw), Mathf.Cos(target.yaw),
                        def.unitClass == "infantry", def.HasAbility("frontal_armor"));
                var damage = weapon.groundBurstProfile == GroundBurstProfile.Legacy
                    ? ExplosiveDamage.ResolveExposedDamage(weapon.lethalRadiusM, weapon.casualtyRadiusM,
                        weapon.casualtyDamage, weapon.maxDamage, burst.y - point.y, weapon.purePressure,
                        weapon.craterRadiusM, distance, exposure.blast, exposure.fragments,
                        def.blastArmor, exposure.frontArmor, ref rng)
                    : ExplosiveDamage.ResolveGroundBurst(weapon.groundBurstProfile, weapon.lethalRadiusM,
                        weapon.casualtyRadiusM, weapon.casualtyDamage, weapon.maxDamage, burst.y - point.y,
                        weapon.craterRadiusM, distance, exposure.blast, exposure.fragments,
                        def.blastArmor, def.directArmor, exposure.frontArmor, ref rng);
                orders.ApplyExplosionDamage(id, damage, round.firedAt + round.path.duration);
            }
        }

        static GameObject Primitive(Material material, Vector3 position, float size)
        {
            var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.Destroy(marker.GetComponent<Collider>());
            marker.GetComponent<Renderer>().sharedMaterial = material;
            marker.transform.SetPositionAndRotation(position, Quaternion.identity);
            marker.transform.localScale = Vector3.one * size;
            return marker;
        }

        public void Dispose()
        {
            foreach (var round in rounds)
                Object.Destroy(round.marker);
            foreach (var flash in flashes)
                if (flash != null)
                    Object.Destroy(flash);
            Object.Destroy(shellMaterial);
            Object.Destroy(burstMaterial);
        }
    }
}
