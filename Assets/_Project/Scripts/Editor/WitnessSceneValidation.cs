using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OCP.Editor
{
    // F-037 in-scene validation for the Witness attack run, forced
    // collisions, idle orbit, assist plume, and DeltaDrone model look.
    [InitializeOnLoad]
    public static class WitnessSceneValidation
    {
        const string Key = "OCP.WitnessSceneCheck";
        const string SceneName = "Test_Witness";
        static ScenarioBootstrap driver;
        static double start;
        static bool done;
        static float orbitAnchorX = 4200f, orbitAnchorZ = 4200f;

        static int attacker = -1, orbiter = -1, swift = -1, pairA = -1, pairB = -1, lander = -1, tank = -1, launcher = -1;
        static int gunship = -1, gunTarget = -1, gunSpare = -1;
        static readonly int[] sharks = new int[WitnessPracticePlan.SharkCount];
        static readonly int[] practiceInfantry = new int[WitnessPracticePlan.InfantryCount];
        static bool practiceOrdered, practiceChecked;
        static readonly int[] extraTanks = new int[3];
        static int extraFound;
        static bool pairChecked, attackChecked, plumeOrdered, plumeSeen, plumeGone, bankSeen;
        static float plumeOrderTime = -1f;
        static readonly List<Vector2> orbitSamples = new List<Vector2>();
        static float deleteTime;
        static bool breakupSeen, fragmentsMoved;
        static Vector3 firstFragmentPosition;

        [MenuItem("OCP/Validate Witness Scene")]
        public static void Run() => RunScene(SceneName);

        static void RunScene(string name)
        {
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/" + name + ".unity");
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void Changed(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Key, false)) return;
            SessionState.EraseBool(Key);
            driver = Object.FindAnyObjectByType<ScenarioBootstrap>();
            if (driver == null) { Finish(false, "missing scenario driver"); return; }
            driver.simSpeed = 0f;
            start = EditorApplication.timeSinceStartup;
            EditorApplication.update += StartCheck;
        }

        static WitnessSceneValidation() => EditorApplication.playModeStateChanged += Changed;

        static void StartCheck()
        {
            if (EditorApplication.timeSinceStartup - start > 120) Finish(false, "timeout");
            if (done || driver.Match == null || driver.simSpeed > 0) return;
            var units = Object.FindObjectsByType<Unit>();
            if (units.Length != 14 + sharks.Length + practiceInfantry.Length)
            { Finish(false, "spawn count " + units.Length); return; }
            System.Array.Fill(sharks, -1);
            System.Array.Fill(practiceInfantry, -1);
            extraFound = 0;
            foreach (var unit in units)
            {
                var p = unit.transform.position;
                bool enemy = unit.side != driver.playerSide;
                if (unit.def == driver.santiagoDef && !enemy && Near(p, 6400f, 4400f) && gunship < 0)
                    gunship = unit.unitId;
                else if (unit.def == driver.tankDef && enemy)
                {
                    if (Near(p, 5000f, 5000f) && tank < 0) tank = unit.unitId;
                    else if (Near(p, 6400f, 5200f) && gunTarget < 0) gunTarget = unit.unitId;
                    else if (Near(p, 6000f, 5800f) && gunSpare < 0) gunSpare = unit.unitId;
                    else if (extraFound < extraTanks.Length) extraTanks[extraFound++] = unit.unitId;
                }
                // The assist lander is a runtime Witness clone, so it matches
                // by position alone; every other airframe matches by def.
                else if (!enemy && Near(p, 5453f, 4530f) && lander < 0) lander = unit.unitId;
                else if (unit.def == driver.witnessDef && !enemy)
                {
                    if (Near(p, 5000f, 4400f) && attacker < 0) attacker = unit.unitId;
                    else if (Near(p, 4200f, 4200f) && orbiter < 0) orbiter = unit.unitId;
                    else if (Near(p, 4600f, 5600f) && pairA < 0) pairA = unit.unitId;
                    else if (Near(p, 5320f, 4700f) && launcher < 0) launcher = unit.unitId;
                }
                else if (unit.def == driver.retributionDef && !enemy && swift < 0) swift = unit.unitId;
                else if (unit.def == driver.witnessDef && enemy && pairB < 0) pairB = unit.unitId;
                else if (unit.def == driver.sharkDef && !enemy)
                    RecordPracticeUnit(sharks, unit.unitId, p, infantry: false);
                else if (unit.def == driver.infantryDef && enemy)
                    RecordPracticeUnit(practiceInfantry, unit.unitId, p, infantry: true);
            }
            if (tank < 0 || attacker < 0 || orbiter < 0 || swift < 0 || pairA < 0 || pairB < 0 || lander < 0 || launcher < 0 ||
                gunship < 0 || gunTarget < 0 || gunSpare < 0 || extraFound != 3 ||
                sharks.Any(id => id < 0) || practiceInfantry.Any(id => id < 0))
            { Finish(false, "unit identification"); return; }
            if (!CheckModelLook()) return;
            driver.Match.AfterTick += CheckWitness;
            driver.simSpeed = 10;
        }

        static bool Near(Vector3 p, float x, float z) =>
            Mathf.Abs(p.x - x) < 40f && Mathf.Abs(p.z - z) < 40f;

        static void RecordPracticeUnit(int[] ids, int id, Vector3 position, bool infantry)
        {
            for (int lane = 0; lane < ids.Length; lane++)
            {
                float z = infantry ? WitnessPracticePlan.InfantryZ(lane) : WitnessPracticePlan.SharkZ;
                if (Mathf.Abs(position.z - z) <= 0.01f && Mathf.Abs(position.x - WitnessPracticePlan.LaneX(lane)) <= 0.01f)
                    ids[lane] = id;
            }
        }

        // Eyeball aid that also runs headlessly: every OWA view shows a
        // delta-wing body about the card footprint with a rear rocket tube.
        static bool CheckModelLook()
        {
            foreach (var id in new[] { attacker, orbiter, pairA, swift })
            {
                var view = FindView(id);
                if (view == null) { Finish(false, "missing view " + id); return false; }
                var bounds = new Bounds(Vector3.zero, Vector3.zero);
                var inverse = view.transform.worldToLocalMatrix;
                foreach (var renderer in view.GetComponentsInChildren<MeshRenderer>())
                {
                    var local = renderer.localBounds;
                    var matrix = inverse * renderer.localToWorldMatrix;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var offset = new Vector3((corner & 1) == 0 ? -local.extents.x : local.extents.x,
                            (corner & 2) == 0 ? -local.extents.y : local.extents.y,
                            (corner & 4) == 0 ? -local.extents.z : local.extents.z);
                        bounds.Encapsulate(matrix.MultiplyPoint3x4(local.center + offset));
                    }
                }
                var size = bounds.size;
                if (Mathf.Abs(size.x - 2.5f) > 0.6f || size.y > 1.2f || size.z < 3.5f || size.z > 5.2f)
                { Finish(false, "owa model " + id + " bounds " + size); return false; }
            }
            var gunView = FindView(gunship);
            if (gunView == null) { Finish(false, "missing santiago view"); return false; }
            var gunBounds = new Bounds(gunView.transform.position, Vector3.zero);
            foreach (var renderer in gunView.GetComponentsInChildren<MeshRenderer>())
                gunBounds.Encapsulate(renderer.bounds);
            var gunSize = gunBounds.size;
            if (Mathf.Abs(gunSize.x - driver.santiagoDef.widthM) > 0.8f || gunSize.y > 2.6f || gunSize.z < 14f || gunSize.z > 17f)
            { Finish(false, "santiago model bounds " + gunSize); return false; }
            return true;
        }

        static GameObject FindView(int id)
        {
            foreach (var unit in Object.FindObjectsByType<Unit>())
                if (unit.unitId == id) return unit.gameObject;
            return null;
        }

        static void CheckWitness(float time)
        {
            if (done) return;
            var view = driver.Match.Orders;
            if (!practiceOrdered && time >= 3f)
            {
                bool targetsReady = true;
                for (int lane = 0; lane < practiceInfantry.Length; lane++)
                {
                    int id = practiceInfantry[lane];
                    bool visible = lane < sharks.Length;
                    var expectedOrder = visible ? UnitOrder.Idle : UnitOrder.HoldFire;
                    float expectedBase = visible ? 0.36f - driver.infantryDef.heightM : -3f;
                    targetsReady &= view.GetOrder(id) == expectedOrder && view.HP(id) == driver.infantryDef.health &&
                        Mathf.Abs(view.BaseY(id) - expectedBase) <= 0.01f;
                }
                if (!targetsReady || sharks.Any(id => !view.IsAlive(id) || view.GetOrder(id) != UnitOrder.HoldFire))
                { Finish(false, "Shark practice target positions or trench stances"); return; }
                practiceOrdered = true;
                driver.Match.IssueOrder(sharks[0], UnitOrder.Chase, target: practiceInfantry[0]);
            }
            if (!practiceChecked && time >= 23f)
            {
                if (view.IsAlive(sharks[0]) || view.HP(practiceInfantry[0]) >= driver.infantryDef.health ||
                    sharks.Skip(1).Any(id => !view.IsAlive(id)) ||
                    practiceInfantry.Skip(1).Any(id => view.HP(id) != driver.infantryDef.health))
                { Finish(false, "Shark practice strike or reserve health"); return; }
                practiceChecked = true;
            }
            if (view.IsAlive(attacker) && view.AltitudeAGL(attacker) > driver.witnessDef.minimumFlightHeightM + 5f)
            { Finish(false, "Witness climbed out of Lowest during the attack approach"); return; }
            if (!pairChecked && time > 3f)
            {
                pairChecked = true;
                if (view.IsAlive(pairA) || view.IsAlive(pairB))
                { Finish(false, "forced air contact did not detonate"); return; }
            }
            if (!attackChecked && time > 60f)
            {
                attackChecked = true;
                if (view.IsAlive(attacker) || view.HP(tank) >= driver.tankDef.health)
                { Finish(false, "attack run missed"); return; }
                if (!view.IsAlive(swift))
                { Finish(false, "retribution died orbiting"); return; }
                foreach (var extra in extraTanks)
                    if (!view.IsAlive(extra))
                    { Finish(false, "spare target died"); return; }
                if (!view.IsLanded(launcher) || !view.IsAlive(launcher) || view.GetOrder(launcher) != UnitOrder.HoldFire)
                { Finish(false, "launcher not parked"); return; }
                if (!view.IsAlive(gunship))
                { Finish(false, "santiago died on its gun run"); return; }
                if (view.HP(gunTarget) >= driver.tankDef.health)
                { Finish(false, "gun run missed"); return; }
                if (!view.IsAlive(gunSpare))
                { Finish(false, "gun run hit the spare"); return; }
            }
            if (attackChecked && !view.IsAlive(orbiter))
            { Finish(false, "Witness died orbiting"); return; }
            if (attackChecked)
            {
                if (view.TryGetTrackedUnit(orbiter, out var pose) && time > 60f)
                {
                    orbitSamples.Add(new Vector2(pose.x, pose.z));
                    bankSeen |= Mathf.Abs(view.AirRoll(orbiter)) >= 5f * Mathf.Deg2Rad;
                }
                if (time > 120f)
                {
                    double sum = 0;
                    foreach (var s in orbitSamples)
                        sum += Vector2.Distance(s, new Vector2(orbitAnchorX, orbitAnchorZ));
                    double mean = sum / Mathf.Max(1, orbitSamples.Count);
                    float minimumRadius = driver.witnessDef.minimumSpeedForwardMS /
                        (driver.witnessDef.rotationDegS * Mathf.Deg2Rad / 5f);
                    if (!bankSeen || orbitSamples.Count < 50 || mean < minimumRadius * 0.95f || mean > minimumRadius * 1.35f)
                    { Finish(false, "orbit radius " + mean); return; }
                }
            }
            if (!plumeOrdered && view.IsLanded(lander))
            {
                plumeOrdered = true;
                plumeOrderTime = time;
                driver.Match.IssueOrder(lander, UnitOrder.PriorityMove, 5300f, 5900f);
            }
            if (plumeOrdered && !plumeSeen &&
                Object.FindAnyObjectByType<RocketPlumeView>() != null)
                plumeSeen = true;
            if (plumeSeen && Object.FindAnyObjectByType<RocketPlumeView>() == null)
                plumeGone = true;
            if (plumeOrdered && !plumeSeen && time - plumeOrderTime > 60f)
            { Finish(false, "assist plume never appeared"); return; }
            if (time > 400f) { Finish(false, "time budget"); return; }
            if (pairChecked && attackChecked && practiceChecked && orbitSamples.Count > 0 && time > 120f && plumeSeen && plumeGone)
            {
                driver.Match.AfterTick -= CheckWitness;
                driver.Match.IssueOrder(gunship, UnitOrder.Delete);
                deleteTime = Time.time;
                EditorApplication.update += CheckBreakup;
            }
        }

        static void CheckBreakup()
        {
            var effect = GameObject.Find("Aircraft breakup " + gunship);
            var elapsed = Time.time - deleteTime;
            if (elapsed > 4f || (!breakupSeen && elapsed > 1f))
            {
                Finish(false, "Santiago breakup lifetime");
                return;
            }
            if (effect == null)
            {
                if (!breakupSeen) return;
                if (!fragmentsMoved) { Finish(false, "Santiago fragments did not move"); return; }
                EditorApplication.update -= CheckBreakup;
                driver.Match.IssueOrder(launcher, UnitOrder.Delete);
                deleteTime = Time.time;
                EditorApplication.update += CheckArmedDelete;
                return;
            }

            var fragment = effect.transform.Find("Aircraft fragment");
            if (!breakupSeen)
            {
                if (driver.Match.Orders.IsAlive(gunship) || fragment == null ||
                    effect.transform.Find("Fireball") == null || effect.transform.childCount < 3)
                {
                    Finish(false, "Santiago delete did not produce a fireball and fragments");
                    return;
                }
                breakupSeen = true;
                firstFragmentPosition = fragment.position;
            }
            else if ((fragment.position - firstFragmentPosition).sqrMagnitude > 0.25f)
                fragmentsMoved = true;
        }

        static void CheckArmedDelete()
        {
            if (!driver.Match.Orders.IsAlive(launcher) && GameObject.Find("Air burst " + launcher) != null)
                Finish(true, "attack, Shark practice strike, gun run, collision, orbit, plume, model look, and both aircraft delete effects");
            else if (Time.time - deleteTime > 1f)
                Finish(false, "parked Witness delete did not produce a warhead flash");
        }

        static void Finish(bool success, string detail)
        {
            done = true;
            EditorApplication.update -= StartCheck;
            EditorApplication.update -= CheckBreakup;
            EditorApplication.update -= CheckArmedDelete;
            Debug.Log("WITNESS SCENE " + (success ? "PASS " : "FAIL ") + detail);
            EditorApplication.delayCall += () => EditorApplication.Exit(success ? 0 : 1);
        }
    }
}
