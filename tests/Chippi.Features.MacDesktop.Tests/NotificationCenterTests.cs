// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using Chippi.Features.MacDesktop.NotificationCenter;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>Notification Center's engine (Shared/notification-center-brief.md) over a fake source: nothing reads or clears Windows' notifications.</summary>
public sealed class NotificationCenterTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.FromHours(-6));

    internal sealed class FakeSource : INotificationSource
    {
        public List<Note> Notes { get; } = [];
        public NcAccess Access { get; set; } = NcAccess.Allowed;
        public HashSet<uint> Refuse { get; } = [];
        public Exception? Fail { get; set; }
        public Func<Task>? Gate { get; set; }
        public int Reads { get; private set; }

        public Task<NcAccess> AccessAsync() => Task.FromResult(Access);

        public async Task<IReadOnlyList<Note>> ReadAsync(CancellationToken token)
        {
            Reads++;
            var snapshot = Notes.ToList();
            if (Gate is { } gate)
                await gate();
            if (Fail is { } fail)
                throw fail;
            return snapshot;
        }

        public bool Remove(uint id)
        {
            if (Refuse.Contains(id))
                return false;
            return Notes.RemoveAll(n => n.Id == id) > 0;
        }
    }

    internal static Note N(uint id, string app, int minutesAgo, string title = "Title", string body = "") =>
        new(id, app.ToLowerInvariant(), app, Now.AddMinutes(-minutesAgo), title, body);

    [Fact]
    public void Groups_are_by_app_newest_first_and_two_make_a_stack()
    {
        var groups = NcRules.Group([N(1, "Mail", 30), N(2, "Teams", 2), N(3, "Mail", 5), N(4, "Slack", 60)]);
        Assert.Equal(["Teams", "Mail", "Slack"], groups.Select(g => g.AppName));
        Assert.Equal([3u, 1u], groups[1].Notes.Select(n => n.Id));
        Assert.True(groups[1].IsStack);
        Assert.False(groups[0].IsStack);
    }

    [Fact]
    public void Times_read_now_then_minutes_then_the_time()
    {
        var us = CultureInfo.GetCultureInfo("en-US");
        Assert.Equal("now", NcRules.Time(Now.AddSeconds(-20), Now, us));
        Assert.Equal("4m", NcRules.Time(Now.AddMinutes(-4), Now, us));
        Assert.Equal("59m", NcRules.Time(Now.AddMinutes(-59.5), Now, us));
        var earlier = Now.AddHours(-2);
        Assert.Equal(earlier.ToLocalTime().ToString("t", us), NcRules.Time(earlier, Now, us));
    }

    [Fact]
    public void Polling_is_quick_while_open_slow_for_the_count_and_off_otherwise()
    {
        Assert.Equal(TimeSpan.FromSeconds(1.5), NcRules.Poll(open: true, unreadCount: false));
        Assert.Equal(TimeSpan.FromSeconds(5), NcRules.Poll(open: false, unreadCount: true));
        Assert.Null(NcRules.Poll(open: false, unreadCount: false));
    }

    [Fact]
    public void A_toast_s_first_text_is_its_title_and_the_rest_its_body()
    {
        Assert.Equal(("Ana", "Lunch?\nAt noon"), NcRules.Lines(["Ana", " Lunch? ", "", "At noon"]));
        Assert.Equal(("Done", ""), NcRules.Lines(["Done"]));
        Assert.Equal(("", ""), NcRules.Lines([]));
    }

    [Fact]
    public async Task A_notification_updated_under_its_id_shows_its_new_text_and_stays_read()
    {
        var source = new FakeSource();
        source.Notes.Add(N(1, "Mail", 3, "Draft", "First"));
        var model = new NcModel(source);
        await model.RefreshAsync();
        model.MarkSeen();
        int changed = 0;
        model.Changed += () => changed++;
        source.Notes[0] = N(1, "Mail", 3, "Sent", "Second");
        Assert.True(await model.RefreshAsync());
        Assert.Equal(1, changed);
        Assert.Equal(("Sent", "Second"), (model.Notes[0].Title, model.Notes[0].Body));
        Assert.Equal(0, model.Unread);
        Assert.False(await model.RefreshAsync());
    }

    [Fact]
    public async Task Reading_fills_the_groups_and_counts_what_is_unread_until_seen()
    {
        var source = new FakeSource();
        source.Notes.AddRange([N(1, "Mail", 3), N(2, "Mail", 1), N(3, "Teams", 2)]);
        var model = new NcModel(source);
        Assert.True(await model.RefreshAsync());
        Assert.Equal(NcAccess.Allowed, model.Access);
        Assert.Equal(2, model.Groups.Count);
        Assert.Equal(3, model.Unread);
        model.MarkSeen();
        Assert.Equal(0, model.Unread);
        source.Notes.Add(N(4, "Slack", 0));
        Assert.True(await model.RefreshAsync());
        Assert.Equal(1, model.Unread);
        Assert.False(await model.RefreshAsync()); // nothing changed
    }

    [Fact]
    public async Task Access_off_shows_nothing_and_reads_nothing()
    {
        var source = new FakeSource { Access = NcAccess.Denied };
        source.Notes.Add(N(1, "Mail", 1));
        var model = new NcModel(source);
        await model.RefreshAsync();
        Assert.Equal(NcAccess.Denied, model.Access);
        Assert.Empty(model.Groups);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task Clearing_removes_from_windows_and_a_refused_one_stays()
    {
        var source = new FakeSource();
        source.Notes.AddRange([N(1, "Mail", 3), N(2, "Mail", 1), N(3, "Teams", 2), N(4, "Slack", 9)]);
        var model = new NcModel(source);
        await model.RefreshAsync();

        Assert.True(model.Clear(model.Notes.Single(n => n.Id == 3)));
        Assert.DoesNotContain(source.Notes, n => n.Id == 3);
        Assert.DoesNotContain(model.Groups, g => g.AppName == "Teams");

        Assert.Equal(2, model.ClearGroup("mail"));
        Assert.Single(model.Groups);

        source.Refuse.Add(4);
        Assert.Equal(0, model.ClearAll());
        Assert.Single(model.Notes);
    }

    [Fact]
    public async Task A_stack_expands_and_folds_and_forgets_an_app_that_left()
    {
        var source = new FakeSource();
        source.Notes.AddRange([N(1, "Mail", 3), N(2, "Mail", 1)]);
        var model = new NcModel(source);
        await model.RefreshAsync();
        model.Toggle("mail");
        Assert.True(model.IsExpanded("mail"));
        model.Toggle("mail");
        Assert.False(model.IsExpanded("mail"));
        model.Toggle("mail");
        model.ClearGroup("mail");
        source.Notes.AddRange([N(5, "Mail", 0), N(6, "Mail", 0)]);
        await model.RefreshAsync();
        Assert.False(model.IsExpanded("mail"));
    }

    [Fact]
    public async Task A_failed_read_keeps_what_showed_and_only_the_newest_read_lands()
    {
        var source = new FakeSource();
        source.Notes.Add(N(1, "Mail", 1));
        var model = new NcModel(source);
        await model.RefreshAsync();
        source.Fail = new System.Runtime.InteropServices.COMException("refused");
        Assert.False(await model.RefreshAsync());
        Assert.Single(model.Notes);
        source.Fail = null;

        // An older read that finishes last never sets what a newer one read.
        var hold = new TaskCompletionSource();
        source.Gate = () => hold.Task;
        var older = model.RefreshAsync();
        source.Gate = null;
        source.Notes.Add(N(2, "Teams", 0));
        await model.RefreshAsync();
        Assert.Equal(2, model.Notes.Count);
        source.Notes.Clear();
        hold.SetResult();
        Assert.False(await older);
        Assert.Equal(2, model.Notes.Count);
    }
}

