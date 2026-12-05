// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Features.Calculator.Engine;
using Chippi.Features.Calculator.Views;
using Chippi.UI.Controls;

namespace Chippi.Features.Calculator;

/// <summary>
/// Calculator: the macOS shell's calculator (Shared/calculator-brief.md), on Search's own engine (Chippi.Core.Calculation). A bundled app
/// opened from Launchpad and Spotlight (its one command). One window; its History lasts until it closes.
/// </summary>
public sealed class CalculatorModule : IFeatureModule
{
    public const string Id = "calculator";

    /// <summary>Brings the window to the front, or opens it.</summary>
    public const string OpenCommand = "calculator/open";

    /// <summary>The window's AppUserModelID: the taskbar groups it apart from Chippi's own windows.</summary>
    public const string AppId = "Chippi.Calculator";

    private ModuleContext? _context;
    private CalculatorSettings _settings = new();
    private CalcWindow? _window;

    public FeatureDescriptor Descriptor { get; } = new(Id, "Calculator", "Basic, Scientific and Convert", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.Calculator),
        Presets = PresetMembership.PowerUser,
    };

    public bool IsRunning => _context is not null;

    internal CalcWindow? Window => _window;

    internal CalculatorSettings Settings => _settings;

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _context = context;
        _settings = context.Settings.Get<CalculatorSettings>().Validated();
        context.Ui.AddCommands(() =>
        [
            new ChippiCommand(OpenCommand, "Calculator", nameof(LucideIcons.Calculator), () => { Open(); return Task.CompletedTask; })
                { Words = "calculator math sum convert units scientific", Detail = "App" },
        ]);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        _window?.Close();
        _window = null;
        _context = null;
        return Task.CompletedTask;
    }

    /// <summary>The command: the window to the front, or a new one.</summary>
    public void Open()
    {
        if (_context is not { } context)
            return;
        if (_window is { } shown)
        {
            if (shown.WindowState == WindowState.Minimized)
                shown.WindowState = WindowState.Normal;
            shown.Activate();
            return;
        }
        var window = _window = new CalcWindow(new CalcKeys(), _settings, context.Clipboard, Save);
        window.SourceInitialized += (_, _) => WindowAppId.Set(new WindowInteropHelper(window).Handle, AppId);
        window.Closed += (_, _) =>
        {
            if (_window == window)
                _window = null;
        };
        window.Show();
        window.Activate();
    }

    private void Save(CalculatorSettings settings)
    {
        _settings = settings;
        try { _context?.Settings.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Calculator: saving settings failed", ex);
        }
    }
}
