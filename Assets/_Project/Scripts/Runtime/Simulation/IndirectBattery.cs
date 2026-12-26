using System;
using System.Collections.Generic;
using Sim.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OCP
{
    // Presentation and authored-definition adapter for Simulation's indirect weapons.
    public sealed class IndirectBattery
    {
        public sealed class Mount
        {
            public readonly PropelledWeaponDef weapon;
            public int Capacity => simulation.IndirectAmmoCapacity(id, Slot);
            public int Rounds => simulation.IndirectAmmo(id, Slot);
            internal int Slot { get; }
            private readonly Simulation simulation;
            private readonly int id;

            internal Mount(Simulation simulation, int id, int slot, PropelledWeaponDef weapon)
            {
                this.simulation = simulation;
                this.id = id;
                this.weapon = weapon;
                Slot = slot;
            }
        }

        readonly TerrainSnapshots map;
        readonly Simulation simulation;
        readonly Mount[,] mounts;
        readonly Dictionary<ulong, (GameObject Marker, IndirectTrajectory Path, float FiredAt)> markers = new();
        readonly Material shellMaterial;
        readonly Material burstMaterial;
        Material dustMaterial;
        Texture2D dustTexture;
        readonly List<GameObject> flashes = new();

        public int LaunchCount => simulation.IndirectLaunchCount;
        public int ImpactCount => simulation.IndirectImpactCount;

        public IndirectBattery(TerrainSnapshots map, Simulation simulation)
        {
            this.map = map;
            this.simulation = simulation;
            mounts = new Mount[simulation.Capacity, Simulation.GameplayUnits.MaxSlots];
            var shader = Shader.Find("Sprites/Default");
            shellMaterial = new Material(shader) { color = new Color(1f, 0.8f, 0.25f) };
            burstMaterial = new Material(shader) { color = new Color(1f, 0.45f, 0.1f) };
        }

        internal static IndirectWeaponSettings SettingsFor(PropelledWeaponDef weapon) =>
            new IndirectWeaponSettings
            {
                RangeMm = Millimeters(weapon.maximumRangeM),
                LaunchSpeedMmPerSecond = Millimeters(weapon.launchSpeedMS),
                ExplosiveYieldGrams = (long)Math.Round(weapon.tntEquivalentKg * 1000d),
                MinCepMm = Millimeters(weapon.minimumCepM),
                MaxCepMm = Millimeters(weapon.maximumCepM),
                ExponentQ30 = Q30(weapon.dispersionExponent),
                AspectQ30 = Q30(weapon.alongToCrossRatio),
                RapidMs = Millimeters(weapon.secondsPerShot),
                SustainedMs = Millimeters(weapon.sustainedSecondsPerShot),
                BurstMs = Millimeters(weapon.burstSecondsPerShot),
                BurstRoundLimit = weapon.burstRoundLimit,
                ReloadMs = Millimeters(weapon.reloadPerTubeS),
                BurstHeightMm = Millimeters(weapon.burstHeightM),
                LethalUm = Micrometers(weapon.lethalRadiusM),
                CasualtyUm = Micrometers(weapon.casualtyRadiusM),
                BlastMhp = checked(weapon.maxBlastDamage * 1000),
                FragMhp = checked(weapon.maxFragDamage * 1000),
                HighArc = weapon.highArc,
                CanTargetAir = weapon.canTargetAir
            };

        public void Install(int id, int slot, PropelledWeaponDef weapon, int capacity)
        {
            if (weapon.flight != PropelledFlight.Ballistic)
                return;
            var settings = SettingsFor(weapon);
            try
            {
                var eq = simulation.InstallIndirectWeapon(id, slot, settings, capacity);
                if (eq.Warnings != ExplosionWarnings.None)
                    Debug.LogWarning($"{weapon.name} explosive calibration {eq.Warnings}. " +
                        $"Lethal {eq.LethalOutcomeQ30 / (double)SimFixed.OneQ30:P2}, " +
                        $"casualty {eq.CasualtyOutcomeQ30 / (double)SimFixed.OneQ30:P2}.", weapon);
                if (settings.FragMhp == 0 && settings.BlastMhp > 0)
                    Debug.Log($"{weapon.name} uses blast only.", weapon);
            }
            catch (ArgumentException error)
            {
                throw new ArgumentException($"{weapon.name} invalid indirect settings. {error.Message}", error);
            }
            mounts[id, slot] = new Mount(simulation, id, slot, weapon);
        }

        public Mount At(int id, int slot) => mounts[id, slot];

        internal void ClearMounts(int id)
        {
            for (int slot = 0; slot < Simulation.GameplayUnits.MaxSlots; slot++)
                mounts[id, slot] = null;
        }

        internal bool RetainedAim(int id, Mount mount, out Vector3 origin, out Vector3 aim)
        {
            bool valid = simulation.TryReadIndirectAim(id, mount.Slot, out var forecast);
            origin = ToWorld(forecast.Origin, forecast.OriginHeightMm);
            aim = ToWorld(forecast.Aim, forecast.AimHeightMm);
            return valid;
        }

        public bool Forecast(int id, Mount mount, Vector3 point, int target,
            out Vector3 origin, out Vector3 aim, out float cep)
        {
            bool ready = simulation.TryForecastIndirectFire(id, mount.Slot,
                new IndirectPointMm(Millimeters(point.x), Millimeters(point.z)), Millimeters(point.y),
                target, out var forecast);
            origin = ToWorld(forecast.Origin, forecast.OriginHeightMm);
            aim = ToWorld(forecast.Aim, forecast.AimHeightMm);
            cep = forecast.CepMm / 1000f;
            return ready;
        }

        public void Tick(float now)
        {
            foreach (var impact in simulation.IndirectImpacts)
            {
                if (markers.TryGetValue(impact.Id, out var marker))
                {
                    Object.Destroy(marker.Marker);
                    markers.Remove(impact.Id);
                }
                // Dudded rounds are deleted without effect: the shell lands
                // but there is no detonation flash or plume.
                if (impact.IsDud)
                    continue;
                var position = ToWorld(impact.Impact, impact.ImpactHeightMm);
                if (!map.InBounds(Mathf.FloorToInt(position.x), Mathf.FloorToInt(position.z)))
                    continue;
                var flash = Primitive(burstMaterial, position, 1f);
                flashes.RemoveAll(existing => existing == null);
                flashes.Add(flash);
                float radius = impact.EffectRadiusM;
                flash.AddComponent<IndirectBurstView>().radius = radius;
                if (impact.IsGroundBurst)
                    SpawnDirtPlume(position, radius, impact.Id);
            }

            foreach (var launch in simulation.IndirectLaunches)
            {
                var origin = ToWorld(launch.Origin, launch.OriginHeightMm);
                var path = new IndirectTrajectory(origin, ToWorld(launch.Impact, launch.ImpactHeightMm),
                    launch.DurationMs / 1000f, launch.ArcHeightMm / 1000f);
                var marker = Primitive(shellMaterial, origin, 1.2f);
                var line = marker.AddComponent<LineRenderer>();
                line.sharedMaterial = shellMaterial;
                line.widthMultiplier = 0.25f;
                line.positionCount = 33;
                for (int n = 0; n < line.positionCount; n++)
                    line.SetPosition(n, path.Position(n / 32f));
                markers.Add(launch.Id, (marker, path, launch.FiredAtMs / 1000f));
            }

            foreach (var flight in markers.Values)
                flight.Marker.transform.position = flight.Path.Position((now - flight.FiredAt) / flight.Path.duration);
        }

        void SpawnDirtPlume(Vector3 position, float radius, ulong impactId)
        {
            if (dustMaterial == null)
            {
                const int size = 32;
                dustTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var offset = new Vector2((x + .5f) / size - .5f, (y + .5f) / size - .5f);
                    float alpha = Mathf.Clamp01(1f - 2f * offset.magnitude);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * alpha * alpha));
                }
                dustTexture.SetPixels32(pixels);
                dustTexture.Apply(false, true);
                dustMaterial = new Material(burstMaterial.shader) { mainTexture = dustTexture };
            }

            var plume = new GameObject("Ground burst dirt plume");
            plume.transform.position = position + Vector3.up * .15f;
            plume.AddComponent<MeshFilter>();
            plume.AddComponent<MeshRenderer>().sharedMaterial = dustMaterial;
            plume.AddComponent<DirtPlumeView>().Initialize(radius, impactId);
            flashes.Add(plume);
        }

        public float Ground(Vector3 point) => map.Read(Mathf.FloorToInt(point.x), Mathf.FloorToInt(point.z)).Elevation;

        static long Millimeters(float meters) => (long)Math.Round(meters * 1000d);
        static long Micrometers(float meters) => (long)Math.Round(meters * 1000000d);
        static long Q30(float value) => (long)Math.Round(value * (double)SimFixed.OneQ30);
        static Vector3 ToWorld(IndirectPointMm point, long heightMm) =>
            new Vector3(point.X / 1000f, heightMm / 1000f, point.Y / 1000f);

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
            foreach (var marker in markers.Values)
                Object.Destroy(marker.Marker);
            foreach (var flash in flashes)
                if (flash != null)
                    Object.Destroy(flash);
            Object.Destroy(shellMaterial);
            Object.Destroy(burstMaterial);
            Object.Destroy(dustMaterial);
            Object.Destroy(dustTexture);
        }
    }
}
