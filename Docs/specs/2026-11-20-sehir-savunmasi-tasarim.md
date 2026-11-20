# Tasarım: Şehir Savunması Yapay Zekası (İş 2 / 5)

Tarih: 20 Kasım 2026 · Durum: onay bekliyor

## Neden

Ortadaki sabit kale her şehri aynı gösteriyor ve çevresindeki binaları siliyor. Savunan yapay zeka, daha önce görmediği her şehirde savunmasını o şehrin gerçek binalarından kendisi kurmalı. Zorluk da buradan gelmeli: darboğazları kapatmalı, sürünün geleceği sokakları gören binalara okçu koymalı. Oyuncu bu savunmayı okuyup kırmalı.

## Hedefler

- Şehir haritasında kale ve kale meydanı **kalkar**. Şehir olduğu gibi kalır.
- Yapay zekanın her dalga bir **savunma bütçesi** vardır. Bütçeyi şunlara harcar:
  - **Sığınak:** bir bina ya da bitişik bina grubu. Asıl hedef; 3. işte vatandaşlar buraya saklanacak.
  - **Savunmalı bina:** içinde okçu olan bina.
  - **Barikat:** sokağı enlemesine kapatan yıkılabilir engel.
- **Sığınak sayısı:** 1. dalgada 1, pencere ve dalga büyüdükçe en fazla 3. Bütçe sığınaklar arasında paylaşılır; çok sığınak, savunmanın incelmesi demektir.
- **Karar yöntemi: puanlama + yol analizi** (onaylanan yol). Yapay zeka sürünün pencere kenarlarından sığınaklara hangi sokaklardan geleceğini hesaplar. Barikatı bu yollardaki darboğazlara, okçuyu bu yolları gören binalara koyar. Birkaç aday plan üretip en çok yolu kapatanı seçer.
- **Yıkılabilirlik:**
  - Sıradan binalar geçilmez kalır.
  - Savunmalı bina, sığınak ve barikat yıkılabilir.
  - Yıkılan yapı **enkaz** olur: yürünebilir ama yavaşlatır, bu yüzden yeni bir kısa yol açar.
- **Okunabilirlik:** savunma, hazırlık fazında oyuncu çıkış alanını boyamadan önce tamamen görünür.
- **Geçici zafer koşulu:** tüm sığınakların yıkılması. Vatandaşlar 3. işte gelince koşul "tüm vatandaşlar" olur.
- **Hafıza:** yapay zeka, oyuncunun geçen dalgada hangi yönden geldiğini hatırlar. 8 yön için ağırlık tutar ve o yönlerden gelen yollara daha çok savunma koyar. Bugünkü kale hafızasının şehre uyarlanmış hali; 4. iş buna dayanacak.
- Komutanın katran, mancınık, tamir ve şövalye hamleleri yeni yapılarla aynen çalışır.

## Hedef olmayanlar

- Vatandaşlar (İş 3).
- Tur sayacı, kalıcılık ve destek kuvvetleri (İş 4).
- Simülasyonla plan arama (3. yol; ileride bu sistemin üstüne eklenebilir).
- Sıradan binaların yıkılması.
- Bina içi görsel detay ve asker modelleri.

## Kaçınılacaklar

- Her şehirde aynı görünen ya da anlamsız plan, örneğin hiçbir yolu kapatmayan barikat.
- Oyuncunun göremediği savunma.
- Planlamanın oyunu dondurması: 320×320 haritada plan 1 saniyenin altında çıkmalı.
- Boş arazi modunun bozulması: şehir yoksa eski kale aynen çalışmaya devam eder.

## Kısıtlar ve mevcut kod

- Yıkılabilir yapılar mevcut `WallSegment` sistemine oturur: can, hasar, tamir, asit, gedik ve baskı haritası. Kuleler `TowerElement` olarak kalır. Segmentler bugün dikdörtgen (`Min/Max`), oysa binalar düzensiz şekilli. Bu yüzden segmentlere **hücre listesi** desteği eklenir.
- Akış alanında sığınak hücreleri hedef (`IsTarget`) olur. Diğer yıkılabilir yapılar bugünkü duvarlar gibi "maliyetli geçilebilir" olur. Sıradan binalar geçilmez kalır.
- Planlayıcı Burst'süz, düz C# çalışır ve ECS harita verisi (`MapData`) üzerinde iş görür. Bunun için `MapData`'ya bina kimliği ve yükseklik dizileri eklenir. Böylece ECS, sunum katmanındaki `CityMap`'e bağlı kalmaz.

## Yaklaşımlar

1. **Sadece puanlama:** hızlı, ama sokakları anlamaz.
2. **Puanlama + yol analizi:** ← **seçildi.** Her şehirde mantıklı, açıklanabilir ve hızlı.
3. **Simülasyonla arama:** en güçlüsü ama yavaş ve ayarlaması zor. Sonraya bırakıldı.

## Tasarım

### Plan üretimi (`ECS/Defense/CityDefensePlanner.cs`)

