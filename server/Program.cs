using System.Diagnostics;
using MusicWorld;
// Explicit local mode bypasses learned selection completely; default learned policy is unchanged.
var startup=NormalResponseStartup.Select(args,static()=>
{
    string config=Path.GetFullPath(Path.Combine(".local","rhythm-zero.json"));
    return File.Exists(config)?new ZeroRhythmRuntime(config):null;
});
IRhythmRuntime? rhythm=startup.Rhythm;
try
{
    var app=MusicWorldHost.Build(startup.HostArguments,new WasapiFactory(rhythm,startup.ComplexAdmission),rhythm);
    new ReviewedProfileBrowser(startup.ReviewedProfile,static info=>{using var opened=Process.Start(info);}).Bind(app.Lifetime.ApplicationStarted);
    app.Run();
}
finally{rhythm?.Dispose();}

internal static class NormalResponseStartup
{
    internal sealed record Selection(bool LocalResponse,IRhythmRuntime? Rhythm,string[] HostArguments,bool ComplexAdmission=false,bool ReviewedProfile=false);
    internal static Selection Select(string[] arguments,Func<IRhythmRuntime?> configuredLearned)
    {
        const string option="--local-response";bool local=false,complex=false,reviewed=false;var host=new List<string>(arguments.Length);
        for(int i=0;i<arguments.Length;i++)
        {
            string arg=arguments[i];
            const string reviewOption="--reviewed-profile";
            if(arg==reviewOption)
            {
                if(reviewed)throw new ArgumentException("Use --reviewed-profile only once");
                if(i+1<arguments.Length&&new[]{"true","false","0","1"}.Contains(arguments[i+1],StringComparer.OrdinalIgnoreCase))throw new ArgumentException("--reviewed-profile takes no value");
                reviewed=true;continue;
            }
            if(arg.Equals(reviewOption,StringComparison.OrdinalIgnoreCase)||arg.StartsWith(reviewOption+"=",StringComparison.OrdinalIgnoreCase)||arg.StartsWith(reviewOption+":",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Use exact --reviewed-profile without a value");
            const string complexOption="--native-complex-admission";
            if(arg==complexOption)
            {
                if(complex)throw new ArgumentException("Use --native-complex-admission only once");
                if(i+1<arguments.Length&&new[]{"true","false","0","1"}.Contains(arguments[i+1],StringComparer.OrdinalIgnoreCase))throw new ArgumentException("--native-complex-admission takes no value");
                complex=true;continue;
            }
            if(arg.Equals(complexOption,StringComparison.OrdinalIgnoreCase)||arg.StartsWith(complexOption+"=",StringComparison.OrdinalIgnoreCase)||arg.StartsWith(complexOption+":",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Use exact --native-complex-admission without a value");
            if(arg==option)
            {
                if(local)throw new ArgumentException("Use --local-response only once");
                if(i+1<arguments.Length&&new[]{"true","false","0","1"}.Contains(arguments[i+1],StringComparer.OrdinalIgnoreCase))throw new ArgumentException("--local-response takes no value");
                local=true;continue;
            }
            if(arg.Equals(option,StringComparison.OrdinalIgnoreCase)||arg.StartsWith(option+"=",StringComparison.OrdinalIgnoreCase)||arg.StartsWith(option+":",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Use exact --local-response without a value");
            host.Add(arg);
        }
        if(reviewed&&(!complex||local||host.Count!=0))throw new ArgumentException("Reviewed profile requires --native-complex-admission and no other options");
        // No config-path resolution, existence check, runtime or worker construction on the local branch.
        return new(local,local?null:configuredLearned(),host.ToArray(),complex,reviewed);
    }
}

// Fixed opt-in browser navigation only; readiness never starts capture or owns the browser process.
internal sealed class ReviewedProfileBrowser(bool enabled,Action<ProcessStartInfo> open)
{
    internal const string Url="http://127.0.0.1:8765/?nativeMaterialAccent=1&frameRecovery=1&visualProfile=1&nativeRoofIntensity=1";
    int attempted;
    internal void Bind(CancellationToken applicationStarted)
    {
        if(enabled)applicationStarted.Register(OpenOnce);
    }
    void OpenOnce()
    {
        if(Interlocked.Exchange(ref attempted,1)!=0)return;
        try{open(new ProcessStartInfo(Url){UseShellExecute=true});}
        catch{Console.Error.WriteLine("Reviewed profile browser unavailable. Open "+Url);}
    }
}
