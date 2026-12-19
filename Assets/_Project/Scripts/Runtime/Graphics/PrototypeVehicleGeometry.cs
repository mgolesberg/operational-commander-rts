using System.Collections.Generic;
using UnityEngine;

namespace OCP
{
    public enum PrototypeVehicleShape { None, Tank, Buggy, MortarCarrier, Sovereign, Mech, DeltaDrone, Quad, BlockyQuad }

    internal sealed class PrototypeVehicleGeometry
    {
        static readonly Dictionary<UnitDef, PrototypeVehicleGeometry> cache = new();

        public const float MechArmOffset = .39f;
        public readonly Mesh hull, leg, folded;
        public readonly Mesh mount;
        public readonly Mesh barrel;
        public readonly Mesh windscreen;
        public readonly Mesh roofMount, roofGun, deckDetails;
        public static readonly Vector3 RoofGunPivot = new Vector3(0, .396f, 0);
        static Mesh browningBase, browningGun;
        public readonly Vector3 roofOffset;
        readonly float barrelLengthM;
        public readonly Vector3 barrelOffset;
        public readonly Vector3 mountOffset;
        readonly Vector3 authoredSize;
        readonly bool angularTurret;
        readonly PrototypeVehicleShape authoredShape;
        readonly float authoredOverhang;

        readonly struct Box
        {
            public readonly Vector3 center;
            public readonly Vector3 size;
            public readonly Quaternion rotation;
            public readonly Vector3 roof;

            public Box(Vector3 center, Vector3 size, float roofWidth, float roofLength, float roofOffset)
                : this(center, size, Quaternion.identity)
            {
                roof = new Vector3(roofWidth, roofLength, roofOffset);
            }

            public Box(Vector3 center, Vector3 size) : this(center, size, Quaternion.identity) { }

            public Box(Vector3 center, Vector3 size, Quaternion rotation)
            {
                this.center = center;
                this.size = size;
                this.rotation = rotation;
                roof = new Vector3(1f, 1f, 0f);
            }
        }

