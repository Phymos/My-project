# Tasarım: Vatandaşlar (İş 3 / 5)

Tarih: 20 Kasım 2026 · Durum: Yavuz "istediğin gibi çalış" dedi; kararlar Claude'un, aşağıda işaretli.

## Neden

Sürünün amacı bina yıkmak değil, şehirdeki insanları bitirmek. Savunma da yalnızca duvar tutmamalı, insanların güvenli bölgeye kaçışını korumalı. ZAR'daki "zombiler gelmeden insanları kurtar" anının tersi: burada oyuncu kovalayan taraf.

## Davranış

- **Dalga başı:** vatandaşlar pencerenin yürünebilir hücrelerine dağılır.
  - Çoğu güvenli bölgenin dışında, sokaklarda ve binaların önündedir.
  - Bir kısmı (%25) zaten sığınaklardadır.
- **Kaçış:**
  - Kuşatma başlayınca vatandaşlar 0–6 sn'lik rastgele bir gecikmeyle sığınaklara koşar.
  - Sürü yakınlarına gelirse (12 hücre) beklemeden kaçar.
  - Barikatlar vatandaşlar için **kapıdır**: savunma onları içeri alır, sürüyü almaz.
  - Kaçış yolu ayrı bir mesafe alanıdır; hedefi sığınak binalarının kapısı, yani sığınağa bitişik yürünebilir hücrelerdir.
- **Hız:**
  - Vatandaş: 2,2–3,2 hücre/sn.
  - Sürü: 2–4 hücre/sn.
  - Sonuç: hızlı birimler yetişebilir, ama yakındaki vatandaşlar kurtulur.
- **Yakalanma:** sürünün bulunduğu hücredeki vatandaş, o hücredeki birim yoğunluğuyla orantılı bir olasılıkla ölür.
  - Biyokütle verir: `BiomassPerCivilian`.
  - Kodda tek bir "yakalandı" noktası var; yaratık kimliği netleşince burası "enfekte olup sürüye katılır" yapılabilir.
- **Sığınma:** sığınağın kapısına ulaşan vatandaş o binanın **içine girer** ve sayılır; artık görünmez.
- **Sığınak yıkılınca:**
  - İçindekiler binanın çevresine dağılarak dışarı çıkar ve başka bir sığınağa koşar.
  - Ayakta sığınak kalmadıysa sürüden uzaklaşmaya çalışır.
  - Bu, binayı yıkmanın ödülüdür: içindekiler açığa çıkar.
- **Zafer** (şehirde): yaşayan vatandaş sayısı (dışarıdakiler + sığınaklardakiler) sıfıra inince.
  - Boş arazide kale kuralı değişmez.
- **Yenilgi:** değişmedi; sürü biter ya da süre dolar.

## Sayılar (Claude'un çağrısı, `GameConfig`)

- **Vatandaş sayısı:** `CiviliansBase` 800 + dalga başına 200.
  - En fazla 2000, performans için sınırlı.
- `CivilianShelteredShare` 0,25: dalga başında sığınakta olanların oranı.
- `CivilianSpeedMin`/`Max`: 2,2 / 3,2.
- `CivilianPanicRadius`: 12 hücre.
- `CivilianCatchRate`: hücredeki birim başına saniyede 0,6.
  - Olasılık = 1 − e^(−oran·birim·dt).
- `BiomassPerCivilian`: 0,5.

## Teknik

- **ECS bileşenleri:**
  - `CivilianTag`
  - `Civilian`: hız, durum (Bekliyor / Kaçıyor / Panik), gecikme sayacı ve tohum.
  - `LocalTransform`
- **Sığınak doluluğu:** `WallSegment.Occupants` (sığınaktaki kişi sayısı).
- **Sistemler:**
  - `CivilianSpawnSystem`: şehirde, her dalga spawn isteğinde vatandaşları siler ve yeniden dağıtır.
  - `CivilianSystem`: Burst iş parçacığında hareket eder ve yakalanma ile sığınmayı uygular. Kaçış alanını kale yeniden kurulunca ya da bir sığınak yıkılınca yeniden hesaplar. Sayaçları günceller.
- **`GameState` alanları:**
  - `CiviliansAlive`: dışarıda + sığınakta.
  - `CiviliansSheltered`
  - `CiviliansCaught`: bu dalga yakalanan.
- **Görüntü:** `CivilianView`. Entities Graphics prefab'ı gerekmesin diye vatandaş konumlarını her kare okur ve GPU instancing ile küçük açık sarı kapsüller olarak çizer.
- **HUD:** üst çubukta "Vatandaş: X (Y sığınakta)". Panelde "Hedef: tüm vatandaşlar".

## Hedef olmayanlar

- Vatandaşların animasyonu, sesi, araçları.
- Yaratık kimliği ve enfeksiyon (sonra).
- Vatandaşların savaşması.

## Testler

- Dalga başında doğru sayıda vatandaş doğar; doğanların tamamı yürünebilir hücrededir.
- Kuşatma başlayınca vatandaşlar sığınağa ulaşır ve `Occupants` artar.
- Sürünün içindeki vatandaş yakalanır ve biyokütle artar.
- Sığınak yıkılınca içindekiler dışarı çıkar.
- Bütün vatandaşlar bitince zafer gelir; sığınak yıkılması tek başına zafer değildir.
