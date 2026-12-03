using MusicWorld;
using System.Diagnostics;
public static class AttackChecks
{
    public static async Task<int> Run()
    {
        int count=0;void Check(bool ok,string name){if(!ok)throw new Exception("FAIL ATTACK-1 "+name);count++;Console.WriteLine("PASS ATTACK-1 synthetic "+name);}
        var aa=new AudioAnalysis(48000,2,()=>false);var quiet=new float[960];
        for(int i=0;i<49;i++)aa.Add(quiet);
        var before=aa.Take()!;Check(before.AttackStatus=="priming"&&before.AttackSnapshot!.EndSampleIndex==23520,"499ms-or-less does not prime");
        aa.Add(quiet);var primed=aa.Take()!;
        Check(primed.AttackStatus=="available"&&primed.AttackSnapshot!.EndSampleIndex==24000,"500ms continuously scanned primes");
        var frozen=primed.AttackSnapshot!;aa.Add(quiet);aa.Take();Check(frozen.EndSampleIndex==24000&&frozen.Events.Count==0,"snapshot metadata is immutable");
        aa.Reset();aa.Add(quiet);var reset=aa.Take()!;
        Check(reset.AttackSnapshot!.AnalysisEpoch==2&&reset.AttackSnapshot.EndSampleIndex==480&&reset.AttackStatus=="priming","discontinuity resets epoch and cursor");
        // Regression: elapsed waiting after Add is not attack work; Take must never invoke the work guard.
        bool waitingGap=false;int guardCalls=0;
        var takeGap=new AudioAnalysis(48000,2,()=>{guardCalls++;return waitingGap;});
        for(int i=0;i<50;i++)takeGap.Add(new float[960]);takeGap.Take();
        for(int packet=0;packet<8;packet++)
        {
            var kick=new float[960];for(int f=0;f<480;f++){double t=(packet*480+f)/48000.0;float x=(float)(.5*Math.Sin(2*Math.PI*70*t)*Math.Exp(-t/.018));kick[2*f]=x;kick[2*f+1]=-x;}takeGap.Add(kick);
        }
        var historyBeforeGap=takeGap.Take()!;
        Check(historyBeforeGap.AttackSnapshot!.Events.Count>0,"Take-gap regression has actual retained attack history");
        takeGap.Add(new float[128*2]);int callsAfterAdd=guardCalls;waitingGap=true;
        var afterGap=takeGap.Take()!;
        Check(guardCalls==callsAfterAdd,"Take never calls Add work guard after delayed multiple128-frame packet");
        Check(afterGap.AttackSnapshot!.AnalysisEpoch==historyBeforeGap.AttackSnapshot.AnalysisEpoch&&afterGap.AttackOverloadCount==historyBeforeGap.AttackOverloadCount&&afterGap.AttackStatus=="available","Take waiting gap preserves epoch and priming");
        Check(afterGap.AttackSnapshot.LastIssuedId==historyBeforeGap.AttackSnapshot.LastIssuedId&&afterGap.AttackSnapshot.Events.Select(e=>e.Id).SequenceEqual(historyBeforeGap.AttackSnapshot.Events.Select(e=>e.Id)),"Take waiting gap preserves retained event identity/history");
        int budgetChecks=0;bool inject=true;
        var overloaded=new AudioAnalysis(48000,2,()=>inject&&++budgetChecks==2);overloaded.Add(quiet);var gap=overloaded.Take()!;
        Check(gap.AttackStatus=="overload"&&gap.AttackOverloadCount==1&&gap.AttackSnapshot!.AnalysisEpoch==2,"mid-packet work exhaustion increments epoch/count");
        Check(gap.AttackSnapshot!.EndSampleIndex==352,"skipped tail advances source cursor only");
        inject=false;for(int i=0;i<49;i++)overloaded.Add(quiet);
        Check(overloaded.Take()!.AttackStatus=="priming","skipped tail cannot count toward continuous priming");
        overloaded.Add(quiet);var recovered=overloaded.Take()!;
        Check(recovered.AttackStatus=="available"&&recovered.AttackSnapshot!.EndSampleIndex==24352&&recovered.AttackOverloadCount==1,"500ms scanned recovery preserves overload counter");
        overloaded.Reset();overloaded.Add(quiet);Check(overloaded.Take()!.AttackOverloadCount==1,"discontinuity does not zero observed generation overload count");
        // Actual production filters receive deterministic in-memory kick-like attacks.
        var percussion=new AudioAnalysis(48000,2,()=>false);var events=new Dictionary<long,AttackEventV1>();AttackSnapshotV1? firstHistory=null;
        for(int packet=0;packet<160;packet++)
        {
            for(int f=0;f<480;f++)
            {
                double t=(packet*480+f)/48000.0;double x=0;
                foreach(double onset in new[]{.55,.62,1.05}){double age=t-onset;if(age>=0&&age<.08)x+=.5*Math.Sin(2*Math.PI*70*age)*Math.Exp(-age/.018);}
                quiet[2*f]=(float)x;quiet[2*f+1]=(float)-x;
            }
            percussion.Add(quiet);if(packet%5!=4)continue;
            var a=percussion.Take()!;foreach(var e in a.AttackSnapshot!.Events)events.TryAdd(e.Id,e);
            if(a.AttackSnapshot.Events.Count>0)firstHistory??=a.AttackSnapshot;
        }
        Check(events.Count==2,"blocked second attack is discarded; fall and new attack create exactly two events");
        var ordered=events.Values.OrderBy(e=>e.Id).ToArray();
        Check(ordered.Zip(ordered.Skip(1)).All(p=>p.Second.OnsetSampleIndex-p.First.OnsetSampleIndex>=6720),"refractory is measured from source onset indices");
        Check(ordered.All(e=>e.OnsetSampleIndex<e.PeakWindowEndSampleIndex&&e.PeakWindowEndSampleIndex<=e.ConfirmationEndSampleIndex),"onset/peak/confirmation ordering valid");
        Check(firstHistory!.Events.Count>0&&firstHistory.Events[0].AgeAtSnapshotMs>=0,"prior retained event snapshot survives later expiry");
        Check(percussion.Take() is null,"no samples means no invented attack snapshot");
        // Release/rearm plateau behavior: no delayed event merely because140ms elapsed.
        var plateau=new AudioAnalysis(48000,2,()=>false);var plateauIds=new HashSet<long>();
        for(int packet=0;packet<200;packet++)
        {
            for(int f=0;f<480;f++){double t=(packet*480+f)/48000.0;double amp=t<.55?0:t<1.5?.5:0;quiet[2*f]=quiet[2*f+1]=(float)(amp*Math.Sin(2*Math.PI*65*t));}
            plateau.Add(quiet);if(packet%5==4){var s=plateau.Take()!.AttackSnapshot!;foreach(var e in s.Events)plateauIds.Add(e.Id);}
        }
        Check(plateauIds.Count<=1,"sustained plateau cannot produce a repeated or delayed attack train");
        // Frame mapping uses producer monotonic stamp; quiet does not erase recent valid attacks.
        var factory=new SnapshotFactory();long now=1000;
        using(var service=new CaptureService(factory,()=>Interlocked.Read(ref now)))
        {
            var session=await service.Session();await service.Start(session.SessionId,session.Token,new(0,Guid.NewGuid().ToString()));
            async Task<Metrics> Frame(Func<Metrics,bool> predicate)
            {
                long deadline=Environment.TickCount64+2000;while(true){var m=await service.Metrics(session.SessionId,session.Token,1);if(predicate(m))return m;if(Environment.TickCount64>deadline)throw new TimeoutException("Synthetic mapping timeout");await Task.Delay(5);}
            }
            var available=await Frame(m=>m.AttackStatus=="available");
            Check(available.Signal=="silence"&&available.AttackV1!.Events.Count==1&&available.AttackOverloadCount==0,"fresh quiet frame retains recent attack with observed zero count");
            await Task.Delay(15);var aged=await Frame(m=>m.AttackV1?.SnapshotAgeMs>available.AttackV1!.SnapshotAgeMs);
            Check(aged.AttackV1!.SnapshotAgeMs>available.AttackV1!.SnapshotAgeMs,"Frame age advances from producer monotonic stamp");
            var good=factory.Current;
            factory.Current=good with{AttackSnapshot=good.AttackSnapshot! with{ObservedTimestamp=Stopwatch.GetTimestamp()+Stopwatch.Frequency}};
            var invalid=await Frame(m=>m.AttackStatus=="stale");Check(invalid.AttackV1 is null&&invalid.AttackOverloadCount is null,"future producer timestamp fails closed without clamping");
            factory.Current=good with{AttackStatus="overload",AttackOverloadCount=3,AttackSnapshot=good.AttackSnapshot! with{ObservedTimestamp=Stopwatch.GetTimestamp()}};
            var busy=await Frame(m=>m.AttackStatus=="overload");Check(busy.AttackV1 is null&&busy.AttackOverloadCount==3,"overload count observed from same immutable snapshot");
            var stopped=await service.Stop(session.SessionId,session.Token,1);Check(stopped.AttackStatus=="inactive"&&stopped.AttackV1 is null&&stopped.AttackOverloadCount is null,"Stop does not fabricate zero overload count");
        }
        // True-positive regression: high-heavy clap-like PCM, not constructed metric/gate vectors.
        // No device, network, stored audio, private fixture path or alternative detector is involved.
        static double ClapNoise(int index)
        {
            uint x=unchecked((uint)index*747796405u+2026112701u+2891336453u);
            x=((x>>((int)(x>>28)+4))^x)*277803737u;x=(x>>22)^x;return x/(double)uint.MaxValue*2-1;
        }
        static Dictionary<long,AttackEventV1> ExercisePcm(int rate,Func<int,double> sample,int durationMs)
        {
            // Work-budget behavior is separately checked above; isolate DSP logic from host scheduling here.
            var analysis=new AudioAnalysis(rate,2,()=>false);int packetFrames=rate/100;
            var packet=new float[packetFrames*2];var found=new Dictionary<long,AttackEventV1>();
            for(int start=0,number=0;start<rate*durationMs/1000;start+=packetFrames,number++)
            {
                for(int f=0;f<packetFrames;f++){float x=(float)sample(start+f);packet[2*f]=x;packet[2*f+1]=-x;}
                analysis.Add(packet);
                if(number%5==4)foreach(var e in analysis.Take()!.AttackSnapshot!.Events)found.TryAdd(e.Id,e);
            }
            Array.Clear(packet);return found;
        }
        foreach(int rate in new[]{44100,48000})foreach(int clapMs in new[]{4,8})foreach(int phaseMs in new[]{5,35})foreach(double strength in new[]{.18,.55})
        {
            int onset=(int)Math.Round((500+phaseMs)*rate/1000.0),length=(int)Math.Round(clapMs*rate/1000.0);
            double Sample(int index)
            {
                int offset=index-onset;if(offset<0||offset>=length)return 0;
                return strength*(ClapNoise(offset)-ClapNoise(offset-1))*.5*Math.Sin(Math.PI*offset/length);
            }
            var actual=ExercisePcm(rate,Sample,1200);
            Check(actual.Count==1&&actual.Values.All(e=>e.Kind is "wide-attack" or "mixed"&&
                e.OnsetSampleIndex>=onset-(int)Math.Ceiling(rate*.002)&&e.OnsetSampleIndex<=onset+rate*.020&&
                e.ConfirmationEndSampleIndex>=onset&&e.ConfirmationEndSampleIndex<=onset+rate*.040),
                $"first-post-priming actual clap {rate}Hz/{clapMs}ms/phase{phaseMs}/strength{strength} creates one wide/mixed event");
        }
        foreach(int rate in new[]{44100,48000})
        {
            Check(ExercisePcm(rate,index=>.02*ClapNoise(index),1500).Count==0,$"actual steady PCM noise {rate}Hz creates no event");
            Check(ExercisePcm(rate,index=>{double t=index/(double)rate;return (.015+.12*(.5-.5*Math.Cos(2*Math.PI*t/2)))*Math.Sin(2*Math.PI*75*t);},1500).Count==0,
                $"actual gradual bass swell {rate}Hz creates no event");
        }
        return count;
    }
    public static int ComplexAdmission()
    {
        int count=0;void Check(bool ok,string label){if(!ok)throw new Exception("FAIL complex admission "+label);count++;Console.WriteLine("PASS complex admission "+label);}
        var args=new[]{"--urls","http://127.0.0.1:8765","--native-complex-admission","--local-response"};
        var startup=NormalResponseStartup.Select(args,()=>throw new Exception("Local mode must not load learned runtime"));
        Check(startup.ComplexAdmission&&startup.LocalResponse&&startup.HostArguments.SequenceEqual(args.Take(2)),"Explicit option stripped; existing host/local options preserved");
        Check(!NormalResponseStartup.Select([],()=>null).ComplexAdmission,"Default remains OFF");
        foreach(var invalid in new[]{new[]{"--native-complex-admission","--native-complex-admission"},new[]{"--native-complex-admission=true"},new[]{"--NATIVE-COMPLEX-ADMISSION"},new[]{"--native-complex-admission","false"},new[]{"--native-complex-admission:1"}})
        {
            bool refused=false;try{NormalResponseStartup.Select(invalid,()=>throw new Exception("Invalid option reached runtime"));}catch(ArgumentException){refused=true;}
            Check(refused,"Malformed/duplicate opt-in rejected before runtime selection");
        }
        float[] packet=new float[960];
        List<AttackEventV1> Burst(AudioAnalysis analysis)
        {
            var events=new Dictionary<(long,long),AttackEventV1>();
            for(int number=0;number<160;number++)
            {
                for(int f=0;f<480;f++)
                {
                    double t=(number*480+f)/48000.0,x=0;
                    foreach(double onset in new[]{.55,.62,1.05}){double age=t-onset;if(age>=0&&age<.08)x+=.5*Math.Sin(2*Math.PI*70*age)*Math.Exp(-age/.018);}
                    packet[2*f]=(float)x;packet[2*f+1]=(float)-x;
                }
                analysis.Add(packet);
                if(number%5==4){var snapshot=analysis.Take()!.AttackSnapshot!;foreach(var e in snapshot.Events)events.TryAdd((snapshot.AnalysisEpoch,e.Id),e);}
            }
            return events.Values.ToList();
        }
        var baseline=Burst(new AudioAnalysis(48000,2,()=>false));
        var enabled=new AudioAnalysis(48000,2,()=>false,complexAdmission:true);var actual=Burst(enabled);
        Check(baseline.Count==2&&actual.Count==3,"Sequential real producer preserves baseline2 and recovers burst3");
        Check(actual[1].OnsetSampleIndex==29856&&actual[1].ConfirmationEndSampleIndex==30144,"Frozen causal admission/confirmation preserved");
        enabled.Reset();var replay=Burst(enabled);
        Check(replay.Select(e=>(e.Id,e.OnsetSampleIndex,e.PeakWindowEndSampleIndex,e.ConfirmationEndSampleIndex,e.Kind,e.Strength)).SequenceEqual(actual.Select(e=>(e.Id,e.OnsetSampleIndex,e.PeakWindowEndSampleIndex,e.ConfirmationEndSampleIndex,e.Kind,e.Strength))),"Reset clears complex history and reproduces semantic sequence");
        int calls=0;bool inject=true;
        var exhausted=new AudioAnalysis(48000,2,()=>inject&&++calls==2,complexAdmission:true);
        exhausted.Add(new float[960]);var overload=exhausted.Take()!;
        Check(overload.AttackStatus=="overload"&&overload.AttackOverloadCount==1&&overload.AttackSnapshot!.AnalysisEpoch==2&&overload.AttackSnapshot.Events.Count==0,"Existing work exhaustion atomically clears pending/history and increments epoch");
        inject=false;for(int i=0;i<50;i++)exhausted.Add(new float[960]);
        Check(exhausted.Take()!.AttackStatus=="available","Cold continuity required after overload");
        var unsupported=new AudioAnalysis(48000,3,()=>false,complexAdmission:true);unsupported.Add(new float[1440]);
        Check(unsupported.Take()!.AttackSnapshot!.EndSampleIndex==480,"Unsupported channels keep original path");
        bool incomplete=false;try{enabled.Add(new float[3]);}catch(ArgumentException){incomplete=true;}
        Check(incomplete,"Incomplete frame refused before mutation");
        // This pass uses the actual Stopwatch guard, including cold first-call/JIT work. No timing override.
        var real=new AudioAnalysis(48000,2,complexAdmission:true);var guarded=Burst(real);var final=real.Take();
        Check(guarded.All(e=>e.OnsetSampleIndex<e.PeakWindowEndSampleIndex&&e.PeakWindowEndSampleIndex<=e.ConfirmationEndSampleIndex),"Real4ms path retains valid issued event ordering");
        Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(new{mode="actual-stopwatch-4ms",events=guarded.Count,scope="Synthetic burst only; whole fixed-source equivalence remains separate"}));
        return count;
    }
    sealed class SnapshotFactory:ILoopbackFactory
    {
        Analysis current;public Analysis Current{get=>Volatile.Read(ref current);set=>Volatile.Write(ref current,value);}
        public SnapshotFactory()
        {
            var events=Array.AsReadOnly(new[]{new AttackEventV1(1,0,10,20,"wide-attack",.5,100*1000.0/48000)});
            current=new Analysis(0,0,0,0,0,new double[64],new AttackSnapshotV1(1,48000,100,0,1,1,0,0,events,Stopwatch.GetTimestamp()),"available",0);
        }
        public DeviceInfo Probe()=>new("snapshot-fake","Synthetic","system-mix",48000,2);
        public ILoopback Start()=>new Loop(this);
        sealed class Loop(SnapshotFactory f):ILoopback
        {public DeviceInfo Device=>f.Probe();public bool IsDefaultDevice()=>true;public Analysis? Poll()=>f.Current;public void Dispose(){} }
    }
}