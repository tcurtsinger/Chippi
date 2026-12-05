// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using Chippi.Core.Actions;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Shell;

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>Launchpad's actions on this PC, through the shell's one PC, the dock's pins, Finder's verb and Search.</summary>
internal sealed class WindowsLaunchpadPc(MacShell shell, Func<DockController?> dock) : ILaunchpadPc
{
    private const string AppsFolder = @"shell:AppsFolder\";

    public void Open(LaunchpadApp app)
    {
        if (app.Command is { } key)
        {
            var command = shell.Context.Commands().FirstOrDefault(c => c.Key == key) ?? throw new InvalidOperationException($"nothing runs {key}");
            _ = Run();
            return;

            async Task Run()
            {
                try { await command.Run(); }
                catch (Exception ex) { Chippi.Core.Diagnostics.Log.Warn($"Launchpad: {key} failed", ex); }
            }
        }
        if (shell.Pc is not { } pc)
            throw new InvalidOperationException("Unavailable");
        pc.LaunchRegisteredApp(app.Key);
    }

    /// <summary>The <c>runas</c> verb on its program, or on its Start menu entry when it has no program file.</summary>
    public void RunAsAdmin(LaunchpadApp app)
    {
        if (app.IsStore)
            throw new NotSupportedException("Store apps don't run as admin");
        var (file, arguments) = LaunchpadLayout.Elevation(app);
        if (file.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase) || File.Exists(file))
            Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, Verb = "runas" })?.Dispose();
        else
            throw new FileNotFoundException("Program not found", file);
    }

    public bool CanReveal(LaunchpadApp app) => app.Target.Length > 0 && Path.IsPathFullyQualified(app.Target) && File.Exists(app.Target);

    public void Reveal(LaunchpadApp app)
    {
        string folder = Path.GetDirectoryName(app.Target) ?? app.Target;
        if (shell.Context.IsFeatureRunning(DockFinder.Feature) && shell.Context.Activation.Route(["--" + DockFinder.Verb, folder]))
            return;
        if (shell.Pc is not { } pc)
            throw new InvalidOperationException("Unavailable");
        pc.LaunchExecutable(new ExecutableLaunch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{app.Target}\""));
    }

    public void KeepInDock(LaunchpadApp app) =>
        (dock() ?? throw new InvalidOperationException("Dock off")).Pin(AppsFolder + app.Key, null);

    public void Uninstall(LaunchpadApp app)
    {
        if (!shell.Context.SummonSearch("uninstall " + app.Name))
            throw new InvalidOperationException("Search unavailable");
    }
}
