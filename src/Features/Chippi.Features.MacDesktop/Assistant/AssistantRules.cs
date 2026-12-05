// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Text;
using System.Text.Json;
using Chippi.Core.Modules;

namespace Chippi.Features.MacDesktop.Assistant;

/// <summary>One question and what came back, kept until the notch closes.</summary>
public sealed record AssistantTurn(string Question, string Answer);

/// <summary>What Claude answered: words to show, and at most one Chippi action key with its one-line result.</summary>
public sealed record AssistantReply(string Say, string? Action, string? Done);

/// <summary>A short look at this PC that goes with each question, so Claude can answer about it without reading files.</summary>
public sealed record AssistantReadout(DateTimeOffset Now, TimeZoneInfo Zone, IReadOnlyList<string> Drives, IReadOnlyList<string> Outputs, string? DefaultOutput, string? Playing);

/// <summary>The assistant's pure parts: which actions it may offer, what goes to Claude and how its answer is read. Tested.</summary>
public static class AssistantRules
{
    /// <summary>The last turns sent along as context.</summary>
    public const int Turns = 5;

    /// <summary>A tap shorter than this opens typing; a longer hold listens.</summary>
    public static readonly TimeSpan TapLimit = TimeSpan.FromMilliseconds(300);

    // Nothing the assistant offers deletes, installs, ends or sends: a command named with one of these words is never offered.
    private static readonly string[] Never =
    [
        "delete", "remove", "empty", "clean", "clear", "erase", "wipe", "uninstall", "install", "update", "end ", "kill", "quit", "close",
        "shut down", "shutdown", "restart", "sign out", "log off", "send", "share", "email", "format", "eject", "lock", "sleep", "hibernate",
    ];

    /// <summary>
    /// The commands Claude may pick from: the features' own commands and value rows, without anything that pastes, inserts text, needs admin,
    /// only shows text, or whose name says it deletes, installs, ends or sends. Each key once.
    /// </summary>
    public static IReadOnlyList<ChippiCommand> Allowed(IEnumerable<ChippiCommand> commands)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var allowed = new List<ChippiCommand>();
        foreach (var command in commands)
        {
            if (command.Kind is ChippiCommandKind.Paste or ChippiCommandKind.Insert || command.NeedsAdmin || command.Preview is not null || command.MenuOnly)
                continue;
            if (string.IsNullOrWhiteSpace(command.Key) || string.IsNullOrWhiteSpace(command.Name))
                continue;
            string name = " " + command.Name.ToLowerInvariant() + " ";
            if (Never.Any(word => name.Contains(" " + word, StringComparison.Ordinal)))
                continue;
            if (seen.Add(command.Key))
                allowed.Add(command);
        }
        return allowed;
    }

    /// <summary>What goes to Claude: who it is, the readout, the actions, the last turns and the question, with the answer's form.</summary>
    public static string Prompt(string question, IReadOnlyList<AssistantTurn> turns, AssistantReadout readout, IReadOnlyList<ChippiCommand> actions)
    {
        var text = new StringBuilder();
        text.AppendLine("You are Chippi's assistant on its owner's Windows PC. Answer in one or two short sentences, plainly, or pick one action.");
        text.AppendLine("You can't read files or run anything yourself: the readout below is all you know about this PC.");
        text.AppendLine();
        text.AppendLine("PC readout:");
        var local = TimeZoneInfo.ConvertTime(readout.Now, readout.Zone);
        text.AppendLine(CultureInfo.InvariantCulture, $"- Time: {local:dddd d MMMM yyyy HH:mm} ({readout.Zone.Id}, UTC{Offset(local.Offset)})");
        foreach (string drive in readout.Drives)
            text.AppendLine(CultureInfo.InvariantCulture, $"- Drive {drive}");
        if (readout.Outputs.Count > 0)
            text.AppendLine(CultureInfo.InvariantCulture, $"- Audio outputs: {string.Join(", ", readout.Outputs.Select(o => o == readout.DefaultOutput ? o + " (current)" : o))}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Playing: {readout.Playing ?? "nothing"}");
        text.AppendLine();
        if (actions.Count > 0)
        {
            text.AppendLine("Chippi actions (key = what it does). Offer one only when the owner asks for it; the owner confirms before it runs:");
            foreach (var action in actions)
                text.AppendLine(CultureInfo.InvariantCulture, $"- {action.Key} = {action.Name}");
            text.AppendLine();
        }
        var recent = turns.TakeLast(Turns).ToList();
        if (recent.Count > 0)
        {
            text.AppendLine("Earlier in this conversation:");
            foreach (var turn in recent)
                text.AppendLine(CultureInfo.InvariantCulture, $"Owner: {turn.Question}").AppendLine(CultureInfo.InvariantCulture, $"You: {turn.Answer}");
            text.AppendLine();
        }
        text.AppendLine("""Reply with JSON only: {"say": "...", "action": "<a key above, or empty>", "done": "<with an action: its result in 2-4 words, like Output: Headphones>"}""");
        text.AppendLine();
        text.Append("Question: ").Append(question.Trim());
        return text.ToString();
    }

    private static string Offset(TimeSpan offset) => (offset < TimeSpan.Zero ? "-" : "+") + offset.Duration().ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    /// <summary>
    /// Claude's answer: the JSON asked for, also inside a code fence or after a line of words. Anything else is its words alone. An action
    /// counts only when it's one of <paramref name="allowed"/>: an invented key is dropped.
    /// </summary>
    public static AssistantReply Read(string? answer, IReadOnlyList<ChippiCommand> allowed)
    {
        string text = (answer ?? "").Trim();
        if (Json(text) is { } json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    string say = Str(root, "say") ?? "";
                    string? key = Str(root, "action") is { Length: > 0 } k ? k.Trim() : null;
                    string? done = Str(root, "done") is { Length: > 0 } d ? d.Trim() : null;
                    if (key is not null && !allowed.Any(a => a.Key == key))
                        key = null;
                    return new(say.Trim(), key, key is null ? null : done);
                }
            }
            catch (JsonException) { }
        }
        return new(text, null, null);
    }

    private static string? Json(string text)
    {
        int start = text.IndexOf('{', StringComparison.Ordinal);
        int end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static string? Str(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>The card's question: the command's name and "?" ("Switch output to Headphones?").</summary>
    public static string Question(ChippiCommand command) => command.Name.TrimEnd('.', '?', ' ') + "?";

    /// <summary>The card's button: the command's own verb, else the first word of its name ("Switch").</summary>
    public static string Verb(ChippiCommand command) =>
        command.Verb is { Length: > 0 } verb ? verb : command.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "Run";

    /// <summary>A free-space line for a drive: "C: 212 GB free of 953 GB".</summary>
    public static string Drive(string name, long free, long total) => $"{name.TrimEnd('\\')} {Size(free)} free of {Size(total)}";

    internal static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{(value >= 100 || unit == 0 ? Math.Round(value) : Math.Round(value, 1))} {units[unit]}");
    }
}
