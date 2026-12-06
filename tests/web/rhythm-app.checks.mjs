// Actual app module wiring in VM. Stub world/API only; no browser, audio or model.
import {createHash} from 'node:crypto';
import fs from 'node:fs';import vm from 'node:vm';import assert from 'node:assert/strict';
import {RhythmEventConsumer} from '../../web/rhythm-events.js';import {AttackEventConsumer} from '../../web/attack-events.js';import {OnsetPulse} from '../../web/onset.js';import {MusicApi as ActualMusicApi} from '../../web/api.js';
let inputLagFixture=null;const inputLagTerminals=[];
if(process.argv.length>2){
 assert.equal(process.argv.length,6);assert.equal(process.argv[2],'--input-lag-fixture');assert.equal(process.argv[4],'--sha');
 const bytes=fs.readFileSync(process.argv[3]);assert(bytes.length<=65536);assert.equal(createHash('sha256').update(bytes).digest('hex').toUpperCase(),process.argv[5]);
 inputLagFixture=JSON.parse(bytes);assert.equal(inputLagFixture.schema,'synthetic-server-input-lag-v1');
}
let api,world,clock=1000,interval;
const elements=new Map(),handlers=new Map();
const element=id=>{if(!elements.has(id))elements.set(id,{textContent:'',value:'valley',checked:false,disabled:false,addEventListener:(event,fn)=>handlers.set(id+':'+event,fn)});return elements.get(id);};
class World{
 constructor(){world=this;this.pulse=new OnsetPulse();this.rhythm=this.pulse;this.events=[];this.nativeEvents=[];this.nativeEnabled=false;this.nativeActive=null;this.visualEnabled=false;this.roofEnabled=false;this.roofCalls=0;this.presentationReduced=false;this.recoveryEnabled=false;this.recoveryCalls=[];this.submissionWindows=[];this.gl={isContextLost:()=>false};this.active=false;this.starts=0;}
 observeSubmissionWindow(generation,epoch,eligible,reason,at){this.submissionWindows.push({generation,epoch,eligible,reason,at});}
 setVisualProfileEnabled(value){this.visualEnabled=value;}setPresentationReducedMotion(value){this.presentationReduced=value;}visualProfileDiagnostics(){return {enabled:this.visualEnabled,reducedMotion:this.presentationReduced};}
 setFrameRecoveryEnabled(enabled){this.recoveryEnabled=enabled;}recoverFromPacket(at){this.recoveryCalls.push(at);return true;}frameRecoveryDiagnostics(){return {enabled:this.recoveryEnabled,count:this.recoveryCalls.length};}
 setNativeRoofEnabled(enabled){this.roofEnabled=enabled===true;this.roofCalls++;}setNativeMaterialEnabled(enabled){this.nativeEnabled=enabled;}cancelNativeMaterialAccent(reason){this.nativeActive=null;this.nativeCancelReason=reason;}triggerNativeMaterialAccent(e){this.nativeEvents.push(e);this.nativeActive=e;}nativeMaterialDiagnostics(){return {enabled:this.nativeEnabled,last:this.nativeActive};}setResponseMode(mode){this.responseMode=mode;this.pulse.setLocalResponse(mode==='local');}resetRhythm(reason){this.cancelNativeMaterialAccent(reason);this.pulse.cancel(reason);}triggerOnset(event){this.events.push(event);this.pulse.trigger(event);}start(){this.active=true;this.starts++;}stop(){this.active=false;this.cancelNativeMaterialAccent('stop');this.pulse.cancel('stop');}setMetrics(p){this.metrics=p;}setCalm(value){this.calm=value;}diagnostics(){return {webglVersion:'mock',active:this.active,rhythm:this.pulse.diagnostics(),packetFrameRecovery:this.frameRecoveryDiagnostics()};}
}
class Api{
 constructor(packet,label){api=this;this.packet=packet;this.label=label;this.token='private-header';this.sessionId='test-session';this.generation=1;this.running=false;this.rhythmConfigured=true;}
 async initialize(){return {state:'idle',device:null};}async stop(){this.running=false;this.label('stopped','stopped');}diagnostics(){return {running:this.running,generation:1};}
}
const context=vm.createContext({AudioWorld:World,MusicApi:Api,RhythmEventConsumer,AttackEventConsumer,performance:{now:()=>clock},document:{hidden:false,visibilityState:'visible',hasFocus:()=>true,getElementById:element,addEventListener:(event,fn)=>handlers.set('document:'+event,fn)},window:{addEventListener(){}},matchMedia:()=>({matches:false,addEventListener(){}}),setInterval:fn=>(interval=fn,0),console});
vm.runInContext(fs.readFileSync(new URL('../../web/app.js',import.meta.url),'utf8').replace(/^import .*;\r?$/gm,''),context);await Promise.resolve();await Promise.resolve();
const read=expression=>vm.runInContext(expression,context);
const model=(state='ready')=>({state,provider:'fixture',warmupMs:2,error:null,rawEventsObserved:20,silenceRejected:3,staleRejected:4,cancelledRejected:1,futureRejected:2,sourceResets:1,queueOverflows:0,protocolVersion:2,analysisMode:'continuous',maxAnalysisFrames:null,maxFeatureIndex:1439999});
const frame=(id=1,status='available')=>({sessionId:'test-session',generation:1,seq:1,utc:'2026-11-28T00:00:00Z',state:'capturing',signal:status==='silence'?'silence':'sound',rms:.01,low:.01,mid:.01,high:.01,peak:.02,device:null,rhythmStatus:status,rhythmModel:model(),rhythmV1:status!=='available'?null:{analysisEpoch:1,sampleRate:48000,endSampleIndex:48000,workerInputEndSampleIndex:47520,sourceObservationAgeMs:10,snapshotAgeMs:20,firstRetainedId:id,lastIssuedId:id,expiredCount:0,overflowCount:0,clock:{kind:'windows-qpc',frequency:10000000,parentSnapshotQpc:'100',sourceObservedQpc:'90',parentReceiptQpc:'99'},events:[{id,kind:'downbeat',targetSampleIndex:46080,decisionInputEndSampleIndex:47040,ageAtSnapshotMs:50,sourceIngestToWorkerInputMs:1,workerInputToDecisionMs:2,workerDecisionToEmitMs:1,workerEmitToParentReceiptMs:1,workerInputQpc:'94',workerDecisionQpc:'96',workerEmittedQpc:'97',parentReceiptQpc:'99'}]}});
const localModel=()=>({provider:'zero-local',state:'unconfigured',warmupMs:null,error:null,rawEventsObserved:0,silenceRejected:0,staleRejected:0,cancelledRejected:0,futureRejected:0,sourceResets:0,queueOverflows:0,protocolVersion:2,analysisMode:'continuous',maxAnalysisFrames:null,maxFeatureIndex:1439999,workerMemory:null,initialization:null,workerState:null,runtimeTiming:null});
const attack={attackStatus:'available',attackOverloadCount:0,attackV1:{analysisEpoch:1,sampleRate:48000,endSampleIndex:48000,snapshotAgeMs:0,firstRetainedId:1,lastIssuedId:1,expiredCount:0,overflowCount:0,events:[{id:1,onsetSampleIndex:45600,peakWindowEndSampleIndex:45700,confirmationEndSampleIndex:45800,kind:'low-attack',strength:.6,ageAtSnapshotMs:50}]}};
const deliver=(p,fresh=false)=>api.packet({...p,...attack},{receivedAt:clock,requestElapsedMs:10,fresh});
api.running=true;deliver(frame(),true);assert.equal(world.events.length,1);assert.equal(world.events[0].producer,'learned-rhythm');assert.equal(world.events[0].strength,1);assert.equal(world.events[0].cueScaleMode,'fixed-cue-scale');assert.equal(world.events[0].rhythmKind,'downbeat');assert.equal(world.pulse.current.sourceEstimatedAgeMs,60);world.pulse.update(clock,false);world.pulse.submitted(clock);assert(world.active);
clock+=10;deliver(frame());assert.equal(world.events.length,1);assert.equal(world.pulse.current.id,1);assert.equal(world.pulse.trace.length,1);
clock+=10;deliver(frame(2));assert.equal(world.events.length,2,'new learned snapshot may arrive on duplicate FFT seq');assert.equal(world.pulse.current.id,2);
for(const status of ['preparing','priming','error','limit','silence','stale']){clock+=10;deliver(frame(2,status),true);assert.equal(world.events.length,2,'available ATTACK1 must never become learned fallback');assert.equal(world.pulse.current,null);assert.equal(read('rhythmConsumer.diagnostics().model.rawEventsObserved'),20);assert(world.active,'ordinary scene/metrics continue when only rhythm is unavailable');if(['preparing','error','limit'].includes(status))assert(element('status').textContent.includes({preparing:'מכין',error:'לא ניתן',limit:'מגבלת'}[status]));}
clock+=10;deliver(frame(2));assert.equal(world.events.length,2,'availability transitions never replay already-consumed ID');deliver(frame(3));assert.equal(world.events.length,3);
await handlers.get('stop:click')();assert.equal(world.pulse.current,null);assert.equal(world.active,false);assert.equal(read('rhythmConsumer.diagnostics().model.rawEventsObserved'),20);
// A fresh authoritative handshake with explicit unconfigured metadata selects the intact control path.
read("resetRhythm('handshake')");api.rhythmConfigured=false;api.running=true;clock+=10;deliver({...frame(),rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null},true);assert.equal(world.events.at(-1).producer,'attack1');assert.equal(world.events.at(-1).strength,.6);assert.equal(world.events.at(-1).cueScaleMode,'source-strength');

