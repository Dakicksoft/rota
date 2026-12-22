using Microsoft.Maui.Graphics;

namespace Rota.Mobile.Controls;

/// <summary>
/// Parmakla imza alanı.
///
/// <para>Teslim kanıtının çekirdeği: müşteri yükü aldığına dair imzalıyor ve imza
/// siparişe bağlanıyor. Çizgiler ayrı ayrı tutuluyor (tek bir kesintisiz yol değil);
/// parmak kaldırılıp yeniden konduğunda araya düz bir çizgi çekilmesin diye.</para>
/// </summary>
public sealed class SignaturePad : GraphicsView
{
    private readonly SignatureDrawable _drawable = new();

    public SignaturePad()
    {
        Drawable = _drawable;

        StartInteraction += OnStart;
        DragInteraction += OnDrag;
        EndInteraction += OnEnd;
    }

    /// <summary>İmza atıldı mı — boş bir alanı kanıt diye göndermek anlamsız.</summary>
    public bool HasSignature => _drawable.HasContent;

    /// <summary>İmza rengi. Beyaz zemin üzerinde koyu çizgi.</summary>
    public Color InkColor
    {
        get => _drawable.InkColor;
        set
        {
            _drawable.InkColor = value;
            Invalidate();
        }
    }

    public void Clear()
    {
        _drawable.Clear();
        Invalidate();
    }

    private void OnStart(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0) return;

        _drawable.BeginStroke(e.Touches[0]);
        Invalidate();
    }

    private void OnDrag(object? sender, TouchEventArgs e)
    {
        if (e.Touches.Length == 0) return;

        _drawable.ExtendStroke(e.Touches[0]);
        Invalidate();
    }

    private void OnEnd(object? sender, TouchEventArgs e) => _drawable.EndStroke();

    private sealed class SignatureDrawable : IDrawable
    {
        private readonly List<List<PointF>> _strokes = [];
        private List<PointF>? _current;

        public bool HasContent => _strokes.Any(s => s.Count > 1);

        public Color InkColor { get; set; } = Colors.Black;

        public void BeginStroke(PointF point)
        {
            _current = [point];
            _strokes.Add(_current);
        }

        public void ExtendStroke(PointF point) => _current?.Add(point);

        public void EndStroke() => _current = null;

        public void Clear()
        {
            _strokes.Clear();
            _current = null;
        }

        public void Draw(ICanvas canvas, RectF rect)
        {
            // Zemin beyaz çiziliyor: kaydedilen görüntü saydam olursa, koyu temada
            // açılan bir belgede imza görünmez olurdu.
            canvas.FillColor = Colors.White;
            canvas.FillRectangle(rect);

            canvas.StrokeColor = InkColor;
            canvas.StrokeSize = 2.5f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;

            foreach (var stroke in _strokes)
            {
                if (stroke.Count < 2) continue;

                using var path = new PathF();
                path.MoveTo(stroke[0].X, stroke[0].Y);

                for (var i = 1; i < stroke.Count; i++)
                    path.LineTo(stroke[i].X, stroke[i].Y);

                canvas.DrawPath(path);
            }
        }
    }
}
