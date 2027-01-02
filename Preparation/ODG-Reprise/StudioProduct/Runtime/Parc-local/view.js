import * as T from 'three';
const loadTimes={};
const profileMap=await (await fetch('/profiles.json')).json();
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {GLTFLoader} from 'three/addons/loaders/GLTFLoader.js';
import {EXRLoader} from 'three/addons/loaders/EXRLoader.js';
import {adapt,paint,finishes,bodyNames} from './materiaux.js';

const el=id=>document.getElementById(id);
const settings=new URLSearchParams(location.search);
if(settings.has('capture'))document.body.classList.add('capture');
const renderer=new T.WebGLRenderer({antialias:true,powerPreference:'high-performance'});
renderer.setPixelRatio(Math.min(2,devicePixelRatio));
renderer.shadowMap.enabled=true;renderer.shadowMap.type=T.PCFSoftShadowMap;
renderer.outputColorSpace=T.SRGBColorSpace;renderer.toneMapping=T.ACESFilmicToneMapping;
el('view').append(renderer.domElement);
const scene=new T.Scene(),camera=new T.PerspectiveCamera(30,1,.025,150);
const controls=new OrbitControls(camera,renderer.domElement);controls.minDistance=.5;controls.maxDistance=30;
const light=new T.DirectionalLight(0xfff4e3,2.1);
light.castShadow=true;light.shadow.mapSize.set(2048,2048);
Object.assign(light.shadow.camera,{left:-3.6,right:3.6,top:3.6,bottom:-3.6,near:.1,far:23});
light.shadow.normalBias=.008;scene.add(light,light.target);
const floor=new T.Mesh(new T.PlaneGeometry(200,200),new T.MeshStandardMaterial({color:0x898c8e,roughness:.72}));
floor.rotation.x=-Math.PI/2;floor.receiveShadow=true;scene.add(floor);
scene.background=new T.Color(0xbcc0c3);scene.fog=new T.FogExp2(0xbcc0c3,.068);
const pmrem=new T.PMREMGenerator(renderer);
const assets=new Map(),environments=new Map(),texLoader=new T.TextureLoader();
let active,vehicle=settings.get('car'),liveTexture=null,revision=0,lastLoad=0,lastRefresh=0;
const views={avant:[-3.45,2.25,4.55],arriere:[-3.4,2.8,-4.6],face:[0,1.3,6.6],dos:[0,1.3,-6.6],
  flanc:[-6.4,1.3,0],gauche:[6.4,1.3,0],dessus:[-.04,7,0]};
// Do not compile and draw transient materials, poses and lighting during initial setup.
let initializing=true;
let photo=null;
let modeler=null;
function draw(){if(photo){photo.draw();return}if(modeler){modeler.draw();return}if(!initializing)renderer.render(scene,camera);}
function resize(){if(photo){photo.resize();return}if(modeler){modeler.resize();return}const box=el('view').getBoundingClientRect();renderer.setSize(box.width,box.height,false);
  camera.aspect=Math.max(.01,box.width/Math.max(1,box.height));camera.fov=2*Math.atan(Math.tan(Math.PI/12)*Math.max(1,1.48/camera.aspect))*180/Math.PI;camera.updateProjectionMatrix();draw();}
