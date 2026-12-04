// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Admin;

namespace Chippi.Features.MacDesktop.ForceQuit;

/// <summary>
/// One app as Force Quit lists it: the process that owns its windows, its start time (FILETIME ticks) and full image path, whether a window of it
/// has stopped responding, and whether it runs as admin (Chippi can't open it to end it, so it ends through the admin helper's EndApp).
/// </summary>
internal sealed record QuitApp(int Pid, string Name, string Path, long StartTime, bool NotResponding, bool Admin);

/// <summary>What ending one of Travis's own apps came to.</summary>
internal enum QuitOutcome { Done, Gone, Changed, Failed }

/// <summary>What Force Quit reads and does on the PC. The tests pass a fake: nothing real is listed or ended.</summary>
internal interface IForceQuitPc
{
    /// <summary>The apps with a window on any desktop, the one in front first, Chippi and the shell left out.</summary>
    IReadOnlyList<QuitApp> Apps();

    /// <summary>TerminateProcess on the app's process, after reading its start time again on the same handle.</summary>
    QuitOutcome End(QuitApp app);
}

/// <summary>
/// Force Quit's state (Shared/mission-control-brief.md): the apps, the selection, the question and the last failure. Travis's own apps end through
/// <see cref="IForceQuitPc.End"/>; an app running as admin through the admin helper's EndApp, by PID, start time and path, which the helper checks
/// again. <see cref="Changed"/> is raised on the caller's thread.
/// </summary>
internal sealed class ForceQuitModel(IForceQuitPc pc, Func<IAdminHelper?> admin)
{
    public IReadOnlyList<QuitApp> Apps { get; private set; } = [];

    public int Selected { get; private set; } = -1;

    public QuitApp? Current => Selected >= 0 && Selected < Apps.Count ? Apps[Selected] : null;

    /// <summary>The app the question asks about ("Force quit Teams?"), or null when none shows.</summary>
    public QuitApp? Asking { get; private set; }

    /// <summary>An end in flight (the admin helper's prompt may be up).</summary>
    public bool Busy { get; private set; }

    /// <summary>The last failure ("Force quit failed", "Needs admin", "Kept"), until the next change.</summary>
    public string? Status { get; private set; }

    public event Action? Changed;

    /// <summary>Reads the apps afresh with the first (the one in front) selected.</summary>
    public void Open()
    {
        Asking = null;
        Status = null;
        Busy = false;
        Read(keep: null);
    }

    /// <summary>Reads the apps again, keeping the selection on the same process when it's still there.</summary>
    public void Refresh()
    {
        if (Busy || Asking is not null)
            return;
        Read(Current);
    }

    private void Read(QuitApp? keep)
    {
        Apps = pc.Apps();
        int at = keep is null ? -1 : IndexOf(keep);
        Selected = at >= 0 ? at : Apps.Count > 0 ? 0 : -1;
        Changed?.Invoke();
    }

    private int IndexOf(QuitApp app)
    {
        for (int i = 0; i < Apps.Count; i++)
            if (Apps[i].Pid == app.Pid && Apps[i].StartTime == app.StartTime)
                return i;
        return -1;
    }

    public void Select(int index)
    {
        if (Asking is not null || Busy || index < 0 || index >= Apps.Count || index == Selected)
            return;
        Selected = index;
        Status = null;
        Changed?.Invoke();
    }

    /// <summary>The arrows: one row up or down, held at the ends.</summary>
    public void Move(int by)
    {
        if (Apps.Count > 0)
            Select(Math.Clamp((Selected < 0 ? 0 : Selected) + by, 0, Apps.Count - 1));
    }

    /// <summary>Force quit (the button or Enter): asks about the selected app.</summary>
    public void Ask()
    {
        if (Busy || Asking is not null || Current is not { } app)
            return;
        Asking = app;
        Status = null;
        Changed?.Invoke();
    }

    /// <summary>Cancel (or Esc) on the question.</summary>
    public void Cancel()
    {
        if (Asking is null || Busy)
            return;
        Asking = null;
        Changed?.Invoke();
    }

    /// <summary>Force quit on the question: ends the app, then reads the list again. Returns once it's done.</summary>
    public async Task ConfirmAsync()
    {
        if (Asking is not { } app || Busy)
            return;
        Busy = true;
        Changed?.Invoke();
        string? status;
        try
        {
            status = app.Admin ? await EndAsAdmin(app) : Words(pc.End(app));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Chippi.Core.Diagnostics.Log.Warn("Force Quit: ending an app failed", ex);
            status = "Force quit failed";
        }
        Busy = false;
        Asking = null;
        Read(status is null ? null : app);
        Status = status;
        Changed?.Invoke();
    }

    private async Task<string?> EndAsAdmin(QuitApp app)
    {
        if (admin() is not { } helper || app.Path.Length == 0)
            return "Needs admin";
        var result = await helper.EndAppAsync(new AdminApp(app.Pid, app.StartTime, app.Path));
        return result.State switch
        {
            AdminPortState.Freed or AdminPortState.AlreadyClosed or AdminPortState.Changed => null,
            AdminPortState.Kept => "Kept",
            AdminPortState.NeedsAdmin => "Needs admin",
            AdminPortState.Cancelled => null,
            _ => "Force quit failed",
        };
    }

    /// <summary>Gone or changed: the app is already not what was asked about, so there's nothing to say; the list shows what runs now.</summary>
    private static string? Words(QuitOutcome outcome) => outcome == QuitOutcome.Failed ? "Force quit failed" : null;
}
