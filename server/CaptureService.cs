using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
namespace MusicWorld;

// A single worker serializes state and owns every native audio object for its full lifetime.
public sealed class CaptureService : IDisposable
{
    public const int LeaseMs=2500;
    readonly ILoopbackFactory factory; readonly Func<long> clock;
    readonly BlockingCollection<Action> commands=new(128); readonly Thread thread;
    readonly Dictionary<string,Client> clients=new();
    readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    ILoopback? audio; DeviceInfo? device; string? owner,error; string state="idle";
    long generation,seq,heartbeat,lastDeviceCheck,lastAudio; Analysis? latest;
    DateTimeOffset observed=DateTimeOffset.UtcNow; int disposed;
    sealed class Client(string token,long seen)
    {
        public string Token=token;public long Seen=seen;public string? DisclosedDeviceId;
        public Dictionary<string,long> Starts=new();
    }
    public CaptureService(ILoopbackFactory factory,Func<long>? clock=null)
    {
        this.factory=factory;this.clock=clock??(()=>Environment.TickCount64);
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
        clients.Add(id,new Client(token,clock()){DisclosedDeviceId=device?.Id});return new SessionInfo(token,id,generation,state,device,error,LeaseMs);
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
        c.Starts.Add(requestId,request.Generation); generation++;owner=session;state="starting";error=null;latest=null;lastAudio=0;
        try
        {
            if(c.DisclosedDeviceId is null||factory.Probe().Id!=c.DisclosedDeviceId)throw new InvalidOperationException("Review changed output device");
            audio=factory.Start();device=audio.Device;
            if(device.Id!=c.DisclosedDeviceId)throw new InvalidOperationException("Output changed during initialization");heartbeat=lastDeviceCheck=clock();state="capturing";
        }
        catch(Exception e){CloseAudio();owner=null;state="unavailable";error=SafeError(e);}
        return Frame(session);
    });
    public Task<Metrics> Stop(string session,string token,long expected)=>OnWorker(()=>
    {
        Authenticate(session,token);if(expected!=generation)throw new ApiException(409,"Stale generation");
        if(owner is not null&&owner!=session)throw new ApiException(409,"Capture belongs to another tab");
        CloseAudio();owner=null;state="stopped";error=null;return Frame(session);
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
        string signal=state!="capturing"?"waiting":lastAudio==0?"waiting":clock()-lastAudio>250?"stale":a!.Rms<0.001?"silence":"sound";
        if(signal=="stale")a=null;
        return new Metrics(session,generation,seq,observed,state,signal,a?.Rms??0,a?.Low??0,a?.Mid??0,a?.High??0,a?.Peak??0,a?.Spectrum??new double[64],device,error);
    }
    void Tick()
    {
        if(audio is null)return;
        try
        {
            if(clock()-heartbeat>=LeaseMs){CloseAudio();owner=null;state="stopped";error="Capture stopped: owning tab heartbeat expired";return;}
            if(clock()-lastDeviceCheck>=500)
            {
                lastDeviceCheck=clock();if(!audio.IsDefaultDevice()){CloseAudio();owner=null;state="stopped";error="Default output changed; review the device and click Start again";return;}
            }
            var a=audio.Poll();if(a is not null){latest=a;seq++;observed=DateTimeOffset.UtcNow;lastAudio=clock();}
        }
        catch(Exception e){CloseAudio();owner=null;state="error";error=SafeError(e);}
    }
    void CloseAudio(){var old=audio;audio=null;latest=null;try{old?.Dispose();}catch(Exception){/* release attempted; do not restart automatically */}}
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
        finally { CloseAudio();if(com)CoUninitialize(); }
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