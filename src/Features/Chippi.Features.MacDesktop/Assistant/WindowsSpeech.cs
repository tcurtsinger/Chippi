// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Text;
using Chippi.Core.Diagnostics;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechRecognition;
using Windows.Media.SpeechSynthesis;

namespace Chippi.Features.MacDesktop.Assistant;

/// <summary>
/// Windows' dictation (<c>Windows.Media.SpeechRecognition</c>), continuous until the shortcut's release. Free dictation needs Windows'
/// Online speech recognition on; with it off, or the microphone refused, it reports Off. No audio is kept. Words come on Windows' threads and
/// are posted to the UI thread. Opens the microphone, so only the real profile uses it; checked in the Sandbox.
/// </summary>
internal sealed class WindowsSpeechIn(Action<Action> post) : ISpeechIn
{
    // SPERR_SPEECH_PRIVACY_POLICY_NOT_ACCEPTED: Online speech recognition is off.
    private const int PrivacyOff = unchecked((int)0x80045509);

    private SpeechRecognizer? _recognizer;
    private readonly StringBuilder _final = new();
    private string _hypothesis = "";

    public async Task<SpeechStart> StartAsync(string? language, Action<string> heard)
    {
        Cancel();
        _final.Clear();
        _hypothesis = "";
        SpeechRecognizer recognizer;
        try
        {
            recognizer = language is { Length: > 0 } ? new SpeechRecognizer(new Windows.Globalization.Language(language)) : new SpeechRecognizer();
        }
        catch (Exception ex)
        {
            Log.Warn("Assistant: no speech recognizer", ex);
            return SpeechStart.Off;
        }
        _recognizer = recognizer;
        try
        {
            recognizer.Constraints.Add(new SpeechRecognitionTopicConstraint(SpeechRecognitionScenario.Dictation, "dictation"));
            var compiled = await recognizer.CompileConstraintsAsync();
            if (compiled.Status != SpeechRecognitionResultStatus.Success)
            {
                Log.Info($"Assistant: speech recognition unavailable ({compiled.Status})");
                Drop(recognizer);
                return SpeechStart.Off;
            }
            recognizer.HypothesisGenerated += (_, e) =>
            {
                string text = e.Hypothesis.Text;
                post(() =>
                {
                    if (_recognizer != recognizer)
                        return;
                    _hypothesis = text;
                    heard(Heard());
                });
            };
            recognizer.ContinuousRecognitionSession.ResultGenerated += (_, e) =>
            {
                string text = e.Result.Status == SpeechRecognitionResultStatus.Success ? e.Result.Text : "";
                post(() =>
                {
                    if (_recognizer != recognizer || text.Length == 0)
                        return;
                    _final.Append(text).Append(' ');
                    _hypothesis = "";
                    heard(Heard());
                });
            };
            await recognizer.ContinuousRecognitionSession.StartAsync();
            return _recognizer == recognizer ? SpeechStart.Ok : SpeechStart.Failed;
        }
        catch (Exception ex) when (ex.HResult == PrivacyOff || ex is UnauthorizedAccessException)
        {
            Log.Info($"Assistant: speech recognition off (0x{ex.HResult:X8})");
            Drop(recognizer);
            return SpeechStart.Off;
        }
        catch (Exception ex)
        {
            Log.Warn("Assistant: starting speech recognition failed", ex);
            Drop(recognizer);
            return SpeechStart.Failed;
        }
    }

    /// <summary>The languages Windows' dictation offers here, by tag and name.</summary>
    public static IReadOnlyList<(string? Tag, string Name)> Languages()
    {
        try { return [.. SpeechRecognizer.SupportedTopicLanguages.Select(l => ((string?)l.LanguageTag, l.DisplayName))]; }
        catch (Exception ex)
        {
            Log.Warn("Assistant: reading Windows' speech languages failed", ex);
            return [];
        }
    }

    private string Heard() => (_final.ToString() + _hypothesis).Trim();

    public async Task<string> StopAsync()
    {
        if (_recognizer is not { } recognizer)
            return Heard();
        try { await recognizer.ContinuousRecognitionSession.StopAsync(); }
        catch (Exception ex) { Log.Warn("Assistant: stopping speech recognition failed", ex); }
        // The last result is posted from Windows' thread as the session stops: let it land first.
        var landed = new TaskCompletionSource();
        post(() => landed.TrySetResult());
        await landed.Task;
        string heard = Heard();
        Drop(recognizer);
        return heard;
    }

    public void Cancel()
    {
        if (_recognizer is { } recognizer)
        {
            try { _ = recognizer.ContinuousRecognitionSession.CancelAsync(); }
            catch (Exception ex) { Log.Warn("Assistant: cancelling speech recognition failed", ex); }
            Drop(recognizer);
        }
    }

    private void Drop(SpeechRecognizer recognizer)
    {
        if (_recognizer == recognizer)
            _recognizer = null;
        try { recognizer.Dispose(); }
        catch (Exception ex) { Log.Warn("Assistant: releasing speech recognition failed", ex); }
    }
}

/// <summary>Windows' voice (<c>Windows.Media.SpeechSynthesis</c>) at the system volume; Stop ends it at once. Only the real profile uses it.</summary>
internal sealed class WindowsSpeechOut : ISpeechOut
{
    private MediaPlayer? _player;

    public IReadOnlyList<string> Voices
    {
        get
        {
            try { return [.. SpeechSynthesizer.AllVoices.Select(v => v.DisplayName)]; }
            catch (Exception ex)
            {
                Log.Warn("Assistant: reading Windows' voices failed", ex);
                return [];
            }
        }
    }

    public async Task SpeakAsync(string text, string? voice, CancellationToken token)
    {
        Stop();
        using var synthesizer = new SpeechSynthesizer();
        if (voice is { Length: > 0 } && SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.DisplayName == voice) is { } chosen)
            synthesizer.Voice = chosen;
        var stream = await synthesizer.SynthesizeTextToStreamAsync(text);
        token.ThrowIfCancellationRequested();
        var player = _player = new MediaPlayer { Source = MediaSource.CreateFromStream(stream, stream.ContentType) };
        var ended = new TaskCompletionSource();
        player.MediaEnded += (_, _) => ended.TrySetResult();
        player.MediaFailed += (_, e) => ended.TrySetException(new InvalidOperationException(e.ErrorMessage));
        using var cancel = token.Register(() => ended.TrySetCanceled(token));
        player.Play();
        try { await ended.Task; }
        finally
        {
            if (_player == player)
                Stop();
        }
    }

    public void Stop()
    {
        if (_player is not { } player)
            return;
        _player = null;
        try
        {
            player.Pause();
            player.Dispose();
        }
        catch (Exception ex) { Log.Warn("Assistant: stopping speech failed", ex); }
    }
}