// Explicit local path, no inferred learned failure fallback.
assert.equal(world.responseMode,'local');assert(element('mode').textContent.includes('תגובה מקומית'));
const nativeCount=world.events.length;clock+=10;deliver({...frame(),seq:11,rms:.17,mid:.2,rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null},true);assert.equal(world.events.length,nativeCount);assert.equal(world.metrics.mid,.2);
clock+=10;deliver({...frame(),seq:12,rms:.17,mid:.8,rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null},true);assert.equal(world.events.length,nativeCount);assert.equal(world.metrics.mid,.8);
clock+=10;deliver({...frame(),seq:13,signal:'stale',rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null},true);assert.equal(world.pulse.current,null);assert.equal(world.active,false);
api.running=true;clock+=10;deliver({...frame(),seq:14,rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null},true);context.document.hidden=true;handlers.get('document:visibilitychange')();assert.equal(world.active,false);assert.equal(world.pulse.current,null);context.document.hidden=false;await Promise.resolve();await Promise.resolve();
api.label('error','controlled-error');assert.equal(world.pulse.current,null);assert.equal(world.active,false);
const countBeforeUnverified=world.events.length;api.rhythmConfigured=null;api.running=true;clock+=10;deliver({...frame(),seq:15},true);assert.equal(world.events.length,countBeforeUnverified);assert.equal(world.active,false);
console.log(JSON.stringify({localAppChecks:['explicit validated unconfigured disclosure selects local UI','equal-RMS mid change forwarded without extra events','duplicate source history never retriggers accent','stale/error/hidden reset active cue','missing disclosure fails closed','no implicit native+learned fusion'],scope:'actual app/consumers, stub renderer/API only'}));

element('live-diagnostics').closest=()=>({open:true});interval();const output=element('live-diagnostics').textContent;assert(output.includes('learnedRhythmState'));assert(output.includes('fixed-cue-scale'));assert(!output.includes('private-header'));assert(!output.includes('test-session'));assert(output.includes('maxSubmittedPulse'));
read("deviceInfo({name:'בדיקת PCM סינתטית שקטה — אינה WASAPI',mixScope:'synthetic-verification'})");
assert.equal(element('source').textContent,'בדיקת PCM סינתטית שקטה — אינה WASAPI');
assert.equal(element('scope').textContent,'מקור בדיקה סינתטי בזיכרון בלבד. אינו לכידת שמע מערכת (WASAPI) ואינו משמיע שמע.');
assert(!element('scope').textContent.includes('כל השמע בהתקן הפלט המוצג'));
read("deviceInfo({name:'synthetic-default-output',mixScope:'system-mix'})");
assert.equal(element('scope').textContent,'כל השמע בהתקן הפלט המוצג, כולל מוזיקה, התראות ושיחות. לא מיקרופון.');
console.log(JSON.stringify({checks:['synthetic-verification label explicitly excludes system capture/playback; normal scope text unchanged','learned producer/fixed-scale and opaque source metadata','duplicate seq consumes new history but never retriggers old ID','no ATTACK1 fallback for preparing/error/limit/silence/stale','ordinary metrics and world lifecycle retained','Stop cancels pending cue and preserves raw-counter diagnostics','explicit unconfigured control still uses original ATTACK1 strength','existing diagnostics exposes same bounded CPU trace without session/token'],scope:'actual app VM + actual consumers/OnsetPulse; stub world/API only, no live model/audio/render proof'}));

