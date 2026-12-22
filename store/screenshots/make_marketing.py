#!/usr/bin/env python3
"""
Rota Sürücü — mağaza panelleri, ios-iphone/ ve android-phone/ içindeki gerçek yakalamalardan.

    python3 store/screenshots/make_marketing.py

Her şey uygulamanın kendi paletinden çiziliyor; mağaza paneliyle uygulama aynı ürün gibi okunsun
diye. Cihaz görüntüleri Release derlemesinden alınmış gerçek yakalamalar — burada var olmayan bir
ekranın maketi çizilmiyor. Bir panelin kaynağı yoksa o panel atlanıyor ve adı ekrana yazılıyor;
sessizce eksik çıkmıyor.

Üretilenler (yalnızca Türkçe — uygulama tek dilli). {n} panelin anlatıdaki sırası, {k} anahtarı:
    appstore/6.9-inch/tr-{n}-{k}.png 1320x2868  App Store 6.9" iPhone   <- ios-iphone/
    appstore/6.5-inch/tr-{n}-{k}.png 1284x2778  App Store 6.5" iPhone   <- ios-iphone/
    appstore/13-inch/tr-{n}-{k}.png  2064x2752  App Store 13" iPad      <- ipad/
    play/tr-phone-{n}-{k}.png        1080x2160  Play telefon, tam 2:1   <- android-phone/ ya da ios-iphone/
    play/tr-tablet-{n}-{k}.png       1600x2560  Play tablet (isteğe bağlı) <- android-tablet/ ya da ipad/
    play/tr-feature.png              1024x500   Play öne çıkan görsel
    play/play-icon-512.png            512x512   Play ikonu, alfa kanalsız

**iPad seti gerçek iPad yakalamasından üretiliyor, telefon karesinden değil.** Uygulama
UIDeviceFamily 1 ve 2 bildiriyor, yani inceleme uygulamayı iPad'de açacak. Telefon panelini
2064x2752'ye esnetmek yükleyiciyi memnun eder, incelemeyi etmez: sonuç Guideline 4.0 — Design ile
geri gelir. Bu yüzden ipad/ klasörü boşsa 13" paneli üretilmiyor, uydurulmuyor.

Düzen tarafı hazır: sayfalar iPad'de Controls/WideScreen ile ortalanmış bir sütuna sıkışıyor, yani
yakalanacak ekran gerilmiş bir telefon değil.
"""
import glob
import math
import os
import subprocess

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
SHOTS = os.path.join(HERE, "ios-iphone")
IPAD = os.path.join(HERE, "ipad")
DROID = os.path.join(HERE, "android-phone")
DROID_TABLET = os.path.join(HERE, "android-tablet")
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))

APPSTORE = os.path.join(HERE, "appstore")
PLAY = os.path.join(HERE, "play")

# ── Marka ────────────────────────────────────────────────────────────────────────────────────────
# Resources/Styles/Colors.xaml ve docs/rota-marka.html ile birebir. Ayrıştırılmak yerine sabit
# yazıldı: renk dosyası uygulamanın doğru kaynağı, ama bir palet değişikliğini kampanya ortasında
# sessizce takip eden bir panel, elle güncellenmesi gereken panelden kötüdür.
GECE     = (0x0C, 0x23, 0x40)   # Gece Zemini — panel arka planı
LACIVERT = (0x14, 0x37, 0x5F)   # Sefer Laciverti
AMBER    = (0xF5, 0x9E, 0x0B)   # Sinyal Amberi — sayfada bir kez
NOKTA    = (0xEA, 0xF2, 0xFB)   # varış noktası
BEYAZ    = (0xFF, 0xFF, 0xFF)
SOLUK    = (0xA8, 0xBF, 0xDA)   # ikincil metin, koyu zeminde
CERCEVE  = (0x2A, 0x42, 0x66)   # cihaz görüntüsünün saç teli çerçevesi

# Kırpma taranırken iki yandan bırakılan pay — cihazın yuvarlatılmış köşesi arka plan sayılsın diye.
EDGE = 0.06

LATIN = "/System/Library/Fonts/HelveticaNeue.ttc"
BOLD, REGULAR = 1, 10           # .ttc içindeki yüz sırası: 1 Bold, 10 Medium (2 İtalik — dikkat)

