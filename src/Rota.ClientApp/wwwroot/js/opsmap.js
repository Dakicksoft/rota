// Canlı operasyon haritası — Leaflet (OpenStreetMap) + SignalR (OperationsHub).
// Blazor JS-interop üzerinden çağrılır (LiveMap.razor). Harita ve gerçek-zamanlı
// sürücü marker güncellemeleri tamamen JS'te; cookie kimliği tarayıcı tarafından taşınır.
//
// Leaflet ve SignalR istemcisi ilk `init` çağrısında yükleniyor — host sayfa (index.html) yalnızca
// bu küçük dosyayı alıyor, ~210 KB'lık harita yığını yalnızca canlı harita ekranı açıldığında iniyor.
//
// Dosyalar wwwroot/lib altından, kendi sunucumuzdan geliyor. Önceden unpkg ve cdnjs'ten
// iniyorlardı ve CDN'e erişilemeyen her durumda — kısıtlı kurumsal ağ, kesinti, katı bir CSP —
// harita sessizce boş kalıyordu. Yerel kopya bu bağımlılığı tamamen kaldırıyor; SRI de gereksiz
// hâle geliyor, çünkü dosyalar uygulamanın kendisiyle aynı kaynaktan ve aynı sürümle geliyor.
//
// Sürüm yükseltmesi artık elle: dosyaları değiştirip sürümü buraya yazın.
//   Leaflet 1.9.4 · @microsoft/signalr 8.0.7
//
// Prod CSP notu: yalnızca img-src'e tile sunucusu (*.tile.openstreetmap.org) ve connect-src'e
// hub adresi gerekiyor. script-src'e dış alan adı eklemeye artık gerek yok.
window.opsMap = (function () {
    let map = null;
    let markers = {};
    // Araçlar ayrı bir sözlükte: sürücü telefonundan ve araçtaki telematik cihazından gelen
    // iki farklı gerçek. Aynı kaba koymak, sürücü araçtan indiğinde hangi noktanın kimi
    // gösterdiğini belirsizleştirirdi — ve kimlikler çakışabilirdi.
    let vehicles = {};
    let connection = null;
    let depsLoad = null;
    let stateCallback = null;
    let freshnessTimer = null;
    let track = null;
    let trackDriverId = null;
    // Planlanan sefer rotası — geçmiş izden ayrı katman (bkz. showRoute).
    let routeLayer = null;

    // Mobil uygulama 30 saniyede bir bildiriyor; beş dakika, on kaçırılmış tur demek.
    // Bu eşiğin altındaki sessizlik şebeke dalgalanması olabilir, üstü değil.
    const STALE_AFTER_MS = 5 * 60 * 1000;
    const STALE_OPACITY = 0.45;

    // Göreli yollar: uygulama bir alt yolda barındırılırsa index.html'deki <base> ile
    // birlikte doğru çözülüyorlar. Kök-mutlak ("/lib/...") yazmak o kurulumu bozardı.
    const DEPS = {
        leafletCss: 'lib/leaflet/leaflet.css',
        leafletJs: 'lib/leaflet/leaflet.js',
        signalR: 'lib/signalr/signalr.min.js',
    };

    function loadStyle(url) {
        if (document.querySelector(`link[href="${url}"]`)) return Promise.resolve();
        return new Promise((resolve, reject) => {
            const link = document.createElement('link');
            link.rel = 'stylesheet';
            link.href = url;
            link.onload = resolve;
            link.onerror = () => reject(new Error(`Yüklenemedi: ${url}`));
            document.head.appendChild(link);
        });
    }

    function loadScript(url) {
        if (document.querySelector(`script[src="${url}"]`)) return Promise.resolve();
        return new Promise((resolve, reject) => {
            const script = document.createElement('script');
            script.src = url;
            script.async = false;
            script.onload = resolve;
            script.onerror = () => reject(new Error(`Yüklenemedi: ${url}`));
            document.head.appendChild(script);
        });
    }

    function loadDeps() {
        // Leaflet ve SignalR birbirinden bağımsız — paralel inerler.
        depsLoad ??= Promise.all([
            loadStyle(DEPS.leafletCss).then(() => loadScript(DEPS.leafletJs)),
            loadScript(DEPS.signalR),
        ]);
        return depsLoad;
    }

    // camelCase / PascalCase serileştirmeye dayanıklı alan seçici.
    function pick(obj, camel, pascal) {
        if (obj == null) return undefined;
        return obj[camel] !== undefined ? obj[camel] : obj[pascal];
    }

    /**
     * Sunucudan gelen zamanı epoch-ms'e çevirir.
     *
     * Sürücü listesindeki `locationUpdatedAt` sütunu Postgres'te `timestamp without time zone`
     * ve Npgsql'in eski davranışı açık: değer UTC olduğu hâlde JSON'a sonek olmadan çıkıyor.
     * `new Date('2026-08-13T12:34:56')` bunu yerel saat sayar; UTC+3'te aynı an üç saat
     * geriye düşer ve her marker olduğundan üç saat yaşlı görünür — yani hepsi kalıcı olarak
     * bayat. Gösterge çalışıyor gibi durur, ayırt etmeyi bırakır. SignalR olayındaki `At` ise
     * bellekte üretildiği için `Z` ile geliyor; iki biçim de buradan geçiyor.
     */
    function parseUtc(value) {
        if (value == null) return null;
        if (typeof value === 'number') return value;

        const text = String(value);
        const hasZone = /(Z|[+-]\d{2}:?\d{2})$/.test(text);
        const ms = Date.parse(hasZone ? text : text + 'Z');
        return Number.isNaN(ms) ? null : ms;
    }

    function ageText(ms) {
        const minutes = Math.floor(ms / 60000);
        if (minutes < 60) return minutes + ' dk önce';

        const hours = Math.floor(minutes / 60);
        return hours < 24 ? hours + ' sa önce' : Math.floor(hours / 24) + ' gün önce';
    }

    function clockText(epochMs) {
        const d = new Date(epochMs);
        return String(d.getHours()).padStart(2, '0') + ':' + String(d.getMinutes()).padStart(2, '0');
    }

    // Sürücü pin'i (L.Marker) setOpacity anlıyor, araç noktası (L.CircleMarker) anlamıyor —
    // onda solukluk stil üzerinden veriliyor. Tek çağrı noktası olsun diye burada ayrılıyor.
    function setMarkerOpacity(marker, opacity) {
        if (typeof marker.setOpacity === 'function') marker.setOpacity(opacity);
        else marker.setStyle({ opacity: opacity, fillOpacity: opacity * 0.9 });
    }

    // Etiket ve solukluk tek yerden kuruluyor: aynı kural hem konum geldiğinde hem de
    // aşağıdaki zamanlayıcının her turunda işlemeli.
    function applyFreshness(marker) {
        const label = marker._rotaLabel;
        const at = marker._rotaUpdatedAt;

        if (at == null) {
            // Zaman damgası yoksa tazelik iddia edilmiyor. Soluk göstermek de yanlış olurdu:
            // bilinmeyen ile bayat aynı şey değil.
            setMarkerOpacity(marker, 1);
            marker.setTooltipContent(label || '');
            return;
        }

        const age = Date.now() - at;
        const stale = age > STALE_AFTER_MS;
        const parts = [clockText(at)];
        if (stale) parts.push(ageText(age));

        setMarkerOpacity(marker, stale ? STALE_OPACITY : 1);
        marker.setTooltipContent((label ? label + ' · ' : '') + parts.join(' · '));
    }

    function startFreshnessTimer() {
        stopFreshnessTimer();

        // Dakikada bir: marker zaman geçtikçe solmalı. Yoksa sayfanın açıldığı andaki
        // tazelik izlenimi ekranda süresiz kalır ve gösterge yalnızca yenilemede doğru olurdu.
        freshnessTimer = setInterval(function () {
            Object.keys(markers).forEach(function (id) { applyFreshness(markers[id]); });
            Object.keys(vehicles).forEach(function (id) { applyFreshness(vehicles[id]); });
        }, 60000);
    }

    function stopFreshnessTimer() {
        if (freshnessTimer) { clearInterval(freshnessTimer); freshnessTimer = null; }
    }

    // Bağlantı durumu tek kanaldan Blazor'a bildiriliyor. Rozetin kendi başına "Canlı"
    // yazması, hub hiç bağlanmasa da yeşil kalması demekti — dispeç donmuş bir haritaya
    // canlı diye bakıyordu.
    function report(state) {
        if (!stateCallback) return;
        try {
            stateCallback.invokeMethodAsync('OnConnectionState', state);
        } catch (e) {
            // Sayfa kapanırken .NET referansı ölmüş olabilir; durum bildirmenin bir anlamı kalmaz.
            stateCallback = null;
        }
    }

    function reportDrivers() {
        if (!stateCallback) return;
        try {
            stateCallback.invokeMethodAsync('OnDriversPresent', Object.keys(markers).length > 0);
        } catch (e) {
            stateCallback = null;
        }
    }

    // İz verisini JS çekmiyor: sorgu kimlik doğrulamalı ve Blazor tarafındaki HttpClient
    // zaten çerezi taşıyor. Burada yalnızca "hangi sürücüye tıklandı" bildiriliyor.
    function reportSelected(id) {
        if (!stateCallback) return;
        try {
            stateCallback.invokeMethodAsync('OnDriverSelected', id == null ? null : String(id));
        } catch (e) {
            stateCallback = null;
        }
    }

    // Başarıyı döndürüyor: sessizce boş kalan bir harita alanı, kullanıcıya hiçbir şey söylemiyordu.
    async function init(elementId, centerLng, centerLat, zoom) {
        try {
            await loadDeps();
        } catch (e) {
            // Ağ/CDN hatasında Blazor tarafı patlamasın — harita alanı boş kalır, sebebi konsolda.
            console.error('[opsMap] harita kütüphaneleri yüklenemedi:', e);
            return false;
        }

        if (map) dispose();

        const element = document.getElementById(elementId);
        if (!element) return false;

        map = L.map(elementId).setView([centerLat, centerLng], zoom || 11);
        L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', {
            maxZoom: 19,
            attribution: '© OpenStreetMap katkıcıları'
        }).addTo(map);
        markers = {};
        startFreshnessTimer();
        return true;
    }

    function setDriver(id, lng, lat, label, updatedAt) {
        if (!map || lng == null || lat == null) return;

        let marker = markers[id];
        if (marker) {
            marker.setLatLng([lat, lng]);
        } else {
            marker = L.marker([lat, lng]).addTo(map);
            // Tooltip koşulsuz bağlanıyor: etiket sonradan (canlı olayla) gelse de
            // setTooltipContent'in tutunacağı bir tooltip olmalı.
            marker.bindTooltip('', { permanent: false, direction: 'top' });

            // Tıklama izi açıp kapatıyor. Aynı marker'a ikinci tıklama kapatıyor:
            // izi kaldırmanın başka yolu olmasa, harita birkaç tıklamada okunaksızlaşırdı.
            marker.on('click', function () {
                reportSelected(trackDriverId === String(id) ? null : id);
            });

            markers[id] = marker;
        }

        // İkisi de yalnızca geldiğinde yazılıyor: adı taşımayan bir güncelleme,
        // marker'ın önceden bilinen adını silmemeli.
        if (label) marker._rotaLabel = String(label);

        const at = parseUtc(updatedAt);
        if (at != null) marker._rotaUpdatedAt = at;

        applyFreshness(marker);
    }

    function removeDriver(id) {
        if (markers[id]) { map.removeLayer(markers[id]); delete markers[id]; }
    }

    // ── Araçlar (telematik) ─────────────────────────────────────────────────────
    // Sürücü işaretçisinden görsel olarak ayrı: pin yerine kare bir nokta. Aynı simgeyi
    // kullanmak, haritadaki iki farklı veri kaynağını tek şeymiş gibi gösterirdi.

    function setVehicle(id, lng, lat, label, updatedAt) {
        if (!map || lng == null || lat == null) return;

        let marker = vehicles[id];
        if (marker) {
            marker.setLatLng([lat, lng]);
        } else {
            marker = L.circleMarker([lat, lng], {
                radius: 6, color: '#5A6B82', fillColor: '#5A6B82', fillOpacity: 0.9, weight: 2,
            }).addTo(map);
            marker.bindTooltip('', { permanent: false, direction: 'top' });
            vehicles[id] = marker;
        }

        if (label) marker._rotaLabel = String(label);

        const at = parseUtc(updatedAt);
        if (at != null) marker._rotaUpdatedAt = at;

        applyFreshness(marker);
    }

    function retainVehicles(ids) {
        const keep = new Set((ids || []).map(String));

        Object.keys(vehicles).forEach(function (id) {
            if (keep.has(String(id))) return;
            map.removeLayer(vehicles[id]);
            delete vehicles[id];
        });

        return Object.keys(vehicles).length;
    }

    // Listede olmayan marker'ları kaldırır. Pasife alınan, silinen ya da konumu düşen bir
    // sürücünün noktası haritada süresiz kalıyordu: removeDriver tanımlıydı ama hiçbir yerden
    // çağrılmıyordu, temizlenmesinin tek yolu sayfayı yenilemekti.
    function retainDrivers(ids) {
        const keep = new Set((ids || []).map(String));

        Object.keys(markers).forEach(function (id) {
            if (!keep.has(String(id))) removeDriver(id);
        });

        // Marker'ı kalkan sürücünün izi ortada kalmamalı — sahibi olmayan bir çizgi,
        // kapatmanın da yolu olmadığı için haritada takılı kalırdı.
        if (trackDriverId && !keep.has(trackDriverId)) hideTrack();

        return Object.keys(markers).length;
    }

    // İlk yüklemeden sonra bir kez çağrılıyor. Sabit İstanbul görünümü, başka şehirdeki bir
    // sürücüyü ekranın dışında bırakıyordu ve kullanıcının onu bulmasının bir yolu yoktu.
    //
    // Canlı güncellemelerde tekrarlanmıyor: haritayı inceleyen dispeçin görüntüsünü her
    // konum bildiriminde kaydırmak, ekranı kullanılamaz hâle getirirdi.
    //
    // maxZoom sınırı tek sürücü içindir — sıfır alanlı bir sınırlayıcı kutu, haritayı
    // sokak seviyesine kadar yakınlaştırıp çevreyi görünmez yapardı.
    function fitToDrivers(maxZoom) {
        if (!map) return false;

        // Araçlar da hesaba katılıyor: yalnızca sürücülere daraltmak, telematikten gelen
        // bir aracı ilk açılışta ekranın dışında bırakırdı.
        const layers = Object.keys(markers).map(function (id) { return markers[id]; })
            .concat(Object.keys(vehicles).map(function (id) { return vehicles[id]; }));

        if (layers.length === 0) return false;

        map.fitBounds(L.featureGroup(layers).getBounds(), {
            padding: [40, 40],
            maxZoom: maxZoom || 13,
        });
        return true;
    }

    /**
     * Bir sürücünün geçmiş izini çizer. `points` sunucudan eskiden yeniye geliyor.
     *
     * Tek seferde tek iz gösteriliyor: birkaç sürücünün çizgisi üst üste bindiğinde hangisinin
     * kime ait olduğu ayırt edilemiyor ve harita, cevap verdiğinden fazlasını gizliyor.
     */
    function showTrack(driverId, points) {
        if (!map) return 0;

        hideTrack();
        trackDriverId = String(driverId);

        // Tek nokta çizgi değil: marker zaten orada duruyor, üstüne bir şey çizmek
        // kullanıcıya olmayan bir iz varmış izlenimi verirdi.
        if (!points || points.length < 2) return points ? points.length : 0;

        const latLngs = points.map(function (p) {
            return [pick(p, 'latitude', 'Latitude'), pick(p, 'longitude', 'Longitude')];
        });

        // Çizgi ve başlangıç noktası tek grupta: ayrı katmanlar olsaydı hideTrack birini
        // kaldırıp diğerini haritada bırakırdı.
        track = L.layerGroup([
            L.polyline(latLngs, { color: '#1976d2', weight: 3, opacity: 0.75 }),

            // İzin başladığı uç işaretleniyor: sürücü aynı yoldan döndüyse çizginin iki
            // ucundan hangisinin "önce" olduğu anlaşılmıyor.
            L.circleMarker(latLngs[0], {
                radius: 5, color: '#1976d2', fillColor: '#fff', fillOpacity: 1, weight: 2,
            }),
        ]).addTo(map);

        return points.length;
    }

    function hideTrack() {
        if (track) { map.removeLayer(track); track = null; }
        trackDriverId = null;
    }

    // ── Sefer rotası (planlanan) ────────────────────────────────────────────────
    //
    // İzden (showTrack) ayrı bir katmanda tutuluyor: biri sürücünün nereden geçtiğini,
    // diğeri nereden geçeceğini gösteriyor. Aynı değişkeni paylaşsalardı rotayı çizmek
    // izi silerdi ve ikisi hiçbir zaman yan yana görünemezdi.

    /** Metni HTML'e gömmeden önce kaçırır — adres adı sunucudan gelen serbest metindir. */
    function escapeHtml(value) {
        return String(value == null ? '' : value)
            .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
            .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
    }

    /**
     * Numaralı durak işaretçisi. Alım ve teslim rengi ayrı: sürücünün önce nereye uğrayacağı
     * numaradan okunuyor ama "yükü aldığı yer" ile "bıraktığı yer" ayrımı renkle bir bakışta
     * anlaşılmalı. Uğranmış durak soluyor — kalan iş öne çıksın.
     */
    function stopIcon(sequence, type, visited) {
        const background = visited ? '#8a94a6' : (type === 'pickup' ? '#1976d2' : '#f59e0b');

        return L.divIcon({
            className: 'rota-stop-pin',
            html: '<div style="background:' + background + ';color:#fff;width:26px;height:26px;'
                + 'border-radius:50%;display:flex;align-items:center;justify-content:center;'
                + 'font:700 12px/1 system-ui,-apple-system,sans-serif;border:2px solid #fff;'
                + 'box-shadow:0 1px 4px rgba(0,0,0,.45)">' + escapeHtml(sequence) + '</div>',
            iconSize: [26, 26],
            iconAnchor: [13, 13],
        });
    }

    /**
     * Seferin duraklarını sırayla ve aralarındaki rotayı çizer.
     *
     * `geometryJson` sunucudan gelen GeoJSON LineString'tir (OSRM). Rotalama servisine
     * ulaşılamadığında boş gelir; o durumda duraklar kesikli düz çizgiyle birleştirilir —
     * kesikli olması "bu yol değil, kuş uçuşu" demenin en kısa yolu.
     */
    function showRoute(stops, geometryJson) {
        if (!map) return false;

        clearRoute();

        const points = (stops || [])
            .map(function (s) {
                return {
                    sequence: pick(s, 'sequence', 'Sequence'),
                    lng: pick(s, 'longitude', 'Longitude'),
                    lat: pick(s, 'latitude', 'Latitude'),
                    type: pick(s, 'stopType', 'StopType'),
                    label: pick(s, 'label', 'Label'),
                    visited: pick(s, 'visited', 'Visited') === true,
                };
            })
            .filter(function (s) { return s.lng != null && s.lat != null; });

        if (points.length === 0) return false;

        // Yol geometrisi [boylam, enlem] sırasında gelir; Leaflet [enlem, boylam] bekler.
        let line = null, dashed = false;
        if (geometryJson) {
            try {
                const geometry = typeof geometryJson === 'string' ? JSON.parse(geometryJson) : geometryJson;
                const coordinates = geometry && geometry.coordinates;
                if (Array.isArray(coordinates) && coordinates.length > 1)
                    line = coordinates.map(function (c) { return [c[1], c[0]]; });
            } catch (e) {
                console.warn('[opsMap] rota geometrisi çözümlenemedi:', e);
            }
        }

        if (!line && points.length > 1) {
            line = points.map(function (s) { return [s.lat, s.lng]; });
            dashed = true;
        }

        const layers = [];

        if (line) {
            layers.push(L.polyline(line, {
                color: '#0f1e33', weight: 4, opacity: 0.8,
                dashArray: dashed ? '6 8' : null,
            }));
        }

        points.forEach(function (stop) {
            const marker = L.marker([stop.lat, stop.lng], {
                icon: stopIcon(stop.sequence, stop.type, stop.visited),
                // Duraklar sürücü/araç işaretçilerinin üstünde kalıyor: rota okunurken
                // altta kalan bir durak numarası, sıralamayı takip etmeyi imkânsız kılardı.
                zIndexOffset: 500,
            });

            const kind = stop.type === 'pickup' ? 'Alım' : 'Teslim';
            marker.bindTooltip(
                '<b>' + escapeHtml(stop.sequence) + '. ' + kind + '</b>'
                + (stop.label ? '<br>' + escapeHtml(stop.label) : ''),
                { direction: 'top' });

            layers.push(marker);
        });

        routeLayer = L.layerGroup(layers).addTo(map);
        map.fitBounds(L.featureGroup(layers).getBounds(), { padding: [40, 40], maxZoom: 14 });

        return true;
    }

    function clearRoute() {
        if (routeLayer) { map.removeLayer(routeLayer); routeLayer = null; }
    }

    /** @param {any} dotNetRef OnConnectionState(state) metodunu taşıyan .NET nesnesi. */
    async function connect(hubUrl, dotNetRef) {
        stateCallback = dotNetRef || null;

        try {
            await loadDeps();
        } catch {
            report('failed'); // sebebi init'te zaten loglandı
            return;
        }
        if (typeof signalR === 'undefined') {
            console.warn('[opsMap] SignalR yüklenmedi');
            report('failed');
            return;
        }

        connection = new signalR.HubConnectionBuilder()
            .withUrl(hubUrl, { withCredentials: true })
            .withAutomaticReconnect()
            .build();

        connection.on('driver.location_changed', function (evt) {
            const id = pick(evt, 'driverId', 'DriverId');
            const lng = pick(evt, 'longitude', 'Longitude');
            const lat = pick(evt, 'latitude', 'Latitude');
            // Ad olayla birlikte geliyor: ilk yüklemede konumu olmayan sürücü bu yolla
            // haritaya düşüyordu ve etiketsiz kaldığı için kimin olduğu anlaşılmıyordu.
            const name = pick(evt, 'name', 'Name');
            // Sunucunun damgası kullanılıyor, tarayıcınınki değil: saatleri kaymış bir
            // istemcide "şimdi" varsaymak, bayatlık göstergesini yanlış tarafa çevirirdi.
            const at = pick(evt, 'at', 'At');
            const wasEmpty = Object.keys(markers).length === 0;

            setDriver(id, lng, lat, name, at);

            // "Konumu bilinen sürücü yok" uyarısı, ilk sürücü canlı olarak belirdiğinde
            // kalkmalı — sayfayı yenilemeye zorlamak, ekranın bozuk olduğu izlenimi verirdi.
            if (wasEmpty && Object.keys(markers).length > 0) reportDrivers();
        });

        connection.on('vehicle.location_changed', function (evt) {
            const id = pick(evt, 'vehicleId', 'VehicleId');
            const lng = pick(evt, 'longitude', 'Longitude');
            const lat = pick(evt, 'latitude', 'Latitude');
            const at = pick(evt, 'at', 'At');
            // Plaka etikete giriyor: dispeç aracı adından değil plakasından tanıyor.
            const plate = pick(evt, 'plateNumber', 'PlateNumber');
            const name = pick(evt, 'name', 'Name');

            setVehicle(id, lng, lat, plate || name, at);
        });

        // withAutomaticReconnect sessiz çalışıyor: bu üç olay bağlanmadan kopuş ekrana
        // hiç yansımıyor, harita donuyor ve rozet canlı kalıyordu.
        connection.onreconnecting(function () { report('reconnecting'); });
        connection.onreconnected(function () { report('connected'); });
        connection.onclose(function () { report('disconnected'); });

        try {
            await connection.start();
            report('connected');
        } catch (e) {
            console.warn('[opsMap] OperationsHub bağlantısı başarısız:', e);
            report('disconnected');
        }
    }

    function dispose() {
        // Önce susturuluyor: aşağıdaki stop() onclose'u tetikliyor ve kapanan sayfaya
        // "bağlantı koptu" bildirmenin karşılığı yalnızca ölü bir .NET referansı olurdu.
        stateCallback = null;
        stopFreshnessTimer();
        if (connection) { try { connection.stop(); } catch (e) { } connection = null; }
        // map.remove() katmanları da götürüyor; track/route referansı sıfırlanmazsa bir sonraki
        // init'te ölü bir katmanı kaldırmaya çalışırdık.
        track = null;
        trackDriverId = null;
        routeLayer = null;
        if (map) { map.remove(); map = null; }
        markers = {};
        vehicles = {};
    }

    return {
        init: init, setDriver: setDriver, removeDriver: removeDriver, retainDrivers: retainDrivers,
        setVehicle: setVehicle, retainVehicles: retainVehicles,
        fitToDrivers: fitToDrivers, showTrack: showTrack, hideTrack: hideTrack,
        showRoute: showRoute, clearRoute: clearRoute,
        connect: connect, dispose: dispose
    };
})();
