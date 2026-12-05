// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Chippi.UI.Controls;
using Chippi.UI.Pet;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Assistant;

/// <summary>
/// The assistant's page in the open notch (366 wide), drawn from <see cref="AssistantModel"/>: the header's pet and label, then the question,
/// the answer, an action card, the one-line result, or a state that needs the owner (signed out, no CLI, speech off). Keys: Enter asks, Ctrl+C
/// copies the answer; Esc is the island's (it closes the notch and forgets the conversation).
/// </summary>
public sealed class AssistantView : StackPanel
{
    public const double Width366 = 366;

    private readonly AssistantModel _model;
    private readonly TranslateTransform _bob = new();
    private readonly TextBlock _label = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly ChippiPet _pet = new() { Size = 20, IsDecorative = true, VerticalAlignment = VerticalAlignment.Center };

    public AssistantView(AssistantModel model)
    {
        _model = model;
        Width = Width366;
        Field = new SearchBox { Placeholder = "Ask Chippi", Height = 34, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(Field, "Ask Chippi");
        Field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Field.Text.Trim().Length > 0)
            {
                e.Handled = true;
                _ = _model.AskAsync(Field.Text);
            }
        };
        _pet.RenderTransform = _bob;
        Header = new StackPanel { Orientation = Orientation.Horizontal, Height = 24, Children = { _pet, _label } };
        _label.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextBrush");
        Focusable = true;
        FocusVisualStyle = null;
        PreviewKeyDown += OnKey;
        model.Changed += () =>
        {
            if (Dispatcher.CheckAccess())
                Render();
            else
                Dispatcher.BeginInvoke(Render);
        };
        Render();
    }

    /// <summary>The page's own header: the pet and what it's doing ("Listening", "Thinking", "Ask Chippi").</summary>
    public StackPanel Header { get; }

    /// <summary>Typing's field, the page's first focus.</summary>
    public SearchBox Field { get; }

    /// <summary>Open terminal on "Claude sign-in needed".</summary>
    public event Action? OpenTerminal;

    /// <summary>Open settings on "Speech recognition off".</summary>
    public event Action? OpenSpeechSettings;

    /// <summary>Copies the answer (Ctrl+C or Copy); the app's clipboard writes it.</summary>
    public event Action<string>? Copy;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && _model.State is AssistantState.Answer or AssistantState.Done
            && !(Field.IsKeyboardFocusWithin && Field.SelectionLength > 0))
        {
            e.Handled = true;
            Copy?.Invoke(_model.State == AssistantState.Done ? _model.Done : _model.Answer);
        }
    }

    public void Render()
    {
        Children.Clear();
        var state = _model.State;
        _label.Text = state switch
        {
            AssistantState.Listening => "Listening",
            AssistantState.Thinking => "Thinking",
            AssistantState.Typing => "Ask Chippi",
            _ => "",
        };
        Bob(state == AssistantState.Thinking);
        _pet.Mood = state == AssistantState.Listening ? PetMood.Listening : PetMood.Idle;

        switch (state)
        {
            case AssistantState.Typing:
                if (Field.Parent is Panel old)
                    old.Children.Remove(Field);
                var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
                var mic = Icon(LucideIcons.Mic, "IslandTextTertiaryBrush");
                mic.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(mic, System.Windows.Controls.Dock.Right);
                row.Children.Add(mic);
                row.Children.Add(Field);
                Children.Add(row);
                Children.Add(Hints(("Enter", "Ask"), (null, "Hold the shortcut to talk")));
                break;
            case AssistantState.Listening:
                Children.Add(Asked(_model.Question.Length > 0 ? _model.Question + " …" : "…", large: true));
                Children.Add(_model.WillSpeak
                    ? Hints((null, "Release to send"), (null, "Spoken reply"), ("Esc", "Cancel"))
                    : Hints((null, "Release to send"), ("Esc", "Cancel")));
                break;
            case AssistantState.Thinking:
                Children.Add(Asked(_model.Question, large: true));
                break;
            case AssistantState.Action when _model.Proposed is { } command:
                Children.Add(Asked(_model.Question));
                Children.Add(ActionCard(command));
                break;
            case AssistantState.Done:
                Children.Add(Asked(_model.Question));
                Children.Add(Result(LucideIcons.Check, _model.Done));
                break;
            case AssistantState.Answer:
                Children.Add(Asked(_model.Question));
                Children.Add(Words(_model.Answer));
                Children.Add(Hints(("Ctrl C", "Copy"), ("Esc", "Close")));
                break;
            case AssistantState.SignedOut:
                Children.Add(Needs("Claude sign-in needed", "Open terminal", () => OpenTerminal?.Invoke()));
                break;
            case AssistantState.Missing:
                Children.Add(Needs("Claude CLI not found", null, null));
                break;
            case AssistantState.SpeechOff:
                Children.Add(Needs("Speech recognition off", "Open settings", () => OpenSpeechSettings?.Invoke()));
                break;
            case AssistantState.Failed:
                if (_model.Question.Length > 0)
                    Children.Add(Asked(_model.Question));
                Children.Add(Needs(_model.Answer, null, null));
                break;
        }
    }

    // While thinking the pet bobs 2 DIPs, once a second; still with reduced motion.
    private void Bob(bool on)
    {
        if (on && !Motion.IsReduced)
        {
            if (_bob.HasAnimatedProperties)
                return;
            var bob = new DoubleAnimation(0, -2, TimeSpan.FromMilliseconds(500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            _bob.BeginAnimation(TranslateTransform.YProperty, bob);
        }
        else
        {
            _bob.BeginAnimation(TranslateTransform.YProperty, null);
            _bob.Y = 0;
        }
    }

    private static TextBlock Asked(string text, bool large = false)
    {
        var asked = new TextBlock
        {
            Text = text,
            FontSize = large ? 17 : 13,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            MaxHeight = large ? 92 : 40,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        asked.SetResourceReference(TextBlock.ForegroundProperty, large ? "IslandTextBrush" : "IslandTextSecondaryBrush");
        AutomationProperties.SetName(asked, text);
        return asked;
    }

    private static TextBlock Words(string text)
    {
        var words = new TextBlock { Text = text, FontSize = 15, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MaxHeight = 140, TextTrimming = TextTrimming.CharacterEllipsis };
        words.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextBrush");
        AutomationProperties.SetName(words, text);
        return words;
    }

    private Border ActionCard(Chippi.Core.Modules.ChippiCommand command)
    {
        var question = AssistantRules.Question(command);
        var text = new TextBlock { Text = question, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 8, 0) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextBrush");
        var cancel = Button("Cancel", "IslandButtonStyle", _model.Cancel);
        var verb = Button(AssistantRules.Verb(command), "IslandAccentButtonStyle", () => _ = _model.ConfirmAsync());
        verb.Margin = new Thickness(6, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Children = { cancel, verb } };
        var row = new DockPanel();
        var icon = Icon(LucideIcons.Get(command.Icon), "IslandAccentBrush");
        DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(buttons);
        row.Children.Add(text);
        var card = new Border { Child = row, Margin = new Thickness(0, 10, 0, 0) };
        card.SetResourceReference(StyleProperty, "IslandCardStyle");
        AutomationProperties.SetName(card, question);
        return card;
    }

    private static StackPanel Result(Geometry glyph, string text)
    {
        var line = new TextBlock { Text = text, FontSize = 15, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextBrush");
        AutomationProperties.SetName(line, text);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { Icon(glyph, "IslandAccentBrush"), line } };
    }

    private StackPanel Needs(string text, string? button, Action? press)
    {
        var line = new TextBlock { Text = text, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        line.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextBrush");
        AutomationProperties.SetName(line, text);
        var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { line } };
        if (button is not null && press is not null)
        {
            var open = Button(button, "IslandButtonStyle", press);
            open.HorizontalAlignment = HorizontalAlignment.Left;
            open.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(open);
        }
        return panel;
    }

    private static Button Button(string text, string style, Action press)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), MinHeight = 26 };
        button.SetResourceReference(StyleProperty, style);
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => press();
        return button;
    }

    private static LucideIcon Icon(Geometry glyph, string brush)
    {
        var icon = new LucideIcon { Data = glyph, Size = 16, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(LucideIcon.BrushProperty, brush);
        return icon;
    }

    // The keys and what they do along the bottom: "Ctrl C Copy · Esc Close".
    private static WrapPanel Hints(params (string? Key, string Text)[] hints)
    {
        var panel = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var (key, text) in hints)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
            if (key is not null)
            {
                var cap = new TextBlock { Text = key, FontSize = 10, Padding = new Thickness(5, 1, 5, 1), VerticalAlignment = VerticalAlignment.Center };
                cap.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextSecondaryBrush");
                var keycap = new Border { Child = cap, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 6, 0) };
                keycap.SetResourceReference(Border.BorderBrushProperty, "IslandBorderBrush");
                item.Children.Add(keycap);
            }
            var label = new TextBlock { Text = text, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextTertiaryBrush");
            item.Children.Add(label);
            AutomationProperties.SetName(item, key is null ? text : $"{key} {text}");
            panel.Children.Add(item);
        }
        return panel;
    }
}
