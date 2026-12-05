using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace HordeSimulator.War
{
    /// <summary>
    /// Low-poly soldiers built from boxes, colours in the vertices (drawn with the ink shader's vertex-colour
    /// mode): a tunic in the team colour, skin, steel, wood, a horse. Units are grid cells (2.5 m): a man is
    /// 0.7 cells (1.75 m) tall and faces +z. One mesh per team and look, drawn with GPU instancing.
    /// </summary>
    public static class SoldierMeshes
    {
        public enum Look
        {
            Shield = 0,
            SpearUp = 1,       // marching: spear upright
            SpearLevel = 2,    // holding the line / fighting: spear lowered to the front
            Archer = 3,
            Cavalry = 4,
            Fallen = 5,
            Militia = 6,       // townsfolk under arms: no helmet, an axe or a pitchfork
            Civilian = 7,      // the townsfolk (drawn by the crowd, not as soldiers)
            CivilianFallen = 8
        }

        public const int Looks = 9;

        private static readonly Color Skin = new Color(0.86f, 0.68f, 0.52f);
        private static readonly Color Steel = new Color(0.62f, 0.64f, 0.66f);
        private static readonly Color DarkSteel = new Color(0.36f, 0.37f, 0.4f);
        private static readonly Color Wood = new Color(0.48f, 0.33f, 0.2f);
        private static readonly Color Leather = new Color(0.4f, 0.27f, 0.17f);
        private static readonly Color Horse = new Color(0.42f, 0.28f, 0.18f);
        private static readonly Color HorseDark = new Color(0.22f, 0.15f, 0.1f);
        private static readonly Color Legs = new Color(0.3f, 0.26f, 0.22f);

        internal class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<Color> C = new List<Color>();
            public readonly List<int> I = new List<int>();

            /// <summary>A box: centre, size, rotation (degrees, applied before placing), colour.</summary>
            public void Box(Vector3 c, Vector3 size, Vector3 euler, Color col)
            {
                var q = Quaternion.Euler(euler);
                var h = size * 0.5f;
                // six faces: normal, then two axes spanning the face
                var faces = new[]
                {
                    (Vector3.right, Vector3.forward, Vector3.up), (Vector3.left, Vector3.back, Vector3.up),
                    (Vector3.up, Vector3.right, Vector3.forward), (Vector3.down, Vector3.right, Vector3.back),
                    (Vector3.forward, Vector3.left, Vector3.up), (Vector3.back, Vector3.right, Vector3.up)
                };
                foreach (var (n, u, w) in faces)
                {
                    var nn = Vector3.Scale(n, h);
                    var uu = Vector3.Scale(u, h);
                    var ww = Vector3.Scale(w, h);
                    int s = V.Count;
                    V.Add(c + q * (nn - uu - ww));
                    V.Add(c + q * (nn + uu - ww));
                    V.Add(c + q * (nn + uu + ww));
                    V.Add(c + q * (nn - uu + ww));
                    var rn = q * n;
                    for (int k = 0; k < 4; k++) { N.Add(rn); C.Add(col); }
                    // Unity's front face: Cross(b - a, c - a) points out of it
                    bool flip = Vector3.Dot(Vector3.Cross(V[s + 1] - V[s], V[s + 2] - V[s]), rn) < 0f;
                    if (!flip) { I.Add(s); I.Add(s + 1); I.Add(s + 2); I.Add(s); I.Add(s + 2); I.Add(s + 3); }
                    else { I.Add(s); I.Add(s + 2); I.Add(s + 1); I.Add(s); I.Add(s + 3); I.Add(s + 2); }
                }
            }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name, indexFormat = V.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetColors(C);
                m.SetTriangles(I, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>A man on foot: legs, tunic in the team colour, head and helmet. Returns the shoulder height.</summary>
        private static void Man(Builder b, Color tunic, float y0 = 0f)
        {
            b.Box(new Vector3(-0.045f, y0 + 0.16f, 0f), new Vector3(0.07f, 0.32f, 0.08f), Vector3.zero, Legs);
            b.Box(new Vector3(0.045f, y0 + 0.16f, 0f), new Vector3(0.07f, 0.32f, 0.08f), Vector3.zero, Legs);
            b.Box(new Vector3(0f, y0 + 0.45f, 0f), new Vector3(0.22f, 0.27f, 0.13f), Vector3.zero, tunic);
            b.Box(new Vector3(0f, y0 + 0.33f, 0f), new Vector3(0.23f, 0.04f, 0.14f), Vector3.zero, Leather); // belt
            b.Box(new Vector3(0f, y0 + 0.64f, 0f), new Vector3(0.11f, 0.11f, 0.11f), Vector3.zero, Skin);
            b.Box(new Vector3(0f, y0 + 0.7f, 0f), new Vector3(0.13f, 0.05f, 0.13f), Vector3.zero, Steel);   // helmet
            // a crest in the coat's colour along the helmet: seen from above (the battle's camera) the man reads as
            // his side's colour, not as the grey of his helmet
            b.Box(new Vector3(0f, y0 + 0.745f, -0.01f), new Vector3(0.06f, 0.05f, 0.15f), Vector3.zero, tunic);
        }

        /// <summary>A townsman: like a soldier, but a cap of cloth instead of a helmet and a long coat.</summary>
        private static void Townsman(Builder b, Color coat)
        {
            b.Box(new Vector3(-0.045f, 0.16f, 0f), new Vector3(0.07f, 0.32f, 0.08f), Vector3.zero, Legs);
            b.Box(new Vector3(0.045f, 0.16f, 0f), new Vector3(0.07f, 0.32f, 0.08f), Vector3.zero, Legs);
            b.Box(new Vector3(0f, 0.42f, 0f), new Vector3(0.22f, 0.34f, 0.13f), Vector3.zero, coat);
            b.Box(new Vector3(0f, 0.64f, 0f), new Vector3(0.11f, 0.11f, 0.11f), Vector3.zero, Skin);
            b.Box(new Vector3(0f, 0.71f, -0.01f), new Vector3(0.12f, 0.04f, 0.13f), Vector3.zero, Leather); // cap
        }

        /// <summary>
        /// A battering ram's shed, facing +z, centred on the origin: a wheeled frame ~2.8 cells (7 m) long under
        /// a pitched roof of hides, a strip of the team colour along the ridge. The log is a mesh of its own.
        /// </summary>
        public static Mesh CreateRamShed(Color team)
        {
            var b = new Builder();
            const float len = 2.8f, wid = 1.1f, eave = 0.75f, ridge = 1.25f;
            // wheels
            for (int k = 0; k < 6; k++)
            {
                float x = k % 2 == 0 ? -wid * 0.5f - 0.04f : wid * 0.5f + 0.04f;
                float z = (k / 2 - 1) * len * 0.36f;
                b.Box(new Vector3(x, 0.17f, z), new Vector3(0.07f, 0.34f, 0.34f), Vector3.zero, Color.Lerp(Wood, Color.black, 0.25f));
            }
            // frame and posts
            b.Box(new Vector3(-wid * 0.5f, 0.3f, 0f), new Vector3(0.1f, 0.1f, len), Vector3.zero, Wood);
            b.Box(new Vector3(wid * 0.5f, 0.3f, 0f), new Vector3(0.1f, 0.1f, len), Vector3.zero, Wood);
            for (int k = 0; k < 4; k++)
            {
                float z = -len * 0.5f + 0.05f + k * (len - 0.1f) / 3f;
                b.Box(new Vector3(-wid * 0.5f, eave * 0.5f + 0.15f, z), new Vector3(0.08f, eave, 0.08f), Vector3.zero, Wood);
                b.Box(new Vector3(wid * 0.5f, eave * 0.5f + 0.15f, z), new Vector3(0.08f, eave, 0.08f), Vector3.zero, Wood);
            }
            // pitched roof: two slabs meeting at the ridge, hides darker at the eaves
            float run = wid * 0.5f + 0.12f, rise = ridge - eave;
            float slope = Mathf.Sqrt(run * run + rise * rise);
            float ang = Mathf.Atan2(rise, run) * Mathf.Rad2Deg;
            var hide = new Color(0.55f, 0.42f, 0.3f);
            b.Box(new Vector3(-run * 0.5f, eave + 0.15f + rise * 0.5f, 0f), new Vector3(slope, 0.07f, len + 0.2f), new Vector3(0f, 0f, ang), hide);
            b.Box(new Vector3(run * 0.5f, eave + 0.15f + rise * 0.5f, 0f), new Vector3(slope, 0.07f, len + 0.2f), new Vector3(0f, 0f, -ang), hide);
            b.Box(new Vector3(0f, ridge + 0.17f, 0f), new Vector3(0.14f, 0.06f, len + 0.24f), Vector3.zero, team);
            // the log's chains from the ridge beam
            b.Box(new Vector3(0f, (ridge + 0.55f) * 0.5f + 0.1f, len * 0.25f), new Vector3(0.03f, ridge - 0.55f, 0.03f), Vector3.zero, DarkSteel);
            b.Box(new Vector3(0f, (ridge + 0.55f) * 0.5f + 0.1f, -len * 0.25f), new Vector3(0.03f, ridge - 0.55f, 0.03f), Vector3.zero, DarkSteel);
            return b.Build("RamShed");
        }

        /// <summary>The ram's log, hung under the shed (+z forward, the iron head out in front).</summary>
        public static Mesh CreateRamLog()
        {
            var b = new Builder();
            b.Box(new Vector3(0f, 0.55f, 0.2f), new Vector3(0.2f, 0.2f, 3.2f), Vector3.zero, new Color(0.42f, 0.29f, 0.18f));
            b.Box(new Vector3(0f, 0.55f, 1.85f), new Vector3(0.28f, 0.28f, 0.22f), Vector3.zero, DarkSteel);
            b.Box(new Vector3(0f, 0.55f, 0.9f), new Vector3(0.23f, 0.23f, 0.05f), Vector3.zero, DarkSteel);
            b.Box(new Vector3(0f, 0.55f, -0.6f), new Vector3(0.23f, 0.23f, 0.05f), Vector3.zero, DarkSteel);
            return b.Build("RamLog");
        }

        /// <summary>
        /// A siege tower, front (+z) to the wall, centred on the origin: a wheeled frame of planks ~1.8 cells square
        /// and 3.8 tall (above a 2.8 wall), hides hung on the front against fire, a fighting top, the team's banner.
        /// The bridge is a mesh of its own (it comes down when the tower docks).
        /// </summary>
        public static Mesh CreateSiegeTower(Color team)
        {
            var b = new Builder();
            const float half = 0.9f, top = 3.8f;
            var plank = new Color(0.5f, 0.36f, 0.22f);
            var dark = Color.Lerp(plank, Color.black, 0.3f);
            var hide = new Color(0.55f, 0.42f, 0.3f);
            for (int k = 0; k < 4; k++)
            {
                float x = k % 2 == 0 ? -half - 0.05f : half + 0.05f, z = k < 2 ? 0.55f : -0.55f;
                b.Box(new Vector3(x, 0.22f, z), new Vector3(0.09f, 0.44f, 0.44f), Vector3.zero, dark);
            }
            // corner posts and storeys
            for (int k = 0; k < 4; k++)
            {
                float x = k % 2 == 0 ? -half : half, z = k < 2 ? half : -half;
                b.Box(new Vector3(x, top * 0.5f + 0.2f, z), new Vector3(0.14f, top, 0.14f), Vector3.zero, dark);
            }
            for (int f = 0; f < 3; f++)
            {
                float y = 0.5f + f * 1.15f;
                b.Box(new Vector3(0f, y + 0.5f, -half), new Vector3(half * 2f, 1.05f, 0.08f), Vector3.zero, plank);       // back
                b.Box(new Vector3(-half, y + 0.5f, 0f), new Vector3(0.08f, 1.05f, half * 2f), Vector3.zero, plank);       // sides
                b.Box(new Vector3(half, y + 0.5f, 0f), new Vector3(0.08f, 1.05f, half * 2f), Vector3.zero, plank);
                b.Box(new Vector3(0f, y + 0.5f, half), new Vector3(half * 2f, 1.05f, 0.1f), Vector3.zero, hide);          // front, hides
                b.Box(new Vector3(0f, y + 1.04f, 0f), new Vector3(half * 2f, 0.05f, half * 2f), Vector3.zero, dark);     // floor line
            }
            // the fighting top: a parapet with gaps, a pole and the banner
            for (int k = 0; k < 4; k++)
            {
                float a = -half + 0.25f + k * (half * 2f - 0.5f) / 3f;
                b.Box(new Vector3(a, top + 0.35f, -half), new Vector3(0.28f, 0.4f, 0.08f), Vector3.zero, plank);
                b.Box(new Vector3(-half, top + 0.35f, a), new Vector3(0.08f, 0.4f, 0.28f), Vector3.zero, plank);
                b.Box(new Vector3(half, top + 0.35f, a), new Vector3(0.08f, 0.4f, 0.28f), Vector3.zero, plank);
            }
            b.Box(new Vector3(-half + 0.1f, top + 1.0f, -half + 0.1f), new Vector3(0.05f, 1.6f, 0.05f), Vector3.zero, dark);
            b.Box(new Vector3(-half + 0.45f, top + 1.5f, -half + 0.1f), new Vector3(0.65f, 0.45f, 0.03f), Vector3.zero, team);
            return b.Build("SiegeTower");
        }

        /// <summary>The tower's bridge: a plank deck 1 cell long (+z), hinged at its back edge (the origin).</summary>
        public static Mesh CreateBridge()
        {
            var b = new Builder();
            var plank = new Color(0.52f, 0.38f, 0.24f);
            b.Box(new Vector3(0f, 0f, 0.5f), new Vector3(1.5f, 0.08f, 1f), Vector3.zero, plank);
            b.Box(new Vector3(-0.72f, 0.06f, 0.5f), new Vector3(0.06f, 0.06f, 1f), Vector3.zero, Color.Lerp(plank, Color.black, 0.3f));
            b.Box(new Vector3(0.72f, 0.06f, 0.5f), new Vector3(0.06f, 0.06f, 1f), Vector3.zero, Color.Lerp(plank, Color.black, 0.3f));
            return b.Build("TowerBridge");
        }

        /// <summary>A counterweight catapult's frame, facing +z (it throws forward), centred on the origin.</summary>
        public static Mesh CreateCatapultFrame(Color team)
        {
            var b = new Builder();
            var timber = new Color(0.46f, 0.32f, 0.2f);
            var dark = Color.Lerp(timber, Color.black, 0.3f);
            b.Box(new Vector3(-0.45f, 0.1f, 0f), new Vector3(0.14f, 0.14f, 2.2f), Vector3.zero, dark);   // skids
            b.Box(new Vector3(0.45f, 0.1f, 0f), new Vector3(0.14f, 0.14f, 2.2f), Vector3.zero, dark);
            for (int k = -1; k <= 1; k += 2)
            {
                b.Box(new Vector3(-0.45f, 0.1f, k * 0.9f), new Vector3(1.0f, 0.12f, 0.12f), Vector3.zero, dark);
                // A-frames up to the axle
                b.Box(new Vector3(k * 0.45f, 0.95f, 0.35f), new Vector3(0.12f, 1.8f, 0.12f), new Vector3(-20f, 0f, 0f), timber);
                b.Box(new Vector3(k * 0.45f, 0.95f, -0.35f), new Vector3(0.12f, 1.8f, 0.12f), new Vector3(20f, 0f, 0f), timber);
            }
            b.Box(new Vector3(0f, 1.8f, 0f), new Vector3(1.05f, 0.1f, 0.1f), Vector3.zero, DarkSteel);   // axle
            b.Box(new Vector3(0f, 0.3f, -0.8f), new Vector3(0.6f, 0.12f, 0.5f), Vector3.zero, timber);   // winch
            b.Box(new Vector3(0.5f, 0.6f, -0.95f), new Vector3(0.04f, 0.8f, 0.04f), Vector3.zero, dark);
            b.Box(new Vector3(0.5f, 1.05f, -0.95f), new Vector3(0.03f, 0.25f, 0.35f), Vector3.zero, team);   // pennant
            return b.Build("CatapultFrame");
        }

        /// <summary>The catapult's beam with its counterweight box, pivoting at the origin (the axle), long arm to +z.</summary>
        public static Mesh CreateCatapultArm()
        {
            var b = new Builder();
            var timber = new Color(0.42f, 0.29f, 0.18f);
            b.Box(new Vector3(0f, 0f, 0.9f), new Vector3(0.12f, 0.12f, 2.6f), Vector3.zero, timber);
            b.Box(new Vector3(0f, -0.3f, -0.45f), new Vector3(0.55f, 0.55f, 0.5f), Vector3.zero, new Color(0.38f, 0.37f, 0.36f)); // weight
            b.Box(new Vector3(0f, -0.05f, 2.2f), new Vector3(0.18f, 0.12f, 0.18f), Vector3.zero, Leather);  // sling
            return b.Build("CatapultArm");
        }

        /// <summary>A small gold five-pointed star (in the XY plane, both faces), for the commander.</summary>
        public static Mesh CreateStar()
        {
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var c = new List<Color>();
            var idx = new List<int>();
            var gold = new Color(1f, 0.82f, 0.15f);
            const float outer = 0.16f, inner = 0.065f, depth = 0.025f;
            for (int side = 0; side < 2; side++)
            {
                float z = side == 0 ? -depth : depth;
                var normal = side == 0 ? Vector3.back : Vector3.forward;
                int centre = v.Count;
                v.Add(new Vector3(0f, 0f, z));
                n.Add(normal);
                c.Add(gold);
                for (int k = 0; k < 10; k++)
                {
                    float a = Mathf.PI * 0.5f + k * Mathf.PI / 5f;
                    float rad = k % 2 == 0 ? outer : inner;
                    v.Add(new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, z));
                    n.Add(normal);
                    c.Add(gold);
                }
                for (int k = 0; k < 10; k++)
                {
                    int a0 = centre + 1 + k, a1 = centre + 1 + (k + 1) % 10;
                    if (side == 0) { idx.Add(centre); idx.Add(a0); idx.Add(a1); }
                    else { idx.Add(centre); idx.Add(a1); idx.Add(a0); }
                }
            }
            var m = new Mesh { name = "CommanderStar" };
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetColors(c);
            m.SetTriangles(idx, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A stone in flight.</summary>
        public static Mesh CreateStone()
        {
            var b = new Builder();
            var c = new Color(0.45f, 0.43f, 0.4f);
            b.Box(Vector3.zero, new Vector3(0.45f, 0.42f, 0.48f), new Vector3(20f, 35f, 10f), c);
            return b.Build("Stone");
        }

        public static Mesh Create(Look look, Color team)
        {
            var b = new Builder();
            var shieldCol = Color.Lerp(team, Color.black, 0.25f);
            switch (look)
            {
                case Look.Shield:
                    Man(b, team);
                    b.Box(new Vector3(-0.07f, 0.42f, 0.1f), new Vector3(0.26f, 0.34f, 0.03f), new Vector3(0f, -12f, 0f), shieldCol);
                    b.Box(new Vector3(-0.07f, 0.42f, 0.118f), new Vector3(0.05f, 0.05f, 0.02f), new Vector3(0f, -12f, 0f), Steel); // boss
                    b.Box(new Vector3(0.14f, 0.42f, 0.08f), new Vector3(0.025f, 0.025f, 0.3f), new Vector3(-35f, 0f, 0f), Steel);   // sword
                    break;
                case Look.SpearUp:
                    Man(b, team);
                    b.Box(new Vector3(0.13f, 0.62f, 0.04f), new Vector3(0.025f, 1.1f, 0.025f), Vector3.zero, Wood);
                    b.Box(new Vector3(0.13f, 1.2f, 0.04f), new Vector3(0.04f, 0.09f, 0.025f), Vector3.zero, Steel);
                    b.Box(new Vector3(-0.12f, 0.44f, 0.05f), new Vector3(0.04f, 0.2f, 0.14f), Vector3.zero, shieldCol); // small buckler
                    break;
                case Look.SpearLevel:
                    Man(b, team);
                    b.Box(new Vector3(0.1f, 0.47f, 0.42f), new Vector3(0.025f, 0.025f, 1.2f), Vector3.zero, Wood);
                    b.Box(new Vector3(0.1f, 0.47f, 1.05f), new Vector3(0.025f, 0.04f, 0.09f), Vector3.zero, Steel);
                    b.Box(new Vector3(-0.12f, 0.44f, 0.05f), new Vector3(0.04f, 0.2f, 0.14f), Vector3.zero, shieldCol);
                    break;
                case Look.Archer:
                    Man(b, Color.Lerp(team, new Color(0.55f, 0.5f, 0.35f), 0.35f)); // lighter, earthier coat
                    // bow: three staves bent around the left hand, and the string
                    b.Box(new Vector3(-0.12f, 0.5f, 0.12f), new Vector3(0.02f, 0.22f, 0.02f), Vector3.zero, Wood);
                    b.Box(new Vector3(-0.12f, 0.68f, 0.09f), new Vector3(0.02f, 0.18f, 0.02f), new Vector3(-25f, 0f, 0f), Wood);
                    b.Box(new Vector3(-0.12f, 0.32f, 0.09f), new Vector3(0.02f, 0.18f, 0.02f), new Vector3(25f, 0f, 0f), Wood);
                    b.Box(new Vector3(-0.12f, 0.5f, 0.06f), new Vector3(0.006f, 0.56f, 0.006f), Vector3.zero, new Color(0.85f, 0.82f, 0.75f));
                    b.Box(new Vector3(0.06f, 0.52f, -0.1f), new Vector3(0.07f, 0.26f, 0.07f), new Vector3(15f, 0f, 0f), Leather); // quiver
                    b.Box(new Vector3(0.06f, 0.67f, -0.12f), new Vector3(0.05f, 0.06f, 0.05f), new Vector3(15f, 0f, 0f), new Color(0.9f, 0.88f, 0.8f)); // fletchings
                    break;
                case Look.Cavalry:
                    // horse
                    b.Box(new Vector3(0f, 0.42f, 0f), new Vector3(0.24f, 0.24f, 0.62f), Vector3.zero, Horse);
                    for (int k = 0; k < 4; k++)
                    {
                        float x = k % 2 == 0 ? -0.08f : 0.08f, z = k < 2 ? 0.22f : -0.22f;
                        b.Box(new Vector3(x, 0.15f, z), new Vector3(0.06f, 0.32f, 0.07f), Vector3.zero, HorseDark);
                    }
                    b.Box(new Vector3(0f, 0.6f, 0.33f), new Vector3(0.11f, 0.24f, 0.12f), new Vector3(30f, 0f, 0f), Horse);   // neck
                    b.Box(new Vector3(0f, 0.7f, 0.45f), new Vector3(0.1f, 0.1f, 0.22f), new Vector3(20f, 0f, 0f), Horse);     // head
                    b.Box(new Vector3(0f, 0.66f, 0.27f), new Vector3(0.03f, 0.2f, 0.16f), new Vector3(30f, 0f, 0f), HorseDark); // mane
                    b.Box(new Vector3(0f, 0.45f, -0.34f), new Vector3(0.04f, 0.18f, 0.05f), new Vector3(-30f, 0f, 0f), HorseDark); // tail
                    b.Box(new Vector3(0f, 0.55f, 0f), new Vector3(0.26f, 0.03f, 0.3f), Vector3.zero, team);                     // saddle cloth
                    // rider
                    b.Box(new Vector3(0f, 0.72f, 0f), new Vector3(0.2f, 0.25f, 0.12f), Vector3.zero, team);
                    b.Box(new Vector3(-0.1f, 0.56f, 0.02f), new Vector3(0.05f, 0.2f, 0.08f), Vector3.zero, Legs);
                    b.Box(new Vector3(0.1f, 0.56f, 0.02f), new Vector3(0.05f, 0.2f, 0.08f), Vector3.zero, Legs);
                    b.Box(new Vector3(0f, 0.91f, 0f), new Vector3(0.1f, 0.1f, 0.1f), Vector3.zero, Skin);
                    b.Box(new Vector3(0f, 0.97f, 0f), new Vector3(0.12f, 0.05f, 0.12f), Vector3.zero, Steel);
                    b.Box(new Vector3(0.13f, 0.78f, 0.2f), new Vector3(0.02f, 0.02f, 0.34f), new Vector3(-20f, 0f, 0f), Steel); // sword
                    b.Box(new Vector3(-0.13f, 0.7f, 0.05f), new Vector3(0.03f, 0.22f, 0.16f), Vector3.zero, shieldCol);        // kite shield
                    break;
                case Look.Militia:
                {
                    var coat = Color.Lerp(team, new Color(0.45f, 0.34f, 0.22f), 0.6f); // their own clothes, a band of the colour
                    Townsman(b, coat);
                    b.Box(new Vector3(0f, 0.53f, 0f), new Vector3(0.23f, 0.04f, 0.14f), Vector3.zero, team);         // armband / sash
                    b.Box(new Vector3(0.13f, 0.5f, 0.1f), new Vector3(0.025f, 0.6f, 0.025f), new Vector3(-20f, 0f, 0f), Wood); // haft
                    b.Box(new Vector3(0.13f, 0.78f, 0.2f), new Vector3(0.02f, 0.1f, 0.12f), new Vector3(-20f, 0f, 0f), DarkSteel); // axe head
                    break;
                }
                case Look.Civilian:
                    Townsman(b, new Color(0.6f, 0.52f, 0.4f));
                    break;
                case Look.CivilianFallen:
                    b.Box(new Vector3(0f, 0.04f, 0f), new Vector3(0.2f, 0.08f, 0.42f), Vector3.zero, new Color(0.42f, 0.36f, 0.28f));
                    b.Box(new Vector3(0f, 0.05f, 0.25f), new Vector3(0.1f, 0.08f, 0.1f), Vector3.zero, Color.Lerp(Skin, Color.black, 0.3f));
                    break;
                case Look.Fallen:
                    // a body on the ground and a dropped weapon
                    b.Box(new Vector3(0f, 0.04f, 0f), new Vector3(0.2f, 0.08f, 0.42f), new Vector3(0f, 0f, 0f), Color.Lerp(team, Color.black, 0.45f));
                    b.Box(new Vector3(0f, 0.05f, 0.25f), new Vector3(0.1f, 0.08f, 0.1f), Vector3.zero, Color.Lerp(Skin, Color.black, 0.3f));
                    b.Box(new Vector3(0.14f, 0.02f, 0.05f), new Vector3(0.02f, 0.02f, 0.4f), new Vector3(0f, 25f, 0f), DarkSteel);
                    break;
            }
            return b.Build($"Soldier_{look}");
        }
    }
}
