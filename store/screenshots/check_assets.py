#!/usr/bin/env python3
"""
Üretilmiş her mağaza varlığını, onu reddedecek kurala karşı denetler.

    python3 store/screenshots/check_assets.py

Her iki mağaza da bu kuralları yükleme anında, dosya dosya uyguluyor — yani formu doldurduktan
sonra. Burada denetlemek, yavaş ve etkileşimli bir reddi tek satır çıktıya çeviriyor.

Aşağıdaki kurallar gerçekten ısıranlar:

* App Store yuvaları tek boyut kabul ediyor ve setin içindeki tek bir farklı dosya bütün yüklemeyi
  reddettiriyor — yeniden boyutlandırmıyor.
* Play telefon görüntülerinde en-boy oranı 2:1'i geçemiyor. 1320x2868 bir iPhone yakalaması
  2.17:1'dir, yani Play'e olduğu gibi hiç yüklenemez; paneller bu yüzden 1080x2160 kuruluyor.
* Play, tamamen opak olsa bile alfa kanalı taşıyan bir ikonu reddediyor.
* Connect, alfa kanalı taşıyan bir ekran görüntüsünü de reddediyor — ama bunu "boyut hatası" diye
  bildiriyor, yani sizi yanlış yerde arattırıyor. no_alpha bu yüzden App Store yuvalarında da açık.

Eksik olan bir set hata sayılıyor, uyarı değil: "hiç üretilmemiş" ile "üretilmiş ve doğru" arasındaki
farkı sessiz geçmek, bu betiğin tek işini yapmaması olurdu.

**iPad seti de zorunlu.** Uygulama UIDeviceFamily 1 ve 2 bildiriyor, yani Connect 13" görüntü
istiyor ve inceleme uygulamayı iPad'de açıyor. Bırakılan bir iPad seti burada sessiz kalsaydı,
eksikliği Connect'in yükleme ekranında öğrenilirdi.
"""
import glob
import os
import sys

from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))

# (desen, etiket, istenen boyut, en fazla oran, alfa yasak mı, zorunlu mu)
CHECKS = [
    ("appstore/6.9-inch/*.png", 'App Store 6.9"', (1320, 2868), None, True, True),
    ("appstore/6.5-inch/*.png", 'App Store 6.5"', (1284, 2778), None, True, True),
    ("appstore/13-inch/*.png", 'App Store 13" iPad', (2064, 2752), None, True, True),
    ("play/tr-phone-*.png", "Play telefon", (1080, 2160), 2.0, False, True),
    ("play/tr-tablet-*.png", "Play tablet", (1600, 2560), 2.0, False, False),
    ("play/tr-feature.png", "Play öne çıkan", (1024, 500), None, False, True),
    ("play/play-icon-512.png", "Play ikonu", (512, 512), None, True, True),
    ("ios-iphone/*.png", "ham iPhone yakalamaları", (1320, 2868), None, False, True),
    ("ipad/*.png", "ham iPad yakalamaları", (2064, 2752), None, False, True),
    ("android-phone/*.png", "ham Android telefon yakalamaları", None, None, False, False),
    ("android-tablet/*.png", "ham Android tablet yakalamaları", None, None, False, False),
]


def main() -> int:
    failures = 0

    for pattern, label, want, max_ratio, no_alpha, required in CHECKS:
        files = sorted(glob.glob(os.path.join(HERE, pattern)))

        if not files:
            if required:
                print(f"{label}: {pattern} için hiçbir şey bulunamadı")
                failures += 1
            else:
                print(f"  -  {label} (isteğe bağlı, yok)")
            continue

        for path in files:
            image = Image.open(path)
            width, height = image.size
            problems = []

            if want and (width, height) != want:
                problems.append(f"{width}x{height}, beklenen {want[0]}x{want[1]}")
            if max_ratio and height / width > max_ratio + 1e-6:
                problems.append(f"oran {height / width:.3f}, üst sınır {max_ratio}:1")
            if no_alpha and image.mode in ("RGBA", "LA", "P"):
                problems.append(f"alfa kanalı taşıyor ({image.mode})")

            if problems:
                failures += 1
                print(f"  {os.path.basename(path)}: {'; '.join(problems)}")

        print(f"{len(files):>3}  {label}")

    print("tüm varlıklar geçti" if not failures else f"{failures} sorun")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
