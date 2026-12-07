# Harita düzenleyici (plan)

Tarih: 8 Aralık 2026. Yavuz ile konuşuldu. Sıra: uzun kuşatma modundan sonra, ikinci surlu şehir yapılacağı zaman.

## Neden
- OSM yalnızca bugün ayakta olanı verir: Rothenburg'un surları hâlâ durduğu için haritada var; Carcassonne'un dış hatları, Konstantinopolis'in kara surları, yıkılmış kapılar, hendekler yok ya da eksik. Tarihi şehir yapmak için surları çizebilmek şart.
- İleride oyunculara açılır (Steam Workshop): az harita açığını topluluk kapatır. Savaş YZ'si haritaya özel değil (kapı/sur yapı listesinden, yol yol bulmadan), çizilen her şehirde çalışır.

## Asıl karar: önce veri, sonra araç
Düzenleyici, insanın da Claude'un da okuyup yazabildiği **bir metin dosyasının** üstünde çalışır. Claude ekranla değil bu dosyayla çalışır; Yavuz aynı dosyayı oyunda fareyle düzeltir.

- Taban: OSM şehri (bugünkü `Maps/<şehir>.json`), değişmez.
- Üstüne **tarihi katman** dosyası, ör. `Maps/<şehir>.medieval.json`:
  - surlar: kırık çizgiler (nokta listesi, metre ya da hücre), kalınlık, yükseklik;
  - kapılar: sur üstünde nokta + genişlik, iç kapı / barbakan işareti;
  - kuleler: nokta + boy;
  - hendek / su: kırık çizgi + genişlik;
  - kaldırılacak modern yapılar (alan ya da id listesi), çağına uygun açık arazi;
  - başlangıç bölgeleri: savunan / saldıran (çokgen);
  - isteğe bağlı: ağaçlık, tarla (bugünkü `.decor.json` ile birleşir).
- Rasterleştirici (`MapRasterizer`) tabanı okur, üstüne bu katmanı uygular: bugünkü `Fort` ızgarası buradan da dolar.

## İş bölümü
1. **Claude kabasını yazar:** tarihi plan ve kaynaklardan surları, kapıları, kuleleri koordinatla dosyaya döker; oyunda yükleyip yukarıdan ekran görüntüsü alır, denetimden geçirir.
2. **Yavuz düzeltir:** F2 düzenleyicide noktaları sürükler, kapı ekler/siler, kaydeder (aynı dosya).
3. **Denetim** (komut ve düzenleyicide uyarı): saldıran her başlangıç yerinden en az bir kapıya ulaşabiliyor mu, sur kapalı bir halka mı (ya da su/kayalıkla kapanıyor mu), iki tarafın başlangıç yeri var mı, kapılar sura oturuyor mu.

## Adımlar
1. Dosya biçimi + rasterleştiriciye uygulanması + denetim + Claude'un kullanacağı geliştirme komutu (yükle, denetle, ekran görüntüsü). Rothenburg'un bugünkü surları bu biçime aktarılarak sınanır.
2. F2'ye sur/kapı/kule/hendek/başlangıç bölgesi araçları: çiz, nokta sürükle, sil, kaydet.
3. Oyunculara açma: cila, harita denetimi arayüzü, Steam Workshop.