new ResizeObserver(resize).observe(el('view'));controls.addEventListener('change',draw);
function pose(view){
  const [x,y,z]=views[view];const targetY=view==='avant'?.66:.68;
  if(vehicle==='zhonghua'){camera.position.set(-x,y,-z);controls.target.set(0,targetY,0);}
  else{
    const b=new T.Box3().setFromObject(active.root),center=b.getCenter(new T.Vector3()),d=b.getSize(new T.Vector3());
    const scale=Math.max(d.x,d.y,d.z)/4.0;
    const front=vehicle==='gt'?-1:1;
    camera.position.copy(center).add(new T.Vector3(-x*front,y-targetY,-z*front).multiplyScalar(scale));controls.target.copy(center);
  }
  camera.up.set(0,1,0);controls.update();draw();
}
async function environment(name){
  if(name==='direction'||name==='contrast'){
    scene.environment=environments.get('studio').texture;
    light.position.set(...(name==='direction'?[-5,3,-2]:[2,2,5]));
    light.intensity=name==='direction'?4.5:6;
    scene.environmentIntensity=name==='direction'?.42:.19;draw();return;
  }
  if(!environments.has(name)){
    const hdr=await new EXRLoader().loadAsync('/'+name+'.exr');
    const rt=pmrem.fromEquirectangular(hdr);hdr.dispose();environments.set(name,rt);
  }
  scene.environment=environments.get(name).texture;
  light.position.set(...(name==='studio'?[3,6,-3]:[-3,4,2]));
  light.intensity=name==='studio'?1.8:2.6;scene.environmentIntensity=name==='studio'?.85:1.05;draw();
}
function repaint(){
  if(!active)return;
  if(active.decals){
    for(const mat of active.decals){
      mat.visible=!!liveTexture;
      if(liveTexture){
        const src=mat.userData.base;
        liveTexture.channel=mat.userData.channel;
        if(src){
          liveTexture.wrapS=src.wrapS;liveTexture.wrapT=src.wrapT;
          liveTexture.offset.copy(src.offset);liveTexture.repeat.copy(src.repeat);
          liveTexture.center.copy(src.center);liveTexture.rotation=src.rotation;
          liveTexture.updateMatrix();
        }
      }
      mat.map=liveTexture;
      mat.needsUpdate=true;
    }
    draw();return;
  }
  for(const entry of active.body){
    paint(entry.mat,entry.color,liveTexture||entry.texture,el('finish').value,+el('rough').value,+el('metal').value);
    // Aurel 28 est un composite de peinture complet. Il remplace la couleur témoin rouge de la GT.
    if(vehicle==='gt' && liveTexture && !el('finish').value.startsWith('carbone'))entry.mat.color.set(0xffffff);
    if(vehicle==='zhonghua' && el('finish').value==='metal'){
      // Interprétation de prévisualisation des deux paramètres documentés de la livrée.
      if(liveTexture){entry.mat.color.set(0xffffff);entry.mat.specularColor.set(0xffffff)}else{entry.mat.color.multiplyScalar(.6);entry.mat.specularColor.set(0x720c16)}
    }else entry.mat.specularColor.set(0xffffff);
  }
  el('rv').value=(+el('rough').value).toFixed(2);el('mv').value=(+el('metal').value).toFixed(2);draw();
}
function finish(name){el('finish').value=name;el('rough').value=finishes[name].rough;el('metal').value=finishes[name].metal;repaint();}
function requestTexture(url){
  return texLoader.loadAsync(url).then(t=>{t.flipY=false;t.colorSpace=T.SRGBColorSpace;t.wrapS=t.wrapT=T.RepeatWrapping;
    t.anisotropy=Math.min(8,renderer.capabilities.getMaxAnisotropy());t.needsUpdate=true;return t;});
}
async function refresh(){
  if(profileMap[vehicle])return; if(vehicle==='zhonghua'&&el('skin').value==='document'&&documentCanvas&&documentCanvas.dataset.profile===vehicle){await workshop.restoreTexture();return}
  const start=performance.now();
  const next=await requestTexture(vehicle==='gt'?'/gt.png':el('skin').value==='document'?(window.projectTexture||'/avant.png'):'/'+el('skin').value+'.png?r='+(++revision));
  const old=liveTexture;liveTexture=next;repaint();renderer.getContext().finish();old?.dispose();
  lastRefresh=performance.now()-start;
}
function atlas(){
  const target=el('atlas');target.hidden=!el('uv').checked;if(target.hidden||!active)return;
  const c=target.getContext('2d');const w=target.width;c.fillStyle='#19272b';c.fillRect(0,0,w,w);
  const texture=liveTexture||active.body[0]?.texture;
  if(texture?.image)c.drawImage(texture.image,0,0,w,w);
  if(window.hideWire)return;if(active.wireAtlas&&active.wireAtlas.width===w){c.drawImage(active.wireAtlas,0,0);return} const off=document.createElement('canvas');off.width=off.height=w;const wire=off.getContext('2d');wire.beginPath();wire.strokeStyle='#13c3a9';wire.lineWidth=.65;
  for(const obj of active.surfaces){
    const uv=obj.geometry.attributes[uvAttribute()],index=obj.geometry.index;if(!uv)continue;
    for(let i=0;i<(index?.count??uv.count);i+=3){
      const ids=[0,1,2].map(j=>index?index.getX(i+j):i+j);
      // Les KN5 du laboratoire occupent la tuile verticale [-1,0].
      const shift=Math.floor((uv.getY(ids[0])+uv.getY(ids[1])+uv.getY(ids[2]))/3);
      ids.forEach((v,k)=>{const x=uv.getX(v)*w,y=(uv.getY(v)-shift)*w;k?wire.lineTo(x,y):wire.moveTo(x,y);});wire.closePath();
    }
  }wire.stroke();active.wireAtlas=off;c.drawImage(off,0,0);
}
async function loadVehicle(key){
  const start=performance.now();
  if(!assets.has(key)){
    const personal=/^perso-[a-f0-9]{32}$/.test(key);
    if(personal){
      const asset=new URLSearchParams(location.search).get('asset')||'model.glb';
      if(!/^[a-z0-9_-]+[.]glb$/i.test(asset))throw Error('Modèle GLB invalide');
      profileMap[key]={mesh:'https://vehicle.odl.local/'+asset,channel:'TEXCOORD_0'};
    }
    if (!profileMap[key]) {
      if (!/^[a-z0-9][a-z0-9-]{0,63}$/.test(key)) throw Error('Profil Studio invalide');
      const response=await fetch('https://vehicle.odl.local/profile.json');
      if(!response.ok) throw Error('Profil Studio indisponible');
      const profile=await response.json();
      if(!/^[a-zA-Z0-9_-]+\.glb$/i.test(profile.mesh)) throw Error('Maillage GLB attendu');
      profile.mesh='https://vehicle.odl.local/'+profile.mesh;
      profileMap[key]=profile;
    }
    const meshStart=performance.now();
const gltf=await new GLTFLoader().loadAsync(profileMap[key]?.mesh||key+'.glb'),body=[],surfaces=[],converted=new Map(),painted=new Map();
    loadTimes.glbMs=performance.now()-meshStart;
    if(personal){
      const decals=[],meshes=[];
      gltf.scene.traverse(obj=>{if(obj.isMesh)meshes.push(obj)});
      if(!meshes.length)throw Error('Aucun maillage dans la scène active');
      for(const obj of meshes){
        const query=new URLSearchParams(location.search);
        const slot=Number(query.get('slot')), channel=Number(query.get('uv'));
        const id=gltf.parser.associations.get(obj.material)?.materials??-1;
        const source=gltf.parser.associations.get(obj);
        obj.userData.odl={material:id,primitive:source?.meshes+'/'+(source?.primitives??0)};
        if(!query.has('slot')||id!==slot||!obj.geometry.attributes[channel?'uv'+channel:'uv'])continue;
        surfaces.push(obj);
        const mat=new T.MeshStandardMaterial({transparent:true,depthWrite:false,polygonOffset:true,
          polygonOffsetFactor:-1,polygonOffsetUnits:-1,side:T.DoubleSide});
        mat.userData.channel=channel;
        // Isolate the colour channel. Keep the GLTF normal, roughness and metalness maps.
        obj.material=obj.material.clone();
        mat.userData.surface=obj.material;
        mat.userData.base=obj.material.map;
        mat.visible=false;decals.push(mat);
        const overlay=new T.Mesh(obj.geometry,mat);
        overlay.raycast=()=>{};obj.add(overlay);
      }
      const root=new T.Group();root.add(gltf.scene);
      const box=new T.Box3().setFromObject(root);
      const span=Math.max(...box.getSize(new T.Vector3()).toArray());
      if(!(span>0&&Number.isFinite(span)))throw Error('Dimensions du modèle invalides');
      root.scale.setScalar(4/span);
      root.position.copy(box.getCenter(new T.Vector3())).multiplyScalar(-4/span);
      assets.set(key,{root,body,surfaces,decals,meshes});
    }else{
    const meshes=[];
    gltf.scene.traverse(obj=>{
      if(!obj.isMesh)return;
      meshes.push(obj);
      obj.userData.odl={material:gltf.parser.associations.get(obj.material)?.materials??-1};
      obj.castShadow=true;obj.receiveShadow=true;
      const apply=old=>{
        const skin=old.name===(profileMap[key]?.material??bodyNames[key])&&(!profileMap[key]?.nodes||profileMap[key].nodes.includes(obj.name));
        const slots=skin?painted:converted;
        if(!slots.has(old)){
          const mat=adapt(old);slots.set(old,mat);
          if(skin)body.push({mat,color:mat.color.clone(),texture:mat.map});
        }
        if((old.name===(profileMap[key]?.material??bodyNames[key])&&(!profileMap[key]?.nodes||profileMap[key].nodes.includes(obj.name))))surfaces.push(obj);
        return slots.get(old);
      };
      obj.material=Array.isArray(obj.material)?obj.material.map(apply):apply(obj.material);
    });
    if(!body.length&&!settings.has('photo'))throw Error('Matériau de carrosserie absent : '+key);
    assets.set(key,{root:gltf.scene,body,surfaces,meshes});
    }
  }
  if(active){scene.remove(active.root);for(const b of active.body)b.mat.map=b.texture;}
  liveTexture?.dispose();liveTexture=null;lastRefresh=null;active=assets.get(key);vehicle=key;scene.add(active.root);
  floor.position.y=new T.Box3().setFromObject(active.root).min.y-.005;
  el('skins').hidden=key!=='zhonghua';el('project').hidden=key!=='gt';el('camera').value='avant';pose('avant');
  finish(key==='cord'?'vernis':key==='formula'?'satin':'metal');await refresh();atlas();
  draw();lastLoad=performance.now()-start;
}
let pending=Promise.resolve();
function enqueue(fn){
  pending=pending.then(fn).then(()=>{el('info').textContent=(el('vehicle').selectedOptions[0]?.text || vehicle)+' · '+el('light').selectedOptions[0].text;})
    .catch(e=>{el('info').textContent=e.message;console.error(e);throw e;});
  // Une erreur de lecture laisse les contrôles disponibles pour une nouvelle tentative.
  const result=pending;pending=result.catch(()=>{});return result;
}
function resetExposure(){renderer.toneMappingExposure=2**Number(el('exposure').value);el('ev').value=el('exposure').value;draw();}
el('vehicle').onchange=()=>enqueue(()=>loadVehicle(el('vehicle').value));
el('skin').onchange=el('refresh').onclick=()=>enqueue(async()=>{await refresh();atlas();});
el('light').onchange=()=>enqueue(()=>environment(el('light').value));el('finish').onchange=()=>finish(el('finish').value);
el('rough').oninput=el('metal').oninput=repaint;el('exposure').oninput=resetExposure;
el('camera').onchange=()=>pose(el('camera').value);el('uv').onchange=atlas;
resetExposure();
const ready=enqueue(async()=>{
  const start=performance.now();
  await Promise.all([
    environment('studio').then(()=>{loadTimes.lightMs=performance.now()-start}),
    settings.get('car')==='automesh-project'
      ? (active={root:new T.Group(),surfaces:[],meshes:[],body:[]})
      : loadVehicle(settings.get('car'))
  ]);
  initializing=false;
  resize();
  loadTimes.drawMs=performance.now()-start;
  await new Promise(resolve=>requestAnimationFrame(resolve));
  loadTimes.sceneMs=performance.now()-start;
});
const gl=renderer.getContext();
async function bench(n=45){
  const ext=gl.getExtension('EXT_disjoint_timer_query_webgl2'),queries=[],submits=[];
  const saved=camera.position.clone(),offset=saved.clone().sub(controls.target),up=new T.Vector3(0,1,0);
  let first;const raf=()=>new Promise(r=>requestAnimationFrame(r));
  await raf();first=performance.now();
  for(let i=0;i<n;i++){await raf();let q;
    if(ext){q=gl.createQuery();gl.beginQuery(ext.TIME_ELAPSED_EXT,q);}
    const t=performance.now();
    camera.position.copy(offset).applyAxisAngle(up,i*.003).add(controls.target);camera.lookAt(controls.target);
    draw();submits.push(performance.now()-t);
    if(ext){gl.endQuery(ext.TIME_ELAPSED_EXT);queries.push(q);}
  }
  gl.finish();const elapsed=performance.now()-first;camera.position.copy(saved);controls.update();draw();
  await raf();const samples=[];
  for(const q of queries){
    if(gl.getQueryParameter(q,gl.QUERY_RESULT_AVAILABLE)&&!gl.getParameter(ext.GPU_DISJOINT_EXT))samples.push(gl.getQueryParameter(q,gl.QUERY_RESULT)/1e6);
    gl.deleteQuery(q);
  }
  const avg=a=>a.length?a.reduce((s,v)=>s+v,0)/a.length:null;
  const dbg=gl.getExtension('WEBGL_debug_renderer_info');
  return {frames:n,fps:1000*n/elapsed,interval_ms:elapsed/n,soumission_js_ms:avg(submits),gpu_ms:avg(samples),requetes_gpu_valides:samples.length,
    renderer:dbg?gl.getParameter(dbg.UNMASKED_RENDERER_WEBGL):gl.getParameter(gl.RENDERER),triangles:renderer.info.render.triangles,
    charge_ms:lastLoad,actualisation_ms:lastRefresh,texture_revision:revision};
}
function uvAttribute(){const n=Number((profileMap[vehicle]?.channel||'TEXCOORD_0').slice(9));return n?'uv'+n:'uv'}
window.workshop={
 fromUV(u,v){
  const hits=[];
  for(const obj of active.surfaces){
    const g=obj.geometry,a=g.attributes[uvAttribute()],p=g.attributes.position,ix=g.index;if(!a)continue;
    for(let i=0;i<(ix?.count??a.count);i+=3){
      const ids=[0,1,2].map(j=>ix?ix.getX(i+j):i+j),uvs=ids.map(j=>new T.Vector2(a.getX(j),a.getY(j)));
      const shift=Math.floor(uvs.reduce((s,k)=>s+k.y,0)/3),pt=new T.Vector3(u,v+shift,0);
      const uv3=uvs.map(q=>new T.Vector3(q.x,q.y,0)),bc=new T.Vector3();
      if(!T.Triangle.getBarycoord(pt,...uv3,bc)||Math.min(bc.x,bc.y,bc.z)<0)continue;
      const verts=ids.map(j=>obj.localToWorld(new T.Vector3().fromBufferAttribute(p,j)));
      const pos=verts[0].clone().multiplyScalar(bc.x).addScaledVector(verts[1],bc.y).addScaledVector(verts[2],bc.z);
      const normal=new T.Triangle(...verts).getNormal(new T.Vector3());hits.push({pos,normal,face:i/3,node:obj.name});
    }
  }
  if(hits.length!==1)return null;const {pos,normal,face,node}=hits[0];controls.target.copy(pos);camera.position.copy(pos).addScaledVector(normal,2.4);controls.update();draw();
  return {point:[pos.x,-pos.z,pos.y],direction:[normal.x,-normal.z,normal.y],uv:[u,v],face,node};
 },
 pick(x,y){
  const box=renderer.domElement.getBoundingClientRect(),ray=new T.Raycaster();
  ray.setFromCamera(new T.Vector2((x-box.left)/box.width*2-1,1-(y-box.top)/box.height*2),camera);
  const hit=ray.intersectObject(active.root,true)[0];if(!hit||!active.surfaces.includes(hit.object))return null;
  const n=hit.face.normal.clone().applyNormalMatrix(new T.Matrix3().getNormalMatrix(hit.object.matrixWorld)).normalize();
  const p=hit.point;const g=hit.object.geometry,uv=g.attributes[uvAttribute()],pos=g.attributes.position;const local=hit.object.worldToLocal(p.clone());const ids=[hit.face.a,hit.face.b,hit.face.c];const f=ids.map(i=>new T.Vector3().fromBufferAttribute(pos,i));const bc=T.Triangle.getBarycoord(local,...f,new T.Vector3());if(!bc||!uv)return null;const pickedUV=ids.reduce((sum,id,i)=>sum.addScaledVector(new T.Vector2().fromBufferAttribute(uv,id),bc.getComponent(i)),new T.Vector2());return {point:[p.x,-p.z,p.y],direction:[n.x,-n.z,n.y],uv:[pickedUV.x,((pickedUV.y%1)+1)%1],face:hit.faceIndex,node:hit.object.name};
 },
 async texture(url){const next=await requestTexture(url);const old=liveTexture;liveTexture=next;repaint();atlas();old?.dispose();},
 has:k=>assets.has(k),atlas,stats:()=>({vehicle}),async load(k){el('vehicle').value=k;await loadVehicle(k);},
 async imported(url,name){
 const g=await new GLTFLoader().loadAsync(url);const surfaces=[];g.scene.traverse(o=>{if(o.isMesh&&o.geometry.attributes.uv)surfaces.push(o)});
 if(!surfaces.length)throw Error('Modèle sans UV');assets.set(name,{root:g.scene,body:[],surfaces});await loadVehicle(name);
 },
 high(){const size=renderer.getSize(new T.Vector2());try{renderer.setSize(3840,2160,false);camera.aspect=16/9;camera.updateProjectionMatrix();draw();return renderer.domElement.toDataURL('image/png').split(',')[1]}finally{resize()}}
};
var documentCanvas;
workshop.patches=async function(state){
 const size=state.size;
 const bytes=s=>Uint8Array.fromBase64?Uint8Array.fromBase64(s):Uint8Array.from(atob(s),c=>c.charCodeAt(0));
 if(state.full){
   documentCanvas=document.createElement('canvas');documentCanvas.width=documentCanvas.height=size;documentCanvas.dataset.profile=vehicle;
   const img=await createImageBitmap(new Blob([bytes(state.tiles[0][4])],{type:'image/png'}));
   documentCanvas.getContext('2d').drawImage(img,0,0);img.close();
   const old=liveTexture;liveTexture=new T.CanvasTexture(documentCanvas);liveTexture.flipY=false;
   liveTexture.channel=Number((profileMap[vehicle]?.channel||'TEXCOORD_0').slice(9));liveTexture.generateMipmaps=false;liveTexture.minFilter=T.LinearFilter;liveTexture.colorSpace=T.SRGBColorSpace;
   liveTexture.wrapS=liveTexture.wrapT=T.RepeatWrapping;repaint();old?.dispose();
 }else{
   if(liveTexture?.image!==documentCanvas){const old=liveTexture;liveTexture=new T.CanvasTexture(documentCanvas);liveTexture.flipY=false;liveTexture.channel=Number((profileMap[vehicle]?.channel||'TEXCOORD_0').slice(9));liveTexture.generateMipmaps=false;liveTexture.minFilter=T.LinearFilter;liveTexture.colorSpace=T.SRGBColorSpace;liveTexture.wrapS=liveTexture.wrapT=T.RepeatWrapping;repaint();old?.dispose()}
   const gl=renderer.getContext(),timer=window.measureTexture&&gl.getExtension('EXT_disjoint_timer_query_webgl2'),query=timer&&gl.createQuery();
   if(query)gl.beginQuery(timer.TIME_ELAPSED_EXT,query);
   for(const [x,y,w,h,encoded] of state.tiles){
     const data=bytes(encoded);documentCanvas.getContext('2d').putImageData(new ImageData(new Uint8ClampedArray(data.buffer),w,h),x,y);
     const tile=new T.DataTexture(data,w,h);tile.colorSpace=T.SRGBColorSpace;renderer.copyTextureToTexture(tile,liveTexture,null,new T.Vector2(x,y));tile.dispose()
   }
   if(query){gl.endQuery(timer.TIME_ELAPSED_EXT);window.textureTimer=new Promise(resolve=>{
     let frames=0;function read(){if(gl.getQueryParameter(query,gl.QUERY_RESULT_AVAILABLE)){const ms=gl.getParameter(timer.GPU_DISJOINT_EXT)?null:gl.getQueryParameter(query,gl.QUERY_RESULT)/1e6;gl.deleteQuery(query);resolve(ms)}
     else if(++frames>100){gl.deleteQuery(query);resolve(null)}else requestAnimationFrame(read)}requestAnimationFrame(read)
   })}
   draw()
 }
 atlas()
};
workshop.navigation=enabled=>{controls.enabled=enabled};
const world=v=>new T.Vector3(v[0],v[2],-v[1]);
workshop.anchor=p=>{const v=world(p).project(camera),rect=renderer.domElement.getBoundingClientRect();return [rect.left+(v.x+1)*rect.width/2,rect.top+(1-v.y)*rect.height/2]};
let ghost=null;
workshop.preview=(image,hit,width,angle)=>{
 if(!image||!hit)return;
 if(!ghost||ghost.userData.image!==image){
   workshop.endPreview();const map=new T.Texture(image);map.colorSpace=T.SRGBColorSpace;map.needsUpdate=true;
   ghost=new T.Mesh(new T.PlaneGeometry(1,1),new T.MeshBasicMaterial({map,transparent:true,depthWrite:false,polygonOffset:true,polygonOffsetFactor:-2}));ghost.userData.image=image;scene.add(ghost)
 }
 const normal=world(hit.direction).normalize(),up=Math.abs(hit.direction[2])>.95?new T.Vector3(0,0,-1):new T.Vector3(0,1,0);
 const right=up.cross(normal).normalize();up.crossVectors(normal,right);
 ghost.quaternion.setFromRotationMatrix(new T.Matrix4().makeBasis(right,up,normal));ghost.rotateZ(angle*Math.PI/180);
 ghost.position.copy(world(hit.point)).addScaledVector(normal,.005);ghost.scale.set(width,width*image.height/image.width,1);draw()
};
workshop.endPreview=()=>{if(!ghost)return;scene.remove(ghost);ghost.material.map.dispose();ghost.material.dispose();ghost.geometry.dispose();ghost=null;draw()};
workshop.surfaceMotion=(x,y,hit)=>{
 const b=renderer.domElement.getBoundingClientRect(),ray=new T.Raycaster();ray.setFromCamera(new T.Vector2(2*(x-b.left)/b.width-1,1-2*(y-b.top)/b.height),camera);
 const p=new T.Vector3(),plane=new T.Plane().setFromNormalAndCoplanarPoint(world(hit.direction),world(hit.point));
 return ray.ray.intersectPlane(plane,p)?{...hit,point:[p.x,-p.z,p.y]}:hit
};
workshop.canvas=()=>documentCanvas;workshop.restoreTexture=()=>workshop.patches({size:documentCanvas.width,full:false,tiles:[]});

