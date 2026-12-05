// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Modules;
using Chippi.Features.AgentUsage;
using Chippi.Features.AgentUsage.Readers;
using Chippi.Features.MacDesktop.Assistant;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>The assistant over a fake Claude, fake speech and fake commands: nothing calls claude, opens the microphone or plays sound.</summary>
public sealed class AssistantTests
{
    internal sealed class FakeClaude : IClaudeAsk
    {
        public Queue<AskResult> Answers { get; } = new();
        public List<string> Prompts { get; } = [];
        public TaskCompletionSource? Gate { get; set; }

        public async Task<AskResult> AskAsync(string prompt, CancellationToken token)
        {
            Prompts.Add(prompt);
            if (Gate is { } gate)
                await gate.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return Answers.Count > 0 ? Answers.Dequeue() : new(AskState.Ok, """{"say":"Fine.","action":""}""");
        }
    }

    internal sealed class FakeSpeechIn : ISpeechIn
    {
        public SpeechStart Start { get; set; } = SpeechStart.Ok;
        public Action<string>? Heard { get; private set; }
        public string Final { get; set; } = "";
        public int Cancels { get; private set; }
        public bool Listening { get; private set; }

        public Task<SpeechStart> StartAsync(string? language, Action<string> heard)
        {
            Heard = heard;
            Listening = Start == SpeechStart.Ok;
            return Task.FromResult(Start);
        }

        public Task<string> StopAsync()
        {
            Listening = false;
            return Task.FromResult(Final);
        }

        public void Cancel()
        {
            Listening = false;
            Cancels++;
        }
    }

    internal sealed class FakeSpeechOut : ISpeechOut
    {
        public List<string> Said { get; } = [];
        public int Stops { get; private set; }
        public IReadOnlyList<string> Voices => ["Aria", "Guy"];

        public Task SpeakAsync(string text, string? voice, CancellationToken token)
        {
            Said.Add(text);
            return Task.CompletedTask;
        }

        public void Stop() => Stops++;
    }

