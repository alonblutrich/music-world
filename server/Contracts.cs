namespace MusicWorld;
public sealed record DeviceInfo(string Id, string Name, string MixScope, int SampleRate = 0, int Channels = 0);
public sealed record Metrics(string SessionId, long Generation, long Seq, DateTimeOffset Utc, string State, string Signal,
    double Rms, double Low, double Mid, double High, double Peak, double[] Spectrum, DeviceInfo? Device, string? Error,
    string AttackStatus="inactive", long? AttackOverloadCount=null, AttackSnapshotV1? AttackV1=null,
    RhythmAvailability RhythmStatus=RhythmAvailability.Inactive,RhythmModelInfo? RhythmModel=null,RhythmSnapshotV1? RhythmV1=null,SourceContinuityV1? SourceContinuity=null);
public sealed record SessionInfo(string Token, string SessionId, long Generation, string State, DeviceInfo? Device, string? Error, int LeaseMs,RhythmModelInfo? RhythmModel=null);
public sealed record StartRequest(long Generation, string RequestId);
public sealed record StopRequest(long Generation);
public sealed record Analysis(double Rms, double Low, double Mid, double High, double Peak, double[] Spectrum,
    AttackSnapshotV1? AttackSnapshot=null, string AttackStatus="priming", long? AttackOverloadCount=null);
public interface ILoopback : IDisposable { DeviceInfo Device { get; } Analysis? Poll(); bool IsDefaultDevice(); }
public interface ILoopbackFactory { DeviceInfo Probe(); ILoopback Start(); }
public sealed class ApiException(int status, string message) : Exception(message) { public int Status { get; } = status; }
// ATTACK-1: metadata only. All source indices are per-channel frames in one analysis epoch.
public sealed record AttackEventV1(long Id,long OnsetSampleIndex,long PeakWindowEndSampleIndex,
    long ConfirmationEndSampleIndex,string Kind,double Strength,double AgeAtSnapshotMs);
public sealed record AttackSnapshotV1(long AnalysisEpoch,int SampleRate,long EndSampleIndex,double SnapshotAgeMs,
    long? FirstRetainedId,long LastIssuedId,long ExpiredCount,long OverflowCount,IReadOnlyList<AttackEventV1> Events,
    [property:System.Text.Json.Serialization.JsonIgnore] long ObservedTimestamp);
// Source-owner Analysis-update evidence, not PCM/HTTP/display continuity. Millisecond clock values are opaque strings.
public sealed record SourceContinuityGapV1(string Phase,string ObservedOwnerMs,string LastUpdateOwnerMs,double AgeMs,
    long Seq,long PollEntered,long PollCompleted);
public sealed record SourceContinuityV1(int Version,int GapPolicyMs,long Generation,string ClockDomain,long PollEntered,long PollCompleted,long NonNullUpdates,long NullPolls,long PollFailures,
    double OwnerCheckMaxGapMs,double PollMaxMs,double UpdateMaxGapMs,string? FirstUpdateOwnerMs,string? LastUpdateOwnerMs,string? ObservedOwnerMs,
    double? CurrentUpdateAgeMs,SourceContinuityGapV1? FirstGap,long Closes,long Failures,string? TerminalReason,
    bool CounterSaturated,long DiagnosticErrors,bool ProofUsable);
