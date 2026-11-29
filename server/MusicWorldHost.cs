using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
namespace MusicWorld;

// One production host for the real loopback factory and explicit in-process tests.
// No PCM/event injection route, alternate listener, relaxed guard or renderer.
public static class MusicWorldHost
{
    public static WebApplication Build(string[] args,ILoopbackFactory factory,IRhythmRuntime? rhythm=null)
    {
var builder=WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(RequestGuard.Origin);
builder.WebHost.ConfigureKestrel(o=>{o.Limits.MaxRequestBodySize=1024;o.Limits.RequestHeadersTimeout=TimeSpan.FromSeconds(5);});
builder.Logging.ClearProviders(); // No audio, token, URL or request payload logging.
var captureService=new CaptureService(factory,rhythm:rhythm);
builder.Services.AddSingleton(captureService);
var app=builder.Build();
int rejectionDiagnosticCount=0; // Process-wide, saturating budget; no request values are logged.
app.Use(async(context,next)=>
{
    var r=context.Request;
    // Public static GET/HEAD navigation may be cross-site. The API retains its separate guard.
    bool api=r.Path.StartsWithSegments("/api");
    bool allowed=api?RequestGuard.Allow(r.Host.Value??"",r.Method,r.Headers.Origin.FirstOrDefault(),r.Headers["Sec-Fetch-Site"].FirstOrDefault()):
        RequestGuard.AllowStatic(r.Host.Value??"",r.Method,r.Headers.Origin.Count==0?null:r.Headers.Origin.ToString());
    context.Response.Headers.CacheControl="no-store";
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
    if(!allowed)
    {
        // Reserve at most eight diagnostic slots, including under concurrent rejections.
        while(true)
        {
            int count=Volatile.Read(ref rejectionDiagnosticCount);
            if(count>=8)break;
            if(Interlocked.CompareExchange(ref rejectionDiagnosticCount,count+1,count)!=count)continue;
            Console.Error.WriteLine($"HTTP_GUARD_REJECT hostMatch={r.Host.Value=="127.0.0.1:8765"} originPresent={r.Headers.Origin.Count!=0} originMatch={r.Headers.Origin.FirstOrDefault()==RequestGuard.Origin} fetchCrossSite={r.Headers["Sec-Fetch-Site"]=="cross-site"} isAPI={api} methodGETonly={HttpMethods.IsGet(r.Method)}");
            break;
        }
        context.Response.StatusCode=403;return;
    }
    try{await next();}catch(ApiException e){context.Response.StatusCode=e.Status;await context.Response.WriteAsJsonAsync(new{error=e.Message});}
});
app.MapGet("/api/session",(CaptureService capture)=>capture.Session());
app.MapPost("/api/start",(HttpRequest r,StartRequest body,CaptureService capture)=>capture.Start(r.Headers["X-Music-Session"].ToString(),r.Headers["X-Music-Token"].ToString(),body));
app.MapPost("/api/stop",(HttpRequest r,StopRequest body,CaptureService capture)=>capture.Stop(r.Headers["X-Music-Session"].ToString(),r.Headers["X-Music-Token"].ToString(),body.Generation));
app.MapGet("/api/metrics",(HttpRequest r,CaptureService capture)=>
{
    if(!long.TryParse(r.Headers["X-Music-Generation"],out var generation))throw new ApiException(400,"Missing generation");
    return capture.Metrics(r.Headers["X-Music-Session"].ToString(),r.Headers["X-Music-Token"].ToString(),generation);
});
// Find this checkout from normal source cwd, or from the built artifact. Never serve the source root.
string? web=null;
for(var dir=new DirectoryInfo(Directory.GetCurrentDirectory());dir is not null;dir=dir.Parent)
    if(File.Exists(Path.Combine(dir.FullName,"server","MusicWorld.Server.csproj"))&&Directory.Exists(Path.Combine(dir.FullName,"web"))){web=Path.Combine(dir.FullName,"web");break;}
if(web is null)throw new InvalidOperationException("Run Music World from its source checkout");
app.UseDefaultFiles(new DefaultFilesOptions{FileProvider=new PhysicalFileProvider(web)});
app.UseStaticFiles(new StaticFileOptions{FileProvider=new PhysicalFileProvider(web)});
app.Lifetime.ApplicationStopped.Register(()=>{try{captureService.Dispose();}finally{rhythm?.Dispose();}});
return app;
    }
}
