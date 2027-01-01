// SPDX-License-Identifier: GPL-3.0-or-later
import * as T from 'three';
import {OrbitControls} from 'three/addons/controls/OrbitControls.js';
import {panel} from './photoPanel.js';
import {salon} from './photoSalon.js';

const radians=T.MathUtils.degToRad;
const defaults={place:'studio',light:100,ev:0,reflection:65,shadow:80,angle:0,fov:29,
  width:3840,height:2160,format:'png',alpha:false,playing:true,rpm:1.5,reverse:false,sign:true};
const places={
  studio:[0xfff4e8,1.9,.87,50,53],
  alpine:[0xfff8eb,3.2,1.16,-21,25],
  paris:[0xffc18c,2.5,1.23,-25,15],
  barfleur:[0xfff5df,2.7,1.21,-55,42]
};
const store='odl.photo.v1';
export function openRoom({renderer,active,studio,pmrem,views,vehicle,send,q}){
  const settings={...defaults};
  try{Object.assign(settings,JSON.parse(localStorage.getItem(store)))}catch{}
  const canvas=renderer.domElement,view=canvas.parentElement;
  const previous={pixel:renderer.getPixelRatio(),exposure:renderer.toneMappingExposure,
    color:renderer.getClearColor(new T.Color()),alpha:renderer.getClearAlpha()};
  const scene=new T.Scene(),camera=new T.PerspectiveCamera(settings.fov,1,.025,170);
  const orbit=new OrbitControls(camera,canvas);
  orbit.minDistance=.3;orbit.maxDistance=60;
  const car=new T.Group();
  const turntable=new T.Group();
  turntable.add(car);scene.add(turntable);
  // Share the live geometry and paint. Editor handles and UV selections stay in the workshop.
  active.root.updateMatrixWorld(true);
  const decals=new Set(active.decals);
  for(const source of active.meshes){
    function add(mesh){
      const item=new T.Mesh(mesh.geometry,mesh.material);
      item.matrixAutoUpdate=false;item.matrix.copy(mesh.matrixWorld);
      item.castShadow=mesh===source;item.receiveShadow=true;
      item.visible=mesh.visible;item.renderOrder=mesh.renderOrder;
      car.add(item);
    }
    add(source);
    for(const child of source.children)if(decals.has(child.material))add(child);
  }
  const bounds=new T.Box3().setFromObject(car,true);
  const center=bounds.getCenter(new T.Vector3()),size=bounds.getSize(new T.Vector3());
  const scale=4.5/Math.max(size.x,size.y,size.z);
  car.scale.setScalar(scale);car.position.set(-center.x,-bounds.min.y,-center.z).multiplyScalar(scale);
  size.multiplyScalar(scale);
  const target=new T.Vector3(0,size.y*.55,0);
  const front=vehicle==='gt'?1:-1;
  const direction=new T.Vector3(-3.45*front,1,4.55*front);
  const rotation=Math.atan2(-direction.z,-direction.x)-.337;
  const key=new T.DirectionalLight();
  key.castShadow=true;key.shadow.mapSize.set(2048,2048);
  Object.assign(key.shadow.camera,{left:-4,right:4,bottom:-4,top:4,near:.1,far:24});
  key.shadow.camera.updateProjectionMatrix();key.shadow.normalBias=.007;key.shadow.bias=-.00015;
  scene.add(key,key.target);
  const fill=new T.HemisphereLight(0xfffaff,0x92867d,.45);scene.add(fill);
  // Reproject the panorama at ground level. The distant sky follows orientation only.
  const pano=new T.ShaderMaterial({
    side:T.BackSide,depthWrite:false,
    uniforms:{map:{value:null},yaw:{value:rotation},intensity:{value:1}},
    vertexShader:`varying vec3 world;
      void main(){world=(modelMatrix*vec4(position,1.)).xyz;gl_Position=projectionMatrix*viewMatrix*vec4(world,1.);}`,
    fragmentShader:`varying vec3 world;
      uniform sampler2D map;
      uniform float yaw, intensity;
      void main(){
        vec3 ray=normalize(world-cameraPosition);
        vec3 point=cameraPosition+ray*max(cameraPosition.y,.01)/max(.0001,-ray.y);
        // Redistribute the panorama's horizontal resolution towards the principal view.
        float a=mod(atan(ray.z,ray.x)-yaw+3.14159265,6.2831853)-3.14159265;
        float u=.5+atan(2.42*sin(.5*a),cos(.5*a))/3.14159265;
        float v=clamp(.509+1.16*asin(clamp(ray.y,-1.,1.)),.002,.998);
        vec3 color=texture2D(map,vec2(u,v)).rgb;
        float edge=smoothstep(.451,.5,abs(u-.5));
        color=mix(color,texture2D(map,vec2(1.-u,v)).rgb,.5*edge);
        // Keep the horizon rigid and sample only the empty foreground on the road plane.
        vec2 tile=1.-abs(mod(point.xz*vec2(.052,.156)+vec2(.44,.55),2.)-1.);
        vec3 road=texture2D(map,vec2(.04+.92*tile.x,.015+.26*tile.y)).rgb;
        color=mix(color,road,smoothstep(.102,.157,-ray.y));
        gl_FragColor=vec4(color*intensity,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`
  });
  const sky=new T.Mesh(new T.SphereGeometry(78,48,32),pano);sky.renderOrder=-10;scene.add(sky);
  const ground=new T.PlaneGeometry(90,90);
  const shadow=new T.Mesh(ground,new T.ShadowMaterial({opacity:.76,depthWrite:false}));
  shadow.rotation.x=-Math.PI/2;shadow.receiveShadow=true;shadow.renderOrder=3;scene.add(shadow);
  const reflected=new T.WebGLRenderTarget(1024,576,{type:T.HalfFloatType,generateMipmaps:true,minFilter:T.LinearMipmapLinearFilter});
  const mirror=new T.PerspectiveCamera();
  const finish=new T.ShaderMaterial({
    transparent:true,depthWrite:false,uniforms:{image:{value:reflected.texture},amount:{value:0},
      radius:{value:0},footprint:{value:new T.Vector2(size.x,size.z)},contact:{value:.65}},
    vertexShader:`varying vec4 screen;varying vec2 p;
      void main(){p=position.xy;gl_Position=screen=projectionMatrix*modelViewMatrix*vec4(position,1.);}`,
    fragmentShader:`varying vec4 screen;varying vec2 p;
      uniform sampler2D image;uniform float amount,contact,radius;uniform vec2 footprint;
      void main(){
        vec2 uv=screen.xy/screen.w*.5+.5;
        float edge=radius-length(p);
        if(radius>0. && edge<0.)discard;
        vec4 mirror=amount>0.?textureLod(image,vec2(uv.x,1.-uv.y),radius>0.?.65:1.6):vec4(0.);
        float d=length(max(abs(p)-footprint*.35,0.));
        float ao=contact*exp(-d*d*3.5);
        float r=mirror.a*amount*exp(-d*.7);
        gl_FragColor=vec4(mirror.rgb*r/max(.001,r+ao),clamp(ao+r,0.,1.));
        if(radius>0.){
          float rim=exp(-edge*30.);
          float join=1.-smoothstep(.002,.008,abs(edge-.1));
          float index=step(.992,fract(atan(p.y,p.x)*1.9098593+.5));
          vec3 lacquer=vec3(.008,.011,.016)+mirror.rgb*amount*(.38+.62*mirror.a);
          lacquer+=vec3(.95,.68,.39)*(.45*rim+.28*join+.56*index*(1.-smoothstep(.065,.084,edge)));
          gl_FragColor=vec4(lacquer*(1.-ao),1.);
        }
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`
  });
  const floor=new T.Mesh(ground,finish);floor.rotation.x=-Math.PI/2;floor.renderOrder=2;turntable.add(floor);
  let display=null,phase=0,frame=0,lastTime=null;
  function setStage(enabled){
    if(enabled&&!display){
      display=salon(size,studio,pmrem,reflected.texture,direction);
      display.disc=new T.CircleGeometry(display.radius,192);
      scene.add(display.hall,display.paving);
      turntable.add(display.base);
    }
    if(display)display.hall.visible=display.paving.visible=display.base.visible=enabled;
    finish.uniforms.radius.value=enabled?display.radius:0;
    shadow.geometry=enabled?display.disc:ground;
    floor.renderOrder=enabled?-2:2;shadow.renderOrder=enabled?-1:3;
    turntable.rotation.y=enabled?phase:0;
    sky.visible=!enabled;
  }
  function spin(now){
    if(disposed||!settings.playing||settings.place!=='studio')return;
    frame=requestAnimationFrame(spin);
    if(lastTime===null)lastTime=now;
    const elapsed=now-lastTime;
    if(elapsed<1000/30-1)return;
    lastTime=now;
    phase=(phase+Math.min(elapsed,250)*settings.rpm*(settings.reverse?1:-1)*Math.PI/30000)%(2*Math.PI);
    turntable.rotation.y=phase;
    draw();
  }
  function playback(){
    cancelAnimationFrame(frame);lastTime=null;
    if(settings.place==='studio'&&settings.playing)frame=requestAnimationFrame(spin);
  }
  let disposed=false,loading=0,texture=null,ibl=null,auto=true,ready=false;
  const ui=panel(q,settings,{change,fit:()=>fit(),pose,capture,send,reset(){
    phase=turntable.rotation.y=0;Object.assign(settings,defaults);ui.sync();resize();pose('avant');change('place');
  }});
  function illuminate(){
    const [color,power,ambient,azimuth,elevation]=places[settings.place];
    key.position.setFromSphericalCoords(10,radians(90-elevation),radians(azimuth+settings.angle));
    if(settings.place==='studio'&&display){
      scene.environmentRotation.y=radians(settings.angle);
      display.light(settings.light/100,settings.reflection/100,radians(settings.angle));
    }
    key.color.setHex(color);key.intensity=power*settings.light/100;
    fill.intensity=(settings.place==='alpine'?.95:.42)*settings.light/100;
    key.shadow.intensity=settings.shadow/100;
    finish.uniforms.contact.value=settings.shadow*.009;
    finish.uniforms.amount.value=settings.reflection*(settings.place==='studio'?.0065:.00065);
    scene.environmentIntensity=ambient*(.28+settings.reflection*.011)*settings.light/100;
    renderer.toneMappingExposure=2**settings.ev;
    pano.uniforms.intensity.value=(settings.place==='studio'?1:1.04)*(.45+.55*settings.light/100);
    camera.fov=settings.fov;camera.updateProjectionMatrix();
  }
  async function environment(){
    const id=++loading,place=settings.place;
    cancelAnimationFrame(frame);
    ui.busy(true);
    try{
      const next=place==='studio'?null:await new T.TextureLoader().loadAsync('./'+place+'.jpg');
      if(disposed||id!==loading){next?.dispose();return}
      if(next){next.colorSpace=T.SRGBColorSpace;next.wrapS=T.RepeatWrapping}
      let lighting=null;
      if(next){
        // Use the very same sky and road projection for the reflection probe.
        const probe=new T.Scene();
        const dome=sky.clone();probe.add(dome);
        pano.uniforms.map.value=next;
        pano.uniforms.intensity.value=1;
        lighting=pmrem.fromScene(probe,0,.1,110,{size:256,position:new T.Vector3(0,1.5,0)});
      }
      texture?.dispose();ibl?.dispose();texture=next;ibl=lighting;
      setStage(!next);
      scene.environment=ibl?.texture??display.signage(settings.sign);
      scene.environmentRotation.y=0;
      pano.uniforms.map.value=texture;
      ready=true;illuminate();if(auto)fit();else draw();
      playback();
    }catch(error){ui.error(String(error))}
    finally{if(!disposed&&id===loading)ui.busy(false)}
  }
  function change(name){
    try{localStorage.setItem(store,JSON.stringify(settings))}catch(e){ui.error(String(e))}
    if(name==='place'){environment();return}
    if(name==='playing'){playback();return}
    if(name==='sign'&&display){scene.environment=display.signage(settings.sign);draw();return}
    illuminate();if(name==='fov')auto=false;
    if(name==='width'||name==='height')resize();else draw();
  }
  function draw(clear=false){
    if(!ready||disposed||!view.clientWidth)return;
    if(camera.position.y<.025){camera.position.y=.025;camera.lookAt(orbit.target)}
    const inside=display&&settings.place==='studio';
    if(display){
      display.hall.visible=inside&&!clear;
      display.hall.scale.setScalar(Math.max(1,camera.position.y/3.25,Math.hypot(camera.position.x,camera.position.z)/9.6));
      display.paving.visible=display.base.visible=false;
    }
    if(!clear&&finish.uniforms.amount.value>0){
      mirror.copy(camera);
      mirror.position.y*=-1;
      mirror.up.set(0,1,0);
      mirror.lookAt(orbit.target.x,-orbit.target.y,orbit.target.z);
      floor.visible=sky.visible=shadow.visible=false;
      renderer.setRenderTarget(reflected);
      try{renderer.render(scene,mirror)}finally{renderer.setRenderTarget(null)}
    }
    floor.visible=shadow.visible=!clear;
    sky.visible=!inside&&!clear;
    if(display)display.paving.visible=display.base.visible=inside&&!clear;
    renderer.render(scene,camera);
  }
  function fit(){
    auto=true;
    orbit.target.copy(target);
    const eye=camera.position.clone().sub(target).normalize();
    camera.lookAt(target);
    const right=new T.Vector3(1,0,0).applyQuaternion(camera.quaternion);
    const up=new T.Vector3(0,1,0).applyQuaternion(camera.quaternion);
    const slope=Math.tan(radians(settings.fov/2));
    let distance=0;
    for(const x of [-.5,.5])for(const y of [-.5,.5])for(const z of [-.5,.5]){
      const p=new T.Vector3(size.x*x,size.y*(y+.5)-target.y,size.z*z);
      distance=Math.max(distance,p.dot(eye)+1.08*Math.max(Math.abs(p.dot(right))/camera.aspect,Math.abs(p.dot(up)))/slope);
    }
    if(display&&settings.place==='studio'){
      // Project the whole swept cylinder, including the bottom lip. The fit
      // does not change while the body rotates from head-on to broadside.
      distance=0;
      for(const axis of [right,up]){
        const cot=1.055/(slope*(axis===right?camera.aspect:1));
        for(const sign of [-1,1]){
          const normal=eye.clone().addScaledVector(axis,sign*cot);
          const horizontal=Math.hypot(normal.x,normal.z);
          distance=Math.max(distance,display.radius*horizontal+normal.y*((normal.y>0?0:-display.height)-target.y),
            (display.radius-.32)*horizontal+normal.y*((normal.y>0?size.y:0)-target.y));
        }
      }
    }
    camera.position.copy(target).addScaledVector(eye,distance);
    orbit.update();draw();
  }
  function pose(name){
    const [x,y,z]=views[name];
    camera.position.copy(target).add(new T.Vector3(x*front,name==='dessus'?y:(name==='avant'||name==='arriere') ? .265 : .34,z*front));
    if(settings.place==='studio'){
      const offset=camera.position.sub(target);
      if(name==='avant'||name==='arriere')offset.y=.51;
      offset.applyAxisAngle(new T.Vector3(0,1,0),phase);
      camera.position.add(target);
    }
    orbit.maxPolarAngle=Math.PI;fit();illuminate();
  }
  function resize(){
    const aspect=settings.width/settings.height;
    const full=document.body.classList.contains('full');
    const w=full?view.clientWidth:Math.min(view.clientWidth,Math.round(view.clientHeight*aspect));
    const h=full?view.clientHeight:Math.min(view.clientHeight,Math.round(view.clientWidth/aspect));
    if(!w||!h)return;
    const dx=(view.clientWidth-w)/2,dy=(view.clientHeight-h)/2;
    view.style.setProperty('--matte',dy+'px '+dx+'px');
    camera.setViewOffset(w,h,-dx,-dy,view.clientWidth,view.clientHeight);
    renderer.setSize(view.clientWidth,view.clientHeight,false);
    if(auto)fit();else draw();
  }
  function capture(){
    const {width:w,height:h,format,alpha}=settings;
    const png=format==='png';
    const highReflection=settings.place==='studio'&&!(png&&alpha)&&settings.reflection>0;
    ui.busy(true);
    try{
      if(!ready||w*h>20000000||Math.max(w,h)>renderer.capabilities.maxTextureSize)throw Error('≤ 20 MP');
      // Match the mirror to the exported image only for this frame.
      // Bound the half-float render target even for custom ultrawide photos.
      if(highReflection){
        const scale=Math.min(1,4096/Math.max(w,h),Math.sqrt(8294400/(w*h)));
        reflected.setSize(Math.round(w*scale),Math.round(h*scale));
      }
      renderer.setPixelRatio(1);renderer.setSize(w,h,false);camera.clearViewOffset();
      camera.aspect=w/h;camera.updateProjectionMatrix();
      draw(png&&alpha);
      const thumb=document.createElement('canvas');
      const k=Math.min(400/w,240/h);
      thumb.width=Math.max(1,w*k);thumb.height=Math.max(1,h*k);
      thumb.getContext('2d').drawImage(canvas,0,0,thumb.width,thumb.height);
      const data=canvas.toDataURL('image/'+format,.96).split(',')[1];
      if(!data)throw Error(w+' × '+h);
      send('photoSave',{png,data,thumb:thumb.toDataURL().split(',')[1]});
    }catch(e){ui.error(String(e));ui.busy(false)}
    finally{
      if(highReflection)reflected.setSize(1024,576);
      renderer.setPixelRatio(previous.pixel);resize();
    }
  }
  renderer.setClearColor(0,0);
  orbit.addEventListener('change',()=>draw());
  orbit.addEventListener('start',()=>auto=false);
  pose('avant');environment();
  return {draw,resize,message:ui.message,dispose(){
    disposed=true;cancelAnimationFrame(frame);ui.dispose();orbit.dispose();
    display?.disc.dispose();display?.dispose();
    view.style.removeProperty('--matte');
    texture?.dispose();ibl?.dispose();pano.dispose();sky.geometry.dispose();key.shadow.dispose();
    ground.dispose();finish.dispose();shadow.material.dispose();reflected.dispose();
    renderer.setClearColor(previous.color,previous.alpha);renderer.setPixelRatio(previous.pixel);
    renderer.toneMappingExposure=previous.exposure;
  }};
}
