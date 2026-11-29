using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
namespace MusicWorld;

// A single worker serializes state and owns every native audio object for its full lifetime.
public sealed class CaptureService : IDisposable
{
    public const int LeaseMs=2500;
    static readonly RhythmModelInfo UnconfiguredRhythm=new("zero-local",RhythmModelState.Unconfigured,null,null,0,0,0,0,0,0,0);
    readonly ILoopbackFactory factory; readonly Func<long> clock;readonly IRhythmRuntime? rhythm;
    readonly BlockingCollection<Action> commands=new(128); readonly Thread thread;
    readonly Dictionary<string,Client> clients=new();
    readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    ILoopback? audio; DeviceInfo? device; string? owner,error; string state="idle";
    long generation,seq,heartbeat,lastDeviceCheck,lastAudio; Analysis? latest;
    readonly SourceEvidence sourceContinuity=new();
    DateTimeOffset observed=DateTimeOffset.UtcNow; int disposed;
    sealed class Client(string token,long seen)
    {
        public string Token=token;public long Seen=seen;public string? DisclosedDeviceId;
        public Dictionary<string,long> Starts=new();
    }
    public CaptureService(ILoopbackFactory factory,Func<long>? clock=null,IRhythmRuntime? rhythm=null)
    {
        this.factory=factory;this.clock=clock??(()=>Environment.TickCount64);this.rhythm=rhythm;
        thread=new Thread(Work){IsBackground=true,Name="Music World audio owner"};
        if(OperatingSystem.IsWindows())thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        ready.Task.GetAwaiter().GetResult();
    }
    Task<T> OnWorker<T>(Func<T> action)
    {
        var result=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if(Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(CaptureService));
        try { if(!commands.TryAdd(()=>{try{result.SetResult(action());}catch(Exception e){result.SetException(e);}}))throw new ApiException(429,"Too many pending requests"); }
        catch(InvalidOperationException){throw new ObjectDisposedException(nameof(CaptureService));}
        return result.Task;
    }
    public Task<SessionInfo> Session() => OnWorker(()=>
    {
        foreach(var expiredId in clients.Where(x=>x.Key!=owner&&clock()-x.Value.Seen>600000).Select(x=>x.Key).ToArray())clients.Remove(expiredId);
        if(clients.Count>=16)throw new ApiException(429,"Too many open sessions; close unused tabs and wait");
        if(audio is null) { try { device=factory.Probe();error=null;if(state=="unavailable")state="idle"; }catch(Exception e){error=SafeError(e);device=null;state="unavailable";} }
        string id=Guid.NewGuid().ToString("N"),token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        clients.Add(id,new Client(token,clock()){DisclosedDeviceId=device?.Id});return new SessionInfo(token,id,generation,state,device,error,LeaseMs,rhythm?.View("waiting",false).Model??UnconfiguredRhythm);
    });
    Client Authenticate(string session,string token)
    {
        if(!clients.TryGetValue(session,out var c)||token.Length!=64||!CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(token),System.Text.Encoding.ASCII.GetBytes(c.Token)))throw new ApiException(403,"Invalid session token");
        c.Seen=clock();return c;
    }
    public Task<Metrics> Start(string session,string token,StartRequest request)=>OnWorker(()=>
    {
        var c=Authenticate(session,token);
        if(!Guid.TryParse(request.RequestId,out var parsedRequest))throw new ApiException(400,"requestId must be a UUID");
        string requestId=parsedRequest.ToString("N");
        if(c.Starts.TryGetValue(requestId,out var original))
        {
            if(original!=request.Generation)throw new ApiException(409,"requestId reused with different generation");
            return Frame(session); // Historical request never invokes native Start again.
        }
        if(request.Generation!=generation)throw new ApiException(409,"Stale generation");
        if(audio is not null)throw new ApiException(409,"Capture already owned by a tab");
        if(c.Starts.Count>=32)throw new ApiException(429,"Refresh the page before another capture session");
        c.Starts.Add(requestId,request.Generation); generation++;sourceContinuity.Reset(generation);owner=session;state="starting";error=null;latest=null;lastAudio=0;
        try
        {
            if(c.DisclosedDeviceId is null||factory.Probe().Id!=c.DisclosedDeviceId)throw new InvalidOperationException("Review changed output device");
            rhythm?.BeginSession(generation);audio=factory.Start();device=audio.Device;
            if(device.Id!=c.DisclosedDeviceId)throw new InvalidOperationException("Output changed during initialization");heartbeat=lastDeviceCheck=clock();state="capturing";
        }
        catch(Exception e){CloseAudio("start-error");owner=null;state="unavailable";error=SafeError(e);}
        return Frame(session);
    });
    public Task<Metrics> Stop(string session,string token,long expected)=>OnWorker(()=>
    {
        Authenticate(session,token);if(expected!=generation)throw new ApiException(409,"Stale generation");
        if(owner is not null&&owner!=session)throw new ApiException(409,"Capture belongs to another tab");
        CloseAudio("explicit-stop");owner=null;state="stopped";error=null;return Frame(session);
    });
    public Task<Metrics> Metrics(string session,string token,long expected)=>OnWorker(()=>
    {
        Authenticate(session,token);if(expected!=generation)throw new ApiException(409,"Stale generation");
        if(owner==session&&audio is not null)heartbeat=clock();
        return Frame(session);
    });
    Metrics Frame(string session)
    {
        var a=audio is not null?latest:null;
        // Read the original freshness operand exactly once, in the same capturing/nonzero-lastAudio branch.
        long? sourceNow=state=="capturing"&&lastAudio!=0?clock():null;
        string signal=state!="capturing"?"waiting":lastAudio==0?"waiting":sourceNow!.Value-lastAudio>250?"stale":a!.Rms<0.001?"silence":"sound";
        if(sourceNow is {} frameNow)sourceContinuity.Observe(frameNow,lastAudio,seq,"frame");
        if(signal=="stale")a=null;
        string attackStatus=state!="capturing"?"inactive":signal=="stale"?"stale":"priming";
        long? attackOverload=null;AttackSnapshotV1? attacks=null;
        if(state=="capturing"&&signal!="stale"&&a?.AttackSnapshot is {} snapshot)
        {
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            double age=System.Diagnostics.Stopwatch.GetElapsedTime(snapshot.ObservedTimestamp,now).TotalMilliseconds;
            if(ValidSnapshot(snapshot)&&snapshot.ObservedTimestamp>0&&snapshot.ObservedTimestamp<=now&&double.IsFinite(age)&&age>=0&&
                a.AttackOverloadCount is >=0 and <=9007199254740991&&a.AttackStatus is "available" or "priming" or "overload")
            {
                attackStatus=a.AttackStatus;attackOverload=a.AttackOverloadCount;
                if(attackStatus=="available")attacks=snapshot with{SnapshotAgeMs=age};
            }
            else attackStatus="stale"; // Untrusted timing/integrity: no fabricated zero age/count or events.
        }
        rhythm?.SetSourceSignal(signal);
        var learned=rhythm?.View(signal,state=="capturing");
        return new Metrics(session,generation,seq,observed,state,signal,a?.Rms??0,a?.Low??0,a?.Mid??0,a?.High??0,a?.Peak??0,a?.Spectrum??new double[64],device,error,attackStatus,attackOverload,attacks,
            learned?.Status??RhythmAvailability.Inactive,learned?.Model??UnconfiguredRhythm,learned?.Snapshot,sourceContinuity.Snapshot());
        static bool ValidSnapshot(AttackSnapshotV1 s)
        {
            const long max=9007199254740991;
            if(s.AnalysisEpoch is <1 or >max||s.SampleRate is <8000 or >192000||s.EndSampleIndex is <0 or >max||
                s.LastIssuedId is <0 or >max||s.ExpiredCount is <0 or >max||s.OverflowCount is <0 or >max||
                s.Events is null||s.Events.Count>16||!double.IsFinite(s.SnapshotAgeMs)||s.SnapshotAgeMs<0)return false;
            if(s.FirstRetainedId!=(s.Events.Count==0?null:s.Events[0].Id))return false;
            long previousId=0,previousOnset=-1;
            foreach(var e in s.Events)
            {
                if(e.Id<=previousId||e.Id>s.LastIssuedId||e.OnsetSampleIndex<0||e.OnsetSampleIndex<previousOnset||
                    e.OnsetSampleIndex>=e.PeakWindowEndSampleIndex||e.PeakWindowEndSampleIndex>e.ConfirmationEndSampleIndex||e.ConfirmationEndSampleIndex>s.EndSampleIndex||
                    e.Kind is not("low-attack" or "wide-attack" or "mixed")||!double.IsFinite(e.Strength)||e.Strength<0||e.Strength>1||
                    !double.IsFinite(e.AgeAtSnapshotMs)||e.AgeAtSnapshotMs<0||Math.Abs(e.AgeAtSnapshotMs-(s.EndSampleIndex-e.OnsetSampleIndex)*1000.0/s.SampleRate)>1e-8)return false;
                previousId=e.Id;previousOnset=e.OnsetSampleIndex;
            }
            return true;
        }
    }
    void Tick()
    {
        if(audio is null)return;
        string failureReason="owner-error";
        try
        {
            long ownerNow=clock();sourceContinuity.OwnerCheck(ownerNow,lastAudio,seq);
            if(ownerNow-heartbeat>=LeaseMs){CloseAudio("lease-expired");owner=null;state="stopped";error="Capture stopped: owning tab heartbeat expired";return;}
            if(clock()-lastDeviceCheck>=500)
            {
                lastDeviceCheck=clock();failureReason="device-error";if(!audio.IsDefaultDevice()){CloseAudio("device-change");owner=null;state="stopped";error="Default output changed; review the device and click Start again";return;}
            }
            failureReason="poll-error";sourceContinuity.EnterPoll(clock(),lastAudio,seq);
            var a=audio.Poll();if(a is not null){latest=a;seq++;observed=DateTimeOffset.UtcNow;long updateNow=clock();sourceContinuity.CompletePoll(updateNow,lastAudio,seq,true);lastAudio=updateNow;}
            else sourceContinuity.CompletePoll(clock(),lastAudio,seq,false);
        }
        catch(Exception e){sourceContinuity.FailedPoll();CloseAudio(failureReason);owner=null;state="error";error=SafeError(e);}
    }
    void CloseAudio(string reason){sourceContinuity.Close(reason,audio is not null);rhythm?.Stop();var old=audio;audio=null;latest=null;try{old?.Dispose();}catch(Exception){sourceContinuity.DisposeFailed();/* release attempted; do not restart automatically */}}
    void Work()
    {
        bool com=false;
        try
        {
            if(OperatingSystem.IsWindows()){Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero,0));com=true;}
            ready.TrySetResult(true);
            while(!commands.IsCompleted)
            {
                // Expiry is checked before requests, so a delayed heartbeat cannot revive expired capture.
                Tick();if(commands.TryTake(out var action,10)){Tick();action();}
            }
        }
        catch(Exception e){ready.TrySetException(e);throw;}
        finally { CloseAudio("dispose");if(com)CoUninitialize(); }
    }
    // One owner thread, fixed scalars and immutable first-gap snapshot. Never used to relax a product guard.
    sealed class SourceEvidence
    {
        const long SafeInteger=9_007_199_254_740_991;
        long generation,pollEntered,pollCompleted,nonNullUpdates,nullPolls,pollFailures,closes,failures,diagnosticErrors;
        long? observedMs,firstUpdateMs,lastUpdateMs,lastOwnerCheck,pollStart;double ownerMax,pollMax,updateMax;double? currentAge;
        bool saturated;SourceContinuityGapV1? firstGap;string? terminalReason;
        void Error(){if(diagnosticErrors<SafeInteger)diagnosticErrors++;else saturated=true;}
        void Inc(ref long value){if(value<0){Error();value=0;}if(value<SafeInteger)value++;else saturated=true;}
        void Safely(Action work){try{work();}catch{Error();}}
        bool Time(long now)
        {
            if(now<0||(observedMs is {} previous&&now<previous)){Error();return false;}
            observedMs=now;return true;
        }
        double Elapsed(long before,long now)
        {
            long delta=checked(now-before);if(delta<0||delta>SafeInteger){Error();return 0;}return delta;
        }
        public void Reset(long value)
        {
            generation=value;pollEntered=pollCompleted=nonNullUpdates=nullPolls=pollFailures=closes=failures=diagnosticErrors=0;
            observedMs=firstUpdateMs=lastUpdateMs=lastOwnerCheck=pollStart=null;ownerMax=pollMax=updateMax=0;currentAge=null;
            saturated=false;firstGap=null;terminalReason=null;if(value<1||value>SafeInteger)Error();
        }
        public void Observe(long now,long actualLastAudio,long seq,string phase)=>Safely(()=>ObserveCore(now,actualLastAudio,seq,phase));
        void ObserveCore(long now,long actualLastAudio,long seq,string phase)
        {
            if(!Time(now))return;
            if(actualLastAudio==0)return; // The existing pre-first-Analysis state is waiting, not fabricated silence/staleness.
            double age=Elapsed(actualLastAudio,now);currentAge=age;updateMax=Math.Max(updateMax,age);
            if(age>250&&firstGap is null)firstGap=new(phase,Text(now)!,Text(actualLastAudio)!,age,seq,pollEntered,pollCompleted);
        }
        public void OwnerCheck(long now,long actualLastAudio,long seq)=>Safely(()=>{
            if(lastOwnerCheck is {} before)ownerMax=Math.Max(ownerMax,Elapsed(before,now));lastOwnerCheck=now;
            ObserveCore(now,actualLastAudio,seq,"owner-entry");
        });
        public void EnterPoll(long now,long actualLastAudio,long seq)=>Safely(()=>{
            if(pollStart is not null)Error();Inc(ref pollEntered);pollStart=now;ObserveCore(now,actualLastAudio,seq,"poll-entry");
        });
        public void CompletePoll(long now,long actualLastAudio,long seq,bool hasAnalysis)=>Safely(()=>{
            Inc(ref pollCompleted);if(pollStart is {} before)pollMax=Math.Max(pollMax,Elapsed(before,now));else Error();pollStart=null;
            // Critical: inspect the previous source-update clock BEFORE replacing it, including a fresh/zero Analysis return.
            ObserveCore(now,actualLastAudio,seq,"poll-return");
            if(hasAnalysis){Inc(ref nonNullUpdates);firstUpdateMs??=now;lastUpdateMs=now;currentAge=0;if(now==0)Error();}
            else Inc(ref nullPolls);
        });
        public void FailedPoll()=>Safely(()=>{if(pollStart is not null){Inc(ref pollCompleted);Inc(ref pollFailures);pollStart=null;}});
        public void Close(string reason,bool hadAudio)=>Safely(()=>{
            if(generation==0)return;if(hadAudio)Inc(ref closes);terminalReason??=reason;
            if(reason is "poll-error" or "start-error" or "device-error" or "owner-error")Inc(ref failures);
        });
        public void DisposeFailed()=>Safely(()=>Inc(ref failures));
        static string? Text(long? n)=>n?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public SourceContinuityV1? Snapshot()=>generation==0?null:new(1,250,generation,"capture-owner-monotonic-ms",pollEntered,pollCompleted,nonNullUpdates,nullPolls,pollFailures,
            ownerMax,pollMax,updateMax,Text(firstUpdateMs),Text(lastUpdateMs),Text(observedMs),currentAge,firstGap,closes,failures,terminalReason,saturated,diagnosticErrors,
            nonNullUpdates>0&&!saturated&&diagnosticErrors==0&&failures==0);
    }
    static string SafeError(Exception e)=>e switch
    {
        COMException c=>$"Windows audio unavailable (0x{c.HResult:X8}); capture stopped",
        PlatformNotSupportedException=>"Windows WASAPI is required",
        NotSupportedException=>"Output mix format is unsupported; capture stopped",
        _=>"Audio capture failed; capture stopped"
    };
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;commands.CompleteAdding();
        if(!thread.Join(5000))throw new TimeoutException("Audio worker did not stop");commands.Dispose();
    }
    [DllImport("ole32.dll")]static extern int CoInitializeEx(IntPtr reserved,uint flags);
    [DllImport("ole32.dll")]static extern void CoUninitialize();
}