// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Threading;
using Chippi.Core.Actions;
using Chippi.Core.Clipboard;
using Chippi.Core.Diagnostics;
using Chippi.Core.Input;
using Chippi.Core.Modules;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.Assistant;

/// <summary>
/// The macOS shell's Assistant: its shortcut (hold to talk, tap to type; held only while the shell is on), the hub watching for the release,
/// its page in the notch and the bar's Ask Chippi. The page closing (Esc, a press outside) forgets the conversation. Shows the island, so its
/// live use is checked only in the Sandbox or an away session; the parts are tested windowless.
/// </summary>
internal sealed class ShellAssistant : IDisposable
{
    /// <summary>The notch page's tile key: reachable by key, not on the home.</summary>
    public const string Tile = "mac-desktop/assistant";

    /// <summary>Ask Chippi, as a command (the bar's Chippi menu, Search).</summary>
    public const string Command = "mac-desktop/ask";

    private readonly MacDesktopModule _module;
    private readonly ModuleContext _context;
    private readonly Dispatcher _dispatcher;
    private readonly ShellShortcut _shortcut;
    private readonly AssistantRelease _release;
    private readonly AssistantTrigger _trigger;
    private IInputRegistration? _watching;
    private readonly ISpeechOut _speechOut;
    private readonly bool _speech;
    private AssistantView? _view;

    public ShellAssistant(MacDesktopModule module, ModuleContext context, bool realProfile)
    {
        _module = module;
        _context = context;
        _dispatcher = Dispatcher.CurrentDispatcher;
        bool speech = _speech = realProfile || Environment.GetEnvironmentVariable("CHIPPI_ASSISTANT_SPEECH") == "1";
        _speechOut = speech ? new WindowsSpeechOut() : new QuietSpeechOut();
        Model = new AssistantModel(new AssistantSources
        {
            Claude = ClaudeAsk.Windows(context.DataDirectory),
            Commands = () => [.. context.Commands().Where(c => c.Key != Command)],
            Search = context.SearchCommands,
            Values = () => context.SearchCommands(AssistantRules.OutputSearch),
            Readout = () => Readout(Outputs(), Playing()),
            // Only the real profile opens the microphone or speaks (or a dev run that asks for it): tests and dev profiles get the quiet ones.
            SpeechIn = speech ? new WindowsSpeechIn(a => _dispatcher.BeginInvoke(a)) : new QuietSpeechIn(),
            SpeechOut = _speechOut,
            Options = () => new(module.Settings.AssistantActions, module.Settings.AssistantSpeaks, module.Settings.AssistantVoice, module.Settings.AssistantLanguage),
        });
        Outputs = () => (AssistantRules.OutputNames(context.SearchCommands(AssistantRules.OutputSearch)), null);
        _release = new AssistantRelease(press => _dispatcher.BeginInvoke(() => _trigger!.Released(press)));
        _trigger = new AssistantTrigger(() => _release.Current, After, OpenTyping, StartListening, () => _ = Model.ReleaseAsync());
        _shortcut = new ShellShortcut(module, "Assistant", s => s.AssistantShortcut, (s, keys) => s with { AssistantShortcut = keys }, _trigger.Pressed);
        _shortcut.Start(context, nameof(LucideIcons.Mic));
        context.Ui.AddIslandTile(new IslandTileSpec(Tile, "Assistant", nameof(LucideIcons.Mic), 990, 0, () => View)
        {
            OnHome = false,
            CreateHeader = () => View.Header,
            InitialFocus = () => Model.State == AssistantState.Typing ? View.Field : View,
            TakesKeyboard = true,
        });
    }

    public AssistantModel Model { get; }

    /// <summary>The audio outputs' names for the readout: Sound's output rows in Search (none while Sound's routing isn't running).</summary>
    public Func<(IReadOnlyList<string> Names, string? Current)> Outputs { get; set; } = () => ([], null);

    /// <summary>What's playing ("Night Drive · Kavinsky"), from the app; null for nothing.</summary>
    public Func<string?> Playing { get; set; } = () => null;

