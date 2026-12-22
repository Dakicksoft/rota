#!/usr/bin/env python3
"""
Ham ekran kaydını, üstünde iki dilli üst bant taşıyan tek bir videoya çevirir.

    python3 store/caption_video.py

Girdi   : store/screenshots/video/raw.mp4  (record_location_video.sh indiriyor)
Sahneler: store/video-scenes.tsv           (başlangıç, bitiş, Türkçe, İngilizce)
Çıktı   : store/screenshots/video/rota-arka-plan-konumu.mp4

**Bant videonun üstüne binmiyor, üstüne ekleniyor.** Kare yükseltilip boşluğa yazılıyor; çünkü
Google'ın bu videoda görmesi gereken şey açıklama ekranının metni ve onun bir köşesini kapatan bir
bant, videoyu tam da kanıtlaması gereken yerde eksik bırakır.

İngilizce satır, kaydın Türkçe olmasına rağmen duruyor: politikayı inceleyen ekip metni İngilizce
okuyor ve ekrandaki Türkçe arayüzün ne dediğini başka türlü bilemiyor.

ffmpeg'in drawtext süzgeci burada yok (Homebrew derlemesi libfreetype'sız geliyor), bu yüzden bant
Pillow ile PNG olarak çiziliyor. Yan faydası: yazı tipi uygulamanın kendi Open Sans'ı, yani banttaki
harfler ekrandakiyle aynı.
"""
from __future__ import annotations

import csv
import json
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parent.parent
VIDEO_DIR = ROOT / "store" / "screenshots" / "video"
RAW = VIDEO_DIR / "raw.mp4"
SCENES = ROOT / "store" / "video-scenes.tsv"
OUT = VIDEO_DIR / "rota-arka-plan-konumu.mp4"

FONT_DIR = ROOT / "src" / "Rota.Mobile" / "Resources" / "Fonts"
FONT_TR = FONT_DIR / "OpenSans-Semibold.ttf"
FONT_EN = FONT_DIR / "OpenSans-Regular.ttf"

# Uygulamanın kendi renkleri (Resources/Styles/Colors.xaml): bant ekranın devamı gibi dursun.
NAVY = (12, 35, 64)
ACCENT = (245, 158, 11)
WHITE = (255, 255, 255)
MUTED = (150, 173, 204)

PAD_X = 56
PAD_Y = 26
ACCENT_W = 10

TR_SIZE, TR_LEAD = 48, 60
EN_SIZE, EN_LEAD = 36, 46
GAP = 14              # Türkçe bloğu ile İngilizce blok arası


def run(*args: str) -> str:
    return subprocess.run(args, check=True, capture_output=True, text=True).stdout


def probe_size(path: Path) -> tuple[int, int]:
    out = run("ffprobe", "-v", "error", "-select_streams", "v:0",
              "-show_entries", "stream=width,height", "-of", "json", str(path))
    stream = json.loads(out)["streams"][0]
    return int(stream["width"]), int(stream["height"])


def wrap(draw: ImageDraw.ImageDraw, text: str, font: ImageFont.FreeTypeFont, width: int) -> list[str]:
    """Sözcük sözcük sarar. Türkçe metin İngilizcesinden uzun oluyor; sabit bir kesme noktası
    çoğu sahnede ya erken kırpar ya da taşırır."""
    lines: list[str] = []
    line = ""
    for word in text.split():
        probe = f"{line} {word}".strip()
        if draw.textlength(probe, font=font) <= width:
            line = probe
        else:
            if line:
                lines.append(line)
            line = word
    if line:
        lines.append(line)
    return lines


def lines(tr: str, en: str, width: int) -> tuple[list[str], list[str], int]:
    """Sarılmış satırlar ve kapladıkları yükseklik."""
    scratch = ImageDraw.Draw(Image.new("RGB", (1, 1)))
    font_tr = ImageFont.truetype(str(FONT_TR), TR_SIZE)
    font_en = ImageFont.truetype(str(FONT_EN), EN_SIZE)
    inner = width - PAD_X * 2

    tr_lines = wrap(scratch, tr, font_tr, inner)
    en_lines = wrap(scratch, en, font_en, inner)

    return tr_lines, en_lines, len(tr_lines) * TR_LEAD + GAP + len(en_lines) * EN_LEAD


def band_height(rows: list[tuple[float, float, str, str]], width: int) -> int:
    """
    Bütün sahneler için tek bir bant yüksekliği: en uzun altyazıyı sığdıran.

    <para>Sahne başına ayrı yükseklik daha derli toplu olurdu ama kesitler birleştirilirken
    hepsinin aynı boyda olması gerekiyor. Sabit bir yükseklik ise (denendi) uzun altyazının son
    satırını sessizce kesiyordu — bandın kırptığı cümle, videonun kanıtlaması gereken cümlenin
    kendisi olabiliyor.</para>
    """
    tallest = max(lines(tr, en, width)[2] for _, _, tr, en in rows)
    height = tallest + PAD_Y * 2
    return height + (height % 2)          # H.264 çift yükseklik istiyor


