// Audio-agnostic, build-once CPU geometry. No renderer, scheduler or capture lifecycle.
export const PERIOD=512;
export const INSTANCE_STRIDE=9;
export const VALLEY_TOWN=Object.freeze({clusters:5,rows:3,zStart:25,rowStep:26,bankOffset:6,laneX:43,laneStep:20,roadX:28}); // x, baseY, z, width, depth, height, tint, kind, groundUpper
export const ENVIRONMENTS=Object.freeze([
 Object.freeze({id:'valley',label:'עמק ירוק',sky:[.18,.45,.65],ground:[.12,.34,.10],waterLevel:0,atmosphere:'daylight-river'}),
 Object.freeze({id:'night-city',label:'עיר לילה',sky:[.015,.025,.08],ground:[.07,.085,.12],waterLevel:null,atmosphere:'night-urban'}),
 Object.freeze({id:'coast',label:'חוף בשקיעה',sky:[.65,.26,.19],ground:[.43,.34,.19],waterLevel:0,atmosphere:'sunset-sea'})
]);
function check(id){if(!ENVIRONMENTS.some(e=>e.id===id))throw Error('Unknown environment');}
const smooth=(a,b,x)=>{const t=Math.max(0,Math.min(1,(x-a)/(b-a)));return t*t*(3-2*t);};
export function heightAt(id,x,z){check(id);if(!Number.isFinite(x)||!Number.isFinite(z))throw Error('Nonfinite coordinate');const a=2*Math.PI*((z%PERIOD+PERIOD)%PERIOD)/PERIOD;
 if(id==='valley'){const river=9*Math.sin(a)+3*Math.sin(3*a),delta=x-river,d=Math.abs(delta),side=delta<0?-1:1,rise=smooth(18,72,d),ridge=(center,width)=>Math.max(0,1-Math.abs((d-center)/width));return Math.max(0,2-3*Math.exp(-((delta/6)**2))+rise*(8+48*ridge(110+16*Math.sin(a)+8*Math.sin(3*a),40)+80*ridge(210+22*Math.sin(2*a+side*.5),60)+104*ridge(315+18*Math.sin(3*a+side),65)));}
 if(id==='night-city')return 2+.7*Math.sin(x*.025)*Math.sin(2*a)+10*smooth(110,220,Math.abs(x));
 const shore=20+24*Math.sin(a)+8*Math.sin(3*a),d=x-shore,cliff=34*smooth(-8,10,d),inland=6*Math.sin(x*.03+Math.sin(2*a))*smooth(15,50,d);
 const island=(cx,phase,radius,h)=>h*Math.exp(-(((x-cx)/radius)**2)-(Math.sin((a-phase)/2)*PERIOD/(Math.PI*radius))**2);
 return Math.max(0,-7+cliff+inland+island(-95,1.7,26,24)+island(-155,4.4,21,20));
}
export function normalAt(id,x,z){const e=.2,dx=heightAt(id,x-e,z)-heightAt(id,x+e,z),dz=heightAt(id,x,z-e)-heightAt(id,x,z+e),len=Math.hypot(dx,2*e,dz);return [dx/len,2*e/len,dz/len];}
// Valley analytic Lipschitz bound5, derived from declared ridge parameters, not sampled maximum:
// |river_z|<=18a', a'=2pi/512. Base gradient<=.4393.
// Gate18..72 contains only ridge1 (value<=.65): gate contribution<=39.2*(1.5/54)*sqrt(1+(18a')^2),
// ridge1 contribution<=48/40*sqrt(1+(58a')^2), total withbase<3.03.
// Beyond72 gate=1; ridge1 supportends174<ridge3 supportstarts232, so atmost adjacentpair.
// Largest pair <=80/60*sqrt(1+(62a')^2)+104/65*sqrt(1+(72a')^2); +base<4.26<5.
// Sign change at river has zero gate. Clamp/cusps preserve Lipschitz bound. Night/coast retain original8.
export const VALLEY_SLOPE_BOUND=5;
export function footprintEnvelope(id,x,z,width,depth){if(!(width>0&&depth>0&&width<=20&&depth<=20))throw Error('Footprint out of bounds');let low=Infinity,high=-Infinity;for(let j=0;j<=8;j++)for(let i=0;i<=8;i++){const h=heightAt(id,x-width/2+width*i/8,z-depth/2+depth*j/8);low=Math.min(low,h);high=Math.max(high,h);}const margin=(id==='valley'?VALLEY_SLOPE_BOUND:8)*Math.hypot(width/16,depth/16)+.05;low-=margin;high+=margin;
 // Also enclose all triangle vertices around the footprint for BOTH existing grid resolutions.
 // Rendered ground is a convex combination of these heights, not merely analytic corner samples.
 if(id==='valley')for(const n of [128,192]){const x0=Math.max(0,Math.floor((x-width/2+360)*n/720)),x1=Math.min(n,Math.ceil((x+width/2+360)*n/720)),z0=Math.floor((z-depth/2)*n/PERIOD),z1=Math.ceil((z+depth/2)*n/PERIOD);for(let j=z0;j<=z1;j++)for(let i=x0;i<=x1;i++){const h=heightAt(id,(i/n-.5)*720,j*PERIOD/n);low=Math.min(low,h-.05);high=Math.max(high,h+.05);}}
 return {lower:low,upper:high};}
