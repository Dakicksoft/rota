#!/usr/bin/env python3
"""
İnceleme için okutulacak demo etiketi üretir: aynı değeri taşıyan bir Code 128 barkodu ve bir QR.

    python3 store/demo-barcode.py [DEĞER]

Neden var: App Review 1.0 (5) sürümünü 2.1(a) ile geri çevirdi ve gerekçe tek cümleydi — "Barkod
okut" ekranını değerlendirebilmek için okutacak bir görsel istiyorlar. Uygulamanın kamerası
inceleyenin elinde, okutacağı etiket ise bizde olmayan bir kolinin üzerinde; görsel tam olarak bu
boşluğu kapatıyor. Connect'te **App Review Information → Attachment** alanına yükleniyor, inceleyen
onu ekranında açıp telefonu karşısına tutuyor.

**Değer sunucudaki koliyle aynı olmalı.** ScanVerifier okunan kodu siparişin kolilerinde arıyor;
eşleşme yoksa ekranda "Tanınmayan barkod" yazıyor. Tarayıcının çalıştığı yine görülür ama inceleyen
bunu kusur sanabilir. Demo hesabının işine, barkodu bu değer olan bir koli eklenmeden görsel
gönderilmemeli — nasıl ekleneceği `app-review-notes.md` içinde.

İki biçim birlikte basılıyor. Sahadaki koli etiketleri 1D ve `ScannerPage`
`BarcodeFormats.OneDimensional` açıyor; okunan asıl şey Code 128. QR ise Apple'ın mektupta istediği
biçim ve `Parcel.QrCode` alanı da var. İkisi aynı metni taşıdığı için hangisi okutulursa okutulsun
sunucuda aynı koliye düşüyor: `ParcelScan.NormalizeBarcode` büyük harfe çevirip harf ve rakam
dışını attığından "RT-DEMO-0001" ile "rtdemo0001" aynı anahtar.

Etiketin üzerindeki yazı İngilizce — uygulamanın kendisi yalnızca Türkçe olsa da bu görseli
kullanıcı değil inceleme ekibi okuyor.

Dosya doğrulanmadan yazılmıyor: üretilen görüntü ZXing ile (uygulamanın kullandığı çözücünün aynısı)
geri okunuyor ve çıkan iki metinden biri girilen değere eşit değilse betik hata verip çıkıyor.
Okunmayan bir barkodu incelemeye göndermek hiç göndermemekten kötü: bir tur daha gecikme demek.
"""
from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

STORE = Path(__file__).resolve().parent
OUT = STORE / "demo-barcode.png"

DEFAULT_VALUE = "RT-DEMO-0001"

# Code 128 genişlik tablosu: 0–105 karakter değerleri, 106 dur işareti. Her girdi çubuk ve boşlukları
# modül cinsinden, çubukla başlayarak veriyor.
PATTERNS = """
212222 222122 222221 121223 121322 131222 122213 122312 132212 221213
221312 231212 112232 122132 122231 113222 123122 123221 223211 221132
221231 213212 223112 312131 311222 321122 321221 312212 322112 322211
212123 212321 232121 111323 131123 131321 112313 132113 132311 211313
231113 231311 112133 112331 132131 113123 113321 133121 313121 211331
231131 213113 213311 213131 311123 311321 331121 312113 312311 332111
314111 221411 431111 111224 111422 121124 121421 141122 141221 112214
112412 122114 122411 142112 142211 241211 221114 413111 241112 134111
111242 121142 121241 114212 124112 124211 411212 421112 421211 212141
214121 412121 111143 111341 131141 114113 114311 411113 411311 113141
114131 311141 411131 211412 211214 211232 2331112
""".split()

START_B = 104
STOP = 106

MODULE = 5  # Code 128'in en ince çubuğu, piksel
BAR_HEIGHT = 260
QUIET = 10  # modül; standardın istediği sessiz alan, ekrandan okumada asıl belirleyici olan da bu

INK = (17, 24, 39)
PAPER = (255, 255, 255)
MUTED = (100, 116, 139)


def font(size: int, *, mono: bool = False, bold: bool = False):
    """Sistem yazı tipi; bulunamazsa PIL'in gömülü fontu."""
    names = (
        ["/System/Library/Fonts/Menlo.ttc"]
        if mono
        else [
            "/System/Library/Fonts/Supplemental/Arial Bold.ttf" if bold else "",
            "/System/Library/Fonts/Supplemental/Arial.ttf",
            "/System/Library/Fonts/Helvetica.ttc",
        ]
    )

    for name in [n for n in names if n]:
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue

    return ImageFont.load_default()


