// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Features.MacDesktop.ControlCenter;
using Chippi.Features.MacDesktop.NotificationCenter;
using static Chippi.Features.MacDesktop.Tests.NotificationCenterTests;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Notification Center's column laid out offscreen over a fake source and fixture widgets: nothing reads Windows' notifications and no
/// window shows. With CHIPPI_ISLAND_SHOTS each state is saved as nc-*.png over a wallpaper (light with CHIPPI_SHOTS_THEME=light).
/// </summary>
public sealed class NcViewTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.FromHours(-6));

    internal static NcSources Sources(bool media = true, bool light = false) => new()
    {
        Running = f => f is "system-monitor" or "agent-usage",
        System = () => new NcSystemReading(0.23, 0.61, 0.48),
        Agents = () => [new NcAgentRow("chippi · Notification Center", Waiting: true), new NcAgentRow("hopper · tests", Waiting: false)],
        NowPlaying = media ? () => new Border
        {
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(10), Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x7A, 0xA8), Color.FromRgb(0x2B, 0x1A, 0x4A), 60) },
                    new TextBlock { Text = "Night Drive", Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = light ? Brushes.Black : Brushes.White, FontSize = 13 },
                },
            },
        } : null,
        Icon = (_, _) => Task.FromResult<ImageSource?>(null),
        Now = () => Now,
        ClockZone = () => TimeZoneInfo.FindSystemTimeZoneById("GMT Standard Time"),
    };

    internal static FakeSource Fixture()
    {
        var source = new FakeSource();
        source.Notes.AddRange(
        [
            new(1, "teams", "Microsoft Teams", Now.AddMinutes(-1), "Ana Ruiz", "Can you look at the review notes before 4? I left two questions on the dock change."),
            new(2, "teams", "Microsoft Teams", Now.AddMinutes(-12), "Design sync", "Starting in 5 minutes"),
            new(3, "teams", "Microsoft Teams", Now.AddMinutes(-40), "Ana Ruiz", "Thanks!"),
            new(4, "outlook", "Outlook", Now.AddMinutes(-4), "Invoice 1182", "Your invoice is ready to download."),
            new(5, "discord", "Discord", Now.AddHours(-2), "#general", "lux: shots are in Shared"),
        ]);
        return source;
    }

    private static void Lay(FrameworkElement view, double height = double.PositiveInfinity)
    {
        view.Measure(new Size(NcView.Width360, height));
        view.Arrange(new Rect(new Size(NcView.Width360, Math.Min(height, view.DesiredSize.Height))));
        view.UpdateLayout();
    }

    private static async Task<(NcView View, NcModel Model, FakeSource Source)> Open(FakeSource? source = null, bool light = false, NcSources? sources = null, IReadOnlyList<string>? widgets = null)
    {
        source ??= Fixture();
        var model = new NcModel(source);
        await model.RefreshAsync();
        var view = new NcView(model, sources ?? Sources(light: light), new CcPalette(light, blurred: true), widgets);
        Lay(view);
        return (view, model, source);
    }

    private static IEnumerable<string> Names(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (AutomationProperties.GetName(child) is { Length: > 0 } name)
                yield return name;
            foreach (var inner in Names(child))
                yield return inner;
        }
    }

    private static T Find<T>(DependencyObject root, string name) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && AutomationProperties.GetName(child) == name)
                return found;
            if (TryFind<T>(child, name) is { } inner)
                return inner;
        }
        throw new InvalidOperationException($"No {name}");
    }

    private static T? TryFind<T>(DependencyObject root, string name) where T : DependencyObject
    {
        try { return Find<T>(root, name); }
        catch (InvalidOperationException) { return null; }
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    [Fact]
    public void The_widgets_keep_time_while_open_and_the_keyboard_stays_put() => ControlCenterViewTests.OnUi(async () =>
    {
        var now = Now;
        double cpu = 0.23;
        var sources = Sources();
        sources.Now = () => now;
        sources.System = () => new NcSystemReading(cpu, 0.61, 0.48);
        var (view, _, _) = await Open(new FakeSource(), sources: sources, widgets: [NcWidgets.Clock, NcWidgets.System]);
        string Texts() => string.Join("|", Descendants(view).OfType<TextBlock>().Select(t => t.Text));
        string before = Texts();
        Assert.Contains(new DateTimeOffset(2026, 12, 4, 21, 0, 0, TimeSpan.Zero).ToString("t", System.Globalization.CultureInfo.CurrentCulture), before);
        Assert.Contains("23%", before);

        FocusManager.SetIsFocusScope(view, true);
        var edit = Find<Button>(view, "Edit widgets");
        FocusManager.SetFocusedElement(view, edit);

        now = now.AddMinutes(1);
        cpu = 0.5;
        view.Tick();
        Lay(view);
        string after = Texts();
        Assert.Contains(new DateTimeOffset(2026, 12, 4, 21, 1, 0, TimeSpan.Zero).ToString("t", System.Globalization.CultureInfo.CurrentCulture), after);
        Assert.Contains("50%", after);
        Assert.Same(edit, FocusManager.GetFocusedElement(view));
        Assert.True(view.IsAncestorOf(edit));
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var inner in Descendants(child))
                yield return inner;
        }
    }

    [Fact]
    public void Groups_show_as_stacks_and_single_cards_over_the_widgets() => ControlCenterViewTests.OnUi(async () =>
    {
        var (view, _, _) = await Open();
        var names = Names(view).ToList();
        Assert.Contains("Clear all", names);
        Assert.Contains("Microsoft Teams, Ana Ruiz", names); // the stack's newest
        Assert.DoesNotContain("Microsoft Teams, Design sync", names); // folded
        Assert.Contains("Outlook, Invoice 1182", names);
        Assert.Contains("Discord, #general", names);
        Assert.Equal([NcWidgets.Calendar, NcWidgets.System, NcWidgets.NowPlaying, NcWidgets.Agents], view.Widgets);
        Assert.Contains("Edit widgets", names);
        Assert.Equal(360, view.ActualWidth);
    });

    [Fact]
    public void A_press_on_a_stack_expands_it_with_show_less_and_clear() => ControlCenterViewTests.OnUi(async () =>
    {
        var (view, model, source) = await Open();
        model.Toggle("teams");
        Lay(view);
        var names = Names(view).ToList();
        Assert.Contains("Microsoft Teams, Design sync", names);
        Assert.Contains("Show less", names);
        Click(Find<Button>(view, "Clear"));
        Assert.DoesNotContain(source.Notes, n => n.AppId == "teams");
        Lay(view);
        Assert.DoesNotContain("Microsoft Teams, Ana Ruiz", Names(view));
    });

    [Fact]
    public void The_x_clears_one_card_from_windows_and_a_card_press_opens_its_app() => ControlCenterViewTests.OnUi(async () =>
    {
        var (view, _, source) = await Open();
        var opened = new List<Note>();
        view.OpenApp += opened.Add;
        var outlook = Find<Border>(view, "Outlook, Invoice 1182");
        outlook.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left)
        { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
        Assert.Equal(4u, Assert.Single(opened).Id);

        var x = ((Grid)VisualTreeHelper.GetParent(outlook)).Children.OfType<Button>().Single();
        Assert.Equal("Clear notification", AutomationProperties.GetName(x));
        Click(x);
        Assert.DoesNotContain(source.Notes, n => n.Id == 4);
    });

    [Fact]
    public void Clear_all_asks_first() => ControlCenterViewTests.OnUi(async () =>
    {
        var (view, _, source) = await Open();
        int asked = 0;
        view.ClearAllRequested += _ => asked++;
        Click(Find<Button>(view, "Clear all"));
        Assert.Equal(1, asked);
        Assert.Equal(5, source.Notes.Count); // nothing cleared until the question's Clear
    });

    [Fact]
    public void Access_off_and_empty_read_as_the_mock_says() => ControlCenterViewTests.OnUi(async () =>
    {
        var (off, _, _) = await Open(new FakeSource { Access = NcAccess.Denied });
        Assert.Contains("Open settings", Names(off));
        Assert.Contains("Notifications off", Texts(off));
        var (empty, _, _) = await Open(new FakeSource());
        Assert.Contains("No notifications", Texts(empty));
        Assert.DoesNotContain("Clear all", Names(empty));
    });

    [Fact]
    public void Edit_widgets_removes_adds_and_reorders_and_saves_on_done() => ControlCenterViewTests.OnUi(async () =>
    {
        var (view, _, _) = await Open(sources: Sources(media: false));
        IReadOnlyList<string>? saved = null;
        view.WidgetsSaved += list => saved = list;
        Assert.Equal([NcWidgets.Calendar, NcWidgets.System, NcWidgets.Agents], view.Widgets); // no media: no Now Playing
        view.StartEdit();
        Lay(view);
        Assert.Contains("Remove System", Names(view));
        Assert.Contains("Clock", Names(view)); // the add row
        view.RemoveWidget(NcWidgets.System);
        view.AddWidget(NcWidgets.Clock);
        view.MoveWidget(NcWidgets.Clock, 0);
        Assert.True(view.EndEdit());
        Assert.Equal([NcWidgets.Clock, NcWidgets.Calendar, NcWidgets.NowPlaying, NcWidgets.Agents], saved); // Now Playing kept in its place for when there is media
        Assert.False(view.Editing);
    });

    private static string Texts(DependencyObject root)
    {
        var all = new System.Text.StringBuilder();
        void Walk(DependencyObject at)
        {
            if (at is TextBlock text)
                all.Append(text.Text).Append('|');
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
                Walk(VisualTreeHelper.GetChild(at, i));
        }
        Walk(root);
        return all.ToString();
    }

    [Fact]
    public void Shots() => ControlCenterViewTests.OnUi(async () =>
    {
        if (ControlCenterViewTests.ShotsFolder.Folder is not { } folder)
            return;
        Directory.CreateDirectory(folder);
        bool light = ControlCenterViewTests.ShotsFolder.Light;
        string theme = light ? "light" : "dark";
        var timings = new System.Text.StringBuilder();

        var (view, model, _) = await Open(light: light);
        Save(Path.Combine(folder, $"nc-notifications-{theme}.png"), view, light);
        model.Toggle("teams");
        Lay(view);
        Save(Path.Combine(folder, $"nc-expanded-{theme}.png"), view, light);

        var (off, _, _) = await Open(new FakeSource { Access = NcAccess.Denied }, light);
        Save(Path.Combine(folder, $"nc-off-{theme}.png"), off, light);
        var (empty, _, _) = await Open(new FakeSource(), light);
        Save(Path.Combine(folder, $"nc-empty-{theme}.png"), empty, light);

        var (edit, _, _) = await Open(light: light, widgets: [NcWidgets.Calendar, NcWidgets.System, NcWidgets.NowPlaying]);
        edit.StartEdit();
        Lay(edit);
        Save(Path.Combine(folder, $"nc-edit-{theme}.png"), edit, light);

        // 50 notifications from 8 apps: building and laying out the column, cold then warm.
        var many = new FakeSource();
        for (uint i = 1; i <= 50; i++)
            many.Notes.Add(new(i, $"app{i % 8}", $"App {i % 8}", Now.AddMinutes(-i * 3), $"Title {i}", "Two lines of text that wrap onto a second line in the card, as a real message would."));
        for (int round = 0; round < 3; round++)
        {
            var timer = Stopwatch.StartNew();
            var (big, bigModel, _) = await Open(many, light);
            double open = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            await bigModel.RefreshAsync();
            double poll = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            foreach (var group in bigModel.Groups)
                bigModel.Toggle(group.AppId);
            Lay(big);
            double expand = timer.Elapsed.TotalMilliseconds;
            timings.AppendLine($"round {round}: open with 50 (8 apps) {open:0.0} ms, unchanged poll {poll:0.00} ms, expand all and lay out {expand:0.0} ms, column {big.ActualHeight:0} DIPs");
        }
        File.WriteAllText(Path.Combine(folder, $"nc-timings-{theme}.txt"), timings.ToString());
    });

    /// <summary>The column over a wallpaper at 1x and 2x, a 1080-tall screen's room under the bar.</summary>
    private static void Save(string path, NcView view, bool light)
    {
        const double margin = 24;
        double width = NcView.Width360 + 2 * margin, height = view.ActualHeight + 2 * margin;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var wall = light
                ? new LinearGradientBrush([new GradientStop(Color.FromRgb(0xF3, 0xC9, 0xA8), 0), new GradientStop(Color.FromRgb(0xA8, 0xC8, 0xF0), 0.6), new GradientStop(Color.FromRgb(0xD9, 0xB8, 0xF5), 1)], 35)
                : new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35);
            dc.DrawRectangle(wall, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(view), null, new Rect(margin, margin, view.ActualWidth, view.ActualHeight));
        }
        foreach (var (scale, suffix) in new[] { (1.0, ""), (2.0, "-2x") })
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(suffix.Length == 0 ? path : path.Replace(".png", suffix + ".png"));
            encoder.Save(stream);
        }
    }
}
