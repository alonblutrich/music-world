using System.Collections.Concurrent;
using System.Diagnostics;
namespace MusicWorld;

internal interface IRhythmClock { long Frequency{get;} long Now{get;} bool Compatible{get;} }
internal sealed class SystemRhythmClock:IRhythmClock
{ public long Frequency=>Stopwatch.Frequency;public long Now=>Stopwatch.GetTimestamp();public bool Compatible=>OperatingSystem.IsWindows()&&Stopwatch.IsHighResolution; }
internal sealed record WorkerRhythmEvent(long Id,string Kind,long Target,long SupportEnd,long InputQpc,long DecisionQpc,long EmitQpc);
internal sealed record WorkerRhythmReply(long Epoch,long InputEnd,long Frames,string State,long LastId,long Frequency,
    long InputQpc,long EmitQpc,long ParentSendQpc,long ParentReceiptQpc,IReadOnlyList<WorkerRhythmEvent> Events,WorkerAdapterSample Adapter=default);
internal interface IRhythmWorker:IDisposable
{
    RhythmWorkerMemory? Memory=>null;
    RhythmInitialization? Initialization=>null;
    RhythmWorkerState? State=>null;
    WorkerMemorySample LastPushMemorySample=>default;
    WorkerCpuSample LastPushCpuSample=>default;
    void Initialize();
    void Reset(long epoch,int sampleRate);
    WorkerRhythmReply Push(MonoRhythmBlock block);
    void Idle();
}
internal sealed class MonoRhythmPool(int size)
{
    readonly ConcurrentQueue<float[]> free=new(Enumerable.Range(0,34).Select(_=>new float[size]));
    public float[]? Rent()=>free.TryDequeue(out var b)?b:null;
    public void Return(float[] b){Array.Clear(b);free.Enqueue(b);}
}
internal sealed class MonoRhythmBlock(MonoRhythmPool pool,float[] buffer,int count,long epoch,int rate,long start,long observed,long tapEntry=0):IDisposable
{
    int returned;
    public float[] Buffer{get;}=buffer;public int Count{get;}=count;public long Epoch{get;}=epoch;
    public int Rate{get;}=rate;public long Start{get;}=start;public long End=>Start+Count;public long Observed{get;}=observed;
    public long TapEntry{get;}=tapEntry;
    public long EnqueueAttempt{get;private set;}
    internal RhythmTimingTracker? Timing{get;private set;}
    internal void StampEnqueue(long before,RhythmTimingTracker? tracker){EnqueueAttempt=before;Timing=tracker;}
    public void Dispose(){if(Interlocked.Exchange(ref returned,1)==0)pool.Return(Buffer);}
}
internal sealed record RhythmSource(long Epoch,int Rate,long End,long Observed,long Revision,long CancelThrough,bool Sound);
internal sealed record ReceivedRhythm(WorkerRhythmEvent Event,long SourceObserved,long ParentSend,long Received);
internal sealed record RhythmPublication(long Generation,long Epoch,int Rate,long InputEnd,long LastId,long Received,long Revision,
    long Expired,long Overflow,IReadOnlyList<ReceivedRhythm> Events,IReadOnlyList<RhythmSuppressionV1> Suppressions);

