// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Modules;
using Chippi.Features.MacDesktop.Assistant;
using static Chippi.Features.MacDesktop.Tests.AssistantTests;
using static Chippi.Features.MacDesktop.Tests.ControlCenterViewTests;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// The Assistant's notch page laid out at 366 with the island's own styles, over a fake Claude, speech and commands: nothing is shown, asked,
/// heard or spoken. With CHIPPI_ISLAND_SHOTS each state is saved as assistant-*.png (light with CHIPPI_SHOTS_THEME=light) and the page's
/// fill times go to assistant-timings-*.txt.
/// </summary>
public sealed class AssistantViewTests
{
    private const double Notch = 420, Content = 366;

    private sealed class Rig
    {
        public FakeClaude Claude { get; } = new();
        public FakeSpeechIn In { get; } = new();
        public List<string> Ran { get; } = [];
        public AssistantModel Model { get; }
        public AssistantView View { get; }
        public Border Host { get; }

        public Rig()
        {
            Model = new(new AssistantSources
            {
                Claude = Claude,
                Commands = () => [new("keep-awake/toggle", "Keep awake", "Coffee", Run("keep-awake/toggle"))],
                Search = text => text.Contains("headphones", StringComparison.OrdinalIgnoreCase)
                    ? [new("sound/output/headphones", "Switch output to Headphones", "Headphones", Run("sound/output/headphones")) { Kind = ChippiCommandKind.Value }]
                    : [],
                Readout = AssistantTests.Readout,
                SpeechIn = In,
                SpeechOut = new FakeSpeechOut(),
            });
            View = new AssistantView(Model);
            Host = Styled(new Border { Width = Content, Child = View });
        }

        private Func<Task> Run(string key) => () =>
        {
            Ran.Add(key);
            return Task.CompletedTask;
        };

        public void Lay()
        {
            Host.Measure(new Size(Content, double.PositiveInfinity));
            Host.Arrange(new Rect(new Size(Content, Host.DesiredSize.Height)));
            Host.UpdateLayout();
        }
    }

