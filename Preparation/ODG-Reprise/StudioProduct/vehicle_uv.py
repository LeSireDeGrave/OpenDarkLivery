# SPDX-License-Identifier: GPL-3.0-or-later
"""Read mesh UVs without modifying the source. All outputs live in a private import directory."""
import base64, io, json, math, mimetypes, re, struct, sys
from pathlib import Path
from urllib.parse import unquote
import numpy as np
from PIL import Image, ImageDraw

def resource(folder, name):
    path = (folder / unquote(name)).resolve()
    if not path.is_relative_to(folder.resolve()) or path.suffix.lower() not in {
        '.bin','.png','.jpeg','.jpg','.webp','.ktx2','.mtl','.bmp','.tga','.dds'}:
        raise ValueError('Ressource hors dossier ou non prise en charge : '+name)
    return path

def uri(data, mime='application/octet-stream'):
    return 'data:'+mime+';base64,'+base64.b64encode(data).decode()

def obj(path):
    vertices, uv, normals, groups, props = [], [], [], {}, {}
    mat = 'Default'
    def ref(s, table):
        i=int(s)
        if not i or not -len(table)<=i<=len(table): raise ValueError('Indice OBJ invalide')
        return table[i-1 if i>0 else i]
    for line in path.open(encoding='utf-8-sig',errors='replace'):
        parts=line.partition('#')[0].split()
        if not parts: continue
        op,*a=parts
        if op=='v': vertices.append(list(map(float,a[:3])))
        if op=='vt': uv.append([float(a[0]),1-float(a[1])])
        if op=='vn': normals.append(list(map(float,a[:3])))
        if op=='usemtl': mat=' '.join(a)
        if op=='mtllib':
            mtl=resource(path.parent,' '.join(a))
            current={}
            for row in mtl.read_text('utf-8-sig',errors='replace').splitlines():
                tokens=row.partition('#')[0].split()
                if not tokens: continue
                tag,*values=tokens
                if tag=='newmtl': current=props.setdefault(' '.join(values),{})
                elif tag=='Kd': current['baseColorFactor']=[*map(float,values[:3]),1]
                elif tag=='map_Kd':
                    transform={}
                    while values and values[0].startswith('-'):
                        option=values.pop(0)
                        if option in ('-o','-s'):
                            args=[]
                            while len(values)>1 and len(args)<3:
                                try:args.append(float(values[0]))
                                except ValueError:break
                                values.pop(0)
                            default=1 if option=='-s' else 0
                            transform['scale' if default else 'offset']=(args+[default,default])[:2]
                        elif option=='-clamp':current['clamp']=values.pop(0)=='on'
                        else:raise ValueError('Option MTL non prise en charge : '+option)
                    if transform:
                        offset=transform.setdefault('offset',[0,0])
                        offset[1]=1-transform.get('scale',[1,1])[1]-offset[1]
                        current['transform']=transform
                    img=resource(mtl.parent,' '.join(values))
                    if not img.is_relative_to(path.parent.resolve()): raise ValueError('Texture externe')
                    current['image']=img
        if op=='f':
            f=[(s.split('/')+['',''])[:3] for s in a]
            out=groups.setdefault((mat,all(i[1] for i in f),all(i[2] for i in f)),[])
            for j in range(1,len(f)-1): out.extend((f[0],f[j],f[j+1]))
    prim=[]
    d=dict(asset={'version':'2.0'},scene=0,scenes=[{'nodes':[0]}],nodes=[{'mesh':0}],
           meshes=[dict(primitives=prim)],materials=[],accessors=[],bufferViews=[],buffers=[],images=[],textures=[])
    for (name,hasuv,hasn),face in groups.items():
        pbr=dict(props.get(name,{}),metallicFactor=0)
        if 'image' in pbr:
            image=Image.open(pbr.pop('image')).convert('RGBA')
            data=io.BytesIO()
            image.save(data,format='PNG')
            pbr['baseColorTexture']=dict(index=len(d['textures']))
            if 'transform' in pbr:
                d['extensionsUsed']=['KHR_texture_transform']
                pbr['baseColorTexture']['extensions']={'KHR_texture_transform':pbr.pop('transform')}
            d['textures'].append(dict(source=len(d['images'])))
            if pbr.pop('clamp',False):
                d['samplers']=[dict(wrapS=33071,wrapT=33071)]
                d['textures'][-1]['sampler']=0
            d['images'].append(dict(uri=uri(data.getvalue(),'image/png')))
        attrs={}
        prim.append(dict(attributes=attrs,material=len(d['materials'])))
        d['materials'].append(dict(name=name,pbrMetallicRoughness=pbr))
        for i,(tag,values,enabled) in enumerate([('POSITION',vertices,True),('TEXCOORD_0',uv,hasuv),('NORMAL',normals,hasn)]):
            if not enabled: continue
            arr=np.array([ref(t[i],values) for t in face],dtype='<f4')
            n=len(d['buffers'])
            attrs[tag]=n
            d['buffers'].append(dict(byteLength=arr.nbytes,uri=uri(arr.tobytes())))
            d['bufferViews'].append(dict(buffer=n,byteLength=arr.nbytes))
            d['accessors'].append(dict(bufferView=n,componentType=5126,count=len(arr),type='VEC'+str(arr.shape[1]),
                                       min=arr.min(0).tolist(),max=arr.max(0).tolist()))
    return d