workshop.checkPixels=()=>{
 const gl=renderer.getContext(),fb=gl.createFramebuffer(),prior=gl.getParameter(gl.FRAMEBUFFER_BINDING);
 gl.bindFramebuffer(gl.FRAMEBUFFER,fb);const n=documentCanvas.width,h=documentCanvas.height,out=new Uint8Array(n*h*4);
 try{gl.framebufferTexture2D(gl.FRAMEBUFFER,gl.COLOR_ATTACHMENT0,gl.TEXTURE_2D,renderer.properties.get(liveTexture).__webglTexture,0);
 if(gl.checkFramebufferStatus(gl.FRAMEBUFFER)!==gl.FRAMEBUFFER_COMPLETE)throw Error('Framebuffer incomplet');gl.readPixels(0,0,n,h,gl.RGBA,gl.UNSIGNED_BYTE,out)
 }finally{gl.bindFramebuffer(gl.FRAMEBUFFER,prior);gl.deleteFramebuffer(fb)}
 const expected=active.decals?liveTexture.image.data:documentCanvas.getContext('2d').getImageData(0,0,n,n).data;let different=0;for(let i=0;i<out.length;i++)if(out[i]!==expected[i])different++;return {octets:out.length,different}
};


// Les vignettes de projet utilisent la scène active et son composite.
workshop.backdrop=key=>{
 const [sky,ground]=({dark:[0x1b242c,0x1c242c],gray:[0x898e94,0x66696d],light:[0xf0f2f4,0xcacdd0]})[key];
 scene.background.setHex(sky);scene.fog.color.setHex(sky);floor.material.color.setHex(ground);draw()
};
// Contour du plan de projection. Le cache de peinture reste indépendant des guides.


