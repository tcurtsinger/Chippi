// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.App.Island;
using Chippi.App.Island.Media;
using Chippi.Core.Modules;

namespace Chippi.Island.Tests;

/// <summary>
/// The open notch's own pages at 366 (Designs/macos-island/a-notch.html): Controls and the compact Now Playing, built on the
/// island's styles and the dark ink, never shown. With CHIPPI_ISLAND_SHOTS they're saved inside the band and rail as
/// notch-controls-*.png and notch-now-playing-*.png.
/// </summary>
public sealed class NotchPagesTests
{
    private static MediaTrack Track(bool playing = true) =>
        new("spotify", "Spotify", "Weekend Mix", "Various Artists", playing, true, true, true, true, true,
            TimeSpan.FromSeconds(72), TimeSpan.FromSeconds(232), DateTimeOffset.Now, null);

    private static Border Host(FrameworkElement page)
    {
        var host = new Border { Width = IslandGeometry.NotchContentWidth, Background = Brushes.Black, Child = page };
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Chippi;component/Island/IslandStyles.xaml") });
        host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Chippi.UI;component/Themes/Dark.xaml") });
        TextElement(host);
        host.Measure(new Size(IslandGeometry.NotchContentWidth, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
        return host;
    }

    private static void TextElement(Border host) => host.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "IslandTextBrush");

    [Fact]
    public void ControlsShowsWhatsPlayingTheLevelsAndTheSwitches() => WpfTestThread.Run(() =>
    {
        var media = new Media { Sessions = [Track()] };
        var controls = new NotchControls(media);
        double sound = 0.4;
        controls.SetLevels(new IslandTileVolume(() => sound, v => sound = v), new IslandTileVolume(() => 0.7, _ => { }));
        controls.SetSwitches([
            new("keep-awake", "Keep awake", Chippi.UI.Controls.LucideIcons.Coffee, true, () => Task.CompletedTask),
            new("microphone", "Microphone", Chippi.UI.Controls.LucideIcons.Mic, true, () => Task.CompletedTask)]);
        var host = Host(controls);
        Assert.Equal(["Media", "Sound", "Display", "Keep awake", "Microphone"], controls.Showing);
        // The home hugs its rows: well under a full page, and the notch is then as tall as its rail.
        Assert.InRange(host.ActualHeight, 140, 220);

        // A slider sets the level; reading it back doesn't set it again.
        var slider = Descendants(controls).OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "Sound");
        Assert.Equal(40, slider.Value);
        slider.Value = 55;
        Assert.Equal(0.55, sound, 3);
        Save(host, "notch-controls-playing");
    });

    [Fact]
    public void WithoutItsFeaturesControlsDropsTheirRowsAndNothingPlayingIsOneCompactRow() => WpfTestThread.Run(() =>
    {
        var controls = new NotchControls(new Media());
        controls.SetLevels(null, new IslandTileVolume(() => null, _ => { }));
        controls.SetSwitches([]);
        var host = Host(controls);
        Assert.Equal(["Nothing playing", "Display"], controls.Showing);
        // An unreadable level shows, disabled.
        Assert.False(Descendants(controls).OfType<Slider>().Single(s => AutomationProperties.GetName(s) == "Display").IsEnabled);
        Assert.InRange(host.ActualHeight, 60, 120);
        Save(host, "notch-controls-sparse");
    });

