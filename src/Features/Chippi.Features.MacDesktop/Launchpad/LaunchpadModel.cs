// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>What Launchpad does on the PC. The tests pass a fake: nothing launches, runs as admin or uninstalls.</summary>
public interface ILaunchpadPc
{
    /// <summary>Opens the app by its Start menu id. Throws when Windows refuses.</summary>
    void Open(LaunchpadApp app);

    /// <summary>Starts it as administrator (Windows asks first). Never offered for a Store app.</summary>
    void RunAsAdmin(LaunchpadApp app);

    /// <summary>Shows its program in Finder (Explorer while Finder is off); false when it has no program file.</summary>
    bool CanReveal(LaunchpadApp app);

    void Reveal(LaunchpadApp app);

    /// <summary>Pins it to the dock, at its end.</summary>
    void KeepInDock(LaunchpadApp app);

    /// <summary>Opens Search with "uninstall <i>name</i>" typed: the Uninstaller's own question.</summary>
    void Uninstall(LaunchpadApp app);
}

/// <summary>
/// Launchpad's state: every app in its order, what the search keeps, the page, the selection and Arrange. The window
/// draws it; its tests drive it with a fake PC. <see cref="Changed"/> is raised on the caller's thread.
/// </summary>
public sealed class LaunchpadModel(ILaunchpadPc pc, Func<IReadOnlyList<string>?> saved, Func<IReadOnlyList<string>?, string?> save)
{
    private IReadOnlyList<LaunchpadApp> _apps = [];

    /// <summary>Every app, in the order the grid shows them.</summary>
    public IReadOnlyList<LaunchpadApp> Apps { get; private set; } = [];

    /// <summary>The apps the search keeps (every app with an empty search).</summary>
    public IReadOnlyList<LaunchpadApp> Shown { get; private set; } = [];

    public string Query { get; private set; } = "";

    public int Page { get; private set; }

    public int Pages => LaunchpadLayout.Pages(Shown.Count);

    public IReadOnlyList<LaunchpadApp> OnPage => LaunchpadLayout.Page(Shown, Page);

    /// <summary>The selection's index in <see cref="Shown"/>: the first while searching, none (-1) until arrows move it.</summary>
    public int Selected { get; private set; } = -1;

    public bool Arranging { get; private set; }

    /// <summary>The last failure ("Open failed", "Save failed"), until the next change.</summary>
    public string? Status { get; private set; }

    /// <summary>Raised when anything above changed. The bool is true when the page itself changed (the grid slides).</summary>
    public event Action<bool>? Changed;

    /// <summary>An app opened: the window closes.</summary>
    public event Action? Done;

    /// <summary>The Start menu's apps as last read, in the saved order.</summary>
    public void SetApps(IReadOnlyList<LaunchpadApp> apps)
    {
        _apps = apps;
        Apps = LaunchpadLayout.Order(apps, saved());
        Refilter(keepPage: true);
    }

    /// <summary>Each open starts on the first page, the search empty, out of Arrange.</summary>
    public void Reset()
    {
        Query = "";
        Arranging = false;
        Status = null;
        Selected = -1;
        Page = 0;
        Apps = LaunchpadLayout.Order(_apps, saved());
        Refilter(keepPage: true);
    }

    public void Type(string query)
    {
        if (query == Query)
            return;
        Query = query;
        Status = null;
        if (query.Trim().Length > 0)
            Arranging = false;
        Refilter(keepPage: false);
    }

    private void Refilter(bool keepPage)
    {
        Shown = LaunchpadLayout.Filter(Apps, Query);
        bool searching = Query.Trim().Length > 0;
        int page = keepPage ? Math.Clamp(Page, 0, Pages - 1) : 0;
        bool moved = page != Page;
        Page = page;
        Selected = searching && Shown.Count > 0 ? Page * LaunchpadLayout.PerPage : keepPage ? Math.Min(Selected, Shown.Count - 1) : -1;
        Changed?.Invoke(moved);
    }

    public bool GoTo(int page)
    {
        page = Math.Clamp(page, 0, Pages - 1);
        if (page == Page)
            return false;
        Page = page;
        if (Selected >= 0)
            Selected = Math.Min(page * LaunchpadLayout.PerPage, Shown.Count - 1);
        Changed?.Invoke(true);
        return true;
    }

    public bool Next() => GoTo(Page + 1);

    public bool Previous() => GoTo(Page - 1);

    /// <summary>Arrows: within the page, and over its edge onto the next or previous page.</summary>
    public void Move(int columns, int rows)
    {
        if (Shown.Count == 0)
            return;
        if (Selected < 0)
        {
            Selected = Page * LaunchpadLayout.PerPage;
            Changed?.Invoke(false);
            return;
        }
        int next = Math.Clamp(Selected + columns + rows * LaunchpadLayout.Columns, 0, Shown.Count - 1);
        int page = next / LaunchpadLayout.PerPage;
        Selected = next;
        if (page != Page)
        {
            Page = page;
            Changed?.Invoke(true);
        }
        else
            Changed?.Invoke(false);
    }

    /// <summary>Enter: the selection, or the first app the search keeps.</summary>
    public void OpenSelected()
    {
        int index = Selected >= 0 ? Selected : Query.Trim().Length > 0 ? 0 : -1;
        if (index >= 0 && index < Shown.Count)
            Open(Shown[index]);
    }

    public void Open(LaunchpadApp app) => Act(() => pc.Open(app), "Open failed", close: true);

    public void RunAsAdmin(LaunchpadApp app)
    {
        if (!app.IsStore)
            Act(() => pc.RunAsAdmin(app), "Run as admin failed", close: true);
    }

    public bool CanReveal(LaunchpadApp app) => pc.CanReveal(app);

    public void Reveal(LaunchpadApp app) => Act(() => pc.Reveal(app), "Show failed", close: true);

    public void KeepInDock(LaunchpadApp app) => Act(() => pc.KeepInDock(app), "Keep failed", close: false);

    public void Uninstall(LaunchpadApp app) => Act(() => pc.Uninstall(app), "Uninstall failed", close: true);

    private void Act(Action action, string failed, bool close)
    {
        if (Arranging)
            return;
        try
        {
            action();
            Status = null;
            if (close)
                Done?.Invoke();
        }
        catch (Exception ex)
        {
            Chippi.Core.Diagnostics.Log.Warn($"Launchpad: {failed}", ex);
            Status = failed;
            Changed?.Invoke(false);
        }
    }

    /// <summary>Arrange: a held press or Edit. Not while a search filters the grid.</summary>
    public void Arrange(bool on)
    {
        if (on && Query.Trim().Length > 0)
            return;
        if (Arranging == on)
            return;
        Arranging = on;
        Changed?.Invoke(false);
    }

    /// <summary>Drops the app at <paramref name="from"/> at <paramref name="to"/> (indexes into <see cref="Apps"/>) and saves the order.</summary>
    public bool Reorder(int from, int to)
    {
        if (!Arranging || Query.Trim().Length > 0 || from == to)
            return false;
        var keys = LaunchpadLayout.Move(Apps, from, to);
        if (save(keys) is { } failed)
        {
            Status = failed;
            Changed?.Invoke(false);
            return false;
        }
        Apps = LaunchpadLayout.Order(_apps, keys);
        Status = null;
        Refilter(keepPage: true);
        return true;
    }
}