// Seule la vue du laboratoire est hébergée. ODL possède le document et les commandes.
const send=(type,data={})=>chrome.webview.postMessage({type,...data});
renderer.debug.onShaderError=(ctx,program,vertex,fragment)=>{
  const message=[ctx.getShaderInfoLog(vertex),ctx.getShaderInfoLog(fragment),ctx.getProgramInfoLog(program)].filter(Boolean).join(' ');
  send('error',{message:'Matériau WebGL · '+message.slice(0,1000)});
};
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
let surfaceMode=null,hovered=null,overlays=[],dragged=false;
const hint=document.createElement('div');
hint.style.cssText='position:fixed;z-index:10000;pointer-events:none;background:#17191ced;color:white;padding:7px;border-radius:4px;max-width:320px;font:14px sans-serif';
hint.hidden=true;document.body.appendChild(hint);
function raySurface(x,y){
  const caster=new T.Raycaster();
  caster.setFromCamera(new T.Vector2(x,y),camera);
  return caster.intersectObjects(active.meshes,false).find(h=>h.object.visible);
}
function surfaceUnder(e){
  const r=surf.getBoundingClientRect();
  return raySurface((e.clientX-r.left)*2/r.width-1,1-(e.clientY-r.top)*2/r.height)?.object.userData.odl.material;
}
function tint(id=null){
  hovered=id;
  for(const item of overlays){item.removeFromParent();item.material.dispose()}
  overlays=[];
  hint.hidden=id==null;
  if(surfaceMode)for(const obj of active.meshes){
    const index=obj.userData.odl.material;
    const selected=surfaceMode.ids.includes(index);
    if(!selected&&id!==index)continue;
    const item=new T.Mesh(obj.geometry,new T.MeshBasicMaterial({color:selected?0xffac1a:0x00bdeb,
      side:T.DoubleSide,transparent:true,opacity:.54,depthWrite:false,polygonOffset:true,polygonOffsetFactor:-2,polygonOffsetUnits:-2}));
    item.renderOrder=999;item.raycast=()=>{};obj.add(item);overlays.push(item);
  }
  draw();
}
surf.addEventListener('pointerdown',()=>{if(photo)return;dragged=false;if(surfaceMode)tint()});
surf.addEventListener('pointerleave',()=>{if(!photo&&surfaceMode)tint()});
surf.addEventListener('pointermove',e=>{
  if(photo||!surfaceMode)return;
  if(e.buttons){if(startPointer&&Math.hypot(e.clientX-startPointer[0],e.clientY-startPointer[1])>=4)dragged=true;return}
  const id=surfaceUnder(e)??null;
  if(id!==hovered)tint(id);
  if(id!=null){
    hint.textContent=surfaceMode.labels[id]??'Non déterminé';
    hint.style.left=Math.max(0,Math.min(innerWidth-340,e.clientX+15))+'px';
    hint.style.top=Math.max(0,Math.min(innerHeight-80,e.clientY+15))+'px';
  }
});
surf.addEventListener('pointerdown',e=>startPointer=e.button===0?[e.clientX,e.clientY]:null);
surf.addEventListener('click',e=>{
  if(photo)return;
  if(surfaceMode){
    if(startPointer&&!dragged&&Math.hypot(e.clientX-startPointer[0],e.clientY-startPointer[1])<4){
      const material=surfaceUnder(e);
      if(material!=null)send('surface',{material,toggle:e.ctrlKey||e.metaKey});
    }
    return;
  }
  if(startPointer&&Math.hypot(e.clientX-startPointer[0],e.clientY-startPointer[1])<4)
    send('place',{h:workshop.pick(e.clientX,e.clientY),...(e.shiftKey?{copy:true}:{})})
});
async function digest(a){
  const bytes=await crypto.subtle.digest('SHA-256',a);
  return Array.from(new Uint8Array(bytes),b=>b.toString(16).padStart(2,'0')).join('')
}
const surfaceMap={value:null}, effectMap={value:null}, paletteMap={value:null}, finishGuard={value:null};
let compareOriginal=false;
// All three maps hold linear data. vMapUv follows the paint texture's actual UV channel.
function bindFinish(m){
  const enabled=!!surfaceMap.value&&!compareOriginal;
  if(enabled===m.userData.odlFinish)return;
  m.userData.odlFinish=enabled;
  // StandardMaterial.copy replaces the defines of the physical wrapper. Restore them only in finish mode.
  if(enabled){m.userData.odlDefines=m.defines;m.defines={...m.defines,PHYSICAL:''};}
  else m.defines=m.userData.odlDefines??m.defines;
  m.customProgramCacheKey=()=>enabled?'odl-paint-1':'';
  m.onBeforeCompile=enabled?shader=>{
    Object.assign(shader.uniforms,{odlSurface:surfaceMap,odlEffect:effectMap,odlPalette:paletteMap,odlGuard:finishGuard});
    const body=T.ShaderChunk.lights_physical_fragment
      .replace('material.clearcoat = clearcoat;', 'material.clearcoat = odlP.b;')
      .replace('material.clearcoatRoughness = clearcoatRoughness;', 'material.clearcoatRoughness = odlP.a;')
      .replace('specularIntensityFactor = specularIntensity;', 'specularIntensityFactor = odlReflect;');
    shader.fragmentShader='uniform sampler2D odlSurface,odlEffect,odlPalette,odlGuard;\n'+shader.fragmentShader
      .replace('#include <lights_physical_fragment>',`
        vec4 odlP=texture2D(odlSurface,vMapUv);
        vec4 odlFx=texture2D(odlEffect,vMapUv);
        bool guard=texture2D(odlGuard,vMapUv).r>0.;
        float odlReflect=guard?1.:odlFx.r*2.;
        if(guard)odlP=vec4(roughnessFactor,metalnessFactor,clearcoat,clearcoatRoughness);
        roughnessFactor=odlP.r;metalnessFactor=odlP.g;
        int idx=int(round(odlFx.g*255.))+256*int(round(odlFx.b*255.));
        ivec2 addr=ivec2((idx%256)*3,idx/256);
        vec4 spec=texelFetch(odlPalette,addr,0);
        vec3 tint=texelFetch(odlPalette,addr+ivec2(1,0),0).rgb;
        float angle=texelFetch(odlPalette,addr+ivec2(2,0),0).r;
        int kind=guard?0:int(spec.x);
        float facing=clamp(dot(normal,normalize(vViewPosition)),0.,1.);
        if(kind==3){
          vec2 cell=floor(vMapUv*4096./(0.7+spec.z*5.));
          float seed=fract(sin(dot(mod(cell,4096.),vec2(12.9898,78.233)))*43758.54);
          float dust=step(1.-spec.w*.55,seed)*spec.y;
          float sparkle=pow(max(0.,cos(seed*94.+facing*12.)),6.)*dust;
          roughnessFactor=mix(roughnessFactor,.065,sparkle);
          normal=normalize(normal+vec3(seed-.5,fract(seed*46.)-.5,0.)*dust*.43);
          diffuseColor.rgb+=tint*sparkle*.23;
        }else if(kind==4){
          diffuseColor.rgb=mix(diffuseColor.rgb,tint,spec.y*pow(1.-facing,1.55));
        }else if(kind==5){
          diffuseColor.rgb=mix(diffuseColor.rgb,tint,spec.y);
        }else if(kind==6){
          vec2 weave=mat2(cos(angle),sin(angle),-sin(angle),cos(angle))*vMapUv*(500./(.45+spec.z*5.));
          bool vertical=mod(floor(weave.x)+floor(weave.y),4.)<2.;
          float u=vertical?weave.x:weave.y;
          float fibre=sin(fract(u)*3.14159);
          float tone=.014+.052*fibre*fibre+.009*cos(u*25.13);
          diffuseColor.rgb=mix(diffuseColor.rgb,vec3(tone)*vec3(.94,1.,1.05),spec.y);
          roughnessFactor+=.09*(.5-fibre)*spec.y;
        }
        `+body);
  }:()=>{};
  m.needsUpdate=true;
}
async function setFinish(q){
  async function unpack(data,linear,mask=false){
    const packed=Uint8Array.fromBase64?Uint8Array.fromBase64(data):Uint8Array.from(atob(data),c=>c.charCodeAt(0));
    const raw=await new Response(new Blob([packed]).stream().pipeThrough(new DecompressionStream('gzip'))).arrayBuffer();
    const side=mask?q.side:q.size;
    if(raw.byteLength!==(mask?1:4)*side*side)throw Error('Carte matière incomplète');
    const t=new T.DataTexture(new Uint8Array(raw),side,side,mask?T.RedFormat:T.RGBAFormat);
    if(linear)t.magFilter=t.minFilter=T.LinearFilter;
    t.wrapS=t.wrapT=T.RepeatWrapping;t.needsUpdate=true;return t;
  }
  const prior=[surfaceMap.value,effectMap.value,paletteMap.value];
  if(q.size){
    if(q.guard){finishGuard.value?.dispose();finishGuard.value=await unpack(q.guard,false,true);}
    const h=Math.ceil(q.palette.length/256),p=new Float32Array(768*h*4);
    q.palette.forEach((f,i)=>p.set([f.kind,f.strength/100,f.size/100,f.density/100,...new T.Color(f.tint).toArray(),1,f.angle*Math.PI/180],12*i));
    [surfaceMap.value,effectMap.value]=await Promise.all([unpack(q.surface,true),unpack(q.effects,false)]);
    paletteMap.value=new T.DataTexture(p,768,h,T.RGBAFormat,T.FloatType);
    paletteMap.value.needsUpdate=true;
  }else surfaceMap.value=effectMap.value=paletteMap.value=null;
  for(const entry of active.body)bindFinish(entry.mat);
  draw();prior.forEach(t=>t?.dispose());await new Promise(r=>requestAnimationFrame(r));send('finish');
}
controls.addEventListener('end',()=>{if(active?.decals)send('orbit',{eye:camera.position.toArray(),aim:controls.target.toArray()})});
let islandPicker=false,islandMethod=0;
function markIslands(q){
  if(!active?.decals)return;
  islandPicker=q.pick;islandMethod=q.mode;
  const ids=new Set(q.ids);let marked=0;
  for(const mesh of active.surfaces){
    const data=mesh.userData.odl;
    if(data.light){mesh.remove(data.light);data.light.geometry.dispose();data.light.material.dispose();data.light=null}
    if(!ids.size||!data.labels)continue;
    const geometry=new T.BufferGeometry(),indices=[];
    geometry.setAttribute('position',mesh.geometry.attributes.position);
    const index=mesh.geometry.index;
    data.labels.forEach((id,j)=>{
      if(ids.has(id))for(let k=3*j;k<3*j+3;k++)indices.push(index?index.getX(k):k);
    });
    marked+=indices.length/3;if(!indices.length)continue;
    geometry.setIndex(indices);
    const mat=new T.MeshBasicMaterial({color:0xffab22,transparent:true,opacity:.5,depthWrite:false,
      side:T.DoubleSide,polygonOffset:true,polygonOffsetFactor:-3,polygonOffsetUnits:-3});
    data.light=new T.Mesh(geometry,mat);data.light.renderOrder=10;
    data.light.raycast=()=>{};mesh.add(data.light);
  }
  draw();send("marked",{marked});
}
let startPick=null;
renderer.domElement.addEventListener('pointerdown',e=>{startPick=[e.clientX,e.clientY]},true);
renderer.domElement.addEventListener('pointerup',e=>{
  if(photo||surfaceMode||!active?.decals||(!islandPicker&&!e.altKey)||!startPick||Math.hypot(startPick[0]-e.clientX,startPick[1]-e.clientY)>5)return;
  const r=renderer.domElement.getBoundingClientRect();
  pickIsland((e.clientX-r.left)*2/r.width-1,1-(e.clientY-r.top)*2/r.height,e.ctrlKey);
},true);
function pickIsland(x,y,toggle,proof=false){
  const hit=raySurface(x,y);
  if(!hit)return false;
  const data=hit.object.userData.odl;
  if(proof&&!data.labels?.[hit.faceIndex])return false;
  const ids=islandMethod===1?active.surfaces.flatMap(o=>o.userData.odl.labels||[]):
    islandMethod===2?data.labels||[]:[data.labels?.[hit.faceIndex]].filter(Boolean);
  send('island',{material:data.material,ids:[...new Set(ids)],toggle});
  return true;
}

