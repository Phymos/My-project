# Gerçek Dünya Haritası: Uygulama Planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Oyuncu gerçek bir yer seçer. OSM'den gelen binalar, yollar, yeşil alanlar, su ve köprüler savaş ızgarasına dönüşür ve harita her turda büyür. Savunma yerini oyun seçer, sürünün doğma noktasını oyuncu seçer.

**Architecture:** Veri hattı ECS'ten bağımsız, düz C# (`Assets/Scripts/Map/`) ve testlerle doğrulanıyor: parse → rasterize → `CityMap`. ECS tarafında `MapBuildSystem` her hazırlık fazında turun penceresini akış alanına yazıyor. Kale, seçilen yere kaydırılarak kuruluyor. Görseller ve seçim ekranı `Presentation` altında.

**Tech Stack:** Unity 6000.5.0f1, Entities 1.3, Burst, URP, IMGUI. Newtonsoft JSON (`com.unity.nuget.newtonsoft-json` 3.2.1). `System.Net.Http.HttpClient`. NUnit EditMode testleri.

**Spec:** `Docs/specs/2026-11-19-gercek-dunya-haritasi-tasarim.md`

## Global Constraints

- 1 hücre = **2,5 m**. Oyun dünyasında `CellSize = 1`.
- Pencere: 1. tur **160**, her tur **+40**, en fazla **320** hücre. İndirilen alan **320×320 hücre (800×800 m)**, seçilen noktaya ortalanır.
- Hücre türü sırası (sonraki öncekinin üstüne yazar): Zemin → Yeşil → Su → Bina → Yol → Köprü.
- Yol genişlikleri (hücre):
  - `motorway`/`trunk`/`primary` (ve `_link`): 4
  - `secondary`/`tertiary`: 3
  - `residential`/`unclassified`/`service`/`living_street`: 2
  - `footway`/`path`/`pedestrian`/`cycleway`/`steps`: 1
  - `tunnel` etiketli yollar çizilmez.
- Su çizgileri: `river` 6, `canal` 3, `stream`/`ditch`/`drain` 1 hücre.
- Bina yüksekliği: `height` → yoksa `building:levels` × 3 m → yoksa 6 m.
- Ağ: her alan **tek istek**, sonuç diske. User-Agent `HordeSimulator/0.1 (prototype)`. Nominatim'e saniyede en fazla 1 istek. Testlerde ağ yok.
- Ekranda **"© OpenStreetMap katkıcıları"** yazısı: seçim ekranında ve savaşta köşede.
- Doğma: `SpawnMinDistance` **60** hücre, kale merkezinden (citadel merkezi) ölçülür. Kenar şeridi **3** hücre. Varsayılan mod **serbest nokta**.
- Uygunluk: 1. tur penceresinde en az **30** bina, yürünebilir hücrelerin en az **%35**'i savunmaya ulaşabilmeli.
- Kale meydanı: kale ayak izi + **3** hücre çevresi zemine çevrilir.
- Kural (`BattlefieldData`): bu dizilere dokunan her sistem `GetSingletonRW<BattlefieldData>()` ve ardından `state.CompleteDependency()` çağırır. Yapısal değişiklikler (AddComponent vb.) sistemin en sonunda yapılır.
- Arayüz simülasyona yalnızca `HordeBridge` üzerinden yazar.
- Arayüz metinleri Türkçe.

**Spec'ten bilinçli sapma:** spec "binaların dünya konumu değişmemeli" diyor. Bunun yerine **ızgara koordinatı = dünya koordinatı** (`GridOrigin = 0`) olarak kalıyor. Pencere büyüyünce `CityView` şehir mesh'ini pencere başlangıcına göre kaydırıyor.

Neden: mevcut sistemler (kule konumları, komutan, şövalyeler) dünya konumunu hücre koordinatıyla aynı varsayıyor. Değişken bir origin, hepsinde gizli hata riski yaratır. Kale ve birimler zaten her tur yeniden kuruluyor, bu yüzden oyuncu farkı görmez. Testte doğrulanan şey: aynı bina, büyümeden sonra da tam haritada aynı hücrede.

## Review Focus

1. **Overpass hata, zaman aşımı ya da boş/bozuk JSON döndürür.** Oyuncu donmuş bir ekran değil, Türkçe hata mesajı ve hazır şehir önerisi görmeli. → Task 4 testi `Service_FallsBackWithMessage_OnNetworkFailure`.
2. **Multipolygon halkaları birden çok way parçasından oluşur ve sırasız gelir** (nehir kıyısı, büyük binalar). Parçalar birleştirilmezse su ya da bina hiç dolmaz. → Task 2 testi `Multipolygon_SplitOuterRing_IsJoinedAndFilled`.
3. **Kıyı çizgisi alanın içinde kapanmaz** (Kadıköy). Taşma doldurma karanın tamamını suya çevirmemeli. → Task 2 testi `Coastline_OpenLine_FillsOnlyRightSide`.
4. **Doğma noktası binaların arasında küçük bir avluya ya da kopuk bir adaya tıklanır.** Birimler hedefe ulaşamayan hücrelere konmamalı; tıklama reddedilmeli. → Task 7 testi `SpawnPoint_InUnreachableCourtyard_IsRejected`.
5. **Girdi biçimi:** enlem/boylam virgülle yazılır ("41,03") ya da arama sonuç vermez. Hata mesajı çıkmalı, çökme olmamalı. → Task 8 manuel kontrol listesi, Task 4 `Geocoder_ParsesEmptyResult`.

