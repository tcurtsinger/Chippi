// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.Finder.Shell;

/// <summary>
/// Quick Look's preview: Windows' own preview handler for a file (<c>IPreviewHandler</c>, the one Explorer's preview pane
/// uses), in a child window. <see cref="Show"/> says whether the file has one; one that hasn't gets the card instead.
/// </summary>
public sealed class PreviewHost : HwndHost
{
    private const string PreviewHandlerId = "{8895b1c6-b41f-4c1c-a562-0d564250836f}";
    private const uint CLSCTX_INPROC_SERVER = 0x1, CLSCTX_LOCAL_SERVER = 0x4, STGM_READ = 0;

    private nint _window;
    private object? _handler;
    private string? _pending;

    /// <summary>Whether a file of this kind has a preview handler, without loading it.</summary>
    public static bool HasHandler(string path) => Handler(Path.GetExtension(path)) is not null;

    /// <summary>Shows <paramref name="path"/> with its preview handler; false when it has none or it failed.</summary>
    public bool Show(string path)
    {
        Unload();
        if (Handler(Path.GetExtension(path)) is not { } id)
            return false;
        if (_window == 0)
        {
            _pending = path; // shown once the window exists
            return true;
        }
        return Load(path, id);
    }

    private bool Load(string path, Guid id)
    {
        try
        {
            _handler = CoCreate(id);
            if (_handler is null)
                return false;
            if (_handler is IInitializeWithFile withFile)
                Check(withFile.Initialize(path, STGM_READ));
            else if (_handler is IInitializeWithItem withItem && ShellNative.Item(path) is { } item)
                Check(withItem.Initialize(item, STGM_READ));
            else if (_handler is IInitializeWithStream withStream)
            {
                Check(SHCreateStreamOnFileEx(path, STGM_READ, 0, false, 0, out nint stream));
                try { Check(withStream.Initialize(stream, STGM_READ)); }
                finally { Marshal.Release(stream); }
            }
            else
            {
                Unload();
                return false;
            }
            var handler = (IPreviewHandler)_handler;
            var rect = Bounds();
            Check(handler.SetWindow(_window, ref rect));
            Check(handler.DoPreview());
            return true;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException or UnauthorizedAccessException)
        {
            Log.Warn("Finder: a preview handler failed", ex);
            Unload();
            return false;
        }
    }

    private static object? CoCreate(Guid id)
    {
        // Most handlers run out of process (prevhost.exe), as Explorer runs them.
        int hr = CoCreateInstance(id, 0, CLSCTX_LOCAL_SERVER | CLSCTX_INPROC_SERVER, typeof(IPreviewHandler).GUID, out object handler);
        return hr == 0 ? handler : null;
    }

    public void Unload()
    {
        _pending = null;
        if (_handler is null)
            return;
        try { (_handler as IPreviewHandler)?.Unload(); }
        catch (COMException) { }
        try { Marshal.FinalReleaseComObject(_handler); }
        catch (ArgumentException) { }
        _handler = null;
    }

    private static Guid? Handler(string extension)
    {
        if (string.IsNullOrEmpty(extension))
            return null;
        uint length = 64;
        var text = new StringBuilder((int)length);
        if (AssocQueryString(0x4 /* ASSOCF_INIT_DEFAULTTOSTAR */, 16 /* ASSOCSTR_SHELLEXTENSION */, extension, PreviewHandlerId, text, ref length) != 0)
            return null;
        return Guid.TryParse(text.ToString(), out var id) ? id : null;
    }

    private Rect32 Bounds()
    {
        var source = PresentationSource.FromVisual(this);
        double scale = source?.CompositionTarget?.TransformToDevice.M11 ?? 1;
        return new Rect32 { Right = (int)Math.Ceiling(ActualWidth * scale), Bottom = (int)Math.Ceiling(ActualHeight * scale) };
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        _window = CreateWindowEx(0, "STATIC", "", 0x40000000 | 0x10000000 | 0x02000000 /* WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN */,
            0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (_pending is { } path)
        {
            _pending = null;
            Dispatcher.BeginInvoke(() =>
            {
                if (Handler(Path.GetExtension(path)) is { } id)
                    Load(path, id);
            });
        }
        return new HandleRef(this, _window);
    }

    protected override void DestroyWindowCore(HandleRef window)
    {
        Unload();
        DestroyWindow(window.Handle);
        _window = 0;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_handler is IPreviewHandler handler)
        {
            var rect = Bounds();
            try { handler.SetRect(ref rect); }
            catch (COMException) { }
        }
    }

    private static void Check(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32 { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("8895b1c6-b41f-4c1c-a562-0d564250836f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPreviewHandler
    {
        [PreserveSig] int SetWindow(nint window, ref Rect32 rect);
        [PreserveSig] int SetRect(ref Rect32 rect);
        [PreserveSig] int DoPreview();
        [PreserveSig] int Unload();
        [PreserveSig] int SetFocus();
        [PreserveSig] int QueryFocus(out nint window);
        [PreserveSig] int TranslateAccelerator(nint message);
    }

    [ComImport, Guid("b7d14566-0509-4cce-a71f-0a554233bd9b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithFile
    {
        [PreserveSig] int Initialize([MarshalAs(UnmanagedType.LPWStr)] string path, uint mode);
    }

    [ComImport, Guid("7f73be3f-fb79-493c-a6c7-7ee14e245841"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithItem
    {
        [PreserveSig] int Initialize(ShellNative.IShellItem item, uint mode);
    }

    [ComImport, Guid("b824b49d-22ac-4161-ac8a-9916e8fa3f7f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IInitializeWithStream
    {
        [PreserveSig] int Initialize(nint stream, uint mode);
    }

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object result);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, int what, string association, string? extra, StringBuilder result, ref uint length);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateStreamOnFileEx(string path, uint mode, uint attributes, [MarshalAs(UnmanagedType.Bool)] bool create, nint template, out nint stream);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint exStyle, string className, string name, uint style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint window);
}
