#!/bin/bash
# Android setinden tek bir ekranı yakalar.
#
#   ./capture_android.sh <anahtar> [seri-no]
#   anahtar: 01-list | 02-detail | 03-scan | 04-proof
#
# İsteğe bağlı: Play panelleri bu klasör boşsa iOS yakalamalarından üretiliyor. Play, iOS durum
# çubuğu taşıyan bir paneli reddetmiyor — ama sürücü uygulamasını Android telefonuna kuracak olan
# kişi, baktığı ekranın kendi telefonuna benzemediğini fark ediyor. Android seti varsa
# make_marketing.py Play panellerini ondan üretir.
#
# Sürücü uygulaması esnek düzenli; yakalama boyutu cihazdan cihaza değişir ve sorun değil, çünkü
# panel zaten 1080x2160'a yeniden ölçekliyor. Yine de tek bir cihazda kalın: iki farklı ekran
# oranından gelen kareler aynı sette yan yana konduğunda, aynı uygulamanın görüntüsü gibi durmuyor.
set -euo pipefail

KEY="${1:?anahtar: 01-list|02-detail|03-scan|04-proof}"
SERIAL="${2:-}"

DIR="$(cd "$(dirname "$0")" && pwd)/android-phone"
OUT="$DIR/tr-$KEY.png"

ADB=(adb)
[ -n "$SERIAL" ] && ADB=(adb -s "$SERIAL")

mkdir -p "$DIR"

# Gösteri modu: saat 09:41, pil dolu, bildirim simgeleri gizli. Sürücü telefonunda biriken
# bildirimler paneli okunmaz hâle getiriyor ve mağaza görüntüsüne başka uygulamaların adını sokuyor.
"${ADB[@]}" shell settings put global sysui_demo_allowed 1
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command enter >/dev/null
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command clock -e hhmm 0941 >/dev/null
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command battery -e level 100 -e plugged false >/dev/null
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command network -e wifi show -e level 4 >/dev/null
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command network -e mobile show -e level 4 >/dev/null
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command notifications -e visible false >/dev/null

"${ADB[@]}" exec-out screencap -p > "$OUT"

python3 - "$OUT" <<'PY'
import sys
from PIL import Image
path = sys.argv[1]
w, h = Image.open(path).size
print(f"tr/{path.split('tr-')[-1][:-4]}  {w}x{h}  (oran {h/w:.2f}:1)")
PY

echo "Gösteri modundan çıkmak için: adb shell am broadcast -a com.android.systemui.demo -e command exit"
