# Ortaçağ Kuşatma Savaşı — Durum Belgesi

Son güncelleme: 2026-11-28 · Dal: `claude/kusatma-dongusu` · Son commit: `d0a9858`

**Oyunun ana fikri, anlaşılan kararlar, yol haritası ve online'a hazır kodlama kuralları: `Docs/OYUN_FIKRI.md` (2026-12-05). Yeni özellikten önce ona bak.**

Yeni bir sohbete başlarken **önce bu dosyayı oku**. Tasarımın tamamı: `Docs/specs/2026-11-22-ortacag-kusatma-savasi-tasarim.md`.
Zombi sürüsü oyunu rafa kalktı (ZAR'a çok benziyordu, oyuncunun kontrolü azdı). Dosyaları ayrı bir mod olarak duruyor; yeni iş `Assets/Scripts/War/` altında.

---

## 1. Oyun ne

Gerçek şehir haritalarında (OpenStreetMap) ortaçağ kuşatmaları:
- Bölükler saf düzeninde, fiziksel olarak dövüşüyor.
- Kontrol War of Dots'a benziyor ama daha ayrıntılı.

Modlar:
- **Tarihi sabit seviyeler:** ilki Rothenburg ob der Tauber.
- **Şehir seçmeli serbest mod:** simetrik üsler ve mahalleler, tutulan mahallelerden takviye; ekonomi yok.

Oyun kuralları:
- Önce yapay zekâya karşı tek kişilik oynanıyor; duraklatma serbest. Çevrim içi belki ileride.
- Kuleler kendiliğinden ateş etmiyor; garnizon gerekiyor.

Siviller:
- Savunan için işgücü.
- Saldıran onları katlederse direniş sertleşir.
- Kazanma koşulu değiller.

Moral ve ikmal sonra gelecek. Geri çekilme (R) moralle birlikte ordu başına bir toplanma noktası olarak dönecek.

---

## 2. Yol haritası

### M1 — Bölükler ve diziliş ✅
- [x] Bölük, saf, sıra; dar sokakta daralan diziliş; arkada yer yoksa sokak boyunca uzayan saf.
- [x] Yürüme, rota, cephe çizme, tutma, hücum, bölme, birleştirme.
- [x] Yakın dövüş (kalkan önden korur, mızrak süvariye karşı, süvari hücum bonusu), okçular.
- [x] Asker modelleri: kalkan/kılıç, mızrak, yay, at, düşen. Mürekkep shader'ı.

### Kontrol ve hareket düzeltmeleri ✅
- [x] Önce geri sonra ileri yürüme ve varınca girdap düzeltildi:
  - Bölük ön ortası yerine ortası etrafında döner, yürüyüş hızında.
  - Hedef aşağı yukarı öndeyse çapraz yürür.
  - Ters yöne dönüşte yerinde döner.
- [x] Sağ tık rotası sokakları izliyor: yol haritası + düzleştirme + köşelerden uzak durma. Ctrl + sağ sürükle senin çizdiğin rotayı izler.
- [x] İki bölük aynı yerde dönmüyor: yerine 2,5 hücreden yakın ve önü başka bölükten biriyle tıkalı asker itmeyi bırakır. **Yer ayırma yok**; her bölük tıklanan yere gider (oyuncu öyle istedi).
- [x] Kapalı avluya ya da binaya tıklayınca bölük ulaşabileceği en yakın noktaya gider.

### M2 — Kuşatma
- [x] **1. Sur, kule, kapı, garnizon**
  - OSM'den ayrı bir surlar katmanı. Sorgu artık `barrier=city_wall`, `historic=citywalls/city_gate`, `tower:type=defensive` etiketlerini de indiriyor. Rothenburg'un batı surları bu yüzden eksikti; halka artık kapalı.
  - Rothenburg 640 hücre (1,6 km) haritada, surların ortasına alınmış (`StreamingAssets/Maps/index.json`, `"size"`).
  - Kapılar kırılabiliyor; kapının içinden geçen yol, arkasındaki sur hücrelerini de kapıya katıyor.
  - İçerisi/dışarısı, harita kenarından su basma (flood fill) ile belirleniyor. Savunan içeride, saldıran dışarıdaki açık arazide başlıyor.
- [x] **2. Koçbaşı ve saldıran YZ**
  - Koçbaşı: 12 kişilik mürettebat, kapıya 45 can/sn; çatı okların %80'ini durduruyor.
  - YZ tek kapıya odaklanıyor:
    - Koç kapıyı dövüyor.
    - Piyade sur ok menzili (34 hücre) dışında bekliyor, kapı kırılınca hücum ediyor.
    - Çift kapıda bir sonrakine geçiyor.
  - YZ okçuları sur okçularına ancak 2,5 kat üstünken yükleniyor; yoksa menzil dışında bekliyorlar.
- [x] **3. Kuşatma kulesi ve mancınık**
  - Mancınık: 10 kişilik mürettebat, menzil 80 hücre, ~7 sn'de bir taş.
    - Taş askerleri öldürüyor, surdakileri de.
    - Sur hücrelerini aşındırıp gedik açıyor.
    - Kapıya ağır hasar veriyor.
    - Bölüğe atarken bölüğün bir askerine nişan alıyor.
  - Kuşatma kulesi: 16 kişilik mürettebat içeride, okların %85'i duruyor. Sura yanaşıp köprü indiriyor.
  - YZ:
    - Mancınık önce kapıyı tutan sur okçularını, yoksa kapıyı dövüyor.
    - Kule kapıdan 12–50 hücre uzaktaki bir sur noktasına yanaşıyor.
- [x] **Sur katı**
  - Surdakiler ve köprüdekiler ayrı bir katta; yalnızca birbirleriyle dövüşüyorlar.
  - Sura sağ tıklayınca en yakın merdivenden çıkılıp tıklanan noktanın etrafına otomatik diziliniyor. Birden fazla bölük çıkabiliyor; boşalan yerler ortaya doğru kapanıyor.
  - Köprünün ağzını tutan bölük kuleden gelenleri durduruyor:
    - Surdaki asker zor itiliyor.
    - Menzili +0,35.
    - Köprüden inen saldırana karşı hasar ×0,6, karşı yönde ×1,3.
- [x] **Seçim, komutan, asker kartı**
  - Seçim:
    - Sol tık: tek asker. Çift tık ya da etikete tık: bölüğün tamamı.
    - Sol kutu: askerler; bölüğün %90'ı kutudaysa bölüğün tamamı.
  - Tek tek seçilip emir alan askerler bölüğüne bağlı bir müfreze oluyor (etikette "(+12)"). Bölük emir alınca geri katılıyorlar. B ile gerçekten ayrı bölük oluyorlar.
  - Her askerin:
    - Bir adı var (şimdilik Almanca).
    - 0–2 özelliği var (±%10).
    - Öldürmeleri sayılıyor; 5 öldürmede gazi oluyor (+%10 vuruş).
  - Komutan:
    - Ordu başına bir tane.
    - Başında sarı bir yıldız. K ile atanıyor, C ile kamera takip ediyor. Ölünce duyuru çıkıyor.
  - Kart: tek bir asker seçilince ad, gazilik, can, öldürme sayısı ve özellikler görünüyor.
- [x] **4. Siviller ve işgücü** (tasarım: `Docs/specs/2026-11-28-siviller-isgucu-tasarim.md`)
  - Halk: sur içinde ~1500 sivil (25 açık hücreye 1). Kimse yönetmez.
    - Kiliselere ve en büyük yapılara (en çok 8 sığınak) sığınırlar. Düşman 12 hücreye girerse koşarlar.
    - Kalabalık sokakta asker yavaşlar.
  - Katliam: saldıran asker dibindeki silahsız sivili öldürür. Direniş = 1 − e^(−katliam/250); savunanın vuruşu en çok +%15.
  - Sığınak düşmesi: kapısında 3+ düşman var ve yakınında savunan yoksa içindekiler başka sığınağa kaçar.
  - İş modu (N):
    - Sağ sürükle: barikat. En çok 8 hücre, 6 işçi ~25 sn'de kurar, 150 can, kılıçla ~6 sn'de kırılır. Yürümeyi engeller, okları engellemez. Aynı anda sivil/6 tane.
    - Sağ tık: kendi kapını ya da gediği onar, barikatı kaldır. Kırık kapı %35 cana gelince yeniden kapanır.
    - Düşman 10 hücre yakındaysa iş durur, işçiler kaçar.
  - Halk milisi: sığınağa tık → "Halkı silahlandır". Sağlam erkeklerin yarısı çıkar; askerin yarısı kadar güçlü (`UnitType.Militia`). Ölünce sivil kaybı sayılır ama katliam sayılmaz.
  - Saldıran YZ barikatın etrafından dolaşan yol 1,5 kat (+10 hücre) kısaysa dolaşır, değilse kırar.
  - Sonraya kalanlar:
    - Cephane taşıma (istenmedi).
    - Teslim alma (moralle gelecek; mantığı tasarım belgesinde).
    - Şehir modunda mahalle işgücü.

### M3 — Rothenburg senaryosu
- [x] Yarı senaryolu saldıran (tarihi kuşatma): evre evre plan (2026-12-06). Sabit seviye hâlâ yok.
- [x] **Savunan YZ** (yalnızca askerler; `WarSim.DefenseAi.cs`, ayarlar `DefenseRules.cs`)
  - **Başlangıç dizilişi:** savaş başlarken savunanın askerleri, kimin yönettiğinden bağımsız olarak bir kez bu düzene göre diziliyor (`ArrangeDefense`). Oyuncu savunuyorsa bu yalnızca başlangıç; sonra bölükleri oyuncu yönetiyor. Savunan YZ'yi izlemek için "Saldır" düğmesiyle saldıran tarafa geçmek gerekiyor.
  - Senaryoya bağlı: `DefensePlan` şehrin ortasını, beklenen kapıyı, yedeğin yerini, dışarı çıkış iznini ve huyu söylüyor. Rothenburg'da plan saldırılan kapıdan kuruluyor, huy her maçta rastgele.
  - **Tehdit haritası:** her 1,5 sn'de düşmanın her bölüğü kendisine en yakın cepheye (her kapı, sura yaklaşan kule, gedik) sayılıyor: 40 hücreye kadar tam, 200 hücreye doğru azalarak (en az %25). Kuleye binmeyi bekleyenler o kuleye, koçbaşı dövdüğü kapıya (40 adam değerinde) sayılıyor. Şehre girmiş düşman sayılmıyor, olduğu yerde dövüşülüyor.
  - **Oranlı paylaştırma:** her cepheye tehdit kadar adam (kapıda düşman başına 0,8, kulede 0,9, gedikte 1,0; huy ile çarpılıyor). En çok tehdit gören kapı (ana kapı) piyadenin en az %25'ini tutuyor. Fazlası olan cephe en küçük bölüğünü ancak ihtiyacının %15 üstündeyse bırakıyor (bir oraya bir buraya koşma yok). Açıkta kalan bölükler en büyük açığı olan cepheye (en yakını) gidiyor. Hiçbir cephenin ihtiyacı olmayanlar ana kapının gerisinde yedekle birlikte "hazırda" bekliyor (eskiden hepsi kapıya yığılıyordu).
  - Kapı cephesi: bölükler kapının arkasında üçer yan yana, sonra arka sıra. Kule cephesi: en büyük bölük köprünün ineceği yere sura, ötekiler merdiven dibine. Gedik: hemen içine.
  - **Yedek:** bölüklerin %20'si (5 bölükte 1, 15'te 3; en az 1), önce atlılar, sonra en küçük piyade. Ana kapının 22 hücre arkasında; kapı düşmek üzereyken (can %35 altı ya da koçbaşı dövüyor) kapı hattının arkasına geliyor.
  - **Okçular:** hepsi surda; gelen tehdide göre kapılara ve kulelere paylaştırılıyor (ana kapı hiç boş kalmıyor), cephenin 60 hücre yakınındaki sur ve kulelere yayılıyor. Merdiveni şehrin içinde olmayan sur parçası (ör. çift kapının dış avlusu) atlanıp sıradaki deneniyor; hiçbirine çıkamayan okçu ana kapı hattının arkasında duruyor ve 15 sn'de bir yeniden deniyor (`WallRetry`).
  - Kimse şehirden çıkmıyor (çıkış bölüğü hariç): yalnızca şehrin içindeki ya da kapı ağzındaki düşman, bölüğün yerinden 25 hücre (yedek 90) yakınsa kovalanıyor.
  - **Huy** (`DefenseStyle`): temkinli (yedek %30, ×1,25 adam, dışarı çıkmaz, hat 8 hücre geride), dengeli (%20, ×1, hat 6), atak (%15, ×0,85, koruyucu başına 1,4 adamla çıkış, hat 5). Saldıran oynarken panelde görünüyor.
  - Dışarı çıkış: kapıya 70 hücre yakın, iyi korunmayan bir kuşatma aracına yedekten bir bölük (önce atlı). Kapı önünde 14 hücre içinde düşman piyadesi varsa çıkmıyor; hedef ölünce, 60 sn dolunca, %40 kayıpta ya da kalabalıklaşınca dönüyor; son adam girince kapı kapanıyor; 30 sn bekleme.
  - Son direniş: bir kapı düşmüş ya da gedik açılmışken piyade başlangıç gücünün %35'inin altına inerse hepsi şehrin ortasına çekilip üç sıra halinde duruyor.
