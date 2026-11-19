# Horde Simulator: Geliştirme Notları (Claude, 19 Kasım 2026)

Bu belge, Yavuz yokken yapılan geliştirmeyi özetliyor: ne eklendi, nasıl çalışıyor, neler doğrulandı ve neler hâlâ açık.

## Kısaca durum

- Tam oyun döngüsü ECS üzerinde çalışıyor: **Hazırlık → Kuşatma → Zafer/Yenilgi → bir sonraki dalga / yeni run**.
- Kale artık **yıkılabilir segmentlerden** oluşuyor, kendini her dalgada yeniden kurup güçleniyor ve yarıldığı yönleri **hatırlıyor**.
- Sürü, akış alanında (Dijkstra) **en zayıf duvara** yöneliyor, duvara saldırıyor, gedik açılınca içeri akıyor ve Citadel'i yıkıyor.
- Kale Komutanı yapay zekası baskı haritasını okuyor ve sınırlı haklarını **telgraflayarak** (önce çember, sonra etki) kullanıyor. Bekleme süresi yok.
- Sürünün 5 yeteneği hak sistemiyle çalışıyor (bekleme süresi yok), hazırlıkta Akın Puanı ile satın alınıyor.
- Meta ilerleme: biyokütle + 5 kalıcı geliştirme, JSON olarak kaydediliyor.
- Prototip HUD (IMGUI), kamera kontrolü, efektler, ceset/ısı haritası zemin katmanı.
- **Sahne düzenlemek gerekmiyor**: `HordeGameRoot` oyun başlarken kendini kuruyor.
- 9 adet EditMode testi var, hepsi geçiyor (aşağıda).

## Nasıl çalıştırılır

1. `SampleScene`'i aç ve Play'e bas. `HordeGame` nesnesi otomatik oluşur; eski statik `Castle` nesnesi gizlenir, yerine ECS'ten çizilen yıkılabilir kale gelir.
2. Hazırlık ekranında koridoru seç (Merkez/Sol/Sağ/Yayılmış) ve yetenek hakkı satın al.
3. **KUŞATMAYI BAŞLAT**.

### Kontroller
| Tuş | İş |
|---|---|
| WASD / ok tuşları, sağ tık sürükle | Kamerayı kaydır |
| Fare tekerleği | Yakınlaştır/uzaklaştır |
| Q / E | Kamerayı döndür |
| F | Kaleyi çerçevele |
| Space | Duraklat |
| 1 / 2 / 3 | 1x / 2x / 4x hız |
| Z X C V B | Yetenekler (Asit, Kuduz Hücum, Sahte Akın, Zırh Kabuğu, Ceset Patlatma) |
| Sol tık | Seçili yeteneği zemine kullan |
| Esc / sağ tık | Hedeflemeyi iptal et |
| H | Baskı ısı haritası aç/kapa |

## Mimari (modüller)

Her özellik ayrı klasörde ve kendi sisteminde. Sistemler `HordeSimulationGroup` içinde şu sırayla çalışıyor:

```
GameFlow → CastleBuild → FlowField → UnitSpawn → SwarmAbility → UnitMovement →
WallDamage → Tower → Commander → Defender → UnitDamage → CorpseRamp
```

| Klasör | İçerik |
|---|---|
| `ECS/Core` | `GameConfig` (tüm denge sayıları), `GameState`, komut tamponu, `BattlefieldData` (hücre ızgaraları), `GameBootstrapSystem`, `GameFlowSystem` (durum makinesi) |
| `ECS/Castle` | `CastleLayout` (dalgaya göre kale planı), `CastleBuildSystem`, `WallDamageSystem` (hasar, tamir, asit, gedik, baskı) |
| `ECS/Systems` | `FlowFieldSystem` (Dijkstra, duvar maliyetli), `UnitMovementSystem`, `UnitSpawnSystem` |
| `ECS/Combat` | `TowerSystem` (okçular), `UnitDamageSystem` (hasar bölgeleri → ölüm → ceset) |
| `ECS/Defense` | `CommanderSystem` (yapay zeka), `DefenderSystem` (çıkış yapan şövalyeler) |
| `ECS/Abilities` | `AbilityCatalog` (sayılar), `SwarmAbilitySystem` |
| `ECS/Corpses` | `CorpseRampSystem` (opsiyonel, varsayılan kapalı) |
| `Presentation` | `HordeBridge` (ECS ile MonoBehaviour arasındaki tek kapı), `HordeGameRoot`, `CastleView`, `FxView`, `GroundOverlayView`, `HordeHUD`, `StrategyCameraController`, `HordeMeta` (kayıt) |
| `Tests/Editor` | Başsız kuşatma simülasyon testleri |

