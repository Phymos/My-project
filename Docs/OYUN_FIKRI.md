# Oyun Fikri

> Bu belge oyunun ne olduğunu anlatır. Yeni bir özelliğe başlamadan önce buna bak: özellik bu fikre hizmet etmiyorsa ya yapılmaz ya da sona kalır.
> Teknik durum ve yapılanlar için: `SAVAS_DURUM.md`.
> Son güncelleme: 2026-12-05 (Yavuz ile tasarım konuşması).

---

## 1. Tek cümle

**Tarihi bir şehri, dalga dalga gelen binlerce kişilik kuşatmaya karşı savun. Askerlerin seviye atlar, kayıpların geri gelmez.**

Kimlik: **sürü oyunu değil, kuşatma oyunu.** Kule kurma yok; sur, kapı, gedik, kuşatma makineleri ve ordular var.

---

## 2. Anlaştıklarımız

| Konu | Karar |
|---|---|
| Tür | **RTT** (gerçek zamanlı taktik): savaşta üretim ve ekonomi yok, elindeki orduyu yönetirsin. Hoi4 / Age of Empires'tan sade, War of Dots'tan derin. |
| Ana mod | Tek kişilik kampanya. Oyuncu çoğunlukla **savunur**, saldıranı YZ oynar. |
| Savaş | Bir saldırı 10–20 dakikalık tek bir gerçek zamanlı savaş. |
| Savaşlar arası | Surları onar, bölük topla, hayatta kalan bölükler seviye atlar (ör. 3. seviye kılıçlılar; sayıları ve güçleri seviyeye göre). Ölen geri gelmez. |
| Askerler | Binlerce asker **oyunun mekaniği**, sadece görüntü değil: yoğunluk, yandan vurma, dar sokakta sıkışma sonucu değiştirmeli. |
| Moral | Olacak: kayıp, yandan vurulma, komutanın ölümü bölüğü sarsar; kırılan bölük kaçar ve yanındakileri de sarsar. |
| Düşman | Zombi sürüsü değil, **düşünen bir ordu**: yoklar, zayıf kapıyı seçer, gedik açar, kayıp çoksa çekilir. Komutanlara kişilik verilebilir (sabırlı mancınıkçı, gözü kara hücumcu...). Gerçekçi hissettirmesi şart. |
| Haritalar | Tarihi şehirler **elle yapılır** (OSM tarihi haritayı veremez). Savaş surlar ve çevresinde geçer, şehrin tamamına yayılmaz: kalabalık ekranı doldurmalı. |
| Çok oyunculu | Sonra gelecek. **Kod şimdiden online'a hazır yazılır** (bkz. 5. bölüm). Sıra: önce arkadaşla (biri saldırır biri savunur, ya da birlikte YZ'ye karşı), en son eşleşme. |
| Ek mod | Gerçek modern şehirlerde (OSM) serbest savaş: sonra. |
| Görüntü | Basit grafik ama **kendine ait bir sanat yönü**. Aday: "canlanan eski harita" (gravür şehir planları: parşömen, mürekkep kontür, tarama gölge, suluboya; askerler boyalı minyatür gibi). Önce bir deneme yapılıp görülecek. |

### Rakiplerden farkımız

| Diplomacy is Not an Option / benzeri sürü oyunları | Biz |
|---|---|
| RTS: ekonomi, inşa, üretim | RTT: ordu yönetimi, inşa yok |
| Düşman sürü gibi akar | Düşman plan yapan bir ordu |
| Hayali haritalar | Gerçek tarihi şehirler ve surlar |
| Kule ve bina savunması | Kuşatma: sur, kapı, gedik, mancınık, kule, merdiven |
| Tek kişilik | Sonra online (asimetrik: saldıran ve savunan) |

---

## 3. Açık sorular

