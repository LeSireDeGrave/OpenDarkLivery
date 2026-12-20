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
    hit(workshop.pick(e.clientX,e.clientY),'3D')
});
async function digest(a){
  const bytes=await crypto.subtle.digest('SHA-256',a);
  return Array.from(new Uint8Array(bytes),b=>b.toString(16).padStart(2,'0')).join('')
}
async function processMessage(q){
  if(q.op==='texture'){
    const t=performance.now();
    await workshop.patches({size:q.size,full:true,tiles:[[0,0,q.size,q.size,q.data]]});
    const result={id:q.id,ms:performance.now()-t};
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
await ready;
workshop.backdrop('gray');
chrome.webview.addEventListener('message',e=>{
  pending=pending.then(()=>processMessage(e.data)).catch(err=>send('error',{message:err.stack||String(err)}))
});
const count=obj=>(obj.geometry.index?.count??obj.geometry.attributes.position.count)/3;
send('ready',{vehicle,triangles:active.surfaces.reduce((s,o)=>s+count(o),0),nodes:active.surfaces.map(o=>o.name)});
