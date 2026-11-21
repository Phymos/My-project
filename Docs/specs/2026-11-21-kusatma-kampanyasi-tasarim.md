# İş 4 — Kuşatma kampanyası (tasarım)

Tarih: 21 Kasım 2026. Yavuz ile konuşulup onaylandı.

## Amaç
Bir şehir tek turda düşmez. Kuşatma en fazla **6 tur** sürer, şehirdeki hasar turdan tura kalır, iki taraf da turlar arasında güçlenir. Sürü 4. turun sonuna kadar şehri düşüremezse **ordu** gelir.

## Kurallar
- **Tur nasıl biter:** Süre sınırı yok. Tur, sürü tükenince ya da oyuncu **Geri çekil** dediğinde biter. Bütün vatandaşlar giderse (yakalanan + kaçan) şehir düşer ve kuşatma kazanılır.
- **Kaybetmek:** 6. tur biter ve hâlâ vatandaş varsa şehir kurtulur, kuşatma kaybedilir.
- **Şehirler arası kalıcılık yok:** Her kuşatma sıfırdan başlar. Biyokütle ve yükseltmeler yalnızca o kuşatma içinde geçerlidir.
- **Ödül:** Kazanınca alınan bonus, kuşatma kaç turda bittiyse ona göre azalır (erken bitirmek daha değerli).

## Turdan tura kalanlar
- **Şehir:**
  - Ölen vatandaşlar ölü kalır, kaçanlar geri gelmez.
  - Yıkılan sığınaklar ve okçu binaları enkaz olarak kalır.
  - Ayakta kalan yapılar eksik canlarının yarısı kadar onarılır.
  - Yıkılan barikatlar yarı canla yeniden kurulur: savunma sokak ağızlarını yine kapatır.
  - Dışarıdaki vatandaşlar aradaki sessizlikte ayakta kalan sığınaklara girer.
- **Sürü:**
  - Hayatta kalan birimler sonraki tura taşınır ve yeni gelenlere eklenir.
  - Oyuncu her tur doğma yerini yeniden seçer.
  - Toplanan biyokütleyle yükseltme alınır.
- **Harita:** Kuşatma boyunca harita penceresi sabittir (600 m). Kalıcı hasar ızgara koordinatlarına bağlı olduğu için pencere turdan tura büyümez.

## Yapay zekâ (4b)
1. Her sokak ağzı (barikat) en az bir okçu binası tarafından görülür.
2. Darboğazlar (köprü, dar geçit, birçok yolun geçtiği dar sokak) tutulur.
3. Kalan bütçe dengeli dağıtılır. Sürünün önceki turda geldiği yön okçu yerleşimini **etkilemez**; oyuncu taraf değiştirerek sistemi kandıramamalı.
4. Okçu binaları mahallenin içinde olmak zorunda değildir. Sığınaklar vatandaşlar için zorunludur.
5. Turlar arasında yapay zekâ ek bütçe alır: onarır, yeni okçu binası açar. 5. turda ikinci bir mahalleyi tahkim edebilir.

## Savunmacı yetenekleri (4c, 4d)
- **Bombardımanlar (4c):** Alev bombardımanı, bomba, topçu. Önce yere bir uyarı halkası düşer, sonra hasar gelir. Hepsi tur başına sınırlı haktır.
- **Hareketli birlikler modülü (4d):** Yürüyen ve ateş eden savunucular. Aynı temel üzerinde sırayla:
  - destek ordusu (4. turun sonunda),
  - paraşütçüler (~100 asker),
  - polis (silahlandırılan vatandaşlar),
  - tekne (yalnızca suda gider, ateş eder),
  - helikopter (binaların üstünden uçar, birkaç tane).
- **Kullanım zamanı:** Yapay zekâ yetenekleri bir insanın kullanacağı anlarda kullanır: bombayı en kalabalık gruba, paraşütçüleri düşmek üzere olan sığınağa, polisi vatandaşlar yakalanırken.

## Oyuncu yetenekleri (4e, bir kısmı İş 5'e bağlı)
Tünel (küçük bir grup barikatın arkasından çıkar), dev (barikat kıran birim), karartma (okçular bir süre göremez), korku dalgası (vatandaşlar bir süre donar).

## İş sırası
1. **4a:** tur döngüsü, kalıcılık, geri çekil, kazanma/kaybetme ve ödül.
2. **4b:** yapay zekâ yerleşimi.
3. **4c:** bombardımanlar. ✅ (21 Kasım)
4. **4d:** hareketli birlikler. ✅ (21 Kasım)
5. **4e:** oyuncu yetenekleri ve denge (hedef: hiçbir şehir tek turda düşmez). ✅ (21 Kasım; Dev, İş 5 ile gelecek)
