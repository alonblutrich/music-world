using MusicWorld;
using System.Runtime.InteropServices;
if(args.Length==1&&args[0]=="--rhythm-suppression-checks"){await RhythmSuppressionChecks.Run();return;}
if(args.Length is 1 or 2&&args[0]=="--deadline-recovery-checks"){ContinuousRhythmChecks.DeadlineRecovery(args.Length==2?args[1]:null);return;}
if(args.Length==1&&args[0]=="--source-continuity-checks"){await ContinuousRhythmChecks.SourceContinuity();return;}
if(args.Length==1&&args[0]=="--local-response-startup-checks")
{
    int count=0,learnedSelections=0,workerCreations=0;
    void Assert(bool ok,string label){if(!ok)throw new InvalidOperationException(label);count++;Console.WriteLine("PASS "+label);}
    var local=NormalResponseStartup.Select(new[]{"--urls","http://127.0.0.1:8765","--local-response","--environment=Development"},()=>{learnedSelections++;throw new IOException("Learned path must not be touched");});
    Assert(local.LocalResponse&&local.Rhythm is null&&learnedSelections==0,"Local bypasses entire learned config/runtime/worker selection");
    Assert(local.HostArguments.SequenceEqual(new[]{"--urls","http://127.0.0.1:8765","--environment=Development"}),"Strip only recognized option; preserve host args and order");
    foreach(var invalid in new[]{new[]{"--local-response","--local-response"},new[]{"--local-response=true"},new[]{"--local-response:false"},new[]{"--LOCAL-RESPONSE"},new[]{"--local-response","false"}})
    {bool rejected=false;try{NormalResponseStartup.Select(invalid,()=>{learnedSelections++;return null;});}catch(ArgumentException){rejected=true;}Assert(rejected&&learnedSelections==0,"Invalid/duplicate local form rejected before learned selection");}
    var hostArgs=new[]{"--environment=Development"};var missing=NormalResponseStartup.Select(hostArgs,()=>{learnedSelections++;return null;});Assert(!missing.LocalResponse&&missing.Rhythm is null&&learnedSelections==1&&missing.HostArguments.SequenceEqual(hostArgs),"Default missing-config native behavior unchanged");
    bool propagated=false;try{NormalResponseStartup.Select(Array.Empty<string>(),()=>throw new IOException("UNIQUE_LEARNED_FAILURE"));}catch(IOException e){propagated=e.Message=="UNIQUE_LEARNED_FAILURE";}Assert(propagated,"Default learned selection errors propagate without native fallback");
    using var configured=new ZeroRhythmRuntime(()=>{workerCreations++;throw new InvalidOperationException("No worker in startup check");},new SystemRhythmClock());
    var normal=NormalResponseStartup.Select(Array.Empty<string>(),()=>configured);Assert(!normal.LocalResponse&&ReferenceEquals(normal.Rhythm,configured)&&workerCreations==0&&configured.View("waiting",false).Model.State==RhythmModelState.Unloaded,"Default configured runtime preserved without worker initialization");
    var review=NormalResponseStartup.Select(new[]{"--native-complex-admission","--reviewed-profile"},()=>configured);
    Assert(review.ReviewedProfile&&review.ComplexAdmission&&!review.LocalResponse&&ReferenceEquals(review.Rhythm,configured)&&review.HostArguments.Length==0&&workerCreations==0,"Reviewed mode binds exact native option without capture/model initialization");
    Assert(!normal.ReviewedProfile&&!normal.ComplexAdmission&&!local.ReviewedProfile,"Default and local startup remain unchanged");
    foreach(var invalid in new[]{new[]{"--reviewed-profile"},new[]{"--native-complex-admission","--reviewed-profile","--reviewed-profile"},new[]{"--native-complex-admission","--reviewed-profile=true"},new[]{"--native-complex-admission","--REVIEWED-PROFILE"},new[]{"--native-complex-admission","--reviewed-profile","false"},new[]{"--native-complex-admission","--reviewed-profile","--local-response"},new[]{"--native-complex-admission","--reviewed-profile","--urls","http://example.invalid"}})
    {
        bool refused=false;try{NormalResponseStartup.Select(invalid,()=>throw new Exception("Invalid review options reached runtime"));}catch(ArgumentException){refused=true;}
        Assert(refused,"Unsupported reviewed option/value/duplicate/combination rejected before runtime selection");
    }
    int opens=0;System.Diagnostics.ProcessStartInfo? opened=null;
    using(var started=new CancellationTokenSource())
    {
        var browser=new ReviewedProfileBrowser(review.ReviewedProfile,info=>{opens++;opened=info;});browser.Bind(started.Token);browser.Bind(started.Token);
        Assert(opens==0&&workerCreations==0,"No browser before host readiness and no model/capture side effect");
        started.Cancel();
        Assert(opens==1&&opened is {UseShellExecute:true}&&opened.FileName==ReviewedProfileBrowser.Url&&opened.Arguments==""&&opened.ArgumentList.Count==0,"Readiness opens exactly fixed reviewed URL at most once");
        var uri=new Uri(opened!.FileName);
        Assert(uri.IsLoopback&&uri.Port==8765&&uri.Query=="?nativeMaterialAccent=1&frameRecovery=1&visualProfile=1&nativeRoofIntensity=1"&&!uri.Query.Contains("qaSession")&&!uri.Query.Contains("Record"),"Reviewed URL has only approved profile switches");
    }
    using(var started=new CancellationTokenSource()){new ReviewedProfileBrowser(false,_=>throw new Exception("Legacy must not navigate")).Bind(started.Token);started.Cancel();Assert(opens==1,"No-argument browser behavior unchanged");}
    int failedOpens=0;var originalError=Console.Error;using(var error=new StringWriter())
    {
        try{Console.SetError(error);using var started=new CancellationTokenSource();var browser=new ReviewedProfileBrowser(true,_=>{failedOpens++;throw new IOException("private-error-must-not-survive");});browser.Bind(started.Token);browser.Bind(started.Token);started.Cancel();Assert(failedOpens==1&&!error.ToString().Contains("private-error")&&error.ToString().Contains(ReviewedProfileBrowser.Url),"Browser refusal is bounded/no retry and preserves host with fixed fallback URL");}
        finally{Console.SetError(originalError);}
    }
    long clock=1000;var fakeSource=new FakeFactory();
    using(var service=new CaptureService(fakeSource,()=>Interlocked.Read(ref clock),local.Rhythm))
    {
        var session=await service.Session();Assert(session.RhythmModel?.State==RhythmModelState.Unconfigured&&fakeSource.Starts==0&&workerCreations==0,"Local disclosure unconfigured; no automatic capture/worker");
        var first=await service.Start(session.SessionId,session.Token,new(0,Guid.NewGuid().ToString()));Assert(first.State=="capturing"&&first.Generation==1&&fakeSource.Starts==1,"Managed local explicit Start unchanged");
        long until=Environment.TickCount64+2000;while(Volatile.Read(ref fakeSource.Polls)==0){if(Environment.TickCount64>until)throw new TimeoutException("Fake source poll");await Task.Delay(2);}
        fakeSource.Emit=false;var before=await service.Metrics(session.SessionId,session.Token,1);Interlocked.Exchange(ref clock,1250);var at=await service.Metrics(session.SessionId,session.Token,1);Interlocked.Exchange(ref clock,1251);var stale=await service.Metrics(session.SessionId,session.Token,1);
        Assert(at.Signal!="stale"&&stale.Signal=="stale"&&stale.Seq==before.Seq,"Unchanged250/251ms stale boundary; no fabricated sequence");
        var stop=await service.Stop(session.SessionId,session.Token,1);Assert(stop.State=="stopped"&&stop.Rms==0&&fakeSource.Disposals==1,"Explicit Stop releases/clears managed source");
        await service.Start(session.SessionId,session.Token,new(1,Guid.NewGuid().ToString()));Interlocked.Add(ref clock,CaptureService.LeaseMs+1);
        until=Environment.TickCount64+2000;while(Volatile.Read(ref fakeSource.Disposals)<2){if(Environment.TickCount64>until)throw new TimeoutException("Fake source lease");await Task.Delay(2);}
        Assert((await service.Metrics(session.SessionId,session.Token,2)).State=="stopped"&&CaptureService.LeaseMs==2500,"Existing lease expiry unchanged");
    }
    Assert(workerCreations==0,"No learned worker/model ever constructed");
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{status="PASS_LOCAL_RESPONSE_STARTUP_POLICY",checks=count,workerCreations,actualWasapi=0,modelCalls=0,hostLaunches=0}));return;
}
if(args.Length==2&&args[0]=="--emit-input-lag-wire"){ContinuousRhythmChecks.EmitInputLagWire(args[1]);return;}
if(args.Length==1&&args[0]=="--continuous-v2-checks"){ContinuousRhythmChecks.Run();return;}

