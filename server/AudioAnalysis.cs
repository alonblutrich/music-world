using System.Numerics;
namespace MusicWorld;
// Bounded, in-memory, channel-power FFT. Bands are visual relative levels, not calibrated sound pressure.
public sealed class AudioAnalysis(int sampleRate, int channels)
{
    public const int Size = 1024;
    readonly float[,] ring = new float[channels, Size];
    int position, count;
    double sum, peak; long samples;
    public void Reset() { Array.Clear(ring); position = count = 0; sum = peak = 0; samples = 0; }
    public void Add(ReadOnlySpan<float> interleaved)
    {
        if (interleaved.Length % channels != 0) throw new ArgumentException("Incomplete frame");
        for (int i = 0; i < interleaved.Length; i += channels)
        {
            for (int c = 0; c < channels; c++)
            {
                float x = float.IsFinite(interleaved[i+c]) ? Math.Clamp(interleaved[i+c], -1, 1) : 0;
                ring[c,position] = x; sum += x*x; peak = Math.Max(peak, Math.Abs(x)); samples++;
            }
            position = (position+1)%Size; count = Math.Min(Size,count+1);
        }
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
        var result=new Analysis(Math.Clamp(Math.Sqrt(sum/samples),0,1),Band(20,250),Band(250,4000),Band(4000,upper),peak,spectrum);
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