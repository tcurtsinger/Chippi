// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Shell;

/// <summary>The Shell's COM interfaces and calls Finder uses, declared by hand in their vtable order.</summary>
internal static class ShellNative
{
    public const uint SIIGBF_RESIZETOFIT = 0x0, SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint bindContext, in Guid handler, in Guid riid, out nint result);
        [PreserveSig] int GetParent(out IShellItem parent);
        [PreserveSig] int GetDisplayName(uint form, out nint name);
        [PreserveSig] int GetAttributes(uint mask, out uint attributes);
        [PreserveSig] int Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size32 size, uint flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly record struct Size32(int Width, int Height);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    public static extern int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);

    public static IShellItem? Item(string path) =>
        SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out object item) == 0 ? (IShellItem)item : null;

    /// <summary>The Shell's picture of <paramref name="path"/> at <paramref name="pixels"/>: its thumbnail, else its icon.</summary>
    public static BitmapSource? Image(string path, int pixels, bool iconOnly)
    {
        var item = Item(path);
        if (item is null)
            return null;
        try
        {
            var factory = (IShellItemImageFactory)item;
            uint flags = SIIGBF_BIGGERSIZEOK | (iconOnly ? SIIGBF_ICONONLY : SIIGBF_RESIZETOFIT);
            if (factory.GetImage(new Size32(pixels, pixels), flags, out nint bitmap) != 0 || bitmap == 0)
                return null;
            try { return Pixels(bitmap, pixels); }
            finally { DeleteObject(bitmap); }
        }
        catch (InvalidCastException) { return null; }
        catch (COMException) { return null; }
        finally { Marshal.FinalReleaseComObject(item); }
    }

    private static BitmapSource? Pixels(nint bitmap, int pixels)
    {
        if (GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var shape) == 0 || shape.Width <= 0 || shape.Height == 0)
            return null;
        int width = shape.Width, height = (int)Math.Abs((long)shape.Height);
        if (width > 4096 || height > 4096)
            return null;
        var info = new BitmapInfo { Header = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 } };
        byte[] bytes = new byte[width * height * 4];
        nint screen = GetDC(0);
        try { if (GetDIBits(screen, bitmap, 0, (uint)height, bytes, ref info, 0) != height) return null; }
        finally { ReleaseDC(0, screen); }
        bool alpha = false;
        for (int i = 3; i < bytes.Length && !alpha; i += 4) alpha = bytes[i] != 0;
        if (!alpha)
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        else if (IconPixels.IsStraight(bytes))
            IconPixels.Premultiply(bytes); // Windows hands pictures over with straight alpha; WPF draws premultiplied
        BitmapSource image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, bytes, width * 4);
        // A picture bigger than asked (BIGGERSIZEOK) is scaled down once, here, not on every frame.
        double scale = Math.Min(1, (double)pixels / Math.Max(width, height));
        if (scale < 0.99)
            image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        image.Freeze();
        return image;
    }

    // ----- Kinds -----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct ShFileInfo
    {
        public nint Icon;
        public int IconIndex;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string TypeName;
    }

    public const uint SHGFI_TYPENAME = 0x400, SHGFI_USEFILEATTRIBUTES = 0x10;
    public const uint FILE_ATTRIBUTE_NORMAL = 0x80, FILE_ATTRIBUTE_DIRECTORY = 0x10;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern nint SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    // ----- Opening -----

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct OpenAsInfo
    {
        public string File;
        public string? Class;
        public uint Flags;
    }

    public const uint OAIF_ALLOW_REGISTRATION = 0x1, OAIF_EXEC = 0x4;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHOpenWithDialog(nint owner, ref OpenAsInfo info);

    // ----- GDI -----

    [StructLayout(LayoutKind.Sequential)] private struct Bitmap { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public BitmapInfoHeader Header; public uint Color; }

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint bitmap, int size, out Bitmap result);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfo info, uint usage);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint value);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
}
