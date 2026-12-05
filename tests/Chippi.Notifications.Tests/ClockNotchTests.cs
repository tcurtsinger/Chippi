// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.App.Island;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Core.Notifications;
using Chippi.Features.Clock;
using Chippi.Features.Clock.Engine;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Island.Tests;
using Chippi.Core.Config;
using Chippi.UI.Pet;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Notifications.Tests;

/// <summary>
/// Clock in the notch, composed from the real parts without a window: the module's own published activity through the bar's
/// <see cref="BarIslandFaces"/> into a <see cref="BarIsland"/> (at rest), and its ringing page in the open notch's
/// <see cref="NotchChrome"/> at the notch's 366 (ringing). Nothing shows or sounds. With CHIPPI_ISLAND_SHOTS it saves
/// clock-notch-rest.png, clock-notch-ringing-alarm.png and clock-notch-ringing-timer.png.
/// </summary>
public sealed class ClockNotchTests
{
    private sealed class Time(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Utc = now;
        public override DateTimeOffset GetUtcNow() => Utc;
        public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById("America/Denver");
    }

    private sealed class Island : IIslandPublisher
    {
        public Dictionary<string, IslandActivity> Shown { get; } = [];
        public void Publish(IslandActivity activity) => Shown[activity.Key] = activity;
        public void Clear(string key) => Shown.Remove(key);
        public void ReportSuccess(string? message = null) { }
    }

    private sealed class Ui : IModuleUi
    {
        public List<IslandTileSpec> Tiles { get; } = [];
        public IIslandTile AddIslandTile(IslandTileSpec spec) { Tiles.Add(spec); return new IslandTileContribution(ClockModule.Id, spec); }
        public void SetSettingsPage(Func<string?, object> createView) { }
        public void AddCommands(Func<IReadOnlyList<ChippiCommand>> commands) { }
    }

    private sealed class Settings : IModuleSettings
    {
        private object? _stored;
        public T Get<T>() where T : class, new() => _stored as T ?? new();
        public void Save<T>(T value) where T : class => _stored = value;
    }

    private sealed class Notifier : INotifier
    {
        public IReadOnlyList<NoticeKind> Kinds => [];
        public void Declare(IReadOnlyList<NoticeKind> kinds) { }
        public NoticePlaces PlacesFor(string kindId) => NoticePlaces.Windows;
        public void SetPlaces(string kindId, NoticePlaces places) { }
        public void Show(Notice notice) { }
    }

