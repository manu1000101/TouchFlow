using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using TouchFlow.Core;

namespace TouchFlow.UI.Switcher;

internal static class IconLoader
{
    private static readonly Dictionary<string, BitmapSource?> Cache = [];

    /// <summary>UI thread only.</summary>
    public static BitmapSource? Get(AppWindow w)
    {
        var key = w.ExePath ?? w.ProcessName;
        if (Cache.TryGetValue(key, out var cached)) return cached;
        BitmapSource? icon = null;
        try { icon = FromStoreApp(w.ProcessId) ?? (w.ExePath is { } path ? FromShell(path) : null) ?? FromWindow(w.Handle); }
        catch (Exception ex) when (ex is COMException or ExternalException or ArgumentException or InvalidCastException) { }
        return Cache[key] = icon;
    }

    private static BitmapSource? FromStoreApp(int pid)
    {
        var p = OpenProcess(0x1000, false, (uint)pid);
        if (p == 0) return null;
        try
        {
            uint n = 256;
            var id = new StringBuilder((int)n);
            return GetApplicationUserModelId(p, ref n, id) == 0 ? FromShell("shell:AppsFolder\\" + id) : null;
        }
        finally { CloseHandle(p); }
    }

    private static BitmapSource? FromShell(string name)
    {
        var iid = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(name, 0, ref iid, out var factory) != 0) return null;
        try
        {
            if (factory.GetImage(new SIZE { W = 64, H = 64 }, 0x4 /* icon only */, out var bitmap) != 0) return null;
            try { return Freeze(FromPremultiplied(bitmap)); }
            finally { DeleteObject(bitmap); }
        }
        finally { Marshal.ReleaseComObject(factory); }
    }

    /// <summary>CreateBitmapSourceFromHBitmap drops transparency, so copy the 32-bit pixels directly.</summary>
    private static BitmapSource? FromPremultiplied(nint hbitmap)
    {
        var info = new BITMAP();
        if (GetObjectW(hbitmap, Marshal.SizeOf<BITMAP>(), ref info) == 0 || info.BitsPixel != 32) return null;
        var header = new BITMAPINFOHEADER { Size = 40, Width = info.Width, Height = -info.Height, Planes = 1, BitCount = 32 };
        var pixels = new byte[info.Width * info.Height * 4];
        var dc = GetDC(0);
        try { if (GetDIBits(dc, hbitmap, 0, (uint)info.Height, pixels, ref header, 0) == 0) return null; }
        finally { ReleaseDC(0, dc); }
        return BitmapSource.Create(info.Width, info.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, pixels, info.Width * 4);
    }

    private static BitmapSource? FromWindow(nint h)
    {
        SendMessageTimeoutW(h, 0x7F, 1, 0, 2, 80, out var icon);
        if (icon == 0) icon = GetClassLongPtrW(h, -14);
        return icon == 0 ? null : Freeze(Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions()));
    }

    private static BitmapSource? Freeze(BitmapSource? b) { b?.Freeze(); return b; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE size, int flags, out nint bitmap); }
    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, X, Y, Used, Important; }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHCreateItemFromParsingName(string path, nint ctx, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] private static extern int GetObjectW(nint o, int size, ref BITMAP b);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("user32.dll")] private static extern nint SendMessageTimeoutW(nint h, uint msg, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] private static extern nint GetClassLongPtrW(nint h, int index);
    [DllImport("kernel32.dll")] private static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern int GetApplicationUserModelId(nint process, ref uint length, StringBuilder id);
}
