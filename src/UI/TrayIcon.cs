using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace NetTraffic.UI
{
    /// <summary>
    /// Runtime icon factory using the Netflow brand artwork (see IconArt).
    /// Tray variants append a connection state dot; window/exe variants do not.
    /// </summary>
    public static class TrayIcon
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr hIcon);

        public static Icon Create(int size)
        {
            return Create(size, true);
        }

        public static Icon Create(int size, bool connected)
        {
            return FromBitmap(IconArt.Render(Math.Max(16, size), connected, true));
        }

        public static Icon CreateAppIcon(int size)
        {
            return FromBitmap(IconArt.Render(Math.Max(16, size), true, false));
        }

        private static Icon FromBitmap(Bitmap bitmap)
        {
            using (bitmap)
            {
                IntPtr hIcon = bitmap.GetHicon();
                try
                {
                    using (Icon temporary = Icon.FromHandle(hIcon))
                    {
                        return (Icon)temporary.Clone();
                    }
                }
                finally
                {
                    DestroyIcon(hIcon);
                }
            }
        }
    }
}
