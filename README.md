# Zirveye Doğru

Şehir otobanından başlayıp vadi köprüsü, tünel ve karlı dağ virajlarından geçerek zirveye tırmanan 3B arcade-simülasyon sürüş oyunu.

## Tarayıcıda Oyna

**Oyun bağlantısı:** https://iambatuw.github.io/zirveye-dogru/

*(İlk açılışta WebGL varlıkları tarayıcıda indirilir ve önbelleğe alınır. Klavye ve gamepad desteklenir.)*

## Kontroller

| Tuş | İşlev |
| --- | --- |
| `W` / `A` / `S` / `D` veya Yön Tuşları | Gaz, fren, geri, direksiyon |
| `Space` | El freni |
| `C` | Kamera açısı değiştir |
| `L` | Farları aç / kapat |
| `ESC` | Duraklat / Menü |

## Ekran Görüntüleri

![Ana Menü](media/menu.png)
![Karlı Dağ Virajı](media/snow-hairpin.png)
![Gece Şehri](media/night-city.png)

## Özellikler

- **Parkur (`3710.4 m`):** Otoban, şehir manzarası, vadi köprüsü, tünel, dağ eteği, karlı virajlar ve 1850 m zirve platosu.
- **Araç Seçimi:** 3 farklı süper araba ayarı (`Alpin GT` RWD, `Vektor RS` RWD, `Kuzey S` AWD) ve canlı boya renkleri.
- **Dinamik Atmosfer:** Gündüz/gece döngüsü (`DynamicGI` yenileme), gece farları ve 6 yakın sokak lambası, açık/bulutlu/kar hava geçişi, kaygan zemin ve rüzgârla sürüklenen kar tanecikleri.
- **Grafikler (Unity 6 URP):** PBR materyaller, normal ve doğrusal metallic/smoothness haritaları, SSAO, Screen Space Reflections, Global Volumetric Fog, 5 HDR Reflection Probe ve ACES renk derecelendirmesi.
- **Arayüz ve Ses:** UI Toolkit tabanlı HUD (16 bölmeli RPM çubuğu, mini harita, viraj uyarısı, rakım/kalan mesafe) ve prosedürel motor/kayma/rüzgâr sesleri ile çift katmanlı müzik.

## Proje Yapısı

- `My project/`: Unity `6000.7.1f1` kaynak projesi (`Assets/`, `Packages/`, `ProjectSettings/`).
- `AgentScripts/`: Blender `5.3` model/doku üretim ve Unity sahne kurulum betikleri.
- `docs/`: GitHub Pages üzerinden yayınlanan WebGL derlemesi.
- `DESIGN.md`: Renk paleti, tipografi, şekil dili ve görsel tasarım belgesi.

## Yerel Derleme

1. `My project` klasörünü Unity `6000.7.1f1` ile açın (WebGL Build Support kurulu olmalı).
2. `Tools > Build WebGL (GitHub Pages)` menüsünden `docs/` çıktısını yeniden üretebilirsiniz.
