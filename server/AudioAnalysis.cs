using System.Numerics;
[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("MusicWorld.Checks")]
namespace MusicWorld;
// Bounded, in-memory, channel-power FFT. Bands are visual relative levels, not calibrated sound pressure.
public sealed class AudioAnalysis(int sampleRate, int channels, Func<bool>? attackBudgetExceeded=null, bool complexAdmission=false)
{
    public const int Size = 1024;
    internal const string AttackCoefficientVersion="ATTACK-1-trained1-wide-highratio-low-excess-release-v1";
    internal Action<AttackHopObservation>? AttackObserver { set=>attack.Observer=value; }
    readonly AttackAnalysis attack=new(sampleRate,channels,attackBudgetExceeded,complexAdmission,Transform);
    readonly float[,] ring = new float[channels, Size];
    int position, count;
    double sum, peak; long samples;
    public void Reset() { Array.Clear(ring); position = count = 0; sum = peak = 0; samples = 0; attack.Reset(); }
    public void Add(ReadOnlySpan<float> interleaved)
    {
        if (interleaved.Length % channels != 0) throw new ArgumentException("Incomplete frame");
        attack.BeginAdd();
        for (int i = 0; i < interleaved.Length; i += channels)
        {
            bool scan=attack.BeginFrame();
            for (int c = 0; c < channels; c++)
            {
                float x = float.IsFinite(interleaved[i+c]) ? Math.Clamp(interleaved[i+c], -1, 1) : 0;
                if(scan)attack.AddSample(c,x,float.IsFinite(interleaved[i+c]));
                ring[c,position] = x; sum += x*x; peak = Math.Max(peak, Math.Abs(x)); samples++;
            }
            position = (position+1)%Size; count = Math.Min(Size,count+1);
            attack.EndFrame(scan);
        }
        attack.EndAdd();
    }
    public Analysis? Take()
    {
        if (samples == 0) return null;
        var powers = new double[Size/2]; var fft = new Complex[Size];
        for (int c = 0; c < channels; c++)
        {
            for (int i=0;i<Size;i++) fft[i] = ring[c,(position+i)%Size] * (0.5-0.5*Math.Cos(2*Math.PI*i/(Size-1)));
            Transform(fft);
            for(int i=1;i<powers.Length;i++) powers[i] += fft[i].Magnitude*fft[i].Magnitude/channels;
        }
        var spectrum = new double[64];
        double upper = Math.Min(20000,sampleRate/2.0);
        for(int b=0;b<64;b++)
        {
            double lo=20*Math.Pow(upper/20,b/64.0), hi=20*Math.Pow(upper/20,(b+1)/64.0);
            double power=0; int n=0;
            for(int k=Math.Max(1,(int)Math.Floor(lo*Size/sampleRate));k<Math.Min(powers.Length,Math.Max(2,(int)Math.Ceiling(hi*Size/sampleRate)));k++) { power=Math.Max(power,powers[k]); n++; }
            spectrum[b]=n==0?0:Scale(Math.Sqrt(power)*4/Size);
        }
        double Band(double lo,double hi) { double p=0; for(int k=1;k<powers.Length;k++) if(k*sampleRate/(double)Size>=lo && k*sampleRate/(double)Size<hi) p+=powers[k]; return Scale(Math.Sqrt(p)*Math.Sqrt(8.0/3)/Size); }
        var snapshot=attack.Snapshot();
        var result=new Analysis(Math.Clamp(Math.Sqrt(sum/samples),0,1),Band(20,250),Band(250,4000),Band(4000,upper),peak,spectrum,snapshot,attack.Status,attack.OverloadCount);
        sum=peak=0;samples=0;return result;
    }
    static double Scale(double x) => Math.Clamp((20*Math.Log10(Math.Max(x,1e-6))+72)/72,0,1);
    static void Transform(Complex[] x)
    {
        int n=x.Length;
        for(int i=1,j=0;i<n;i++) { int bit=n>>1; for(; (j&bit)!=0;bit>>=1)j^=bit; j^=bit; if(i<j)(x[i],x[j])=(x[j],x[i]); }
        for(int len=2;len<=n;len<<=1) { Complex root=Complex.FromPolarCoordinates(1,-2*Math.PI/len); for(int i=0;i<n;i+=len) { Complex w=1; for(int j=0;j<len/2;j++) { var u=x[i+j];var v=x[i+j+len/2]*w;x[i+j]=u+v;x[i+j+len/2]=u-v;w*=root; } } }
    }
}
// WIDE high-ratio correction retained. LOW peak/release now use pre-update excess energy; gates/scoring/refractory unchanged.
sealed class AttackAnalysis
{
    const long SafeInteger=9007199254740991;
    readonly int rate,channels,hop,warmup,refractory,retention;
    readonly double alphaL,alphaH,slowAlpha;
    readonly double[] lpL,lpH,bucket=new double[3],slow=new double[3],previous=new double[3],fast=new double[3],latchedPeak=new double[2];
    readonly double[,] rolling=new double[4,3];
    readonly List<AttackEventV1> history=new(16);readonly Func<bool>? budgetTest;
    long epoch=1,end,scanned,lastId,expired,overflow,lastOnset=-1,workStart;
    int hopCount,rollingIndex,completeHops,packetFrames,releaseHops;
    bool packetEnabled=true,armed=true,latchLow,latchWide;
    Pending? pending;
    readonly ComplexAttackAdmission? complex;
    internal Action<AttackHopObservation>? Observer;
    public long OverloadCount { get; private set; }
    public string Status { get; private set; }="priming";
    sealed class Pending(long onset,long peakEnd,double score,bool low,bool wide)
    { public long Onset=onset,PeakEnd=peakEnd;public double Score=score;public bool Low=low,Wide=wide;public int Subsequent; }
    public AttackAnalysis(int rate,int channels,Func<bool>? budgetTest,bool complexAdmission,Action<Complex[]> transform)
    {
        this.rate=rate;this.channels=channels;this.budgetTest=budgetTest;
        hop=Math.Max(1,(int)Math.Round(rate*.002,MidpointRounding.AwayFromZero));warmup=(int)Math.Ceiling(rate*.5);
        refractory=(int)Math.Ceiling(rate*.140);retention=(int)Math.Ceiling(rate*.5);
        alphaL=1-Math.Exp(-2*Math.PI*180/rate);alphaH=1-Math.Exp(-2*Math.PI*1800/rate);slowAlpha=1-Math.Exp(-hop/(rate*.120));
        lpL=new double[channels];lpH=new double[channels];
        if(complexAdmission&&(rate is 44100 or 48000)&&(channels is 1 or 2))complex=new(rate,channels,transform);
    }
    public void Reset()
    {
        if(++epoch>SafeInteger)throw new InvalidOperationException("Attack epoch exhausted");
        end=scanned=lastId=expired=overflow=0;lastOnset=-1;hopCount=rollingIndex=completeHops=releaseHops=0;
        Array.Clear(lpL);Array.Clear(lpH);Array.Clear(bucket);Array.Clear(slow);Array.Clear(previous);Array.Clear(latchedPeak);Array.Clear(rolling);
        complex?.Reset();history.Clear();pending=null;armed=true;latchLow=latchWide=false;Status="priming";
    }
    public void BeginAdd(){workStart=System.Diagnostics.Stopwatch.GetTimestamp();packetFrames=0;packetEnabled=true;if(Status=="overload")Status="priming";}
    bool BudgetHit()=>budgetTest?.Invoke()??System.Diagnostics.Stopwatch.GetElapsedTime(workStart).TotalMilliseconds>=4;
    void Exhaust()
    {
        Reset();if(++OverloadCount>SafeInteger)throw new InvalidOperationException("Attack overload count exhausted");
        packetEnabled=false;Status="overload";
    }
    public bool BeginFrame()
    {
        if(packetEnabled&&packetFrames%128==0&&BudgetHit())Exhaust();
        return packetEnabled;
    }
    public void AddSample(int channel,float x,bool finite)
    {
        complex?.Sample(channel,x,finite,end);
        lpL[channel]+=alphaL*(x-lpL[channel]);lpH[channel]+=alphaH*(x-lpH[channel]);
        double l=lpL[channel],m=lpH[channel]-l,h=x-lpH[channel];
        bucket[0]+=l*l;bucket[1]+=m*m;bucket[2]+=h*h;
    }
    public void EndFrame(bool scan)
    {
        if(++end>SafeInteger)throw new InvalidOperationException("Attack source index exhausted");packetFrames++;
        if(!scan){complex?.Gap(end);return;}scanned++;hopCount++;
        if(hopCount==hop){EvaluateHop();hopCount=0;Array.Clear(bucket);}
    }
    public void EndAdd(){if(packetEnabled&&BudgetHit())Exhaust();}
    void EvaluateHop()
    {
        Array.Clear(fast);
        for(int band=0;band<3;band++)
        {
            rolling[rollingIndex,band]=bucket[band]/(hop*channels);
            for(int k=0;k<4;k++)fast[band]+=rolling[k,band]/4;
        }
        rollingIndex=(rollingIndex+1)%4;completeHops++;
        bool ready=scanned>=warmup&&completeHops>=4;
        double total=fast[0]+fast[1]+fast[2];
        bool Gate(int band)=>fast[band]>=.000004&&fast[band]>=4*Math.Max(slow[band],1e-12)&&fast[band]>previous[band]*1.15;
        bool low=ready&&total>0&&Gate(0)&&fast[0]/total>=.35;
        bool wide=ready&&total>0&&fast[1]>=.000004&&fast[1]>previous[1]*1.15&&Gate(2)&&fast[1]/total>=.02&&fast[2]/total>=.10;
        // Test-only observer runs only when explicitly attached by the friend managed-checks assembly.
        // It sees actual native hop variables before state transitions; no PCM or wire diagnostics.
        Observer?.Invoke(new AttackHopObservation(end,ready,armed,(double[])fast.Clone(),(double[])slow.Clone(),(double[])previous.Clone(),
            new[]{fast[0]>=.000004,fast[1]>=.000004,fast[2]>=.000004},
            new[]{fast[0]>=4*Math.Max(slow[0],1e-12),fast[1]>=4*Math.Max(slow[1],1e-12),fast[2]>=4*Math.Max(slow[2],1e-12)},
            new[]{fast[0]>previous[0]*1.15,fast[1]>previous[1]*1.15,fast[2]>previous[2]*1.15},
            new[]{total>0?fast[0]/total:0,total>0?fast[1]/total:0,total>0?fast[2]/total:0},low,wide));
        double lowScore=low?Math.Sqrt(Math.Max(fast[0]-previous[0],0))/.25:0;
        double wideScore=wide?Math.Sqrt(Math.Max(fast[1]-previous[1],0)+Math.Max(fast[2]-previous[2],0))/.25:0;
        double score=Math.Clamp(Math.Max(lowScore,wideScore),0,1);
        if(!double.IsFinite(total)||!double.IsFinite(score))throw new InvalidOperationException("Invalid attack energy");
        // LOW latch/release use the same pre-update excess above the slow background; WIDE remains absolute.
        double lowExcess=Math.Max(0,fast[0]-slow[0]);
        bool started=false;
        if(armed&&(low||wide))
        {
            armed=false;latchLow=low;latchWide=wide;latchedPeak[0]=lowExcess;latchedPeak[1]=fast[1]+fast[2];releaseHops=0;
            long onset=end-hop;
            if(lastOnset<0||onset-lastOnset>=refractory||(pending is null&&complex?.TryAdmit(end)==true)){pending=new Pending(onset,end,score,low,wide);started=true;}
        }
        if(pending is {} p&&!started)
        {
            p.Subsequent++;p.Low|=low;p.Wide|=wide;latchLow|=low;latchWide|=wide;
            bool confirm=score<=p.Score||p.Subsequent>=6;
            if(score>p.Score){p.Score=score;p.PeakEnd=end;}
            if(confirm)
            {
                Expire();
                if(history.Count==16){history.RemoveAt(0);overflow++;}
                if(++lastId>SafeInteger)throw new InvalidOperationException("Attack ID exhausted");
                history.Add(new AttackEventV1(lastId,p.Onset,p.PeakEnd,end,p.Low&&p.Wide?"mixed":p.Low?"low-attack":"wide-attack",p.Score,0));
                lastOnset=p.Onset;pending=null;
            }
        }
        if(!armed)
        {
            latchedPeak[0]=Math.Max(latchedPeak[0],lowExcess);latchedPeak[1]=Math.Max(latchedPeak[1],fast[1]+fast[2]);
            bool released=(!latchLow||lowExcess<=latchedPeak[0]*.70)&&(!latchWide||fast[1]+fast[2]<=latchedPeak[1]*.70);
            releaseHops=released?releaseHops+1:0;
            if(pending is null&&releaseHops>=3){armed=true;latchLow=latchWide=false;releaseHops=0;}
        }
        for(int band=0;band<3;band++){slow[band]+=(bucket[band]/(hop*channels)-slow[band])*slowAlpha;previous[band]=fast[band];}
        if(ready)Status="available";
    }
    void Expire(){while(history.Count>0&&end-history[0].OnsetSampleIndex>retention){history.RemoveAt(0);expired++;}}
    public AttackSnapshotV1 Snapshot()
    {
        Expire();var copy=history.Select(e=>e with{AgeAtSnapshotMs=(end-e.OnsetSampleIndex)*1000.0/rate}).ToArray();
        return new AttackSnapshotV1(epoch,rate,end,0,copy.Length==0?null:copy[0].Id,lastId,expired,overflow,Array.AsReadOnly(copy),System.Diagnostics.Stopwatch.GetTimestamp());
    }
}
internal sealed record AttackHopObservation(long EndSampleIndex,bool Ready,bool Armed,double[] Fast,double[] Slow,double[] PreviousFast,bool[] FloorPass,bool[] RatioPass,bool[] GrowthPass,double[] Shares,bool LowEligible,bool WideEligible);
