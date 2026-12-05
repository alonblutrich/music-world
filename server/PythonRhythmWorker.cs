using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
namespace MusicWorld;

// One process, bounded request/reply pipes. No shell, downloads, audio device or PCM file.
internal sealed class PythonRhythmWorker(string configPath,IRhythmClock clock):IRhythmWorker
{
    const string PythonHash="5341746F92483A93E44C313DE830F2FBA2956F0759094404A16B2FED06C9A2ED";
    readonly object processGate=new();readonly CancellationTokenSource lifetime=new();readonly byte[] outgoing=new byte[8192],incoming=new byte[16384];
    RhythmWorkerMemory? memory;RhythmInitialization? initialization;RhythmWorkerState? state;long memoryAt;
    public RhythmWorkerMemory? Memory=>Volatile.Read(ref memory);
    public RhythmInitialization? Initialization=>Volatile.Read(ref initialization);
    public RhythmWorkerState? State=>Volatile.Read(ref state);
    WorkerMemorySample lastPushMemorySample;
    public WorkerCpuSample LastPushCpuSample=>lastPushCpuSample;
    WorkerCpuSample lastPushCpuSample;
    public WorkerMemorySample LastPushMemorySample=>lastPushMemorySample; // same service-thread read, never an OS query
    internal static RhythmWorkerMemory MeasureMemoryTimed(IRhythmClock clock,Func<RhythmWorkerMemory> measure,out WorkerMemorySample sample)
    {
        long started=clock.Now;try{return measure();}finally{sample=new(started,clock.Now);}
    }
    // Optional evidence: failures never replace the existing memory/producer decision.
    internal static WorkerCpuSample MeasureCpuTimed(IRhythmClock clock,Func<long> measure)
    {
        long start=0,end=0,ticks=0;int status=1;
        try
        {
            start=clock.Now;
            try{ticks=measure();}catch{status=2;}
            end=clock.Now;
            if(start<=0||end<start||ticks<0)status=3;
        }
        catch{status=3;}
        return new(start,end,ticks,status);
    }
    void SampleMemory(bool force=false)
    {
        if(job is null||process is null)return;long now=clock.Now;
        if(force||memoryAt==0||(now-memoryAt)*1000.0/clock.Frequency>=500)
        {
            WorkerMemorySample sample=default;
            try{Volatile.Write(ref memory,MeasureMemoryTimed(clock,()=>job.Measure(process),out sample));memoryAt=now;lastPushCpuSample=MeasureCpuTimed(clock,()=>process.TotalProcessorTime.Ticks);}
            finally{lastPushMemorySample=sample;}
        }
    }
    Process? process;OwnedRhythmJob? job;Task? stderrDrain;int disposed,stderrBytes;bool clockVerified;
    public void Initialize()
    {
        long validationStart=clock.Now;double validationMs=0,launchMs=0,probesMs=0,readyMs=0;
        if(!clock.Compatible)throw new InvalidDataException();
        var file=new FileInfo(configPath);if(file.Length>8192)throw new InvalidDataException();
        using var cfg=ParseOwnedReply(File.ReadAllBytes(configPath));var c=cfg.RootElement;
        if(c.GetProperty("schemaVersion").GetInt32()!=1||!c.GetProperty("enabled").GetBoolean())throw new InvalidDataException();
        string python=c.GetProperty("pythonExecutable").GetString()??"";
        if(!Path.IsPathFullyQualified(python)||python.StartsWith(@"\\")||!File.Exists(python)||Hash(python)!=PythonHash)throw new InvalidDataException();
        string script=c.GetProperty("workerScript").GetString()??"";
        string scriptHash=c.GetProperty("workerSha256").GetString()??"";
        if(!Path.IsPathFullyQualified(script)||script.StartsWith(@"\\")||Path.GetFileName(script)!="zero_worker.py"||
            scriptHash.Length!=64||!scriptHash.All(Uri.IsHexDigit)||!File.Exists(script)||Hash(script)!=scriptHash.ToUpperInvariant())throw new InvalidDataException();
        string cache=c.GetProperty("cacheDirectory").GetString()??"";
        if(!Path.IsPathFullyQualified(cache)||cache.StartsWith(@"\\"))throw new InvalidDataException();
        cache=Path.Combine(cache,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(cache);
        var start=new ProcessStartInfo(python){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string arg in new[]{"-I","-S","-B",script,"--config",Path.GetFullPath(configPath)})start.ArgumentList.Add(arg);
        foreach(string key in new[]{"TORCH_HOME","TORCHINDUCTOR_CACHE_DIR","TRITON_CACHE_DIR","XDG_CACHE_HOME","MPLCONFIGDIR","NUMBA_CACHE_DIR","TEMP","TMP"})
        {string value=Path.Combine(cache,key.ToLowerInvariant());Directory.CreateDirectory(value);start.Environment[key]=value;}
        start.Environment["TORCH_COMPILE_DISABLE"]="1";start.Environment["TORCH_FORCE_WEIGHTS_ONLY_LOAD"]="1";
        start.Environment["CUDA_VISIBLE_DEVICES"]="";start.Environment["OMP_NUM_THREADS"]="2";start.Environment["MKL_NUM_THREADS"]="2";
        validationMs=(clock.Now-validationStart)*1000.0/clock.Frequency;
        try
        {
            long launchStart=clock.Now;Stream errorStream;
            lock(processGate)
            {
                ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed)!=0,this);
                job=new OwnedRhythmJob();
                process=Process.Start(start)??throw new InvalidOperationException();
                job.Assign(process); // Child cannot import numerics/model before the init request below.
                errorStream=process.StandardError.BaseStream;
            }
            launchMs=(clock.Now-launchStart)*1000.0/clock.Frequency;long probesStart=clock.Now;
            stderrDrain=Task.Run(async()=>
            {
                var buffer=new byte[1024];try
                {
                    while(true){int n=await errorStream.ReadAsync(buffer,lifetime.Token);if(n==0)break;
                        if(Interlocked.Add(ref stderrBytes,n)>32768){Dispose();break;}Array.Clear(buffer);}
                }catch(OperationCanceledException){}catch(ObjectDisposedException){}catch(IOException){}finally{Array.Clear(buffer);}
            });
            for(int i=0;i<3;i++)
            {
                long sent=clock.Now;using var doc=Exchange(new{op="ping"},ReadOnlySpan<byte>.Empty,2000,out long received);
                var r=doc.RootElement;Schema(r,"op","qpc","frequency");long child=Qpc(r,"qpc");
                if(r.GetProperty("op").GetString()!="pong"||r.GetProperty("frequency").GetInt64()!=clock.Frequency||child<sent||child>received)throw new InvalidDataException();
            }
            probesMs=(clock.Now-probesStart)*1000.0/clock.Frequency;clockVerified=true;
            long readyStart=clock.Now;
            using var ready=Exchange(new{op="init"},ReadOnlySpan<byte>.Empty,300000,out _);
            readyMs=(clock.Now-readyStart)*1000.0/clock.Frequency;var rdy=ready.RootElement;
            if(rdy.GetProperty("op").GetString()=="init-error")
            {
                Schema(rdy,"op","protocolVersion","initialization");RequireVersion(rdy);
                Volatile.Write(ref initialization,ParseInitialization(rdy.GetProperty("initialization"),false,validationMs,launchMs,probesMs,readyMs));
                throw new InvalidDataException("Worker initialization failed");
            }
            Schema(rdy,"op","protocolVersion","analysisMode","maxFrames","maxFeatureIndex","checkpointSha256","initialization");RequireVersion(rdy);
            if(rdy.GetProperty("op").GetString()!="ready"||rdy.GetProperty("checkpointSha256").GetString()!="F95DDC8CE271DEE67B1E14A883326017DBEE95EF270FFB944A2AF02733AB2CCD"||
                rdy.GetProperty("analysisMode").GetString()!="continuous"||rdy.GetProperty("maxFrames").ValueKind!=JsonValueKind.Null||Integer(rdy,"maxFeatureIndex",1_439_999)!=1_439_999)throw new InvalidDataException("Continuous v2 readiness required");
            Volatile.Write(ref initialization,ParseInitialization(rdy.GetProperty("initialization"),true,validationMs,launchMs,probesMs,readyMs));SampleMemory(true);
        }
        catch{try{SampleMemory(true);}catch{}Dispose();throw;}
    }
    public void Reset(long epoch,int sampleRate)
    {
        using var reply=Exchange(new{op="reset",epoch,sampleRate},ReadOnlySpan<byte>.Empty,2000,out _);
        Schema(reply.RootElement,"op");if(reply.RootElement.GetProperty("op").GetString()!="reset")throw new InvalidDataException();
    }
    public void Idle(){using var reply=Exchange(new{op="idle"},ReadOnlySpan<byte>.Empty,2000,out _);Schema(reply.RootElement,"op");if(reply.RootElement.GetProperty("op").GetString()!="idle")throw new InvalidDataException();Volatile.Write(ref state,null);SampleMemory(true);}
    public WorkerRhythmReply Push(MonoRhythmBlock b)
    {
        lastPushMemorySample=default;lastPushCpuSample=default;
        if(!clockVerified)throw new InvalidDataException();
        byte[] pcm=MemoryMarshal.AsBytes(b.Buffer.AsSpan(0,b.Count)).ToArray();b.Dispose();
        try
        {
            long sent=clock.Now;
            using var doc=Exchange(new{op="pcm",protocolVersion=2,epoch=b.Epoch,sampleRate=b.Rate,start=b.Start,end=b.End,bytes=pcm.Length},pcm,2000,out long received);
            var reply=ParseReply(doc.RootElement,sent,received);Volatile.Write(ref state,ParseWorkerState(doc.RootElement.GetProperty("workerState"),reply.Frames));SampleMemory();return reply;
        }
        finally{Array.Clear(pcm);}
    }
    internal static long Qpc(JsonElement value,string name)
    {
        var text=value.GetProperty(name).GetString();if(text is null||text.Length is <1 or >19||!text.All(char.IsAsciiDigit)||!long.TryParse(text,out long n)||n<=0)throw new InvalidDataException("QPC string required");return n;
    }
    internal static void Schema(JsonElement value,params string[] names)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Object required");
        var expected=new HashSet<string>(names,StringComparer.Ordinal);
        foreach(var p in value.EnumerateObject())if(!expected.Remove(p.Name))throw new InvalidDataException("Unexpected/duplicate property");
        if(expected.Count!=0)throw new InvalidDataException("Missing property");
    }
    internal static long Integer(JsonElement value,string name,long max=9_007_199_254_740_991)
    {
        var p=value.GetProperty(name);if(p.ValueKind!=JsonValueKind.Number||!p.TryGetInt64(out long n)||n<0||n>max)throw new InvalidDataException("Safe integer required");return n;
    }
    static double Number(JsonElement v,string name)
    {var p=v.GetProperty(name);if(p.ValueKind!=JsonValueKind.Number||!p.TryGetDouble(out double n)||!double.IsFinite(n)||n<0||n>300_000)throw new InvalidDataException("Numeric stage bounds");return n;}
    static void RequireVersion(JsonElement r){if(Integer(r,"protocolVersion",2)!=2)throw new InvalidDataException("Protocol v2 required");}
    internal static RhythmWorkerState ParseWorkerState(JsonElement r,long frames)
    {
        Schema(r,"frames","convCaches","temporalCaches","stateBytes","stateCapBytes","minTemporalKeys","maxTemporalKeys","featureSamples","featureRanges","decoderBeatValues","decoderDownbeatValues");
        var x=new RhythmWorkerState(Integer(r,"frames",1_440_000),(int)Integer(r,"convCaches",4),(int)Integer(r,"temporalCaches",9),Integer(r,"stateBytes",16_777_216),Integer(r,"stateCapBytes",16_777_216),
            (int)Integer(r,"minTemporalKeys",257),(int)Integer(r,"maxTemporalKeys",257),(int)Integer(r,"featureSamples",8192),(int)Integer(r,"featureRanges",64),(int)Integer(r,"decoderBeatValues",3),(int)Integer(r,"decoderDownbeatValues",3));
        int keys=(int)Math.Min(frames,257);
        if(x.Frames!=frames||x.StateCapBytes!=16_777_216||x.ConvCaches!=(frames==0?0:4)||x.TemporalCaches!=(frames==0?0:9)||x.MinTemporalKeys!=keys||x.MaxTemporalKeys!=keys||x.DecoderBeatValues!=Math.Min(frames,3)||x.DecoderDownbeatValues!=Math.Min(frames,3)||frames>0&&x.StateBytes==0)throw new InvalidDataException("Worker state invariant");return x;
    }
    internal static RhythmInitialization ParseInitialization(JsonElement r,bool complete,double validation,double launch,double probes,double ready)
    {
        Schema(r,"pythonTotalMs","pythonStageSumMs","pythonResidualMs","failedStage","stages");
        var a=r.GetProperty("stages");if(a.ValueKind!=JsonValueKind.Array||a.GetArrayLength()>8||complete&&a.GetArrayLength()!=8)throw new InvalidDataException("Stage cap");
        var rows=new List<RhythmInitStage>(8);double sum=0;
        string[][] extras=[["wheelMembers","verifiedBytes"],["threads","interopThreads"],["checkpointBytes","pickleOpcodes"],["stateTensors","stateElements"],[],["parameters"],[],[]];
        foreach(var row in a.EnumerateArray())
        {
            int i=rows.Count;Schema(row,["stage","wallMs",..extras[i]]);if(Integer(row,"stage",7)!=i)throw new InvalidDataException("Stage order");
            double wall=Number(row,"wallMs");sum+=wall;
            long? N(string n)=>row.TryGetProperty(n,out _)?Integer(row,n):null;
            if(i==0&&(Integer(row,"wheelMembers",50000)==0||Integer(row,"verifiedBytes",2_147_483_648)==0)||
                i==1&&(Integer(row,"threads",2)!=2||Integer(row,"interopThreads",1)!=1)||
                i==2&&(Integer(row,"checkpointBytes",25_397_957)!=25_397_957||Integer(row,"pickleOpcodes",1_000_000)==0)||
                i==3&&(Integer(row,"stateTensors",166)!=166||Integer(row,"stateElements",2_101_357)!=2_101_357)||
                i==5&&Integer(row,"parameters",2_099_960)!=2_099_960)throw new InvalidDataException("Known stage counters");
            rows.Add(new(i,wall,N("wheelMembers"),N("verifiedBytes"),N("threads"),N("interopThreads"),N("checkpointBytes"),N("pickleOpcodes"),N("stateTensors"),N("stateElements"),N("parameters")));
        }
        double total=Number(r,"pythonTotalMs"),reported=Number(r,"pythonStageSumMs"),residual=Number(r,"pythonResidualMs");
        int? failed=r.GetProperty("failedStage").ValueKind==JsonValueKind.Null?null:(int)Integer(r,"failedStage",7);
        if(Math.Abs(sum-reported)>.01||Math.Abs(total-reported-residual)>.01||complete&&failed is not null||!complete&&failed!=rows.Count)throw new InvalidDataException("Stage reconciliation");
        return new(validation,launch,probes,ready,total,reported,residual,failed,Array.AsReadOnly(rows.ToArray()));
    }
    internal static WorkerRhythmReply ParseReply(JsonElement r,long sent,long received)
    {
        string[] keys=["op","protocolVersion","epoch","inputEnd","frames","state","lastId","frequency","inputQpc","emitQpc","events","workerState"];
        Schema(r,r.TryGetProperty("adapterTiming",out _)?[..keys,"adapterTiming"]:keys);RequireVersion(r);
        if(r.GetProperty("op").GetString()!="pcm")throw new InvalidDataException("Unexpected rhythm reply");
        var array=r.GetProperty("events");if(array.ValueKind!=JsonValueKind.Array||array.GetArrayLength()>16)throw new InvalidDataException("Rhythm event cap");
        var events=new List<WorkerRhythmEvent>(16);
        foreach(var e in array.EnumerateArray())
        {Schema(e,"id","kind","target","supportEnd","inputQpc","decisionQpc","emitQpc");events.Add(new(Integer(e,"id"),e.GetProperty("kind").GetString()??"",Integer(e,"target"),Integer(e,"supportEnd"),Qpc(e,"inputQpc"),Qpc(e,"decisionQpc"),Qpc(e,"emitQpc")));}
        long frames=Integer(r,"frames",1_440_000);ParseWorkerState(r.GetProperty("workerState"),frames);
        string mode=r.GetProperty("state").GetString()??"";if(mode is not("priming" or "available"))throw new InvalidDataException("Continuous state required");
        return new(Integer(r,"epoch"),Integer(r,"inputEnd"),frames,mode,Integer(r,"lastId"),Integer(r,"frequency"),Qpc(r,"inputQpc"),Qpc(r,"emitQpc"),sent,received,events,ParseAdapterTiming(r));
    }
    internal static WorkerAdapterSample ParseAdapterTiming(JsonElement reply)
    {
        if(!reply.TryGetProperty("adapterTiming",out var value))return default;
        // This optional observation is not part of model/queue/cue qualification.
        try
        {
            Schema(value,"status","startQpc","endQpc");int code=(int)Integer(value,"status",3);
            if(code==1)return new(1,Qpc(value,"startQpc"),Qpc(value,"endQpc"),Integer(reply,"epoch"),Integer(reply,"frequency"));
            if(code is not(2 or 3)||value.GetProperty("startQpc").ValueKind!=JsonValueKind.Null||value.GetProperty("endQpc").ValueKind!=JsonValueKind.Null)return new(4);
            return new(code,Epoch:Integer(reply,"epoch"),Frequency:Integer(reply,"frequency"));
        }
        catch(Exception error) when(error is InvalidDataException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException){return new(4);}
    }
    JsonDocument Exchange<T>(T header,ReadOnlySpan<byte> pcm,int timeoutMs,out long received)
    {
        if(process is null||Volatile.Read(ref disposed)!=0)throw new ObjectDisposedException(nameof(PythonRhythmWorker));
        byte[] json=JsonSerializer.SerializeToUtf8Bytes(header);if(json.Length>4096||pcm.Length>1920)throw new InvalidDataException();
        BinaryPrimitives.WriteInt32LittleEndian(outgoing,json.Length);json.CopyTo(outgoing,4);pcm.CopyTo(outgoing.AsSpan(4+json.Length));
        int count=4+json.Length+pcm.Length;
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);timeout.CancelAfter(timeoutMs);
        try
        {
            process.StandardInput.BaseStream.WriteAsync(outgoing.AsMemory(0,count),timeout.Token).AsTask().GetAwaiter().GetResult();
            process.StandardInput.BaseStream.FlushAsync(timeout.Token).GetAwaiter().GetResult();
            int end=ReadLineBounded(process.StandardOutput.BaseStream,incoming,timeout.Token).GetAwaiter().GetResult();
            received=clock.Now;if(Volatile.Read(ref stderrBytes)>32768)throw new InvalidDataException();
            return ParseOwnedReply(incoming.AsSpan(0,end));
        }
        finally{Array.Clear(outgoing);Array.Clear(incoming);Array.Clear(json);}
    }
    internal static JsonDocument ParseOwnedReply(ReadOnlySpan<byte> bytes)
    {
        var doc=JsonDocument.Parse(bytes.ToArray(),new JsonDocumentOptions{MaxDepth=16});
        try{ValidateJson(doc.RootElement);return doc;}catch{doc.Dispose();throw;}
    }
    static void ValidateJson(JsonElement e)
    {
        if(e.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.Ordinal);foreach(var p in e.EnumerateObject()){if(!names.Add(p.Name))throw new InvalidDataException("Duplicate JSON");ValidateJson(p.Value);}}
        else if(e.ValueKind==JsonValueKind.Array){if(e.GetArrayLength()>64)throw new InvalidDataException("JSON array cap");foreach(var v in e.EnumerateArray())ValidateJson(v);}
        else if(e.ValueKind==JsonValueKind.Number&&(!e.TryGetDouble(out double n)||!double.IsFinite(n)))throw new InvalidDataException("Nonfinite JSON");
    }
    internal static async Task<int> ReadLineBounded(Stream stream,byte[] buffer,CancellationToken token)
    {
        int used=0;
        while(true)
        {
            int n=await stream.ReadAsync(buffer.AsMemory(used),token);
            if(n==0)throw new EndOfStreamException();int newline=buffer.AsSpan(used,n).IndexOf((byte)'\n');
            if(newline>=0)
            {
                int end=used+newline;if(end+1!=used+n)throw new InvalidDataException("Unexpected stdout data");return end;
            }
            used+=n;if(used==buffer.Length)throw new InvalidDataException("Rhythm stdout cap");
        }
    }
    static string Hash(string path){using var s=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(s));}
    public void Dispose()
    {
        if(Interlocked.Exchange(ref disposed,1)!=0)return;
        lifetime.Cancel();
        lock(processGate)
        {
            try{job?.Dispose();}finally
            {
                if(process is not null)
                {
                    try{if(!process.HasExited)process.Kill(entireProcessTree:true);}catch(InvalidOperationException){}
                    try{process.WaitForExit(2000);}catch(InvalidOperationException){}
                    process.Dispose();process=null;
                }
                Array.Clear(outgoing);Array.Clear(incoming);
            }
        }
    }
}
internal sealed class OwnedRhythmJob:IDisposable
{
    IntPtr handle;
    public OwnedRhythmJob()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        handle=CreateJobObject(IntPtr.Zero,null);if(handle==IntPtr.Zero)throw new InvalidOperationException();
        var limits=new Extended{Basic=new Basic{Flags=0x2000|0x200|0x8,Active=1},JobMemory=(UIntPtr)2_147_483_648UL};
        if(!SetInformationJobObject(handle,9,ref limits,Marshal.SizeOf<Extended>())){Dispose();throw new InvalidOperationException();}
    }
    public RhythmWorkerMemory Measure(Process process)
    {
        if(handle==IntPtr.Zero||!QueryInformationJobObject(handle,9,out Extended value,Marshal.SizeOf<Extended>(),IntPtr.Zero))throw new InvalidOperationException("Owned job memory unavailable");
        var counters=new ProcessMemory{Cb=(uint)Marshal.SizeOf<ProcessMemory>()};
        if(!GetProcessMemoryInfo(process.Handle,ref counters,counters.Cb))throw new InvalidOperationException("Owned worker memory unavailable");
        return new(2_147_483_648,checked((long)value.PeakJob.ToUInt64()),checked((long)counters.PeakWorkingSet.ToUInt64()));
    }
    public void Assign(Process process){if(!AssignProcessToJobObject(handle,process.Handle))throw new InvalidOperationException("Owned worker containment failed");}
    public void Dispose(){var old=Interlocked.Exchange(ref handle,IntPtr.Zero);if(old!=IntPtr.Zero)CloseHandle(old);}
    [StructLayout(LayoutKind.Sequential)]struct Basic{public long PerProcess,PerJob;public uint Flags;public UIntPtr MinWs,MaxWs;public uint Active;public UIntPtr Affinity;public uint Priority,Scheduling;}
    [StructLayout(LayoutKind.Sequential)]struct Counters{public ulong R,W,O,Rb,Wb,Ob;}
    [StructLayout(LayoutKind.Sequential)]struct Extended{public Basic Basic;public Counters Io;public UIntPtr ProcessMemory,JobMemory,PeakProcess,PeakJob;}
    [StructLayout(LayoutKind.Sequential)]struct ProcessMemory{public uint Cb,PageFaultCount;public UIntPtr PeakWorkingSet,WorkingSet,QuotaPeakPaged,QuotaPaged,QuotaPeakNonPaged,QuotaNonPaged,Pagefile,PeakPagefile,PrivateUsage;}
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool QueryInformationJobObject(IntPtr job,int info,out Extended value,int size,IntPtr returned);
    [DllImport("psapi.dll",SetLastError=true)]static extern bool GetProcessMemoryInfo(IntPtr process,ref ProcessMemory counters,uint size);
    [DllImport("kernel32.dll",EntryPoint="CreateJobObjectW",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateJobObject(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(IntPtr job,int info,ref Extended value,int size);
    [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr value);
}