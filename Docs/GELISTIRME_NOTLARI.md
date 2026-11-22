> **22 Kasım 2026: yön değişti.** Bu belge rafa kalkan zombi sürüsü moduna ait. Güncel iş (ortaçağ kuşatma savaşı) için **`Docs/SAVAS_DURUM.md`** dosyasını oku.

# Horde Simulator: Geliştirme Notları (Claude, 19 Kasım 2026)

Bu belge, Yavuz yokken yapılan geliştirmeyi özetliyor: ne eklendi, nasıl çalışıyor, neler doğrulandı ve neler hâlâ açık.

## Kısaca durum

- Tam oyun döngüsü ECS üzerinde çalışıyor: **Hazırlık → Kuşatma → Zafer/Yenilgi → bir sonraki dalga / yeni run**.
- Kale artık **yıkılabilir segmentlerden** oluşuyor, kendini her dalgada yeniden kurup güçleniyor ve yarıldığı yönleri **hatırlıyor**.
- Sürü, akış alanında (Dijkstra) **en zayıf duvara** yöneliyor, duvara saldırıyor, gedik açılınca içeri akıyor ve Citadel'i yıkıyor.
- Kale Komutanı yapay zekası baskı haritasını okuyor ve sınırlı haklarını **telgraflayarak** (önce çember, sonra etki) kullanıyor. Bekleme süresi yok.
- Sürünün 5 yeteneği hak sistemiyle çalışıyor (bekleme süresi yok), hazırlıkta Akın Puanı ile satın alınıyor.
- Meta ilerleme: biyokütle + 5 kalıcı geliştirme, JSON olarak kaydediliyor.
- Prototip HUD (IMGUI), kamera kontrolü, efektler, ceset/ısı haritası zemin katmanı.
- **Sahne düzenlemek gerekmiyor**: `HordeGameRoot` oyun başlarken kendini kuruyor.
- **Gerçek dünya haritası** eklendi: OpenStreetMap'ten şehir, kale şehre kuruluyor (aşağıda "Gerçek dünya haritası" bölümü).
- 92 adet EditMode testi var, hepsi geçiyor (aşağıda).

## Nasıl çalıştırılır

1. `SampleScene`'i aç ve Play'e bas. `HordeGame` nesnesi otomatik oluşur; eski statik `Castle` nesnesi gizlenir, yerine ECS'ten çizilen yıkılabilir kale gelir.
2. Hazırlık ekranında koridoru seç (Merkez/Sol/Sağ/Yayılmış) ve yetenek hakkı satın al.
3. **KUŞATMAYI BAŞLAT**.

### Kontroller
| Tuş | İş |
|---|---|
| WASD / ok tuşları, sağ tık sürükle | Kamerayı kaydır |
| Fare tekerleği | Yakınlaştır/uzaklaştır |
| Q / E | Kamerayı döndür |
| F | Kaleyi çerçevele |
| Space | Duraklat |
| 1 / 2 / 3 | 1x / 2x / 4x hız |
| Z X C V B | Yetenekler (Asit, Kuduz Hücum, Sahte Akın, Zırh Kabuğu, Ceset Patlatma) |
| Sol tık | Hazırlık: çıkış alanını boya (sürükle) · Kuşatma: seçili yeteneği zemine kullan |
| Esc / sağ tık | Hedeflemeyi iptal et |
| H | Baskı ısı haritası aç/kapa |

## Mimari (modüller)

Her özellik ayrı klasörde ve kendi sisteminde. Sistemler `HordeSimulationGroup` içinde şu sırayla çalışıyor:

```
GameFlow → CastleBuild → FlowField → UnitSpawn → SwarmAbility → UnitMovement →
WallDamage → Tower → Commander → Defender → UnitDamage → CorpseRamp
```

| Klasör | İçerik |
|---|---|
| `ECS/Core` | `GameConfig` (tüm denge sayıları), `GameState`, komut tamponu, `BattlefieldData` (hücre ızgaraları), `GameBootstrapSystem`, `GameFlowSystem` (durum makinesi) |
| `ECS/Castle` | `CastleLayout` (dalgaya göre kale planı), `CastleBuildSystem`, `WallDamageSystem` (hasar, tamir, asit, gedik, baskı) |
| `ECS/Systems` | `FlowFieldSystem` (Dijkstra, duvar maliyetli), `UnitMovementSystem`, `UnitSpawnSystem` |
| `ECS/Combat` | `TowerSystem` (okçular), `UnitDamageSystem` (hasar bölgeleri → ölüm → ceset) |
| `ECS/Defense` | `CommanderSystem` (yapay zeka), `DefenderSystem` (çıkış yapan şövalyeler) |
| `ECS/Abilities` | `AbilityCatalog` (sayılar), `SwarmAbilitySystem` |
| `ECS/Corpses` | `CorpseRampSystem` (opsiyonel, varsayılan kapalı) |
| `Presentation` | `HordeBridge` (ECS ile MonoBehaviour arasındaki tek kapı), `HordeGameRoot`, `CastleView`, `FxView`, `GroundOverlayView`, `HordeHUD`, `StrategyCameraController`, `HordeMeta` (kayıt) |
| `Tests/Editor` | Başsız kuşatma simülasyon testleri |

**Kurallar:**
- Arayüz simülasyona yalnızca `HordeBridge.Send(GameCommandType...)` ile yazar, yani HUD ileride uGUI veya UI Toolkit ile değiştirilebilir.
- `BattlefieldData` dizilerine dokunan her sistem `GetSingletonRW<BattlefieldData>()` ve ardından `state.CompleteDependency()` çağırır. Bu kuralın atlanması, testlerin yakaladığı bir hataya yol açtı: duvar sistemi saldıranları sıfır görüyordu.
- Yeni yetenek eklemek için: `AbilityType` enum'una ekle → `AbilityCatalog`'a satır yaz → `SwarmAbilitySystem`'de işle → HUD'da adını ver.

## Önemli tasarım kararları (benim aldıklarım, kontrol et)

1. **Duvarlar akış alanında "maliyetli geçilebilir" hücreler.** Sürü en ucuz (zayıf, yakın) duvara yöneliyor. Duvar hasar aldıkça maliyeti düşüyor ve sürü saniyede bir yeniden yön buluyor. Tamir edilen duvardan sürü uzaklaşabiliyor.
2. **Duvara temas kuralı:** Kırılabilir bir duvara değen birim o duvara saldırıyor, tek "en iyi" geçiş noktasında kuyruğa girmiyor.
3. **Kalabalık modeli:** Hücre kapasitesi 10. Dolu bir hücreye sadece daha kalabalık bir hücreden gelen girebiliyor. Kalabalık hücrelerde birimler boş tarafa kayıyor.
4. **Canlı yığın görseli:** Kalabalık hücrelerdeki birimler yükseliyor, duvara yaslanan sürü bir tümsek gibi görünüyor. Ceset rampası mekaniği kapalıyken de hook'u görsel olarak taşıyor.
5. **Saldırıların isabet kapasitesi var:** Ok salvosu en fazla 24 birim, mancınık 220, katran 120, şövalye darbesi 3 birim vuruyor. Bu olmadan yoğun yığınlarda tek salvo yüzlerce birimi siliyordu.
6. **Komutan tek seferde tek hamle yapıyor**, iki hamle arasında en az 2,5 sn bırakıyor ve her hamleyi 1,5–2 sn önceden çemberle gösteriyor (okunabilirlik).
7. **Kale hafızası:** Bir yönden gedik açılırsa, aynı run'ın sonraki dalgalarında o yöndeki duvarlar her gedik için +%25 can alıyor (en fazla +%75). Yeni run'da hafıza sıfırlanıyor.
8. **Dalga büyümesi:** Her dalgada kale canı +%18, kule gücü +%12. 2. dalgada köşe kuleleri, 3. dalgada arka kuleler, 4. dalgada Citadel çevresinde iç çit, 5. dalgada Citadel okçuları ekleniyor. Komutanın hakları da dalgayla artıyor (mancınık 2. dalgadan, şövalyeler 4. dalgadan itibaren).
9. **Ceset rampası** (dokümandaki §7) kodlandı ama **varsayılan kapalı**. Hazırlık ekranındaki "Deneysel: ceset yığını rampa olsun" kutusuyla açılıyor. Cesetler her durumda sayılıyor, çünkü Ceset Patlatma yeteneği onları kullanıyor.