// P2: ACTUAL MusicApi initialize/request/remember/validate/consume through the real app callback.
// Fetch is an in-memory fixture; no network, capture, model or manual cached-mode mutation.
const chainSaved=Object.fromEntries(['fetch','location','performance'].map(k=>[k,Object.getOwnPropertyDescriptor(globalThis,k)])),chainCases=[];
try{
 Object.defineProperty(globalThis,'performance',{configurable:true,value:{now:()=>clock}});
 Object.defineProperty(globalThis,'location',{configurable:true,value:{origin:'http://127.0.0.1:8765'}});
 let handshakeModel=localModel(),liveApi;
 globalThis.fetch=async url=>{assert.equal(url,'/api/session');return {ok:true,status:200,json:async()=>({token:'fixture-header',sessionId:'chain-session',generation:1,state:'idle',device:null,error:null,leaseMs:2500,rhythmModel:handshakeModel})};};
 async function boot(modelValue=localModel(),search=''){
  handshakeModel=modelValue;let diagnosticTick=null,reducedChange=null;const media={matches:false,addEventListener:(_type,fn)=>reducedChange=fn};const chainElements=new Map(),chainHandlers=new Map(),get=id=>{if(!chainElements.has(id))chainElements.set(id,{textContent:'',value:'valley',checked:false,disabled:false,addEventListener:(type,fn)=>chainHandlers.set(id+':'+type,fn)});return chainElements.get(id);};
  class ChainApi extends ActualMusicApi{constructor(...args){super(...args);liveApi=this;}}
  const ctx=vm.createContext({URLSearchParams,location:{search},AudioWorld:World,MusicApi:ChainApi,RhythmEventConsumer,AttackEventConsumer,performance:{now:()=>clock},document:{hidden:false,visibilityState:'visible',hasFocus:()=>true,getElementById:get,addEventListener:(type,fn)=>chainHandlers.set('document:'+type,fn)},window:{addEventListener(){}},matchMedia:()=>media,setInterval:fn=>{diagnosticTick=fn;return 0;},console});
  vm.runInContext(fs.readFileSync(new URL('../../web/app.js',import.meta.url),'utf8').replace(/^import .*;\r?$/gm,''),ctx);for(let i=0;i<16;i++)await Promise.resolve();assert.equal(liveApi.sessionId,'chain-session');assert.equal(liveApi.rhythmConfigured,modelValue.state!=='unconfigured');return {api:liveApi,world,get,handlers:chainHandlers,diagnosticsTick:()=>diagnosticTick(),setReducedMotion:value=>{media.matches=value;reducedChange?.({matches:value});},read:expression=>vm.runInContext(expression,ctx)};
 }
 const wire=(seq=1)=>({...frame(),...attack,sessionId:'chain-session',generation:1,seq,state:'capturing',signal:'sound',utc:'2026-11-29T00:00:00.000Z',device:null,rms:.17,low:.1,mid:.2,high:.1,peak:.5,spectrum:Array(64).fill(0),rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null});
 const deliverActual=(a,p)=>{clock+=5;a.receipts.set(p,{receivedAtPerformanceMs:clock,requestElapsedMs:0});a.consume(a.validate(p),a.intent);};
 if(inputLagFixture){
  for(const [name,expectedBranch] of [['tooOld',2],['future',1]]){
   const x=await boot(model('preparing'));
   try{
    x.api.running=true;x.api.lastFresh=clock;
    const p=wire(1);p.rhythmModel=structuredClone(inputLagFixture[name]);p.rhythmStatus='error';p.rhythmV1=null;
    deliverActual(x.api,JSON.parse(JSON.stringify(p)));
    assert.equal(x.world.events.length,0);assert.equal(x.world.pulse.current,null);
    assert.equal(x.read('rhythmConsumer.status'),'error');
    x.diagnosticsTick();const parse=()=>JSON.parse(x.get('live-diagnostics').textContent.slice(x.get('live-diagnostics').textContent.indexOf('{')));
    const compact=parse().learnedRhythmState.runtimeTiming;
    assert.equal(compact.status,'available');assert.equal(compact.qpcFrequency,1000);assert.equal(compact.fault.branch,expectedBranch);assert.equal(compact.fault.previousServices.length,name==='tooOld'?64:1);
    const guardNow=compact.fault.ageGuardNowQpc??compact.fault.futureGuardNowQpc;
    const signedMs=Number(BigInt(guardNow)-BigInt(compact.fault.observedQpc))*1000/compact.qpcFrequency;
    assert.equal(signedMs,name==='tooOld'?(inputLagFixture.recoveryModels?300:302):-1,'actual evaluated guard operands retain signed age');
    assert.equal(compact.fault.cpuTicksPerSecond,10000000);
    assert.equal(compact.fault.coverage.status,name==='tooOld'?'COVERED':'UNKNOWN');
    assert.equal(compact.fault.coverage.coversFailedObservation,name==='tooOld');
    if(name==='tooOld'&&!inputLagFixture.recoveryModels){
     const samples=compact.fault.cpuSamples;assert.equal(samples.length,4);
     assert.equal(Number(BigInt(samples[2].sampleStartQpc)-BigInt(samples[1].sampleEndQpc)),4297);
     assert.equal(Number(BigInt(samples[3].totalProcessorTicks)-BigInt(samples[0].totalProcessorTicks))*1000/compact.fault.cpuTicksPerSecond,984.375);
     assert.equal(compact.maxCpuQueryMs,3);assert.equal(compact.maxServiceMemorySampleMs,2);
    }
    if(!inputLagFixture.recoveryModels){
    const service=compact.fault.previousServices[0];
    assert.equal(Number(BigInt(service.workerEmitQpc)-BigInt(service.workerInputQpc))*1000/compact.qpcFrequency,5);
    assert.equal(Number(BigInt(service.memorySampleEndQpc)-BigInt(service.memorySampleStartQpc))*1000/compact.qpcFrequency,2);
    assert(BigInt(service.dequeueQpc)>9007199254740991n);
    assert.equal(service.adapterTiming.status,'not-feature');assert.equal(service.adapterTiming.adapterMs,null);
    if(name==='tooOld'){
     const a=compact.fault.previousServices[1].adapterTiming;
     assert.equal(a.status,'available');assert.equal(a.preMs,1);assert.equal(a.adapterMs,2);assert.equal(a.postMs,2);
     assert(BigInt(a.startQpc)>9007199254740991n);assert.equal(a.endQpc,inputLagFixture.tooOld.runtimeTiming.fault.previousServices[1].adapterTiming.endQpc);
    }
    }
    x.get('live-diagnostics').closest=()=>({open:true});clock+=1001;x.diagnosticsTick();
    assert.deepEqual(parse().learnedRhythmState.model.runtimeTiming,compact,'full DOM preserves same evidence');
    const cached=JSON.parse(JSON.stringify(x.read('readManualDiagnostics()'))).learnedRhythmState.model.runtimeTiming;
    assert.deepEqual(cached,compact);assert.deepEqual(JSON.parse(JSON.stringify(x.read('readManualDiagnostics()'))).learnedRhythmState.model.runtimeTiming,compact,'cached manual projection survives');
    x.api.stop=async()=>{x.api.running=false;x.api.onState('stopped','stopped');};
    await x.handlers.get('stop:click')();clock+=1001;x.diagnosticsTick();
    const terminal=JSON.parse(JSON.stringify(parse()));assert.deepEqual(terminal.learnedRhythmState.model.runtimeTiming,compact,'Stop/terminal JSON capture preserves first fault');
    if(inputLagFixture.recoveryModels&&name==='tooOld'){const disclosure=terminal.learnedRhythmState.model.deadlineRecovery;assert.equal(disclosure.availability,'available');assert.equal(disclosure.status,'failed');assert.equal(disclosure.attempts,1);assert.equal(compact.fault.previousServices.length,64);assert.equal(compact.fault.cpuSamples.length,4);}
    const text=JSON.stringify(terminal);assert(!text.includes('private-provider'));assert(!text.includes('fixture-header'));inputLagTerminals.push({name,terminal});
   }finally{x.api.dispose();}
  }
  // Constructed maximum allowed64 available observations, using the ACTUAL serialized DTO row schema.
  // This is a size/projection boundary fixture, not a source cadence or live capture claim.
  if(!inputLagFixture.recoveryModels){
   const x=await boot(model('preparing'));
   try{
    x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.tooOld);p.rhythmStatus='error';p.rhythmV1=null;
    p.rhythmModel.runtimeTiming.fault.previousServices.forEach((r,i)=>{r.framesBefore=i;r.framesAfter=i+1;r.adapterTiming={status:'available',code:1,startQpc:(BigInt(r.workerInputQpc)+1n).toString(),endQpc:(BigInt(r.workerInputQpc)+3n).toString()};});
    deliverActual(x.api,JSON.parse(JSON.stringify(p)));x.get('live-diagnostics').closest=()=>({open:true});x.diagnosticsTick();
    const parse=()=>JSON.parse(x.get('live-diagnostics').textContent.slice(x.get('live-diagnostics').textContent.indexOf('{')));
    const timing=parse().learnedRhythmState.model.runtimeTiming;assert.equal(timing.status,'available');assert.equal(timing.fault.previousServices.filter(r=>r.adapterTiming.status==='available').length,64);
    assert.equal(x.world.events.length,0);x.api.stop=async()=>{x.api.running=false;x.api.onState('stopped','stopped');};await x.handlers.get('stop:click')();clock+=1001;x.diagnosticsTick();const terminal=JSON.parse(JSON.stringify(parse()));assert.deepEqual(terminal.learnedRhythmState.model.runtimeTiming,timing);inputLagTerminals.push({name:'maximum64',terminal});
   }finally{x.api.dispose();}
  }
  {
   const x=await boot(model('preparing'));
   try{
    x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.tooOld);p.rhythmStatus='error';p.rhythmV1=null;
    p.rhythmModel.runtimeTiming.cpuQueryFailures=1;p.rhythmModel.runtimeTiming.fault.cpuAvailability='unavailable';p.rhythmModel.runtimeTiming.fault.cpuStatus=2;p.rhythmModel.runtimeTiming.fault.cpuSamples=p.rhythmModel.runtimeTiming.fault.cpuSamples.slice(0,3);
    deliverActual(x.api,p);x.diagnosticsTick();
    const timing=x.read('rhythmConsumer.model.runtimeTiming');assert.equal(timing.status,'available');assert.equal(timing.fault.cpuAvailability,'unavailable');assert.equal(timing.fault.cpuStatus,2);
    assert.equal(x.read('rhythmConsumer.status'),'error');assert.equal(x.world.events.length,0);
   }finally{x.api.dispose();}
  }
  for(const mutate of [r=>delete r.qpcFrequency,r=>r.qpcFrequency=0,r=>r.maxCompletedServiceMs=Infinity,r=>r.privatePath='must-not-leak',r=>r.fault.previousServices.push(r.fault.previousServices[0]),r=>r.fault.branch=3,r=>r.fault.observedQpc='90071992547409930x',r=>r.fault.previousServices[0].token='must-not-leak',r=>r.fault.cpuSamples.push(r.fault.cpuSamples[0]),r=>r.fault.cpuSamples[0].totalProcessorTicks='secret',r=>r.fault.coverage.coversFailedObservation=false,r=>r.fault.previousServices[0].framesAfter=3]){
   const x=await boot(model('preparing'));
   try{x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.tooOld);mutate(p.rhythmModel.runtimeTiming);p.rhythmStatus='error';p.rhythmV1=null;deliverActual(x.api,p);assert.equal(x.read('rhythmConsumer.status'),'error');assert.equal(x.world.events.length,0);x.diagnosticsTick();const text=x.get('live-diagnostics').textContent;assert(text.includes('unavailable'));assert(!text.includes('must-not-leak'));}finally{x.api.dispose();}
  }
  // Optional stamp failures redact locally and do not alter the actual error/cue/Stop policy.
  if(!inputLagFixture.recoveryModels)for(const mutate of [
   r=>delete r.adapterTiming,r=>r.adapterTiming=null,
   r=>r.adapterTiming={status:'available',code:1,startQpc:'secret-path',endQpc:'2'},
   r=>r.adapterTiming={status:'available',code:1,startQpc:'2',endQpc:'1'},
   r=>r.adapterTiming={status:'unavailable',code:3,startQpc:null,endQpc:null},
   r=>r.adapterTiming={status:'available',code:1,startQpc:r.workerInputQpc,endQpc:r.workerEmitQpc,token:'must-not-leak'}]){
   const x=await boot(model('preparing'));
   try{x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.tooOld);mutate(p.rhythmModel.runtimeTiming.fault.previousServices[1]);p.rhythmStatus='error';p.rhythmV1=null;deliverActual(x.api,p);
    const t=x.read('rhythmConsumer.model.runtimeTiming');assert.equal(t.status,'available');const a=t.fault.previousServices[1].adapterTiming;assert.equal(a.status,'unavailable');assert.equal(a.adapterMs,null);assert.equal(a.startQpc,null);assert.equal(a.endQpc,null);
    assert.equal(x.read('rhythmConsumer.status'),'error');assert.equal(x.world.events.length,0);x.diagnosticsTick();const text=x.get('live-diagnostics').textContent;assert(!text.includes('secret-path'));assert(!text.includes('must-not-leak'));
   }finally{x.api.dispose();}
  }
  if(inputLagFixture.recoveryModels){
   for(const name of ['requested','resumed','failed','cancelled']){
    const x=await boot(model('preparing'));
    try{
     x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.recoveryModels[name]);p.rhythmStatus=name==='failed'?'error':'priming';p.rhythmV1=null;deliverActual(x.api,JSON.parse(JSON.stringify(p)));x.diagnosticsTick();
     const parse=()=>JSON.parse(x.get('live-diagnostics').textContent.slice(x.get('live-diagnostics').textContent.indexOf('{'))),compact=parse().learnedRhythmState.deadlineRecovery;
     assert.equal(compact.availability,'available');assert.equal(compact.status,name);assert.equal(compact.attempts,1);assert.equal(compact.policyDeadlineMs,250);assert.equal(x.world.events.length,0);assert.equal(x.world.pulse.current,null);
     x.get('live-diagnostics').closest=()=>({open:true});clock+=1001;x.diagnosticsTick();assert.deepEqual(parse().learnedRhythmState.model.deadlineRecovery,compact);
     assert.deepEqual(JSON.parse(JSON.stringify(x.read('readManualDiagnostics()'))).learnedRhythmState.model.deadlineRecovery,compact);
     x.api.stop=async()=>{x.api.running=false;x.api.onState('stopped','stopped');};await x.handlers.get('stop:click')();clock+=1001;x.diagnosticsTick();assert.deepEqual(JSON.parse(JSON.stringify(parse())).learnedRhythmState.model.deadlineRecovery,compact,'Stop preserves recovery disclosure, never requalifies first fault');
    }finally{x.api.dispose();}
   }
   for(const mutate of [r=>r.attempts=2,r=>r.generation=2,r=>r.policyDeadlineMs=251,r=>r.privatePath='must-not-leak',r=>r.reason='must-not-leak',r=>r.requestedQpc='9999999999999999999',r=>r.resumedQpc='1']){
    const x=await boot(model('preparing'));
    try{x.api.running=true;x.api.lastFresh=clock;const p=wire();p.rhythmModel=structuredClone(inputLagFixture.recoveryModels.failed);mutate(p.rhythmModel.deadlineRecovery);p.rhythmStatus='error';p.rhythmV1=null;deliverActual(x.api,p);assert.equal(x.read('rhythmConsumer.model.deadlineRecovery.availability'),'unavailable');assert.equal(x.read('rhythmConsumer.model.deadlineRecovery.reason'),'invalid');assert.equal(x.world.events.length,0);x.diagnosticsTick();assert(!x.get('live-diagnostics').textContent.includes('must-not-leak'));}finally{x.api.dispose();}
   }
   console.log('PASS actual managed recovery DTO requested/resumed/failed/cancelled through compact/full/cached/Stop/JSON; joint64CPU4 firstfault; no cue admission; closed privacy/schema');
  }
  console.log('PASS actual serialized C# timing DTO through MusicApi/app/compact/full/cached/Stop/JSON, age+future, unavailable/redaction; cue guards unchanged');
 }
 const mutations=[
  ['missing-model',p=>delete p.rhythmModel],
  ['unknown-model',p=>p.rhythmModel={state:'unknown',provider:'unknown'}],
  ['wrong-provider',p=>p.rhythmModel.provider='other-provider'],
  ['malformed-counter',p=>p.rhythmModel.rawEventsObserved=-1],
  ['missing-capability',p=>delete p.rhythmModel.protocolVersion],
  ['bad-capability',p=>p.rhythmModel.maxFeatureIndex=1],
  ['unexpected-runtime-metadata',p=>p.rhythmModel.workerState={}],
  ['non-null-warmup',p=>p.rhythmModel.warmupMs=1],
  ['missing-status',p=>delete p.rhythmStatus],
  ['inconsistent-status',p=>p.rhythmStatus='available'],
  ['missing-snapshot',p=>delete p.rhythmV1],
  ['nonnull-snapshot',p=>p.rhythmV1={}],
  ['unexpected-error-state-after-local',p=>{p.rhythmModel.state='error';p.rhythmModel.error='fixture-error';}]
 ];
 for(const [name,mutate]of mutations){const x=await boot();try{x.api.running=true;x.api.lastFresh=clock;const positive=wire();deliverActual(x.api,positive);assert.equal(x.api.rhythmConfigured,false);assert.equal(x.world.responseMode,'local');assert.equal(x.world.events.length,1);assert(x.world.active);deliverActual(x.api,positive);assert.equal(x.world.events.length,1);const originalMetrics=x.world.metrics,starts=x.world.starts,bad=wire(2);bad.rms=.9;bad.mid=.9;bad.attackV1={...bad.attackV1,lastIssuedId:2,firstRetainedId:2,events:[{...bad.attackV1.events[0],id:2}]};mutate(bad);deliverActual(x.api,bad);assert.equal(x.world.events.length,1,name+' no new valid native attack');assert.equal(x.world.metrics,originalMetrics,name+' no new flow input');assert.equal(x.world.starts,starts,name+' no scene restart');assert.equal(x.world.active,false,name+' stopped');assert.equal(x.world.pulse.current,null,name+' cancelled');assert.equal(x.world.pulse.projectionOffsetRad,0,name+' baseline');chainCases.push(name);}finally{x.api.dispose();liveApi=null;}}
 const learned=await boot(model('preparing'));try{learned.api.running=true;learned.api.lastFresh=clock;for(const state of ['preparing','error']){const p=wire(state==='preparing'?1:2);p.rhythmModel=model(state);if(state==='error')p.rhythmModel.error='fixture-error';p.rhythmStatus=state;p.rhythmV1=null;deliverActual(learned.api,p);assert.equal(learned.api.rhythmConfigured,true);assert.equal(learned.world.responseMode,'learned');assert.equal(learned.world.events.length,0);assert(learned.world.active);}chainCases.push('learned-preparing-error-sticky-no-native-fallback');}finally{learned.api.dispose();liveApi=null;}
 // Explicit experiment: real MusicApi validation/receipt + BOTH actual consumers; renderer envelope checked separately.
 const sharedWire=(seq,learnedId=1,nativeId=1)=>({...wire(seq),...frame(learnedId),sessionId:'chain-session',seq,attackV1:{...attack.attackV1,analysisEpoch:9,lastIssuedId:nativeId,firstRetainedId:nativeId,events:[{...attack.attackV1.events[0],id:nativeId}]}});
 for(const flag of['','?nativeMaterialAccent=true']){const x=await boot(model(),flag);try{x.api.running=true;x.api.lastFresh=clock;deliverActual(x.api,sharedWire(1));assert.equal(x.world.nativeEnabled,false);assert.equal(x.world.nativeEvents.length,0);assert.equal(x.read('attackConsumer.diagnostics().consumerTotals.accepted'),0,'default-off has no extra native consumption');assert.equal(x.world.events.length,1);}finally{x.api.dispose();}}
 const dual=await boot(model(),'?nativeMaterialAccent=1');try{dual.api.running=true;dual.api.lastFresh=clock;deliverActual(dual.api,sharedWire(1));assert(dual.world.nativeEnabled);assert.equal(dual.world.events.length,1);assert.equal(dual.world.nativeEvents.length,1);assert.equal(dual.world.events[0].analysisEpoch,1);assert.equal(dual.world.nativeEvents[0].analysisEpoch,9);assert.equal(dual.world.nativeEvents[0].strength,.6);assert.equal(dual.world.nativeEvents[0].receivedAtPerformanceMs,clock);const learnedCurrent=dual.world.pulse.current;deliverActual(dual.api,sharedWire(1));assert.equal(dual.world.nativeEvents.length,1);assert.equal(dual.world.events.length,1);
 const bad=sharedWire(2,1,2);bad.attackV1.events[0].strength=2;deliverActual(dual.api,bad);assert.equal(dual.world.nativeActive,null);assert.equal(dual.world.pulse.current,learnedCurrent,'native invalid/reset NEVER resets learned cue');assert.equal(dual.world.events.length,1);
 const learning=sharedWire(3,1,3);learning.rhythmStatus='preparing';learning.rhythmV1=null;learning.rhythmModel=model('preparing');deliverActual(dual.api,learning);assert.equal(dual.world.nativeEvents.length,2,'healthy preparing admits independent native without creating learned cue');assert.equal(dual.world.pulse.current,null,'learned cancellation still fully executes');const preparingNative=dual.world.nativeActive;deliverActual(dual.api,learning);assert.equal(dual.world.nativeActive,preparingNative,'same-ID preparing packet preserves native phase, no replay');assert.equal(dual.world.nativeEvents.length,2);deliverActual(dual.api,sharedWire(4,2,3));assert.equal(dual.world.nativeEvents.length,2,'availability does not replay consumed native ID');deliverActual(dual.api,sharedWire(5,2,4));assert.equal(dual.world.nativeEvents.length,3);assert.equal(dual.world.events.length,2);dual.api.onState('error','fixture-error');assert.equal(dual.world.nativeActive,null);assert.equal(dual.world.active,false);
 dual.api.running=true;dual.api.lastFresh=clock;deliverActual(dual.api,sharedWire(6,3,5));assert(dual.world.nativeActive);dual.handlers.get('document:visibilitychange');await dual.handlers.get('stop:click')();assert.equal(dual.world.nativeActive,null);assert.equal(dual.world.pulse.current,null);assert.equal(dual.world.active,false);
 }finally{dual.api.dispose();}


 // Policy: independent native input may present during validated healthy preparing/priming; never a learned beat substitute.
 for(const status of ['preparing','priming']){const x=await boot(model(),'?nativeMaterialAccent=1');try{x.api.running=true;x.api.lastFresh=clock;const p=sharedWire(1);p.rhythmStatus=status;p.rhythmV1=null;p.rhythmModel=model(status==='preparing'?'preparing':'ready');deliverActual(x.api,p);assert.equal(x.world.events.length,0);assert.equal(x.world.nativeEvents.length,1);assert.equal(x.world.pulse.current,null);assert.equal(x.world.pulse.resetReason,status);const event=x.world.nativeActive;deliverActual(x.api,{...p,seq:2});assert.equal(x.world.nativeEvents.length,1);assert.equal(x.world.nativeActive,event);assert.equal(x.read('attackConsumer.totals.accepted'),1);}finally{x.api.dispose();}}
 for(const [status,modelState,error]of [['priming','preparing',null],['preparing','ready',null],['priming','ready','worker-protocol'],['error','error','worker-protocol'],['stale','ready',null],['overload','ready',null],['limit','ready',null]]){const x=await boot(model(),'?nativeMaterialAccent=1');try{x.api.running=true;x.api.lastFresh=clock;const p=sharedWire(1);p.rhythmStatus=status;p.rhythmV1=null;p.rhythmModel=model(modelState);p.rhythmModel.error=error;deliverActual(x.api,p);assert.equal(x.world.nativeEvents.length,0,status+'/'+modelState);assert.equal(x.world.nativeActive,null);assert.equal(x.world.pulse.current,null);}finally{x.api.dispose();}}
 const ignoredPriming=await boot(model(),'?nativeMaterialAccent=1');try{const x=ignoredPriming;x.api.running=true;x.api.lastFresh=clock;const initial=sharedWire(1);initial.rhythmV1.analysisEpoch=2;deliverActual(x.api,initial);const p=sharedWire(2);p.rhythmStatus='priming';p.rhythmV1=null;deliverActual(x.api,p);assert.equal(x.read('rhythmConsumer.epoch'),2);assert.equal(x.world.pulse.current,null);const consumer=x.read('rhythmConsumer'),consume=consumer.consume.bind(consumer);let outcome;consumer.consume=(...args)=>(outcome=consume(...args));const old=sharedWire(3,1,2);old.rhythmStatus='priming';old.rhythmV1.analysisEpoch=1;deliverActual(x.api,old);assert.equal(outcome.ignored,'old-epoch');assert.equal(x.read('rhythmConsumer.status'),'priming');assert.equal(x.read('attackConsumer.totals.accepted'),2);assert.equal(x.world.nativeEvents.length,1,'ignored current response cannot reuse cached priming/model');assert.equal(x.world.nativeActive,null);}finally{ignoredPriming.api.dispose();}
 console.log('PASS healthy preparing/priming independent native, learned full cancel, no replay, incoherent/fault states and ignored-current-result fence');
 for(const flag of ['', '?visualProfile=true']){const x=await boot(model(),flag);try{assert.equal(x.world.visualEnabled,false);assert.equal(x.world.starts,0,'quality flag cannot autoStart');}finally{x.api.dispose();}}
 const visuals=await boot(model(),'?visualProfile=1&nativeMaterialAccent=1&frameRecovery=1');try{const x=visuals;assert.equal(x.world.visualEnabled,true);assert.equal(x.world.presentationReduced,false);assert.equal(x.world.starts,0);x.api.running=true;deliverActual(x.api,sharedWire(1));assert.equal(x.world.events.length,1);assert.equal(x.world.nativeEvents.length,1);assert.equal(x.world.recoveryCalls.length,1);x.setReducedMotion(true);assert.equal(x.world.presentationReduced,true);assert.equal(x.world.calm,true);x.get('calm-motion').checked=false;x.handlers.get('calm-motion:change')();assert.equal(x.world.calm,false);assert.equal(x.world.presentationReduced,true,'OS reduced motion remains an independent extra-flight gate');x.setReducedMotion(false);assert.equal(x.world.presentationReduced,false);assert.equal(x.world.events.length,1,'preference does not fabricate cue');console.log('PASS strict visualProfile opt-in/noautostart/liked native-recovery path and independent reducedmotion forwarding');}finally{visuals.api.dispose();}

 // Roof geometry opt-in reuses the actual native channel; its flag never alters admission or learned cues.
 const likedProfile='visualProfile=1&nativeMaterialAccent=1&frameRecovery=1';
 for(const search of['','?nativeRoofIntensity=1','?'+likedProfile,'?'+likedProfile+'&nativeRoofIntensity=true','?nativeRoofIntensity=1&nativeMaterialAccent=1','?nativeRoofIntensity=1&visualProfile=1']){const x=await boot(model(),search);try{assert.equal(x.world.roofEnabled,false);assert.equal(x.world.roofCalls,0);assert.equal(x.world.starts,0);x.api.running=true;x.api.lastFresh=clock;deliverActual(x.api,sharedWire(1));assert.equal(x.world.events.length,1);assert.equal(x.world.events[0].strength,1);assert.equal(x.world.nativeEvents.length,search.includes('nativeMaterialAccent=1')?1:0);}finally{x.api.dispose();}}
 const roofProfile=await boot(model(),'?'+likedProfile+'&nativeRoofIntensity=1');try{const x=roofProfile;assert.equal(x.world.roofEnabled,true);assert.equal(x.world.roofCalls,1);assert.equal(x.world.starts,0);x.api.running=true;x.api.lastFresh=clock;deliverActual(x.api,sharedWire(1));assert.equal(x.world.events.length,1);assert.equal(x.world.nativeEvents.length,1);assert.equal(x.world.events[0].analysisEpoch,1);assert.equal(x.world.nativeEvents[0].analysisEpoch,9);assert.equal(x.world.events[0].strength,1);assert.equal(x.world.nativeEvents[0].strength,.6,'native source growth is not learned loudness');assert.equal(x.world.nativeEvents[0].receivedAtPerformanceMs,clock);x.setReducedMotion(true);assert.equal(x.world.presentationReduced,true);assert.equal(x.world.calm,true);assert.equal(x.world.events.length,1);assert.equal(x.world.nativeEvents.length,1);const priorFetch=globalThis.fetch;globalThis.fetch=async url=>{assert.equal(url,'/api/stop');return {ok:true,status:200,json:async()=>({...sharedWire(2),state:'stopped',signal:'waiting'})};};try{await x.handlers.get('stop:click')();}finally{globalThis.fetch=priorFetch;}assert.equal(x.world.active,false);assert.equal(x.world.nativeActive,null);assert.equal(x.world.pulse.current,null);assert.equal(x.api.running,false);console.log('PASS strict native roof flag requires existing visual/native flags, preserves actual independent admission, reduced forwarding and ordinary Stop');}finally{roofProfile.api.dispose();}

 const projected=await boot(model(),'?nativeMaterialAccent=1');try{const x=projected;x.api.running=true;const p=sharedWire(1);p.device={id:'private-device-id',name:'private-device-name',mixScope:'system-mix',sampleRate:48000,channels:2};deliverActual(x.api,p);const readProjection=()=>JSON.parse(x.read('JSON.stringify(readManualDiagnostics().lastNativePacket)'));let d=readProjection();assert.equal(d.lastReceived.generation,1);assert.equal(d.lastReceived.seq,1);assert.equal(d.lastReceived.receivedAtPerformanceMs,clock);assert.equal(d.lastReceived.attackStatus,'available');assert.equal(d.lastReceived.attackOverloadCount,0);assert.equal(d.lastReceived.nativeEpoch,9);assert.equal(d.lastReceived.deviceSampleRate,48000);assert.equal(d.lastReceived.deviceChannels,2);assert.equal(d.lastReceived.attackSampleRate,48000);assert.equal(d.lastReceived.attackChannels,null);assert.equal(d.captureRunning,true);assert.equal(d.belongsToRunningGeneration,true);assert(!JSON.stringify(d).includes('private-'));const learned=x.world.pulse.current,events=x.world.events.length;
 const output=()=>JSON.parse(x.get('live-diagnostics').textContent.slice(x.get('live-diagnostics').textContent.indexOf('{')));x.get('live-diagnostics').closest=()=>({open:false});x.diagnosticsTick();assert.deepEqual(output().lastNativePacket,d);x.get('live-diagnostics').closest=()=>({open:true});x.diagnosticsTick();assert.deepEqual(output().lastNativePacket,d);
 const overload=sharedWire(2);overload.device=p.device;overload.attackStatus='overload';overload.attackOverloadCount=3;overload.attackV1=null;deliverActual(x.api,overload);d=readProjection();assert.equal(d.lastReceived.seq,2,'manual cache cannot hide current projection');assert.equal(d.lastReceived.attackOverloadCount,3);assert.equal(d.lastReceived.attackStatus,'overload');assert.equal(d.lastReceived.nativeEpoch,null);assert.equal(d.lastReceived.attackSampleRate,null);assert.equal(x.world.pulse.current,learned);assert.equal(x.world.events.length,events,'projection never retriggers learned');
 const missing=sharedWire(3);delete missing.attackStatus;delete missing.attackOverloadCount;delete missing.attackV1;missing.device=null;deliverActual(x.api,missing);d=readProjection();assert.equal(d.lastReceived.attackStatus,'unknown');for(const k of ['attackOverloadCount','nativeEpoch','attackSampleRate','attackChannels','deviceSampleRate','deviceChannels'])assert.equal(d.lastReceived[k],null,k+' missing is unknown, never zero or priorformat');
 const malformed=sharedWire(4);malformed.attackStatus='private-path-status';malformed.attackOverloadCount=-1;malformed.attackV1.analysisEpoch=-1;malformed.attackV1.sampleRate=NaN;malformed.device={...p.device,sampleRate:0,channels:.5};deliverActual(x.api,malformed);d=readProjection();assert.equal(d.lastReceived.attackStatus,'unknown');for(const k of ['attackOverloadCount','nativeEpoch','attackSampleRate','deviceSampleRate','deviceChannels'])assert.equal(d.lastReceived[k],null);assert(!JSON.stringify(d).includes('private-'));const before=JSON.stringify(d.lastReceived);assert.throws(()=>deliverActual(x.api,{...sharedWire(5),generation:2}));assert.equal(JSON.stringify(readProjection().lastReceived),before,'API-rejected packet never overwrites projection');
 const savedFetch=globalThis.fetch;globalThis.fetch=async url=>{assert.equal(url,'/api/stop');return {ok:true,status:200,json:async()=>({...missing,state:'stopped',signal:'waiting'})};};try{assert.equal(await x.api.stop(),true);}finally{globalThis.fetch=savedFetch;}d=readProjection();assert.equal(d.captureRunning,false);assert.equal(d.belongsToRunningGeneration,false);assert.equal(d.lastReceived.seq,4,'Stop preserves labeled historical packet');assert.equal(x.world.active,false);x.api.generation=2;x.api.running=true;x.api.seq=-1;x.api.lastFresh=clock;d=readProjection();assert.equal(d.currentGeneration,2);assert.equal(d.belongsToRunningGeneration,false,'new generation never inherits old current-format claim');const next={...missing,generation:2,seq:1};deliverActual(x.api,next);d=readProjection();assert.equal(d.lastReceived.generation,2);assert.equal(d.lastReceived.deviceSampleRate,null);assert.equal(d.belongsToRunningGeneration,true);console.log('PASS actual same-packet native format/status projection full compact cached Stop/newgeneration privacy and no extra consumption');}finally{projected.api.dispose();}
 // Actual MusicApi validation/consume + existing packet callback; renderer recovery is separately actual-tested.
 for(const flag of['','?frameRecovery=true']){const x=await boot(model(),flag);try{x.api.running=true;deliverActual(x.api,sharedWire(1));assert.equal(x.world.recoveryEnabled,false);assert.equal(x.world.recoveryCalls.length,0);assert.equal(x.world.submissionWindows.length,0);}finally{x.api.dispose();}}
 const recovered=await boot(model(),'?frameRecovery=1');try{const x=recovered;x.api.running=true;deliverActual(x.api,sharedWire(1));assert.equal(x.world.recoveryEnabled,true);assert.equal(x.world.recoveryCalls.length,1);assert.deepEqual(x.world.submissionWindows.at(-1),{generation:1,epoch:1,eligible:true,reason:null,at:clock});assert.equal(x.read('attackConsumer.epoch'),null,'native epoch is not readiness identity when native lane off');const calls=()=>x.world.recoveryCalls.length;
 clock+=251;deliverActual(x.api,sharedWire(1));assert.equal(calls(),1,'same seq cannot refresh lastFresh past250');assert.equal(x.world.submissionWindows.at(-1).eligible,false);assert.equal(x.world.submissionWindows.at(-1).reason,'source-not-current');deliverActual(x.api,sharedWire(2));assert.equal(calls(),2,'advancing actual source restores freshness');
 for(const expr of["document.hidden=true","document.hasFocus=()=>false","transition=true","stopping=true"]){x.read(expr);const n=calls();deliverActual(x.api,sharedWire(3));assert.equal(calls(),n,expr);x.read("document.hidden=false;document.hasFocus=()=>true;transition=false;stopping=false");}
 const n=calls();x.api.running=false;x.read('packet(api.validate('+JSON.stringify(sharedWire(4))+'),{receivedAt:performance.now(),requestElapsedMs:0,fresh:true})');assert.equal(calls(),n,'api not running cannot recover');x.api.running=true;assert.throws(()=>deliverActual(x.api,{...sharedWire(4),generation:2}),/דור לכידה אחר/);assert.equal(calls(),n);const lost=x.world.gl.isContextLost;x.world.gl.isContextLost=()=>true;deliverActual(x.api,sharedWire(4));assert.equal(calls(),n);x.world.gl.isContextLost=lost;
 const quiet=sharedWire(5);quiet.signal='silence';quiet.rhythmStatus='silence';quiet.rhythmV1=null;const cueCount=x.world.events.length;deliverActual(x.api,quiet);assert.equal(calls(),n+1,'fresh validated silence may render continuous scene without fabricating cue');assert.equal(x.world.events.length,cueCount);assert.equal(x.world.pulse.current,null);assert.equal(x.world.submissionWindows.at(-1).eligible,false);assert.equal(x.world.submissionWindows.at(-1).reason,'silence');assert.equal(x.world.submissionWindows.at(-1).epoch,1);x.read("api.onState('stale','fixture')");assert.equal(x.world.active,false);const stoppedCount=calls();x.api.running=false;x.read('packet('+JSON.stringify(quiet)+',{receivedAt:performance.now(),requestElapsedMs:0,fresh:false})');assert.equal(calls(),stoppedCount);assert(x.read('readManualDiagnostics().scene.packetFrameRecovery.enabled'));
 // Packet return/throw identity stays unchanged; no extra consume/endpoint/continuation.
 x.read("globalThis.packetMarker={marker:true};globalThis.savedApply=applyPacket;applyPacket=()=>packetMarker");assert.equal(x.read('packet({},{} )===packetMarker'),true);x.read("applyPacket=()=>{throw packetMarker}");assert.throws(()=>x.read('packet({},{} )'),e=>e.marker===true);x.read('applyPacket=savedApply');
 }finally{recovered.api.dispose();}

 const windows=await boot(model(),'?frameRecovery=1&nativeMaterialAccent=1');try{windows.api.running=true;deliverActual(windows.api,sharedWire(1));assert.equal(windows.world.submissionWindows.at(-1).epoch,1);assert.equal(windows.read('attackConsumer.epoch'),9,'binding remains learned epoch, not native9');const before=windows.world.submissionWindows.length;const bad=sharedWire(2);bad.generation=2;assert.throws(()=>deliverActual(windows.api,bad));assert.equal(windows.world.submissionWindows.length,before,'API-rejected packets cannot bind');const preparing=sharedWire(2);preparing.rhythmStatus='preparing';preparing.rhythmV1=null;preparing.rhythmModel=model('preparing');deliverActual(windows.api,preparing);assert.equal(windows.world.submissionWindows.at(-1).eligible,false);assert.equal(windows.world.submissionWindows.at(-1).reason,'model-not-ready');deliverActual(windows.api,sharedWire(3));assert.equal(windows.world.submissionWindows.at(-1).eligible,true);const invalid=sharedWire(4);invalid.rhythmModel.error='fixture-error';invalid.rhythmModel.state='error';invalid.rhythmStatus='error';invalid.rhythmV1=null;deliverActual(windows.api,invalid);assert.equal(windows.world.submissionWindows.at(-1).eligible,false);assert.equal(windows.world.submissionWindows.at(-1).reason,'model-not-ready');}finally{windows.api.dispose();}
 console.log(JSON.stringify({frameRecoveryAppChecks:['strict1/default off','actual validated consume/currentgen/currentseq','advancing-source freshness250','hidden/unfocused/transition/stopping/notrunning/context invalid gates','silence no fake cue','stale Stop cancellation','original packet return/throw identity'],scope:'Actual app/MusicApi/consumers with fakefetch +stub renderer, no network/browser/audio/model'}));

 console.log(JSON.stringify({nativeMaterialAppChecks:['default off no native consumption','strict1 flag','actual original shared receipt and independent epochs','native invalid isolation','healthy priming native independence/no learned fallback or native replay','global error/Stop clears both'],scope:'Actual app/MusicApi/consumers, stub renderer; no live evidence'}));
 console.log(JSON.stringify({actualApiCurrentDisclosureChecks:chainCases,scope:'Actual MusicApi handshake/request(fakefetch)/remember/validate/consume + actual app and consumers; stub world. No network/browser/model/audio. Local packets require cachedfalse AND current zero-local unconfigured contract/inactive/rhythmV1null.'}));
}finally{for(const[k,d]of Object.entries(chainSaved)){if(d)Object.defineProperty(globalThis,k,d);else delete globalThis[k];}}

// Bounded constructed fixture output for the existing private transfer-codec proof; never a live capture.
if(inputLagFixture){
 const bytes=Buffer.from(JSON.stringify({schema:'constructed-actual-app-timing-v1',terminals:inputLagTerminals}));
 assert(bytes.length<=767666);
 fs.writeFileSync(process.argv[3]+'.app-terminals.json',bytes,{flag:'wx'});
 console.log('PASS actual app terminal fixture retained for existing transfer codec; bytes='+bytes.length);
}