def encode(value: str) -> list[bool]:
    """Değeri Code 128-B modüllerine çevirir; True = çubuk."""
    if not value:
        raise SystemExit("Barkod değeri boş olamaz.")

    if any(not 32 <= ord(c) <= 126 for c in value):
        raise SystemExit(
            f"'{value}' Code 128-B ile yazılamıyor: yalnızca ASCII 32–126 arası karakterler. "
            "Koli barkodları zaten bu aralıkta tutulmalı — sahadaki el terminalleri Türkçe "
            "harfleri okuyamıyor."
        )

    codes = [START_B] + [ord(c) - 32 for c in value]
    codes.append((START_B + sum(i * c for i, c in enumerate(codes[1:], start=1))) % 103)
    codes.append(STOP)

    modules: list[bool] = []
    for code in codes:
        dark = True
        for width in PATTERNS[code]:
            modules.extend([dark] * int(width))
            dark = not dark

    return modules


def barcode(value: str) -> Image.Image:
    modules = encode(value)
    width = (len(modules) + 2 * QUIET) * MODULE

    image = Image.new("RGB", (width, BAR_HEIGHT), PAPER)
    draw = ImageDraw.Draw(image)

    for i, dark in enumerate(modules):
        if dark:
            x = (QUIET + i) * MODULE
            draw.rectangle([x, 0, x + MODULE - 1, BAR_HEIGHT], fill=INK)

    return image


def qr(value: str) -> Image.Image:
    import qrcode

    # Yüksek düzeltme seviyesi: bu görsel telefon kamerasıyla bir ekrandan okunacak, kâğıttan
    # değil. Parlama ve moiré orada kaybolan modülleri geri getiren şey bu.
    code = qrcode.QRCode(error_correction=qrcode.constants.ERROR_CORRECT_H, box_size=13, border=4)
    code.add_data(value)
    code.make(fit=True)

    return code.make_image(fill_color=INK, back_color=PAPER).convert("RGB")


def verify(image: Image.Image, value: str) -> list[str]:
    """Üretilen görüntüyü ZXing ile geri okur. Uygulamadaki çözücünün aynısı."""
    try:
        import zxingcpp
    except ImportError:
        raise SystemExit(
            "zxing-cpp kurulu değil, üretilen etiket doğrulanamıyor:\n"
            "    python3 -m pip install zxing-cpp\n"
            "Doğrulamasız bir etiket incelemeye gönderilmemeli."
        )

    found = zxingcpp.read_barcodes(image)
    texts = [r.text for r in found]

    missing = [f for f in ("Code128", "QRCode") if not any(str(r.format).endswith(f) for r in found)]
    if missing or any(t != value for t in texts):
        raise SystemExit(
            f"Doğrulama başarısız. Beklenen: iki kod, ikisi de '{value}'.\n"
            f"Okunan: {texts or 'hiçbiri'}"
            + (f"\nBulunamayan biçim: {', '.join(missing)}" if missing else "")
        )

    return [str(r.format) for r in found]


def compose(value: str) -> Image.Image:
    bars, square = barcode(value), qr(value)

    pad, gap = 64, 48
    title_font, body_font, mono_font = font(46, bold=True), font(30), font(38, mono=True)

    title = "Rota Surucu — demo parcel barcode"
    lines = [
        "Sign in with the review account, open any job from \"Gorevlerim\",",
        "tap \"Barkod okut\" and hold the camera to either code below.",
        "Both codes carry the same value; the app accepts either one.",
    ]

    # Genişlik en geniş öğeye göre: başlık barkoddan uzun olduğunda tuvalin dışında kalıyordu ve
    # kesik bir başlık, incelemeye özensiz gönderilmiş bir ek gibi görünür.
    ruler = ImageDraw.Draw(Image.new("RGB", (1, 1)))
    width = 2 * pad + max(
        bars.width,
        square.width,
        int(ruler.textlength(title, font=title_font)),
        *(int(ruler.textlength(line, font=body_font)) for line in lines),
    )

    height = pad + 70 + len(lines) * 42 + gap + bars.height + 70 + gap + square.height + 56 + pad
    canvas = Image.new("RGB", (width, height), PAPER)
    draw = ImageDraw.Draw(canvas)

    y = pad
    draw.text((pad, y), title, font=title_font, fill=INK)
    y += 70

    for line in lines:
        draw.text((pad, y), line, font=body_font, fill=MUTED)
        y += 42

    y += gap
    canvas.paste(bars, ((width - bars.width) // 2, y))
    y += bars.height + 14
    draw.text((width // 2, y), value, font=mono_font, fill=INK, anchor="ma")
    y += 56 + gap

    canvas.paste(square, ((width - square.width) // 2, y))
    y += square.height + 14
    draw.text((width // 2, y), value, font=mono_font, fill=INK, anchor="ma")

    return canvas


def main() -> None:
    value = (sys.argv[1] if len(sys.argv) > 1 else DEFAULT_VALUE).strip()

    image = compose(value)
    formats = verify(image, value)
    image.save(OUT)

    print(f"{OUT.relative_to(STORE.parent)}  ·  {image.width}×{image.height}  ·  '{value}'")
    print(f"ZXing ile doğrulandı: {', '.join(formats)}")
    print(
        "\nGönderilmeden önce: demo hesabının işinde barkodu bu değer olan bir koli bulunmalı,\n"
        "yoksa okutmanın karşılığı 'Tanınmayan barkod' olur. Bkz. store/app-review-notes.md."
    )


if __name__ == "__main__":
    main()
