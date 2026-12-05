// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;

namespace Chippi.Features.MacDesktop.Assistant;

public enum AssistantState { Closed, Typing, Listening, Thinking, Action, Done, Answer, SignedOut, Missing, SpeechOff, Failed }

public enum SpeechStart { Ok, Off, Failed }

/// <summary>Windows' dictation, or a stand-in: tests and dev profiles never open the microphone.</summary>
public interface ISpeechIn
{
    /// <summary>Starts listening in <paramref name="language"/> (null: Windows'); <paramref name="heard"/> gets the words so far as they change.</summary>
    Task<SpeechStart> StartAsync(string? language, Action<string> heard);

    /// <summary>Stops and returns everything heard.</summary>
    Task<string> StopAsync();

    /// <summary>Stops and forgets.</summary>
    void Cancel();
}

/// <summary>Windows' voice, or a stand-in: tests and dev profiles never play sound.</summary>
public interface ISpeechOut
{
    IReadOnlyList<string> Voices { get; }

    Task SpeakAsync(string text, string? voice, CancellationToken token);

    void Stop();
}

public sealed class QuietSpeechIn : ISpeechIn
{
    public Task<SpeechStart> StartAsync(string? language, Action<string> heard) => Task.FromResult(SpeechStart.Off);

    public Task<string> StopAsync() => Task.FromResult("");

    public void Cancel() { }
}

public sealed class QuietSpeechOut : ISpeechOut
{
    public IReadOnlyList<string> Voices => [];

    public Task SpeakAsync(string text, string? voice, CancellationToken token) => Task.CompletedTask;

    public void Stop() { }
}

/// <summary>What the assistant may use, from Settings › macOS shell › Assistant.</summary>
public sealed record AssistantOptions(bool Actions = true, bool SpeakAnswers = true, string? Voice = null, string? Language = null);

/// <summary>Where the assistant's questions and actions go: Claude, the features' commands, this PC's readout and the speech in and out.</summary>
public sealed class AssistantSources
{
    public required IClaudeAsk Claude { get; init; }
    public required Func<IReadOnlyList<ChippiCommand>> Commands { get; init; }
    public Func<string, IReadOnlyList<ChippiCommand>> Search { get; init; } = _ => [];

    /// <summary>Value rows offered whatever the question's words: the audio outputs (Search's rows for "output").</summary>
    public Func<IReadOnlyList<ChippiCommand>> Values { get; init; } = () => [];
    public required Func<AssistantReadout> Readout { get; init; }
    public ISpeechIn SpeechIn { get; init; } = new QuietSpeechIn();
    public ISpeechOut SpeechOut { get; init; } = new QuietSpeechOut();
    public Func<AssistantOptions> Options { get; init; } = () => new();
}

/// <summary>
/// The assistant's conversation, from the shortcut's press to the notch closing: listening or typing, thinking, an answer or an action card,
/// the action's one-line result. Only the newest question's answer lands; closing cancels it, stops speech and forgets the turns. Pure over
/// its sources and tested.
/// </summary>
public sealed class AssistantModel(AssistantSources sources)
{
    private readonly List<AssistantTurn> _turns = [];
    private CancellationTokenSource? _asking;
    private CancellationTokenSource? _speaking;
    private long _listen;
    private long _conversation;

    public event Action? Changed;

    public AssistantState State { get; private set; } = AssistantState.Closed;

    /// <summary>What was asked: the words heard so far while listening, then the question.</summary>
    public string Question { get; private set; } = "";

    /// <summary>The answer's words, a refusal or "… failed".</summary>
    public string Answer { get; private set; } = "";

    /// <summary>The action Claude proposed, while its card shows.</summary>
    public ChippiCommand? Proposed { get; private set; }

    /// <summary>The one-line result after the action ran ("Output: Headphones").</summary>
    public string Done { get; private set; } = "";

    /// <summary>The question was spoken, so the answer is spoken too (unless Speak answers is Never).</summary>
    public bool Spoken { get; private set; }

    /// <summary>"Spoken reply" while listening: the answer will be spoken.</summary>
    public bool WillSpeak => sources.Options().SpeakAnswers;

    public IReadOnlyList<AssistantTurn> Turns => _turns;

    /// <summary>A tap: the notch opens for typing.</summary>
    public void StartTyping()
    {
        Stop();
        Question = "";
        Set(AssistantState.Typing);
    }

    /// <summary>A hold: listens until <see cref="ReleaseAsync"/>. With Windows' speech off, says so; typing still works.</summary>
    public async Task StartListeningAsync()
    {
        Stop();
        long listen = ++_listen;
        Question = "";
        Set(AssistantState.Listening);
        SpeechStart start;
        try { start = await sources.SpeechIn.StartAsync(sources.Options().Language, heard => { if (listen == _listen && State == AssistantState.Listening) { Question = heard; Changed?.Invoke(); } }); }
        catch (Exception ex)
        {
            Log.Warn("Assistant: speech recognition failed to start", ex);
            start = SpeechStart.Failed;
        }
        if (listen != _listen || State != AssistantState.Listening)
            return;
        if (start == SpeechStart.Off)
            Set(AssistantState.SpeechOff);
        else if (start == SpeechStart.Failed)
            Fail("Listening failed");
    }

    /// <summary>The shortcut's release: asks what was heard. Nothing heard opens typing.</summary>
    public async Task ReleaseAsync()
    {
        if (State != AssistantState.Listening)
            return;
        long listen = _listen;
        string heard;
        try { heard = await sources.SpeechIn.StopAsync(); }
        catch (Exception ex)
        {
            Log.Warn("Assistant: speech recognition failed to stop", ex);
            heard = Question;
        }
        if (listen != _listen || State != AssistantState.Listening)
            return;
        if (string.IsNullOrWhiteSpace(heard))
            heard = Question;
        if (string.IsNullOrWhiteSpace(heard))
        {
            Set(AssistantState.Typing);
            return;
        }
        await AskAsync(heard, spoken: true);
    }

