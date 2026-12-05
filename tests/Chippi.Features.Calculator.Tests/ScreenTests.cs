// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Core.Calculation;
using Chippi.Core.Clipboard;
using Chippi.Features.Calculator.Engine;
using Chippi.Features.Calculator.Views;
using Chippi.Island.Tests;

namespace Chippi.Features.Calculator.Tests;

/// <summary>
/// The Calculator window's content, built and laid out offscreen: nothing shows, and the clipboard is a fake. With CHIPPI_ISLAND_SHOTS it
/// saves each of the mock's states (CHIPPI_SHOTS_THEME=light for light); with CHIPPI_CALCULATOR_TIMINGS it writes the content's opening
/// and a keystroke's time.
/// </summary>
public sealed class ScreenTests
{
    private static readonly NumberFormatInfo Us = CultureInfo.GetCultureInfo("en-US").NumberFormat;

    private static bool Light => WpfTestThread.ShotsTheme == "Light";

    private static CalcView Build(CalculatorSettings? settings = null, string keys = "")
    {
        var pad = new CalcKeys(() => 0.25) { Format = Us };
        var view = new CalcView(pad, CalcPalette.For(Light, glass: true), settings ?? new CalculatorSettings());
        view.Background = CalcPalette.For(Light, glass: true).Window;
        Type(view, keys);
        Settle(view);
        return view;
    }

    private static void Type(CalcView view, string keys)
    {
        foreach (char c in keys)
            if (c == '\n')
                view.Key(Key.Enter, ModifierKeys.None);
            else
                Assert.True(view.Type(c.ToString()), c.ToString());
    }

