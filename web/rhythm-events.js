// Learned rhythm history consumer only. No classifier, scheduler, PCM or cross-clock arithmetic.
const safe=(n,min=0)=>Number.isSafeInteger(n)&&n>=min;
const age=n=>Number.isFinite(n)&&n>=0;
const states=new Set(['unconfigured','unloaded','preparing','ready','error']);
const modelErrorCodes=new Set(['worker-initialization','worker-reset','worker-input-lag','worker-protocol']);
const statuses=new Set(['inactive','preparing','priming','available','silence','stale','overload','unsupported','error','limit']);
const counters=['rawEventsObserved','silenceRejected','staleRejected','cancelledRejected','futureRejected','sourceResets','queueOverflows'];
const qpc=value=>typeof value==='string'&&value.length>0&&value.length<=32&&/^\d+$/.test(value);
const requireValue=(ok,reason)=>{if(!ok)throw Error(reason);};
const projectFixed=(value,keys,validate,reason)=>{
 if(value===undefined)return undefined;if(value===null)return null;
 requireValue(value&&typeof value==='object'&&!Array.isArray(value)&&Object.keys(value).length===keys.length&&keys.every(k=>Object.hasOwn(value,k)&&safe(value[k]))&&validate(value),reason);
 return Object.fromEntries(keys.map(k=>[k,value[k]]));
};
function workerView(model){
 const workerMemory=projectFixed(model.workerMemory,['jobCommitLimitBytes','jobPeakCommitBytes','processPeakWorkingSetBytes'],v=>v.jobCommitLimitBytes===2147483648,'model-worker-memory');
 const workerState=projectFixed(model.workerState,['frames','convCaches','temporalCaches','stateBytes','stateCapBytes','minTemporalKeys','maxTemporalKeys','featureSamples','featureRanges','decoderBeatValues','decoderDownbeatValues'],v=>v.frames<=1440000&&v.convCaches<=4&&v.temporalCaches<=9&&v.stateCapBytes===16777216&&v.stateBytes<=v.stateCapBytes&&v.minTemporalKeys<=v.maxTemporalKeys&&v.maxTemporalKeys<=257&&v.featureSamples<=8192&&v.featureRanges<=64&&v.decoderBeatValues<=3&&v.decoderDownbeatValues<=3,'model-worker-state');
 return {...(workerMemory===undefined?{}:{workerMemory}),...(workerState===undefined?{}:{workerState})};
}
// Optional evidence only: malformed timing must not change cue admission or error/Stop behavior.
// Copy only the fixed server DTO. No requests, collection, clock subtraction, or free-form strings.
function runtimeTimingView(value,generation){
 const unavailable=reason=>Object.freeze({status:'unavailable',reason});
 if(value===undefined||value===null)return unavailable('missing');
 const shape=(v,keys)=>v&&typeof v==='object'&&!Array.isArray(v)&&Object.keys(v).length===keys.length&&keys.every(k=>Object.hasOwn(v,k));
 const counterKeys=['generation','submittedBlocks','dequeuedBlocks','completedServiceAttempts','serviceRowsOmitted','maxReservedQueueDepth','serviceMemorySamples','invalidTimingIntervals','serviceCpuSamples','cpuQueryFailures'];
 const msKeys=['maxObservedToTapEntryMs','maxTapEntryToEnqueueAttemptMs','maxEnqueueAttemptToDequeueMs','maxCompletedServiceMs','maxWorkerInputToEmitMs','maxEmitToReceiptMs','maxReceiptToPushReturnMs','maxServiceMemorySampleMs','maxCpuQueryMs'];
 const sourceKeys=['epoch','start','end','observedQpc','tapEntryQpc','enqueueAttemptQpc','dequeueQpc'];
 const faultNumbers=['branch','epoch','start','end','sourceEpoch','sourceEnd','reservedAfterDequeue'];
 const faultClocks=['sourceObservedQpc','observedQpc','tapEntryQpc','enqueueAttemptQpc','dequeueQpc','futureGuardNowQpc','ageGuardNowQpc'];
 const serviceClocks=['dequeueQpc','prePushQpc','parentSendQpc','workerInputQpc','workerEmitQpc','parentReceiptQpc','pushReturnQpc','serviceFinallyQpc','memorySampleStartQpc','memorySampleEndQpc','observedQpc','enqueueAttemptQpc'];
 const serviceFlags=['resetAttempted','pushReturned','replyValidated'];
 const clock=v=>v===null||typeof v==='string'&&/^[1-9][0-9]{0,18}$/.test(v)&&(v.length<19||v<='9223372036854775807');
 const cpuTicks=v=>typeof v==='string'&&/^(0|[1-9][0-9]{0,18})$/.test(v)&&(v.length<19||v<='9223372036854775807');
 const pick=(v,keys)=>Object.fromEntries(keys.map(k=>[k,v[k]]));
 try{
  const keys=[...counterKeys,...msKeys,'counterSaturated','fault','firstSource','qpcFrequency'];
  if(!shape(value,keys)||!counterKeys.every(k=>safe(value[k]))||!msKeys.every(k=>age(value[k]))||typeof value.counterSaturated!=='boolean'||!safe(value.qpcFrequency,1)||value.generation!==generation||value.maxReservedQueueDepth>32||value.cpuQueryFailures>value.serviceCpuSamples)return unavailable('invalid');
  let firstSource=null,fault=null;
  if(value.firstSource!==null){
   const v=value.firstSource;
   if(!shape(v,sourceKeys)||!['epoch','start','end'].every(k=>safe(v[k]))||v.end<v.start||!sourceKeys.slice(3).every(k=>clock(v[k])))return unavailable('invalid');
   firstSource=Object.freeze(pick(v,sourceKeys));
  }
  if(value.fault!==null){
   const v=value.fault;
   if(!shape(v,[...faultNumbers,...faultClocks,'previousServices','coverage','cpuAvailability','cpuStatus','cpuTicksPerSecond','cpuSamples'])||!faultNumbers.every(k=>safe(v[k]))||![1,2].includes(v.branch)||v.end<v.start||v.reservedAfterDequeue>33||!faultClocks.every(k=>clock(v[k]))||!Array.isArray(v.previousServices)||v.previousServices.length>64)return unavailable('invalid');
   if(v.observedQpc===null||v.futureGuardNowQpc===null||(v.branch===1?v.ageGuardNowQpc!==null:v.ageGuardNowQpc===null))return unavailable('invalid');
   const previousServices=[];
   for(const row of v.previousServices){
    const rowKeys=['epoch','start','end',...serviceClocks,...serviceFlags,'framesBefore','framesAfter'];
    if(!(shape(row,rowKeys)||shape(row,[...rowKeys,'adapterTiming']))||!['epoch','start','end'].every(k=>safe(row[k]))||row.end<row.start||!serviceClocks.every(k=>clock(row[k]))||!serviceFlags.every(k=>typeof row[k]==='boolean')||
      !['framesBefore','framesAfter'].every(k=>row[k]===null||safe(row[k]))||(row.pushReturned&&(row.framesBefore===null||row.framesAfter===null||row.framesAfter<row.framesBefore||row.framesAfter-row.framesBefore>1)))return unavailable('invalid');
    const absent=code=>Object.freeze({status:'unavailable',code,startQpc:null,endQpc:null,preMs:null,adapterMs:null,postMs:null});
    let adapterTiming=absent(0);const a=row.adapterTiming;
    if(a!==undefined&&a!==null){
     adapterTiming=absent(4);
     if(shape(a,['status','code','startQpc','endQpc'])&&safe(a.code)&&a.code<=6){
      if(a.status==='unavailable'&&[0,3,4,5,6].includes(a.code)&&a.startQpc===null&&a.endQpc===null)adapterTiming=absent(a.code);
      else if(a.status==='not-feature'&&a.code===2&&a.startQpc===null&&a.endQpc===null&&safe(row.framesBefore)&&row.framesAfter===row.framesBefore&&row.pushReturned&&row.replyValidated)adapterTiming=Object.freeze({...absent(2),status:'not-feature'});
      else if(a.status==='available'&&a.code===1&&a.startQpc!==null&&a.endQpc!==null&&clock(a.startQpc)&&clock(a.endQpc)&&row.pushReturned&&row.replyValidated&&row.framesAfter-row.framesBefore===1&&row.workerInputQpc!==null&&row.workerEmitQpc!==null){
       const x=[row.workerInputQpc,a.startQpc,a.endQpc,row.workerEmitQpc].map(BigInt),d=x.slice(1).map((v,i)=>v-x[i]);
       adapterTiming=d.every(v=>v>=0n&&v<=BigInt(Number.MAX_SAFE_INTEGER))?Object.freeze({status:'available',code:1,startQpc:a.startQpc,endQpc:a.endQpc,preMs:Number(d[0])*1000/value.qpcFrequency,adapterMs:Number(d[1])*1000/value.qpcFrequency,postMs:Number(d[2])*1000/value.qpcFrequency}):absent(5);
      }
     }
    }
    previousServices.push(Object.freeze({...pick(row,rowKeys),adapterTiming}));
   }
   const c=v.coverage,coverageKeys=['status','contiguous','coversFailedObservation','retainedRows','oldestDequeueQpc'];
   if(!shape(c,coverageKeys)||!['COVERED','LEFT_CLIPPED','UNKNOWN'].includes(c.status)||typeof c.contiguous!=='boolean'||typeof c.coversFailedObservation!=='boolean'||c.retainedRows!==previousServices.length||!clock(c.oldestDequeueQpc))return unavailable('invalid');
   const oldest=previousServices[0]?.dequeueQpc??null;
   const ordered=values=>values.every(x=>x!==null)&&values.every((x,i)=>i===0||BigInt(x)>=BigInt(values[i-1]));
   let contiguous=previousServices.length>0&&previousServices.every(r=>r.epoch===v.epoch&&r.pushReturned&&r.replyValidated&&r.end>r.start&&r.framesBefore!==null&&r.framesAfter!==null&&
     ordered([r.observedQpc,r.enqueueAttemptQpc,r.dequeueQpc,r.prePushQpc,r.parentSendQpc,r.workerInputQpc,r.workerEmitQpc,r.parentReceiptQpc,r.pushReturnQpc,r.serviceFinallyQpc]));
   for(let i=1;i<previousServices.length;i++)contiguous&&=previousServices[i-1].end===previousServices[i].start&&previousServices[i-1].framesAfter===previousServices[i].framesBefore&&ordered([previousServices[i-1].serviceFinallyQpc,previousServices[i].dequeueQpc]);
   if(previousServices.length)contiguous&&=previousServices.at(-1).end===v.start&&ordered([previousServices.at(-1).serviceFinallyQpc,v.dequeueQpc]);
   const known=oldest!==null&&ordered([v.observedQpc,v.dequeueQpc,v.futureGuardNowQpc,v.ageGuardNowQpc]),covers=contiguous&&known&&BigInt(oldest)<=BigInt(v.observedQpc);
   const expected=!contiguous||!known?'UNKNOWN':covers?'COVERED':'LEFT_CLIPPED';
   if(c.oldestDequeueQpc!==oldest||c.contiguous!==contiguous||c.coversFailedObservation!==covers||c.status!==expected)return unavailable('invalid');
   if(!['available','unavailable'].includes(v.cpuAvailability)||!safe(v.cpuStatus)||v.cpuStatus>4||v.cpuTicksPerSecond!==10000000||!Array.isArray(v.cpuSamples)||v.cpuSamples.length>4||
     (v.cpuAvailability==='available')!==(v.cpuStatus===1)||v.cpuStatus===1&&v.cpuSamples.length===0)return unavailable('invalid');
   const cpuSamples=[],cpuKeys=['epoch','sourceEnd','frames','sampleStartQpc','sampleEndQpc','totalProcessorTicks'];
   for(const row of v.cpuSamples){
    if(!shape(row,cpuKeys)||!['epoch','sourceEnd','frames'].every(k=>safe(row[k]))||!['sampleStartQpc','sampleEndQpc'].every(k=>clock(row[k])&&row[k]!==null)||!cpuTicks(row.totalProcessorTicks)||BigInt(row.sampleEndQpc)<BigInt(row.sampleStartQpc))return unavailable('invalid');
    const before=cpuSamples.at(-1);
    if(before&&(BigInt(row.sampleStartQpc)<BigInt(before.sampleEndQpc)||BigInt(row.totalProcessorTicks)<BigInt(before.totalProcessorTicks)))return unavailable('invalid');
    cpuSamples.push(Object.freeze(pick(row,cpuKeys)));
   }
   // Counters are cumulative across ALL owned-process threads. These samples are not
   // per-service CPU durations, fixed-cadence guarantees, or wall-minus-CPU estimates.
   fault=Object.freeze({...pick(v,[...faultNumbers,...faultClocks,'cpuAvailability','cpuStatus','cpuTicksPerSecond']),previousServices:Object.freeze(previousServices),coverage:Object.freeze(pick(c,coverageKeys)),cpuSamples:Object.freeze(cpuSamples)});
  }
  return Object.freeze({status:'available',...pick(value,[...counterKeys,...msKeys,'counterSaturated','qpcFrequency']),firstSource,fault});
 }catch{return unavailable('invalid');}
}

