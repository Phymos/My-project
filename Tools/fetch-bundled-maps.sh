#!/bin/bash
# Hazır şehirlerin ham Overpass JSON'unu bir kez indirir: Assets/StreamingAssets/Maps/<id>.json
# Sorgu metni OverpassQuery.Build ile aynıdır (800 m kutu + 20 m pay -> yarı boyut 420 m).
# Dördüncü sütun yarı boyutu büyütür: Rothenburg savaş haritası 1,6 km (800 + 20 m), merkez surların ortası.
# Veri kaynağı: OpenStreetMap katkıcıları (ODbL).
# Kullanım: bash Tools/fetch-bundled-maps.sh [çıktıDizini]   (tek şehir: ONLY=rothenburg bash ...)
export LC_ALL=C
cd "$(dirname "$0")/.." || exit 1
OUT="${1:-Assets/StreamingAssets/Maps}"
mkdir -p "$OUT"
ENDPOINTS=(
  "https://overpass-api.de/api/interpreter"
  "https://overpass.private.coffee/api/interpreter"
  "https://maps.mail.ru/osm/tools/overpass/api/interpreter"
)
CITIES=(
  "kadikoy 40.9905 29.0270"
  "paris-cite 48.8546 2.3477"
  "manhattan 40.7336 -73.9990"
  "rothenburg 49.3756 10.1780 820"
)

build_query() {
  awk -v lat="$1" -v lon="$2" -v h="${3:-0}" 'BEGIN {
    half = (h > 0 ? h : 420.0); pi = 3.14159265358979
    dlat = half / 110540.0
    c = cos(lat * pi / 180.0); if (c < 0.01) c = 0.01
    dlon = half / (111320.0 * c)
    b = sprintf("(%.6f,%.6f,%.6f,%.6f)", lat - dlat, lon - dlon, lat + dlat, lon + dlon)
    printf "[out:json][timeout:60];\n(\n"
    n = split("[\"building\"] [\"highway\"] [\"waterway\"] [\"natural\"~\"^(water|wood|coastline)$\"] [\"water\"] [\"landuse\"~\"^(grass|forest|reservoir)$\"] [\"leisure\"=\"park\"] [\"barrier\"~\"^(city_wall|city_gate)$\"] [\"historic\"~\"^(citywalls|city_gate)$\"] [\"tower:type\"=\"defensive\"]", w, " ")
    for (i = 1; i <= n; i++) printf "  way%s%s;\n", w[i], b
    m = split("[\"building\"] [\"natural\"~\"^(water|wood)$\"] [\"water\"] [\"landuse\"~\"^(grass|forest|reservoir)$\"] [\"leisure\"=\"park\"] [\"waterway\"=\"riverbank\"]", r, " ")
    for (i = 1; i <= m; i++) printf "  relation%s%s;\n", r[i], b
    printf ");\nout geom;"
  }'
}

fail=0
for entry in "${CITIES[@]}"; do
  read -r id lat lon half <<< "$entry"
  [ -n "$ONLY" ] && [ "$ONLY" != "$id" ] && continue
  dest="$OUT/$id.json"
  query=$(build_query "$lat" "$lon" "$half")
  ok=0
  for round in 1 2 3; do
    for ep in "${ENDPOINTS[@]}"; do
      echo "[$id] $ep (tur $round)"
      code=$(curl -sS --max-time 120 -A "HordeSimulator/0.1 (prototype)" --data-urlencode "data=$query" -o "$dest.tmp" -w "%{http_code}" "$ep")
      if [ "$code" = "200" ]; then
        size=$(wc -c < "$dest.tmp")
        if [ "$(head -c 1 "$dest.tmp")" = "{" ] && [ "$size" -ge 200000 ] && [ "$size" -le 30000000 ]; then
          mv "$dest.tmp" "$dest"; echo "[$id] tamam ($size bayt)"; ok=1; break 2
        fi
        echo "[$id] geçersiz yanıt ($size bayt)"
      else
        echo "[$id] HTTP $code"
      fi
      sleep 5
    done
  done
  rm -f "$dest.tmp"
  [ $ok -eq 1 ] || { echo "[$id] BAŞARISIZ"; fail=1; }
  sleep 10
done
exit $fail
