// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Chippi.Core.Clipboard;
using Chippi.Core.Diagnostics;
using Chippi.Features.Calculator.Engine;
using Chippi.UI.Themes;
using Microsoft.Win32;

namespace Chippi.Features.Calculator.Views;

/// <summary>
/// The Calculator window: Windows' acrylic behind it (a dense tint with transparency off), Chippi's caption buttons with Maximize off, a
/// fixed size that follows the view, round corners and the app's theme. Its Edit and View menus are a classic Win32 menu, never drawn in
/// the window: the macOS shell's bar reads them (AppMenus) as it does any app's. Remembers its place and view.
/// </summary>
internal sealed class CalcWindow : Window
{
    private const int WM_COMMAND = 0x111;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2, DWMSBT_TRANSIENTWINDOW = 3;

    /// <summary>The menu's command ids.</summary>
    internal const int Basic = CalcMenu.Basic, Scientific = CalcMenu.Scientific, Convert = CalcMenu.Convert, History = CalcMenu.History, Copy = CalcMenu.Copy, Paste = CalcMenu.Paste;

    private readonly CalcKeys _pad;
    private readonly IClipboardHub? _clipboard;
    private readonly Action<CalculatorSettings> _save;
    private CalcView _view = null!;
    private CalculatorSettings _settings;
    private nint _handle, _menu;
    private bool _glass, _light;

    public CalcWindow(CalcKeys pad, CalculatorSettings settings, IClipboardHub? clipboard, Action<CalculatorSettings> save)
    {
        _pad = pad;
        _settings = settings;
        _clipboard = clipboard;
        _save = save;
        Title = "Calculator";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanMinimize;
        SizeToContent = SizeToContent.WidthAndHeight;
        _glass = GlassOn;
        if (settings.Left is { } left && settings.Top is { } top && OnScreen(left, top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Build();
        SourceInitialized += (_, _) =>
        {
            _handle = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(_handle);
            source?.AddHook(OnHook);
            if (_glass && source?.CompositionTarget is { } target)
                target.BackgroundColor = Colors.Transparent;
            if (!Frame() && _glass)
            {
                _glass = false; // Windows refused the acrylic: the dense tint instead
                Build();
            }
            AddMenu();
        };
        Activated += (_, _) => _view.Focus();
        ThemeManager.ThemeChanged += OnTheme;
    }

    internal CalcView View => _view;

    /// <summary>Whether Windows' transparency effects are on (Settings › Personalization › Colors).</summary>
    private static bool GlassOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
    }

    private void Build()
    {
        _light = ThemeManager.IsLight;
        var palette = CalcPalette.For(_light, _glass);
        Background = _glass ? Brushes.Transparent : palette.Window;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = CalcView.CaptionHeight,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = _glass ? new Thickness(-1) : new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        if (_view is { } old)
        {
            old.Detach();
            _settings = old.Settings;
        }
        _view = new CalcView(_pad, palette, _settings)
        {
            Background = palette.Window,
            Minimize = () => WindowState = WindowState.Minimized,
            Close = Close,
            Copy = () => _ = CopyAsync(),
            Paste = () => _ = PasteAsync(),
        };
        _view.SettingsChanged += OnSettings;
        Content = _view;
    }

    private void OnSettings(CalculatorSettings settings)
    {
        _settings = settings;
        Check();
        _save(settings);
    }

    /// <summary>Ctrl+C: the answer as plain digits, through the shell's clipboard hub.</summary>
    internal async Task CopyAsync()
    {
        if (_clipboard is null || _pad.CopyText is not { } text)
            return;
        try { await _clipboard.WriteAsync(ClipContent.FromText(text)); }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Calculator: copying failed", ex); }
    }

    /// <summary>Ctrl+V: a number or a sum from the clipboard as the current number.</summary>
    internal async Task PasteAsync()
    {
        if (_clipboard is null)
            return;
        try
        {
            var read = await _clipboard.ReadAsync();
            if (read.Status == ClipStatus.Ok && read.Content?.Text is { } text)
                _pad.Paste(text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Warn("Calculator: pasting failed", ex); }
    }

    // Edit and View, as a classic menu the bar reads; the window has no menu bar of its own to draw it in (WindowChrome).
    private void AddMenu()
    {
        _menu = CalcMenu.Create(_settings);
        if (!SetMenu(_handle, _menu))
        {
            Log.Warn("Calculator: the menu wasn't set");
            CalcMenu.Destroy(_menu);
            _menu = 0;
        }
    }

    private void Check()
    {
        if (_menu != 0)
            CalcMenu.Check(_menu, _settings);
    }

    /// <summary>A menu command, from the bar (WM_COMMAND) or the tests.</summary>
    internal void Command(int id)
    {
        switch (id)
        {
            case Basic: _view.Change(_settings with { View = CalcMode.Basic }); break;
            case Scientific: _view.Change(_settings with { View = CalcMode.Scientific }); break;
            case Convert: _view.Change(_settings with { View = CalcMode.Convert }); break;
            case History: _view.Change(_settings with { History = !_settings.History }); break;
            case Copy: _ = CopyAsync(); break;
            case Paste: _ = PasteAsync(); break;
        }
    }

    private nint OnHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == WM_COMMAND && lParam == 0)
        {
            int id = (int)(wParam & 0xFFFF);
            if (id is Basic or Scientific or Convert or History or Copy or Paste)
            {
                Command(id);
                handled = true;
            }
        }
        return 0;
    }

    private void OnTheme(object? sender, EventArgs e)
    {
        if (ThemeManager.IsLight == _light)
            return;
        Build();
        Frame();
    }

    private bool Frame()
    {
        if (_handle == 0)
            return false;
        int corner = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(_handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int dark = _light ? 0 : 1;
        _ = DwmSetWindowAttribute(_handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        if (!_glass)
            return false;
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _ = DwmExtendFrameIntoClientArea(_handle, ref margins);
        int backdrop = DWMSBT_TRANSIENTWINDOW;
        return DwmSetWindowAttribute(_handle, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == 0;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || WindowState != WindowState.Normal)
            return;
        _save(_settings with { Left = Left, Top = Top });
    }

    protected override void OnClosed(EventArgs e)
    {
        _view.Detach();
        ThemeManager.ThemeChanged -= OnTheme; // Windows frees the menu with the window
        base.OnClosed(e);
    }

    private static bool OnScreen(double left, double top)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        return screen.IntersectsWith(new Rect(left + 40, top, 200, 32));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenu(nint window, nint menu);
}
