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