**Kurallar:**
- Arayüz simülasyona yalnızca `HordeBridge.Send(GameCommandType...)` ile yazar, yani HUD ileride uGUI veya UI Toolkit ile değiştirilebilir.
- `BattlefieldData` dizilerine dokunan her sistem `GetSingletonRW<BattlefieldData>()` ve ardından `state.CompleteDependency()` çağırır. Bu kuralın atlanması, testlerin yakaladığı bir hataya yol açtı: duvar sistemi saldıranları sıfır görüyordu.
- Yeni yetenek eklemek için: `AbilityType` enum'una ekle → `AbilityCatalog`'a satır yaz → `SwarmAbilitySystem`'de işle → HUD'da adını ver.

## Önemli tasarım kararları (benim aldıklarım, kontrol et)

1. **Duvarlar akış alanında "maliyetli geçilebilir" hücreler.** Sürü en ucuz (zayıf, yakın) duvara yöneliyor. Duvar hasar aldıkça maliyeti düşüyor ve sürü saniyede bir yeniden yön buluyor. Tamir edilen duvardan sürü uzaklaşabiliyor.
2. **Duvara temas kuralı:** Kırılabilir bir duvara değen birim o duvara saldırıyor, tek "en iyi" geçiş noktasında kuyruğa girmiyor.
3. **Kalabalık modeli:** Hücre kapasitesi 10. Dolu bir hücreye sadece daha kalabalık bir hücreden gelen girebiliyor. Kalabalık hücrelerde birimler boş tarafa kayıyor.
4. **Canlı yığın görseli:** Kalabalık hücrelerdeki birimler yükseliyor, duvara yaslanan sürü bir tümsek gibi görünüyor. Ceset rampası mekaniği kapalıyken de hook'u görsel olarak taşıyor.
5. **Saldırıların isabet kapasitesi var:** Ok salvosu en fazla 24 birim, mancınık 220, katran 120, şövalye darbesi 3 birim vuruyor. Bu olmadan yoğun yığınlarda tek salvo yüzlerce birimi siliyordu.
6. **Komutan tek seferde tek hamle yapıyor**, iki hamle arasında en az 2,5 sn bırakıyor ve her hamleyi 1,5–2 sn önceden çemberle gösteriyor (okunabilirlik).
7. **Kale hafızası:** Bir yönden gedik açılırsa, aynı run'ın sonraki dalgalarında o yöndeki duvarlar her gedik için +%25 can alıyor (en fazla +%75). Yeni run'da hafıza sıfırlanıyor.
8. **Dalga büyümesi:** Her dalgada kale canı +%18, kule gücü +%12. 2. dalgada köşe kuleleri, 3. dalgada arka kuleler, 4. dalgada Citadel çevresinde iç çit, 5. dalgada Citadel okçuları ekleniyor. Komutanın hakları da dalgayla artıyor (mancınık 2. dalgadan, şövalyeler 4. dalgadan itibaren).
9. **Ceset rampası** (dokümandaki §7) kodlandı ama **varsayılan kapalı**. Hazırlık ekranındaki "Deneysel: ceset yığını rampa olsun" kutusuyla açılıyor. Cesetler her durumda sayılıyor, çünkü Ceset Patlatma yeteneği onları kullanıyor.

## Test sonuçları (batchmode, EditMode)

9/9 test geçti. Denge raporu, **yetenek kullanmadan**, sadece sürü ile kalenin karşılaşması:

