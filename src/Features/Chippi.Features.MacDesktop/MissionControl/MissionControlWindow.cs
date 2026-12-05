// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Diagnostics;
using Chippi.Features.AppSwitcher.Windows;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>
/// Mission Control on a screen: the whole display over Windows' acrylic (the dock's backdrop; a dense tint with transparency
/// effects off), each window drawn live by Windows where the view lays it out, a minimized one dimmed. It fades in over
/// 220 ms (Windows' pictures with it), at once with reduced motion. It takes the keyboard (one marked tap when Windows
/// holds it back, as after a hot corner), and closes on Esc, a press on empty space, the shortcut again, another app coming
/// forward or a switch. Shows a window, so it's checked only on a screen (an away session or the Sandbox).
/// </summary>
internal sealed class MissionControlWindow : Window
{
    public const double FadeMs = 220;

    private readonly MissionModel _model;
    private readonly uint _self = (uint)Environment.ProcessId;
    private readonly List<(WindowPreview Preview, Rect Room, bool Minimized)> _previews = [];
    private DockBackdrop? _glass;
    private nint _hwnd, _before;
    private double _scale = 1;
    private long _fadeFrom;
    private bool _fading;
    private string? _wallpaperPath;

    public MissionControlWindow(MissionModel model, Func<string, int, Task<ImageSource?>> icon)
    {
        _model = model;
        Title = "Mission Control";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        View = new MissionView(model, icon, blurred: false);
        Content = View;
        View.Dismissed += () => Dismiss(giveBack: true);
        View.Placed += Draw;
        model.Done += () => Dismiss(giveBack: false);
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle);
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, (nint)((ex | Native.WsExToolWindow) & ~Native.WsExAppWindow));
        };
        Deactivated += (_, _) =>
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint owner);
            if (owner != _self)
                Dismiss(giveBack: false);
        };
        Closed += (_, _) =>
        {
            Clear();
            _glass?.Dispose();
        };
    }

    public MissionView View { get; }

    public bool IsOpen { get; private set; }

    /// <summary>Opens on <paramref name="monitor"/>'s display (the pointer's when 0), or closes when it shows.</summary>
    public void Toggle(nint monitor, bool desktops)
    {
        if (IsOpen)
            Dismiss(giveBack: true);
        else
            Open(monitor, desktops);
    }

    public void Open(nint monitor, bool desktops)
    {
        var timer = Stopwatch.StartNew();
        if (monitor == 0)
        {
            var at = Native.Cursor();
            monitor = Native.MonitorFromPoint(new Native.Point { X = (int)at.X, Y = (int)at.Y }, Native.MonitorDefaultToNearest);
        }
        if (Native.Area(monitor) is not { } area)
            return;
        _before = Native.GetForegroundWindow();
        _scale = area.Scale;
        _model.Open(monitor, desktops);
        if (desktops)
            View.SetWallpaper(Wallpaper());
        _glass ??= DockBackdrop.Create(ThemeManager.IsLight);
        View.SetBlurred(_glass is not null);
        Left = area.Monitor.Left / area.Scale;
        Top = area.Monitor.Top / area.Scale;
        Width = area.Monitor.Width / area.Scale;
        Height = area.Monitor.Height / area.Scale;
        IsOpen = true;
        View.Opened();
        View.Opacity = Motion.IsReduced ? 1 : 0;
        // The glass is placed while hidden and shown with the window, never before it.
        new WindowInteropHelper(this).EnsureHandle();
        _glass?.Place(_hwnd, area.Monitor, 0, show: false);
        Show();
        _glass?.Reveal();
        // After a hot corner Windows holds the keyboard back: ForegroundRight's one marked tap earns it.
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        View.Field.Focus();
        Keyboard.Focus(View.Field);
        UpdateLayout();
        Draw();
        if (!Motion.IsReduced)
        {
            _fadeFrom = Stopwatch.GetTimestamp();
            if (!_fading)
                CompositionTarget.Rendering += Fade;
            _fading = true;
        }
        Log.Info($"Mission Control: opened with {_model.Windows.Count} windows in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>Each frame of the fade: the view and Windows' pictures together (DWM's pictures don't follow WPF's opacity).</summary>
    private void Fade(object? sender, EventArgs e)
    {
        double t = Math.Clamp(Stopwatch.GetElapsedTime(_fadeFrom).TotalMilliseconds / FadeMs, 0, 1);
        double eased = 1 - Math.Pow(1 - t, 3);
        View.Opacity = eased;
        foreach (var (preview, room, minimized) in _previews)
            Put(preview, room, minimized, eased);
        if (t >= 1 || !IsOpen)
        {
            CompositionTarget.Rendering -= Fade;
            _fading = false;
            View.Opacity = 1;
        }
    }

    /// <summary>Has Windows draw each shown window into its picture, fitted to its own shape.</summary>
    private void Draw()
    {
        Clear();
        if (!IsOpen || _hwnd == 0)
            return;
        var shown = _model.Shown;
        var pictures = View.Pictures;
        for (int i = 0; i < shown.Count && i < pictures.Count; i++)
        {
            if (WindowPreview.Create(_hwnd, shown[i].Handle) is not { } preview)
                continue;
            var room = pictures[i];
            _previews.Add((preview, room, shown[i].Minimized));
            Put(preview, room, shown[i].Minimized, View.Opacity);
        }
    }

    private void Put(WindowPreview preview, Rect room, bool minimized, double opacity)
    {
        var (sourceWidth, sourceHeight) = preview.SourceSize;
        double w = room.Width * _scale, h = room.Height * _scale;
        double fit = sourceWidth > 0 && sourceHeight > 0 ? Math.Min(w / sourceWidth, h / sourceHeight) : 1;
        double width = sourceWidth > 0 ? sourceWidth * fit : w, height = sourceHeight > 0 ? sourceHeight * fit : h;
        double left = room.X * _scale + (w - width) / 2, top = room.Y * _scale + (h - height) / 2;
        byte alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1) * (minimized ? 0.55 : 1));
        preview.Place((int)left, (int)top, (int)(left + width), (int)(top + height), alpha > 0, alpha);
    }

    private void Clear()
    {
        foreach (var (preview, _, _) in _previews)
            preview.Dispose();
        _previews.Clear();
    }

    public void Dismiss(bool giveBack)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        Clear();
        if (giveBack && _before != 0 && Native.GetForegroundWindow() == _hwnd)
            Native.SetForegroundWindow(_before);
        _glass?.Hide();
        Hide();
        // The hidden window keeps its last frame and Windows would show it again on the next open: cleared.
        Chippi.UI.Controls.RetainedFrame.Clear(_hwnd);
    }

    /// <summary>The desktop picture, small, for the strip's tiles; read again only when Windows' picture changed.</summary>
    private ImageSource? Wallpaper()
    {
        var buffer = new System.Text.StringBuilder(520);
        if (!SystemParametersInfo(0x0073 /* SPI_GETDESKWALLPAPER */, (uint)buffer.Capacity, buffer, 0))
            return null;
        string path = buffer.ToString();
        if (path == _wallpaperPath)
            return _wallpaper;
        _wallpaperPath = path;
        _wallpaper = null;
        try
        {
            if (path.Length > 0 && File.Exists(path))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.UriSource = new Uri(path);
                image.DecodePixelWidth = (int)Math.Round(MissionView.TileWidth * _scale);
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.EndInit();
                image.Freeze();
                _wallpaper = image;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or UriFormatException or COMException)
        {
            Log.Warn("Mission Control: the desktop picture didn't load", ex);
        }
        return _wallpaper;
    }

    private ImageSource? _wallpaper;

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode)][return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint size, System.Text.StringBuilder value, uint flags);
}
