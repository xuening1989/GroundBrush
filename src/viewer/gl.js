const $=id=>document.getElementById(id);
const all=s=>[...document.querySelectorAll(s)];
const view=$('stage'),screen3=$('world'),note=$('notes'),ctx=note.getContext('2d');
const rad=Math.PI/180;
const clamp=(v,a,b)=>Math.max(a,Math.min(b,v));
const dot=(a,b)=>a[0]*b[0]+a[1]*b[1]+a[2]*b[2];
const add=(v,u,k=1)=>v.map((x,j)=>x+u[j]*k);
const rgb=(hex)=>[0,2,4].map(x=>parseInt(hex.slice(x,x+2),16));
const fmt=n=>n.toLocaleString('en-US');
const time=()=>performance.now();
const modeNames=['height','rgb','intensity','ice'];
const bgNames=['navy','black','white'];
const colorRamps=[['4e5ce7','259ded','26e8e3','6bef99','f2e45f','ff9639','ff5265'],[],['444395','aa66f2','f05493','ffa744','fff9bc'],['267ad6','67caff','e4faff']].map(a=>a.map(rgb));
const ramp=mode=>{const cols=colorRamps[mode],length=cols.length;
 const p=new Uint8Array(256*4);
 if(length)for(let i=0;i<256;i++){
  let v=(i/255)*(length-1),j=Math.min(length-2,Math.floor(v)),f=v-j;
  for(let d=0;d<3;d++)p[i*4+d]=Math.round(cols[j][d]*(1-f)+cols[j+1][d]*f);
  p[i*4+3]=255;
 }return p;
};
const ramps=modeNames.map((_,i)=>ramp(i));
const gl=screen3.getContext('webgl2',{alpha:false,antialias:false,preserveDrawingBuffer:true,powerPreference:'high-performance'});
let gpu,software,active=null,mask,dx=0,dy=0,D=1,W=1,H=1,ready=false;
const bounds=data.loc?.extent??data.extent;
const Z0=Math.floor(Math.min(data.extent[0][2],bounds[0][2])*100)/100;
const Z1=Math.max(Z0+.01,Math.ceil(Math.max(data.extent[1][2],bounds[1][2])*100)/100);
const grid=data.grid??{w:1,h:1,r:1,x:0,y:0},indoor=data.indoor;
data.cut=clamp(data.cut,Z0+.01,Z1);
const orient={iso:indoor?[17,43]:[.45/rad,.81/rad],top:[0,90],front:[0,0],side:[90,0]};
const span3=data.extent[1].map((v,i)=>v-data.extent[0][i]);
const far=Math.max(1,Math.hypot(...span3)*2.2);
const origin=data.extent[0].map((v,i)=>(v+data.extent[1][i])/2);
const fresh=()=>({source:'raw',color:'rgb',bg:'navy',layer:'none',view:'iso',cut:indoor?'trim':'all',
 z0:Z0,z1:indoor?data.cut:Z1,point:indoor?1.4:1.3,light:100,grid:false,outline:false,spin:false,scan:false,
 yaw:orient.iso[0],pitch:orient.iso[1],center:origin.slice(),zoom:1,measure:false});
