using System.Text.Json;
using MusicWorld;

static class RhythmSuppressionChecks
{
    public static async Task Run()
    {
        int checks=0;
        void Check(bool ok,string name){if(!ok)throw new Exception("FAIL suppression "+name);checks++;Console.WriteLine("PASS suppression "+name);}
        async Task Until(Func<bool> f){long end=Environment.TickCount64+3000;while(!f()){if(Environment.TickCount64>end)throw new TimeoutException("suppression fake worker");await Task.Delay(1);}}
        var clock=new Clock();var worker=new Worker(clock);
        using(var runtime=new ZeroRhythmRuntime(()=>worker,clock))
        {
            runtime.BeginSession(7);using var tap=runtime.CreateSourceTap(48000,1);runtime.SetSourceSignal("sound");
            await Until(()=>runtime.View("sound",true).Model.State==RhythmModelState.Ready);
            async Task Feed(int n=1){for(int i=0;i<n;i++){long before=runtime.View("sound",true).Model.RuntimeTiming!.CompletedServiceAttempts;clock.Advance(10);tap.Add(new float[480],clock.Now);await Until(()=>runtime.View("sound",true).Model.RuntimeTiming!.CompletedServiceAttempts>before);}}
            await Feed(12);var first=runtime.View("sound",true).Snapshot!;
            Check(first.Events.Count>0&&first.SuppressionV1 is {Version:1,Generation:7,Capacity:16,Entries.Count:0},"unchanged normal events with empty exact map");
            long epoch=first.AnalysisEpoch;
            worker.Emit=false;await Feed();var agedId=first.LastIssuedId;clock.Advance(201);
            var aged=runtime.View("sound",true).Snapshot!;
            Check(aged.Events.Count==0&&aged.SuppressionV1!.Entries.Any(x=>x.Id==agedId&&x.Reason=="snapshot-age"),"actual View age exclusion retains exact raw ID");
            Check(aged.LastIssuedId==first.LastIssuedId&&aged.ExpiredCount==first.ExpiredCount,"View attribution does not change frontier or expiry");
            // Resume a fresh source observation without any new event; do not manufacture an event or drain twice.
            await Feed(55);var expired=runtime.View("sound",true).Snapshot!;
            Check(expired.ExpiredCount>0&&expired.Events.Count==0&&expired.SuppressionV1!.Entries.Count==0,"expired published events remain unexplained, never suppression");
            worker.Emit=true;worker.Mode="cancelled";await Feed();var cancelled=runtime.View("sound",true).Snapshot!;
            Check(cancelled.SuppressionV1!.Entries.Any(x=>x.Id==cancelled.LastIssuedId&&x.Reason=="source-cancelled"),"actual source cancellation exact ID and reason");
            worker.Mode="future";await Feed();var future=runtime.View("sound",true).Snapshot!;
            Check(future.SuppressionV1!.Entries.Any(x=>x.Id==future.LastIssuedId&&x.Reason=="source-future"),"actual future rejection exact ID");
            worker.Mode="stale";await Feed();var stale=runtime.View("sound",true).Snapshot!;
            Check(stale.SuppressionV1!.Entries.Any(x=>x.Id==stale.LastIssuedId&&x.Reason=="source-stale"),"actual stale rejection exact ID");
            worker.Mode="normal";await Feed();long revisionId=runtime.View("sound",true).Snapshot!.LastIssuedId;
            runtime.SetSourceSignal("silence");await Feed();Check(runtime.View("silence",true).Snapshot is null,"unavailable silence never replays suppression or cue snapshot");
            runtime.SetSourceSignal("sound");await Feed();var rearm=runtime.View("sound",true).Snapshot!;
            Check(rearm.SuppressionV1!.Entries.Any(x=>x.Id==revisionId&&x.Reason=="publication-revision"),"revision clear accounts originating epoch event");
            Check(rearm.SuppressionV1.Entries.Any(x=>x.Reason=="source-silence")&&rearm.AnalysisEpoch==epoch,"silence raw suppression survives same-epoch rearm");
            Check(rearm.SuppressionV1.Entries.All(x=>rearm.Events.All(e=>e.Id!=x.Id)),"published IDs cannot also be explained as suppressed");
            worker.Mode="cancelled";await Feed(20);var capped=runtime.View("sound",true).Snapshot!;
            Check(capped.SuppressionV1!.Entries.Count==16&&capped.SuppressionV1.Entries.First().Id==capped.LastIssuedId-15,"fixed16 newest exact IDs, older missing stays uncovered");
            Check(capped.SuppressionV1.Entries.Select(x=>x.Id).Distinct().Count()==16&&capped.SuppressionV1.Entries.Zip(capped.SuppressionV1.Entries.Skip(1)).All(x=>x.First.Id<x.Second.Id),"unique sorted bounded wire entries");
            var wire=JsonSerializer.Serialize(capped,new JsonSerializerOptions(JsonSerializerDefaults.Web));using var doc=JsonDocument.Parse(wire);var map=doc.RootElement.GetProperty("suppressionV1");
            Check(map.GetProperty("generation").GetInt64()==7&&map.GetProperty("analysisEpoch").GetInt64()==epoch&&map.GetProperty("throughId").GetInt64()==capped.LastIssuedId&&map.GetProperty("entries").GetArrayLength()==16,"actual serializer binds generation epoch frontier and fixed cap");
            Check(wire.Length<12000&&map.GetProperty("entries")[0].GetProperty("reason").GetString()=="source-cancelled","bounded serializer exact reason no aggregate inference");
            worker.Emit=false;tap.Discontinuity();await Feed(12);var next=runtime.View("sound",true).Snapshot!;
            Check(next.AnalysisEpoch>epoch&&next.LastIssuedId==0&&next.SuppressionV1!.Entries.Count==0&&next.SuppressionV1.AnalysisEpoch==next.AnalysisEpoch,"new epoch drops old attribution without ID reuse ambiguity");
            worker.Emit=true;worker.Burst=16;worker.Mode="normal";await Feed(3);var overflow=runtime.View("sound",true).Snapshot!;
            Check(overflow.OverflowCount>0&&overflow.SuppressionV1!.Entries.Count==0,"history overflow never called intentional suppression");
            runtime.Stop();Check(runtime.View("sound",false).Snapshot is null,"Stop has no cue or mapping replay");
            runtime.BeginSession(8);using var tap2=runtime.CreateSourceTap(48000,1);runtime.SetSourceSignal("sound");worker.Emit=false;
            for(int i=0;i<12;i++){long before=runtime.View("sound",true).Model.RuntimeTiming!.CompletedServiceAttempts;clock.Advance(10);tap2.Add(new float[480],clock.Now);await Until(()=>runtime.View("sound",true).Model.RuntimeTiming!.CompletedServiceAttempts>before);}
            var restarted=runtime.View("sound",true).Snapshot!;
            Check(restarted.SuppressionV1 is {Generation:8,ThroughId:0,Entries.Count:0}&&restarted.AnalysisEpoch>next.AnalysisEpoch,"accepted generation restart cannot inherit old map");
        }
        // Projection uses explicit IDs only, never numeric-gap enumeration or expiry/overflow counters.
        var entries=new List<RhythmSuppressionV1>();ZeroRhythmRuntime.RecordSuppression(entries,1,"source-cancelled");ZeroRhythmRuntime.RecordSuppression(entries,1,"source-cancelled");
        var projected=ZeroRhythmRuntime.SuppressionSnapshot(3,9,3,entries,Array.Empty<RhythmEventV1>());
        Check(projected.Entries.Count==1&&projected.Entries[0].Id==1&&!projected.Entries.Any(x=>x.Id==2),"intentional ID1 cannot explain independently dropped ID2");
        Check(projected.Generation==3&&projected.AnalysisEpoch==9&&projected.ThroughId==3,"replay domains explicit for strict consumer rejection");
        var published=new RhythmEventV1(1,"beat",0,0,0,0,0,0,0,"1","1","1","1");
        Check(ZeroRhythmRuntime.SuppressionSnapshot(3,9,3,entries,new[]{published}).Entries.Count==0,"projection refuses published and suppressed overlap");
        Check(ZeroRhythmRuntime.SuppressionSnapshot(3,9,0,entries,Array.Empty<RhythmEventV1>()).Entries.Count==0,"projection cannot explain beyond current frontier");
        Console.WriteLine($"COMPLETE {checks} suppression checks; fake worker only, no Python/model/WASAPI");
    }
    sealed class Clock:IRhythmClock
    {
        long now=10000000;public long Frequency=>10000000;public long Now=>Interlocked.Read(ref now);public bool Compatible=>true;
        public long Advance(double ms)=>Interlocked.Add(ref now,(long)(ms*Frequency/1000));
    }
    sealed class Worker(Clock clock):IRhythmWorker
    {
        long epoch,id;public bool Emit=true;public string Mode="normal";public int Burst=1;
        public void Initialize(){}public void Reset(long value,int rate){epoch=value;id=0;}public void Idle(){id=0;}
        public WorkerRhythmReply Push(MonoRhythmBlock b)
        {
            long send=clock.Now,input=clock.Advance(.01),decision=clock.Advance(.01),emit=clock.Advance(.01),receipt=clock.Advance(.01);
            int frames=Math.Max(0,(int)(b.End*50/b.Rate)-2);var events=new List<WorkerRhythmEvent>();
            if(Emit&&frames>=3)for(int n=0;n<Burst;n++)events.Add(new(++id,"beat",Mode=="future"?b.End+b.Rate:Mode=="stale"?b.End-b.Rate/4:b.End-240,Mode=="cancelled"?0:b.End,input,decision,emit));
            return new(epoch,b.End,frames,frames>=3?"available":"priming",id,clock.Frequency,input,emit,send,receipt,events);
        }
        public void Dispose(){}
    }
}
