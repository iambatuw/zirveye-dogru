# Zirveye Doğru — Sanat Yönü ve Tasarım Belgesi

> Design Read: 3D arcade-simülasyon süper araba dağ tırmanışı oyunu (PC, klavye + gamepad), Alpin Grand Tour ve Avrupa/Türkiye otoyol tabelası görsel diliyle; kadran: **ENERGY 2 / RHYTHM 2 / MOTION 1**.

Bu belge tüm Blender varlıkları, Unity sahne aydınlatması, shader'lar ve UI Toolkit arayüzleri için tek yetkili kaynak ve token sözleşmesidir. Anti-slop filtrelerinden geçirilmiş her görsel kararın tek satırlık gerekçesi aşağıdadır.

## 1. Duygusal Yay ve Dünya Felsefesi
1. **Başlangıç (Şehir ve Otoban — Canlı, Hızlı, Güneşli):** Geniş çok şeritli koyu asfalt, sıcak güneş altında net yönlü gölgeler, yansımalı metalik süper araba, özgün siluetli 6 farklı şehir binası, rüzgârda salınan ağaçlar, reflektörlü tabelalar.
2. **Geçiş (Tünel, Köprü ve Dağ Eteği — Gerilim ve Yükseliş):** Daha dar şeritler, köprüde açık vadi derinliği, kapalı tünelde ritmik tavan lambaları, güneş eğildikçe uzayan gölgeler ve bulutlanmaya geçiş.
3. **Tırmanış (Dolambaçlı Dağ ve Kar — Odak ve Kontrol):** Keskin 15–25 m yarıçaplı virajlar, uçurum kenarında görsel tehlike yaratan çelik bariyerler ve ikaz direkleri, rüzgârla sürüklenen kar taneleri, düşen görüş mesafesi, kayganlaşan yol ve belirgin lastik izleri.
4. **Zirve (Güneşli Karlı Plato — Sakin Zafer):** Kar yağışı seyrelir, açık alpin gökyüzü ve yumuşak kabartmalı kar parıltısı altında bayrak/işaret takı ile sade ama hak edilmiş kutlama ekranı.

## 2. Renk Token'ları (3 Ana Renk + 1 Vurgu + Nötrler)
Mor-pembe gradyan, neon camgöbeği, her yüzeyde parlayan neon ve AI varsayılan paletleri reddedilmiştir. Kontrast oranları `antislop-human/contrast-check.py` ile ölçülmüştür.

| Token (USS) | Hex | Rol | Kontrast Kanıtı | Gerekçe |
|---|---|---|---|---|
| `--color-asphalt-base` | `#121820` | Ana panel zemini (%90–94 opak) | Ana metinle `16.47:1` | Gündüz parlak kar ve gece karanlığında aynı okunurluğu sağlar. |
| `--color-surface` | `#1C2530` | Yükseltilmiş menü/kart yüzeyi | Ana metinle `14.29:1` | Base tondan katman ayrımı sağlar, cam efektine ihtiyaç bırakmaz. |
| `--color-surface-hover` | `#2A3644` | Hover ve basılı ara yüzey | Ana metinle `11.34:1` | Etkileşim durumunu netleştirir. |
| `--color-divider` | `#2F3D4C` | Dekoratif olmayan ince ayraç | Dekoratif | Bölümleri kutu yığını olmadan ayırır. |
| `--color-border-strong` | `#60758B` | Etkileşimli kontrol kenarlığı (base) | `3.75:1` (PASS 3:1) | Klavye/fare kullanıcıları için düğme sınırını belirgin kılar. |
| `--color-border-surface` | `#6E869E` | Etkileşimli kontrol kenarlığı (surface) | `4.10:1` (PASS 3:1) | Kart içindeki girişlerin kenar kontrastını garanti eder. |
| `--color-snow-primary` | `#F4F6F8` | Birincil metin ve yol çizgisi referansı | Base'de `16.47:1` | Kar/yol şeridi beyazı ile doğal tema uyumu. |
| `--color-mist-secondary` | `#C2CDD8` | İkincil metin, açıklamalar | Surface'te `9.60:1` | Başlık ve gövde hiyerarşisini boyuttan ödün vermeden kurar. |
| `--color-slate-muted` | `#9BB0C4` | Etiketler, birimler, pasif metin | Surface'te `6.93:1` | Küçük açıklamalarda dahi AA eşiğini rahat geçer. |
| `--color-apex-accent` | `#F26A30` | Tek birincil vurgu: Ana CTA, aktif işaretçi | Üstünde `#121820` metin `5.84:1` | Yarış bordürleri ve otoyol ikaz turuncusundan gelir; tek odak noktası yaratır. |
| `--color-apex-text` | `#FF8547` | Koyu zemin üzerinde vurgu metni ve odak halkası | Base'de `7.39:1`, Surface'te `6.41:1` | Focus ring ve devir kırmızı çizgisinde parlak görünürlük sağlar. |
| `--color-alpine-green` | `#1F7A5C` | İkincil ana renk: Otoyol tabela / onay yüzeyi | — | Doğa/otoban yönlendirme tabelası kimliğini taşır. |
| `--color-alpine-ok` | `#4CC49A` | Güvenli durum, checkpoint geçildi | Base'de `8.21:1` | Renk körlüğü için onay şekli + metin ile birlikte kullanılır. |
| `--color-ice-warn` | `#F0C23A` | Kaygan yol / kar ikazı | Base'de `10.60:1` | Kar tanesi/üçgen ikon ve "KAYGAN" etiketi ile çift kodlanır. |
| `--color-danger` | `#FF6B6E` | Çarpışma, devir limiti metni | Base'de `6.44:1` | Çapraz/sekizgen ikon ile çift kodlanır. |
| `--color-danger-bg` | `#B8282B` | Tehlikeli eylem butonu zemini | `#F4F6F8` ile `5.74:1` | Çıkış/sıfırlama gibi yıkıcı eylemleri ayırır. |