function mesh(positions,indices){const p=new Float32Array(positions),ix=new Uint16Array(indices),n=new Float32Array(p.length);for(let i=0;i<ix.length;i+=3){const a=ix[i]*3,b=ix[i+1]*3,c=ix[i+2]*3,ux=p[b]-p[a],uy=p[b+1]-p[a+1],uz=p[b+2]-p[a+2],vx=p[c]-p[a],vy=p[c+1]-p[a+1],vz=p[c+2]-p[a+2],nx=uy*vz-uz*vy,ny=uz*vx-ux*vz,nz=ux*vy-uy*vx;for(const k of [a,b,c]){n[k]+=nx;n[k+1]+=ny;n[k+2]+=nz;}}for(let i=0;i<n.length;i+=3){const len=Math.hypot(n[i],n[i+1],n[i+2]);if(len){n[i]/=len;n[i+1]/=len;n[i+2]/=len;}}return {positions:p,normals:n,indices:ix};}
function solids(){const corners=[[-.5,0,-.5],[.5,0,-.5],[.5,0,.5],[-.5,0,.5],[-.5,1,-.5],[.5,1,-.5],[.5,1,.5],[-.5,1,.5]],positions=[],indices=[];for(const face of [[0,1,2,3],[4,7,6,5],[0,4,5,1],[1,5,6,2],[2,6,7,3],[3,7,4,0]]){const base=positions.length/3;for(const index of face)positions.push(...corners[index]);indices.push(base,base+1,base+2,base,base+2,base+3);}return mesh(positions,indices);}
function rocks(){return mesh([0,1,0,-.5,.42,0,0,.42,-.5,.5,.42,0,0,.42,.5,0,0,0],[0,2,1,0,3,2,0,4,3,0,1,4,5,1,2,5,2,3,5,3,4,5,4,1]);}
export function createEnvironment(id,{flight=false}={}){check(id);const nx=flight?128:192,nz=flight?128:192,positions=new Float32Array((nx+1)*(nz+1)*3),normals=new Float32Array(positions.length),indices=new Uint16Array(nx*nz*6);let p=0;
 for(let z=0;z<=nz;z++)for(let x=0;x<=nx;x++){const px=(x/nx-.5)*720,pz=z/nz*PERIOD;positions.set([px,heightAt(id,px,pz),pz],p);normals.set(normalAt(id,px,pz),p);p+=3;}
 let q=0;for(let z=0;z<nz;z++)for(let x=0;x<nx;x++){const a=z*(nx+1)+x;indices.set([a,a+nx+1,a+1,a+1,a+nx+1,a+nx+2],q);q+=6;}
 const structures=[],stones=[];const add=(target,x,z,width,depth,h,tint,kind)=>{const e=footprintEnvelope(id,x,z,width,depth);target.push(x,e.lower,z,width,depth,e.upper+h-e.lower,tint,kind,e.upper);};
 if(id==='valley'){
  const t=VALLEY_TOWN,lanes=flight?1:2,families=[[[0,0,8,12,9],[-5.5,4,8,6,5]],[[0,0,13,6,5],[0,5.5,6,9,14]],[[1,0,6,13,11],[-4,3,6,9,7]]];
  for(let cluster=0;cluster<t.clusters;cluster++)for(let bank=0;bank<2;bank++)for(let row=0;row<t.rows;row++)for(let lane=0;lane<lanes;lane++){
   const side=bank?-1:1,family=(cluster+row+bank+lane)%families.length,originZ=t.zStart+cluster*PERIOD/t.clusters+row*t.rowStep+bank*t.bankOffset;
   const parts=families[family].map(([dx,dz,width,depth,h])=>{const x=side*(t.laneX+lane*t.laneStep+dx),z=originZ+dz;return {x,z,width,depth,h,footing:footprintEnvelope(id,x,z,width,depth)};});
   const roofDatum=Math.max(...parts.map(p=>p.footing.upper));for(let part=0;part<parts.length;part++){const p=parts[part],e=p.footing,tint=(family+.5)/3+part*.06;structures.push(p.x,e.lower,p.z,p.width,p.depth,roofDatum+p.h-e.lower,tint,0,e.upper);}
  }
 }
 if(id==='night-city')for(let z=0;z<24;z+=flight?2:1)for(let x=0;x<10;x++){if(flight&&z===22&&x===9)continue;const side=x<5?-1:1;add(structures,side*(29+(x%5)*15),z*PERIOD/24,7+(z+x)%4,8+(z*3+x)%4,12+(z*11+x*7)%42,((z*7+x*13)%29)/28,1);}
 if(id==='coast')for(let z=0;z<24;z+=flight?2:1){const pz=z*PERIOD/24;for(let x=0;x<4;x++)add(stones,-50-x*27+12*Math.sin(z),pz,9+(z+x)%7,8+(z*3+x)%7,8+(z*7+x)%18,((z+x)%11)/10,2);if(z%2===0)add(structures,160+8*Math.sin(z),pz,6,7,4+z%4,.6,0);}
 const terrain={positions,normals,indices},solidMesh=solids(),rockMesh=rocks(),instances={structures:new Float32Array(structures),rocks:new Float32Array(stones)};
 const all=[positions,normals,indices,solidMesh.positions,solidMesh.normals,solidMesh.indices,rockMesh.positions,rockMesh.normals,rockMesh.indices,instances.structures,instances.rocks];
 const structureCount=structures.length/INSTANCE_STRIDE,rockCount=stones.length/INSTANCE_STRIDE;
 const resources={bytes:all.reduce((n,a)=>n+a.byteLength,0),instances:structureCount+rockCount,terrainTriangles:indices.length/3,drawnTriangles:indices.length/3+structureCount*solidMesh.indices.length/3+rockCount*rockMesh.indices.length/3,proposedDrawCalls:1+(structureCount?1:0)+(rockCount?1:0)+1,drawCallScope:'terrain + each nonempty instanced solid type + future sky; not an observed renderer or FPS claim',bufferCount:all.length};
 if(resources.bytes>16*1024*1024||resources.instances>240||resources.drawnTriangles>90000||resources.proposedDrawCalls>4)throw Error('Environment exceeds proposed budget');
 return {id,period:PERIOD,bounds:{minX:-360,maxX:360,minZ:0,maxZ:PERIOD},grid:{nx,nz},descriptor:ENVIRONMENTS.find(e=>e.id===id),terrain,solidMesh,rockMesh,instances,instanceStride:INSTANCE_STRIDE,resources};
}

