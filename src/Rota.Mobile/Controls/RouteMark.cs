using Microsoft.Maui.Graphics;

namespace Rota.Mobile.Controls;

/// <summary>
/// Markanın hareketli işareti: rota çizgisi çiziliyor, varış noktası beliriyor.
///
/// <para><b>Neden <see cref="Image"/> değil:</b> MAUI, SVG'leri derleme sırasında PNG'ye
/// çeviriyor. Bu dönüşüm SMIL animasyonunu (<c>&lt;animate&gt;</c>) düşürüyor, geriye
/// donmuş bir kare kalıyor. İşaret burada <see cref="GraphicsView"/> üzerine yeniden
/// çiziliyor — hem gerçekten hareket ediyor hem de her ekran yoğunluğunda keskin.</para>
///
/// <para>Zamanlama markanın web'deki sürümüyle aynı (logo-animated-icon.svg): 3,2 saniyelik
/// döngüde çizgi ilk %45'te çiziliyor, nokta %42–%50 arasında beliriyor, %85'e kadar
/// duruyor, sonra ikisi de geri çekiliyor.</para>
/// </summary>
public sealed class RouteMark : GraphicsView
{
    private const string AnimationName = "rota-mark";
    private const uint DurationMs = 3200;

    private readonly MarkDrawable _mark = new();

    public RouteMark()
    {
        Drawable = _mark;
        HeightRequest = 72;
        WidthRequest = 72;
    }

    public static readonly BindableProperty StrokeColorProperty = BindableProperty.Create(
        nameof(StrokeColor), typeof(Color), typeof(RouteMark), Colors.White,
        propertyChanged: (b, _, v) => ((RouteMark)b)._mark.StrokeColor = (Color)v);

    public static readonly BindableProperty DotColorProperty = BindableProperty.Create(
        nameof(DotColor), typeof(Color), typeof(RouteMark), Colors.Orange,
        propertyChanged: (b, _, v) => ((RouteMark)b)._mark.DotColor = (Color)v);

    public Color StrokeColor
    {
        get => (Color)GetValue(StrokeColorProperty);
        set => SetValue(StrokeColorProperty, value);
    }

    public Color DotColor
    {
        get => (Color)GetValue(DotColorProperty);
        set => SetValue(DotColorProperty, value);
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();

        // Handler null olduğunda görünüm ekrandan kalktı demektir. Animasyonu orada
        // durdurmak şart: sürücünün telefonunda arka planda dönen bir çizim, pili
        // vardiya bitmeden tüketirdi.
        if (Handler is null) Stop();
        else Start();
    }

    private void Start()
    {
        this.AbortAnimation(AnimationName);

        new Animation(value =>
        {
            _mark.Advance((float)value);
            Invalidate();
        }, 0, 1).Commit(this, AnimationName, 16, DurationMs, Easing.Linear, null, () => true);
    }

    private void Stop() => this.AbortAnimation(AnimationName);

    /// <summary>Marka işaretinin çizimi. Yol iki kübik Bézier eğrisinden oluşuyor.</summary>
    private sealed class MarkDrawable : IDrawable
    {
        /// <summary>Çizimin kaynak koordinat sistemi — marka SVG'sinin viewBox'ı.</summary>
        private const float ViewBox = 48f;

        private const float StrokeWidth = 3.6f;
        private const float DotRadius = 4.4f;
        private static readonly PointF DotCenter = new(34f, 14f);

        /// <summary>
        /// Yol noktaları. Eğriler önceden örnekleniyor: her karede yeniden hesaplamak,
        /// saniyede 60 kez yapılan gereksiz bir iş olurdu.
        /// </summary>
        private static readonly PointF[] Points = BuildPath();

        private static readonly float[] Cumulative = BuildLengths(Points);

        private float _pathProgress;
        private float _dotOpacity;

        public Color StrokeColor { get; set; } = Colors.White;
        public Color DotColor { get; set; } = Colors.Orange;