    private static void Settle(FrameworkElement element)
    {
        for (int i = 0; i < 3; i++)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private static IEnumerable<T> Walk<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in Walk<T>(child)) yield return nested;
        }
    }

    [Fact]
    public void Basic_is_the_macs_size_and_types_from_the_keyboard() => WpfTestThread.Run(() =>
    {
        var view = Build(keys: "12*");
        Assert.Equal(CalcView.BasicWidth, view.DesiredSize.Width, 0);
        Assert.Equal(CalcView.CaptionHeight + 22 + 76 + 10 + 5 * (CalcView.KeyHeight + 1), view.DesiredSize.Height, 0);
        Assert.True(view.KeyOf(CalcKey.Multiply).Lit);
        Assert.Equal("12 ×", view.LineText);
        Assert.Equal("AC", view.KeyOf(CalcKey.Clear).Label);
        Type(view, "7");
        Assert.True(view.KeyOf(CalcKey.Multiply).Lit); // until the next operator or =
        Assert.True(view.KeyOf(CalcKey.D7).Down); // the keyboard's key flashes its key
        Assert.Equal("C", view.KeyOf(CalcKey.Clear).Label);
        Type(view, "\n");
        Assert.False(view.KeyOf(CalcKey.Multiply).Lit);
        Assert.Equal("84", view.Answer);
        Assert.Equal(CalcDisplay.LargestType, view.AnswerSize);
        Assert.False(view.MaximizeButton.IsEnabled);
    });

    [Fact]
    public void Keys_press_like_their_labels() => WpfTestThread.Run(() =>
    {
        var view = Build();
        foreach (var key in new[] { CalcKey.D9, CalcKey.Subtract, CalcKey.D4, CalcKey.Equals })
            view.KeyOf(key).Press();
        Assert.Equal("5", view.Answer);
        view.Key(Key.Escape, ModifierKeys.None);
        Assert.Equal("0", view.Answer);
        Type(view, "123");
        view.Key(Key.Back, ModifierKeys.None);
        Assert.Equal("12", view.Answer);
        view.Key(Key.Delete, ModifierKeys.None);
        Assert.Equal("0", view.Answer);
        Assert.False(view.Type("a"));
    });

    [Fact]
    public void A_long_answer_shrinks_then_switches_to_e_notation() => WpfTestThread.Run(() =>
    {
        var view = Build(keys: "123456");
        view.KeyOf(CalcKey.Negate).Press();
        Type(view, "*1000-789\n");
        Assert.Equal("−123,456,789", view.Answer);
        Assert.InRange(view.AnswerSize, CalcDisplay.SmallestType, CalcDisplay.LargestType - 1);
        Assert.Equal("−123,456 × 1,000 − 789", view.LineText);
        view = Build(new CalculatorSettings { View = CalcMode.Scientific }, "9999999999999999*9999\n");
        Assert.Contains("e", view.Answer);
    });

    [Fact]
    public void Error_shows_and_the_next_key_clears_it() => WpfTestThread.Run(() =>
    {
        var view = Build(keys: "5/0\n");
        Assert.Equal("Error", view.Answer);
        Assert.Equal(44, view.AnswerSize);
        Type(view, "3");
        Assert.Equal("3", view.Answer);
    });

    [Fact]
    public void Scientific_adds_its_keys_to_the_left_and_2nd_turns_them() => WpfTestThread.Run(() =>
    {
        var view = Build(new CalculatorSettings { View = CalcMode.Scientific }, "2");
        Assert.Equal(CalcView.ScientificWidth, view.DesiredSize.Width, 0);
        view.KeyOf(CalcKey.Sqrt).Press();
        Assert.Equal("1.414213562373095", view.Answer);
        Assert.Equal("√2", view.LineText);
        view.KeyOf(CalcKey.Second).Press();
        Assert.True(view.KeyOf(CalcKey.Second).Lit);
        Assert.Equal("sin⁻¹", view.KeyOf(CalcKey.Sin).Label);
        Assert.Equal("log₂", view.KeyOf(CalcKey.Log10).Label);
        Assert.Equal("Rad", view.KeyOf(CalcKey.Angle).Label);
        view.KeyOf(CalcKey.Angle).Press();
        Assert.Equal("Deg", view.KeyOf(CalcKey.Angle).Label);
        Assert.Equal(AngleUnit.Radians, view.Settings.Angles);
        view.KeyOf(CalcKey.MemoryAdd).Press();
        Assert.Equal(CalcPalette.Operator, Walk<TextBlock>(view.KeyOf(CalcKey.MemoryRecall)).First().Foreground);
    });

    [Fact]
    public void The_view_menus_keys_switch_views_and_History() => WpfTestThread.Run(() =>
    {
        var view = Build();
        var saved = new List<CalculatorSettings>();
        view.SettingsChanged += saved.Add;
        view.Key(Key.D2, ModifierKeys.Control);
        Settle(view);
        Assert.Equal(CalcView.ScientificWidth, view.DesiredSize.Width, 0);
        Assert.Equal(16, view.Pad.Digits);
        view.Key(Key.T, ModifierKeys.Control);
        Settle(view);
        Assert.Equal(CalcView.ScientificWidth + CalcView.HistoryWidth, view.DesiredSize.Width, 1);
        view.Key(Key.D3, ModifierKeys.Control);
        Settle(view);
        Assert.Equal(CalcView.BasicWidth + CalcView.HistoryWidth, view.DesiredSize.Width, 1);
        Assert.NotNull(view.Converted);
        view.Key(Key.D1, ModifierKeys.Control);
        Assert.Null(view.Converted);
        Assert.Equal([CalcMode.Scientific, CalcMode.Scientific, CalcMode.Convert, CalcMode.Basic], saved.Select(s => s.View));
        Assert.True(saved[^1].History);
    });

    private static double Mi(double km) => Chippi.Core.Calculation.Calculator.Convert(km, "km", "mi")!.Value;

    // What the row shows: the number with as many digits as fit, which read back is the conversion to that many digits.
    private static void Shows(double expected, string? shown)
    {
        Assert.NotNull(shown);
        double read = double.Parse(shown!, NumberStyles.Float | NumberStyles.AllowThousands, Us);
        int digits = shown!.Count(char.IsAsciiDigit);
        Assert.InRange(digits, 4, 9);
        Assert.Equal(double.Parse(expected.ToString("G" + digits, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture), read, 9);
    }

    [Fact]
    public void Convert_follows_the_typing_and_swaps() => WpfTestThread.Run(() =>
    {
        var view = Build(new CalculatorSettings { View = CalcMode.Convert }, "12.5");
        Shows(Mi(12.5), view.Converted);
        view.Key(Key.Escape, ModifierKeys.None);
        Type(view, "125");
        Shows(Mi(125), view.Converted);
        view.SwapButton!.Press();
        Assert.Equal("km", view.Settings.To);
        Shows(Chippi.Core.Calculation.Calculator.Convert(125, "mi", "km")!.Value, view.Converted);
    });

    [Fact]
    public void History_lists_the_sums_puts_one_back_and_clears() => WpfTestThread.Run(() =>
    {
        var view = Build(new CalculatorSettings { History = true }, "12*7\n1240*12\n");
        Assert.Equal(2, view.HistoryRows.Count);
        view.HistoryRows[0].Press();
        Assert.Equal("84", view.Answer);
        Assert.Equal("12 × 7", view.LineText); // the sum it came from
        Assert.Equal(view.Pad.History[0], view.HistoryRows[0].Tag);
        view.ClearHistoryButton!.Press();
        Assert.Empty(view.HistoryRows);
    });

    [Fact]
    public void The_window_copies_plain_digits_and_pastes_a_sum_through_the_hub() => WpfTestThread.Run(() =>
    {
        var clipboard = new FakeHub();
        var pad = new CalcKeys { Format = Us };
        var saved = new List<CalculatorSettings>();
        var window = new CalcWindow(pad, new CalculatorSettings(), clipboard, saved.Add);
        pad.Paste("1240*12");
        WpfTestThread.Wait(window.CopyAsync());
        Assert.Equal("14880", clipboard.Content?.Text);
        clipboard.Content = ClipContent.FromText("3,720 × 1.0825");
        WpfTestThread.Wait(window.PasteAsync());
        Assert.Equal(4026.9, pad.Value!.Value, 9);
        clipboard.Content = ClipContent.FromText("not a number");
        WpfTestThread.Wait(window.PasteAsync());
        Assert.Equal(4026.9, pad.Value!.Value, 9);
        window.Command(CalcWindow.Scientific);
        Assert.Equal(CalcMode.Scientific, saved[^1].View);
        window.Close();
    });

    /// <summary>A clipboard that's only a variable: the owner's real one is never read or written.</summary>
    private sealed class FakeHub : IClipboardHub
    {
        public ClipContent? Content { get; set; }
        public IDisposable Listen(Action<ClipCopy> copied, Func<string, bool>? skip = null) => throw new NotSupportedException();
        public Task<ClipRead> ReadAsync(CancellationToken cancel = default) =>
            Task.FromResult(Content is null ? new ClipRead(ClipStatus.Empty) : new ClipRead(ClipStatus.Ok, Content));
        public Task<ClipStatus> WriteAsync(ClipContent content, CancellationToken cancel = default)
        {
            Content = content;
            return Task.FromResult(ClipStatus.Ok);
        }
        public PasteTarget? CaptureTarget() => null;
        public Task<PasteOutcome> PasteAsync(ClipContent content, PasteTarget target, CancellationToken cancel = default) => throw new NotSupportedException();
        public Task<PasteOutcome> PastePlainTextAsync(CancellationToken cancel = default) => throw new NotSupportedException();
        public void Beep() { }
    }

    [Fact]
    public void Shots() => WpfTestThread.Run(() =>
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        string? timings = Environment.GetEnvironmentVariable("CHIPPI_CALCULATOR_TIMINGS");
        if (string.IsNullOrWhiteSpace(output) && string.IsNullOrWhiteSpace(timings))
            return;
        string theme = WpfTestThread.ShotsTheme.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            Shoot(Build(), Path.Combine(output, $"calculator-basic-{theme}.png"));
            var typing = Build(keys: "12*");
            typing.KeyOf(CalcKey.D7).Press();
            typing.EndFlash();
            typing.KeyOf(CalcKey.D7).Down = true;
            Shoot(typing, Path.Combine(output, $"calculator-typing-{theme}.png"));
            var sci = Build(new CalculatorSettings { View = CalcMode.Scientific }, "2");
            sci.KeyOf(CalcKey.Sqrt).Press();
            Shoot(sci, Path.Combine(output, $"calculator-scientific-{theme}.png"));
            Shoot(Build(new CalculatorSettings { View = CalcMode.Convert }, "12.5"), Path.Combine(output, $"calculator-convert-{theme}.png"));
            var tape = Build(new CalculatorSettings { History = true }, "1240*12\n");
            Type(tape, "/4\n");
            Type(tape, "*1.0825\n");
            Type(tape, "2");
            tape.Press(CalcKey.Sqrt);
            Type(tape, "\n12*7\n");
            tape.HistoryRows[2].Press();
            Shoot(tape, Path.Combine(output, $"calculator-history-{theme}.png"));
            var longer = Build(keys: "123456");
            longer.KeyOf(CalcKey.Negate).Press();
            Type(longer, "*1000-789\n");
            Shoot(longer, Path.Combine(output, $"calculator-long-{theme}.png"));
            Shoot(Build(keys: "5/0\n"), Path.Combine(output, $"calculator-error-{theme}.png"));
            Shoot(Build(new CalculatorSettings { View = CalcMode.Scientific, History = true }, "3720*1.0825\n"), Path.Combine(output, $"calculator-scientific-history-{theme}.png"));
        }
        if (!string.IsNullOrWhiteSpace(timings))
        {
            var lines = new List<string>();
            var open = new List<double>();
            var stroke = new List<double>();
            for (int run = 0; run < 12; run++)
            {
                var watch = Stopwatch.StartNew();
                var view = Build(new CalculatorSettings { View = run % 2 == 0 ? CalcMode.Basic : CalcMode.Scientific });
                Render(view);
                open.Add(watch.Elapsed.TotalMilliseconds);
                for (int k = 0; k < 20; k++)
                {
                    watch.Restart();
                    view.Type(((k * 7) % 10).ToString(CultureInfo.InvariantCulture));
                    Settle(view);
                    Render(view);
                    stroke.Add(watch.Elapsed.TotalMilliseconds);
                }
            }
            lines.Add($"Open (content built, laid out and drawn), 12 runs: median {Median(open.Skip(1)):0.0} ms, first {open[0]:0.0} ms, max {open.Skip(1).Max():0.0} ms");
            lines.Add($"Keystroke (pressed, laid out and drawn), 240: median {Median(stroke):0.00} ms, max {stroke.Max():0.00} ms");
            File.WriteAllLines(timings, lines);
        }
    });

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }

    private static RenderTargetBitmap Render(FrameworkElement element)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth), (int)Math.Ceiling(element.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    // The window over a wallpaper (the acrylic's stand-in: a soft blur of it), with its round corners and edge.
    private static void Shoot(CalcView view, string path)
    {
        if (!view.KeyOf(CalcKey.D7).Down)
            view.EndFlash();
        Settle(view);
        double w = view.ActualWidth, h = view.ActualHeight, pad = 40;
        var wallpaper = new LinearGradientBrush(Light ? Color.FromRgb(0x9C, 0xB8, 0xE8) : Color.FromRgb(0x2B, 0x2D, 0x5C), Light ? Color.FromRgb(0xF0, 0xC8, 0xD8) : Color.FromRgb(0x5A, 0x2A, 0x4A), 35);
        var stage = new Grid { Width = w + pad * 2, Height = h + pad * 2, Background = wallpaper };
        stage.Children.Add(new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(8),
            Background = new LinearGradientBrush(Light ? Color.FromRgb(0xC8, 0xD4, 0xEE) : Color.FromRgb(0x30, 0x30, 0x52), Light ? Color.FromRgb(0xEE, 0xD6, 0xE0) : Color.FromRgb(0x48, 0x2E, 0x48), 35),
        });
        var frame = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(8), ClipToBounds = true,
            BorderBrush = new SolidColorBrush(Light ? Color.FromArgb(0x30, 0, 0, 0) : Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Opacity = 0.45, Direction = 270 },
        };
        var clip = new Border { CornerRadius = new CornerRadius(8), ClipToBounds = true };
        clip.Clip = new RectangleGeometry(new Rect(0, 0, w, h), 8, 8);
        clip.Child = view;
        frame.Child = clip;
        stage.Children.Add(frame);
        for (int i = 0; i < 3; i++)
        {
            stage.Measure(new Size(stage.Width, stage.Height));
            stage.Arrange(new Rect(0, 0, stage.Width, stage.Height));
            stage.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
        var bitmap = new RenderTargetBitmap((int)stage.Width * 2, (int)stage.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(stage);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
