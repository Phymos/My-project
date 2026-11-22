# Yeni yön — Orta Çağ kuşatma savaşı (tasarım)

Tarih: 22 Kasım 2026. Yavuz ile konuşulup onaylandı.

## Neden yön değiştirdik
- Zombi sürüsü oyunu ZAR'a fazla benzedi: gerçek şehir, sürü, güvenli bölge. Taraf değiştirmek de onu kopyalamak demekti.
- Sürü rastgele ilerliyordu, oyuncunun kontrolü azdı. Yavuz'un sevdiği şey barikat kurup dayanmak ve izlenebilir sandbox'lar.
- Yangın denemesi (tarihin büyük yangınları) yapıldı ve oynandı. Tek araçla (barut) "pek bir şey olmuyor" dendi ve rafa kalktı.
- Yeni çekirdek: **kontrollü strateji**. Askerleri sıraya dizmek, aynı anda ilerletmek veya hücum ettirmek, savunma çizgisi kurmak, toplu geri çekilmek. War of Dots'un sade kontrolünden ilham alınıyor, ama daha detaylı olacak.

## Tek cümle
Gerçek şehir haritalarında Orta Çağ kuşatmaları: binlerce askeri bölükler halinde yönetiyorsun; surlar, kapılar ve sokak barikatları için savaşıyorsun; kalabalıklar itişerek gedikten akıyor.

## Bizi ayıran şey
- **Dizilişin fiziği:** Kalkan duvarı kalabalığı gerçekten tutar. Arkadan itilen safın önü ezilir. Dar sokakta hücum tıkanır. Düzensiz geri çekilme bozguna döner.
- **Gerçek şehirler:** OSM haritaları ve eski harita / mürekkep görünümü.
- **Kalabalık simülasyonu:** Mevcut akış alanı, ittirme ve yığılma altyapısı kullanılıyor.

## Modlar
1. **Tarihi seviyeler (vitrin, kampanya):**
   - Elle ayarlanmış senaryolar. Kim saldırıyor, kim savunuyor, çağın askeri ve araçları, güç dengesi tarihe göre belli. Örnek: Konstantinopolis'te savunan azdı, ama sur güçlüydü.
   - Ordu baştan belli. Takviyeler tarihteki gibi belli anlarda gelir. Birlik üretimi yok.
   - Aday seviyeler: Carcassonne 1209, Konstantinopolis 1453. Rothenburg'un ünlü kuşatması 1631'dir (tüfek ve pike), Orta Çağ değil.
2. **Şehir seçimi (sandbox):**
   - Elimizdeki şehir seçme ekranı.
   - Varsayılan **simetrik**: iki takımın da bir üssü var (güvenli bölge mantığı), mahalleleri ele geçirerek ilerliyorlar, üssü ilk alan kazanır.
   - Seçenek olarak **asimetrik**: rastgele biri saldırır, biri savunur.
   - Elde tutulan mahalleler belli aralıklarla takviye bölük verir; türünü oyuncu seçer. Kaynak toplama veya bina kurma ekonomisi yok.

## Kurallar ve kararlar
- **Çağ:** Orta Çağ.
- **Zaman:** Gerçek zamanlı. Tek kişilikte duraklatılabilir; duraklatınca emir verilebilir.
- **Online:** Önce yapay zekâya karşı tek kişilik. Simülasyon komut güdümlü kalır (GameCommand mantığı), böylece ileride tekrar izleme ve lockstep online mümkün olur. Online ancak oyun tutarsa düşünülür.
- **Birlikler:**
  - Kalkanlı piyade, mızraklı, okçu, süvari.
  - Araçlar: koçbaşı, kuşatma kulesi, mancınık.
- **Kontrol birimi:**
  - Tek tek asker değil, **bölük** (100–300 kişi).
  - Bir savaşta toplam 2.000–6.000 asker.
- **Kuleler ve tahkimat:**
  - Kendi başına ateş eden kule **yok**. Sur, kule ve kapı garnizonludur: içine okçu bölüğü konunca menzili ve koruması artar. Kuleyi tutmak veya almak başlı başına bir hedeftir.
  - Barikat ve palisatı askerler zamanla kurar.
- **Siviller:**
  - Çatışmadan kaçarlar, en yakın güvenli yere (kilise, büyük taş yapı) ya da harita dışına giderler. Kimse yönetmez. Kalabalıkları sokakları tıkar.
  - Kazanma koşulu **değiller**, sadece puan cezası da **değiller**. Etkileri oyunun içinde:
    - **Savunan için iş gücü ve yedek:** Gedik onarır, barikatı hızlı kurar, surlara malzeme taşır. Gerekirse zayıf halk milisi olur.
    - **Saldıran için:** Katliam savunanın direnişini sertleştirir. Sivilleri kaçmaya bırakmak ileride teslim alma şansı verir (moral sistemiyle).
    - **Şehir modunda:** Ele geçirilen mahallenin halkı iş gücü sağlar.
  - Sonuç ekranında sivil kaybı istatistiği kalır.
- **Moral ve ikmal:** Sonraya kaldı. Oyun oturunca ele alınacak.
- **Görünüm:** Eski harita ve mürekkep stili devam ediyor.
- **Zombi modu:** Rafa kalktı ama silinmedi; ayrı bir mod olarak dosyalarda kalıyor. Yeni kod ayrı klasörde (`Assets/Scripts/War/`).

## Yol haritası
1. **M1 — Bölük ve diziliş.** Asıl soru: oyun eğlenceli mi?
   - İki takım, bölükler kalabalık olarak.
   - Seç, sağ tıkla taşı, sağ sürükle ile cephe çizgisi çiz (sıra sıra diz). Hücum, dur, geri çekil.
   - Yakın dövüşte itişme: kalkan duvarı tutuyor mu, arka saflar itiyor mu?
   - Okçular menzilden atar. Süvari hızlıdır ve çarpınca iter.
   - Duraklatma.
   - Test için iki tarafı da oyuncu yönetebilir. Rakip için basit bir "hücum et" yapay zekâsı yeterli.
   - Prototip, yangın denemesi gibi şehrin hazırlık ekranından açılan kendi başına bir mod (WarTrial). Burst işleriyle simüle edilir, ECS oyununa dokunmaz. Eğlenceli çıkarsa ECS'e taşınır.
2. **M2 — Kuşatma:** Sur, kapı, kule garnizonu. Koçbaşı, kuşatma kulesi, mancınık. Basit saldıran yapay zekâ. Siviller ve iş gücü.
3. **M3 — İlk senaryo:** Rothenburg surlarında kurgusal bir Orta Çağ savunması, baştan sona oynanabilir, sonuç ekranıyla.
4. **Sonra:** Tarihi seviyeler, şehir modu (takviye), moral ve ikmal.

## Riskler
- **Karşılaştırma:** Total War ve Ultimate Epic Battle Simulator ile kıyaslanacak. Farkımız gerçek şehir, diziliş fiziği ve eski harita görünümü; bunları net tutmalıyız.
- **Yapay zekâ:** Saldıran yapay zekâyı yapmak, şehir savunan yapay zekâdan zor olabilir.
- **Performans:** Bölük başına bir akış alanı. 10–20 bölük rahat, 100 bölük ayrıca düşünülmeli.
