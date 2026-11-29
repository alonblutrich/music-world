// One bounded envelope/trace. Local presentation is explicit; learned source-age behavior is retained.
const smooth=x=>x*x*(3-2*x),DEG=Math.PI/180;
export class OnsetPulse {
 constructor(){this.trace=[];this.current=null;this.value=0;this.phase=0;this.cameraImpulse=0;this.resetReason='initial';this.sampleEvent=null;this.localResponse=false;this.projectionOffsetRad=0;this.projectionTargetCapRad=0;this.projectionLastAt=null;this.presentation=null;}
 setLocalResponse(value){const next=Boolean(value);if(next!==this.localResponse){this.cancel('response-mode-change');this.localResponse=next;}}
 trigger(event){const from=this.projectionOffsetRad,last=this.projectionLastAt;if(this.current?.status==='pending')this.cancel('superseded');const record={...event,status:'pending',firstDrawSubmittedPerformanceMs:null,cancelledReason:null,maxSubmittedPulse:null,maxSubmittedAtPerformanceMs:null,maxSubmittedSourceEstimatedAgeMs:null,maxSubmittedSourceEstimatedAgeAtSubmissionMs:null,firstSubmittedSourceEstimatedAgeMs:null,firstSubmittedAfterPlateau:null,submittedPlateauObserved:false,submittedSampleCount:0,firstProjectionDrawSubmittedPerformanceMs:null,maxProjectionOffsetRad:0,maxProjectionSubmittedPerformanceMs:null};this.sampleEvent=null;this.trace.push(record);if(this.trace.length>16)this.trace.shift();this.current=record;if(this.localResponse){this.projectionOffsetRad=from;this.projectionLastAt=last??event.detectedPerformanceMs;this.presentation={fromRad:from};}}
 cancel(reason){if(this.current?.status==='pending'){this.current.status='cancelled';this.current.cancelledReason=reason;}this.current=null;this.sampleEvent=null;this.value=0;this.phase=0;this.cameraImpulse=0;this.resetReason=reason;this.projectionOffsetRad=0;this.projectionTargetCapRad=0;this.projectionLastAt=null;this.presentation=null;}
 update(now,calm){const e=this.current;if(!e){this.value=0;this.phase=0;this.cameraImpulse=0;return;}const elapsed=now-e.detectedPerformanceMs;const age=e.sourceEstimatedAgeMs+elapsed;
  if(!Number.isFinite(age)||!Number.isFinite(elapsed)||elapsed<0||e.sourceEstimatedAgeMs<0){this.cancel('invalid-source-age');return;}
  if(age<0){this.cancel('clock-order');return;}
  if(e.status==='pending'&&age>200){this.cancel('missed-draw-deadline');return;}
  if(age>=420){this.cancel('expired');return;}
  this.phase=Math.min(1,age/360);e.sourceEstimatedAgeAtLastUpdateMs=age;
  if(this.localResponse){
   if(!Number.isFinite(e.strength)||e.strength<0||e.strength>1){this.cancel('invalid-strength');return;}
   const duration=Math.min(260,420-e.sourceEstimatedAgeMs),rise=duration*80/260,fall=duration*180/260;
   if(elapsed>=duration){this.cancel('presentation-expired');return;}
   const dt=now-this.projectionLastAt;if(!Number.isFinite(dt)||dt<0){this.cancel('projection-clock-order');return;}
   const cap=(calm?.6:2)*DEG*e.strength,from=Math.min(cap,this.presentation?.fromRad??0),target=elapsed<rise?from+(cap-from)*smooth(elapsed/rise):cap*(1-smooth((elapsed-rise)/fall)),step=45*DEG*dt/1000;
   this.projectionOffsetRad=Math.max(0,Math.min(2*DEG,this.projectionOffsetRad+Math.max(-step,Math.min(step,target-this.projectionOffsetRad))));this.projectionTargetCapRad=cap;this.projectionLastAt=now;
   this.value=e.strength*(elapsed<160?Math.pow(1-elapsed/160,2):0)*(calm?.45:1);this.cameraImpulse=0;this.sampleEvent=e;return;
  }
  const envelope=age<30?age/30:age<65?1:Math.pow(Math.max(0,1-(age-65)/355),1.5);
  this.value=(.45+.55*e.strength)*Math.max(0,envelope)*(calm ? .45 : 1);this.cameraImpulse=0;this.sampleEvent=e;
 }
 submitted(now){const e=this.current;if(!e||this.sampleEvent!==e)return;if(this.localResponse&&this.projectionOffsetRad>0){if(e.firstProjectionDrawSubmittedPerformanceMs===null)e.firstProjectionDrawSubmittedPerformanceMs=now;if(this.projectionOffsetRad>e.maxProjectionOffsetRad){e.maxProjectionOffsetRad=this.projectionOffsetRad;e.maxProjectionSubmittedPerformanceMs=now;}}if(this.value<=0)return;const age=e.sourceEstimatedAgeAtLastUpdateMs;if(e.status==='pending'){e.status='submitted';e.firstDrawSubmittedPerformanceMs=now;e.firstSubmittedSourceEstimatedAgeMs=age;e.firstSubmittedAfterPlateau=age>65;}e.submittedSampleCount++;if(age>=30&&age<=65)e.submittedPlateauObserved=true;if(e.maxSubmittedPulse===null||this.value>e.maxSubmittedPulse){e.maxSubmittedPulse=this.value;e.maxSubmittedAtPerformanceMs=now;e.maxSubmittedSourceEstimatedAgeMs=age;e.maxSubmittedSourceEstimatedAgeAtSubmissionMs=e.sourceEstimatedAgeMs+(now-e.detectedPerformanceMs);}}
 diagnostics(){return {pulse:this.value,phase:this.phase,kind:this.current?.kind??null,envelopeDurationMs:this.localResponse?160:420,localResponse:this.localResponse,projectionOffsetRad:this.projectionOffsetRad,projectionTargetCapRad:this.projectionTargetCapRad,projectionSettlingAboveTargetCap:this.projectionOffsetRad>this.projectionTargetCapRad+1e-12,projectionRateCapDegreesPerSecond:45,cameraImpulse:0,cameraImpulseMode:'disabled-first-slice',resetReason:this.resetReason,trace:this.trace.map(e=>({...e})),scope:'CPU-submitted samples only, not GPU/display/heard peaks. Learned source-age envelope unchanged. Explicit local mode uses actual native strength, arrival160ms pulse and source-lifetime-bounded projection; actual projection slews<=45deg/s, global<=2deg, calm target<=.6deg with bounded settling. Stop/stale/reset/expiry are immediate safety resets. Receipt/detect/submission clocks remain browser monotonic.'};}
}