- [x] **Saldıran YZ'nin sur işi** (`WarSim.AttackAi.cs`)
  - Kulesi varsa en küçük kalkanlı (yoksa mızraklı, en az 20 kişi) bölük kuleye biniyor. Köprü inince sura çıkıyor, surdaki düşmana sur yolu boyunca ilerliyor; 15 hücre içinde düşman kalmayınca şehrin içine iniyor.
  - Şehrin içine giren bir bölük, 60 hücre içinde surda ok atan düşman varsa merdivenden onların yanına çıkıyor; temizleyince iniyor.
- [x] **Kapı açma / kapama** (`WarSim.Gates.cs`): açmak da kapamak da 10 sn sürüyor (2026-12-06, Yavuz; önce 4,5). Geçit yalnızca tam açıkken yürünebilir, kapanırken tamamen kapanana dek açık sayılır. İçinde adam varken kapanmıyor. Açık kapıdan düşman da geçer. Oyuncu kendi kapısına tıklayıp seçiyor (kart: sağlamlık, durum, yağın süresi, Aç/Kapat ve Yağ dök düğmeleri); O seçili kapıyı (seçim yoksa imlecin altındakini) açıp kapatıyor. Açılan / kapanan kapının üstünde ilerleme çubuğu var. İç surun kapıları savaş başında hemen açık. Kapı kanadı kemere doğru kalkıyor.
- [x] **Sura çıkış ve kuşatma kulesine binme** (`WarSim.Boarding.cs`)
  - Merdivenine yürüyebilen her bölük her sura çıkabiliyor; düşmanın surunda merdiven yalnızca şehrin içinde (`TownSide`). İçeri giren saldıran düşman suruna sağ tıkla çıkıyor.
  - Piyade seçiliyken kendi kulene sağ tık: kuleye bin. Kule yanaşana kadar arkasında bekliyorlar; köprü inince köprünün sura indiği yerin etrafına diziliyorlar (atlı binemez).
  - Düşman surundaki bölüğe yeni emir verilince surun şehir tarafındaki merdivenden içeri iniyorlar (eskiden kulenin arkasına, dışarı iniyorlardı).