    [Fact]
    public void At_rest_the_notch_shows_the_timer_ending_first_and_a_ring_opens_in_the_notch_frame() => WpfTestThread.Run(() =>
    {
        var time = new Time(new DateTimeOffset(2026, 12, 2, 14, 14, 0, TimeSpan.FromHours(-7)));
        var island = new Island();
        var ui = new Ui();
        var module = new ClockModule(time, () => SilentClockSound.Instance) { OpenPageForTests = _ => true };
        WpfTestThread.Wait(module.StartAsync(new ModuleContext(ClockModule.Id, new Settings(), NullLogger.Instance, island, ui) { Notifier = new Notifier() }, default));

        // The mock's two timers: Pasta 16:40 and Tea 4:00, 3:12 in. Tea ends first.
        module.Engine!.StartTimer(TimeSpan.FromSeconds(1000), "Pasta");
        module.Engine.StartTimer(TimeSpan.FromSeconds(240), "Tea");
        time.Utc += TimeSpan.FromSeconds(192);
        module.Check();
        var activity = island.Shown[ClockModule.ActivityKey];
        Assert.Equal(("00:48", "Tea"), (activity.Title, activity.Source));
        var (face, _, _) = BarIslandFaces.For([activity], [], null, PetMood.Idle);
        Assert.Equal("00:48", face.Text);
        var bar = new BarIsland();
        bar.Show(face, [], PetColor.Synth);

        // The ring: the module's own page, in the notch's band and rail, at the notch's 366.
        var tile = Assert.Single(ui.Tiles, t => t.Key == ClockModule.RingingTile);
        Assert.False(tile.OnHome);
        time.Utc += TimeSpan.FromSeconds(48);
        module.Check();
        var page = (FrameworkElement)tile.CreateSection();
        Assert.Same(module.Ringing, page);
        Assert.Equal("Tea", module.Ringing!.LabelText);
        Assert.Equal(Visibility.Collapsed, module.Ringing.SnoozeButton.Visibility);

        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            Save(Backdrop(bar, 260, 56), Path.Combine(folder, "clock-notch-rest.png"));
            Save(Open(page, tile), Path.Combine(folder, "clock-notch-ringing-timer.png"));
            module.Ringing.StopButton.Press();
            module.Engine.SaveAlarm(new Alarm(Guid.NewGuid(), 14, 20) { Label = "Wake up", Days = AlarmDays.Every });
            time.Utc = new DateTimeOffset(2026, 12, 2, 14, 20, 0, TimeSpan.FromHours(-7));
            module.Check();
            Assert.Equal(Visibility.Visible, module.Ringing.SnoozeButton.Visibility);
            Save(Open(page, tile), Path.Combine(folder, "clock-notch-ringing-alarm.png"));
            module.Ringing.StopButton.Press();
        }
        WpfTestThread.Wait(module.StopAsync(default));
    });

    // The open notch as IslandPanelWindow lays it out at the notch: the black shape 420 wide with its rounded bottom, the band and rail
    // (NotchChrome) over it, and the page right of the rail under the band at NotchContent, laid out at 366.
    private static FrameworkElement Open(FrameworkElement page, IslandTileSpec tile)
    {
        if (page.Parent is Panel old)
            old.Children.Remove(page);
        var chrome = new NotchChrome();
        var rail = new IslandTileGroup(tile.Key, [new IslandTileContribution(ClockModule.Id, tile)]);
        chrome.SetPages(IslandPanelWindow.RailPages([rail]));
        page.Width = IslandGeometry.NotchContentWidth;
        page.Measure(new Size(page.Width, double.PositiveInfinity));
        double content = Math.Max(page.DesiredSize.Height, chrome.RailHeight);
        var rect = IslandGeometry.NotchContent(content);
        double height = IslandGeometry.NotchBand + IslandGeometry.NotchBody.Top + content + IslandGeometry.NotchBody.Bottom;
        var canvas = new Canvas { Width = IslandGeometry.NotchWidth, Height = height };
        canvas.Children.Add(chrome);
        Canvas.SetLeft(page, rect.X);
        Canvas.SetTop(page, rect.Y);
        canvas.Children.Add(page);
        chrome.Light(tile.Key, tile.Name);
        var shape = new Border { Width = IslandGeometry.NotchWidth, Height = height, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 20, 20), Child = canvas };
        shape.Clip = new RectangleGeometry(new Rect(0, -20, IslandGeometry.NotchWidth, height + 20), 20, 20);
        return Backdrop(shape, IslandGeometry.NotchWidth + 80, height + 30);
    }

    private static FrameworkElement Backdrop(FrameworkElement notch, double width, double height)
    {
        notch.HorizontalAlignment = HorizontalAlignment.Center;
        notch.VerticalAlignment = VerticalAlignment.Top;
        var stage = new Grid { Width = width, Height = height, Background = new LinearGradientBrush(Color.FromRgb(0x2B, 0x2D, 0x5C), Color.FromRgb(0x5A, 0x2A, 0x4A), 0) };
        stage.Children.Add(notch);
        return stage;
    }

    private static void Save(FrameworkElement stage, string path)
    {
        stage.Measure(new Size(stage.Width, stage.Height));
        stage.Arrange(new Rect(0, 0, stage.Width, stage.Height));
        stage.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(stage.Width * 2), (int)(stage.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(stage);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
        if (stage is Grid grid)
            grid.Children.Clear();
    }
}