---

## Testleri çalıştırma

Task 1'de repoya `Tools/run-editmode-tests.sh` eklenir. Unity editörü **kapalıyken** çalışır:

```bash
bash Tools/run-editmode-tests.sh                 # hepsi
bash Tools/run-editmode-tests.sh "HordeSimulator.Tests.MapRasterizerTests"
```

Çıktı: `exit=0`, `result="Passed"` satırları, `[BalanceReport]` / `[MapReport]` log satırları.

Editör açıksa: unity-mcp `Unity_RunCommand` ile `TestRunnerApi` çalıştırılır ya da Test Runner penceresinden "Run All" denir.

---

### Task 1: OSM veri modeli ve parser

**Files:**
- Create: `Tools/run-editmode-tests.sh` (oturumun scratchpad'indeki `runtests.sh`'in kopyası; sonuçlar `$TEMP/horde-tests/` altına yazılır)
- Modify: `Packages/manifest.json` (`"com.unity.nuget.newtonsoft-json": "3.2.1"` doğrudan bağımlılık olarak)
- Create: `Assets/Scripts/Map/Osm/OsmData.cs`, `Assets/Scripts/Map/Osm/OsmParser.cs`
- Test: `Assets/Tests/Editor/Map/OsmParserTests.cs`
- Modify: `Assets/Tests/Editor/HordeSimulator.Tests.asmdef` (`precompiledReferences`'a `Newtonsoft.Json.dll`; testlerde JSON metni üretmek için)

**Interfaces:**
- Produces (namespace `HordeSimulator.Map`):
  - `struct GeoPoint { public double Lat, Lon; }`
  - `class OsmWay { long Id; Dictionary<string,string> Tags; List<GeoPoint> Geometry; bool IsClosed }`
  - `class OsmMember { string Role; List<GeoPoint> Geometry; }`
  - `class OsmRelation { long Id; Dictionary<string,string> Tags; List<OsmMember> Members; }`
  - `class OsmData { List<OsmWay> Ways; List<OsmRelation> Relations; }`
  - `static OsmData OsmParser.Parse(string overpassJson)`: bozuk JSON'da `OsmParseException` (Türkçe mesaj) fırlatır. `node` elemanlarını yok sayar.

- [ ] **Step 1: Testleri yaz:** `OsmParserTests`:
  - `Parse_WayWithGeometry`: bir `way`, `tags.building="yes"`, 5 noktalı kapalı geometri → `Ways.Count==1`, `Geometry.Count==5`, `IsClosed==true`, `Tags["building"]=="yes"`.
  - `Parse_RelationMembers`: `relation` + `type=multipolygon`, iki üye (`outer`, `inner`) → `Members[0].Role=="outer"`, `Members[1].Geometry.Count>0`.
  - `Parse_IgnoresNodes_AndMissingTags`: tag'siz way ve `node` → way'in `Tags.Count==0`, hata yok.
  - `Parse_InvalidJson_Throws`: `"<html>502"` → `Assert.Throws<OsmParseException>`.
- [ ] **Step 2: Çalıştır, derleme hatası ya da başarısızlık görülmeli:** `bash Tools/run-editmode-tests.sh "HordeSimulator.Tests.OsmParserTests"`.
- [ ] **Step 3: Uygula:** `OsmParser.Parse`. Newtonsoft `JObject`/`JToken` ile `elements[]` dolaşılır. `geometry` dizisi `{lat,lon}`. İlişki üyelerinde `geometry` yoksa üye atlanır.
- [ ] **Step 4: Çalıştır:** 4 test PASS. Mevcut 9 test de PASS.
- [ ] **Step 5: Commit:** `Harita: OSM veri modeli ve parser`.

### Task 2: Rasterizer ve CityMap

**Files:**
- Create: `Assets/Scripts/Map/CityMap.cs`, `Assets/Scripts/Map/Raster/GeoProjection.cs`, `Assets/Scripts/Map/Raster/RingAssembler.cs`, `Assets/Scripts/Map/Raster/CellPainter.cs`, `Assets/Scripts/Map/Raster/MapRasterizer.cs`
- Test: `Assets/Tests/Editor/Map/MapRasterizerTests.cs`, `Assets/Tests/Editor/Map/OsmTestData.cs` (test için küçük OSM nesneleri üreten yardımcı; JSON değil, doğrudan `OsmData` kurar)

**Interfaces:**
- Consumes: `OsmData`, `OsmWay`, `OsmRelation`, `GeoPoint` (Task 1).
- Produces:
  - `enum CellType : byte { Ground = 0, Road = 1, Green = 2, Water = 3, Building = 4, Bridge = 5 }`
  - `static class CellTypes { static bool IsWalkable(CellType t) }`: Ground, Road, Green, Bridge → true.
  - `class CityMap { int Size; float MetersPerCell; double CenterLat, CenterLon; byte[] Cells; int[] BuildingByCell; List<BuildingInfo> Buildings; CellType Get(int x, int z); int Index(int x, int z) }`. `BuildingByCell` -1 = yok. Hücre (0,0) güneybatı köşesi.
  - `struct GeoProjection { GeoProjection(double centerLat, double centerLon, float metersPerCell, int size); Vector2 ToCell(GeoPoint p) }`: eşdikdörtgen yerel izdüşüm. `x_m = (lon-lon0)·cos(lat0)·111320`, `z_m = (lat-lat0)·110540`, `cell = m / metersPerCell + size/2`.
  - `static List<List<GeoPoint>> RingAssembler.Join(IEnumerable<List<GeoPoint>> parts)`: uç noktaları eşleşen parçaları (ters yön dahil) kapalı halkalara birleştirir. Kapanmayan parça atılır.
  - `static CityMap MapRasterizer.Rasterize(OsmData data, double centerLat, double centerLon, int size = 320, float metersPerCell = 2.5f)`.

Algoritmalar:
- **Çokgen doldurma:** hücre merkezlerinde scanline ve çift-tek kuralı, tüm halkalar birlikte. Bu sayede `inner` halkalar boşluk olarak kalır.
- **Çizgi:** kalınlıklı çizgi. Her segment için hücre merkezinin segmente uzaklığı ≤ genişlik/2 olan hücreler boyanır; genişlik 1 için 8-komşulu Bresenham.
- **Kıyı çizgisi:** `natural=coastline` segmentleri 1 hücre kalınlıkta "kıyı" maskesine çizilir. Her segmentin orta noktasından **sağ** dikmeye 1 hücre ötesi deniz tohumu olur (OSM kuralı: kara solda). Tohumlardan kıyı maskesinde duran 4-komşulu taşma doldurma yapılır ve sonuç Su yazılır.
- **Boyama sırası:** Global Constraints'teki sıra. Etiket eşlemesi spec'teki tabloya göre. Köprü = `bridge` etiketi `no` olmayan `highway` way'leri, yol genişliğiyle.

- [ ] **Step 1: Testleri yaz:** `MapRasterizerTests`. 64 hücrelik harita, merkez (41.0, 29.0), `OsmTestData` metre ofsetlerinden `GeoPoint` üretir.
  - `Building_Square_IsBuildingCells`: 20×20 m kare → merkez hücre `Building`, `BuildingByCell` ≥ 0; karenin 3 hücre dışı `Ground`.
  - `Road_Residential_IsTwoCellsWide`: doğu-batı yönlü `highway=residential` → yolun ortasından dik kesitte tam 2 `Road` hücresi.
  - `Road_Tunnel_IsNotDrawn`: `tunnel=yes` → hiç `Road` yok.
  - `River_IsWaterSixWide_AndBridgeCrossesIt`: `waterway=river` ve onu dik kesen `highway=primary, bridge=yes` → kesişim hücresi `Bridge`, kesişimden 6 hücre uzakta nehir üstü `Water`.
  - `Multipolygon_SplitOuterRing_IsJoinedAndFilled`: dış halka iki parça ve biri ters yönde, iç halka bir avlu → avlu hücresi `Ground`, halka içi `Building`.
  - `Coastline_OpenLine_FillsOnlyRightSide`: haritayı kuzey-güney ikiye bölen açık çizgi, sağı doğu → doğu yarısının ≥%90'ı `Water`, batı yarısında `Water` yok.
  - `Park_IsGreen_BuildingOnParkWins`: park içinde bina → bina hücresi `Building`, kalanı `Green`.
- [ ] **Step 2: Çalıştır, FAIL.**
- [ ] **Step 3: Uygula** (`GeoProjection`, `RingAssembler`, `CellPainter.FillPolygon/DrawLine/FloodFill`, `MapRasterizer`).
- [ ] **Step 4: Çalıştır, 7 test PASS.**
- [ ] **Step 5: Commit:** `Harita: rasterizer (bina, yol, su, köprü, kıyı)`.

### Task 3: Bina bilgisi (İş 2 için veri)

**Files:**
- Create: `Assets/Scripts/Map/BuildingInfo.cs`
- Modify: `Assets/Scripts/Map/Raster/MapRasterizer.cs` (binalar boyanırken `BuildingInfo` doldurulur; yollar çizildikten sonra `NearestRoadCell` hesaplanır)
- Test: `Assets/Tests/Editor/Map/BuildingInfoTests.cs`

**Interfaces:**
- Produces:
  - `enum BuildingKind : byte { Residential, Commercial, Religious, School, Hospital, Industrial, Other }`
  - `struct BuildingInfo { int Id; long OsmId; RectInt Bounds; int CellCount; float HeightMeters; BuildingKind Kind; Vector2Int NearestRoadCell; }`. Yakında yol yoksa (40 hücre içinde) `NearestRoadCell = (-1,-1)`.
  - `static BuildingKind BuildingKinds.FromTags(Dictionary<string,string> tags)`. Eşlemeler:
    - `house`/`residential`/`apartments`/`detached` → Residential
    - `commercial`/`retail`/`office` → Commercial
    - `church`/`mosque`/`cathedral`/`chapel`/`temple`/`synagogue` ya da `amenity=place_of_worship` → Religious
    - `school`/`university` → School
    - `hospital` → Hospital
    - `industrial`/`warehouse` → Industrial
    - diğer → Other

- [ ] **Step 1: Testleri yaz:**
  - `Height_FromLevels`: `building:levels=4` → 12 m.
  - `Height_FromHeightTag`: `height=21.5` → 21.5 m.
  - `Height_Default`: 6 m.
  - `Kind_Mosque`: `building=mosque` → Religious.
  - `Kind_AmenityWorship`: `building=yes`, `amenity=place_of_worship` → Religious.
  - `Bounds_AndCellCount_MatchPaintedCells`: kare binanın `CellCount` değeri, `BuildingByCell==Id` olan hücre sayısına eşit.
  - `NearestRoad_IsRoadCell`: binanın 5 hücre güneyindeki yol → `NearestRoadCell` bir `Road` hücresi.
- [ ] **Step 2: FAIL.**
- [ ] **Step 3: Uygula.** Yükseklik etiketinde "m" son eki ve virgül ondalık kabul edilir; geçersizse sonraki kurala geçilir.
- [ ] **Step 4: PASS** (Task 2 testleri de).
- [ ] **Step 5: Commit:** `Harita: bina bilgisi (yükseklik, tür, en yakın yol)`.

### Task 4: İndirme, önbellek, hazır şehirler, arama

**Files:**
- Create: `Assets/Scripts/Map/Geo/OverpassQuery.cs`, `Assets/Scripts/Map/Geo/OsmClient.cs`, `Assets/Scripts/Map/Geo/GeoCache.cs`, `Assets/Scripts/Map/Geo/BundledMaps.cs`, `Assets/Scripts/Map/Geo/Geocoder.cs`, `Assets/Scripts/Map/CityMapService.cs`
- Create: `Assets/StreamingAssets/Maps/index.json` ve 4 ham Overpass JSON dosyası
- Create: `Tools/fetch-bundled-maps.sh` (hazır şehirleri bir kez indiren betik; curl ile `OverpassQuery` ile aynı sorgu)
- Test: `Assets/Tests/Editor/Map/MapSourceTests.cs`

**Interfaces:**
- Consumes: `OsmParser.Parse`, `MapRasterizer.Rasterize`.
- Produces:
  - `static string OverpassQuery.Build(double lat, double lon, double halfSizeMeters)`. Bbox yarı boyutu 400 m + 20 m pay. Spec tablosundaki tüm etiketler (way ve relation), `[out:json][timeout:60]`, `out geom;`.
  - `interface IOsmSource { Task<string> FetchAsync(string query, CancellationToken ct); }`
  - `class OsmClient : IOsmSource`:
    - `static readonly string[] Endpoints = { "https://overpass-api.de/api/interpreter", "https://overpass.private.coffee/api/interpreter", "https://maps.mail.ru/osm/tools/overpass/api/interpreter" }`
    - her uç nokta en fazla 2 deneme, 60 sn zaman aşımı;
    - HTTP 200 dışındaki ya da `{` ile başlamayan yanıt hata sayılır.
  - `class GeoCache { GeoCache(string directory); static string KeyFor(double lat, double lon, int size); bool TryLoad(string key, out string json); void Save(string key, string json); }`. Anahtar: enlem/boylam 4 ondalığa yuvarlanır, `InvariantCulture` kullanılır.
  - `record BundledMapEntry(string Id, string NameTr, double Lat, double Lon)`; `static class BundledMaps { IReadOnlyList<BundledMapEntry> List(); string LoadJson(string id); }`. Kaynak `Application.streamingAssetsPath/Maps`.
  - `record GeocodeResult(string DisplayName, double Lat, double Lon)`; `class Geocoder { Task<List<GeocodeResult>> SearchAsync(string text, CancellationToken ct) }`. Adres: `https://nominatim.openstreetmap.org/search?format=json&limit=5&q=...`. Saniyede 1 istek sınırı sınıf içinde uygulanır.
  - `class CityMapService { CityMapService(IOsmSource source, GeoCache cache); Task<CityMapLoadResult> LoadAsync(MapRequest req, IProgress<string> progress, CancellationToken ct); }`:
    - `MapRequest { string BundledId; double Lat, Lon; }`: `BundledId` doluysa hazır şehirden yüklenir.
    - `CityMapLoadResult { CityMap Map; bool Ok; string ErrorTr; bool FromCache; }`.
    - Sıra: hazır şehir → önbellek → ağ (sonuç kaydedilir).
    - Parse ve rasterize `Task.Run` içinde yapılır.
    - Ağ hatası → `Ok=false`, `ErrorTr = "Harita indirilemedi (sunucu yanıt vermedi). Hazır şehirlerden birini deneyebilirsin."`

Hazır şehirler (`index.json` id, ad, enlem, boylam):

| id | Ad | Enlem | Boylam |
|---|---|---|---|
| `kadikoy` | İstanbul – Kadıköy | 40.9905 | 29.0270 |
| `paris-cite` | Paris – Île de la Cité | 48.8546 | 2.3477 |
| `manhattan` | New York – Greenwich Village | 40.7336 | -73.9990 |
| `rothenburg` | Rothenburg ob der Tauber | 49.3772 | 10.1793 |

- [ ] **Step 1: Testleri yaz:**
  - `Query_ContainsBboxAndTags`: sorguda `building`, `highway`, `waterway`, `coastline`, `out geom` geçer; bbox güney değeri `lat - 420/110540`'a ±1e-4 yakın.
  - `Cache_RoundTrip`: geçici dizinde kaydet/yükle; `KeyFor(41.03,28.98,320)==KeyFor(41.03001,28.98001,320)`.
  - `Cache_Key_IsCultureInvariant`: `CultureInfo.CurrentCulture = tr-TR` iken anahtarda virgül yok.
  - `Bundled_ListHasFour_AndKadikoyParses`: `List().Count==4`; `kadikoy` JSON'u parse ediliyor ve rasterize edilince `Building` hücresi > 500, `Water` hücresi > 500.
  - `Service_UsesCache_WithoutNetwork`: önbellekte veri varken sahte `IOsmSource` çağrılmaz (çağrı sayısı 0).
  - `Service_FallsBackWithMessage_OnNetworkFailure`: sahte kaynak exception atar → `Ok==false`, `ErrorTr` "Hazır şehir" içerir, exception dışarı kaçmaz.
  - `Geocoder_ParsesEmptyResult`: `"[]"` yanıtı → boş liste (ayrıştırma yardımcı statik metotla test edilir: `Geocoder.ParseResults(string json)`).
- [ ] **Step 2: FAIL.**
- [ ] **Step 3: Uygula.** Hazır şehir dosyalarını `Tools/fetch-bundled-maps.sh` ile indir. Her dosyanın 0,2–10 MB arasında ve `{` ile başladığını doğrula.
- [ ] **Step 4: PASS.**
- [ ] **Step 5: Commit:** `Harita: Overpass indirme, önbellek, hazır şehirler, arama`.

### Task 5: Savunma yeri seçici ve uygunluk kontrolü

**Files:**
- Create: `Assets/Scripts/Map/DefenseSiteSelector.cs`, `Assets/Scripts/Map/MapSuitability.cs`
- Modify: `Assets/Scripts/ECS/Castle/CastleLayout.cs`: kalenin citadel merkezine göre ayak izini veren `public static RectInt FootprintRelative` eklenir. Citadel merkezi yerel (49,70) olmak üzere kale sınır kutusu, kule taşmaları dahil: `X0-1..X1`, `Z0-1..Z1`.
- Test: `Assets/Tests/Editor/Map/DefenseSiteTests.cs`

**Interfaces:**
- Consumes: `CityMap`, `CellType`, `CellTypes.IsWalkable`.
- Produces:
  - `static Vector2Int? DefenseSiteSelector.Select(CityMap map, int windowSize)`: tam harita koordinatında citadel merkezi döner.
    - Adaylar: 1. tur penceresinde, 4 hücre adımla, önce merkezden en fazla 40 hücre; bulunamazsa tüm pencere.
    - Geçerlilik: ayak izi pencere içinde (2 hücre pay), ayak izindeki `Water` oranı ≤ %10, ayak izinin 4 kenarından en az 2'sinin 3–8 hücre dış şeridinde ≥ 3 `Road` hücresi.
    - Puan: `100·(ayak izi çevresindeki 10 hücrelik halkada Building oranı) − 0.5·merkeze uzaklık`.
  - `static SuitabilityResult MapSuitability.Check(CityMap map, int windowSize, int minBuildings = 30, float minReachable = 0.35f)`:
    - `SuitabilityResult { bool Ok; string ReasonTr; Vector2Int Site; }`
    - ulaşılabilirlik: kale meydanı temizlenmiş varsayılarak, siteden 8-komşulu BFS ile yürünebilir hücreler üzerinden.
    - Türkçe nedenler: `"Bu alanda savunulacak uygun yer yok."`, `"Bu alanda yeterli bina yok (en az 30)."`, `"Bu alanın büyük kısmına yürüyerek ulaşılamıyor."`

- [ ] **Step 1: Testleri yaz** (`CityMap` elle kurulur, 320 boyut):
  - `Site_AvoidsWater`: sol yarı su, sağ yarı binalı ızgara sokaklar → seçilen ayak izinde su yok.
  - `Site_RejectsSingleEntranceCulDeSac`: merkez dört yanı bina olan tek girişli çıkmaz; dışarıda iki yollu meydan → seçim meydanda.
  - `Suitability_AllWater_Rejected`: `Ok==false`, neden "uygun yer".
  - `Suitability_NoBuildings_Rejected`: boş zemin ve yollar → neden "yeterli bina".
  - `Suitability_Kadikoy_Ok`: hazır Kadıköy haritası → `Ok==true` ve site karada.
- [ ] **Step 2: FAIL.** **Step 3: Uygula.** **Step 4: PASS.**
- [ ] **Step 5: Commit:** `Harita: savunma yeri seçici ve uygunluk kontrolü`.

### Task 6: ECS entegrasyonu: harita fazı, tur penceresi, kale kaydırma

**Files:**
- Modify: `Assets/Scripts/ECS/Core/GameEnums.cs`:
  - `GamePhase.MapSelect` en sona eklenir.
  - `GameCommandType.LoadMap`, `SetSpawnPoint` ve `ChangeMap` eklenir.
  - `SpawnRule : byte { FreePoint = 0, Edge = 1 }` eklenir.
- Modify: `Assets/Scripts/ECS/Core/GameConfig.cs`. Yeni alanlar ve varsayılanlar:
  - `MapWindowStart = 160`, `MapWindowGrowth = 40`, `MapWindowMax = 320`
  - `SpawnRule = FreePoint`, `SpawnMinDistance = 60`, `SpawnEdgeDepth = 3`, `UnitsPerSpawnCell = 8`
- Modify: `Assets/Scripts/ECS/Core/GameFlowSystem.cs`:
  - Boot → **MapSelect** (eskiden Preparation).
  - `LoadMap` komutu yalnızca MapSelect'te kabul edilir ve yeni run olarak Preparation'a geçer.
  - Yenilgi/yeni run sonrası aynı haritada kalınır (MapSelect'e dönülmez; oyuncu HUD'dan "Harita değiştir" ile döner: `GameCommandType.ChangeMap` → MapSelect).
- Create: `Assets/Scripts/ECS/Map/MapComponents.cs`:
  - `MapData : IComponentData { NativeArray<byte> Cells; int Size; int2 SiteCenter; byte HasCity; }`: tam harita, Persistent.
  - `MapState : IComponentData { int2 WindowMin; int WindowSize; int2 CastleOffset; int Version; }`.
- Create: `Assets/Scripts/ECS/Map/MapBuildSystem.cs`. `[UpdateAfter(GameFlowSystem)]`, `[UpdateBefore(CastleBuildSystem)]`; `RequestCastleBuild==1` olduğunda çalışır:
  - Şehir yoksa (`HasCity==0`): pencere = bake edilen GridSettings boyutu (100), offset 0. Eski davranış korunur.
  - Şehir varsa:
    - `WindowSize = min(Start + Growth·(Wave−1), Max, Size)`
    - `WindowMin = (Size − WindowSize)/2`
    - `CastleOffset = (SiteCenter − WindowMin) − (49,70)`
  - Boyut değiştiyse `GridSettingsComponent` (Width/Height, `TargetCell = SiteCenter − WindowMin`, `GridOrigin = 0`) güncellenir, `BattlefieldData` Dispose + Allocate edilir, `MapState.Version++`.
  - OnDestroy'da `MapData.Cells` dispose edilir.
- Modify: `Assets/Scripts/ECS/Castle/CastleLayout.cs`:
  - `static void Translate(DynamicBuffer<WallSegment> segments, DynamicBuffer<TowerElement> towers, int2 offset)`: Min/Max ve `TowerElement.Position` kaydırılır.
  - `StampGrid`'e `NativeArray<byte> terrain` (pencere boyutunda, boş olabilir) parametresi eklenir.
  - `WriteFlowCosts` segment olmayan hücrede `terrain` yürünebilir değilse `IsWalkable=0`, `WallCost=0` yazar (aşılmaz).
- Modify: `Assets/Scripts/ECS/Castle/CastleBuildSystem.cs`:
  - `Build` sonrası `Translate(MapState.CastleOffset)` çağrılır.
  - Pencere hücre türleri `MapData`'dan kopyalanır; kale meydanı (`FootprintRelative + offset`, 3 hücre pay) `Ground` yapılır; sonuç `StampGrid`'e verilir.
- Modify: `Assets/Scripts/Presentation/HordeBridge.cs`: `LoadCity(CityMap map, Vector2Int site)` (MapData oluşturur/değiştirir ve `LoadMap` gönderir), `LoadEmptyMap()`, `ChangeMap()`, `MapState` getter'ı.
- Modify: `Assets/Tests/Editor/SiegeSimulationTests.cs`: boot yardımcısı MapSelect'te `LoadMap` (boş harita) gönderir; mevcut 9 test geçmeye devam eder.
- Test: `Assets/Tests/Editor/Map/CityMapEcsTests.cs`. Aynı test dünyası kurulumu; sisteme `MapBuildSystem` eklenir, Kadıköy haritası rasterize edilip `MapData` olarak verilir.

**Interfaces:**
- Consumes: `CityMap`, `MapSuitability.Check` (site), `CastleLayout.FootprintRelative`.
- Produces: `MapData`, `MapState`, `GameCommandType.LoadMap/SetSpawnPoint/ChangeMap`, `SpawnRule`, `HordeBridge.LoadCity/LoadEmptyMap/ChangeMap`.

- [ ] **Step 1: Testleri yaz:**
  - `Boot_GoesToMapSelect_ThenPreparationOnLoad`: önce MapSelect; `LoadMap` sonrası Preparation.
  - `City_Wave1_WindowIs160_CastleOnLand`: `GridWidth==160`; citadel segment hücrelerinin tam harita karşılığı `Water` değil.
  - `City_BuildingsAndWater_AreNotWalkable`: pencerede `Building` ve `Water` olan, kale dışı hücrelerde `IsWalkable==0` ve `WallCost==0`.
  - `City_CastlePlaza_IsCleared`: kale ayak izi + 3 içindeki segment olmayan hücreler yürünebilir.
  - `City_Wave2_GrowsTo200_BuildingStaysInPlace`: zafer → 2. dalga → `GridWidth==200`; 1. dalgada pencere hücresi (x,z) olan bir bina hücresi 2. dalgada (x+20, z+20)'de yine `Building`.
  - `City_FlowField_Perf320`: pencere 320'ye zorlanır (`MapWindowStart=320`), `FlowFieldSystem` güncellemesi `Stopwatch` ile ölçülür ve `[MapReport] flow320 ms=` loglanır. Assert yalnızca < 200 ms (kaba üst sınır).
- [ ] **Step 2: FAIL.** **Step 3: Uygula.**
- [ ] **Step 4: PASS**, eski 9 test dahil.
- [ ] **Step 5: Commit:** `ECS: harita fazı, tur başına büyüyen pencere, kale kaydırma`.

### Task 7: Doğma noktası seçimi (iki mod)

**Files:**
- Create: `Assets/Scripts/ECS/Map/SpawnRules.cs`
- Modify: `Assets/Scripts/ECS/Core/GameState.cs`: `Corridor` kaldırılır; `float2 SpawnPoint`, `byte SpawnChosen` eklenir.
- Modify: `Assets/Scripts/ECS/Core/GameEnums.cs`: `SpawnCorridor` ve `SetCorridor` kaldırılır.
- Modify: `Assets/Scripts/ECS/Core/GameFlowSystem.cs`: `SetSpawnPoint` (Preparation'da) `SpawnRules.IsAllowed` ile doğrulanır.
  - Geçerliyse `SpawnPoint` yazılır, `RequestClearUnits=1`, `RequestSpawn=1`.
  - Geçersizse FX log'a `"Buradan çıkılamaz"` eklenir (mevcut log mekanizması, `FxType` gerekirse genişletilir).
  - `BeginPreparation`'da `SpawnChosen=0`.
- Modify: `Assets/Scripts/ECS/Systems/UnitSpawnSystem.cs`: `GetCorridorArea` yerine `SpawnRules.CollectSpawnCells`.
  - Nokta seçilmemişse `SpawnRules.DefaultPoint`.
  - Birimler toplanan hücrelere hücre başı ≤ `UnitsPerSpawnCell` olacak şekilde, hücre içinde rastgele konumla dizilir.
  - Spawn akış alanından sonra çalıştığı için `Distance` geçerlidir.
- Modify: `Assets/Tests/Editor/SiegeSimulationTests.cs`: `Preparation_ShopAndCorridor_Work` → `Preparation_ShopAndSpawnPoint_Work`.
- Test: `Assets/Tests/Editor/Map/SpawnRulesTests.cs`

**Interfaces:**
- Consumes: `FlowFieldCellComponent` (`IsWalkable`, `Distance`), `GameConfig`, `MapState`, `GridSettingsComponent.TargetCell` (citadel merkezi).
- Produces (Burst uyumlu, statik):
  - `static bool SpawnRules.IsAllowed(int2 cell, int width, int height, int2 citadelCell, in GameConfig cfg, NativeArray<FlowFieldCellComponent> flow)`. Şartlar: sınır içinde, yürünebilir, `Distance` sonlu, citadel'e Öklid uzaklığı ≥ `SpawnMinDistance`; Edge modunda ek olarak kenara uzaklık < `SpawnEdgeDepth`.
  - `static int2 SpawnRules.DefaultPoint(...)`: aynı parametreler; izinli hücreler içinde citadel'e en uzak olan. Hiç yoksa `int2(-1)`.
  - `static void SpawnRules.CollectSpawnCells(int2 start, int cellCount, int width, int height, NativeArray<FlowFieldCellComponent> flow, NativeList<int> result)`: başlangıçtan 4-komşulu BFS ile yürünebilir ve ulaşılabilir hücreler (sokakları doldurur). Yasak bölgeye taşmaya izin var; nokta kuralı yalnızca tıklanan hücre için.

- [ ] **Step 1: Testleri yaz:**
  - `FreePoint_RejectsTooClose`: citadel'den 59 hücrelik yürünebilir hücre reddedilir, 61 kabul.
  - `Edge_RejectsInterior`: Edge modunda 61 uzaklıkta ama kenardan 10 hücre içerideki hücre reddedilir; kenardan 2 hücredeki kabul.
  - `SpawnPoint_InUnreachableCourtyard_IsRejected`: binalarla çevrili avlu (`Distance` sonsuz) reddedilir.
  - `Collect_StaysOnReachableCells`: döndürülen tüm hücreler yürünebilir ve `Distance` sonlu; sayı istenen kadar.
  - `Default_IsFarthestAllowed`.
  - Kuşatma testi `Preparation_ShopAndSpawnPoint_Work`: geçerli `SetSpawnPoint` → birimlerin ortalama konumu tıklanan noktaya 15 hücreden yakın; geçersiz nokta → `SpawnPoint` değişmez.
- [ ] **Step 2: FAIL.** **Step 3: Uygula.**
- [ ] **Step 4: PASS**, tüm testler. `BalanceReport` sayıları değişecek; yeni değerleri not et (Task 9'da belgeye girer).
- [ ] **Step 5: Commit:** `Doğma noktası: serbest nokta ve harita kenarı modları`.

### Task 8: Görseller ve seçim ekranı

**Files:**
- Create: `Assets/Scripts/Presentation/CityView.cs`:
  - `CityMap`'ten bina mesh'leri üretir: her binanın hücreleri satır koşularına bölünür, bitişik eş koşular dikdörtgene birleştirilir, her dikdörtgen yüksekliği `HeightMeters / 2.5` hücre olan bir kutu olur.
  - Mesh'ler 32 bitlik indeksle ve en fazla 200.000 köşe olacak şekilde parçalanır.
  - Bina rengi türe göre hafifçe değişir.
  - Kök nesne `-(WindowMin)` konumuna kaydırılır.
  - Pencere dışını 4 yarı saydam koyu quad karartır; `MapState.Version` değişince güncellenir.
- Modify: `Assets/Scripts/Presentation/GroundOverlayView.cs`:
  - Zemin dokusu hücre türü rengiyle boyanır: Yol koyu gri, Yeşil yeşil, Su `#2E6FD8` mavi, Köprü kahve, Bina koyu taban.
  - Izgara boyutu değişince doku yeniden oluşturulur.
  - Preparation'da doğma maskesi gösterilir: izinli hücreler yarı saydam yeşil, yasak yürünebilir hücreler yarı saydam kırmızı.
  - İmleç altındaki doğma dairesi önizlenir: `CollectSpawnCells` sonucunun sınırı; yarıçap ≈ √(birim / UnitsPerSpawnCell / π).
- Create: `Assets/Scripts/Presentation/MapSelectPanel.cs` (IMGUI, Türkçe):
  - hazır şehir düğmeleri;
  - arama kutusu ve "Ara" düğmesi, en fazla 5 sonuç;
  - enlem/boylam alanları (virgül ve nokta kabul edilir, geçersizse kırmızı uyarı);
  - "Haritayı indir" düğmesi, ilerleme metni ve hata metni;
  - önizleme: `CityMap` hücreleri 320 px dokuda; 1. tur penceresi ve tüm alan çerçeveli;
  - uygunluk sonucu: `ReasonTr` ya da "Uygun ✓";
  - "Bu şehirde başla" (yalnızca `Ok` iken) ve "Boş arazide oyna" (`LoadEmptyMap`).
- Modify: `Assets/Scripts/Presentation/HordeHUD.cs`:
  - MapSelect fazında paneli çizer.
  - Preparation'da koridor düğmelerinin yerine "Haritaya tıklayıp çıkış noktasını seç" yazısı ve sol tıkta `HordeBridge.Send(SetSpawnPoint, pos)`.
  - Geliştirici kutusu: "Deneysel: sadece harita kenarından çıkış" → `SpawnRule` (GameConfig yazımı `HordeBridge.SetSpawnRule(SpawnRule)` üzerinden).
  - "Harita değiştir" düğmesi.
  - "© OpenStreetMap katkıcıları" köşe yazısı.
- Modify: `Assets/Scripts/Presentation/HordeGameRoot.cs`: `CityView` bileşeni eklenir. Seçim ekranı `CityMapService`'i `GeoCache(Application.persistentDataPath + "/maps")` ve `OsmClient` ile kurar.
- Modify: `Assets/Scripts/Presentation/StrategyCameraController.cs`: tur başında ve harita yüklenince kameraya kaleyi çerçevele.

**Interfaces:**
- Consumes: `CityMapService.LoadAsync`, `MapSuitability.Check`, `BundledMaps.List`, `Geocoder.SearchAsync`, `HordeBridge.LoadCity/LoadEmptyMap/ChangeMap/MapState/SetSpawnRule`, `SpawnRules.IsAllowed/CollectSpawnCells`.

Testler: bu task görsel ağırlıklı. Otomatik test yerine Play modunda manuel doğrulama yapılır (unity-mcp `Unity_Camera_Capture` + konsol).

- [ ] **Step 1: Uygula** (yukarıdaki dosyalar).
- [ ] **Step 2: Derleme:** konsolda hata yok, tüm EditMode testleri PASS.
- [ ] **Step 3: Play modu kontrol listesi** (her madde için ekran görüntüsü ya da log):
  1. MapSelect paneli açılıyor; "Kadıköy" → önizleme deniz mavi, binalar görünüyor, "Uygun ✓".
  2. "Bu şehirde başla" → bloklu binalar ve mavi deniz, kale karada, kale meydanında bina yok.
  3. Preparation'da yeşil/kırmızı maske görünüyor; kale dibine tıklama → "Buradan çıkılamaz"; uzak sokağa tıklama → sürü oraya diziliyor.
  4. Kuşatma → sürü sokaklardan akıyor, binaların ve suyun içinden geçmiyor.
  5. Zafer → 2. tur → pencere büyümüş, karartma geri çekilmiş, binalar yerinde.
  6. Edge kutusu açık → içeri tıklama reddediliyor, kenar kabul.
  7. Enlem kutusuna "41,03" yazılıyor → kabul; "abc" → uyarı; ağ kapalıyken indirme → Türkçe hata ve hazır şehir önerisi.
  8. Köşede "© OpenStreetMap katkıcıları".
- [ ] **Step 4: Commit:** `Arayüz: harita seçim ekranı, şehir görünümü, doğma maskesi`.

### Task 9: Uçtan uca kuşatma, rapor ve belgeler

**Files:**
- Test: `Assets/Tests/Editor/Map/CitySiegeTests.cs`
- Modify: `Docs/GELISTIRME_NOTLARI.md` (yeni bölüm: harita, kontroller, karar listesi, denge ve performans sayıları, açık işler)

- [ ] **Step 1: Testleri yaz:**
  - `CitySiege_Kadikoy_UnitsAdvance`: 10.000 birim, varsayılan doğma, 60 sn. Ortalama citadel mesafesi başlangıca göre ≥ %30 azalmış; birimlerin tamamı yürünebilir hücrelerde (hiçbiri `Building`/`Water` hücresinde değil). `[MapReport] city=kadikoy ...` loglanır.
  - `CitySiege_AllBundled_Report` (`TestCase` × 4): her hazır şehir için uygunluk, site, savaş sonucu ve süre `[MapReport]` olarak loglanır. Sadece uygunluk `Ok` assert edilir.
- [ ] **Step 2: Çalıştır:** PASS, rapor satırları log'da.
- [ ] **Step 3: Belgeyi güncelle:** rapor tablosu, `flow320` süresi, spec'ten sapma (GridOrigin), bilinen sorunlar.
- [ ] **Step 4: Commit:** `Testler: şehir kuşatması uçtan uca, rapor ve notlar`.