## Test sonuçları (batchmode, EditMode)

(Bu bölüm harita öncesi ilk ölçümdür; güncel sayılar "Gerçek dünya haritası" bölümünde.) Denge raporu, **yetenek kullanmadan**, sadece sürü ile kalenin karşılaşması:

| Senaryo | Sonuç | Süre | Sağ kalan | İlk gedik |
|---|---|---|---|---|
| 10.000 birim, 1. dalga | Zafer | 103 sn | %73 | 64 sn |
| 10.000 birim, 3. dalga | Zafer (kıl payı) | 184 sn | %14 | 127 sn |
| 14.000 birim, 5. dalga | Zafer | 143 sn | %17 | 75 sn |

Simülasyon kare başına ~1 ms tuttu (10.000 birim). Bu ölçüm Burst derlemesi tamamlanmadan da alınmış olabilir, gerçek performans profiler ile ölçülmeli.

Yorum: 1. dalga kolay (öğretici gibi), 3. dalga "tutacak mı?" geriliminde. 5. dalgada 14.000 birimle (Kuluçka geliştirmesi ~5. seviye) kazanılıyor. Bu sayılar oynanarak ayarlanmalı; hepsi `GameConfig.Default` içinde ya da sahnedeki `GameConfigAuthoring` bileşeninde.

**Gerçek sahnede doğrulama (Editor, Play modu):** SampleScene'de 10.000 birim spawn oldu ve kale 41 segmentle kuruldu. Kuşatma başlatıldı; yaklaşık 68. saniyede kapı çevresinde 2 sur yıkılmıştı. Komutan katran ve tamir kullandı, sürü gedikten içeri akıp Citadel'i sardı. Konsolda hata yoktu. Bu kontrolde görüntüyü Scene View'den aldım, IMGUI HUD'u (Game View) görsel olarak kontrol etmedim.

Testleri çalıştırmak için: Unity'de **Window → General → Test Runner → EditMode → Run All**, ya da editör kapalıyken `bash Tools/run-editmode-tests.sh` (filtreli: `bash Tools/run-editmode-tests.sh "HordeSimulator.Tests.CitySiegeTests"`). Tam çalıştırma birkaç dakika sürer; 92/92 geçiyor.

## Gerçek dünya haritası (20 Kasım 2026)

Oyun artık boş arazi yerine **gerçek bir şehir** üzerinde oynanabiliyor: OpenStreetMap verisi hücre ızgarasına çevriliyor, binalar ve su sürü için geçilmez, kale şehrin içinde bir "savunma yerine" kuruluyor. Tasarım: `Docs/specs/2026-11-19-gercek-dunya-haritasi-tasarim.md`.

### Nasıl oynanır
1. Oyun açılınca **Harita Seç** paneli gelir (`MapSelectPanel`). Dört hazır şehir var: **Kadıköy, Paris Cité, Manhattan, Rothenburg**. Hazır şehirler internetsiz yüklenir (`StreamingAssets/Maps`).
2. İstersen **arama kutusuna** yer adı yaz (Nominatim) ya da **enlem/boylam** gir. Veri Overpass'tan indirilir ve yerel önbelleğe yazılır. Uygun olmayan alan (az bina, ulaşılamaz, savunma yeri yok) Türkçe nedenle reddedilir.
3. Hazırlıkta haritada **doğma maskesi** görünür: yeşil = sürü buradan başlayabilir, kırmızı = kaleye çok yakın ya da geçilmez. **Sol tık + sürükle** ile sürünün çıkış alanını **fırçayla boya** (Küçük/Orta/Büyük fırça). Birden fazla alan boyanabilir; sürü boyalı hücrelere eşit dağılır. Boyanabilecek alan sınırlı: birim sayısı / 8 hücre (10.000 birim → 1250 hücre), yani sürü her yere inceltilemez. Yasak hücreler boyanmaz. **Temizle** boyayı siler ve sürüyü varsayılan noktaya (kaleye en uzak izinli yer) döndürür.
4. **Kenar** anahtarı: açıkken sürü yalnızca pencere kenarından başlayabilir (kapalıyken serbest nokta).
5. **Harita değiştir** düğmesi Harita Seç paneline döner. Yenilgide aynı haritada yeni run başlar, zaferde bir sonraki dalgada pencere büyür (160 → 200 → ... en çok 320 hücre, 1 hücre = 1 m).

### Mimari
- `Map/` klasörü ECS'ten bağımsız boru hattı: `Osm` (istemci, ayrıştırıcı, önbellek), `Geo` (projeksiyon, hazır şehirler, geocoder), `Raster` (`MapRasterizer`: yol/su/yeşil/bina/köprü hücreleri, `BuildingInfo`), `DefenseSiteSelector` (kale yeri), `MapSuitability` (uygunluk), `CityMapService` (indir + ayrıştır + rasterla).
- ECS tarafı: `MapData` (hücreler, kale yeri), `MapState` (pencere boyutu/başlangıcı, `CastleOffset`, sürüm), `MapBuildSystem` (pencereyi keser, ızgarayı ve `BattlefieldData.Terrain` dizisini kurar, kaleyi yere taşır, bina/suyu akış alanında geçilmez yapar), `SpawnRules` (doğma izin kuralları: kaleden uzaklık, geçilebilirlik, kenar).
- Görünüm: `CityView` (bina blokları, su, meydan), `GroundOverlayView` (arazi dokusu, maske, imleç), `MapSelectPanel` (IMGUI). Hepsi simülasyona yalnızca `HordeBridge` ile erişir (`LoadCity`, `LoadEmptyMap`, `ChangeMap`, `SetSpawnRule`).
- Oyun akışı: Önyükleme → `MapSelect` → (LoadMap) → Hazırlık → Kuşatma → Zafer/Yenilgi. Eski koridor kuralı kaldırıldı; yerine doğma noktası geldi.