### Araç Boya Paleti (Canlı Metalik Clearcoat)
- **Kızıl Apex** (`Alpin GT`): `#D93B1F` — metalik 0.65, smoothness 0.90, clearcoat 1.0 (dengeli RWD grand tourer).
- **Güneş Okra** (`Vektor RS`): `#E09A1A` — metalik 0.72, smoothness 0.92, clearcoat 1.0 (yüksek son hız, sert aero kanat).
- **Ege Kobalt** (`Kuzey S`): `#1A64B8` — metalik 0.68, smoothness 0.91, clearcoat 1.0 (hafif, kısa şanzıman, karda daha dengeli tork dağılımı).
- Ek boya opsiyonu: **Çam Zümrüt** `#146B4C`.

## 3. Tipografi (Inter, Geist, Space Grotesk Yok)
- **Display / Hız / Başlık / Buton**: `Barlow Condensed` (SIL OFL, Bold 700 & SemiBold 600).
  - *Gerekçe:* Transit ve otoyol yönlendirme tabelalarından türeyen dar geometrik yapısı, yüksek hızda tek bakışta okunan hız ve rakam netliği sağlar; Türkçe karakter desteği (`ğ, Ğ, ş, Ş, ı, İ, ö, Ö, ü, Ü, ç, Ç`) tamdır.
- **Gövde / Etiket / Ayarlar**: `IBM Plex Sans` (SIL OFL, Regular 400 / Medium 500 / SemiBold 600).
  - *Gerekçe:* Teknik gösterge ve ayar tablolarında yüksek x-yüksekliği ve keskin harf ayrımı sunar; Inter/Geist klonluğundan kaçınır.
- **Ölçek (1920x1080 referans):**
  - `--font-caption`: `14px` (hiçbir yazı 14px altına düşmez)
  - `--font-body`: `16px`
  - `--font-label`: `18px`
  - `--font-heading`: `28px`
  - `--font-display`: `48px`
  - `--font-speed`: `64px` (yalnızca anlık hız değeri)
- Monospace estetiği ve abartılı letter-spacing kullanılmaz; yalnızca kısa bölüm üst başlıklarında en fazla `0.08em`.

## 4. Şekil Dili, Boşluk ve Kimlik Motifi
- **Köşe yarıçapı**: Hap (pill) form yasaktır. Göstergeler `--radius-xs: 2px`, buton ve paneller `--radius-sm: 4px`, ilerleme/devir çubukları `--radius-none: 0px`.
- **Kimlik motifi**: 45 derece açılı yarış bordürü (apex chevron) yalnızca ana menü başlık ayracı, checkpoint geçiş işareti ve zirve takı üzerinde kullanılır.
- **Glassmorphism sınırı**: Ekran başına en fazla **0–1** katman (sadece hafif şeffaf koyu HUD destek zemini, blur spam yok). Tüm menüler opak `#121820` / `#1C2530` kullanır.
- **Gölge ve parlama sınırı**: UI'da genel yumuşak gölge ve her yerde glow yoktur. Yalnızca birincil CTA'da ince elevation/alt kenar kontrastı ve klavye/gamepad odağında `2px` `#FF8547` odak halkası bulunur.
- **Boşluk ölçeği**: `4 / 8 / 12 / 16 / 24 / 32 px`.

