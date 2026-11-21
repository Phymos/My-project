using System.Collections.Generic;
using HordeSimulator.ECS;
using HordeSimulator.Map;
using UnityEngine;

namespace HordeSimulator.Presentation
{
    /// <summary>
    /// Clicked building: picks it under the mouse (ray through the drawn block heights), outlines its roof and
    /// describes it for the HUD panel (OSM name / address / type / height, and its role in the AI's defense:
    /// shelter with how many civilians inside, archer building, health, attackers).
    /// </summary>
    public sealed class BuildingInspector
    {
        public int Selected { get; private set; } = -1;

        private CityMap _city;
        private Vector2Int _windowMin;
        private LineRenderer _outline;

        public void Select(int building)
        {
            Selected = building;
            _city = HordeBridge.CurrentCity;
            RebuildOutline();
        }

        public void Clear()
        {
            Selected = -1;
            if (_outline != null) _outline.gameObject.SetActive(false);
        }

        /// <summary>Call every frame: drops the selection when the city changes, follows the window when it moves.</summary>
        public void Refresh()
        {
            if (Selected < 0) return;
            var city = HordeBridge.CurrentCity;
            if (city == null || city != _city || Selected >= city.Buildings.Count) { Clear(); return; }
            var w = HordeBridge.MapState.WindowMin;
            if (w.x != _windowMin.x || w.y != _windowMin.y) RebuildOutline();
        }

        public void Destroy()
        {
            if (_outline != null) Object.Destroy(_outline.gameObject);
        }

        /// <summary>Building under a screen point, or false. Walks the camera ray and stops at the first block it enters.</summary>
        public static bool Pick(Camera cam, Vector2 screenPos, out int building)
        {
            building = -1;
            var city = HordeBridge.CurrentCity;
            if (cam == null || city == null || city.BuildingByCell == null) return false;
            var ray = cam.ScreenPointToRay(screenPos);
            if (ray.direction.y > -1e-4f) return false;
            var wmin = HordeBridge.MapState.WindowMin;
            var plaza = GroundOverlayView.PlazaRect(HordeBridge.CurrentSite);
            const float Top = 7f; // CityView clamps drawn heights to 6 cells
            float t0 = ray.origin.y > Top ? (ray.origin.y - Top) / -ray.direction.y : 0f;
            float t1 = ray.origin.y / -ray.direction.y;
            for (float t = t0; t <= t1; t += 0.2f)
            {
                var p = ray.GetPoint(t);
                int x = Mathf.FloorToInt(p.x) + wmin.x, z = Mathf.FloorToInt(p.z) + wmin.y;
                if (!city.InBounds(x, z) || (plaza.width > 0 && plaza.Contains(new Vector2Int(x, z)))) continue;
                int b = city.BuildingByCell[z * city.Size + x];
                if (b < 0 || b >= city.Buildings.Count) continue;
                if (p.y <= CityView.HeightCells(city.Buildings[b], city.MetersPerCell) + 0.05f)
                {
                    building = b;
                    return true;
                }
            }
            return false;
        }

        public static string KindName(BuildingKind k) => k switch
        {
            BuildingKind.Residential => "Konut",
            BuildingKind.Commercial => "Ticari",
            BuildingKind.Religious => "İbadethane",
            BuildingKind.School => "Okul",
            BuildingKind.Hospital => "Hastane",
            BuildingKind.Industrial => "Sanayi",
            _ => "Bina"
        };

        /// <summary>Title and (label, value) lines for the panel.</summary>
        public static List<(string, string)> Describe(CityMap city, int id, out string title)
        {
            var info = city.Buildings[id];
            var lines = new List<(string, string)>();
            title = !string.IsNullOrEmpty(info.Name) ? info.Name : !string.IsNullOrEmpty(info.Address) ? info.Address : KindName(info.Kind);

            string type = KindName(info.Kind);
            if (!string.IsNullOrEmpty(info.TypeTag) && info.TypeTag != "yes") type += $" ({info.TypeTag})";
            lines.Add(("Tür", type));
            if (!string.IsNullOrEmpty(info.Name) && !string.IsNullOrEmpty(info.Address)) lines.Add(("Adres", info.Address));
            string height = $"{info.HeightMeters:0} m";
            if (info.Levels > 0) height += $" · {info.Levels} kat";
            lines.Add(("Yükseklik", height));
            float m2 = info.CellCount * city.MetersPerCell * city.MetersPerCell;
            lines.Add(("Taban alanı", $"{m2:N0} m²"));

            var plan = CityDefensePlanner.LastPlan;
            if (plan == null || !HordeBridge.IsReady) return lines;
            int s = -1;
            for (int i = 0; i < plan.Structures.Count; i++)
                if (plan.Structures[i].BuildingId == id) { s = i; break; }
            var segments = HordeBridge.Segments;
            if (s >= 0 && s < segments.Length)
            {
                var seg = segments[s];
                lines.Add(("Savunma", seg.Kind switch
                {
                    SegmentKind.SafeZone => "Sığınak",
                    SegmentKind.Garrison => "Okçulu bina",
                    SegmentKind.Barricade => "Barikat",
                    _ => seg.Kind.ToString()
                }));
                lines.Add(("Durum", seg.Destroyed != 0 ? "Yıkıldı" : $"%{seg.HealthFraction * 100f:0} sağlam"));
                if (seg.Kind == SegmentKind.SafeZone)
                    lines.Add(("İçeride", seg.Destroyed != 0 ? "boşaldı" : $"{seg.Occupants:N0} vatandaş"));
                if (plan.Structures[s].Archers > 0) lines.Add(("Okçu", plan.Structures[s].Archers.ToString()));
                if (seg.AttackersNow > 0) lines.Add(("Saldıran", $"{seg.AttackersNow:N0} birim"));
            }
            else if (plan.DistrictBuildings.Contains(id))
                lines.Add(("Savunma", "Güvenli bölgede (korunmuyor)"));
            else
                lines.Add(("Savunma", "Yok"));
            return lines;
        }

        private void RebuildOutline()
        {
            if (Selected < 0 || _city == null) return;
            var info = _city.Buildings[Selected];
            var w = HordeBridge.MapState.WindowMin;
            _windowMin = new Vector2Int(w.x, w.y);
            if (info.Shape == null || info.Shape.Count == 0 || info.Shape[0].Length < 3)
            {
                if (_outline != null) _outline.gameObject.SetActive(false);
                return;
            }
            if (_outline == null)
            {
                var go = new GameObject("BuildingOutline");
                _outline = go.AddComponent<LineRenderer>();
                _outline.useWorldSpace = true;
                _outline.loop = true;
                _outline.widthMultiplier = 0.25f;
                _outline.numCornerVertices = 2;
                _outline.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _outline.receiveShadows = false;
                _outline.sharedMaterial = MaterialFactory.Unlit(new Color(1f, 0.85f, 0.25f));
            }
            var ring = info.Shape[0];
            int n = ring.Length;
            if (n > 1 && (ring[0] - ring[n - 1]).sqrMagnitude < 1e-6f) n--;
            float y = CityView.HeightCells(info, _city.MetersPerCell) + 0.08f;
            _outline.positionCount = n;
            for (int i = 0; i < n; i++)
                _outline.SetPosition(i, new Vector3(ring[i].x - _windowMin.x, y, ring[i].y - _windowMin.y));
            _outline.gameObject.SetActive(true);
        }
    }
}