// Optional recovery disclosure only; malformed metadata cannot admit or resurrect a cue.
function deadlineRecoveryView(value,generation){
 const unavailable=reason=>Object.freeze({availability:'unavailable',reason});
 if(value===null||value===undefined)return unavailable('missing');
 const keys=['status','attempts','generation','fromEpoch','toEpoch','requestedQpc','primingQpc','resumedQpc','endedQpc','reason','policyDeadlineMs'];
 const statuses=['none','requested','priming','resumed','failed','cancelled'],reasons=[null,'input-age','clock','source-changed','deadline','source-boundary','hard-error','stop'];
 const clock=v=>v===null||typeof v==='string'&&/^[1-9][0-9]{0,18}$/.test(v)&&(v.length<19||v<='9223372036854775807');
 try{
  if(!value||typeof value!=='object'||Array.isArray(value)||Object.keys(value).length!==keys.length||!keys.every(k=>Object.hasOwn(value,k))||!statuses.includes(value.status)||!safe(value.attempts)||value.attempts>1||value.generation!==generation||value.policyDeadlineMs!==250||!reasons.includes(value.reason)||!['fromEpoch','toEpoch'].every(k=>value[k]===null||safe(value[k],1))||!['requestedQpc','primingQpc','resumedQpc','endedQpc'].every(k=>clock(value[k])))return unavailable('invalid');
  if(value.attempts===0){if(value.status!=='none'||value.reason!==null||['fromEpoch','toEpoch','requestedQpc','primingQpc','resumedQpc','endedQpc'].some(k=>value[k]!==null))return unavailable('invalid');}
  else{
   if(value.status==='none'||value.fromEpoch===null||value.requestedQpc===null)return unavailable('invalid');
   if((value.toEpoch===null)!==(value.primingQpc===null)||value.toEpoch!==null&&value.toEpoch<=value.fromEpoch)return unavailable('invalid');
   const times=['requestedQpc','primingQpc','resumedQpc','endedQpc'].map(k=>value[k]).filter(v=>v!==null);
   if(times.some((v,i)=>i>0&&BigInt(v)<BigInt(times[i-1])))return unavailable('invalid');
   if(value.status==='requested'&&(value.toEpoch!==null||value.resumedQpc!==null||value.endedQpc!==null||value.reason!=='input-age'))return unavailable('invalid');
   if(value.status==='priming'&&(value.toEpoch===null||value.resumedQpc!==null||value.endedQpc!==null||value.reason!=='input-age'))return unavailable('invalid');
   if(value.status==='resumed'&&(value.toEpoch===null||value.resumedQpc===null||value.endedQpc!==value.resumedQpc||value.reason!=='input-age'))return unavailable('invalid');
   if(['failed','cancelled'].includes(value.status)&&(value.endedQpc===null||value.reason===null))return unavailable('invalid');
   if(value.status==='cancelled'&&(value.resumedQpc!==null||value.reason!=='stop'))return unavailable('invalid');
  }
  return Object.freeze({availability:'available',...Object.fromEntries(keys.map(k=>[k,value[k]]))});
 }catch{return unavailable('invalid');}
}
function modelView(model,generation){
 requireValue(model&&states.has(model.state)&&typeof model.provider==='string'&&model.provider.length<=128,'model');
 requireValue(model.protocolVersion===2&&model.analysisMode==='continuous'&&model.maxAnalysisFrames===null&&model.maxFeatureIndex===1439999,'model-capability');
 requireValue((model.warmupMs===null||age(model.warmupMs))&&(model.error===null||typeof model.error==='string'),'model-bounds');
 for(const key of counters)requireValue(safe(model[key]),'model-counter');
 // Retain only a fixed error code; omit provider and all free-form error strings.
 return {errorCode:model.error===null?null:modelErrorCodes.has(model.error)?model.error:'unknown',...Object.fromEntries(['state','warmupMs','protocolVersion','analysisMode','maxAnalysisFrames','maxFeatureIndex',...counters].map(key=>[key,model[key]])),...workerView(model),runtimeTiming:runtimeTimingView(model.runtimeTiming,generation),deadlineRecovery:deadlineRecoveryView(model.deadlineRecovery,generation)};
}
const suppressionReasons=new Set(['source-silence','source-cancelled','source-future','source-stale','publication-revision','snapshot-age','snapshot-cancelled','snapshot-future']);
// Independent audit only: never changes cue eligibility or substitutes aggregate rejection counts.
function auditSuppression(frame,s,watermark,missing){
 const base={version:1,generation:frame.generation,analysisEpoch:s.analysisEpoch,priorWatermark:watermark,throughId:s.lastIssuedId,rawMissingIds:missing,confirmedSuppressedIds:0,unexplainedMissingIds:missing,status:missing?'unknown':'not-required',invalidReason:null,covered:[]};
 const finish=value=>Object.freeze({...value,covered:Object.freeze(value.covered.map(e=>Object.freeze({...e})))}),invalid=reason=>finish({...base,status:'invalid',invalidReason:reason});
 try{
  const map=s.suppressionV1;if(map===undefined||map===null)return finish(base);
  const keys=['version','generation','analysisEpoch','throughId','capacity','entries'];
  if(!map||typeof map!=='object'||Array.isArray(map)||Object.keys(map).length!==keys.length||!keys.every(k=>Object.hasOwn(map,k)))return invalid('shape');
  if(map.version!==1||map.generation!==frame.generation||map.analysisEpoch!==s.analysisEpoch||map.throughId!==s.lastIssuedId||map.capacity!==16||!Array.isArray(map.entries)||map.entries.length>16)return invalid('domain-or-cap');
  let prior=0;const covered=[];
  for(const entry of map.entries){
   if(!entry||typeof entry!=='object'||Array.isArray(entry)||Object.keys(entry).length!==2||!Object.hasOwn(entry,'id')||!Object.hasOwn(entry,'reason')||!safe(entry.id,1)||entry.id<=prior||entry.id>map.throughId||!suppressionReasons.has(entry.reason)||s.events.some(e=>e.id===entry.id))return invalid('entry');
   prior=entry.id;if(entry.id>watermark)covered.push({id:entry.id,reason:entry.reason});
  }
  if(covered.length>missing)return invalid('coverage');
  return finish({...base,status:'verified',confirmedSuppressedIds:covered.length,unexplainedMissingIds:missing-covered.length,covered});
 }catch{return invalid('unreadable');}
}
export class RhythmEventConsumer {
 constructor(){this.model=null;this.reset('initial');}
 reset(reason='stop'){
  if(['initial','start','stop','handshake'].includes(reason)){
   this.session=null;this.generation=null;this.epoch=null;this.end=null;this.workerEnd=null;this.rate=null;this.seq=null;
   this.issued=0;this.expired=0;this.overflow=0;this.intrinsics=new Map();
   this.totals={accepted:0,coalesced:0,ageRejected:0,missingHistoryIds:0};
  }
  this.clearAvailability(reason);
 }
 clearAvailability(reason){this.lastHistoryAudit=null;this.status='inactive';this.reason=reason;this.lastDelta={accepted:0,coalesced:0,ageRejected:0,missingHistoryIds:0};}
 diagnostics(){return {historyAudit:this.lastHistoryAudit?{...this.lastHistoryAudit,covered:this.lastHistoryAudit.covered.map(e=>({...e}))}:null,producer:'learned-rhythm',status:this.status,reason:this.reason,analysisEpoch:this.epoch,lastIssuedId:this.issued,sourceExpiredCount:this.expired,sourceOverflowCount:this.overflow,model:this.model?{...this.model,...workerView(this.model)}:null,lastDelta:{...this.lastDelta},consumerTotals:{...this.totals},acceptanceAgeCapMs:200,cueScaleMode:'fixed-cue-scale',scope:'Beat/downbeat are model labels, not instruments. Target/source age are estimates, not annotation truth or acoustic latency. Missing history IDs include raw rejected-ID holes, not missed musical beats. Model counters include rejected raw predictions; QPC values stay opaque.'};}
 consume(frame,metadata,now){
  try{
   requireValue(frame&&typeof frame.sessionId==='string'&&frame.sessionId.length>0&&safe(frame.generation)&&safe(frame.seq),'identity');
   // A new page session is authorized only by an explicit handshake reset. Never follow an old response back.
   if(this.session!==null&&frame.sessionId!==this.session)return {event:null,ignored:'other-session'};
   if(this.generation!==null&&frame.generation<this.generation)return {event:null,ignored:'old-generation'};
   const sameRun=frame.sessionId===this.session&&frame.generation===this.generation,s=frame.rhythmV1;
   if(sameRun&&safe(s?.analysisEpoch,1)&&this.epoch!==null&&s.analysisEpoch<this.epoch)return {event:null,ignored:'old-epoch'};
   if(sameRun&&this.seq!==null&&frame.seq<this.seq)return {event:null,ignored:'out-of-order-frame'};
   requireValue(statuses.has(frame.rhythmStatus),'rhythm-status');
   const model=modelView(frame.rhythmModel,frame.generation);
   requireValue(metadata&&age(metadata.requestElapsedMs)&&age(metadata.receivedAtPerformanceMs)&&age(now)&&now>=metadata.receivedAtPerformanceMs,'browser-age');
   if(frame.rhythmStatus!=='available'){
    requireValue(s===null,'unavailable-with-history');
    if(!sameRun){this.session=frame.sessionId;this.generation=frame.generation;this.epoch=null;this.end=null;this.workerEnd=null;this.rate=null;this.issued=0;this.expired=0;this.overflow=0;this.intrinsics=new Map();}this.seq=frame.seq;this.model=model;this.clearAvailability(frame.rhythmStatus);this.status=frame.rhythmStatus;
    return {event:null,resetReason:frame.rhythmStatus};
   }
   requireValue(model.state==='ready'&&frame.state==='capturing'&&frame.signal==='sound','source-unavailable');
   requireValue(s&&safe(s.analysisEpoch,1)&&safe(s.sampleRate,8000)&&s.sampleRate<=192000,'snapshot-header');
   for(const key of ['endSampleIndex','workerInputEndSampleIndex','lastIssuedId','expiredCount','overflowCount'])requireValue(safe(s[key]),'snapshot-indices');
   requireValue(s.workerInputEndSampleIndex<=s.endSampleIndex&&age(s.sourceObservationAgeMs)&&age(s.snapshotAgeMs),'snapshot-order-age');
   requireValue(Array.isArray(s.events)&&s.events.length<=16,'history-cap');
   requireValue(s.firstRetainedId===(s.events[0]?.id??null),'first-retained-id');
   requireValue(s.events.length<=s.lastIssuedId,'history-accounting');
   requireValue(s.clock&&s.clock.kind==='windows-qpc'&&safe(s.clock.frequency,1)&&['parentSnapshotQpc','sourceObservedQpc','parentReceiptQpc'].every(k=>qpc(s.clock[k])),'source-clock');
   const same=sameRun&&s.analysisEpoch===this.epoch;
   if(same&&(s.endSampleIndex<this.end||s.workerInputEndSampleIndex<this.workerEnd))return {event:null,ignored:'out-of-order-snapshot'};
   if(same)requireValue(s.sampleRate===this.rate,'sample-rate-change-within-epoch');
   if(same)requireValue(s.lastIssuedId>=this.issued&&s.expiredCount>=this.expired&&s.overflowCount>=this.overflow,'counter-regression');
   let priorId=0;
   const intrinsicKeys=['kind','targetSampleIndex','decisionInputEndSampleIndex','sourceIngestToWorkerInputMs','workerInputToDecisionMs','workerDecisionToEmitMs','workerEmitToParentReceiptMs','workerInputQpc','workerDecisionQpc','workerEmittedQpc','parentReceiptQpc'];
   const history=new Map();
   for(const e of s.events){
    requireValue(safe(e.id,1)&&e.id>priorId&&e.id<=s.lastIssuedId&&['beat','downbeat'].includes(e.kind),'event-order-kind');
    requireValue(safe(e.targetSampleIndex)&&safe(e.decisionInputEndSampleIndex)&&e.targetSampleIndex<=s.endSampleIndex&&e.decisionInputEndSampleIndex<=s.workerInputEndSampleIndex,'event-source-order');
    requireValue(age(e.ageAtSnapshotMs)&&e.ageAtSnapshotMs<=200&&['sourceIngestToWorkerInputMs','workerInputToDecisionMs','workerDecisionToEmitMs','workerEmitToParentReceiptMs'].every(k=>age(e[k])),'event-age-timings');
    requireValue(['workerInputQpc','workerDecisionQpc','workerEmittedQpc','parentReceiptQpc'].every(k=>qpc(e[k])),'event-clock');
    requireValue(e.ageAtSnapshotMs+1e-6>=(s.endSampleIndex-e.targetSampleIndex)*1000/s.sampleRate,'event-age-below-source');
    const intrinsic=JSON.stringify(intrinsicKeys.map(k=>e[k]));
    if(same&&this.intrinsics.has(e.id))requireValue(this.intrinsics.get(e.id)===intrinsic,'event-mutated');
    history.set(e.id,intrinsic);priorId=e.id;
   }
   const watermark=same?this.issued:0,unseen=s.events.filter(e=>e.id>watermark),eligible=[];
   let rejected=0;
   for(const e of unseen){
    // ageAtSnapshot already includes source-observation age. Do NOT add either snapshot age again.
    const totalAge=e.ageAtSnapshotMs+metadata.requestElapsedMs+(now-metadata.receivedAtPerformanceMs);
    requireValue(age(totalAge),'total-age');
    if(totalAge<=200)eligible.push({source:e,age:totalAge});else rejected++;
   }
   const missing=s.lastIssuedId-watermark-unseen.length;requireValue(safe(missing),'unseen-accounting');
   const historyAudit=auditSuppression(frame,s,watermark,missing);
   const delta={accepted:eligible.length?1:0,coalesced:Math.max(0,eligible.length-1),ageRejected:rejected,missingHistoryIds:missing};
   const totals={};for(const key of Object.keys(this.totals)){totals[key]=this.totals[key]+delta[key];requireValue(safe(totals[key]),'consumer-counter-overflow');}
   const changed=!same;
   this.session=frame.sessionId;this.generation=frame.generation;this.epoch=s.analysisEpoch;this.seq=frame.seq;
   this.end=s.endSampleIndex;this.workerEnd=s.workerInputEndSampleIndex;this.rate=s.sampleRate;this.issued=s.lastIssuedId;this.expired=s.expiredCount;this.overflow=s.overflowCount;
   this.intrinsics=history;
   this.model=model;this.status='available';this.reason=null;this.lastDelta=delta;this.totals=totals;this.lastHistoryAudit=historyAudit;
   const newest=eligible.at(-1);let event=null;
   if(newest){const e=newest.source;event={...Object.fromEntries(['id','ageAtSnapshotMs',...intrinsicKeys].map(key=>[key,e[key]])),producer:'learned-rhythm',generation:frame.generation,analysisEpoch:s.analysisEpoch,kind:'mixed',rhythmKind:e.kind,strength:1,cueScaleMode:'fixed-cue-scale',sourceEstimatedAgeMs:newest.age,receivedAtPerformanceMs:metadata.receivedAtPerformanceMs,detectedPerformanceMs:now,sourceClock:Object.fromEntries(['kind','frequency','parentSnapshotQpc','sourceObservedQpc','parentReceiptQpc'].map(key=>[key,s.clock[key]])),sourceEndSampleIndex:s.endSampleIndex,workerInputEndSampleIndex:s.workerInputEndSampleIndex,sourceObservationAgeAtSnapshotMs:s.sourceObservationAgeMs,snapshotAgeMs:s.snapshotAgeMs,sourceAgeScope:'server estimate plus full browser request elapsed and time since receipt; QPC opaque'};}
   return {event,resetReason:changed?'identity-change':null,delta:{...delta},historyAudit};
  }catch(error){this.clearAvailability('invalid-metadata');this.status='stale';this.reason=error.message;return {event:null,resetReason:'invalid-metadata',invalidReason:error.message};}
 }
}