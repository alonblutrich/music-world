using System.Text.Json;
using System.Text.Json.Serialization;
namespace MusicWorld;

[JsonConverter(typeof(RhythmAvailabilityConverter))]
public enum RhythmAvailability { Inactive, Preparing, Priming, Available, Silence, Stale, Overload, Unsupported, Error, Limit }
public sealed class RhythmAvailabilityConverter():JsonStringEnumConverter<RhythmAvailability>(JsonNamingPolicy.CamelCase,false) { }
[JsonConverter(typeof(RhythmModelStateConverter))]
public enum RhythmModelState { Unconfigured, Unloaded, Preparing, Ready, Error }
public sealed class RhythmModelStateConverter():JsonStringEnumConverter<RhythmModelState>(JsonNamingPolicy.CamelCase,false) { }

// Local trial only. Counters include rejected raw predictions; no drum identity or F1 claim.
public sealed record RhythmModelInfo(string Provider,RhythmModelState State,double? WarmupMs,string? Error,
    long RawEventsObserved,long SilenceRejected,long StaleRejected,long CancelledRejected,long FutureRejected,
    long SourceResets,long QueueOverflows,long? MaxAnalysisFrames=null,int ProtocolVersion=2,string AnalysisMode="continuous",
    long MaxFeatureIndex=1439999,RhythmWorkerMemory? WorkerMemory=null,RhythmInitialization? Initialization=null,RhythmWorkerState? WorkerState=null,RhythmRuntimeTiming? RuntimeTiming=null,RhythmDeadlineRecovery? DeadlineRecovery=null);
public sealed record RhythmWorkerMemory(long JobCommitLimitBytes,long JobPeakCommitBytes,long ProcessPeakWorkingSetBytes);
public sealed record RhythmInitStage(int Stage,double WallMs,long? WheelMembers=null,long? VerifiedBytes=null,long? Threads=null,long? InteropThreads=null,
    long? CheckpointBytes=null,long? PickleOpcodes=null,long? StateTensors=null,long? StateElements=null,long? Parameters=null);
public sealed record RhythmInitialization(double? ParentValidationMs,double? ParentLaunchMs,double? ParentClockProbesMs,double? ParentReadyWaitMs,
    double? PythonTotalMs,double? PythonStageSumMs,double? PythonResidualMs,int? FailedStage,IReadOnlyList<RhythmInitStage> Stages);
public sealed record RhythmWorkerState(long Frames,int ConvCaches,int TemporalCaches,long StateBytes,long StateCapBytes,int MinTemporalKeys,int MaxTemporalKeys,
    int FeatureSamples,int FeatureRanges,int DecoderBeatValues,int DecoderDownbeatValues);
// QPC strings are opaque trace values for browsers, not performance.now timestamps.
public sealed record RhythmClockV1(string Kind,long Frequency,string ParentSnapshotQpc,string SourceObservedQpc,string ParentReceiptQpc);
public sealed record RhythmEventV1(long Id,string Kind,long TargetSampleIndex,long DecisionInputEndSampleIndex,
    double AgeAtSnapshotMs,double SourceIngestToWorkerInputMs,double WorkerInputToDecisionMs,
    double WorkerDecisionToEmitMs,double WorkerEmitToParentReceiptMs,
    string WorkerInputQpc,string WorkerDecisionQpc,string WorkerEmittedQpc,string ParentReceiptQpc);
public sealed record RhythmSnapshotV1(long AnalysisEpoch,int SampleRate,long EndSampleIndex,long WorkerInputEndSampleIndex,
    double SourceObservationAgeMs,double SnapshotAgeMs,long? FirstRetainedId,long LastIssuedId,
    long ExpiredCount,long OverflowCount,IReadOnlyList<RhythmEventV1> Events,RhythmClockV1 Clock,RhythmSuppressionSnapshotV1? SuppressionV1=null);
// Exact server decisions only; absent IDs outside this bounded map remain unexplained.
public sealed record RhythmSuppressionV1(long Id,string Reason);
public sealed record RhythmSuppressionSnapshotV1(int Version,long Generation,long AnalysisEpoch,long ThroughId,int Capacity,IReadOnlyList<RhythmSuppressionV1> Entries);
public sealed record RhythmView(RhythmAvailability Status,RhythmModelInfo Model,RhythmSnapshotV1? Snapshot);