// The notice is HTML outside the rendering canvas, including in photo mode.
// Keep the technical calibration status independent of this description.
function previewPurpose(q){
  if(document.getElementById('odl-preview-purpose'))return;
  const notice=document.createElement('aside'),style=document.createElement('style');
  notice.id='odl-preview-purpose';
  style.textContent=`
    #odl-preview-purpose{position:fixed;left:8px;bottom:7px;z-index:502;display:flex;align-items:center;gap:6px;
      background:#111b26dc;color:#e5edf6;font:12px/1.35 "Segoe UI",sans-serif;border-radius:6px;padding:2px 8px;max-width:90vw}
    #odl-preview-purpose button{cursor:pointer;background:none;color:inherit;font:17px/1.2 "Segoe UI Symbol",sans-serif;border:none;padding:0 2px}
    #odl-preview-purpose p{display:none;position:absolute;left:0;bottom:100%;margin:0 0 6px;padding:15px 18px;font-size:14px;line-height:1.45;
      white-space:pre-line;background:#162333;color:#fff;border-radius:9px;box-shadow:0 6px 22px #0005;width:min(380px,78vw);pointer-events:none}
    #odl-preview-purpose:has(button:hover) p,#odl-preview-purpose.open p{display:block}
    body.photo #odl-preview-purpose{top:9px;bottom:auto;left:10px}
    body.photo #odl-preview-purpose p{top:100%;bottom:auto;margin-top:6px}
    body:not(.photo):has(#odl-modeler:not([hidden])) #odl-preview-purpose{bottom:3px;left:auto;right:110px;color:var(--muted,#d1dfed);background:none}
    body:not(.photo):has(#odl-modeler.am-light) #odl-preview-purpose{color:#334963}
    body:not(.photo):has(#odl-modeler) #odl-preview-purpose p{left:auto;right:0}
    body:has(#odl-preview-purpose) .am-message{max-width:calc(100vw - 490px)}
  `;
  const button=document.createElement('button'),label=document.createElement('span'),info=document.createElement('p');
  label.textContent=q.label;button.textContent='ⓘ';info.textContent=q.info;info.id='odl-preview-info';
  button.setAttribute('aria-label',q.label);button.setAttribute('aria-describedby',info.id);
  const open=value=>{notice.classList.toggle('open',value);button.setAttribute('aria-expanded',String(value))};
  open(false);button.onclick=()=>open(!notice.classList.contains('open'));button.onblur=()=>open(false);
  notice.ondblclick=e=>e.stopPropagation();
  notice.append(button,label,info,style);document.body.append(notice);
}
async function processMessage(q){
  if(q.op==='previewPurpose'){previewPurpose(q);return}
  if(q.op==='modelOpen'&&!photo&&!modeler){
    controls.enabled=false;
    try {
      const {openModeler}=await import('./modeler.js');
      modeler=await openModeler({renderer,active,liveTexture,environment:scene.environment,send,q});
      modeler.resize();send('modelReady');
    }catch(error){
      modeler?.dispose();modeler=null;controls.enabled=true;resize();
      send('modelFail',{message:String(error.stack||error)});
    }
    return;
  }
  if(q.op==='modelClose'){
    modeler?.dispose();modeler=null;controls.enabled=true;resize();return;
  }
  if(q.op.startsWith('model')){modeler?.message(q);return}
  if(q.op==='photoOpen'&&!photo){
    try{
      const {openRoom}=await import('./photo.js');
      controls.enabled=false;
      const preview=modeler?.preview();
      photo=openRoom({renderer,active:preview||active,studio:environments.get('studio').texture,pmrem,views,vehicle,send,q});
      photo.resize();
    }catch(error){modeler?.resume();controls.enabled=!modeler;send('error',{message:String(error)});send('photoExit')}
    return;
  }
  if(q.op==='photoClose'&&photo){
    photo.dispose();photo=null;modeler?.resume();controls.enabled=!modeler;resize();return;
  }
  if(q.op.startsWith('photo')){photo?.message(q);return}
  if(q.op==='surfaceMode'){surfaceMode=q.enabled?q:null;tint();return}
  if(q.op==='teamImage'){
    for(const o of overlays)o.visible=false;
    let png='',temporary;
    try{
      const packed=Uint8Array.fromBase64?Uint8Array.fromBase64(q.data):Uint8Array.from(atob(q.data),c=>c.charCodeAt(0));
      if(active.decals){
        const stream=new Blob([packed]).stream().pipeThrough(new DecompressionStream('gzip'));
        const rgba=new Uint8Array(await new Response(stream).arrayBuffer());
        if(rgba.length!==4*q.width*q.height)throw Error('Dimensions UV');
        temporary=new T.DataTexture(rgba,q.width,q.height);
      }else{
        const bitmap=await createImageBitmap(new Blob([packed],{type:'image/png'}));
        temporary=new T.Texture(bitmap);
      }
      temporary.flipY=false;
      temporary.channel=liveTexture.channel;
      temporary.wrapS=temporary.wrapT=T.RepeatWrapping;
      temporary.magFilter=temporary.minFilter=T.LinearFilter;
      temporary.generateMipmaps=false;
      temporary.colorSpace=T.SRGBColorSpace;
      temporary.needsUpdate=true;
      const saved=liveTexture;
      try{
        liveTexture=temporary;repaint();draw();
        png=renderer.domElement.toDataURL('image/png').split(',')[1];
      }finally{liveTexture=saved;repaint();draw()}
    }catch{png=''}
    finally{
      temporary?.image?.close?.();temporary?.dispose();
      for(const o of overlays)o.visible=true;draw();send('teamImage',{id:q.id,png});
    }
    return;
  }
  if(q.op==='orbit'){
    camera.position.fromArray(q.eye);controls.target.fromArray(q.aim);controls.update();draw();return;
  }
  if(q.op==='pickProof'){
    for(let y=0;y<.8;y+=.08)for(let x=0;x<.9;x+=.08)
      for(const sign of [-1,1])if(pickIsland(sign*x,-y,false,true))return;
    return;
  }
  if(q.op==='islands'){
    if(q.faces)for(const obj of active.surfaces)obj.userData.odl.labels=q.faces[obj.userData.odl.primitive];
    markIslands(q);return;
  }
  if(q.op==='materialView'){
    for(const obj of active.meshes)obj.visible=q.slot==null||(obj.userData.odl.material===q.slot)!==!!q.hide;
    draw();return;
  }
  if(q.op==='finish')await setFinish(q);
  if(q.op==='compare'){compareOriginal=q.original;for(const entry of active.body)bindFinish(entry.mat);draw();send('finish')}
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
    if(active.decals){
      const packed=Uint8Array.fromBase64?Uint8Array.fromBase64(q.data):Uint8Array.from(atob(q.data),c=>c.charCodeAt(0));
      const stream=new Blob([packed]).stream().pipeThrough(new DecompressionStream('gzip'));
      const rgba=new Uint8Array(await new Response(stream).arrayBuffer());
      for(const decal of active.decals){
        const surface=decal.userData.surface;
        surface.map=q.sourceVisible===false?null:decal.userData.base;
        surface.needsUpdate=true;
      }
      if(rgba.length!==4*q.size*q.height)throw Error('Texture incomplète');
      documentCanvas={width:q.size,height:q.height};
      const old=liveTexture;
      liveTexture=new T.DataTexture(rgba,q.size,q.height);
      liveTexture.colorSpace=T.SRGBColorSpace;
      liveTexture.wrapS=liveTexture.wrapT=T.RepeatWrapping;
      liveTexture.magFilter=liveTexture.minFilter=T.LinearFilter;
      liveTexture.needsUpdate=true;
      if(q.verify)renderer.initTexture(liveTexture);
      repaint();old?.dispose();
    }else await workshop.patches({size:q.size,full:true,tiles:[[0,0,q.size,q.size,q.data]]});
    const result={id:q.id,ms:performance.now()-t};
    if(released!=null){result.releaseToTextureMs=performance.now()-released;released=null}
    if(q.verify){
      result.digest=await digest(active.decals?liveTexture.image.data:workshop.canvas().getContext('2d').getImageData(0,0,q.size,q.size).data);
      result.gpu=workshop.checkPixels()
    }
    if(q.id===1)await new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(resolve)));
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
try{await ready}catch(error){send('error',{message:String(error)});throw error}
workshop.backdrop('gray');
if(active.decals||vehicle?.startsWith('native-')){
  const thumb=document.createElement('canvas');
  thumb.width=360;thumb.height=204;
  const k=Math.min(360/renderer.domElement.width,204/renderer.domElement.height);
  const w=renderer.domElement.width*k,h=renderer.domElement.height*k;
  draw();
  thumb.getContext('2d').drawImage(renderer.domElement,(360-w)/2,(204-h)/2,w,h);
  send('thumbnail',{png:thumb.toDataURL('image/png').split(',')[1]});
}
chrome.webview.addEventListener('message',e=>{
  pending=pending.then(()=>processMessage(e.data)).catch(err=>send('error',{message:err.stack||String(err)}))
});
const count=obj=>(obj.geometry.index?.count??obj.geometry.attributes.position.count)/3;
const rendererInfo=gl.getExtension('WEBGL_debug_renderer_info');
send('ready',{vehicle,loadTimes,renderer:gl.getParameter(rendererInfo?.UNMASKED_RENDERER_WEBGL??gl.RENDERER),
  triangles:active.surfaces.reduce((s,o)=>s+count(o),0),nodes:active.surfaces.map(o=>o.name)});

