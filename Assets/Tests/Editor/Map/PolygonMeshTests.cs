using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.Presentation;
using NUnit.Framework;
using UnityEngine;

namespace HordeSimulator.Tests
{
    /// <summary>Building meshes: courtyards stay open, roofs never spill outside the footprint.</summary>
    public class PolygonMeshTests
    {
        private static float RoofArea(List<Vector3> v, List<Vector3> n, List<int> idx)
        {
            float a = 0f;
            for (int t = 0; t < idx.Count; t += 3)
            {
                if (n[idx[t]] != Vector3.up) continue;
                a += Mathf.Abs(Vector3.Cross(v[idx[t + 1]] - v[idx[t]], v[idx[t + 2]] - v[idx[t]]).y) * 0.5f;
            }
            return a;
        }

        private static Vector2[] Rect(float x0, float z0, float x1, float z1) =>
            new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };

        [Test]
        public void Courtyard_IsLeftOpen()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var i = new List<int>();
            var rings = new List<Vector2[]> { Rect(0, 0, 10, 10), Rect(3, 3, 7, 7) };
            Assert.IsTrue(PolygonMesh.AddPrism(v, n, i, rings, 2f, Vector2.zero));
            Assert.AreEqual(100f - 16f, RoofArea(v, n, i), 0.01f, "roof = block minus courtyard");
        }

        [Test]
        public void TwoOuterRings_EachGetsARoof()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var i = new List<int>();
            var rings = new List<Vector2[]> { Rect(0, 0, 4, 4), Rect(10, 0, 13, 3) };
            Assert.IsTrue(PolygonMesh.AddPrism(v, n, i, rings, 1f, Vector2.zero));
            Assert.AreEqual(16f + 9f, RoofArea(v, n, i), 0.01f);
        }

        [Test]
        public void LShape_RoofMatchesItsArea()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var i = new List<int>();
            var l = new[] { new Vector2(0, 0), new Vector2(6, 0), new Vector2(6, 2), new Vector2(2, 2), new Vector2(2, 6), new Vector2(0, 6) };
            Assert.IsTrue(PolygonMesh.AddPrism(v, n, i, l, 1f, Vector2.zero));
            Assert.AreEqual(20f, RoofArea(v, n, i), 0.01f);
        }

        [Test]
        public void Inspector_DescribesNameTypeAndHeight()
        {
            var city = new CityMap(8, 2.5f, 0, 0);
            city.Buildings.Add(new BuildingInfo
            {
                Id = 0, CellCount = 4, HeightMeters = 18f, Levels = 6, Kind = BuildingKind.Religious,
                Name = "Notre-Dame", Address = "Rue du Cloître 1", TypeTag = "cathedral"
            });
            var lines = BuildingInspector.Describe(city, 0, out string title);
            Assert.AreEqual("Notre-Dame", title);
            Assert.Contains(("Tür", "İbadethane (cathedral)"), lines);
            Assert.Contains(("Adres", "Rue du Cloître 1"), lines);
            Assert.Contains(("Yükseklik", "18 m · 6 kat"), lines);
        }
    }
}
