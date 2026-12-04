using System.Collections.Generic;
using HordeSimulator.Map;
using HordeSimulator.Presentation;

namespace HordeSimulator.War
{
    /// <summary>
    /// The country outside a walled town as it would have been: the modern buildings OpenStreetMap has out there
    /// (suburbs, works, flats) are taken away for the battle, their ground open fields; only small houses close
    /// under the walls stay (the suburb by the gates). The first step of making a historical map from a modern one.
    /// Numbers here.
    /// </summary>
    public partial class WarTrial
    {
        /// <summary>Houses outside the walls this near them (cells) stay, if small: the suburb under the walls.</summary>
        private const int SuburbReach = 18;
        /// <summary>... and no larger than this (cells): a cottage or a barn, not a works.</summary>
        private const int SuburbMaxCells = 60;

        /// <summary>
        /// Hides the buildings outside the walls except the small ones close under them; returns, per cell, the
        /// ground they stood on (open ground for the battle). Null if the town has no walls.
        /// </summary>
        private bool[] ClearCountryside()
        {
            if (_city.Fort == null || _city.BuildingByCell == null) return null;
            var inside = Inside();
            int n = _w * _w;
            // how far (cells, 4-neighbour steps) each cell is from the walls, up to SuburbReach
            var dist = new int[n];
            for (int i = 0; i < n; i++) dist[i] = int.MaxValue;
            var q = new Queue<int>();
            for (int i = 0; i < n; i++) if (_city.Fort[i] != 0) { dist[i] = 0; q.Enqueue(i); }
            while (q.Count > 0)
            {
                int c = q.Dequeue();
                int d = dist[c] + 1;
                if (d > SuburbReach) continue;
                int x = c % _w, z = c / _w;
                if (x > 0) Visit(c - 1);
                if (x < _w - 1) Visit(c + 1);
                if (z > 0) Visit(c - _w);
                if (z < _w - 1) Visit(c + _w);

                void Visit(int nc)
                {
                    if (dist[nc] <= d) return;
                    dist[nc] = d;
                    q.Enqueue(nc);
                }
            }
            // each building outside: its size and how near the walls it comes
            int count = _city.Buildings.Count;
            var cells = new int[count];
            var nearest = new int[count];
            var anyInside = new bool[count];
            for (int b = 0; b < count; b++) nearest[b] = int.MaxValue;
            for (int i = 0; i < n; i++)
            {
                int b = _city.BuildingByCell[i];
                if (b < 0 || b >= count) continue;
                cells[b]++;
                if (dist[i] < nearest[b]) nearest[b] = dist[i];
                if (inside[i]) anyInside[b] = true;
            }
            var cleared = new bool[n];
            var gone = new HashSet<int>();
            for (int b = 0; b < count; b++)
            {
                var info = _city.Buildings[b];
                if (info.Fortification != Fortification.None || cells[b] == 0) continue;
                var say = DecorHides(b); // the map's hand-made decor has the last word
                if (say == false) continue;
                if (say == true) { gone.Add(b); CityView.Hidden.Add(b); continue; }
                if (anyInside[b]) continue;
                bool suburb = nearest[b] <= SuburbReach && cells[b] <= SuburbMaxCells;
                if (suburb) continue;
                gone.Add(b);
                CityView.Hidden.Add(b);
            }
            for (int i = 0; i < n; i++)
            {
                int b = _city.BuildingByCell[i];
                if (b >= 0 && gone.Contains(b)) cleared[i] = true;
            }
            return cleared;
        }
    }
}
