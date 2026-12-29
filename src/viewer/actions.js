let toastTimer=0;
function toast(msg,ttl=2400){
 clearTimeout(toastTimer);
 $('hint').textContent=msg;$('hint').hidden=!msg;
 if(ttl)toastTimer=setTimeout(()=>$('hint').hidden=true,ttl);
}
function clearPoints(){marks=[];$('readout').hidden=true;redraw()}
function pointAt(x,y,f){
 if(f.map===2)return {p:planePoint(x,y,0,f),pgm:true};
 let best=0,score=1e9,hit;
 const s=f.px,u=f.right,v=f.up,w=f.front;
 const atX=(x-W*.5)/s+dot(u,f.c),atY=(H*.5-y)/s+dot(v,f.c);
 const lo=state.z0-.0001,hi=state.z1+.0001;
 const minD=pointSize()*.5+1.1,limit=(minD+9)/s;
 for(const block of active.blocks)for(let i=0;i<block.coord.length;i+=4){
  const p=block.coord;
  if(p[i+2]<lo||p[i+2]>hi)continue;
  let dx=p[i]*u[0]+p[i+1]*u[1]-atX;
  if(Math.abs(dx)>limit)continue;
  let dy=p[i]*v[0]+p[i+1]*v[1]+p[i+2]*v[2]-atY;
  if(Math.abs(dy)>limit)continue;
  const dist=Math.sqrt(dx*dx+dy*dy)*s;
  if(dist>minD+9)continue;
  const z=(p[i]*w[0]+p[i+1]*w[1]+p[i+2]*w[2]);
  const q=Math.max(0,dist-minD)*4-z/far;
  if(q<score){score=q;hit=block;best=i}
 }
 if(!hit)return null;
 const {coord:p,bytes}=hit;
 return {p:[p[best],p[best+1],p[best+2]],rgb:Array.from(bytes.subarray(best*4+12,best*4+15)),intensity:bytes[best*4+15]};
}
function inspect(x,y,focus=false){
 const hit=pointAt(x,y,frame());
 if(!hit){clearPoints();toast('附近未选中点，请靠近点云点击');return}
 state.spin=false;refresh();
 if(focus){
  clearPoints();state.center=hit.p;state.zoom=clamp(state.zoom*2,0.2,60);redraw();return
 }
 toast('');
 if(state.measure){
  if(marks.length!==1)marks=[];
  marks.push(hit)
 }else marks=[hit];
 let text='';
 if(marks.length===2){
  const v=add(marks[1].p,marks[0].p,-1);
  text='直线 '+Math.hypot(...v).toFixed(3)+' m · 水平 '+Math.hypot(v[0],v[1]).toFixed(3)+' m · 高差 '+Math.abs(v[2]).toFixed(3)+' m'
 }else{
  text=hit.p.map((t,i)=>'XYZ'[i]+' '+t.toFixed(2)).join('  ')+' m';
  if(!hit.pgm)text+=' · RGB '+hit.rgb.join(', ')+(data[state.source].intensity?' · 强度 '+hit.intensity:'');
  text+='\n'+gridAt(hit.p)+(state.measure?'  ·  请选择第二点':'');
 }
 $('readValue').textContent=text;$('readout').hidden=false;redraw();
}
function measure(){
 state.measure=!state.measure;state.spin=false;clearPoints();
 toast(state.measure?'选择起点和终点，估算直线距离':'已退出测距');refresh()
}
function stopSpin(){
 if(!state.spin)return;
 state.spin=false;on($('play'),false);swap('play','play');$('play').title='自动环绕 (空格)';
}
function spin(){
 if(state.spin){stopSpin();redraw();return}
 if(state.layer==='only')state.layer='both';
 if(Math.abs(state.pitch)>83||Math.abs(state.pitch)<10)setView('iso');
 state.view='free';state.measure=false;state.spin=true;clearPoints();refresh()
}
function toggleScan(){if(state.layer!=='only'){state.scan=!state.scan;scanPos=.03;refresh()}}
function zoom(factor,x=W/2,y=H/2){
 moving();
 let f=frame();state.zoom=clamp(state.zoom*factor,.15,65);
 const delta=1/f.px-1/(base*state.zoom);
 state.center=add(add(f.c,f.right,(x-W*.5)*delta),f.up,(H*.5-y)*delta);
 redraw()
}
function pan(x,y){
 if(state.layer!=='only')state.view='free';
 const f=frame();state.center=add(add(f.c,f.right,-x/f.px),f.up,y/f.px);redraw();
}
function changeLayer(v){
 clearPoints();
 if(state.layer==='only'&&v!=='only')state.view='top';
 state.layer=v;
 if(v==='only'){state.scan=false;setView('top');return}
 if(v==='both'&&state.pitch<12)setView('iso');else refresh();
}
function preset(cut){
 state.cut=cut;state.z0=cut==='slice'?(indoor?.8:3):Z0;
 state.z1=cut==='slice'&&indoor?1.8:cut==='trim'?(indoor?data.cut:3):Z1;
 state.z0=clamp(state.z0,Z0,Z1-.01);state.z1=clamp(state.z1,state.z0+.01,Z1);
 clearPoints();refresh()
}
let histPointer=null;
function setCut(which,z){
 if(which==='low')state.z0=clamp(z,Z0,state.z1-.01);
 else state.z1=clamp(z,state.z0+.01,Z1);
 state.cut='custom';clearPoints();refresh()
}
function histX(e){
 const p=$('hist').getBoundingClientRect();return Math.round(100*(Z0+(Z1-Z0)*clamp((e.clientX-p.left-6)/(p.width-12),0,1)))/100;
}
function pointers(){
 let pointers=new Map(),down=null,lastTap=null;
 const set=e=>{const b=screen3.getBoundingClientRect();pointers.set(e.pointerId,[e.clientX-b.left,e.clientY-b.top])};
 const sample=()=>{
  const [a,b]=[...pointers.values()];if(!a)return null;
  return b?[(a[0]+b[0])/2,(a[1]+b[1])/2,Math.hypot(b[0]-a[0],b[1]-a[1])]:[a[0],a[1],0]
 };
 screen3.addEventListener('contextmenu',e=>e.preventDefault());
 screen3.addEventListener('wheel',e=>{
  if(!ready)return;e.preventDefault();
  const r=screen3.getBoundingClientRect();zoom(Math.exp(clamp(-e.deltaY*(e.deltaMode===1?.032:.0012),-.8,.8)),e.clientX-r.left,e.clientY-r.top)
 },{passive:false});
 screen3.addEventListener('pointerdown',e=>{
  if(!ready)return;
  e.preventDefault();screen3.setPointerCapture(e.pointerId);set(e);
  hovering=true;screen3.classList.add('dragging');
  const [x,y]=sample();down={x,y,mode:e.button!==0||e.shiftKey||state.layer==='only',moved:pointers.size>1,click:e.button===0};
 });
 screen3.addEventListener('pointermove',e=>{
  if(!down||!pointers.has(e.pointerId))return;
  let prev=sample();set(e);
  const [x,y,d]=sample(),X=x-prev[0],Y=y-prev[1];
  if(!down.moved&&Math.hypot(x-down.x,y-down.y)<3)return;
  down.moved=true;stopSpin();
  if(d>0&&prev[2]>0){pan(X,Y);zoom(d/prev[2],x,y)}
  else if(down.mode)pan(X,Y);
  else {
   state.yaw=(state.yaw-X*.34)%360;state.pitch=clamp(state.pitch+Y*.31,-85,90);
   state.view='free';selectButtons('views','view','');redraw()
  }
 });
 function end(e){
  if(!pointers.has(e.pointerId))return;
  const [x,y]=pointers.get(e.pointerId);
  pointers.delete(e.pointerId);
  if(pointers.size)return;
  hovering=false;screen3.classList.remove('dragging');
  if(down&&down.click&&!down.moved&&e.type==='pointerup'){
   let twice=lastTap&&time()-lastTap[2]<350&&Math.hypot(x-lastTap[0],y-lastTap[1])<8&&!state.measure;
   lastTap=twice?null:[x,y,time()];inspect(x,y,twice)
  }
  down=null;redraw()
 }
 for(const k of ['pointerup','pointercancel','lostpointercapture'])screen3.addEventListener(k,end);
}
async function getCloud(name){
 if(sets[name])return sets[name];
 const cloud=sets[name]=await decode(name);
 if(data[name].parts.length>1)loadDetails(name,cloud).catch(failed);
 return cloud
}
async function switchCloud(name,initial=false){
 if(!initial&&(!ready||name===state.source))return;
 ready=false;$('loader').hidden=false;
 active=await getCloud(name);
 state.source=name;if(!data[name].intensity&&state.color==='intensity')state.color='rgb';gpu.upload();ready=true;$('loader').hidden=true;
 if(!initial){
  if(name==='loc')state.point=indoor?2.6:2.3;else state.point=fresh().point;
  clearPoints();refresh()
 }
}
function resize(){
 const compact=innerWidth<960;
 if(document.body.classList.contains('compact')!==compact){
   document.body.classList.toggle('compact',compact);panel(false);
 }
 setDimensions();chart();redraw()
}
function panel(open){
 document.body.classList.toggle('hidePanel',!open);on($('showPanel'),open);
 if(ready){setDimensions();chart();redraw()}
}
function full(){
 if(document.fullscreenElement)document.exitFullscreen().catch(()=>{});
 else if(document.documentElement.requestFullscreen)document.documentElement.requestFullscreen().catch(()=>toast('请允许此嵌入页使用全屏功能'));
 else toast('此浏览器不支持全屏，请单独打开本页')
}
function screenshot(){
 render();
 const image=document.createElement('canvas');image.width=dx;image.height=dy;
 const c=image.getContext('2d');c.drawImage(screen3,0,0);
 if(marks.length)c.drawImage(note,0,0);
 image.toBlob(blob=>{
  if(!blob){toast('截图失败');return}
  const a=document.createElement('a');a.download=data.file.replace(/\.pcd$/i,'')+'_'+state.color+'.png';
  a.href=URL.createObjectURL(blob);a.click();setTimeout(()=>URL.revokeObjectURL(a.href),4000)
 },'image/png')
}
function parameters(){
 let p=new URLSearchParams();
 p.set('embed','1');p.set('clean',$('pure').checked?'1':'0');p.set('spin',$('shareSpin').checked?'1':'0');p.set('scan',$('shareScan').checked?'1':'0');
 for(const key of ['source','color','bg','layer','view','cut','z0','z1','yaw','pitch','zoom','point','light','grid','outline']){
  const v=state[key];p.set(key,typeof v==='number'?+v.toFixed(4):typeof v==='boolean'?+v:v)
 }
 if(state.view==='free'||state.zoom!==1||state.layer==='only')p.set('center',state.center.map(v=>+v.toFixed(4)).join(','));
 return p.toString()
}
function updateCode(){
 const address=$('address').value.trim().split('#')[0];
 const ok=address&&!/^(?:[a-z][\w+.-]*:|\/\/)/i.test(address)||/^https?:\/\/[^/]/i.test(address);
 $('copy').disabled=!ok;
 if(!ok){$('code').value='请使用 HTTPS 页面地址或同目录文件名';return}
 const src=(address+'#'+parameters()).replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;').replaceAll('>','&gt;');
 const title=data.label.replaceAll('&','&amp;').replaceAll('"','&quot;').replaceAll('<','&lt;').replaceAll('>','&gt;');
 $('code').value='<iframe title="'+title+' · 3D 点云" src="'+src+'" style="display:block;width:100%;aspect-ratio:16/9;min-height:300px;border:0" loading="lazy" allow="fullscreen"></iframe>';
}
function dialog(share){
 $('dialogTitle').textContent=share?'嵌入三维点云':'操作指南';
 $('share').hidden=!share;$('helpText').hidden=share;
 if(share){
  $('address').value=/^https?:/.test(location.protocol)?location.origin+location.pathname:location.pathname.split('/').pop();
  $('shareSpin').checked=state.spin;$('shareScan').checked=state.scan;
  updateCode();
 }
 $('dialog').showModal()
}
function setupEvents(){
 if(embedded&&cfg.get('clean')!=='0'){
  let idle;
  const wake=()=>{
   view.classList.remove('hudless');clearTimeout(idle);
   idle=setTimeout(()=>{if(!hovering&&document.body.classList.contains('hidePanel')&&!marks.length&&!state.measure)view.classList.add('hudless')},3000)
  };
  for(const type of ['pointermove','pointerdown','keydown','focusin','wheel'])document.addEventListener(type,wake,{passive:true});
  wake()
 }
 for(const [id,fn] of Object.entries({
   play:spin,scan:toggleScan,ruler:measure,fit:()=>{stopSpin();setView(state.layer==='only'?'top':'iso')},
   in:()=>zoom(1.28),out:()=>zoom(1/1.28),zoomValue:()=>{let v=fit();base=v.scale;state.center=v.c;state.zoom=1;redraw()},
   closeRead:clearPoints,full,smallFull:full,save:screenshot,help:()=>dialog(false),embed:()=>dialog(true),
   showPanel:()=>panel(document.body.classList.contains('hidePanel')),smallPanel:()=>panel(true),
   hidePanel:()=>panel(false),shade:()=>panel(false),close:()=>$('dialog').close(),
   reset:async()=>{state=fresh();clearPoints();await switchCloud('raw',true);setView('iso')},
   changeView:()=>{const views=Object.keys(orient);setView(views[(1+views.indexOf(state.view))%views.length])}
 }))$(id).onclick=fn;
 $('dialog').onclose=redraw;
 document.addEventListener('fullscreenchange',()=>{
  for(const id of ['full','smallFull'])swap(id,document.fullscreenElement?'exit':'full');resize()
 });
 for(const k of ['address','shareSpin','shareScan','pure'])$(k).oninput=updateCode;
 $('copy').onclick=async()=>{
   try{await navigator.clipboard.writeText($('code').value)}
   catch{ $('code').select();if(!document.execCommand('copy')){$('copy').textContent='代码已选中，请按 Ctrl+C';return} }
   $('copy').textContent='已复制';setTimeout(()=>$('copy').innerHTML=icon('copy')+'复制嵌入代码',1800);
 };
 for(const [k,fn] of Object.entries({view:setView,source:v=>switchCloud(v).catch(failed),cut:preset,layer:changeLayer,
 color:v=>{state.color=v;refresh()},bg:v=>{state.bg=v;refresh()}})){
   all('[data-'+k+']').forEach(b=>b.onclick=()=>fn(b.dataset[k]))
 }
 for(let k of ['grid','outline'])$(k).onchange=e=>{state[k]=e.target.checked;redraw()};
 for(let k of ['size','light'])$(k).oninput=e=>{
  state[k==='size'?'point':k]=Number(e.target.value);inputProgress(k);
  $(k+'Text').textContent=k==='size'?state.point.toFixed(1)+' px':state.light+'%';redraw()
 };
 for(let k of ['low','high'])$(k).oninput=e=>setCut(k,+e.target.value);
 $('hist').onpointerdown=e=>{
  if(state.layer==='only'||e.target.tagName==='INPUT')return;
  let z=histX(e);histPointer=Math.abs(z-state.z0)<Math.abs(z-state.z1)?'low':'high';
  $('hist').setPointerCapture(e.pointerId);setCut(histPointer,z);
 };
 $('hist').onpointermove=e=>{if(histPointer)setCut(histPointer,histX(e))};
 $('hist').onlostpointercapture=()=>histPointer=null;
 document.addEventListener('keydown',e=>{
  if(e.ctrlKey||e.altKey||e.metaKey||!ready||$('dialog').open||['INPUT','TEXTAREA'].includes(e.target.tagName))return;
  const fn={'1':()=>setView('iso'),'2':()=>setView('top'),'3':()=>setView('front'),'4':()=>setView('side'),
    r:()=>$('fit').click(),h:()=>$('showPanel').click(),f:full,m:measure,' ':spin,s:toggleScan,'?':()=>dialog(false),
    escape:()=>{if(state.measure)measure();else clearPoints();if(embedded||innerWidth<960)panel(false)},
    '+':()=>zoom(1.28),'-':()=>zoom(.78)}[e.key.toLowerCase()];
  if(fn){e.preventDefault();fn()}
 });
 pointers();
 window.addEventListener('resize',resize);
 new ResizeObserver(()=>{if(W!==view.clientWidth||H!==view.clientHeight)setDimensions()}).observe(view);
 new IntersectionObserver(q=>{visible=q[0].isIntersecting;redraw()}).observe(view);
 document.addEventListener('visibilitychange',redraw);
 screen3.addEventListener('webglcontextlost',e=>{e.preventDefault();ready=false;$('loader').hidden=false});
 screen3.addEventListener('webglcontextrestored',()=>{gpu=initGL();gpu.upload();gpu.resize();ready=true;$('loader').hidden=true;redraw()});
}
async function boot(){
 let allowed={color:modeNames,bg:bgNames,source:data.loc?['raw','loc']:['raw'],layer:data.grid?['none','both','only']:['none'],view:[...Object.keys(orient),'free'],cut:['all','trim','slice','custom']};
 for(let k in allowed)if(allowed[k].includes(cfg.get(k)))state[k]=cfg.get(k);
 for(let k of ['spin','scan','grid','outline'])if(cfg.has(k))state[k]=cfg.get(k)==='1';
 if(!data[state.source].intensity&&state.color==='intensity')state.color='rgb';
 if(state.layer==='only'){state.view='top';state.spin=state.scan=false}
 if(orient[state.view])[state.yaw,state.pitch]=orient[state.view];
 if(state.cut==='all')state.z1=Z1;
 if(state.cut==='trim')state.z1=indoor?data.cut:3;
 if(state.cut==='slice'){state.z0=indoor?.8:3;state.z1=indoor?1.8:Z1}
 if(state.source==='loc')state.point=indoor?2.6:2.3;
 const num=(k,a,b)=>cfg.has(k)&&Number.isFinite(+cfg.get(k))?clamp(+cfg.get(k),a,b):state[k];
 for(let [k,a,b] of [['zoom',.15,65],['yaw',-360,360],['pitch',-85,90],['point',.6,6],['light',35,190],['z0',Z0,Z1-.01],['z1',Z0+.01,Z1]])state[k]=num(k,a,b);
 if(state.z1<=state.z0){state.z0=Z0;state.z1=Z1}
 if(state.layer==='only'){state.yaw=0;state.pitch=90}
 panel(false);
 document.body.classList.toggle('compact',innerWidth<960);
 const [cloud]=await Promise.all([getCloud(state.source),mapData()]);
 if(gl)gpu=initGL();
 else{software=true;gpu=fallback()}
 active=sets[state.source]??cloud;gpu.upload();
 setDimensions();state.center=fit().c;
 if(cfg.has('center')){
  let v=cfg.get('center').split(',').map(Number);if(v.length===3&&v.every(Number.isFinite))state.center=v;
 }
 $('helpData').textContent='本页包含 '+data.file+' 全部 '+fmt(data.original)+' 个点。默认使用原始 RGB，拖动、环绕和扫描时临时降低绘制密度。'+(indoor?'室内默认隐藏顶部，选择“全高度”可还原。':'')+'高度为点云坐标 Z，测距仅供展示。';
 setupEvents();ready=true;$('loader').hidden=true;refresh();
 if(software)toast('已使用兼容渲染模式');
}
function failed(e){
 console.error(e);
 ready=false;$('loader').hidden=false;$('loader').querySelector('.spinner').hidden=true;
 $('loader').querySelector('strong').textContent='点云加载失败';
 $('loader').querySelector('small').textContent=e.message||'请在新版浏览器中打开完整文件';
}
