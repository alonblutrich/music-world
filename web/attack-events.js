// ATTACK-1 history consumer only. No signal classifier, timer, network or PCM access.
const safe=(n,min=0)=>Number.isSafeInteger(n)&&n>=min;
const finiteAge=n=>Number.isFinite(n)&&n>=0;
const statuses=new Set(['available','priming','overload','inactive','stale']);
const kinds=new Set(['low-attack','wide-attack','mixed']);
function requireValue(ok,label){if(!ok)throw Error(label);}
export class AttackEventConsumer {
 constructor(){this.reset('initial');}
 // Only explicit lifecycle/authoritative identity transitions discard the replay fence.
 reset(reason='stop'){if(['initial','start','stop','handshake','identity-change'].includes(reason)){this.session=null;this.generation=null;this.epoch=null;this.end=null;this.issued=0;this.expired=0;this.overflow=0;this.totals={accepted:0,coalesced:0,ageRejected:0,missingHistoryIds:0};}this.clearAvailability(reason);}
 clearAvailability(reason){this.status=reason==='native-unavailable'?'nativeUnavailable':'inactive';this.reason=reason;this.lastDelta={accepted:0,coalesced:0,ageRejected:0,missingHistoryIds:0};}
 diagnostics(){return {status:this.status,reason:this.reason,analysisEpoch:this.epoch,lastIssuedId:this.issued,sourceExpiredCount:this.expired,sourceOverflowCount:this.overflow,lastDelta:{...this.lastDelta},consumerTotals:{...this.totals},acceptanceAgeCapMs:200,scope:'Native percussive proxies, not instrument identity. Conservative source age, not acoustic latency. Missing IDs are not a count of musical beats.'};}
 consume(frame,metadata,now){
  if(frame?.attackStatus===undefined){this.clearAvailability('native-unavailable');return {event:null,resetReason:'native-unavailable'};}
  try{
   requireValue(typeof frame.sessionId==='string'&&frame.sessionId.length>0&&safe(frame.generation),'identity');
   if(frame.sessionId===this.session&&this.generation!==null&&frame.generation<this.generation)return {event:null,ignored:'old-generation'};
   requireValue(statuses.has(frame.attackStatus),'attack-status');
   if(frame.attackStatus!=='available'){
    requireValue(frame.attackV1===null,'unavailable-with-history');
    requireValue(frame.attackOverloadCount===null||safe(frame.attackOverloadCount),'overload-count');
    if(frame.attackStatus==='inactive'||frame.attackStatus==='stale')requireValue(frame.attackOverloadCount===null,'inactive-count');
    if(frame.attackStatus==='overload')requireValue(safe(frame.attackOverloadCount),'missing-overload-count');
    this.clearAvailability(frame.attackStatus);this.status=frame.attackStatus;return {event:null,resetReason:frame.attackStatus};
   }
   requireValue(frame.state==='capturing'&&['sound','silence'].includes(frame.signal),'source-not-fresh-active');
   requireValue(safe(frame.attackOverloadCount),'missing-overload-count');
   const s=frame.attackV1;
   requireValue(s&&safe(s.analysisEpoch,1)&&Number.isInteger(s.sampleRate)&&s.sampleRate>=8000&&s.sampleRate<=192000,'snapshot-header');
   requireValue(safe(s.endSampleIndex)&&safe(s.lastIssuedId)&&safe(s.expiredCount)&&safe(s.overflowCount)&&finiteAge(s.snapshotAgeMs),'snapshot-indices-or-age');
   requireValue(Array.isArray(s.events)&&s.events.length<=16,'history-cap');
   requireValue(s.firstRetainedId===(s.events[0]?.id??null),'first-retained-id');
   let previousId=0,previousOnset=-1;
   for(const e of s.events){
    requireValue(safe(e.id,1)&&e.id>previousId&&e.id<=s.lastIssuedId&&safe(e.onsetSampleIndex)&&e.onsetSampleIndex>=previousOnset,'event-order');
    requireValue(safe(e.peakWindowEndSampleIndex)&&safe(e.confirmationEndSampleIndex)&&e.onsetSampleIndex<e.peakWindowEndSampleIndex&&e.peakWindowEndSampleIndex<=e.confirmationEndSampleIndex&&e.confirmationEndSampleIndex<=s.endSampleIndex,'event-indices');
    requireValue(kinds.has(e.kind)&&Number.isFinite(e.strength)&&e.strength>=0&&e.strength<=1,'event-kind-strength');
    const expectedAge=(s.endSampleIndex-e.onsetSampleIndex)*1000/s.sampleRate;
    requireValue(finiteAge(e.ageAtSnapshotMs)&&Math.abs(e.ageAtSnapshotMs-expectedAge)<=1e-6,'event-age-inconsistent');
    requireValue(s.endSampleIndex-e.onsetSampleIndex<=Math.ceil(s.sampleRate*.5),'event-outside-retention');
    previousId=e.id;previousOnset=e.onsetSampleIndex;
   }
   requireValue(metadata&&finiteAge(metadata.requestElapsedMs)&&finiteAge(metadata.receivedAtPerformanceMs)&&finiteAge(now)&&now>=metadata.receivedAtPerformanceMs,'browser-age-invalid');
   const sinceReceipt=now-metadata.receivedAtPerformanceMs;
   const sameRun=frame.sessionId===this.session&&frame.generation===this.generation;
   if(frame.sessionId===this.session&&this.generation!==null&&frame.generation<this.generation)return {event:null,ignored:'old-generation'};
   if(sameRun&&this.epoch!==null&&s.analysisEpoch<this.epoch)return {event:null,ignored:'old-epoch'};
   const same=sameRun&&s.analysisEpoch===this.epoch;
   if(same&&s.endSampleIndex<this.end)return {event:null,ignored:'out-of-order-snapshot'};
   if(same)requireValue(s.lastIssuedId>=this.issued&&s.expiredCount>=this.expired&&s.overflowCount>=this.overflow,'counter-regression');
   const changed=!same;
   const watermark=changed?0:this.issued;
   const unseen=s.events.filter(e=>e.id>watermark),eligible=[];
   let rejected=0;
   for(const e of unseen){const age=e.ageAtSnapshotMs+s.snapshotAgeMs+metadata.requestElapsedMs+sinceReceipt;requireValue(finiteAge(age),'total-age-invalid');if(age<=200)eligible.push({source:e,age});else rejected++;}
   const missing=s.lastIssuedId-watermark-unseen.length;requireValue(safe(missing),'history-id-accounting');
   if(changed)this.reset('identity-change');
   this.session=frame.sessionId;this.generation=frame.generation;this.epoch=s.analysisEpoch;this.end=s.endSampleIndex;this.issued=s.lastIssuedId;this.expired=s.expiredCount;this.overflow=s.overflowCount;this.status='available';this.reason=changed?'identity-change':null;
   this.lastDelta={accepted:eligible.length?1:0,coalesced:Math.max(0,eligible.length-1),ageRejected:rejected,missingHistoryIds:missing};
   for(const key of Object.keys(this.totals)){const total=this.totals[key]+this.lastDelta[key];requireValue(safe(total),'consumer-counter-overflow');this.totals[key]=total;}
   const newest=eligible.at(-1);let event=null;
   if(newest){const e=newest.source;event={generation:frame.generation,analysisEpoch:s.analysisEpoch,id:e.id,kind:e.kind,strength:e.strength,onsetSampleIndex:e.onsetSampleIndex,peakWindowEndSampleIndex:e.peakWindowEndSampleIndex,confirmationEndSampleIndex:e.confirmationEndSampleIndex,sourceEstimatedAgeMs:newest.age,receivedAtPerformanceMs:metadata.receivedAtPerformanceMs,detectedPerformanceMs:now};}
   return {event,resetReason:changed?'identity-change':null,delta:{...this.lastDelta}};
  }catch(error){this.clearAvailability('invalid-metadata');this.status='stale';this.reason=error.message;return {event:null,resetReason:'invalid-metadata',invalidReason:error.message};}
 }
}
