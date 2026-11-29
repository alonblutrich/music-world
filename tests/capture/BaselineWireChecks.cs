using System.Diagnostics;
using System.Text.Json;
using MusicWorld;

// Unit-only fake native analysis. The production CaptureService makes every wire body.
static class BaselineWireChecks
{
    static readonly JsonSerializerOptions Web=new(JsonSerializerDefaults.Web){WriteIndented=true};
    static void Check(bool value,string name){if(!value)throw new Exception("FAIL baseline wire "+name);Console.WriteLine("PASS baseline wire "+name);}
    static async Task<(SessionInfo session,Metrics start,Metrics metrics)> Read(IRhythmRuntime? runtime=null)
    {
        using var capture=new CaptureService(new WireFactory(),rhythm:runtime);
        var s=await capture.Session();
        var start=await capture.Start(s.SessionId,s.Token,new(s.Generation,"11111111-1111-4111-8111-111111111111"));
        var m=await capture.Metrics(s.SessionId,s.Token,start.Generation);
        if(m.AttackStatus!="available"||m.AttackV1 is null)throw new Exception("Unit fake analysis not consumed");
        await capture.Stop(s.SessionId,s.Token,start.Generation);
        // Replace actual generated credentials before returning anything to the fixture emitter.
        const string sid="00000000000000000000000000000001";
        return (s with{SessionId=sid,Token=new string('0',64)},start with{SessionId=sid},m with{SessionId=sid});
    }
    static bool Baseline(RhythmModelInfo? m)=>m is {Provider:"zero-local",State:RhythmModelState.Unconfigured,WarmupMs:null,Error:null,RawEventsObserved:0,SilenceRejected:0,StaleRejected:0,CancelledRejected:0,FutureRejected:0,SourceResets:0,QueueOverflows:0,MaxAnalysisFrames:null,ProtocolVersion:2,AnalysisMode:"continuous",MaxFeatureIndex:1439999};
    public static async Task<int> Run()
    {
        var (s,start,m)=await Read();
        Check(Baseline(s.RhythmModel),"null-runtime Session explicit unconfigured descriptor");
        Check(Baseline(start.RhythmModel)&&start.RhythmV1 is null,"null-runtime Start Frame explicit unconfigured descriptor");
        Check(Baseline(m.RhythmModel)&&m.RhythmV1 is null&&m.AttackStatus=="available","null-runtime metrics permits explicit ATTACK1 selection");
        foreach(object wire in new object[]{s,start,m})
        {
            using var json=JsonDocument.Parse(JsonSerializer.Serialize(wire,Web));
            Check(json.RootElement.GetProperty("rhythmModel").GetProperty("state").GetString()=="unconfigured","actual web camelCase serializer retains object");
        }
        var error=await Read(new ErrorRuntime());
        Check(error.session.RhythmModel?.State==RhythmModelState.Error&&error.start.RhythmModel?.State==RhythmModelState.Error&&error.metrics is {RhythmStatus:RhythmAvailability.Error,RhythmModel.State:RhythmModelState.Error,RhythmV1:null},"configured error remains error, never unconfigured fallback");
        return 7;
    }
    public static async Task Emit(string output)
    {
        var (s,start,m)=await Read();
        var body=new{schemaVersion=1,kind="unit-only-actual-CaptureService-wire",source="Explicit fake native Analysis and AttackSnapshot for serialization/latch checks; not WASAPI/model/DSP accuracy",
            credentials="SessionId/token replaced with fixed test constants before serialization",session=s,startFrame=start,metricsFrame=m};
        await File.WriteAllTextAsync(output,JsonSerializer.Serialize(body,Web));
    }
    sealed class WireFactory:ILoopbackFactory
    {
        public DeviceInfo Probe()=>new("unit-fake","UNIT ONLY synthetic native analysis","system-mix",48000,1);
        public ILoopback Start()=>new WireLoop(this);
        sealed class WireLoop(WireFactory f):ILoopback
        {
            public DeviceInfo Device=>f.Probe();public bool IsDefaultDevice()=>true;public void Dispose(){}
            public Analysis Poll()=>new(.1,.2,.3,.1,.2,new double[64],
                new(1,48000,6000,0,1,1,0,0,Array.AsReadOnly(new[]{new AttackEventV1(1,4800,4810,4820,"wide-attack",.5,25)}),Stopwatch.GetTimestamp()),"available",0);
        }
    }
    sealed class ErrorRuntime:IRhythmRuntime
    {
        public void BeginSession(long generation){}public void Stop(){}public void SetSourceSignal(string signal){}public void Dispose(){}
        public IRhythmSourceTap CreateSourceTap(int sampleRate,int channels)=>throw new NotSupportedException("Unit metadata only");
        public RhythmView View(string signal,bool capturing)=>new(capturing?RhythmAvailability.Error:RhythmAvailability.Inactive,new("zero-local",RhythmModelState.Error,null,"unit-configured-error",0,0,0,0,0,0,0),null);
    }
}