### Karar listesi (kontrol et)
- **Doğma uzaklığı kale merkezinden ölçülüyor** (spec "savunma bölgesinden" diyor). Ayak izine göre 60 hücre bırakılırsa 160'lık pencerede neredeyse hiç geçerli hücre kalmıyor. Tek sabit/formül değişikliği.
- **`GridOrigin` 0 kalıyor, spec'ten sapma.** Spec "pencere büyüyünce binaların dünya konumu değişmemeli" diyordu; mevcut sistemler dünya = hücre koordinatı varsayıyor. Bunun yerine `CityView` şehir meshini kaydırıyor, kale ve bina şehir hücrelerinde aynı yerde kalıyor (testle doğrulandı). Bedeli: dalgalar arası dünya koordinatı değişiyor, ama kamera zaten yeniden çerçeveleniyor.
- **Kale suya taşmamalı** (spec). Planın %10 toleransı sert ret olarak kalıyor ama skora su cezası eklendi, kuru adaylar kazanıyor. Kale meydanı (ayak izi + 3 hücre) zemine çevriliyor, bu en çok 3 hücre suyu da kapatabilir (kabul edildi).
- **`BuildingInfo` struct yerine sınıf** (rasterleyici listede yerinde değiştiriyor).
- **Overpass ilişki filtresi:** yalnızca `multipolygon` ilişkileri alan olarak rasterlanıyor; `highway`/`waterway` ilişkileri rota olduğu için istenmiyor (veri küçülüyor). Nadir bir çok-poligonlu yaya meydanı eksik kalabilir.
- Kapanmayan çok-poligon halkaları atılıyor (Overpass tam geometri döndüğü için kapanmayan halka eksik veri demek). Pencereyi aşan çok büyük göl/orman nadiren eksik olabilir.
- Hazır şehirler `StreamingAssets/Maps` içinde JSON, açılışta internet gerekmiyor.

### [MapReport] tablosu (`CitySiegeTests`, 10.000 birim, varsayılan doğma, 160 pencere, 1. dalga)
Savaş ölçümü yetenek kullanmadan, 120 sn sanal süre sınırıyla. Hepsi sınır dolmadan bitti.

| Şehir | Site | Ulaşılabilir (uygunluk) | Bina | Su | Doğma | Sonuç | Süre | Sağ kalan |
|---|---|---|---|---|---|---|---|---|
| Kadıköy | (160,160) | %96 | 2066 | %3,9 | (1,160) | Zafer | 72,4 sn | 9387 |
| Paris Cité | (176,168) | %89 | 632 | %19,6 | (1,14) | Zafer | 89,9 sn | 7707 |
| Manhattan | (156,160) | %90 | 1367 | %0,1 | (3,1) | Zafer | 74,6 sn | 8363 |
| Rothenburg | (156,156) | %95 | 1422 | %1,5 | (160,155) | Zafer | 90,1 sn | 9283 |

- Dört şehir de uygunluk denetimini geçiyor. Hiçbir şehirde bir birim bina/su hücresinde durmadı (0).
- `CitySiege_Kadikoy_UnitsAdvance`: 60 sn'de ortalama citadel mesafesi 76,3 → 7,0 (%91 kapandı), 9434/10000 sağ.
- 160 pencerede Kadıköy: 11.305 geçilmez, 12.040 açık hücre (meydan hariç). Kale meydanında 1775 hücre temizlendi, bunun 950'si önceden geçilmezdi.
- **`flow320` (320x320 akış alanı Dijkstra): 93 ms** (en iyisi; ilk çalıştırma 99 ms; hedef < 200 ms). Görev kaydında bir koşuda 15 ms görülmüştü, yani 15–100 ms aralığı, ölçüme göre değişiyor. 320 pencerenin yalnızca 53.164/102.400 hücresi (%52) kaleye ulaşıyor.
- Simülasyon maliyeti: 10.000 birim ~2,2 ms/kare (batchmode). Dört şehir toplam ~20 sn gerçek süre tutuyor.

### Yeni denge sayıları (boş arazi, yetenek yok, varsayılan doğma)
Varsayılan doğma noktası artık "en uzak izinli hücre" (boş haritada köşe (0,0)); bu yüzden 1. dalga eskisinden (103 sn) çok daha kısa sürüyor.

| Senaryo | Sonuç | Süre | Sağ kalan | İlk gedik |
|---|---|---|---|---|
| 10.000 birim, 1. dalga | Zafer | 75,1 sn | 7757 | 36,5 sn |
| 10.000 birim, 3. dalga | Zafer | 97,6 sn | 4413 | 46,5 sn |
| 14.000 birim, 5. dalga | Zafer | 121,1 sn | 3861 | 55,5 sn |

3. dalga eskiden "kıl payı" (%14 sağ kalan) idi, şimdi %44. Yani **3. dalga kolaylaştı**: sürü artık uzak köşeden gelip kalenin tüm cephesine daha dağınık ulaşıyor. Denge elden geçirilmeli (kale canı, kule gücü ya da doğma uzaklığı).

### Play modunda doğrulama (Editor)
- Kadıköy yüklendi: 2066 bina, site (160,160), %96 ulaşılabilir. Bina blokları, mavi deniz, meydan, karartma, yeşil/kırmızı maske ve işaret görünüyor.
- Çok yakın tıklama reddedildi, güneydeki uzak hücre (70,2) kabul edildi. Kuşatmada birimler sokakları izledi, bina hücresinde 0 birim, citadel ~83. sn'de yıkıldı (7025/10000 sağ).
- 2. dalga: pencere 200, kale ve binalar hizalı. Konsolda hata yok.
- Düzeltme sonrası: pencere içinde karartma bandı yok (52° eğimde), Kenar kuralına geçince sürü kenar noktasında kalıyor, iç tıklama reddediliyor.
- **Doğrulanmadı:** IMGUI harita paneli görsel olarak yakalanamadı (Scene View IMGUI göstermiyor); yükleme yolu aynı herkese açık API'lerle sürüldü. İnsan gözüyle bir kez bakılmalı. Arama (Nominatim) ve Overpass indirme gerçek ağla otomatik denenmedi.

### Açık işler (insanın bakması gerekenler)
- **Kadıköy merkezi denizden ~275 m içeride**, bu yüzden deniz sadece KB köşede (%3,9 su). Gerçek bir "sahil kalesi" testi için merkezi ~300 m batıya kaydırıp veriyi yeniden çekmek iyi olur.
- **Pencerenin yalnızca ~%52'si kaleye ulaşıyor** (hazır şehirlerde %48–52). Geri kalanı suyla/binalarla kapalı adalar. Doğma maskesi bunları kırmızı gösteriyor ama oyuncuya nedeni anlatılmıyor.
- **Overpass genel sunucusu güvenilmez** (429/504, "remark" ile kısmi sonuç). Hata durumu önbelleğe yazılmıyor ve yeniden deneniyor, ama Steam sürümü için **kendi Overpass sunucusu** ya da önceden hazırlanmış şehir paketleri gerekir. İndirmede toplam süre sınırı yok (en kötü ~6 dk bekleme), iptal bayrağı eksik.
- **Önbellek anahtarı sürümsüz**: sorgu ya da rasterleyici değişirse eski önbellek kullanılır; sınırsız büyür, kayıt atomik değil.
- **HUD (IMGUI) ~560 satır**, tek dosyada. Steam için uGUI/UI Toolkit'e taşınmalı (mantık `HordeBridge`'de olduğu için kolay).
- Doğma kuralı (Kenar) kaydedilmiyor.
- Küçük, ertelenen: arazi dokusu CPU'da okunabilir kalıyor, imleç her hücrede dokuyu baştan yüklüyor, Unlit zemin gölge almıyor, pencere kenarında 1 hücrelik bilineer karışım, `Bridge` yol erişimi sayılmıyor, bina sayısı sınır kutusu merkezine göre, bazı rasterleyici köşe durumlarında (çapraz kıyı sızıntısı, tersten başlayan halka birleştirme) test yok.
- Test kapsamı: arayüz (`MapSelectPanel`, `CityView`) otomatik test edilmiyor, yalnızca Play modunda elle denendi.