def load(path):
    binary=b''
    if path.suffix.lower()=='.obj': d=obj(path)
    else:
        with path.open('rb') as f:
            if f.read(4)==b'glTF':
                ver,length,size,kind=struct.unpack('<4I',f.read(16))
                if ver!=2 or length!=path.stat().st_size or kind!=0x4e4f534a or size>length-20: raise ValueError('GLB invalide')
                d=json.loads(f.read(size))
                header=f.read(8)
                if header:
                    n,k=struct.unpack('<II',header)
                    if n>length-f.tell() or k!=0x004e4942: raise ValueError('Bloc binaire invalide')
                    binary=f.read(n)
            else:
                f.seek(0)
                d=json.load(f)
    if d['asset']['version']!='2.0': raise ValueError('glTF 2.0 attendu')
    for name in d.get('extensionsUsed',[])+d.get('extensionsRequired',[]):
        if name in ('KHR_draco_mesh_compression','EXT_meshopt_compression','KHR_meshopt_compression','KHR_texture_basisu'):
            raise ValueError(name+' : décodeur indisponible. Exportez une copie glTF non compressée.')
    for item in d.get('buffers' ,[])+d.get('images',[]):
        name=item.get('uri','')
        if name and not name.startswith('data:'):
            src=resource(path.parent,name)
            item['uri']=uri(src.read_bytes(),mimetypes.guess_type(src.name)[0] or 'application/octet-stream')
    return d,binary

def pack(d,binary):
    data=json.dumps(d,separators=(',',':'),allow_nan=False).encode()
    data+=b' '*(-len(data)%4)
    binary+=b'\0'*(-len(binary)%4)
    tail=struct.pack('<II',len(binary),0x004e4942)+binary if binary else b''
    return struct.pack('<4s4I',b'glTF',2,20+len(data)+len(tail),len(data),0x4e4f534a)+data+tail

def topology(faces, vertices):
    # A seam is a break in the joint position/UV edge, never a proximity test.
    parent=list(range(len(faces)))
    def find(i):
        while parent[i]!=i:
            parent[i]=parent[parent[i]]
            i=parent[i]
        return i
    edges={}
    for i,face in enumerate(vertices[faces].tolist()):
        for a,b in zip(face,face[1:]+face[:1]):
            edge=(min(a,b),max(a,b))
            other=edges.setdefault(edge,i)
            if other!=i:parent[find(i)]=find(other)
    groups={}
    labels=[groups.setdefault(find(i),len(groups)+1) for i in range(len(faces))]
    return labels,len(groups)