// Primitive, bounded observer only. No PCM, raw events, per-hop JSON, I/O or behavioral gates.
internal readonly record struct WorkerMemorySample(long Start,long End);
// CPU ticks are cumulative TimeSpan ticks (100ns), never QPC ticks; status0 missing/1 available/2 query-failed/3 invalid-clock/4 backwards.
internal readonly record struct WorkerCpuSample(long Start,long End,long Ticks,int Status);
// Optional observation: no timing failure may change producer policy or manufacture a duration.
internal readonly record struct WorkerAdapterSample(int Code,long Start=0,long End=0,long Epoch=0,long Frequency=0)
{
    internal WorkerAdapterSample Bind(long epoch,long frequency,long framesBefore,WorkerRhythmReply reply)
    {
        if(Code==0)return default;
        if(Code is 3 or 4)return new(Code);
        if(Epoch!=epoch||Frequency!=frequency||reply.Frames-framesBefore!=(Code==1?1:0))return new(6);
        if(Code==2)return new(2);
        return Start<reply.InputQpc||End<Start||End>reply.EmitQpc?new(5):this;
    }
    internal RhythmAdapterTiming Wire()=>Code==1?new("available",1,RhythmServiceStamp.Q(Start),RhythmServiceStamp.Q(End)):
        Code==2?new("not-feature",2,null,null):new("unavailable",Code,null,null);
}
internal struct RhythmServiceStamp
{
    public long Epoch,Start,End,Observed,Enqueue,Dequeue,PrePush,Send,Input,Emit,Receipt,Returned,Finished,MemoryStart,MemoryEnd,FramesBefore,FramesAfter;
    public WorkerCpuSample Cpu;
    public WorkerAdapterSample Adapter;
    public bool ResetAttempted,PushReturned,Validated;
    internal readonly RhythmServiceTiming Wire()=>new(Epoch,Start,End,Q(Dequeue),Q(PrePush),Q(Send),Q(Input),Q(Emit),Q(Receipt),Q(Returned),Q(Finished),Q(MemoryStart),Q(MemoryEnd),ResetAttempted,PushReturned,Validated,Q(Observed),Q(Enqueue),FramesBefore>=0?FramesBefore:null,FramesAfter>=0?FramesAfter:null,Adapter.Wire());
    internal static string? Q(long n)=>n>0?n.ToString(System.Globalization.CultureInfo.InvariantCulture):null;
}
internal sealed class RhythmTimingTracker(long frequency,long generation)
{
    internal long Generation=>generation;
    const long Safe=9_007_199_254_740_991;readonly long timingFrequency=frequency>0?frequency:1;
    long firstEpoch,firstStart,firstEnd,firstObserved,firstTap,firstEnqueue,firstDequeue;
    readonly RhythmServiceStamp[] services=new RhythmServiceStamp[64];int next,retained;
    readonly RhythmCpuTiming[] cpuSamples=new RhythmCpuTiming[4];int cpuNext,cpuRetained,cpuStatus;
    long cpuAttempts,cpuFailures,cpuQuery,lastCpuTicks=-1;
    long submitted,dequeued,completed,maxReserved,observedTap,tapEnqueue,enqueueDequeue,service,worker,receipt,post,memorySamples,memory,invalid=frequency>0?0:1,saturated;
    static void Maximum(ref long value,long candidate){long old;while(candidate>(old=Interlocked.Read(ref value))&&Interlocked.CompareExchange(ref value,candidate,old)!=old){}}
    void Count(ref long value){long old;do{old=Interlocked.Read(ref value);if(old>=Safe){Interlocked.Exchange(ref saturated,1);return;}}while(Interlocked.CompareExchange(ref value,old+1,old)!=old);}
    void Interval(ref long maximum,long start,long end)
    {if(start<=0||end<start){Count(ref invalid);return;}Maximum(ref maximum,end-start);}
    internal void Submitted(int reserved){Count(ref submitted);Maximum(ref maxReserved,reserved);}
    internal void Dequeued(MonoRhythmBlock b,long now)
    {
        Count(ref dequeued);
        if(firstDequeue==0){firstEpoch=b.Epoch;firstStart=b.Start;firstEnd=b.End;firstObserved=b.Observed;firstTap=b.TapEntry;firstEnqueue=b.EnqueueAttempt;Volatile.Write(ref firstDequeue,now);}
        if(b.TapEntry>0){Interval(ref observedTap,b.Observed,b.TapEntry);Interval(ref tapEnqueue,b.TapEntry,b.EnqueueAttempt);}
        if(b.EnqueueAttempt>0)Interval(ref enqueueDequeue,b.EnqueueAttempt,now);
    }
    internal void Complete(in RhythmServiceStamp row)
    {
        // Worker-thread sole writer. The fixed ring is copied ONLY on the input-lag fault.
        services[next]=row;next=(next+1)%64;retained=Math.Min(64,retained+1);Count(ref completed);
        Interval(ref service,row.Dequeue,row.Finished);
        if(row.PushReturned){Interval(ref worker,row.Input,row.Emit);Interval(ref receipt,row.Emit,row.Receipt);Interval(ref post,row.Receipt,row.Returned);}
        if(row.MemoryStart>0){Count(ref memorySamples);Interval(ref memory,row.MemoryStart,row.MemoryEnd);}
        if(row.Cpu.Status!=0)
        {
            Count(ref cpuAttempts);cpuStatus=row.Cpu.Status;
            if(row.Cpu.Start>0&&row.Cpu.End>=row.Cpu.Start)Maximum(ref cpuQuery,row.Cpu.End-row.Cpu.Start);
            if(cpuStatus==1&&row.Cpu.Ticks<lastCpuTicks)cpuStatus=4;
            if(cpuStatus==1)
            {
                lastCpuTicks=row.Cpu.Ticks;
                cpuSamples[cpuNext]=new(row.Epoch,row.End,Math.Max(0,row.FramesAfter),QRequired(row.Cpu.Start),QRequired(row.Cpu.End),row.Cpu.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture));
                cpuNext=(cpuNext+1)%4;cpuRetained=Math.Min(4,cpuRetained+1);
            }
            else Count(ref cpuFailures);
        }
    }
    double Ms(ref long ticks)=>Interlocked.Read(ref ticks)*1000.0/timingFrequency;
    static string QRequired(long value)=>value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    internal static RhythmServiceCoverage Coverage(IReadOnlyList<RhythmServiceTiming> rows,long epoch,long failedStart,long failedObserved,long dequeue,long futureNow,long ageNow)
    {
        static bool Ordered(params string?[] values)
        {
            long before=0;
            foreach(string? value in values){if(!long.TryParse(value,out long n)||n<=0||n<before)return false;before=n;}
            return true;
        }
        bool contiguous=rows.Count>0&&rows.All(r=>r.Epoch==epoch&&r.PushReturned&&r.ReplyValidated&&r.End>r.Start&&
            r.FramesBefore is >=0&&r.FramesAfter>=r.FramesBefore&&r.FramesAfter-r.FramesBefore<=1&&
            Ordered(r.ObservedQpc,r.EnqueueAttemptQpc,r.DequeueQpc,r.PrePushQpc,r.ParentSendQpc,r.WorkerInputQpc,r.WorkerEmitQpc,r.ParentReceiptQpc,r.PushReturnQpc,r.ServiceFinallyQpc));
        for(int i=1;i<rows.Count;i++)contiguous&=rows[i-1].End==rows[i].Start&&rows[i-1].FramesAfter==rows[i].FramesBefore&&Ordered(rows[i-1].ServiceFinallyQpc,rows[i].DequeueQpc);
        if(rows.Count>0)contiguous&=rows[^1].End==failedStart&&Ordered(rows[^1].ServiceFinallyQpc,RhythmServiceStamp.Q(dequeue));
        string? oldest=rows.Count>0?rows[0].DequeueQpc:null;
        bool known=long.TryParse(oldest,out long first)&&first>0&&failedObserved>0&&failedObserved<=dequeue&&dequeue<=futureNow&&futureNow<=ageNow;
        bool covers=contiguous&&known&&first<=failedObserved;
        return new(!contiguous||!known?"UNKNOWN":covers?"COVERED":"LEFT_CLIPPED",contiguous,covers,rows.Count,oldest);
    }
    internal RhythmRuntimeTiming View(RhythmInputLagFault? fault=null)=>new(generation,Interlocked.Read(ref submitted),Interlocked.Read(ref dequeued),Interlocked.Read(ref completed),
        Math.Max(0,Interlocked.Read(ref completed)-64),Interlocked.Read(ref maxReserved),Ms(ref observedTap),Ms(ref tapEnqueue),Ms(ref enqueueDequeue),
        Ms(ref service),Ms(ref worker),Ms(ref receipt),Ms(ref post),Interlocked.Read(ref memorySamples),Ms(ref memory),Interlocked.Read(ref invalid),Interlocked.Read(ref saturated)!=0,fault,Volatile.Read(ref firstDequeue)>0?new(firstEpoch,firstStart,firstEnd,RhythmServiceStamp.Q(firstObserved),RhythmServiceStamp.Q(firstTap),RhythmServiceStamp.Q(firstEnqueue),RhythmServiceStamp.Q(firstDequeue)):null,frequency>0?frequency:null,Interlocked.Read(ref cpuAttempts),Interlocked.Read(ref cpuFailures),Ms(ref cpuQuery));
    internal RhythmRuntimeTiming FreezeFault(MonoRhythmBlock b,long dequeue,long futureNow,long ageNow,int reserved,RhythmSource source)
    {
        var copy=new RhythmServiceTiming[retained];for(int i=0;i<retained;i++)copy[i]=services[(next-retained+i+64)%64].Wire();
        var cpu=new RhythmCpuTiming[cpuRetained];for(int i=0;i<cpuRetained;i++)cpu[i]=cpuSamples[(cpuNext-cpuRetained+i+4)%4];
        var fault=new RhythmInputLagFault(b.Observed>futureNow?1:2,b.Epoch,b.Start,b.End,source.Epoch,source.End,RhythmServiceStamp.Q(source.Observed),reserved,
            RhythmServiceStamp.Q(b.Observed),RhythmServiceStamp.Q(b.TapEntry),RhythmServiceStamp.Q(b.EnqueueAttempt),RhythmServiceStamp.Q(dequeue),
            RhythmServiceStamp.Q(futureNow),RhythmServiceStamp.Q(ageNow),Array.AsReadOnly(copy),Coverage(copy,b.Epoch,b.Start,b.Observed,dequeue,futureNow,ageNow),cpuStatus==1?"available":"unavailable",cpuStatus,TimeSpan.TicksPerSecond,Array.AsReadOnly(cpu));
        return View(fault);
    }
}

