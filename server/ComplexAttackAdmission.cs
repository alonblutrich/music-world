using System.Numerics;
namespace MusicWorld;

// Experimental causal admission only; this scalar does not classify percussion or replace release gates.
// Created only by the explicit startup opt-in. Work stays inside AttackAnalysis's existing Add budget.
internal sealed class ComplexAttackAdmission
{
    internal const double Threshold=.17155731856933055; // Fixed exposed-development selection; never adapted online.
    const int Size=1024;
    readonly int channels,hop,capacity;
    readonly float[,] ring;
    readonly Complex[][] windows=[new Complex[Size],new Complex[Size],new Complex[Size]];
    readonly Action<Complex[]> transform;
    long validAfter;

    internal ComplexAttackAdmission(int rate,int channels,Action<Complex[]> transform)
    {
        if(rate is not(44100 or 48000)||channels is not(1 or 2))throw new ArgumentOutOfRangeException(nameof(rate));
        this.channels=channels;this.transform=transform;
        hop=(int)Math.Round(rate*.002,MidpointRounding.AwayFromZero);
        capacity=Size+2*hop;ring=new float[channels,capacity];validAfter=capacity;
    }
    internal void Reset()
    {
        Array.Clear(ring);foreach(var window in windows)Array.Clear(window);validAfter=capacity;
    }
    internal void Sample(int channel,float value,bool finite,long index)
    {
        ring[channel,(int)(index%capacity)]=value;
        if(!finite)validAfter=index+capacity+1;
    }
    internal void Gap(long end)=>validAfter=end+capacity;
    internal bool TryAdmit(long end)
    {
        if(end<capacity||end<validAfter)return false;
        double numerator=0,denominator=0;
        for(int channel=0;channel<channels;channel++)
        {
            for(int j=0;j<3;j++)
            {
                long start=end-(2-j)*hop-Size;
                for(int i=0;i<Size;i++)
                    windows[j][i]=new Complex(ring[channel,(int)((start+i)%capacity)]*(.5-.5*Math.Cos(2*Math.PI*i/1023)),0);
                transform(windows[j]);
            }
            for(int k=1;k<512;k++)
            {
                var previous=windows[1][k];var current=windows[2][k];
                double phase=2*Math.Atan2(previous.Imaginary,previous.Real)-Math.Atan2(windows[0][k].Imaginary,windows[0][k].Real);
                var predicted=Complex.FromPolarCoordinates(previous.Magnitude,phase);
                numerator+=(current-predicted).Magnitude;
                denominator+=current.Magnitude+previous.Magnitude;
            }
        }
        double ratio=numerator/Math.Max(denominator,1e-12);
        return double.IsFinite(ratio)&&ratio>=0&&ratio<=1+1e-12&&ratio>Threshold;
    }
}