def raster(folder, polys, size):
    width,height=size
    mask=Image.new('L',size)
    lines=Image.new('RGBA',size)
    border=Image.new('RGBA',size)
    fill,draw,outer=map(ImageDraw.Draw,(mask,lines,border))
    counts={}
    records=[]
    # Screen-space bins at texel resolution. Strict interior pixel centres
    # keep adjacency along an edge separate from overlapping interiors.
    coverage=np.zeros((height,width),np.uint8)
    for label,pts in polys:
        coords=[tuple(x) for x in np.rint(pts*[width-1,height-1]).astype(int).tolist()]
        fill.polygon(coords,255)
        draw.line(coords+[coords[0]],(0,200,248,200),width=1)
        for j in range(3):
            a,b=coords[j],coords[(j+1)%3]
            edge=(label,min(a,b),max(a,b))
            counts[edge]=counts.get(edge,0)+1
        records.append((label,*[v for pair in coords for v in pair]))
        (x,y),(u,v),(s,t)=coords
        l,r=max(0,min(x,u,s)),min(width-1,max(x,u,s))
        top,end=max(0,min(y,v,t)),min(height-1,max(y,v,t))
        if r<=l or end<=top:continue
        for row in range(top,end,128):
            yy,xx=np.ogrid[row:min(row+128,end),l:r]
            xx=2*xx+1
            yy=2*yy+1
            a=(u-x)*(yy-2*y)-(v-y)*(xx-2*x)
            b=(s-u)*(yy-2*v)-(t-v)*(xx-2*u)
            c=(x-s)*(yy-2*t)-(y-t)*(xx-2*s)
            inside=((a>0)&(b>0)&(c>0))|((a<0)&(b<0)&(c<0))
            tile=coverage[row:min(row+128,end),l:r]
            tile[:]=np.minimum(2,tile+inside)
    if not mask.getbbox():return False,False
    for (_,a,b),count in counts.items():
        if count==1:outer.line((a,b),(0,200,248,255),width=max(2,round(max(size)/900)))
    mask.save(folder/'mask.png')
    lines.save(folder/'triangles.png')
    border.save(folder/'uv.png')
    Image.fromarray((coverage==2).astype('uint8')*255).save(folder/'overlap.png')
    np.asarray(records,dtype='<i4').tofile(folder/'triangles.bin')
    return True,bool((coverage==2).any())

