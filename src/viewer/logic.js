const sets={};
async function unpack(key,expected){
 const id='bin-'+key;
 if(key!=='raw0'&&key!=='grid'&&document.readyState==='loading')await new Promise(ok=>document.addEventListener('DOMContentLoaded',ok,{once:true}));
 const chunk=$(id);
 if(!chunk)throw Error('文件不完整，请重新获取 HTML 文件');
 const bin=atob(chunk.textContent.trim()),a=new Uint8Array(bin.length);
 chunk.remove();
 for(let i=0;i<a.length;i++)a[i]=bin.charCodeAt(i);
 if(!window.DecompressionStream)throw Error('请使用支持本地解压的新版 Edge、Chrome 或 Safari 打开');
 const buffer=await new Response(new Blob([a]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
 if(buffer.byteLength!==expected)throw Error('数据不完整，请重新传输此 HTML 文件');
 return new Uint8Array(buffer);
}
// 分块还原原始坐标、RGB 与强度。WebGL 和兼容模式共用同一份点数据。
async function readPart(cloud,key,part,offset){
 const {parts,cm}=data[key],n=parts[part],rgb=(cm?6:12)*n;
 const p=await unpack(key+part,rgb+4*n);
 const {bytes,coord,heights}=cloud,bit=new Int32Array(bytes.buffer);
 for(let k=0;k<3;k++){
  let acc=0;
  for(let i=0,j=offset*4+k;i<n;i++,j+=4){
   const a=i+k*n,lo=p[a]|p[a+3*n]<<8;
   if(cm){
    acc=(acc+lo)<<16>>16;
    coord[j]=acc/100;
   }else{
    acc=(acc+(lo|p[a+6*n]<<16|p[a+9*n]<<24))|0;
    bit[j]=acc;
   }
  }
 }
 let r=0,g=0,b=0;
 for(let i=0,j=offset*16+12;i<n;i++,j+=16){
  heights[Math.round((coord[(j>>2)-1]-Z0)*100)]++;
  bytes[j]=(r+=p[rgb+i]);bytes[j+1]=(g+=p[rgb+n+i]);bytes[j+2]=(b+=p[rgb+n*2+i]);bytes[j+3]=p[rgb+n*3+i];
 }
}
function allocate(n,lod){
 const bytes=new Uint8Array(n*16);
 return {n,lod,bytes,coord:new Float32Array(bytes.buffer),heights:new Uint32Array(Math.round(100*(Z1-Z0))+1)}
}
async function decode(key){
 const n=data[key].parts[0],cloud=allocate(n,n);
 await readPart(cloud,key,0,0);
 return cloud
}
async function loadDetails(key,preview){
 const {parts,n}=data[key],cloud=allocate(n,preview.n);
 cloud.bytes.set(preview.bytes);cloud.heights.set(preview.heights);
 for(let part=1,off=preview.n;part<parts.length;part++){
  await readPart(cloud,key,part,off);off+=parts[part];
  if(active===preview)$('voxel').textContent='载入 '+Math.round(100*off/n)+'%';
 }
 sets[key]=cloud;
 if(active===preview){active=cloud;gpu.upload();refresh()}
}
async function mapData(){
 if(!data.grid){mask=new Uint8Array(1);return}
 // PGM 像素 0 为占用，254 为空闲。着色器使用反向掩码。
 const N=grid.w*grid.h,a=await unpack('grid',Math.ceil(N/8));
 mask=new Uint8Array(N);
 for(let i=0;i<N;i++)mask[i]=((a[i>>3]>>(i&7))&1)?0:255;
}
function gridAt(p){
 if(!data.grid)return "";
 const c=Math.floor((p[0]-grid.x)/Math.fround(grid.r)),r=grid.h-1-Math.floor((p[1]-grid.y)/Math.fround(grid.r));
 if(c<0||r<0||c>=grid.w||r>=grid.h)return '栅格外';
 return '列 '+c+' · 行 '+r+' · '+(mask[r*grid.w+c]?'占用':'空闲');
}
function fallback(){
 const c=screen3.getContext('2d',{alpha:false,willReadFrequently:true});
 $('outline').checked=false;$('outline').disabled=true;
 const sheet=document.createElement('canvas');sheet.width=grid.w;sheet.height=grid.h;
 const m=sheet.getContext('2d'),pic=m.createImageData(grid.w,grid.h);
 let mkey='';
 return {resize(){},upload(){},render(f){
  const w=dx,h=dy;
  c.setTransform(1,0,0,1,0,0);c.fillStyle=['#142632','#000','#eef4fa'][f.bg];c.fillRect(0,0,w,h);
  function project(x,y,z=0){
   let pt=toScreen([x,y,z],f);return [pt[0]*D,pt[1]*D]
  }
  if(state.grid&&f.map!==2&&f.front[2]>.05){
   c.strokeStyle=f.bg==2?'#d7dfe8':'#1e2a37';c.lineWidth=1;c.beginPath();
   const s=gridGap(f);
   for(let k=-36;k<=36;k++){
    let x=s*(k+Math.round(f.c[0]/s)),y=s*(k+Math.round(f.c[1]/s));
    c.moveTo(...project(x,f.c[1]-s*36));c.lineTo(...project(x,f.c[1]+s*36));
    c.moveTo(...project(f.c[0]-s*36,y));c.lineTo(...project(f.c[0]+s*36,y));
   }
   c.stroke();
  }
  if(f.map!==2){
   const img=c.getImageData(0,0,w,h),a=img.data,depth=new Float32Array(w*h);depth.fill(-1e5);
   const count=drawCount(),inc=motion()?Math.max(1,Math.ceil(count/380000)):1;
   const p=active.coord,b=active.bytes,rr=ramps[f.mode],px=f.px*D,x0=f.c[0],y0=f.c[1],z0=f.c[2];
   const amp=state.light/100,lo=state.z0-.0001,hi=state.z1+.0001;
   const [m0,m1]=colorLimits(),ss=Math.min(10,Math.ceil(pointSize()*D*Math.pow(inc,.28))),spot=sweepX(),width=span3[0]*.025;
   for(let i=0;i<count;i+=inc){
    const q=i*4,j=i*16;
    if(p[q+2]<lo||p[q+2]>hi)continue;
    const x=p[q]-x0,y=p[q+1]-y0,z=p[q+2]-z0;
    const X=Math.floor(w/2+(x*f.right[0]+y*f.right[1])*px-ss*.5);
    const Y=Math.floor(h/2-(x*f.up[0]+y*f.up[1]+z*f.up[2])*px-ss*.5);
    if(X<0||Y<0||X>=w-ss||Y>=h-ss)continue;
    const d=x*f.front[0]+y*f.front[1]+z*f.front[2],q0=f.mode===1?b:rr;
    const t=f.mode===1?j+12:4*Math.floor(255*clamp(f.mode===2?Math.sqrt(b[j+15]/149):(p[q+2]-m0)/(m1-m0),0,1));
    const pulse=state.scan?Math.max(0,1-Math.abs(x+x0-spot)/width):0;
    for(let v=Y;v<Y+ss;v++)for(let u=X;u<X+ss;u++){
     const index=v*w+u,addr=index*4;
     if(depth[index]>d)continue;
     depth[index]=d;
     a[addr]=q0[t]*amp+pulse*95;a[addr+1]=q0[t+1]*amp+pulse*200;a[addr+2]=q0[t+2]*amp+pulse*210;a[addr+3]=255;
    }
   }
   c.putImageData(img,0,0);
  }
  if(f.map&&Math.abs(f.front[2])>.02){
   let key=f.bg+'-'+f.map;
   if(mkey!==key){
    mkey=key;let a=pic.data;
    const ink=f.map===1?[250,147,54]:f.bg===2?[15,45,66]:[151,231,232];
    const paper=f.bg===2?[255,255,255]:[15,31,45];
    for(let j=0;j<mask.length;j++){
     let v=mask[j]?ink:paper;
     a[j*4]=v[0];a[j*4+1]=v[1];a[j*4+2]=v[2];a[j*4+3]=f.map==2?255:mask[j]?215:0;
    }
    m.putImageData(pic,0,0);
   }
   const left=grid.x,top=grid.y+grid.r*grid.h;
   let u=project(left,top),v=project(left+grid.r,top),q=project(left,top-grid.r);
   c.setTransform(v[0]-u[0],v[1]-u[1],q[0]-u[0],q[1]-u[1],...u);c.drawImage(sheet,0,0);
  }
 }};
}
function setDimensions(){
 W=Math.max(1,view.clientWidth);H=Math.max(1,view.clientHeight);
 D=Math.min(devicePixelRatio||1,2,Math.sqrt(5500000/(W*H)));
 dx=Math.max(1,Math.round(W*D));dy=Math.max(1,Math.round(H*D));
 for(const el of [screen3,note]){el.width=dx;el.height=dy}
 view.classList.toggle('narrow',W<805);view.classList.toggle('tiny',W<618);
 gpu?.resize();base=fit().scale;
 if(ready)redraw();
}
function fit(){
 const f=frame();
 let x0=Infinity,x1=-Infinity,y0=Infinity,y1=-Infinity;
 let p=active?.coord;
 const mapOnly=f.map===2;
 if(p&&!mapOnly){
  const step=4*Math.max(1,Math.floor(active.n/19000));
  let low=state.z0-.0001,high=state.z1+.0001;
  for(let i=0;i<p.length;i+=step){
   if(p[i+2]<low||p[i+2]>high)continue;
   let u=(f.right[0]*p[i]+f.right[1]*p[i+1]);
   let v=(f.up[0]*p[i]+f.up[1]*p[i+1]+f.up[2]*p[i+2]);
   x0=Math.min(x0,u);x1=Math.max(x1,u);y0=Math.min(y0,v);y1=Math.max(y1,v);
  }
 }
 if(!isFinite(x0)||f.map){
  for(let x of [grid.x,grid.x+grid.w*grid.r])for(let y of [grid.y,grid.y+grid.h*grid.r]){
   let u=dot(f.right,[x,y,0]),v=dot(f.up,[x,y,0]);
   x0=Math.min(x0,u);x1=Math.max(x1,u);y0=Math.min(y0,v);y1=Math.max(y1,v);
  }
 }
 const padX=.947,padY=embedded?.89:clamp((H-(H<440?86:129))/H,.65,.89);
 const scale=Math.min(padX*W/Math.max(1,x1-x0),padY*H/Math.max(1,y1-y0));
 let c=mapOnly?[grid.x+grid.r*grid.w/2,grid.y+grid.r*grid.h/2,0]:[origin[0],origin[1],(Math.max(data.extent[0][2],state.z0)+Math.min(data.extent[1][2],state.z1))/2];
 c=add(c,f.right,(x0+x1)/2-dot(c,f.right));
 c=add(c,f.up,(y0+y1)/2-dot(c,f.up)-(embedded?0:12)/scale);
 return {scale,c};
}
function setView(mode){
 if(state.layer==='only'&&mode!=='top')state.layer='both';
 const v=orient[mode];
 state.view=mode;state.yaw=v[0];state.pitch=v[1];state.zoom=1;
 if(mode!=='iso'){state.spin=false}
 const fitResult=fit();base=fitResult.scale;state.center=fitResult.c;
 refresh();
}
function selectButtons(group,key,selected){
 $(group).querySelectorAll('[data-'+key+']').forEach(b=>on(b,b.dataset[key]===selected))
}
function on(b,val){b.classList.toggle('on',val);b.setAttribute('aria-pressed',val?'true':'false')}
function inputProgress(k){
 const el=$(k);el.value=k==='size'?state.point:state.light;el.style.setProperty('--v',100*(el.value-el.min)/(el.max-el.min)+'%')
}
function icon(name){return '<svg aria-hidden="true"><use href="#i-'+name+'"/></svg>'}
all('[data-i]').forEach(b=>b.insertAdjacentHTML('afterbegin',icon(b.dataset.i)));
function swap(id,name){$(id).querySelector('use').setAttribute('href','#i-'+name)}
function chart(){
 const el=$('bars'),w=el.clientWidth,h=el.clientHeight;
 if(!w||!h||!active)return;
 el.width=w*2;el.height=h*2;let c=el.getContext('2d');c.scale(2,2);
 const bins=new Float32Array(Math.floor((w-10)/3));
 let a=active.heights;
 for(let k=0;k<a.length;k++){
  bins[Math.floor(k/a.length*bins.length)]+=a[k];
 }
 const max=Math.max(...bins);
 for(let k=0;k<bins.length;k++){
  let t=(k+.5)/bins.length;
  let z=Z0+(Z1-Z0)*t;
  c.fillStyle=(z>=state.z0&&z<=state.z1)?'#47b7a4':'#3b4a5c';
  const v=h*Math.pow(bins[k]/max,.5);
  c.fillRect(5+3*k,h-v,2,v);
 }
 const x=z=>6+(w-12)*(z-Z0)/(Z1-Z0);
 let left=x(state.z0),right=x(state.z1);
 $('cutLine').style.background='linear-gradient(to right,#354554 '+left+'px,#4ce1c0 '+left+'px '+right+'px,#354554 '+right+'px)';
}
function updateHeight(){
 const a=$('low'),b=$('high');
 for(let x of [a,b]){x.min=Z0;x.max=Z1}
 a.value=state.z0;b.value=state.z1;
 a.style.zIndex=state.z0>(Z0+Z1)*.5?2:0;
 $('zLabel').textContent=state.z0.toFixed(2)+' ~ '+state.z1.toFixed(2)+' m';
 selectButtons('cuts','cut',state.cut);
 let n=0,l=active.heights;
 for(let i=Math.round((state.z0-Z0)*100);i<=Math.round((state.z1-Z0)*100);i++)n+=l[i]||0;
 $('count').textContent=state.layer==='only'?fmt(grid.occ)+' 个占用格':state.source==='raw'&&active.n<data.original?'正在载入 '+fmt(data.original)+' 个原始点':fmt(n)+(n===active.n?' 个点':' 点在当前高度范围');
 $('count').title='当前高度范围内的点数';
 chart();
}
function refresh(){
 if(!ready)return;
 selectButtons('sources','source',state.source);selectButtons('colors','color',state.color);
 selectButtons('maps','layer',state.layer);selectButtons('bg','bg',state.bg);selectButtons('views','view',state.view);
 const raw=state.source==='raw',solo=state.layer==='only';
 $('gridInfo').textContent=grid.w+' × '+grid.h+' · '+Math.round(grid.r*100)+' cm';
 $('sceneType').textContent=solo?'优化栅格':state.color==='rgb'?(indoor&&state.cut==='trim'?'融合真彩 · 去顶':'融合真彩'):state.color==='intensity'?'反射强度':'高程';
 $('filename').textContent=solo?grid.file:raw?data.file:data.locFile;
 $('voxel').textContent=active.n!==data[state.source].n?'载入细节中':'全部实测点';
 $('pointText').textContent=raw?'原云 '+fmt(data.original)+' 点 · XYZ / RGB'+(data.raw.intensity?' / 强度':''):'定位云 '+fmt(data.loc.n)+' 点';
 $('span').textContent=data.grid?(grid.r*grid.w).toFixed(1)+' × '+(grid.r*grid.h).toFixed(1)+' m 栅格':'实测点云';
 $('sources').hidden=!data.loc;
 $('maps').hidden=$('gridTitle').hidden=!data.grid;
 document.querySelector('[data-color="intensity"]').disabled=!data[state.source].intensity||solo;
 $('trim').textContent=indoor?'去顶':'低层';
 $('trim').title=indoor?'保留 Z ≤ '+data.cut+' m':'保留 Z ≤ 3 m';
 $('slice').textContent=indoor?'水平切片':'高处';
 $('slice').title=indoor?'保留 Z = 0.80 ~ 1.80 m':'保留 Z ≥ 3 m';
 $('pgmNote').hidden=state.layer==='none';
 $('pgmNote').textContent=solo?'按 YAML 原点和分辨率显示优化图。':'橙色为 PGM 占用格，投影在 Z = 0 平面。';
 $('grid').checked=state.grid;$('outline').checked=state.outline&&!software;
 view.classList.toggle('white',state.bg==='white');
 for(let k of ['size','light']){
  inputProgress(k);
  $(k+'Text').textContent=k==='size'?state.point.toFixed(1)+' px':state.light+'%';
 }

 on($('play'),state.spin);on($('scan'),state.scan);on($('ruler'),state.measure);
 swap('play',state.spin?'pause':'play');
 $('play').title=state.spin?'暂停环绕 (空格)':'自动环绕 (空格)';
 $('ruler').title=state.measure?'结束测距 (M)':'两点测距 (M)';
 screen3.classList.toggle('measuring',state.measure);
 $('scan').disabled=solo;$('grid').disabled=solo;$('outline').disabled=!!software||solo;
 for(let el of all('#sources button,#colors button:not([data-color="intensity"]),#cuts button,#hist input,#size,#light'))el.disabled=solo;
 updateHeight();legend();redraw();
}
function legend(){
 let mode=state.color,limits=colorLimits(),solo=state.layer==='only';
 $('colorKey').hidden=mode==='rgb'&&!solo;
 $('gradient').className=mode;
 $('gradient').style.background=solo?(state.bg==='white'?'linear-gradient(90deg,#fff 0 50%,#172e40 50%)':'linear-gradient(90deg,#182532 0 50%,#9aecec 50%)'):'';
 $('keyName').textContent=solo?'优化栅格':mode==='intensity'?'反射强度':mode==='ice'?'蓝色高程  /  m':'高程 Z  /  m';
 $('keyLo').textContent=solo?'空闲':mode==='intensity'?0:limits[0].toFixed(1);
 $('keyHi').textContent=solo?'占用':mode==='intensity'?149:limits[1].toFixed(1);
}
let queued=false,stamp=0,visible=true;
function redraw(){
 if(!ready||queued||document.hidden||!visible)return;
 queued=true;requestAnimationFrame(paint);
}
function paint(now){
 queued=false;
 if(!ready||!visible)return;
 if((state.spin||state.scan)&&!hovering&&now-stamp<30){redraw();return}
 const dt=clamp((now-stamp)/1000,0,.09);stamp=now;
 if(!hovering&&!$('dialog').open){
  if(state.spin){
   state.yaw=(state.yaw+dt*6.5)%360;
   if(state.zoom===1){
    const v=fit(),a=1-Math.exp(-dt*3.5);
    base+=(v.scale-base)*a;state.center=add(state.center,add(v.c,state.center,-1),a);
   }
  }
  if(state.scan)scanPos=(scanPos+dt/7)%1;
 }
 render();
 if((state.spin||state.scan)&&!$('dialog').open)redraw();
}
function render(){
 const f=frame();gpu.render(f);overlays(f);
}
function overlays(f){
 $('zoomValue').textContent=state.zoom.toFixed(1)+'×';
 const scale=nice((W<805?72:90)/f.px);
 $('scaleBox').firstElementChild.style.width=scale*f.px+'px';
 $('scaleBox').lastElementChild.textContent=+(scale.toPrecision(3))+' m';
 const axis=$('axis'),a=axis.getContext('2d');a.clearRect(0,0,208,184);
 a.save();a.scale(2,2);a.translate(52,46);
 const labels=['X','Y','Z'],colors=f.bg===2?['#c63536','#008773','#155bc3']:['#ff7683','#54dfb3','#70a8ff'];
 a.lineCap='round';a.textAlign='center';a.textBaseline='middle';a.font='bold 11px '+ 'Arial';
 if(f.map!==2)for(const k of [0,1,2].sort((u,v)=>f.front[u]-f.front[v])){
  let x=f.right[k],y=-f.up[k],l=Math.hypot(x,y);
  if(l<.18)continue;
  a.strokeStyle=a.fillStyle=colors[k];a.lineWidth=1.7;
  a.beginPath();a.moveTo(0,0);a.lineTo(x*28,y*28);a.stroke();
  a.beginPath();a.arc(x*28,y*28,2.6,0,Math.PI*2);a.fill();
  a.fillText(labels[k],x*(28+10/l),y*(28+10/l));
 }
 if(f.map!==2){a.fillStyle=f.bg===2?'#455771':'#c1d3eb';a.beginPath();a.arc(0,0,3,0,Math.PI*2);a.fill()}
 a.restore();
 ctx.setTransform(D,0,0,D,0,0);ctx.clearRect(0,0,W,H);
 if(marks.length){
  let pts=marks.map(o=>toScreen(o.p,f));
  ctx.strokeStyle=f.bg===2?'#a44400':'#ffdf78';ctx.fillStyle=ctx.strokeStyle;ctx.lineWidth=2;
  if(pts.length===2){ctx.beginPath();ctx.moveTo(...pts[0].slice(0,2));ctx.lineTo(...pts[1].slice(0,2));ctx.stroke()}
  for(const [x,y] of pts){
   ctx.beginPath();ctx.arc(x,y,8,0,Math.PI*2);ctx.stroke();ctx.beginPath();ctx.arc(x,y,3,0,Math.PI*2);ctx.fill()
  }
 }
}
