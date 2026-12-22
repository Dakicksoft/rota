/**
 * Yükleme planı 3B görselleştirici (three.js).
 *
 * Koordinatlar .NET tarafından milimetre gelir (Domain'deki Dimensions3D/Position3D ile aynı):
 * X = kasa boyu, Y = kasa genişliği, Z = yükseklik. Three.js'te Y yukarı olduğu için
 * Domain Z -> Three.js Y eşlenir. Sahne metre biriminde çalışır (mm * 0.001).
 *
 * Bu dosya KLASİK script olarak yüklenir (module değil): `window.rotaLoadPlan3D` sayfa açılır
 * açılmaz tanımlı olur, three.js ise ilk `init` çağrısında dinamik import ile indirilir. Böylece
 * (a) Blazor interop'u "rotaLoadPlan3D undefined" hatası alamaz, (b) 3B kütüphanesi yalnızca yük
 * planı ekranı açıldığında iner.
 *
 * three.js tam URL ile import edilir — bare belirteç ('three') kullanılmaz, çünkü Blazor'un
 * <ImportMap /> bileşeni sayfaya zaten bir import map koyuyor ve ikinci bir import map güvenilir
 * değil. Aynı nedenle three'nin OrbitControls eklentisi (kendi içinde 'three' import eder)
 * kullanılamıyor; yerine aşağıdaki küçük OrbitCamera var.
 *
 * Kaynak: LojiPay.LoadPlanner demosundan uyarlandı.
 */
