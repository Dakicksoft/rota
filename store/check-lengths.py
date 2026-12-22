#!/usr/bin/env python3
"""
Her mağaza alanını, yanında yazan sınıra karşı ölçer.

    python3 store/check-lengths.py

Sınırlar listeleme dosyalarının kendi içinde duruyor — her alanın başlığında "(≤30)" gibi. Bu yüzden
betik kuralların ikinci bir kopyasını taşımıyor, belgeleri okuyor: kopyalardan biri güncellenip
diğeri unutulduğunda ortaya çıkan sessiz uyumsuzluk burada mümkün değil.

Elle göz kararı yapılmamasının sebebi, hatanın geç ve sessiz olması: App Store Connect ve Play
Console bir alanı ancak yapıştırdığınız anda kesiyor ya da reddediyor — yani siz dili değiştirip
sayfayı kaydırdıktan sonra. Türkçe metinde bu daha da kolay kaçıyor, çünkü "ğ", "ş", "İ" gibi
harfler ekranda bir yer kaplarken karakter sayısında da bir yer kaplıyor ve ikisi aynı hissi
vermiyor.

Her iki mağaza da bayt değil karakter sayıyor ve boşlukları da sayıyor. Python'ın str üzerindeki
len() değeri tam olarak bu ölçü. Normalleştirme uygulanmıyor: birleşen bir işaret mağazalar için de
ayrı bir karakter.
"""
from __future__ import annotations

import re
import sys
from pathlib import Path

STORE = Path(__file__).resolve().parent

# Alan başlığı -> ardından gelen blok. Sınır başlıktan okunuyor.
FIELD = re.compile(r"^\*\*(?P<name>[^*]+?)\*\*\s*\(\s*≤\s*(?P<limit>\d+)[^)]*\)\s*$", re.M)


def fields(path: Path):
    """Her '**Ad** (≤N)' başlığı ve ardındaki çitli blok için (başlık, sınır, gövde) döndürür."""
    text = path.read_text(encoding="utf-8")
    lines = text.splitlines()

    for match in FIELD.finditer(text):
        start = text[: match.start()].count("\n")

        # Başlıktan sonraki çitli blok. Aradaki boş satırlar normal.
        body, fence = [], False
        for line in lines[start + 1 :]:
            if line.startswith("```"):
                if fence:
                    break
                fence = True
                continue
            if fence:
                body.append(line)
            elif line.strip() and not line.startswith("**"):
                break                        # düzyazı, alan değil — atla

        if body:
            yield match.group("name").strip(), int(match.group("limit")), "\n".join(body).strip()


def review_notes() -> tuple[int, int]:
    """
    App Review Information → Notes alanı ve 4000 karakterlik sınırı.

    Listeleme alanı olmadığı için okunacak bir "(≤N)" başlığı yok — ve taşmaya en yatkın alan bu,
    çünkü inceleme her yeni soru sorduğunda büyüyen bir düzyazı. Sınırı aşan bir yapıştırma sessizce
    kesiliyor; kesilen de en sondaki cevap oluyor ve inceleyene cevapsız bırakılmış bir soru gibi
    görünüyor.

    Sayım, gönderim anında elle doldurulan demo hesabı ve cihaz listesini de içeriyor: o satırlar
    şu an yer tutucu, dolduğunda uzayacak. Kalan pay bu yüzden ekranda yazılıyor.

    Blok, dosyanın ilk çitinden değil **başlığından sonra** aranıyor. Öncesinde ilk çit alınıyordu ve
    belgeye araya bir örnek komut eklendiği anda ölçülen metin sessizce değişti: sayı 4000'in çok
    altında, "ok" yazıyordu ama ölçtüğü şey Notes alanı değildi. Sessizce yanlış ölçen bir denetim,
    hiç denetlememekten kötü — birincisine güvenilir.
    """
    path = STORE / "app-review-notes.md"
    if not path.exists():
        return 0, 0

    text = path.read_text(encoding="utf-8")
    heading = re.search(r"^##\s+Yapıştırılacak blok\s*$", text, re.M)
    match = re.search(r"```\n(.*?)\n```", text[heading.end():], re.S) if heading else None

    if not match:
        print("\napp-review-notes.md: '## Yapıştırılacak blok' başlığı ya da altındaki çitli blok yok")
        return 0, 1

    length = len(match.group(1))
    over = length > 4000
    print(f"\napp-review-notes.md\n  {'FAIL' if over else 'ok  '}  {length:>5}/4000  "
          f"App Review notları{'' if over else f'  (demo hesabı ve cihaz listesi için {4000 - length} karakter kaldı)'}")
    return 1, int(over)


def main() -> int:
    failures = 0
    checked = 0

    for name in ("app-store-listing.md", "google-play-listing.md", "play-background-location.md"):
        path = STORE / name
        if not path.exists():
            print(f"eksik: {name}", file=sys.stderr)
            failures += 1
            continue

        print(f"\n{name}")
        for heading, limit, body in fields(path):
            length = len(body)
            checked += 1
            over = length > limit
            failures += over
            mark = "FAIL" if over else "ok  "
            room = "" if over else f"  ({limit - length} kaldı)"
            print(f"  {mark}  {length:>5}/{limit:<5} {heading}{room}")

    notes_checked, notes_failed = review_notes()
    checked += notes_checked
    failures += notes_failed

    print(f"\n{checked} alan ölçüldü, {failures} tanesi sınırın üstünde")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
