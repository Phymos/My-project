# Uzun kuşatma modu (tasarım, taslak)

Tarih: 8 Aralık 2026. Yavuz ile konuşuluyor; kararlar işaretli, açıklar en altta.

## Ne
Tek bir şehir haritasında birkaç gün süren kuşatma. Gündüz bugünkü gerçek zamanlı savaş; gece kısa bir karar ekranı. Hasar, kayıplar ve erzak günden güne kalır. Bir maç bir kuşatmadır: online'a uyar (biri saldırır biri savunur). Çok şehirli kampanya sonra.

## Kararlar
- **Gece ekranı hafif ve modüler (karar).** Taraf başına sınırlı iş gücü (ör. gecede 3 ekip). Her gece işi ayrı bir parça (`NightAction` gibi): bedeli, şartı, sabaha etkisi kendi içinde. Yeni bir iş eklemek mevcutları değiştirmeden mümkün olmalı.
- **İki taraf gizli ve aynı anda seçer**, sabah sonuçları birlikte uygulanır (online'a uygun: emirler gider, sonuç her makinede aynı hesaplanır; rastgelelik savaşın tohumundan).
- **Erzak var (karar).** İki tarafın da saati: savunanın erzakı (tam / yarım pay: moral karşılığı), saldıranın erzakı (yağma ile uzar). Erzak biten taraf teslime / kuşatmayı kaldırmaya zorlanır.
- **Gece baskını olasılıkla çözülür (karar):** yola çıkmadan başarı ve kayıp olasılığı gösterilir. Oynanabilir gece savaşı ileride.
- **Yardım ordusu:** savunan bir gün aralığı bilir, saldıran yalnızca söylenti. Haberci varırsa bir gün erken. Geldiği gün savaşın ortasında harita kenarından gerçek ordu olarak çıkar.

## Gece işleri (ilk liste)
Savunan: gedik/kapı onarımı (ekip + kereste; tahta perde taştan zayıf), iç hat/barikat, gece baskını (bölük riskte), haberci, halkı silahlandırma (ekip sayısı kalıcı düşer), erzak payı.
Saldıran: kuşatma makinesi yapımı (mancınık / koçbaşı bir gece, kule iki gece), lağım (2–3 gece; savunan sesi duyar, alan her gece daralır; karşı lağım/baskın durdurur), devriye/çember (haberci ve baskın yakalanır), erzak toplama, yarının gizli planı (kapı, sahte saldırı), teslim teklifi.

## Günler nasıl farklılaşır
Senaryo yazmadan: gece yapılanlar ertesi gün sahaya çıkar (tırmanma), onarılmayan hasar birikir, erzak / moral / yardım saatleri daralır, saldıranın planı gizli değişir.

## Bitiş
Saldıran: şehir düşer ya da teslim olur. Savunan: yardım gelene kadar dayanır ya da saldıran kuşatmayı kaldırır (erzak, kayıp).

## Açık
- Gün sayısı ve gündüz süresi (endişe: tek haritada çok uzun sürmesin).
- "Yardım yok" seçeneği (yalnızca saldıranı tüketerek kazanma).
- Ayarlar: hazır seçenekler + özel ayar paneli (aşağıdaki konuşmaya göre).