if(args.Length==1&&args[0]=="--normal-preview-startup-checks")
{
    int workerCreations=0,startupPolicyChecks=0;
    foreach(bool configured in new[]{true,false})
    {
        using var runtime=new ZeroRhythmRuntime(()=>{Interlocked.Increment(ref workerCreations);throw new InvalidOperationException("Unexpected idle model creation");},new SystemRhythmClock(),configured);
        var factory=new FakeFactory();using var service=new CaptureService(factory,rhythm:runtime);
        var session=await service.Session();var frame=await service.Metrics(session.SessionId,session.Token,session.Generation);
        if(factory.Starts!=0||workerCreations!=0||frame.RhythmStatus!=RhythmAvailability.Inactive||frame.RhythmV1 is not null||
            session.RhythmModel?.State!=(configured?RhythmModelState.Unloaded:RhythmModelState.Unconfigured))
            throw new InvalidOperationException("Normal preview idle policy");
        startupPolicyChecks++;
    }
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{status="PASS_NORMAL_PREVIEW_IDLE_POLICY",checks=startupPolicyChecks,workerCreations,modelCalls=0,captureStarts=0,
        scope="Configured and unconfigured runtime with fake source, no BeginSession/host/WASAPI. Actual Program config selection reviewed separately."}));return;
}

