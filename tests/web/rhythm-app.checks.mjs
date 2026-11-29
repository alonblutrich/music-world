// Actual app module wiring in VM. Stub world/API only; no browser, audio or model.
import fs from 'node:fs';import vm from 'node:vm';import assert from 'node:assert/strict';
import {RhythmEventConsumer} from '../../web/rhythm-events.js';import {AttackEventConsumer} from '../../web/attack-events.js';import {OnsetPulse} from '../../web/onset.js';import {MusicApi as ActualMusicApi} from '../../web/api.js';
let api,world,clock=1000,interval;
const elements=new Map(),handlers=new Map();
const element=id=>{if(!elements.has(id))elements.set(id,{textContent:'',value:'valley',checked:false,disabled:false,addEventListener:(event,fn)=>handlers.set(id+':'+event,fn)});return elements.get(id);};
class World{
 constructor(){world=this;this.pulse=new OnsetPulse();this.events=[];this.gl={isContextLost:()=>false};this.active=false;this.starts=0;}
 setResponseMode(mode){this.responseMode=mode;this.pulse.setLocalResponse(mode==='local');}resetRhythm(reason){this.pulse.cancel(reason);}triggerOnset(event){this.events.push(event);this.pulse.trigger(event);}start(){this.active=true;this.starts++;}stop(){this.active=false;this.pulse.cancel('stop');}setMetrics(p){this.metrics=p;}setCalm(){}diagnostics(){return {webglVersion:'mock',active:this.active,rhythm:this.pulse.diagnostics()};}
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
 async function boot(modelValue=localModel()){
  handshakeModel=modelValue;const chainElements=new Map(),chainHandlers=new Map(),get=id=>{if(!chainElements.has(id))chainElements.set(id,{textContent:'',value:'valley',checked:false,disabled:false,addEventListener:(type,fn)=>chainHandlers.set(id+':'+type,fn)});return chainElements.get(id);};
  class ChainApi extends ActualMusicApi{constructor(...args){super(...args);liveApi=this;}}
  const ctx=vm.createContext({AudioWorld:World,MusicApi:ChainApi,RhythmEventConsumer,AttackEventConsumer,performance:{now:()=>clock},document:{hidden:false,visibilityState:'visible',hasFocus:()=>true,getElementById:get,addEventListener:(type,fn)=>chainHandlers.set('document:'+type,fn)},window:{addEventListener(){}},matchMedia:()=>({matches:false,addEventListener(){}}),setInterval:()=>0,console});
  vm.runInContext(fs.readFileSync(new URL('../../web/app.js',import.meta.url),'utf8').replace(/^import .*;\r?$/gm,''),ctx);for(let i=0;i<16;i++)await Promise.resolve();assert.equal(liveApi.sessionId,'chain-session');assert.equal(liveApi.rhythmConfigured,modelValue.state!=='unconfigured');return {api:liveApi,world,get};
 }
 const wire=(seq=1)=>({...frame(),...attack,sessionId:'chain-session',generation:1,seq,state:'capturing',signal:'sound',utc:'2026-11-29T00:00:00.000Z',device:null,rms:.17,low:.1,mid:.2,high:.1,peak:.5,spectrum:Array(64).fill(0),rhythmModel:localModel(),rhythmStatus:'inactive',rhythmV1:null});
 const deliverActual=(a,p)=>{clock+=5;a.receipts.set(p,{receivedAtPerformanceMs:clock,requestElapsedMs:0});a.consume(a.validate(p),a.intent);};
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
 console.log(JSON.stringify({actualApiCurrentDisclosureChecks:chainCases,scope:'Actual MusicApi handshake/request(fakefetch)/remember/validate/consume + actual app and consumers; stub world. No network/browser/model/audio. Local packets require cachedfalse AND current zero-local unconfigured contract/inactive/rhythmV1null.'}));
}finally{for(const[k,d]of Object.entries(chainSaved)){if(d)Object.defineProperty(globalThis,k,d);else delete globalThis[k];}}