    /// <summary>Asks Claude. Signed out, not installed or failed each show their own state.</summary>
    public async Task AskAsync(string question, bool spoken = false)
    {
        question = question.Trim();
        if (question.Length == 0)
            return;
        Stop();
        var asking = _asking = new CancellationTokenSource();
        Question = question;
        Spoken = spoken;
        Proposed = null;
        Answer = Done = "";
        Set(AssistantState.Thinking);

        var options = sources.Options();
        IReadOnlyList<ChippiCommand> allowed = [];
        AskResult result;
        try
        {
            if (options.Actions)
                allowed = AssistantRules.Allowed([.. sources.Commands(), .. sources.Values(), .. sources.Search(question)]);
            string prompt = AssistantRules.Prompt(question, _turns, sources.Readout(), allowed);
            result = await sources.Claude.AskAsync(prompt, asking.Token);
        }
        catch (OperationCanceledException) when (asking.IsCancellationRequested) { return; }
        catch (Exception ex)
        {
            Log.Warn("Assistant: asking Claude failed", ex);
            result = new(AskState.Failed, Error: ex.Message);
        }
        if (asking != _asking || asking.IsCancellationRequested)
            return;
        switch (result.State)
        {
            case AskState.NotFound:
                Set(AssistantState.Missing);
                return;
            case AskState.SignedOut:
                Set(AssistantState.SignedOut);
                return;
            case AskState.Failed:
                Log.Info($"Assistant: Claude failed ({result.Error})");
                Fail("Answer failed");
                return;
        }
        var reply = AssistantRules.Read(result.Answer, allowed);
        Answer = reply.Say;
        // Actions may have been turned off while Claude answered: then the words alone.
        if (reply.Action is { } key && sources.Options().Actions && allowed.FirstOrDefault(a => a.Key == key) is { } command && AssistantRules.Eligible(command))
        {
            Proposed = command;
            Done = reply.Done ?? command.Name;
            Remember(question, reply.Say.Length > 0 ? reply.Say : AssistantRules.Question(command));
            Set(AssistantState.Action);
            return;
        }
        if (Answer.Length == 0)
        {
            Fail("Answer failed");
            return;
        }
        Remember(question, Answer);
        Set(AssistantState.Answer);
        Speak(Answer);
    }

    /// <summary>The card's verb: runs the command's own <c>Run</c>, then shows its result in one line.</summary>
    public async Task ConfirmAsync()
    {
        if (State != AssistantState.Action || Proposed is not { } command)
            return;
        Proposed = null;
        // Checked again as it runs: Actions turned off while the card showed runs nothing.
        if (!sources.Options().Actions || !AssistantRules.Eligible(command))
        {
            Done = "";
            Fail($"{AssistantRules.Verb(command)} unavailable");
            return;
        }
        long conversation = _conversation;
        Set(AssistantState.Thinking);
        Exception? failed = null;
        try { await command.Run(); }
        catch (Exception ex) { failed = ex; }
        // Its result belongs to the conversation that confirmed it: closed, or a newer question since, and it changes nothing.
        if (conversation != _conversation)
        {
            if (failed is not null)
                Log.Warn($"Assistant: {command.Key} failed after its conversation ended", failed);
            return;
        }
        if (failed is not null)
        {
            Log.Warn($"Assistant: {command.Key} failed", failed);
            Fail($"{AssistantRules.Verb(command)} failed");
            return;
        }
        Set(AssistantState.Done);
        Speak(Done);
    }

    /// <summary>The card's Cancel: nothing runs; the answer's words stay.</summary>
    public void Cancel()
    {
        if (State != AssistantState.Action)
            return;
        Proposed = null;
        Done = "";
        if (Answer.Length == 0)
            Answer = "Cancelled";
        Set(AssistantState.Answer);
    }

    /// <summary>Esc, a press outside or the notch closing: stops everything and forgets the conversation.</summary>
    public void Close()
    {
        Stop();
        _turns.Clear();
        Question = Answer = Done = "";
        Proposed = null;
        Spoken = false;
        Set(AssistantState.Closed);
    }

    /// <summary>Stops speech, both ways, and whatever was being asked.</summary>
    private void Stop()
    {
        _listen++;
        _conversation++;
        try { sources.SpeechIn.Cancel(); } catch (Exception ex) { Log.Warn("Assistant: stopping speech recognition failed", ex); }
        _speaking?.Cancel();
        _speaking = null;
        try { sources.SpeechOut.Stop(); } catch (Exception ex) { Log.Warn("Assistant: stopping speech failed", ex); }
        _asking?.Cancel();
        _asking = null;
    }

    private void Speak(string text)
    {
        var options = sources.Options();
        if (!Spoken || !options.SpeakAnswers || text.Length == 0)
            return;
        var speaking = _speaking = new CancellationTokenSource();
        _ = SpeakAsync();

        async Task SpeakAsync()
        {
            try { await sources.SpeechOut.SpeakAsync(text, options.Voice, speaking.Token); }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn("Assistant: speaking failed", ex); }
        }
    }

    private void Remember(string question, string answer)
    {
        _turns.Add(new(question, answer));
        if (_turns.Count > AssistantRules.Turns)
            _turns.RemoveAt(0);
    }

    private void Fail(string text)
    {
        Answer = text;
        Set(AssistantState.Failed);
    }

    private void Set(AssistantState state)
    {
        State = state;
        Changed?.Invoke();
    }
}
