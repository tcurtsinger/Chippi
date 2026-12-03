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
            new("microphone", "Microphone", Chippi.UI.Controls.LucideIcons.Mic, true, () => Task.CompletedTask, Neutral: true)]);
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
        // Given the rail's taller height, the row sits in its middle.
        host.Height = 239;
        host.Measure(new Size(IslandGeometry.NotchContentWidth, 239));
        host.Arrange(new Rect(0, 0, IslandGeometry.NotchContentWidth, 239));
        host.UpdateLayout();
        var words = Descendants(page).OfType<TextBlock>().Single(t => t.Text == "Nothing playing");
        double middle = words.TranslatePoint(new Point(0, words.ActualHeight / 2), host).Y;
        Assert.Equal(239 / 2.0, middle, 0);
        host.Height = double.NaN;
        host.Measure(new Size(IslandGeometry.NotchContentWidth, double.PositiveInfinity));
        host.Arrange(new Rect(host.DesiredSize));
        host.UpdateLayout();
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
    public void ARefreshDuringADragOrWithASwitchFocusedKeepsTheControlsInPlace() => WpfTestThread.Run(() =>
    {
        var controls = new NotchControls(null);
        int begins = 0, ends = 0;
        var sets = new List<double>();
        double reading = 0.5;
        var display = new IslandTileVolume(() => reading, sets.Add) { Begin = () => begins++, End = () => ends++ };
        controls.SetLevels(new IslandTileVolume(() => 0.4, _ => { }), display);
        NotchSwitch Awake(bool on) => new("keep-awake", "Keep awake", Chippi.UI.Controls.LucideIcons.Coffee, on, () => Task.CompletedTask);
        controls.SetSwitches([Awake(false)]);
        Host(controls);
        var card = controls.DisplayLevel.Card;
        var button = Descendants(controls).OfType<Button>().Single();

        // A drag: one Begin, a Set for each step, and a status refresh in the middle leaves the slider alone.
        NotchControls.StartDrag(controls.DisplayLevel);
        controls.DisplayLevel.Slider.Value = 60;
        reading = 0.9;
        controls.SetLevels(new IslandTileVolume(() => 0.4, _ => { }), display);
        controls.SetSwitches([Awake(true)]);
        Assert.Same(card, controls.DisplayLevel.Card);
        Assert.NotNull(card.Parent);
        Assert.Equal(60, controls.DisplayLevel.Value);
        controls.DisplayLevel.Slider.Value = 70;
        NotchControls.EndDrag(controls.DisplayLevel);
        Assert.Equal((1, 1), (begins, ends));
        Assert.Equal([0.6, 0.7], sets);

        // The switch is the same button, so its focus and a press carry on; it shows the new state.
        Assert.Same(button, Descendants(controls).OfType<Button>().Single());
        Assert.Equal("On", AutomationProperties.GetItemStatus(button));

        // After the drag a refresh reads the level again; a key's step is a gesture of its own.
        controls.SetLevels(new IslandTileVolume(() => 0.4, _ => { }), display);
        Assert.Equal(90, controls.DisplayLevel.Value);
        controls.DisplayLevel.Slider.Value = 95;
        Assert.Equal((2, 2), (begins, ends));
    });

    [Fact]
    public void APressAndDragOnAPillFollowThePointerBothWaysAsOneGesture() => WpfTestThread.Run(() =>
    {
        var controls = new NotchControls(null);
        int begins = 0, ends = 0;
        var sets = new List<double>();
        controls.SetLevels(null, new IslandTileVolume(() => 0.5, sets.Add) { Begin = () => begins++, End = () => ends++ });
        Host(controls);
        var slider = controls.DisplayLevel.Slider;
        Assert.False(slider.IsMoveToPointEnabled); // its class handler would take the press first
        double x = 0;
        bool captured = false;
        var (capture, isCaptured, release, at) = (NotchControls.Pointer.Capture, NotchControls.Pointer.Captured, NotchControls.Pointer.Release, NotchControls.Pointer.X);
        NotchControls.Pointer.Capture = _ => captured = true;
        NotchControls.Pointer.Captured = _ => captured;
        NotchControls.Pointer.Release = s => { captured = false; s.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = System.Windows.Input.Mouse.LostMouseCaptureEvent }); };
        NotchControls.Pointer.X = (_, _) => x;
        try
        {
            void Raise(RoutedEvent routed) => slider.RaiseEvent(routed == UIElement.PreviewMouseMoveEvent
                ? new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = routed }
                : new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Left) { RoutedEvent = routed });
            double width = slider.ActualWidth;
            x = width * 0.6;
            Raise(UIElement.PreviewMouseLeftButtonDownEvent);
            Assert.Equal((1, 0), (begins, ends));
            x = width * 0.8;
            Raise(UIElement.PreviewMouseMoveEvent);
            x = width * 0.3;
            Raise(UIElement.PreviewMouseMoveEvent);
            Assert.Equal(30, slider.Value);
            Raise(UIElement.PreviewMouseLeftButtonUpEvent);
            Assert.Equal((1, 1), (begins, ends));
            Assert.Equal([0.6, 0.8, 0.3], sets);
        }
        finally { (NotchControls.Pointer.Capture, NotchControls.Pointer.Captured, NotchControls.Pointer.Release, NotchControls.Pointer.X) = (capture, isCaptured, release, at); }
    });

    [Fact]
    public void KeepAwakeIsLitWhileOnAndAMutedMicrophoneIsCritical() => WpfTestThread.Run(() =>
    {
        var controls = new NotchControls(null);
        controls.SetSwitches([
            new("keep-awake", "Keep awake", Chippi.UI.Controls.LucideIcons.Coffee, true, () => Task.CompletedTask),
            new("microphone", "Microphone", Chippi.UI.Controls.LucideIcons.Mic, true, () => Task.CompletedTask, Neutral: true)]);
        Host(controls);
        var lit = controls.DiscOf("Keep awake");
        var live = controls.DiscOf("Microphone");
        Assert.NotSame(lit, live);
        controls.SetSwitches([
            new("keep-awake", "Keep awake", Chippi.UI.Controls.LucideIcons.Coffee, false, () => Task.CompletedTask),
            new("microphone", "Microphone", Chippi.UI.Controls.LucideIcons.MicOff, false, () => Task.CompletedTask, Alert: true, Neutral: true)]);
        Assert.Equal(Color.FromRgb(0xC4, 0x2B, 0x1C), ((SolidColorBrush)controls.DiscOf("Microphone")!).Color);
        Assert.Same(live, controls.DiscOf("Keep awake")); // off: plain
    });

    [Fact]
    public void TheLevelsArePillsTheKeyboardAndUiAutomationMove() => WpfTestThread.Run(() =>
    {
        var controls = new NotchControls(null);
        double sound = 0.3;
        controls.SetLevels(new IslandTileVolume(() => sound, v => sound = v), null);
        Host(controls);
        var slider = controls.SoundLevel.Slider;
        Assert.DoesNotContain(Descendants(slider).OfType<System.Windows.Controls.Primitives.Thumb>(), t => t.ActualWidth > 0); // no thumb
        Assert.Equal(18, Descendants(slider).OfType<Border>().First(b => b.CornerRadius.TopLeft == 9).ActualHeight, 1);
        var peer = new System.Windows.Automation.Peers.SliderAutomationPeer(slider);
        var range = (System.Windows.Automation.Provider.IRangeValueProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.RangeValue);
        Assert.Equal(30, range.Value);
        range.SetValue(45);
        Assert.Equal(0.45, sound, 3);
        System.Windows.Controls.Slider.IncreaseSmall.Execute(null, slider);
        Assert.Equal(0.5, sound, 3);
    });

    [Fact]
    public void APagesOwnTitleGoesWhileItRepeatsTheBandAndItsControlsStay() => WpfTestThread.Run(() =>
    {
        // Clipboard's header: its commands on the right and its name.
        var pause = new Button { Content = "Pause" };
        DockPanel.SetDock(pause, Dock.Right);
        var title = new TextBlock { Text = "Clipboard", FontWeight = FontWeights.SemiBold };
        var header = new DockPanel { Children = { pause, title } };
        var row = new DockPanel { Children = { header } };
        var watch = NotchHeader.Watch(header, row, ["Clipboard"]);
        Assert.NotNull(watch);
        Assert.Equal(Visibility.Collapsed, title.Visibility);
        Assert.Equal(Visibility.Visible, pause.Visibility);
        Assert.Equal(Visibility.Visible, row.Visibility);
        watch!.Dispose(); // back on the puck the page names itself again
        Assert.Equal(Visibility.Visible, title.Visibility);

        // System's: a title that changes on a detail page, and a picker that shows only for several GPUs.
        var picker = new Button { Visibility = Visibility.Collapsed };
        var system = new TextBlock { Text = "System", FontWeight = FontWeights.SemiBold };
        header = new DockPanel { Children = { picker, system } };
        row = new DockPanel { Children = { header } };
        watch = NotchHeader.Watch(header, row, ["System"]);
        Assert.Equal(Visibility.Collapsed, row.Visibility); // nothing left on it
        system.Text = "CPU";
        Assert.Equal(Visibility.Visible, system.Visibility);
        Assert.Equal(Visibility.Visible, row.Visibility);
        system.Text = "GPU";
        picker.Visibility = Visibility.Visible;
        system.Text = "System";
        Assert.Equal(Visibility.Collapsed, system.Visibility);
        Assert.Equal(Visibility.Visible, row.Visibility); // the picker keeps it
        watch!.Dispose();
        Assert.Equal((Visibility.Visible, Visibility.Visible), (system.Visibility, row.Visibility));

        // A header that is its own control, such as the Command bar's field, is left alone.
        Assert.Null(NotchHeader.Watch(new TextBox(), new DockPanel(), ["Search"]));
    });

    [Fact]
    public void ThePageFitterSaysWhenAnOpenPageChangesItsOwnHeight() => WpfTestThread.Run(() =>
    {
        var page = new Border { Height = 230 };
        var fitter = new PageFitter { Watching = true, Child = page };
        int changes = 0;
        fitter.NaturalChanged += () => changes++;
        void Lay(double height)
        {
            fitter.Measure(new Size(366, height));
            fitter.Arrange(new Rect(0, 0, 366, height));
            System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        }
        Lay(230);
        Assert.Equal((230, 0), (fitter.Natural, changes)); // opening isn't a change
        page.Height = 302; // CPU: its title row and a taller body
        Lay(230);
        Assert.Equal((302, 1), (fitter.Natural, changes));
        Lay(302); // the notch fitted it: nothing more
        Assert.Equal(1, changes);
        fitter.Reset(); // another page opens
        page.Height = 120;
        Lay(302);
        Assert.Equal(1, changes);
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
        var copy = new Border { Width = content.Width, Height = height, Child = page, Resources = host.Resources }; // the engine gives the page the content area's height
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
