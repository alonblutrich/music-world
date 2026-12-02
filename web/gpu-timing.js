// Explicit opt-in diagnostic. GPU elapsed is scene execution, never queue/compositor/presentation time.
const CAP=600, DC=13, PC=8, POOL=8, FINAL_CAP=150000;
export const gpuTimingColumns=Object.freeze({draw:['frame','rafMs','frameEntryMs','drawStartMs','queryIssueMs','queryEndMs','drawEndMs','lastUnavailableMs','firstAvailableMs','elapsedNs','state','pollOrdinal','phase'],poll:['ordinal','startMs','endMs','availabilityReads','resultReads','disjoint','outstanding','phase'],phase:{preReady:0,postReady:1},drawState:{pending:0,valid:1,invalid:2,unresolved:3},missing:-1});
export function attachGpuTiming({world,api,observer,canvas,document,window}){
 const gl=world.gl,clock=()=>window.performance.now(),started=clock(),draws=new Float64Array(CAP*DC).fill(-1),polls=new Float64Array(CAP*PC).fill(-1),slots=Array.from({length:POOL},()=>({query:null,pending:false,row:-1,frame:0}));
 const original={draw:world.draw,frame:world.frame,stop:world.stop,apiStop:api.stop},restores=[];
 const state={schema:'gpu-timing-v1',status:'AWAITING_HANDSHAKE',reason:null,supported:null,counterBits:null,setupMs:null,generation:null,sessionStartAt:null,readyAt:null,phase:null,preReadyDrawCount:0,postReadyDrawCount:0,preReadyPollCount:0,postReadyPollCount:0,firstGap:null,freezeAt:null,settleUntil:null,closed:false,stopped:false,stopSettlement:null,exportStatus:'NOT_REQUESTED',detached:false,drawCount:0,pollCount:0,droppedDraws:0,droppedPolls:0,poolFull:0,unretainedQueryUpdates:0,disjointCount:0,queryErrors:0,cleanupErrors:0,maxDrawProbeMs:0,maxFrameProbeMs:0,maxPollProbeMs:0,setupExcludedFromHotpath:true,finalExportExcludedFromHotpath:true,frameCalls:0,pendingAtClose:0};
 let activeQuery=false,deferredCleanup=false;let ext=null,setupDone=false,frameId=0,raf=-1,frameEntry=-1,lastSceneEntry=null,lastSceneExit=null,insideFrame=false,exportQueued=false;
 const node=(id)=>{let el=document.getElementById(id);if(!el){el=document.createElement('pre');el.id=id;document.getElementById('live-diagnostics')?.parentElement?.append(el);}return el;};
 const clockTuple=()=>{const before=clock(),utc=window.Date.now(),after=clock(),origin=window.performance.timeOrigin;return {performanceTimeOriginMs:origin,performanceNowBeforeMs:before,utcUnixMs:utc,performanceNowAfterMs:after,valid:Number.isFinite(origin)&&Number.isFinite(utc)&&Number.isFinite(before)&&after>=before,scope:'UTC sampled between monotonic reads; no GPU clock mapping'};};
 const compact=()=>{try{node('qa-gpu-timing-status').textContent=JSON.stringify({schema:state.schema,status:state.status,reason:state.reason,supported:state.supported,counterBits:state.counterBits,setupMs:state.setupMs,generation:state.generation,drawCount:state.drawCount,pollCount:state.pollCount,poolFull:state.poolFull,firstGap:state.firstGap,clock:clockTuple(),fullEvidenceAvailable:state.exportStatus==='READY_NOT_PERSISTED'});}catch{state.queryErrors++;}};
 function row(slot){return slot.row>=0&&draws[slot.row]===slot.frame?slot.row:-1;}
 function invalidate(code){for(const slot of slots){if(slot.pending){const i=row(slot);if(i>=0)draws[i+10]=code;slot.pending=false;}}}
 function cleanup(lost=false){if(activeQuery&&!lost){deferredCleanup=true;return;}state.pendingAtClose=0;for(const x of slots)if(x.pending)state.pendingAtClose++;invalidate(3);for(const slot of slots){if(slot.query){if(!lost)try{gl.deleteQuery(slot.query);}catch{state.cleanupErrors++;}slot.query=null;}}}
 function close(status,reason,lost=false){if(state.closed)return;state.closed=true;state.status=status;state.reason=reason;cleanup(lost);}
 function fail(reason){state.queryErrors++;close('INCONCLUSIVE',reason);}
 function cost(kind,start,exclude=0){const ms=clock()-start-exclude;if(Number.isFinite(ms)&&ms>=0){state[kind]=Math.max(state[kind],ms);if(ms>2)close('PERTURBED','own-hotpath-over-2ms');}else fail('probe-clock');}
 function eligible(now){
  if(state.closed||!setupDone||state.supported!==true)return false;
  if(!observer||observer.producerMode!=='learned'||api.rhythmConfigured!==true){close('INACTIVE','learned-observer-required');return false;}
  if(observer.startAt===null||!Number.isFinite(observer.startAt))return false;
  state.sessionStartAt=observer.startAt;
  if(now-state.sessionStartAt>=480000){close('INCONCLUSIVE','480s-session-ceiling');return false;}
  if(!observer.bound)return false;
  if(!Number.isSafeInteger(observer.generation)||observer.generation!==api.generation||!api.running||observer.stopRequested){close('INCONCLUSIVE','identity-or-lifecycle');return false;}
  const current=api.lastPacket;if(!current||current.generation!==observer.generation||current.state!=='capturing'||!Number.isSafeInteger(current.seq)||current.seq<0)return false;
  if(state.generation===null){state.generation=observer.generation;state.status='OBSERVING_PRE_READY';}
  if(state.readyAt===null&&Number.isFinite(observer.readyAt)){state.readyAt=observer.readyAt;state.status='OBSERVING';}
  state.phase=state.readyAt===null?0:1;
  if(state.generation!==observer.generation){close('INCONCLUSIVE','generation-change');return false;}
  if(state.readyAt!==null&&now-state.readyAt>=300000){close('INCONCLUSIVE','300s-probe-ceiling');return false;}
  if(state.freezeAt!==null&&now>=state.settleUntil){close('SETTLED','first-gap-settlement-ended');return false;}
  return true;
 }
 function detect(now,isScene){
  if(!eligible(now)||state.readyAt===null)return;
  if(state.firstGap&&isScene&&state.firstGap.sceneCallbackEndMs===null&&lastSceneExit!==null){state.firstGap.sceneCallbackEndMs=now;state.firstGap.sceneCallbackFreeMs=now-state.firstGap.sceneCallbackStartMs;}
  if(state.firstGap)return;
  const scenePrevious=Math.max(observer.rendererRaf?.lastAt??state.readyAt,state.readyAt),documentPrevious=Math.max(observer.documentRaf?.lastAt??state.readyAt,state.readyAt);
  const sceneGap=now-scenePrevious,documentGap=now-documentPrevious;
  if(sceneGap>250||documentGap>250){state.firstGap={kind:sceneGap>250&&documentGap>250?'joint':sceneGap>250?'scene':'document',firstDetectedMs:now,sceneRafStartMs:scenePrevious,documentRafStartMs:documentPrevious,detectedSceneGapMs:sceneGap,detectedDocumentGapMs:documentGap,sceneCallbackStartMs:lastSceneExit,sceneCallbackEndMs:isScene&&lastSceneExit!==null?now:null,sceneCallbackFreeMs:isScene&&lastSceneExit!==null?now-lastSceneExit:null,lastSceneEntryMs:lastSceneEntry};state.freezeAt=now;state.settleUntil=now+2000;state.status='SETTLING';}
 }
 function configure(){
  if(setupDone||state.closed)return;
  if(!observer||observer.producerMode!=='learned'||api.rhythmConfigured===false){state.status='INACTIVE';state.reason='learned-observer-required';compact();return;}
  if(api.rhythmConfigured!==true){compact();return;}
  const at=clock();setupDone=true;
  try{ext=gl.getExtension('EXT_disjoint_timer_query_webgl2');if(!ext){state.supported=false;state.status='UNSUPPORTED';state.reason='extension-unavailable';return;}
   const bits=gl.getQuery(ext.TIME_ELAPSED_EXT,ext.QUERY_COUNTER_BITS_EXT);state.counterBits=Number.isInteger(bits)?bits:null;
   if(!Number.isInteger(bits)||bits<=0){state.supported=false;state.status='UNSUPPORTED';state.reason='zero-or-invalid-counter-bits';return;}
   if(gl.getQuery(ext.TIME_ELAPSED_EXT,gl.CURRENT_QUERY)!==null){state.supported=false;state.status='INACTIVE';state.reason='existing-elapsed-query';return;}
   for(const slot of slots){slot.query=gl.createQuery();if(!slot.query)throw Error('query-create');}state.supported=true;state.status='SUPPORTED_IDLE';state.reason=null;
  }catch{state.supported=false;fail('setup');}finally{state.setupMs=clock()-at;compact();}
 }
 function packet(){const at=clock();try{
  detect(at,false);if(!eligible(at))return;
  const ordinal=++state.pollCount,index=((ordinal-1)%CAP)*PC;if(ordinal>CAP)state.droppedPolls++;polls.fill(-1,index,index+PC);polls[index]=ordinal;polls[index+1]=at;polls[index+7]=state.phase;state[state.phase===0?'preReadyPollCount':'postReadyPollCount']++;
  const disjoint=gl.getParameter(ext.GPU_DISJOINT_EXT);polls[index+5]=disjoint===true?1:0;
  if(typeof disjoint!=='boolean'){fail('invalid-disjoint');return;}
  if(disjoint){state.disjointCount++;invalidate(2);close('INCONCLUSIVE','gpu-disjoint');return;}
  let availability=0,results=0;
  for(const slot of slots){if(!slot.pending)continue;availability++;const available=gl.getQueryParameter(slot.query,gl.QUERY_RESULT_AVAILABLE),i=row(slot),observed=clock();
   if(typeof available!=='boolean'){fail('invalid-availability');break;}
   if(!available){if(i>=0)draws[i+7]=observed;else state.unretainedQueryUpdates++;continue;}
   results++;const elapsed=gl.getQueryParameter(slot.query,gl.QUERY_RESULT);
   if(!Number.isSafeInteger(elapsed)||elapsed<0){fail('invalid-gpu-elapsed');break;}
   if(i>=0){draws[i+8]=observed;draws[i+9]=elapsed;draws[i+10]=1;draws[i+11]=ordinal;}else state.unretainedQueryUpdates++;slot.pending=false;
  }
  polls[index+2]=clock();polls[index+3]=availability;polls[index+4]=results;let outstanding=0;for(const x of slots)if(x.pending)outstanding++;polls[index+6]=outstanding;
 }catch{fail('packet-query');}finally{cost('maxPollProbeMs',at);}}
 function beforeDraw(){
  const at=clock();let slot=null;
  try{if(!insideFrame||!world.active||!eligible(at)||state.freezeAt!==null)return null;slot=slots.find(x=>!x.pending&&x.query);if(!slot){state.poolFull++;return null;}
   const ordinal=++state.drawCount,index=((ordinal-1)%CAP)*DC;if(ordinal>CAP)state.droppedDraws++;draws.fill(-1,index,index+DC);draws[index]=frameId;draws[index+1]=raf;draws[index+2]=frameEntry;draws[index+3]=at;draws[index+4]=clock();draws[index+10]=0;draws[index+12]=state.phase;state[state.phase===0?'preReadyDrawCount':'postReadyDrawCount']++;slot.row=index;slot.frame=frameId;
   gl.beginQuery(ext.TIME_ELAPSED_EXT,slot.query);activeQuery=true;return slot;
  }catch{fail('begin-query');return null;}

 }
 function afterDraw(slot,threw){const at=clock();try{if(slot){gl.endQuery(ext.TIME_ELAPSED_EXT);activeQuery=false;const i=row(slot);if(i>=0){draws[i+5]=clock();draws[i+6]=clock();}slot.pending=true;if(threw)close('INCONCLUSIVE','original-draw-threw');}}catch{activeQuery=false;fail('end-query');}finally{if(deferredCleanup){deferredCleanup=false;cleanup();}}}
 function wrap(target,key,fn){const prior=target[key];target[key]=fn(prior);restores.push(()=>{if(target[key]===wrapped.get(key))target[key]=prior;});wrapped.set(key,target[key]);}
 const wrapped=new Map();
 wrap(world,'draw',prior=>function(){const ownStart=clock(),slot=beforeDraw(),originalStart=clock();let threw=true;try{const value=Reflect.apply(prior,this,arguments);threw=false;return value;}finally{const originalEnd=clock();afterDraw(slot,threw);cost('maxDrawProbeMs',ownStart,originalEnd-originalStart);}});
 wrap(world,'frame',prior=>function(timestamp){const before=clock(),active=world.active;try{if(active){detect(before,true);frameId++;state.frameCalls++;raf=Number.isFinite(timestamp)?timestamp:-1;frameEntry=before;insideFrame=true;}}catch{fail('frame-enter');}const entryCost=clock()-before;let end;try{return Reflect.apply(prior,this,arguments);}finally{end=clock();insideFrame=false;if(active){lastSceneEntry=before;lastSceneExit=end;}cost('maxFrameProbeMs',end,-entryCost);}});
 wrap(world,'stop',prior=>function(){try{if(observer?.startAt!==null&&observer?.startAt!==undefined&&!state.closed)close('INCONCLUSIVE','world-stop');}catch{fail('world-stop');}return Reflect.apply(prior,this,arguments);});
 wrap(api,'stop',prior=>function(){const generation=api.generation;let result;try{if(!state.closed)close('STOPPED','ordinary-stop');state.exportStatus='WAITING_STOP_SETTLEMENT';}catch{fail('stop-cleanup');}
  try{result=Reflect.apply(prior,this,arguments);}catch(error){state.stopSettlement='THREW';state.exportStatus='STOP_UNCONFIRMED';compact();throw error;}
  const intent=api.intent;const settled=()=>{try{state.stopSettlement='FULFILLED_OR_RETURNED';if(canExport(generation,intent)){state.stopped=true;queueExport(generation,intent);}else{state.exportStatus='BLOCKED_LIFECYCLE';compact();}}catch{state.exportStatus='STOP_OBSERVATION_FAILED';compact();}};
  try{if(result&&typeof result.then==='function')result.then(settled,()=>{state.stopSettlement='REJECTED';state.exportStatus='STOP_UNCONFIRMED';compact();});else settled();}catch{state.exportStatus='STOP_OBSERVATION_FAILED';compact();}return result;});
 function contextLost(){close('INCONCLUSIVE','context-lost',true);}
 function pagehide(){close('INCONCLUSIVE','pagehide');}
 canvas.addEventListener('webglcontextlost',contextLost);window.addEventListener('pagehide',pagehide);
 function rows(buffer,count,width){const kept=Math.min(CAP,count),start=Math.max(0,count-CAP),result=[];for(let j=start;j<start+kept;j++){const offset=(j%CAP)*width;result.push(Array.from(buffer.subarray(offset,offset+width),x=>Number.isFinite(x)?Math.round(x*1000)/1000:-1));}return result;}
 function report(){const gap=state.firstGap;const drawRows=rows(draws,state.drawCount,DC),pollRows=rows(polls,state.pollCount,PC);let inside=0;if(gap&&gap.sceneCallbackStartMs!==null&&gap.sceneCallbackEndMs!==null)for(const r of drawRows)if(r[10]===1&&r[8]>gap.sceneCallbackStartMs&&r[8]<gap.sceneCallbackEndMs)inside++;
  return {schema:state.schema,summary:{...state},columns:gpuTimingColumns,draws:drawRows,polls:pollRows,discriminator:{queriesObservedAvailableInsideCompletedSceneCallbackHiatus:inside,verdict:inside?'QUERIED_DRAW_COMPLETED_BY_INDEPENDENT_CALLBACK_INSIDE_HIATUS':'UNKNOWN',scope:'No GPU-to-CPU clock subtraction. Small GPU elapsed first seen only after the gap cannot exclude queue/preexecution delay; scene query excludes compositor/presentation. Rounded scalar timestamps: 0.001ms; no resolution guarantee.'},limits:{rowsPerRing:CAP,queryPool:POOL,probeCeilingMs:300000,sessionCeilingMs:480000,settlementMs:2000,ownOverheadCeilingMs:2,rawReportCapBytes:FINAL_CAP,receiverBodyCapBytes:220000,receiverDecodedCapBytes:767666,unavailableOrEvictedCoverage:'UNKNOWN',defaultOff:true}};
 }
 function canExport(generation,intent){return !world.active&&!api.running&&!insideFrame&&api.generation===generation&&api.intent===intent;}
 async function publishFinal(generation,intent){try{
  if(!canExport(generation,intent)){state.exportStatus='BLOCKED_LIFECYCLE';return;}
  const json=JSON.stringify(report());const bytes=new TextEncoder().encode(json);if(bytes.length>FINAL_CAP||/[^\x00-\x7f]/.test(json)){node('qa-gpu-timing-result').textContent=JSON.stringify({schema:state.schema,status:'EXPORT_BLOCKED',reason:'ascii-or-report-cap',bytes:bytes.length});return;}
  let binary='';for(let i=0;i<bytes.length;i++)binary+=String.fromCharCode(bytes[i]);const payload=window.btoa(binary),body=new URLSearchParams({nonce:'0'.repeat(64),payload}).toString(),formBytes=new TextEncoder().encode(body).length;
  if(formBytes>220000){node('qa-gpu-timing-result').textContent=JSON.stringify({schema:state.schema,status:'EXPORT_BLOCKED',reason:'exact-form-cap',bytes:bytes.length,formBytes});return;}
  const digest=await window.crypto.subtle.digest('SHA-256',bytes),sha256=Array.from(new Uint8Array(digest),x=>x.toString(16).padStart(2,'0')).join('');
  if(!canExport(generation,intent)){state.exportStatus='BLOCKED_LIFECYCLE';return;}state.exportStatus='READY_NOT_PERSISTED';
  node('qa-gpu-timing-result').textContent=JSON.stringify({schema:state.schema,status:'POST_STOP_EXPORT_READY_NOT_PERSISTED',bytes:bytes.length,sha256,formBytesWith64HexNonce:formBytes,payload});
 }catch{try{node('qa-gpu-timing-result').textContent=JSON.stringify({schema:state.schema,status:'EXPORT_FAILED',reason:'post-stop-serialization'});}catch{}}finally{compact();}}
 function queueExport(generation,intent){if(exportQueued)return;exportQueued=true;state.exportStatus='POST_STOP_EXPORT_QUEUED';window.queueMicrotask(()=>{void publishFinal(generation,intent);});}
 function detach(){if(state.detached)return;state.detached=true;close('INCONCLUSIVE','detached');for(const restore of restores.reverse())try{restore();}catch{state.cleanupErrors++;}canvas.removeEventListener('webglcontextlost',contextLost);window.removeEventListener('pagehide',pagehide);compact();}
 configure();return Object.freeze({configure,packet,detach,progress:()=>({status:state.status,reason:state.reason,supported:state.supported,counterBits:state.counterBits,generation:state.generation,phase:state.phase,sessionStartAt:state.sessionStartAt,readyAt:state.readyAt,preReadyDrawCount:state.preReadyDrawCount,postReadyDrawCount:state.postReadyDrawCount,drawCount:state.drawCount,pollCount:state.pollCount,poolFull:state.poolFull,closed:state.closed,maxDrawProbeMs:state.maxDrawProbeMs,maxFrameProbeMs:state.maxFrameProbeMs,maxPollProbeMs:state.maxPollProbeMs}),summary:()=>({...state}),snapshot:report});
}
