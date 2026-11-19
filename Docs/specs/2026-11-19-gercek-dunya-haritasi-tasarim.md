# Tasarım: Gerçek Dünya Haritası (İş 1 / 5)

Tarih: 19 Kasım 2026 · Durum: onay bekliyor

## Neden

Oyuncu kendi şehrini, mahallesini ya da dünyanın herhangi bir yerini seçip orada savaşabilsin. Haritaları biz tasarlamayacağız; her yer gerçek veriden otomatik üretilecek. Bu, ileride savunan yapay zekanın **daha önce görmediği** şehirlerde kendi savunmasını kurmasını gerektiriyor (İş 2). Bu yüzden harita verisi yalnızca çizilmek için değil, yapay zekanın okuyabileceği biçimde (bina listesi, boyut, tür, yükseklik) hazırlanacak.

Bu iş, büyük planın ilk adımı:

1. **Gerçek dünya haritası** ← bu belge
2. Şehir savunması yapay zekası (sığınak, savunmalı bina, barikat; bugünkü sabit kalenin yerini alır)
3. Vatandaşlar (sığınağa kaçış, yakalanma → şimdilik biyokütle)
4. Sefer yapısı (tur sayacı, iki tarafın güçlenmesi, destek kuvvetleri ve yenilgi sahnesi)
5. Yeni sürü türleri (yaratık kimliği belirlenince)

## Hedefler

- Oyuncu bir yer seçer: **şehir adı araması**, **hazır şehir listesi** ya da **enlem/boylam**.
- Seçilen alanın **binaları, yolları, yeşil alanları, suları (mavi) ve köprüleri** OpenStreetMap'ten gelir ve savaş ızgarasına dönüşür.
- İndirilen alan diske kaydedilir; aynı yer bir daha indirilmez.
- Oyunla birlikte **internetsiz çalışan 3–4 hazır şehir** gelir.
- **Harita her turda büyür** (Zombies Aren't Real'deki gibi). Alan baştan en büyük haliyle indirilir, her tur oynanabilir pencere genişler.
- Sürü gerçek sokaklarda akar: binalar ve su geçilmez, yollar ve açık alanlar yürünebilir, köprüler suyun üstünden geçirir.
- Ekranda "© OpenStreetMap katkıcıları" yazısı (lisans şartı).
- **Oyuncu savaş alanını seçer, savunulan yeri oyun seçer** (cheese önlemi). Oynanamaz alanlar seçim ekranında reddedilir.
- **Oyuncu sürünün nereden çıkacağını haritaya tıklayarak seçer**, savunmayı gördükten sonra. İki kural modu var ve oynarken karşılaştırılacak: **serbest nokta** ve **harita kenarı**.

## Hedef olmayanlar (bu işte yok)