## 5. HUD ve Menü Yerleşimi
- **HUD (Oynanış alanı >%85 açık kalır):**
  - **Üst Orta:** İnce yatay rota ilerleme şeridi (Başlangıç → Otoban → Şehir → Dağ → Zirve) + yalnızca geçilen/toplam checkpoint sayısı (`2 / 6`) ve canlı süre. Tekrar eden bar+sayı+ikon yığını yok.
  - **Alt Sol:** Kompakt spline mini harita (`Painter2D`, araç yön üçgeni, kalan yol çizgisi, checkpoint noktaları). Kar uyarısı yalnızca kar aktifken/yaklaşırken mini harita üstünde tek satırlık şekil + etiket (`[kar ikonu] KAYGAN YOL`) olarak görünür.
  - **Alt Sağ:** Sayısal hız (`km/s`), vites (`D1–D6` / `R`), ince yatay devir şeridi (redline `#F26A30` → `#FF6B6E`) ve kamera/far durumu (yalnızca aktifken).
  - **Sağ Üst:** Tek kompakt duraklatma ipucu (`ESC`).
- **Menüler (Gerçek işlev, sıfır sahte veri, sıfır süs oku):**
  - **Ana Menü (Sol hizalı asimetrik kolon, sağda canlı 3B araç & otoban sahnesi):** Başlık "Zirveye Doğru", kısa tek cümle açıklama, butonlar: `Sürüşe Başla`, `Araç Seç`, `Ayarlar`, `Çıkış`.
  - **Araç Seçimi:** Canlı 3B dönen garaj/podyum kamerası. 3 gerçek araç (`Alpin GT`, `Vektor RS`, `Kuzey S`) + 4 metalik boya seçeneği. Gösterilen değerler (Ağırlık `kg`, Tepe Tork `Nm`, Tahrik, Azami Devir `dev/dk`) doğrudan `VehicleConfig` ScriptableObject verisinden okunur.
  - **Ayarlar:** Gerçekçi 3 sekme: `Grafik` (Kalite seviyesi, Görüş mesafesi, Motion blur aç/kapat, Tam ekran), `Ses` (Ana/Müzik/Efekt ses kaydırıcıları — `AudioMixer` bağlı), `Kontrol` (Direksiyon hassasiyeti, Oyun kolu ölü bölge, Otomatik far, Tuş rehberi).
  - **Duraklatma (`ESC`):** `Devam Et`, `Yeniden Başlat`, `Araç Seç`, `Ayarlar`, `Ana Menü`.
  - **Zirve Kutlama Ekranı:** Sadece gerçek oturum verileri: Toplam Süre, Mesafe (`km`), Ortalama Hız (`km/s`), Çarpışma Sayısı, Araç Adı. `Tekrar Sür`, `Araç Değiştir`, `Ana Menü`.
- **UI Durumları (Her kontrol için zorunlu ve ayrı):**
  - `normal`: `#1C2530` zemin, `1px #6E869E` kenarlık (ana CTA `#F26A30` zemin, `#121820` metin).
  - `hover`: `#2A3644` zemin, `#F4F6F8` kenarlık, `140 ms` geçiş (ana CTA `#FF7C44`).
  - `pressed`: `translate: 0 1px`, daha koyu arka plan, net alt kenar kaybı (`90 ms`).
  - `focus` (Tab / Gamepad): Her zaman görünür `2px #FF8547` çerçeve + `#121820` dış kontrast.
  - `disabled`: `#161C24` zemin, `#7A8B9C` kenarlık/metin (düşük kontrastla okunmaz hâle getirilmeden belirgin pasif).

## 6. Işıklandırma, Doku ve Atmosfer Felsefesi
- **Gündüz**: Net yönlü güneş (60–70° yükseklikte sıcak beyaz `#FFF2DC`, `Soft Shadows`, dengeli gölge gücü), temiz alpin mavi gökyüzü, doygun ama göz yormayan yüzeyler (ACES tonemapping, kontrollü Bloom `threshold >= 1.1, intensity <= 0.25`).
- **Gün Batımı / Bulutlu**: Alçak kehribar güneş (`#FFB46B`), uzayan gölgeler, serin mavi-gri dolgu gökyüzü.
- **Gece**: Ay ışığı (`#7B96C2`, düşük yoğunluk), koyu yıldızlı gökyüzü, sıcak sarı-kehribar sokak lambaları (`#FFCA7A`), 6 farklı bina tipinin pencerelerinden dengeli iç ışık yayılımı, arabanın güçlü konik farları ve kırmızı stop/fren ışıkları.
- **Yüzeyler (Düz renk yok)**:
  - Asfalt: Yüksek çözünürlüklü prosedürel tane + ince çatlak + lastik izi aşınma bantları + pürüzlülük haritası + normal haritası.
  - Binalar: Gerçek 3B cephe ritmi, girintili pencere çerçeveleri, parapet, klima/çatı üniteleri + pencere ışıma maskesi (gece otomatik devreye girer) + panel normal haritası.
  - Kar: Yumuşak kabartmalı normal/bump haritası + kontrollü güneş mikro-parıltısı shader'ı (bloom taşması yapmadan).
  - Ağaçlar: Yapraklı (katmanlı dallar + alfa/çokgen yaprak kümeleri), İğne yapraklı (kademeli dal halkaları), Çalı (asimetrik çok kümeli). Rüzgârda vertex-sway shader animasyonu. Yeşil küre kesinlikle yok.