| Senaryo | Sonuç | Süre | Sağ kalan | İlk gedik |
|---|---|---|---|---|
| 10.000 birim, 1. dalga | Zafer | 103 sn | %73 | 64 sn |
| 10.000 birim, 3. dalga | Zafer (kıl payı) | 184 sn | %14 | 127 sn |
| 14.000 birim, 5. dalga | Zafer | 143 sn | %17 | 75 sn |

Simülasyon kare başına ~1 ms tuttu (10.000 birim). Bu ölçüm Burst derlemesi tamamlanmadan da alınmış olabilir, gerçek performans profiler ile ölçülmeli.

Yorum: 1. dalga kolay (öğretici gibi), 3. dalga "tutacak mı?" geriliminde. 5. dalgada 14.000 birimle (Kuluçka geliştirmesi ~5. seviye) kazanılıyor. Bu sayılar oynanarak ayarlanmalı; hepsi `GameConfig.Default` içinde ya da sahnedeki `GameConfigAuthoring` bileşeninde.

**Gerçek sahnede doğrulama (Editor, Play modu):** SampleScene'de 10.000 birim spawn oldu ve kale 41 segmentle kuruldu. Kuşatma başlatıldı; yaklaşık 68. saniyede kapı çevresinde 2 sur yıkılmıştı. Komutan katran ve tamir kullandı, sürü gedikten içeri akıp Citadel'i sardı. Konsolda hata yoktu. Bu kontrolde görüntüyü Scene View'den aldım, IMGUI HUD'u (Game View) görsel olarak kontrol etmedim.

Testleri çalıştırmak için: Unity'de **Window → General → Test Runner → EditMode → Run All**.

## Bilinen sorunlar / açık işler

- **Köşe sıkışması:** Birimler kule ile sur arasındaki iç köşelere yığılabiliyor (bir hücrede 1.000+). Orada sadece birkaç birim saldırabildiği için sürü verim kaybediyor. Görsel olarak "tümsek" gibi duruyor ama oynanışta düzeltilmeli. İki aday çözüm var: kule segmentlerinin dış köşelerini pahlamak, ya da saldırı slotlarını hücre yerine duvar yüzeyi boyunca dağıtmak.
- HUD prototip (IMGUI). Steam sürümü için uGUI veya UI Toolkit'e taşınmalı. Mantığın tamamı `HordeBridge`'de olduğu için kolay.
- Görseller basit primitiflerden oluşuyor. Birimler hâlâ `UnitMaterial` (URP Unlit) kullanıyor. Additive ışıklı nokta görünümü için `UnitGlow.shader` var ama Entities Graphics'in istediği DOTS instancing desteği yok, ayrı bir iş.
- Ses yok.
- Kale düzeni sabit kodlu ve 100x100 ızgaraya göre (`CastleLayout`). Harita üretimi veya düzen editörü yok.
- Komutanın eşik değerleri sabit (`CommanderSystem` başında). Zorluk seviyesine bağlanabilir.
- `SceneSetupWizard` hâlâ eski statik kaleyi kuruyor. Zararı yok, çünkü oyun başlarken gizleniyor.

## Değişen eski dosyalar

- `WallSetupSystem.cs` **silindi** (yerine `CastleLayout` + `CastleBuildSystem` geldi). Yedeği oturumun geçici klasöründe.
- `FlowFieldSystem` BFS yerine Dijkstra kullanıyor (8 yön, köşe kesme yok, duvar maliyeti var).
- `FlowFieldCellComponent`: `IsTarget`, `WallCost`, `Distance` alanları eklendi.
- `UnitComponent.cs`: `UnitHealth`, `UnitModifiers`, `UnitState` eklendi. `UnitAuthoring` bunları bake ediyor. Eski bake edilmiş prefab için spawn sistemi eksik bileşenleri kendisi ekliyor.
- `UnitSpawnSystem` artık dalga bazlı: hazırlıkta seçilen koridora diziliyor.
- `HordeSimulator.asmdef` dosyasına `Unity.InputSystem` referansı eklendi (proje sadece yeni Input System kullanıyor).