        /// <summary>Döngüdeki konumdan (0–1) çizgi ve nokta değerlerini üretir.</summary>
        public void Advance(float t)
        {
            // Çizgi: 0–0,45 çiziliyor · 0,45–0,85 duruyor · 0,85–1 geri çekiliyor.
            _pathProgress = t switch
            {
                < 0.45f => t / 0.45f,
                < 0.85f => 1f,
                _ => 1f - ((t - 0.85f) / 0.15f),
            };

            // Nokta: çizgi varış noktasına yaklaşırken beliriyor.
            _dotOpacity = t switch
            {
                < 0.42f => 0f,
                < 0.50f => (t - 0.42f) / 0.08f,
                < 0.85f => 1f,
                _ => 1f - ((t - 0.85f) / 0.15f),
            };
        }

        public void Draw(ICanvas canvas, RectF rect)
        {
            var size = Math.Min(rect.Width, rect.Height);
            if (size <= 0) return;

            var scale = size / ViewBox;
            var offsetX = rect.X + ((rect.Width - size) / 2f);
            var offsetY = rect.Y + ((rect.Height - size) / 2f);

            canvas.SaveState();
            canvas.Translate(offsetX, offsetY);
            canvas.Scale(scale, scale);

            DrawRoute(canvas);
            DrawDot(canvas);

            canvas.RestoreState();
        }

        private void DrawRoute(ICanvas canvas)
        {
            if (_pathProgress <= 0f) return;

            var target = Cumulative[^1] * Math.Clamp(_pathProgress, 0f, 1f);
            using var path = new PathF();
            path.MoveTo(Points[0].X, Points[0].Y);

            for (var i = 1; i < Points.Length; i++)
            {
                if (Cumulative[i] <= target)
                {
                    path.LineTo(Points[i].X, Points[i].Y);
                    continue;
                }

                // Son parça kesirli: kalemi tam hedefte durdurmak, çizimin adım adım
                // sıçramak yerine akıcı görünmesini sağlıyor.
                var span = Cumulative[i] - Cumulative[i - 1];
                var ratio = span <= 0 ? 0f : (target - Cumulative[i - 1]) / span;

                path.LineTo(
                    Points[i - 1].X + ((Points[i].X - Points[i - 1].X) * ratio),
                    Points[i - 1].Y + ((Points[i].Y - Points[i - 1].Y) * ratio));

                break;
            }

            canvas.StrokeColor = StrokeColor;
            canvas.StrokeSize = StrokeWidth;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.DrawPath(path);
        }

        private void DrawDot(ICanvas canvas)
        {
            if (_dotOpacity <= 0f) return;

            canvas.Alpha = Math.Clamp(_dotOpacity, 0f, 1f);
            canvas.FillColor = DotColor;
            canvas.FillCircle(DotCenter, DotRadius);
            canvas.Alpha = 1f;
        }

        /// <summary>Marka yolunu (iki kübik eğri) noktalara böler.</summary>
        private static PointF[] BuildPath()
        {
            const int steps = 48;
            var points = new List<PointF>(steps * 2);

            AddCurve(points, new(11, 37), new(11, 27), new(17, 24), new(24, 24), steps, includeStart: true);
            AddCurve(points, new(24, 24), new(31, 24), new(34, 21), new(34, 14), steps, includeStart: false);

            return [.. points];
        }

        private static void AddCurve(
            List<PointF> points, PointF p0, PointF p1, PointF p2, PointF p3, int steps, bool includeStart)
        {
            for (var i = includeStart ? 0 : 1; i <= steps; i++)
            {
                var t = (float)i / steps;
                var u = 1f - t;

                // Kübik Bézier açılımı.
                var x = (u * u * u * p0.X) + (3 * u * u * t * p1.X) + (3 * u * t * t * p2.X) + (t * t * t * p3.X);
                var y = (u * u * u * p0.Y) + (3 * u * u * t * p1.Y) + (3 * u * t * t * p2.Y) + (t * t * t * p3.Y);

                points.Add(new PointF(x, y));
            }
        }

        /// <summary>Başlangıçtan her noktaya kadarki yol uzunluğu.</summary>
        private static float[] BuildLengths(PointF[] points)
        {
            var lengths = new float[points.Length];

            for (var i = 1; i < points.Length; i++)
            {
                var dx = points[i].X - points[i - 1].X;
                var dy = points[i].Y - points[i - 1].Y;
                lengths[i] = lengths[i - 1] + MathF.Sqrt((dx * dx) + (dy * dy));
            }

            return lengths;
        }
    }
}
