using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Projektanker.Icons.Avalonia;

namespace CoreChess.Controls
{
    /// <summary>
    /// Renders a vector icon (e.g. "fas fa-cog") from the registered <see cref="IconProvider"/>.
    /// Replaces Projektanker's Icon control, whose template is not compatible with Avalonia 12.
    /// </summary>
    public class Icon : Control
    {
        public static readonly StyledProperty<string> ValueProperty =
            AvaloniaProperty.Register<Icon, string>(nameof(Value));

        public static readonly StyledProperty<IBrush> ForegroundProperty =
            TextElement.ForegroundProperty.AddOwner<Icon>();

        public static readonly StyledProperty<double> FontSizeProperty =
            TextElement.FontSizeProperty.AddOwner<Icon>();

        private Geometry m_Geometry;
        private Rect m_ViewBox;

        static Icon()
        {
            AffectsMeasure<Icon>(ValueProperty, FontSizeProperty);
            AffectsRender<Icon>(ValueProperty, ForegroundProperty);
        }

        public string Value
        {
            get => GetValue(ValueProperty);
            set => SetValue(ValueProperty, value);
        }

        public IBrush Foreground
        {
            get => GetValue(ForegroundProperty);
            set => SetValue(ForegroundProperty, value);
        }

        public double FontSize
        {
            get => GetValue(FontSizeProperty);
            set => SetValue(FontSizeProperty, value);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == ValueProperty)
                LoadIcon();
        } // OnPropertyChanged

        protected override Size MeasureOverride(Size availableSize)
        {
            if (m_Geometry == null)
                return default;

            // Icon height matches the font size, width keeps the view box aspect ratio
            var height = FontSize;
            return new Size(height * m_ViewBox.Width / m_ViewBox.Height, height);
        } // MeasureOverride

        public override void Render(DrawingContext context)
        {
            if (m_Geometry == null)
                return;

            var scale = System.Math.Min(Bounds.Width / m_ViewBox.Width, Bounds.Height / m_ViewBox.Height);
            var offsetX = (Bounds.Width - m_ViewBox.Width * scale) / 2;
            var offsetY = (Bounds.Height - m_ViewBox.Height * scale) / 2;
            var transform = Matrix.CreateTranslation(-m_ViewBox.X, -m_ViewBox.Y) *
                            Matrix.CreateScale(scale, scale) *
                            Matrix.CreateTranslation(offsetX, offsetY);

            using (context.PushTransform(transform)) {
                context.DrawGeometry(Foreground, null, m_Geometry);
            }
        } // Render

        private void LoadIcon()
        {
            m_Geometry = null;
            if (string.IsNullOrEmpty(Value))
                return;

            var model = IconProvider.Current.GetIcon(Value);
            m_ViewBox = new Rect(model.ViewBox.X, model.ViewBox.Y, model.ViewBox.Width, model.ViewBox.Height);
            m_Geometry = Geometry.Parse(model.Path);
        } // LoadIcon
    }
}