def analyse(d,binary,folder,choice,compare=False):
    buffers={}
    def view(i):
        v=d['bufferViews'][i]
        k=v['buffer']
        if k not in buffers:
            src=d['buffers'][k].get('uri')
            buffers[k]=base64.b64decode(src.split(',',1)[1]) if src else binary
        start=v.get('byteOffset',0)
        return memoryview(buffers[k])[start:start+v['byteLength']]
    def read(i,width):
        a=d['accessors'][i]

        dtype=np.dtype({5121:'u1',5123:'<u2',5125:'<u4',5126:'<f4'}[a['componentType']])
        if 'bufferView' in a:
            stride=d['bufferViews'][a['bufferView']].get('byteStride',width*dtype.itemsize)
            if stride<width*dtype.itemsize:raise ValueError('Pas invalide')
            arr=np.ndarray((a['count'],width),dtype,view(a['bufferView']),a.get('byteOffset',0),(stride,dtype.itemsize))
        else:
            if 'sparse' not in a:raise ValueError('Accesseur sans données')
            arr=np.zeros((a['count'],width),dtype)
        if 'sparse' in a:
            sp=a['sparse']
            ix,val=sp['indices'],sp['values']
            kind={5121:'u1',5123:'<u2',5125:'<u4'}[ix['componentType']]
            indices=np.frombuffer(view(ix['bufferView']),kind,sp['count'],ix.get('byteOffset',0))
            arr=arr.copy()
            arr[indices]=np.frombuffer(view(val['bufferView']),dtype,sp['count']*width,val.get('byteOffset',0)).reshape(-1,width)
        return arr/np.iinfo(dtype).max if a.get('normalized') else arr
    slots={}
    for mesh in d['meshes']:
        for p in mesh['primitives']:
            if p.get('mode',4) not in (4,5,6): continue
            i=p.get('material',-1)
            slots.setdefault(i,[]).append(p)
    options=[]
    for i,parts in slots.items():
        mat=d['materials'][i] if i>=0 else {}
        name=mat.get('name') or 'Surface '+str(i+1)
        tex=mat.get('pbrMetallicRoughness',{}).get('baseColorTexture',{})
        tr=tex.get('extensions',{}).get('KHR_texture_transform',{})
        channel=tr.get('texCoord',tex.get('texCoord',0))
        channels=sorted({k for p in parts for k in p['attributes'] if k.startswith('TEXCOORD_')})
        uvkey='TEXCOORD_'+str(channel)
        if not tex and uvkey not in channels and channels:
            uvkey=channels[0]
            channel=int(uvkey[9:])
        valid=[p for p in parts if uvkey in p['attributes']]
        score=2 if re.search('livery|carclr|paint|carros|body|skin',name,re.I) else 1
        if re.search('glass|tire|tyre|wheel|light|window|headlamp|rubber|rim|interior',name,re.I):score=0
        options.append(dict(Index=i,Name=name,Channel=channel,Channels=channels,Missing=len(parts)-len(valid),
                            Uv=bool(valid),Protected=score==0,Score=score,Texture=tex.get('index',-1)))
    if not options: raise ValueError('Aucune surface triangulée')
    options.sort(key=lambda m:(m['Uv'],m['Score'],len(slots[m['Index']])),reverse=True)
    opt=options[0] if choice in (None,-999) else next(o for o in options if o['Index']==choice)
    i=opt['Index']
    mat=d['materials'][i] if i>=0 else {}
    pbr=mat.get('pbrMetallicRoughness',{})
    tex=pbr.get('baseColorTexture',{})
    tr=tex.get('extensions',{}).get('KHR_texture_transform',{})
    result=dict(Revision=2,Slots=options,Index=i,Ready=False,Ambiguous=False)
    if compare:
        if not opt['Uv'] or opt['Missing'] or opt['Channel']!=0:
            raise ValueError('Canal TEXCOORD_0 absent ou incomplet')
        import hashlib
        signature=hashlib.sha256()
        signature.update(json.dumps([d.get('nodes'),d.get('scenes'),d.get('scene')],sort_keys=True).encode())
    if not opt['Uv']:return result
    n=2048
    original=None
    wrap=[10497,10497]
    if tex:
        t=d['textures'][tex['index']]
        if 'sampler' in t:
            wrap=[d['samplers'][t['sampler']].get(x,10497) for x in ('wrapS','wrapT')]
    if not compare:
        if tex:
            img=d['images'][t['source']]
            data=view(img['bufferView']) if 'bufferView' in img else base64.b64decode(img['uri'].split(',',1)[1])
            original=Image.open(io.BytesIO(data)).convert('RGBA')
            n=max(original.size)
            result['Dimensions']=list(original.size)
        factor=pbr.get('baseColorFactor',[1,1,1,1])
        if original is None:
            original=Image.new('RGBA',(n,n),tuple(round(255*max(0,min(1,x))**(1/2.2 if j<3 else 1)) for j,x in enumerate(factor)))
        original.save(folder/'original.png')
        result['Dimensions']=list(original.size)
        if not (folder/'thumbnail.png').exists():
            preview=original.copy()
            preview.thumbnail((384,256))
            preview.save(folder/'thumbnail.png')
    else:
        signature.update(struct.pack('<II',*wrap))
    polys=[]
    total=0
    links={}
    prim_ids={id(p):str(m)+'/'+str(j) for m,mesh in enumerate(d['meshes']) for j,p in enumerate(mesh['primitives'])}
    c,s=math.cos(tr.get('rotation',0)),math.sin(tr.get('rotation',0))
    k='TEXCOORD_'+str(opt['Channel'])
    for p in slots[i]:
        if k not in p['attributes']:continue
        uv=read(p['attributes'][k],2)*tr.get('scale',[1,1])
        uv=uv@np.array([[c,s],[-s,c]])+tr.get('offset',[0,0])
        idx=read(p['indices'],1).ravel() if 'indices' in p else np.arange(len(uv))
        mode=p.get('mode',4)
        if mode==4: faces=idx.reshape(-1,3)
        elif mode==5:faces=np.lib.stride_tricks.sliding_window_view(idx,3)
        else:faces=np.column_stack((np.full(len(idx)-2,idx[0]),idx[1:-1],idx[2:]))
        triangles=uv[faces]
        if compare:
            positions=read(p['attributes']['POSITION'],3)[faces]
            if not len(faces) or not np.isfinite(triangles).all() or not np.isfinite(positions).all():
                raise ValueError('Triangles UV invalides')
            signature.update(prim_ids[id(p)].encode()+struct.pack('<I',len(faces)))
            signature.update(np.asarray(positions,dtype='<f8').tobytes())
            signature.update(np.asarray(triangles,dtype='<f8').tobytes())
            continue
        a,b=(triangles[:,1]-triangles[:,0]),(triangles[:,2]-triangles[:,0])
        vertices=np.arange(len(uv))
        if 'indices' not in p:
            _,vertices=np.unique(np.column_stack((read(p['attributes']['POSITION'],3),uv)),axis=0,return_inverse=True)
        labels,count=topology(faces,vertices)
        labels=[x+total for x in labels]
        links[prim_ids[id(p)]]=labels
        total+=count
        if np.any((uv<0)|(uv>1)):result['Outside']=True
        det=a[:,0]*b[:,1]-a[:,1]*b[:,0]
        if np.any(det<0):result['Reversed']=True
        for faceid in np.flatnonzero(det):
            tri=triangles[faceid]
            if not np.isfinite(tri).all():raise ValueError('UV invalides')
            ranges=[range(math.floor(x.min()),max(math.ceil(x.max()),math.floor(x.min())+1)) if w!=33071 else [0] for x,w in zip(tri.T,wrap)]
            if math.prod(map(len,ranges))>n*n:raise ValueError('Répétition UV au-delà de la résolution')
            for u in ranges[0]:
                for v in ranges[1]:
                    pts=tri-[u,v]
                    for axis,j in enumerate((u,v)):
                        if wrap[axis]==33648 and j%2:pts[:,axis]=1-pts[:,axis]
                    polys.append((labels[faceid],pts))
    if compare:return signature.digest()
    result['Ready'],result['Ambiguous']=raster(folder,polys,original.size)
    result['Count']=total
    (folder/'faces.json').write_text(json.dumps(links))
    return result

