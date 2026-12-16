using System.Text.Json;
using System.Text.Json.Serialization;
namespace WindowMix;

public sealed record TransportState
{
    public bool Supported { get; init; }
    public bool Ok { get; init; }
    public string Reason { get; init; } = "Waiting for a media player";
    [JsonPropertyName("rate")] public double? ReportedRate { get; init; }
    [JsonIgnore] public double Rate => ReportedRate is > 0 ? ReportedRate.Value : 1;
    [JsonPropertyName("currentTime")] public double? ReportedTime { get; init; }
    [JsonIgnore] public double CurrentTime => ReportedTime ?? 0;
    public bool Playing { get; init; }
    public bool Paused { get; init; }
    public bool Seeking { get; init; }
    public bool SeekSupported { get; init; }
    public bool PitchSupported { get; init; }
    [JsonPropertyName("rateMatches")] public bool? ReportedRateMatches { get; init; }
    // A null requested rate means the site controls speed and there is no rejected request.
    [JsonIgnore] public bool RateMatches => ReportedRateMatches != false;
    public string TrackKey { get; init; } = "";
    public string MediaSessionKey { get; init; } = "";
    public bool IsAdaptiveMedia { get; init; }
    public double? LoopStart { get; init; }
    public double? LoopEnd { get; init; }
    public int? LoopBars { get; init; }
    public string LoopReason { get; init; } = "";
    [JsonIgnore] public string ScanTrackKey => (IsAdaptiveMedia || !Supported) && MediaSessionKey.Length > 0 ? MediaSessionKey : TrackKey;
    public static TransportState Parse(string json) => JsonSerializer.Deserialize<TransportState>(json,
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
}