## 7. Blender → Unity İsimlendirme ve Bütçe Sözleşmesi
- Ön ek: `SM_` (static mesh), `MAT_` (materyal), `TEX_` (doku), `PF_` (prefab).
- Türkçeye uyumlu ascii dosya/nesne adları:
  - Araçlar: `SM_Araba_Super_01`, `SM_Araba_Teker_01`, `SM_Araba_Aero_Vektor`, `SM_Araba_Aero_Kuzey`
  - Yol: `SM_Yol_Duz_01`, `SM_Yol_Viraj_Sag_01`, `SM_Yol_Viraj_Sol_01`, `SM_Yol_Yokus_01`, `SM_Yol_Tunel_01`, `SM_Yol_Kopru_01`
  - Yol Kenarı: `SM_Lamba_Sokak_01`, `SM_Bariyer_Celik_01`, `SM_Tabela_Pano_01`, `SM_Zirve_Taki_01`
  - Binalar (6 benzersiz tip): `SM_Bina_Kule_A`, `SM_Bina_Ofis_B`, `SM_Bina_Konut_C`, `SM_Bina_Plaza_D`, `SM_Bina_Atolye_E`, `SM_Bina_Kule_F`
  - Ağaçlar (3 benzersiz tür): `SM_Agac_Yaprakli_01`, `SM_Agac_Cam_01`, `SM_Agac_Cali_01`
  - Dağ/Zirve: `SM_Dag_Kutle_01`, `SM_Dag_Kenar_Yol_01`, `SM_Dag_Zirve_Patika`, `SM_Dag_Kaya_01`
- Her ana varlıkta `LOD0 / LOD1 / LOD2` hiyerarşisi (`_LOD0`, `_LOD1`, `_LOD2`) veya Unity `LODGroup` kurulumu; hedef 60 FPS (occlusion culling aktif).

## 8. Kopya ve Metin Tonu (Anti-Slop Copywriting)
- Em dash (`—`) UI ve oyun içi metinlerde kullanılmaz; virgül, nokta veya iki nokta kullanılır.
- Abartılı pazarlama sıfatları ("eşsiz", "devrim niteliğinde", "kusursuz", "muhteşem", "nihai") yasaktır.
- Tüm etiketler sade, doğrudan, teknik olarak doğru Türkçedir (`Sürüşe Başla`, `Araç Seç`, `Ayarlar`, `Duraklat`, `Kaygan Yol`, `Zirveye Ulaştın`).
- İkonlar: Özel SVG (`24x24`, beyaz çizgi, `stroke-width: 2`, `m_ViewportOptions = 1`); jenerik sparkle/yıldız/roket/emoji/süs oku kullanılmaz.

## 9. Karar Gerekçe Özeti (R-31)
- **Renk**: Otoyol asfalttan (`#121820`), kardan (`#F4F6F8`), tabeladan (`#1F7A5C`) ve yarış bordüründen (`#F26A30`) alındı.
- **Tipografi**: `Barlow Condensed` tabela okunurluğu, `IBM Plex Sans` teknik ayar netliği için seçildi.
- **Yerleşim**: Sürücü göz odağını (yolun orta-ilerisi) boş bırakmak için göstergeler köşelere ve üst şeride dağıtıldı.
- **Boşluk ve Köşe**: Sharp `2px/4px` köşeler otoyol levhası karakterini verir; hap şekli yalnızca kimliği silerdi.
- **Animasyon**: `MOTION 1` ile 90–220 ms arası geçişler yalnızca tıklama, odak ve checkpoint bildirimini destekler.
- **İkonlar**: Yalnızca işlevsel simgeler (hız/far/kar/duraklatma/ses/ayar) özel `24x24` SVG olarak çizilir.