if(args.Length==1&&args[0]=="--native-startup-checks")
{
    var startupFactory=new FakeFactory();
    using var startupService=new CaptureService(startupFactory);
    var session=await startupService.Session();
    var frame=await startupService.Metrics(session.SessionId,session.Token,session.Generation);
    if(startupFactory.Starts!=0||session.RhythmModel?.State!=RhythmModelState.Unconfigured||
       frame.RhythmModel?.State!=RhythmModelState.Unconfigured||frame.RhythmStatus!=RhythmAvailability.Inactive||frame.RhythmV1 is not null)
        throw new InvalidOperationException("Native default startup must be unconfigured/inactive without capture");
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{status="PASS_NATIVE_DEFAULT_SESSION_POLICY",modelState="unconfigured",captureStarts=startupFactory.Starts,modelCalls=0,scope="Managed fake source, no host/WASAPI/Python; entrypoint selection reviewed separately"}));
    return;
}

if(args.Length==1&&args[0]=="--complex-admission-checks"){Console.WriteLine($"{AttackChecks.ComplexAdmission()} complex admission assertions; no model/WASAPI");return;}
if(args.Length==1&&args[0]=="--attack-only"){int total=await AttackChecks.Run();Console.WriteLine($"{total} existing managed attack assertions; no model/WASAPI");return;}
if(args.Length==2&&args[0]=="--emit-rhythm-baseline-wire"){await BaselineWireChecks.Emit(args[1]);return;}
if(args.Length==1&&args[0]=="--rhythm-only"){int total=await RhythmChecks.Run();Console.WriteLine($"{total} synthetic rhythm assertions; Python/model/WASAPI NOT RUN");return;}
if(args.Length!=0)throw new ArgumentException("Unsupported public synthetic-check mode");
int checks=0;
void Check(bool value,string name){if(!value)throw new Exception("FAIL "+name);checks++;Console.WriteLine("PASS synthetic "+name);}
async Task Reject(Func<Task> action,int status,string name){try{await action();throw new Exception("Expected refusal "+name);}catch(ApiException e){Check(e.Status==status,name);}}
async Task Until(Func<bool> condition){var end=Environment.TickCount64+2000;while(!condition()){if(Environment.TickCount64>end)throw new TimeoutException("Synthetic worker timeout");await Task.Delay(10);}}
Check(RequestGuard.Allow("127.0.0.1:8765","GET",null,"same-origin"),"same-origin browser GET");
Check(!RequestGuard.Allow("localhost:8765","GET",null,"same-origin"),"host alias denied");
Check(!RequestGuard.Allow("127.0.0.1:8765","GET","null","same-origin"),"null origin denied");
Check(!RequestGuard.Allow("127.0.0.1:8765","POST",null,"same-origin"),"POST requires Origin");
Check(!RequestGuard.Allow("127.0.0.1:8765","GET",null,"cross-site"),"cross-site GET denied");
Check(!RequestGuard.Allow("127.0.0.1:8765","GET","http://evil.invalid","same-origin"),"foreign Origin denied");
Check(RequestGuard.Allow("127.0.0.1:8765","POST",RequestGuard.Origin,"same-origin"),"browser POST allowed");
// Observed Chrome navigation: correct Host, no Origin, Sec-Fetch-Site:cross-site.
// Static navigation deliberately does not consume Fetch-Site; API still does.
Check(RequestGuard.AllowStatic("127.0.0.1:8765","GET",null),"observed cross-site static navigation allowed");
Check(RequestGuard.AllowStatic("127.0.0.1:8765","HEAD",null),"static HEAD allowed");
Check(!RequestGuard.AllowStatic("localhost:8765","GET",null),"static foreign host refused");
Check(!RequestGuard.AllowStatic("127.0.0.1:8765","GET","http://evil.invalid"),"static foreign origin refused");
Check(!RequestGuard.AllowStatic("127.0.0.1:8765","GET","null"),"static null origin refused");
Check(!RequestGuard.AllowStatic("127.0.0.1:8765","POST",null),"static POST refused");
Check(RequestGuard.AllowStatic("127.0.0.1:8765","GET",RequestGuard.Origin),"static exact origin allowed");
long now=10000;var fake=new FakeFactory();
using(var service=new CaptureService(fake,()=>Interlocked.Read(ref now)))
{
    var a=await service.Session();var b=await service.Session();
    Check(fake.Starts==0,"sessions never start capture");
    await Reject(()=>service.Start(a.SessionId,"bad",new(0,Guid.NewGuid().ToString())),403,"token refused");
    var request=new StartRequest(a.Generation,Guid.NewGuid().ToString());
    var start=await service.Start(a.SessionId,a.Token,request);
    Check(start.State=="capturing"&&start.Generation==1&&fake.Starts==1,"explicit start only");
    var replay=await service.Start(a.SessionId,a.Token,request);
    Check(replay.Generation==1&&fake.Starts==1,"start exact replay no reinitialize");
    await Reject(()=>service.Start(b.SessionId,b.Token,new(1,Guid.NewGuid().ToString())),409,"competing tab denied");
    await Reject(()=>service.Stop(a.SessionId,a.Token,0),409,"stale stop refused");
    await Reject(()=>service.Stop(b.SessionId,b.Token,1),409,"nonowner stop refused");
    await Until(()=>fake.Polls>0);
    var frame=await service.Metrics(a.SessionId,a.Token,1);
    Check(frame.Seq>0&&frame.Spectrum.Length==64,"actual fake analysis publishes frame");
    long seq=frame.Seq;fake.Emit=false;await Task.Delay(30);
    frame=await service.Metrics(a.SessionId,a.Token,1);seq=frame.Seq;
    Check((await service.Metrics(a.SessionId,a.Token,1)).Seq==seq,"HTTP polling does not synthesize seq");
    Interlocked.Add(ref now,2600);
    frame=await service.Metrics(b.SessionId,b.Token,1);
    Check(frame.State=="stopped"&&fake.Disposals==1,"lease expiry releases despite other tab");
    await service.Start(a.SessionId,a.Token,request);
    Check(fake.Starts==1,"replayed start after stop stays stopped");
    var next=await service.Start(a.SessionId,a.Token,new(1,Guid.NewGuid().ToString()));
    Check(next.Generation==2&&fake.Starts==2,"new explicit start advances generation");
    await Reject(()=>service.Metrics(a.SessionId,a.Token,1),409,"stale heartbeat refused");
    fake.Default=false;Interlocked.Add(ref now,600);
    await Until(()=>fake.Disposals==2);
    Check((await service.Metrics(a.SessionId,a.Token,2)).State=="stopped","device change stops capture");
    fake.Default=true;fake.ThrowPoll=true;
    await service.Start(a.SessionId,a.Token,new(2,Guid.NewGuid().ToString()));
    await Until(()=>fake.Disposals==3);
    Check((await service.Metrics(a.SessionId,a.Token,3)).State=="error","packet failure releases resources");
    fake.ThrowPoll=false;fake.FailStart=true;
    frame=await service.Start(a.SessionId,a.Token,new(3,Guid.NewGuid().ToString()));
    Check(frame.State=="unavailable"&&frame.Generation==4,"failed init advances generation");
    fake.FailStart=false;fake.ProbeId="changed";
    frame=await service.Start(a.SessionId,a.Token,new(4,Guid.NewGuid().ToString()));
    Check(frame.State=="unavailable"&&fake.Starts==4,"device must match before-start disclosure");
}
Check(fake.ThreadIds.Count==1,"native lifetime confined to one worker");
var concurrent=new FakeFactory();
using(var service=new CaptureService(concurrent))
{
    var a=await service.Session();var b=await service.Session();
    async Task<int> TryStart(SessionInfo s){try{await service.Start(s.SessionId,s.Token,new(0,Guid.NewGuid().ToString()));return 200;}catch(ApiException e){return e.Status;}}
    var results=await Task.WhenAll(TryStart(a),TryStart(b));
    Check(results.Count(x=>x==200)==1&&results.Count(x=>x==409)==1&&concurrent.Starts==1,"parallel starts have one owner");
    var winner=results[0]==200?a:b;
    var stopped=await service.Stop(winner.SessionId,winner.Token,1);
    Check(stopped.State=="stopped"&&concurrent.Disposals==1&&stopped.Rms==0,"explicit Stop releases and zeros metrics");
    var restarted=await service.Start(winner.SessionId,winner.Token,new(1,Guid.NewGuid().ToString()));
    Check(restarted.Generation==2&&concurrent.Starts==2,"explicit restart after Stop");
}
Check(concurrent.Disposals==2,"server disposal releases active fake capture");
var analyzer=new AudioAnalysis(48000,2);var sine=new float[2048];
for(int i=0;i<1024;i++){float x=(float)(0.5*Math.Sin(2*Math.PI*1000*i/48000));sine[2*i]=x;sine[2*i+1]=-x;}
analyzer.Add(sine);var energy=analyzer.Take()!;
Check(energy.Rms>0.3&&energy.Peak<=0.501,"opposite-phase stereo preserves power");
Check(energy.Mid>energy.Low&&energy.Mid>energy.High,"tone maps to mid band");
Check(energy.Spectrum.Length==64&&energy.Spectrum.All(x=>double.IsFinite(x)&&x>=0&&x<=1),"spectrum bounded finite");
Check(analyzer.Take() is null,"analysis needs new samples");
analyzer.Reset();analyzer.Add(new float[2048]);energy=analyzer.Take()!;
Check(energy.Rms==0&&energy.Peak==0&&energy.Spectrum.All(x=>x==0),"true silence stays zero");
var p=Marshal.AllocHGlobal(64);
try
{
    for(int i=0;i<64;i++)Marshal.WriteByte(p,i,0);
    Marshal.WriteInt16(p,0,1);Marshal.WriteInt16(p,2,2);Marshal.WriteInt32(p,4,48000);Marshal.WriteInt16(p,12,4);Marshal.WriteInt16(p,14,16);
    Check(WaveFormat.Read(p)==new WaveFormat(48000,2,16,false),"PCM16 format accepted");
    Marshal.WriteInt16(p,12,3);try{WaveFormat.Read(p);throw new Exception("format accepted");}catch(NotSupportedException){Check(true,"bad block align refused");}
    Marshal.WriteInt16(p,0,short.MaxValue);try{WaveFormat.Read(p);throw new Exception("format accepted");}catch(NotSupportedException){Check(true,"unknown encoding refused");}
    Marshal.WriteInt16(p,0,short.MinValue);var values=new float[1];new WaveFormat(48000,1,16,false).Decode(p,values);Check(values[0]==-1,"PCM16 decode signed bound");
}
finally{Marshal.FreeHGlobal(p);}
checks+=await AttackChecks.Run();
checks+=await RhythmChecks.Run();
checks+=await BaselineWireChecks.Run();
Console.WriteLine($"{checks} synthetic assertions; real WASAPI/browser capture NOT RUN");
sealed class FakeFactory : ILoopbackFactory
{
    public int Starts,Disposals,Polls;public volatile bool Emit=true,Default=true,ThrowPoll,FailStart;public string ProbeId="fake-output";
    public HashSet<int> ThreadIds=new();
    public DeviceInfo Probe(){ThreadIds.Add(Environment.CurrentManagedThreadId);return new(ProbeId,"SYNTHETIC output","system-mix");}
    public ILoopback Start(){ThreadIds.Add(Environment.CurrentManagedThreadId);Interlocked.Increment(ref Starts);if(FailStart)throw new NotSupportedException();return new Fake(this);}
    sealed class Fake(FakeFactory f):ILoopback
    {
        public DeviceInfo Device=>new("fake-output","SYNTHETIC output","system-mix",48000,2);
        public Analysis? Poll(){f.ThreadIds.Add(Environment.CurrentManagedThreadId);Interlocked.Increment(ref f.Polls);if(f.ThrowPoll)throw new Exception("synthetic packet error");return f.Emit?new(.1,.2,.3,.1,.2,new double[64]):null;}
        public bool IsDefaultDevice()=>f.Default;
        public void Dispose(){f.ThreadIds.Add(Environment.CurrentManagedThreadId);Interlocked.Increment(ref f.Disposals);}
    }
}
