// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.Finder;

/// <summary>
/// A Finder window's tabs: one <see cref="FinderModel"/> each, one of them showing. A new tab opens where the showing one
/// is and goes right after it; closing the last tab closes the window.
/// </summary>
public sealed class FinderTabs : IDisposable
{
    private readonly Func<FinderModel> _make;
    private readonly List<FinderModel> _tabs = [];

    public FinderTabs(Func<FinderModel> make)
    {
        _make = make;
        _tabs.Add(Hook(make()));
    }

    public IReadOnlyList<FinderModel> All => _tabs;

    public int Index { get; private set; }

    public FinderModel Active => _tabs[Index];

    /// <summary>The tabs were added, closed, moved between or renamed.</summary>
    public event Action? Changed;

    /// <summary>A new tab right after the showing one, at its folder (or <paramref name="folder"/>), showing.</summary>
    public FinderModel New(string? folder = null)
    {
        var model = Hook(_make());
        _tabs.Insert(Index + 1, model);
        Index++;
        Changed?.Invoke();
        if ((folder ?? _tabs[Index - 1].Location) is { } start)
            _ = model.OpenAsync(start);
        return model;
    }

    /// <summary>Closes a tab (the showing one by default); false when it was the last, and the window should close.</summary>
    public bool Close(int? index = null)
    {
        int at = index ?? Index;
        if (at < 0 || at >= _tabs.Count)
            return true;
        if (_tabs.Count == 1)
            return false;
        var model = _tabs[at];
        _tabs.RemoveAt(at);
        model.Changed -= OnModelChanged;
        model.Dispose();
        if (at < Index || Index >= _tabs.Count)
            Index--;
        Changed?.Invoke();
        return true;
    }

    public void Select(int index)
    {
        if (index < 0 || index >= _tabs.Count || index == Index)
            return;
        Index = index;
        Changed?.Invoke();
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next or the previous tab, round.</summary>
    public void Step(int by) => Select(((Index + by) % _tabs.Count + _tabs.Count) % _tabs.Count);

    private FinderModel Hook(FinderModel model)
    {
        model.Changed += OnModelChanged;
        return model;
    }

    // A tab's name is its folder's.
    private string?[] _titles = [];

    private void OnModelChanged()
    {
        var titles = _tabs.Select(t => t.Title).ToArray();
        if (titles.SequenceEqual(_titles))
            return;
        _titles = titles;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        foreach (var model in _tabs)
        {
            model.Changed -= OnModelChanged;
            model.Dispose();
        }
    }
}
