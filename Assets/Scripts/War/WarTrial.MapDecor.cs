using System;
using System.Collections.Generic;
using System.IO;
using HordeSimulator.Map;
using Unity.Mathematics;
using UnityEngine;

namespace HordeSimulator.War
{
    /// <summary>One tree or bush placed on a map (map cells).</summary>
    [Serializable]
    public struct DecorProp
    {
        public byte kind;   // 0 tree, 1 bush
        public float x, z, yaw, scale;
    }

    /// <summary>A field drawn on a map: a rectangle of strips of one crop (map cells).</summary>
    [Serializable]
    public struct DecorField
    {
        public float x0, z0, x1, z1;
        public byte crop;   // 0 wheat, 1 barley, 2 ploughed earth
    }

    /// <summary>
    /// What a person put on a map by hand (the map editor, F2 in the battle trial): trees, bushes, fields, and the
    /// buildings taken away or kept (by OpenStreetMap id). Saved per map next to its data:
    /// StreamingAssets/Maps/&lt;id&gt;.decor.json. A map with this file uses it instead of the generated country.
    /// </summary>
    [Serializable]
    public class MapDecor
    {
        public List<DecorProp> props = new List<DecorProp>();
        public List<DecorField> fields = new List<DecorField>();
        public List<long> hidden = new List<long>();  // buildings taken away
        public List<long> shown = new List<long>();   // buildings kept (the automatic clearing would take them)
    }

    public partial class WarTrial
    {
        private MapDecor _decor;
        private string _decorId;

        /// <summary>The bundled map this city is (by its centre), else an id from the coordinates.</summary>
        private string MapId()
        {
            foreach (var e in BundledMaps.List())
                if (math.abs(e.Lat - _city.CenterLat) < 0.003 && math.abs(e.Lon - _city.CenterLon) < 0.003) return e.Id;
            return $"custom_{_city.CenterLat:0.0000}_{_city.CenterLon:0.0000}".Replace(',', '.');
        }

        private string DecorPath(string id) => Path.Combine(BundledMaps.Directory, id + ".decor.json");

        /// <summary>The map's hand-made decor, if it has one (null if not).</summary>
        private void LoadDecor()
        {
            _decorId = MapId();
            _decor = null;
            try
            {
                var path = DecorPath(_decorId);
                if (File.Exists(path)) _decor = JsonUtility.FromJson<MapDecor>(File.ReadAllText(path));
            }
            catch (Exception e)
            {
                Debug.LogWarning("Harita süslemesi okunamadı: " + e.Message);
                _decor = null;
            }
        }

        private bool SaveDecor()
        {
            if (_decor == null) return false;
            try
            {
                Directory.CreateDirectory(BundledMaps.Directory);
                File.WriteAllText(DecorPath(_decorId), JsonUtility.ToJson(_decor, true));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Harita süslemesi kaydedilemedi: " + e.Message);
                return false;
            }
        }

        /// <summary>The decor's say on a building: taken away (true), kept (false), or nothing (null).</summary>
        private bool? DecorHides(int building)
        {
            if (_decor == null || building < 0 || building >= _city.Buildings.Count) return null;
            long id = _city.Buildings[building].OsmId;
            if (_decor.hidden.Contains(id)) return true;
            if (_decor.shown.Contains(id)) return false;
            return null;
        }
    }
}
