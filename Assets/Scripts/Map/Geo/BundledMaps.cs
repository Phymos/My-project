using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace HordeSimulator.Map
{
    /// <summary>A bundled city. <see cref="Size"/>: map side in cells (larger for walled towns whose walls outgrow the default).</summary>
    public record BundledMapEntry(string Id, string NameTr, double Lat, double Lon, int Size = CityMapService.MapSize);

    /// <summary>StreamingAssets/Maps altındaki hazır şehir verileri.</summary>
    public static class BundledMaps
    {
        /// <summary>Ana iş parçacığında okunmalı; sonuç iş parçacıkları arasında paylaşılabilir.</summary>
        public static string Directory { get { return Path.Combine(Application.streamingAssetsPath, "Maps"); } }

        public static IReadOnlyList<BundledMapEntry> List()
        {
            return List(Directory);
        }

        public static IReadOnlyList<BundledMapEntry> List(string directory)
        {
            var list = new List<BundledMapEntry>();
            string path = Path.Combine(directory, "index.json");
            if (!File.Exists(path)) return list;
            var arr = JArray.Parse(File.ReadAllText(path));
            foreach (var e in arr)
                list.Add(new BundledMapEntry((string)e["id"], (string)e["nameTr"], (double)e["lat"], (double)e["lon"],
                    e["size"] != null ? (int)e["size"] : CityMapService.MapSize));
            return list;
        }

        public static string LoadJson(string id)
        {
            return LoadJson(Directory, id);
        }

        public static string LoadJson(string directory, string id)
        {
            return File.ReadAllText(Path.Combine(directory, id + ".json"));
        }
    }
}