- Savunan yapay zekanın bina seçmesi, barikat kurması, vatandaşlar, sefer yapısı (İş 2–4).
- Binaların yıkılması veya içine asker konması (İş 2'de gelecek; veri şimdiden hazır).
- Kaydırılabilir dünya haritası görseli (harita fayansları ayrı lisans ve ücret gerektiriyor).
- Arazi yüksekliği, tüneller, çok katlı yollar, çit ve duvar gibi ince engeller.
- Harita düzenleyici ve Steam Workshop.

## Kaçınılacaklar (çalışsa bile başarısızlık sayılır)

- İnternet yokken oyunun açılmaması ya da takılması.
- OSM'nin ücretsiz sunucularını yormak: her alan **tek istekle** indirilir, sonuç diske yazılır, tekrar istenmez, istek kimliği (User-Agent) gönderilir.
- **Oynanamaz haritanın sessizce gelmesi**: sürünün doğduğu yerden hedefe yol yoksa oyun bunu fark etmeli ve düzeltmeli ya da oyuncuya söylemeli.
- Seçim ekranında donma: indirme ve dönüştürme arka planda yapılır, ekranda ilerleme gösterilir.

## Kısıtlar

- **Google Maps kullanılamaz.** Kullanım koşulları bina verisini çekip oyunda kullanmayı yasaklıyor. Kaynak: **OpenStreetMap** (ODbL lisansı; ticari kullanım serbest, atıf zorunlu. Oyunla dağıtılan hazır şehir verisi de ODbL altında kalır).
- **Ücretsiz Overpass sunucusu güvenilmez.** Ön denemede ilk istek 502 hatası verdi, ikinci istek 2 saniyede 200 KB veri getirdi (İstanbul, yaklaşık 450×330 m). Yeniden deneme, yedek sunucu ve hazır şehirler zorunlu.
- **Steam ölçeğinde** ücretsiz sunucu yetmez. İndirme adresi tek bir yerde tutulur; ileride kendi sunucumuza geçmek tek satırlık değişiklik olur.
- **Mevcut kod:** ızgara boyutu `GridSettingsComponent` içinde ve SubScene'den bir kez bake ediliyor (100×100). `CastleLayout` 100×100'e göre sabit koordinatlar kullanıyor. Akış alanı `Walkable`, `WallCost` ve `IsTarget` alanlarını anlıyor; su ve bina "geçilmez" olarak doğrudan oturuyor.

## Yaklaşımlar

1. **Oyun içinde canlı indirme, diske önbellek ve hazır şehirler. ← seçildi.** Oyuncu dünyanın her yerini seçebilir (asıl istenen bu). Hazır şehirler internet yokluğuna, sunucu hatasına ve testlere karşı güvence. Bedeli: ağ hatası durumlarını yönetmek gerekiyor.
2. **Yalnızca hazır şehirler.** En sağlamı, ama oyuncu kendi mahallesini seçemez; isteğin özüne aykırı.
3. **Kendi harita sunucumuz.** Steam sürümü için doğru yol olabilir, ama şu an erken ve masraflı. 1. yol buna sonradan geçişe izin veriyor.

## Tasarım

### Ölçek ve büyüme

- **1 hücre = 2,5 m** gerçek mesafe. Oyun dünyasında 1 hücre = 1 birim kalıyor (`CellSize = 1`), böylece birim hızları ve diğer sayılar değişmiyor. Birimlerin 2–4 hücre/sn hızı 5–10 m/sn'ye denk geliyor; koşan bir sürü için makul.
- **Tur başına pencere:** 1. tur 160×160 hücre (400 m), her tur kenar başına +40 hücre, en fazla 320×320 (800 m, 5. tur).
- Bir yer seçildiğinde **en büyük alan (800×800 m) tek seferde indirilir**.
- **Oyuncunun seçtiği nokta haritanın (ve büyüyen pencerenin) merkezidir**, ama **savunulan yer değildir.** Savunulan yeri 1. tur penceresinin içinden oyun seçer (aşağıda "Savunma yeri seçimi"). Oyuncu kötü bir noktayı (boş park, ada, tek sokak) seçip savunmayı baştan zayıflatamaz.
- **Pencerenin merkezi sabit kalır.** Büyüme dışa doğrudur, binaların dünyadaki konumu değişmez. Her tur değişen tek şey ızgaranın başlangıç noktası (`GridOrigin`) ve boyutu.
- Pencere dışındaki şehir yine çizilir ama karartılır; oyuncu haritanın büyüyeceğini görür.

### Veri hattı (MonoBehaviour'dan bağımsız, düz C#, test edilebilir)

```
Seçim → Geocoder (Nominatim) → OsmClient (Overpass, yeniden deneme + yedek sunucu)
      → GeoCache (diske JSON) → OsmParser → MapRasterizer → CityMap
      → (ECS) harita kurulumu → akış alanı + görseller
```

Yeni klasörler `Assets/Scripts/Map/`:

| Modül | İş |
|---|---|
| `Geo/Geocoder` | Şehir adı → enlem/boylam (Nominatim). Saniyede en fazla 1 istek, User-Agent gönderir. |
| `Geo/OsmClient` | Overpass sorgusu, zaman aşımı, 2 yeniden deneme, yedek sunucu listesi. Adresler tek yerde. |
| `Geo/GeoCache` | `persistentDataPath/maps/` altında ham Overpass JSON. Anahtar: yuvarlanmış enlem, boylam ve boyut. |
| `Geo/BundledMaps` | `StreamingAssets/Maps/*.json` hazır şehirler ve listesi. |
| `Osm/OsmParser` | Overpass JSON → noktalar, yollar ve ilişkiler (multipolygon dahil). Newtonsoft JSON (Unity paketi) kullanılır. |
| `Raster/MapRasterizer` | Yerel düzlem izdüşümü ve çokgen/çizgi doldurma → `CityMap`. |
| `CityMap` | Hücre türü dizisi, hücreden bina kimliğine eşleme, bina listesi (aşağıda). |

### Hücre türleri ve kurallar

| Tür | Kaynak etiketler | Akış alanı | Renk |
|---|---|---|---|
| Zemin | Diğer her şey | Yürünebilir | Mevcut zemin |
| Yol | `highway=*` (tünel olanlar hariç) | Yürünebilir | Koyu gri |
| Yeşil | `leisure=park`, `landuse=grass/forest`, `natural=wood` | Yürünebilir | Yeşil |
| Su | `natural=water`, `waterway=riverbank`, `landuse=reservoir`, `water=*`, nehir/kanal çizgileri, deniz | **Geçilmez** | **Mavi** |
| Bina | `building=*` | **Geçilmez** (İş 2'de yıkılabilir olacak) | Bina rengi |
| Köprü | `bridge=yes` olan yollar | Yürünebilir (suyun üstüne yazılır) | Ahşap/kahve |

**Çizim sırası** (sonraki öncekinin üstüne yazar): zemin → yeşil → su → bina → yol → köprü.

**Yol genişlikleri:**
- Otoyol, ana yol, birincil yol: 4 hücre (10 m)
- İkincil ve üçüncül yol: 3 hücre
- Mahalle ve servis yolu: 2 hücre
- Yaya yolu ve patika: 1 hücre

**Su çizgileri:** nehir 6 hücre, kanal 3 hücre, dere 1 hücre.

**Deniz:** `natural=coastline` çizgileri çizilir. Kıyı çizgisinin sağ tarafı su olduğu için oradan taşma doldurma yapılır.

### Bina verisi (İş 2 için)

Her bina için şunlar tutulur:
- kimlik
- kapladığı hücreler (sınır kutusu ve hücre sayısı)
- yükseklik: `height` etiketi, yoksa `building:levels` × 3 m, o da yoksa 6 m
- tür: konut, ticari, dini, okul, hastane, sanayi, diğer
- en yakın yol hücresi

Savunma yapay zekası ileride bölge seçerken bunları kullanacak. Bu işte yalnızca üretilir ve testte doğrulanır.

### ECS ile bağlantı

- **Yeni faz `MapSelect`:** Boot → **MapSelect** → Preparation. Seçim tamamlanınca `GameCommandType.LoadMap` komutu gelir.
- **Yeni sistem `MapBuildSystem`** (`ECS/Map/`), `CastleBuildSystem`'den hemen önce çalışır. Her hazırlık fazında:
  1. Turun pencere boyutunu hesaplar.
  2. `GridSettingsComponent` (boyut, başlangıç noktası, hedef hücre) bilgisini çalışma anında günceller.
  3. `BattlefieldData` dizilerini ve akış alanını yeni boyuta göre ayırır.
  4. Hücre türlerini akış alanına yazar (yürünebilir mi, geçilmez mi).

  `CityMap` yönetilen (managed) bir nesne olduğu için ECS'e düz bir hücre türü dizisi olarak kopyalanır (`MapData` singleton, `NativeArray<byte>`).
- **Savunma yeri seçimi (geçici kural, İş 2'de gerçek yapay zeka devralır):** `DefenseSiteSelector` modülü 1. tur penceresinin merkezine yakın adaylara puan verir:
  - karada olmalı ve kale ayak izi suya taşmamalı;
  - çevresindeki bina yoğunluğu (savunulacak şehir dokusu) puanı artırır;
  - en az iki yönden yol erişimi olmalı (tek girişli çıkmaz, çok kolay savunulur);
  - merkeze uzaklık puanı düşürür.

  En yüksek puanlı yer seçilir. Mevcut kale oraya taşınır: `CastleLayout`'a bir kaydırma (offset) eklenir. Kalenin altındaki ve 3 hücre çevresindeki her şey "kale meydanı" olarak zemine çevrilir. Seçici ayrı bir modül olduğu için İş 2'de yapay zeka doğrudan onun yerine geçer.
- **Sürünün doğduğu yer: oyuncu seçer.** Bugünkü Merkez/Sol/Sağ/Yayılmış koridor seçimi kalkar.
  - **Sıra:** savunma kurulur ve görünür → oyuncu haritaya tıklayıp doğma noktasını seçer → kuşatma başlar. Oyuncu savunmayı okuyup zayıf tarafı seçer. Mevcut kale hafızası her turda yarılan yönü güçlendirdiği için oyuncu yön değiştirmek zorunda kalır.
  - **İki kural modu** (`SpawnRule`, `GameConfig` içinde; hazırlık ekranında geliştirici kutusuyla da değiştirilebilir, ceset rampası kutusu gibi):
    - **Serbest nokta:** pencerenin içinde, savunma bölgesinden en az `SpawnMinDistance` hücre (varsayılan 60, yaklaşık 150 m) uzaktaki herhangi bir yürünebilir hücre. Daha hızlı ve daha taktiksel.
    - **Harita kenarı:** pencerenin kenar şeridinde (3 hücre derinlik), aynı uzaklık şartıyla. "Şehre dışarıdan saldırı" hissi; yürüyüş daha uzun.
  - Her iki modda birimler seçilen noktanın çevresinde bir daire içinde, yalnızca **hedefe yolu olan** (akış alanında mesafesi sonlu) hücrelere dizilir. Daire yeterli hücre bulamazsa genişletilir.
  - Hazırlık ekranında izin verilen alan yeşil, yasak alan kırmızı gösterilir. Fare imleci doğma dairesini önizler.
  - Oyuncu seçim yapmazsa varsayılan nokta: izin verilen alanda savunmaya en uzak yürünebilir hücre.
- **Uygunluk kontrolü** (seçim ekranında, harita dönüştürüldükten sonra): şu şartlar sağlanmazsa alan "oynanamaz" sayılır, oyuncuya nedeni söylenir ve hazır şehir ya da yakın bir nokta önerilir.
  - Savunma yeri seçici bir yer bulabilmeli.
  - 1. tur penceresinde en az 30 bina olmalı.
  - Yürünebilir hücrelerin en az %35'i savunmaya ulaşabilmeli.
  - Her iki doğma modunda da izin verilen alan boş olmamalı.

### Görseller

- **Zemin:** `GroundOverlayView` hücre türü renklerini (yol, yeşil, mavi su, köprü) çizer; mevcut ceset ve ısı haritası katmanları üstünde kalır. Izgara boyutu değişince doku yeniden oluşturulur.
- **Binalar:** her binanın hücreleri satır satır birleştirilip kutulara dönüştürülür ve yüksekliğiyle uzatılır; sonuç birkaç büyük birleşik mesh olur. Izgaraya sadık, "blok şehir" görünümü; basit grafik kuralına uyuyor. Gerçek çokgen şekilleri İş 2 sonrası düşünülebilir.
- **Pencere dışı:** yarı saydam koyu katman.

### Seçim ekranı (IMGUI prototip, ileride uGUI)

- Arama kutusu ve sonuç listesi, hazır şehir listesi, enlem/boylam alanları.
- "İndir" düğmesi, ilerleme ve hata mesajı (hata olursa hazır şehre yönlendirir).
- Önizleme: indirilen veriden üretilen hücre haritası küçük bir doku olarak gösterilir. İlk tur penceresi ve en büyük alan çerçeveyle işaretlenir.
- "Bu şehirde başla" düğmesi.
- Alt köşede "© OpenStreetMap katkıcıları".

### Hazır şehirler (ilk liste, değişebilir)

Hepsi farklı bir harita sorununu test ediyor:
- İstanbul Kadıköy: sık sokak ve deniz kıyısı
- Paris, Seine kıyısı: nehir ve köprüler
- New York Manhattan: ızgara sokaklar ve yüksek binalar
- Avrupa'dan bir küçük kasaba: seyrek binalar

Ham Overpass JSON olarak `StreamingAssets/Maps/` altında tutulur.

### Testler

**Rasterizer:** elle yazılmış küçük OSM JSON'ları kullanılır.
- Kare bina geçilmez çıkmalı.
- Yol yürünebilir, beklenen genişlikte olmalı.
- Nehir mavi ve geçilmez olmalı.
- Köprü nehrin üstünde yürünebilir olmalı.
- İç avlulu bina (multipolygon) doğru doldurulmalı.
- Kıyı çizgisinin doğru tarafı su olmalı.

**Uçtan uca:** hazır bir şehir yüklenir ve kuşatma 60 saniye ekransız oynatılır.
- Doğan birimlerin tamamı hedefe ulaşabilen hücrelerde olmalı.
- Birimler kaleye doğru ilerlemeli.
- 1. turdan 2. tura geçişte ızgara 160'tan 200'e büyümeli ve binaların dünya konumu değişmemeli.

**Savunma yeri ve doğma:**
- Savunma yeri seçici suya ya da tek girişli bir çıkmaza yerleşmemeli.
- Her iki doğma modu, savunmaya `SpawnMinDistance`'tan yakın bir tıklamayı reddetmeli.
- Kenar modu kenar şeridi dışındaki bir tıklamayı reddetmeli.
- Doğan birimlerin tamamı hedefe ulaşabilen hücrelerde olmalı.

**Uygunluk kontrolü:** tamamen su olan alan ve binasız alan reddedilmeli.

**Performans:** 320×320 ızgarada akış alanı hesabı ölçülür ve rapora yazılır.

Testlerde ağ kullanılmaz; ağ katmanı hazır dosyalarla değiştirilir.

## İnşaatçıya kalan kararlar (benim çağrılarım, gerekirse düzeltilir)

- Tur başına büyüme miktarı (+40 hücre) ve en büyük boyut (320). Oynanarak ayarlanacak, `GameConfig` içinde tutulacak.
- Yol ve nehir genişlik tablosu.
- Yedek Overpass sunucu listesi.
- **Akış alanı performansı:** 320×320 = 102.400 hücre. Dijkstra saniyede bir yenileniyor; ölçüm kötü çıkarsa yenileme aralığı büyütülür ya da hesap Burst iş parçacığına alınır.
- Hazır şehirlerin kesin koordinatları.
- Savunma yeri puanlamasının ağırlıkları, `SpawnMinDistance` (60) ve uygunluk eşikleri (30 bina, %35 ulaşılabilirlik).
- Varsayılan doğma modu: **serbest nokta** (hızlı tempo isteğine göre). Oynandıktan sonra biri kaldırılabilir ya da ileride bir geliştirme olarak kilit açılabilir.