let state=fresh(),scanPos=.32,base=1,marks=[],hovering=false;
function frame(){
 const a=state.yaw*rad,b=state.pitch*rad,cs=Math.cos(a),sn=Math.sin(a),sb=Math.sin(b),cb=Math.cos(b);
 return {right:[cs,sn,0],up:[-sn*sb,cs*sb,cb],front:[sn*cb,-cs*cb,sb],c:state.center,
    px:base*state.zoom, mode:modeNames.indexOf(state.color),bg:bgNames.indexOf(state.bg),map:['none','both','only'].indexOf(state.layer)};
}
function toScreen(v,f){
 const d=add(v,f.c,-1);return [W*.5+dot(f.right,d)*f.px,H*.5-dot(f.up,d)*f.px,dot(f.front,d)];
}
function planePoint(x,y,z,f){
 const q=add(add(f.c,f.right,(x-W*.5)/f.px),f.up,(H*.5-y)/f.px);
 return add(q,f.front,(z-q[2])/(f.front[2]||.001));
}
function colorLimits(){
 if(state.color==='intensity')return [0,149];
 if(state.color==='rgb')return [0,255];
 const z0=indoor?Math.max(-.16,state.z0):Math.max(-5.1,state.z0);
 const z1=indoor?Math.min(data.extent[1][2],state.z1):Math.min(24,state.z1);
 return z1-z0<.1?[state.z0,state.z1]:[z0,z1];
}
function initGL(){
 const G=gl;
 G.disable(G.DITHER);
 function shader(t,s){
  const v=G.createShader(t);G.shaderSource(v,'#version 300 es\nprecision highp float;\nprecision highp int;\n'+s);G.compileShader(v);
  if(!G.getShaderParameter(v,G.COMPILE_STATUS))throw Error(G.getShaderInfoLog(v));
  return v;
 }
 function program(v,f){
  const p=G.createProgram();
  for(const s of [shader(G.VERTEX_SHADER,v),shader(G.FRAGMENT_SHADER,f)]){G.attachShader(p,s);G.deleteShader(s)}
  G.linkProgram(p);
  if(!G.getProgramParameter(p,G.LINK_STATUS)) throw Error(G.getProgramInfoLog(p));
  const u={};
  for(let i=0;i<G.getProgramParameter(p,G.ACTIVE_UNIFORMS);i++){
   let n=G.getActiveUniform(p,i).name;u[n]=G.getUniformLocation(p,n)
  }
  return {p,u};
 }
 const matrices=`uniform vec3 center, rt, up, front;
 uniform float depthSpan, pixels;
 uniform vec2 resolution;
 `;
 const pts=program(matrices+`
 layout(location=0) in vec3 coord;
 layout(location=1) in vec4 attr;
 uniform vec2 zr, levels;
 uniform sampler2D palette;
 uniform int mode;
 uniform float point,band,sweep;
 out vec3 shade;
 out float beam;
 void main(){
  vec3 p=coord;
  vec3 q=p-center;
  gl_Position=vec4(vec2(dot(q,rt),dot(q,up))*2.*pixels/resolution,-dot(q,front)/depthSpan,1.);
  gl_PointSize=point;
  if(p.z<zr.x-.0001 || p.z>zr.y+.0001){gl_Position=vec4(5.,5.,5.,1.);return;}
  float h=clamp((p.z-levels.x)/max(levels.y-levels.x,.001),0.,1.);
  float value=mode==2?sqrt(clamp(attr.a*255./149.,0.,1.)):h;
  shade=mode==1?attr.rgb:texture(palette,vec2(value,.5)).rgb;
  if(mode!=1)shade*=.84+.19*dot(attr.rgb,vec3(.21,.72,.07));
  float s=(p.x-sweep)/band;
  beam=exp(-s*s*4.)+.32*exp(-abs(s+.6)*.32)*step(s,0.);
 }
 `,`in vec3 shade;
 in float beam;
 out vec4 frag;
 void main(){
  vec3 color=shade;
  color=mix(color,vec3(.08,1.,.89),min(beam*.88,.8));
  frag=vec4(color+vec3(.76,.8,.92)*max(0.,beam-.43)*1.35,1.);
 }`);
 const post=program(`
 out vec2 uv;
 void main(){
  vec2 st=vec2(float((gl_VertexID<<1)&2),float(gl_VertexID&2));
  uv=st;gl_Position=vec4(st*2.-1.,0.,1.);
 }`,matrices+`
 in vec2 uv;
 out vec4 frag;
 uniform sampler2D points, nav;
 uniform highp sampler2D zbuf;
 uniform vec4 geo;
 uniform vec3 anchor;
 uniform float gap, light, dpr;
 uniform int bg,layer;
 uniform bool gridOn,outline;
 float lines(vec2 a){
  vec2 d=abs(fract(a-.5)-.5)/max(fwidth(a),vec2(.00001));
  return 1.-min(min(d.x,d.y),1.);
 }
 float edge(vec2 off,float dep){
  float t=texture(zbuf,uv+off).r;
  return clamp((dep-t)*2.*depthSpan*pixels*.38,0.,1.);
 }
 void main(){
  bool white=bg==2;
  vec2 screen=(uv-.5)*resolution;
  float rim=min(1.,length((uv-.5)*vec2(1.05,1.32))*1.05);
  vec3 sky=white?mix(vec3(.975,.985,.996),vec3(.856,.9,.936),rim):
    bg==1?vec3(0.):vec3(20.,38.,50.)/255.;
  vec3 plain=sky;
  vec3 world=center+(screen.x*rt+screen.y*up)/pixels;
  float elev=smoothstep(.025,.20,abs(front.z));
  vec3 at=world-front*((world.z-anchor.z)/(abs(front.z)<.001?.001:front.z));
  vec2 local=at.xy;
  float fade=(1.-smoothstep(.4,1.1,length((local-anchor.xy)/geo.zw)))*elev;
  float fine=lines(local/gap);
  float thick=lines(local/(gap*5.));
  if(gridOn&&layer!=2){
   float w=(fine*.115+thick*.14)*fade;
   sky=mix(sky,white?vec3(.44,.53,.61):vec3(.32,.47,.6),w);
  }
  vec2 xy=(local-geo.xy)/geo.zw;
  float occupied=texture(nav,vec2(xy.x,1.-xy.y)).r;
  bool inside=all(greaterThanEqual(xy,vec2(0.)))&&all(lessThan(xy,vec2(1.)));
  if(layer==2){
   vec3 paper=white?vec3(.995):vec3(.095,.147,.203);
   vec3 ink=white?vec3(.09,.18,.25):vec3(.6,.925,.94);
   vec3 map=mix(paper,ink,pow(occupied,.64));
   frag=vec4(inside?map:plain,1.);return;
  }
  vec4 pt=texture(points,uv);
  if(pt.a>.5){
   float occ=0.;
   if(outline){
    float z=texture(zbuf,uv).r;
    vec2 d=clamp(dpr,1.,2.)*1.45/resolution;
    occ=edge(vec2(d.x,0.),z)+edge(vec2(-d.x,0.),z)+edge(vec2(0.,d.y),z)+edge(vec2(0.,-d.y),z);
    d*=1.38;
    occ+=edge(d,z)+edge(-d,z)+edge(vec2(-d.x,d.y),z)+edge(vec2(d.x,-d.y),z);
   }
   vec3 lit=pt.rgb*light*exp(-occ*.145);
   sky=lit;
  }
  if(layer==1&&inside){
   float k=pow(occupied,.65)*elev;
   sky=mix(sky,white?vec3(.85,.16,.01):vec3(1.,.55,.15),k*.72);
  }
  frag=vec4(sky,1.);
 }`);
 const vao=G.createVertexArray(),buf=G.createBuffer(),fb=G.createFramebuffer();
 G.bindVertexArray(vao);G.bindBuffer(G.ARRAY_BUFFER,buf);
 G.enableVertexAttribArray(0);G.vertexAttribPointer(0,3,G.FLOAT,false,16,0);
 G.enableVertexAttribArray(1);G.vertexAttribPointer(1,4,G.UNSIGNED_BYTE,true,16,12);G.bindVertexArray(null);
 function tex(){
  let t=G.createTexture();G.bindTexture(G.TEXTURE_2D,t);
  for(let key of [G.TEXTURE_WRAP_S,G.TEXTURE_WRAP_T])G.texParameteri(G.TEXTURE_2D,key,G.CLAMP_TO_EDGE);
  for(let key of [G.TEXTURE_MIN_FILTER,G.TEXTURE_MAG_FILTER])G.texParameteri(G.TEXTURE_2D,key,G.NEAREST);
  return t;
 }
 const colorTex=tex(),depthTex=tex(),navTex=tex(),palette=tex();
 G.pixelStorei(G.UNPACK_ALIGNMENT,1);
 G.bindTexture(G.TEXTURE_2D,navTex);G.texImage2D(G.TEXTURE_2D,0,G.R8,grid.w,grid.h,0,G.RED,G.UNSIGNED_BYTE,mask);
 G.generateMipmap(G.TEXTURE_2D);G.texParameteri(G.TEXTURE_2D,G.TEXTURE_MIN_FILTER,G.LINEAR_MIPMAP_LINEAR);
 const use=(unit,tex)=>{G.activeTexture(G.TEXTURE0+unit);G.bindTexture(G.TEXTURE_2D,tex)};
 let mode=-1,uploaded;
 function setup(p,f){
  G.useProgram(p.p);let u=p.u;
  G.uniform3fv(u.center,f.c);G.uniform3fv(u.rt,f.right);G.uniform3fv(u.up,f.up);G.uniform3fv(u.front,f.front);
  G.uniform2f(u.resolution,dx,dy);G.uniform1f(u.depthSpan,far);G.uniform1f(u.pixels,f.px*D);
  return u;
 }
 return {
  resize(){
   G.bindFramebuffer(G.FRAMEBUFFER,fb);
   use(0,colorTex);
   G.texImage2D(G.TEXTURE_2D,0,G.RGBA8,dx,dy,0,G.RGBA,G.UNSIGNED_BYTE,null);
   G.framebufferTexture2D(G.FRAMEBUFFER,G.COLOR_ATTACHMENT0,G.TEXTURE_2D,colorTex,0);
   use(1,depthTex);G.texImage2D(G.TEXTURE_2D,0,G.DEPTH_COMPONENT24,dx,dy,0,G.DEPTH_COMPONENT,G.UNSIGNED_INT,null);
   G.framebufferTexture2D(G.FRAMEBUFFER,G.DEPTH_ATTACHMENT,G.TEXTURE_2D,depthTex,0);
   if(G.checkFramebufferStatus(G.FRAMEBUFFER)!==G.FRAMEBUFFER_COMPLETE)throw Error('图形缓冲区不可用');
   G.bindFramebuffer(G.FRAMEBUFFER,null);
  },
  // 首块最大。显卡只需一个块的空间，交互时保留首块，静止时在同一深度缓冲绘制所有块。
  upload(){
   uploaded=active.blocks[0];
   G.bindBuffer(G.ARRAY_BUFFER,buf);G.bufferData(G.ARRAY_BUFFER,uploaded.bytes,G.DYNAMIC_DRAW)
  },
  render(f){
   G.viewport(0,0,dx,dy);
   G.bindFramebuffer(G.FRAMEBUFFER,fb);G.clearColor(0,0,0,0);G.clear(G.COLOR_BUFFER_BIT|G.DEPTH_BUFFER_BIT);
   if(f.map!==2){
    G.enable(G.DEPTH_TEST);G.bindVertexArray(vao);const u=setup(pts,f);
    use(3,palette);
    if(mode!==f.mode){
     mode=f.mode;G.texImage2D(G.TEXTURE_2D,0,G.RGBA8,256,1,0,G.RGBA,G.UNSIGNED_BYTE,ramps[mode]);
     G.texParameteri(G.TEXTURE_2D,G.TEXTURE_MIN_FILTER,G.LINEAR);G.texParameteri(G.TEXTURE_2D,G.TEXTURE_MAG_FILTER,G.LINEAR);
    }
    G.uniform1i(u.palette,3);G.uniform1i(u.mode,mode);G.uniform2fv(u.levels,colorLimits());G.uniform2f(u.zr,state.z0,state.z1);
    G.uniform1f(u.point,pointSize()*D);
    G.uniform1f(u.sweep,sweepX());G.uniform1f(u.band,Math.max(.01,span3[0]*.018));
    G.bindBuffer(G.ARRAY_BUFFER,buf);
    for(const block of drawBlocks()){
     if(uploaded!==block){G.bufferSubData(G.ARRAY_BUFFER,0,block.bytes);uploaded=block}
     G.drawArrays(G.POINTS,0,block.n);
    }
    G.bindVertexArray(null);
   }
   G.bindFramebuffer(G.FRAMEBUFFER,null);G.disable(G.DEPTH_TEST);
   const u=setup(post,f);use(0,colorTex);use(1,depthTex);use(2,navTex);
   G.uniform1i(u.points,0);G.uniform1i(u.zbuf,1);G.uniform1i(u.nav,2);
   G.uniform4f(u.geo,grid.x,grid.y,data.grid?grid.r*grid.w:Math.max(span3[0],1),data.grid?grid.r*grid.h:Math.max(span3[1],1));
   G.uniform3f(u.anchor,data.grid?grid.x+grid.r*grid.w/2:origin[0],data.grid?grid.y+grid.r*grid.h/2:origin[1],0);
   G.uniform1i(u.layer,f.map);G.uniform1i(u.bg,f.bg);G.uniform1f(u.gap,gridGap(f));G.uniform1f(u.dpr,D);
   G.uniform1i(u.gridOn,state.grid);G.uniform1i(u.outline,state.outline);
   G.uniform1f(u.light,state.light/100);
   G.drawArrays(G.TRIANGLES,0,3);
  }
 };
}
function sweepX(){return state.scan?data.extent[0][0]+(scanPos*1.23-.115)*span3[0]:-10000}
function motion(){return hovering||state.spin||state.scan||quick}
function drawBlocks(){return motion()?[active.blocks[0]]:active.blocks}
function pointSize(){
 let px=state.point;
 if(motion()&&state.source==='raw')px=Math.max(px,1.85);
 return clamp(px*Math.max(.85,Math.pow(state.zoom,.38)),.66,12)
}
let quick=false,settle=0;
function moving(){
 quick=true;clearTimeout(settle);settle=setTimeout(()=>{quick=false;redraw()},160)
}
const nice=x=>{let f=Math.pow(10,Math.floor(Math.log10(x))),t=x/f;return f*(t>=5?5:t>=2?2:1)};
function gridGap(f){return nice(80/f.px)}
