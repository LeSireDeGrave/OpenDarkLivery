import * as T from 'three';

export const finishes={
  metal:{rough:.26,metal:.52,coat:1,coatRough:.12},mat:{rough:.88,metal:0,coat:0,coatRough:.8},
  satin:{rough:.44,metal:.06,coat:.22,coatRough:.38},vernis:{rough:.31,metal:.02,coat:1,coatRough:.06},
  carbone:{rough:.53,metal:.16,coat:0,coatRough:.5},carboneV:{rough:.44,metal:.16,coat:1,coatRough:.09}
};
export const bodyNames={zhonghua:'EXT_BODY',formula:'RT_Skin',cord:'b_paint',gt:'AutoMesh benchmark paint'};

// Texture de présentation distincte du matériau source, armure sergée 2 × 2.
const weave=new Uint8Array(64*64*4);
for(let y=0;y<64;y++)for(let x=0;x<64;x++){
  const vertical=((Math.floor(x/8)+Math.floor(y/8))%4)<2;
  const coord=vertical?x:y;
  const level=27+Math.round(30*Math.sin((coord%8+.5)*Math.PI/8)**2+11*((coord%2)===0));
  const i=4*(64*y+x);weave.set([level,level+2,level+3,255],i);
}
const carbon=new T.DataTexture(weave,64,64);
carbon.colorSpace=T.SRGBColorSpace;carbon.wrapS=carbon.wrapT=T.RepeatWrapping;
carbon.repeat.set(28,28);carbon.magFilter=T.LinearFilter;carbon.minFilter=T.LinearMipmapLinearFilter;
carbon.generateMipmaps=true;carbon.needsUpdate=true;

export function adapt(original){
  const m=new T.MeshPhysicalMaterial();
  T.MeshStandardMaterial.prototype.copy.call(m,original);
  const name=m.name.toLowerCase();
  if(/window|glass/.test(name)){
    m.transparent=true;m.opacity=.27;m.depthWrite=false;m.roughness=.08;m.metalness=.06;
    m.clearcoat=1;m.clearcoatRoughness=.04;m.envMapIntensity=1.15;
  }else if(/chrome|mirror/.test(name)){m.metalness=.96;m.roughness=.12;}
  else if(/tyre|tire/.test(name)){m.metalness=0;m.roughness=.91;}
  else if(/carbon/.test(name)){m.map=carbon;m.clearcoat=.32;m.roughness=.45;}
  else if(/headlight|ext_tail|lamp|turn(front|rear)/.test(name)){m.clearcoat=.9;m.clearcoatRoughness=.09;}
  return m;
}
export function paint(material,base,texture,finish,rough,metal){
  const preset=finishes[finish];
  if(finish.startsWith('carbone')){material.map=carbon;material.color.setRGB(1,1,1);}
  else{material.map=texture;material.color.copy(base);}
  material.roughnessMap=null;material.metalnessMap=null;
  material.roughness=rough;material.metalness=metal;material.clearcoat=preset.coat;
  material.clearcoatRoughness=preset.coatRough;material.needsUpdate=true;
}