// Injection is in-process only: there is no PCM HTTP endpoint. COM owner never waits on model/pipe.
public interface IRhythmSourceTap:IDisposable
{
    void Add(ReadOnlySpan<float> decodedInterleaved,long observedQpc);
    void Discontinuity();
}
public interface IRhythmRuntime:IDisposable
{
    void BeginSession(long generation);
    IRhythmSourceTap CreateSourceTap(int sampleRate,int channels);
    void Stop();
    void SetSourceSignal(string signal);
    RhythmView View(string signal,bool capturing);
}
// API-only bounded timing evidence. QPC values are opaque decimal strings, not browser clocks.
public sealed record RhythmServiceTiming(long Epoch,long Start,long End,string? DequeueQpc,string? PrePushQpc,string? ParentSendQpc,
    string? WorkerInputQpc,string? WorkerEmitQpc,string? ParentReceiptQpc,string? PushReturnQpc,string? ServiceFinallyQpc,
    string? MemorySampleStartQpc,string? MemorySampleEndQpc,bool ResetAttempted,bool PushReturned,bool ReplyValidated,string? ObservedQpc=null,string? EnqueueAttemptQpc=null,long? FramesBefore=null,long? FramesAfter=null,RhythmAdapterTiming? AdapterTiming=null);
public sealed record RhythmAdapterTiming(string Status,int Code,string? StartQpc,string? EndQpc);
public sealed record RhythmServiceCoverage(string Status,bool Contiguous,bool CoversFailedObservation,int RetainedRows,string? OldestDequeueQpc);
public sealed record RhythmCpuTiming(long Epoch,long SourceEnd,long Frames,string SampleStartQpc,string SampleEndQpc,string TotalProcessorTicks);
public sealed record RhythmInputLagFault(int Branch,long Epoch,long Start,long End,long SourceEpoch,long SourceEnd,string? SourceObservedQpc,
    int ReservedAfterDequeue,string? ObservedQpc,string? TapEntryQpc,string? EnqueueAttemptQpc,string? DequeueQpc,
    string? FutureGuardNowQpc,string? AgeGuardNowQpc,IReadOnlyList<RhythmServiceTiming> PreviousServices,RhythmServiceCoverage? Coverage=null,string CpuAvailability="unavailable",int CpuStatus=0,long CpuTicksPerSecond=TimeSpan.TicksPerSecond,IReadOnlyList<RhythmCpuTiming>? CpuSamples=null);
public sealed record RhythmSourceTiming(long Epoch,long Start,long End,string? ObservedQpc,string? TapEntryQpc,string? EnqueueAttemptQpc,string? DequeueQpc);
public sealed record RhythmRuntimeTiming(long Generation,long SubmittedBlocks,long DequeuedBlocks,long CompletedServiceAttempts,long ServiceRowsOmitted,
    long MaxReservedQueueDepth,double MaxObservedToTapEntryMs,double MaxTapEntryToEnqueueAttemptMs,double MaxEnqueueAttemptToDequeueMs,
    double MaxCompletedServiceMs,double MaxWorkerInputToEmitMs,double MaxEmitToReceiptMs,double MaxReceiptToPushReturnMs,
    long ServiceMemorySamples,double MaxServiceMemorySampleMs,long InvalidTimingIntervals,bool CounterSaturated,RhythmInputLagFault? Fault,RhythmSourceTiming? FirstSource,long? QpcFrequency=null,long ServiceCpuSamples=0,long CpuQueryFailures=0,double MaxCpuQueryMs=0);

// A disclosed discontinuity, never continuous qualification or a model restart. QPC receipt times only.
public sealed record RhythmDeadlineRecovery(string Status,int Attempts,long Generation,long? FromEpoch,long? ToEpoch,
    string? RequestedQpc,string? PrimingQpc,string? ResumedQpc,string? EndedQpc,string? Reason,int PolicyDeadlineMs=250);