    internal const string Headphones = "audio-routing/output/{0.0.0.00000000}.{headphones}";

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 10, 0, TimeSpan.FromHours(-6));

    internal static AssistantReadout Readout() => new(Now, TimeZoneInfo.Utc, ["C: 212 GB free of 953 GB"], ["Speakers", "Headphones"], "Speakers", null);

    private sealed class Fixture
    {
        public FakeClaude Claude { get; } = new();
        public FakeSpeechIn In { get; } = new();
        public FakeSpeechOut Out { get; } = new();
        public List<string> Ran { get; } = [];
        public AssistantOptions Options { get; set; } = new();
        public bool FailRun { get; set; }
        public List<ChippiCommand> Extra { get; } = [];
        public TaskCompletionSource? RunGate { get; set; }
        public TaskCompletionSource? RunGateUsed { get; private set; }
        public AssistantModel Model { get; }

        public Fixture()
        {
            Model = new(new AssistantSources
            {
                Claude = Claude,
                Commands = () =>
                [
                    Command("keep-awake/toggle", "Keep awake"),
                    Command("screen-capture/region", "Capture region"),
                    .. Extra,
                    Command("clipboard/paste-1", "Paste item") with { Kind = ChippiCommandKind.Paste },
                ],
                // As Sound does: output rows only for a search that starts with "output"; the question's own words find none.
                Search = text => text.StartsWith("output", StringComparison.OrdinalIgnoreCase) ? [Command(Headphones, "Output to Headphones") with { Kind = ChippiCommandKind.Value }] : [],
                Values = () => [Command(Headphones, "Output to Headphones") with { Kind = ChippiCommandKind.Value }],
                Readout = Readout,
                SpeechIn = In,
                SpeechOut = Out,
                Options = () => Options,
            });
        }

        public ChippiCommand Command(string key, string name) => new(key, name, "Zap", async () =>
        {
            Ran.Add(key);
            bool fail = FailRun;
            if (RunGate is { } gate)
            {
                RunGateUsed = gate;
                await gate.Task;
            }
            if (fail)
                throw new InvalidOperationException("no");
        });
    }

    [Fact]
    public void Only_listed_commands_are_offered_whatever_their_names()
    {
        static ChippiCommand C(string key, string name) => new(key, name, "Zap", () => Task.CompletedTask);
        var allowed = AssistantRules.Allowed(
        [
            C("keep-awake/toggle", "Keep awake"),
            C("power/off", "Power off"), // an ordinary name, but not listed
            C("some-feature/new", "Open the thing"),
            C("clipboard/paste-1", "Paste item") with { Kind = ChippiCommandKind.Paste },
            C("screen-capture/region", "Capture region") with { NeedsAdmin = true },
            C("page/finder", "Finder") with { Preview = "text" },
            C("keep-awake/toggle", "Keep awake again"),
            C("page/sound", "Sound") with { Kind = ChippiCommandKind.Page },
            C("page/", "Nothing after the prefix"),
            C("audio-routing/output/{0.0.0.00000000}.{abc}", "Output to Headphones") with { Kind = ChippiCommandKind.Value },
            C("audio-routing/volume", "Volume to 40%") with { Kind = ChippiCommandKind.Value },
            C("mac-desktop/launchpad", "Launchpad") with { MenuOnly = true },
        ]);
        Assert.Equal(["keep-awake/toggle", "page/sound", "audio-routing/output/{0.0.0.00000000}.{abc}", "audio-routing/volume"], allowed.Select(a => a.Key));
    }

    [Fact]
    public async Task An_unlisted_command_reaches_neither_the_prompt_nor_a_card()
    {
        var f = new Fixture();
        f.Extra.Add(f.Command("power/off", "Power off"));
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"Turning it off.","action":"power/off"}"""));
        await f.Model.AskAsync("power off the pc");
        Assert.DoesNotContain("power/off", f.Claude.Prompts[0]);
        Assert.DoesNotContain("Power off", f.Claude.Prompts[0]);
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Null(f.Model.Proposed);
        Assert.Empty(f.Ran);
    }

    [Fact]
    public void Outputs_come_from_Sounds_output_rows()
    {
        static ChippiCommand C(string key, string name) => new(key, name, "Zap", () => Task.CompletedTask);
        IReadOnlyList<ChippiCommand> rows = [C("audio-routing/output/1", "Output to Speakers"), C("audio-routing/output/2", "Output to Headphones"), C("audio-routing/volume", "Volume to 40%")];
        Assert.Equal(["Speakers", "Headphones"], AssistantRules.OutputNames(rows));
        Assert.Equal("Switch output to Headphones?", AssistantRules.Question(rows[1]));
        Assert.Equal("Switch", AssistantRules.Verb(rows[1]));
        var readout = Chippi.Features.MacDesktop.Assistant.ShellAssistant.Readout((AssistantRules.OutputNames(rows), null), null);
        Assert.Contains("Audio outputs: Speakers, Headphones", AssistantRules.Prompt("hi", [], readout, []));
    }

    [Fact]
    public void The_prompt_carries_the_readout_with_its_zone_the_actions_and_only_the_last_five_turns()
    {
        var turns = Enumerable.Range(1, 7).Select(i => new AssistantTurn($"q{i}", $"a{i}")).ToList();
        string prompt = AssistantRules.Prompt("  what time is it in Tokyo ", turns, Readout(), [new("keep-awake/toggle", "Keep awake", "Zap", () => Task.CompletedTask)]);
        Assert.Contains("Friday 4 December 2026 21:10 (UTC, UTC+00:00)", prompt);
        Assert.Contains("C: 212 GB free of 953 GB", prompt);
        Assert.Contains("Speakers (current), Headphones", prompt);
        Assert.Contains("Playing: nothing", prompt);
        Assert.Contains("- keep-awake/toggle = Keep awake", prompt);
        Assert.DoesNotContain("q2", prompt);
        Assert.Contains("Owner: q3", prompt);
        Assert.Contains("You: a7", prompt);
        Assert.EndsWith("Question: what time is it in Tokyo", prompt);
    }

    [Fact]
    public void Answers_are_read_from_json_fenced_or_plain_and_an_invented_key_is_dropped()
    {
        IReadOnlyList<ChippiCommand> allowed = [new("keep-awake/toggle", "Keep awake", "Zap", () => Task.CompletedTask)];
        Assert.Equal(new AssistantReply("On it.", "keep-awake/toggle", "Keep awake: on"), AssistantRules.Read("""{"say":"On it.","action":"keep-awake/toggle","done":"Keep awake: on"}""", allowed));
        Assert.Equal(new AssistantReply("Sure", "keep-awake/toggle", null), AssistantRules.Read("Here:\n```json\n{\"say\":\"Sure\",\"action\":\"keep-awake/toggle\"}\n```", allowed));
        Assert.Equal(new AssistantReply("Deleting.", null, null), AssistantRules.Read("""{"say":"Deleting.","action":"files/delete-all","done":"Gone"}""", allowed));
        Assert.Equal(new AssistantReply("Just words", null, null), AssistantRules.Read("Just words", allowed));
        Assert.Equal(new AssistantReply("{broken", null, null), AssistantRules.Read("{broken", allowed));
        Assert.Equal("Keep awake?", AssistantRules.Question(new("k", "Keep awake", "Zap", () => Task.CompletedTask)));
        Assert.Equal("Keep", AssistantRules.Verb(new("k", "Keep awake", "Zap", () => Task.CompletedTask)));
        Assert.Equal("Start", AssistantRules.Verb(new("k", "Capture region", "Zap", () => Task.CompletedTask) { Verb = "Start" }));
        Assert.Equal("C: 212 GB free of 953 GB", AssistantRules.Drive(@"C:\", 227_633_266_688, 1_023_275_892_736));
    }

    [Fact]
    public async Task A_typed_question_is_answered_silently()
    {
        var f = new Fixture();
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"212 GB free on C:.","action":""}"""));
        f.Model.StartTyping();
        Assert.Equal(AssistantState.Typing, f.Model.State);
        await f.Model.AskAsync("how much space is on C");
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Equal("212 GB free on C:.", f.Model.Answer);
        Assert.Empty(f.Out.Said);
        Assert.Single(f.Model.Turns);
        Assert.DoesNotContain("clipboard/paste-1", f.Claude.Prompts[0]);
    }

    [Fact]
    public async Task A_spoken_question_shows_words_as_heard_asks_on_release_and_speaks_the_answer()
    {
        var f = new Fixture();
        await f.Model.StartListeningAsync();
        Assert.Equal(AssistantState.Listening, f.Model.State);
        Assert.True(f.Model.WillSpeak);
        f.In.Heard!("switch my sound");
        Assert.Equal("switch my sound", f.Model.Question);
        f.In.Final = "switch my sound to the headphones";
        f.Claude.Answers.Enqueue(new(AskState.Ok, $$"""{"say":"","action":"{{Headphones}}","done":"Output: Headphones"}"""));
        await f.Model.ReleaseAsync();

        Assert.Equal(AssistantState.Action, f.Model.State);
        Assert.Equal(Headphones, f.Model.Proposed!.Key);
        Assert.Contains(Headphones + " = Output to Headphones", f.Claude.Prompts[0]); // offered whatever the question's words
        Assert.Empty(f.Ran); // nothing runs before the press

        await f.Model.ConfirmAsync();
        Assert.Equal([Headphones], f.Ran);
        Assert.Equal(AssistantState.Done, f.Model.State);
        Assert.Equal("Output: Headphones", f.Model.Done);
        Assert.Equal(["Output: Headphones"], f.Out.Said);
    }

    [Fact]
    public async Task Speak_answers_never_keeps_a_spoken_question_silent()
    {
        var f = new Fixture { Options = new(SpeakAnswers: false) };
        await f.Model.StartListeningAsync();
        Assert.False(f.Model.WillSpeak);
        f.In.Final = "hello";
        await f.Model.ReleaseAsync();
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Empty(f.Out.Said);
    }

    [Fact]
    public async Task Cancel_runs_nothing_and_a_failed_run_says_so()
    {
        var f = new Fixture();
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"Keeping it awake.","action":"keep-awake/toggle"}"""));
        await f.Model.AskAsync("keep the pc awake");
        f.Model.Cancel();
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Empty(f.Ran);

        f.FailRun = true;
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"screen-capture/region"}"""));
        await f.Model.AskAsync("take a capture");
        await f.Model.ConfirmAsync();
        Assert.Equal(AssistantState.Failed, f.Model.State);
        Assert.Equal("Capture failed", f.Model.Answer);
    }

    [Fact]
    public async Task With_actions_off_nothing_is_offered()
    {
        var f = new Fixture { Options = new(Actions: false) };
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"Sure.","action":"keep-awake/toggle"}"""));
        await f.Model.AskAsync("keep the pc awake");
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Null(f.Model.Proposed);
        Assert.DoesNotContain("keep-awake/toggle", f.Claude.Prompts[0]);
    }

    [Fact]
    public async Task Actions_turned_off_while_Claude_answers_or_the_card_shows_run_nothing()
    {
        var f = new Fixture();
        f.Claude.Gate = new();
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"Keeping it awake.","action":"keep-awake/toggle"}"""));
        var asking = f.Model.AskAsync("keep the pc awake");
        f.Options = new(Actions: false); // while Claude answers
        f.Claude.Gate.SetResult();
        await asking;
        Assert.Equal(AssistantState.Answer, f.Model.State);
        Assert.Null(f.Model.Proposed);
        await f.Model.ConfirmAsync();
        Assert.Empty(f.Ran);

        f.Options = new();
        f.Claude.Gate = null;
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"keep-awake/toggle"}"""));
        await f.Model.AskAsync("keep the pc awake");
        Assert.Equal(AssistantState.Action, f.Model.State);
        f.Options = new(Actions: false); // while the card shows
        await f.Model.ConfirmAsync();
        Assert.Empty(f.Ran);
        Assert.NotEqual(AssistantState.Done, f.Model.State);
    }

    [Fact]
    public async Task A_slow_action_finishing_after_the_notch_closed_or_a_new_question_changes_nothing()
    {
        var f = new Fixture();
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"keep-awake/toggle","done":"Keep awake: on"}"""));
        await f.Model.AskAsync("keep the pc awake", spoken: true);
        f.RunGate = new();
        var running = f.Model.ConfirmAsync();
        f.Model.Close();
        f.RunGate.SetResult();
        await running;
        Assert.Equal(AssistantState.Closed, f.Model.State);
        Assert.Empty(f.Out.Said);

        f.RunGate = null;
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"","action":"keep-awake/toggle","done":"Keep awake: on"}"""));
        await f.Model.AskAsync("keep the pc awake", spoken: true);
        f.RunGate = new();
        f.FailRun = true;
        running = f.Model.ConfirmAsync();
        f.RunGate = null;
        f.FailRun = false;
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"212 GB free."}"""));
        await f.Model.AskAsync("space on C");
        Assert.Equal(AssistantState.Answer, f.Model.State);
        f.Claude.Answers.Clear();
        var gate = f.RunGateUsed!;
        gate.SetResult();
        await running;
        Assert.Equal(AssistantState.Answer, f.Model.State); // the failure of the older action doesn't replace it
        Assert.Equal("212 GB free.", f.Model.Answer);
        Assert.DoesNotContain("Keep awake: on", f.Out.Said);
    }

    [Theory]
    [InlineData(AskState.SignedOut, AssistantState.SignedOut)]
    [InlineData(AskState.NotFound, AssistantState.Missing)]
    [InlineData(AskState.Failed, AssistantState.Failed)]
    public async Task Claude_missing_signed_out_or_failing_shows_its_state(AskState ask, AssistantState shown)
    {
        var f = new Fixture();
        f.Claude.Answers.Enqueue(new(ask, Error: "x"));
        await f.Model.AskAsync("hi");
        Assert.Equal(shown, f.Model.State);
        Assert.Empty(f.Model.Turns);
    }

    [Fact]
    public async Task Speech_off_says_so_and_typing_still_works()
    {
        var f = new Fixture();
        f.In.Start = SpeechStart.Off;
        await f.Model.StartListeningAsync();
        Assert.Equal(AssistantState.SpeechOff, f.Model.State);
        await f.Model.AskAsync("typed instead");
        Assert.Equal(AssistantState.Answer, f.Model.State);
    }

    [Fact]
    public async Task Nothing_heard_opens_typing()
    {
        var f = new Fixture();
        await f.Model.StartListeningAsync();
        await f.Model.ReleaseAsync();
        Assert.Equal(AssistantState.Typing, f.Model.State);
        Assert.Empty(f.Claude.Prompts);
    }

    [Fact]
    public async Task Closing_cancels_the_answer_stops_speech_and_forgets_the_conversation()
    {
        var f = new Fixture();
        await f.Model.AskAsync("first");
        Assert.Single(f.Model.Turns);

        f.Claude.Gate = new();
        var pending = f.Model.AskAsync("second");
        Assert.Equal(AssistantState.Thinking, f.Model.State);
        f.Model.Close();
        f.Claude.Gate.SetResult();
        await pending;
        Assert.Equal(AssistantState.Closed, f.Model.State);
        Assert.Empty(f.Model.Turns);
        Assert.True(f.Out.Stops > 0);
        Assert.True(f.In.Cancels > 0);

        // A new conversation starts empty.
        f.Claude.Gate = null;
        await f.Model.AskAsync("third");
        Assert.DoesNotContain("first", f.Claude.Prompts[^1]);
    }

    [Fact]
    public async Task Only_the_newest_question_lands()
    {
        var f = new Fixture();
        f.Claude.Gate = new();
        var old = f.Model.AskAsync("old");
        f.Claude.Gate = null;
        f.Claude.Answers.Enqueue(new(AskState.Ok, """{"say":"new answer"}"""));
        await f.Model.AskAsync("new");
        await old; // cancelled by the new question
        Assert.Equal("new answer", f.Model.Answer);
        Assert.Equal("new", f.Model.Question);
    }

    [Fact]
    public async Task The_real_runner_checks_the_sign_in_on_the_same_run_before_asking()
    {
        var programs = new Programs();
        var ask = new ClaudeAsk(programs, Path.Combine(Path.GetTempPath(), "chippi-assistant-" + Guid.NewGuid().ToString("N")));
        programs.Lines =
        [
            """{"type":"control_response","response":{"subtype":"success","request_id":"chippi-initialize","response":{"account":{"tokenSource":"none"}}}}""",
            """{"type":"control_response","response":{"subtype":"success","request_id":"chippi-usage","response":{"rate_limits_available":false}}}""",
        ];
        var result = await ask.AskAsync("hi", CancellationToken.None);
        Assert.Equal(AskState.SignedOut, result.State);
        Assert.DoesNotContain(programs.Sent, s => s.Contains("\"type\":\"user\"", StringComparison.Ordinal)); // no model call signed out

        programs.Missing = true;
        Assert.Equal(AskState.NotFound, (await ask.AskAsync("hi", CancellationToken.None)).State);

        Assert.Equal(new AskResult(AskState.Ok, "done"), ClaudeAsk.Result("""{"type":"result","is_error":false,"result":"done"}"""));
        Assert.Equal(AskState.Failed, ClaudeAsk.Result("""{"type":"result","is_error":true,"result":"limit"}""")!.State);
        Assert.Null(ClaudeAsk.Result("""{"type":"assistant"}"""));
        using var line = System.Text.Json.JsonDocument.Parse(ClaudeAsk.UserLine("a \"b\""));
        Assert.Equal("user", line.RootElement.GetProperty("type").GetString());
        Assert.Equal("a \"b\"", line.RootElement.GetProperty("message").GetProperty("content").GetString());
    }

    private sealed class Programs : IAgentPrograms
    {
        public List<string> Lines { get; set; } = [];
        public List<string> Sent { get; } = [];
        public bool Missing { get; set; }

        public bool IsInstalled(AgentKind kind) => !Missing;

        public IAgentConversation? Start(AgentKind kind, IReadOnlyList<string> arguments, string workingDirectory) => Missing ? null : new Conversation(this);

        public bool IsOwn(int pid) => false;

        private sealed class Conversation(Programs programs) : IAgentConversation
        {
            private int _next;

            public Task SendAsync(string line, CancellationToken token)
            {
                programs.Sent.Add(line);
                return Task.CompletedTask;
            }

            public Task<string?> ReadLineAsync(CancellationToken token) =>
                Task.FromResult(_next < programs.Lines.Count ? programs.Lines[_next++] : null);

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}

/// <summary>Tap or hold from the shortcut's press and the hub's release, on a held timer: no keys, no time.</summary>
public sealed class AssistantTriggerTests
{
    private sealed class Fixture
    {
        public List<string> Did { get; } = [];
        public Action? Due { get; private set; }
        public TimeSpan? Delay { get; private set; }
        public Chippi.Features.MacDesktop.Assistant.AssistantRelease Input { get; }
        public Chippi.Features.MacDesktop.Assistant.AssistantTrigger Trigger { get; }
        public List<long> Releases { get; } = [];

        public Fixture()
        {
            Input = new(Releases.Add);
            Input.Configure(new Chippi.Core.Shortcuts.KeyShortcut(Chippi.Core.Shortcuts.ShortcutModifiers.Control | Chippi.Core.Shortcuts.ShortcutModifiers.Alt, 0x41));
            Trigger = new(() => Input.Current, (delay, due) => { Delay = delay; Due = due; return new Off(() => Due = null); },
                () => Did.Add("tap"), () => Did.Add("hold"), () => Did.Add("release"));
        }

        public void Key(uint vk, bool down) => Assert.False(Input.Key(new(vk, 0, down, false, false, false, 0)));

        public void Press()
        {
            Key(0xA2, true);
            Key(0xA4, true);
            Key(0x41, true);
        }

        public void ReleaseKey()
        {
            Key(0x41, false);
            foreach (long press in Releases.ToArray())
                Trigger.Released(press);
            Releases.Clear();
        }

        public void Fire() => Due?.Invoke();
    }

    private sealed class Off(Action off) : IDisposable
    {
        public void Dispose() => off();
    }

    [Fact]
    public void A_quick_tap_opens_typing()
    {
        var f = new Fixture();
        f.Press();
        f.Trigger.Pressed();
        Assert.Equal(Chippi.Features.MacDesktop.Assistant.AssistantRules.TapLimit, f.Delay);
        f.ReleaseKey();
        f.Fire(); // the timer was stopped
        Assert.Equal(["tap"], f.Did);
    }

    [Fact]
    public void A_tap_already_let_go_when_the_press_arrives_opens_typing()
    {
        var f = new Fixture();
        f.Press();
        f.Key(0x41, false);
        f.Trigger.Pressed();
        Assert.Equal(["tap"], f.Did);
    }

    [Fact]
    public void A_hold_listens_and_its_release_sends()
    {
        var f = new Fixture();
        f.Press();
        f.Trigger.Pressed();
        f.Fire();
        Assert.Equal(["hold"], f.Did);
        f.Key(0xA4, false); // a required modifier up ends the hold too
        foreach (long press in f.Releases)
            f.Trigger.Released(press);
        Assert.Equal(["hold", "release"], f.Did);
    }

    [Fact]
    public void An_older_release_never_ends_a_newer_hold_and_a_closed_notch_ignores_the_release()
    {
        var f = new Fixture();
        f.Press();
        f.Trigger.Pressed();
        f.Fire();
        f.Trigger.Released(1); // a stale press
        Assert.Equal(["hold"], f.Did);
        f.Trigger.Reset(); // Esc closed the notch
        f.ReleaseKey();
        Assert.Equal(["hold"], f.Did);
    }
}

/// <summary>The module's Assistant: its notch page, its command, and its shortcut and release watch held only while the shell is on.</summary>
public sealed class ShellAssistantTests
{
    private sealed class Hub : Chippi.Core.Input.IInputHub
    {
        public List<Chippi.Core.Input.IInputFilter> Filters { get; } = [];
        public bool Paused => false;
        public bool FullscreenInFront => false;
        public event Action? PauseChanged { add { } remove { } }

        public Chippi.Core.Input.IInputRegistration Add(Chippi.Core.Input.IInputFilter filter)
        {
            Filters.Add(filter);
            return new Registration(() => Filters.Remove(filter));
        }

        private sealed class Registration(Action off) : Chippi.Core.Input.IInputRegistration
        {
            public void Refresh() { }
            public void HoldModifiers(uint heldBy, ReadOnlySpan<ushort> modifiers) { }
            public void Mask() { }
            public void Dispose() => off();
        }
    }

    [Fact]
    public void The_shortcut_and_its_release_watch_follow_the_shell_and_the_page_is_reachable_by_key() => IconStyleTests.OnSta(() =>
    {
        var keys = new Chippi.Core.Shortcuts.KeyShortcut(Chippi.Core.Shortcuts.ShortcutModifiers.Control | Chippi.Core.Shortcuts.ShortcutModifiers.Alt, 0x4B);
        var registrar = new LaunchpadTests.Registrar();
        var hub = new Hub();
        var ui = new LaunchpadTests.Ui();
        var settings = new LaunchpadTests.MemorySettings { Value = new MacDesktopSettings { Style = DesktopStyle.Windows, MenuBar = false, Dock = false, AssistantShortcut = keys, ForceQuitShortcut = null } };
        var module = new MacDesktopModule(canTakeTaskbar: () => false);
        module.StartAsync(new ModuleContext(MacDesktopModule.Id, settings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            new Chippi.Core.Island.IslandActivityHub().CreatePublisher(MacDesktopModule.Id), ui)
        { Shortcuts = new Chippi.Core.Shortcuts.ShortcutService(registrar), Input = hub }, default).GetAwaiter().GetResult();
        try
        {
            var tile = Assert.Single(ui.Tiles, t => t.Key == ShellAssistant.Tile);
            Assert.False(tile.OnHome);
            Assert.True(tile.TakesKeyboard);
            Assert.Null(module.AssistantHost!.Held);
            Assert.Empty(hub.Filters);
            Assert.Empty(module.AssistantVoices()); // a dev profile never reads Windows' voices
            _ = new MacDesktopRows(module); // Settings › macOS shell builds, Assistant rows and all

            module.ApplyAsync(settings.Value with { Style = DesktopStyle.MacStyle }).GetAwaiter().GetResult();
            Assert.Equal(keys, module.AssistantHost.Held);
            Assert.IsType<AssistantRelease>(Assert.Single(hub.Filters));

            module.ApplyAsync(settings.Value with { Style = DesktopStyle.Windows }).GetAwaiter().GetResult();
            Assert.Null(module.AssistantHost.Held);
            Assert.Empty(hub.Filters);
            Assert.Equal(keys, settings.Value.AssistantShortcut); // still saved
        }
        finally { module.StopAsync(default).GetAwaiter().GetResult(); }
        Assert.Empty(hub.Filters);
    });
}