(function () {
    'use strict';

    const THREE_URL = 'https://unpkg.com/three@0.165.0/build/three.module.js';

    /** Elle taşımada konumlar bu adıma yuvarlanır (mm) — Domain tam sayı mm bekler. */
    const SNAP_MM = 10;

    /** Taban desteği oranı — sunucudaki PlacementRules.MinimumSupportRatio ile aynı olmalı. */
    const SUPPORT_RATIO = 0.9;

    const VIEWS = ['iso', 'top', 'side', 'door', 'nose'];

    /** Ayrık görünümde kutu aralarının açılma çarpanları (Domain eksenleri). */
    const EXPLODE = { x: 1.3, y: 1.5, z: 1.6 };
    const NO_EXPLODE = { x: 1, y: 1, z: 1 };

    /** @type {any} three.js modülü — ilk init'ten sonra dolu. */
    let THREE = null;
    let threeLoad = null;

    function loadThree() {
        threeLoad ??= import(THREE_URL).then(m => (THREE = m));
        return threeLoad;
    }

    /**
     * three'nin OrbitControls eklentisinin yerini tutan küçük yörünge kamerası:
     * sürükle = döndür, tekerlek = yakınlaş, sağ tık/shift+sürükle = kaydır.
     * Hedefe (target) küresel koordinatlarla bakar ve yumuşatma (damping) uygular.
     */
    class OrbitCamera {
        constructor(camera, dom) {
            this.camera = camera;
            this.dom = dom;
            this.target = new THREE.Vector3();
            this._target = new THREE.Vector3();

            // Küresel koordinat: r = uzaklık, theta = yatay açı, phi = dikey açı.
            this.cur = { r: 10, theta: 0.9, phi: 1.0 };
            this.dst = { ...this.cur };

            this.minDistance = 1.5;
            this.maxDistance = 40;
            this._drag = null;
            this._pinch = null;
            this._pointers = new Map();   // basılı işaretçiler: id -> { x, y }
            this._flight = null;          // açı düğmesiyle başlayan yumuşak geçiş
            this.onUser = null;           // kullanıcı kamerayı eline alınca çağrılır
            this._onDown = e => this._down(e);
            this._onMove = e => this._move(e);
            this._onUp = e => this._up(e);
            this._onWheel = e => this._wheel(e);
            this._onMenu = e => e.preventDefault();

            dom.addEventListener('pointerdown', this._onDown);
            dom.addEventListener('wheel', this._onWheel, { passive: false });
            dom.addEventListener('contextmenu', this._onMenu);
            window.addEventListener('pointermove', this._onMove);
            window.addEventListener('pointerup', this._onUp);
            window.addEventListener('pointercancel', this._onUp);

            dom.style.touchAction = 'none';
            dom.style.cursor = 'grab';
        }

        _down(e) {
            // Sahne (parça sürükleme) bu hareketi sahiplendiyse kamera devreye girmez.
            if (this.beforeDown && this.beforeDown(e) === false) return;
            this._takeOver();

            this.adopt(e.pointerId, e.clientX, e.clientY);
            if (this._pointers.size === 2) {
                this._drag = null;
                this._pinch = this._pinchState();
                return;
            }

            this._drag = {
                x: e.clientX,
                y: e.clientY,
                // Sağ tık veya shift ile kaydırma; aksi hâlde döndürme.
                pan: e.button === 2 || e.shiftKey,
            };
            this.dom.setPointerCapture?.(e.pointerId);
            this.dom.style.cursor = this._drag.pan ? 'move' : 'grabbing';
        }

        /** Başka bir hareketin (parça seçimi) tuttuğu işaretçiyi iki parmak hareketine katar. */
        adopt(id, x, y) {
            this._pointers.set(id, { x, y });
        }

        /** Süren geçişi bırakır; kamera olduğu yerden kullanıcının eline geçer. */
        _takeOver() {
            this._flight = null;
            this.onUser?.();
        }

        _pinchState() {
            const [a, b] = [...this._pointers.values()];
            return { gap: Math.hypot(a.x - b.x, a.y - b.y) || 1, x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
        }

        _move(e) {
            const pointer = this._pointers.get(e.pointerId);
            if (pointer) Object.assign(pointer, { x: e.clientX, y: e.clientY });

            if (this._pinch) {
                const now = this._pinchState();
                this._zoom(this._pinch.gap / now.gap);
                this._pan(now.x - this._pinch.x, now.y - this._pinch.y);
                this._pinch = now;
                return;
            }

            if (!this._drag) return;
            const dx = e.clientX - this._drag.x;
            const dy = e.clientY - this._drag.y;
            this._drag.x = e.clientX;
            this._drag.y = e.clientY;

            if (this._drag.pan) {
                this._pan(dx, dy);
                return;
            }

            this.dst.theta -= dx * 0.006;
            // Kutupta kamera ters dönmesin, ufkun altına inip zeminin arkasına da düşmesin.
            this.dst.phi = Math.min(Math.PI / 2, Math.max(0.05, this.dst.phi - dy * 0.006));
        }

        _up(e) {
            this._pointers.delete(e.pointerId);
            if (this._pinch) {
                // Kalan parmak sıçrama yapmadan bırakılır; yeni hareket yeniden dokununca başlar.
                this._pinch = null;
                this._pointers.clear();
                return;
            }
            if (!this._drag) return;
            this._drag = null;
            this.dom.releasePointerCapture?.(e.pointerId);
            this.dom.style.cursor = 'grab';
        }

        _wheel(e) {
            e.preventDefault();
            this._takeOver();
            // Satır/sayfa adımlı tekerlek piksele çevrilir; tek hızlı hareket de sınırlanır.
            const pixels = e.deltaY * (e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? 400 : 1);
            this._zoom(Math.exp(Math.max(-240, Math.min(240, pixels)) * (e.ctrlKey ? 0.006 : 0.0014)));
        }

        _zoom(factor) {
            this.dst.r = this._clampDistance(this.dst.r * factor);
        }

        _clampDistance(r) {
            return Math.min(this.maxDistance, Math.max(this.minDistance, r));
        }

        /** Ekran düzleminde kaydırma — hedefi kameranın sağ/yukarı eksenleri boyunca taşır. */
        _pan(dx, dy) {
            const scale = this.cur.r * 0.0016;
            const right = new THREE.Vector3().setFromMatrixColumn(this.camera.matrix, 0);
            const up = new THREE.Vector3().setFromMatrixColumn(this.camera.matrix, 1);
            this.target.addScaledVector(right, -dx * scale).addScaledVector(up, dy * scale);
        }

        /** Konumu hedefe göre küresel koordinata çevirir. */
        _spherical(position, target) {
            const offset = position.clone().sub(target);
            const r = this._clampDistance(offset.length());
            return {
                r,
                theta: Math.atan2(offset.x, offset.z),
                phi: Math.acos(Math.min(1, Math.max(-1, offset.y / (offset.length() || 1)))),
            };
        }

        /** Kamerayı bir konuma doğrudan yerleştirir. */
        setFromPosition(position, target) {
            this._flight = null;
            this.dst = this._spherical(position, target);
            Object.assign(this.cur, this.dst);
            this.target.copy(target);
            this._target.copy(target);
            this._apply();
        }

        /** Kamerayı bir konuma yumuşakça götürür; yolda kullanıcı dokunursa geçiş bırakılır. */
        flyTo(position, target, seconds = 0.8) {
            const to = this._spherical(position, target);
            // Yatay açı kısa yoldan döner.
            to.theta += Math.round((this.cur.theta - to.theta) / (2 * Math.PI)) * 2 * Math.PI;
            this._flight = {
                from: { ...this.cur }, to, fromTarget: this._target.clone(), toTarget: target.clone(), t: 0, seconds,
            };
        }

        /** Baskı yakalamaları kamerayı ödünç alır; bakış bu ikiliyle aynen geri gelir. */
        snapshot() {
            return {
                cur: { ...this.cur }, dst: { ...this.dst },
                look: this._target.clone(), target: this.target.clone(), flight: this._flight,
            };
        }

        restore(saved) {
            Object.assign(this.cur, saved.cur);
            Object.assign(this.dst, saved.dst);
            this._target.copy(saved.look);
            this.target.copy(saved.target);
            this._flight = saved.flight;
            this._apply();
        }

        /** Tuval ölçüsü değişince kadrajı korur. */
        scaleDistance(ratio) {
            this.cur.r = this._clampDistance(this.cur.r * ratio);
            this.dst.r = this._clampDistance(this.dst.r * ratio);
            if (this._flight) this._flight.to.r = this._clampDistance(this._flight.to.r * ratio);
        }

        /**
         * Kamerayı ilerletir; hâlâ hareket ediyorsa true. Süre temelli: 60 ve 120 Hz ekranda
         * aynı hızda yavaşlar, kare atlanınca sıçramaz.
         */
        update(seconds) {
            const flight = this._flight;
            if (flight) {
                flight.t = Math.min(1, flight.t + seconds / flight.seconds);
                const k = flight.t * flight.t * flight.t * (flight.t * (flight.t * 6 - 15) + 10);
                for (const axis of ['r', 'theta', 'phi'])
                    this.cur[axis] = flight.from[axis] + (flight.to[axis] - flight.from[axis]) * k;
                this._target.lerpVectors(flight.fromTarget, flight.toTarget, k);
                Object.assign(this.dst, this.cur);
                this.target.copy(this._target);
                if (flight.t === 1) this._flight = null;
                this._apply();
                return true;
            }

            const moving = Math.abs(this.dst.r - this.cur.r) > this.cur.r * 1e-4
                || Math.abs(this.dst.theta - this.cur.theta) > 1e-4
                || Math.abs(this.dst.phi - this.cur.phi) > 1e-4
                || this._target.distanceToSquared(this.target) > 1e-7;
            if (!moving) return false;

            const k = 1 - Math.exp(-seconds * 11);
            for (const axis of ['r', 'theta', 'phi']) this.cur[axis] += (this.dst[axis] - this.cur[axis]) * k;
            this._target.lerp(this.target, k);
            this._apply();
            return true;
        }

        _apply() {
            const { r, theta, phi } = this.cur;
            const sinPhi = Math.sin(phi);
            this.camera.position.set(
                this._target.x + r * sinPhi * Math.sin(theta),
                this._target.y + r * Math.cos(phi),
                this._target.z + r * sinPhi * Math.cos(theta)
            );
            this.camera.lookAt(this._target);
            this.camera.updateMatrixWorld();
        }

        dispose() {
            this.dom.removeEventListener('pointerdown', this._onDown);
            this.dom.removeEventListener('wheel', this._onWheel);
            this.dom.removeEventListener('contextmenu', this._onMenu);
            window.removeEventListener('pointermove', this._onMove);
            window.removeEventListener('pointerup', this._onUp);
            window.removeEventListener('pointercancel', this._onUp);
        }
    }

    // ── Yüzeyler ────────────────────────────────────────────────────────────────
    //
    // Dokular ağdan inmez, tuvalde üretilir ve bütün sahnelerde ortaktır (userData.shared:
    // kutuyla birlikte silinmezler).

    const surfaces = new Map();

    function surface(name, width, height, paint, { repeat = false, data = false } = {}) {
        let texture = surfaces.get(name);
        if (texture) return texture;

        const canvas = document.createElement('canvas');
        canvas.width = width;
        canvas.height = height;
        paint(canvas.getContext('2d'), width, height);

        texture = new THREE.CanvasTexture(canvas);
        texture.anisotropy = 8;
        if (!data) texture.colorSpace = THREE.SRGBColorSpace;
        if (repeat) texture.wrapS = texture.wrapT = THREE.RepeatWrapping;
        texture.userData.shared = true;
        surfaces.set(name, texture);
        return texture;
    }

    /** Aynı dokunun başka tekrar sayısıyla kullanımı; görüntü paylaşılır. */
    function tiled(texture, x, y) {
        const copy = texture.clone();
        copy.repeat.set(x, y);
        copy.userData = {};
        copy.needsUpdate = true;
        return copy;
    }

    function grain(g, w, h, amount) {
        const image = g.getImageData(0, 0, w, h);
        for (let i = 0; i < image.data.length; i += 4) {
            const n = (Math.random() - 0.5) * amount;
            for (let c = 0; c < 3; c++) image.data[i + c] += n;
        }
        g.putImageData(image, 0, 0);
    }

    /**
     * Karton: sol yarı üst yüz (bantlı kapak), sağ yarı yan yüzler. Gri tonludur; kalemin rengiyle
     * çarpıldığı için renk kodu korunur.
     */
    const cartonSurface = () => surface('carton', 1024, 512, (g, w, h) => {
        const half = w / 2;
        g.fillStyle = '#ece9e4';
        g.fillRect(0, 0, w, h);

        // Yan yüz: oluklu mukavvanın hafif dikey izi ve alta doğru koyulma.
        for (let x = half; x < w; x += 6) {
            g.fillStyle = 'rgba(0,0,0,0.028)';
            g.fillRect(x, 0, 3, h);
        }
        const shade = g.createLinearGradient(0, 0, 0, h);
        shade.addColorStop(0, 'rgba(255,255,255,0.10)');
        shade.addColorStop(0.75, 'rgba(0,0,0,0.02)');
        shade.addColorStop(1, 'rgba(0,0,0,0.16)');
        g.fillStyle = shade;
        g.fillRect(half, 0, half, h);

        // Üst yüz: kapakların birleştiği çizgi ve koli bandı.
        g.fillStyle = 'rgba(255,250,235,0.55)';
        g.fillRect(0, h * 0.44, half, h * 0.12);
        g.fillStyle = 'rgba(0,0,0,0.10)';
        g.fillRect(0, h * 0.44, half, 2);
        g.fillRect(0, h * 0.56, half, 2);
        g.fillStyle = 'rgba(0,0,0,0.30)';
        g.fillRect(0, h * 0.5 - 1, half, 2);

        // Kenarlarda aşınma koyuluğu: komşu kutular birbirinden ayrılır.
        for (const x0 of [0, half]) {
            for (let n = 0; n < 14; n++) {
                g.strokeStyle = `rgba(0,0,0,${0.075 * (1 - n / 14)})`;
                g.strokeRect(x0 + n + 0.5, n + 0.5, half - 2 * n - 1, h - 2 * n - 1);
            }
        }
        grain(g, w, h, 12);
    });

    /** Kutu geometrisinin yüzlerini karton dokusunun ilgili yarısına oturtur. */
    function cartonBox(l, h, w) {
        const geometry = new THREE.BoxGeometry(l, h, w);
        const uv = geometry.attributes.uv;
        for (let i = 0; i < uv.count; i++) {
            const face = Math.floor(i / 4);              // +x −x +y −y +z −z
            const left = face === 2 || face === 3 ? 0 : 0.5;
            uv.setXY(i, left + (0.004 + uv.getX(i) * 0.992) * 0.5, 0.004 + uv.getY(i) * 0.992);
        }
        return geometry;
    }

    const planks = (g, w, h, base, count) => {
        g.fillStyle = base;
        g.fillRect(0, 0, w, h);
        for (let n = 0; n < count; n++) {
            const y = (n * h) / count;
            g.fillStyle = `rgba(${n % 2 ? '0,0,0' : '255,240,215'},${0.03 + Math.random() * 0.05})`;
            g.fillRect(0, y, w, h / count);
            for (let k = 0; k < 9; k++) {
                g.fillStyle = `rgba(70,40,10,${0.03 + Math.random() * 0.06})`;
                g.fillRect(0, y + Math.random() * (h / count), w, 1 + Math.random() * 2);
            }
            g.fillStyle = 'rgba(25,14,4,0.45)';
            g.fillRect(0, y, w, 2);
        }
        grain(g, w, h, 12);
    };
    const floorSurface = () => surface('floor', 512, 512, (g, w, h) => planks(g, w, h, '#8f6f4c', 8), { repeat: true });
    const woodSurface = () => surface('wood', 256, 256, (g, w, h) => planks(g, w, h, '#cfa269', 3), { repeat: true });

    /** Kasa duvarı: dikey nervürlü panel. */
    const panelSurface = () => surface('panel', 256, 64, (g, w, h) => {
        g.fillStyle = '#e4e8ec';
        g.fillRect(0, 0, w, h);
        for (let x = 0; x < w; x += 64) {
            const rib = g.createLinearGradient(x, 0, x + 64, 0);
            rib.addColorStop(0, 'rgba(0,0,0,0.20)');
            rib.addColorStop(0.08, 'rgba(255,255,255,0.35)');
            rib.addColorStop(0.2, 'rgba(0,0,0,0.0)');
            rib.addColorStop(0.92, 'rgba(0,0,0,0.0)');
            rib.addColorStop(1, 'rgba(0,0,0,0.16)');
            g.fillStyle = rib;
            g.fillRect(x, 0, 64, h);
        }
    }, { repeat: true });

    /** Beton saha: bir karo 5 × 5 m, kenarı derz. */
    const concreteSurface = () => surface('concrete', 1024, 1024, (g, w, h) => {
        g.fillStyle = '#bcbdbc';
        g.fillRect(0, 0, w, h);
        for (let n = 0; n < 260; n++) {
            const x = Math.random() * w, y = Math.random() * h, r = 20 + Math.random() * 110;
            const blot = g.createRadialGradient(x, y, 0, x, y, r);
            const tone = Math.random() > 0.5 ? '255,255,255' : '40,50,60';
            blot.addColorStop(0, `rgba(${tone},0.016)`);
            blot.addColorStop(1, `rgba(${tone},0)`);
            g.fillStyle = blot;
            g.fillRect(x - r, y - r, 2 * r, 2 * r);
        }
        grain(g, w, h, 14);
        g.strokeStyle = 'rgba(60,62,64,0.38)';
        g.lineWidth = 4;
        g.strokeRect(0, 0, w, h);
    }, { repeat: true });

    /** Saha ufka doğru eriyip arka plana karışır; keskin bir kenar görünmez. */
    const fadeSurface = () => surface('fade', 512, 512, (g, w, h) => {
        const fade = g.createRadialGradient(w / 2, h / 2, w * 0.1, w / 2, h / 2, w / 2);
        fade.addColorStop(0, '#fff');
        fade.addColorStop(0.45, '#bbb');
        fade.addColorStop(1, '#000');
        g.fillStyle = fade;
        g.fillRect(0, 0, w, h);
    }, { data: true });

    const skySurface = () => surface('sky', 16, 512, (g, w, h) => {
        const sky = g.createLinearGradient(0, 0, 0, h);
        sky.addColorStop(0, '#a9bed3');
        sky.addColorStop(0.45, '#d5dfe8');
        sky.addColorStop(1, '#c3cad2');
        g.fillStyle = sky;
        g.fillRect(0, 0, w, h);
    });

    /**
     * Yansıma ortamı: açık gök, koyu zemin ve üç ışık paneli. Boya, cam ve metal bunu yansıtır;
     * hazır bir HDR dosyası indirmeye gerek kalmaz.
     */
    function buildEnvironment(renderer) {
        const room = new THREE.Scene();
        const add = (geometry, color, intensity, place) => {
            const material = new THREE.MeshBasicMaterial({ color, side: THREE.DoubleSide });
            material.color.multiplyScalar(intensity);
            const mesh = new THREE.Mesh(geometry, material);
            place?.(mesh);
            room.add(mesh);
        };
        add(new THREE.SphereGeometry(40, 32, 16, 0, Math.PI * 2, 0, Math.PI / 2), 0xc6d8ea, 0.9);
        add(new THREE.CircleGeometry(40, 32), 0x8a8f95, 0.45, m => { m.rotation.x = -Math.PI / 2; });
        add(new THREE.PlaneGeometry(26, 10), 0xffffff, 5, m => { m.position.set(0, 24, 0); m.rotation.x = Math.PI / 2; });
        add(new THREE.PlaneGeometry(24, 7), 0xfff1dc, 3, m => { m.position.set(8, 12, 26); });
        add(new THREE.PlaneGeometry(24, 7), 0xdcebff, 2, m => { m.position.set(-8, 10, -26); });

        const generator = new THREE.PMREMGenerator(renderer);
        const target = generator.fromScene(room, 0.03);
        generator.dispose();
        room.traverse(node => { node.geometry?.dispose(); node.material?.dispose(); });
        return target;
    }

    /** Gruptaki katı parçalar gölge düşürür ve alır. */
    function castShadows(root) {
        root.traverse(node => {
            if (!node.isMesh || node.userData.noShadow) return;
            node.castShadow = true;
            node.receiveShadow = true;
        });
    }

    /**
     * Aracın kasasını ve yerleştirilmiş parçaları 3B çizer.
     * Ölçüler .NET tarafından milimetre gelir; sahne metreye ölçeklenir (tır ölçeğinde
     * three.js birimleri aksi hâlde kullanışsız olur).
     */
    // Forklift animasyonu (metre): bir seferlik yükün azami ölçüsü, rampa boyu, adım başına sefer.
    let DONE_TINT = null;   // yüklenmiş adımların rengi (three.js yüklenince kurulur)
    const TRIP_M = 1.35, TRIP_HEIGHT_M = 2.4, DOCK_M = 4.2, MAX_TRIPS = 8;

    class LoadPlanScene {
        constructor(canvas) {
            this.canvas = canvas;
            this.scale = 0.001; // mm -> m
            this.itemMeshes = [];
            this.wireframeOn = false;
            this.disposed = false;

            // ── Etkileşim durumu (elle taşıma/döndürme) ─────────────────────────
            this.interactive = false;
            this.dotnetRef = null;          // Blazor geri çağrısı (DotNetObjectReference)
            this.items = new Map();         // itemId -> { data, mesh }
            this.labelPlanes = [];
            this._selectedId = null;
            this._itemDrag = null;          // aktif parça sürüklemesi
            this._downInfo = null;          // boşluğa tıklamayla seçim kaldırma için
            this._saving = false;           // sunucu yanıtı beklenirken yeni hamle alınmaz
            this._bayMm = null;

            this.scene = new THREE.Scene();
            this.scene.background = skySurface();
            // Sis yok: bir tır kasası 13-14 m ve kamera onu çerçevelemek için ~16 m geriye
            // gidiyor; arka planla aynı renkteki her sis yükü doğrudan yutar.

            this.camera = new THREE.PerspectiveCamera(35, 1, 0.1, 400);

            // Kasa ölçüsü render'da doldurulur — kamera çerçevelemesi buna dayanır, sahne
            // sınırlayıcı kutusuna değil (zemin ızgarası kasadan geniştir ve kamerayı gereksiz
            // yere uzaklaştırır).
            this._bay = null;

            this.renderer = new THREE.WebGLRenderer({
                canvas, antialias: true, alpha: false, powerPreference: 'high-performance',
            });
            this._fullRatio = Math.min(window.devicePixelRatio || 1, 2);
            this.renderer.setPixelRatio(this._fullRatio);
            // Nötr eğri: parlaklar patlamaz ama sipariş renkleri listedekiyle aynı kalır.
            this.renderer.toneMapping = THREE.NeutralToneMapping;
            this.renderer.shadowMap.enabled = true;
            this.renderer.shadowMap.type = THREE.PCFSoftShadowMap;
            this.renderer.shadowMap.autoUpdate = false;   // yalnız bir şey yer değiştirince

            this._environment = buildEnvironment(this.renderer);
            this.scene.environment = this._environment.texture;
            this.scene.environmentIntensity = 0.55;

            // Çizim döngüsü: sahne durağansa hiç çizilmez (pil ve fan), yalnız değişiklikte uyanır.
            this._awakeUntil = 0;
            this._shadowsStale = true;
            this._lastTick = null;
            this._frameSeconds = 1 / 60;
            this._gliding = new Map();   // kutu -> varacağı konum
            this._viewKey = null;        // kullanıcı kamerayı ellemediyse son seçilen açı
            this._dockFramed = false;
            this._fullscreen = false;

            this.controls = new OrbitCamera(this.camera, this.renderer.domElement);

            // Parça sürükleme kameradan önce söz alır: sol tıkla bir kutuya basıldıysa o
            // hareket kutuyu taşır, kamerayı döndürmez. Sağ tık / shift her zaman kameranın.
            this._raycaster = new THREE.Raycaster();
            this.controls.onUser = () => { this._viewKey = null; };
            this.controls.beforeDown = e => !this._beginItemInteraction(e);
            this._onItemMove = e => this._moveItemDrag(e);
            this._onItemUp = e => this._endItemDrag(e);
            this._onHover = e => this._updateHoverCursor(e);
            this._onKey = e => this._handleKey(e);
            window.addEventListener('pointermove', this._onItemMove);
            window.addEventListener('pointerup', this._onItemUp);
            canvas.addEventListener('pointermove', this._onHover);
            canvas.addEventListener('keydown', this._onKey);

            this.scene.add(new THREE.HemisphereLight(0xeef4fb, 0xa39c92, 0.95));
            this._sun = new THREE.DirectionalLight(0xfff3e2, 2.3);
            this._sun.castShadow = true;
            this._sun.shadow.mapSize.set(2048, 2048);
            this._sun.shadow.bias = -0.0003;
            this._sun.shadow.normalBias = 0.02;
            // Burun tarafı güneşin tersinde kalır; zayıf dolgu ışığı etiketleri okutur.
            const fill = new THREE.DirectionalLight(0xe3eefb, 0.7);
            fill.position.set(-8, 4, -3);
            this.scene.add(this._sun, this._sun.target, fill);

            this.bayGroup = new THREE.Group();
            this.itemGroup = new THREE.Group();
            this.labelGroup = new THREE.Group();
            // Ağırlık merkezi ayrı grupta: elle taşıma sonrası tek başına yeniden çizilebilsin.
            this.cogGroup = new THREE.Group();
            // Araç modeli (şasi, tekerlek, kabin, duvarlar) yalnız görseldir; ışın testine girmez.
            this.vehicleGroup = new THREE.Group();
            this.vehicleOn = true;
            this.exploded = false;
            this._cutaway = [];
            // Forklift ve rampa yalnız adım oynatılırken doludur.
            this.forkliftGroup = new THREE.Group();
            this._drive = null;
            this.scene.add(this.bayGroup, this.vehicleGroup, this.itemGroup, this.labelGroup, this.cogGroup,
                this.forkliftGroup);
            this.labelsOn = true;

            // Canvas ölçüsünü izler — pencere yeniden boyutlanmasa da (panel açılması, sekme
            // değişimi) doğru en-boy oranı korunur. Dispose'ta bağlantı kesilir.
            this._observer = new ResizeObserver(() => this._resize());
            this._observer.observe(canvas);

            // Yazı kenarda kalmasın: tam ekrandan Esc ile çıkılınca düğme de haberdar olur.
            this._onFullscreen = () => {
                if (this._fullscreen && !document.fullscreenElement) this._leaveFullscreen();
            };
            document.addEventListener('fullscreenchange', this._onFullscreen);

            this._resize();
            this._raf = requestAnimationFrame(now => this._tick(now));
        }

        _resize() {
            const { clientWidth, clientHeight } = this.canvas;
            if (!clientWidth || !clientHeight) return;

            const before = this._fit;
            this.camera.aspect = clientWidth / clientHeight;
            this.camera.updateProjectionMatrix();
            this.renderer.setSize(clientWidth, clientHeight, false);

            // Kadraj korunur: tam ekrana geçince araç da büyür.
            if (this._bay) {
                this._fit = this._fitDistance('iso');
                if (before) {
                    this.controls.scaleDistance(this._fit / before);
                    this.controls._apply();
                }
            }

            // Ölçü değişince tampon silinir; boş kare görünmesin diye hemen çizilir.
            this.invalidate();
            this._draw();
        }

        /** Sahnede bir şey değişti: birkaç kare çiz ve gölgeleri tazele. */
        invalidate() {
            this._shadowsStale = true;
            this._awakeUntil = performance.now() + 300;
        }

        _tick(now) {
            if (this.disposed) return;
            this._raf = requestAnimationFrame(next => this._tick(next));

            const seconds = Math.min((now - (this._lastTick ?? now)) / 1000, 0.1);
            this._lastTick = now;

            const camera = this.controls.update(seconds);
            const boxes = this._glide(seconds);
            const walls = this._updateCutaway(seconds);
            if (this._drive) this._advanceDrive(now);
            if (boxes || this._drive) this._shadowsStale = true;

            const moving = camera || boxes || walls || !!this._drive;
            this._tuneResolution(moving, seconds);
            if (moving || now < this._awakeUntil) this._draw();
        }

        /**
         * Yavaş ekran kartında hareket sırasında çözünürlük düşer, durunca geri gelir: kaydırırken
         * akıcılık, bakarken netlik.
         */
        _tuneResolution(moving, seconds) {
            // 0,1 sn sekmenin arkada kaldığını gösterir, kartın yavaşlığını değil.
            if (moving && seconds > 0 && seconds < 0.1)
                this._frameSeconds += (seconds - this._frameSeconds) * 0.08;

            const wanted = moving && this._frameSeconds > 1 / 38 ? Math.min(1, this._fullRatio) : this._fullRatio;
            if (wanted === this.renderer.getPixelRatio()) return;
            if (wanted === this._fullRatio) this._frameSeconds = 1 / 45;   // sonraki harekette yeniden ölç
            this.renderer.setPixelRatio(wanted);
            this._awakeUntil = performance.now() + 300;
        }

        _draw() {
            this.renderer.shadowMap.needsUpdate = this._shadowsStale;
            this._shadowsStale = false;
            this.renderer.render(this.scene, this.camera);
        }

        /** Yer değiştiren kutuları hedeflerine kaydırır; hâlâ kayan varsa true. */
        _glide(seconds) {
            if (!this._gliding.size) return false;
            const k = 1 - Math.exp(-seconds * 20);
            for (const [mesh, goal] of this._gliding) {
                mesh.position.lerp(goal, k);
                if (mesh.position.distanceToSquared(goal) > 1e-6) continue;
                mesh.position.copy(goal);
                this._gliding.delete(mesh);
            }
            return true;
        }

        /** Kayan kutuları beklemeden yerine koyar. */
        _settle() {
            for (const [mesh, goal] of this._gliding) mesh.position.copy(goal);
            this._gliding.clear();
        }

        /**
         * bay: { lengthMm, widthMm, heightMm }. items: [{ sku, x,y,z, l,w,h, colorHex, unplaced }] in mm.
         * centre (opsiyonel): { xMm, yMm, zMm } — yükün ağırlık merkezi; kasa tabanına düşürülmüş
         * bir işaretçi ve dikey çizgi olarak gösterilir.
         */
        render(bay, items, centre, keepCamera = false) {
            this._clear();
            this._setSelected(null);

            const L = bay.lengthMm * this.scale;
            const W = bay.widthMm * this.scale;
            const H = bay.heightMm * this.scale;
            this._bay = { L, H, W };
            this._bayMm = { l: bay.lengthMm, w: bay.widthMm, h: bay.heightMm };

            // Kasa sınırı — araç modeli kapalıyken ya da ayrık görünümde yük alanını gösterir.
            const bayGeo = new THREE.BoxGeometry(L, H, W);
            const bayLines = new THREE.LineSegments(
                new THREE.EdgesGeometry(bayGeo),
                new THREE.LineBasicMaterial({ color: 0x475569 })
            );
            bayLines.position.set(L / 2, H / 2, W / 2);
            this.bayGroup.add(bayLines);
            this._bayLines = bayLines;
            bayGeo.dispose();

            this._buildGround(L, W);
            this._buildVehicle(bay.vehicle ?? null, L, H, W);

            // Kalabalık planda etiket dokuları küçülür: yüzlerce büyük doku belleği doldurur.
            this._labelScale = items.length > 250 ? 0.5 : 1;
            for (const item of items) this._addItemMesh(item);

            this.updateCentre(centre);
            this._aimSun(L, H, W);
            this.invalidate();

            // Aynı planın düzenlemesinde kamera yerinde kalır; kullanıcı baktığı yeri kaybetmez.
            if (!keepCamera) this._frameCamera();
        }

        /** Beton saha; ölçek duygusu 5 m'lik derzlerden gelir. */
        _buildGround(L, W) {
            const size = Math.max(L, W) * 5 + 20;
            const ground = new THREE.Mesh(
                new THREE.PlaneGeometry(size, size),
                new THREE.MeshStandardMaterial({
                    map: tiled(concreteSurface(), size / 5, size / 5),
                    alphaMap: fadeSurface(), transparent: true, depthWrite: false,
                    roughness: 0.95, metalness: 0, envMapIntensity: 0.6,
                }));
            ground.rotation.x = -Math.PI / 2;
            ground.position.set(L / 2, 0, W / 2);
            ground.receiveShadow = true;
            ground.renderOrder = -1;
            this.bayGroup.add(ground);
            this._ground = ground;

            // Aracın altındaki koyuluk: güneş gölgesi yana düşer, altta ışık zaten azdır.
            const under = new THREE.Mesh(
                new THREE.PlaneGeometry(1, 1),
                new THREE.MeshBasicMaterial({
                    color: 0x1a1d21, alphaMap: fadeSurface(), transparent: true, opacity: 0.6, depthWrite: false,
                }));
            under.position.z = 0.004;
            ground.add(under);
            this._under = under;
        }

        /** Güneşi ve gölge alanını kabinden rampaya kadar her şeyi kapsayacak biçimde kurar. */
        _aimSun(L, H, W) {
            const x0 = Math.min(0, this._vehicle?.cabFront ?? 0), x1 = L + DOCK_M;
            const radius = Math.hypot((x1 - x0) / 2, H, W) + 1;
            const center = new THREE.Vector3((x0 + x1) / 2, H / 3, W / 2);

            // Zemin yatırıldığı için aracın eni onun Y ekseninde.
            this._under.scale.set((L - x0) * 1.25, W * 1.9, 1);
            this._under.position.x = x0 / 2;

            this._sun.target.position.copy(center);
            this._sun.position.copy(center).add(new THREE.Vector3(0.45, 1, 0.85).normalize().multiplyScalar(radius * 2));
            const view = this._sun.shadow.camera;
            view.left = view.bottom = -radius;
            view.right = view.top = radius;
            view.near = 0.1;
            view.far = radius * 4;
            view.updateProjectionMatrix();
        }

        /**
         * Tek parçayı sahneye ekler. Etiketler kutunun <b>çocuğu</b> olarak eklenir — kutu elle
         * taşındığında etiketi de birlikte gitsin diye. Döndürmede ölçüler değiştiği için kutu
         * bu metotla baştan kurulur.
         */
        _addItemMesh(item) {
            const l = item.l * this.scale, h = item.h * this.scale, w = item.w * this.scale;
            const geo = cartonBox(l, h, w);
            const material = new THREE.MeshStandardMaterial({
                color: item.colorHex ?? 0x6ba5e7,
                map: cartonSurface(),
                roughness: 0.82,
                metalness: 0,
                transparent: item.unplaced === true,
                opacity: item.unplaced ? 0.15 : 1,
                wireframe: this.wireframeOn,
            });
            const mesh = new THREE.Mesh(geo, material);
            this._syncMeshPosition(mesh, item);

            const edges = new THREE.LineSegments(
                new THREE.EdgesGeometry(geo),
                new THREE.LineBasicMaterial({ color: 0x1c1409, transparent: true, opacity: 0.3 })
            );
            mesh.add(edges);

            if (item.pallet) this._addPalletContents(mesh, item);
            else mesh.castShadow = mesh.receiveShadow = item.unplaced !== true;
            mesh.userData.baseColor = this._bodyMaterial(mesh).color.clone();

            mesh.userData.sku = item.sku;
            mesh.userData.itemId = item.id ?? null;
            mesh.userData.seq = item.seq ?? null;
            this.itemGroup.add(mesh);
            this.itemMeshes.push(mesh);
            if (item.id != null) this.items.set(item.id, { data: item, mesh });

            const caption = this._captionFor(item, Math.max(l, w));
            if (caption) this._addLabel(caption, mesh, l, h, w);

            return mesh;
        }

        /**
         * Dolu palet: kutu saydam bir kabuk olur (seçim ve sürükleme yine onun üstünden yürür),
         * içine palet tahtaları ve koliler çizilir. Yüzlerce koli tek örneklenmiş ağda toplanır.
         */
        _addPalletContents(mesh, item) {
            const p = item.pallet;
            const turned = item.l !== p.l && item.l === p.w;
            const slab = Math.round(p.type.h * 0.3);
            const offX = (p.l - p.type.l) / 2, offY = (p.w - p.type.w) / 2;

            // Palet: üst tabla ve boydan üç ayak.
            const boards = p.type.h > 0 ? [
                { x: offX, y: offY, z: p.type.h - slab, l: p.type.l, w: p.type.w, h: slab },
                ...[0, 0.43, 0.86].map(at => ({
                    x: offX, y: offY + p.type.w * at, z: 0,
                    l: p.type.l, w: p.type.w * 0.14, h: p.type.h - slab,
                })),
            ] : [];
            const boxes = p.boxes;

            const material = new THREE.MeshStandardMaterial({
                map: cartonSurface(), roughness: 0.82, metalness: 0, wireframe: this.wireframeOn,
            });
            const contents = new THREE.InstancedMesh(cartonBox(1, 1, 1), material, boxes.length);
            const wood = new THREE.InstancedMesh(
                new THREE.BoxGeometry(1, 1, 1),
                new THREE.MeshStandardMaterial({ map: woodSurface(), roughness: 0.9, metalness: 0 }), boards.length);
            const matrix = new THREE.Matrix4(), color = new THREE.Color();
            const unit = new THREE.EdgesGeometry(new THREE.BoxGeometry(1, 1, 1)).attributes.position;
            const lines = new Float32Array((boxes.length + boards.length) * unit.count * 3);

            [...boxes, ...boards].forEach((b, n) => {
                const [x, y, l, w] = turned ? [b.y, b.x, b.w, b.l] : [b.x, b.y, b.l, b.w];
                // Kabuk merkezli; içindekiler onun merkezine göre konur. Yüzeyler çakışmasın diye
                // koliler milimetrik küçük çizilir.
                const size = [l - 2, b.h - 2, w - 2].map(v => v * this.scale);
                const centre = [x + l / 2 - item.l / 2, b.z + b.h / 2 - item.h / 2, y + w / 2 - item.w / 2]
                    .map(v => v * this.scale);
                matrix.makeScale(...size).setPosition(...centre);
                if (n < boxes.length) {
                    contents.setMatrixAt(n, matrix);
                    contents.setColorAt(n, color.setHex(b.colorHex ?? 0x6ba5e7));
                } else {
                    wood.setMatrixAt(n - boxes.length, matrix);
                }
                for (let v = 0; v < unit.count; v++)
                    for (let axis = 0; axis < 3; axis++)
                        lines[(n * unit.count + v) * 3 + axis] =
                            unit.array[v * 3 + axis] * size[axis] + centre[axis];
            });
            castShadows(contents);
            castShadows(wood);

            const edges = new THREE.BufferGeometry();
            edges.setAttribute('position', new THREE.BufferAttribute(lines, 3));
            mesh.add(contents, wood, new THREE.LineSegments(
                edges, new THREE.LineBasicMaterial({ color: 0x0b0d10, transparent: true, opacity: 0.45 })));

            mesh.material.transparent = true;
            mesh.material.opacity = 0;
            mesh.material.depthWrite = false;
            mesh.userData.contents = contents;
        }

        /** Kutunun görünen malzemesi: palette kabuk değil, içindeki koliler. */
        _bodyMaterial(mesh) {
            return (mesh.userData.contents ?? mesh).material;
        }

        /** Domain konumu kutunun sol-alt-arka köşesi; three.js kutuları merkezlidir, yarım ölçü kaydırılır. */
        _syncMeshPosition(mesh, item) {
            // Ayrık görünümde kutu ölçüsü değişmez, yalnız aralar açılır: burundan ve tabandan
            // uzaklaştıkça artan, genişlikte iki yana eşit dağılan kaydırma.
            const e = this.exploded ? EXPLODE : NO_EXPLODE;
            const mid = (this._bayMm?.w ?? 0) / 2;
            const goal = new THREE.Vector3(
                (item.x * e.x + item.l / 2) * this.scale,
                (item.z * e.z + item.h / 2) * this.scale, // Domain Z (yükseklik) -> three.js Y (yukarı)
                (mid + (item.y + item.w / 2 - mid) * e.y) * this.scale
            );
            // Yeni kutu yerinde doğar; sahnedeki kutu yeni yerine kayar.
            if (mesh.parent) this._gliding.set(mesh, goal);
            else mesh.position.copy(goal);
        }

        /** Ayrık görünüm: istifin içi görünsün diye kutuların arası açılır. Taşıma bu sırada kapalıdır. */
        setExploded(on) {
            this._stopDrive();
            this.invalidate();
            this.exploded = on;
            for (const { data, mesh } of this.items.values()) this._syncMeshPosition(mesh, data);
            this._applyVehicleVisibility();
            return on;
        }

        setVehicle(on) {
            this.vehicleOn = on;
            this._applyVehicleVisibility();
            return on;
        }

        /** Kutular kasa sınırını aştığında duvarlar ve ağırlık merkezi yanıltır; ayrıkken gizlenir. */
        _applyVehicleVisibility() {
            const shown = this.vehicleOn && !!this._vehicle;
            this.vehicleGroup.visible = shown;
            this.cogGroup.visible = !this.exploded;
            if (this._bayLines) this._bayLines.visible = !shown || this.exploded;
            if (this._ground) this._ground.position.y = shown ? -this._vehicle.deck : -0.004;
            if (this._under) this._under.visible = shown;
        }

        // ── Araç modeli ─────────────────────────────────────────────────────────

        /**
         * Aracı gerçek ölçüleriyle çizer. spec: { shape: 'van'|'truck'|'semi'|'container',
         * bodyType, deckMm, frontMm, rearMm, wheelbaseMm, fifthMm }; girilmeyen ölçüler kasa boyundan
         * orantılanır. Kasa tabanı y = 0'da kalır, zemin taban yüksekliği kadar aşağı iner.
         * Modelin kendisi loadplan3d-vehicles.js içinde.
         */
        _buildVehicle(spec, L, H, W) {
            this._cutaway = [];
            this._vehicle = null;
            if (!spec) { this._applyVehicleVisibility(); return; }

            const mm = v => (v == null ? null : v * this.scale);
            const semi = spec.shape === 'semi' || spec.shape === 'container';
            const deck = mm(spec.deckMm) || (semi ? 1.2 : spec.shape === 'truck' ? 1.0 : 0.65);
            const front = mm(spec.frontMm) ?? (semi ? Math.min(1.6, L * 0.12) : -0.9);
            const rear = mm(spec.rearMm) ?? L * (semi ? 0.69 : 0.7);
            const drive = semi ? front + (mm(spec.fifthMm) ?? 0.6) : rear;
            const steer = semi ? drive - (mm(spec.wheelbaseMm) ?? 3.8) : front;
            const van = spec.shape === 'van';
            // Panelvanın tekeri tabanın üstüne taşar; ağır araçta taban tekerin üstündedir.
            const radius = van ? 0.34 : Math.min(0.5, deck * 0.45);

            const model = window.rotaVehicleModels.build(THREE, {
                shape: spec.shape, reefer: spec.bodyType === 'ReeferTrailer', deck, front, rear, drive, steer, radius,
            }, { L, H, W }, { surface, tiled, floorSurface, panelSurface });
            this.vehicleGroup.add(model.group);
            this._cutaway = model.faces.map(f => ({ ...f, alpha: null }));
            this._cab = model.cab;
            this._vehicle = { deck, cabFront: model.cabFront, cabRear: model.cabRear };

            castShadows(this.vehicleGroup);
            // Duvar gölge düşürmez: açılıp kapanırken yükün ışığı değişmesin.
            for (const { mesh } of model.faces) mesh.castShadow = false;
            this._applyVehicleVisibility();
        }

        /**
         * Kameraya bakan duvarları ve burundan bakışta kabini gizler. Duvar ani kaybolmaz, soluklaşır;
         * geçiş sürüyorsa true döner. <c>seconds</c> verilmezse (baskı) geçişsiz uygulanır.
         */
        _updateCutaway(seconds = null) {
            if (!this.vehicleGroup.visible || !this._vehicle || !this._bay) return false;

            const eye = this.camera.position;
            let fading = false;
            for (const face of this._cutaway) {
                const { mesh, normal, point } = face;
                // Forklift çalışırken kapı açıktır.
                const shown = !this.exploded && !(this._drive && normal.x > 0) && normal.dot(eye) <= normal.dot(point);
                const goal = shown ? 1 : 0;

                if (seconds == null || face.alpha == null) face.alpha = goal;
                else if (face.alpha !== goal) {
                    face.alpha += (goal - face.alpha) * (1 - Math.exp(-seconds * 12));
                    if (Math.abs(goal - face.alpha) < 0.02) face.alpha = goal;
                    fading = true;
                }

                mesh.visible = face.alpha > 0;
                mesh.material.opacity = face.alpha;
                if (mesh.material.transparent !== face.alpha < 1) {
                    mesh.material.transparent = face.alpha < 1;
                    // Solan duvar derinlik yazarsa arkasındaki etiketleri siler.
                    mesh.material.depthWrite = face.alpha === 1;
                    mesh.material.needsUpdate = true;
                }
            }

            const { L, W } = this._bay;
            const dx = eye.x - L / 2, dz = eye.z - W / 2;
            const fromNose = eye.x < this._vehicle.cabRear && -dx > Math.hypot(dx, dz) * 0.97;
            if (this._cab.visible === fromNose) {
                this._cab.visible = !fromNose;
                this._shadowsStale = true;
                fading = true;
            }
            return fading;
        }

        /** Ağırlık merkezi işaretçisini (varsa) siler ve yeniden çizer — elle taşıma sonrası da çağrılır. */
        updateCentre(centre) {
            while (this.cogGroup.children.length) this._disposeObject(this.cogGroup.children.pop());
            this.invalidate();
            if (!centre || !this._bay) return;
            const { L, H, W } = this._bay;
            this._addCentreOfGravity(centre, L, H, W);
        }

        // ── Elle taşıma / döndürme ──────────────────────────────────────────────
        //
        // Sol tıkla kutu seçilir ve sürüklenir; sürükleme kutunun İLK taban yüksekliğindeki
        // yatay düzlemde izlenir, kutu ise altındaki en yüksek yüzeye "yerçekimiyle" oturur —
        // başka bir kutunun üstüne sürüklemek istiflemek demektir. Geçersiz konum (taşma,
        // çakışma, yetersiz destek) kutuyu kırmızıya boyar; bırakılırsa eski yerine döner.
        // Geçerli bırakma Blazor'a bildirilir; sunucu reddederse yine geri alınır.

        /**
         * Sayfa genelindeki kısayollar: Ctrl/Cmd+Z geri al, 1–9 görünüm, Delete seçili parçayı
         * rampaya indirir. Yazı alanındayken ya da tuval görünmüyorken (başka sekme) devre dışı.
         * Karar .NET tarafında: JS yalnız tuşu adlandırır.
         */
        bindShortcuts(dotnetRef) {
            this._shortcutRef = dotnetRef;
            if (this._onShortcut) return;

            this._onShortcut = e => {
                const ref = this._shortcutRef;
                if (!ref || this.disposed || !this.canvas.isConnected || !this.canvas.offsetParent) return;

                const t = e.target;
                const typing = t && t !== this.canvas && (t.isContentEditable
                    || ['INPUT', 'TEXTAREA', 'SELECT'].includes(t.tagName));
                if (typing || e.altKey) return;

                if (!e.ctrlKey && !e.metaKey && e.key.toLowerCase() === 'f') {
                    e.preventDefault();
                    this.setFullscreen(!this._fullscreen);
                    return;
                }
                if (e.key === 'Escape' && this._fullscreen && this._selectedId == null) {
                    this._leaveFullscreen();
                    return;
                }

                let name = null;
                if ((e.ctrlKey || e.metaKey) && !e.shiftKey && e.key.toLowerCase() === 'z') name = 'undo';
                else if (!e.ctrlKey && !e.metaKey && /^[1-9]$/.test(e.key)) name = 'view:' + e.key;
                else if (!e.ctrlKey && !e.metaKey && (e.key === 'Delete' || e.key === 'Backspace')
                    && this._selectedId != null && !this._itemDrag) name = 'ramp';

                if (!name) return;
                e.preventDefault();
                ref.invokeMethodAsync('OnShortcut', name).catch(() => { });
            };
            window.addEventListener('keydown', this._onShortcut);
        }

        /** Blazor düzenleme modunu açar: geri çağrı köprüsü + klavye odağı. */
        setInteractive(dotnetRef) {
            this.interactive = !!dotnetRef;
            this.dotnetRef = dotnetRef ?? null;
            if (this.interactive) {
                this.canvas.tabIndex = 0;
                this.canvas.style.outline = 'none';
            }
        }

        _ndc(e) {
            const rect = this.canvas.getBoundingClientRect();
            return new THREE.Vector2(
                ((e.clientX - rect.left) / rect.width) * 2 - 1,
                -((e.clientY - rect.top) / rect.height) * 2 + 1
            );
        }

        /** İşaretçinin altındaki parça kaydı ({ data, mesh }) — yoksa null. */
        _pickItem(e) {
            if (!this.itemMeshes.length) return null;
            this._raycaster.setFromCamera(this._ndc(e), this.camera);

            // Alt düğümlere inilmez: kutunun kendisi yeter, etiket ve kenar çizgisi yalnız yavaşlatırdı.
            const shown = this.itemMeshes.filter(mesh => mesh.visible);
            for (const hit of this._raycaster.intersectObjects(shown, false)) {
                let node = hit.object;
                while (node && node.userData?.itemId == null) node = node.parent;
                const id = node?.userData?.itemId;
                if (id != null) return this.items.get(id) ?? null;
            }
            return null;
        }

        /** İşaretçi ışınının verilen dünya yüksekliğindeki (three Y) yatay düzlemle kesişimi. */
        _rayOnPlane(e, planeY) {
            this._raycaster.setFromCamera(this._ndc(e), this.camera);
            const plane = new THREE.Plane(new THREE.Vector3(0, 1, 0), -planeY);
            const out = new THREE.Vector3();
            return this._raycaster.ray.intersectPlane(plane, out) ? out : null;
        }

        /**
         * OrbitCamera'dan önce çağrılır. true dönerse hareket parçanındır, kamera karışmaz.
         * Sağ tık ve shift+sürükleme her zaman kameraya bırakılır (kaydırma).
         */
        _beginItemInteraction(e) {
            if (!this.interactive || this.exploded || e.button !== 0 || e.shiftKey) return false;

            // Aktif bir sürükleme varken ikinci işaretçi (ör. dokunmatikte ikinci parmak) ne
            // yeni bir sürükleme başlatabilir ne de kamerayı oynatabilir — yutulur.
            if (this._itemDrag) {
                // İki parmakla yakınlaştırma çoğu zaman bir kutunun üstünde başlar: henüz
                // taşınmamış kutu bırakılır, iki parmak da kameraya geçer.
                if (e.pointerType !== 'touch' || this._itemDrag.moved) return true;
                const { pointerId } = this._itemDrag;
                this._itemDrag = null;
                this.controls.adopt(pointerId, this._downInfo?.x ?? e.clientX, this._downInfo?.y ?? e.clientY);
                return false;
            }

            const entry = this._pickItem(e);
            this._downInfo = { x: e.clientX, y: e.clientY, pointerId: e.pointerId, hit: entry?.data.id ?? null };
            if (!entry) return false;
            this._stopDrive(); // Kutuya dokunuldu: forklift yolundan çekilir.

            this.canvas.focus?.({ preventScroll: true });
            this._setSelected(entry.data.id);

            // Sunucu yanıtı beklenirken yeni sürükleme başlatılmaz; seçim yine de yapılır.
            if (this._saving) return true;

            const d = entry.data;
            const planeY = d.z * this.scale;
            const grab = this._rayOnPlane(e, planeY);

            this._itemDrag = {
                id: d.id,
                start: { x: d.x, y: d.y, z: d.z, l: d.l, w: d.w, h: d.h },
                planeY,
                // Kutunun tutulduğu nokta korunur — kutu imlecin altında "zıplamaz".
                grabDx: grab ? grab.x / this.scale - d.x : d.l / 2,
                grabDy: grab ? grab.z / this.scale - d.y : d.w / 2,
                moved: false,
                valid: true,
                pointerId: e.pointerId,
            };
            // Kapatma başarısız olabilir (ör. sentetik işaretçi) — sürükleme yine de çalışır,
            // yalnızca işaretçi tuval dışına çıkarsa olaylar başka hedefe gidebilir.
            try { this.canvas.setPointerCapture?.(e.pointerId); } catch { /* zorunlu değil */ }
            this.canvas.style.cursor = 'grabbing';
            return true;
        }

        _moveItemDrag(e) {
            const drag = this._itemDrag;
            if (!drag || e.pointerId !== drag.pointerId) return;

            if (!drag.moved
                && Math.abs(e.clientX - (this._downInfo?.x ?? e.clientX)) < 4
                && Math.abs(e.clientY - (this._downInfo?.y ?? e.clientY)) < 4) return;
            drag.moved = true;

            const entry = this.items.get(drag.id);
            const bay = this._bayMm;
            if (!entry || !bay) return;

            const p = this._rayOnPlane(e, drag.planeY);
            if (!p) return;

            const d = entry.data;
            const snap = v => Math.round(v / SNAP_MM) * SNAP_MM;
            const x = Math.min(Math.max(snap(p.x / this.scale - drag.grabDx), 0), bay.l - d.l);
            const y = Math.min(Math.max(snap(p.z / this.scale - drag.grabDy), 0), bay.w - d.w);
            const z = this._restingZ(d.id, x, y, d.l, d.w);

            drag.valid = z + d.h <= bay.h
                && !this._overlapsAny(d.id, x, y, z, d.l, d.w, d.h)
                && this._hasSupportMm(d.id, x, y, z, d.l, d.w);

            this._applyPlacement(d.id, { x, y, z });
            this._setValidityVisual(entry, !drag.valid);
        }

        _endItemDrag(e) {
            const drag = this._itemDrag;
            if (drag && e.pointerId !== drag.pointerId) return;   // başka işaretçi sürüklemeyi bitiremez

            const down = this._downInfo;
            this._downInfo = null;

            if (drag) {
                this._itemDrag = null;
                try { this.canvas.releasePointerCapture?.(drag.pointerId); } catch { /* kapatılamamıştı */ }
                this.canvas.style.cursor = 'grab';

                const entry = this.items.get(drag.id);
                if (!entry) return;

                if (!drag.moved) return;   // hareketsiz tıklama: seçim zaten yapıldı

                const d = entry.data;
                const changed = d.x !== drag.start.x || d.y !== drag.start.y || d.z !== drag.start.z;

                if (!drag.valid) {
                    this._applyPlacement(drag.id, drag.start);
                    this._applySelectionVisual();
                    return;
                }

                this._applySelectionVisual();
                if (changed) this._notifyPlacement(drag.id, drag.start);
                return;
            }

            // Boşluğa hareketsiz sol tıklama seçimi kaldırır.
            if (down && down.hit == null && down.pointerId === e.pointerId
                && this.interactive && e.button === 0
                && Math.abs(e.clientX - down.x) < 4 && Math.abs(e.clientY - down.y) < 4)
                this._setSelected(null);
        }

        _updateHoverCursor(e) {
            if (!this.interactive || this._itemDrag || this.controls._drag) return;
            this.canvas.style.cursor = this._pickItem(e) ? 'pointer' : 'grab';
        }

        _handleKey(e) {
            if (!this.interactive) return;

            if (e.key === 'Escape') {
                // Escape sürüklemeyi İPTAL eder (standart vazgeçme beklentisi): kutu eski
                // yerine döner, hiçbir şey kaydedilmez; ardından seçim de bırakılır.
                const drag = this._itemDrag;
                if (drag) {
                    this._itemDrag = null;
                    try { this.canvas.releasePointerCapture?.(drag.pointerId); } catch { /* kapatılamamıştı */ }
                    this.canvas.style.cursor = 'grab';
                    this._applyPlacement(drag.id, drag.start);
                    this._applySelectionVisual();
                }
                this._setSelected(null);
                return;
            }

            const pair = { r: 'xy', t: 'xz', y: 'yz' }[e.key.toLowerCase()];
            if (!pair || e.ctrlKey || e.metaKey || e.altKey) return;
            e.preventDefault();
            this.rotateSelected(pair);
        }

        /**
         * Seçili parçayı 90° döndürür: 'xy' yatay çevirme, 'xz'/'yz' yan yatırma. Tabanın
         * merkezi sabit tutulur, kutu yeni ölçüsüyle altındaki yüzeye oturtulur.
         *
         * Dönüş değeri ayrımlı durumdur; Blazor doğru mesajı seçebilsin diye tek bir false'a
         * indirgenmez: 'applied' | 'busy' (kayıt/sürükleme sürüyor) | 'none' (seçim yok) |
         * 'forbidden' (parça bu yönde döndürülemez) | 'invalid' (geometrik olarak sığmıyor).
         */
        rotateSelected(pair) {
            if (!this.interactive) return 'none';
            this._stopDrive();
            if (this._saving || this._itemDrag) return 'busy';
            if (this._selectedId == null) return 'none';

            const entry = this.items.get(this._selectedId);
            const bay = this._bayMm;
            if (!entry || !bay) return 'none';

            const d = entry.data;

            // Parçanın izin bayrakları (Blazor gönderir; tanımsızsa serbest sayılır — test düzeneği).
            const permitted = f => f === undefined || f === true;
            const allowed = pair === 'xy' ? permitted(d.rotXY)
                : pair === 'xz' ? permitted(d.rotXZ)
                : pair === 'yz' ? permitted(d.rotYZ)
                : false;
            if (!allowed) { this._flashInvalid(entry); return 'forbidden'; }

            let { l, w, h } = d;
            if (pair === 'xy') [l, w] = [w, l];
            else if (pair === 'xz') [l, h] = [h, l];
            else if (pair === 'yz') [w, h] = [h, w];
            else return 'none';

            const snap = v => Math.round(v / SNAP_MM) * SNAP_MM;
            const cx = d.x + d.l / 2, cy = d.y + d.w / 2;
            const x = Math.min(Math.max(snap(cx - l / 2), 0), Math.max(0, bay.l - l));
            const y = Math.min(Math.max(snap(cy - w / 2), 0), Math.max(0, bay.w - w));
            const z = this._restingZ(d.id, x, y, l, w);

            const valid = l <= bay.l && w <= bay.w && z + h <= bay.h
                && !this._overlapsAny(d.id, x, y, z, l, w, h)
                && this._hasSupportMm(d.id, x, y, z, l, w);

            if (!valid) { this._flashInvalid(entry); return 'invalid'; }

            const revertTo = { x: d.x, y: d.y, z: d.z, l: d.l, w: d.w, h: d.h };
            this._applyPlacement(d.id, { x, y, z, l, w, h });
            this._notifyPlacement(d.id, revertTo);
            return 'applied';
        }

        /**
         * Sahnedeki yerleşimleri sunucudan gelen güncel değerlerle eşitler — kamera korunur.
         * Kalem kümesi uyuşmuyorsa false döner; çağıran tam render'a düşer.
         */
        syncItems(itemPlacements) {
            this._stopDrive();
            if (this._itemDrag) return true;   // sürükleme sürerken kutuyu elinden çekme

            if (!Array.isArray(itemPlacements) || itemPlacements.length !== this.items.size) return false;
            for (const p of itemPlacements) {
                const known = this.items.get(p.id);
                if (!known) return false;
                // Sıra numarası etikete basılıdır: değiştiyse kutular yeniden çizilmeli.
                if (p.seq != null && p.seq !== known.data.seq) return false;
            }

            for (const p of itemPlacements)
                this._applyPlacement(p.id, { x: p.x, y: p.y, z: p.z, l: p.l, w: p.w, h: p.h });

            return true;
        }

        // ── Geometri denetimleri (mm, sunucudaki PlacementRules ile aynı mantık) ─

        /** Kutunun (x,y) tabanında oturacağı yükseklik: çakışan en yüksek yüzeyin üstü, yoksa taban. */
        _restingZ(id, x, y, l, w) {
            let z = 0;
            for (const [oid, o] of this.items) {
                if (oid === id) continue;
                const d = o.data;
                if (x < d.x + d.l && d.x < x + l && y < d.y + d.w && d.y < y + w)
                    z = Math.max(z, d.z + d.h);
            }
            return z;
        }

        _overlapsAny(id, x, y, z, l, w, h) {
            for (const [oid, o] of this.items) {
                if (oid === id) continue;
                const d = o.data;
                const separated =
                    x + l <= d.x || d.x + d.l <= x ||
                    y + w <= d.y || d.y + d.w <= y ||
                    z + h <= d.z || d.z + d.h <= z;
                if (!separated) return true;
            }
            return false;
        }

        _hasSupportMm(id, x, y, z, l, w) {
            if (z === 0) return true;

            let area = 0;
            for (const [oid, o] of this.items) {
                if (oid === id) continue;
                const d = o.data;
                if (d.z + d.h !== z) continue;

                const ox = Math.max(0, Math.min(x + l, d.x + d.l) - Math.max(x, d.x));
                const oy = Math.max(0, Math.min(y + w, d.y + d.w) - Math.max(y, d.y));
                area += ox * oy;
            }
            return area >= SUPPORT_RATIO * l * w;
        }

        // ── Görsel durum ve kalıcılaştırma ──────────────────────────────────────

        _setSelected(id) {
            if (this._selectedId === id) return;
            this._selectedId = id;
            this._applySelectionVisual();

            const label = id != null ? this.items.get(id)?.data.label ?? null : null;
            this.dotnetRef?.invokeMethodAsync('OnItemSelectionChanged', id ?? null, label)
                .catch(() => { /* sayfa kapanırken köprü kopmuş olabilir */ });
        }

        _applySelectionVisual() {
            this.invalidate();
            for (const [id, entry] of this.items) {
                const selected = id === this._selectedId;
                const material = this._bodyMaterial(entry.mesh);
                material.emissive?.setHex(selected ? 0x1d4ed8 : 0x000000);
                material.emissiveIntensity = selected ? 0.35 : 1;
            }
        }

        _setValidityVisual(entry, invalid) {
            this.invalidate();
            const material = this._bodyMaterial(entry.mesh);
            material.emissive?.setHex(
                invalid ? 0xb91c1c : entry.data.id === this._selectedId ? 0x1d4ed8 : 0x000000);
            material.emissiveIntensity = invalid ? 0.55 : 0.35;
        }

        /** Geçersiz döndürme denemesi: kutu kısa bir an kırmızı yanar. */
        _flashInvalid(entry) {
            // Önceki zamanlayıcı iptal edilir; tuş tekrarında üst üste binen zamanlayıcılar
            // kırmızıyı erken söndürüp titremeye yol açıyordu.
            if (entry.flashTimer) clearTimeout(entry.flashTimer);

            this._setValidityVisual(entry, true);
            entry.flashTimer = setTimeout(() => {
                entry.flashTimer = null;
                if (!this.disposed && this.items.get(entry.data.id) === entry)
                    this._setValidityVisual(entry, false);
            }, 280);
        }

        /**
         * Parçanın veri kaydını ve sahnedeki kutusunu yeni yerleşime getirir. Ölçü değiştiyse
         * (döndürme) kutu kenar ve etiketleriyle baştan kurulur; yalnız konum değiştiyse taşınır.
         */
        _applyPlacement(id, placement) {
            const entry = this.items.get(id);
            if (!entry) return;

            const d = entry.data;
            const next = { ...d, ...placement };
            const dimsChanged = next.l !== d.l || next.w !== d.w || next.h !== d.h;
            Object.assign(d, next);

            this.invalidate();
            if (!dimsChanged) {
                this._syncMeshPosition(entry.mesh, d);
                return;
            }

            // Ölçü değişti: kutu yeni ölçüsüyle eski kutunun yerinden yenisine kayar.
            const from = entry.mesh.position.clone();
            this._removeItemMesh(entry);
            const mesh = this._addItemMesh(d);
            this._gliding.set(mesh, mesh.position.clone());
            mesh.position.copy(from);
            this._applySelectionVisual();
        }

        _removeItemMesh(entry) {
            this._gliding.delete(entry.mesh);
            this.labelPlanes = this.labelPlanes.filter(plane => plane.parent !== entry.mesh);
            this.itemMeshes = this.itemMeshes.filter(mesh => mesh !== entry.mesh);
            this.itemGroup.remove(entry.mesh);
            this._disposeObject(entry.mesh);
            this.items.delete(entry.data.id);
        }

        /**
         * Yerleşimi Blazor'a bildirir; sunucu (ya da köprü) reddederse kutu eski yerine döner.
         * Yanıt gelene dek yeni sürükleme/döndürme alınmaz — üst üste binen istekler son
         * yazanın kazandığı belirsiz bir plan bırakırdı.
         */
        async _notifyPlacement(id, revertTo) {
            const entry = this.items.get(id);
            if (!entry) return;

            if (!this.dotnetRef) return;   // düzenleme görsel modda: kalıcılaştırma yok

            this._saving = true;
            try {
                const d = entry.data;
                const accepted = await this.dotnetRef.invokeMethodAsync(
                    'OnItemPlacementChangedAsync',
                    { id: d.id, x: d.x, y: d.y, z: d.z, l: d.l, w: d.w, h: d.h });

                if (accepted !== true) this._applyPlacement(id, revertTo);
            } catch (error) {
                console.error('[rotaLoadPlan3D] yerleşim kaydedilemedi:', error);
                this._applyPlacement(id, revertTo);
            } finally {
                this._saving = false;
            }
        }

        /**
         * Ağırlık merkezi işaretçisi: küre + tabana inen dikey çizgi + orta eksen.
         * Yükün nereye yığıldığını tek bakışta gösterir; aks dengesi uyarısıyla birlikte okunur.
         */
        _addCentreOfGravity(centre, L, H, W) {
            const x = centre.xMm * this.scale;
            const y = centre.zMm * this.scale;   // Domain Z (yükseklik) -> three.js Y
            const z = centre.yMm * this.scale;

            const marker = new THREE.Mesh(
                new THREE.SphereGeometry(Math.max(0.06, Math.min(L, W) * 0.03), 20, 16),
                new THREE.MeshStandardMaterial({ color: 0xff3355, emissive: 0x551119, roughness: 0.3 })
            );
            marker.position.set(x, y, z);
            this.cogGroup.add(marker);

            // Tabana inen dikey çizgi — merkezin zemindeki izdüşümü.
            const drop = new THREE.Line(
                new THREE.BufferGeometry().setFromPoints([
                    new THREE.Vector3(x, y, z),
                    new THREE.Vector3(x, 0, z),
                ]),
                new THREE.LineDashedMaterial({ color: 0xff3355, dashSize: 0.08, gapSize: 0.05 })
            );
            drop.computeLineDistances();
            this.cogGroup.add(drop);

            // Kasa orta ekseni — merkezin ne kadar saptığı gözle görülsün.
            const axis = new THREE.Line(
                new THREE.BufferGeometry().setFromPoints([
                    new THREE.Vector3(0, 0.002, W / 2),
                    new THREE.Vector3(L, 0.002, W / 2),
                ]),
                new THREE.LineBasicMaterial({ color: 0x6ba5e7, transparent: true, opacity: 0.4 })
            );
            this.cogGroup.add(axis);
        }

        /** Açının bakış yönü: hedeften kameraya birim vektör. */
        _viewDirection(view) {
            switch (view) {
                // Tam dikeyde lookAt tekilleşir; kamera z'de zerre kadar kaydırılır.
                case 'top': return new THREE.Vector3(0, 1, 0.001).normalize();
                case 'side': return new THREE.Vector3(0, 0, 1);
                case 'door': return new THREE.Vector3(1, 0, 0);
                case 'nose': return new THREE.Vector3(-1, 0, 0);
                default: return new THREE.Vector3(0.52, 0.42, 0.8).normalize();
            }
        }

        /**
         * Hacmin sekiz köşesini de kareye sığdıran en yakın kamera uzaklığı (hacmin merkezinden).
         * Köşeler tek tek hesaplanır: 3 m'lik panelvandan 13,6 m'lik tıra, dar telefondan tam ekrana
         * kadar araç kareyi aynı oranda doldurur ve yakındaki köşe taşmaz.
         */
        _fitDistance(view, dock = false) {
            const { L, H, W } = this._frameBox(dock);
            const back = this._viewDirection(view);
            const right = new THREE.Vector3(0, 1, 0).cross(back).normalize();
            const up = back.clone().cross(right);

            // Araç çubukları tuvalin üstünü ve altını kapatır; araç aradaki alana sığar.
            const height = this.canvas.clientHeight || 1;
            const clear = this._capturing ? 1 : Math.max(0.6, (height - 130) / height);
            const tanV = Math.tan((this.camera.fov * Math.PI) / 360);
            const tanH = tanV * (this.camera.aspect || 1);

            let distance = 1;
            const corner = new THREE.Vector3();
            for (const x of [-L / 2, L / 2])
                for (const y of [-H / 2, H / 2])
                    for (const z of [-W / 2, W / 2]) {
                        corner.set(x, y, z);
                        const reach = Math.max(
                            Math.abs(corner.dot(right)) / (tanH * 0.93), Math.abs(corner.dot(up)) / (tanV * clear * 0.95));
                        distance = Math.max(distance, corner.dot(back) + reach);
                    }
            return distance;
        }

        /** Çerçevelenecek hacim: yük alanı, araç modeli açıksa kabin ve tekerlekler de. */
        _frameBox(dock = false) {
            const bay = this._bay ?? { L: 2, H: 2, W: 2 };
            const e = this.exploded ? EXPLODE : NO_EXPLODE;
            const L = bay.L * e.x + (dock ? DOCK_M - 1 : 0), H = bay.H * e.z, W = bay.W * e.y;
            const model = this.vehicleGroup.visible ? this._vehicle : null;
            const x0 = model ? model.cabFront : 0;
            const y0 = model ? -model.deck : 0;
            return {
                L: L - x0, H: H - y0, W,
                center: new THREE.Vector3((L + x0) / 2, (H + y0) / 2, bay.W / 2),
            };
        }

        _frameCamera() {
            this._fit = this._fitDistance('iso');
            this.controls.minDistance = 1.2;
            this.controls.maxDistance = this._fit * 3;
            this.setView('iso');
        }

        /**
         * Hazır açıya geçer. <c>smooth</c> kamerayı yumuşakça götürür; <c>dock</c> forklift
         * oynarken kapının önündeki rampayı da kareye alır.
         */
        setView(view, { smooth = false, dock = false } = {}) {
            const key = VIEWS.includes(view) ? view : 'iso';
            const { center } = this._frameBox(dock);
            const position = this._viewDirection(key).multiplyScalar(this._fitDistance(key, dock)).add(center);

            const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
            if (smooth && !calm) this.controls.flyTo(position, center);
            else this.controls.setFromPosition(position, center);
            this._viewKey = key;
            this._dockFramed = dock;
        }

        /**
         * Kutunun üstüne yapıştırılacak etikette ne yazacağı: büyük punto sıra numarası,
         * altında kalemin adı.
         * Numara sağdaki "Yükleme sırası" listesindeki satır numarasıyla aynıdır — yükleyici
         * kâğıttaki sırayı kasadaki kutuyla eşleştirebilsin diye.
         *
         * Etiket kutunun yüzüne sığmak zorunda; bu yüzden dar kolide ad okunmaz boyuta iner
         * ve yalnız numara bırakılır. Kasa başındaki
         * yükleyicinin ihtiyaç duyduğu bilgi zaten numara, adı listede aynı numarayla yazıyor.
         */
        _captionFor(item, footprint) {
            const seq = item.seq ? String(item.seq) : null;
            const name = (item.label ?? item.sku ?? '').trim();

            // Ölçü + ağırlık satırı: yükleyici doğru koliyi aldığını adıyla değil çoğu zaman
            // ölçüsüyle doğrular. Döndürmede kutu yeniden kurulduğu için satır güncel kalır.
            const meta = this._metaFor(item);

            if (!name) return seq ? { seq, meta: footprint < 1.0 ? null : meta } : null;
            if (!seq) return { name, meta: footprint < 1.0 ? null : meta };
            if (footprint < 1.0) return { seq };

            return { seq, name: name.length > 22 ? name.slice(0, 21).trimEnd() + '…' : name, meta };
        }

        /** "1200×800×1000 · 400 kg" — ölçüler mm (kenar çubuğundaki listeyle aynı biçim). */
        _metaFor(item) {
            if (!item.l || !item.w || !item.h) return null;

            const dims = `${item.l}×${item.w}×${item.h}`;
            if (item.weightKg == null || item.weightKg <= 0) return dims;

            // 10 kg üstü tam sayı yeter; hafif koli için tek ondalık anlamlı.
            const kg = item.weightKg >= 10
                ? Math.round(item.weightKg)
                : Math.round(item.weightKg * 10) / 10;

            return `${dims} · ${kg} kg`;
        }

        /**
         * Etiketi kutunun yüzeylerine <b>yapıştırır</b>.
         *
         * <p>Önce sahnede kutunun üstünde havada duran bir sprite vardı. Havada duran etiket
         * iki sorun çıkarıyordu: yığılmış kolilerde üstteki kutunun etiketi alttakinin
         * üstüne düşüp hangisine ait olduğu karışıyordu, ve kalabalık bir kasada etiketler
         * birbirinin önüne geçiyordu. Yüzeye yapışan etikette bu belirsizlik yok —
         * gerçek bir koli etiketi gibi, hangi kutuya aitse onun üstünde duruyor.</p>
         *
         * <p>Etiket beş yüze birden konuyor (üst + dört yan). Tek yüze koymak yetmiyor:
         * yatık bir etiket üstten okunur ama yandan bakınca kenarından görünür, dik bir
         * etiket de tam tersi. Alt yüz atlanıyor — zemine bakan tarafı kimse görmüyor.</p>
         *
         * <p>Malzeme ışıkla gölgeleniyor (MeshBasicMaterial değil): kutuyla aynı ışığı
         * almayan bir etiket, yapıştırılmış değil üstüne bindirilmiş görünürdü. Gölgede
         * kalan yüzde bile okunuyor, çünkü sahnedeki ortam ışığı 0.55.</p>
         */
        _addLabel(caption, mesh, l, h, w) {
            const texture = this._labelTexture(caption);
            const aspect = texture.image.width / texture.image.height;

            // Malzeme beş yüzde ortak: doku bir kez üretiliyor, beş kez değil.
            const material = new THREE.MeshStandardMaterial({
                map: texture,
                transparent: true,
                depthWrite: false,
                roughness: 0.9,     // kâğıt mat; parlak bir etiket plastik gibi durur
                metalness: 0,
                // Yüzeyle aynı düzlemde duran iki yüzey titreşir (z-kavgası). Küçük bir
                // fiziksel kaydırma yeterli değil, derinlik testi de öne alınıyor.
                polygonOffset: true,
                polygonOffsetFactor: -4,
                polygonOffsetUnits: -4,
            });

            // Yüzler: yüzün ölçüleri, merkezden kaydırma yönü ve düzlemin dönüşü.
            // Düzlemin varsayılan normali +Z; her yüz için oraya döndürülüyor.
            const faces = [
                { fw: l, fh: w, offset: [0, h / 2, 0], rot: [-Math.PI / 2, 0, 0] },  // üst
                { fw: l, fh: h, offset: [0, 0, w / 2], rot: [0, 0, 0] },             // ön  (+Z)
                { fw: l, fh: h, offset: [0, 0, -w / 2], rot: [0, Math.PI, 0] },      // arka (-Z)
                { fw: w, fh: h, offset: [l / 2, 0, 0], rot: [0, Math.PI / 2, 0] },   // sağ (+X)
                { fw: w, fh: h, offset: [-l / 2, 0, 0], rot: [0, -Math.PI / 2, 0] }, // sol (-X)
            ];

            // Beş yüz tek ağda birleşir: kutu başına beş değil bir çizim çağrısı.
            const position = [], normal = [], uv = [];
            for (const face of faces) {
                // Etiket yüzün yaklaşık üçte ikisini kaplıyor. Daha büyüğü kaplama gibi
                // duruyor, kutunun rengini yutuyor ve yapıştırılmış hissini bozuyor;
                // daha küçüğü tır ölçeğinde okunmuyor.
                const availableW = face.fw * 0.66;
                const availableH = face.fh * 0.66;

                let width = Math.min(availableW, availableH * aspect);
                let height = width / aspect;

                // Okunmayacak kadar küçük etiket çizilmiyor: kalabalık kasada gereksiz
                // yüzey ve gürültü demek.
                if (width < 0.07) continue;

                const plane = new THREE.PlaneGeometry(width, height).toNonIndexed();

                // Yüzeyin bir tık dışında: tam üstüne oturtmak z-kavgası yaratıyor.
                const epsilon = 0.0015;
                const at = face.offset.map(v => v + Math.sign(v) * epsilon);
                plane.applyMatrix4(new THREE.Matrix4()
                    .makeRotationFromEuler(new THREE.Euler(...face.rot)).setPosition(...at));
                position.push(...plane.attributes.position.array);
                normal.push(...plane.attributes.normal.array);
                uv.push(...plane.attributes.uv.array);
                plane.dispose();
            }

            if (!position.length) { texture.dispose(); material.dispose(); return; }

            const geometry = new THREE.BufferGeometry();
            geometry.setAttribute('position', new THREE.Float32BufferAttribute(position, 3));
            geometry.setAttribute('normal', new THREE.Float32BufferAttribute(normal, 3));
            geometry.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));

            // Etiket kutunun ÇOCUĞU: kutu elle taşındığında kendiliğinden birlikte gider.
            const label = new THREE.Mesh(geometry, material);
            label.receiveShadow = true;
            label.visible = this.labelsOn;
            mesh.add(label);
            this.labelPlanes.push(label);
        }

        /**
         * Etiketin kendisini çizer: kâğıt zemin, solda amber şerit, büyük sıra numarası ve
         * altında kalemin adı.
         *
         * <p>Zemin açık: gerçek koli etiketi beyaz kâğıt ve kutunun rengi ne olursa olsun
         * üstünde okunuyor. Koyu zeminli bir etiket koyu koliye yapıştırılınca kayboluyor,
         * açık zeminli olan ikisinde de duruyor.</p>
         *
         * <p>Numara ve ad ayrı punto: tek satıra sığdırılsaydı ikisi de kutunun genişliğine
         * bölünür ve tır ölçeğinde numara da okunmaz olurdu. İki satırda numara büyük
         * kalıyor, ad ise yakınlaşınca okunuyor.</p>
         */
        _labelTexture(caption) {
            const pad = 30, seqPx = 88, namePx = 34, metaPx = 27, stripe = 16;
            const canvas = document.createElement('canvas');
            const measure = canvas.getContext('2d');

            const font = (px, weight = 700) =>
                `${weight} ${px}px system-ui, -apple-system, "Segoe UI", sans-serif`;

            measure.font = font(seqPx);
            const seqWidth = caption.seq ? Math.ceil(measure.measureText(caption.seq).width) : 0;

            measure.font = font(namePx, 600);
            const nameWidth = caption.name ? Math.ceil(measure.measureText(caption.name).width) : 0;

            measure.font = font(metaPx, 600);
            const metaWidth = caption.meta ? Math.ceil(measure.measureText(caption.meta).width) : 0;

            const seqLine = caption.seq ? Math.round(seqPx * 1.1) : 0;
            const nameLine = caption.name ? Math.round(namePx * 1.5) : 0;
            const metaLine = caption.meta ? Math.round(metaPx * 1.5) : 0;

            // En az 2:1: dar bir etiket kutunun yüzüne sığdırılırken çok küçülüyor.
            const contentWidth = Math.max(seqWidth, nameWidth, metaWidth) + pad * 2 + stripe;
            const contentHeight = seqLine + nameLine + metaLine + pad;

            const width = Math.max(contentWidth, Math.round(contentHeight * 1.6)), height = contentHeight;
            const density = this._labelScale ?? 1;
            canvas.width = Math.round(width * density);
            canvas.height = Math.round(height * density);

            // Ölçü ataması bağlamı sıfırlar; çizim ayarları bundan sonra kurulmalı.
            const g = canvas.getContext('2d');
            g.scale(density, density);
            g.textAlign = 'center';
            g.textBaseline = 'middle';

            // Kâğıt zemin.
            g.fillStyle = '#f4f6f9';
            this._roundRect(g, 0, 0, width, height, 10);
            g.fill();

            // İnce kenarlık: etiketin sınırı kutunun rengine karışmasın.
            g.strokeStyle = 'rgba(15, 30, 51, 0.35)';
            g.lineWidth = 3;
            this._roundRect(g, 1.5, 1.5, width - 3, height - 3, 9);
            g.stroke();

            // Marka şeridi — etiketi Rota'nın işi olarak işaretliyor.
            g.fillStyle = '#f59e0b';
            g.beginPath();
            g.rect(0, 0, stripe, height);
            g.fill();

            const textCentre = stripe + (width - stripe) / 2;
            let y = pad / 2;

            if (caption.seq) {
                g.font = font(seqPx);
                g.fillStyle = '#0f1e33';
                g.fillText(caption.seq, textCentre, y + seqLine / 2);
                y += seqLine;
            }
            if (caption.name) {
                g.font = font(namePx, 600);
                g.fillStyle = '#44576f';
                g.fillText(caption.name, textCentre, y + nameLine / 2);
                y += nameLine;
            }
            if (caption.meta) {
                g.font = font(metaPx, 600);
                g.fillStyle = '#64748b';   // ad satırından bir ton açık: bilgi hiyerarşisi korunur
                g.fillText(caption.meta, textCentre, y + metaLine / 2);
            }

            const texture = new THREE.CanvasTexture(canvas);
            texture.anisotropy = 8;   // yatık yüzeyden bakınca bulanıklaşmasın
            texture.colorSpace = THREE.SRGBColorSpace;

            return texture;
        }

        _roundRect(ctx, x, y, w, h, r) {
            ctx.beginPath();
            ctx.moveTo(x + r, y);
            ctx.arcTo(x + w, y, x + w, y + h, r);
            ctx.arcTo(x + w, y + h, x, y + h, r);
            ctx.arcTo(x, y + h, x, y, r);
            ctx.arcTo(x, y, x + w, y, r);
            ctx.closePath();
        }

        setLabels(on) {
            this.labelsOn = on;
            for (const plane of this.labelPlanes) plane.visible = on;
        }

        toggleLabels() {
            this.setLabels(!this.labelsOn);
            return this.labelsOn;
        }

        /**
         * Adım oynatıcısı: sırası <c>last</c>'tan büyük kutuları gizler, <c>first..last</c>
         * aralığını (o adımın kutuları) parlatır, öncekileri soluklaştırır. <c>last</c> null ise
         * tam görünüme döner.
         */
        showSteps(first, last) {
            this._stopDrive();
            for (const mesh of this.itemMeshes) {
                const seq = mesh.userData.seq;
                if (seq == null) continue;
                const material = this._bodyMaterial(mesh);
                const base = mesh.userData.baseColor;

                if (last == null) {
                    mesh.visible = true;
                    material.emissive?.setHex(0x000000);
                    material.color.copy(base);
                    continue;
                }

                // Önceden yüklenenler saydamlaşmaz, soluklaşır: istif gerçek bir yük gibi kalır.
                mesh.visible = seq <= last;
                const current = seq >= first && seq <= last;
                material.emissive?.setHex(current ? 0x4a2c00 : 0x000000);
                material.emissiveIntensity = 1;
                material.color.copy(base);
                if (!current) material.color.lerp(DONE_TINT ??= new THREE.Color(0x9aa3ad), 0.62);
            }
            this.invalidate();
            // Rampa için geri çekilen kamera tam görünümde eski açısına döner.
            if (last == null && this._dockFramed && this._viewKey) this.setView(this._viewKey, { smooth: true });
        }

        // ── Forklift ────────────────────────────────────────────────────────────
        //
        // Adımın kutuları sefer sefer rampadan alınıp yerine konur. Yalnız görseldir: kutuların
        // gerçek konumu hiç değişmez; animasyon yarıda kesilirse hepsi yerine döner.

        /**
         * Adımı forkliftle oynatır. Söz, son kutu yerine konunca true; kesilirse ya da
         * oynatılamazsa (ayrık görünüm, hareketi azaltma tercihi) false döner.
         */
        playStep(first, last) {
            this.showSteps(first, last);
            if (first == null || last == null || this.exploded || !this._bay
                || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return Promise.resolve(false);

            const meshes = this.itemMeshes
                .filter(m => m.userData.seq >= first && m.userData.seq <= last)
                .sort((a, b) => a.userData.seq - b.userData.seq);
            if (!meshes.length) return Promise.resolve(false);

            this._settle();
            if (this._viewKey && !this._dockFramed) this.setView(this._viewKey, { smooth: true, dock: true });

            const homes = new Map(meshes.map(m => [m, m.position.clone()]));
            for (const mesh of meshes) mesh.visible = false;

            // Kalabalık adımda her sefer oynatılmaz: aradakiler doğrudan yerinde belirir.
            const trips = this._tripsFor(meshes);
            const stride = Math.ceil(trips.length / MAX_TRIPS);
            const shown = [];
            for (let n = 0; n < trips.length; n += stride) {
                const chunk = trips.slice(n, n + stride);
                const load = chunk.pop();
                shown.push({ load, placed: chunk.flat(), box: this._boundsOf(load) });
            }

            const truck = this._buildForklift(Math.max(...shown.map(({ box }) => box.min.y)));
            return new Promise(resolve => {
                this._drive = {
                    homes, trips: shown, truck, resolve,
                    index: 0, t: 0, at: performance.now(),
                    duration: shown.length > 2 ? 1300 : 2100,
                };
            });
        }

        /** Sıradaki kutuları çatalın bir seferde taşıyabileceği yığınlara ayırır. */
        _tripsFor(meshes) {
            const trips = [];
            let load = [];
            for (const mesh of meshes) {
                const { min, max } = this._boundsOf([...load, mesh]);
                const fits = max.x - min.x <= TRIP_M && max.z - min.z <= TRIP_M && max.y - min.y <= TRIP_HEIGHT_M;
                if (load.length && !fits) {
                    trips.push(load);
                    load = [];
                }
                load.push(mesh);
            }
            trips.push(load);
            return trips;
        }

        _boundsOf(meshes) {
            const box = new THREE.Box3();
            const half = new THREE.Vector3();
            for (const mesh of meshes) {
                const { width, height, depth } = mesh.geometry.parameters;
                half.set(width / 2, height / 2, depth / 2);
                box.expandByPoint(mesh.position.clone().sub(half));
                box.expandByPoint(mesh.position.clone().add(half));
            }
            return box;
        }

        /** Forklift (burnu -X'e bakar, sıfır noktası çatal dibi) ve kapının önündeki rampa; modeller
         *  loadplan3d-vehicles.js içinde. Forklift bir kez kurulur, sonraki adımlarda yeniden kullanılır.
         *  `reach` adımdaki en yüksek tabandır: yük siperi orada tavanı aşmayacak boya iner. */
        _buildForklift(reach) {
            const { L, H, W } = this._bay;
            const s = Math.min(1, W * 0.75 / 1.15, H * 0.92 / 2.1);
            this._forklift ??= window.rotaVehicleModels.forklift(THREE);
            const { group: truck, mast, forks, backrest, axles } = this._forklift;
            truck.scale.setScalar(s);
            backrest.fit((H - reach - 0.08) / s);

            // Rampa, kasa tabanı hizasında.
            const depth = this.vehicleGroup.visible && this._vehicle ? this._vehicle.deck : 0.06;
            this.forkliftGroup.add(truck, window.rotaVehicleModels.dock(
                THREE, { L, W }, depth, DOCK_M, { tiled, concreteSurface }));

            castShadows(this.forkliftGroup);
            return { truck, mast, forks, axles, scale: s };
        }

        _advanceDrive(now) {
            const drive = this._drive;
            // Sekme arka plandayken kare gelmez; dönüşte animasyon sıçramasın.
            drive.t += Math.min(now - drive.at, 100) / drive.duration;
            drive.at = now;

            const { load, placed, box } = drive.trips[drive.index];
            const t = Math.min(drive.t, 1);
            const ease = (from, to) => {
                const k = Math.min(1, Math.max(0, (t - from) / (to - from)));
                return k * k * (3 - 2 * k);
            };

            const far = Math.max(0.4, this._bay.L + 1.2 - box.min.x);          // rampadaki başlangıç
            const near = Math.min(far, box.max.x - box.min.x + 0.2);           // hedefin hemen önü
            const floor = box.min.y, carry = 0.12 - floor, above = 0.05;

            // Yaklaş → çatalı kaldır → yerine it → indir → boş dön.
            const dx = far + (near - far) * ease(0, 0.48) - near * ease(0.58, 0.7);
            const dy = carry + (above - carry) * ease(0.46, 0.6) - above * ease(0.7, 0.76);
            const back = far * ease(0.78, 1);

            for (const mesh of placed) mesh.visible = true;
            for (const mesh of load) {
                const home = drive.homes.get(mesh);
                mesh.visible = true;
                mesh.position.set(home.x + dx, home.y + dy, home.z);
            }

            // Çatal yükün altında, ayna yükün kapı tarafındaki yüzüne dayalı.
            const { truck, mast, forks, axles, scale } = drive.truck;
            const lift = Math.max(0.045, floor + dy + (0.045 - floor) * ease(0.86, 1));
            truck.position.set(box.max.x + dx + back, 0, (box.min.z + box.max.z) / 2);
            for (const { part, radius } of axles) part.rotation.z = -truck.position.x / (radius * scale);
            forks.position.y = lift / scale;
            mast.position.y = Math.max(0, lift / scale + 0.6 - 1.95);

            if (drive.t < 1) return;
            drive.t = 0;
            if (++drive.index === drive.trips.length) this._stopDrive(true);
        }

        /** Animasyonu bitirir: kutular yerine, forklift ve rampa sahneden. */
        _stopDrive(completed = false) {
            const drive = this._drive;
            if (!drive) return;
            this._drive = null;
            for (const [mesh, home] of drive.homes) {
                mesh.position.copy(home);
                mesh.visible = true;
            }
            if (this._forklift) this.forkliftGroup.remove(this._forklift.group);   // saklanır, silinmez
            while (this.forkliftGroup.children.length) this._disposeObject(this.forkliftGroup.children.pop());
            this.invalidate();
            drive.resolve(completed);
        }

        toggleWireframe() {
            this.wireframeOn = !this.wireframeOn;
            for (const mesh of this.itemMeshes) {
                this._bodyMaterial(mesh).wireframe = this.wireframeOn;
            }
        }

        /**
         * Verilen açıyı PNG veri adresi olarak döndürür.
         *
         * Kamera yerleştirildikten sonra **aynı JS turunda** render edilip okunur:
         * WebGL çizim tamponu, varsayılan olarak kare sonunda geçersizleşir
         * (preserveDrawingBuffer kapalı) ve bir sonraki turda toDataURL boş resim verir.
         * Tamponu sürekli saklamak yerine — her karede bellek maliyeti demek olurdu —
         * yalnız yakalama anında senkron çizmek yeterli.
         *
         * Genişlik/yükseklik verilirse tuval geçici olarak o ölçüye alınır: ekrandaki
         * 400 piksellik görüntü kâğıda basıldığında bulanık çıkar.
         */
        capture(view, width, height, type = 'image/png', quality = undefined) {
            this._stopDrive();
            this._settle();
            const { clientWidth, clientHeight } = this.canvas;
            const w = width || clientWidth;
            const h = height || clientHeight;
            const camera = this.controls.snapshot();
            const { _viewKey, _dockFramed } = this;

            // Ölçü ve en-boy oranı kamera yerleşmeden önce ayarlanır: geri çekilme mesafesi
            // en-boy oranına bağlı, sonra değiştirilirse baskı ekrandakinden farklı çerçevelenir.
            this.renderer.setPixelRatio(this._fullRatio);
            this.renderer.setSize(w, h, false);
            this.camera.aspect = w / h;
            this.camera.updateProjectionMatrix();

            this._capturing = true;
            if (view) this.setView(view);
            this._capturing = false;

            this._updateCutaway();
            this._shadowsStale = true;
            this._draw();
            const data = this.canvas.toDataURL(type, quality);

            // Kullanıcının baktığı yer ve ekran ölçüsü aynen geri gelir.
            this.controls.restore(camera);
            Object.assign(this, { _viewKey, _dockFramed });
            this.camera.aspect = clientWidth / clientHeight || 1;
            this.camera.updateProjectionMatrix();
            this.renderer.setSize(clientWidth, clientHeight, false);
            this._updateCutaway();
            this.invalidate();
            this._draw();

            return data;
        }

        // ── Tam ekran ───────────────────────────────────────────────────────────
        //
        // Tuval değil bütün sayfa tam ekrana alınır, sahne kabı da onu kaplar: bildirimler ve
        // ipuçları sayfanın kökünde çizildiği için yalnız kap tam ekran olsa görünmezlerdi.
        // Tarayıcı tam ekranı desteklemese bile (iPhone) sahne sayfayı kaplar.

        async setFullscreen(on) {
            if (on === this._fullscreen) return;
            if (!on) { this._leaveFullscreen(); return; }

            const stage = this.canvas.closest('.loadplan-stage');
            if (!stage) return;
            this._fullscreen = true;
            stage.setAttribute('data-fullscreen', '');
            document.documentElement.setAttribute('data-loadplan-fullscreen', '');
            this._shortcutRef?.invokeMethodAsync('OnFullscreenChanged', true).catch(() => { });
            if (!document.fullscreenElement)
                try { await document.documentElement.requestFullscreen?.(); } catch { /* sayfa içi büyük görünüm yeter */ }
            // Tarayıcı geç yanıt verdiyse kullanıcı bu arada çıkmış olabilir.
            if (!this._fullscreen && document.fullscreenElement) document.exitFullscreen?.().catch(() => { });
        }

        _leaveFullscreen() {
            if (!this._fullscreen) return;
            this._fullscreen = false;
            this.canvas.closest('.loadplan-stage')?.removeAttribute('data-fullscreen');
            document.documentElement.removeAttribute('data-loadplan-fullscreen');
            if (document.fullscreenElement) document.exitFullscreen?.().catch(() => { });
            this._shortcutRef?.invokeMethodAsync('OnFullscreenChanged', false).catch(() => { });
        }

        /**
         * Baskı yakalamaları için: araç modeli ve ayrık görünüm geçici olarak kapatılır ki
         * kâğıtta kasa kareyi doldursun ve kutular gerçek yerinde görünsün. Gökyüzü ve beton da
         * çizilmez: beyaz kâğıtta gri zemin yalnız mürekkep harcar.
         */
        withPlainScene(work) {
            const { vehicleOn, exploded } = this;
            const { background } = this.scene;
            this.setVehicle(false);
            this.setExploded(false);
            this.scene.background = new THREE.Color(0xffffff);
            this._ground.visible = false;
            try { return work(); }
            finally {
                this.scene.background = background;
                this._ground.visible = true;
                this.setVehicle(vehicleOn);
                this.setExploded(exploded);
            }
        }

        /**
         * Nesneyi alt ağacıyla birlikte serbest bırakır: kutunun çocuğu olan kenar çizgileri ve
         * etiket düzlemleri de GPU kaynaklarını tutuyor. Etiket dokusu tuvalden üretiliyor;
         * malzemeyle birlikte bırakılmazsa her yeniden planlamada GPU'da bir doku daha birikir.
         */
        _disposeObject(obj) {
            obj.traverse(node => {
                node.geometry?.dispose?.();
                if (!node.material?.map?.userData.shared) node.material?.map?.dispose?.();
                node.material?.dispose?.();
            });
        }

        _clear() {
            this._stopDrive();
            for (const group of [this.bayGroup, this.vehicleGroup, this.itemGroup, this.labelGroup, this.cogGroup]) {
                while (group.children.length) this._disposeObject(group.children.pop());
            }
            this.itemMeshes = [];
            this.items = new Map();
            this.labelPlanes = [];
            this._gliding.clear();
            this._itemDrag = null;
        }

        dispose() {
            this._leaveFullscreen();
            this.disposed = true;
            document.removeEventListener('fullscreenchange', this._onFullscreen);
            if (this._raf) cancelAnimationFrame(this._raf);
            this._observer?.disconnect();
            window.removeEventListener('pointermove', this._onItemMove);
            window.removeEventListener('pointerup', this._onItemUp);
            this.canvas.removeEventListener('pointermove', this._onHover);
            this.canvas.removeEventListener('keydown', this._onKey);
            if (this._onShortcut) window.removeEventListener('keydown', this._onShortcut);
            this._shortcutRef = null;
            this.dotnetRef = null;
            this.controls.dispose();
            this._clear();
            if (this._forklift) this._disposeObject(this._forklift.group);
            this._environment.dispose();
            this._sun.shadow.dispose();
            this.renderer.dispose();
        }
    }

    /** canvasId -> sahne. Sahne asenkron kurulduğu için önce söz (promise) tutulur. */
    const instances = new Map();

    async function sceneFor(canvasId) {
        const pending = instances.get(canvasId);
        const scene = pending ? await pending : null;
        scene?.invalidate();   // her çağrı sahneyi değiştirebilir; durağan döngü uyanır
        return scene;
    }

    window.rotaLoadPlan3D = {
        /**
         * three.js'i (ilk çağrıda) indirir ve sahneyi kurar. Blazor bu çağrıyı await ettiği için
         * sonraki render/setView çağrıları sahneyi hazır bulur; yine de hepsi promise'i bekler.
         */
        init(canvasId) {
            const previous = instances.get(canvasId);
            if (previous) Promise.resolve(previous).then(s => s?.dispose());

            const ready = loadThree()
                .then(() => {
                    const canvas = document.getElementById(canvasId);
                    return canvas ? new LoadPlanScene(canvas) : null;
                })
                .catch(error => {
                    // Ağ/CDN hatasında Blazor tarafı patlamasın — panel boş kalır, sebebi konsolda.
                    console.error('[rotaLoadPlan3D] three.js yüklenemedi:', error);
                    return null;
                });

            instances.set(canvasId, ready);
            return ready.then(() => undefined);
        },

        async render(canvasId, bay, items, centre, keepCamera) {
            (await sceneFor(canvasId))?.render(bay, items, centre, keepCamera === true);
        },

        async setView(canvasId, view) {
            (await sceneFor(canvasId))?.setView(view, { smooth: true });
        },

        /** Sahneyi tam ekrana alır ya da sayfaya döndürür; sonuç OnFullscreenChanged ile bildirilir. */
        async setFullscreen(canvasId, on) {
            await (await sceneFor(canvasId))?.setFullscreen(on);
        },

        /** Sayfa genelindeki kısayolları bağlar; dotnetRef.OnShortcut(ad) çağrılır. */
        async bindShortcuts(canvasId, dotnetRef) {
            (await sceneFor(canvasId))?.bindShortcuts(dotnetRef);
        },

        /**
         * Düzenleme modunu açar. dotnetRef, Blazor'un DotNetObjectReference'ıdır;
         * kutu taşındığında OnItemPlacementChangedAsync, seçim değiştiğinde
         * OnItemSelectionChanged çağrılır.
         */
        async setInteractive(canvasId, dotnetRef) {
            (await sceneFor(canvasId))?.setInteractive(dotnetRef);
        },

        /**
         * Seçili parçayı 90° döndürür ('xy' | 'xz' | 'yz'). Ayrımlı durum döndürür:
         * 'applied' | 'busy' | 'none' | 'forbidden' | 'invalid'.
         */
        async rotateSelected(canvasId, pair) {
            return (await sceneFor(canvasId))?.rotateSelected(pair) ?? 'none';
        },

        /**
         * Sahnedeki yerleşimleri güncel plan verisiyle eşitler (kamera korunur). Kalem kümesi
         * uyuşmazsa false döner — çağıran tam render yapmalıdır.
         */
        async syncItems(canvasId, itemPlacements) {
            return (await sceneFor(canvasId))?.syncItems(itemPlacements) ?? false;
        },

        /** Ağırlık merkezi işaretçisini günceller (elle taşıma sonrası; null işaretçiyi siler). */
        async updateCentre(canvasId, centre) {
            (await sceneFor(canvasId))?.updateCentre(centre);
        },

        async toggleWireframe(canvasId) {
            (await sceneFor(canvasId))?.toggleWireframe();
        },

        /** Araç modelini (duvar, kabin, tekerlek) açar/kapatır; yeni durumu döndürür. */
        async setVehicle(canvasId, on) {
            return (await sceneFor(canvasId))?.setVehicle(on) ?? null;
        },

        /** Ayrık görünümü açar/kapatır; yeni durumu döndürür. */
        async setExploded(canvasId, on) {
            return (await sceneFor(canvasId))?.setExploded(on) ?? null;
        },

        /** Ekranda ne görünüyorsa onu yüksek çözünürlüklü PNG olarak indirir. */
        async savePng(canvasId, fileName) {
            const scene = await sceneFor(canvasId);
            const { clientWidth, clientHeight } = scene?.canvas ?? {};
            if (!clientWidth || !clientHeight) return false;

            const width = 1920;
            const link = document.createElement('a');
            link.href = scene.capture(null, width, Math.round(width * clientHeight / clientWidth));
            link.download = fileName;
            link.click();
            return true;
        },

        /** Adım oynatıcısı; last null ise tüm kutular normal görünür. */
        async showSteps(canvasId, first, last) {
            (await sceneFor(canvasId))?.showSteps(first, last);
        },

        /** Adımı forkliftle oynatır; animasyon bitince true, oynatılmadıysa ya da kesildiyse false. */
        async playStep(canvasId, first, last) {
            return (await sceneFor(canvasId))?.playStep(first, last) ?? false;
        },

        /** Kutu etiketlerini açar/kapatır; yeni durumu döndürür (sahne yoksa null). */
        async toggleLabels(canvasId) {
            return (await sceneFor(canvasId))?.toggleLabels() ?? null;
        },

        /** Tek açının PNG veri adresi; sahne hazır değilse null. */
        async capture(canvasId, view, width, height) {
            return (await sceneFor(canvasId))?.capture(view, width, height) ?? null;
        },

        /**
         * Birden çok açıyı sırayla yakalar; kullanıcının baktığı açı değişmez.
         * Tek tek Blazor'dan çağırmak yerine burada döndürülüyor: her tur arasında
         * kare beklemek gerekmediği için yakalama anlıktır ve kullanıcı kameranın
         * dört bir yana savrulduğunu görmez.
         */
        async captureAll(canvasId, views, width, height) {
            const scene = await sceneFor(canvasId);
            if (!scene) return null;

            const shots = scene.withPlainScene(() =>
                views.map(view => ({ view, dataUrl: scene.capture(view, width, height) })));

            return shots;
        },

        /**
         * Adım sayfaları için her adımın sonunu yakalar (adımın kutuları vurgulu, sonrakiler
         * gizli). JPEG: onlarca görüntü PNG'de istek gövdesini gereksiz büyütür.
         * Sahne sonunda tam görünüme döner.
         */
        async captureSteps(canvasId, steps, view, width, height) {
            const scene = await sceneFor(canvasId);
            if (!scene) return null;

            const shots = scene.withPlainScene(() => steps.map(step => {
                scene.showSteps(step.first, step.last);
                return scene.capture(view, width, height, 'image/jpeg', 0.82);
            }));

            scene.showSteps(null, null);
            return shots;
        },

        async dispose(canvasId) {
            const pending = instances.get(canvasId);
            instances.delete(canvasId);
            (await pending)?.dispose();
        },
    };
})();
