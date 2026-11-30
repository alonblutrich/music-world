// Diagnostic-only, explicit six-second capture of the existing canvas. Never requests audio/display/devices.
const MIME='video/webm;codecs=vp8',RAW_CAP=750000,CHUNK_CAP=32,DURATION_MS=6000;
export function attachCanvasClip({world,canvas,document,window,readContext=()=>null}){
 const existing=document.getElementById('qa-canvas-record');if(existing)return;
 const parent=document.getElementById('live-diagnostics')?.parentElement;if(!parent)throw Error('Diagnostic container unavailable');
 const button=document.createElement('button'),out=document.createElement('pre');button.id='qa-canvas-record';button.type='button';button.textContent='Record 6s canvas — silent diagnostic';out.id='qa-canvas-clip-result';parent.append(button,out);
 const clock=()=>window.performance.now(),later=(fn,ms)=>window.setTimeout(fn,ms),cancel=id=>{if(id!==null)window.clearTimeout(id);};
 const record={schema:'canvas-clip-v1',status:'ARMED',reason:null,mimeType:null,bytes:0,sha256:null,base64:null,metadata:{requestedDurationMs:DURATION_MS,requestedFrameRate:30,targetVideoBitsPerSecond:768000,rawByteCap:RAW_CAP,chunkCap:CHUNK_CAP,origin:window.location.origin,pagePerformanceTimeOrigin:window.performance.timeOrigin,canvasWidth:canvas.width,canvasHeight:canvas.height,canvasEndWidth:null,canvasEndHeight:null,trackWidth:null,trackHeight:null,trackFrameRate:null,finalizationFailure:null,audioTracks:null,videoTracks:null,clickAtPerformanceMs:null,startCallAtPerformanceMs:null,startReturnedAtPerformanceMs:null,recorderStartEventAtPerformanceMs:null,stopRequestedAtPerformanceMs:null,recorderStopEventAtPerformanceMs:null,exportedAtPerformanceMs:null,stopRequestElapsedMs:null,chunkCallbacks:0,retainedChunks:0,receivedBytes:0,omittedChunks:0,omittedBytes:0,chunkEvents:[],trackStopAttempts:0,cleanupErrors:0,contextStart:null,contextStop:null},scope:'Silent original canvas only; no UI/audio/desktop capture. Recording/encoding overhead changes workload. Requested30fps is not measured encoded frame count. Timestamps bracket browser capture/CPU callbacks, not GPU/display/acoustic timing. Complete means local encoded output only, not durable save or visual acceptance.'};
 let recorder=null,stream=null,chunks=[],timer=null,settleTimer=null,started=false,settling=false,finished=false,exporting=false;
 const publish=()=>{out.textContent=JSON.stringify(record);};
 const context=()=>{try{const c=readContext();return c?{generation:Number.isSafeInteger(c.generation)?c.generation:null,state:['idle','starting','capturing','stopped','unavailable','error'].includes(c.state)?c.state:'unknown',signal:['waiting','sound','silence','stale'].includes(c.signal)?c.signal:'unknown'}:null;}catch{return null;}};
 const originalStop=world.stop;
 const restored=()=>{if(world.stop===wrappedStop)world.stop=originalStop;document.removeEventListener('visibilitychange',visibility);window.removeEventListener('pagehide',pagehide);canvas.removeEventListener('webglcontextlost',contextlost);};
 const stopTracks=()=>{if(!stream)return;for(const track of stream.getTracks()){record.metadata.trackStopAttempts++;try{track.stop();}catch{record.metadata.cleanupErrors++;}}stream=null;};
 const fail=(reason)=>{if(record.reason===null)record.reason=reason;};
 const abortFinal=(reason)=>{if(finished)return;record.metadata.finalizationFailure=reason;fail(reason);finished=true;settling=false;cancel(timer);cancel(settleTimer);timer=settleTimer=null;stopTracks();restored();button.disabled=true;record.status='PARTIAL';chunks=[];try{publish();}catch{}};
 const encode=async()=>{if(exporting||finished)return;exporting=true;cancel(timer);cancel(settleTimer);timer=settleTimer=null;stopTracks();restored();button.disabled=true;
  try{record.metadata.contextStop=context();record.metadata.canvasEndWidth=canvas.width;record.metadata.canvasEndHeight=canvas.height;if(canvas.width!==record.metadata.canvasWidth||canvas.height!==record.metadata.canvasHeight)fail('canvas-resized');if(record.metadata.recorderStartEventAtPerformanceMs===null)fail('missing-recorder-start-event');if(record.metadata.contextStart?.generation!==record.metadata.contextStop?.generation)fail('generation-changed');if(record.metadata.cleanupErrors)fail('cleanup-failed');
   const blob=new window.Blob(chunks,{type:record.mimeType??MIME});chunks=[];record.bytes=blob.size;
   if(blob.size===0||blob.size>RAW_CAP||record.metadata.omittedChunks){fail(blob.size===0?'empty-output':'byte-or-chunk-cap');record.status='PARTIAL';}
   else{const bytes=new Uint8Array(await blob.arrayBuffer());const digest=new Uint8Array(await window.crypto.subtle.digest('SHA-256',bytes));record.sha256=Array.from(digest,x=>x.toString(16).padStart(2,'0')).join('').toUpperCase();let binary='';for(let i=0;i<bytes.length;i+=32768)binary+=String.fromCharCode(...bytes.subarray(i,i+32768));record.base64=window.btoa(binary);record.status=record.reason?'PARTIAL':'COMPLETE';}
   record.metadata.exportedAtPerformanceMs=clock();finished=true;settling=false;publish();
  }catch{fail('export-failed');record.status='FAILED';record.base64=null;finished=true;settling=false;try{publish();}catch{}}
 };
 const requestStop=(reason)=>{if(!started||finished||settling)return;if(reason!=='duration-ended')fail(reason);settling=true;cancel(timer);timer=null;record.status='STOPPING';record.metadata.stopRequestedAtPerformanceMs=clock();record.metadata.stopRequestElapsedMs=clock()-record.metadata.startCallAtPerformanceMs;if(record.metadata.stopRequestElapsedMs<5950||record.metadata.stopRequestElapsedMs>6500)fail('recording-interval-not-six-seconds');
  settleTimer=later(()=>abortFinal('recorder-stop-timeout'),2000);
  try{if(recorder&&recorder.state!=='inactive')recorder.stop();else abortFinal('recorder-inactive-before-stop');}catch{abortFinal('recorder-stop-failed');}
 };
 const safelyInterrupt=reason=>{try{requestStop(reason);}catch{try{abortFinal('interrupt-failed');}catch{}}};
 function wrappedStop(...args){try{return Reflect.apply(originalStop,this,args);}finally{safelyInterrupt('scene-stop');}}
 const visibility=()=>{if(document.hidden)safelyInterrupt('document-hidden');},pagehide=()=>safelyInterrupt('pagehide'),contextlost=()=>safelyInterrupt('context-lost');
 world.stop=wrappedStop;document.addEventListener('visibilitychange',visibility);window.addEventListener('pagehide',pagehide);canvas.addEventListener('webglcontextlost',contextlost);
 const prepareFailure=reason=>{fail(reason);record.status='FAILED';finished=true;button.disabled=true;stopTracks();restored();publish();};
 button.addEventListener('click',()=>{if(started||finished)return;button.disabled=true;record.metadata.clickAtPerformanceMs=clock();
  try{if(!world.active||document.hidden){prepareFailure('scene-not-active-visible');return;}const MR=window.MediaRecorder;if(typeof canvas.captureStream!=='function'||typeof MR!=='function'||typeof MR.isTypeSupported!=='function'||!MR.isTypeSupported(MIME)){prepareFailure('canvas-vp8-unavailable');return;}
   record.metadata.canvasWidth=canvas.width;record.metadata.canvasHeight=canvas.height;stream=canvas.captureStream(30);const settings=stream.getVideoTracks()[0]?.getSettings?.()??{};record.metadata.trackWidth=Number.isFinite(settings.width)?settings.width:null;record.metadata.trackHeight=Number.isFinite(settings.height)?settings.height:null;record.metadata.trackFrameRate=Number.isFinite(settings.frameRate)?settings.frameRate:null;record.metadata.videoTracks=stream.getVideoTracks().length;record.metadata.audioTracks=stream.getAudioTracks().length;
   if(record.metadata.videoTracks!==1||record.metadata.audioTracks!==0||stream.getTracks().length!==1){prepareFailure('unexpected-track-set');return;}
   recorder=new MR(stream,{mimeType:MIME,videoBitsPerSecond:768000});record.mimeType=recorder.mimeType||MIME;if(!/^video\/webm(?:;\s*codecs=vp8)?$/i.test(record.mimeType)){prepareFailure('unexpected-recorder-mime');return;}
   recorder.onstart=()=>{record.metadata.recorderStartEventAtPerformanceMs=clock();};
   recorder.ondataavailable=e=>{if(finished||exporting)return;const blob=e.data;record.metadata.chunkCallbacks++;const size=Number.isSafeInteger(blob?.size)&&blob.size>=0?blob.size:null;if(size===null){fail('invalid-chunk');safelyInterrupt('invalid-chunk');return;}record.metadata.receivedBytes+=size;
    if(record.metadata.chunkEvents.length<CHUNK_CAP)record.metadata.chunkEvents.push({atPerformanceMs:clock(),bytes:size});
    if(record.metadata.chunkCallbacks>CHUNK_CAP||record.metadata.receivedBytes>RAW_CAP){record.metadata.omittedChunks++;record.metadata.omittedBytes+=size;fail('byte-or-chunk-cap');safelyInterrupt('byte-or-chunk-cap');return;}if(size){chunks.push(blob);record.metadata.retainedChunks++;}
   };
   recorder.onerror=()=>{fail('recorder-error');safelyInterrupt('recorder-error');};
   recorder.onstop=()=>{if(finished)return;record.metadata.recorderStopEventAtPerformanceMs=clock();if(!settling)fail('recorder-ended-unexpectedly');void encode();};
   record.metadata.contextStart=context();record.metadata.startCallAtPerformanceMs=clock();started=true;record.status='RECORDING';recorder.start(250);record.metadata.startReturnedAtPerformanceMs=clock();timer=later(()=>requestStop('duration-ended'),DURATION_MS);
  }catch{prepareFailure('capture-or-recorder-start-failed');}
 });publish();
 return {detach(){if(started&&!finished)safelyInterrupt('detached');else{finished=true;restored();button.disabled=true;}},scope:'Test-only lifecycle disposal; never starts/stops source or scene.'};
}
