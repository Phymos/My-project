# Tasarım: Siviller ve işgücü (M2-4)

Tarih: 28 Kasım 2026 · Durum: kurallar Yavuz'la konuşuldu; "Claude'un önerisi" yazanlar Claude'un kararı. Yavuz "sen devam et, modüler yaz" dedi.

## Neden
Savunanın şehri boş bir harita olmasın. İçeride halk var: kaçıyor, sokakları tıkıyor, barikat kuruyor, gedik onarıyor, son çarede silaha sarılıyor. Saldıran halkı katlederse direniş sertleşiyor. Yavuz'un sevdiği an: barikat kurup dayanmak.

## Kapsam
- **İçeride:** siviller ve sığınaklar, kaçış, katliam; barikat; gedik ve kapı onarımı; halk milisi; direniş göstergesi (şimdilik yalnızca katliamla yükselir); arayüz ve sonuç ekranında sivil kaybı.
- **Dışarıda:** cephane taşıma (Yavuz istemedi; oklar sonsuz kalıyor), teslim alma (moral sistemiyle gelecek), şehir modunda mahalle işgücü.

## Kurallar
### Siviller
- Savunan tarafın halkı. Sur içindeki sokaklara dağılmış başlar; Rothenburg'da ~1500 kişi (Claude'un önerisi).
- **Kimse yönetmez.** Savaş başlayınca 0–6 sn gecikmeyle sığınaklara yürür; düşman 12 hücreye girerse koşar.
- **Sığınaklar:** sur içindeki kiliseler (`BuildingKind.Religious`) ve en büyük birkaç yapı. Kapı = binaya bitişik yürünebilir hücre. Sığınaktaki sivil görünmez ama sayılır.
- **Sığınak düşerse:** kapısında en az 3 düşman var ve yakınında savunan yoksa sığınak düşer. İçindekiler dışarı çıkıp başka sığınağa kaçar.
- **Kalabalık:** sivil askerin yolundan çekilir ama sivil yoğun hücrede asker yavaşlar ("kalabalıklar sokakları tıkar").
- **Katliam:** saldıran asker, dibindeki silahsız sivili öldürür; siviller karşılık vermez. Silahsız ölüm "katliam" sayılır.

### İşgücü (oyuncu işi işaretler, siviller kendiliğinden yapar)
- **Barikat:**
  - Oyuncu sokağa kısa bir çizgi çizer: en çok 8 hücre (Claude'un önerisi).
  - 6 sivil ~25 sn'de kurar.
  - Yürümeyi engeller (kendi askerini de), okları engellemez.
  - Canı 150, kapıdan az. Kılıçla çabuk kırılır: saniyede en çok 25 hasar, yani birkaç asker ~6 sn'de kırar.
  - Bina içine, sura, kapıya kurulamaz.
  - **Aynı anda kurulan barikat sayısı ≤ sivil sayısı / 6.**
- **Onarım:** oyuncu kendi hasarlı ya da kırık kapısına veya gediğe tıklar.
  - Kapı canını geri alır. Kırık kapı %35 cana ulaşınca yeniden kapanır.
  - Gedik molozdan yarım canlı bir sur hücresine döner.
- **Tehlike:** işin 10 hücre yakınında düşman varsa işçiler sığınağa kaçar; iş durur, sonra devam eder.
- **İşçiler** en yakın sığınaklardan çıkar, iş bitince geri döner.

### Halk milisi
- Oyuncu sığınağa tıklar ve "Halkı silahlandır" der. Sığınaktaki sağlam erkeklerin yarısı (halkın ~%30'u sağlam erkek) milis bölüğü olur.
- Can ve vuruş askerin yarısı, kalkan yok, gevşek saf. Balta, tırpan, sopa; sivil kıyafet.
- Milis artık çalışmaz. Ölürse sonuç ekranında sivil kaybına girer ama katliam sayılmaz.

### Saldıran YZ ve barikat
- Barikatın etrafından dolaşan yol, barikatsız yolun 1,5 katından (+10 hücre) kısaysa dolaşır.
- Değilse yolunu kesen barikata yürür ve kırar.

### Direniş
- Direniş = 1 − e^(−katliam/250). Savunanın vuruşu ×(1 + 0,15 · direniş).
- Teslim alma ve göstergeyi düşüren şeyler (kayıplar, kapılar, surlar, komutan) moral sistemiyle gelecek. Mantığı Yavuz'un notlarında: katliam yükseltir, gösterge eşiğin altına inince "Teslim teklif et".

## Yaklaşımlar
1. **Siviller asker dizilerinde, yeni bir asker türü olarak.** Çarpışma ve ölüm hazır gelir. Ama her yerde (bölük alanları, YZ hedefleri, güç sayımı, kazanma koşulu) "sivil değilse" kontrolü gerekir ve asker kodu bozulur.
2. **Ayrı, hafif bir kalabalık simülasyonu (seçilen).** Siviller kendi dizilerinde, kendi Burst işinde ve kendi yol alanlarında (sığınaklara bir alan, iş başına bir alan) yürür. Askerlerle iki ince bağlantısı var: sivil yoğunluğu ızgarası askeri yavaşlatır, asker ızgarası sivili öldürür ve iter. Asker koduna dokunuş az, değiştirmesi kolay.
3. **ECS'teki zombi modu sivil sistemini taşımak.** Savaş ECS'te değil; uymuyor.

Milis ise gerçek bir bölük olmalı: asker dizilerinde baştan ayrılmış boş yerler (sağlam erkek sayısı kadar) silahlandırınca canlanıyor.

## Kod düzeni (modüler)
- `War/CivilianRules.cs`: bütün sayılar tek yerde.
- `War/WarSim.Civilians.cs`: siviller, sığınaklar, kaçış, katliam, sığınağın düşmesi.
- `War/WarSim.Works.cs`: işler (barikat, kapı ve gedik onarımı), işçi atama, barikat hasarı, YZ'nin barikat kararı.
- `War/WarSim.Militia.cs`: silahlandırma, direniş, takım vuruş çarpanı (`TeamAttackMul`; moral sistemi de bunu kullanabilir).
- `War/WarTrial.Civilians.cs`: yerleşim (sığınak seçimi), çizim, girdi (N: iş modu), arayüz.
- Asker koduna dokunuşlar:
  - `MoveJob`: sivil yoğunluğuyla yavaşlama.
  - `CombatJob`: takım çarpanı.
  - Kapı komşuluğu barikatları da kapsıyor; barikatlar kapı gibi kesiliyor.
  - YZ döngüsünde tek bir kanca.

## Kurucuya kalanlar
- Görünüm ayrıntıları: sivil ve milis modelleri, barikat ve iskele görüntüsü.
- Sayıların ince ayarı M3'te elle yapılacak.
