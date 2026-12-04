using Avalonia;
using Avalonia.Controls;

namespace CoreChess.Utils
{
    public static class VisualExtensions
    {
        /// <summary>
        /// Gets the window hosting the visual.
        /// Since Avalonia 12 <see cref="Visual.VisualRoot"/> is no longer the window itself.
        /// </summary>
        public static Window GetWindow(this Visual visual)
        {
            return TopLevel.GetTopLevel(visual) as Window;
        } // GetWindow
    }
}
