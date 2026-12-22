using MudBlazor;

namespace Rota.UiKit;

public class Theme
{
    public static MudTheme ApplicationTheme()
    {
        var theme = new MudTheme()
        {
            PaletteLight = new PaletteLight
            {
                // ── Primary ─ Sefer Laciverti #14375F ─────────────────────────────
                // Marka rengi bilinçli olarak yeşil/kırmızı ailesinden uzak: bu renkler
                // sipariş durumlarına (teslim edildi / iptal) ayrılmıştır.
                Primary = "#14375F",
                PrimaryContrastText = "#ffffff",
                PrimaryDarken = "#0C2340",
                PrimaryLighten = "#1E4E85",

                // ── Secondary ─ Asfalt (laciverte eğimli slate) ───────────────────
                Secondary = "#64748B",
                SecondaryContrastText = "#ffffff",
                SecondaryLighten = "#94A3B8",
                SecondaryDarken = "#475569",

                // ── Tertiary ─ Sinyal Amberi (yolun uyarı rengi) ──────────────────
                // Yalnızca dolgu/ikon/vurgu olarak kullanılır; beyaz zeminde metin
                // rengi olarak kontrastı yetersizdir, bu yüzden ContrastText koyu.
                Tertiary = "#F59E0B",
                TertiaryContrastText = "#0C2340",
                TertiaryDarken = "#B45309",
                TertiaryLighten = "#FBBF24",

                // ── Semantic ──────────────────────────────────────────────────────
                // Kontrast oranları ölçülerek seçildi. Bu renkler yalnızca ikon değil,
                // dolgulu rozet zemini olarak da kullanılıyor (sipariş durumu rozetleri
                // MudChip'in varsayılan dolgulu türünde) — dolayısıyla hem zemin/beyaz
                // yazı hem de ikon/beyaz zemin oranı tutmak zorunda.
                //
                // Eski değerler tutmuyordu: #10b981 üzerine beyaz yazı 2.54:1 idi,
                // "Teslim edildi" rozetinin yazısı beyaz zeminde kaybolmuş gibi
                // görünüyordu. #0284c7 üzerine beyaz 4.10:1 ile sınırın hemen altındaydı.
                Success = "#047857",           // beyaz yazıyla 5.48:1
                SuccessContrastText = "#ffffff",
                SuccessDarken = "#065F46",
                SuccessLighten = "#059669",
                Info = "#0369a1",              // beyaz yazıyla 5.93:1
                InfoContrastText = "#ffffff",
                InfoDarken = "#075985",
                InfoLighten = "#0284c7",
                Warning = "#d97706",
                // #7c2d12 amber zeminde 2.94:1 idi — uyarı rozetinin yazısı okunmuyordu.
                WarningContrastText = "#3F1B00",   // 4.82:1
                WarningDarken = "#b45309",
                WarningLighten = "#f59e0b",
                Error = "#dc2626",
                ErrorContrastText = "#ffffff",
                ErrorDarken = "#b91c1c",
                ErrorLighten = "#ef4444",

                // ── Surface & Layout ──────────────────────────────────────────────
                Black = "#06111F",
                White = "#ffffff",
                Background = "#F7F9FC",
                Surface = "#ffffff",
                AppbarBackground = "#ffffff",
                AppbarText = "#0F1E33",
                DrawerBackground = "#ffffff",
                DrawerIcon = "#64748B",

                // ── Typography ────────────────────────────────────────────────────
                TextPrimary = "#0F1E33",
                TextSecondary = "#5A6B82",
                TextDisabled = "#A6B4C8",

                // ── Interactive ───────────────────────────────────────────────────
                ActionDefault = "#1F3350",
                ActionDisabled = "rgba(100, 116, 139, 0.38)",
                ActionDisabledBackground = "rgba(20, 55, 95, 0.08)",

                // ── Lines & Dividers ──────────────────────────────────────────────
                Divider = "#DDE5EF",
                DividerLight = "#EEF3F9",
                TableLines = "#DDE5EF",
                LinesDefault = "#DDE5EF",
                LinesInputs = "#C3D2E4",

                // ── Overlays ──────────────────────────────────────────────────────
                OverlayLight = "rgba(247, 249, 252, 0.88)",
                OverlayDark = "rgba(6, 17, 31, 0.65)"
            },

            PaletteDark = new PaletteDark
            {
                // ── Primary ─ Gündüz Mavisi ───────────────────────────────────────
                // Lacivert koyu zeminde okunmaz; koyu temada marka rengi açılır.
                Primary = "#6BA5E7",
                PrimaryContrastText = "#06111F",
                PrimaryDarken = "#4A8AD1",
                PrimaryLighten = "#8FC0F5",

                // ── Secondary ─────────────────────────────────────────────────────
                Secondary = "#93A6BF",
                SecondaryContrastText = "#06111F",
                SecondaryDarken = "#6F8299",
                SecondaryLighten = "#B4C4D8",

                // ── Tertiary ─ Sinyal Amberi ──────────────────────────────────────
                Tertiary = "#FBBF24",
                TertiaryContrastText = "#1F1400",
                TertiaryDarken = "#F59E0B",
                TertiaryLighten = "#FCD34D",

                // ── Semantic ──────────────────────────────────────────────────────
                // Koyu temada anlam renkleri açılıyor (koyu zeminde okunabilmeleri için),
                // ama bu onları dolgu olarak kullanınca ters bir soruna çeviriyordu:
                // açık pastel zeminin üstündeki yazı da beyazdı. Ölçülen değerler
                // sırasıyla 1.92:1 (başarı), 2.14:1 (bilgi), 1.60:1 (uyarı) ve
                // 2.65:1 (hata) idi — dördü de okunmuyordu. Yazı rengi artık her
                // rengin kendi ailesinden koyu bir tona sabitlendi.
                Success = "#34d399",
                SuccessContrastText = "#04231A",   // 8.67:1
                Info = "#38bdf8",
                InfoContrastText = "#04202E",      // 7.83:1
                InfoDarken = "#0ea5e9",
                InfoLighten = "#7dd3fc",
                Warning = "#fbbf24",
                WarningContrastText = "#1F1400",   // 10.86:1 — Tertiary ile aynı, ikisi de amber
                WarningDarken = "#f59e0b",
                WarningLighten = "#fcd34d",
                Error = "#f87171",
                ErrorContrastText = "#3F0708",     // 6.10:1
                ErrorDarken = "#ef4444",
                ErrorLighten = "#fca5a5",

                // ── Surface & Layout ──────────────────────────────────────────────
                Black = "#030A14",
                White = "#F2F7FD",
                Background = "#0A1524",
                Surface = "#101E31",
                AppbarBackground = "#0A1524",
                AppbarText = "#E8EFF8",
                DrawerBackground = "#0A1524",
                DrawerText = "#E8EFF8",
                DrawerIcon = "#93A6BF",

                // ── Typography ────────────────────────────────────────────────────
                TextPrimary = "#E8EFF8",
                TextSecondary = "#93A6BF",
                TextDisabled = "rgba(147, 166, 191, 0.45)",

                // ── Interactive ───────────────────────────────────────────────────
                ActionDefault = "#CFDDEE",
                ActionDisabled = "rgba(147, 166, 191, 0.30)",
                ActionDisabledBackground = "rgba(107, 165, 231, 0.08)",

                // ── Lines & Dividers ──────────────────────────────────────────────
                Divider = "rgba(107, 165, 231, 0.14)",
                DividerLight = "rgba(107, 165, 231, 0.07)",
                TableLines = "rgba(107, 165, 231, 0.12)",
                LinesDefault = "rgba(107, 165, 231, 0.12)",
                LinesInputs = "rgba(107, 165, 231, 0.20)",

                // ── Overlays ──────────────────────────────────────────────────────
                OverlayLight = "rgba(16, 30, 49, 0.80)",
                OverlayDark = "rgba(3, 10, 20, 0.88)",
                DarkContrastText = "#06111F",
            },

            Shadows = new()
            {
                Elevation = new string[]
                {
                    "none",
                    "0 2px 8px -2px rgba(20, 55, 95, 0.12), 0 1px 3px -1px rgba(6, 17, 31, 0.08)",
                    "0 4px 12px -3px rgba(20, 55, 95, 0.14), 0 2px 5px -2px rgba(6, 17, 31, 0.10)",
                    "0 8px 24px -4px rgba(20, 55, 95, 0.15), 0 3px 8px -3px rgba(6, 17, 31, 0.10)",
                    "0 12px 32px -6px rgba(20, 55, 95, 0.18), 0 4px 12px -4px rgba(6, 17, 31, 0.12)",
                    "0 20px 48px -8px rgba(20, 55, 95, 0.20), 0 8px 20px -6px rgba(6, 17, 31, 0.14)",
                    "0px 3px 5px -1px rgba(0,0,0,0.2),0px 6px 10px 0px rgba(0,0,0,0.14),0px 1px 18px 0px rgba(0,0,0,0.12)",
                    "0px 4px 5px -2px rgba(0,0,0,0.2),0px 7px 10px 1px rgba(0,0,0,0.14),0px 2px 16px 1px rgba(0,0,0,0.12)",
                    "0px 5px 5px -3px rgba(0,0,0,0.2),0px 8px 10px 1px rgba(0,0,0,0.14),0px 3px 14px 2px rgba(0,0,0,0.12)",
                    "0px 5px 6px -3px rgba(0,0,0,0.2),0px 9px 12px 1px rgba(0,0,0,0.14),0px 3px 16px 2px rgba(0,0,0,0.12)",
                    "0px 6px 6px -3px rgba(0,0,0,0.2),0px 10px 14px 1px rgba(0,0,0,0.14),0px 4px 18px 3px rgba(0,0,0,0.12)",
                    "0px 6px 7px -4px rgba(0,0,0,0.2),0px 11px 15px 1px rgba(0,0,0,0.14),0px 4px 20px 3px rgba(0,0,0,0.12)",
                    "0px 7px 8px -4px rgba(0,0,0,0.2),0px 12px 17px 2px rgba(0,0,0,0.14),0px 5px 22px 4px rgba(0,0,0,0.12)",
                    "0px 7px 8px -4px rgba(0,0,0,0.2),0px 13px 19px 2px rgba(0,0,0,0.14),0px 5px 24px 4px rgba(0,0,0,0.12)",
                    "0px 7px 9px -4px rgba(0,0,0,0.2),0px 14px 21px 2px rgba(0,0,0,0.14),0px 5px 26px 4px rgba(0,0,0,0.12)",
                    "0px 8px 9px -5px rgba(0,0,0,0.2),0px 15px 22px 2px rgba(0,0,0,0.14),0px 6px 28px 5px rgba(0,0,0,0.12)",
                    "0px 8px 10px -5px rgba(0,0,0,0.2),0px 16px 24px 2px rgba(0,0,0,0.14),0px 6px 30px 5px rgba(0,0,0,0.12)",
                    "0px 8px 11px -5px rgba(0,0,0,0.2),0px 17px 26px 2px rgba(0,0,0,0.14),0px 6px 32px 5px rgba(0,0,0,0.12)",
                    "0px 9px 11px -5px rgba(0,0,0,0.2),0px 18px 28px 2px rgba(0,0,0,0.14),0px 7px 34px 6px rgba(0,0,0,0.12)",
                    "0px 9px 12px -6px rgba(0,0,0,0.2),0px 19px 29px 2px rgba(0,0,0,0.14),0px 7px 36px 6px rgba(0,0,0,0.12)",
                    "0px 10px 13px -6px rgba(0,0,0,0.2),0px 20px 31px 3px rgba(0,0,0,0.14),0px 8px 38px 7px rgba(0,0,0,0.12)",
                    "0px 10px 13px -6px rgba(0,0,0,0.2),0px 21px 33px 3px rgba(0,0,0,0.14),0px 8px 40px 7px rgba(0,0,0,0.12)",
                    "0px 10px 14px -6px rgba(0,0,0,0.2),0px 22px 35px 3px rgba(0,0,0,0.14),0px 8px 42px 7px rgba(0,0,0,0.12)",
                    "0 32px 64px -12px rgba(20, 55, 95, 0.22), 0 16px 32px -8px rgba(6, 17, 31, 0.16)",
                    "0 40px 80px -16px rgba(20, 55, 95, 0.24), 0 20px 40px -10px rgba(6, 17, 31, 0.18)",
                    "0px 0px 20px 0px rgba(20, 55, 95, 0.06)"
                }
            },

            LayoutProperties = new()
            {
                DefaultBorderRadius = "8px",
                AppbarHeight = "64px",
                // 240 px'te iki grup adı ("Fiyatlandırma & Bakım", "Yönetici & Geliştirici")
                // kesiliyordu: ikon ve açma okundan sonra metne 116 px kalıyordu.
                DrawerWidthLeft = "272px",
            },

            ZIndex = new ZIndex(),

            Typography = new()
            {
                // Gövde 14 px. 13 px tablolarda yoğun görünüyordu ama gün boyu ekrana bakan
                // operasyon personeli için yorucuydu; Geist 14 px'te aynı satıra Inter
                // 13 px kadar karakter sığdırıyor.
                Default = new DefaultTypography
                {
                    FontSize = ".875rem",
                    FontWeight = "400",
                    LineHeight = "1.5",
                    LetterSpacing = "normal",
                    FontFamily = ["Geist", "-apple-system", "BlinkMacSystemFont", "Segoe UI", "Helvetica Neue", "Arial", "sans-serif"]
                },
                H1 = new H1Typography
                {
                    FontSize = "2.2rem",
                    FontWeight = "700",
                    LineHeight = "1.2",
                    LetterSpacing = "-.02em"
                },
                H2 = new H2Typography
                {
                    FontSize = "1.875rem",
                    FontWeight = "600",
                    LineHeight = "1.25",
                    LetterSpacing = "-.015em"
                },
                H3 = new H3Typography
                {
                    FontSize = "1.5rem",
                    FontWeight = "600",
                    LineHeight = "1.3",
                    LetterSpacing = "-.01em"
                },
                H4 = new H4Typography
                {
                    FontSize = "1.25rem",
                    FontWeight = "600",
                    LineHeight = "1.4",
                    LetterSpacing = "-.005em"
                },
                H5 = new H5Typography
                {
                    FontSize = "1.125rem",
                    FontWeight = "600",
                    LineHeight = "1.5",
                    LetterSpacing = "0"
                },
                H6 = new H6Typography
                {
                    FontSize = "1rem",
                    FontWeight = "600",
                    LineHeight = "1.5",
                    LetterSpacing = "0"
                },
                Button = new ButtonTypography
                {
                    FontSize = ".875rem",
                    FontWeight = "500",
                    LineHeight = "1.75",
                    LetterSpacing = ".01em",
                    TextTransform = "none"
                },
                Subtitle1 = new Subtitle1Typography
                {
                    FontSize = ".9375rem",
                    FontWeight = "500",
                    LineHeight = "1.5",
                    LetterSpacing = "normal",
                    FontFamily = ["Geist", "-apple-system", "BlinkMacSystemFont", "Segoe UI", "sans-serif"]
                },
                Subtitle2 = new Subtitle2Typography
                {
                    FontSize = ".8125rem",
                    FontWeight = "500",
                    LineHeight = "1.57",
                    LetterSpacing = ".005em"
                },
                Body1 = new Body1Typography
                {
                    FontSize = ".875rem",
                    FontWeight = "400",
                    LineHeight = "1.6",
                    LetterSpacing = "0"
                },
                Body2 = new Body2Typography
                {
                    FontSize = ".8125rem",
                    FontWeight = "400",
                    LineHeight = "1.5",
                    LetterSpacing = "0"
                },
                // Alt bilgi 11 → 12 px: tablolardaki ikincil satır ("Vade …", "KDV …")
                // 11 px'te kontrastı yeterli olsa bile okunmuyordu.
                Caption = new CaptionTypography
                {
                    FontSize = "0.75rem",
                    FontWeight = "400",
                    LineHeight = "1.5",
                    LetterSpacing = ".02em"
                },
                Overline = new OverlineTypography
                {
                    FontSize = "0.6875rem",
                    FontWeight = "600",
                    LineHeight = "2",
                    LetterSpacing = ".08em"
                }
            }
        };
        return theme;
    }
}
