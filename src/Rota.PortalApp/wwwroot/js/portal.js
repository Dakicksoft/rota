// Portalın tek JS yardımcısı: bellekten dosya indirme.
//
// Belge bağlantısı doğrudan verilemiyor — istek Customer-Token başlığı gerektiriyor ve
// düz bir <a href> o başlığı taşıyamıyor. İçerik uygulamada alınıp buradan indiriliyor.
window.rotaPortal = {
    downloadFile: (fileName, contentType, base64) => {
        const bytes = Uint8Array.from(atob(base64), c => c.charCodeAt(0));
        const url = URL.createObjectURL(new Blob([bytes], { type: contentType }));

        const link = document.createElement('a');
        link.href = url;
        link.download = fileName;
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);

        // Nesne adresi bırakılırsa sekme kapanana kadar bellekte kalır.
        URL.revokeObjectURL(url);
    },
};