    [Fact]
    public void NowPlayingInTheNotchIsCompactWithNoHeaderOfItsOwn() => WpfTestThread.Run(() =>
    {
        var media = new Media();
        var page = new NotchNowPlaying(media, NotchNowPlaying.Kind.Page);
        var host = Host(page);
        Assert.True(page.ShowsNothing);
        Assert.Equal(120, host.ActualHeight, 1);
        Assert.DoesNotContain(Descendants(page).OfType<Button>(), b => AutomationProperties.GetName(b) == "Back");
        Save(host, "notch-now-playing-nothing");

        media.Sessions = [Track()];
        page = new NotchNowPlaying(media, NotchNowPlaying.Kind.Page);
        host = Host(page);
        Assert.False(page.ShowsNothing);
        Assert.InRange(host.ActualHeight, 100, 140); // the mock's ~120: cover, words, transport and the timeline
        Assert.Contains(Descendants(page).OfType<TextBlock>(), t => t.Text == "Weekend Mix");
        Assert.Contains(Descendants(page).OfType<TextBlock>(), t => t.Text == "1:12");
        Assert.Equal(["Previous", "Pause", "Next"], Descendants(page).OfType<Button>().Select(b => AutomationProperties.GetName(b)));
        Assert.DoesNotContain(Descendants(page).OfType<TextBlock>(), t => t.Text == "Now Playing");
        Save(host, "notch-now-playing-playing");
    });

    [Fact]
    public void TheTransportCallsTheSessions() => WpfTestThread.Run(() =>
    {
        var media = new Media { Sessions = [Track()] };
        var row = new NotchNowPlaying(media, NotchNowPlaying.Kind.Row);
        Host(row);
        foreach (var button in Descendants(row).OfType<Button>())
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal(["previous", "play-pause", "next"], media.Calls);
    });

    private static void Save(Border host, string name)
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } folder)
            return;
        double height = Math.Max(host.ActualHeight, 7 * 29 + 7);
        var chrome = new NotchChrome();
        chrome.SetPages([
            new(null, Chippi.UI.Controls.LucideIcons.LayoutGrid, "Controls"),
            new(IslandPanelWindow.NowPlayingKey, Chippi.UI.Controls.LucideIcons.Music, "Now Playing"),
            new("clipboard", Chippi.UI.Controls.LucideIcons.ClipboardList, "Clipboard"),
            new("agent-usage", Chippi.UI.Controls.LucideIcons.Gauge, "Agents"),
            new("system-monitor", Chippi.UI.Controls.LucideIcons.Activity, "System"),
            new("scratchpad", Chippi.UI.Controls.LucideIcons.NotebookPen, "Scratchpad")]);
        chrome.Light(name.StartsWith("notch-now-playing", StringComparison.Ordinal) ? IslandPanelWindow.NowPlayingKey : null);
        var open = IslandGeometry.NotchPanelRect(new Rect(0, 0, 1920, 1080), 1, height);
        var content = IslandGeometry.NotchContent(height);
        var canvas = new Canvas { Width = open.Width, Height = open.Height };
        var shape = new Border { Width = open.Width, Height = open.Height, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 20, 20) };
        canvas.Children.Add(shape);
        canvas.Children.Add(chrome);
        // The page moves into the open notch, right of the rail and under the band, keeping the host's styles and ink.
        var page = (UIElement)host.Child;
        host.Child = null;
        var copy = new Border { Width = content.Width, Child = page, Resources = host.Resources };
        TextElement(copy);
        Canvas.SetLeft(copy, content.X);
        Canvas.SetTop(copy, content.Y);
        canvas.Children.Add(copy);
        canvas.Measure(new Size(open.Width, open.Height));
        canvas.Arrange(new Rect(0, 0, open.Width, open.Height));
        canvas.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)(open.Width * 2), (int)(open.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(canvas);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(folder);
        using var file = File.Create(Path.Combine(folder, $"{name}.png"));
        png.Save(file);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child))
                yield return deeper;
        }
    }

    private sealed class Media : IMediaSessions
    {
        public IReadOnlyList<MediaTrack> Sessions { get; set; } = [];
        public MediaTrack? Current => Sessions.FirstOrDefault();
        public List<string> Calls { get; } = [];
        public event EventHandler? Changed { add { } remove { } }
        public void Select(string? id) { }
        public Task PreviousAsync() { Calls.Add("previous"); return Task.CompletedTask; }
        public Task PlayPauseAsync() { Calls.Add("play-pause"); return Task.CompletedTask; }
        public Task NextAsync() { Calls.Add("next"); return Task.CompletedTask; }
        public void Dispose() { }
    }
}
