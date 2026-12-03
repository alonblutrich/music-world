using System.Runtime.InteropServices;
namespace MusicWorld;

public sealed class WasapiFactory(IRhythmRuntime? rhythm=null,bool complexAdmission=false) : ILoopbackFactory
{
    public DeviceInfo Probe() => WasapiLoopback.Probe();
    public ILoopback Start() => new WasapiLoopback(rhythm,complexAdmission);
}
// All methods, including final release, are called by CaptureService's single MTA worker.
public sealed class WasapiLoopback : ILoopback
{
    IMMDeviceEnumerator? enumerator; IMMDevice? endpoint; IAudioClient? client; IAudioCaptureClient? capture;
    bool started; readonly AudioAnalysis analysis; readonly WaveFormat format; readonly float[] scratch;
    long lastAnalysis;readonly IRhythmSourceTap? rhythmTap;
    public DeviceInfo Device { get; }
    public static DeviceInfo Probe()
    {
        IMMDeviceEnumerator? e=null; IMMDevice? d=null;
        try { e=CreateEnumerator(); e.GetDefaultAudioEndpoint(0,1,out d); return Describe(d); }
        finally { Release(d); Release(e); }
    }
    public WasapiLoopback(IRhythmRuntime? rhythm=null,bool complexAdmission=false)
    {
        IntPtr mix=IntPtr.Zero;
        try
        {
            enumerator=CreateEnumerator(); enumerator.GetDefaultAudioEndpoint(0,1,out endpoint);
            Device=Describe(endpoint);
            var iid=typeof(IAudioClient).GUID; endpoint.Activate(ref iid,23,IntPtr.Zero,out var obj); client=(IAudioClient)obj;
            client.GetMixFormat(out mix); format=WaveFormat.Read(mix);
            Device=Device with { SampleRate=format.SampleRate, Channels=format.Channels };
            analysis=new AudioAnalysis(format.SampleRate,format.Channels,complexAdmission:complexAdmission);
            rhythmTap=rhythm?.CreateSourceTap(format.SampleRate,format.Channels);
            scratch=new float[checked(format.SampleRate*format.Channels/2)];
            Guid session=Guid.Empty; client.Initialize(0,0x20000,1_000_000,0,mix,ref session);
            iid=typeof(IAudioCaptureClient).GUID;client.GetService(ref iid,out obj);capture=(IAudioCaptureClient)obj;
            client.Start();started=true;lastAnalysis=Environment.TickCount64;
        }
        catch { Dispose(); throw; }
        finally { if(mix!=IntPtr.Zero)Marshal.FreeCoTaskMem(mix); }
    }
    public bool IsDefaultDevice()
    {
        IMMDevice? current=null;
        try { enumerator!.GetDefaultAudioEndpoint(0,1,out current);current.GetId(out var id);return id==Device.Id; }
        finally { Release(current); }
    }
    public Analysis? Poll()
    {
        // Bound each poll so lease/stop processing cannot be starved by a producer.
        for(int packets=0;packets<32;packets++)
        {
            capture!.GetNextPacketSize(out uint pending); if(pending==0)break;
            capture.GetBuffer(out var data,out uint frames,out uint flags,out _,out _);
            if(frames==0)break;
            try
            {
                if((flags & ~7u)!=0)throw new InvalidOperationException("Unsupported audio buffer flags");
                if((flags&1)!=0){analysis.Reset();rhythmTap?.Discontinuity();} // Discontinuity clears the FFT window. Flag4 invalidates device timestamps; only local observation UTC is exposed.
                int length=checked((int)frames*format.Channels);
                if(length>scratch.Length)throw new InvalidOperationException("Audio packet exceeds bound");
                if((flags&2)!=0)Array.Clear(scratch,0,length);
                else { if(data==IntPtr.Zero)throw new InvalidOperationException("Missing audio data");format.Decode(data,scratch.AsSpan(0,length)); }
                analysis.Add(scratch.AsSpan(0,length));
                rhythmTap?.Add(scratch.AsSpan(0,length),System.Diagnostics.Stopwatch.GetTimestamp());
                Array.Clear(scratch,0,length);
            }
            finally { capture.ReleaseBuffer(frames); }
        }
        if(Environment.TickCount64-lastAnalysis<50)return null;
        lastAnalysis=Environment.TickCount64;return analysis.Take();
    }
    public void Dispose()
    {
        try{rhythmTap?.Dispose();}catch{/* A managed tap must not prevent COM release. */}
        if(started) { try { client?.Stop(); } catch(COMException) { } started=false; }
        try { Release(capture); }
        finally { capture=null;try { Release(client); }
            finally { client=null;try { Release(endpoint); }
                finally { endpoint=null;try { Release(enumerator); }
                    finally { enumerator=null;if(scratch is not null)Array.Clear(scratch); } } } }
    }
    static IMMDeviceEnumerator CreateEnumerator()
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("Windows WASAPI is required");
        return (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"),true)!)!;
    }
    static DeviceInfo Describe(IMMDevice d)
    {
        d.GetId(out var id); IPropertyStore? store=null;var value=new PropVariant();
        try { d.OpenPropertyStore(0,out store);var key=new PropertyKey { FormatId=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"),Id=14 };store.GetValue(ref key,out value);
            string name=value.Type==31?Marshal.PtrToStringUni(value.Pointer)??"Default output":"Default output";
            return new DeviceInfo(id,name,"system-mix"); }
        finally { PropVariantClear(ref value);Release(store); }
    }
    static void Release(object? value) { if(OperatingSystem.IsWindows() && value is not null && Marshal.IsComObject(value))Marshal.FinalReleaseComObject(value); }
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
}

public sealed record WaveFormat(int SampleRate,int Channels,int Bits,bool Float)
{
    public static WaveFormat Read(IntPtr p)
    {
        int tag=(ushort)Marshal.ReadInt16(p,0),channels=(ushort)Marshal.ReadInt16(p,2),rate=Marshal.ReadInt32(p,4);
        int align=(ushort)Marshal.ReadInt16(p,12),bits=(ushort)Marshal.ReadInt16(p,14),extra=(ushort)Marshal.ReadInt16(p,16);
        if(tag==0xfffe)
        {
            if(extra<22 || (ushort)Marshal.ReadInt16(p,18)!=bits)throw new NotSupportedException("Unsupported extensible valid bits");
            Guid subtype=Marshal.PtrToStructure<Guid>(p+24);
            tag=subtype==new Guid("00000003-0000-0010-8000-00aa00389b71")?3:subtype==new Guid("00000001-0000-0010-8000-00aa00389b71")?1:0;
        }
        if(rate<8000||rate>192000||channels<1||channels>8||align!=channels*bits/8||
           !(tag==3&&bits==32 || tag==1&&(bits==16||bits==24||bits==32)))throw new NotSupportedException("Unsupported output mix format");
        return new WaveFormat(rate,channels,bits,tag==3);
    }
    public unsafe void Decode(IntPtr source,Span<float> target)
    {
        byte* p=(byte*)source;
        for(int i=0;i<target.Length;i++,p+=Bits/8)
        {
            float value=Float?*(float*)p:Bits==16?*(short*)p/32768f:Bits==32?*(int*)p/2147483648f:((p[0]|p[1]<<8|p[2]<<16)<<8>>8)/8388608f;
            target[i]=float.IsFinite(value)?Math.Clamp(value,-1,1):0;
        }
    }
}
[StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid FormatId; public uint Id; }
[StructLayout(LayoutKind.Explicit,Size=24)] struct PropVariant { [FieldOffset(0)]public ushort Type;[FieldOffset(8)]public IntPtr Pointer; }
[ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
 void EnumAudioEndpoints(int flow,uint mask,out IntPtr devices);
 void GetDefaultAudioEndpoint(int flow,int role,out IMMDevice device);
 void GetDevice([MarshalAs(UnmanagedType.LPWStr)]string id,out IMMDevice device);
 void RegisterEndpointNotificationCallback(IntPtr callback);void UnregisterEndpointNotificationCallback(IntPtr callback);
}
[ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
 void Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object value);
 void OpenPropertyStore(uint access,out IPropertyStore store);void GetId([MarshalAs(UnmanagedType.LPWStr)]out string id);void GetState(out uint state);
}
[ComImport,Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
 void GetCount(out uint count);void GetAt(uint index,out PropertyKey key);void GetValue(ref PropertyKey key,out PropVariant value);void SetValue(ref PropertyKey key,ref PropVariant value);void Commit();
}
[ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient
{
 void Initialize(int share,uint flags,long duration,long periodicity,IntPtr format,ref Guid session);
 void GetBufferSize(out uint frames);void GetStreamLatency(out long latency);void GetCurrentPadding(out uint frames);
 [PreserveSig]int IsFormatSupported(int share,IntPtr format,out IntPtr closest);
 void GetMixFormat(out IntPtr format);void GetDevicePeriod(out long normal,out long minimum);
 void Start();void Stop();void Reset();void SetEventHandle(IntPtr handle);void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)]out object service);
}
[ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
 void GetBuffer(out IntPtr data,out uint frames,out uint flags,out ulong position,out ulong qpc);
 void ReleaseBuffer(uint frames);void GetNextPacketSize(out uint frames);
}