Girdi: pencere hücre türleri, bina kimlikleri ve yükseklikleri, dalga, bütçe, yön hafızası.

1. **Sığınak adayları:** pencerenin iç bölgesindeki binalar. Komşu küçük binalar en fazla 3 binalık gruplar halinde birleştirilebilir.
   - Puanı artıranlar: büyüklük, yükseklik, merkeze yakınlık.
   - Şart: en az 2 yönden yol erişimi (tek girişli çıkmaz kolay savunulur, bu yüzden aday olamaz).
   - En iyi 4 aday tutulur.
2. **Yol analizi (her aday plan için):**
   - Sığınaklardan yürünebilir hücreler üzerinde bir mesafe haritası çıkarılır.
   - Pencere kenarında 24 giriş noktası örneklenir. Her birinden sığınağa en kısa yol izlenir ve hücre başına "trafik" sayılır.
   - Yön hafızası, o yönlerin giriş noktalarının ağırlığını artırır.
3. **Barikatlar:** yoğun trafikli yollar üzerinde, sokak genişliği en fazla 5 hücre olan noktalardan sokağı enlemesine kapatan çizgiler.
   - Maliyet: uzunluk kadar bütçe.
   - Bir barikat bir yolu tamamen kesiyorsa trafik başka sokağa kayar. Bu yüzden barikatlar sırayla, trafik her seferinde yeniden hesaplanarak yerleştirilir.
4. **Savunmalı binalar:** menzil içinde gördüğü toplam trafiğe göre puanlanır ve azalan getiriyle açgözlü seçilir. Okçu sayısı binanın boyut ve yüksekliğine bağlıdır.
5. **Plan puanı** = barikat ve okçuların kapattığı trafik − sığınak sayısına göre incelme cezası. En iyi plan seçilir.

Çıktı: yapı listesi (tür, hücreler, can, okçular) ve kararların kısa nedenleri. Nedenler istihbarat panelinde ve günlükte görünür.

### ECS bağlantısı

- `CastleBuildSystem`: şehir varsa `CastleLayout` yerine planlayıcıyı çağırır; şehir yoksa eski davranış sürer. Yapılar hücre listeleriyle segmentlere çevrilir ve `CellSegment` ızgarasına damgalanır. Kale meydanı temizliği ve kale kaydırması şehir modunda kalkar.
- **Yeni segment türleri:**
  - `SafeZone`: hedef. Citadel'in yerini alır.
  - `Garrison`: okçulu bina.
  - `Barricade`: duvar gibi davranır.
- **Zafer koşulu:** şehir modunda tüm `SafeZone` segmentleri yıkılınca zafer.
- **Enkaz:** yıkılan yapının hücreleri yürünebilir olur ama akış alanında ek maliyet taşır ve birimler üstünde %40 yavaşlar. Hücre bayrağı `Rubble` eklenir.
- **Hafıza:** dalga sonunda sürünün çıktığı alanın yönü (8 yön) kaydedilir. Yeni run'da sıfırlanır.
- **Bütçe** (`GameConfig`):
  - `DefenseBudgetBase` 100, `DefenseBudgetPerWave` +25
  - Sığınak maliyeti 30, okçulu bina 8 + okçu başına 2, barikat hücre başına 1,5
  - Sığınak sayısı: dalga 1–2'de 1, dalga 3–4'te 2, dalga 5 ve sonrasında 3

### Görseller

- **Sığınak:** binanın kendi rengi değişir, tepesinde bayrak direği ve can çubuğu olur.
- **Okçulu bina:** çatı rengi ve okçu işareti. Ok atışları bugünkü efektlerle gösterilir.
- **Barikat:** sokak boyunca alçak bloklar.
- **Yıkım:** bina mesh'i çöker, yerine düz enkaz kalır. Bunun için `CityView` yıkılan binayı gizler ve enkaz çizer.
- **Hazırlık:** istihbarat paneli planı özetler ("2 barikat güney sokaklarında, 5 okçulu bina…"). Okçu menzilleri zeminde ince halkalarla gösterilir.

### Testler

**Planlayıcı:** elle kurulmuş küçük haritalarla.
- Tek girişli sokağa barikat konur.
- Ana yolu gören bina okçu alır.
- Çıkmaz sokak sığınak olarak seçilmez.
- Bütçe aşılmaz.
- Yön hafızası barikatı o yöne kaydırır.

**ECS:**
- Şehirde kale yoktur; sığınak hücreleri hedeftir.
- Tüm sığınaklar yıkılınca zafer gelir.
- Yıkılan yapı enkaz olur ve geçilebilir hale gelir.

**Uçtan uca:** 4 hazır şehirde plan uygun çıkar ve kuşatma raporu üretilir. Denge burada yeniden ölçülür.

**Performans:** 320 pencerede plan < 1 sn.

## İnşaatçıya kalan kararlar

- Bütçe sayıları, okçu menzili ve enkaz yavaşlatması. Hepsi `GameConfig`'te tutulur ve oynanarak ayarlanır.
- Giriş noktası sayısı (24) ve aday sayısı (4).
