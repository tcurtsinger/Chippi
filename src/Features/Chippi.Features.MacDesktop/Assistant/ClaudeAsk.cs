// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Text.Json;
using Chippi.Features.AgentUsage;
using Chippi.Features.AgentUsage.Readers;

namespace Chippi.Features.MacDesktop.Assistant;

public enum AskState { Ok, NotFound, SignedOut, Failed }

public sealed record AskResult(AskState State, string? Answer = null, string? Error = null);

/// <summary>Claude, as the assistant asks it: one question per run. Tests use a fake; only the app's real runner starts <c>claude</c>.</summary>
public interface IClaudeAsk
{
    Task<AskResult> AskAsync(string prompt, CancellationToken token);
}

/// <summary>
/// Asks the owner's own <c>claude</c>: started for one question in a folder of the assistant's own, with no tools, MCP servers, settings or
/// hooks (Agents' <see cref="ClaudeLimits.Arguments"/>), so it can only answer. It checks the sign-in first on the same run, as Agents does,
/// so no model call is spent while signed out; then sends the question and reads the result.
/// </summary>
internal sealed class ClaudeAsk(IAgentPrograms programs, string folder, TimeProvider? time = null) : IClaudeAsk
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public static IClaudeAsk Windows(string dataFolder) => new ClaudeAsk(new WindowsAgentPrograms(), Path.Combine(dataFolder, "assistant"));

    public async Task<AskResult> AskAsync(string prompt, CancellationToken token)
    {
        using var timeout = new CancellationTokenSource(Timeout, _time);
        using var both = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        try
        {
            Directory.CreateDirectory(folder); // empty: nothing for it to read
            await using var claude = programs.Start(AgentKind.Claude, ClaudeLimits.Arguments, folder);
            if (claude is null)
                return new(AskState.NotFound);
            var check = await ClaudeLimits.CheckAsync(claude, _time.GetUtcNow(), both.Token).ConfigureAwait(false);
            if (check.State == CheckState.SignedOut)
                return new(AskState.SignedOut, Error: check.Error);
            if (check.State != CheckState.Ok)
                return new(AskState.Failed, Error: check.Error ?? check.State.ToString());
            await claude.SendAsync(UserLine(prompt), both.Token).ConfigureAwait(false);
            while (await claude.ReadLineAsync(both.Token).ConfigureAwait(false) is { } line)
                if (Result(line) is { } result)
                    return result;
            return new(AskState.Failed, Error: "no result");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return new(AskState.Failed, Error: "timed out");
        }
    }

    internal static string UserLine(string prompt) =>
        JsonSerializer.Serialize(new { type = "user", message = new { role = "user", content = prompt } });

    /// <summary>The run's <c>result</c> line: its text, or why it failed. Null for every other line.</summary>
    internal static AskResult? Result(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) || type.GetString() != "result")
                return null;
            bool error = root.TryGetProperty("is_error", out var flag) && flag.ValueKind == JsonValueKind.True;
            string? text = root.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.String ? result.GetString() : null;
            return error || text is null ? new(AskState.Failed, Error: text ?? "error") : new(AskState.Ok, text);
        }
        catch (JsonException) { return null; }
    }
}