# ── Metin ────────────────────────────────────────────────────────────────────────────────────────
# key -> (yakalama son eki, başlık, alt satır)
#
# Başlık, sürücünün o ekranda ne yaptığını söylüyor; özellik adı değil. Mağaza panelini okuyan kişi
# çoğu zaman sürücünün kendisi değil, uygulamayı ekibine kuracak olan operasyon müdürü.
PANELS = [
    ("gorevler", "01-list",
     "Günün işleri,\ntek ekranda",
     "Size atanan işler tek listede. Sıradaki en üstte, durumu renginden belli."),

    ("detay", "02-detail",
     "Adres, müşteri,\nsıradaki adım",
     "Haritada açın, müşteriyi arayın, parçaları barkodla doğrulayın."),

    ("kanit", "04-proof",
     "İmza, fotoğraf\nve tek düğme",
     "Teslim kanıtı önce sunucuya ulaşır; iş ancak ondan sonra kapanır."),

    ("sohbet", "05-chat",
     "Operasyonla\nyazışın",
     "Dispeçin talimatı ve sizin cevabınız aynı yerde kalıyor; telefonda konuşulan kaybolur."),
]

# Panellerin sırası anlatının sırası: listeyi gör, işi aç, kanıtı bırak, gerekirse sor. Dosya adına
# bu yüzden bir sıra numarası giriyor — anahtar tek başına alfabetik sıralandığında "detay"
# "gorevler"in önüne geçiyor ve set, mağazaya hikâyesi tersten anlatılmış hâlde yükleniyor.
# Yükleme ekranında sürükleyerek düzeltilebilir, ama düzeltilmesi gerektiği ancak sonuca bakınca
# fark ediliyor; dosya adı baştan doğruysa fark edilecek bir şey kalmıyor.
#
# Yalnızca sıra ve anahtar döner; "tr-" ve "tr-phone-" gibi önekler çağıran yerde duruyor, çünkü
# check_assets.py setleri tam olarak o öneklerle buluyor.
def slug(index, key):
    return f"{index}-{key}"

# Barkod paneli neden yok:
#
# Ekranın kendisi duruyor ve uygulamada çalışıyor — ama simülatörde kamera önizlemesi siyah kalıyor
# (iOS Simulator'ın kamerası yok), yani panelde bozuk bir kamera gibi görünüyordu. Fiziksel cihazdan
# tek kare için ayrı bir yakalama turu açmak yerine özellik, detay panelinin cümlesine taşındı:
# o karede "Barkod okut" düğmesi zaten görünüyor, yani panel söylediği şeyi gösteriyor.
#
# Geri getirilecekse: ("barkod", "03-scan", "Parçayı\nbarkodla doğrula",
# "Kaç parça okundu, kaç parça kaldı — ekranda. Etiket yıpranmışsa elle yazın.")
# ve kare fiziksel cihazdan alınmalı.

# App Store Connect hangi yuvayı isteyeceğine kendisi karar veriyor ve bu karar değişiyor. Yükleme
# ekranında ne yazıyorsa o geçerli; buradaki liste yalnızca ikisini de diskte hazır tutuyor.
#
#   6.9"  1320x2868   iPhone 16/17 Pro Max
#   6.5"  1284x2778   iPhone 12-14 Pro Max
#   13"   2064x2752   iPad Pro 13" — yalnızca UIDeviceFamily 2 kalırsa gerekir
#
# Her yuva kendi klasörüne yazılıyor, bu bir düzen tercihi değil: Connect tek bir yanlış boyutta
# bütün yüklemeyi reddediyor ve "bir ya da daha fazla ekran görüntüsünün boyutu yanlış" diyor —
# yani dosyayı işaret ediyor, yanlış dosyayı seçmeyi kolaylaştıran klasörü değil. Yanlış seçim
# yapılamayan bir klasör, okunması gereken bir dosya adından iyidir.
IPHONE_SIZES = [
    ("6.9-inch", (1320, 2868)),
    ("6.5-inch", (1284, 2778)),
]

# 13" iPad, ve kaynağı ayrı: telefon yakalamasından üretilemez.
IPAD_SIZE = ("13-inch", (2064, 2752))


def font(size, bold=False):
    return ImageFont.truetype(LATIN, size, index=BOLD if bold else REGULAR)


# ── Marka işareti ────────────────────────────────────────────────────────────────────────────────