        PrototypeVehicleGeometry(UnitDef def)
        {
            var w = def.widthM;
            var h = def.heightM;
            var l = def.lengthM;
            authoredSize = new Vector3(w, h, l);
            authoredShape = def.prototypeVehicleShape;
            angularTurret = def.angularTurret;
            authoredOverhang = def.gunOverhangM;
            barrelLengthM = def.prototypeBarrelLengthM;
            Box[] body = null;
            Box[] weapon;
            switch (def.prototypeVehicleShape)
            {
                case PrototypeVehicleShape.Mech:
                    // Coordinates are fractions of the standing envelope, measured from the feet.
                    Box Block(float x, float y, float z, float width, float height, float depth) =>
                        new Box(new Vector3(x * w, y * h, z * l), new Vector3(width * w, height * h, depth * l));
                    body = new[]
                    {
                        Block(0, .435f, 0, .62f, .13f, .44f), // pelvis
                        Block(0, .54f, -.04f, .4f, .14f, .36f),
                        Block(0, .72f, 0, .57f, .31f, .56f), // cab
                        Block(0, .65f, .31f, .52f, .13f, .13f),
                        Block(0, .72f, -.39f, .48f, .34f, .22f), // power pack
                        Block(0, .93f, .05f, .33f, .14f, .37f),
                        Block(-.39f, .78f, 0, .22f, .18f, .47f),
                        Block(.39f, .78f, 0, .22f, .18f, .47f),
                        Block(-.39f, .63f, 0, .15f, .21f, .22f),
                        Block(.39f, .66f, 0, .15f, .17f, .22f),
                        Block(-.39f, .50f, .09f, .21f, .17f, .35f),
                        Block(-.39f, .385f, .14f, .16f, .08f, .22f)
                    };
                    windscreen = BuildMesh("Recessed visor", new[] {
                        Block(0, .93f, .24f, .28f, .06f, .03f),
                        Block(0, .787f, .28f, .46f, .105f, .05f)
                    }, false);
                    // Exterior passengers share the simulation's one-metre seated profile.
                    folded = BuildMesh("Folded mech", new[] {
                        Block(0, .15f, -.08f, .55f, .30f, .52f),
                        Block(0, .30f, .08f, .33f, 1f / 15f, .29f),
                        Block(-.37f, .16f, 0, .19f, .24f, .58f),
                        Block(.37f, .16f, 0, .19f, .24f, .58f),
                        Block(-.17f, .105f, .265f, .28f, .21f, .26f),
                        Block(.17f, .105f, .265f, .28f, .21f, .26f)
                    });
                    leg = BuildMesh("Mech leg", new[] {
                        Block(0, -.09f, 0, .19f, .18f, .29f),
                        Block(0, -.19f, .055f, .24f, .105f, .39f),
                        Block(0, -.29f, 0, .23f, .16f, .31f),
                        Block(0, -.37f, .065f, .29f, .08f, .54f)
                    }, false);
                    mountOffset = new Vector3(MechArmOffset * w, .6f * h, 0);
                    weapon = new[] {
                        Block(0, 0, .08f, .22f, .14f, .38f),
                        Block(0, 0, .35f, .13f, .075f, .24f),
                        Block(0, 0, .46f, .17f, .10f, .08f)
                    };
                    break;
                case PrototypeVehicleShape.Sovereign:
                    // The tracked chassis, rotating cabin and roof silhouette are separate meshes.
                    body = new[]
                    {
                        new Box(new Vector3(0, h*.285f, 0), new Vector3(w*.91f, h*.29f, l), .95f, .84f, -.08f),
                        new Box(new Vector3(0, h*.405f, -l*.025f), new Vector3(w*.99f, h*.05f, l*.91f)),
                        new Box(new Vector3(-w*.25f, h*.46f, l*.275f), new Vector3(w*.22f, h*.06f, l*.14f), .76f, .7f, -.1f)
                    };
                    var trim = new List<Box>();
                    for (int i = 0; i < 7; i++)
                        trim.Add(new Box(new Vector3(w*.23f, h*.436f, l*(.17f + .032f*i)),
                            new Vector3(w*.27f, h*.012f, l*.015f)));
                    for (int side = -1; side <= 1; side += 2)
                        trim.Add(new Box(new Vector3(side*w*.415f, h*.445f, -l*.095f),
                            new Vector3(w*.105f, h*.06f, l*.58f)));
                    deckDetails = BuildMesh(def.name + " deck", trim.ToArray(), teamStrips: false);
                    mountOffset = new Vector3(0, h*.43f, -l*.15f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0, h*.205f, 0), new Vector3(w*.72f, h*.41f, l*.505f), .84f, .83f, -.09f),
                        new Box(new Vector3(0, h*.185f, -l*.275f), new Vector3(w*.61f, h*.25f, l*.102f)),
                        new Box(new Vector3(0, h*.263f, l*.218f), new Vector3(w*.26f, h*.19f, l*.115f), .8f, .85f, -.08f),
                        new Box(new Vector3(-w*.16f, h*.425f, -l*.06f), new Vector3(w*.18f, h*.03f, l*.14f))
                    };
                    barrelOffset = new Vector3(0, h*.27f, l*.5f + authoredOverhang - barrelLengthM - mountOffset.z);
                    barrel = BuildBarrel(def.name + " howitzer", barrelLengthM, h*.052f);
                    roofOffset = new Vector3(0, h*.41f, 0);
                    break;
                case PrototypeVehicleShape.Tank:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.37f, 0f), new Vector3(w * 0.95f, h * 0.42f, l),
                            0.84f, 0.78f, -0.04f)
                    };
                    mountOffset = new Vector3(0f, h * 0.58f, l * 0.04f);
                    roofOffset = new Vector3(0, h * (angularTurret ? .34f : .42f), 0);
                    var barrelStart = l * 0.18f;
                    var barrelEnd = l * 0.5f + def.gunOverhangM - mountOffset.z;
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.21f, 0f), new Vector3(w * 0.70f, h * 0.42f, l * 0.40f), 0.73f, 0.74f, -0.05f)
                    };
                    if (angularTurret)
                    {
                        weapon = new[]
                        {
                            new Box(new Vector3(0, h * .17f, -l * .045f), new Vector3(w * .84f, h * .34f, l * .49f), .64f, .66f, -.09f),
                            new Box(new Vector3(0, h * .19f, -l * .26f), new Vector3(w * .69f, h * .22f, l * .16f)),
                            new Box(new Vector3(w * .14f, h * .38f, -l * .09f), new Vector3(w * .18f, h * .08f, l * .10f))
                        };
                    }
                    var barrelLength = barrelEnd - barrelStart;
                    barrelOffset = new Vector3(0f, h * 0.23f, barrelStart);
                    barrel = BuildBarrel(def.name + " barrel", barrelLength, h * 0.067f);
                    break;
                case PrototypeVehicleShape.Buggy:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.32f, 0f), new Vector3(w * 0.61f, h * 0.30f, l),
                            0.92f, 0.83f, -0.06f),
                        new Box(new Vector3(0f, h * 0.54f, -l * 0.08f),
                            new Vector3(w * 0.57f, h * 0.28f, l * 0.62f), 0.78f, 0.60f, -0.12f),
                        new Box(new Vector3(0f, h * 0.73f, -l * 0.30f),
                            new Vector3(w * 0.43f, h * 0.14f, l * 0.22f), 0.84f, 0.88f, 0f)
                    };
                    windscreen = BuildWindscreen(w, h, l);
                    mountOffset = new Vector3(0f, h * 0.80f, -l * 0.30f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.095f, l * 0.08f), new Vector3(w * 0.19f, h * 0.21f, l * 0.38f))
                    };
                    break;
                case PrototypeVehicleShape.DeltaDrone:
                    hull = BuildAircraftHull(def.name + " hull", authoredSize, delta: true);
                    // Keep the existing rear rocket and its authored length.
                    float rocketLen = barrelLengthM > 0f ? barrelLengthM : 1f;
                    mountOffset = new Vector3(0f, h * 0.55f, -l * 0.30f);
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, 0f, -rocketLen * 0.5f),
                            new Vector3(Mathf.Max(0.12f, w * 0.16f), Mathf.Max(0.12f, h * 0.30f), rocketLen)),
                        new Box(new Vector3(0f, 0f, -rocketLen - 0.09f),
                            new Vector3(Mathf.Max(0.16f, w * 0.20f), Mathf.Max(0.16f, h * 0.38f), 0.18f))
                    };
                    break;
                case PrototypeVehicleShape.Quad:
                case PrototypeVehicleShape.BlockyQuad:
                    hull = BuildAircraftHull(def.name + " hull", authoredSize, delta: false,
                        blocky: authoredShape == PrototypeVehicleShape.BlockyQuad);
                    // One centered mount transform carries both door guns;
                    // the prototype renderer does not swivel mounts.
                    mountOffset = new Vector3(0f, h * 0.55f, 0f);
                    float doorX = QuadFuselageWidth(w) * 0.5f;
                    var doorGunSize = new Vector3(Mathf.Min(w * 0.08f, 0.32f), h * 0.10f, l * 0.08f);
                    weapon = new[]
                    {
                        new Box(new Vector3(-doorX, 0f, 0f), doorGunSize),
                        new Box(new Vector3(doorX, 0f, 0f), doorGunSize)
                    };
                    break;
                default:
                    body = new[]
                    {
                        new Box(new Vector3(0f, h * 0.37f, 0f), new Vector3(w * 0.90f, h * 0.46f, l),
                            0.89f, 0.84f, -0.025f),
                        new Box(new Vector3(0f, h * 0.64f, l * 0.28f),
                            new Vector3(w * 0.68f, h * 0.22f, l * 0.31f), 0.81f, 0.67f, -0.10f)
                    };
                    mountOffset = new Vector3(0f, h * 0.60f, 0f);
                    var inclination = Quaternion.Euler(-62f, 0f, 0f);
                    var tubeLength = Mathf.Min(l * 0.22f, h * 0.30f);
                    var tubeWidth = Mathf.Min(w * 0.12f, h * 0.16f);
                    var tubeAxis = inclination * Vector3.forward;
                    var tubeHalfHeight = (tubeAxis.y * tubeLength + Mathf.Abs(tubeAxis.z) * tubeWidth) * 0.5f;
                    weapon = new[]
                    {
                        new Box(new Vector3(0f, h * 0.05f, 0f), new Vector3(w * 0.54f, h * 0.10f, l * 0.32f)),
                        new Box(new Vector3(0f, h * 0.40f - tubeHalfHeight, tubeAxis.z * tubeLength * 0.5f),
                            new Vector3(tubeWidth, tubeWidth, tubeLength), inclination)
                    };
                    break;
            }
            if (def.prototypeVehicleShape == PrototypeVehicleShape.Tank ||
                def.prototypeVehicleShape == PrototypeVehicleShape.Sovereign)
            {
                // Keep the original Sovereign model in metres on every vehicle.
                if (browningBase == null)
                    browningBase = BuildMesh("Browning pedestal", new[]
                    {
                        new Box(new Vector3(0, .1485f, 0), new Vector3(.39f, .297f, .372f), .65f, .7f, 0)
                    }, teamStrips: false);
                if (browningGun == null)
                    browningGun = BuildMesh("Browning Pulsar", new[]
                    {
                        new Box(Vector3.zero, new Vector3(.3315f, .264f, .651f)),
                        new Box(new Vector3(0, .033f, .713f), new Vector3(.1014f, .0891f, .93f))
                    }, teamStrips: false);
                roofMount = browningBase;
                roofGun = browningGun;
            }
            mount = authoredShape == PrototypeVehicleShape.Tank && !angularTurret
                ? BuildRoundedTurret(def.name + " mount", weapon[0])
                : BuildMesh(def.name + " mount", weapon, teamStrips: false);
            if (body != null)
                hull = BuildMesh(def.name + " hull", body, turret: mount, turretOffset: mountOffset);
        }

        public static PrototypeVehicleGeometry For(UnitDef def)
        {
            if (!cache.TryGetValue(def, out var geometry)
                || geometry.hull == null || geometry.mount == null
                || ((def.prototypeVehicleShape == PrototypeVehicleShape.Tank || def.prototypeVehicleShape == PrototypeVehicleShape.Sovereign)
                    && (geometry.barrel == null || geometry.roofMount == null || geometry.roofGun == null))
                || geometry.barrelLengthM != def.prototypeBarrelLengthM
                || (def.prototypeVehicleShape == PrototypeVehicleShape.Sovereign &&
                    geometry.deckDetails == null)
                || geometry.authoredSize != new Vector3(def.widthM, def.heightM, def.lengthM)
                || geometry.angularTurret != def.angularTurret
                || geometry.authoredShape != def.prototypeVehicleShape || geometry.authoredOverhang != def.gunOverhangM)
            {
                geometry = new PrototypeVehicleGeometry(def);
                cache[def] = geometry;
            }
            return geometry;
        }

        // The spars and bells account for 0.8 m outside the fuselage on each side.
        static float QuadFuselageWidth(float span) => span - Mathf.Min(1.6f, span * 0.4f);

        static Mesh BuildAircraftHull(string name, Vector3 size, bool delta, bool blocky = false)
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var surface = new List<int>();
            var diamonds = new List<int>();
            var seams = new List<(int first, int last)>();

            // Sections run from tail to nose. The quad profile peaks at 0.30 of its width scale.
            float fuselageWidth = delta ? size.x : QuadFuselageWidth(size.x);
            float widthScale = delta ? size.x : fuselageWidth / 0.60f;
            if (blocky)
                AddBlockFuselage(fuselageWidth);
            else
            {
                var stations = delta
                    ? new (float z, float span, float height)[]
                    {
                        (-.50f, .12f, .12f), (-.39f, .50f, .26f), (-.23f, .40f, .35f),
                        (.04f, .26f, .36f), (.28f, .14f, .29f), (.44f, .05f, .17f), (.50f, .012f, .05f)
                    }
                    : new (float z, float span, float height)[]
                    {
                        (-.50f, .015f, .04f), (-.44f, .065f, .10f), (-.33f, .14f, .19f),
                        (-.19f, .22f, .27f), (-.04f, .275f, .33f), (.12f, .30f, .35f),
                        (.26f, .30f, .33f), (.36f, .265f, .28f), (.44f, .185f, .21f),
                        (.48f, .10f, .13f), (.50f, .025f, .05f)
                    };
                AddLoft(stations.Length, 16, (ring, sine, cosine) =>
                {
                    var section = stations[ring];
                    if (delta) cosine *= cosine * cosine * cosine * cosine;
                    return new Vector3(widthScale * section.span * sine,
                        size.y * (.55f + section.height * cosine), size.z * section.z);
                }, diamondRing: delta ? 2 : 5);
            }

            if (!delta)
            {
                // Each spar runs from inside the fuselage to the center of a rocket housing.
                float bellRadius = (size.x - fuselageWidth) * 0.25f;
                var nozzle = new (float y, float radius)[]
                {
                    (.71f, .59f), (.66f, .88f), (.46f, .88f), (.38f, .69f),
                    (.27f, .76f), (.07f, 1f), (.07f, .78f), (.23f, .48f)
                };
                foreach (int side in new[] { -1, 1 })
                foreach (int end in new[] { -1, 1 })
                {
                    float z = end > 0 ? .36f : -.24f;
                    var tip = new Vector3(side * (size.x * 0.5f - bellRadius), size.y * .55f, size.z * z);
                    var root = new Vector3(side * widthScale * .14f, tip.y, size.z * (z - end * .058f));
                    var across = Vector3.Cross(Vector3.up, (tip - root).normalized);
                    AddLoft(2, 4, (ring, sine, cosine) => (ring == 0 ? root : tip)
                        + across * (bellRadius * (ring == 0 ? .88f : .35f) * sine)
                        + Vector3.up * (size.y * (ring == 0 ? .070f : .045f) * cosine));
                    // The last two rings run back up inside the bell, leaving a recessed exit.
                    AddLoft(nozzle.Length, 16, (ring, sine, cosine) =>
                    {
                        var section = nozzle[ring];
                        float radius = bellRadius * section.radius;
                        return new Vector3(tip.x + radius * sine, size.y * section.y, tip.z + radius * cosine);
                    });
                }
            }

            var mesh = new Mesh { name = name, subMeshCount = 2 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(surface, 0);
            mesh.SetTriangles(diamonds, 1);
            mesh.RecalculateNormals();
            var normals = mesh.normals;
            foreach (var (first, last) in seams)
                normals[first] = normals[last] = (normals[first] + normals[last]).normalized;
            mesh.normals = normals;
            return mesh;

            void AddBlockFuselage(float width)
            {
                var center = Vector3.up * (size.y * .55f);
                var half = new Vector3(width * .5f, size.y * .35f, size.z * .5f);
                foreach (var normal in new[] { Vector3.forward, Vector3.back, Vector3.right,
                    Vector3.left, Vector3.up, Vector3.down })
                {
                    var up = normal.y == 0f ? Vector3.up : Vector3.forward;
                    var right = Vector3.Cross(up, normal);
                    int start = vertices.Count;
                    AddCorner(-1f, -1f);
                    AddCorner(1f, -1f);
                    AddCorner(1f, 1f);
                    AddCorner(-1f, 1f);
                    AddTriangle(surface, start, start + 1, start + 2);
                    AddTriangle(surface, start, start + 2, start + 3);

                    // Each face has its own vertices so its edges stay square.
                    void AddCorner(float u, float v)
                    {
                        vertices.Add(center + Vector3.Scale(normal + right * u + up * v, half));
                        uv.Add(new Vector2((u + 1f) * .5f, (v + 1f) * .5f));
                    }
                }
                int teamMark = vertices.Count;
                float roof = center.y + half.y + size.y * .01f;
                vertices.Add(new Vector3(0f, roof, half.z * .45f));
                vertices.Add(new Vector3(half.x * .45f, roof, 0f));
                vertices.Add(new Vector3(0f, roof, -half.z * .45f));
                vertices.Add(new Vector3(-half.x * .45f, roof, 0f));
                uv.AddRange(new[] { Vector2.up, Vector2.one, Vector2.right, Vector2.zero });
                AddTriangle(diamonds, teamMark, teamMark + 1, teamMark + 2);
                AddTriangle(diamonds, teamMark, teamMark + 2, teamMark + 3);
            }

            void AddLoft(int rings, int segments, System.Func<int, float, float, Vector3> point, int diamondRing = -1)
            {
                int stride = segments + 1;
                int firstRing = vertices.Count;
                for (int ring = 0; ring < rings; ring++)
                {
                    int first = vertices.Count;
                    seams.Add((first, first + segments));
                    for (int i = 0; i <= segments; i++)
                    {
                        float angle = 2f * Mathf.PI * (i % segments) / segments;
                        vertices.Add(point(ring, Mathf.Sin(angle), Mathf.Cos(angle)));
                        uv.Add(new Vector2(i / (float)segments, ring / (float)(rings - 1)));
                    }
                    if (ring == 0) continue;
                    for (int i = 0; i < segments; i++)
                    {
                        int c = first + i, d = c + 1;
                        int a = c - stride, b = a + 1;
                        int column = i % (segments / 2);
                        bool leftEdge = diamondRing >= 0 && column == segments / 2 - 1;
                        bool rightEdge = diamondRing >= 0 && column == 0;
                        // Share the loft triangles to fit the top and bottom diamonds to the curved skin.
                        bool towardDiamond = ring == diamondRing, awayFromDiamond = ring == diamondRing + 1;
                        if ((towardDiamond && rightEdge) || (awayFromDiamond && leftEdge))
                        {
                            AddTriangle(towardDiamond ? diamonds : surface, a, c, d);
                            AddTriangle(awayFromDiamond ? diamonds : surface, a, d, b);
                        }
                        else
                        {
                            AddTriangle(awayFromDiamond && rightEdge ? diamonds : surface, a, c, b);
                            AddTriangle(towardDiamond && leftEdge ? diamonds : surface, b, c, d);
                        }
                    }
                }

                AddCap(firstRing, false);
                AddCap(firstRing + (rings - 1) * stride, true);

                void AddCap(int ring, bool last)
                {
                    int first = vertices.Count;
                    for (int i = 0; i < segments; i++)
                    {
                        float angle = 2f * Mathf.PI * i / segments;
                        vertices.Add(vertices[ring + i]);
                        uv.Add(new Vector2(.5f + .5f * Mathf.Sin(angle), .5f + .5f * Mathf.Cos(angle)));
                    }
                    for (int i = 1; i < segments - 1; i++)
                        AddTriangle(surface, first, first + (last ? i + 1 : i), first + (last ? i : i + 1));
                }
            }

            static void AddTriangle(List<int> triangles, int a, int b, int c)
            {
                triangles.Add(a);
                triangles.Add(b);
                triangles.Add(c);
            }
        }

        static Mesh BuildRoundedTurret(string name, Box bounds)
        {
            const int segments = 24;
            const int stride = segments + 1;
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            var half = bounds.size * .5f;

            // Ease the sides into the original flat roof and its rearward offset.
            AddRing(0f, 0f);
            AddRing(.42f, .06f);
            AddRing(.72f, .28f);
            AddRing(.92f, .64f);
            AddRing(1f, 1f);
            int roof = vertices.Count - stride;
            AddCap(0, false);
            AddCap(roof, true);

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            // Join the normals across the texture seam.
            var normals = mesh.normals;
            for (int i = 0; i <= roof; i += stride)
                normals[i] = normals[i + segments] = (normals[i] + normals[i + segments]).normalized;
            mesh.normals = normals;
            return mesh;

            void AddRing(float height, float taper)
            {
                float rx = half.x * Mathf.Lerp(1f, bounds.roof.x, taper);
                float rz = half.z * Mathf.Lerp(1f, bounds.roof.y, taper);
                for (int i = 0; i <= segments; i++)
                {
                    float angle = 2f * Mathf.PI * (i % segments) / segments;
                    int a = vertices.Count;
                    vertices.Add(bounds.center + new Vector3(rx * Mathf.Sin(angle),
                        half.y * (2f * height - 1f), rz * Mathf.Cos(angle) + half.z * bounds.roof.z * taper));
                    uv.Add(new Vector2(3f * i / segments, height));
                    if (height > 0 && i < segments)
                        triangles.AddRange(new[] { a - stride, a - stride + 1, a, a, a - stride + 1, a + 1 });
                }
            }

            void AddCap(int ring, bool top)
            {
                int start = vertices.Count;
                for (int i = 0; i < segments; i++)
                {
                    var point = vertices[ring + i];
                    vertices.Add(point);
                    uv.Add(new Vector2(.5f + point.x / bounds.size.x, .5f + point.z / bounds.size.z));
                    if (i < 2) continue;
                    int end = start + i;
                    triangles.Add(start);
                    triangles.Add(top ? end - 1 : end);
                    triangles.Add(top ? end : end - 1);
                }
            }
        }

        static Mesh BuildWindscreen(float width, float height, float length)
        {
            const float lower = 0.40f;
            const float upper = 0.68f;
            Vector3 Corner(float elevation, float side)
            {
                float t = Mathf.InverseLerp(lower, upper, elevation);
                return new Vector3(side * width * Mathf.Lerp(0.24f, 0.18f, t),
                    height * elevation, length * Mathf.Lerp(0.232f, 0.071f, t));
            }
            var mesh = new Mesh
            {
                name = "Buggy windscreen",
                vertices = new[] { Corner(0.52f, -1f), Corner(0.52f, 1f), Corner(0.66f, 1f), Corner(0.66f, -1f) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh BuildBarrel(string name, float length, float radius)
        {
            const int segments = 12;
            float[] lengths = { 0f, length * 0.14f, length * 0.90f, length * 0.94f, length, length, length * 0.97f };
            float[] widths = { 1.2f, 1.2f, 0.80f, 1f, 1f, 0.59f, 0.59f };
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            for (int ring = 0; ring < lengths.Length; ring++)
            for (int i = 0; i <= segments; i++)
            {
                float angle = i * 2f * Mathf.PI / segments;
                vertices.Add(new Vector3(Mathf.Cos(angle) * radius * widths[ring],
                    Mathf.Sin(angle) * radius * widths[ring], lengths[ring]));
                uv.Add(new Vector2(i / (float)segments, lengths[ring] / length));
                if (ring == 0 || i == segments)
                    continue;
                int c = vertices.Count - 1;
                int a = c - segments - 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(c + 1);
                triangles.Add(a); triangles.Add(c + 1); triangles.Add(c);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        public static Mesh BuildInfantryBox() => BuildMesh("Unit block", new[] { new Box(Vector3.zero, Vector3.one) });

        public static Mesh BuildInfantryBody() => BuildMesh("Infantry upper body", new[]
        {
            new Box(new Vector3(0f, 0.66f, 0f), new Vector3(0.66f, 0.38f, 0.48f), 0.93f, 0.87f, 0f),
            new Box(new Vector3(0f, 0.91f, 0.02f), new Vector3(0.42f, 0.18f, 0.36f), 0.72f, 0.76f, 0f),
            new Box(new Vector3(-0.41f, 0.66f, 0.12f), new Vector3(0.18f, 0.27f, 0.28f), 0.85f, 0.89f, 0f),
            new Box(new Vector3(0.41f, 0.66f, 0.14f), new Vector3(0.18f, 0.24f, 0.32f), 0.85f, 0.89f, 0f)
        });

        public static Mesh BuildInfantryLeg() => BuildMesh("Infantry leg", new[]
        {
            new Box(new Vector3(0f, -0.23f, 0f), new Vector3(0.24f, 0.46f, 0.26f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(0f, -0.43f, 0.07f), new Vector3(0.26f, 0.06f, 0.39f))
        }, teamStrips: false);

        // Separate kneeling pose, not a Y-squish of the standing rig. Deep
        // crouch: head top lands near 0.52 of unit height (~1.04 m on the 2 m
        // infantry def, matching the 1 m sim kneel profile) with one knee
        // down and the other foot planted forward.
        public static Mesh BuildInfantryKneelingBody() => BuildMesh("Infantry kneeling upper body", new[]
        {
            new Box(new Vector3(0f, 0.25f, 0.03f), new Vector3(0.66f, 0.38f, 0.48f), 0.93f, 0.87f, 0f),
            new Box(new Vector3(0f, 0.43f, 0.05f), new Vector3(0.42f, 0.18f, 0.36f), 0.72f, 0.76f, 0f),
            new Box(new Vector3(-0.41f, 0.25f, 0.13f), new Vector3(0.18f, 0.27f, 0.28f), 0.85f, 0.89f, 0f),
            new Box(new Vector3(0.41f, 0.25f, 0.15f), new Vector3(0.18f, 0.24f, 0.32f), 0.85f, 0.89f, 0f)
        });

        public static Mesh BuildInfantryKneelingLower() => BuildMesh("Infantry kneeling legs", new[]
        {
            new Box(new Vector3(-0.17f, 0.17f, -0.06f), new Vector3(0.24f, 0.28f, 0.26f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(-0.17f, 0.04f, -0.22f), new Vector3(0.22f, 0.08f, 0.42f)),
            new Box(new Vector3(0.17f, 0.15f, 0.16f), new Vector3(0.24f, 0.30f, 0.24f), 1.15f, 1.14f, 0f),
            new Box(new Vector3(0.17f, 0.29f, 0.0f), new Vector3(0.24f, 0.18f, 0.44f)),
            new Box(new Vector3(0.17f, 0.03f, 0.22f), new Vector3(0.26f, 0.06f, 0.39f))
        }, teamStrips: false);

        public static Mesh BuildRunningGear(string name, float radius, float halfStraight, float width, int rollers)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var hubs = new List<int>();
            const int segments = 16;
            AddDrum(0f, radius, halfStraight, width, triangles);
            for (var i = 0; i < rollers; i++)
            {
                float z = rollers == 1 ? 0f : Mathf.Lerp(-halfStraight, halfStraight, i / (rollers - 1f));
                AddDrum(z, radius * (rollers == 1 ? 0.59f : 0.69f), 0f, width * 1.08f, hubs);
                AddDrum(z, radius * 0.24f, 0f, width * 1.14f, triangles);
            }
            var mesh = new Mesh { name = name, subMeshCount = 2 };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.SetTriangles(hubs, 1);
            mesh.RecalculateNormals();
            return mesh;

            void AddDrum(float z, float r, float straight, float span, List<int> indices)
            {
                // Two semicircles and the straight top/bottom of each track loop.
                int count = straight > 0f ? segments + 2 : segments;
                for (int i = 0; i < count; i++)
                {
                    Vector2 a = Profile(i), b = Profile((i + 1) % count);
                    float right = span * 0.5f, left = -right;
                    var al = new Vector3(left, a.x, a.y);
                    var bl = new Vector3(left, b.x, b.y);
                    var ar = new Vector3(right, a.x, a.y);
                    var br = new Vector3(right, b.x, b.y);
                    AddFace(al, bl, br, ar);
                    AddFace(new Vector3(left, 0f, z), bl, al);
                    AddFace(new Vector3(right, 0f, z), ar, br);
                }

                Vector2 Profile(int index)
                {
                    int half = segments / 2;
                    bool rear = index > half;
                    int step = straight > 0f && rear ? index - 1 : index;
                    float angle = step * 2f * Mathf.PI / segments;
                    return new Vector2(r * Mathf.Cos(angle),
                        z + r * Mathf.Sin(angle) + (rear ? -straight : straight));
                }

                void AddFace(Vector3 a, Vector3 b, Vector3 c, Vector3? d = null)
                {
                    int first = vertices.Count;
                    vertices.Add(a); vertices.Add(b); vertices.Add(c);
                    indices.Add(first); indices.Add(first + 1); indices.Add(first + 2);
                    if (d.HasValue)
                    {
                        vertices.Add(d.Value);
                        indices.Add(first); indices.Add(first + 2); indices.Add(first + 3);
                    }
                }
            }
        }

        static Mesh BuildMesh(string name, Box[] boxes, bool teamStrips = true,
            Mesh turret = null, Vector3 turretOffset = default)
        {
            var vertices = new List<Vector3>(72 * boxes.Length);
            var uv = new List<Vector2>(vertices.Capacity);
            var textured = new List<int>(72 * boxes.Length);
            var strips = new List<int>(36 * boxes.Length);
            var normals = new[]
            {
                Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down
            };
            var turretVertices = turret != null ? turret.vertices : null;
            var turretTriangles = turret != null ? turret.GetTriangles(0) : null;
            var turretBounds = turret != null ? turret.bounds : default;
            foreach (var box in boxes)
            {
                bool axisAligned = box.rotation.Equals(Quaternion.identity);
                for (var face = 0; face < normals.Length; face++)
                {
                    var normal = normals[face];
                    var up = Mathf.Abs(normal.y) > 0.5f ? Vector3.forward : Vector3.up;
                    var right = Vector3.Cross(up, normal);
                    var corner = normal - right - up;
                    AddBand(0f, 1f, textured);

                    // Team diamond: one big centered diamond per major face.
                    // Small faces (barrels, treads, thin edges, fittings) stay
                    // plain so no tiny team marks appear.
                    if (teamStrips && axisAligned)
                    {
                        float faceW, faceH;
                        if (Mathf.Abs(normal.x) > 0.5f) { faceW = box.size.z; faceH = box.size.y; }
                        else if (Mathf.Abs(normal.z) > 0.5f) { faceW = box.size.x; faceH = box.size.y; }
                        else { faceW = box.size.x; faceH = box.size.z; }
                        if (Mathf.Min(faceW, faceH) >= 0.22f && faceW * faceH >= 0.10f &&
                            !TurretCoversFace())
                        {
                            var start = vertices.Count;
                            AddDiamondCorner(0.5f, 0.15f);
                            AddDiamondCorner(0.85f, 0.5f);
                            AddDiamondCorner(0.5f, 0.85f);
                            AddDiamondCorner(0.15f, 0.5f);
                            strips.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                        }
                    }

                    void AddBand(float bottom, float top, List<int> indices)
                    {
                        var start = vertices.Count;
                        AddCorner(0f, bottom);
                        AddCorner(1f, bottom);
                        AddCorner(1f, top);
                        AddCorner(0f, top);
                        indices.AddRange(new[] { start, start + 1, start + 2, start, start + 2, start + 3 });
                    }

                    void AddCorner(float u, float v)
                    {
                        vertices.Add(FacePoint(u, v));
                        uv.Add(new Vector2(u, v));
                    }

                    Vector3 FacePoint(float u, float v)
                    {
                        var point = corner + 2f * (right * u + up * v);
                        float roofBlend = (point.y + 1f) * 0.5f;
                        point.x *= Mathf.Lerp(1f, box.roof.x, roofBlend);
                        point.z = point.z * Mathf.Lerp(1f, box.roof.y, roofBlend) + box.roof.z * roofBlend;
                        return box.center + box.rotation * Vector3.Scale(point, box.size) * 0.5f;
                    }

                    void AddDiamondCorner(float u, float v)
                    {
                        vertices.Add(FacePoint(u, v) + normal * 0.004f);
                        uv.Add(new Vector2(u, v));
                    }

                    bool TurretCoversFace()
                    {
                        if (turretVertices == null) return false;
                        var a = FacePoint(0f, 0f) - turretOffset;
                        var b = FacePoint(1f, 0f) - turretOffset;
                        var c = FacePoint(1f, 1f) - turretOffset;
                        var d = FacePoint(0f, 1f) - turretOffset;
                        float abc = Vector3.Cross(b - a, c - a).magnitude;
                        float acd = Vector3.Cross(c - a, d - a).magnitude;
                        // Sample the actual face triangles, weighting by area for tapered hulls.
                        // The rule uses the authored mount pose so diamonds stay fixed as turrets turn.
                        const int subdivisions = 24;
                        float covered = abc * CoveredSamples(a, b, c) + acd * CoveredSamples(a, c, d);
                        return covered > (abc + acd) * (subdivisions * subdivisions * .5f);

                        int CoveredSamples(Vector3 origin, Vector3 second, Vector3 third)
                        {
                            var u = (second - origin) / subdivisions;
                            var v = (third - origin) / subdivisions;
                            int hits = 0;
                            for (int row = 0; row < subdivisions; row++)
                            for (int col = 0; col < subdivisions - row; col++)
                            {
                                var cell = origin + u * col + v * row;
                                if (HitsTurret(cell + (u + v) / 3f)) hits++;
                                if (row + col < subdivisions - 1 && HitsTurret(cell + (u + v) * (2f / 3f))) hits++;
                            }
                            return hits;
                        }

                        bool HitsTurret(Vector3 origin)
                        {
                            if (!turretBounds.IntersectRay(new Ray(origin, normal))) return false;
                            for (int i = 0; i < turretTriangles.Length; i += 3)
                            {
                                var p = turretVertices[turretTriangles[i]];
                                var u = turretVertices[turretTriangles[i + 1]] - p;
                                var v = turretVertices[turretTriangles[i + 2]] - p;
                                var cross = Vector3.Cross(normal, v);
                                float determinant = Vector3.Dot(u, cross);
                                if (Mathf.Abs(determinant) < 1e-8f) continue;
                                var fromVertex = origin - p;
                                float s = Vector3.Dot(fromVertex, cross) / determinant;
                                if (s < 0f || s > 1f) continue;
                                var offsetCross = Vector3.Cross(fromVertex, u);
                                float t = Vector3.Dot(normal, offsetCross) / determinant;
                                if (t >= 0f && s + t <= 1f && Vector3.Dot(v, offsetCross) / determinant > .0001f)
                                    return true;
                            }
                            return false;
                        }
                    }
                }
            }
            var mesh = new Mesh { name = name, subMeshCount = teamStrips ? 2 : 1 };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(textured, 0);
            if (teamStrips)
                mesh.SetTriangles(strips, 1);
            mesh.RecalculateNormals();
            return mesh;
        }
    }
}
