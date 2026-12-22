#!/bin/bash
# Play'in arka plan konumu beyanı için istediği ham video kaydını alır.
#
#   ./store/record_location_video.sh [seri-no]
#
# Betik telefonu hazırlıyor, kaydı başlatıyor ve akışı kendisi sürüyor; ham dosya
# store/screenshots/video/raw.mp4 olarak iniyor. Üst bantlar ayrı adımda basılıyor:
#
#   python3 store/caption_video.py
#
# Neden iki adım: sahne süreleri çekimden çekime değişiyor. Tek betikte sabitlenmiş zaman damgaları,
# ikinci denemede sessizce kayıyor ve bant yanlış ekranın üstüne biniyor. Sahne sınırları çekimden
# sonra ölçülüp store/video-scenes.tsv içine yazılıyor.
#
# ── Önkoşullar ──
#   * Uygulama kurulu ve SÜRÜCÜ GİRİŞİ YAPILMIŞ olmalı. Betik oturuma dokunmuyor; parola çekime
#     girmesin diye giriş önceden ve elle yapılıyor.
#   * Öykünücü root kabul etmeli (google_apis imajı; Play Store imajında "adb root" çalışmıyor).
#   * Dokunma koordinatları 1080×2400 (Pixel 6) içindir. Başka bir cihazda çekiyorsanız önce
#     "adb shell uiautomator dump" ile düğme sınırlarını okuyun; yanlış koordinat sessizce
#     ıskalıyor ve kayıt hiçbir şey olmamış gibi devam ediyor.
set -euo pipefail

SERIAL="${1:-}"
ADB=(adb)
[ -n "$SERIAL" ] && ADB=(adb -s "$SERIAL")

PKG=com.mebasoft.rota
DIR="$(cd "$(dirname "$0")" && pwd)/screenshots/video"
RAW="$DIR/raw.mp4"
DEVICE_RAW=/sdcard/rota-location-raw.mp4

mkdir -p "$DIR"

# Root: izin ekranını oturumu bozmadan geri getirmenin tek yolu. "pm clear" de yapardı ama
# oturumu da siler — ve giriş tuşlaması kayda girmemeli, parola ekranda görünmemeli.
"${ADB[@]}" root >/dev/null 2>&1 || true
sleep 2
"${ADB[@]}" wait-for-device

# ── Açıklama ekranını geri getir ────────────────────────────────────────────────
#
# Belirgin açıklama YALNIZCA ilk kez çıkıyor (cevap Preferences'ta duruyor). Sıfırlanmadan çekilen
# kayıtta izin ekranı hiç görünmüyor — yani video, formun asıl istediği şeyi göstermiyor.
#
# Yalnızca iki anahtar siliniyor, dosyanın tamamı değil: aynı dosyada uygulamanın başka tercihleri
# de var ve hepsini silmek, kaydı "ilk açılış" hâline döndürüp oturumu da götürürdü.
#
# Dosya adı MAUI'nin "…microsoft.maui.essentials.preferences.xml" dosyası DEĞİL — o, SecureStorage'ın
# şifreli kutusu ve oturum jetonları orada duruyor. Preferences sade varsayılan dosyaya yazıyor.
PREFS=/data/data/$PKG/shared_prefs/${PKG}_preferences.xml
"${ADB[@]}" shell "[ -f $PREFS ] && sed -i '/rota-location-consent/d; /rota-location-background-asked/d' $PREFS" || true

# Verilmiş izinler de geri alınıyor: sistem diyaloğu ancak izin yokken çıkıyor ve videonun
# göstermesi gereken şey diyaloğun kendisi değil, ondan ÖNCE gelen açıklama.
for p in ACCESS_FINE_LOCATION ACCESS_COARSE_LOCATION ACCESS_BACKGROUND_LOCATION; do
  "${ADB[@]}" shell pm revoke $PKG android.permission.$p >/dev/null 2>&1 || true
done

