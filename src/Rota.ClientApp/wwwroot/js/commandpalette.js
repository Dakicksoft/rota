/**
 * Komut paletinin global kısayolu: ⌘K (macOS) / Ctrl+K (Windows, Linux).
 *
 * Neden JS: Blazor'ın klavye olayları odaklanmış öğeye bağlı. Palet her yerden
 * açılmalı — kullanıcı tabloya, forma ya da hiçbir yere odaklanmış olabilir — bu da
 * document seviyesinde bir dinleyici gerektiriyor.
 *
 * Yazı alanlarında da çalışıyor: ⌘K hiçbir tarayıcıda metin düzenleme kısayolu değil
 * ve "aramayı aç" beklentisi alan içindeyken de geçerli. Buna karşılık Escape yalnızca
 * palet açıkken yakalanıyor; kapalıyken Escape'i yutmak, açık bir menüyü ya da diyaloğu
 * kapatmak isteyen kullanıcıyı engellerdi.
 */
window.rotaCommandPalette = (function () {
    'use strict';

    let handler = null;

    return {
        /** @param {any} dotNetRef Toggle() ve Close() metotlarını taşıyan .NET nesnesi. */
        register(dotNetRef) {
            this.dispose();

            handler = (e) => {
                const isToggle = (e.metaKey || e.ctrlKey) && (e.key === 'k' || e.key === 'K');

                if (isToggle) {
                    // Tarayıcının kendi kısayolu (Firefox'ta arama çubuğu) devreye girmesin.
                    e.preventDefault();
                    dotNetRef.invokeMethodAsync('Toggle');
                }
            };

            document.addEventListener('keydown', handler);
        },

        dispose() {
            if (handler) {
                document.removeEventListener('keydown', handler);
                handler = null;
            }
        },

        /**
         * Kısayol ipucunun doğru tuşu göstermesi için: Apple platformlarında ⌘, ötekilerde Ctrl.
         * navigator.platform kullanımdan kalkıyor ama userAgentData her tarayıcıda yok;
         * ikisi de yoksa userAgent'a düşülüyor.
         */
        isApplePlatform() {
            const p = navigator.userAgentData?.platform || navigator.platform || navigator.userAgent || '';
            return /mac|iphone|ipad|ipod/i.test(p);
        },

        /** Palet açıldığında arama alanına odaklan — fare gerektirmemeli. */
        focus(elementId) {
            // Diyalog animasyonu bitmeden odak alan henüz DOM'da olmayabiliyor.
            requestAnimationFrame(() => {
                const el = document.getElementById(elementId);
                if (el) el.focus();
            });
        },
    };
})();