def route_mark(box, stroke=AMBER, dot=NOKTA):
    """
    Rota işareti: yükselen güzergâh ve varış noktası. Kırpılmış RGBA döner — sınırlayıcı kutusunun
    genişliği tam <paramref name="box"/> piksel, yani çağıran yer boşluğu kendisi ayarlıyor.

    Resources/AppIcon/appiconfg.svg içindeki yolun birebir aynısı, Pillow'la çizilmiş. SVG'yi
    dönüştürmek yerine çizmenin sebebi yalnızca bu makinede rsvg-convert olmaması değil: betiğin
    hiçbir harici araç kurulu olmadan çalışması, "panel üretilemedi" diye bir durumu ortadan
    kaldırıyor. Koordinatlar SVG'deki gibi 48x48 uzayında bırakıldı; ölçek burada uygulanıyor, öyle
    ki yol değişirse iki yerde aynı sayılar değişsin.

    Çizgi, eğri boyunca sık aralıklı dairelerin birleşimi olarak çiziliyor — Pillow'un kalın
    line() çağrısı değil. İlk sürüm line(joint="curve") kullanıyordu ve ardışık kalın parçaların
    birleştiği yerlerde çizgiyi dik kesen ince çentikler bırakıyordu; küçük ikonda görünmüyor,
    1024 piksellik afişte testere gibi duruyordu. Daire birleşimi hem çentiksiz hem de yuvarlak
    uçları bedavaya veriyor.
    """
    ss = 8                                        # süperörnekleme
    n = box * ss
    canvas = Image.new("RGBA", (n, n), (0, 0, 0, 0))
    draw = ImageDraw.Draw(canvas)

    k = n / 48.0

    def bezier(p0, p1, p2, p3):
        # Adım sayısı ölçekten geliyor: merkezler bir pikselden sıkışık olmalı, yoksa daireler
        # birleşmek yerine boncuk dizisi gibi durur.
        steps = max(64, int(k * 40))
        for i in range(steps + 1):
            t = i / steps
            u = 1 - t
            yield (
                (u ** 3 * p0[0] + 3 * u * u * t * p1[0] + 3 * u * t * t * p2[0] + t ** 3 * p3[0]) * k,
                (u ** 3 * p0[1] + 3 * u * u * t * p1[1] + 3 * u * t * t * p2[1] + t ** 3 * p3[1]) * k,
            )

    # M11 37 C 11 27 17 24 24 24 C 31 24 34 21 34 14
    points = list(bezier((11, 37), (11, 27), (17, 24), (24, 24)))
    points += list(bezier((24, 24), (31, 24), (34, 21), (34, 14)))

    r = 3.6 * k / 2                               # stroke-width 3.6, yani yarıçap yarısı
    for x, y in points:
        draw.ellipse([x - r, y - r, x + r, y + r], fill=stroke)

    # Varış noktası
    cx, cy, dr = 34 * k, 14 * k, 4.4 * k
    draw.ellipse([cx - dr, cy - dr, cx + dr, cy + dr], fill=dot)

    mark = canvas.crop(canvas.getbbox())
    return mark.resize((box, round(mark.height * box / mark.width)), Image.LANCZOS)


# ── Paneller ─────────────────────────────────────────────────────────────────────────────────────

def wrap(draw, text, fnt, width):
    """Elle sarma: metin zaten bilinçli satır sonları taşıyor, yalnızca uzun satırlar bölünüyor."""
    lines = []
    for para in text.split("\n"):
        line = ""
        for word in para.split(" "):
            probe = f"{line} {word}".strip()
            if draw.textlength(probe, font=fnt) <= width or not line:
                line = probe
            else:
                lines.append(line)
                line = word
        lines.append(line)
    return lines