// Single producer is the existing audio owner; model/pipe is a separate owned worker.
public sealed class ZeroRhythmRuntime:IRhythmRuntime
{
    readonly object workerGate=new(),recoveryGate=new();readonly bool deadlineRecoveryEnabled;
    RhythmDeadlineRecovery deadlineRecovery=new("disabled",0,0,null,null,null,null,null,null,null);
    readonly IRhythmClock clock;readonly Func<IRhythmWorker> workerFactory;
    readonly ConcurrentQueue<MonoRhythmBlock> queue=new();readonly AutoResetEvent wake=new(false);
    readonly Thread thread;readonly bool configured;int queued,active,ready,disposed,limit;
    long epochCounter,generation,sourceResets,queueOverflows,rawEvents,silenceRejected,staleRejected,cancelledRejected,futureRejected;
    volatile RhythmModelState modelState;volatile RhythmAvailability availability=RhythmAvailability.Inactive;
    string? error;double warmup=double.NaN;IRhythmWorker? worker;
    RhythmSource source=new(0,0,0,0,0,0,false);RhythmPublication? publication;
    RhythmTimingTracker? timings;RhythmRuntimeTiming? firstInputLag;
    int supported;RhythmWorkerMemory? lastMemory;RhythmInitialization? lastInitialization;RhythmWorkerState? lastState;
    public ZeroRhythmRuntime(string localConfigPath):this(localConfigPath,false){}
    internal ZeroRhythmRuntime(string localConfigPath,bool deadlineRecovery):this(()=>new PythonRhythmWorker(localConfigPath,new SystemRhythmClock()),new SystemRhythmClock(),File.Exists(localConfigPath),deadlineRecovery){}
    internal ZeroRhythmRuntime(Func<IRhythmWorker> workerFactory,IRhythmClock clock,bool configured=true,bool deadlineRecovery=false)
    {
        this.workerFactory=workerFactory;this.clock=clock;this.configured=configured;deadlineRecoveryEnabled=deadlineRecovery;
        this.deadlineRecovery=new(deadlineRecovery?"none":"disabled",0,0,null,null,null,null,null,null,null);
        modelState=configured?RhythmModelState.Unloaded:RhythmModelState.Unconfigured;
        thread=new Thread(Work){IsBackground=true,Name="Music World local rhythm"};thread.Start();
    }
    internal const long MaxFeatureIndex=1_439_999,MaxFrames=MaxFeatureIndex+1,MaxSafeInteger=9_007_199_254_740_991;
    internal long Now=>clock.Now;
    internal static long NextChecked(ref long value)
    {
        while(true){long old=Interlocked.Read(ref value);if(old>=MaxSafeInteger)throw new InvalidDataException("Counter exhausted");
            long next=checked(old+1);if(Interlocked.CompareExchange(ref value,next,old)==old)return next;}
    }
    internal bool CanAccept=>configured&&Volatile.Read(ref active)==1&&Volatile.Read(ref ready)==1&&Volatile.Read(ref limit)==0&&Volatile.Read(ref disposed)==0;
    public void BeginSession(long nextGeneration)
    {
        lock(recoveryGate)
        {
            Volatile.Write(ref timings,new RhythmTimingTracker(clock.Frequency,nextGeneration));Volatile.Write(ref firstInputLag,null);
            generation=nextGeneration;Volatile.Write(ref deadlineRecovery,new(deadlineRecoveryEnabled?"none":"disabled",0,nextGeneration,null,null,null,null,null,null,null));
            Volatile.Write(ref active,1);Volatile.Write(ref limit,0);Volatile.Write(ref supported,0);
            Volatile.Write(ref publication,null);availability=configured?RhythmAvailability.Preparing:RhythmAvailability.Inactive;
            var old=Volatile.Read(ref source);Volatile.Write(ref source,new(0,0,0,0,checked(old.Revision+1),0,false));
        }
    }
    public IRhythmSourceTap CreateSourceTap(int sampleRate,int channels)
    {
        if(sampleRate is not(44100 or 48000)||channels is <1 or >8)
        { availability=RhythmAvailability.Unsupported;return new EmptyTap(); }
        Volatile.Write(ref supported,1);wake.Set();return new SourceTap(this,sampleRate,channels);
    }
    internal long NewEpoch(int rate,RhythmAvailability reason=RhythmAvailability.Priming)
    {
        if(deadlineRecoveryEnabled){lock(recoveryGate)return AdvanceSourceEpoch(rate,reason);}
        return AdvanceSourceEpoch(rate,reason);
    }
    long AdvanceSourceEpoch(int rate,RhythmAvailability reason)
    {
        long epoch=NextChecked(ref epochCounter);NextChecked(ref sourceResets);Drain();
        var old=Volatile.Read(ref source);
        Volatile.Write(ref source,new(epoch,rate,0,0,checked(old.Revision+1),0,old.Sound));Volatile.Write(ref publication,null);
        availability=reason;wake.Set();return epoch;
    }
    internal void Observe(long epoch,int rate,long end,long observed)
    {
        if(deadlineRecoveryEnabled){lock(recoveryGate)ObserveCurrent(epoch,rate,end,observed);}
        else ObserveCurrent(epoch,rate,end,observed);
    }
    void ObserveCurrent(long epoch,int rate,long end,long observed)
    {
        var s=Volatile.Read(ref source);if(s.Epoch!=epoch)return;
        Volatile.Write(ref source,s with{Rate=rate,End=end,Observed=observed});
    }
    internal bool Submit(MonoRhythmBlock block)
    {
        if(deadlineRecoveryEnabled){lock(recoveryGate)return EnqueueCurrent(block);}
        return EnqueueCurrent(block);
    }
    bool EnqueueCurrent(MonoRhythmBlock block)
    {
        if(!CanAccept||block.Epoch!=Volatile.Read(ref source).Epoch||deadlineRecoveryEnabled&&Volatile.Read(ref deadlineRecovery).Status=="requested")return false;
        int reserved=Interlocked.Increment(ref queued);if(reserved>32){Interlocked.Decrement(ref queued);NextChecked(ref queueOverflows);return false;}
        var tracker=Volatile.Read(ref timings);block.StampEnqueue(clock.Now,tracker);tracker?.Submitted(reserved);
        queue.Enqueue(block);wake.Set();return true;
    }
    void Drain(){while(queue.TryDequeue(out var b)){Interlocked.Decrement(ref queued);b.Dispose();}}
    public void Stop()
    {
        lock(recoveryGate)
        {
            Volatile.Write(ref active,0);
            var r=deadlineRecovery;if(r.Status is "requested" or "priming")Volatile.Write(ref deadlineRecovery,r with{Status="cancelled",EndedQpc=RhythmServiceStamp.Q(clock.Now),Reason="stop"});
            Drain();Volatile.Write(ref publication,null);
            var s=Volatile.Read(ref source);Volatile.Write(ref source,s with{Revision=checked(s.Revision+1),CancelThrough=s.End,Sound=false});
            availability=RhythmAvailability.Inactive;wake.Set();
        }
    }
    public void SetSourceSignal(string signal)
    {
        if(deadlineRecoveryEnabled){lock(recoveryGate)SetCurrentSourceSignal(signal);}
        else SetCurrentSourceSignal(signal);
    }
    void SetCurrentSourceSignal(string signal)
    {
        var s=Volatile.Read(ref source);bool sound=signal=="sound";
        // Cancellation boundary advances through every observed quiet/stale interval;
        // rearm also rejects pre-rearm replies instead of replaying their history.
        if(!sound||!s.Sound)Volatile.Write(ref source,s with{Sound=sound,CancelThrough=s.End,Revision=checked(s.Revision+(!sound&&s.Sound||sound&&!s.Sound?1:0))});
    }
    RhythmModelInfo Model()=>new("zero-local",deadlineRecoveryEnabled&&modelState!=RhythmModelState.Error&&Volatile.Read(ref deadlineRecovery).Status is "requested" or "priming" or "failed"?RhythmModelState.Preparing:modelState,double.IsFinite(Volatile.Read(ref warmup))?Volatile.Read(ref warmup):null,error,Interlocked.Read(ref rawEvents),Interlocked.Read(ref silenceRejected),
        Interlocked.Read(ref staleRejected),Interlocked.Read(ref cancelledRejected),Interlocked.Read(ref futureRejected),Interlocked.Read(ref sourceResets),Interlocked.Read(ref queueOverflows),null,2,"continuous",MaxFeatureIndex,worker?.Memory??lastMemory,worker?.Initialization??lastInitialization,worker?.State??lastState,Volatile.Read(ref firstInputLag)??Volatile.Read(ref timings)?.View(),deadlineRecoveryEnabled?Volatile.Read(ref deadlineRecovery):null);
    public RhythmView View(string signal,bool capturing)
    {
        var model=Model();if(!capturing||Volatile.Read(ref active)==0)return new(RhythmAvailability.Inactive,model,null);
        if(!configured)return new(RhythmAvailability.Inactive,model,null);
        if(Volatile.Read(ref supported)==0)return new(RhythmAvailability.Unsupported,model,null);
        if(modelState==RhythmModelState.Error)return new(RhythmAvailability.Error,model,null);
        if(Volatile.Read(ref limit)==1)return new(RhythmAvailability.Limit,model,null);
        if(deadlineRecoveryEnabled&&Volatile.Read(ref deadlineRecovery).Status is "requested" or "priming")return new(RhythmAvailability.Priming,model,null);
        if(modelState!=RhythmModelState.Ready)return new(RhythmAvailability.Preparing,model,null);
        if(signal=="silence")return new(RhythmAvailability.Silence,model,null);
        if(signal is "stale" or "waiting")return new(signal=="stale"?RhythmAvailability.Stale:RhythmAvailability.Priming,model,null);
        var s=Volatile.Read(ref source);var p=Volatile.Read(ref publication);long now=clock.Now;
        // Ready can precede the first accepted source block, including after acquisition reset.
        if(s.Observed==0&&s.End==0&&p is null)return new(availability==RhythmAvailability.Overload?availability:RhythmAvailability.Priming,model,null);
        if(s.Observed<=0||s.Observed>now||Elapsed(s.Observed,now)>250)return new(RhythmAvailability.Stale,model,null);
        if(p is null||p.Epoch!=s.Epoch||p.Revision!=s.Revision||p.Rate!=s.Rate||p.InputEnd<0||p.InputEnd>s.End)return new(availability==RhythmAvailability.Overload?availability:RhythmAvailability.Priming,model,null);
        double snapAge=Elapsed(p.Received,now),sourceAge=Elapsed(s.Observed,now);
        if(snapAge<0||snapAge>250)return new(RhythmAvailability.Stale,model,null);
        var events=new List<RhythmEventV1>(16);var suppressed=new List<RhythmSuppressionV1>(p.Suppressions);
        foreach(var item in p.Events)
        {
            var e=item.Event;double age=(s.End-e.Target)*1000.0/s.Rate+sourceAge;
            if(e.Target>s.End||!double.IsFinite(age)||age<0||age>200||e.SupportEnd<=s.CancelThrough)
            {
                if(double.IsFinite(age))RecordSuppression(suppressed,e.Id,e.Target>s.End||age<0?"snapshot-future":age>200?"snapshot-age":"snapshot-cancelled");
                continue;
            }
            events.Add(new(e.Id,e.Kind,e.Target,e.SupportEnd,age,Elapsed(item.SourceObserved,e.InputQpc),Elapsed(e.InputQpc,e.DecisionQpc),
                Elapsed(e.DecisionQpc,e.EmitQpc),Elapsed(e.EmitQpc,item.Received),e.InputQpc.ToString(),e.DecisionQpc.ToString(),e.EmitQpc.ToString(),item.Received.ToString()));
        }
        var snapshot=new RhythmSnapshotV1(s.Epoch,s.Rate,s.End,p.InputEnd,sourceAge,snapAge,events.Count==0?null:events[0].Id,p.LastId,
            p.Expired,p.Overflow,Array.AsReadOnly(events.ToArray()),new("windows-qpc",clock.Frequency,now.ToString(),s.Observed.ToString(),p.Received.ToString()),
            SuppressionSnapshot(p.Generation,p.Epoch,p.LastId,suppressed,events));
        return new(RhythmAvailability.Available,model,snapshot);
    }
    internal double Elapsed(long start,long end)=>(end-start)*1000.0/clock.Frequency;
    internal static bool InputLag(IRhythmClock clock,long observed,out long futureNow,out long ageNow)
    {
        // EXACT original short-circuit operands: second Now is read only if first comparison is false.
        ageNow=0;return observed>(futureNow=clock.Now)||((ageNow=clock.Now)-observed)*1000.0/clock.Frequency>250;
    }
    // Exactly one opt-in age recovery per capture. The existing source owner applies the epoch.
    bool RequestDeadlineRecovery(MonoRhythmBlock b,long dequeue,long futureNow,long ageNow,RhythmSource s)
    {
        if(!deadlineRecoveryEnabled)return false;
        lock(recoveryGate)
        {
            if(Volatile.Read(ref active)==0||b.Epoch!=source.Epoch||!ReferenceEquals(b.Timing,Volatile.Read(ref timings)))return true; // Stop/source replacement cancels old work.
            s=Volatile.Read(ref source);
            if(b.Timing is not null)Interlocked.CompareExchange(ref firstInputLag,b.Timing.FreezeFault(b,dequeue,futureNow,ageNow,Volatile.Read(ref queued),s),null);
            if(deadlineRecovery.Attempts!=0||b.Observed<=0||b.Observed>dequeue||dequeue>futureNow||futureNow>ageNow||
                b.EnqueueAttempt<b.Observed||b.EnqueueAttempt>dequeue||s.Epoch!=b.Epoch||s.Rate!=b.Rate||s.End<b.End||s.Observed<b.Observed||s.Observed>ageNow)return false;
            Volatile.Write(ref deadlineRecovery,new("requested",1,generation,b.Epoch,null,RhythmServiceStamp.Q(ageNow),null,null,null,"input-age"));
            Volatile.Write(ref publication,null);Drain();availability=RhythmAvailability.Priming;wake.Set();return true;
        }
    }
    void CheckRecoveryDeadline()
    {
        if(!deadlineRecoveryEnabled)return;bool failed=false;long expectedGeneration=Volatile.Read(ref generation);
        lock(recoveryGate)
        {
            var r=deadlineRecovery;
            if(r.Status is "requested" or "priming")
            {
                long now=clock.Now;bool valid=long.TryParse(r.RequestedQpc,out long requested)&&now>=requested;
                if(!valid||Elapsed(requested,now)>250||r.Status=="priming"&&source.Epoch!=r.ToEpoch)
                {Volatile.Write(ref deadlineRecovery,r with{Status="failed",EndedQpc=RhythmServiceStamp.Q(now),Reason=!valid?"clock":r.Status=="priming"&&source.Epoch!=r.ToEpoch?"source-changed":"deadline"});failed=true;}
            }
            else failed=r.Status=="failed"&&modelState!=RhythmModelState.Error;
        }
        if(failed)Fault("worker-input-lag",expectedGeneration);
    }
    bool ResumeDeadlineRecovery(MonoRhythmBlock b,WorkerRhythmReply reply)
    {
        if(!deadlineRecoveryEnabled)return true;
        lock(recoveryGate)
        {
            var r=deadlineRecovery;if(r.Status!="priming")return r.Status is not("requested" or "failed" or "cancelled");
            long now=clock.Now;
            if(r.Generation!=generation||r.ToEpoch!=b.Epoch||!long.TryParse(r.RequestedQpc,out long requested)||now<requested||Elapsed(requested,now)>250)
            {Volatile.Write(ref deadlineRecovery,r with{Status="failed",EndedQpc=RhythmServiceStamp.Q(now),Reason="deadline"});wake.Set();return false;}
            if(reply.Frames>=3){Volatile.Write(ref deadlineRecovery,r with{Status="resumed",ResumedQpc=RhythmServiceStamp.Q(now),EndedQpc=RhythmServiceStamp.Q(now),Reason="input-age"});modelState=RhythmModelState.Ready;}
            return true;
        }
    }
    void RetirePriorCaptureWorker(IRhythmWorker? owned)
    {
        // A new explicit capture may cold-initialize after an invalid old worker. Never restart a failed current generation.
        if(owned is null)return;bool retire=false;
        lock(recoveryGate)
        {
            if(modelState==RhythmModelState.Error)return;
            lock(workerGate)
            {
                if(ReferenceEquals(worker,owned))
                {
                    worker=null;Volatile.Write(ref ready,0);Volatile.Write(ref publication,null);Drain();
                    modelState=Volatile.Read(ref active)==1?RhythmModelState.Preparing:RhythmModelState.Unloaded;
                    availability=Volatile.Read(ref active)==1?RhythmAvailability.Preparing:RhythmAvailability.Inactive;retire=true;
                }
            }
        }
        if(retire){try{owned.Dispose();}catch{}}
    }
    bool CaptureCallIsCurrent(IRhythmWorker? owned,long ownerGeneration,long epoch)
        =>!deadlineRecoveryEnabled||ownerGeneration==generation&&ReferenceEquals(worker,owned)&&CanAccept&&epoch==Volatile.Read(ref source).Epoch;
    void CaptureCallFailed(string code,IRhythmWorker? owned,long ownerGeneration)=>Fault(code,ownerGeneration,owned);
    bool CaptureIdle(IRhythmWorker owned,long ownerGeneration,string code="worker-reset")
    {try{owned.Idle();return true;}catch{CaptureCallFailed(code,owned,ownerGeneration);return false;}}
    void Fault(string code,long? expectedGeneration=null,IRhythmWorker? expectedWorker=null)
    {
        bool staleCapture=false;IRhythmWorker? doomed=null;
        lock(recoveryGate)
        {
            if(deadlineRecoveryEnabled&&expectedWorker is not null&&expectedGeneration.HasValue&&
                (expectedGeneration!=generation||Volatile.Read(ref active)==0))staleCapture=true;
            else
            {
                if(deadlineRecoveryEnabled&&(expectedGeneration.HasValue&&expectedGeneration!=generation||expectedWorker is not null&&!ReferenceEquals(worker,expectedWorker)))return;
                var r=deadlineRecovery;if(r.Attempts>0&&r.Status!="cancelled")Volatile.Write(ref deadlineRecovery,r with{Status="failed",EndedQpc=r.Status=="failed"?r.EndedQpc:RhythmServiceStamp.Q(clock.Now),Reason=r.Status=="failed"?r.Reason:"hard-error"});
                error=code;modelState=RhythmModelState.Error;Volatile.Write(ref ready,0);Volatile.Write(ref publication,null);Drain();doomed=worker;worker=null;availability=RhythmAvailability.Error;
            }
        }
        if(staleCapture){RetirePriorCaptureWorker(expectedWorker);return;}
        lastMemory=doomed?.Memory??lastMemory;lastInitialization=doomed?.Initialization??lastInitialization;lastState=doomed?.State??lastState;
        try{doomed?.Dispose();}catch{}
    }
    void Work()
    {
        long childEpoch=0,childGeneration=0,lastId=0,lastFrames=0,expired=0,overflow=0;var history=new List<ReceivedRhythm>(16);var suppressed=new List<RhythmSuppressionV1>(16);bool idleSent=true;
        try
        {
            while(Volatile.Read(ref disposed)==0)
            {
                CheckRecoveryDeadline();
                if(configured&&worker is null&&modelState!=RhythmModelState.Error&&Volatile.Read(ref active)==1&&Volatile.Read(ref supported)==1)
                {
                    try
                    {
                        if(!clock.Compatible)throw new InvalidOperationException();
                        modelState=RhythmModelState.Preparing;long start=clock.Now;
                        var candidate=workerFactory();
                        lock(workerGate)
                        {
                            if(Volatile.Read(ref disposed)!=0){candidate.Dispose();break;}
                            worker=candidate;
                        }
                        worker.Initialize();
                        if(Volatile.Read(ref disposed)!=0)break;
                        // Initialization is runtime-global; only this subsequent Idle is capture-owned.
                        bool needsIdle;long idleGeneration;
                        lock(recoveryGate){needsIdle=Volatile.Read(ref active)==0;idleGeneration=generation;}
                        if(needsIdle)
                        {
                            bool acknowledged=CaptureIdle(candidate,idleGeneration,"worker-initialization");idleSent=true;childEpoch=childGeneration=0;
                            if(!acknowledged||!ReferenceEquals(worker,candidate))continue;
                        }
                        Volatile.Write(ref warmup,Elapsed(start,clock.Now));modelState=RhythmModelState.Ready;Volatile.Write(ref ready,1);
                    }
                    catch{Fault("worker-initialization");}
                }
                if(worker is not null&&childEpoch!=0&&childEpoch!=Volatile.Read(ref source).Epoch)
                {
                    var owned=worker;CaptureIdle(owned,childGeneration);
                    history.Clear();suppressed.Clear();childEpoch=childGeneration=0;idleSent=true;
                }
                bool inactive;
                lock(recoveryGate)
                {
                    inactive=Volatile.Read(ref active)==0;
                    if(inactive){Drain();history.Clear();suppressed.Clear();Volatile.Write(ref publication,null);}
                }
                if(inactive&&worker is not null&&!idleSent)
                {var owned=worker;CaptureIdle(owned,childGeneration);idleSent=true;childEpoch=childGeneration=0;}
                if(!queue.TryDequeue(out var block)){wake.WaitOne(25);continue;}
                Interlocked.Decrement(ref queued);
                var tracker=block.Timing;long dequeue=clock.Now;tracker?.Dequeued(block,dequeue);
                var stamp=new RhythmServiceStamp{Epoch=block.Epoch,Start=block.Start,End=block.End,Observed=block.Observed,Enqueue=block.EnqueueAttempt,Dequeue=dequeue,FramesBefore=-1,FramesAfter=-1};IRhythmWorker? serviceWorker=null;
                try
                {
                    if(!CanAccept||block.Epoch!=Volatile.Read(ref source).Epoch)continue;
                    if(InputLag(clock,block.Observed,out long futureNow,out long ageNow))
                    {
                        // Immutable FIRST lag snapshot precedes all drain/disposal. Source read ONCE.
                        var sourceAtFault=Volatile.Read(ref source);
                        if(!deadlineRecoveryEnabled&&tracker is not null)Interlocked.CompareExchange(ref firstInputLag,tracker.FreezeFault(block,dequeue,futureNow,ageNow,Volatile.Read(ref queued),sourceAtFault),null);
                        if(!RequestDeadlineRecovery(block,dequeue,futureNow,ageNow,sourceAtFault))Fault("worker-input-lag",tracker?.Generation);
                        history.Clear();suppressed.Clear();continue;
                    } // Existing source-stale bound; no replay of an old queue.
                    serviceWorker=worker;
                    if(childEpoch!=block.Epoch)
                    {stamp.ResetAttempted=true;serviceWorker!.Reset(block.Epoch,block.Rate);childEpoch=block.Epoch;childGeneration=tracker?.Generation??generation;lastId=lastFrames=expired=overflow=0;history.Clear();suppressed.Clear();}
                    if(!CaptureCallIsCurrent(serviceWorker,tracker?.Generation??generation,block.Epoch))continue;
                    idleSent=false;stamp.FramesBefore=lastFrames;stamp.PrePush=clock.Now;var reply=serviceWorker!.Push(block);stamp.Returned=clock.Now;stamp.PushReturned=true;stamp.FramesAfter=reply.Frames;
                    stamp.Send=reply.ParentSendQpc;stamp.Input=reply.InputQpc;stamp.Emit=reply.EmitQpc;stamp.Receipt=reply.ParentReceiptQpc;
                    ValidateReply(reply,block,clock.Frequency,lastId,lastFrames);stamp.Validated=true;stamp.Adapter=reply.Adapter.Bind(block.Epoch,clock.Frequency,lastFrames,reply);lastFrames=reply.Frames;
                    bool mutationGate=false,idleForLimit=false;
                    try
                    {
                    if(deadlineRecoveryEnabled){Monitor.Enter(recoveryGate);mutationGate=true;}
                    if(!CanAccept||block.Epoch!=Volatile.Read(ref source).Epoch||!CaptureCallIsCurrent(serviceWorker,tracker?.Generation??generation,block.Epoch))
                    {for(int i=0;i<reply.Events.Count;i++){NextChecked(ref rawEvents);NextChecked(ref cancelledRejected);}continue;}
                    var s=Volatile.Read(ref source);long filterNow=clock.Now;var old=Volatile.Read(ref publication);
                    if(s.Observed<=0||s.Observed>filterNow)throw new InvalidDataException("Source clock order");
                    if(old?.Revision!=s.Revision)
                    {
                        foreach(var previous in history)RecordSuppression(suppressed,previous.Event.Id,"publication-revision");
                        history.Clear();
                    }
                    foreach(var e in reply.Events)
                    {
                        lastId=e.Id;NextChecked(ref rawEvents);
                        if(!s.Sound){NextChecked(ref silenceRejected);RecordSuppression(suppressed,e.Id,"source-silence");continue;}
                        if(e.SupportEnd<=s.CancelThrough){NextChecked(ref cancelledRejected);RecordSuppression(suppressed,e.Id,"source-cancelled");continue;}
                        double age=(s.End-e.Target)*1000.0/s.Rate+Elapsed(s.Observed,filterNow);
                        if(e.Target>s.End||age<0){NextChecked(ref futureRejected);RecordSuppression(suppressed,e.Id,"source-future");continue;}
                        if(age>200||Elapsed(block.Observed,reply.ParentReceiptQpc)>500){NextChecked(ref staleRejected);RecordSuppression(suppressed,e.Id,"source-stale");continue;}
                        history.Add(new(e,block.Observed,reply.ParentSendQpc,reply.ParentReceiptQpc));
                    }
                    lastId=reply.LastId;
                    expired=checked(expired+history.RemoveAll(e=>(s.End-e.Event.Target)*1000.0/s.Rate>500));
                    while(history.Count>16){history.RemoveAt(0);overflow=checked(overflow+1);}
                    if(reply.State=="limit")
                    {Volatile.Write(ref limit,1);history.Clear();Volatile.Write(ref publication,null);Drain();availability=RhythmAvailability.Limit;error="analysis-frame-limit";idleForLimit=true;}
                    else
                    {
                        if(!ResumeDeadlineRecovery(block,reply))continue;
                        availability=reply.Frames<3?RhythmAvailability.Priming:RhythmAvailability.Available;
                        if(reply.Frames>=3)Volatile.Write(ref publication,new(generation,block.Epoch,block.Rate,reply.InputEnd,lastId,reply.ParentReceiptQpc,s.Revision,expired,overflow,Array.AsReadOnly(history.ToArray()),Array.AsReadOnly(suppressed.ToArray())));
                    }
                    }
                    finally{if(mutationGate)Monitor.Exit(recoveryGate);}
                    if(idleForLimit){CaptureIdle(serviceWorker!,tracker?.Generation??generation,"worker-protocol");childEpoch=childGeneration=0;idleSent=true;}
                }
                catch
                {
                    long ownerGeneration=tracker?.Generation??generation;
                    CaptureCallFailed("worker-protocol",serviceWorker,ownerGeneration);
                    childEpoch=childGeneration=lastId=lastFrames=expired=overflow=0;history.Clear();suppressed.Clear();idleSent=true;
                }
                finally
                {
                    block.Dispose();
                    if(stamp.PrePush>0||stamp.ResetAttempted)
                    {
                        var sample=serviceWorker?.LastPushMemorySample??default;stamp.MemoryStart=sample.Start;stamp.MemoryEnd=sample.End;stamp.Cpu=serviceWorker?.LastPushCpuSample??default;
                        stamp.Finished=clock.Now;tracker?.Complete(stamp);
                    }
                }
            }
        }
        finally{Drain();try{worker?.Dispose();}catch{}worker=null;}
    }
    internal static void RecordSuppression(List<RhythmSuppressionV1> entries,long id,string reason)
    {
        int found=entries.FindIndex(x=>x.Id==id);var value=new RhythmSuppressionV1(id,reason);
        if(found>=0)entries[found]=value;else entries.Add(value);
        entries.Sort(static(a,b)=>a.Id.CompareTo(b.Id));
        if(entries.Count>16)entries.RemoveAt(0);
    }
    internal static RhythmSuppressionSnapshotV1 SuppressionSnapshot(long generation,long epoch,long throughId,
        IReadOnlyList<RhythmSuppressionV1> suppressed,IReadOnlyList<RhythmEventV1> published)
    {
        var entries=new List<RhythmSuppressionV1>(suppressed);
        entries.RemoveAll(x=>x.Id>throughId||published.Any(e=>e.Id==x.Id));
        return new(1,generation,epoch,throughId,16,Array.AsReadOnly(entries.ToArray()));
    }
    internal static void ValidateReply(WorkerRhythmReply r,MonoRhythmBlock b,long frequency,long previousId,long previousFrames=-1)
    {
        if(r.Epoch!=b.Epoch||r.InputEnd!=b.End||r.Frequency!=frequency||r.Frames is <0 or >MaxFrames||r.Frames<previousFrames||r.Frames>b.End*50/b.Rate+1||b.End>checked((long)b.Rate*28800)||r.State is not("priming" or "available" or "limit")||
            r.ParentSendQpc<b.Observed||r.InputQpc<r.ParentSendQpc||r.EmitQpc<r.InputQpc||r.ParentReceiptQpc<r.EmitQpc||r.Events.Count>16||r.LastId<previousId||r.LastId>MaxSafeInteger||r.Epoch>MaxSafeInteger)
            throw new InvalidDataException("Rhythm reply bounds");
        long last=previousId;
        foreach(var e in r.Events)
        {
            if(e.Id!=checked(last+1)||e.Id>r.LastId||e.Kind is not("beat" or "downbeat")||e.Target<0||e.Target>checked((MaxFrames+2)*b.Rate/50)||e.SupportEnd<0||e.SupportEnd>b.End||
                e.InputQpc<r.ParentSendQpc||e.DecisionQpc<e.InputQpc||e.EmitQpc<e.DecisionQpc||e.EmitQpc>r.EmitQpc)
                throw new InvalidDataException("Rhythm event bounds");
            last=e.Id;
        }
        if(last!=r.LastId)throw new InvalidDataException("Rhythm missing raw events");
    }
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;Stop();wake.Set();
        lock(workerGate){try{worker?.Dispose();}catch{}}
        if(!thread.Join(5000))throw new TimeoutException("Local rhythm worker did not close");wake.Dispose();
    }
    sealed class EmptyTap:IRhythmSourceTap {public void Add(ReadOnlySpan<float> data,long qpc){}public void Discontinuity(){}public void Dispose(){}}
    sealed class SourceTap:IRhythmSourceTap
    {
        readonly ZeroRhythmRuntime runtime;readonly int rate,channels,size;readonly MonoRhythmPool pool;
        float[]? fill;int count,disposed;long epoch,cursor,lastObserved;readonly long tapGeneration;
        public SourceTap(ZeroRhythmRuntime runtime,int rate,int channels){this.runtime=runtime;this.rate=rate;this.channels=channels;tapGeneration=Volatile.Read(ref runtime.generation);size=rate/100;pool=new(size);}
        public void Discontinuity()
        {
            if(runtime.deadlineRecoveryEnabled)
            {
                lock(runtime.recoveryGate)
                {
                    if(tapGeneration!=runtime.generation||Volatile.Read(ref runtime.active)==0){Clear();epoch=0;return;}
                    Clear();cursor=0;lastObserved=0;epoch=runtime.NewEpoch(rate);
                }
            }
            else{Clear();cursor=0;lastObserved=0;epoch=runtime.NewEpoch(rate);}
        }
        void Clear(){if(fill is not null){pool.Return(fill);fill=null;}count=0;}
        // No worker/pipe call on the audio owner. Dropped old remainder has no new-epoch coordinate.
        bool RecoveryBoundary(long observed)
        {
            if(!runtime.deadlineRecoveryEnabled)return true;
            lock(runtime.recoveryGate)
            {
                if(tapGeneration!=runtime.generation||Volatile.Read(ref runtime.active)==0){Clear();return false;}
                var r=runtime.deadlineRecovery;if(r.Status!="requested")return r.Status is not("failed" or "cancelled");
                long now=runtime.clock.Now;
                if(!long.TryParse(r.RequestedQpc,out long requested)||r.Generation!=tapGeneration||r.FromEpoch!=epoch||observed<=0||observed>now||now<requested||runtime.Elapsed(requested,now)>250)
                {Volatile.Write(ref runtime.deadlineRecovery,r with{Status="failed",EndedQpc=RhythmServiceStamp.Q(now),Reason="source-boundary"});runtime.wake.Set();Clear();return false;}
                if(observed<requested){Clear();return false;} // Already captured old packet; wait for a fresh Add.
                Discontinuity();Volatile.Write(ref runtime.deadlineRecovery,r with{Status="priming",ToEpoch=epoch,PrimingQpc=RhythmServiceStamp.Q(now)});return true;
            }
        }
        public void Add(ReadOnlySpan<float> data,long observed)
        {
            long tapEntry=runtime.Now;
            if(disposed!=0)return;
            if(!RecoveryBoundary(observed))return;
            if(data.Length%channels!=0||data.Length/channels>size*32){Discontinuity();return;}
            if(!runtime.CanAccept){Clear();epoch=0;return;}
            if(lastObserved>0&&runtime.Elapsed(lastObserved,observed)>250){Discontinuity();}
            if(observed<=0||observed<lastObserved){Discontinuity();return;}lastObserved=observed;
            if(epoch==0){epoch=runtime.NewEpoch(rate);cursor=0;}
            for(int i=0;i<data.Length;i+=channels)
            {
                fill??=pool.Rent();if(fill is null){Discontinuity();return;}
                double mean=0;for(int c=0;c<channels;c++){float x=data[i+c];if(!float.IsFinite(x)){Discontinuity();return;}mean+=x;}
                if(cursor>=checked((long)rate*28800)){runtime.Fault("coordinate-domain-exhausted");Clear();return;}
                fill[count++]=(float)(mean/channels);cursor=checked(cursor+1);
                if(count!=size)continue;
                runtime.Observe(epoch,rate,cursor,observed);
                var block=new MonoRhythmBlock(pool,fill,size,epoch,rate,cursor-size,observed,tapEntry);fill=null;count=0;
                if(!runtime.Submit(block)){block.Dispose();if(runtime.deadlineRecoveryEnabled&&Volatile.Read(ref runtime.deadlineRecovery).Status=="requested"){Clear();return;}Discontinuity();runtime.availability=RhythmAvailability.Overload;return;}
            }
        }
        public void Dispose(){if(Interlocked.Exchange(ref disposed,1)==0){Clear();if(!runtime.deadlineRecoveryEnabled||tapGeneration==Volatile.Read(ref runtime.generation))runtime.Drain();}}
    }
}