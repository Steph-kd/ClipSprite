using System.Text.Json.Serialization;

namespace ClipSprite.Spikes.M0.Trace;

/// <summary>
/// One JSONL trace line. Field names are frozen by the task book
/// (ts, run, event, seq, ownerPid, selfPid, suppressed, reason, formats, kind,
/// fingerprint, readMs); the keyboard-specific fields below are additive and
/// are only emitted by the keyboard scenarios.
/// </summary>
public sealed class TraceEvent
{
    [JsonPropertyName("ts")]
    public string? Timestamp { get; set; }

    [JsonPropertyName("run")]
    public string? Run { get; set; }

    [JsonPropertyName("event")]
    public string? Event { get; set; }

    [JsonPropertyName("seq")]
    public long? Sequence { get; set; }

    [JsonPropertyName("ownerPid")]
    public uint? OwnerPid { get; set; }

    [JsonPropertyName("selfPid")]
    public uint? SelfPid { get; set; }

    [JsonPropertyName("suppressed")]
    public bool? Suppressed { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("formats")]
    public string[]? Formats { get; set; }

    [JsonPropertyName("kind")]
    public string? Kind { get; set; }

    [JsonPropertyName("fingerprint")]
    public string? Fingerprint { get; set; }

    [JsonPropertyName("readMs")]
    public double? ReadMilliseconds { get; set; }

    // --- additive fields (keyboard scenarios / diagnostics) ---

    [JsonPropertyName("key")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Key { get; set; }

    [JsonPropertyName("injected")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Injected { get; set; }

    [JsonPropertyName("processName")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ProcessName { get; set; }

    [JsonPropertyName("us")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Microseconds { get; set; }

    [JsonPropertyName("code")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Code { get; set; }

    [JsonPropertyName("detail")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; set; }

    [JsonPropertyName("dispatchUs")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DispatchMicroseconds { get; set; }

    [JsonPropertyName("round")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Round { get; set; }
}
