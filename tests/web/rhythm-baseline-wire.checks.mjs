// Optional C# wire fixture check. Reads an external input; never copies fixture/credentials into Git.
// Actual MusicApi and app handlers; fake fetch, DOM/world only. No server, model, DSP or audio.
import fs from 'node:fs';import vm from 'node:vm';import crypto from 'node:crypto';import assert from 'node:assert/strict';
import {MusicApi} from '../../web/api.js';import {AttackEventConsumer} from '../../web/attack-events.js';import {RhythmEventConsumer} from '../../web/rhythm-events.js';import {OnsetPulse} from '../../web/onset.js';
const args=process.argv.slice(2),option=name=>args[args.indexOf(name)+1];
assert(args.length===4&&args.includes('--fixture')&&args.includes('--sha'),'Usage: --fixture external.json --sha expectedSHA256');
const expected=option('--sha').toUpperCase();assert(/^[A-F0-9]{64}$/.test(expected),'Invalid SHA256');
const raw=fs.readFileSync(option('--fixture')),inputSha=crypto.createHash('sha256').update(raw).digest('hex').toUpperCase();assert.equal(inputSha,expected,'Fixture hash differs');
const fixture=JSON.parse(raw);assert.equal(fixture.schemaVersion,1);assert.equal(fixture.kind,'unit-only-actual-CaptureService-wire');
for(const key of ['session','startFrame','metricsFrame'])assert.equal(fixture[key].rhythmModel.state,'unconfigured',key);
let api,world,clock=1000;const scheduled=[],requests=[],handlers=new Map(),elements=new Map();
const element=id=>{if(!elements.has(id))elements.set(id,{textContent:'',value:'valley',checked:false,disabled:false,addEventListener:(event,fn)=>handlers.set(id+':'+event,fn)});return elements.get(id);};
class World{
 constructor(){world=this;this.pulse=new OnsetPulse();this.events=[];this.active=false;this.gl={isContextLost:()=>false};}
 setResponseMode(mode){assert(['local','learned'].includes(mode));this.responseMode=mode;this.pulse.setLocalResponse(mode==='local');}
 resetRhythm(reason){this.pulse.cancel(reason);}triggerOnset(event){this.events.push(event);this.pulse.trigger(event);}setMetrics(packet){this.metrics=packet;}start(){this.active=true;}stop(){this.active=false;this.pulse.cancel('stop');}setCalm(){}diagnostics(){return {webglVersion:'stub',active:this.active,rhythm:this.pulse.diagnostics()};}
}
class TestApi extends MusicApi{
 constructor(...callbacks){super(...callbacks);api=this;}
 // Only scheduler output is stubbed; initialize/request/start/poll/validate/consume are unchanged.
 schedule(intent,delay){scheduled.push({intent,delay});}
}
const saved={fetch:globalThis.fetch,location:Object.getOwnPropertyDescriptor(globalThis,'location'),performance:Object.getOwnPropertyDescriptor(globalThis,'performance')};
Object.defineProperty(globalThis,'performance',{configurable:true,value:{now:()=>clock}});Object.defineProperty(globalThis,'location',{configurable:true,value:{origin:'http://127.0.0.1:8765'}});
try{
 globalThis.fetch=async(url,options)=>{
  const path=url.slice('/api/'.length);assert(['session','start','metrics'].includes(path),'Unexpected endpoint');
  assert.equal(options.method,path==='start'?'POST':'GET');assert(!('Origin' in options.headers));
  if(path!=='session'){assert.equal(options.headers['X-Music-Session'],fixture.session.sessionId);assert.equal(options.headers['X-Music-Token'],fixture.session.token);}
  if(path==='start'){const body=JSON.parse(options.body);assert.equal(body.generation,fixture.session.generation);assert.equal(typeof body.requestId,'string');}
  if(path==='metrics')assert.equal(options.headers['X-Music-Generation'],String(fixture.startFrame.generation));
  requests.push(path);clock+=2;return {ok:true,status:200,json:async()=>{clock+=3;return structuredClone(fixture[path==='session'?'session':path==='start'?'startFrame':'metricsFrame']);}};
 };
 const context=vm.createContext({AudioWorld:World,MusicApi:TestApi,AttackEventConsumer,RhythmEventConsumer,performance:{now:()=>clock},document:{hidden:false,visibilityState:'visible',hasFocus:()=>true,getElementById:element,addEventListener(){}},window:{addEventListener(){}},matchMedia:()=>({matches:false,addEventListener(){}}),setInterval:()=>0,console});
 vm.runInContext(fs.readFileSync(new URL('../../web/app.js',import.meta.url),'utf8').replace(/^import .*;\r?$/gm,''),context);
 await new Promise(resolve=>setImmediate(resolve));
 assert.deepEqual(requests,['session']);assert.equal(api.rhythmConfigured,false);assert.equal(api.generation,fixture.session.generation);assert.equal(world.events.length,0);assert.equal(world.active,false);assert.equal(world.responseMode,'local');assert.equal(world.pulse.localResponse,true);assert.equal(vm.runInContext('sourceReviewNeeded',context),false,'Faithful mode setter permits clean initial handshake');assert.equal(vm.runInContext('state',context),'idle');
 await handlers.get('start:click')();assert.deepEqual(requests,['session','start']);assert.equal(api.rhythmConfigured,false);assert.equal(api.generation,fixture.startFrame.generation);assert.equal(api.seq,fixture.startFrame.seq);assert.equal(world.events.length,0);
 await api.poll(api.intent);assert.deepEqual(requests,['session','start','metrics']);assert.equal(api.seq,fixture.metricsFrame.seq);assert.equal(api.rhythmConfigured,false);assert.equal(api.diagnostics().rhythmTransportTrial.pollTargetMs,50);assert.equal(scheduled.at(-1).delay,45);
 assert.equal(world.events.length,1);const cue=world.events[0],source=fixture.metricsFrame.attackV1.events[0];assert.equal(cue.producer,'attack1');assert.equal(cue.kind,source.kind);assert.equal(cue.strength,source.strength);assert.equal(cue.cueScaleMode,'source-strength');assert.equal(cue.id,source.id);assert.equal(cue.analysisEpoch,fixture.metricsFrame.attackV1.analysisEpoch);assert.equal(cue.sourceEstimatedAgeMs,source.ageAtSnapshotMs+fixture.metricsFrame.attackV1.snapshotAgeMs+5);assert.equal(world.pulse.current.id,cue.id);assert.equal(world.pulse.current.kind,source.kind);assert.equal(world.pulse.current.strength,source.strength);assert.equal(world.pulse.current.firstDrawSubmittedPerformanceMs,null,'VM does not claim draw submission');assert.equal(world.pulse.trace.length,1);assert.equal(world.pulse.current.producer,'attack1');assert.equal(world.active,true);
 assert.equal(vm.runInContext('rhythmConsumer.diagnostics().consumerTotals.accepted',context),0);assert.equal(vm.runInContext('attackConsumer.diagnostics().consumerTotals.accepted',context),1);
 console.log(JSON.stringify({status:'PASS',inputSha256:inputSha,checks:['actual C# session/start/metrics consumed unchanged by actual API and app','explicit unconfigured stays ATTACK1, no auto capture on session','actual Start then serial50ms polling uses same validated session/generation','ATTACK1 cue retains actual serialized event kind/strength/identity and full request age','learned consumer accepts0 and control accepts1'],scope:'unit-only FakeNativeAnalysis -> CaptureService -> Web serializer -> stub fetch -> actual MusicApi/app/consumers; no DSP/native capture/model/browser/GL/audio or perceptual proof'}));
}finally{
 api?.dispose();globalThis.fetch=saved.fetch;
 for(const key of ['location','performance']){if(saved[key])Object.defineProperty(globalThis,key,saved[key]);else delete globalThis[key];}
}