addEventListener('keydown',e=>{if(photo||modeler)return;if(e.key==='Escape'&&surfaceMode){surfaceMode=null;tint();send('surfaceExit');return}if(e.key==='Escape'||e.key==='F11'){e.preventDefault();send('exit')}});
addEventListener('dblclick',()=>{if(!modeler&&!photo&&!surfaceMode)send('exit')});

async function studies(){
 const b=new T.Box3().setFromObject(active.root),span=b.getSize(new T.Vector3());
 const z=vehicle==='zhonghua';
 const images=[];
 for(const variant of [0,1]){
  const old=active.surfaces.map(o=>o.material);
  for(const o of active.surfaces){
    const m=o.material=o.material.clone();
    m.color.set(0xffffff);m.specularColor.set(0xffffff);m.map=null;
    m.onBeforeCompile=s=>{
      s.vertexShader='varying vec3 at;\n'+s.vertexShader.replace('#include <project_vertex>','#include <project_vertex>\n at=(modelMatrix*vec4(transformed,1.)).xyz;');
      s.fragmentShader='varying vec3 at;\n'+s.fragmentShader.replace('#include <map_fragment>',`
        float u=(${b.max.z.toFixed(5)}-at.z)/${span.z.toFixed(5)};
        float h=(at.y-(${b.min.y.toFixed(5)}))/${span.y.toFixed(5)};
        float w=abs(at.x)*2.0/${span.x.toFixed(5)};
        vec3 ice=vec3(.93,.88,.68), ink=vec3(.005,.015,.045), mint=vec3(.0,.68,.53),fire=vec3(1.,.1,.023), gold=vec3(1.,.61,.01);
        vec3 c;
        ${z?(!variant?`
          float t=h+u*.36;
          c=t<.54?ink:ice;
          if(t>.465 && t<.57)c=mint;
          if(t>.47 && t<.485)c=ice;
          if(u<.36 && t>.57)c=mint;
          if(abs(u-.30+h*.2)<.018)c=ink;
          if(u>.696 && w<.17)c=mint;
          if(length(vec2((u-.59)*2.62,h-.389))<.153)c=ice;
        `:`
          c=fire;
          float d=u-h*.24;
          if(d<.32||h<.212)c=ink;
          if(abs(d-.34)<.012 || abs(d-.38)<.012|| abs(d-.42)<.012)c=gold;
          if(h>.69)c=ice;
          if(abs(u-.655)<.062 && abs(h-.39)<.146)c=ink;
          if(u>.77&&w<.24)c=ink;
        `):(!variant?`
          c=ink;float t=w-u*.54;
          if(t<.095)c=ice;
          if(t<.017)c=fire;
          if(w<.068)c=ink;
          if(u<.31)c=ice;
          if(u>.87)c=fire;
        `:`
          c=vec3(.075,.0,.37);
          float t=u+.29*w;
          if(t>.64)c=mint;
          if(t>.76)c=gold;
          if(t>.96)c=vec3(.075,.0,.37);
          if(abs(t-.58)<.022||abs(t-.54)<.008)c=gold;
          if(w<.082)c=ice;
        `)}
        diffuseColor.rgb=c;`);
    };
    m.customProgramCacheKey=()=>vehicle+variant;
  }
  for(const v of ['flanc','avant']){
    pose(v);draw();images.push(renderer.domElement.toDataURL('image/png').split(',')[1])
  }
  active.surfaces.forEach((o,i)=>{o.material.dispose();o.material=old[i]})
 }
 send('studies',{images})
}