## Şehir savunması yapay zekası (İş 2, 20 Kasım 2026)

Tasarım: `Docs/specs/2026-11-20-sehir-savunmasi-tasarim.md`

**Ne değişti:** Şehir haritasında ortadaki kale ve kale meydanı kalktı; şehir olduğu gibi duruyor. Her dalga yapay zeka bir bütçeyle şehrin gerçek binalarından savunma kuruyor:

- **Sığınak** (mavi bina, bayrak direği): asıl hedef. 1–2. dalgada 1, 3–4. dalgada 2, 5. dalgadan itibaren 3 sığınak var. Hepsi yıkılınca zafer gelir. Vatandaşlar 3. işte eklenince hedef onlar olacak.
- **Okçulu bina** (turuncu): içinde okçu olan bina. Okçu sayısı binanın büyüklüğüne ve yüksekliğine bağlı.
- **Barikat** (kahverengi alçak blok): dar sokağı kapatan, yıkılabilir engel.
- **Sıradan binalar geçilmez.** Yıkılan sığınak, okçulu bina ve barikat **enkaza** döner. Enkaz yürünebilir ama birimleri %40 yavaşlatır ve yol hesabında ek maliyet taşır.

**Yapay zeka nasıl karar veriyor (puanlama + yol analizi):** `ECS/Defense/CityDefensePlanner.cs`

1. Sığınak adayı binaları puanlıyor: büyüklük, yükseklik, merkeze yakınlık. En az 2 yönden yol erişimi şart.
2. Pencere kenarındaki 24 giriş noktasından sığınağa en kısa yolları çıkarıp hücre başına "trafik" sayıyor.
3. En yoğun ve en fazla 5 hücre genişliğindeki sokaklara barikat koyuyor. Her barikattan sonra yolları yeniden hesaplıyor. Barikatlara bütçenin en fazla %40'ını ayırıyor.
4. Kalan bütçeyle, menzilinde en çok trafik gören binalara okçu yerleştiriyor.
5. 4 aday plan arasından en çok yolu kapatanı seçiyor.
6. **Hafıza:** sürünün hangi yönden çıktığını (8 yön) kaydediyor ve sonraki dalgada o yönden gelen yollara daha çok ağırlık veriyor. Yeni run'da sıfırlanıyor.

Kararların nedenleri hazırlık ekranındaki "Şehir Savunması" panelinde yazıyor, örneğin "6 barikat: en yoğun yaklaşım yolları kesildi (çoğu güneybatı)".

**Ayarlar** (`GameConfig`):
- Bütçe: `DefenseBudgetBase` 100, dalga başına +25.
- Maliyetler: sığınak 30, okçulu bina 8 + okçu başına 2, barikat hücre başına 1,5.

**Boş arazi modu değişmedi:** şehir yoksa eski kale aynen kuruluyor.

**Ölçümler:**
- Planlayıcı 320×320 haritada, 3 sığınakla ~0,5 sn sürüyor (editörde; ilk sürüm 2 sn idi).
- Kadıköy'de Play modunda (14.500 birim, varsayılan çıkış) 116. saniyede sığınak düştü ve zafer geldi. 3 okçulu binadan 1'i yıkıldı; 6 barikatın hiçbirine dokunulmadı, sürü etraflarından dolaştı.
- 4 hazır şehirde 10.000 birimle 120 sn'lik testlerde hiçbir kuşatma bitmedi (sonuç: "devam ediyor").

**Açık işler (İş 2):**
- **Denge:** tek dalgada hâlâ çok birim hayatta kalıyor. Asıl denge ayarı 4. işte (turlar ve kalıcılık) yapılacak. Hedef: tek bir dalga şehri asla bitirmesin.
- **Barikatlar kolayca dolaşılıyor:** sürü başka sokaktan gidebiliyor. İleride yapay zeka bütün yaklaşım yollarını birlikte kapatmayı (min-cut) deneyebilir.
- **Birden fazla sığınakta** doğma mesafesi kuralı yalnızca ilk sığınağa göre ölçülüyor.
- **Görseller sade:** okçular bina üstünde tek bir işaret, binalar yıkılınca düz enkaz oluyor.

### Güncelleme: güvenli bölge (mahalle) ve rastgelelik (20 Kasım 2026)

Yavuz'un isteğiyle (Zombies Aren't Real'deki "safe zone" görünümü) değişti:

- **Sığınak artık tek bina değil, bir mahalle bölgesi.**
  - Boyut 1. dalgada yaklaşık 130 m; her dalga büyüyor, en fazla 200 m.
  - Bölgeyi kesen **her sokak barikatla kapatılıyor**, bu yüzden sürü etrafından dolaşamıyor. Bu, eski "barikatlar kolay dolaşılıyor" açığını kapattı.
  - Bölgenin en büyük 3 binası (dalgayla 5'e kadar) sığınak, yani hedef.
  - Okçulu binalar bölgenin çevresinde.
- **Görünüm:**
  - Bölgedeki binalar açık mavi, sığınaklar koyu mavi, barikatlar sarı.
  - Bölge sınırı ayrıca parlak bir çizgiyle çiziliyor, ama uzaktan zor seçiliyor (aşağıda açık işlerde).
  - Seçim ekranı önizlemesi de bölgeyi gösteriyor.
- **Rastgelelik:** yapay zeka en iyi 4 plan arasından puan ağırlıklı rastgele seçiyor.
  - Aynı şehirde her yeni oyun farklı bölge kurabiliyor: 10 denemede şehir başına 3–4 ayrı yer çıktı.
  - Tohum haritaya ve oyun sırasına bağlı; önizleme ilk oyunun planını gösteriyor.
- **Harita:** ilk tur penceresi 240 hücre (600 m), dalga başına +40, en fazla 320.
- **Ayarlar:**
  - Barikat hücresi 0,6.
  - Bütçe 140 + dalga başına 30.
- **Ölçümler:**
  - Planlayıcı 320'lik haritada yaklaşık 0,5 sn sürüyor.
  - 4 hazır şehirde 10.000 birimle 120 sn içinde kuşatmalar bitmiyor ("devam ediyor"), sağ kalan 6.800–8.800.
  - 100/100 test geçiyor.
- **Açık işler:**
  - Bölge şimdilik kare; sokaklara uyan düzensiz sınır sonraya kaldı.
  - 5. dalgadan sonra ikinci bölge henüz yok.
  - Parlak sınır çizgisi uzaktan zor seçiliyor.

## Vatandaşlar (İş 3, 20 Kasım 2026)

Tasarım: `Docs/specs/2026-11-20-vatandaslar-tasarim.md`. Yavuz "istediğin gibi çalış" dedi; sayıları Claude seçti, hepsi `GameConfig`'te.

- **Dağılım:** şehirde her dalga 800 + 200×(dalga−1) vatandaş var (en fazla 2000). Bunların %25'i başta sığınaklarda, kalanı sokaklara dağılmış.
- **Kaçış:**
  - Kuşatma başlayınca vatandaşlar 0–6 sn'lik gecikmeyle en yakın sığınağa koşar.
  - Barikatlar onlar için kapı; sürü için değil.
  - Sığınağa ulaşan içeri girer ve sayılır.
- **Yakalanma:** sürünün bulunduğu hücredeki vatandaş birim sayısıyla orantılı olasılıkla yakalanır ve 0,5 biyokütle verir. Bu, kodda tek bir yer (`CivilianSystem`); yaratık kimliği netleşince "enfekte olup sürüye katılır" yapılabilir.
- **Sığınak yıkılınca:** içindekiler çevresine çıkar ve başka bir sığınağa koşar.
- **Zafer (şehirde):** tüm vatandaşlar bitince. Sığınakları yıkmak tek başına zafer değil. Boş arazide kale kuralı aynı.
- **Görünüm:**
  - Vatandaşlar açık sarı-beyaz küçük kapsüller (GPU instancing, `CivilianView`).
  - Üst çubukta "Vatandaş X (Y sığınakta)" yazar.
- **Play kontrolü (Kadıköy, 10.000 birim):** 36. saniyede 158 vatandaş yakalanmış, 410'u sığınakta, 232'si yolda. Konsolda hata yok.
- **Testler:** 104/104 geçiyor; 4'ü yeni vatandaş testi.
- **Güncelleme:**
  - Vatandaşlar 8 hücre (~20 m) içindeki sürüyü fark edip ondan **kaçıyor**; sığınak varsa ona doğru kaymaya devam ediyorlar, yoksa sadece uzaklaşıyorlar.
  - Görünüşleri kapsül yerine küçük beyaz noktalar.
  - Sistem Burst ile derleniyor.
- **Şehir görünümü yenilendi** (Yavuz'un referans görseli):
  - Lacivert zemin, mavi-gri yollar, koyu mavi su, sakin yeşil parklar.
  - Binalar tek renk bej ve daha alçak; dış şehir gri.
  - Sığınaklar sarı, okçulu binalar mor, barikatlar açık camgöbeği; bölge zemini hafif mavi, sınırı camgöbeği.
  - Sürü zehir yeşili; kamera arka planı koyu lacivert.
- **Açık işler:** denge 4. işte yapılacak.

### Güncelleme: düzgün şehir görünümü (20 Kasım 2026)

- **Binalar gerçek OSM şekilleriyle çiziliyor** (`PolygonMesh`: çatı üçgenlenir, her kenara duvar eklenir). Hücre basamakları kalmadı.
  - Oyun mantığı (yol bulma, çarpışma) hâlâ 2,5 m'lik ızgarada; değişen yalnızca görüntü.
  - Kadıköy'de 2059 binanın 2058'i tek halkalı çokgen. İç avlulu binalar eskisi gibi hücre bloklarıyla çiziliyor.
  - Sığınaklar ve okçulu binalar da çokgen; barikatlar hücre bloğu olarak kaldı.
- **Zemin 4 kat ince** (`CityMap.Detail`, 1280×1280): yol, su ve park kenarları düzgün. Bunu yalnızca oyuncunun yüklediği haritalar üretiyor (`CityMapService`); testler hızlı kalsın diye kullanmıyor.
- **Ara sokaklar (21 Kasım güncellemesi):** binaların ortak olmayan duvarları artık şeklin kendisinde 1 m içeri çekiliyor (`FreeWallInsetMeters`). Aynı küçültülmüş şekil hem ızgaraya hem görüntüye gidiyor, yani ekranda görülen her boşluktan sürü geçebiliyor. Bitişik nizam binalar ortak duvarlarında birleşik kalıyor. Önceki sürüm yalnızca ızgarada 0,75 m içeri çekiyordu: Böylece 3–5 m'lik gerçek ara sokaklar 2,5 m'lik ızgarada kapanmıyor; Kadıköy'de bina kaplayan hücreler %18 azaldı.

## Bilinen sorunlar / açık işler

- **Köşe sıkışması:** Birimler kule ile sur arasındaki iç köşelere yığılabiliyor (bir hücrede 1.000+). Orada sadece birkaç birim saldırabildiği için sürü verim kaybediyor. Görsel olarak "tümsek" gibi duruyor ama oynanışta düzeltilmeli. İki aday çözüm var: kule segmentlerinin dış köşelerini pahlamak, ya da saldırı slotlarını hücre yerine duvar yüzeyi boyunca dağıtmak.
- HUD prototip (IMGUI). Steam sürümü için uGUI veya UI Toolkit'e taşınmalı. Mantığın tamamı `HordeBridge`'de olduğu için kolay.
- Görseller basit primitiflerden oluşuyor. Birimler hâlâ `UnitMaterial` (URP Unlit) kullanıyor. Additive ışıklı nokta görünümü için `UnitGlow.shader` var ama Entities Graphics'in istediği DOTS instancing desteği yok, ayrı bir iş.
- Ses yok.
- Kale düzeni sabit kodlu ve 100x100 ızgaraya göre (`CastleLayout`). Harita üretimi veya düzen editörü yok.
- Komutanın eşik değerleri sabit (`CommanderSystem` başında). Zorluk seviyesine bağlanabilir.
- `SceneSetupWizard` hâlâ eski statik kaleyi kuruyor. Zararı yok, çünkü oyun başlarken gizleniyor.

## Değişen eski dosyalar

- `WallSetupSystem.cs` **silindi** (yerine `CastleLayout` + `CastleBuildSystem` geldi). Yedeği oturumun geçici klasöründe.
- `FlowFieldSystem` BFS yerine Dijkstra kullanıyor (8 yön, köşe kesme yok, duvar maliyeti var).
- `FlowFieldCellComponent`: `IsTarget`, `WallCost`, `Distance` alanları eklendi.
- `UnitComponent.cs`: `UnitHealth`, `UnitModifiers`, `UnitState` eklendi. `UnitAuthoring` bunları bake ediyor. Eski bake edilmiş prefab için spawn sistemi eksik bileşenleri kendisi ekliyor.
- `UnitSpawnSystem` artık dalga bazlı: hazırlıkta seçilen koridora diziliyor.
- `HordeSimulator.asmdef` dosyasına `Unity.InputSystem` referansı eklendi (proje sadece yeni Input System kullanıyor).

- **Doğma mesafesi (21 Kasım):** şehir haritalarında sürü, savunulan mahallenin kenarından en az `SpawnDistrictMargin` (30 hücre ≈ 75 m) uzakta doğar; eskiden yalnızca merkezden 60 hücreye bakılıyordu ve kare mahallenin köşesine 3 hücre yakın doğulabiliyordu (`GridSettingsComponent.ProtectHalf`).

### İş 2 ve İş 3 kapanışı (21 Kasım)
- **Sokak takip eden mahalle:** Mahalle artık kare değil. Kare pencereler ucuz bir ön puanla sıralanır; en iyileri merkezlerine en yakın sokak hücresinden "büyütülür": yol uzunluğu `StreetReach` × yarı-boyut (1,25) içindeki her sokak hücresi ve o sokaklara bakan binalar mahalleye girer. Sınır, mahalleden çıkan sokaklardır; barikatlar kare çizgiyi değil bu sokak ağızlarını kapatır (`DefensePlan.DistrictMask`). Test: dışarıdaki hiçbir sokaktan barikat aşılmadan içeri girilemiyor (ızgara + Kadıköy).
- **İkinci mahalle (5. tur+):** Önce ana mahalle seçilir (puan ağırlıklı rastgele), sonra onunla çakışmayan, yaklaşık %60 büyüklüğünde ikinci bir mahalle aranır (`SecondDistrictWave`). Sığınaklar paylaşılır (ikinciye 2 tane); okçular iki mahalle için yeniden planlanır. İkinci mahalle de doğma kuralıyla korunur (`GridSettingsComponent.SecondProtect`).
- **Sınır görünürlüğü:** LineRenderer kare yerine mahallenin gerçek kenarını izleyen iki katmanlı bir mesh var: parlak ince çizgi ve nefes alan (titreşen) geniş bir hale. Zemin rengi ve harita seçim önizlemesi de maskeyi kullanıyor.
- **Sığınak kalmayınca vatandaşlar:** Son sığınak düşünce kaçış alanı pencerenin kenarına yönelir; kenara ulaşan vatandaş haritadan kaçar (`CiviliansEscaped`, biyokütle vermez). Şehir yine düşmüş sayılır (yaşayan vatandaş kalmadı), ama kaçanlar ödülden çıkar; sürü onların yolunu kesmeli. HUD "X kaçtı" gösteriyor.

### İş 4a: kuşatma turları (21 Kasım)
Tasarım: `Docs/specs/2026-11-21-kusatma-kampanyasi-tasarim.md`.
- **Tur döngüsü:** Şehir haritasında bir savaş, bütün vatandaşlar bitmeden sona ererse (sürü tükendi ya da "Geri çekil") ve son tur değilse yeni `GamePhase.RoundOver` fazına geçer. Continue → `Wave++` (şehirde Wave = tur) → hazırlık. Şehirde süre sınırı yok, boş arazide var. 6. turdan (`MaxRounds`) sonra kalan vatandaş varsa Defeat: şehir kurtuldu. Düşen şehir → Continue → MapSelect.
- **Kalıcılık:** Turlar arasında yeni plan yapılmaz ve harita yeniden kurulmaz (`RequestRefit`, `CastleBuildSystem.Refit`). Ayakta kalan yapılara eksik canlarının %50'si (`RoundRepair`) geri verilir. Yıkılan barikatlar %50 canla yeniden kurulur; düşen sığınak ve okçu binaları enkaz kalır. Komutan hakları dolar, cesetler temizlenir. Dışarıdaki vatandaşlar en yakın ayakta sığınağa girer.
- **Sürü:** Hayatta kalanlar (`CarriedUnits`) bir sonraki turun doğan sayısına eklenir. Doğma seçimi korunur (pencere değişmiyor).
- **Ödül:** Şehir düşerse bonus = `VictoryBiomassBonus` × (7 − tur). Biyokütle ve yükseltmeler her yeni şehir kuşatmasında sıfırlanır (`HordeMeta.ResetSiege`); boş arazi eski kalıcı ilerlemeyi kullanıyor.
- **Not:** Pencerenin dalga başına büyümesi (`MapWindowGrowth`) şehirde artık devreye girmiyor: kuşatma boyunca harita 600 m'de sabit, çünkü kalıcı hasar ızgara koordinatlarına bağlı. HUD ordunun kaç tur sonra geleceğini gösteriyor; ordunun kendisi 4d'de.

### İş 4b: yapay zekâ yerleşimi (21 Kasım)
- **Okçular insan gibi yerleşir (`PlaceGarrisons`):**
  1. Önce her sokak girişi (barikat) en az bir okçu binasından görülecek şekilde küçük gözcü postları kurulur (`PostArchers` = 3). Bu, açgözlü bir küme örtme algoritmasıyla yapılır.
  2. Darboğazlar tutulur (`Chokepoints`). Darboğaz, birçok yaklaşım yolunun geçtiği (trafik ≥ 3), ≤ 5 hücre genişliğinde ve mahalleden en az 25 hücre (`ChokepointDistance`) uzaktaki yerdir; köprüler ×2,5 sayılır. En iyi darboğaz için girişler örtülürken bir post kadar bütçe ayrılır.
  3. Kalan bütçe yaklaşım trafiğine göre dengeli dağıtılır.
- **Hafıza artık yerleşimi etkilemiyor:** Sürünün daha önce geldiği yön yerleşimde kullanılmaz; oyuncu taraf değiştirerek yapay zekâyı kandıramaz. Bunu bir test kontrol ediyor.
- **Turlar arası takviye (`CityDefensePlanner.Reinforce`, `Refit` içinde):**
  - Plan yeniden yapılmaz. Yapay zekâ her tur `DefenseBudgetPerWave` kadar ek bütçe alır.
  - Düşen okçu binalarının yerine, görülmeyen girişlere yeni postlar kurar. Enkaz yeniden kullanılmaz.
  - 5. turdan itibaren ayrı kaynakla ikinci bir mahalle açar (2 sığınak, kendi barikatları). Dışarıdaki vatandaşlar ara sırada en yakın sığınağa (yenisi de dahil) girer.
  - Yeni yapılar segment buffer'larının sonuna eklenir (`CityDefensePlanner.Append`); yapı indeksi = segment indeksi kuralı korunur.
- **Bütçe:** `DefenseBudgetBase` 140'tan 180'e çıktı. Kadıköy 1. tur: 29 girişten 28'i görülüyor, 2 darboğaz tutuluyor, harcanan 173/180.

### İş 4c: bombardımanlar (21 Kasım)
- Şehir turlarında komutanın mancınık ve şövalye çıkışı yerine üç bombardımanı var (`ECS/Defense/Bombardment.cs`, saf fonksiyonlar, testli):
  - **Hava Bombası:** tek, ağır patlama (yarıçap 5, 80 hasar, en çok 300 birim). En kalabalık kümenin kütle merkezine atılır.
  - **Alev Bombardımanı:** 8 sn yanan, yavaşlatan geniş alan (yarıçap 6). Barikata ya da sığınağa yığılan kalabalığın üstüne atılır. Aynı yer zaten yanıyorsa atılmaz.
  - **Topçu Barajı:** 6 mermi, ana kütlenin üstüne sırayla düşer (her biri kendi uyarı halkasıyla).
- Hepsinin önce uyarı halkası çıkar (2–2.5 sn). Haklar tur başına (`CastleLayout.FillDefenseCharges(..., city: true)`): bomba 1/2/3 (tur 1/3/5), alev 0/1/2 (tur 2/5), topçu 0/1/2 (tur 3/6). Acil tamir ve kaynar katran şehirde de duruyor.
- İnsan gibi zamanlama: az birime harcamaz (bomba için en az 45, topçu için 150 birim), son hakkını 1.5 kat büyük hedefe saklar, ama bir sığınak saldırı altındaysa eşikler 0.45 katına iner (vatandaşları korumak için son hakkını da harcar). Sıra: topçu > bomba > alev > katran.
- Kadıköy 1. tur, 60 sn: bomba 1/1, katran 1/1 kullanıldı.
- Kale (boş alan) haritasında değişiklik yok.

### İş 4d: savunmacı birimler (21 Kasım)
- `DefenderElement` artık tür taşıyor (`DefenderKind`: şövalye, asker, polis, hücumbotu, helikopter), ayrıca karakol (`Home`), tasma (`Leash`) ve paraşüt (`Drop`) alanları var. `DefenderSystem` hepsini yönetiyor: görüş alanındaki en kalabalık noktaya yöneliyor, yakın dövüşçü içine dalıyor, nişancı menzilini koruyor; tasmalı birim karakolundan uzaklaşmıyor. Kalabalık birimi yıpratıyor, helikopteri yıpratamıyor.
- Saf mantık `ECS/Defense/DefenderUnits.cs` içinde (testli): istatistikler, nerede durabileceği (asker/polis sokakta, tekne suda/köprü altında, helikopter her yerde), yerleştirme ve komutan kararı.
- Komutan çağrıları (önce uyarı halkası, insan önceliğiyle):
  1. **Silahlı Polis** (tur 2+): saldırı altındaki sığınak, içindekilerin üçte birini silahlandırır (4–12 polis, sığınağın yanında kalır). Polisler sığınaktaki sayıdan düşülmez (gönüllüler).
  2. **Paraşütçüler** (tur 3+): 100 asker. Kırılmış bir barikattan ≥30 birim akıyorsa ya da sığınak vuruluyorsa, gedik ile en yakın sığınağın arasına inerler.
  3. **Helikopterler** (tur 4+): 2 helikopter, ana kütleye (≥120 birim) 35 sn ateş eder, sonra gider.
  4. **Hücumbotları** (tur 2+, yalnızca haritada yeterli su varsa): kıyıdaki kalabalığa (≥30) 2 tekne.
- **Ordu** (`ArmyRound` = 4 turundan sonra, yani 5. ve 6. tur): tur başlamadan her sığınağa 4, her barikata 5 asker yerleşir (en çok 72); ayrıca paraşüt ve helikopter hakkı birer artar. HUD'daki "Ordu bu turun sonunda geliyor" ile uyumlu.
- Görseller: asker zeytin yeşili, polis lacivert + beyaz şapka, tekne gri gövde + kabin, helikopter dönen pervaneli (7 m yükseklikte); paraşütçüler ilk 2.5 sn gökten süzülür. Mermiler düz, ince çizgi (tüfeklerin üçte biri çizilir).
- Denge 4e'ye kaldı (100 paraşütçü + ordu güçlü olabilir).

### İş 4e: oyuncu yetenekleri ve denge (21 Kasım)
- **Yeni oyuncu yetenekleri** (`AbilityType` 6–8, hazırlıkta akın puanıyla alınır, kısayol N / M / ,):
  - **Tünel** (3 AP): sürünün %15'i (en çok 800) hedefteki açık sokakta çıkar (çatı, su ya da savunma yapısı olamaz; yakında açık hücre yoksa reddedilir). Barikatları atlamak için.
  - **Karartma** (2 AP): 14 hücre yarıçapta 6 sn boyunca okçular ve nişancı birlikler (asker, polis, tekne, helikopter) ateş edemez. Şövalyeler ve bombardımanlar etkilenmez.
  - **Korku Dalgası** (2 AP): 12 hücre yarıçapta siviller 5 sn donar (kaçamaz, sığınağa giremez, yakalanabilir).
  - **Dev** (barikat kıran birim) İş 5'e (yeni sürü türleri) kaldı.
- **Kural düzeltmesi:** son sığınak düştükten 30 sn sonra (`CivilianEvacSeconds`) dışarıda kalan siviller kaçmış sayılır ve şehir düşer. Önceden kapalı avlulara sıkışan siviller (ne kaçabilen ne yakalanabilen) şehrin hiç düşmemesine yol açıyordu.
- **Denge değerleri** (`GameConfig`):
  - `RoundCarryFraction` = 0.5: hayatta kalanların yarısı sonraki tura geçer. Önceden %100'dü ve sürü 34 bine şişiyordu.
  - `HordeGrowthPerRound` = 0.25: kuşatmada temel sürü her tur %25 büyür (10k, 12.5k … 22.5k), savunmanın büyümesine karşılık.
  - `CityArcherMul` = 2: şehir okçularının ok sayısı. `ShelterArchers` = 4: sığınaklar çatıdan kendini savunur (bütçeden yemez). `CityShelterHealthMul` = 1.5.
  - Önceki hâlinde sabırlı bir oyuncu Kadıköy'ü tek turda (~6 dk) alıyordu; savunma sürünün yalnızca %30'unu öldürüyordu.
- **Kampanya raporu** `CitySiegeTests.CitySiege_Campaign_Report` (Kadıköy, Paris, Rothenburg; pasif oyuncu ve "her 20 sn'de sığınağın yanına tünel kazan" botu; tur başına 600 sn sınır). Tek doğrulama: hiçbir şehir 1. turda düşmüyor. Güncel sonuç: Kadıköy 2. tur (pasif) / 4. tur (tünel), Rothenburg 2. tur, Paris 6 turda düşmüyor (köprüler tutuluyor, 2. turdan sonra hiç ilerleme yok). Sistem çok hassas; asıl ayar oyun testinde yapılmalı.

## Görsel yenileme 1: keskin zemin

- **Hata düzeltildi:** ince çizim haritası (`DetailScale` 4) yol/köprü/nehir genişliklerini oyun hücresi cinsinden kullanıyordu; hepsi 4 kat ince (çoğu tek piksel) çiziliyordu. `MapRasterizer.RasterizeCore(widthScale)`.
- **Zemin artık mesafe alanıyla (SDF) çiziliyor:** `TerrainSdf` (Burst, ~0,45 sn / şehir, şehir başına bir kez) her katman için (R park, G su, B yol, A köprü) kenara uzaklığı dokuya yazar; `Assets/Resources/HordeCityGround.shader` 0,5 eşiğinde tek ekran pikseliyle keser. Her yakınlıkta keskin, yumuşak hatlı kenar; bina gölgeleri zemine düşer (`_ShadowStrength`).
- Dalga başına sadece hücre başına "tint" dokusu (güvenli bölge rengi, pencere dışı karartma) yeniden yazılır.
- Shader bulunamazsa/desteklenmezse eski piksel doku yolu (`BuildPixelTerrain`) kullanılır.
- Sıradaki: binalar, sonra his (ışık, sürü izi).

## Görsel yenileme 2: binalar ve bina bilgisi

- **Küp yığını kalktı:** `PolygonMesh` artık avlulu (delikli) ve çok parçalı binaları da çiziyor (delikler köprü kenarıyla dış halkaya bağlanıp ear clipping). Önceden Paris'in bina hücrelerinin %48'i avlulu, %15'i çizilemeyen şekil olduğu için küp yığınıydı.
- **Kendini kesen şekiller:** `InsetFreeWalls` kavisli cephelerde şekli katlıyordu (Paris'te 173/535 bina). Oyun hücreleri eski içe çekmeyi kullanmaya devam ediyor (denge değişmesin: denendi, katlanmayı oyunda da düzeltmek Rothenburg'u düşmez yaptı). Sadece çizim için katlanmamış şekil (`InsetForDrawing`: sıkı miter, olmazsa gerçek ayak izi) `BuildingInfo.Shape`'e yazılıyor.
- **Uçan korunan binalar:** sığınak ve okçulu binalar artık şehirle aynı boy ölçeğinde (`CityView.HeightCells`, ×0,45); önceden 2 kattan fazla uzundular.
- Binalar OSM kimliğinden 4 hafif tondan birini alıyor (bitişik binalar ayırt ediliyor).
- **Bina bilgisi:** sol tık (yetenek seçili değilken; hazırlıkta binaya tıklamak boyama yerine bilgi açar) → sol üstte panel: isim/adres, tür (OSM building değeri), yükseklik/kat, taban alanı, savunmadaki rolü (sığınaksa içerideki vatandaş sayısı, okçu, sağlamlık, saldıran birim). Çatıda sarı çerçeve. Esc veya boş yere tık kapatır. `BuildingInspector`. `BuildingInfo` artık `Name`, `Address`, `Levels`, `TypeTag` taşıyor.
- Sıradaki: his (ışık, sürü izi).

## Görsel yenileme 3: sürünün izi ve kütlesi

- `GroundOverlayView.UpdateHorde`: tam harita boyunda bir doku (R = sürünün şu an olduğu yer, 10/sn yumuşatılmış; G = iz). Her kare `Density`'den güncellenir; oyun durunca (dt = 0) değişmez.
- **İz:** sadece savaşta birikir (`trailPerSecond` 0,18 × hücredeki birim, en fazla 6), kalıcıdır, şehir değişince sıfırlanır; turlar boyunca şehir yavaş yavaş sürünün rengine (yosun yeşili) boyanır.
- **Kütle:** birimlerin altında açık yeşil, birbirine kaynayan bir halı; kalabalık tek tek nokta değil canlı bir kütle gibi okunur.
- Shader'da iki oktavlı gürültü hücre kenarlarını organik kırar. Ayarlar materyalde: `_TrailAmount` 0,6, `_MassAmount` 0,85, `_HordeColor`, `_TrailColor`.
- Oyunda denenmedi; renk ve yoğunluk muhtemelen oyunda ayar ister.

## Görsel yenileme 4: gün ışığı ve maket görünümü

- **Gündüz paleti:** sıcak açık kaldırım, gri asfalt, açık yeşil park, mavi su, krem binalar (`GroundOverlayView` renkleri, `CityView.KindColor`); siviller mercan rengi (açık zeminde ve yeşil sürüden ayrı okunsun), kamera arka planı açık pus.
- **`SceneMood`** (çalışma anında, sahne/varlık düzenlemeden): kuzeybatıdan alçak sıcak güneş (gölgeler kameraya doğru düşer, bize bakan duvarlar gölgede), Trilight ortam ışığı, gölge mesafesi kamera yakınlığına göre (URP varlığındaki 50 m şehrin çoğunu gölgesiz bırakıyordu; oyun bitince eski değer geri yazılır), üstte bir post volume: hafif kontrast/doygunluk ve zoom'u izleyen uzak bulanıklık (tilt-shift benzeri).
- Zemin shader'ı artık SSAO'yu da alıyor (bina diplerinde yumuşak koyulaşma).
- `HordeSimulator.asmdef`'e URP Core/Universal runtime referansları eklendi.
- Önizleme editörde render edildi; oyunda ayar (renkler, bulanıklık gücü, gölge koyuluğu) muhtemelen gerekecek.

## Görsel yenileme 5: büyük anlar

- `CollapseEffects` (FxView altında): iki parçacık sistemi. Toz bulutu yapının tabanından ve yüksekliği boyunca yayılıp havada asılı kalır; moloz küpleri fırlar, sokağa düşüp seker ve gölge düşürür. Boyut ayak izine ve güce göre. Materyaller `Resources/FxDust.mat` ve `FxDebris.mat` (URP parçacık shader'ları paketlenmiş oyunda da kalsın diye).
  - Sistemler emisyon kapalıyken "oynar" tutulur; aksi halde ilk `Emit` yutuluyordu.
- Kamera sarsıntısı (`StrategyCameraController.Shake`, "trauma" modeli, ölçeklenmemiş zaman): top mermisi 0,12, mancınık 0,2, barikat 0,25, hava bombası 0,35, bina 0,45, sığınak 0,75, citadel 0,9.
- Sığınak (ve citadel) düşünce `FxView.BigMoment` → HUD'da büyük başlık ("SIĞINAK DÜŞTÜ – Vatandaşlar sokağa döküldü", ~2,8 sn) ve 0,8 sn boyunca seçili hızın 1/4'ü ağır çekim (sadece savaşta, duraklatılmışken değil).
- Bomba, top mermisi ve mancınık da küçük toz/taş patlaması çıkarır.

## Görsel yenileme 6: ses

- Projede ses dosyası yok; Unity AI ses üretici abonelik istiyor. Sesler `SoundSynth` ile kodda sentezleniyor (~0,35 sn açılışta): sürü uğultusu (dikişsiz döngü), patlama, gümleme, yıkım (gümleme + düşen taş tıkırtıları), silah sesi, ok yağmuru, büyük an için karanlık bir akor.
- `AudioDirector` (HordeGameRoot ekler): sürü uğultusu savaşta sürü büyüklüğüne göre (log) yükselir ve kalınlaşır, duraklatınca susar, ağır çekimde pesleşir. Olay sesleri dünyada konumlu (spatialBlend 0,55, min 90 m); silah sesi en fazla ~10/sn, ok sesi ~3/sn. `FxView.Played` olayını dinler. **K** sesi kapatır/açar.
- **Gerçek seslerle değiştirme:** `Assets/Resources/Audio/` altına aynı adla bir ses dosyası koyunca o kullanılır: `horde_loop`, `explosion`, `thud`, `collapse`, `gunshot`, `arrows`, `stinger`. Çığlık/kalabalık sesleri sentezle iyi olmaz; gerçek kayıt gerekir (ör. CC0 paketler).

## Gerçek sesler (Sonniss GDC 2026 parça 1 + Kenney Impact Sounds)

- Kaynaklar proje dışında: `Horde simulator/Ses kaynakları/` (Sonniss parça 1/5 = 344 Audio kütüphaneleri; Kenney CC0). Lisans: Sonniss oyun içinde ticari kullanım serbest, atıf gerekmez; sesleri ham/düzenlenmiş halde **dağıtmak yasak** ve AI eğitimi yasak. **Bu yüzden depo herkese açık bir yere gönderilmemeli** (sesler `Assets/Resources/Audio` içinde).
- İşlenmiş dosyalar `Assets/Resources/Audio/` (17 dosya, 3,5 MB, 44,1 kHz mono 16 bit): `stinger_1-2` (bass drop/downer), `explosion_1-2` (bass drop + Kenney kaya darbeleri), `thud_1-2`, `collapse_1-3` (ağır tahta darbesi + seyrelen Kenney moloz yağmuru + gümleme), `growl_1-7` (dinozor kükremeleri ve köpek hırlaması, tek tek kesilmiş), `arrows_1` (rüzgâr whoosh). Silah sesi ve sürü uğultusu hâlâ sentez.
- `AudioDirector`: `rol_N` dosyaları bir rolün varyasyonları, her seferinde rastgele biri; dosyası olmayan rol sentezle çalar. Hırıltılar sürünün kalabalık hücrelerinden, 0,55-0,85 perdeyle, sürü büyüdükçe daha sık (0,25 → 2,6/sn), 6 ses kanalı.
- Eksik: kalabalık/çığlık, gerçek patlamalar, moloz — Sonniss 2026'nın diğer 4 parçasında ("Public Spaces - Crowds Walla", "Effective Trailer Booms Vol. 2", "Fireworks FX", "Colossal Impacts", "Halloween Game" kurt adam hırlaması).