export function meshHeightAt(environment,x,z){const {nx,nz}=environment.grid,gx=Math.max(0,Math.min(nx-1e-8,(x+360)/720*nx)),gz=((z%PERIOD+PERIOD)%PERIOD)/PERIOD*nz,ix=Math.floor(gx),iz=Math.floor(gz),fx=gx-ix,fz=gz-iz;const h=(dx,dz)=>environment.terrain.positions[((iz+dz)*(nx+1)+ix+dx)*3+1],a=h(0,0),b=h(1,0),c=h(0,1),d=h(1,1);return fx+fz<=1?a+(b-a)*fx+(c-a)*fz:d+(c-d)*(1-fx)+(b-d)*(1-fz);}
export function corridorX(id,z){const a=z*2*Math.PI/PERIOD;return id==='coast'?70:Math.sin(a)*9;}

// Exactly three constructor-time builds. Typed arrays are exclusively renderer-owned,
// read-only by convention (JS cannot freeze nonempty typed arrays); no buffer mutation API.
export function prepareEnvironmentPresets(){const started=performance.now(),presets={};let buildCalls=0,typedArrayBytes=0;for(const {id} of ENVIRONMENTS){buildCalls++;const data=createEnvironment(id,{flight:true});typedArrayBytes+=data.resources.bytes;for(const key of ['terrain','solidMesh','rockMesh','instances','resources','bounds','grid'])Object.freeze(data[key]);presets[id]=Object.freeze(data);}if(typedArrayBytes>4*1024*1024)throw Error('CPU preset capacity exceeded');return {presets:Object.freeze(presets),stats:Object.freeze({buildCalls,presetCount:3,cpuTypedArrayBytes:typedArrayBytes,preparationMs:performance.now()-started,scope:'Constructor-time CPU preparation; bytes count typed arrays only, not JS object/driver memory'})};}

