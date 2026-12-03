// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Clipboard;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Clipboard;

/// <summary>
/// <see cref="IClipboardHub"/> over an <see cref="IClipboardSystem"/> and an <see cref="IForeground"/>
/// (architecture §2 to §5). The privacy gate runs while the clipboard is held, before any content is
/// read; markers checked earlier only skip work. Logs never carry clipboard content.
/// </summary>
public sealed class ClipboardHub : IClipboardHub, IDisposable
{
    /// <summary>Apps often write a copy in several steps; read once the sequence number stops moving.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    /// <summary>After the first request for pasted data, how long before the previous copy goes back.</summary>
    public static readonly TimeSpan RestoreAfterRequest = TimeSpan.FromMilliseconds(300);

    /// <summary>When nothing asks for the pasted data, how long before the previous copy goes back (the spike's wait).</summary>
    public static readonly TimeSpan RestoreWithoutRequest = TimeSpan.FromMilliseconds(1500);

    public static readonly TimeSpan FrontTimeout = TimeSpan.FromMilliseconds(500);
    public static readonly TimeSpan ModifiersTimeout = TimeSpan.FromSeconds(1);

    /// <summary>How long a copy of the selection may take to arrive after Ctrl+C, looked for this often.</summary>
    public static readonly TimeSpan SelectionTimeout = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan SelectionPoll = TimeSpan.FromMilliseconds(15);
    private static readonly TimeSpan RestoreRetry = TimeSpan.FromMilliseconds(100);

    /// <summary>How long after giving up on a selection the hub still watches for a slow app's late copy.</summary>
    private static readonly TimeSpan LateCopyGrace = TimeSpan.FromMilliseconds(750); // short: a copy the owner makes himself soon after must not be mistaken for it

    private readonly IClipboardSystem _clipboard;
    private readonly IForeground _foreground;
    private readonly TimeProvider _time;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private readonly List<Lease> _leases = [];
    private readonly Queue<uint> _own = new();
    private int _writing; // own writes not yet in _own
    private int _borrowing; // a selection's copy, read and put back, that no listener gets
    private readonly SemaphoreSlim _pasting = new(1, 1);
    private ITimer? _settle;
    private Task _processing = Task.CompletedTask;
    private bool _disposed;

    /// <summary>The latest copy being read (tests wait on it).</summary>
    internal Task Processing => _processing;

    private Task _lateCopy = Task.CompletedTask;

    /// <summary>The latest watch for a selection's late copy (tests wait on it).</summary>
    internal Task LateCopy => _lateCopy;

    public ClipboardHub(IClipboardSystem clipboard, IForeground foreground, TimeProvider? time = null, ILogger? log = null)
    {
        _clipboard = clipboard;
        _foreground = foreground;
        _time = time ?? TimeProvider.System;
        _log = log ?? NullLogger.Instance;
        _clipboard.Changed += OnChanged;
    }