    // Chippi.UI's theme and the island's styles on the host itself, so no Application is made in this test process.
    private static Border Styled(Border host)
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
        string theme = ShotsFolder.Light ? "Light" : "Dark";
        foreach (string source in new[] { $"Chippi.UI;component/Themes/{theme}.xaml", "Chippi.UI;component/Themes/Palette.xaml", "Chippi.UI;component/Themes/SharedStyles.xaml", "Chippi.UI;component/Controls/Controls.xaml", "Chippi;component/Island/IslandStyles.xaml" })
            host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/" + source) });
        host.SetResourceReference(TextElement.ForegroundProperty, "IslandTextBrush");
        return host;
    }

    private static List<string> Names(DependencyObject root)
    {
        var names = new List<string>();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (AutomationProperties.GetName(child) is { Length: > 0 } name)
                names.Add(name);
            names.AddRange(Names(child));
        }
        return names;
    }

    private static Button Find(DependencyObject root, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is Button button && AutomationProperties.GetName(button) == name)
                return button;
            try { return Find(child, name); }
            catch (InvalidOperationException) { }
        }
        throw new InvalidOperationException($"No {name}");
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>Fails on anything that ends past the notch's 366 content edge.</summary>
    private static void Fits(Rig rig, string what)
    {
        rig.Lay();
        foreach (var shown in Shown(rig.View))
        {
            double right = shown.TranslatePoint(new Point(shown.ActualWidth, 0), rig.View).X;
            Assert.True(right <= Content + 0.5, $"{what}: {shown.GetType().Name} {(shown as TextBlock)?.Text} ends at {right:0.#}");
        }
    }

    private static IEnumerable<FrameworkElement> Shown(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not FrameworkElement child || child.Visibility != Visibility.Visible || child.ActualWidth <= 0)
                continue;
            if (child is TextBlock or Control)
                yield return child;
            foreach (var nested in Shown(child))
                yield return nested;
        }
    }

    [Fact]
    public void Each_state_shows_its_words_and_fits_the_notch() => OnUi(async () =>
    {
        var rig = new Rig();
        rig.Model.StartTyping();
        Fits(rig, "typing");
        Assert.Contains("Ask Chippi", Names(rig.View));
        Assert.Contains("Enter Ask", Names(rig.View));
        Assert.Equal("Ask Chippi", ((TextBlock)rig.View.Header.Children[1]).Text);

        await rig.Model.StartListeningAsync();
        rig.In.Heard!("switch my sound to the headph");
        Fits(rig, "listening");
        var names = Names(rig.View);
        Assert.Contains("switch my sound to the headph …", names);
        Assert.Contains("Release to send", names);
        Assert.Contains("Spoken reply", names);
        Assert.Contains("Esc Cancel", names);

        rig.In.Final = "Switch my sound to the headphones";
        rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"sound/output/headphones","done":"Output: Headphones"}"""));
        await rig.Model.ReleaseAsync();
        Fits(rig, "action");
        Assert.Contains("Switch output to Headphones?", Names(rig.View));
        Assert.Empty(rig.Ran);
        Click(Find(rig.View, "Switch"));
        await Task.Yield();
        Fits(rig, "done");
        Assert.Equal(["sound/output/headphones"], rig.Ran);
        Assert.Contains("Output: Headphones", Names(rig.View));

        rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"412 GB free of 1 TB on C:."}"""));
        await rig.Model.AskAsync("How much free space is on C?");
        Fits(rig, "answer");
        Assert.Contains("412 GB free of 1 TB on C:.", Names(rig.View));
        Assert.Contains("Ctrl C Copy", Names(rig.View));
    });

    [Fact]
    public void Cancel_on_the_card_runs_nothing() => OnUi(async () =>
    {
        var rig = new Rig();
        rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"Keeping it awake.","action":"keep-awake/toggle"}"""));
        await rig.Model.AskAsync("keep the pc awake for 2 hours");
        rig.Lay();
        Click(Find(rig.View, "Cancel"));
        Assert.Empty(rig.Ran);
        Assert.Equal(AssistantState.Answer, rig.Model.State);
    });

    [Fact]
    public void The_states_that_need_the_owner_offer_their_one_way_out() => OnUi(async () =>
    {
        var rig = new Rig();
        int terminal = 0, speech = 0;
        rig.View.OpenTerminal += () => terminal++;
        rig.View.OpenSpeechSettings += () => speech++;

        rig.Claude.Answers.Enqueue(new(AskState.SignedOut));
        await rig.Model.AskAsync("hi");
        rig.Lay();
        Assert.Contains("Claude sign-in needed", Names(rig.View));
        Click(Find(rig.View, "Open terminal"));
        Assert.Equal(1, terminal);

        rig.Claude.Answers.Enqueue(new(AskState.NotFound));
        await rig.Model.AskAsync("hi");
        rig.Lay();
        Assert.Contains("Claude CLI not found", Names(rig.View));

        rig.In.Start = SpeechStart.Off;
        await rig.Model.StartListeningAsync();
        rig.Lay();
        Assert.Contains("Speech recognition off", Names(rig.View));
        Click(Find(rig.View, "Open settings"));
        Assert.Equal(1, speech);
    });

    [Fact]
    public void Shots() => OnUi(async () =>
    {
        if (ShotsFolder.Folder is not { } folder)
            return;
        string theme = ShotsFolder.Light ? "light" : "dark";
        Directory.CreateDirectory(folder);
        var timings = new List<string>();

        async Task Shoot(string name, Func<Rig, Task> state)
        {
            var rig = new Rig();
            var clock = Stopwatch.StartNew();
            await state(rig);
            rig.Lay();
            timings.Add($"{name}: state and layout {clock.Elapsed.TotalMilliseconds:0.0} ms, {rig.View.ActualHeight:0} DIPs tall");
            Save(rig, Path.Combine(folder, $"assistant-{name}-{theme}.png"));
        }

        await Shoot("listen", async rig =>
        {
            await rig.Model.StartListeningAsync();
            rig.In.Heard!("Switch my sound to the headph");
        });
        await Shoot("think", async rig =>
        {
            rig.Claude.Gate = new();
            _ = rig.Model.AskAsync("Switch my sound to the headphones", spoken: true);
            await Task.Yield();
        });
        await Shoot("act", async rig =>
        {
            rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"sound/output/headphones","done":"Output: Headphones"}"""));
            await rig.Model.AskAsync("Switch my sound to the headphones");
        });
        await Shoot("done", async rig =>
        {
            rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"sound/output/headphones","done":"Output: Headphones"}"""));
            await rig.Model.AskAsync("Switch my sound to the headphones");
            await rig.Model.ConfirmAsync();
        });
        await Shoot("ans", async rig =>
        {
            rig.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"412 GB free of 1 TB on C:."}"""));
            await rig.Model.AskAsync("How much free space is on C?");
        });
        await Shoot("type", rig =>
        {
            rig.Model.StartTyping();
            rig.View.Field.Text = "keep the pc awake for 2 hours";
            return Task.CompletedTask;
        });
        await Shoot("signin", async rig =>
        {
            rig.Claude.Answers.Enqueue(new(AskState.SignedOut));
            await rig.Model.AskAsync("hi");
        });
        await Shoot("missing", async rig =>
        {
            rig.Claude.Answers.Enqueue(new(AskState.NotFound));
            await rig.Model.AskAsync("hi");
        });
        await Shoot("speech", async rig =>
        {
            rig.In.Start = SpeechStart.Off;
            await rig.Model.StartListeningAsync();
        });
        File.WriteAllLines(Path.Combine(folder, $"assistant-timings-{theme}.txt"), timings);
    });

    /// <summary>The open notch, 420 wide: the page's header row and its 366 body, on the island's fill, at 2x.</summary>
    private static void Save(Rig rig, string path)
    {
        rig.Host.Child = null;
        var header = rig.View.Header;
        var column = new StackPanel { Width = Content, Children = { header, rig.View } };
        rig.View.Margin = new Thickness(0, 6, 0, 0);
        var notch = Styled(new Border
        {
            Width = Notch,
            Padding = new Thickness((Notch - Content) / 2, 14, (Notch - Content) / 2, 18),
            CornerRadius = new CornerRadius(0, 0, 22, 22),
            Child = column,
        });
        notch.SetResourceReference(Border.BackgroundProperty, "IslandBrush");
        var backdrop = new Border { Padding = new Thickness(20, 0, 20, 20), Child = notch, Background = new SolidColorBrush(ShotsFolder.Light ? Color.FromRgb(0xE8, 0xEA, 0xF0) : Color.FromRgb(0x2A, 0x2D, 0x3A)) };
        backdrop.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        backdrop.Arrange(new Rect(backdrop.DesiredSize));
        backdrop.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(backdrop.ActualWidth * 2), (int)Math.Ceiling(backdrop.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(backdrop);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        png.Save(file);
        column.Children.Clear();
    }
}