def band(tr: str, en: str, width: int, height: int) -> Image.Image:
    img = Image.new("RGB", (width, height), NAVY)
    draw = ImageDraw.Draw(img)
    draw.rectangle([0, 0, ACCENT_W, height], fill=ACCENT)

    font_tr = ImageFont.truetype(str(FONT_TR), TR_SIZE)
    font_en = ImageFont.truetype(str(FONT_EN), EN_SIZE)

    tr_lines, en_lines, block = lines(tr, en, width)
    y = (height - block) // 2

    for line in tr_lines:
        draw.text((PAD_X, y), line, font=font_tr, fill=WHITE)
        y += TR_LEAD
    y += GAP
    for line in en_lines:
        draw.text((PAD_X, y), line, font=font_en, fill=MUTED)
        y += EN_LEAD

    return img


def scenes() -> list[tuple[float, float, str, str]]:
    rows: list[tuple[float, float, str, str]] = []
    with SCENES.open(encoding="utf-8") as handle:
        for row in csv.reader(handle, delimiter="\t"):
            if not row or row[0].startswith("#"):
                continue
            start, end, tr, en = row[0], row[1], row[2], row[3]
            rows.append((float(start), float(end), tr.strip(), en.strip()))
    return rows


def main() -> int:
    for path in (RAW, SCENES):
        if not path.exists():
            print(f"eksik: {path.relative_to(ROOT)}", file=sys.stderr)
            return 1

    width, height = probe_size(RAW)
    rows = scenes()
    band_h = band_height(rows, width)
    work = Path(tempfile.mkdtemp(prefix="rota-video-"))

    try:
        segments = []
        for index, (start, end, tr, en) in enumerate(rows):
            overlay = work / f"band-{index}.png"
            band(tr, en, width, band_h).save(overlay)

            segment = work / f"seg-{index}.mp4"
            # Kesme ÇIKIŞ tarafında: -ss ve -t, girdilerden ve süzgeçten sonra geliyor.
            #
            # Öbür iki yol da denendi ve ikisi de sessizce yanlış süre üretti. -ss girdiden önce
            # verildiğinde ekran kaydının seyrek anahtar karelerine geri düşüyor (üç saniyelik
            # kesit beş buçuk saniye); süzgeçteki trim ise değişken kare hızlı kaydın zaman
            # damgalarıyla aynı şekilde yanılıyor. Yanlışın belirtisi videonun içeriği değil
            # yalnızca uzunluğu olduğu için, ölçmeden fark edilmiyor.
            #
            # fps=30 zincirde kalıyor: kayıt değişken kare hızlı ve çıkıştaki "-r 30" onu yeniden
            # yorumlayıp süreyi uzatıyor; süzgeç kare çoğaltıp düşürerek gerçek süreyi koruyor.
            subprocess.run([
                "ffmpeg", "-y", "-v", "error",
                "-i", str(RAW),
                "-i", str(overlay),
                "-filter_complex",
                f"[0:v]fps=30,pad={width}:{height + band_h}:0:{band_h}:color=0x0C2340[p];"
                f"[p][1:v]overlay=0:0[v]",
                "-map", "[v]", "-an",
                "-ss", f"{start}", "-t", f"{end - start}",
                "-c:v", "libx264", "-preset", "slow", "-crf", "20", "-pix_fmt", "yuv420p",
                str(segment),
            ], check=True, capture_output=True, text=True)
            segments.append(segment)
            print(f"sahne {index + 1}: {end - start:>5.1f} sn  {tr[:56]}")

        listing = work / "segments.txt"
        listing.write_text("".join(f"file '{s}'\n" for s in segments), encoding="utf-8")

        VIDEO_DIR.mkdir(parents=True, exist_ok=True)
        subprocess.run([
            "ffmpeg", "-y", "-v", "error",
            "-f", "concat", "-safe", "0", "-i", str(listing),
            "-c", "copy", "-movflags", "+faststart",
            str(OUT),
        ], check=True, capture_output=True, text=True)
    finally:
        shutil.rmtree(work, ignore_errors=True)

    duration = float(run("ffprobe", "-v", "error", "-show_entries", "format=duration",
                         "-of", "default=nw=1:nk=1", str(OUT)).strip())
    size = OUT.stat().st_size / 1_000_000
    print(f"\n{OUT.relative_to(ROOT)}  {width}x{height + band_h}  {duration:.1f} sn  {size:.1f} MB")

    # Play'in kendi notu "30 saniye veya daha kısa olması önerilir" diyor. Zorunlu değil, ama
    # uzayan video izlenmeden geçiliyor ve beyanın kanıtı da onunla birlikte geçiliyor.
    if duration > 30:
        print(f"UYARI: {duration:.1f} sn — 30 saniyenin üstünde. Sahne süreleri kısaltılmalı.")

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