    public string? ShortcutError => _shortcut.Error;

    /// <summary>Windows' dictation languages (none in tests and dev profiles).</summary>
    public IReadOnlyList<(string? Tag, string Name)> Languages => _speech ? WindowsSpeechIn.Languages() : [];

    /// <summary>Windows' voices (none in tests and dev profiles).</summary>
    public IReadOnlyList<string> Voices => _speechOut.Voices;

    public Chippi.Core.Shortcuts.KeyShortcut? Held => _shortcut.Held;

    private AssistantView View
    {
        get
        {
            if (_view is not null)
                return _view;
            var view = _view = new AssistantView(Model);
            view.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is false)
                {
                    _trigger.Reset();
                    Model.Close();
                }
            };
            view.Copy += text => _ = CopyAsync(text);
            view.OpenTerminal += OpenTerminal;
            view.OpenSpeechSettings += () => Open("ms-settings:privacy-speech");
            return view;
        }
    }

    /// <summary>Ask Chippi (the bar's menu, Search): the notch opens for typing.</summary>
    public void Ask() => OpenTyping();

    /// <summary>Holds the chord and watches its release while the shell is on; lets both go otherwise.</summary>
    public void Sync()
    {
        _shortcut.Sync();
        var keys = _shortcut.Held;
        _release.Configure(keys);
        if (keys is null)
        {
            _watching?.Dispose();
            _watching = null;
            return;
        }
        if (_watching is not null || _context.Input is not { } hub)
            return;
        try { _watching = hub.Add(_release); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Assistant release tracking failed", ex); // a press still opens typing
        }
    }

    private void OpenTyping()
    {
        Model.StartTyping();
        if (!_context.SummonIslandPage(Tile))
            Model.Close();
        else
            _dispatcher.BeginInvoke(DispatcherPriority.Input, () => View.Field.Focus());
    }

    private void StartListening()
    {
        if (!_context.SummonIslandPage(Tile))
            return;
        _ = Model.StartListeningAsync();
    }

    private IDisposable After(TimeSpan delay, Action due)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            due();
        };
        timer.Start();
        return new Stop(timer.Stop);
    }

    private sealed class Stop(Action stop) : IDisposable
    {
        public void Dispose() => stop();
    }

    private async Task CopyAsync(string text)
    {
        if (_context.Clipboard is not { } clipboard || text.Length == 0)
            return;
        try { await clipboard.WriteAsync(ClipContent.FromText(text)); }
        catch (Exception ex) { Log.Warn("Assistant: copying the answer failed", ex); }
    }

    // Open terminal: claude in a console of its own, where it asks the owner to sign in.
    private void OpenTerminal()
    {
        try
        {
            string shell = Environment.GetEnvironmentVariable("ComSpec") is { Length: > 0 } comspec ? comspec : Path.Combine(Environment.SystemDirectory, "cmd.exe");
            _context.Actions?.LaunchExecutable(new ExecutableLaunch(shell, "/k claude"));
            _context.CloseIsland();
        }
        catch (ActionFailure ex) { Log.Warn("Assistant: opening a terminal failed", ex); }
    }

    private void Open(string target)
    {
        try
        {
            _context.Actions?.Open(target);
            _context.CloseIsland();
        }
        catch (ActionFailure ex) { Log.Warn($"Assistant: opening {target} failed", ex); }
    }

    /// <summary>This PC's readout for a question: the time and zone, each ready fixed drive's free space, the outputs and what's playing.</summary>
    internal static AssistantReadout Readout((IReadOnlyList<string> Names, string? Current) outputs, string? playing)
    {
        var drives = new List<string>();
        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                        drives.Add(AssistantRules.Drive(drive.Name, drive.AvailableFreeSpace, drive.TotalSize));
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new(DateTimeOffset.Now, TimeZoneInfo.Local, drives, outputs.Names, outputs.Current, playing);
    }

    public void Dispose()
    {
        Model.Close();
        _watching?.Dispose();
        _watching = null;
        _shortcut.Dispose();
    }
}