    public IDisposable Listen(Action<ClipCopy> copied, Func<string, bool>? skip = null)
    {
        var lease = new Lease(this, copied, skip);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _leases.Add(lease);
            _clipboard.Listening = true;
        }
        return lease;
    }

    public async Task<ClipRead> ReadAsync(CancellationToken cancel = default)
    {
        try
        {
            return await _clipboard.TransactAsync(session =>
            {
                uint seen = session.Sequence;
                var read = Read(session, out _, withCut: true);
                // A delayed-render read runs code in the source app: drop the read if the copy moved meanwhile.
                return session.Sequence == seen ? read with { Sequence = seen } : new ClipRead(ClipStatus.Busy);
            }, cancel).ConfigureAwait(false);
        }
        catch (ClipboardBusyException)
        {
            return new ClipRead(ClipStatus.Busy);
        }
    }

    public async Task<ClipStatus> WriteAsync(ClipContent content, CancellationToken cancel = default)
    {
        try
        {
            await WriteOwnAsync(session =>
            {
                session.Empty();
                Put(session, content);
                return true;
            }, cancel).ConfigureAwait(false);
            return ClipStatus.Ok;
        }
        catch (ClipboardBusyException)
        {
            return ClipStatus.Busy;
        }
    }

    public async Task<ClipStatus> WriteIfCurrentAsync(ClipContent content, uint sequence, CancellationToken cancel = default)
    {
        try
        {
            var (written, _) = await WriteOwnAsync(session =>
            {
                if (session.Sequence != sequence)
                    return false; // the owner copied something newer since
                session.Empty();
                Put(session, content);
                return true;
            }, cancel).ConfigureAwait(false);
            return written ? ClipStatus.Ok : ClipStatus.Empty;
        }
        catch (ClipboardBusyException)
        {
            return ClipStatus.Busy;
        }
    }

    public PasteTarget? CaptureTarget() => _foreground.Current();

    public Task<PasteOutcome> PasteAsync(ClipContent content, PasteTarget target, CancellationToken cancel = default) =>
        PasteCoreAsync(_ => content, ofCopy: false, target, cancel);

    public Task<PasteOutcome> PastePlainTextAsync(CancellationToken cancel = default) =>
        _foreground.Current() is { } target
            ? PasteCoreAsync(saved => saved.Text is { } text ? ClipContent.FromText(text) : null, ofCopy: true, target, cancel)
            : PlainWithoutTargetAsync(cancel);

    public void Beep() => _foreground.Beep();

    public async Task<string?> CopySelectionAsync(CancellationToken cancel = default)
    {
        await _pasting.WaitAsync(cancel).ConfigureAwait(false);
        lock (_gate)
            _borrowing++;
        try
        {
            if (_foreground.Current() is not { } target || !_foreground.CanSendInput(target))
                return null;
            Saved saved;
            uint before;
            try { (saved, before) = await _clipboard.TransactAsync(session => (Save(session), session.Sequence), cancel).ConfigureAwait(false); }
            catch (ClipboardBusyException) { return null; }
            await _foreground.WaitForModifiersReleasedAsync(ModifiersTimeout, cancel).ConfigureAwait(false);
            _foreground.SendCopy();
            var until = _time.GetUtcNow() + SelectionTimeout;
            try
            {
                while (_clipboard.Sequence == before)
                {
                    if (_time.GetUtcNow() >= until)
                    {
                        // Nothing was selected, or the app doesn't copy on Ctrl+C: or it is only slow.
                        WatchForLateCopy(saved, before);
                        return null;
                    }
                    await Task.Delay(SelectionPoll, _time, cancel).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                WatchForLateCopy(saved, before); // Ctrl+C is already sent
                throw;
            }
            // From here the copy is the selection's: no listener gets it, even if reading it or putting the previous
            // copy back fails (another app holding the clipboard).
            uint arrived = _clipboard.Sequence;
            NoteOwn(arrived);
            (string? Text, uint Sequence) copied;
            try
            {
                copied = await _clipboard.TransactAsync(session =>
                {
                    string? text = null;
                    if (session.IsAvailable(ClipFormat.UnicodeText) && session.SizeOf(ClipFormat.UnicodeText) <= ClipLimits.TextRawBytes)
                        text = ClipCodec.DecodeText(session.Get(ClipFormat.UnicodeText) ?? [], out _);
                    return (string.IsNullOrWhiteSpace(text) ? null : text, session.Sequence);
                }, cancel).ConfigureAwait(false);
            }
            catch (ClipboardBusyException)
            {
                await RestoreAsync(saved, arrived, cancel).ConfigureAwait(false);
                return null;
            }
            if (copied.Sequence != arrived)
                NoteOwn(copied.Sequence);
            await RestoreAsync(saved, copied.Sequence, cancel).ConfigureAwait(false);
            return copied.Text;
        }
        finally
        {
            lock (_gate)
                _borrowing--;
            _pasting.Release();
        }
    }

    /// <summary>
    /// Ctrl+C went out but no copy came in time. For a little longer, a copy that arrives is still the
    /// selection's: no listener gets it, and the previous copy goes back.
    /// </summary>
    private void WatchForLateCopy(Saved saved, uint before)
    {
        lock (_gate)
            _borrowing++;
        _lateCopy = Task.Run(async () =>
        {
            try
            {
                var until = _time.GetUtcNow() + LateCopyGrace;
                while (_clipboard.Sequence == before && _time.GetUtcNow() < until)
                    await Task.Delay(SelectionPoll, _time).ConfigureAwait(false);
                for (int attempt = 0; attempt < 3 && _clipboard.Sequence != before; attempt++)
                {
                    uint arrived = _clipboard.Sequence;
                    NoteOwn(arrived);
                    if (await RestoreAsync(saved, arrived, CancellationToken.None).ConfigureAwait(false))
                        break;
                    before = arrived; // the app was still writing: look again
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log.LogInformation(ex, "Late selection copy not handled");
            }
            finally
            {
                lock (_gate)
                    _borrowing--;
            }
        });
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
                return;
            _disposed = true;
            _leases.Clear();
            _settle?.Dispose();
            _clipboard.Listening = false;
        }
        _clipboard.Changed -= OnChanged;
    }

    // ---- Listening ----

    private void OnChanged()
    {
        lock (_gate)
        {
            if (_disposed || _leases.Count == 0)
                return;
            _settle ??= _time.CreateTimer(_ => _processing = Task.Run(ProcessAsync), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _settle.Change(Settle, Timeout.InfiniteTimeSpan);
        }
    }

    private async Task ProcessAsync()
    {
        uint seen;
        Lease[] leases;
        lock (_gate)
        {
            if (_disposed)
                return;
            // An own write between its close and being noted would read as someone else's copy: look again after. A
            // selection's copy is put back before anyone hears of it.
            if (_writing > 0 || _borrowing > 0)
            {
                _settle?.Change(Settle, Timeout.InfiniteTimeSpan);
                return;
            }
            seen = _clipboard.Sequence;
            if (_own.Contains(seen))
                return;
            leases = [.. _leases];
        }
        // Early exits only; the real gate is inside the transaction.
        if (leases.Length == 0 || _clipboard.IsAvailable(ClipFormat.Exclude) || _clipboard.IsAvailable(ClipFormat.ViewerIgnore))
            return;
        ClipCopy? copy;
        Lease[] wanted;
        try
        {
            (copy, wanted) = await _clipboard.TransactAsync<(ClipCopy?, Lease[])>(session =>
            {
                if (session.Sequence != seen)
                    return (null, []);
                string? owner = session.OwnerPath();
                Lease[] wanting = owner is null ? leases : [.. leases.Where(l => l.Skip?.Invoke(owner) != true)];
                if (wanting.Length == 0)
                    return (null, wanting);
                var read = Read(session, out var limit);
                // A delayed-render read runs code in the source app: drop the read if the copy moved meanwhile.
                if (session.Sequence != seen || read.Status is not (ClipStatus.Ok or ClipStatus.TooLarge))
                    return (null, wanting);
                return (new ClipCopy(seen, _time.GetUtcNow(), read.Content, read.Privacy, limit), wanting);
            }).ConfigureAwait(false);
        }
        catch (ClipboardBusyException)
        {
            _log.LogInformation("Clipboard busy; copy {Sequence} not read", seen);
            return;
        }
        catch (Exception ex)
        {
            _log.LogWarning("Reading copy {Sequence} failed: {Error}", seen, ex.GetType().Name);
            return;
        }
        if (copy is null)
            return;
        foreach (var lease in wanted)
        {
            lock (_gate)
            {
                if (!_leases.Contains(lease))
                    continue;
            }
            try
            {
                lease.Copied(copy);
            }
            catch (Exception ex)
            {
                _log.LogError("A clipboard listener failed: {Error}", ex.GetType().Name);
            }
        }
    }

    private void Release(Lease lease)
    {
        lock (_gate)
        {
            if (!_leases.Remove(lease) || _leases.Count > 0 || _disposed)
                return;
            _settle?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _clipboard.Listening = false;
        }
    }

    private sealed class Lease(ClipboardHub owner, Action<ClipCopy> copied, Func<string, bool>? skip) : IDisposable
    {
        public Action<ClipCopy> Copied { get; } = copied;

        public Func<string, bool>? Skip { get; } = skip;

        public void Dispose() => owner.Release(this);
    }

    // ---- The gate and the reader ----

    /// <summary>Must run inside a transaction. Markers first; no content format is touched for a private copy.</summary>
    internal static ClipRead Read(IClipboardSession session, out ClipLimit limit, bool withCut = false)
    {
        limit = ClipLimit.None;
        if (session.IsAvailable(ClipFormat.Exclude) || session.IsAvailable(ClipFormat.ViewerIgnore))
            return new ClipRead(ClipStatus.Private);
        var privacy = session.IsAvailable(ClipFormat.History) && !ClipCodec.HistoryAllowed(session.Get(ClipFormat.History))
            ? ClipPrivacy.NoHistory
            : ClipPrivacy.None;

        if (session.IsAvailable(ClipFormat.Files) && ClipCodec.DecodeFiles(session.Get(ClipFormat.Files) ?? []) is { Count: > 0 } files)
        {
            if (files.Count > ClipLimits.Files)
                return TooLarge(ClipLimit.Files, privacy, out limit);
            // Only a paste asks whether the files were cut: a copy a listener keeps (history) never moves anything later.
            // A DWORD: a bigger allocation isn't read at all, and isn't a cut.
            bool cut = withCut && session.IsAvailable(ClipFormat.DropEffect)
                && session.SizeOf(ClipFormat.DropEffect) is >= 4 and <= ClipCodec.DropEffectBytes
                && ClipCodec.IsMove(session.Get(ClipFormat.DropEffect));
            return new ClipRead(ClipStatus.Ok, ClipContent.FromFiles(files) with { Cut = cut }, privacy);
        }
        ClipRead? text = null;
        // Document apps offer a bitmap preview alongside their editable text.
        if (session.IsAvailable(ClipFormat.Html) || session.IsAvailable(ClipFormat.Rtf))
        {
            text = ReadText(session, privacy, out limit);
            if (text.Status != ClipStatus.Empty) return text;
        }
        foreach (var format in new[] { ClipFormat.DibV5, ClipFormat.Dib })
        {
            if (!session.IsAvailable(format) || session.Get(format) is not { } dib || !ClipCodec.TryDibSize(dib, out int w, out int h))
                continue;
            if ((long)w * h > ClipLimits.ImagePixels)
                return TooLarge(ClipLimit.ImagePixels, privacy, out limit);
            if (ClipCodec.DecodeDib(dib) is { } image)
                return new ClipRead(ClipStatus.Ok, ClipContent.FromImage(image), privacy);
        }
        return text ?? ReadText(session, privacy, out limit);
    }

    private static ClipRead ReadText(IClipboardSession session, ClipPrivacy privacy, out ClipLimit limit)
    {
        limit = ClipLimit.None;
        if (session.IsAvailable(ClipFormat.UnicodeText))
        {
            if (session.SizeOf(ClipFormat.UnicodeText) > ClipLimits.TextRawBytes)
                return TooLarge(ClipLimit.Text, privacy, out limit);
            var text = ClipCodec.DecodeText(session.Get(ClipFormat.UnicodeText) ?? [], out bool tooLarge);
            if (tooLarge)
                return TooLarge(ClipLimit.Text, privacy, out limit);
            if (!string.IsNullOrEmpty(text))
                return new ClipRead(ClipStatus.Ok, ClipContent.FromText(text), privacy);
        }
        return new ClipRead(ClipStatus.Empty, Privacy: privacy);
    }

    private static ClipRead TooLarge(ClipLimit which, ClipPrivacy privacy, out ClipLimit limit)
    {
        limit = which;
        return new ClipRead(ClipStatus.TooLarge, Privacy: privacy, Limit: which);
    }

    private static void Put(IClipboardSession session, ClipContent content)
    {
        if (content.Files is { Count: > 0 } files)
        {
            session.Set(ClipFormat.Files, ClipCodec.EncodeFiles(files));
            session.Set(ClipFormat.DropEffect, content.Cut ? ClipCodec.MoveEffect : ClipCodec.CopyEffect);
        }
        if (content.Image is { } image)
            session.Set(ClipFormat.Dib, ClipCodec.EncodeDib(image));
        if (!string.IsNullOrEmpty(content.Text))
            session.Set(ClipFormat.UnicodeText, ClipCodec.EncodeText(content.Text));
    }

    /// <summary>
    /// A write of Chippi's own, noted by the sequence number the clipboard reported for it, never one
    /// sampled later: another copy can land meanwhile. The listener holds off until it's noted.
    /// </summary>
    private async Task<(T Result, uint Sequence)> WriteOwnAsync<T>(Func<IClipboardSession, T> work, CancellationToken cancel)
    {
        lock (_gate)
            _writing++;
        try
        {
            var written = await _clipboard.WriteAsync(work, cancel).ConfigureAwait(false);
            if (written.Sequence != 0)
                NoteOwn(written.Sequence);
            return written;
        }
        finally
        {
            lock (_gate)
                _writing--;
        }
    }

    /// <summary>A copy no listener gets: one of Chippi's own writes, or a selection's copy (whether or not it was put back).</summary>
    private void NoteOwn(uint sequence)
    {
        lock (_gate)
        {
            _own.Enqueue(sequence);
            while (_own.Count > 8)
                _own.Dequeue();
        }
    }

    // ---- Pasting ----

    /// <summary>What a copy tells other clipboard managers; a plain-text copy of it says the same.</summary>
    private static readonly string[] Markers = [ClipFormat.Exclude, ClipFormat.ViewerIgnore, ClipFormat.History, ClipFormat.Cloud];

    private static readonly (string, byte[])[] Excluded = [(ClipFormat.Exclude, ClipCodec.Dword(0))];

    /// <summary>The previous copy, kept to put back: every plain-memory format, its markers included.</summary>
    private sealed record Saved(IReadOnlyList<(string Format, byte[] Data)> Formats, string? Text, IReadOnlyList<(string Format, byte[] Data)> Markers);

    private static Saved Save(IClipboardSession session)
    {
        var formats = new List<(string, byte[])>();
        foreach (var format in session.Formats())
            if (session.Get(format) is { } data)
                formats.Add((format, data));
        var markers = new List<(string, byte[])>();
        foreach (var marker in Markers)
            if (session.IsAvailable(marker))
                markers.Add((marker, session.Get(marker) ?? ClipCodec.Dword(0)));
        string? text = null;
        if (session.IsAvailable(ClipFormat.UnicodeText) && session.SizeOf(ClipFormat.UnicodeText) <= ClipLimits.TextRawBytes)
            text = ClipCodec.DecodeText(session.Get(ClipFormat.UnicodeText) ?? [], out _);
        return new Saved(formats, string.IsNullOrEmpty(text) ? null : text, markers);
    }

    /// <summary>Plain paste with nothing in front: the plain text, alone, becomes the copy.</summary>
    private async Task<PasteOutcome> PlainWithoutTargetAsync(CancellationToken cancel)
    {
        try
        {
            var (wrote, _) = await WriteOwnAsync(session =>
            {
                var saved = Save(session);
                if (saved.Text is null)
                    return false;
                session.Empty();
                PutPlain(session, saved.Text, saved.Markers, delayed: null);
                return true;
            }, cancel).ConfigureAwait(false);
            return wrote ? PasteOutcome.Copied : PasteOutcome.NoText;
        }
        catch (ClipboardBusyException)
        {
            return PasteOutcome.Busy;
        }
    }

    /// <param name="ofCopy">The content is the current copy converted (plain paste), so it keeps that copy's markers.</param>
    private async Task<PasteOutcome> PasteCoreAsync(Func<Saved, ClipContent?> choose, bool ofCopy, PasteTarget target, CancellationToken cancel)
    {
        await _pasting.WaitAsync(cancel).ConfigureAwait(false);
        try
        {
            var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool canSend = _foreground.IsAlive(target) && _foreground.CanSendInput(target);
            Saved saved;
            ClipContent? content;
            uint ours;
            IReadOnlyList<(string, byte[])> markers = [];
            try
            {
                ((saved, content), ours) = await WriteOwnAsync(session =>
                {
                    var previous = Save(session);
                    var chosen = choose(previous);
                    if (chosen is null || chosen.IsEmpty)
                        return (previous, (ClipContent?)null);
                    if (ofCopy)
                        markers = previous.Markers;
                    session.Empty();
                    // Not sending keys: the content simply becomes the copy, with the markers it had.
                    if (!canSend)
                    {
                        Put(session, chosen, markers);
                        return (previous, chosen);
                    }
                    // Marked so no clipboard manager (Chippi's own listener included) records the temporary copy.
                    if (IsText(chosen))
                        PutPlain(session, chosen.Text!, [.. markers, .. Excluded], delayed: () => requested.TrySetResult());
                    else
                        Put(session, chosen, [.. markers, .. Excluded]);
                    return (previous, chosen);
                }, cancel).ConfigureAwait(false);
            }
            catch (ClipboardBusyException)
            {
                return PasteOutcome.Busy;
            }
            if (content is null)
                return PasteOutcome.NoText;
            if (!canSend)
                return PasteOutcome.Copied;
            try
            {
                if (!await _foreground.BringToFrontAsync(target, FrontTimeout, cancel).ConfigureAwait(false))
                {
                    // The target is gone or wouldn't come forward: leave the content as the copy, without the temporary marker.
                    await LeaveAsCopyAsync(content, ours, markers, cancel).ConfigureAwait(false);
                    return PasteOutcome.Copied;
                }
                await _foreground.WaitForModifiersReleasedAsync(ModifiersTimeout, cancel).ConfigureAwait(false);
                _foreground.SendPaste();
                // Restore timing is a heuristic: the first data request may come from another reader, and
                // a slow target can read after the restore (architecture section 5).
                var waitForRequest = Task.Delay(RestoreWithoutRequest, _time, cancel);
                if (await Task.WhenAny(requested.Task, waitForRequest).ConfigureAwait(false) == requested.Task)
                    await Task.Delay(RestoreAfterRequest, _time, cancel).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // A cancel or a failure after the swap: the previous copy still goes back, whatever the token says.
                await RestoreWithRetryAsync(saved, ours).ConfigureAwait(false);
                throw;
            }
            // A cancel during the wait above doesn't throw, so this restore must not take the token either.
            await RestoreWithRetryAsync(saved, ours).ConfigureAwait(false);
            return PasteOutcome.Sent;
        }
        finally
        {
            _pasting.Release();
        }
    }

    private static bool IsText(ClipContent content) => content.Text is not null && content.Files is null && content.Image is null;

    private static void Put(IClipboardSession session, ClipContent content, IReadOnlyList<(string Format, byte[] Data)> markers)
    {
        if (IsText(content))
            PutPlain(session, content.Text!, markers, delayed: null);
        else
        {
            Put(session, content);
            foreach (var (format, data) in markers)
                session.Set(format, data);
        }
    }

    private static void PutPlain(IClipboardSession session, string text, IReadOnlyList<(string Format, byte[] Data)> markers, Action? delayed)
    {
        if (delayed is null)
            session.Set(ClipFormat.UnicodeText, ClipCodec.EncodeText(text));
        else
            session.SetDelayed(ClipFormat.UnicodeText, () => ClipCodec.EncodeText(text), delayed);
        foreach (var (format, data) in markers)
            session.Set(format, data);
    }

    private async Task LeaveAsCopyAsync(ClipContent content, uint ours, IReadOnlyList<(string, byte[])> markers, CancellationToken cancel)
    {
        try
        {
            await WriteOwnAsync(session =>
            {
                if (session.Sequence != ours)
                    return false;
                session.Empty();
                Put(session, content, markers);
                return true;
            }, cancel).ConfigureAwait(false);
        }
        catch (ClipboardBusyException)
        {
            _log.LogInformation("Clipboard busy; paste content left marked");
        }
    }

    /// <summary>Puts the previous copy back, comparing and writing in one open block so a newer copy is never overwritten.</summary>
    /// <returns>False when a newer copy was there (left alone) or the clipboard stayed busy.</returns>
    private async Task<bool> RestoreAsync(Saved saved, uint ours, CancellationToken cancel)
    {
        try
        {
            var (restored, _) = await WriteOwnAsync(session =>
            {
                if (session.Sequence != ours)
                    return false;
                session.Empty();
                foreach (var (format, data) in saved.Formats)
                    session.Set(format, data);
                return true;
            }, cancel).ConfigureAwait(false);
            return restored;
        }
        catch (ClipboardBusyException)
        {
            _log.LogInformation("Clipboard busy; previous copy not restored");
            return false;
        }
    }

    /// <summary>The restore after a failed paste: not cancellable, and once more if the clipboard was busy.</summary>
    private async Task RestoreWithRetryAsync(Saved saved, uint ours)
    {
        try
        {
            if (await RestoreAsync(saved, ours, CancellationToken.None).ConfigureAwait(false))
                return;
            if (_clipboard.Sequence != ours)
                return; // a newer copy: not ours to replace
            await Task.Delay(RestoreRetry, _time).ConfigureAwait(false);
            await RestoreAsync(saved, ours, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.LogInformation(ex, "Previous copy not restored after a failed paste");
        }
    }
}
