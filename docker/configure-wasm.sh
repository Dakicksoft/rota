#!/bin/sh
# Blazor WASM uygulaması API adresini derlemeye gömülü appsettings.json'dan okur.
# ROTA_API_BASE_URL verildiğinde bu adres kapsayıcı açılırken değiştirilir; verilmezse
# imaj olduğu gibi çalışır.
set -eu

[ -n "${ROTA_API_BASE_URL:-}" ] || exit 0

CONFIG=/usr/share/nginx/html/appsettings.json
escaped=$(printf '%s' "$ROTA_API_BASE_URL" | sed 's/[&|\\]/\\&/g')
sed -i -E "s|(\"(ServiceBaseUrl\|ApiBaseUrl)\"[[:space:]]*:[[:space:]]*\")[^\"]*|\1${escaped}|" "$CONFIG"

# gzip_static önceden sıkıştırılmış kopyayı yeğler; kalırlarsa eski adres sunulurdu.
rm -f "$CONFIG.gz" "$CONFIG.br"