if __name__=='__main__':
    source,out,*args=sys.argv[1:]
    path,folder=Path(source),Path(out)
    d,b=load(path)
    if args and args[0]=='compare':
        ref,blob=load(folder)
        ids=[i for i,m in enumerate(ref['materials']) if m.get('name')==args[2]]
        if len(ids)!=1:raise ValueError('Matériau de référence absent ou ambigu')
        if analyse(d,b,None,int(args[1]),True)!=analyse(ref,blob,None,ids[0],True):
            raise ValueError('UV, géométrie ou hiérarchie différentes du profil')
        sys.exit(0)
    if args and args[0]=='export':
        for number in args[1:]:
            header=sys.stdin.buffer.read(4)
            count=struct.unpack('<I',header)[0]
            png=sys.stdin.buffer.read(count)
            if len(png)!=count:raise ValueError('Texture incomplète')
            slot=int(number)
            if slot<0:
                slot=len(d.setdefault('materials',[]))
                d['materials'].append({})
                for m in d['meshes']:
                    for prim in m['primitives']:prim.setdefault('material',slot)
            pbr=d['materials'][slot].setdefault('pbrMetallicRoughness',{})
            mapping=pbr.setdefault('baseColorTexture',{})
            if 'index' not in mapping:
                available=sorted({int(a[9:]) for m in d['meshes'] for prim in m['primitives']
                    if prim.get('material')==slot for a in prim['attributes'] if a.startswith('TEXCOORD_')})
                mapping['texCoord']=available[0]
            old=d['textures'][mapping['index']] if 'index' in mapping else {}
            texture=dict(source=len(d.setdefault('images',[])))
            if 'sampler' in old:texture['sampler']=old['sampler']
            d['images'].append(dict(uri=uri(png,'image/png')))
            mapping['index']=len(d.setdefault('textures',[]))
            d['textures'].append(texture)
            pbr['baseColorFactor']=[1,1,1,1]
        with folder.open('xb') as output:output.write(pack(d,b))
        sys.exit(0)
    if not args:
        (folder/'assets').mkdir(exist_ok=True)
        standalone=False
        if path.suffix.lower()=='.glb':
            with path.open('rb') as stream:
                stream.seek(12)
                size=struct.unpack('<I',stream.read(4))[0]
                stream.seek(20)
                standalone=json.loads(stream.read(size))==d
        if standalone:
            import shutil
            shutil.copyfile(path,folder/'assets/model.glb')
        else:
            (folder/'assets/model.glb').write_bytes(pack(d,b))
    meta=analyse(d,b,folder,int(args[0]) if args else None)
    (folder/'uv.json').write_text(json.dumps(meta),encoding='utf8')
