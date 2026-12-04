using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using System;
using System.IO;

namespace CoreChess.Abstracts
{
    public abstract class BaseView : Window
    {
        protected void Initialize()
        {
            if (OperatingSystem.IsWindows()) {
                Win32Properties.AddWindowStylesCallback(this, CustomTitleBarStyles);
                ExtendClientAreaToDecorationsHint = true;
                ExtendClientAreaTitleBarHeightHint = -1;
                WindowDecorations = WindowDecorations.BorderOnly;
            }
            RestoreWindowSizeAndPosition();
        }

        /// <summary>
        /// Window styles for the custom title bar on Windows
        /// </summary>
        private static (uint style, uint exStyle) CustomTitleBarStyles(uint style, uint exStyle)
        {
            // DWM needs WS_CAPTION for the open/minimize/maximize/restore animations;
            // WindowDecorations.BorderOnly still prevents the native caption from being painted
            const uint captionStyle = 0x00C00000;
            // WS_SYSMENU owns the native caption buttons, replaced by the custom title bar
            const uint systemMenuStyle = 0x00080000;
            return ((style | captionStyle) & ~systemMenuStyle, exStyle);
        } // CustomTitleBarStyles

        public void SaveWindowSizeAndPosition()
        {
            // Save window size and position
            var ws = new WindowSize()
            {
                State = WindowState,

                Width = Bounds.Width,
                Height = Bounds.Height,

                Y = Position.Y,
                X = Position.X
            };
            ws.Save(Path.Join(App.LocalPath, $"ws{GetType().Name}.json"));
        } // SaveWindowSizeAndPosition

        public void RestoreWindowSizeAndPosition()
        {
            WindowSize ws;
            try {
                ws = WindowSize.Load(Path.Join(App.LocalPath, $"ws{GetType().Name}.json"));
                if (ws == null)
                    return;
            } catch {
                return;
            }

            var screen = Screens.ScreenFromPoint(Position);
            if (ws.State == WindowState.Maximized ||
                screen != null && ws.Width <= screen.Bounds.Width && ws.Height <= screen.Bounds.Height && ws.X <= screen.Bounds.Width && ws.Y <= screen.Bounds.Height) {
                WindowStartupLocation = WindowStartupLocation.Manual;
                WindowState = ws.State;
                if (ws.State == WindowState.Normal) {
                    Width = ws.Width;
                    Height = ws.Height;

                    Position = new PixelPoint(ws.X, ws.Y);
                }
            }
        } // RestoreWindowSizeAndPosition
    }
}