// One opt-in through-building atrium; dimensions are shared by mesh, path and checks.
export const CITY_ATRIUM=Object.freeze({instance:65,admission:400,entrySeconds:6,speed:3,release:216,exitSeconds:6,streetX:18,centerX:29,bendInStart:290,bendInEnd:266,bendOutStart:246,bendOutEnd:222,openingLeft:26.25,openingRight:31.75,openingBottom:26,openingTop:32});
export function atriumEase(t){const u=Math.max(0,Math.min(1,t));return u*u*u*(10+u*(-15+6*u));}
export function atriumPath(station){const p=CITY_ATRIUM;if(station>=p.bendInStart||station<=p.bendOutEnd)return {x:p.streetX,derivative:0};if(station<=p.bendInEnd&&station>=p.bendOutStart)return {x:p.centerX,derivative:0};const entering=station>p.bendInEnd,u=(entering?p.bendInStart-station:p.bendOutStart-station)/24,q=atriumEase(u),dq=30*u*u*(1-u)*(1-u);return {x:entering?p.streetX+11*q:p.centerX-11*q,derivative:(entering?-1:1)*11/24*dq};}
export function createCityAtrium(environment){
 if(environment.id!=='night-city'||environment.grid.nx!==128||environment.grid.nz!==128)throw Error('Atrium requires exact flight city');
 const a=environment.instances.structures,p=CITY_ATRIUM,instance=a.slice(p.instance*9,(p.instance+1)*9),[x,base,z,width,depth,height]=instance;
 if(x!==29||z!==256||width!==8||depth!==9||a.length!==119*9)throw Error('Atrium layout mismatch');
 const terrain=environment.terrain.positions,nx=environment.grid.nx,nz=environment.grid.nz;
 const ix0=Math.floor((x-width/2+360)*nx/720),ix1=Math.ceil((x+width/2+360)*nx/720),iz0=Math.floor((z-depth/2)*nz/512),iz1=Math.ceil((z+depth/2)*nz/512);
 let groundMin=Infinity,groundMax=-Infinity;for(let j=iz0;j<=iz1;j++)for(let i=ix0;i<=ix1;i++){const h=terrain[(j*(nx+1)+i)*3+1];groundMin=Math.min(groundMin,h);groundMax=Math.max(groundMax,h);}
 const opening={left:p.openingLeft,right:p.openingRight,bottom:p.openingBottom,top:p.openingTop},safeY=(groundMin+groundMax)/2+27;
 if(![groundMin,groundMax,safeY,...Object.values(opening)].every(Number.isFinite)||opening.bottom<=base||opening.top>=base+height)throw Error('Atrium vertical bounds');
 const l=(opening.left-x)/width,r=(opening.right-x)/width,b=(opening.bottom-base)/height,t=(opening.top-base)/height,positions=[],indices=[],surfaceKinds=[];
 const quad=(v,n,surfaceKind=0)=>{const u=v[1].map((x,i)=>x-v[0][i]),w=v[2].map((x,i)=>x-v[0][i]),cross=[u[1]*w[2]-u[2]*w[1],u[2]*w[0]-u[0]*w[2],u[0]*w[1]-u[1]*w[0]];if(cross.reduce((sum,x,i)=>sum+x*n[i],0)<0)v=[v[0],v[3],v[2],v[1]];const at=positions.length/3;v.forEach(v=>positions.push(...v));surfaceKinds.push(surfaceKind,surfaceKind,surfaceKind,surfaceKind);indices.push(at,at+1,at+2,at,at+2,at+3);};
 const face=(x0,x1,y0,y1,z,n)=>quad([[x0,y0,z],[x1,y0,z],[x1,y1,z],[x0,y1,z]],n);
 for(const z of[-.5,.5]){const n=[0,0,Math.sign(z)];face(-.5,l,0,1,z,n);face(r,.5,0,1,z,n);face(l,r,0,b,z,n);face(l,r,t,1,z,n);}
 const across=(x0,y0,x1,y1,n,surfaceKind=0)=>quad([[x0,y0,-.5],[x1,y1,-.5],[x1,y1,.5],[x0,y0,.5]],n,surfaceKind);
 across(-.5,0,.5,0,[0,-1,0]);across(.5,1,-.5,1,[0,1,0]);across(-.5,1,-.5,0,[-1,0,0]);across(.5,0,.5,1,[1,0,0]);
 across(l,b,l,t,[1,0,0],1);across(r,t,r,b,[-1,0,0],1);across(r,b,l,b,[0,1,0],1);across(l,t,r,t,[0,-1,0],1);
 const portalMesh={...mesh(positions,indices),surfaceKinds:new Float32Array(surfaceKinds)},structures=new Float32Array(a.length-9);structures.set(a.subarray(0,p.instance*9));structures.set(a.subarray((p.instance+1)*9),p.instance*9);
 const cpuBytes=structures.byteLength+instance.byteLength+portalMesh.positions.byteLength+portalMesh.normals.byteLength+portalMesh.indices.byteLength+portalMesh.surfaceKinds.byteLength;
 return {portalMesh,structures,instance,opening,safeY,groundMin,groundMax,cpuBytes};
}