def crop_to_content(shot, floor=0.80):
    """
    Ekrandaki son şeyin altındaki ölü boşluğu kırpar.

    Sürücü ekranlarının çoğu dolu, ama boş görev listesi ya da kısa bir görev detayı panelde bir
    şerit boşluk bırakıyor. Arka plan rengi sabit yazılmıyor, ekranın alt kenarındaki bir pikselden
    okunuyor: aynı betik hem açık hem koyu tema yakalamasıyla çalışsın diye.

    <paramref name="floor"/> kırpmanın fazla sıkı olmasını engelliyor; panel telefon biçiminde bir
    şey istiyor, afiş şeridi değil.

    **Yan kenarlar taranmıyor.** Cihazın yuvarlatılmış köşeleri, ekranın en altında bile arka
    plandan farklı birkaç piksel bırakıyor (kenar yumuşatma). Tam kenardan taranınca o piksel
    "içerik" sayılıyor ve kırpma hiç çalışmıyordu: iPad panellerinin üçü de ekranın yarısı kadar
    ölü boşlukla üretiliyordu, çünkü 2064 genişlikte köşe pikseli x=2023'te duruyor. Kenardan
    <c>EDGE</c> kadar içeriden başlamak köşeyi dışarıda bırakıyor; o şeritte gerçek içerik
    olmuyor, arayüzün kendi kenar boşluğu zaten daha geniş.
    """
    pixels = shot.load()
    width, height = shot.size

    edge = int(width * EDGE)
    background = pixels[edge, height - 2][:3]
    step = max(1, width // 120)

    last = int(height * floor)
    for y in range(height - 1, last, -1):
        row = (pixels[x, y][:3] for x in range(edge, width - edge, step))
        if any(sum(abs(c - b) for c, b in zip(px, background)) > 24 for px in row):
            last = y
            break

    return shot.crop((0, 0, width, min(height, last + int(height * 0.04))))


def panel(size, shot, headline, subline, scale=0.78):
    """Gerçek bir yakalamanın üstünde bir başlık, uygulamanın kendi zemininde."""
    width, height = size
    img = Image.new("RGB", size, GECE)
    draw = ImageDraw.Draw(img)

    # Gece zemininden sefer lacivertine yavaş bir geçiş: panel, mağaza ızgarasında düz bir lacivert
    # dikdörtgen olarak durmasın. Bulanıklaştırma yok — 2868 pikselde saniyeler yiyor.
    for y in range(height):
        t = 1 - (y / height)
        img.paste(
            tuple(int(g + (l - g) * t * 0.85) for g, l in zip(GECE, LACIVERT)),
            (0, y, width, y + 1))

    pad = int(width * 0.075)
    head_size = int(width * 0.070)
    sub_size = int(width * 0.032)

    head_font = font(head_size, bold=True)
    sub_font = font(sub_size)

    y = int(height * 0.055)

    for line in wrap(draw, headline, head_font, width - pad * 2):
        draw.text((pad, y), line, font=head_font, fill=BEYAZ)
        y += int(head_size * 1.16)

    y += int(head_size * 0.28)
    for line in wrap(draw, subline, sub_font, width - pad * 2):
        draw.text((pad, y), line, font=sub_font, fill=SOLUK)
        y += int(sub_size * 1.45)

    # Amber çizgi: markanın tek vurgusu, kutu çizmeden ayırıyor.
    y += int(sub_size * 0.9)
    rule_w = int(width * 0.13)
    draw.rectangle([pad, y, pad + rule_w, y + max(3, width // 340)], fill=AMBER)

    # Cihaz görüntüsü, kalan yere ölçeklenip alt kenardan taşıyor. Taşma bilinçli: tamamen içeride
    # duran bir telefon "telefon fotoğrafı" gibi okunuyor, kırpılanı ise ekranın panelden sonra da
    # devam ettiği gibi. Zaten geometrik olarak zorunlu: yakalama ile panel aynı en-boy oranında,
    # yani üstteki başlık kadar bir boşluk altta garanti.
    top = y + int(height * 0.045)
    shot = crop_to_content(shot)

    needed = int((height - top) * 1.06)
    target_w = min(int(width * (scale + 0.15)), int(needed * shot.width / shot.height))
    shot_r = shot.resize((target_w, int(shot.height * target_w / shot.width)), Image.LANCZOS)

    radius = int(target_w * 0.075)
    rounded = Image.new("L", shot_r.size, 0)
    ImageDraw.Draw(rounded).rounded_rectangle([0, 0, shot_r.size[0], shot_r.size[1]],
                                              radius=radius, fill=255)

    left = (width - target_w) // 2
    img.paste(shot_r, (left, top), rounded)

    # Saç teli çerçeve. Olmazsa açık temalı yakalama lacivert zeminden fazla kopuyor, koyu temalı
    # olan ise zemine karışıp cihaz olmaktan çıkıyor.
    ImageDraw.Draw(img).rounded_rectangle(
        [left, top, left + shot_r.size[0], top + shot_r.size[1]],
        radius=radius, outline=CERCEVE, width=max(2, width // 500))

    return img


def feature_graphic():
    """
    Play'in 1024x500 afişi. Yalnızca metin ve marka işareti: bu boyutta bir telefon görüntüsü
    okunmuyor, küçültülmüş bir ekran görüntüsü de gürültüden başka bir şey değil.
    """
    img = Image.new("RGB", (1024, 500), GECE)
    draw = ImageDraw.Draw(img)

    for x in range(1024):
        t = x / 1024
        draw.line([(x, 0), (x, 500)],
                  fill=tuple(int(g + (l - g) * (1 - t)) for g, l in zip(GECE, LACIVERT)))

    mark = route_mark(168)
    img.paste(mark, (112, 250 - mark.height // 2), mark)

    x = 336
    draw.text((x, 166), "Rota Sürücü", font=font(58, bold=True), fill=BEYAZ)
    draw.text((x, 244), "Günün işleri, tek ekranda.", font=font(27), fill=SOLUK)
    draw.text((x, 292), "Her yük, doğru rotada.", font=font(24, bold=True), fill=AMBER)

    return img


# İşaretin ikon tuvalindeki payı. Ölçülmüş bir sayı, seçilmiş değil: uygulamanın gerçekten
# derlenmiş ikonunda (bin/…/Rota.Mobile.app/appicon60x60@2x.png) işaretin sınırlayıcı kutusu
# tuvalin %62,5'ini kaplıyor ve ortalı duruyor. Mağaza ikonu ana ekrandaki ikondan ayrışmasın diye
# aynı oran burada da uygulanıyor — SVG'yi tuvale sığdırıp bırakmak, kenar boşluksuz ve gereğinden
# iri bir ikon üretiyordu.
ICON_MARK_RATIO = 0.625


def play_icon():
    """
    512x512, marka zeminine düzleştirilmiş.

    Play, tamamen opak olsa bile alfa kanalı taşıyan bir PNG'yi reddediyor; bu yüzden görüntü
    yalnızca dolu görünmüyor, gerçekten düzleştiriliyor.

    Uygulamanın kendi ikon SVG'sinden üretiliyor ki mağazadaki ikon ana ekrandakinden ayrışamasın.
    rsvg-convert kuruluysa SVG doğrudan dönüştürülüyor; değilse aynı yol Pillow'la çiziliyor. İki
    yol da aynı oranla yerleştiriliyor, yani hangisinin çalıştığı sonucu değiştirmiyor.
    """
    box = round(512 * ICON_MARK_RATIO)
    svg = os.path.join(ROOT, "src", "Rota.Mobile", "Resources", "AppIcon", "appiconfg.svg")
    png = os.path.join(PLAY, "_icon-raw.png")
    mark = None

    try:
        subprocess.run(["rsvg-convert", "-w", str(box * 2), "-h", str(box * 2), svg, "-o", png],
                       check=True, capture_output=True)
        rendered = Image.open(png).convert("RGBA")
        os.remove(png)
        rendered = rendered.crop(rendered.getbbox())
        mark = rendered.resize((box, round(rendered.height * box / rendered.width)), Image.LANCZOS)
    except (FileNotFoundError, subprocess.CalledProcessError):
        mark = route_mark(box)

    flat = Image.new("RGB", (512, 512), GECE)
    flat.paste(mark, ((512 - mark.width) // 2, (512 - mark.height) // 2), mark)
    return flat


# ── Denetim ──────────────────────────────────────────────────────────────────────────────────────

def check_glyphs():
    """
    Çizilecek her karakter, onu çizecek yazı tipinde var olmalı.

    Eksik glif bu boru hattının hiçbir yerinde hata değil: Pillow boş bir kutu çiziyor ve betik
    başarıyla bitiyor. Türkçede bu özellikle kolay kaçıyor — "ğ", "ş", "İ" bir kez tofu çıkarsa
    başlık ilk bakışta yine bitmiş görünüyor. Metni yazı tipinin cmap'ine karşı kontrol etmek hiçbir
    şeye mal olmuyor ve bunu yakalayabilecek tek şey bu.
    """
    try:
        from fontTools.ttLib import TTCollection, TTFont
    except ImportError:
        print("fontTools kurulu değil — glif kontrolü atlandı")
        return True

    def coverage(path, index):
        obj = TTCollection(path).fonts[index] if path.endswith(".ttc") else TTFont(path)
        covered = set()
        for table in obj["cmap"].tables:
            covered |= set(table.cmap.keys())
        return covered

    strings = [s for _, _, head, sub in PANELS for s in (head, sub)]
    strings += ["Rota Sürücü", "Günün işleri, tek ekranda.", "Her yük, doğru rotada."]

    ok = True
    for label, index in (("bold", BOLD), ("regular", REGULAR)):
        covered = coverage(LATIN, index)
        missing = {c for s in strings for c in s if c not in " \n" and ord(c) not in covered}
        if missing:
            ok = False
            shown = ", ".join(f"{c!r} U+{ord(c):04X}" for c in sorted(missing))
            print(f"{label}: eksik glif — {shown}")

    return ok


def main():
    if not check_glyphs():
        raise SystemExit("yazı tipinin çizemediği metin çizilmeyecek")

    os.makedirs(APPSTORE, exist_ok=True)
    os.makedirs(PLAY, exist_ok=True)

    written = 0
    missing = []

    def compose(size, source, out, scale=0.78):
        nonlocal written
        os.makedirs(os.path.dirname(out), exist_ok=True)
        # Açık RGB kaydı. Connect, her pikseli opak olsa bile alfa kanalı taşıyan bir ekran
        # görüntüsünü reddediyor ve bunu boyut hatası olarak bildiriyor — yani sizi yanlış
        # yerde arattırıyor.
        panel(size, Image.open(source).convert("RGB"), headline, subline, scale) \
            .convert("RGB").save(out)
        written += 1

    for index, (key, suffix, headline, subline) in enumerate(PANELS, start=1):
        name = slug(index, key)

        ios = os.path.join(SHOTS, f"tr-{suffix}.png")
        ipad = os.path.join(IPAD, f"tr-{suffix}.png")
        android = os.path.join(DROID, f"tr-{suffix}.png")
        android_tablet = os.path.join(DROID_TABLET, f"tr-{suffix}.png")

        # ── App Store iPhone ────────────────────────────────────────────────────────────────
        if os.path.exists(ios):
            for slot, size in IPHONE_SIZES:
                compose(size, ios, os.path.join(APPSTORE, slot, f"tr-{name}.png"))
        else:
            missing.append(os.path.relpath(ios, ROOT))

        # ── App Store iPad ──────────────────────────────────────────────────────────────────
        # Kaynağı yoksa panel üretilmiyor. iPhone karesini 2064x2752'ye esnetmek yükleyiciyi
        # geçer, incelemeyi geçmez — ve tam olarak Guideline 4.0'ın tarif ettiği şey olurdu.
        if os.path.exists(ipad):
            slot, size = IPAD_SIZE
            compose(size, ipad, os.path.join(APPSTORE, slot, f"tr-{name}.png"), scale=0.70)
        else:
            missing.append(os.path.relpath(ipad, ROOT))

        # ── Play telefon ────────────────────────────────────────────────────────────────────
        # Önce Android yakalaması: Play'de iOS durum çubuğu taşıyan bir panel yasak değil ama
        # yanlış cihazın fotoğrafı gibi duruyor. Yoksa iOS yakalaması — panel üretilememesindense
        # o iyi. Play telefon görüntülerinde en-boy oranı 2:1'i geçemiyor; 1080x2160 tam olarak o
        # ve ham bir iPhone yakalaması (2.17:1) Play'e hiç yüklenemiyor.
        phone_source = android if os.path.exists(android) else ios
        if os.path.exists(phone_source):
            compose((1080, 2160), phone_source,
                    os.path.join(PLAY, f"tr-phone-{name}.png"), scale=0.72)

        # ── Play tablet (isteğe bağlı) ──────────────────────────────────────────────────────
        # Play, tablet görüntüsü olmayan uygulamayı "tabletler için optimize edilmemiş" diye
        # işaretliyor. 1600x2560 hem 7" hem 10" yuvasını karşılıyor.
        tablet_source = android_tablet if os.path.exists(android_tablet) else ipad
        if os.path.exists(tablet_source):
            compose((1600, 2560), tablet_source,
                    os.path.join(PLAY, f"tr-tablet-{name}.png"), scale=0.70)

    feature_graphic().save(os.path.join(PLAY, "tr-feature.png"))
    play_icon().save(os.path.join(PLAY, "play-icon-512.png"))
    written += 2

    print(f"{written} dosya -> store/screenshots/{{appstore,play}}")

    if missing:
        print("\nEksik yakalama (o paneller üretilmedi):")
        for path in missing:
            print(f"  {path}")
        print("\nYakalama için: store/screenshots/README.md")


if __name__ == "__main__":
    main()
