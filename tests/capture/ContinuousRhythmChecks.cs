using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MusicWorld;
static class ContinuousRhythmChecks
{
    // Actual CaptureService with a controlled monotonic clock and one-call managed source, no COM/HTTP/model.
    public static async Task SourceContinuity()
    {
        int n=0;void Check(bool ok,string name){if(!ok)throw new InvalidOperationException(name);n++;Console.WriteLine("PASS "+name);}
        SourceContinuityV1 C(Metrics m)=>m.SourceContinuity??throw new InvalidOperationException("Missing source evidence");
        static object Evidence(CaptureService c)=>typeof(CaptureService).GetField("sourceContinuity",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(c)!;
        static SourceContinuityV1 Raw(CaptureService c){var e=Evidence(c);return (SourceContinuityV1)e.GetType().GetMethod("Snapshot")!.Invoke(e,null)!;}
        var analysis=new Analysis(.2,.1,.2,.3,.4,new double[64]);var zero=new Analysis(0,0,0,0,0,new double[64]);
        var f=new ContinuityFactory();long now=1000;using(var c=new CaptureService(f,()=>Interlocked.Read(ref now)))
        {
            var session=await c.Session();Check((await c.Metrics(session.SessionId,session.Token,0)).SourceContinuity is null,"No generation has no evidence or capture");
            var request=new StartRequest(0,Guid.NewGuid().ToString());var start=await c.Start(session.SessionId,session.Token,request);
            Check(start.Signal=="waiting"&&C(start).FirstUpdateOwnerMs is null&&C(start).CurrentUpdateAgeMs is null&&!C(start).ProofUsable,"Pre-first-Analysis remains waiting, not synthetic silence");
            f.Next=()=>analysis;var first=await c.Metrics(session.SessionId,session.Token,1);long seq=first.Seq;
            Check(first.Rms==analysis.Rms&&ReferenceEquals(first.Spectrum,analysis.Spectrum)&&C(first).NonNullUpdates==1,"Same original Analysis values/spectrum and one update");
            Interlocked.Exchange(ref now,1250);var exact=await c.Metrics(session.SessionId,session.Token,1);
            Check(exact.Signal=="sound"&&exact.Seq==seq&&C(exact).FirstGap is null&&C(exact).UpdateMaxGapMs==250,"Exactly250 valid; no invented seq or firstgap");
            Interlocked.Exchange(ref now,1251);var stale=await c.Metrics(session.SessionId,session.Token,1);var gap=C(stale).FirstGap;
            Check(stale.Signal=="stale"&&stale.Seq==seq&&gap is {AgeMs:251}&&C(stale).UpdateMaxGapMs==251,"251 null-source gap latched with original stale rule");
            f.Next=()=>zero;Interlocked.Exchange(ref now,1252);var recovered=await c.Metrics(session.SessionId,session.Token,1);
            Check(recovered.Signal=="silence"&&recovered.Seq==seq+1&&C(recovered).CurrentUpdateAgeMs==0&&C(recovered).FirstGap==gap,"Actual zero Analysis updates; recovery cannot erase firstgap");
            var replay=await c.Start(session.SessionId,session.Token,request);Check(C(replay).FirstGap==gap&&f.Starts==1,"Duplicate Start preserves evidence and one source Start");
            string json=JsonSerializer.Serialize(C(replay),new JsonSerializerOptions(JsonSerializerDefaults.Web));using(var d=JsonDocument.Parse(json))
            {var x=d.RootElement;Check(x.GetProperty("version").GetInt32()==1&&x.GetProperty("gapPolicyMs").GetInt32()==250&&x.GetProperty("observedOwnerMs").ValueKind==JsonValueKind.String&&x.GetProperty("firstGap").GetProperty("lastUpdateOwnerMs").ValueKind==JsonValueKind.String,"Actual DTO serializes fixedversion/policy and opaque clock strings");}
            var stop=await c.Stop(session.SessionId,session.Token,1);var frozen=C(stop);Interlocked.Exchange(ref now,2000);var after=await c.Metrics(session.SessionId,session.Token,1);
            Check(stop.State=="stopped"&&stop.Rms==0&&f.Disposals==1&&frozen.FirstGap==gap&&frozen.Closes==1&&frozen.TerminalReason=="explicit-stop"&&C(after)==frozen&&f.Polls==frozen.PollEntered,"Stop releases once; all source evidence frozen after close");
            f.Next=()=>analysis;var next=await c.Start(session.SessionId,session.Token,new(1,Guid.NewGuid().ToString()));next=await c.Metrics(session.SessionId,session.Token,2);
            Check(C(next).Generation==2&&C(next).FirstGap is null&&C(next).UpdateMaxGapMs==0&&C(next).Closes==0&&f.Starts==2,"Only accepted new generation resets all evidence");
            Interlocked.Exchange(ref now,4501);var expired=await c.Metrics(session.SessionId,session.Token,2);
            Check(expired.State=="stopped"&&expired.Error!.Contains("heartbeat expired")&&C(expired).TerminalReason=="lease-expired"&&C(expired).Closes==1,"Lease2500 policy/reason retained; no recovery or source fabrication");
        }
        // A fresh non-null return after a scheduling gap MUST retain it, even though Frame reports fresh sound.
        foreach(bool insidePoll in new[]{false,true})
        {
            long tick=1000;var source=new ContinuityFactory();using var c=new CaptureService(source,()=>Interlocked.Read(ref tick));var session=await c.Session();
            await c.Start(session.SessionId,session.Token,new(0,Guid.NewGuid().ToString()));source.Next=()=>analysis;await c.Metrics(session.SessionId,session.Token,1);
            if(insidePoll)source.Next=()=>{Interlocked.Add(ref tick,300);return analysis;};
            else {source.Next=()=>analysis;Interlocked.Exchange(ref tick,1300);}
            var m=await c.Metrics(session.SessionId,session.Token,1);var e=C(m);
            Check(m.Signal=="sound"&&e.CurrentUpdateAgeMs==0&&e.FirstGap is {AgeMs:300}&&e.UpdateMaxGapMs==300,"Fresh recovery retains300ms gap, insidePoll="+insidePoll);
            Check(!insidePoll||e.PollMaxMs==300,"Actual long nonnull Poll duration retained");
        }
        // A delayed observer receipt is not a producer gap if real owner updates continued throughout that interval.
        {
            long tick=1000;var source=new ContinuityFactory();using var c=new CaptureService(source,()=>Interlocked.Read(ref tick));var session=await c.Session();await c.Start(session.SessionId,session.Token,new(0,Guid.NewGuid().ToString()));
            source.Next=()=>analysis;await c.Metrics(session.SessionId,session.Token,1);
            for(int i=0;i<12;i++){source.Next=()=>analysis;Interlocked.Add(ref tick,i==11?5:10);await c.Metrics(session.SessionId,session.Token,1);}
            var m=await c.Metrics(session.SessionId,session.Token,1);var e=C(m);Check(e.ObservedOwnerMs=="1115"&&e.NonNullUpdates==13&&e.UpdateMaxGapMs<=10&&e.FirstGap is null&&e.ProofUsable,"115ms hypothetical observer delay with actual continued source updates is not a sourcegap (no HTTPtiming claim)");
            Check(e.PollCompleted==e.NonNullUpdates+e.NullPolls+e.PollFailures&&e.PollEntered==e.PollCompleted,"Owner-atomic completed-return count identity (delegate count compared only after Stop)");
            var evidence=Evidence(c);evidence.GetType().GetField("pollEntered",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.SetValue(evidence,9007199254740991L);
            m=await c.Metrics(session.SessionId,session.Token,1);Check(C(m).CounterSaturated&&!C(m).ProofUsable&&C(m).PollEntered==9007199254740991L,"Safe counter saturates, never wraps or grants continuity proof");
        }
        foreach(string kind in new[]{"device","poll","start","clock"})
        {
            long tick=1000;var source=new ContinuityFactory{FailStart=kind=="start"};using var c=new CaptureService(source,()=>Interlocked.Read(ref tick));var session=await c.Session();var m=await c.Start(session.SessionId,session.Token,new(0,Guid.NewGuid().ToString()));
            if(kind!="start")
            {
                source.Next=()=>analysis;await c.Metrics(session.SessionId,session.Token,1);
                if(kind=="device"){source.Default=false;Interlocked.Exchange(ref tick,1501);}
                if(kind=="poll")source.Next=()=>throw new IOException("PRIMARY_MANAGED_SENTINEL");
                if(kind=="clock")Interlocked.Exchange(ref tick,999);
                m=await c.Metrics(session.SessionId,session.Token,1);
            }
            var e=C(m);
            if(kind=="device")Check(m.State=="stopped"&&e.TerminalReason=="device-change"&&e.Closes==1,"Default-device stop preserved, not stale-to-silence");
            if(kind=="poll")Check(m.State=="error"&&e.TerminalReason=="poll-error"&&e.Failures==1&&e.PollFailures==1&&e.PollCompleted==e.NonNullUpdates+e.NullPolls+e.PollFailures&&!e.ProofUsable,"Thrown Poll completion/failure retained before cleanup, API error unchanged");
            if(kind=="start")Check(m.State=="unavailable"&&e.TerminalReason=="start-error"&&e.Failures==1&&!e.ProofUsable,"Start failure retained without fabricated Analysis");
            if(kind=="clock")Check(e.DiagnosticErrors>0&&!e.ProofUsable,"Invalid/backward diagnostic clock invalidates proof without changing source guard");
            var before=e.FirstGap;c.Dispose();var saved=Raw(c);Check(saved.FirstGap==before&&saved.TerminalReason is not null,"Dispose retains prior cause/evidence, kind="+kind);
        }
        Console.WriteLine(JsonSerializer.Serialize(new{status="SOURCE_CONTINUITY_MANAGED_CHECKS_PASSED",checks=n,modelCalls=0,wasapiCalls=0,httpCalls=0,hostLaunches=0}));
    }
    sealed class ContinuityFactory:ILoopbackFactory
    {
        public Func<Analysis?>? Next;public bool Default=true,FailStart;public int Starts,Disposals,Polls;
        public DeviceInfo Probe()=>new("fixed-managed-source","managed","synthetic-verification",44100,1);
        public ILoopback Start(){Starts++;if(FailStart)throw new IOException("MANAGED_START_FAILURE");return new Loop(this);}
        sealed class Loop(ContinuityFactory f):ILoopback
        {
            public DeviceInfo Device=>f.Probe();
            public Analysis? Poll(){Interlocked.Increment(ref f.Polls);return Interlocked.Exchange(ref f.Next,null)?.Invoke();}
            public bool IsDefaultDevice()=>f.Default;
            public void Dispose()=>f.Disposals++;
        }
    }
    public static int Run()
    {
        int count=0;
        void Check(bool ok){if(!ok)throw new Exception("continuous-v2 check "+count);count++;}
        void Reject(Action a){try{a();}catch(Exception e)when(e is InvalidDataException or JsonException or InvalidOperationException or FormatException or OverflowException){count++;return;}throw new Exception("Expected continuous refusal");}
        string Good()=>JsonSerializer.Serialize(new{op="pcm",protocolVersion=2,epoch=1,inputEnd=4800,frames=3,state="available",lastId=1,frequency=10000000,inputQpc="1003",emitQpc="1006",
            events=new[]{new{id=1,kind="beat",target=4790,supportEnd=4800,inputQpc="1003",decisionQpc="1004",emitQpc="1005"}},
            workerState=new{frames=3,convCaches=4,temporalCaches=9,stateBytes=1000,stateCapBytes=16777216,minTemporalKeys=3,maxTemporalKeys=3,featureSamples=100,featureRanges=1,decoderBeatValues=3,decoderDownbeatValues=3}});
        WorkerRhythmReply Parse(string text){using var d=PythonRhythmWorker.ParseOwnedReply(Encoding.UTF8.GetBytes(text));return PythonRhythmWorker.ParseReply(d.RootElement,1002,1007);}
        var good=Good();Check(Parse(good).Frames==3);
        foreach(var (path,value) in new (string,JsonNode?)[]{("protocolVersion",JsonValue.Create(1)),("frames",JsonValue.Create(true)),("frames",JsonValue.Create(1440001)),("epoch",JsonValue.Create(9007199254740992L)),("state",JsonValue.Create("limit")),("inputQpc",JsonValue.Create("+1003"))})
        {var n=JsonNode.Parse(good)!;n[path]=value;Reject(()=>Parse(n.ToJsonString()));}
        foreach(var key in new[]{"frames","convCaches","temporalCaches","stateBytes","stateCapBytes","minTemporalKeys","maxTemporalKeys","featureSamples","featureRanges","decoderBeatValues","decoderDownbeatValues"})
        {var n=JsonNode.Parse(good)!;n["workerState"]![key]=long.MaxValue;Reject(()=>Parse(n.ToJsonString()));}
        Reject(()=>Parse(good.Replace("\"frames\":3","\"frames\":3,\"frames\":3")));
        Reject(()=>Parse(good.Replace("\"target\":4790","\"target\":4790,\"target\":4790")));
        Reject(()=>Parse(good.Replace("4790","NaN")));
        Reject(()=>Parse(good.Replace("\"frames\":3","\"frames\":3.0")));
        using var rt=new ZeroRhythmRuntime(()=>throw new Exception("must not initialize"),new SystemRhythmClock(),false);
        var m=rt.View("waiting",false).Model;Check(m.ProtocolVersion==2&&m.AnalysisMode=="continuous"&&m.MaxAnalysisFrames is null&&m.MaxFeatureIndex==1439999&&m.WorkerState is null);
        string wire=JsonSerializer.Serialize(m,new JsonSerializerOptions(JsonSerializerDefaults.Web));Check(wire.Contains("\"maxAnalysisFrames\":null")&&wire.Contains("\"protocolVersion\":2"));
        long next=9007199254740990;Check(ZeroRhythmRuntime.NextChecked(ref next)==9007199254740991);Reject(()=>ZeroRhythmRuntime.NextChecked(ref next));
        var stages=new object[]{new{stage=0,wallMs=1,wheelMembers=15599,verifiedBytes=510142662},new{stage=1,wallMs=1,threads=2,interopThreads=1},new{stage=2,wallMs=1,checkpointBytes=25397957,pickleOpcodes=20957},new{stage=3,wallMs=1,stateTensors=166,stateElements=2101357},new{stage=4,wallMs=1},new{stage=5,wallMs=1,parameters=2099960},new{stage=6,wallMs=1},new{stage=7,wallMs=1}};
        var init=JsonSerializer.Serialize(new{pythonTotalMs=10,pythonStageSumMs=8,pythonResidualMs=2,failedStage=(int?)null,stages});
        using(var d=PythonRhythmWorker.ParseOwnedReply(Encoding.UTF8.GetBytes(init)))Check(PythonRhythmWorker.ParseInitialization(d.RootElement,true,1,2,3,4).Stages.Count==8);
        var partial=JsonSerializer.Serialize(new{pythonTotalMs=2,pythonStageSumMs=1,pythonResidualMs=1,failedStage=1,stages=stages.Take(1).ToArray()});
        using(var d=PythonRhythmWorker.ParseOwnedReply(Encoding.UTF8.GetBytes(partial)))Check(PythonRhythmWorker.ParseInitialization(d.RootElement,false,1,2,3,4).FailedStage==1);
        using(var d=PythonRhythmWorker.ParseOwnedReply(Encoding.UTF8.GetBytes(init.Replace("\"pythonResidualMs\":2","\"pythonResidualMs\":3"))))Reject(()=>PythonRhythmWorker.ParseInitialization(d.RootElement,true,1,2,3,4));
        foreach(bool failIdle in new[]{false,true})
        {
            var fake=new InitStopWorker(failIdle);using var runtime=new ZeroRhythmRuntime(()=>fake,new SystemRhythmClock());
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(44100,1);
            if(!fake.Entered.Wait(2000))throw new TimeoutException("Fake init");
            runtime.Stop();fake.Release.Set();long deadline=Environment.TickCount64+2000;
            while(runtime.View("waiting",false).Model.State==RhythmModelState.Preparing&&Environment.TickCount64<deadline)Thread.Sleep(2);
            Check(fake.Idles==1&&runtime.View("waiting",false).Model.State==(failIdle?RhythmModelState.Error:RhythmModelState.Ready));
            if(failIdle)Check(fake.Disposed&&runtime.View("waiting",false).Snapshot is null);
        }
        count+=TimingChecks();
        Console.WriteLine(JsonSerializer.Serialize(new{status="PASS_CONTINUOUS_V2_CHEAP",checks=count,modelCalls=0,hosts=0,audio=0}));return count;
    }
    static RhythmModelInfo InputLagExample(bool future,bool leftClipped=false,bool failCpu=false)
    {
        const long origin=long.MaxValue-100_000; // Exact opaque strings beyond JavaScript integer range.
        int count=future||leftClipped?1:64;
        var tracker=new RhythmTimingTracker(1000,1);
        for(int i=0;i<count;i++)
        {
            bool sampled=i is 0 or 7 or 50 or 63;
            tracker.Complete(new RhythmServiceStamp{Epoch=2,Start=i*10,End=i*10+10,Observed=origin+990+i*100,Enqueue=origin+991+i*100,
                Dequeue=origin+1000+i*100,PrePush=origin+1001+i*100,Send=origin+1002+i*100,Input=origin+1003+i*100,Emit=origin+1008+i*100,
                Receipt=origin+1010+i*100,Returned=origin+1018+i*100,Finished=origin+1019+i*100,MemoryStart=sampled?origin+1011+i*100:0,MemoryEnd=sampled?origin+1013+i*100:0,
                FramesBefore=i/2,FramesAfter=(i+1)/2,PushReturned=true,Validated=true,
                Cpu=sampled?new WorkerCpuSample(origin+1014+i*100,origin+1017+i*100,10_000_000+i*156_250,failCpu&&i==63?2:1):default});
        }
        long observed=origin+(future?2302:leftClipped?999:10000),dequeue=origin+(future?2300:leftClipped?1299:10300);
        long guardA=dequeue+1,guardB=dequeue+2;
        var pool=new MonoRhythmPool(441);using var block=new MonoRhythmBlock(pool,pool.Rent()!,441,2,44100,count*10,observed,observed+1);
        block.StampEnqueue(observed+2,tracker);tracker.Submitted(4);tracker.Dequeued(block,dequeue);
        var clock=new SequenceClock(guardA,guardB);
        if(!ZeroRhythmRuntime.InputLag(clock,observed,out long first,out long second))throw new Exception("Actual guard fixture must fault");
        var timing=tracker.FreezeFault(block,dequeue,first,second,4,new RhythmSource(2,44100,count*10+1000,guardA-10,1,0,true));
        return new RhythmModelInfo("private-provider-must-not-survive",RhythmModelState.Error,15,"worker-input-lag",8,0,0,0,0,2,0,RuntimeTiming:timing);
    }
    public static void EmitInputLagWire(string output)
    {
        // One maximum64-row shape plus the distinct one-row future branch, within the EXISTING64KiB fixture cap.
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{schema="synthetic-server-input-lag-v1",tooOld=InputLagExample(false),future=InputLagExample(true)},new JsonSerializerOptions(JsonSerializerDefaults.Web));
        if(bytes.Length>65536)throw new Exception("Bounded timing fixture");
        using var file=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None);file.Write(bytes);file.Flush(true);
        Console.WriteLine("ACTUAL_SERVER_INPUT_LAG_DTO_SERIALIZED no model/audio/process");
    }
    static int TimingChecks()
    {
        int n=0;void Check(bool x){if(!x)throw new Exception("Timing check "+n);n++;}
        void Until(Func<bool> f){long end=Environment.TickCount64+3000;while(!f()){if(Environment.TickCount64>end)throw new TimeoutException("Timing fake worker");Thread.Sleep(1);}}
        foreach(var test in new (long Observed,long A,long B,bool Expected,int Reads)[]{(1001L,1000L,0L,true,1),(1000L,1000L,1250L,false,2),(1000L,1000L,1251L,true,2)})
        {
            var clock=new SequenceClock(test.A,test.B);bool value=ZeroRhythmRuntime.InputLag(clock,test.Observed,out long first,out long second);
            Check(value==test.Expected&&clock.Reads==test.Reads&&first==test.A&&second==(test.Reads==1?0:test.B));
        }
        var measuredClock=new TimingClock();var memory=new RhythmWorkerMemory(2147483648,100,200);int calls=0;
        var got=PythonRhythmWorker.MeasureMemoryTimed(measuredClock,()=>{calls++;measuredClock.Advance(31);return memory;},out var sample);
        Check(ReferenceEquals(got,memory)&&calls==1&&sample.End-sample.Start==31);
        var sentinel=new InvalidOperationException("measure sentinel");WorkerMemorySample failureSample=default;
        try{PythonRhythmWorker.MeasureMemoryTimed(measuredClock,()=>{calls++;measuredClock.Advance(17);throw sentinel;},out failureSample);throw new Exception("Expected measure failure");}
        catch(InvalidOperationException e){Check(ReferenceEquals(e,sentinel)&&calls==2&&failureSample.End-failureSample.Start==17);}
        var cpu=PythonRhythmWorker.MeasureCpuTimed(measuredClock,()=>{measuredClock.Advance(3);return 123456789L;});
        Check(cpu.Status==1&&cpu.Ticks==123456789&&cpu.End-cpu.Start==3);
        var cpuFailed=PythonRhythmWorker.MeasureCpuTimed(measuredClock,()=>{measuredClock.Advance(7);throw sentinel;});
        Check(cpuFailed.Status==2&&cpuFailed.End-cpuFailed.Start==7); // Optional query failure did NOT throw.
        var cpuInvalid=PythonRhythmWorker.MeasureCpuTimed(measuredClock,()=>-1);Check(cpuInvalid.Status==3);
        var maxShape=InputLagExample(false).RuntimeTiming!;
        Check(maxShape.Fault!.PreviousServices.Count==64&&maxShape.Fault.Coverage is {Status:"COVERED",Contiguous:true,CoversFailedObservation:true});
        Check(maxShape.Fault.PreviousServices[1].FramesAfter-maxShape.Fault.PreviousServices[1].FramesBefore==1&&maxShape.Fault.PreviousServices[0].FramesAfter==0);
        Check(maxShape.Fault.CpuSamples is {Count:4}&&maxShape.Fault.CpuAvailability=="available"&&maxShape.Fault.CpuTicksPerSecond==10_000_000&&maxShape.QpcFrequency==1000);
        var samples=maxShape.Fault.CpuSamples!;
        Check(long.Parse(samples[2].SampleStartQpc)-long.Parse(samples[1].SampleEndQpc)==4297); // Actual irregular gap, not a500ms promise.
        Check(maxShape.MaxServiceMemorySampleMs==2&&maxShape.MaxCpuQueryMs==3);
        Check(InputLagExample(true).RuntimeTiming!.Fault!.Coverage is {Status:"UNKNOWN",CoversFailedObservation:false});
        Check(InputLagExample(false,true).RuntimeTiming!.Fault!.Coverage is {Status:"LEFT_CLIPPED",CoversFailedObservation:false});
        var unavailableCpu=InputLagExample(false,false,true).RuntimeTiming!;
        Check(unavailableCpu.Fault is {CpuAvailability:"unavailable",CpuStatus:2}&&unavailableCpu.Fault.CpuSamples!.Count==3&&unavailableCpu.CpuQueryFailures==1);
        // Direct actual accumulator: fixed ring wrap and immutable pre-cleanup snapshot.
        var tracker=new RhythmTimingTracker(1000,7);
        for(int i=0;i<70;i++)tracker.Complete(new RhythmServiceStamp{Epoch=2,Start=i*10,End=i*10+10,Dequeue=1000+i*100,PrePush=1001+i*100,Send=1002+i*100,Input=1003+i*100,Emit=1008+i*100,Receipt=1010+i*100,Returned=1014+i*100,Finished=1015+i*100,MemoryStart=1011+i*100,MemoryEnd=1013+i*100,PushReturned=true,Validated=i!=69,ResetAttempted=i==0});
        var pool=new MonoRhythmPool(441);using var b=new MonoRhythmBlock(pool,pool.Rent()!,441,2,44100,5292,2000,2001);b.StampEnqueue(2002,tracker);
        tracker.Submitted(4);tracker.Dequeued(b,2300);
        var frozen=tracker.FreezeFault(b,2300,2301,2302,4,new RhythmSource(2,44100,6000,2290,1,0,true));
        Check(frozen.QpcFrequency==1000);
        Check(frozen.MaxObservedToTapEntryMs==1&&frozen.MaxTapEntryToEnqueueAttemptMs==1&&frozen.MaxEnqueueAttemptToDequeueMs==298);
        Check(frozen.CompletedServiceAttempts==70&&frozen.ServiceRowsOmitted==6&&frozen.Fault!.PreviousServices.Count==64);
        Check(frozen.Fault!.PreviousServices[0].Start==60&&frozen.Fault.PreviousServices[63].Start==690&&!frozen.Fault.PreviousServices[63].ReplyValidated);
        Check(frozen.Fault.Branch==2&&frozen.Fault.ObservedQpc=="2000"&&frozen.Fault.TapEntryQpc=="2001"&&frozen.Fault.EnqueueAttemptQpc=="2002"&&frozen.Fault.DequeueQpc=="2300"&&frozen.Fault.FutureGuardNowQpc=="2301"&&frozen.Fault.AgeGuardNowQpc=="2302");
        Check(frozen.MaxCompletedServiceMs==15&&frozen.MaxWorkerInputToEmitMs==5&&frozen.MaxReceiptToPushReturnMs==4&&frozen.MaxServiceMemorySampleMs==2);
        var future=tracker.FreezeFault(b,2300,1999,0,4,new RhythmSource(2,44100,6000,2290,1,0,true));Check(future.Fault is {Branch:1,AgeGuardNowQpc:null,FutureGuardNowQpc:"1999"});
        var invalidClock=new RhythmTimingTracker(0,1).View();Check(invalidClock.QpcFrequency is null&&invalidClock.InvalidTimingIntervals==1&&!JsonSerializer.Serialize(invalidClock).Contains("NaN"));
        string before=JsonSerializer.Serialize(frozen,new JsonSerializerOptions(JsonSerializerDefaults.Web));tracker.Complete(new RhythmServiceStamp{Epoch=3,Start=999,End=1000,Dequeue=3000,Finished=3020});b.Dispose();
        Check(before==JsonSerializer.Serialize(frozen,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        using(var json=JsonDocument.Parse(before))
        {var row=json.RootElement.GetProperty("fault");Check(row.GetProperty("observedQpc").ValueKind==JsonValueKind.String&&row.GetProperty("previousServices").GetArrayLength()==64);Check(!before.Contains("NaN")&&!before.Contains("Infinity")&&!before.Contains("buffer",StringComparison.OrdinalIgnoreCase));}
        // Actual SourceTap/runtime forwarding, no worker process or model. Same source values/order/count.
        var parityClock=new TimingClock();var parityWorker=new TimingWorker(parityClock,false);
        using(var runtime=new ZeroRhythmRuntime(()=>parityWorker,parityClock))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(44100,2);Until(()=>runtime.View("waiting",true).Model.State==RhythmModelState.Ready);
            var stereo=Enumerable.Range(0,441*12).SelectMany(_=>new[]{.25f,.75f}).ToArray();tap.Add(stereo,parityClock.Now);Until(()=>Volatile.Read(ref parityWorker.Calls)==12&&runtime.View("waiting",true).Model.RuntimeTiming!.CompletedServiceAttempts==12);
            Check(parityWorker.Ends.SequenceEqual(Enumerable.Range(1,12).Select(i=>(long)i*441))&&parityWorker.Values.All(v=>v==.5f)&&parityWorker.Values.Count==441*12);
            var t=runtime.View("waiting",true).Model.RuntimeTiming!;Check(t.FirstSource is {Epoch:1,Start:0,End:441,ObservedQpc:"10000",TapEntryQpc:"10000",EnqueueAttemptQpc:"10000",DequeueQpc:"10000"});
            Check(t.SubmittedBlocks==12&&t.DequeuedBlocks==12&&t.CompletedServiceAttempts==12&&t.Fault is null&&t.MaxReservedQueueDepth<=32&&t.ServiceRowsOmitted==0);
            Check(parityWorker.LastReply is {InputEnd:5292,Frames:4,LastId:0}&&runtime.View("waiting",true).Model.QueueOverflows==0);
            runtime.Stop();int prior=parityWorker.Calls;tap.Add(stereo,parityClock.Now);Check(parityWorker.Calls==prior&&runtime.View("waiting",false).Snapshot is null);
        }
        // Actual stale-input fault after one deliberately held fake service: snapshot survives drain/dispose.
        var lagClock=new TimingClock();var lagWorker=new TimingWorker(lagClock,true);var lagRuntime=new ZeroRhythmRuntime(()=>lagWorker,lagClock);
        lagRuntime.BeginSession(9);using(var tap=lagRuntime.CreateSourceTap(44100,1))
        {
            Until(()=>lagRuntime.View("waiting",true).Model.State==RhythmModelState.Ready);tap.Add(new float[882],lagClock.Now);
            Check(lagWorker.Entered.Wait(2000));lagClock.Advance(300);lagWorker.Release.Set();Until(()=>lagRuntime.View("waiting",true).Model.State==RhythmModelState.Error&&lagWorker.Disposed);
            var t=lagRuntime.View("waiting",true).Model.RuntimeTiming!;
            Check(t.Fault is {Branch:2,Epoch:1,Start:441,End:882}&&t.Fault.PreviousServices.Count==1&&lagWorker.Calls==1&&lagWorker.Disposed);
            var row=t.Fault!.PreviousServices[0];Check(row.ParentSendQpc=="10000"&&row.WorkerInputQpc=="10000"&&row.WorkerEmitQpc=="10300"&&row.ParentReceiptQpc=="10300"&&row.MemorySampleStartQpc=="10300"&&row.MemorySampleEndQpc=="10331");
            Check(t.MaxWorkerInputToEmitMs==300&&t.MaxServiceMemorySampleMs==31&&t.MaxReceiptToPushReturnMs==31&&t.Fault.ReservedAfterDequeue==0);
            string exact=JsonSerializer.Serialize(t);lagRuntime.Stop();lagRuntime.Dispose();Check(ReferenceEquals(t,lagRuntime.View("waiting",false).Model.RuntimeTiming)&&exact==JsonSerializer.Serialize(t)&&lagRuntime.View("waiting",false).Snapshot is null&&lagWorker.Calls==1);
        }
        return n;
    }
    sealed class SequenceClock(params long[] values):IRhythmClock
    {public int Reads;public long Frequency=>1000;public bool Compatible=>true;public long Now=>values[Reads++];}
    sealed class TimingClock:IRhythmClock
    {long now=10000;public long Frequency=>1000;public bool Compatible=>true;public long Now=>Interlocked.Read(ref now);public void Advance(long n)=>Interlocked.Add(ref now,n);}
    sealed class TimingWorker(TimingClock clock,bool held):IRhythmWorker
    {
        public ManualResetEventSlim Entered=new(false),Release=new(false);public int Calls;public bool Disposed;public List<long> Ends=new();public List<float> Values=new();public WorkerRhythmReply? LastReply;public WorkerMemorySample LastPushMemorySample{get;private set;}
        public void Initialize(){}public void Reset(long epoch,int sampleRate){}public void Idle(){}
        public WorkerRhythmReply Push(MonoRhythmBlock b)
        {
            long sent=clock.Now;Ends.Add(b.End);Values.AddRange(b.Buffer.AsSpan(0,b.Count).ToArray());
            if(held){Entered.Set();if(!Release.Wait(2000))throw new TimeoutException("Held fake push");}
            long emit=clock.Now;LastPushMemorySample=default;
            if(held){long start=clock.Now;clock.Advance(31);LastPushMemorySample=new(start,clock.Now);}
            LastReply=new(b.Epoch,b.End,Math.Max(0,b.End*50/b.Rate-2),"available",0,clock.Frequency,sent,emit,sent,emit,Array.Empty<WorkerRhythmEvent>());Interlocked.Increment(ref Calls);return LastReply;
        }
        public void Dispose(){Disposed=true;Release.Set();}
    }
    sealed class InitStopWorker(bool failIdle):IRhythmWorker
    {
        public ManualResetEventSlim Entered=new(false),Release=new(false);public int Idles;public bool Disposed;
        public void Initialize(){Entered.Set();if(!Release.Wait(2000))throw new TimeoutException();}
        public void Idle(){Idles++;if(failIdle)throw new InvalidDataException("Synthetic idle failure");}
        public void Reset(long epoch,int sampleRate)=>throw new Exception("No PCM permitted");
        public WorkerRhythmReply Push(MonoRhythmBlock block)=>throw new Exception("No PCM permitted");
        public void Dispose(){Disposed=true;Release.Set();}
    }
}