- [x] **Kuşatma dengesi:**
  - Saldıran kapıdan 120–180 adım uzakta başlıyor (yer yoksa 25'er adım yaklaşıyor); mancınık menzili 80.
  - Saldıran YZ ilk 60 sn bekliyor (`DefenseRules.AttackHold`); panelde geri sayım var.
  - Mancınık taşı: askere 150 → 60 hasar, yarıçap 1,4 → 1,0; sura 120 → 200, kapıya 160 → 220. Sur hücresi 1–2 taşta yıkılıyor.
- [x] **Taraf seçimi:** sol paneldeki "Saldır / Savun" düğmesi (F9 ile aynı). Öbür tarafı YZ oynuyor.
- [x] **Görünüm:**
  - Surlarda dişler artık dış (kır) kenarda, iç kenarda alçak korkuluk var; taşlar hücre hücre biraz farklı tonda, altta daha geniş bir taban.
  - Kulelerin bütün açık kenarlarında diş, ortada kiremit sivri çatı.
  - Binaların üstünde ayrı renkli çatı katmanı: evler kiremit, kiliseler arduvaz, atölyeler katran. Bu `CityView`'da, yani ana oyunda da görünüyor.
  - Taş çarpınca düşen parçalar (`WarTrial.Debris.cs`): taş sur, kule ya da binaya çarparsa çarptığı her hücreden 2–4 parça (binadan sıva ve kiremit) düşüyor, bir sekip olduğu yerde kalıyor. Yıkılan sur hücresi 9 parça döküyor. Kimseye hasar vermiyor. 700 parçayı geçince en eskiler siliniyor.

- [x] **Harita düzenleyici (F2)** (`WarTrial.MapEditor.cs`, `WarTrial.MapDecor.cs`): savaş denemesinde F2 açar, savaş durur, kamera çalışır.
  - Araçlar: Ağaç / Çalı (sol sürükle boya; fırça 1–25 hücre, sıklık), Tarla (sürükle dikdörtgen; buğday, yeşil ekin, sürülmüş), Bina (tıkla kaldır / geri getir; yeri **Yeniden**'de açık arazi olur), Silgi.
  - "Kaydet": `StreamingAssets/Maps/<harita>.decor.json` (Rothenburg için `rothenburg.decor.json`). Dosya varsa otomatik ağaçlar yerine o kullanılır; binalar OSM id ile tutulur ve kırın otomatik temizliğinden önce gelir.
  - "Otomatik doldur" üretilmiş ağaç/çalı ekler, "Ağaç ve tarlaları temizle" hepsini siler. Otomatik tarlalar kaldırıldı (çirkindi), tarlalar elle çiziliyor.

### Ölçek ve moral (2026-12-05 oturumu)
- [x] **Yürüyüş düzeltmesi:** kol halinde yürüyen bölük artık başını izliyor (`Regiment.Trail`, `Snake`): sıralar çapanın geçtiği yol üzerinde dizili, köşede blok dönmüyor. Sokakta saf genişliği sabit, yön 10 hücre ileriye bakarak düzleştiriliyor (`Steer`), yerini gören asker oraya düz yürüyor (önceden merkeze doğru akıyordu). Çapraz/yan yürüyüş yalnızca bölüğün bütün genişliği sığıyorsa. Ölçü: Rothenburg'da adım süresi eskisiyle aynı (yeni 10,3 ms, eski 14,6 ms; editörde, gürültülü).
- [x] **Uzak görünüm** (`WarTrial.FarView.cs`): kamera 80'den uzaklaştıkça her askerin altında tarafın renginde kare (bölük tek renk leke olarak okunuyor) ve her bölüğün önünde bir sancak; 140'ta tam. Yalnızca çizim.
- [x] **Evler alçalıyor:** kamera 40'tan uzaklaştıkça şehrin evleri alçalıyor (110'da %30 boy; `CityView.HeightScale`); surlar ve askerler öne çıkıyor. Yakında sokak olduğu gibi.
- [x] **Moral** (`WarSim.Morale.cs`, `Regiment.Morale/Routing`):
  - Sarsan şeyler: kayıp (bölüğün %10'u düşünce ~0,16), arkadan gelen darbeler, çevrede 1,5 katından çok düşman varken dövüşmek, dövüşürken yanında kaçan dost bölük, yakındaki bölüğün kırılma anı (bir kerelik).
  - Dayandıranlar: surda/sur yerinde %40, savunan tarafta %20 az sarsılma; milis %30 çok.
  - 0,15'te kırılır: evine (`Home`) koşar, emir almaz, %40 güçle vurur, ona vurulan darbe kalkansız ve %25 fazla. Dövüş dışında toparlanır (üst sınır kayıpla düşer); düşman 10 hücreden uzak ve moral 0,5 olunca toparlanıp durur.
  - Saldıran YZ, yaya ordusunun ayakta kalanı (ölmemiş, kaçmayan) %30'a inince çekilme borusu çalar: herkes geri çekilir, savaş savunanın zaferiyle biter (`Withdrawn`; çekilme ekranda görünmeye devam eder).
  - Etiketin altında moral çubuğu (yeşil→sarı→kırmızı), kaçan bölükte "KAÇIYOR".
  - Rothenburg (iki taraf YZ): hücum t≈300; saldıran ~%40 kayıpta kırılıp t≈420'de çekiliyor; savunandan birkaç bölük kısa süre kaçıp toparlanıyor. Kayıplar 1289 / 5875 (moralsiz: 3796 / 8044, saldıran son adama kadar ölüyordu).
  - Komutanın ölümü henüz moralde yok (komutan şimdilik tek asker; bölük komutanları gelince).

### Sokakta yürüyüş ve sur (2026-12-05 öğleden sonra)
Yavuz'un şikâyeti: dar sokakta kontrol zor, 2-3 bölük bir yerde sıkışıyor, gidemeyince daire çiziyorlar; kale içindekiler sebepsiz dışarıdan rota çiziyor; oyun başında bölükler kendi rotalarını çiziyor.
- [x] **Saf genişliği oynamıyor** (`FitFiles`/`FitAcross`, `Regiment.WiderFor`): kol, sokağın genişliğini başta ve 1,5 / 3 hücre gerisinde ölçüyor. Yalnızca üçü de dar derse daralıyor, sokak 1,5 sn boyunca geniş kalırsa tek seferde genişliyor. Önceden köşedeki tek bir ölçüm saf genişliğini 14'ten 2'ye atıyordu; her değişimde 480 asker yeni yerine koşuyordu ("daire çizme" buydu).
- [x] **Baş yalnızca ön saflara bakıyor** (`MarchAnchor`): hız, `_slotOrder`'daki ilk iki saftan hesaplanıyor (önceden rastgele 40 asker). Arkada köşeye takılan, bütün kolu sürüklemiyor. Ön saf tıkanırsa baş da duruyor (en düşük %8).
- [x] **Çoklu seçim sokakta kuyruk oluyor** (`WarSim.OrderGroupMove`): yan yana dizilecek yer varsa eskisi gibi. Yoksa yol mesafesine göre sıralanıyorlar: en yakın hedefe gidiyor, diğerleri onun geldiği yol üzerinde birbirinin arkasında duruyor. Önceden 3 bölük 58 hücre genişliğe yayılıp evlerin arkasına ve başka sokaklara gidiyordu.
- [x] **Dost bölükler sokakta birbirinin içinden geçebiliyor** (`MoveJob`, `_clear`): farklı bölükten dost askerler birbirini %30 itiyor; yalnızca sokakta (en yakın eve 6 hücreden az: `BuildClearance`) ve en az biri yürüyorsa. Kapı önündeki kalabalık artık yürüyen kolu hapsetmiyor. Açık arazide bloklar katı kalıyor (ilk sürümde her yerde geçerliydi: iki blok iç içe girip karışıyordu, Yavuz'un ekran görüntüsü).
- [x] **Açık arazide dostun içine yürümüyor** (`FriendInWay`, `Regiment.BlockedFor`): önünde duran dost bloğun yanından dolaşıyor (±30°…80°), aynı yöne yürüyen dostun arkasında bekliyor; 8 sn sonra yine de ilerliyor.
- [x] **Çapa duvarın ötesine atlamıyor** (`Wheel`, `FaceAbout`, `Detach`, `SplitHalf`): yeni yer yalnızca `ClearLine` ile açık yoldan ulaşılabiliyorsa. Sura sırtını dönmüş bir bölük geri dönerken çapası surun DIŞINA atlıyordu; bütün rotası da dışarıdan çiziliyordu ("kale içindekiler dışarıdan gidiyor" şikâyetinin ana sebebi).
- [x] **Merdiven içeriden** (`TryStairs`): içerideki bölük kendi suruna da yalnızca şehir içindeki merdivenden çıkıyor. Sur dışından çıkılmış kendi surundan inen bölük içeri iniyor (`LeaveWall`). Nöbetçiler şehir içine yerleşiyor (`SnapInTown`; #38 önceden surun dışındaydı).
- [x] **Savaş başında rota yok** (`DeployNow`, `ArrangeDefense` içinde): savunmanın ilk dizilişi anında yerine konuyor (sura çıkanlar sur üstünde). Oyuncu açılışta yürüyen kollar ve kendi çizmediği rota çizgileri görmüyor.
- Ölçüm (`roth_headless` deney düzeneği, Rothenburg sokakları, oyunsuz): 3 bölük merkeze, öncesi hiçbiri 150 sn'de varamıyordu, sonrası 97–128 sn'de hepsi vardı. Tek bölük: öncesi varamıyordu, sonrası 149 sn. Batıya 3 bölük: öncesi 0/3, sonrası 3/3. Oyunda (kapı önündeki yedekler merkeze): 3/3 vardı, hiçbir bölük surun dışında değil.
- Açık: bekleyen savunma bölükleri dar doğu-batı sokaklarında 1-2 sıra derinlikte çok uzun hatlar halinde duruyor. Sokağa enine bakınca `FitFiles` hattı uzatıyor; sokak boyunca dönmeleri daha doğru olur.

### Moral yumuşadı, bölük içi itme, geniş ara sokaklar (2026-12-05 akşam)
Yavuz: moral bazen çok hızlı düşüyor; "şimdilik sadece çarpışırken yavaş yavaş azalsın, sonucu askerin gücünün düşmesi olsun". Sokaklar klostrofobik: seçenek 1 (küçük kasaba bölükleri + geniş ara sokaklar) denensin. Her adımdaki düzensizlik: bölük kendi askerlerini itiyor.
- [x] **Moral v2** (`WarSim.Morale`): yalnızca göğüs göğüse çarpışırken düşüyor (`MeleeWear` 0,0055/sn: tamamen bitmesi ~3 dk çarpışma; surda ×0,6, savunanda ×0,8, milis ×1,3). Çarpışma dışında geri geliyor (0,01/sn, düşman 22 hücreden uzaksa 0,025/sn). Etkisi: `Might(r)` vuruş ve ok hasarını moral 0'da yarıya indiriyor (`_regMight` → `CombatJob`). Kaçma/toplanma ve kayıp/arkadan vurulma/sayıca ezilme şokları `RoutOn` (kapalı) arkasında duruyor. Saldıranın çekilmesi (`WithdrawIfBeaten`) kayba bağlı, aynen.
- [x] **Bölük içi itme yumuşak** (`MoveJob`, `OwnRanksGive` 0,35): aynı bölükten iki asker çarpışma dışında birbirini %35 itiyor; yerini arayan bir asker bütün bloğu dalgalandırmıyor. Çarpışan ya da saf bozmuş (`Free`) askerde itme tam: çatışma hattındaki ezilme aynen.
- [x] **Kasaba bölükleri 240 kişi** (`WarTrial.Armies`, `TownRegimentMen`): kuşatmada savunan aynı 8000 askeri 33 bölükte getiriyor (önceden 16 × 500). Saldıran 500'lük bölüklerle açık arazide.
- [x] **Dar ara sokaklar genişledi** (`WarTrial.Alleys`): sur içinde 1–2 hücrelik sokaklar boyunca evlerin sokağa bakan bir sıra hücresi açılıyor; ev çizimi o hat boyunca düz kesiliyor (`ClipHalf`). Evin %40'tan azı kalacaksa ev kaldırılıyor. Rothenburg: 635 ev kırpıldı, 62 ev kalktı, 2726 hücre açıldı. Savaş bitince evlerin şekli geri konuyor (`RestoreAlleys`). Ana caddeler, meydanlar, sur dışı aynı.
- Oyunda (Rothenburg, iki taraf YZ, 6 dk): hata yok; kayıplar savunan 91 / saldıran 2122, ortalama moral 0,99 / 0,91. Kaçan bölük yok. Denge yeniden bakılmalı (savunan çok rahat olabilir).
- Testler: 62/62 (MoraleTests: eski kurallar `RoutOn = true` ile; yeni: çarpışmada yavaş düşüş, düşük moralde daha az öldürme).

### Başlangıç dizilişi ve yerleşme (2026-12-05 gece)
Yavuz: bazı bölükler uzun ince hat, bazıları kare başlıyor; binanın içinde asla başlamasın. Bölüğün %30'u yerine varınca geri kalanı yakında durup aynı yöne baksın (bina yanında itişip duruyorlar).
- [x] **Başlangıçta kendi bloğu** (`WarSim.Stance`, `DeployNow`): YZ'nin seçtiği noktada blok sığmıyorsa, 10 (gerekirse 20) hücre içinde, sokaktan ulaşılan, en az dönüşlü (0/±45/±90°) ve önceden dizilmiş bölüklerle çakışmayan yere konuyor. Sığmazsa 3/4, 1/2 genişlik; o da olmazsa en iyi kısmi yer. YZ o bölüğü yerinde bırakıyor (`SetOutFor`). Rothenburg: 25 bekleyen bölükten 21'i tam blok (önceden 3×80, 117×3 gibi hatlar vardı), 4'ü 1/3 genişlikte (kapı önü çok kalabalık).
- [x] **Duran bölük şeklini koruyor** (`FitFiles`): bloğu (ya da 3/4, 1/2'si) sığıyorsa sokak ölçümü onu değiştirmiyor; hiçbir yere sığmasa da 1/3 genişlikten ince saf yok.
- [x] **Binada asker yok**: başlangıçta askerin rastgele kaydırılması bina içine düşmüyor; ilk dizilişte yer bina içindeyse en yakın açık hücre. Oyunda ölçüm: 0 asker bina içinde.
- [x] **Yerleşme** (`WarSim.Settle`): duran bölüğün %30'u yerindeyse bölük "yerleşiyor": yerindeki askerler orada kalıyor, yerine 0,5 sn'de yaklaşamayan (8 hücre içinde) asker olduğu yerde durup bölüğün yönüne bakıyor. Kim nerede duruyor yeniden sıralanmıyor; itilen asker itildiği yerde kalıyor. Bölük yürüyünce, dönünce, çarpışınca ya da %5 adam kaybedince yeniden diziliyor. Sur/kule/kuşatma işindeki bölükler hariç (tırmanan asker "takılmış" sayılmasın).
- Testler: 63/63 (yeni: `Arrived_NextToAHouse_TheMenStandStill`).
- [x] **YZ insan hızında emir veriyor** (`WarSim.Command`): Yavuz: "ben 2-3 bölük seçip plan yaparken YZ bütün askerine emir vermiş oluyor". Her emir bir komut; komut 2,5 sn'de bir geliyor, en çok 3 birikiyor (`CommandEvery`, `CommandBurst`). Bir düşünme turunda aynı yere (12 hücre) ya da aynı düşmana verilen emirler tek komut: oyuncunun birkaç bölüğü seçip tek tıkla göndermesi gibi, "hepsini seç, saldır" imkânı duruyor. Yer düzeltme gibi önemsiz emirler (`GoTo`, kapı önünde bekleme) ancak bir komut artırabiliyorsa veriliyor: biri hep düşmana tepki için kalıyor. Hedefine 8 hücreden yakın duran bölüğe ufak kaydırma emri verilmiyor. Başarısız olabilen emirler (kule, koçbaşı, sura çıkma, mancınık) komutu yalnızca verilince harcıyor (`CmdCan`/`CmdUse`). Ücretsiz: savaş öncesi diziliş, genel geri çekilme, başlamış bir çıkışın adımları. Oyuncunun emirleri hiç sınırlanmıyor (sınır yalnızca YZ düşünürken: `_aiThinking`). `CommandLimit = false` eski hızı geri getirir.
  - İlk denemede komutlar boşa yanıyordu (mancınık emri her turda yeniden; savunmanın `GoTo` çalkantısı 94/237 sn); saldırı hiç ilerlemedi. Düzeltildi; Rothenburg t=380'de iki tarafta da yedek komut var, hücum ve çarpışma sürüyor.
  - Testler: 66/66 (yeni `CommandTests`: aynı düşmana 4 bölük tek komut; 3 ayrı hedef 10 sn arayla sırayla; sınırsızken hepsi birden).
- [x] **Asker boyu kameraya bağlı** (`WarTrial.DrawFast`, `FigureNear`/`FigureFar`): her yerde 1,5 kat (~2,9 m, Yavuz: "uzun") yerine yakında 1,1 kat (~2,1 m), evlerin alçaldığı aralıkta (kamera 40→110) 1,6 kata çıkıyor. Yakında sokak ve saflar doğal oranda, uzakta bölükler okunaklı.

### Sur merdivenleri, boş surlar (2026-12-06)
Yavuz: "surlardaki mızraklı ve okçuları sil, oyuncu kendi yerleştirmeli; surların yanlarına arada bir merdiven koy, askerler oradan çıksın, gerçek bir oyun gibi sura dizilsin. Şu an hem sura koymak zor hem ışınlanıyor gibi dümdüz diziliyorlar."
- [x] **Merdivenler** (`WarSim.Stairs`): sur parçalarının (kule/kapı değil) şehir tarafında, 16 hücrede (~40 m) bir taş merdiven; sur boyunca 3 hücre uzanıyor, kapılara 8 hücreden yakın değil, dibi geniş yerler önce. Rothenburg: 58 merdiven. Çizim: `WarTrial.StairMeshes` (8 basamak + sahanlık, taş mesh'in içinde).
- [x] **Tek tek çıkış**: sura gönderilen bölük en uygun merdivenin dibine yürüyor (yürüme + merdiven tepesinden hedefe uzaklık×2), adamlar 0,35 sn arayla (`StairGap`) 2 sn'de (`ClimbTime`) çıkıyor; önce çıkan en uzak yere gidiyor (arkadakilerin yerlerinden geçmesin). 250 kişilik okçu bölüğü ~90 sn'de tamamen yukarıda. Merdivendeki adam yükseklikle ve merdiven yönünde çiziliyor.
- [x] **İniş de merdivenden**: suradaki bölüğe başka emir verilince her adam en yakın merdivene yürüyüp iniyor, sonra bölüğe katılıyor. Aynı sur hattında başka yere gönderilen bölük inmeden sur üstünden yürüyor.
- [x] **Sur üstü yol** (`BuildWallGraph`, `MoveJob`): sur parçaları arasında komşuluk grafiği; adam yeri başka parçadaysa sıradaki parçayla birleşme noktasına yürüyor (kule köşesinde takılmıyor). İki yerden birleşen parçalarda (kapının iki yanı) düz gidiyor. Sur yıkılınca grafik yeniden kuruluyor.
- [x] **Surlar başta boş**: oyuncu savunurken `ArrangeDefense(0, false)`: sura gidecek okçu/mızraklı bölükler merdiven dibinde, yerde bekliyor; nöbetçi hattı (`SetupWatch`) kaldırıldı. YZ savunurken de artık merdivenden çıkıyor (Rothenburg YZ-YZ, t=373: 415 savunan surda, hatasız).
- [x] **Sura tıklamak kolay**: fare ışını önce sur tepesine çarpıyor (önceden zemine, surun ötesine düşüyordu; eğik kamerada 2–4 hücre kayma).
- Testler: 68/68 (yeni `Wall_ALongRegiment_GoesUpSeveralStairsAtOnce`; değişen: `Garrison_ClimbsTheWall_AndShootsFurther` tek tek çıkış/iniş; `Wall_TwoRegiments...` 80 sn; yeni `Wall_SentAlongIt_TheyWalkRoundTheTower`).
- [x] **Birden çok merdiven** (Yavuz: "90 sn fazla"): bölük tutacağı sur parçasındaki en çok 3 merdiveni birlikte kullanıyor (`MaxFlights`); yerler merdivenlere eşit paylaşılıyor, o merdivenin adamları dibinde sıklaşan bir kuyruk oluyor (`WaitSpot`), uzaktaki merdivene parça parça yürüyorlar; 15 sn kimsenin varamadığı merdivenin yerleri bölüğün kendi merdivenine geçiyor (`FlightGiveUp`). Düz sur: 100 kişi 23 sn, 150 kişi 28 sn, 200 kişi 34 sn. Rothenburg'da 250 okçu: 50 sn'de %85–98 yukarıda (önce ~90 sn). Daha hızlı istenirse: çıkarken koşar görünüm / `StairGap` küçültmek.
- [x] **Geniş merdiven, 3 şerit** (Yavuz: "merdiveni bi tık büyüt, ikişerli üçerli çıksınlar"): dibinde iki sıra açık yer olan merdiven 1,45 genişlikte çiziliyor ve 3 şeritli (`Lanes`); her şerit kendi 0,35 sn aralığıyla, adamlar yan yana çıkıyor (Rothenburg: 58 merdivenin 54'ü geniş). Düz sur, 3 merdiven: 40/100/150/200 kişi 8,6/11,6/17,2/19,1 sn.
- [x] **Merdiven dibinde yığılma giderildi**: (1) yan merdivene yalnızca oraya düz yürüyebilen adam çağrılıyor, yolu kesilen sıraya dönüyor (`GroundSight`/`WalksOver`; önceden ev arkasındaki merdivene çağrılanlar kendi merdiveninin dibinde üst üste yığılıyordu); (2) aşağıda bekleyenler merdiven dibinden dışa doğru açık hücrelere dörder dörder yayılıyor (`ReserveSpot`, BFS; dar sokakta da iki adam bir noktaya düşmüyor). Rothenburg, 2×250 okçu aynı sur parçasına: ikisi de emirden ≤48 sn sonra 250/250 yukarıda (önce 156 ve 215'te takılıyordu), üst üste adam 0.
- Açık: merdivendeki adam vurulabiliyor ama yerdeki gibi itilmiyor; tırmanma sırasında savunanın kendi kuyruğu dar sokağı tıkayabilir.

### Tasarım kararları (2026-12-06, Yavuz ile)
Yavuz: "oyunun temeli tamam ama istediğim kadar eğlenceli değil; komut verip sadece izliyoruz." Anlaşılan sıra:
1. **Kırılma geri gelecek ama yavaş**: yavaş erime bölüğü "sallanma"ya getirir (görünür işaret), kırılmayı bir olay tetikler (yandan/arkadan vurulma, sancak düşmesi, kapı/sur düşmesi, yanındakinin kaçması).
2. **Komutan**: oyuncunun sahada doğrudan yönettiği bir komutan; yanındaki bölükleri tutar, sallananı toparlar, ölürse ordu sarsılır. "Nereye bakmalıyım?" sorusu.
3. **Zamanlamalı hamleler**: kızgın yağ, okçulara "şimdi ateş", kapıdan çıkış, gedik barikatı gibi az sayıda, doğru anda kullanılan araçlar. "Ne zaman?" sorusu.
4. Kriz anlarının görünmesi (ses, uyarı, kamera), denge ölçümü.

### Kırılma, komutan, hamleler, uyarılar (2026-12-06, ilk sürüm)
Yavuz: "hepsini birden yap". Tasarım kararlarının 1–4. maddeleri:
- [x] **Yavaş kırılma** (`WarSim.Leadership`, `WarSim.Morale`): moral yavaşça eriyor: göğüs göğüse savaşta 0,0055/sn, artı ölenler (bölüğün yarısı ölürse ~0,45). `WaverAt` 0,35'in altında bölük **sallanıyor**: bayrağında sarı "SALLANIYOR", askerler omzunun üstünden arkaya bakıyor, uyarı çıkıyor. Sallanan bölüğü bir **şok** kırıyor, ama sallanmaya başladıktan en az 6 sn sonra (`WaverGrace`, oyuncu görüp bir şey yapabilsin). Şoklar: yandan/arkadan vurulma, bir anda çok ölü (taş, yağ), yanındaki bölüğün kaçması, kapının kırılması, surun yıkılması, ok yağmuru, komutanın düşmesi. Moral sıfırsa şoksuz da kırılıyor. Sallanmayan bölüğe şok işlemiyor. Kaçan bölük düşmandan uzak ve moral 0,5'te toparlanıyor.
- [x] **Komutan**: savaş başında komutan ve yanındaki 11 asker ayrı bir **muhafız bölüğü** oluyor (bayrakta ★; C ile seçilir, kamera izler). Komutanın 18 hücre çevresinde: aşınma yarı hızda, şok yalnızca morali 0,15'in altındakini kırıyor, kaçanlar 0,3'te toparlanıyor. **Haykırış** (muhafız seçiliyken R): çevresindeki bölüklere +0,25 moral, kaçanlar (düşman 6 hücreden uzaksa) duruyor; dakikada bir. Komutan düşerse bütün ordu −0,1 moral, 40 hücre içindekiler şok alıyor. YZ muhafızını en büyük bölüğünün 8 hücre arkasında tutuyor. K ile yeni komutan seçilince muhafız onun etrafında yeniden kuruluyor.
- [x] **Zamanlamalı hamleler** (`WarSim.Tactics`):
  - **X kaynar yağ**: imleçteki kendi kapında, kapıda adamın varsa (surda ya da kapının arkasında, 7 hücre). Kapı önündeki düşmanlara 130 hasar (kapıdan uzaklaştıkça yarıya iner); koç tayfası da yanıyor; vurulan bölükler şok alıyor. Kapı başına 45 sn'de bir. Savunan YZ, kapıda koç varsa ya da 15+ düşman yığılmışsa döküyor.
  - **Z şimdi ateş**: seçili okçuların hepsi birden atıyor, oklar ×1,6, vurulan bölük şok alıyor. 30 sn'de bir.
  - ~~T çıkış~~ (kaldırıldı, 2026-12-06): çıkış artık elle: kapıyı O ile aç, bölükleri gönder, kapat.
  - **R asker barikatı**: seçili piyade imleçteki sokağa (ya da gediğe, moloz olur) uçtan uca barikat kuruyor; yanındayken ve savaşmıyorken ~12 sn. Halkın barikatıyla aynı (kırılabilir).
- [x] **Uyarılar**: sallanma, kaçma, toparlanma, kapı zorlanıyor / dayanmıyor / kırıldı, gedik, düşman surda, komutan düştü; düşmanın kaçan bölükleri ve komutanı da. Haber satırının altında son 5 uyarı (14 sn kalıyor, tıkla ya da J: kamera oraya). Büyük krizler ayrıca haber satırına düşüyor.
- Testler 78/78 (yeni `LeadershipTests` 10; `MoraleTests` "kimse kaçmaz" testi "önce sallanır, sonra kırılır" oldu).
- **Denge ölçümü** (Rothenburg, YZ-YZ, iki savaş): savaş 534–577 sn sürüyor, ikisinde de savunan kazanıyor (saldıran çekiliyor). Kayıplar 4328/4897 ve 5055/5347. Kaçan bölük 9/11 ve 8/10, sallanma uyarısı 23–30, kaynar yağ 1–4 kez. Bölükler artık yok olmadan önce kırılıyor (önceki sürümde ağır savaşta hiç sallanma olmadı).
- Açık: kırılmalar çoğunlukla "yandan/arkadan vuruldu" ile; karışık göğüs göğüse savaşta bu neredeyse hep oluyor (eşik: arkadan gelen darbeler ≥3 ve ≥%30). Sallanma işareti kalabalık savaşta zor seçiliyor (bayraktaki yazı asıl işaret). Ses yok. Yağın görüntüsü basit (kahverengi leke + buhar).

### Sayı dengesi ve cila (2026-12-06, akşam)
Yavuz: "gerçek hayatta saldıran mı savunan mı çok olur, ona göre dengeleyelim". Tarihte surlu şehre saldırı en az 3'e 1 isterdi; şehir eksiğini sur, kapı, yağ, nöbet ve silahlanan halkla kapatır. Hedef: iyi oynanan savunma kazanır, boş duran kaybeder.
- [x] **Kuşatmada sayılar** (`WarTrial.Armies`): saldıran 9000 (`SiegeAttackers`), şehir 3200 asker (`SiegeDefenders`, ~2,8'e 1), üstüne nöbet ve oyuncunun silahlandırabileceği ~1650 milis. Şehrin karışımı `TownMix`: %30 mızrak, %30 kalkan, %35 okçu, %5 atlı. Açık alan savaşı eskisi gibi 8000'e 8000.
- [x] **Şehir teslim olur** (`WarSim.Morale.YieldIfBeaten`): düşman surların içindeyse ve şehrin askerlerinden ayakta kalan (ölmemiş, kaçmıyor; milis sayılmaz) başlangıcın %15'ine (`YieldAt`) düştüyse şehir teslim oluyor, savaş bitiyor. YZ'ye de oyuncuya da geçerli. Uyarı: "Şehir teslim oldu" / düşmanınkiyse "Düşman şehri teslim etti!".
- [x] **Surlar daha dayanıklı** (`WarTypes`): sur hücresi 220 → 700, kule 360 → 1100 can (bir taş 200 vuruyor; eskiden tek taş gedik açıyordu, savaş başlamadan 2 gedik açılıyordu). Mancınık testi buna göre: surdakiler artık gedikle düşüp değil, taş isabetiyle ölüyor.
- [x] **Yandan vurulma şoku** seyreldi: büyük bölük birkaç darbeyi kaldırıyor (arkadan gelen darbe ≥ max(4, ayakta/40) ve ≥%35). Önceki ölçümde kırılmaların 5/9'u bu sebepledi.
- [x] **Uyarılar büyüdü**: 560×32'lik satırlar, 16 punto; kötü haber kırmızı ve "!" ile; yanında saat ve "tıkla: oraya bak". Haber satırı ve bildirimler (18 punto) de büyük.
- [x] **Bayraklar** üst üste binmiyor: çakışan bayrak üstündekinin üstüne kaydırılıyor (`Unclutter`).
- [x] **Sol panel** sadeleşti: uzun tuş listesi yerine "Tuşlar ve kontroller [F1]" düğmesi; F1 iki sütunlu bir yardım penceresi açıyor (`HelpWindow`, metin `HelpText`). Panel 380×280, asker/kapı kartı altında (y=300).
- [x] **Kaynar yağ görüntüsü**: kapının üstünden dışarıya akan koyu yağ (1,6 sn), kapı önünde yayılan ve solan gölcük (birkaç disk), yükselen buhar bulutları. Leke kapının dış yüzüne düşüyor (`GateOutside`).
- **Ölçümler** (Rothenburg, YZ-YZ; ölçümler adımlar RunCommand çağrıları arasında kaydığı için birebir tekrarlanmıyor):

| Şehir | Değişiklik | Sonuç | Kayıp şehir/saldıran |
|---|---|---|---|
| 2400 | — | 405 sn, şehir teslim | 2026/1894 |
| 3200 | eski sur canı | 585 sn, saldıran kazandı (17 gedik) | 2726/3280 |
| 3200 | sur 700 | 435 sn, saldıran kazandı | 2721/2554 |
| 3200 | sur 700 (ikinci) | 638 sn, saldıran kazandı | 2727/5379 |
| 3200 | oyuncu hiçbir şey yapmıyor | 524 sn, saldıran kazandı | 2723/1896 |

  YZ savunması kıl payı kaybediyor, boş duran açık ara kaybediyor; milis, yağ, barikat ve haykırışla iyi oynayan kazanabilmeli (Yavuz süvariyle üstten girip kazandı).
- Açık: yağın akışı ekran görüntüsünde hiç yakalanmadı (1,6 sn sürüyor). İki yanı da şehir olan iç kapılarda (`GateOutside` dış taraf bulamıyor) leke kapının altına düşüyor. Ses yok. Kısayol grupları (1–9) sonraya.

### Toplanma noktası ve tarihi kuşatma planı (2026-12-06, gece)
- [x] **Toplanma noktası** (`WarSim.Rally`, `WarTrial.Rally`): T imleçteki yere tarafın toplanma noktasını koyuyor (üstünde yine T: kaldırır). Kırılan bölükler başlangıç yerlerine değil oraya koşuyor; vardıklarında moral iki kat hızlı geliyor ve 0,3'te (komutanın yanındaki gibi) toparlanıp orada duruyorlar. Nokta varken yolda toparlanmıyorlar (yalnızca orada ya da komutanın yanında). Yerde tarafın renginde direkli sancak, üstünde "Toplanma noktası" etiketi. YZ'nin noktası yok.
- [x] **Saldıran YZ evre evre kuşatıyor** (`WarSim.SiegePlan`; M3'ün "yarı senaryolu saldıran"ı): 1) **Dövme** (`BombardTime` 90 sn): mancınıklar atıyor, ordu ok menzili dışında bekliyor; 2) **Kuleler** (en çok `TowersTime` 80 sn ya da bir kule yanaşana dek): kuleler ve binecek bölük yola çıkıyor; 3) **Koçbaşı**: koç kapıya gidiyor, piyade arkasında toplanıyor; 4) **Genel hücum**: kapı ya da bir sur yıkılınca (ya da koç ölünce) herkes saldırıyor (eski YZ). Sur yıkılırsa ara evreler atlanıyor; eksik makine (kule yok) evreyi atlatıyor. Her evre uyarı olarak çıkıyor ("Düşman: …", kırmızı, haber satırında); sol panelde "Düşman: kuleler surlara yanaşıyor (sırada koçbaşı)". Açık alan savaşında plan yok.
  - Rothenburg YZ-YZ: dövme 60. sn, kuleler 151, koç 232, genel hücum 252 (kapı kırıldı).
- [x] **YZ takılması ölçüldü**: tarafların düşünme turu ölçülüyor (`AiMs`, `AiMsMax`). Rothenburg YZ-YZ, 400 sn: en uzun tur savunanda 21 ms, saldıranda 26 ms. Eski ~170 ms'lik takılma artık yok (sonradan gelen değişikliklerle gitmiş); iş gerekmedi.
- Testler 81/81 (yeni: toplanma noktasına koşup orada toparlanma, kuşatma planının sırası).
- Açık: planlı saldırı daha etkili; YZ-YZ ölçümünde şehir 406. sn'de 1285'e 6261 gerideydi (önce kıl payı kaybediyordu). Denge sonraki iş. Oyuncu hiçbir şey yapmazsa ilk ~3 dakika durgun geçiyor (mancınık, surda adam yoksa kimseyi öldürmüyor).

### Dövme evresini doldurmak (2026-12-06, gece)
- [x] **Mancınıklar sura atıyor**: dövme evresinde kapıdan 10–35 hücre uzaktaki, mancınıklara en yakın sur parçasını dövüyorlar (önceden surun dışındaki bir bölüğe attıkları için sur hiç hasar almıyordu).
- [x] **Çıkış baskını**: mancınıkların önünde bir **muhafız** (en yakın mızraklı bölük) duruyor ve 35 hücre içine gelen düşmana saldırıyor. Genel hücuma dek ordunun geri kalanı yalnızca 40 hücre içindeki düşmana tepki veriyor (`ReactNear`); bekleyen piyade mancınıklardan 24 hücre uzakta diziliyor (`EngineRoom`). Yani süvariyle çıkıp mancınıkları yakmak mümkün, ama muhafızı geçmek gerek. Tayfası ölen makine (mancınık, koç, kule) **yanıyor**: kömürleşmiş enkaz, bir dakika alev, sonra köz ve duman sütunu; "Düşmanın mancınığı yandı!" uyarısı.
- [x] **Okçu atışmaları**: dövme sırasında saldıranın okçuları oran gözetmeden surdaki adamlarla ok atışıyor; üçte biri düşünce geri çekiliyor.
- [x] **Sur hasarı görüntüsü** (`WarTrial.Siegeworks`, yalnızca görüntü): taş yiyen sur ve kule hücrelerinin açık yüzlerinde kırık taş yaması, koyu çatlaklar, üstte kopuk kenar; dibinde dökülmüş taşlar. Hasar arttıkça çoğalıyor.
- Testler 82/82 (yeni: baskına muhafız çıkıyor, ordu yerinde kalıyor, yanan mancınık duyuruluyor).
- Açık: 90 sn'lik dövmede yalnızca ~8 sur hücresi hasar alıyor (mancınıklar menzile girmek için yürüyor, taş dağılıyor); gedik açılmıyor. Baskın elle denenmedi; savunan YZ'nin baskını için aşağıya bak.

### Savunan YZ araçları kullanıyor (2026-12-07)
- [x] **Baskın**: savunan YZ'nin süvarisi de mancınıklara çıkıyor (`SortieRange` 70→110; süvari için cesaret eşiği yarı). Kapı baskın için açılınca saldıran artık bunu "gedik" sayıp genel hücuma geçmiyor (yalnızca kırık kapı sayılıyor).
- [x] **Barikat** (`WarSim.DefenseTools.cs`): her gediğe, ve dayanamayan kapının arkasına, 45 hücre içindeki boşta bir piyade bölüğü barikat kuruyor (8 sn'de bir, orada yoksa).
- [x] **Halkı silahlandırma**: düşman şehre girince ya da ayaktaki asker başlangıcın %60'ına inince, kavgaya en yakın sığınağın halkı silahlanıyor (15 sn'de bir sığınak); "…: halk silahlandı" uyarısı.
- YZ-YZ Rothenburg (589 sn, şehir teslim oldu): baskın 106. sn'de çıktı, 119/160 ile döndü, mancınık yakamadı (kapı önündeki bekleyen piyadeye takıldı). 4 barikat, 8 milis bölüğü (520 kişi). YZ düşünme en çok ~42 ms. Testler 82/82.
- Açık: baskın mancınıklara ulaşamıyor; bazı piyade hâlâ mancınıklara 15 hücre yakın duruyor.
- [x] **Baskının yolu açıldı** (2026-12-07, ikinci tur): koçbaşı evresine dek bekleyen saldıran piyade mancınıkların *arkasında* duruyor (önceden kapıyla mancınıklar arasındaydı). Dövme sırasında okçular kapının önüne değil, dövülen sur parçasına ateş ediyor. Savunan YZ baskına **yolu açık olan herhangi bir kapıdan** çıkıyor (yan kapı da olur). Mancınığa giden düz yolda 12 hücre içindeki düşman, binicilerin %30'unu geçmemeli ve yol şehrin içinden geçmemeli (`SortieWayClear`). `SortieWhy`: baskının neden çıkmadığını gösteren geliştirici satırı.
- YZ-YZ: baskın 64. sn'de çıktı. Arazi yüzünden doğudan dolandı, dövülen surun önündeki okçulara takılıp 157/160 ile döndü; mancınık yine yanmadı. Şehir 645. sn'de teslim oldu. Barikat 1, halk silahlanması 12 kez. YZ düşünme en çok 28 ms. Testler 82/82.
- Denenip geri alınan: süvarinin okçuları hedef alması. 3 okçu bölüğüne daldı, 160 kişiden 14'ü kaldı.
- Açık: süvarinin gerçek yolu (akış alanı) düz çizgiden sapıyor. Yol denetimi düz çizgiye bakıyor, gerçek yola bakmalı.

### Görüş alanı / savaş sisi (2026-12-07)
Yavuz "daha stratejik bir şey lazım" dedi. Plan sırası: **1) görüş + aldatma**, 2) yardım ordusu saati, 3) sınırlı malzeme ve halkın işe dağıtılması, 4) lağım.
- [x] **Görüş** (`WarSim.Vision.cs`, ekranda `WarTrial.Fog.cs`): her taraf yalnızca kendi bölüklerinin, kulelerinin ve kapı kulelerinin (nöbetçileri) gördüğünü görüyor. Hücre 2,5 m.
- [x] **Görülmeyen zemin haritada belli** (Yavuz: "yarı saydam bir şeyle belli et, harita gözüksün"): `WarSim.SightMap` oyuncunun tarafı için 2 hücrelik karelerle neyin görüldüğünü çıkarır (yerdeki bölüklerden evlere/surlara/derin koruya kadar ışınlar; sur, kule ve kapı kulesinden çatıların üstünden daire). `WarTrial.Fog` bunu yarım saniyede bir dokuya yazar; zemin ve ev/sur shader'ları (`HordeCityGround`, `HordeInkLit`, `FogOfWar`) görülmeyeni koyulaştırıp soldurur. Kareler bulanıklaştırılıp shader'da yumuşak bir eşikle kesilir: kenarlar yuvarlak, basamaksız. Editörde 4–8 ms, yarım saniyede bir.
  - Menziller: yerden 90 hücre; surdan ve kuleden 200 hücre (çatıların üstünden). Surdaki adam gökyüzüne karşı durduğu için 180 hücreden görünüyor. Koru içindeki adam 14 hücreden; temas halindeki (6 hücre) her zaman.
  - Yerde evler, ayaktaki sur ve kule, kapalı kapı ve 12 hücreden kalın koru görüşü kesiyor. Gedik ve açık ya da kırık kapı kesmiyor.
  - Korular kır manzarasının ağaçlarından çıkıyor (7×7 alanda 3+ ağaç). Tek ağaç saklamıyor.
  - Bölüğün "gözleri" ve "görünen yerleri": ortası ile en öndeki, en arkadaki, en soldaki ve en sağdaki adamı.
  - Yarım saniyede bir bakılıyor, iki taraf çeyrek saniye arayla. En uzun bakış ~12 ms.
- [x] **YZ de yalnızca gördüğünü biliyor:** tehdit hesabı, en yakın düşman, okçu hedefi, baskın planı ve yolu, mancınık muhafızı ve halkı silahlandırma görülmeyeni saymıyor. Savunan, açık arazideki saldıran orduyu baştan görüyor (gerçekçi). Saldıran yalnızca surdakileri ve dışarı çıkanları görüyor; şehrin içindeki yedek ve kapı safı gizli.
- [x] **Ekranda:** görülmeyen düşman bölükleri (askerleri, sancakları, uzak görünümdeki lekeleri, koçbaşı, kule ve mancınıkları) çizilmiyor. Son görüldüğü yerde soluk bir sancak duruyor: "MZR ? · 40 sn", 2 dakika.
- Sis testlerde kapalı (`WarSim.Fog`, varsayılan false), savaşta açık. Geliştirici: `WarTrial.DevNoFog`, `DevView(team)` (o tarafın gözünden bak), `DevShotGui` (arayüzlü ekran görüntüsü).
- Testler 84/84 (yeni: sur şehri gizliyor, kapı kulesi dışarıyı görüyor, YZ görmediğine gitmiyor; koru içindekiler ancak yaklaşınca görünüyor).
- YZ-YZ: şehir 584. sn'de teslim oldu. Savunanın baskını bu kez koçbaşını yaktı.
- [x] **Aldatma / sahte saldırı** (`WarSim.Feint.cs`, 2026-12-08; Yavuz: "her seferinde yapmasın, her seferinde aynı yere yapmasın"): saldıran YZ savaşların ~%55'inde (`FeintChance`) yayanın ~%30'unu başka bir dış kapıya ya da gerçek kapıdan ≥70 hücre uzak bir sur parçasına yollar; ok menzilinin hemen dışında, surun tam karşısında görünür biçimde durur. Yer ve zaman `BattleSeed`'den (oyun her savaşta yenisini verir): her savaş farklı, aynı tohum aynı. En çok 200 adım yürünecek yer seçilir. Vardıktan en az 45 sn sonra, koçbaşı 20–60 sn çalışınca, genel hücumda, %40 kayıpta ya da 260 sn'de biter; birlikler gerçek kapıya döner. Savunan YZ onları gördüğü için (sis) tehdit sayar ve oraya adam kaydırır. Haritaya özel hiçbir şey yok: kapılar/surlar yapı listesinden, yollar yol bulmadan. Testler: `FeintTests` (her savaş değil + farklı yerler; doğuya yürür, şehir oraya adam yollar).
- [x] **Uzun kuşatma (kuşatma günleri)** (`WarSim.SiegeDays.cs`, `WarSim.Night.cs`, ekranda `WarTrial.SiegeDays.cs`; 2026-12-08). Başlangıç ekranında "Tek savaş ▸" düğmesi Kısa (2 gün × 6 dk), Klasik (3 × 7 dk) ve Uzun (5 × 8 dk) arasında döner; "Ayarla" ile gün, gündüz süresi, erzak, yardım ordusu (var/yok, günü) elle değişir.
  - Aynı `WarSim` günler boyu sürer: ölüler, gedikler, yanan makineler kalır.
  - Gün, güneş batınca (`DayLength`) ya da saldıran o günün sabahki ayakta yayasının %45'ini yitirip çekilince biter. Sim gece durur, iki tarafın emirlerini bekler (`Morning`).
  - Sabah: saldıranlar ilk günkü ordugâh yerlerine, şehrin dışarıdaki askerleri içeri döner; moral yerine gelir; dış kapılar kapanır; saldıran YZ planı (kapı, dövme, sahte saldırı) yeniden kurar; 25 sn sakin bekler.
  - **Gece işleri modüler:** her iş bir `NightAction` sınıfı (ad, taraf, ekip, şart, olasılık, sonuç). Yenisi `NightActions` listesine bir sınıf eklemektir. Taraf başına 3 ekip.
    - Şehir: gediği ör (taştan zayıf), kapıyı onar (kırık: %60 ile kapanır; hırpalanmış: +%40), karşı lağım (%60), gece baskını (makine yakar; %50, devriye varsa %25), haberci (yardımı bir gün erken getirir; %65 / %35), yarım pay.
    - Ordugâh: devriye, sahte saldırı planla, kuşatma makinesi yap (2 ekip), lağım kaz (2 gece; şehir ilk gece sesini duyar; sur 10 parça çöker), erzak topla (%75, +1,5 gece).
  - İki taraf gizli seçer, sonuçlar birlikte ve savaşın tohumundan çözülür (online'a uygun). YZ tarafları için `NightAi`.
  - **Erzak:** her gece biri gider (yarım payda yarım). Şehrin biterse ertesi gün moral %60'tan başlar; bir gece daha giderse şehir teslim olur. Ordugâhınki biterse kuşatma kalkar.
  - **Yardım ordusu:** Build'den önce eklenir, savaşın dışında bekler (`Parked`). Günü gelince öğleye doğru ordugâhın arkasındaki harita kenarından çıkar, kendi basit aklıyla en yakın düşmana saldırır (şehrin YZ'si ona dokunmaz). Gün sonunda saldıranın yarısından güçlüyse kuşatma kalkar.
  - **Bitiş:** son güneş batışına dayanan ya da yardımı gelen şehir kazanır; saldıranlar ilk ordunun %30'una düşerse kuşatma kalkar. Şehir düşer, teslim olur ya da aç kalırsa saldıran kazanır.
  - Testler: `SiegeDaysTests` (lağım suru yıkar, şehir örer, koçbaşı ordugâha döner; baskın makine yakar, ordugâh yeniden yapar; açlıkla teslim; son güne dayanınca zafer; yardım gününde gelir ve saldırır).
  - Rothenburg YZ-YZ deneme (Klasik, 300 sn gün): 1. gece haberci yakalandı, lağım başladı, erzak toplandı. 3. gün yardım geldi, gün sonunda kuşatma kalktı (kayıp 2494 / 4459).
  - Açık: ilk günler kısa gündüzde koçbaşı ancak gün sonuna doğru kapıya varıyor (90 sn dövme + 80 sn kule). Gece görsel olarak karanlık değil. Oyuncu saldıran olunca yardım ordusu uyarısı yalnızca savunan tarafta görünüyor (bilerek). Online için gece emirleri ağdan geçmeli.
- Açık: sol paneldeki düşman toplam asker sayısı hâlâ görünüyor. Siviller sisten etkilenmiyor. Sahte saldırı oyuncuya duyurulmuyor (savunan oyuncu kendisi görüp anlamalı).

### Sonra
- [ ] Moral: Cesur/Ürkek'in bölük moraline etkisi, ~~oyuncunun toplanma noktası~~ (yapıldı), seviyeli bölüklerin daha dayanıklı olması.
- [ ] İkmal.
- [ ] Serbest mod (şehir seçimi, mahalleler, takviye).
- [ ] Çevrim içi (belki).

---

## 3. Kontroller (oyunda)

Savaş denemesi **U** tuşuyla ya da sol üstteki "Savaş denemesi [U]" düğmesiyle açılıyor (harita yüklü, Hazırlık aşamasındayken). Oyun duraklatılmış başlıyor.

| Girdi | İş |
|---|---|
| Sol tık | Tek asker seç |
| Çift tık / etikete tık | Bölüğün tamamını seç |
| Sol sürükle | Kutudaki askerler (bölüğün %90'ı kutudaysa bölük) |
| Sağ tık | Yürü (sokaklardan) |
| Sağ sürükle | Cephe çiz |
| Ctrl + sağ sürükle | Kendi rotanı çiz |
| Düşmana sağ tık | Hücum |
| Kendi suruna sağ tık | Sura çık, oraya dizil |
| Düşman kapısına sağ tık | Kapıya yüklen (koçbaşı döver) |
| Kule seçili + düşman suruna sağ tık | Yanaş, köprü indir |
| Mancınık seçili + düşmana / sura / kapıya sağ tık | Taş at |
| F1 | Tuşlar ve kontroller penceresi |
| Kendi kapına tık | Kapıyı seç (kartında durum, yağın süresi, düğmeler) |
| O | Seçili kapını (seçim yoksa imlecin altındakini) aç / kapat: 10 sn, kapanırken tamamen kapanana dek açık; üstünde ilerleme çubuğu |
| Piyade seçiliyken kendi kulene sağ tık | Kuleye bin: köprü inince sura çık |
| İçerideyken düşman suruna sağ tık | Merdivenden sura çık |
| N | İş modu (savunan): sağ sürükle barikat, sağ tık kapı/gedik onar ya da barikatı kaldır |
| Sığınağa / etiketine tık | Sığınak paneli: Halkı silahlandır |
| Düşman barikatına sağ tık | Barikata yüklen (kır) |
| H / B / G | Dur / ayır-böl / birleştir |
| K | Seçili askeri komutan yap (etrafında 12 kişilik muhafız birliği kurulur) |
| C | Komutanın muhafızını seç, kamera onu izlesin (tekrar: bırak) |
| R (ya da alt çubuktaki ilk düğme) | **Özel hamle**: ne yapacağı seçili olana göre değişir. Okçu: "şimdi ateş!" (hepsi birden, oklar ×1,6; 30 sn'de bir). Komutan muhafızı: haykırış (18 hücre içindeki bölüklere +0,25 moral, kaçanlar durur; dakikada bir). Piyade + imleç sokakta / gedikte: barikat (~12 sn). Seçili kendi kapın: kaynar yağ (kapıda adamın olmalı; 45 sn'de bir). Karışık seçimde her bölük kendi hamlesini yapar. Düğme hamlenin adını ve bekleme süresini gösterir; barikat yer istediği için yalnızca tuşla, imleçle yapılır. |
| T | İmleçteki yere toplanma noktası (kaçanlar oraya koşar, orada çabuk toparlanır); üstüne yine T: kaldır |
| J / uyarıya tık | Kamerayı son uyarının yerine götür |
| Boşluk | Duraklat |
| F2 | Harita düzenleyici |
| F9 / F10 | (geliştirici) Taraf değiştir / rakip YZ aç-kapat |
| WASD, Q/E, tekerlek, orta tuş, F | Kamera |

---

## 4. Kod haritası (`Assets/Scripts/War/`)

| Dosya | İçerik |
|---|---|
| `WarTypes.cs` | `UnitType` (Kalkan, Mızrak, Okçu, Süvari, Koç, Kule, Mancınık), `UnitStats` (sayılar burada), `Regiment` |
| `WarSim.cs` | Çekirdek simülasyon. Emirler, yürüyüş, saf, alanlar (BFS), Burst işleri (`MoveJob`, `CombatJob`, `FieldJob`), oklar, kapılar, koç, saldıran YZ (`RunAiTeam`) |
| `WarSim.Walls.cs` | Sur katı: merdiven, dizilme, yer sahipliği, boşluk kapama, dışarı bakış |
| `WarSim.Siege.cs` | Mancınık (taşlar, gedik), kule (köprü), kuşatma makinesi YZ'si |
| `WarSim.People.cs` | Özellikler, öldürme, gazilik, komutan, `Names` (ad üretici) |
| `WarTrial.cs` | Oyun içi görünüm: yerleşim (kapı seçimi, içeri/dışarı), girdi/seçim, çizim (instanced), arayüz (etiketler, kart, duyuru) |
| `CivilianRules.cs` | Sivil, iş, milis ve direniş sayıları (ayar burada) |
| `WarSim.Civilians.cs` | Siviller ve sığınaklar: kaçış, kalabalık, katliam, sığınağın düşmesi (`CivMoveJob`) |
| `WarSim.Works.cs` | İşler: barikat, kapı ve gedik onarımı, işçi atama, barikat hasarı, YZ'nin barikat kararı |
| `WarSim.Militia.cs` | Halkı silahlandırma (baştan ayrılmış asker yerleri), direniş, `TeamAttackMul` |
| `WarTrial.Civilians.cs` | Sığınak seçimi, sivil ve barikat çizimi, iş modu girdisi, halk paneli |
| `DefenseRules.cs` | Savunan YZ'nin ve kapı açma/kapamanın bütün sayıları |
| `WarSim.Gates.cs` | Kapıyı bilerek açma / kapama |
| `WarSim.Boarding.cs` | Kuleye binme, şehrin içi (`TownSide`), saldıranın başta beklemesi (`AttackHold`) |
| `WarSim.AttackAi.cs` | Saldıran YZ: kuleye binen bölük, içeriden sur temizleme, sur yolunda ilerleme |
| `WarSim.DefenseAi.cs` | `DefensePlan` (senaryo) ve savunan YZ: sur, kapı safı, yedek, dışarı çıkış |
| `WarSim.SiegeDays.cs` | Uzun kuşatma: ayarlar, gün/gece, sabah toplama, erzak, yardım ordusu, onarım/diriltme yardımcıları |
| `WarSim.Night.cs` | Modüler gece işleri (`NightAction`) ve gece YZ'si |
| `WarTrial.SiegeDays.cs` | Kuşatma seçimi/ayar paneli, gün satırı, gece ekranı, sabah haberleri |
| `WarSim.Feint.cs` | Saldıran YZ'nin sahte saldırısı: olup olmayacağı, yeri, zamanı, bitişi |
| `WarSim.Vision.cs` | Görüş alanı / savaş sisi: kim neyi görüyor, son görülen yer |
| `WarTrial.Fog.cs` | Sisin ekranı: görülmeyeni çizmeme, görülmeyen zemini karartma, "?" sancakları, korular |
| `WarSim.DefenseTools.cs` | Savunan YZ'nin barikat kurması ve halkı silahlandırması |
| `WarTrial.Defense.cs` | Rothenburg'un savunma planı, kapı kanadı, O tuşu, taraf adı |
| `WarTrial.MapEditor.cs` / `WarTrial.MapDecor.cs` | Harita düzenleyici (F2) ve elle yapılan süsün kaydı (`.decor.json`) |
| `WarTrial.Debris.cs` | Taş çarpınca düşen parçalar (yalnızca görüntü) |
| `WarSim.Morale.cs` | Moral, kırılma, toparlanma, saldıranın çekilme kararı |
| `WarSim.Leadership.cs` | Sallanma, şokla kırılma, komutan (muhafız, haykırış, düşüşü), uyarılar (`Alerts`) |
| `WarSim.Tactics.cs` | Zamanlamalı hamleler: kaynar yağ, şimdi ateş, asker barikatı (+ YZ yağı) |
| `WarTrial.Tactics.cs` | Özel hamle (R), kapı seçimi / kartı / çubuğu (O), C, J; uyarı listesi, yağ görüntüsü |
| `WarTrial.FarView.cs` | Uzak görünüm (renk lekesi, sancak) ve evleri alçaltma |
| `SoldierMeshes.cs` | Kutulardan modeller: askerler, koç, kule, köprü, mancınık, taş, yıldız |

Haritayla ilgili: `Map/Raster/MapRasterizer.cs` (`RasterizeForts`, `OpenGatePassages`), `Map/Geo/OverpassQuery.cs`, `Map/Geo/BundledMaps.cs`, `Tools/fetch-bundled-maps.sh` (`ONLY=rothenburg` ile tek şehir).

Testler: `Assets/Tests/Editor/War/WarSimTests.cs` (27), `CivilianTests.cs` (12), `DefenseAiTests.cs` (12), `MoraleTests.cs` (5), `MarchTests.cs` (4) — **hepsi geçiyor** (savaş testleri 60/60). Filtre: `groupNames = { "^HordeSimulator\.Tests\.(WarSimTests|CivilianTests|DefenseAiTests|MoraleTests|MarchTests)" }` (`HordeSimulator.Tests.War` yalnızca WarSimTests'i çalıştırıyor).

Temel ölçüler:
- 1 hücre = 2,5 m; asker aralığı 0,42 hücre.
- Simülasyon tam harita hücrelerinde çalışıyor; çizim `-WindowMin` kadar kaydırılıyor.
- Rothenburg'da (8000+8000 asker, siviller) editörde bir adım ~10–15 ms sürüyor.

---

## 5. Çalışma yöntemi (Claude için)

- **Editörde komut çalıştırmak** (unity-mcp `Unity_RunCommand`):
  - Önce `AssetDatabase.Refresh(ForceSynchronousImport)`.
  - Play açıkken betik değiştirme; önce `EditorApplication.isPlaying = false`.
  - Yasak olanlar: `File.Delete`, Stopwatch, reflection.
  - Yeni dosya eklenince Refresh zaman aşımına uğrayabilir; derlemeyi ayrıca kontrol et.
- **Testler:**
  - `TestRunnerApi` ile, filtre `groupNames = { "WarSimTests" }`.
  - Sonuç scratchpad'deki bir dosyaya yazılıyor ve bash döngüsüyle bekleniyor. Savaş testleri ~5 dakika sürüyor.
  - Tüm paket ~15 dk sürüyor ve editörü donduruyor; Yavuz'u uyar.
- **Rothenburg'u Play'de yüklemek:**
  - `BundledMaps` + `OsmParser` + `MapRasterizer.Rasterize(..., e.Size, 2.5f, detailScale: 4)` → `MapSuitability` → `HordeBridge.LoadCity`.
  - Sonra **ayrı bir komutta** `WarTrial.Begin()` çağır; aynı karede çizilen görüntüde pencere kararması çıkar.
- **Görüntü almak:** `wt.Draw()` + `cam.Render()` ile bir RenderTexture'a.
  - Uzun simülasyonu aynı karede koşunca eski konumdan "hayalet" çizimler görülebilir.
  - Arayüz (OnGUI) görüntüye çıkmaz.
- **Hata ayıklama:** Ölçerek çalış. Önce sorunu bir test sahnesinde yeniden üret (ör. `WalledField`: z=50'de sur, x 48–51'de kapı), sonra düzelt. Bu sohbette her sorun böyle bulundu.
- **Lisans:** `Assets/Resources/Audio/` (Sonniss) git dışında kalacak. CC0 dokular serbest; künyeler `TEXTURE_CREDITS.txt` içinde.

---

## 6. Bilinen sınırlar ve açık konular

- **Büyük ordular** (`WarTrial.Armies.cs`): taraf başına 5000 asker (`ArmyMen`; 10000 ile denendi, editörde ağır), ~400 kişilik bölükler (`RegimentMen`), %30 mızraklı, %30 kalkanlı, %25 okçu, %15 atlı; saldıranın 1 koçbaşı, 2 kulesi, 2 mancınığı var. Bölük yeri bulunamazsa aralıklar daralıyor, yine olmazsa sıra sıra diziliş.
  - Performans (640×640, 20000 asker, editörde): adım ortalama ~22 ms (önceden ~148 ms). Burst işlerinde güvenlik denetimi kapalı (`DisableSafetyChecks`); hareket ve saldırıdaki yol haritaları adım sonunda tüm çekirdeklerde birlikte hesaplanıyor (`WarSim.Fields.cs`); saldırı hedefi 2 hücreden az kıpırdadıysa harita yenilenmiyor.
  - ~~1,5 sn'de bir YZ turunda ~170 ms takılma~~: 2026-12-06 ölçümünde en uzun tur 26 ms, takılma yok (`AiMsMax`).
  - Bölük başına iki tam harita tutuluyor: ~60 bölükte ~200 MB bellek.
  - Çizim (`WarTrial.DrawFast.cs`): askerler tek turda görünüme göre kovalara ayrılıyor (eskiden 16 tur); yalnızca kameranın yerde gördüğü alan (+8 hücre) çiziliyor; görünürde 4000'den çok asker varsa gölge düşürmüyorlar; cesetlerin konumu bir kez hesaplanıp saklanıyor.
  - Bir karede en çok 3 simülasyon adımı (`MaxStepsPerFrame`): yük ağırsa savaş yavaşlıyor, kare hızı çökmüyor.
  - İki taraf da YZ iken kararlar 0,75 sn arayla sırayla veriliyor (her taraf yine 1,5 sn'de bir), takılma ikiye bölünüyor. Bölük sıralaması anahtarlarla (karşılaştırmada tekrar tekrar konum okumadan).
- **Doluluk / atmosfer** (asker sayısı yerine şehrin kalabalık görünmesi; çoğu yalnızca görüntü):
  - Siviller: en çok 8000 (8 açık hücreye 1). Saldırıdan önce sokaklarda ağır ağır dolaşıyorlar, sığınaklara 45 sn'ye yayılarak gidiyorlar (tehlike görürlerse hemen). Sığınak, binasının hücre başına 3 kişi alıyor; dolunca kalanlar kapısında yığılıyor (görünür kalıyorlar). Ayarlar `CivilianRules` (`StartDelayMax`, `WanderMul`, `ShelterPerCell`).
  - Sur nöbeti (`WarSim.Watch.cs`, kurulumu `WarTrial.Ambience.cs`): her 4 sur yerinde bir gerçek mızraklı, savaşın başından surda. Sur halkası şehrin ortasından yöne göre 8 parçaya bölünüyor, her parça bir nöbet bölüğü (`Regiment.Watch`). Dövüşüyor, ölüyor, kayıplara sayılıyor; savunan YZ onları yerinden oynatmıyor; etiketleri gizli (seçilince görünüyor). Sayılar: `WatchEvery`, `WatchSectors`.
  - Bayraklar: her kulenin tepesinde ve her kapının üstünde tarafın renginde sancak.
  - Saldıranın ordugâhı: ordusunun 38 hücre gerisinde 6×9'luk düzende A biçimli çadırlar (gergi ipleri, kapı, sırt çizgisi tarafın renginde), sehpalı kazanlı ateşler, tekerlekli arabalar, fıçı yığınları, mızrak sehpaları; ortada konik çatılı, çizgili yuvarlak köşk ve sancaklar. Yalnızca surların dışındaki açık zeminde. Yalnızca görüntü (askerler içinden geçebilir).
- **Otomatik deneme ve görüntü** (`WarTrial.Dev.cs`, yalnızca editör): oynatma modunda `WarTrial.DevRun("rothenburg", aiBoth, speed, maximize)` hazır haritayı yükleyip kuşatmayı başlatıyor (iki taraf da YZ olabilir); `DevShot(yol, odak, uzaklık, eğim, yön)` panelsiz ekran görüntüsü alıyor; `DevDump()` bölüklerin durumunu yazıyor. unity-mcp ile kullanılıyor.
- **FPS ve editör:** düşük FPS'in büyük kısmı editörden: Game penceresi küçük ve Scene penceresi açıkken 14 FPS, Game penceresi büyütülünce (Play Maximized) aynı sahnede 49 FPS. Oynarken Game penceresini büyüt. 8000+8000 asker, nöbet ve 5000 sivil ile büyütülmüş Game penceresinde ×1'de ~25, ×4'te ~17 FPS.
- **Epik görünüm (2026-12-04 oturumu):**
  - Asker ve siviller çizimde 1,5 kat büyük (`FigureScale`, yalnızca görüntü); taraf başına 8000 asker, 500'er kişilik bölükler.
  - Saflar %20 açık (`UnitStats.Spacing`: kalkanlı/mızraklı 0,50, okçu 0,60, milis 0,65, atlı 0,95): aynı bölük ~%44 daha geniş alan kaplıyor, kalabalık daha dolu görünüyor. Savaş düzeni yer seçerken bölüğün bütün genişliğine bakıyor; ordugâh bölüklerin 18 hücre yakınına kurulmuyor.
  - Düzeltildi: kılıçla kapıya vurma her adımda tek tek üst sınıra kırpılıyordu (asker azaldıkça kapı neredeyse hiç kırılmıyordu); artık vuruşlar biriktiriliyor, sınır gerçekten saniyede 8.
  - Saldıran tek savaş düzeninde: kapının dışa baktığı eksende, 85–150 hücre ileride, bütün sıralar harita içinde ve açık tarlada (`ArrayPlace`). Saldırılacak kapı, önünde böyle açık arazi olan kapılardan seçiliyor (Rothenburg'da güney kapısı).
  - Ordugâh ordunun arkasına sığmazsa yanına kuruluyor.
  - İç kapılar açık: iki yanı da şehrin içinde olan kapılar (Rothenburg'un iç sur halkası) savaş başında açılıyor (`Structure.Inner`); savunanın cephesi ya da saldıranın hedefi sayılmıyor. Önceden savunanın kuzeydeki bölükleri güney kapısına hiç ulaşamıyor, okçular sura çıkamıyordu.
  - Bir kapı cephesine en çok 4 bölük (kule 2, gedik 3); fazlası geride hazırda.
  - Nöbet her 8 sur yerinde bir (~1250 kişi).
- **Sur dışı kır** (`WarTrial.Countryside.cs`): savaşta surların dışındaki modern binalar kaldırılıyor, yerleri açık arazi; surlara 18 hücre yakın küçük evler (60 hücreden küçük) kalıyor. Tarihi harita yapmanın ilk adımı. Saldıranın düzeni sıkı (bölükler kendi genişliğinde, 3 hücre arayla) ve sura sığdığı en yakın yerde (85 hücreden başlayarak).
- **Kır manzarası** (`WarTrial.Scenery.cs`, yalnızca görüntü): yumuşak gürültüye göre korular, tek tük ağaçlar, çalılar; 14 hücrelik bloklarda yamalı tarlalar (buğday ve saman yığınları, yeşil ekin, sürülmüş toprak) ve çitler. Yollardan, sudan, surların 7 hücre yakınından, bölüklerden, ordunun kapıya giden yolundan ve ordugâhtan uzak. Rothenburg'da ~430 bin köşelik tek bir mesh.
- Savaş denemesi açıkken ana oyunun sivilleri (`CivilianView`, turuncu yuvarlaklar) çizilmiyor.
- **Ölçek denemesi (uygulanmadı):** `CityMapService.MetersPerCell` 2,5 → 3,25 ile şehir ~%23 küçülüyor, ordu şehre göre belirgin büyük görünüyor (Rothenburg: 118 sur parçası, 3093 sivil). Bütün oyunu etkilediği için geri alındı; karar bekliyor. Sokaklar daralır, bölüklerin sokak davranışı yeniden denenmeli.
- **Bilinen:** Rothenburg'da birkaç savunan bölüğü (kuzeyde) hâlâ ana kapıya ulaşamıyor (başka bir kapalı geçit olabilir). Banliyö olan yanlarda bölükler binaların arasına sıkışabiliyor.
- **Savunan YZ elle denenmedi:** yalnızca başsız testler var (düz duvar + kapı). Rothenburg'da sur seçimi, çıkış ve görünüm (diş, çatı, parçalar) oyunda görülmedi.
- **Savunan YZ:** barikat kuruyor, halkı silahlandırıyor, baskına çıkıyor (2026-12-07); onarım yapmıyor. Tek kapıya odaklanıyor; aynı anda iki kapıdan saldırıda ikinciyi yalnızca yedek karşılıyor.
- **Parçalar** çatıya değil yere düşüyor (bina üstüne düşen parça binanın içinde kalıp görünmüyor).
- **Elle doğrulanmayanlar:** Asker kartı, komutan duyurusu, yıldız ve seçim işaretleri elle denenmedi (arayüz görüntüye çıkmıyor).
- **Sur yolu:** Surda yürüme sur hücreleri boyunca düz ilerliyor; çok kıvrımlı surlarda takılma olabilir.
- **Denge** kaba ayarda:
  - 60 surlu kalkanlı, 80 mızraklının 35'ini düşürüp ölüyor.
  - Mancınık düz sahada 7 taşta gedik açıyor.
  - Gedik açmayı Rothenburg'da görmedik; YZ mancınığı sur okçularına yönlendiriyor.
  - Bunlar M3'te elle ayarlanacak.
- **Varsayılan komutan** Rothenburg'da duvar dibindeki bir bölükte çıkıyor ve erken ölebiliyor.
- **Dar ara sokaklar:** 2–3 hücrelik sokaklarda karşıya bakan saf çok uzuyor; askerler yerlerine geç varıyor.
- **Ad havuzu** şimdilik yalnızca Almanca.
- **Siviller elle denenmedi:**
  - Rothenburg'da sığınak seçimi, sivil ve barikat çizimi, iş modu ve paneller oyunda görülmedi (yalnızca başsız testler var).
  - Ulaşılabilir sığınak kalmazsa siviller panikler (`CivState.Fleeing`): en yakın düşmandan uzaklaşan bir alana göre koşar (0.5 s'de bir yenilenir), yol açılırsa yeniden sığınağa yönelir. Harita dışına kaçış yok.
- **Hazır şehirler:** Diğer hazır şehirler (Kadıköy, Paris, Manhattan) 320 hücre ve sur verisi yok.

---

## 7. Yeni sohbette başlarken

> "Docs/SAVAS_DURUM.md dosyasını oku. Sıradaki iş: savunan YZ'yi Rothenburg'da elle denemek, sonra M3'ün yarı senaryolu saldıranı ya da moral. Önce tasarımı benimle tartış, sonra yap."