- **Savaşlar arası yapı — karar (2026-12-08):** önce **tek haritada uzun kuşatma modu**: bir şehir seçilir, kuşatma birkaç gün sürer (gündüz gerçek zamanlı saldırı, gece kısa karar ekranı; hasar ve kayıplar günden güne kalır, düşman da gece hazırlanır). Bir maç = bir kuşatma, bu yüzden online'a da uyar (biri saldırır biri savunur). Çok şehirli kampanya sonra; tek kişilik kampanyanın biçimi (bölüm listesi, düğüm haritası, gezme) oyun oturunca düşünülecek. Konuşulan adaylar: düğüm haritası (bölgede 4–6 şehir, her tur birini kendin savunursun) ve ayrı tarihi bölümler.
- Uzun kuşatmanın süresi açık: kaç gün, gün kaç dakika (endişe: tek haritada 1,5 saat sıkar; öneri 3 gün ≈ 40 dk, ya da oyuncu seçsin). Nasıl kazanılır: yardım ordusu gelene kadar dayanmak / düşmanın kuşatmayı kaldırması / şehrin düşmesi ya da teslimi.
- Tek kişilikte saldıran taraf da oynanacak mı (bugünkü denemede var)?
- Kontroller: temel emirleri 3–4'e indirmek (yürü, saldır, tut, + bir özel). Şu an çok fazla özel emir var (kuleye bin, merdiven, O ile kapı, iş modu, sığınak...). Hangileri otomatiğe/YZ'ye gider?
- Yiyecek, halkın morali, salgın gibi kuşatma olayları olacak mı?

---

## 4. Yol haritası (sıra)

Kural: **önce tek bir savaş keyifli olmalı.** Tek savaş keyifli değilse kampanya kurtarmaz.