# ── Gösteri modu ────────────────────────────────────────────────────────────────
#
# Saat 09.41, pil dolu, başka uygulamanın bildirim simgesi yok. Kendi bildirimimiz gölgede yine
# görünüyor — gizlenen yalnızca durum çubuğundaki yabancı simgeler, ki video Google'a gidiyor ve
# içinde başka uygulamaların adı olmamalı.
"${ADB[@]}" shell settings put global sysui_demo_allowed 1
demo() { "${ADB[@]}" shell am broadcast -a com.android.systemui.demo "$@" >/dev/null; }
demo -e command enter
demo -e command clock -e hhmm 0941
demo -e command battery -e level 100 -e plugged false
demo -e command network -e wifi show -e level 4
demo -e command network -e mobile show -e level 4
demo -e command notifications -e visible false

# Yabancı bildirimler erteleniyor. Gölge sahnesinde yalnızca uygulamanın kendi bildirimi kalmalı:
# "Ekran kilidi ayarlayın" gibi bir sistem uyarısı, mağazaya giden karede uygulamanın bildirimiyle
# yan yana duruyor ve hangisinin kime ait olduğu okunmuyor.
"${ADB[@]}" shell cmd notification list 2>/dev/null | grep -v "$PKG" | while read -r key; do
  [ -n "$key" ] && "${ADB[@]}" shell "cmd notification snooze --for 3600000 '$key'" >/dev/null 2>&1
done

"${ADB[@]}" shell am force-stop $PKG
"${ADB[@]}" shell rm -f $DEVICE_RAW

tap() { "${ADB[@]}" shell input tap "$1" "$2"; sleep "$3"; }

echo "Kayıt başlıyor (yaklaşık 75 saniye)."
"${ADB[@]}" shell screenrecord --bit-rate 12000000 --time-limit 180 $DEVICE_RAW &
RECORDER=$!
sleep 2

# ── Akış ────────────────────────────────────────────────────────────────────────
#
# Beklemeler cömert: kısa tutulduğunda dokunuş bir önceki ekranın üstüne düşüyor ve akış sessizce
# kayıyor. Ölü zaman zaten sahne kesitlerinde atılıyor — kayıt uzun, video kısa.
"${ADB[@]}" shell monkey -p $PKG -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1
sleep 16                                        # soğuk açılış + görev listesi + açıklama ekranı

"${ADB[@]}" shell input swipe 540 1600 540 1150 900   # açıklamayı yavaşça kaydır
sleep 3
"${ADB[@]}" shell input swipe 540 1600 540 1250 900
sleep 4

tap 540 2037 4                                  # "İzin ver" (açıklama)
tap 540 1502 4                                  # "Uygulamayı kullanırken" (konum)
tap 540 1343 5                                  # "İzin ver" (bildirim)
tap 350 1244 4                                  # "Her zaman izin ver" (Ayarlar)

"${ADB[@]}" shell input keyevent KEYCODE_BACK
sleep 6                                         # görev listesi

# Uygulama arka plana alınıyor: takibin ön planla sınırlı olmadığını gösteren kare bu.
"${ADB[@]}" shell input keyevent KEYCODE_HOME
sleep 4
"${ADB[@]}" shell cmd statusbar expand-notifications
sleep 7
"${ADB[@]}" shell cmd statusbar collapse
sleep 3

# SIGINT: screenrecord dosyayı ancak düzgün kapatıldığında sonlandırıyor. Süreci öldürmek
# oynatılamayan, moov atomu yazılmamış bir mp4 bırakıyor.
"${ADB[@]}" shell pkill -INT screenrecord || true
wait $RECORDER 2>/dev/null || true
sleep 3

"${ADB[@]}" pull $DEVICE_RAW "$RAW"
"${ADB[@]}" shell am broadcast -a com.android.systemui.demo -e command exit >/dev/null

echo
echo "Ham kayıt: $RAW"
ffprobe -v error -show_entries format=duration -of default=nw=1:nk=1 "$RAW" 2>/dev/null \
  | awk '{printf "Süre: %.1f sn\n", $1}'
echo "Sıradaki adım: sahne zamanlarını store/video-scenes.tsv içine yazıp"
echo "  python3 store/caption_video.py"
