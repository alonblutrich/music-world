using MusicWorld;
using System.Runtime.InteropServices;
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