using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using MusicWorld;

static class RhythmChecks
{
    public static async Task<int> Run()
    {
        int n=0;
        void Check(bool value,string name){if(!value)throw new Exception("FAIL synthetic rhythm "+name);n++;Console.WriteLine("PASS synthetic rhythm "+name);}
        async Task Until(Func<bool> condition){long end=Environment.TickCount64+3000;while(!condition()){if(Environment.TickCount64>end)throw new TimeoutException("Synthetic rhythm worker");await Task.Delay(2);}}
        void Reject(Action action,string name){try{action();}catch(Exception e) when(e is InvalidDataException or JsonException or InvalidOperationException){Check(true,name);return;}throw new Exception("Expected rhythm refusal "+name);}
        var pool=new MonoRhythmPool(480);var buffer=pool.Rent()!;using var block=new MonoRhythmBlock(pool,buffer,480,1,48000,4320,1000);
        const string good="{\"op\":\"pcm\",\"protocolVersion\":2,\"workerState\":{\"frames\":3,\"convCaches\":4,\"temporalCaches\":9,\"stateBytes\":1000,\"stateCapBytes\":16777216,\"minTemporalKeys\":3,\"maxTemporalKeys\":3,\"featureSamples\":100,\"featureRanges\":1,\"decoderBeatValues\":3,\"decoderDownbeatValues\":3},\"epoch\":1,\"inputEnd\":4800,\"frames\":3,\"state\":\"available\",\"lastId\":1,\"frequency\":10000000,\"inputQpc\":\"1003\",\"emitQpc\":\"1006\",\"events\":[{\"id\":1,\"kind\":\"beat\",\"target\":4790,\"supportEnd\":4800,\"inputQpc\":\"1003\",\"decisionQpc\":\"1004\",\"emitQpc\":\"1005\"}]}";
        using(var doc=JsonDocument.Parse(good))
        {
            var reply=PythonRhythmWorker.ParseReply(doc.RootElement,1002,1007);ZeroRhythmRuntime.ValidateReply(reply,block,10000000,0);
            Check(reply.Events.Count==1,"actual JSON reply parser and QPC bracket");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply with{Epoch=2},block,10000000,0),"wrong epoch");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply with{Frequency=1000},block,10000000,0),"wrong QPC frequency");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply with{ParentReceiptQpc=1004},block,10000000,0),"future child emission");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply with{InputEnd=4801},block,10000000,0),"wrong input end");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply with{LastId=2},block,10000000,0),"missing raw event cannot imply completed highwater");
            Reject(()=>ZeroRhythmRuntime.ValidateReply(reply,block,10000000,1),"duplicate raw ID");
        }
        byte[] recycled=Encoding.UTF8.GetBytes("{\"op\":\"pcm\"}");
        using(var owned=PythonRhythmWorker.ParseOwnedReply(recycled))
        {Array.Clear(recycled);Check(owned.RootElement.GetProperty("op").GetString()=="pcm","parsed reply survives pipe buffer clearing");}
        byte[] line=new byte[32];using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"ok\":1}\n")))
        {int size=await PythonRhythmWorker.ReadLineBounded(stream,line,CancellationToken.None);Check(Encoding.UTF8.GetString(line,0,size)=="{\"ok\":1}","actual bounded stdout reader");}
        foreach(var text in new[]{new string('x',33),"{}\n{}\n"})
        {using var stream=new MemoryStream(Encoding.UTF8.GetBytes(text));try{await PythonRhythmWorker.ReadLineBounded(stream,line,CancellationToken.None);throw new Exception("Expected bounded refusal");}catch(InvalidDataException){Check(true,"oversize or extra stdout line refused");}}
        var json=JsonSerializer.Serialize(new RhythmView(RhythmAvailability.Available,new("zero-local",RhythmModelState.Ready,12,null,0,0,0,0,0,0,0),null),new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Check(json.Contains("\"status\":\"available\"")&&json.Contains("\"state\":\"ready\""),"wire enum camelCase through actual serializer");
        var clock=new FakeClock();var fake=new FakeWorker(clock);int creations=0;
        using(var runtime=new ZeroRhythmRuntime(()=>{Interlocked.Increment(ref creations);return fake;},clock))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(48000,2);runtime.SetSourceSignal("sound");
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            Check(creations==1,"explicit supported source starts one fake worker only");
            Check(runtime.View("sound",true) is {Status:RhythmAvailability.Priming,Snapshot:null,Model.State:RhythmModelState.Ready},"healthy Ready before first accepted input is Priming, not Stale");
            Check(runtime.View("stale",true).Status==RhythmAvailability.Stale&&runtime.View("silence",true).Status==RhythmAvailability.Silence,"explicit stale/silence signal priority survives zero-input state");
            long startupEpoch=runtime.NewEpoch(48000);
            runtime.Observe(startupEpoch,48000,1,0);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Stale,"zero observation with nonzero source end remains Stale");
            runtime.Observe(startupEpoch,48000,0,-1);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Stale,"negative observation is not an unstarted sentinel");
            runtime.Observe(startupEpoch,48000,1,clock.Now+1);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Stale,"future observation remains Stale");
            runtime.Observe(startupEpoch,48000,1,clock.Now);
            Check(runtime.View("sound",true) is {Status:RhythmAvailability.Priming,Snapshot:null},"fresh input before first worker publication stays Priming");
            clock.Advance(250);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Priming,"unpublished source at exact250ms remains in bound");
            clock.Advance(1);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Stale,"unpublished source beyond250ms remains Stale");
            runtime.NewEpoch(48000,RhythmAvailability.Overload);
            Check(runtime.View("sound",true).Status==RhythmAvailability.Overload,"zero-input sentinel preserves Overload priority");
            tap.Discontinuity();
            Check(runtime.View("sound",true) is {Status:RhythmAvailability.Priming,Snapshot:null},"acquisition reset clears publication and awaits first new input without false Stale");
            async Task Feed(int packets=1)
            {
                var stereo=new float[960];for(int i=0;i<480;i++){stereo[2*i]=.4f;stereo[2*i+1]=-.2f;}
                for(int i=0;i<packets;i++){int calls=Volatile.Read(ref fake.Calls);clock.Advance(10);tap.Add(stereo,clock.Now);await Until(()=>Volatile.Read(ref fake.Calls)>calls);}
            }
            await Feed(12);await Until(()=>runtime.View("sound",true).Snapshot is {Events.Count:>0});
            var first=runtime.View("sound",true);long epoch=first.Snapshot!.AnalysisEpoch;
            Check(fake.MeanCorrect,"decoded stereo uses channel mean without AGC");
            Check(first.Snapshot.SampleRate==48000&&first.Snapshot.Clock.Kind=="windows-qpc","source rate and typed clock published");
            Check(first.Snapshot.Events.All(e=>e.DecisionInputEndSampleIndex<=first.Snapshot.WorkerInputEndSampleIndex&&e.TargetSampleIndex<=first.Snapshot.EndSampleIndex&&e.AgeAtSnapshotMs is >=0 and <=200),"exposed source/age bounds");
            var wire=JsonSerializer.Serialize(first.Snapshot,new JsonSerializerOptions(JsonSerializerDefaults.Web));Check(wire.Contains("\"workerInputQpc\":\"")&&wire.Contains("\"parentSnapshotQpc\":\""),"raw QPC trace stays string");
            runtime.SetSourceSignal("silence");await Feed(3);await Until(()=>runtime.View("silence",true).Model.SilenceRejected>0);
            Check(runtime.View("silence",true) is {Status:RhythmAvailability.Silence,Snapshot:null},"source silence cancels visuals while raw rejects counted");
            long raw=runtime.View("silence",true).Model.RawEventsObserved;
            runtime.SetSourceSignal("sound");Check(runtime.View("sound",true).Snapshot is null,"rearm cannot replay old revision");
            await Feed(3);await Until(()=>runtime.View("sound",true).Snapshot is not null);
            Check(runtime.View("sound",true).Model.RawEventsObserved>raw,"raw IDs/counters continue across visual silence gate");
            fake.Future=true;tap.Discontinuity();await Feed(12);await Until(()=>runtime.View("sound",true).Model.FutureRejected>0);
            Check(runtime.View("sound",true).Snapshot is {Events.Count:0},"future raw predictions rejected without pending replay");
            fake.Future=false;tap.Discontinuity();await Feed(12);await Until(()=>runtime.View("sound",true).Snapshot is {Events.Count:>0});
            Check(runtime.View("sound",true).Snapshot!.AnalysisEpoch>epoch,"discontinuity creates new epoch and history");
            clock.Advance(300);Check(runtime.View("sound",true) is {Status:RhythmAvailability.Stale,Snapshot:null},"stale source has no learned cue");
            await Feed(12);await Until(()=>runtime.View("sound",true).Snapshot is {Events.Count:>0});
            fake.Hold.Reset();fake.HoldPush=true;int before=fake.Calls;clock.Advance(10);tap.Add(new float[960],clock.Now);
            await Until(()=>fake.Calls>before);var watch=Stopwatch.StartNew();runtime.Stop();watch.Stop();
            Check(watch.ElapsedMilliseconds<500&&runtime.View("sound",false).Snapshot is null,"Stop never waits for in-flight fake inference");
            fake.Hold.Set();fake.HoldPush=false;await Until(()=>fake.IdleCalls>0);
            Check(fake.LastBuffer is not null&&fake.LastBuffer.All(x=>x==0),"in-flight owned float buffer cleared after completion");
        }
        Check(fake.Disposed&&creations==1,"owned worker disposed with no respawn");
        var clock2=new FakeClock();var stalled=new FakeWorker(clock2);
        using(var runtime=new ZeroRhythmRuntime(()=>stalled,clock2))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(48000,1);runtime.SetSourceSignal("sound");
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            stalled.Hold.Reset();stalled.HoldPush=true;clock2.Advance(10);tap.Add(new float[480],clock2.Now);await Until(()=>stalled.Calls>0);
            for(int i=0;i<34;i++){clock2.Advance(10);tap.Add(new float[480],clock2.Now);}
            Check(runtime.View("sound",true).Model.QueueOverflows>=1&&runtime.View("sound",true).Snapshot is null,"bounded queue overflow invalidates history");
            stalled.Hold.Set();stalled.HoldPush=false;runtime.Stop();await Until(()=>stalled.IdleCalls>0);
        }
        var clock3=new FakeClock();var broken=new FakeWorker(clock3){BadClock=true};int count3=0;
        using(var runtime=new ZeroRhythmRuntime(()=>{count3++;return broken;},clock3))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(44100,1);runtime.SetSourceSignal("sound");
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            clock3.Advance(10);tap.Add(new float[441],clock3.Now);
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Error);
            for(int i=0;i<3;i++)tap.Add(new float[441],clock3.Now);
            Check(runtime.View("sound",true) is {Status:RhythmAvailability.Error,Snapshot:null}&&count3==1,"worker/QPC failure cannot fall back or auto-respawn");
        }
        var clock4=new FakeClock();var limited=new FakeWorker(clock4){Limit=true};
        using(var runtime=new ZeroRhythmRuntime(()=>limited,clock4))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(48000,1);await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            clock4.Advance(10);tap.Add(new float[480],clock4.Now);await Until(()=>runtime.View("sound",true).Status==RhythmAvailability.Error);
            Check(runtime.View("sound",true).Snapshot is null&&runtime.View("sound",true).Model.MaxAnalysisFrames is null,"out-of-domain reply faults without epoch rollover");
        }
        using(var disabled=new ZeroRhythmRuntime(()=>throw new Exception("must not launch"),new FakeClock(),false))
        {disabled.BeginSession(1);using var tap=disabled.CreateSourceTap(48000,1);tap.Add(new float[480],1);Check(disabled.View("sound",true).Model.State==RhythmModelState.Unconfigured,"missing private runtime is unconfigured, never ready");}
        using(var unsupported=new ZeroRhythmRuntime(()=>throw new Exception("must not launch"),new FakeClock()))
        {unsupported.BeginSession(1);using var tap=unsupported.CreateSourceTap(96000,2);Check(unsupported.View("sound",true) is {Status:RhythmAvailability.Unsupported,Snapshot:null},"unsupported learned rate explicit");}
        var lagClock=new FakeClock();var lagWorker=new FakeWorker(lagClock){HoldPush=true};
        using(var runtime=new ZeroRhythmRuntime(()=>lagWorker,lagClock))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(48000,1);
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            lagWorker.Hold.Reset();tap.Add(new float[480],lagClock.Now);await Until(()=>lagWorker.Calls==1);
            lagClock.Advance(10);tap.Add(new float[480],lagClock.Now);
            lagClock.Advance(300);lagWorker.Hold.Set();lagWorker.HoldPush=false;
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Error);
            Check(runtime.View("sound",true).Model.Error=="worker-input-lag"&&lagWorker.Calls==1&&runtime.View("sound",true).Snapshot is null,"old queued input faults without processing or replay");
        }
        var initClock=new FakeClock();var initializing=new FakeWorker(initClock){HoldInitialize=true};
        using(var runtime=new ZeroRhythmRuntime(()=>initializing,initClock))
        {
            runtime.BeginSession(1);using var tap=runtime.CreateSourceTap(48000,1);
            await Until(()=>initializing.InitializeCalls==1);
            tap.Add(new float[480],initClock.Now);runtime.Stop();
            initializing.InitRelease.Set();await Until(()=>runtime.View("waiting",false).Model.State==RhythmModelState.Ready);
            Check(initializing.Calls==0&&runtime.View("sound",false).Snapshot is null,"Stop during Initialize permits warm weights but no queued PCM or resurrected cue");
        }
        Check(initializing.Disposed,"AppDispose closes worker after delayed Initialize");
        var factoryEntered=new ManualResetEventSlim();var factoryRelease=new ManualResetEventSlim();var factoryFake=new FakeWorker(new FakeClock());
        var factoryRuntime=new ZeroRhythmRuntime(()=>{factoryEntered.Set();if(!factoryRelease.Wait(2000))throw new TimeoutException();return factoryFake;},new FakeClock());
        factoryRuntime.BeginSession(1);using(var tap=factoryRuntime.CreateSourceTap(48000,1))
        {
            await Until(()=>factoryEntered.IsSet);
            var closing=Task.Run(()=>factoryRuntime.Dispose());await Task.Delay(20);factoryRelease.Set();await closing;
            Check(factoryFake.Disposed&&factoryFake.InitializeCalls==0,"factory completing after shutdown is disposed without late Initialize");
        }
        return n;
    }
    sealed class FakeClock:IRhythmClock
    {
        long now=10000000;public long Frequency=>10000000;public long Now=>Interlocked.Read(ref now);public bool Compatible=>true;
        public long Advance(double ms)=>Interlocked.Add(ref now,(long)(ms*Frequency/1000));
    }
    sealed class FakeWorker(FakeClock clock):IRhythmWorker
    {
        public int Calls,IdleCalls,InitializeCalls;public bool HoldInitialize;public readonly ManualResetEventSlim InitRelease=new(false);public bool MeanCorrect=true,Disposed;public volatile bool Future,BadClock,Limit,HoldPush;
        public readonly ManualResetEventSlim Hold=new(true);public float[]? LastBuffer;long id,epoch;
        public void Initialize(){Interlocked.Increment(ref InitializeCalls);if(HoldInitialize&&!InitRelease.Wait(2000))throw new TimeoutException();}public void Reset(long next,int rate){epoch=next;id=0;}public void Idle(){Interlocked.Increment(ref IdleCalls);id=0;}
        public WorkerRhythmReply Push(MonoRhythmBlock b)
        {
            LastBuffer=b.Buffer;MeanCorrect&=b.Buffer.Take(b.Count).All(v=>Math.Abs(v-.1f)<1e-6||v==0);long sent=clock.Now;
            long input=clock.Advance(1);Interlocked.Increment(ref Calls);if(HoldPush&&!Hold.Wait(2000))throw new TimeoutException("synthetic hold");
            long decision=clock.Advance(1),emit=clock.Advance(1),received=clock.Advance(1);
            int frames=Limit?1440001:Math.Max(0,(int)(b.End*50/b.Rate)-2);
            WorkerRhythmEvent[] events=frames>=3&&!Limit?[new(++id,"beat",Future?b.End+b.Rate:b.End-b.Rate/200,b.End,input,decision,emit)]:[];
            return new(epoch,b.End,frames,Limit?"limit":frames>=3?"available":"priming",id,clock.Frequency,input,emit,sent,BadClock?input:received,events);
        }
        public void Dispose(){Disposed=true;Hold.Set();InitRelease.Set();}
    }
}