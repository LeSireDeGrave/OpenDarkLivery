// SPDX-License-Identifier: GPL-3.0-or-later
import * as T from 'three';
import {signCanvas} from './photoSign.js';

const tau=2*Math.PI;
const led=new T.Color(0xffe6be);
const white=new T.Color(0xe4f2ff);

// A fixed pavilion around the rotating display. Build the reflection probe once,
// without the vehicle, so moving paint picks up the stationary light banks.
export function salon(size,studio,pmrem,reflection,frontView){
  const radius=Math.hypot(size.x,size.z)*.5+Math.max(.32,size.y*.21);
  const height=.21;
  const hall=new T.Scene(),base=new T.Group();
  const owned=new Set(),lamps=[];
  function part(parent,geometry,material){
    const obj=new T.Mesh(geometry,material);
    parent.add(obj);owned.add(geometry);owned.add(material);
    return obj;
  }
  function metal(color,roughness=.38,metalness=.6){
    return new T.MeshStandardMaterial({color,roughness,metalness,envMap:studio,envMapIntensity:.52,side:T.DoubleSide});
  }
  function lamp(color,strength){
    const mat=new T.MeshBasicMaterial({color:color.clone().multiplyScalar(strength),side:T.DoubleSide});
    lamps.push([mat,mat.color.clone()]);
    return mat;
  }
  const graphite=metal(0x262b34),black=metal(0x11151c,.24),silver=metal(0x939eac,.26,.88);
  const bronze=metal(0xa58b6b,.35,.76),ivory=lamp(led,3.8),strip=lamp(white,6),softbox=lamp(white,6.8);
  function band(parent,r,top,bottom,mat,rBottom=r){
    const mesh=part(parent,new T.CylinderGeometry(r,rBottom,top-bottom,192,1,true),mat);
    mesh.position.y=(top+bottom)/2;
  }
  function ring(parent,inner,outer,y,mat){
    const mesh=part(parent,new T.RingGeometry(inner,outer,192),mat);
    mesh.rotation.x=-Math.PI/2;mesh.position.y=y;
  }
  // Repeated architectural elements share one draw call per finish.
  function bays(count,r,y,w,h,d,mat,offset=0,tilt=0){
    const box=new T.BoxGeometry(w,h,d);
    const group=new T.InstancedMesh(box,mat,count),pose=new T.Object3D();
    for(let i=0;i<count;i++){
      const angle=offset+tau*i/count;
      pose.position.set(r*Math.sin(angle),y,r*Math.cos(angle));
      pose.rotation.set(tilt,angle,0,'YXZ');pose.updateMatrix();
      group.setMatrixAt(i,pose.matrix);
    }
    hall.add(group);owned.add(group);owned.add(box);owned.add(mat);
  }

  // The curved media wall carries ribbons of champagne and blue light.
  const intensity={value:1};
  const mural=new T.ShaderMaterial({
    side:T.BackSide,uniforms:{power:intensity},
    vertexShader:`varying vec2 v;
      void main(){v=uv;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.);}`,
    fragmentShader:`varying vec2 v;uniform float power;
      void main(){
        float x=v.x*6.2831853;
        float y=v.y;
        vec3 c=mix(vec3(.012,.018,.033),vec3(.11,.155,.21),y);
        float a=y-.47-.19*sin(6.*x+.3)-.12*cos(3.*x);
        float b=y-.49-.21*sin(6.*x+.8)+.10*cos(3.*x);
        c+=vec3(.28,.37,.53)*exp(-abs(b)*10.);
        c+=vec3(.56,.36,.19)*exp(-abs(a)*14.);
        c+=vec3(.9,.64,.34)*exp(-abs(a)*190.);
        c+=vec3(.36,.5,.75)*exp(-abs(b)*110.);
        c+=vec3(.23,.18,.12)*pow(.5+.5*cos(24.*x),5.)*pow(y,3.);
        c*=smoothstep(.0,.13,y)*(.96-.42*smoothstep(.86,1.,y));
        gl_FragColor=vec4(c*power,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`
  });
  band(hall,13.2,4.4,-.23,mural);
  band(hall,12.85,.12,-.23,black);
  band(hall,12.82,.14,.118,ivory);
  bays(96,13.1,1.96,.028,4.15,.06,black);
  // Fluted dividers between the screens, with recessed vertical light blades.
  for(let i=-5;i<=5;i++)bays(8,10.65,1.76,.112,4.0,.32,graphite,i*.017);
  for(const sign of [-1,1]){
    bays(8,10.47,1.76,.034,3.98,.034,ivory,sign*.096);
    bays(8,10.45,1.76,.078,3.98,.08,bronze,sign*.106);
  }
  band(hall,10.1,4.39,3.54,graphite,10.46);
  band(hall,10.43,3.63,3.575,strip);
  band(hall,10.31,3.86,3.822,silver);
  ring(hall,10.45,13.29,3.55,black);
  ring(hall,10.68,10.82,3.53,ivory);
  ring(hall,0,10.18,4.37,graphite);
  ring(hall,9.78,9.93,4.35,strip);
  ring(hall,5.86,5.93,4.34,ivory);
  bays(72,7.88,4.32,.055,.07,3.68,black);
  bays(24,7.75,4.23,1.41,.14,.64,black);
  bays(24,7.75,4.15,1.29,.025,.5,softbox);
  bays(48,9.55,4.19,.18,.22,.21,silver);
  bays(48,9.5,4.08,.14,.04,.16,softbox,0,.4);
  // Suspended circular light crown, visible in the bonnet and roof.
  band(hall,4.1,4.32,3.83,black);
  band(hall,4.105,3.92,3.88,ivory);
  ring(hall,3.31,4.11,3.83,graphite);
  ring(hall,3.4,4.02,3.82,softbox);
  ring(hall,0,2.4,4.34,strip);
  hall.rotation.y=.27;

  // The rear wall faces the default three-quarter camera. Its sign is fixed
  // in world space, outside both the turntable and the lighting adjustment.
  const facing=frontView.clone().setY(0).normalize();
  const yaw=Math.atan2(facing.x,facing.z);
  const sign=new T.Group();
  hall.add(sign);
  const map=new T.CanvasTexture(signCanvas());
  map.colorSpace=T.SRGBColorSpace;
  owned.add(map);
  const neon=new T.MeshBasicMaterial({map,color:new T.Color().setScalar(1.75)});
  const plate=part(sign,new T.BoxGeometry(8.42,1.61,.12),black);
  plate.position.set(0,2.29,-9.41);
  const name=part(sign,new T.PlaneGeometry(8.32,1.56),neon);
  name.position.set(0,2.29,-9.345);
  const probes=new Map();
  function signage(show){
    sign.visible=show;
    sign.rotation.y=yaw-hall.rotation.y;
    if(!probes.has(show)){
      const probe=pmrem.fromScene(hall,0,.05,60,{size:256,position:new T.Vector3(0,1.12,0)});
      probes.set(show,probe);owned.add(probe);
    }
    return probes.get(show).texture;
  }
  // Stepped drum below the tyre contact plane. The upper face is drawn by the
  // same planar reflection pass as the other photo environments.
  band(base,radius,0,-.026,silver,radius+.009);
  band(base,radius+.009,-.026,-.058,ivory);
  band(base,radius+.009,-.058,-.126,black,radius-.028);
  band(base,radius-.028,-.126,-.14,bronze,radius-.05);
  band(base,radius-.105,-.14,-height,black);
  band(base,radius-.104,-.158,-.18,ivory);
  ring(base,radius-.11,radius-.04,-.14,black);
  const stone=new T.ShaderMaterial({
    uniforms:{radius:{value:radius},power:intensity,reflected:{value:reflection},gloss:{value:.65}},
    vertexShader:`varying vec4 screen;varying vec2 p;
      void main(){p=position.xy;gl_Position=screen=projectionMatrix*modelViewMatrix*vec4(position,1.);}`,
    fragmentShader:`varying vec4 screen;varying vec2 p;uniform float radius,power,gloss;uniform sampler2D reflected;
      void main(){
        vec2 uv=screen.xy/screen.w*.5+.5;
        float d=length(p)-radius;
        vec2 seam=abs(fract(p/1.6+.5)-.5);
        vec3 c=vec3(.07,.084,.108)*(.48+.48*smoothstep(0.,.55,d));
        c*=.64+.36*smoothstep(.001,.004,min(seam.x,seam.y));
        c+=vec3(1.,.61,.24)*(.59*exp(-abs(d)*6.)+.62*exp(-abs(d)*24.));
        c+=vec3(.075,.088,.12)*exp(-abs(d-6.)*.71);
        c*=power;
        if(gloss>0.)c+=textureLod(reflected,vec2(uv.x,1.-uv.y),3.7).rgb*.21*gloss;
        gl_FragColor=vec4(c,1.);
        #include <tonemapping_fragment>
        #include <colorspace_fragment>
      }`
  });
  const paving=part(base,new T.PlaneGeometry(90,90),stone);
  paving.rotation.x=-Math.PI/2;paving.position.y=-height;
  return {hall,base,paving,radius,height,signage,
    light(power,gloss,angle){
      intensity.value=power;stone.uniforms.gloss.value=gloss;
      for(const [mat,color] of lamps)mat.color.copy(color).multiplyScalar(power);
      hall.rotation.y=.27+angle;
      sign.rotation.y=yaw-hall.rotation.y;
    },
    dispose(){for(const obj of owned)obj.dispose()}
  };
}
