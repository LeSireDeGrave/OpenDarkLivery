// Seule la vue du laboratoire est hébergée. ODL possède le document et les commandes.
const send=(type,data={})=>chrome.webview.postMessage({type,...data});
let startPointer,marked;
function marker(){
  const pin=el('pin');
  pin.hidden=!marked;
  if(!marked)return;
  const [x,y]=workshop.anchor(marked.point);
  pin.style.left=x+'px';pin.style.top=y+'px'
}
controls.addEventListener('change',()=>{marked=null;marker()});
addEventListener('resize',marker);
function hit(h,origin){
  marked=h;marker();send('hit',{h,origin})
}
const surf=renderer.domElement;
surf.addEventListener('pointerdown',e=>startPointer=e.button===0?[e.clientX,e.clientY]:null);
surf.addEventListener('click',e=>{
  if(startPointer&&Math.hypot(e.clientX-startPointer[0],e.clientY-startPointer[1])<4)
    send('place',{h:workshop.pick(e.clientX,e.clientY),...(e.shiftKey?{copy:true}:{})})
});
async function digest(a){
  const bytes=await crypto.subtle.digest('SHA-256',a);
  return Array.from(new Uint8Array(bytes),b=>b.toString(16).padStart(2,'0')).join('')
}
async function processMessage(q){
  if(q.op==='showroom'){box.style.display=q.value?'none':'';if(q.value)el('pin').hidden=true}
  if(q.op==='diagnostic'){
    for(const entry of active.body){
      const m=entry.mat;
      if(q.mode==='historique')m.color.copy(entry.color).multiplyScalar(.6);
      else m.color.setScalar(q.mode==='sansTeinte'?.6:1);
      m.specularColor.set(q.mode==='neutre'?0xffffff:0x720c16)
    }
    draw()
  }
  if(q.op==='studies')await studies();
  if(q.op==='graphic'){
    const img=new Image();img.src='data:image/png;base64,'+q.data;await img.decode();graphic=img;
  }
  if(q.op==='locate'&&link){
    const r=box.children[q.index].getBoundingClientRect();
    send('location',{x:(r.left+r.width/2)/innerWidth,y:(r.top+r.height/2)/innerHeight})
  }
  if(q.op==='exercise'&&link){
    const button=box.children[q.index],r=button.getBoundingClientRect();
    const x=r.left+r.width/2,y=r.top+r.height/2;
    button.dispatchEvent(new PointerEvent('pointerdown',{clientX:x,clientY:y}));
    button.dispatchEvent(new PointerEvent('pointermove',{clientX:x+q.dx,clientY:y+q.dy}));
    button.dispatchEvent(new PointerEvent('pointerup',{clientX:x+q.dx,clientY:y+q.dy}));
  }
  if(q.op==='handles'){link=q.r;marked=null;marker();layout()}
  if(q.op==='depositWitness'){const [x,y]=workshop.anchor(q.point);return processMessage({op:'drop',x:x/innerWidth,y:y/innerHeight})}
  if(q.op==='drop' && q.x>=0&&q.x<=1&&q.y>=0&&q.y<=1)send('place',{h:workshop.pick(q.x*innerWidth,q.y*innerHeight)});
  if(q.op==='texture'){
    const t=performance.now();
    await workshop.patches({size:q.size,full:true,tiles:[[0,0,q.size,q.size,q.data]]});
    const result={id:q.id,ms:performance.now()-t};
    if(released!=null){result.releaseToTextureMs=performance.now()-released;released=null}
    if(q.verify){
      const ctx=workshop.canvas().getContext('2d');
      result.digest=await digest(ctx.getImageData(0,0,q.size,q.size).data);
      result.gpu=workshop.checkPixels()
    }
    send('texture',result)
  }
  if(q.op==='pose'){pose(q.name);send('pose',{name:q.name,position:camera.position.toArray()})}
  if(q.op==='light'){el('light').value=q.name;await environment(q.name)}
  if(q.op==='uv')hit(workshop.fromUV(q.u,q.v),'UV');
  if(q.op==='clear'){marked=null;marker()}
  if(q.op==='bench')send('bench',await bench(36));
  if(q.op==='witness'){
    const [x,y]=workshop.anchor(q.point);
    hit(workshop.pick(x,y),'3D')
  }
}
let link,gesture,graphic,released;
const box=document.createElement('div');
box.style.cssText='position:fixed;pointer-events:none;border:2px dashed #ffd15a;box-shadow:0 0 0 1px #2228;transform-origin:center';
document.body.append(box);
function layout(){
 box.hidden=!link;if(!link)return;
 const [x,y]=workshop.anchor(link.Hit.Point);
 const dist=camera.position.distanceTo(world(link.Hit.Point));
 const size=Math.max(68,link.Width*innerHeight/(2*dist*Math.tan(camera.fov*Math.PI/360)));
 const height=Math.max(38,size*(link.Height||link.Width*.5)/link.Width);
 Object.assign(box.style,{left:x-size/2+'px',top:y-height/2+'px',width:size+'px',height:height+'px',transform:'rotate('+(-link.Angle)+'deg)'});
}
for(const [kind,title,icon,left,top] of [['move','Déplacer','✥','50%','50%'],['scale','Redimensionner','↘','100%','100%'],['angle','Pivoter','↻','50%','-25px']]){
 const b=document.createElement('button');b.title=title;b.textContent=icon;
 b.style.cssText='position:absolute;pointer-events:auto;background:#ffcd5c;color:#151515;border:2px solid #392e16;border-radius:50%;width:29px;height:29px;font:bold 17px sans-serif;padding:0;cursor:grab;touch-action:none;transform:translate(-50%,-50%);left:'+left+';top:'+top;
 box.append(b);
 b.onpointerdown=e=>{
    e.preventDefault();if(e.isTrusted)b.setPointerCapture(e.pointerId);
    const [x,y]=workshop.anchor(link.Hit.Point);
    gesture={frames:0,start:performance.now(),count:0,trusted:e.isTrusted,old:link,x,y,dx:e.clientX-x,dy:e.clientY-y}
    const current=gesture;
    requestAnimationFrame(function tick(){if(current===gesture){current.frames++;requestAnimationFrame(tick)}});
 };
 function update(e){
    if(!gesture)return;
    gesture.count++;
    const {old,x,y,dx,dy}=gesture,a=e.clientX-x,z=e.clientY-y;
    if(kind==='move'){
        const h=workshop.pick(e.clientX-dx,e.clientY-dy);if(h)link={...old,Hit:{Point:h.point,Direction:h.direction,Uv:h.uv,Face:h.face,Node:h.node}}
    }else if(kind==='scale'){
        const factor=Math.hypot(a,z)/Math.hypot(dx,dy);
        link={...old,Width:Math.min(4,Math.max(.02,old.Width*factor)),Height:old.Height*factor}
    }else link={...old,Angle:(old.Angle+(Math.atan2(dy,dx)-Math.atan2(z,a))*180/Math.PI)%360};
    if(graphic)workshop.preview(graphic,{point:link.Hit.Point,direction:link.Hit.Direction},link.Width,link.Angle);
    send("probe",{h:link.Hit});layout()
 }
 b.onpointermove=update;
 b.onpointerup=e=>{if(!gesture)return;update(e);workshop.endPreview();released=performance.now();send('place',{pointer:{frames:gesture.frames,trusted:gesture.trusted,events:gesture.count,ms:performance.now()-gesture.start},h:link.Hit,width:link.Width,angle:link.Angle});link=gesture.old;gesture=null;layout()};
 b.onpointercancel=()=>{workshop.endPreview();if(gesture)link=gesture.old;gesture=null;layout()};
}
controls.addEventListener('change',layout);addEventListener('resize',layout);layout();
await ready;
workshop.backdrop('gray');
chrome.webview.addEventListener('message',e=>{
  pending=pending.then(()=>processMessage(e.data)).catch(err=>send('error',{message:err.stack||String(err)}))
});
const count=obj=>(obj.geometry.index?.count??obj.geometry.attributes.position.count)/3;
send('ready',{vehicle,triangles:active.surfaces.reduce((s,o)=>s+count(o),0),nodes:active.surfaces.map(o=>o.name)});

addEventListener('keydown',e=>{if(e.key==='Escape'||e.key==='F11'){e.preventDefault();send('exit')}});
addEventListener('dblclick',()=>send('exit'));