1. ✅ Kararları yazıya dök (bu belge), online kurallarını koy, simülasyonu tara.
2. ✅ **Ölçek:** kamera cepheye açılıyor (55–90, en çok 170), mavi daha koyu, miğfer tepeliği; yürüyüş düzeltildi; uzak görünüm (renk lekesi + sancak); uzaklaştıkça evler alçalıyor.
3. ✅ **Moral ve kırılma** (ilk sürüm): kayıp, arkadan vurulma, sayıca ezilme, kaçan dost sarsıyor; kırılan kaçar ve toparlanır; saldıran ordu çok kayıpta çekilir. Kalan: seviyeler (komutan ölümü ve toplanma noktası yapıldı).
4. **Oyuncuya izlemekten fazlası** (2026-12-06 kararı): yavaş ama dramatik kırılma (sallanma işareti + olay tetikler), sahada oyuncunun yönettiği bir **komutan** (yanındakini tutar, sallananı toparlar, ölürse ordu sarsılır), az sayıda **zamanlamalı hamle** (kızgın yağ, "şimdi ateş", çıkış, barikat). Surlar başta boş; oyuncu merdivenlerden kendisi çıkarır ✅. İlk sürüm ✅ (2026-12-06): sallanma + şokla kırılma, muhafızlı komutan ve haykırışı, yağ / ateş / çıkış / asker barikatı, uyarı listesi. Denge ✅ (2026-12-06): kuşatmada saldıran 9000, şehir 3200 asker + milis (tarihteki gibi ~3'e 1), surlar daha dayanıklı, şehir askerinin %85'ini yitirip düşman içerideyse teslim oluyor. Cila ✅: büyük uyarılar, çakışmayan bayraklar, F1 yardım penceresi, yağ görüntüsü. Toplanma noktası (T) ✅ ve evre evre kuşatan saldıran (dövme → kuleler → koçbaşı → genel hücum, her evre duyuruluyor) ✅ (2026-12-06). Dövme evresi doldu ✅: mancınıklar sura atıyor, muhafızlı mancınıklara çıkış baskını (yanan enkaz), okçu atışmaları, görünür sur hasarı. Sırada: denge (birkaç YZ-YZ savaşının ortalaması), ses, kısayol grupları.
5. **Kontrolleri sadeleştir.** İlk adım ✅ (2026-12-06, Yavuz'un önerisi): bütün özel hamleler tek tuşta, R; ne yapacağı seçili bölüğe göre (okçu ateş, muhafız haykırış, piyade sokakta barikat, seçili kapı yağ). Alt çubukta adını ve bekleme süresini gösteren düğmesi var. Kapılar tıklanıp seçiliyor; O aç/kapa (10 sn, üstünde çubuk); ayrı çıkış komutu kalktı (kapıyı aç, gönder, kapat). 1–9 ileride kontrol grupları için boş.
6. **Görsel deney** (eski harita / gravür görünümü, şimdikiyle yan yana). 2'den sonra herhangi bir anda.
7. **Uzun kuşatma modu** (tek harita, kuşatma günleri; ilk sürümü yapıldı 2026-12-08, bkz. SAVAS_DURUM), sonra **kampanya** (seviyeler, kalıcı kayıplar, şehirler arası).
8. **Harita düzenleyici** (`Docs/specs/2026-12-08-harita-duzenleyici-plan.md`): önce veri dosyası (tarihi katman: sur, kapı, kule, hendek, başlangıç bölgeleri), Claude kabasını yazar, Yavuz F2'de düzeltir; ikinci surlu şehirle birlikte. Oyunculara açmak (Workshop) sona doğru.

---

## 5. Online'a hazır kodlama kuralları

Binlerce askerli online oyunlar **lockstep** ile çalışır: ağdan sadece emirler gider, her bilgisayar simülasyonu kendisi çalıştırır, sonuç birebir aynı olmalı. Bunun için `WarSim` şu kurallara uyar:

1. **Sabit adım.** Simülasyon her zaman aynı süreyle ilerler (ör. 1/30 sn). Kare hızı ne olursa olsun aynı adımlar. Görüntü iki adım arasını yumuşatır (interpolasyon).
2. **Tohumlu rastgelelik.** Sadece `Unity.Mathematics.Random`, tohumu savaşın tohumundan. `UnityEngine.Random`, `System.Random`, saat, `Time.time` simülasyona giremez.
3. **Durum sadece emirlerle değişir.** Oyuncunun (ve sonra ağın) simülasyona etkisi tek kapıdan geçer: hangi adımda, kimin, hangi emri. Arayüz simülasyonun içini doğrudan değiştirmez.
4. **Sıra belirli olmalı.** `Dictionary`/`HashSet` üzerinde gezilerek karar verilmez (sırası garanti değil); listeler indekse göre gezilir; sıralamada eşitlik bir anahtarla (ör. indeks) çözülür.
5. **Paralel işler sadece kendi satırına yazar.** Bir iş `i` için sadece `i`'nin yerine yazar; toplama, kuyruk, atomik sayaç gibi sırası belirsiz yazmalar yok.
6. **Simülasyon görüntüden ayrı.** `WarSim` Unity sahnesine, kameraya, `MonoBehaviour`'a dokunmaz (zaten böyle).
7. **Ondalıklı sayı riski** (en büyük iş, sonraya): Burst'te `float` farklı işlemcilerde birebir aynı sonucu garanti etmiyor. Online gerçekten başlayınca ya sabit noktalı sayıya geçilecek ya da sunucu tabanlı yapı seçilecek. Şimdiden: yeni kodda `sin/cos/atan2/exp/pow` kullanımını az tut (karekök güvenli).

### Tarama sonucu (2026-12-05)

| Konu | Durum |
|---|---|
| Rastgelelik | ✅ Simülasyonun içi tohumlu `Unity.Mathematics.Random` kullanıyor. |
| Paralel işler | ✅ `MoveJob`, `CivMoveJob` sadece kendi indekslerine yazıyor; alan işleri ayrı diziler. |
| Simülasyon/görüntü ayrımı | ✅ `WarSim` saf C#. |
| **Adım süresi** | ❌ `WarTrial.Update` simülasyonu kare süresiyle ilerletiyor (`Time.deltaTime`, 1/30'a kadar parçalar). Sabit adım + biriktirici + çizimde interpolasyon gerekiyor. Interpolasyon olmadan 60 fps'te hareket kesik görünür; ikisi birlikte yapılmalı. |
| **Emirler** | ❌ Arayüz `WarSim`'in metodlarını doğrudan çağırıyor (~30 yer). Online için bir emir kuyruğu (`Command` yapısı: adım, takım, tür, hedef) gerekecek. Yeni emirleri bu düşünceyle yaz. |
| Savunma tarzı | ⚠️ `WarTrial.Defense.cs` `DefenseStyle`'ı `UnityEngine.Random` ile seçiyor; savaş tohumundan seçilmeli (kolay). |
| Dictionary/HashSet | ⚠️ Savunma YZ'sinde çok var; şu an gezilerek karar verilen yer görmedim ama yeni kodda dikkat. |
| Sıralama | ⚠️ `List.Sort` kararlı değil; eşit anahtarlarda sıra aynı girdi için aynı çıkar ama eşitliği indeksle çözmek daha güvenli. |
| Trigonometri | ⚠️ Simülasyonda ~9 yer (`math.sin/cos/atan2` vb.). Sabit noktaya geçişte bakılacak. |