public sealed class NcWidgetTests
{
    private static bool All(string _) => true;

    [Fact]
    public void Widgets_without_their_feature_media_or_battery_are_not_offered()
    {
        Func<string, bool> running = f => f == "system-monitor";
        Assert.True(NcWidgets.Available(NcWidgets.System, running, media: false, battery: false));
        Assert.False(NcWidgets.Available(NcWidgets.Agents, running, false, false));
        Assert.False(NcWidgets.Available(NcWidgets.NowPlaying, running, false, false));
        Assert.True(NcWidgets.Available(NcWidgets.NowPlaying, running, true, false));
        Assert.False(NcWidgets.Available(NcWidgets.Battery, running, false, false));
        Assert.True(NcWidgets.Available(NcWidgets.Calendar, running, false, false));
        Assert.False(NcWidgets.Available("weather", running, true, true));

        var showing = NcWidgets.Showing(null, id => NcWidgets.Available(id, running, false, false));
        Assert.Equal([NcWidgets.Calendar, NcWidgets.System], showing);
        Assert.Equal([NcWidgets.Clock], NcWidgets.Addable(showing, id => NcWidgets.Available(id, running, false, false)).Select(w => w.Id));
    }

    [Fact]
    public void An_edit_keeps_a_hidden_widget_in_its_place_for_when_its_feature_returns()
    {
        IReadOnlyList<string> saved = [NcWidgets.Calendar, NcWidgets.Agents, NcWidgets.System];
        var before = NcWidgets.Showing(saved, id => id != NcWidgets.Agents);
        Assert.Equal([NcWidgets.Calendar, NcWidgets.System], before);
        var edited = NcWidgets.Move(before, NcWidgets.System, 0);
        Assert.Equal([NcWidgets.System, NcWidgets.Calendar, NcWidgets.Agents, NcWidgets.Clock], NcWidgets.Save(saved, before, [.. edited, NcWidgets.Clock]));
        Assert.Equal(before, NcWidgets.Move(before, "nope", 1));
        Assert.Equal([NcWidgets.Calendar, NcWidgets.System], NcWidgets.Showing([NcWidgets.Calendar, NcWidgets.Calendar, "weather", NcWidgets.System], All));
    }
}

