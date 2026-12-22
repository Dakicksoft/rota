// Yük planı sahnesinin araç modelleri: panelvan, kamyon, tenteli/mega/frigorifik dorse,
// konteyner şasisi ve yükleme animasyonunun forklifti.
//
// Modeller dosyadan inmez, ölçülerden üretilir: aks yerleri, taban yüksekliği ve kasa boyu
// planın gerçek değerleridir; hazır bir model her araca aynı oranı dayatırdı.
//
// Parça koordinatları metredir: x boyuna (0 = kasanın burnu), y YERDEN yükseklik,
// z aracın orta ekseninden uzaklık. Aynı malzemeli parçalar tek ağda birleşir; yüzlerce
// parçalı araç birkaç çizim çağrısıyla çizilir.
(function () {
    'use strict';

    let THREE;

    // ── Parça toplama ───────────────────────────────────────────────────────

    class Kit {
        constructor() { this.parts = new Map(); }

        add(material, geometry, matrix = null) {
            if (!this.parts.has(material)) this.parts.set(material, []);
            this.parts.get(material).push({ geometry, matrix });
            return this;
        }

        /** Parçayı +z yanına, aynadaki eşini −z yanına koyar. */
        pair(material, geometry, matrix = null) {
            const mirror = new THREE.Matrix4().makeScale(1, 1, -1);
            return this.add(material, geometry, matrix)
                .add(material, geometry, matrix ? mirror.multiply(matrix) : mirror);
        }

        include(kit, matrix) {
            for (const [material, parts] of kit.parts)
                for (const part of parts)
                    this.add(material, part.geometry, part.matrix ? matrix.clone().multiply(part.matrix) : matrix);
            return this;
        }

        build() {
            const group = new THREE.Group();
            for (const [material, parts] of this.parts) group.add(new THREE.Mesh(merge(parts), material));
            return group;
        }
    }

    function merge(parts) {
        const flat = parts.map(({ geometry, matrix }) => {
            const copy = geometry.index ? geometry.toNonIndexed() : geometry.clone();
            if (matrix) copy.applyMatrix4(matrix);
            return { copy, flip: !!matrix && matrix.determinant() < 0 };
        });
        const count = flat.reduce((sum, { copy }) => sum + copy.attributes.position.count, 0);
        const position = new Float32Array(count * 3), normal = new Float32Array(count * 3), uv = new Float32Array(count * 2);

        let at = 0;
        for (const { copy, flip } of flat) {
            const { position: p, normal: n, uv: t } = copy.attributes;
            for (let i = 0; i < p.count; i++) {
                // Aynalanan üçgenin yönü ters döner; ikinci ve üçüncü köşe yer değiştirir.
                const j = flip && i % 3 ? i + (i % 3 === 1 ? 1 : -1) : i;
                position.set([p.getX(j), p.getY(j), p.getZ(j)], at * 3);
                normal.set([n.getX(j), n.getY(j), n.getZ(j)], at * 3);
                if (t) uv.set([t.getX(j), t.getY(j)], at * 2);
                at++;
            }
            copy.dispose();
        }

        const merged = new THREE.BufferGeometry();
        merged.setAttribute('position', new THREE.BufferAttribute(position, 3));
        merged.setAttribute('normal', new THREE.BufferAttribute(normal, 3));
        merged.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
        return merged;
    }

    // ── Temel biçimler ──────────────────────────────────────────────────────

    const at = (x, y, z) => new THREE.Matrix4().makeTranslation(x, y, z);

    /** Kutu; <c>round</c> verilirse bütün kenarları yuvarlatılır. */
    function block(x0, x1, y0, y1, z0, z1, round = 0) {
        const r = Math.min(round, (x1 - x0) / 2.01, (y1 - y0) / 2.01, (z1 - z0) / 2.01);
        if (r <= 0) {
            const box = new THREE.BoxGeometry(x1 - x0, y1 - y0, z1 - z0);
            return box.translate((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
        }
        const shape = polygon([[x0, y0], [x1, y0], [x1, y1], [x0, y1]], r);
        return new THREE.ExtrudeGeometry(shape, {
            depth: z1 - z0 - 2 * r, bevelEnabled: true, bevelThickness: r, bevelSize: r, bevelOffset: -r,
            bevelSegments: 3, curveSegments: 5,
        }).translate(0, 0, z0 + r);
    }

    /** Köşeleri yuvarlatılmış çokgen. */
    function polygon(points, round = 0) {
        const shape = new THREE.Shape();
        points.forEach((p, i) => {
            const before = points.at(i - 1), after = points[(i + 1) % points.length];
            const toward = other => {
                const gap = Math.hypot(other[0] - p[0], other[1] - p[1]) || 1;
                const k = Math.min(round, gap / 2) / gap;
                return [p[0] + (other[0] - p[0]) * k, p[1] + (other[1] - p[1]) * k];
            };
            const a = toward(before), b = toward(after);
            if (i) shape.lineTo(...a); else shape.moveTo(...a);
            if (round) shape.quadraticCurveTo(...p, ...b);
        });
        shape.closePath();
        return shape;
    }

    const face = (shape, z) => new THREE.ShapeGeometry(shape, 8).translate(0, 0, z);
    const slab = (shape, z0, z1) =>
        new THREE.ExtrudeGeometry(shape, { depth: z1 - z0, bevelEnabled: false, curveSegments: 24 }).translate(0, 0, z0);

    /** Kapalı bir çizgiyi ince şerit olarak çizer (kapı aralığı, cam fitili). */
    function stroke(shape, width, z) {
        const points = shape.getPoints(6);
        if (points[0].distanceTo(points.at(-1)) < 1e-6) points.pop();
        const position = [], normal = [], uv = [];
        const edge = points.map((p, i) => {
            const a = points.at(i - 1), b = points[(i + 1) % points.length];
            const dx = b.x - a.x, dy = b.y - a.y, k = width / 2 / (Math.hypot(dx, dy) || 1);
            return [[p.x - dy * k, p.y + dx * k, z], [p.x + dy * k, p.y - dx * k, z]];
        });
        edge.forEach(([a, b], i) => {
            const [c, d] = edge[(i + 1) % edge.length];
            const turn = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
            for (const v of turn > 0 ? [a, b, c, b, d, c] : [a, c, b, b, c, d]) {
                position.push(...v); normal.push(0, 0, 1); uv.push(0, 0);
            }
        });
        return raw(position, normal, uv);
    }

    function raw(position, normal, uv) {
        const geometry = new THREE.BufferGeometry();
        geometry.setAttribute('position', new THREE.Float32BufferAttribute(position, 3));
        geometry.setAttribute('normal', new THREE.Float32BufferAttribute(normal, 3));
        geometry.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
        return geometry;
    }

    /** İki nokta arasında çubuk (ayna kolu, tutamak, silecek). */
    function bar(a, b, radius) {
        const from = new THREE.Vector3(...a), to = new THREE.Vector3(...b);
        const direction = to.clone().sub(from);
        return new THREE.CylinderGeometry(radius, radius, direction.length(), 10).applyMatrix4(
            new THREE.Matrix4().compose(
                from.add(to).multiplyScalar(0.5),
                new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), direction.normalize()),
                new THREE.Vector3(1, 1, 1)));
    }

    /** Tekerleğin üstünü saran çamurluk; açılar derece, 0 = arka, 90 = üst. */
    function fender(x, y, inner, outer, from, to, z0, z1) {
        const a = from * Math.PI / 180, b = to * Math.PI / 180;
        const shape = new THREE.Shape();
        shape.absarc(x, y, outer, a, b, false);
        shape.absarc(x, y, inner, b, a, true);
        shape.closePath();
        return slab(shape, z0, z1);
    }

    // ── Eğri gövde ──────────────────────────────────────────────────────────

    /**
     * Yandan görünen profili aracın enince uzatır; yanlara dönen köşeler verilen yarıçapla
     * yuvarlanır. Cam, ızgara ve far aynı yüzeyden kesilen yamalardır, gövdenin eğimini
     * kendiliğinden izler. Noktalar [x, y, köşe yarıçapı], ön alttan tavanın arkasına doğru.
     */
    class Shell {
        constructor(points, half, bow = 0) {
            this.half = half;
            this.bow = bow;
            const curve = new THREE.CatmullRomCurve3(points.map(p => new THREE.Vector3(...p)), false, 'centripetal');
            this.samples = Array.from({ length: 161 }, (_, i) => {
                const p = curve.getPoint(i / 160), t = curve.getTangent(i / 160);
                const size = Math.hypot(t.x, t.y) || 1;
                return { x: p.x, y: p.y, r: p.z, nx: -t.y / size, ny: t.x / size };
            });
        }

        /** Ön yüzde verilen yüksekliğin profil üzerindeki yeri. */
        level(y) {
            const i = this.samples.findIndex(s => s.y >= y);
            if (i < 0) return 1;
            if (i === 0) return 0;
            const a = this.samples[i - 1], b = this.samples[i];
            return (i - 1 + (y - a.y) / (b.y - a.y || 1)) / 160;
        }

        /** |v| < 0.7 düz bölge, 0.7–1 arası yana dönen köşe. */
        point(u, v, lift = 0) {
            const f = Math.min(159.999, Math.max(0, u * 160)), i = Math.floor(f), k = f - i;
            const a = this.samples[i], b = this.samples[i + 1];
            const mix = key => a[key] + (b[key] - a[key]) * k;
            const nx = mix('nx'), ny = mix('ny'), r = mix('r'), side = Math.sign(v) || 1, w = Math.abs(v);

            const turn = w <= 0.7 ? 0 : (w - 0.7) / 0.3 * Math.PI / 2;
            const z = w <= 0.7 ? w / 0.7 * (this.half - r) : this.half - r + r * Math.sin(turn);
            const front = Math.max(0, -nx);
            const inset = r * (1 - Math.cos(turn)) + this.bow * front * Math.min(1, z / (this.half - r)) ** 2;
            const normal = new THREE.Vector3(
                nx * Math.cos(turn), ny * Math.cos(turn),
                side * (Math.sin(turn) + (turn ? 0 : 2 * this.bow * front * z / (this.half - r) ** 2))).normalize();
            const position = new THREE.Vector3(mix('x') - nx * inset, mix('y') - ny * inset, side * z)
                .addScaledVector(normal, lift);
            return { position, normal };
        }

        patch(u0, u1, v0, v1, lift = 0, nu = 24, nv = 24) {
            const position = [], normal = [], uv = [], index = [];
            for (let i = 0; i <= nu; i++)
                for (let j = 0; j <= nv; j++) {
                    const p = this.point(u0 + (u1 - u0) * i / nu, v0 + (v1 - v0) * j / nv, lift);
                    position.push(...p.position); normal.push(...p.normal); uv.push(j / nv, i / nu);
                }
            for (let i = 0; i < nu; i++)
                for (let j = 0; j < nv; j++) {
                    const a = i * (nv + 1) + j, c = a + nv + 1;
                    index.push(a, a + 1, c, a + 1, c + 1, c);
                }
            const geometry = raw(position, normal, uv);
            geometry.setIndex(index);
            return geometry;
        }

        /** Yükseklikle tarif edilen yama: ön yüz parçaları için. */
        band(y0, y1, v0, v1, lift, nu = 8, nv = 16) {
            return this.patch(this.level(y0), this.level(y1), v0, v1, lift, nu, nv);
        }

        /** Yan yüzün kenarı (köşe yuvarlaması bittikten sonra). */
        edge() {
            return this.samples.map(s => [s.x - s.nx * s.r, s.y - s.ny * s.r]);
        }

        /** Arkayı kapatan kesit. */
        back(bottom) {
            const x = this.samples.at(-1).x, points = [];
            for (let j = 0; j <= 40; j++) {
                const { position } = this.point(1, -1 + j / 20);
                points.push(new THREE.Vector2(-position.z, position.y));
            }
            points.push(new THREE.Vector2(-this.half, bottom), new THREE.Vector2(this.half, bottom));
            return new THREE.ShapeGeometry(new THREE.Shape(points)).rotateY(Math.PI / 2).translate(x, 0, 0);
        }
    }

    /** Yüzeye oturan yuvarlak far merceği: krom çerçeve, içinde ışık. */
    function lens(kit, m, shell, y, v, radius, light = m.lamp) {
        const { position, normal } = shell.point(shell.level(y), v, 0.012);
        const place = new THREE.Matrix4().compose(
            position, new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), normal), new THREE.Vector3(1, 1, 1));
        kit.add(m.chrome, new THREE.TorusGeometry(radius, radius * 0.16, 10, 28), place);
        kit.add(light, new THREE.SphereGeometry(radius * 0.92, 24, 12).scale(1, 1, 0.3), place);
    }

    const outline = points => new THREE.Shape(points.map(p => new THREE.Vector2(...p)));

    /** Tekerlek boşluğunun kenarı, arkadan öne (<c>bottom</c> yüksekliğinden üst üste). */
    function archway(x, y, radius, bottom) {
        const start = Math.asin(Math.max(-1, Math.min(1, (bottom - y) / radius)));
        return Array.from({ length: 25 }, (_, i) => {
            const a = start + (Math.PI - 2 * start) * i / 24;
            return [x + radius * Math.cos(a), y + radius * Math.sin(a)];
        });
    }

    // ── Malzemeler ──────────────────────────────────────────────────────────

    function palette() {
        const matte = (color, roughness, metalness = 0) =>
            new THREE.MeshStandardMaterial({ color, roughness, metalness });
        const glow = (color, emissive, intensity) =>
            new THREE.MeshStandardMaterial({ color, emissive, emissiveIntensity: intensity, roughness: 0.2 });
        return {
            // Otomobil boyası: mat taban üstünde parlak vernik.
            paint: new THREE.MeshPhysicalMaterial({
                color: 0xf1f3f5, roughness: 0.45, metalness: 0, clearcoat: 1, clearcoatRoughness: 0.06,
            }),
            trim: matte(0x4b4f55, 0.5, 0.05),
            black: matte(0x14171b, 0.62),
            rubber: matte(0x1b1d20, 0.9),
            glass: new THREE.MeshPhysicalMaterial({
                color: 0x687a88, roughness: 0.08, metalness: 0.75, clearcoat: 1, clearcoatRoughness: 0.02,
            }),
            chrome: matte(0xe3e7eb, 0.16, 0.95),
            alloy: matte(0xd3d7dc, 0.34, 0.6),
            steel: matte(0x2c333b, 0.6, 0.35),
            rail: matte(0xc5cbd2, 0.4, 0.55),
            lamp: glow(0xffffff, 0xeaf3ff, 0.75),
            red: glow(0xc81e1e, 0x8a0f0f, 0.7),
            amber: glow(0xf59e0b, 0xb45309, 0.6),
            plate: matte(0xf8fafc, 0.5),
        };
    }

    // ── Tekerlek ────────────────────────────────────────────────────────────

    /**
     * Tekerlek; ekseni z, dış yüzü +z. style: 'steer' (göbeği çıkık ön jant), 'dual' (çift
     * lastik, jantı içeri çökük), 'single' (dorse), 'van' (sac jant).
     */
    function wheelKit(m, radius, width, style = 'steer') {
        const kit = new Kit();
        const van = style === 'van', rim = radius * (van ? 0.63 : 0.585);

        const tyre = (z0, z1) => {
            const w = z1 - z0, mid = (z0 + z1) / 2, r = radius;
            const outer = [[rim, -0.5], [rim * 1.03, -0.5], [r * 0.8, -0.53], [r * 0.93, -0.5], [r * 0.985, -0.42]];
            for (const g of [-0.24, 0, 0.24]) outer.push([r, g - 0.055], [r * 0.975, g - 0.04], [r * 0.975, g + 0.04], [r, g + 0.055]);
            outer.push([r * 0.985, 0.42], [r * 0.93, 0.5], [r * 0.8, 0.53], [rim * 1.03, 0.5], [rim, 0.5]);
            kit.add(m.rubber, new THREE.LatheGeometry(outer.map(([x, y]) => new THREE.Vector2(x, y * w)), 56)
                .rotateX(Math.PI / 2).translate(0, 0, mid));
        };
        const half = width / 2;
        if (style === 'dual') { tyre(-half, -0.015); tyre(0.015, half); } else tyre(-half, half);

        // Jant yüzünün derinliği: çift lastikte içeride, ön aksta neredeyse yüzeyde.
        const disc = half - ({ steer: 0.05, dual: Math.min(0.17, width * 0.32), single: 0.1, van: 0.04 })[style];
        const turned = (points, material) => kit.add(material,
            new THREE.LatheGeometry(points.map(p => new THREE.Vector2(...p)), 48).rotateX(Math.PI / 2));
        turned([
            [rim * 0.93, disc - 0.03], [rim * 0.93, half - 0.03], [rim * 0.97, half - 0.008],
            [rim * 1.03, half + 0.002], [rim * 1.04, half - 0.012],
        ].reverse(), m.alloy);

        const plate = new THREE.Shape().absarc(0, 0, rim * 0.95, 0, Math.PI * 2);
        const holes = van ? 8 : 10;
        for (let i = 0; i < holes; i++) {
            const a = i / holes * Math.PI * 2;
            plate.holes.push(new THREE.Path().absarc(
                Math.cos(a) * rim * 0.72, Math.sin(a) * rim * 0.72, rim * (van ? 0.09 : 0.115), 0, Math.PI * 2, true));
        }
        kit.add(m.alloy, new THREE.ExtrudeGeometry(plate, {
            depth: 0.012, bevelEnabled: true, bevelThickness: 0.008, bevelSize: 0.008, bevelSegments: 2, curveSegments: 20,
        }).translate(0, 0, disc - 0.02));
        kit.add(m.black, new THREE.CircleGeometry(rim * 0.96, 32).translate(0, 0, disc - 0.045));
        kit.add(m.black, new THREE.CircleGeometry(rim * 1.03, 40).rotateY(Math.PI).translate(0, 0, -half + 0.003));

        const hub = { steer: 0.045, dual: 0.11, single: 0.075, van: 0.035 }[style];
        turned([[rim * 0.5, disc], [rim * 0.46, disc + 0.014], [rim * 0.3, disc + 0.016]], m.alloy);
        turned([
            [rim * 0.3, disc], [rim * 0.28, disc + hub * 0.8], [rim * 0.22, disc + hub], [0, disc + hub],
        ], van ? m.trim : m.chrome);
        const nut = new THREE.CylinderGeometry(rim * 0.035, rim * 0.04, 0.03, 6).rotateX(Math.PI / 2);
        for (let i = 0; i < holes; i++) {
            const a = (i + 0.5) / holes * Math.PI * 2;
            kit.add(m.chrome, nut, at(Math.cos(a) * rim * 0.4, Math.sin(a) * rim * 0.4, disc + 0.022));
        }
        return kit;
    }

    /** Aksın iki ucuna tekerlek ve aralarına aks kovanı; <c>outer</c> dış yüzün eksene uzaklığı. */
    function axle(kit, m, x, radius, width, outer, style) {
        const wheel = wheelKit(m, radius, width, style);
        const z = outer - width / 2;
        kit.include(wheel, at(x, radius, z));
        kit.include(wheel, at(x, radius, -z).multiply(new THREE.Matrix4().makeRotationY(Math.PI)));
        kit.add(m.steel, bar([x, radius, -z], [x, radius, z], 0.07));
    }

    // ── Ağır vasıta kabini ──────────────────────────────────────────────────

    /**
     * Motoru altında (düz burunlu) kabin. front/rear kabinin uçları, steer ön aks, radius
     * tekerlek yarıçapı, roof kabin tavanı, top kasanın en üstü (rüzgârlık oraya tırmanır).
     */
    function heavyCab(m, { front: F, rear: R, steer, radius, half, roof, top }) {
        const kit = new Kit();
        const arch = radius * 1.18, skirt = 0.34;
        const waist = 2 * radius + 0.13;                       // boyalı gövdenin alt kenarı
        const belt = waist + (roof - waist) * 0.37;            // cam altı
        const span = roof - belt;

        const body = new Shell([
            [F + 0.04, waist, 0.24], [F, waist + 0.22, 0.24], [F + 0.015, belt - 0.05, 0.24],
            [F + 0.07, belt + 0.1, 0.22], [F + 0.2, belt + span * 0.45, 0.2], [F + 0.34, roof - 0.26, 0.18],
            [F + 0.47, roof - 0.08, 0.15], [F + 0.75, roof, 0.13], [(F + R) / 2 + 0.3, roof + 0.02, 0.12], [R, roof + 0.02, 0.12],
        ], half, 0.05);
        const bumper = new Shell([
            [F, skirt, 0.28], [F - 0.02, skirt + 0.1, 0.28], [F - 0.04, skirt + 0.28, 0.27],
            [F - 0.03, waist - 0.18, 0.26], [F + 0.035, waist + 0.01, 0.24],
        ], half, 0.05);

        // Boyalı gövde.
        kit.add(m.paint, body.patch(0, 1, -1, 1, 0, 64, 48));
        kit.pair(m.paint, face(outline([...body.edge(), [R, waist]]), half));
        kit.add(m.trim, body.back(waist));

        // Alt gövde: tampon, basamaklar ve çamurluk tek koyu parça.
        kit.add(m.trim, bumper.patch(0, 1, -1, 1, 0, 24, 48));
        kit.pair(m.trim, face(outline([
            ...bumper.edge(), [R, waist + 0.01], [R, skirt + 0.22], ...archway(steer, radius, arch, skirt + 0.22),
            [steer - Math.sqrt(arch ** 2 - (radius - skirt) ** 2), skirt],
        ]), half - 0.002));
        kit.pair(m.black, fender(steer, radius, arch - 0.015, arch + 0.05, -8, 188, half - 0.34, half + 0.03));
        kit.add(m.black, block(F + 0.3, R - 0.05, 0.55, waist + 0.02, -half + 0.36, half - 0.36));
        kit.add(m.black, block(steer - arch, steer + arch, waist - 0.03, waist, -half + 0.02, half - 0.02));

        // Basamaklar.
        const stepFrom = F + 0.3, stepTo = steer - arch - 0.09;
        if (stepTo - stepFrom > 0.15)
            for (const y of [skirt + 0.12, skirt + 0.42]) {
                kit.pair(m.black, face(polygon([[stepFrom, y], [stepTo, y], [stepTo, y + 0.19], [stepFrom, y + 0.19]], 0.03), half + 0.003));
                kit.pair(m.rail, block(stepFrom + 0.02, stepTo - 0.02, y, y + 0.025, half - 0.05, half + 0.02));
            }

        // Ön cam, siperlik ve silecekler.
        kit.add(m.black, body.band(belt + 0.06, roof - 0.16, -0.9, 0.9, 0.004, 14, 40));
        kit.add(m.glass, body.band(belt + 0.12, roof - 0.23, -0.86, 0.86, 0.009, 14, 40));
        kit.add(m.black, body.band(roof - 0.25, roof - 0.09, -0.84, 0.84, 0.07, 6, 30));
        for (const v of [-0.42, 0.12]) {
            const from = body.point(body.level(belt + 0.1), v, 0.03).position;
            const to = body.point(body.level(belt + 0.22), v + 0.42, 0.025).position;
            kit.add(m.black, bar(from.toArray(), to.toArray(), 0.011));
        }

        // Izgara: boyalı kapağın altında dört kanat, üstünde krom çizgi.
        const grillTop = belt - 0.2, grillBottom = waist + 0.04;
        kit.add(m.black, body.band(grillBottom, grillTop, -0.6, 0.6, 0.004));
        for (let i = 0; i < 4; i++) {
            const y = grillBottom + (grillTop - grillBottom) * (i + 0.22) / 4;
            kit.add(m.trim, body.band(y, y + (grillTop - grillBottom) * 0.13, -0.58, 0.58, 0.022, 3));
        }
        kit.add(m.chrome, body.band(grillTop - 0.012, grillTop + 0.018, -0.6, 0.6, 0.02, 2));
        kit.add(m.black, body.band(belt - 0.005, belt + 0.005, -0.72, 0.72, 0.007, 4, 40));

        // Farlar köşeyi döner; altta sis farı, hava girişi ve plaka.
        const lampY = waist - 0.33;
        for (const side of [-1, 1]) {
            const [a, b] = side > 0 ? [0.56, 0.93] : [-0.93, -0.56];
            const inner = (from, to) => side > 0 ? [from, to] : [-to, -from];
            kit.add(m.black, bumper.band(lampY, lampY + 0.24, a, b, 0.004));
            kit.add(m.glass, bumper.band(lampY + 0.015, lampY + 0.225, ...inner(0.57, 0.92), 0.008));
            for (const v of [0.63, 0.72]) lens(kit, m, bumper, lampY + 0.1, side * v, 0.052);
            kit.add(m.lamp, bumper.band(lampY + 0.185, lampY + 0.205, ...inner(0.59, 0.9), 0.012, 2));
            lens(kit, m, bumper, lampY + 0.1, side * 0.82, 0.042, m.amber);
            lens(kit, m, bumper, skirt + 0.15, side * 0.6, 0.042);
        }
        kit.add(m.black, bumper.band(skirt + 0.09, skirt + 0.2, -0.48, 0.48, 0.005));
        kit.add(m.black, bumper.band(lampY + 0.02, lampY + 0.2, -0.48, 0.48, 0.005));
        kit.add(m.plate, bumper.band(lampY + 0.05, lampY + 0.16, -0.15, 0.15, 0.012, 2));

        // Kapı, yan cam, kol ve yatak bölmesinin çizgisi.
        const doorFrom = F + 0.36, doorTo = Math.min(R - 0.22, F + 1.42), head = roof - 0.2;
        const slope = 0.2;
        kit.pair(m.black, stroke(polygon([
            [doorFrom, waist + 0.03], [doorTo, waist + 0.03], [doorTo, head], [doorFrom + slope + 0.02, head], [doorFrom, belt + 0.05],
        ], 0.06), 0.013, half + 0.002));
        const pane = grow => polygon([
            [doorFrom + 0.05 - grow, belt - 0.06 - grow], [doorFrom + 0.42, belt - 0.06 - grow], [doorFrom + 0.54, belt + 0.07 - grow],
            [doorTo - 0.07 + grow, belt + 0.07 - grow], [doorTo - 0.07 + grow, head - 0.07 + grow],
            [doorFrom + slope + 0.07 - grow, head - 0.07 + grow],
        ], 0.06);
        kit.pair(m.black, face(pane(0.022), half + 0.004));
        kit.pair(m.glass, face(pane(0), half + 0.008));
        kit.pair(m.black, block(doorTo - 0.28, doorTo - 0.07, belt - 0.2, belt - 0.13, half - 0.01, half + 0.006, 0.006));
        kit.pair(m.trim, block(doorTo - 0.27, doorTo - 0.08, belt - 0.155, belt - 0.135, half, half + 0.025, 0.008));
        kit.pair(m.black, bar([doorTo + 0.07, waist + 0.2, half + 0.045], [doorTo + 0.07, belt + 0.35, half + 0.045], 0.013));
        kit.pair(m.amber, block(doorFrom + 0.02, doorFrom + 0.12, waist + 0.12, waist + 0.16, half, half + 0.014, 0.005));
        if (R - doorTo > 0.55) {
            // Yatak bölmesi: dikey ek yeri ve hava ızgarası.
            kit.pair(m.black, block(doorTo + 0.17, doorTo + 0.18, waist, roof - 0.12, half - 0.004, half + 0.002));
            for (let i = 0; i < 5; i++)
                kit.pair(m.black, block(R - 0.26, R - 0.08, belt + 0.1 + i * 0.07, belt + 0.135 + i * 0.07, half, half + 0.004));
        }

        // Aynalar: iki kollu büyük gövde ve ön rampa aynası.
        const mirrorY = belt + 0.06, mirrorX = F + 0.18;
        for (const y of [mirrorY + 0.06, mirrorY + span * 0.5])
            kit.pair(m.black, bar([mirrorX + 0.16, y, half - 0.03], [mirrorX, y, half + 0.16], 0.016));
        kit.pair(m.trim, block(mirrorX - 0.08, mirrorX + 0.05, mirrorY, mirrorY + span * 0.58, half + 0.09, half + 0.31, 0.045));
        kit.pair(m.chrome, block(mirrorX + 0.045, mirrorX + 0.054, mirrorY + 0.05, mirrorY + span * 0.58 - 0.05, half + 0.12, half + 0.28));
        const ramp = body.point(body.level(roof - 0.3), 0.86, 0).position;
        kit.add(m.trim, block(ramp.x - 0.2, ramp.x - 0.06, ramp.y - 0.02, ramp.y + 0.12, ramp.z - 0.14, ramp.z + 0.12, 0.04));

        // Rüzgârlık kasanın üst kenarına tırmanır.
        const rise = top - roof;
        if (rise > 0.18) {
            const length = R - F, wide = half - 0.05;
            const wind = new Shell([
                [F + length * 0.24, roof - 0.03, 0.16], [F + length * 0.32, roof + rise * 0.28, 0.24], [F + length * 0.5, roof + rise * 0.66, 0.26],
                [F + length * 0.76, roof + rise * 0.93, 0.24], [R + 0.02, top, 0.2],
            ], wide);
            kit.add(m.paint, wind.patch(0, 1, -1, 1, 0, 36, 40));
            kit.pair(m.paint, face(outline([...wind.edge(), [R + 0.02, roof - 0.03]]), wide));
            kit.add(m.trim, wind.back(roof - 0.03));
            for (const v of [-0.5, -0.17, 0.17, 0.5])
                kit.add(m.amber, wind.band(roof + rise * 0.3, roof + rise * 0.36, v - 0.05, v + 0.05, 0.012, 2, 4));
        }

        // Kabin ile kasa arasındaki kanat.
        const flap = Math.min(0.34, -R - 0.16);
        if (flap > 0.08)
            kit.pair(m.trim, block(R, R + flap, waist - 0.1, Math.max(roof, top - 0.1), half - 0.07, half - 0.025, 0.02));
        return kit;
    }

    // ── Panelvan burnu ──────────────────────────────────────────────────────

    function vanNose(m, { front: F, steer, radius, half, roof, rear }) {
        const kit = new Kit();
        const sill = 0.27, arch = radius * 1.2, cowl = 1.27;
        const body = new Shell([
            [F + 0.02, sill, 0.28], [F + 0.005, 0.38, 0.28], [F, 0.58, 0.28], [F + 0.035, 0.8, 0.28], [F + 0.15, 0.98, 0.26],
            [F + 0.42, 1.12, 0.22], [F + 0.86, cowl, 0.2], [F + 1.2, 1.68, 0.2], [F + 1.52, 2.08, 0.19],
            [F + 1.82, roof - 0.1, 0.18], [Math.min(F + 2.2, rear - 0.2), roof - 0.01, 0.16], [rear, roof, 0.15],
        ], half, 0.1);

        kit.add(m.paint, body.patch(0, 1, -1, 1, 0, 90, 56));
        kit.pair(m.paint, face(outline([
            ...body.edge(), [rear, sill], ...archway(steer, radius, arch, sill),
        ]), half));
        kit.pair(m.black, fender(steer, radius, arch - 0.03, arch + 0.012, -10, 190, half - 0.28, half + 0.008));
        kit.add(m.black, block(F + 0.35, rear, 0.3, 0.75, -half + 0.3, half - 0.3));

        // Boyasız tampon altı, hava girişi, ızgara.
        kit.add(m.trim, body.band(sill, 0.5, -1, 1, 0.006, 8, 48));
        const well = y => steer - Math.sqrt(arch ** 2 - (radius - y) ** 2);
        kit.pair(m.trim, face(outline([
            ...body.edge().filter(([, y]) => y <= 0.5), [body.point(body.level(0.5), 1).position.x, 0.5], [well(0.5), 0.5],
            [well(0.42), 0.42], [well(0.34), 0.34], [well(sill), sill],
        ]), half + 0.006));
        kit.add(m.trim, body.back(sill));
        kit.add(m.black, body.band(0.34, 0.45, -0.55, 0.55, 0.01));
        kit.add(m.black, body.band(0.64, 0.86, -0.56, 0.56, 0.005));
        for (const y of [0.67, 0.735, 0.8]) kit.add(m.trim, body.band(y, y + 0.03, -0.54, 0.54, 0.018, 2));
        kit.add(m.chrome, body.band(0.85, 0.868, -0.56, 0.56, 0.015, 2));
        kit.add(m.plate, body.band(0.52, 0.61, -0.18, 0.18, 0.012, 2));
        for (const side of [-1, 1]) {
            const span = (a, b) => side > 0 ? [a, b] : [-b, -a];
            kit.add(m.black, body.band(0.7, 0.96, ...span(0.6, 0.93), 0.005));
            kit.add(m.glass, body.band(0.715, 0.945, ...span(0.61, 0.92), 0.009));
            for (const v of [0.67, 0.76]) lens(kit, m, body, 0.81, side * v, 0.044);
            kit.add(m.lamp, body.band(0.905, 0.922, ...span(0.62, 0.9), 0.013, 2));
            lens(kit, m, body, 0.81, side * 0.85, 0.034, m.amber);
            lens(kit, m, body, 0.4, side * 0.64, 0.032);
        }

        // Kaput çizgisi, ön cam ve silecekler.
        kit.add(m.black, body.band(0.985, 0.993, -0.82, 0.82, 0.003, 2, 30));
        kit.add(m.black, body.band(cowl - 0.01, roof - 0.24, -0.9, 0.9, 0.004, 16, 40));
        kit.add(m.glass, body.band(cowl + 0.07, roof - 0.31, -0.86, 0.86, 0.009, 16, 40));
        for (const v of [-0.5, 0.05]) {
            const from = body.point(body.level(cowl + 0.03), v, 0.03).position;
            const to = body.point(body.level(cowl + 0.14), v + 0.45, 0.022).position;
            kit.add(m.black, bar(from.toArray(), to.toArray(), 0.01));
        }

        // Kapı, yan cam (ön sütunu izler), kol, çıta, ayna.
        const doorFrom = Math.max(F + 1.02, steer + arch * 0.55), doorTo = rear - 0.1;
        kit.pair(m.black, stroke(polygon([
            [steer + arch + 0.05, sill + 0.08], [doorTo, sill + 0.08], [doorTo, roof - 0.2], [F + 1.8, roof - 0.2],
            [doorFrom, cowl], [doorFrom, 0.86], [steer + arch + 0.05, 0.62],
        ], 0.06), 0.011, half + 0.002));
        const pane = grow => polygon([
            [doorFrom + 0.1 - grow * 2, cowl + 0.03 - grow], [doorTo - 0.07 + grow, cowl - 0.02 - grow],
            [doorTo - 0.07 + grow, roof - 0.27 + grow], [F + 1.84 - grow, roof - 0.27 + grow],
        ], 0.07);
        kit.pair(m.black, face(pane(0.02), half + 0.004));
        kit.pair(m.glass, face(pane(0), half + 0.008));
        kit.pair(m.black, block(doorTo - 0.24, doorTo - 0.06, 1.1, 1.15, half - 0.01, half + 0.024, 0.012));
        kit.pair(m.trim, block(steer + arch + 0.07, doorTo - 0.02, 0.6, 0.7, half - 0.01, half + 0.016, 0.01));
        kit.pair(m.black, bar([doorFrom + 0.16, cowl + 0.1, half - 0.02], [doorFrom + 0.12, cowl + 0.12, half + 0.12], 0.025));
        kit.pair(m.trim, block(doorFrom + 0.04, doorFrom + 0.17, cowl + 0.03, cowl + 0.32, half + 0.07, half + 0.27, 0.045));
        kit.pair(m.chrome, block(doorFrom + 0.166, doorFrom + 0.174, cowl + 0.07, cowl + 0.28, half + 0.1, half + 0.24));
        return kit;
    }

    // ── Şasi parçaları ──────────────────────────────────────────────────────

    /** Bisikletliyi koruyan yan bariyer: dikmeler ve iki profil. */
    function sideGuard(kit, m, from, to, low, high, z) {
        if (to - from < 0.6) return;
        for (const y of [low, high - 0.1]) kit.pair(m.rail, block(from, to, y, y + 0.1, z - 0.03, z, 0.012));
        const posts = Math.max(2, Math.round((to - from) / 1.3) + 1);
        for (let i = 0; i < posts; i++) {
            const x = from + 0.12 + (to - from - 0.3) * i / (posts - 1);
            kit.pair(m.steel, block(x, x + 0.06, low + 0.02, high + 0.16, z - 0.08, z - 0.03));
        }
    }

    /** Arka tampon, stop grupları, plaka ve kırmızı-beyaz reflektör şeridi. */
    function tail(kit, m, x, deck, half) {
        kit.add(m.steel, block(x - 0.16, x - 0.04, 0.42, 0.56, -half + 0.06, half - 0.06, 0.015));
        kit.pair(m.steel, block(x - 0.3, x - 0.12, 0.5, deck - 0.14, 0.5, 0.58));
        const y = Math.min(deck - 0.34, 0.68);
        kit.pair(m.black, block(x - 0.1, x - 0.01, y, y + 0.17, half - 0.56, half - 0.06, 0.015));
        for (const [from, to, material] of [[0.08, 0.2, m.amber], [0.22, 0.36, m.red], [0.38, 0.47, m.red], [0.49, 0.54, m.lamp]])
            kit.pair(material, block(x - 0.02, x + 0.002, y + 0.03, y + 0.14, half - to, half - from, 0.008));
        kit.add(m.plate, block(x - 0.05, x - 0.03, y + 0.02, y + 0.14, -0.26, 0.26));
        const pieces = 10, size = (2 * half - 0.12) / pieces;
        for (let i = 0; i < pieces; i++) {
            const z = -half + 0.06 + i * size;
            kit.add(i % 2 ? m.plate : m.red, block(x - 0.038, x - 0.036, 0.46, 0.52, z, z + size));
        }
    }

    /** Taban çerçevesi: yan ray, enine kirişler ve turuncu yan işaret lambaları. */
    function bed(kit, m, L, deck, half, rail) {
        kit.add(m.steel, block(0, L, deck - 0.05, deck - 0.008, -half + 0.02, half - 0.02));
        kit.pair(rail, block(-0.04, L + 0.04, deck - 0.13, deck, half, half + 0.045, 0.01));
        kit.add(rail, block(L, L + 0.045, deck - 0.13, deck, -half, half, 0.01));
        for (let x = 0.4; x < L - 0.2; x += 0.55)
            kit.add(m.steel, block(x, x + 0.05, deck - 0.14, deck - 0.05, -half + 0.05, half - 0.05));
        const lamps = Math.max(2, Math.round(L / 2.4));
        for (let i = 0; i < lamps; i++) {
            const x = 0.4 + (L - 0.9) * i / (lamps - 1);
            kit.pair(m.amber, block(x, x + 0.1, deck - 0.085, deck - 0.045, half + 0.04, half + 0.055, 0.006));
        }
    }

    /** Mil etrafında çamurluk, arkasında paçalık. */
    function mudguard(kit, m, x, radius, width, outer, { from = 25, to = 155, flap = true, gap = 0.05 } = {}) {
        kit.pair(m.black, fender(x, radius, radius + gap, radius + gap + 0.02, from, to, outer - width - 0.02, outer - 0.015));
        if (flap) kit.pair(m.black, block(x + radius + 0.06, x + radius + 0.075, 0.16, radius + 0.3, outer - width, outer));
    }

    /** Yuvarlak köşeli yakıt deposu, iki kuşağı ve kapağıyla. */
    function fuelTank(kit, m, from, to, low, high, outer, material) {
        if (to - from < 0.35) return;
        kit.add(material, block(from, to, low, high, outer - 0.62, outer, 0.11));
        for (const k of [0.2, 0.78]) {
            const x = from + (to - from) * k;
            kit.add(m.black, block(x, x + 0.05, low - 0.008, high + 0.008, outer - 0.6, outer + 0.008, 0.1));
        }
        kit.add(m.black, new THREE.CylinderGeometry(0.05, 0.05, 0.05, 20)
            .rotateX(0.7).translate(from + 0.16, high - 0.03, outer - 0.06));
    }

    // ── Kasalar ─────────────────────────────────────────────────────────────
    //
    // Her kasa beş yüzünü ayrı ağ olarak verir: kameraya bakan yüz solar, yükün önü açılır.
    // İskelet (dikme ve profiller) hiç gizlenmez; duvar yokken de aracın biçimi okunur.

    /** Tente: iki lata, kuşak ve hafif dalga. */
    const curtainWall = tools => tools.surface('curtain-wall', 512, 512, (g, w, h) => {
        g.fillStyle = '#e9edf0';
        g.fillRect(0, 0, w, h);
        for (let x = 0; x < w; x += 64) {
            const fold = g.createLinearGradient(x, 0, x + 64, 0);
            fold.addColorStop(0, 'rgba(70,85,100,0.10)');
            fold.addColorStop(0.5, 'rgba(255,255,255,0.25)');
            fold.addColorStop(1, 'rgba(70,85,100,0.10)');
            g.fillStyle = fold;
            g.fillRect(x, 0, 64, h);
        }
        for (const y of [0.2, 0.42, 0.64, 0.86]) {
            g.fillStyle = 'rgba(40,50,60,0.25)';
            g.fillRect(0, y * h + 3, w, 26);
            g.fillStyle = '#c3cad0';
            g.fillRect(0, y * h, w, 24);
            g.fillStyle = 'rgba(255,255,255,0.6)';
            g.fillRect(0, y * h, w, 3);
        }
        g.fillStyle = '#aeb6be';
        g.fillRect(0, 0, 26, h);
        g.fillStyle = 'rgba(0,0,0,0.22)';
        g.fillRect(26, 0, 5, h);
    }, { repeat: true });

    /** Kapalı kasa: düz panel, ek yerleri, iki bağlama rayı ve süpürgelik. */
    const boxWall = tools => tools.surface('box-wall', 512, 512, (g, w, h) => {
        g.fillStyle = '#eceff1';
        g.fillRect(0, 0, w, h);
        g.fillStyle = 'rgba(60,70,80,0.28)';
        g.fillRect(0, 0, 3, h);
        for (const y of [0.36, 0.68]) {
            g.fillStyle = '#b7bfc7';
            g.fillRect(0, y * h, w, 26);
            g.fillStyle = '#6b7580';
            for (let x = 8; x < w; x += 32) g.fillRect(x, y * h + 9, 18, 8);
        }
        g.fillStyle = '#b9c1c8';
        g.fillRect(0, h * 0.93, w, h * 0.07);
    }, { repeat: true });

    /** Frigorifik: pürüzsüz beyaz izolasyon paneli, altta alüminyum koruma. */
    const reeferWall = tools => tools.surface('reefer-wall', 256, 512, (g, w, h) => {
        g.fillStyle = '#f7f9fa';
        g.fillRect(0, 0, w, h);
        g.fillStyle = 'rgba(70,90,110,0.16)';
        g.fillRect(0, 0, 2, h);
        g.fillStyle = '#c4ccd3';
        g.fillRect(0, h * 0.86, w, h * 0.14);
        g.fillStyle = 'rgba(255,255,255,0.7)';
        g.fillRect(0, h * 0.86, w, 3);
    }, { repeat: true });

    /** Panelvan içi: altta kontrplak kaplama, üstte sac ve pencere çerçevesi gibi basılmış yüzler. */
    const vanWall = tools => tools.surface('van-wall', 512, 512, (g, w, h) => {
        g.fillStyle = '#dfe4e8';
        g.fillRect(0, 0, w, h);
        g.strokeStyle = 'rgba(60,75,90,0.35)';
        g.lineWidth = 6;
        g.fillStyle = '#eef1f3';
        g.beginPath();
        g.roundRect(34, 34, w - 68, h * 0.44, 26);
        g.fill();
        g.stroke();
        g.fillStyle = '#c9a67a';
        g.fillRect(0, h * 0.55, w, h * 0.45);
        g.fillStyle = 'rgba(80,50,20,0.10)';
        for (let i = 0; i < 40; i++) g.fillRect(0, h * 0.55 + Math.random() * h * 0.45, w, 1 + Math.random() * 3);
        g.fillStyle = 'rgba(60,40,20,0.45)';
        g.fillRect(0, h * 0.55, w, 4);
    }, { repeat: true });

    /** Konteyner sacı: gerçek trapez oluklar. */
    function corrugated(length, height, depth) {
        const waves = Math.max(2, Math.round(length / 0.278)), pitch = length / waves;
        const line = [];
        for (let i = 0; i < waves; i++)
            for (const [k, d] of [[0, 0], [0.26, 0], [0.5, depth], [0.76, depth]]) line.push([(i + k) * pitch, d]);
        line.push([length, 0]);

        const position = [], normal = [], uv = [];
        for (let i = 1; i < line.length; i++) {
            const [x0, z0] = line[i - 1], [x1, z1] = line[i];
            const size = Math.hypot(x1 - x0, z1 - z0), nx = (z1 - z0) / size, nz = -(x1 - x0) / size;
            for (const [x, y, z] of [[x0, 0, z0], [x0, height, z0], [x1, 0, z1], [x1, 0, z1], [x0, height, z0], [x1, height, z1]]) {
                position.push(x, y, z); normal.push(nx, 0, nz); uv.push(x / length, y / height);
            }
        }
        return raw(position, normal, uv);
    }

    function walls(style, tools, { L, H, W }) {
        const t = 0.03;
        const sheet = {
            curtain: [curtainWall, 3.4], box: [boxWall, 1.6], reefer: [reeferWall, 1.2], van: [vanWall, 1.5],
        }[style];
        const lined = length => new THREE.MeshStandardMaterial({
            map: tools.tiled(sheet[0](tools), Math.max(1, Math.round(length / sheet[1])), 1), roughness: 0.6, metalness: 0.05,
        });
        const plain = color => new THREE.MeshStandardMaterial({ color, roughness: 0.65, side: THREE.DoubleSide });
        const skin = () => new THREE.MeshStandardMaterial({
            color: CONTAINER_COLOR, roughness: 0.55, metalness: 0.15, side: THREE.DoubleSide,
        });

        const make = (geometry, material, normal, point) =>
            ({ mesh: new THREE.Mesh(geometry, material), normal: new THREE.Vector3(...normal), point: new THREE.Vector3(...point) });
        const metal = style === 'container', depth = 0.036;
        const roof = metal ? skin() : plain(style === 'curtain' ? 0xf4f6f8 : 0xe7ebee);

        return [
            make(block(0, L, H, H + t, 0, W), roof, [0, 1, 0], [0, H, 0]),
            make(metal ? corrugated(W, H, depth).rotateY(Math.PI / 2).translate(-depth, 0, W) : block(-t, 0, 0, H, 0, W),
                metal ? skin() : lined(W), [-1, 0, 0], [0, 0, 0]),
            make(block(L, L + t, 0, H, 0, W), metal ? skin() : lined(W), [1, 0, 0], [L, 0, 0]),
            make(metal ? corrugated(L, H, depth).translate(0, 0, -depth) : block(0, L, 0, H, -t, 0),
                metal ? skin() : lined(L), [0, 0, -1], [0, 0, 0]),
            make(metal ? corrugated(L, H, depth).translate(0, 0, W) : block(0, L, 0, H, W, W + t),
                metal ? skin() : lined(L), [0, 0, 1], [0, 0, W]),
        ];
    }

    const CONTAINER_COLOR = 0x1f6f8b;

    /** Kasanın gizlenmeyen iskeleti. */
    function frame(kit, m, style, L, H, deck, half) {
        const top = deck + H;
        if (style === 'container') {
            const skin = new THREE.MeshStandardMaterial({ color: CONTAINER_COLOR, roughness: 0.5, metalness: 0.2 });
            for (const x of [[-0.06, 0.04], [L - 0.04, L + 0.06]]) {
                kit.pair(skin, block(...x, deck, top, half, half + 0.06));
                kit.add(skin, block(...x, top, top + 0.07, -half, half));
                kit.add(skin, block(...x, deck - 0.12, deck - 0.01, -half, half));
                // Köşe dökümleri: twistlock deliğiyle.
                for (const y of [deck - 0.13, top - 0.03]) {
                    const x0 = x[0] < 0 ? -0.075 : L - 0.1;
                    kit.pair(m.rail, block(x0, x0 + 0.175, y, y + 0.12, half - 0.07, half + 0.075, 0.008));
                    kit.pair(m.black, block(x0 + 0.055, x0 + 0.12, y + 0.035, y + 0.085, half + 0.07, half + 0.077));
                }
            }
            kit.pair(skin, block(0, L, top, top + 0.06, half, half + 0.05));
            kit.pair(skin, block(0, L, deck - 0.14, deck - 0.01, half, half + 0.05));
            return;
        }

        const rail = style === 'reefer' ? m.paint : m.rail;
        const p = style === 'reefer' ? 0.07 : 0.05;
        kit.pair(rail, block(-p, L + p, top, top + 0.085, half, half + p, 0.018));
        for (const x of [[-p, 0.0], [L, L + p]]) {
            kit.pair(rail, block(...x, deck, top + 0.02, half - 0.01, half + p, 0.015));
            kit.add(rail, block(...x, top, top + 0.085, -half, half, 0.015));
        }
        if (style === 'curtain') {
            // Tente makarası rayı ve arka kapı menteşeleri.
            kit.pair(m.black, block(0, L, top - 0.004, top + 0.002, half + 0.012, half + 0.04));
        }
        for (const y of [0.12, 0.5, 0.88])
            kit.pair(m.steel, block(L + p - 0.01, L + p + 0.02, deck + H * y, deck + H * y + 0.09, half - 0.02, half + p + 0.012, 0.008));
    }

    // ── Araçlar ─────────────────────────────────────────────────────────────

    function semiTrailer(m, spec, bay, style) {
        const { L, H } = bay, half = bay.W / 2, { deck, front, rear, drive, steer, radius } = spec;
        const chassis = new Kit(), top = deck + H + 0.085;
        const container = style === 'container';
        const outer = half + 0.04, cabHalf = 1.25;

        // Çekici: şasi, beşinci teker, depolar, çekiş aksı.
        const beam = radius + 0.16;
        chassis.pair(m.steel, block(steer - 0.7, drive + 0.85, beam, Math.min(beam + 0.26, deck - 0.24), 0.36, 0.44));
        chassis.add(m.black, block(front - 0.45, front + 0.45, deck - 0.24, deck - 0.15, -0.45, 0.45, 0.03));
        chassis.pair(m.red, block(drive + 0.85, drive + 0.87, beam + 0.04, beam + 0.16, 0.6, 0.9, 0.006));
        chassis.pair(m.black, block(drive + 0.78, drive + 0.85, beam + 0.02, beam + 0.18, 0.44, 0.93, 0.01));
        axle(chassis, m, steer, radius, 0.32, cabHalf - 0.01, 'steer');
        axle(chassis, m, drive, radius, 0.58, cabHalf - 0.01, 'dual');
        mudguard(chassis, m, drive, radius, 0.58, cabHalf - 0.01, { from: 18, to: 162 });
        const tankFrom = steer + radius * 1.18 + 0.12, tankTo = drive - radius - 0.16;
        const mid = tankFrom + (tankTo - tankFrom) * 0.62;
        const low = 0.36, high = Math.min(deck - 0.2, low + 0.62);
        fuelTank(chassis, m, tankFrom, mid, low, high, cabHalf - 0.03, m.alloy);
        chassis.add(m.trim, block(mid + 0.06, tankTo, low + 0.02, high, cabHalf - 0.6, cabHalf - 0.04, 0.03));
        const other = new Kit();
        fuelTank(other, m, tankFrom, tankTo, low, high, cabHalf - 0.03, m.alloy);
        chassis.include(other, new THREE.Matrix4().makeScale(1, 1, -1));

        const roof = Math.min(3.12, top - 0.35);
        const cabRear = Math.min(-0.45, steer + 1.0);
        const cab = heavyCab(m, {
            front: Math.min(steer - 1.35, cabRear - 1.9), rear: cabRear, steer, radius, half: cabHalf, roof, top: top - 0.03,
        });
        if (style === 'reefer') {
            // Soğutma ünitesi ön duvarda, kabin ile dorse arasında.
            const y0 = deck + H * 0.42, y1 = deck + H * 0.97;
            cab.add(m.paint, block(-0.44, -0.08, y0, y1, -0.95, 0.95, 0.06));
            for (let i = 0; i < 6; i++)
                cab.pair(m.black, block(-0.36, -0.16, y0 + 0.14 + i * 0.09, y0 + 0.18 + i * 0.09, 0.945, 0.953));
            cab.add(m.black, block(-0.446, -0.436, y0 + 0.12, y1 - 0.5, -0.7, 0.7));
            cab.add(m.trim, block(-0.4, -0.1, y0 - 0.12, y0 + 0.01, -0.8, 0.8, 0.03));
        }

        // Dorse şasisi: önde ince boyun, arkada tam yükseklikte iki kiriş.
        const neck = Math.min(front + 1.5, L * 0.35), girder = Math.max(radius * 2 + 0.03, deck - 0.4) - 0.06;
        const web = z => slab(outline([
            [0.15, deck - 0.05], [0.15, deck - 0.16], [neck, deck - 0.16], [neck + 0.4, Math.min(girder, deck - 0.2)],
            [L - 0.05, Math.min(girder, deck - 0.2)], [L - 0.05, deck - 0.05],
        ]), z, z + 0.07);
        const chassisPaint = container
            ? new THREE.MeshStandardMaterial({ color: 0x35424f, roughness: 0.5, metalness: 0.3 }) : m.steel;
        chassis.pair(chassisPaint, web(0.5));
        if (container) {
            for (const x of [0.02, L * 0.5, L - 0.24]) chassis.add(chassisPaint, block(x, x + 0.2, deck - 0.26, deck - 0.13, -half - 0.03, half + 0.03, 0.01));
            for (let x = 0.5; x < L - 0.3; x += 0.6) chassis.add(m.steel, block(x, x + 0.06, deck - 0.12, deck - 0.02, -half, half));
            chassis.add(m.steel, block(0, L, deck - 0.03, deck - 0.008, -half, half));
        } else bed(chassis, m, L, deck, half, style === 'reefer' ? m.paint : m.rail);

        // Üç akslı grup; her tekerin üstünde çamurluk, sonunda paçalık.
        const spacing = Math.max(1.05, Math.min(1.31, radius * 2 + 0.3));
        for (const [i, x] of [rear - spacing, rear, rear + spacing].entries()) {
            axle(chassis, m, x, radius, 0.37, outer, 'single');
            mudguard(chassis, m, x, radius, 0.37, outer, { from: i === 2 ? 5 : 40, to: i === 0 ? 175 : 140, flap: i === 2, gap: Math.max(0.01, Math.min(0.05, deck - 0.07 - 2 * radius)) });
            chassis.pair(m.steel, block(x - 0.5, x - 0.42, radius + 0.02, deck - 0.12, 0.48, 0.6));
            chassis.pair(m.black, new THREE.CylinderGeometry(0.11, 0.12, 0.2, 18).translate(x + 0.18, radius + 0.14, 0.56));
        }

        // Destek ayakları, alet dolabı ve yan bariyer.
        const legs = Math.min(drive + radius + 0.6, rear - spacing - radius - 0.4);
        chassis.pair(m.rail, block(legs, legs + 0.12, 0.3, deck - 0.14, 0.78, 0.9, 0.01));
        chassis.pair(m.steel, block(legs + 0.02, legs + 0.1, 0.13, 0.32, 0.8, 0.88));
        chassis.pair(m.steel, block(legs - 0.08, legs + 0.2, 0.1, 0.13, 0.7, 0.98, 0.01));
        chassis.add(m.steel, bar([legs + 0.06, 0.62, -0.84], [legs + 0.06, 0.62, 0.84], 0.025));
        chassis.pair(m.steel, bar([legs + 0.06, 0.45, 0.84], [legs + 0.75, deck - 0.18, 0.62], 0.025));
        const guardFrom = legs + 0.4, guardTo = rear - spacing - radius - 0.16;
        if (guardTo - guardFrom > 2.4 && !container) {
            chassis.pair(m.trim, block(guardFrom + 0.05, guardFrom + 0.85, 0.48, deck - 0.17, outer - 0.55, outer - 0.03, 0.025));
            sideGuard(chassis, m, guardFrom + 0.95, guardTo, 0.42, deck - 0.3, outer);
        } else sideGuard(chassis, m, guardFrom, guardTo, 0.42, deck - 0.36, outer);
        tail(chassis, m, L, deck, half);
        const cage = new Kit();
        frame(cage, m, style, L, H, deck, half);
        return { chassis, cage, cab, cabRear, cabFront: Math.min(steer - 1.35, cabRear - 1.9) };
    }

    function rigidTruck(m, spec, bay) {
        const { L, H } = bay, half = bay.W / 2, { deck, rear, steer, radius } = spec;
        const chassis = new Kit(), top = deck + H + 0.085;
        const cabHalf = Math.min(1.2, half - 0.03), cabRear = -0.12;
        const cabFront = Math.min(steer - 1.28, cabRear - 1.75);
        const outer = half + 0.02;

        chassis.pair(m.steel, block(steer - 0.6, L - 0.05, Math.min(radius + 0.2, deck - 0.34), deck - 0.13, 0.38, 0.46));
        axle(chassis, m, steer, radius, 0.28, cabHalf - 0.01, 'steer');
        axle(chassis, m, rear, radius, 0.54, outer, 'dual');
        mudguard(chassis, m, rear, radius, 0.54, outer, { from: 12, to: 168 });
        bed(chassis, m, L, deck, half, m.rail);

        // Depo ve akü dolabı kabinin arkasında, sonrası yan bariyer.
        const from = steer + radius * 1.18 + 0.2, low = 0.38, high = Math.min(deck - 0.18, 0.95);
        const free = rear - radius - 0.2;
        const tankTo = Math.min(from + 1.05, free);
        fuelTank(chassis, m, from, tankTo, low, high, outer - 0.03, m.alloy);
        chassis.add(m.trim, block(from, Math.min(from + 0.8, free), low, high, -outer + 0.03, -outer + 0.55, 0.03));
        sideGuard(chassis, m, tankTo + 0.12, free, 0.42, deck - 0.28, outer);
        sideGuard(chassis, m, rear + radius + 0.25, L - 0.3, 0.42, deck - 0.28, outer);
        tail(chassis, m, L, deck, half);
        const cage = new Kit();
        frame(cage, m, 'box', L, H, deck, half);

        const roof = Math.min(2.72, top - 0.3);
        const cab = heavyCab(m, {
            front: cabFront, rear: cabRear, steer, radius, half: cabHalf, roof, top: top - 0.03,
        });
        return { chassis, cage, cab, cabRear, cabFront };
    }

    function panelVan(m, spec, bay) {
        const { L, H } = bay, { deck, rear, steer, radius } = spec;
        const chassis = new Kit(), half = bay.W / 2 + 0.13, roof = deck + H + 0.1;
        const cabFront = steer - 0.95, end = L + 0.09, sill = 0.27, arch = radius * 1.2;

        axle(chassis, m, steer, radius, 0.22, half - 0.01, 'van');
        axle(chassis, m, rear, radius, 0.22, half - 0.01, 'van');
        chassis.add(m.black, block(0, L, 0.3, deck - 0.01, -bay.W / 2 + 0.12, bay.W / 2 - 0.12));
        chassis.add(m.steel, block(0, L, deck - 0.04, deck - 0.008, -bay.W / 2, bay.W / 2));

        // Eşik paneli tabanın hizasında biter; yalnız arka tekerin üstünde kabarır.
        const line = deck + 0.03, hump = Math.sqrt(Math.max(0, (arch + 0.07) ** 2 - (line - radius) ** 2));
        chassis.pair(m.paint, slab(outline([
            [0, line], [0, sill], ...archway(rear, radius, arch, sill).reverse(), [end, sill], [end, line],
            ...(hump ? archway(rear, radius, arch + 0.07, line) : []),
        ]), half - 0.03, half));
        chassis.pair(m.black, fender(rear, radius, arch - 0.03, arch + 0.012, -10, 190, half - 0.2, half + 0.008));
        chassis.pair(m.trim, block(0.02, rear - arch - 0.06, 0.44, 0.52, half - 0.01, half + 0.014, 0.01));
        chassis.pair(m.trim, block(rear + arch + 0.06, end - 0.04, 0.44, 0.52, half - 0.01, half + 0.014, 0.01));

        // Gövde sütunları ve tavan kuşağı.
        const cage = new Kit();
        const ring = polygon([[half - 0.15, roof - 0.13], [half, roof - 0.13], [half, roof - 0.04], [half - 0.05, roof], [half - 0.15, roof]], 0.03);
        cage.pair(m.paint, new THREE.ExtrudeGeometry(ring, { depth: end, bevelEnabled: false }).applyMatrix4(
            new THREE.Matrix4().set(0, 0, -1, end, 0, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0, 1)));
        cage.pair(m.paint, block(-0.05, 0.1, line - 0.02, roof - 0.1, half - 0.09, half, 0.02));
        cage.pair(m.paint, block(L - 0.02, end, sill + 0.02, roof - 0.05, half - 0.12, half, 0.025));
        cage.add(m.paint, block(L, end, roof - 0.13, roof, -half + 0.04, half - 0.04, 0.02));

        // Dikey stoplar, tampon, plaka.
        chassis.pair(m.red, block(end - 0.03, end + 0.012, 0.98, 1.22, half - 0.105, half - 0.01, 0.012));
        chassis.pair(m.amber, block(end - 0.03, end + 0.012, 0.86, 0.97, half - 0.105, half - 0.01, 0.012));
        chassis.pair(m.lamp, block(end - 0.03, end + 0.012, 0.76, 0.85, half - 0.105, half - 0.01, 0.012));
        chassis.add(m.trim, block(L - 0.02, end + 0.09, 0.3, deck - 0.05, -half + 0.01, half - 0.01, 0.03));
        chassis.add(m.plate, block(end + 0.088, end + 0.094, 0.34, 0.45, -0.26, 0.26));

        return { chassis, cage, cab: vanNose(m, { front: cabFront, steer, radius, half, roof, rear: -0.035 }), cabRear: -0.02, cabFront };
    }

    // ── Dışa açılan yüz ─────────────────────────────────────────────────────

    /**
     * Aracı kurar. spec: { shape: 'van'|'truck'|'semi'|'container', reefer, deck, front, rear,
     * drive, steer, radius } (metre), bay: { L, H, W }, tools: { surface, tiled, floorSurface,
     * panelSurface }. Dönen: { group, cab, faces, cabFront, cabRear }.
     */
    function build(three, spec, bay, tools) {
        THREE = three;
        const m = palette();
        const style = { van: 'van', truck: 'box', container: 'container' }[spec.shape] ?? (spec.reefer ? 'reefer' : 'curtain');
        const model = spec.shape === 'van' ? panelVan(m, spec, bay)
            : spec.shape === 'truck' ? rigidTruck(m, spec, bay) : semiTrailer(m, spec, bay, style);

        const group = new THREE.Group();
        const chassis = model.chassis.build(), cab = model.cab.build();
        const cage = model.cage.build();
        for (const part of [chassis, cage, cab]) part.position.set(0, -spec.deck, bay.W / 2);
        // İnce profillerin gölgesi etiketlerin üstünde çizgi gibi dururdu.
        for (const part of cage.children) part.userData.noShadow = true;

        // Yük tabanı: frigorifikte kanallı alüminyum, ötekilerde ahşap.
        const floor = new THREE.Mesh(new THREE.PlaneGeometry(bay.L, bay.W), new THREE.MeshStandardMaterial({
            map: spec.reefer ? tools.tiled(tools.panelSurface(), bay.W / 0.2, 1) : tools.tiled(tools.floorSurface(), bay.L / 1.6, bay.W / 1.2),
            roughness: spec.reefer ? 0.45 : 0.75, metalness: spec.reefer ? 0.35 : 0,
        }));
        if (spec.reefer) { floor.material.map.rotation = Math.PI / 2; floor.material.color.set(0xc3cad1); }
        floor.rotation.x = -Math.PI / 2;
        floor.position.set(bay.L / 2, -0.004, bay.W / 2);

        const faces = walls(style, tools, bay);
        group.add(chassis, cage, cab, floor, ...faces.map(f => f.mesh));
        return { group, cab, faces, cabFront: model.cabFront, cabRear: model.cabRear };
    }

    // ── Forklift ────────────────────────────────────────────────────────────

    /** Gövde parçası gibi yuvarlak uzuv: iki ucu kubbeli çubuk. */
    function limb(a, b, radius) {
        const from = new THREE.Vector3(...a), to = new THREE.Vector3(...b);
        const direction = to.clone().sub(from);
        return new THREE.CapsuleGeometry(radius, direction.length(), 6, 14).applyMatrix4(
            new THREE.Matrix4().compose(
                from.add(to).multiplyScalar(0.5),
                new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), direction.normalize()),
                new THREE.Vector3(1, 1, 1)));
    }

    /** Eğri boyunca hortum. */
    const hose = (points, radius) => new THREE.TubeGeometry(
        new THREE.CatmullRomCurve3(points.map(p => new THREE.Vector3(...p))), 24, radius, 8);

    /** Oturan operatör: baret, reflektörlü yelek, eller direksiyonda. */
    function operator(kit) {
        const cloth = color => new THREE.MeshStandardMaterial({ color, roughness: 0.85 });
        const navy = cloth(0x27364a), vest = cloth(0xe4572e), skin = cloth(0xd2a07c), boot = cloth(0x2a2420);
        const helmet = new THREE.MeshStandardMaterial({ color: 0xf8fafc, roughness: 0.3 });
        const tape = new THREE.MeshStandardMaterial({ color: 0xe8edf0, roughness: 0.3, metalness: 0.3 });

        kit.add(vest, limb([1.27, 1.06, 0], [1.29, 1.38, 0], 0.135).scale(1, 1, 1.25));
        for (const y of [1.12, 1.27])
            kit.add(tape, new THREE.CylinderGeometry(0.139, 0.139, 0.035, 28).scale(1, 1, 1.25).translate(1.278, y, 0));
        kit.add(skin, limb([1.27, 1.5, 0], [1.26, 1.56, 0], 0.05));
        kit.add(skin, new THREE.SphereGeometry(0.098, 24, 18).scale(1, 1.15, 0.92).translate(1.245, 1.65, 0));
        kit.add(helmet, new THREE.SphereGeometry(0.122, 28, 14, 0, Math.PI * 2, 0, Math.PI / 2).translate(1.25, 1.69, 0));
        kit.add(helmet, new THREE.CylinderGeometry(0.128, 0.132, 0.014, 28).scale(1.18, 1, 1).translate(1.232, 1.69, 0));
        kit.pair(navy, limb([1.28, 1.4, 0.18], [1.12, 1.17, 0.24], 0.052));
        kit.pair(navy, limb([1.12, 1.17, 0.24], [0.93, 1.2, 0.15], 0.043));
        kit.pair(skin, new THREE.SphereGeometry(0.047, 16, 12).translate(0.88, 1.21, 0.13));
        kit.pair(navy, limb([1.24, 0.97, 0.1], [0.92, 0.96, 0.13], 0.078));
        kit.pair(navy, limb([0.92, 0.95, 0.13], [0.86, 0.56, 0.13], 0.058));
        kit.pair(boot, block(0.68, 0.92, 0.42, 0.52, 0.08, 0.18, 0.04));
    }

    /**
     * Denge ağırlıklı forklift. Burnu −x'e bakar, x = 0 çatal aynasının (yükün dayandığı) yüzü.
     * Hareketli parçalar ayrıdır: { group, mast, forks, backrest, axles: [{ part, radius }] }.
     * Yük siperi (backrest) çatalla kalkar; `backrest.fit(y)` üst kenarını en çok y'ye indirir.
     */
    function forklift(three) {
        THREE = three;
        const m = palette();
        const paint = new THREE.MeshPhysicalMaterial({
            color: 0xf2a20c, roughness: 0.42, clearcoat: 1, clearcoatRoughness: 0.08,
        });
        const cast = new THREE.MeshStandardMaterial({ color: 0x3f444b, roughness: 0.55, metalness: 0.15 });
        const forged = new THREE.MeshStandardMaterial({ color: 0x5b626a, roughness: 0.42, metalness: 0.7 });
        const body = new Kit(), mast = new Kit(), forks = new Kit(), backrest = new Kit();
        const half = 0.53, front = { x: 0.56, r: 0.31 }, rear = { x: 1.66, r: 0.24 };

        // Denge ağırlığı: arkaya bakan eğri döküm; yüzey −x'e kurulduğu için aynalanır.
        const turn = new THREE.Matrix4().makeScale(-1, 1, 1);
        const weight = new Shell([
            [-2.195, 0.17, 0.16], [-2.205, 0.32, 0.18], [-2.21, 0.6, 0.2], [-2.18, 0.84, 0.18],
            [-2.05, 0.99, 0.14], [-1.8, 1.03, 0.1], [-1.34, 1.03, 0.08],
        ], half, 0.07);
        body.add(cast, weight.patch(0, 1, -1, 1, 0, 40, 48), turn);
        body.pair(cast, face(outline([
            ...weight.edge(), [-1.34, 0.17], ...archway(-rear.x, rear.r, 0.29, 0.17),
        ]), half), turn);
        body.add(cast, weight.back(0.17), turn);
        body.pair(m.black, fender(rear.x, rear.r, 0.275, 0.292, -10, 190, half - 0.24, half + 0.004));
        body.add(m.black, block(1.36, 2.05, 0.19, 0.9, -half + 0.24, half - 0.24));   // tekerlek boşluğunun içi
        for (let i = 0; i < 5; i++) body.add(m.black, weight.band(0.66 + i * 0.035, 0.68 + i * 0.035, -0.45, 0.45, 0.004, 2), turn);
        body.add(m.black, weight.band(0.4, 0.5, -0.12, 0.12, 0.004, 3, 6), turn);
        body.add(m.chrome, bar([2.2, 0.38, 0], [2.2, 0.53, 0], 0.016));
        for (let i = 0; i < 8; i++) {
            const v = -0.62 + i * 0.155;
            body.add(i % 2 ? m.black : paint, weight.band(0.25, 0.32, v, v + 0.155, 0.005, 3, 6), turn);
        }

        // Şasi, basamak ve motor kaputu.
        body.add(m.black, block(0.3, 1.5, 0.15, 0.4, -half + 0.26, half - 0.26));
        body.pair(cast, block(0.92, 1.36, 0.16, 0.4, half - 0.3, half - 0.01, 0.025));
        body.pair(m.black, block(0.95, 1.3, 0.22, 0.34, half - 0.02, half - 0.006));
        body.pair(m.rail, block(0.95, 1.3, 0.22, 0.24, half - 0.1, half + 0.012, 0.006));
        body.add(m.black, block(0.62, 1.05, 0.38, 0.415, -half + 0.05, half - 0.05, 0.012));
        body.add(paint, block(1.0, 1.4, 0.4, 0.87, -half + 0.03, half - 0.03, 0.07));
        for (let i = 0; i < 4; i++)
            body.pair(m.black, block(1.1, 1.3, 0.54 + i * 0.045, 0.56 + i * 0.045, half - 0.034, half - 0.026));
        body.pair(m.black, stroke(polygon([[1.06, 0.47], [1.34, 0.47], [1.34, 0.8], [1.06, 0.8]], 0.03), 0.007, half - 0.027));

        // Ön kaporta: çamurluklar ve gösterge paneli.
        body.pair(paint, fender(front.x, front.r, 0.345, 0.385, 5, 172, 0.27, half + 0.02));
        body.add(paint, slab(polygon([[0.34, 0.4], [0.72, 0.4], [0.76, 0.72], [0.66, 1.0], [0.42, 1.0], [0.34, 0.78]], 0.06), -0.36, 0.36));
        body.add(m.black, slab(polygon([[0.42, 0.985], [0.67, 0.985], [0.74, 1.08], [0.5, 1.1]], 0.025), -0.34, 0.34));
        body.add(m.glass, block(0.6, 0.72, 1.075, 1.09, -0.3, -0.14, 0.006));
        body.add(m.black, bar([0.68, 0.98, 0], [0.86, 1.18, 0], 0.028));
        const tilt = new THREE.Matrix4().compose(
            new THREE.Vector3(0.87, 1.2, 0),
            new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 0, 1), new THREE.Vector3(0.67, 0.74, 0).normalize()),
            new THREE.Vector3(1, 1, 1));
        body.add(m.black, new THREE.TorusGeometry(0.15, 0.014, 10, 40), tilt);
        body.add(m.black, new THREE.CylinderGeometry(0.035, 0.035, 0.02, 20).rotateX(Math.PI / 2), tilt);
        for (const a of [0.5, 2.6, 4.7])
            body.add(m.black, bar([0, 0, 0], [Math.cos(a) * 0.15, Math.sin(a) * 0.15, 0], 0.009), tilt);
        for (const z of [0.2, 0.25, 0.3]) {
            body.add(m.steel, bar([0.62, 1.06, z], [0.67, 1.2, z], 0.007));
            body.add(m.black, new THREE.SphereGeometry(0.018, 12, 10).translate(0.67, 1.205, z));
        }

        // Koltuk.
        body.add(m.black, block(1.02, 1.46, 0.86, 0.97, -0.25, 0.25, 0.045));
        body.pair(m.black, block(1.06, 1.44, 0.93, 1.0, 0.18, 0.26, 0.03));
        const lean = new THREE.Matrix4().makeTranslation(1.43, 0.94, 0).multiply(new THREE.Matrix4().makeRotationZ(-0.14));
        body.add(m.black, block(0, 0.1, 0, 0.56, -0.23, 0.23, 0.045), lean);
        body.pair(m.trim, block(-0.02, 0.05, 0.06, 0.44, 0.16, 0.235, 0.03), lean);
        body.pair(m.black, block(1.08, 1.4, 1.1, 1.14, 0.27, 0.32, 0.018));
        operator(body);

        // Koruma kafesi: eğik dikmeler, çerçeve ve ızgara; farlar, tepe lambası, mavi uyarı ışığı.
        const top = 2.08, cage = m.black;
        body.pair(cage, hose([[0.42, 0.72, 0.42], [0.43, 1.05, 0.44], [0.52, 1.6, 0.45], [0.6, 1.98, 0.45], [0.7, top, 0.45]], 0.027));
        body.pair(cage, hose([[1.72, 1.0, 0.44], [1.71, 1.4, 0.45], [1.66, 1.9, 0.45], [1.56, top, 0.45]], 0.027));
        body.pair(cage, bar([0.68, top, 0.45], [1.58, top, 0.45], 0.027));
        for (const x of [0.66, 1.6]) body.add(cage, bar([x, top - 0.012, -0.45], [x, top - 0.012, 0.45], 0.024));
        for (let i = 1; i < 8; i++) {
            const x = 0.66 + i * 0.1175;
            body.add(cage, block(x - 0.006, x + 0.006, top - 0.025, top + 0.018, -0.45, 0.45));
        }
        for (const side of [-1, 1]) {
            body.add(m.black, block(0.53, 0.6, 1.8, 1.91, side * 0.36 - 0.06, side * 0.36 + 0.06, 0.015));
            body.add(m.lamp, block(0.522, 0.532, 1.815, 1.895, side * 0.36 - 0.048, side * 0.36 + 0.048, 0.004));
            body.add(m.red, block(1.72, 1.745, 1.5, 1.62, side * 0.45 - 0.022, side * 0.45 + 0.022, 0.008));
            body.add(m.amber, block(1.725, 1.75, 1.42, 1.49, side * 0.45 - 0.022, side * 0.45 + 0.022, 0.008));
        }
        body.add(m.black, new THREE.CylinderGeometry(0.05, 0.055, 0.03, 20).translate(1.5, top + 0.03, 0.3));
        body.add(m.amber, new THREE.CylinderGeometry(0.036, 0.042, 0.075, 20).translate(1.5, top + 0.08, 0.3));

        // Dış direk: U profiller, bağlantı kirişleri, eğme silindirleri.
        for (const [x0, x1, z0, z1] of [[0.13, 0.25, 0.4, 0.418], [0.13, 0.147, 0.34, 0.41], [0.233, 0.25, 0.34, 0.41]])
            body.pair(m.steel, block(x0, x1, 0.06, 2.03, z0, z1));
        for (const y of [0.1, 1.02, 1.94]) body.add(m.steel, block(0.225, 0.265, y, y + 0.09, -0.41, 0.41, 0.008));
        body.pair(m.steel, bar([0.27, 0.62, 0.36], [0.52, 0.5, 0.36], 0.034));
        body.pair(m.chrome, bar([0.22, 0.645, 0.36], [0.3, 0.606, 0.36], 0.019));
        body.pair(m.chrome, bar([0.2, 0.9, 0.27], [0.2, 1.98, 0.27], 0.017));
        body.pair(m.steel, bar([0.2, 0.08, 0.27], [0.2, 1.1, 0.27], 0.03));
        for (const z of [-0.05, 0.05])
            body.add(m.black, hose([[0.24, 1.9, z], [0.3, 1.2, z * 1.4], [0.31, 0.7, z * 1.8], [0.38, 0.5, z * 2]], 0.011));

        // İç direk: yük kalktıkça yükselir; zincirler çatal aynasına iner.
        for (const [x0, x1, z0, z1] of [[0.11, 0.215, 0.315, 0.332], [0.11, 0.126, 0.275, 0.325], [0.2, 0.215, 0.275, 0.325]])
            mast.pair(forged, block(x0, x1, 0.06, 1.97, z0, z1));
        for (const y of [0.12, 1.88]) mast.add(forged, block(0.13, 0.2, y, y + 0.075, -0.32, 0.32, 0.008));
        mast.pair(m.black, block(0.108, 0.122, 0.5, 1.86, 0.13, 0.155));
        mast.pair(forged, new THREE.CylinderGeometry(0.05, 0.05, 0.035, 24).rotateX(Math.PI / 2).translate(0.15, 1.86, 0.142));

        // Çatal: L biçimli, uca doğru incelen iki diş; ayna ve yük siperi.
        const tine = polygon([
            [0.045, -0.042], [0.045, 0.56], [0.004, 0.56], [0.004, 0], [-1.04, -0.012], [-1.08, -0.022], [-1.04, -0.03], [-0.25, -0.042],
        ], 0.006);
        forks.pair(forged, slab(tine, 0.2, 0.32));
        for (const y of [0.07, 0.43]) forks.add(m.black, block(0.046, 0.1, y, y + 0.095, -0.47, 0.47, 0.012));
        forks.pair(m.black, block(0.05, 0.1, 0.08, 0.52, 0.2, 0.24));
        const low = 0.52, high = 1.195;
        for (const y of [low, high - 0.035]) backrest.add(m.black, block(0.05, 0.08, y - low, y - low + 0.035, -0.47, 0.47, 0.01));
        for (let i = 0; i < 7; i++) {
            const z = -0.455 + i * 0.1517;
            backrest.add(m.black, block(0.052, 0.078, 0, high - low - 0.01, z - 0.013, z + 0.013));
        }

        // Tekerlekler ayrı: yol aldıkça döner.
        const group = new THREE.Group();
        const axles = [[front, 0.23, half + 0.01], [rear, 0.18, half - 0.015]].map(([{ x, r }, width, outer]) => {
            const kit = new Kit(), wheel = wheelKit({ ...m, alloy: m.plate }, r, width, 'van');
            kit.include(wheel, at(0, 0, outer - width / 2));
            kit.include(wheel, at(0, 0, width / 2 - outer).multiply(new THREE.Matrix4().makeRotationY(Math.PI)));
            const part = kit.build();
            part.position.set(x, r, 0);
            group.add(part);
            return { part, radius: r };
        });

        const parts = { mast: mast.build(), forks: forks.build(), backrest: backrest.build() };
        parts.backrest.position.y = low;
        parts.backrest.fit = y => { parts.backrest.scale.y = Math.min(1, Math.max(0.05, (y - low) / (high - low))); };
        parts.forks.add(parts.backrest);
        group.add(body.build(), parts.mast, parts.forks);
        return { group, ...parts, axles };
    }

    /** Forkliftin çalıştığı rampa: beton blok, sarı-siyah kenar ve kasaya uzanan sac köprü. */
    function dock(three, { L, W }, depth, length, tools) {
        THREE = three;
        const kit = new Kit(), m = palette();
        const concrete = new THREE.MeshStandardMaterial({
            map: tools.tiled(tools.concreteSurface(), 0.8, 0.6), color: 0xd5d9de, roughness: 0.95,
        });
        const yellow = new THREE.MeshStandardMaterial({ color: 0xf2c230, roughness: 0.7 });
        const plate = new THREE.MeshStandardMaterial({ color: 0x9aa2ab, roughness: 0.45, metalness: 0.6 });
        const from = L + 0.06, half = W / 2 + 0.3;

        kit.add(concrete, block(from, L + length, -depth, -0.012, -half, half));
        const pieces = Math.max(6, Math.round(2 * half / 0.22)), size = 2 * half / pieces;
        for (let i = 0; i < pieces; i++)
            kit.add(i % 2 ? m.black : yellow, block(from - 0.004, from + 0.12, -0.12, -0.008, -half + i * size, -half + (i + 1) * size));
        // Köprü sacı: kapı eşiğindeki boşluğu örter.
        const lip = W / 2 - 0.16;
        kit.add(plate, block(L - 0.2, L + 0.75, -0.006, 0.006, -lip, lip));
        for (let x = L - 0.12; x < L + 0.7; x += 0.09) kit.add(m.steel, block(x, x + 0.012, 0.006, 0.0085, -lip + 0.05, lip - 0.05));
        const group = kit.build();
        group.position.z = W / 2;
        return group;
    }

    window.rotaVehicleModels = { build, forklift, dock };
})();
