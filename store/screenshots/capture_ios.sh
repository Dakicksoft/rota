#!/bin/bash
# iOS setinden tek bir ekranı yakalar.
#
#   ./capture_ios.sh <udid> <anahtar> [iphone|ipad]
#   anahtar: 01-list | 02-detail | 03-scan | 04-proof | 05-chat
#
# Cihaz sınıfı hem hedef klasörü hem beklenen boyutu belirliyor. iPad seti ayrı ve zorunlu:
# uygulama UIDeviceFamily 1 ve 2 bildiriyor, yani Connect 13" görüntü istiyor ve inceleme
# uygulamayı iPad'de açıyor.
#
# Dokunuşlar burada değil. simctl dokunamıyor; ekranlar arası gezinme dışarıdan yürütülüyor ve bu
# betik yalnızca kesin olan kısmı yapıyor: durum çubuğu, boyut denetimi ve dosyayı yazmak. Böylece
# bir ekran, uygulamayı yeniden kurmadan tek başına yeniden çekilebiliyor — ki bu önemli, çünkü
# temiz kurulumdan sonraki ilk açılışta konum izni diyaloğu tam da fotoğraflamak istediğiniz şeyin
# üstüne geliyor.
#
# Durum çubuğu her seferinde yeniden uygulanıyor. Bu ayar açılış başına: her yeniden başlatma onu
# sessizce düşürüyor ve sonuçta üç panelde 9:41, birinde Mac'in saati yazan bir set çıkıyor.
set -euo pipefail

UDID="${1:?udid — 'xcrun simctl list devices booted' ile bulunur}"
KEY="${2:?anahtar: 01-list|02-detail|03-scan|04-proof|05-chat}"
CLASS="${3:-iphone}"

case "$CLASS" in
  iphone) DIRNAME="ios-iphone"; WANT_W=1320; WANT_H=2868; DEVICE="iPhone 17 Pro Max" ;;
  ipad)   DIRNAME="ipad";       WANT_W=2064; WANT_H=2752; DEVICE="iPad Pro 13-inch" ;;
  *) echo "cihaz sınıfı iphone ya da ipad olmalı: $CLASS" >&2; exit 2 ;;
esac

DIR="$(cd "$(dirname "$0")" && pwd)/$DIRNAME"
OUT="$DIR/tr-$KEY.png"

mkdir -p "$DIR"

# Şebeke ve pil dolu gösteriliyor: sürücü uygulamasının mağaza panelinde "%9 pil, kapsama yok" gibi
# bir ayrıntı, anlatılan şeyle (saha güvenilirliği) çelişir ve bakan kişi bunu fark etmeden hisseder.
xcrun simctl status_bar "$UDID" override \
  --time "9:41" \
  --dataNetwork wifi --wifiMode active --wifiBars 3 \
  --cellularMode active --cellularBars 4 \
  --batteryState charged --batteryLevel 100

# simctl var olan dosyanın üstüne yazmayı reddediyor ve reddi "Operation not permitted" diye
# bildiriyor — dosyanın orada olmasıyla ilgili hiçbir şey söylemeden.
rm -f "$OUT"
xcrun simctl io "$UDID" screenshot "$OUT" >/dev/null

WIDTH=$(sips -g pixelWidth "$OUT" | tail -1 | awk '{print $2}')
HEIGHT=$(sips -g pixelHeight "$OUT" | tail -1 | awk '{print $2}')

# Beklenen boyutlar, App Store yuvalarının doğal cihaz boyutları. Başka bir şey çıkıyorsa yakalama
# yanlış öykünücüden geliyordur; karışık boyutlu bir set yakalama anında değil, yükleme anında
# reddediliyor — yani saatler sonra.
if [ "$WIDTH" != "$WANT_W" ] || [ "$HEIGHT" != "$WANT_H" ]; then
  echo "yanlış boyut: ${WIDTH}x${HEIGHT} (beklenen ${WANT_W}x${WANT_H} — bu bir $DEVICE mi?)" >&2
  exit 1
fi

echo "$DIRNAME/tr-$KEY  ${WIDTH}x${HEIGHT}"