public sealed class NcPlacementTests
{
    [Fact]
    public void TheColumnSitsUnderTheBarsRightEndAndTheSlideEasesIn()
    {
        var work = new System.Windows.Rect(0, 48, 3840, 2112 - 48);
        var column = NcPlacement.Column(work, 2);
        Assert.Equal(new System.Windows.Rect(3840 - 20 - 720, 64, 720, 2112 - 20 - 64), column);

        var narrow = NcPlacement.Column(new System.Windows.Rect(100, 0, 300, 400), 1);
        Assert.Equal(100, narrow.Left);
        Assert.True(NcPlacement.Column(new System.Windows.Rect(0, 0, 400, 10), 1).Height >= 1);

        Assert.Equal(380, NcPlacement.Slide(0));
        Assert.Equal(0, NcPlacement.Slide(1));
        Assert.Equal(0, NcPlacement.Slide(2));
        Assert.True(NcPlacement.Slide(0.5) < 380 / 2.0);
    }
}

public sealed class NcGlassTests
{
    [Fact]
    public void Halfway_through_the_slide_the_glass_covers_only_what_shows_of_each_card()
    {
        const double scale = 1.5;
        var column = NcPlacement.Column(new System.Windows.Rect(0, 36, 2880, 1584), scale);
        double offset = NcPlacement.Slide(0.5); // 47.5: every card crosses the panel's right edge
        var card = new System.Windows.Rect(10, 40, 340, 120); // in the view's own coordinates, as TransformToAncestor gives it
        var bounds = NcPlacement.GlassBounds(column, offset, scale);
        var piece = Assert.Single(NcPlacement.GlassPieces([card], new System.Windows.Size(360, 800), offset, scale));

        var glass = new System.Windows.Rect(bounds.Left + piece.Left, bounds.Top + piece.Top, piece.Width, piece.Height);
        // What the fixed content window shows of the slid card: from its slid left to the panel's right edge.
        double left = column.Left + (card.Left + offset) * scale;
        var visible = new System.Windows.Rect(left, column.Top + card.Top * scale, column.Right - left, card.Height * scale);
        Assert.Equal(visible.Left, glass.Left, 6);
        Assert.Equal(visible.Right, glass.Right, 6);
        Assert.Equal(visible.Top, glass.Top, 6);
        Assert.Equal(visible.Height, glass.Height, 6);
        Assert.True(glass.Right <= column.Right + 1e-6);

        // Early in the slide a card can be wholly past the edge: no glass at all.
        Assert.Empty(NcPlacement.GlassPieces([card], new System.Windows.Size(360, 800), NcPlacement.Slide(0), scale));
        // Settled, the glass is the whole card.
        Assert.Equal([new System.Windows.Rect(15, 60, 510, 180)], NcPlacement.GlassPieces([card], new System.Windows.Size(360, 800), 0, scale));
    }

    [Fact]
    public void Only_what_shows_in_the_viewport_gets_glass()
    {
        var pieces = NcPlacement.GlassPieces([new(0, 700, 360, 200), new(0, 900, 360, 50)], new System.Windows.Size(360, 800), 0, 1);
        Assert.Equal([new System.Windows.Rect(0, 700, 360, 100)], pieces);
    }
}
