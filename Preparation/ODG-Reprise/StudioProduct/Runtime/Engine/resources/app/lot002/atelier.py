import sys,json,time,traceback,hashlib,ctypes,os
from pathlib import Path
from collections import Counter
import numpy as np
import bpy,gpu
from gpu_extras.batch import batch_for_shader
from mathutils import Vector

HERE=Path(__file__).resolve().parent
sys.path[:0]=[str(HERE),str(HERE.parent)]
import laboratoire as lab
from moteur import Surface,Atlas,lips
from projection import project,residual
from essais import OUT
from preparer import png
import preparer

state={}
colors={'vert':(.12,.92,.3,1),'orange':(1,.52,.02,1),'rouge':(1,.1,.08,1),'bleu':(.04,.46,1,1)}
auto='--recette002' in sys.argv
demo='--ambigu' in sys.argv

def gpu_timer():
    """Horodatages serveur OpenGL dans le contexte courant du viewport Windows."""
    get=ctypes.windll.opengl32.wglGetProcAddress
    get.argtypes=[ctypes.c_char_p]
    get.restype=ctypes.c_void_p
    u=ctypes.c_uint
    def proc(name,*args):
        address=get(name.encode())
        if not address:
            raise RuntimeError(name)
        return ctypes.WINFUNCTYPE(None,*args)(address)
    queries=(u*2)()
    proc('glGenQueries',ctypes.c_int,ctypes.POINTER(u))(2,queries)
    timestamp=proc('glQueryCounter',u,u)
    timestamp(queries[0],0x8E28)
    def finish():
        timestamp(queries[1],0x8E28)
        read=proc('glGetQueryObjectui64v',u,u,ctypes.POINTER(ctypes.c_uint64))
        values=[]
        for q in queries:
            v=ctypes.c_uint64()
            read(q,0x8866,ctypes.byref(v))
            values.append(v.value)
        proc('glDeleteQueries',ctypes.c_int,ctypes.POINTER(u))(2,queries)
        return (values[1]-values[0])/1e6
    return finish

def save(name,data):
    (OUT/name).write_text(json.dumps(data,indent=2,ensure_ascii=False),encoding='utf-8')

def capture(name):
    bpy.ops.wm.redraw_timer(type='DRAW_WIN_SWAP',iterations=2)
    bpy.ops.screen.screenshot(filepath=str(OUT/name))

def read_mesh():
    xyz,uv,panels,others,ids=[],[],[],[],[]
    for obj in bpy.context.scene.objects:
        if obj.type!='MESH':
            continue
        mesh=obj.data
        mesh.calc_loop_triangles()
        coords=np.array([obj.matrix_world@v.co for v in mesh.vertices])
        for tri in mesh.loop_triangles:
            p=coords[list(tri.vertices)]
            if (obj==lab.body or obj.get('lot002_panneau')) and tri.material_index==lab.body.active_material_index:
                xyz.append(p)
                uv.append([list(mesh.uv_layers.active.uv[i].vector) for i in tri.loops])
                panels.append(obj.name)
                ids.append(tri.polygon_index)
            else:
                others.append(p)
    return Surface(xyz,uv,panels),np.array(others),ids

def image_from(name,data):
    # PNG writer expects scanlines from the top. CPU engine indexes v from the bottom.
    preparer.ASSETS=OUT
    png(name,data[::-1])
    return bpy.data.images.load(str(OUT/name),check_existing=False)

def show(im):
    node=lab.bridge.overlay_node(lab.body.active_material,lab.body.active_material[lab.bridge.MATERIAL])
    node.image=im
    lab.image_editor(im)

def selection(scene):
    a=state['atlas']
    return min(scene.odl_pair,len(a.records)-1)

def geom(mode,selected):
    a=state['atlas']
    groups={k:[] for k in colors}
    axis=a.s.xyz if mode=='3D' else a.s.uv
    for r in a.records:
        if r['type']=='continue':
            continue
        for e in [r['a'],r['b']]:
            if e is not None:
                groups[r['etat']].extend(lips(axis,e))
    r=a.records[selected]
    island=a.islands[r['a']//3]
    for tri in axis[a.islands==island]:
        groups['bleu'].extend(tri[[0,1,1,2,2,0]])
    # Repaint both selected lips after the island, in their status colour.
    groups['selected']=[]
    for e in [r['a'],r['b']]:
        if e is not None:
            groups['selected'].extend(lips(axis,e))
    return groups

def draw(mode):
    ctx=bpy.context
    if not ctx.scene.odl_map or not state.get('ready'):
        return
    selected=selection(ctx.scene)
    key=(mode,selected)
    cache=state['cache']
    if key not in cache:
        if len(cache)>4:
            cache.clear()
        groups=geom(mode,selected)
        shader=gpu.shader.from_builtin('UNIFORM_COLOR')
        batches=[]
        for c,vertices in groups.items():
            if vertices:
                coords=vertices if mode=='3D' else np.column_stack((vertices,np.zeros(len(vertices))))
                batches.append((c,batch_for_shader(shader,'LINES',{'pos':np.ascontiguousarray(coords,np.float32)})))
        cache[key]=(shader,batches)
    shader,batches=cache[key]
    timing=gpu_timer() if auto and mode not in state.setdefault('gpu_ms',{}) else None
    gpu.matrix.push()
    try:
        if mode=='UV':
            reg=ctx.region
            a=reg.view2d.region_to_view(0,0)
            b=reg.view2d.region_to_view(reg.width,reg.height)
            gpu.matrix.scale((reg.width/(b[0]-a[0]),reg.height/(b[1]-a[1]),1))
            gpu.matrix.translate((-a[0],-a[1],0))
        else:
            gpu.state.depth_test_set('LESS_EQUAL')
        for c,batch in batches:
            selected_color=state['atlas'].records[selected]['etat']
            shader.bind()
            shader.uniform_float('color',colors[selected_color if c=='selected' else c])
            gpu.state.line_width_set(5 if c=='selected' else 1)
            batch.draw(shader)
    finally:
        gpu.state.depth_test_set('NONE')
        gpu.state.line_width_set(1)
        gpu.matrix.pop()
        if timing:
            state['gpu_ms'][mode]=timing()

def redraw(scene=None,context=None):
    for area in bpy.context.screen.areas:
        area.tag_redraw()

class Change(bpy.types.Operator):
    bl_idname='odl002.change'
    bl_label='Corriger la paire'
    accept:bpy.props.BoolProperty()
    def execute(self,ctx):
        try:
            state['atlas'].correct(selection(ctx.scene),self.accept)
        except ValueError as exc:
            self.report({'ERROR'},str(exc))
            return {'CANCELLED'}
        state['cache'].clear()
        state['edits'].append([selection(ctx.scene),self.accept])
        if not auto:
            save('corrections-demo.json' if demo else 'corrections-session.json',dict(empreinte=state['empreinte'],operations=state['edits']))
        redraw()
        return {'FINISHED'}

class NextLip(bpy.types.Operator):
    bl_idname='odl002.next_lip'
    bl_label='Autre candidate de cette lèvre'
    def execute(self,ctx):
        a=state['atlas']
        i=selection(ctx.scene)
        ends={a.records[i]['a'],a.records[i]['b']}-{None}
        options=[j for j,r in enumerate(a.records) if ends.intersection((r['a'],r['b']))]
        ctx.scene.odl_pair=options[(options.index(i)+1)%len(options)]
        return {'FINISHED'}

class FromFace(bpy.types.Operator):
    bl_idname='odl002.from_face'
    bl_label='Raccord de la face sélectionnée'
    def execute(self,ctx):
        import bmesh
        if ctx.mode!='EDIT_MESH' or ctx.object!=lab.body:
            self.report({'INFO'},'Sélectionner une face de Body en mode Édition.')
            return {'CANCELLED'}
        face=bmesh.from_edit_mesh(ctx.object.data).faces.active
        if face is not None:
            a=state['atlas']
            for i,r in enumerate(a.records):
                if r['type']!='continue' and any(e is not None and state['ids'][e//3]==face.index for e in (r['a'],r['b'])):
                    ctx.scene.odl_pair=i
                    ctx.scene.odl_map=True
                    return {'FINISHED'}
        self.report({'INFO'},'Aucune lèvre sur cette face.')
        return {'CANCELLED'}

class Paint(bpy.types.Operator):
    bl_idname='odl002.paint'
    bl_label='Projeter le motif'
    def execute(self,ctx):
        a=state['atlas']
        r=a.records[selection(ctx.scene)]
        img,owner=project(a,r['a']//3,state['base'],state['mask'],state['others'],ctx.scene.odl_pattern)
        show(image_from('projection-interactive.png',img))
        self.report({'INFO'},f'{(owner>=0).sum()} texels')
        return {'FINISHED'}

class Panel(bpy.types.Panel):
    bl_idname='DATA_PT_raccords'
    bl_label='ODL 002 · Raccords'
    bl_space_type='PROPERTIES'
    bl_region_type='WINDOW'
    bl_context='data'
    def draw(self,ctx):
        if not state.get('ready'):
            return
        ui=self.layout
        ui.prop(ctx.scene,'odl_map')
        ui.prop(ctx.scene,'odl_pair')
        if not demo:
            ui.operator('odl002.from_face')
        r=state['atlas'].records[selection(ctx.scene)]
        ui.label(text=f"{r['type']} · {r['etat']}")
        ui.label(text=f"Lèvres {r['a']} / {r['b']}")
        if r.get('ambigu'):
            ui.operator('odl002.next_lip')
        row=ui.row()
        for accept,title in [(True,'Associer'),(False,'Refuser')]:
            row.operator('odl002.change',text=title).accept=accept
        ui.prop(ctx.scene,'odl_pattern')
        ui.operator('odl002.paint')

def setup():
    lab.configure()
    bpy.ops.object.mode_set(mode='OBJECT')
    if demo:
        from essais import P,UV
        mat=lab.body.active_material
        for obj in list(bpy.context.scene.objects):
            bpy.data.objects.remove(obj,do_unlink=True)
        for num,(coords,uvs) in enumerate([(P[0],UV[0]),(P[1]+[.008,0,0],UV[1]),(P[1]+[0,.01,-.008],UV[1]*.25+[0,.5])]):
            mesh=bpy.data.meshes.new('Panneau')
            mesh.from_pydata(coords.tolist(),[],[(0,1,2)])
            mesh.update()
            obj=bpy.data.objects.new('Panneau '+str(num+1),mesh)
            bpy.context.collection.objects.link(obj)
            mesh.materials.append(mat)
            layer=mesh.uv_layers.new(name='UVMap')
            for idx,uv in enumerate(uvs):
                layer.uv[idx].vector=uv
            obj['lot002_panneau']=True
            if num==0:
                lab.body=obj
                obj.select_set(True)
                bpy.context.view_layer.objects.active=obj
    s,others,ids=read_mesh()
    start=time.perf_counter()
    atlas=Atlas(s,512)
    state['empreinte']=hashlib.sha256(s.xyz.tobytes()+s.uv.tobytes()).hexdigest()
    state['edits']=[]
    edits=OUT/('corrections-demo.json' if demo else 'corrections-session.json')
    if not auto and edits.exists():
        existing=json.loads(edits.read_text(encoding='utf-8'))
        if existing['empreinte']==state['empreinte']:
            for idx,accept in existing['operations']:
                atlas.correct(idx,accept)
                state['edits'].append([idx,accept])
    state.update(atlas=atlas,others=others,ids=ids,cache={},temps_graphe=time.perf_counter()-start)
    n=atlas.size
    state['base']=np.full((n,n,3),[76,83,98],np.uint8)
    state['mask']=np.zeros((n,n),bool)
    state['mask'][n//2-2:n//2+2,:]=True
    # Prefer a large, upward-facing component with a well resolved seam.
    candidates=[(i,r) for i,r in enumerate(atlas.records) if r['type']=='couture' and r['etat']=='vert'
                and min(atlas.normal[r[k]//3,2] for k in ('a','b'))>.3]
    counts=Counter(atlas.parts)
    if demo:
        i,r=next((i,r) for i,r in enumerate(atlas.records) if r.get('ambigu') and r['type']=='espace')
        bpy.context.scene.odl_map=True
    else:
        i,r=max(candidates,key=lambda item:(counts[atlas.parts[item[1]['a']//3]],np.linalg.norm(lips(s.xyz,item[1]['a'])[0]-lips(s.xyz,item[1]['a'])[1])))
    bpy.context.scene.odl_pair=i
    state.update(ready=True,seed=r['a']//3,seam=r)
    show(image_from('demo-base.png' if demo else 'avant.png',state['base']))
    for area in bpy.context.screen.areas:
        if area.type=='IMAGE_EDITOR':
            with lab.override(area):
                bpy.ops.image.view_all(fit_view=True)
        if area.type=='VIEW_3D':
            area.spaces.active.region_3d.view_rotation=Vector((2,-3,4)).to_track_quat('Z','Y')
            area.spaces.active.region_3d.view_distance=5.6
            if demo:
                area.spaces.active.region_3d.view_location=(.5,.5,0)
                area.spaces.active.region_3d.view_distance=2
            area.spaces.active.overlay.show_overlays=not auto
    if auto:
        bpy.app.timers.register(guard(qualify_demo if demo else qualify),first_interval=2)

def qualify_demo():
    a=state['atlas']
    ctx=bpy.context
    initial=selection(ctx.scene)
    capture('ambigu-avant.png')
    assert bpy.ops.odl002.next_lip()=={'FINISHED'}
    chosen=selection(ctx.scene)
    assert initial!=chosen and a.records[chosen]['etat']=='orange'
    assert bpy.ops.odl002.change(accept=True)=={'FINISHED'}
    assert a.records[chosen]['etat']=='vert' and a.records[initial]['etat']=='rouge'
    capture('ambigu-apres.png')
    save('demo.json',dict(refusee=a.records[initial],acceptee=a.records[chosen]))
    bpy.ops.wm.quit_blender()

def qualify():
    a=state['atlas']
    capture('avant-capture.png')
    t=time.perf_counter()
    cpu=time.process_time()
    img,owner=project(a,state['seed'],state['base'],state['mask'],state['others'],'panneaux')
    elapsed=time.perf_counter()-t
    peak=memory()
    report=dict(projection_s=elapsed,cpu_processus_s=time.process_time()-cpu,pic_working_set_octets=peak,
            graphe_s=state['temps_graphe'],gpu=gpu.platform.renderer_get(),backend=gpu.platform.backend_type_get(),
            triangles=len(a.s.xyz),occulteurs=len(state['others']),statuts=dict(Counter(r['etat'] for r in a.records)),
            categories=dict(Counter(r['type'] for r in a.records)),chevauchements=len(a.overlaps),
            ilots_total=len(set(a.islands)),ilots_peints=len(set(a.islands[owner[owner>=0]])),
            triangles_peints=len(set(owner[owner>=0])),texels=int((owner>=0).sum()),
            hors_composante=int(np.count_nonzero(a.parts[owner[owner>=0]]!=a.parts[state['seed']])),
            proteges_changes=int(np.any(img[state['mask']]!=state['base'][state['mask']],axis=1).sum()))
    assert report['texels'] and report['ilots_peints']>1 and not report['proteges_changes'] and not report['hors_composante']
    # Select a seam for which both triangles actually received visible samples.
    visible=set(owner[owner>=0])
    pairs=[(i,r) for i,r in enumerate(a.records) if r['type']=='couture' and r['etat']=='vert'
           and all(r[k]//3 in visible for k in ('a','b'))]
    i,r=max(pairs,key=lambda item:min(np.sum(owner==item[1][k]//3) for k in ('a','b')))
    # Compare nearest painted texels owned by each incident triangle; reject remote samples.
    matched=equal=0
    pair_stats=[]
    for candidate,rec in pairs:
        samples=[]
        for k in ('a','b'):
            e=rec[k]
            y,x=np.where(owner==e//3)
            center=np.column_stack((x+.5,y+.5))
            u,v=lips(a.s.uv,e)[::-1 if k=='b' else 1]*a.size
            coords=u+(v-u)*np.linspace(.1,.9,9)[:,None]
            distances=np.linalg.norm(center[:,None]-coords,axis=2)
            idx=distances.argmin(0)
            samples.append((distances.min(0)<=1.5,img[y[idx],x[idx]]))
        use=samples[0][0]&samples[1][0]
        same=(samples[0][1]==samples[1][1]).all(1)&use
        matched+=int(use.sum())
        equal+=int(same.sum())
        pair_stats.append((int(same.sum()),int(use.sum()),candidate))
    best=max(pair_stats)
    i,r=best[2],a.records[best[2]]
    report.update(echantillons_comparables=matched,echantillons_meme_couleur=equal,meilleure_paire_meme_couleur=best[0])
    assert best[0]==9
    bpy.context.scene.odl_pair=i
    report.update(paires_couture_peintes=len(pairs),paire=i,residu=residual(a,r))
    im=image_from('apres.png',img)
    im.colorspace_settings.name='Non-Color'
    data=np.empty(len(im.pixels),np.float32)
    im.pixels.foreach_get(data)
    report['ecarts_png']=int(np.any(np.rint(data.reshape(512,512,4)[:,:,:3]*255)!=img,axis=2).sum())
    assert not report['ecarts_png']
    im.colorspace_settings.name='sRGB'
    show(im)
    capture('apres-capture.png')
    bpy.context.scene.odl_map=True
    capture('carte-capture.png')
    report['dessin_GPU_ms']=state.get('gpu_ms',{})
    report['motifs_GT']={}
    for motif in ('ligne','courbe','bande','damier','logo'):
        start=time.perf_counter()
        output,used=project(a,state['seed'],state['base'],state['mask'],state['others'],motif)
        count=int((used>=0).sum())
        assert count and np.array_equal(output[state['mask']],state['base'][state['mask']])
        report['motifs_GT'][motif]=dict(texels=count,ilots=len(set(a.islands[used[used>=0]])),secondes=time.perf_counter()-start)
        png(motif+'.png',output[::-1])
    src=lab.ASSETS/'reference-atlas.glb'
    s,others,ids=read_mesh()
    report['geometrie_identique']=bool(np.array_equal(s.xyz,a.s.xyz) and np.array_equal(s.uv,a.s.uv) and ids==state['ids'] and np.array_equal(others,state['others']))
    report['glb_sha256']=hashlib.sha256(src.read_bytes()).hexdigest()
    assert report['geometrie_identique'] and report['glb_sha256']=='311e0f21a1908be879ec2f33c483343fa43fa18af83d7eb978fd4c679f48d005'
    save('carte.json',dict(resolution=512,faces_body=ids,ilots=a.islands.tolist(),chevauchements=a.overlaps,raccords=a.records))
    save('gt.json',report)
    bpy.ops.wm.quit_blender()

def memory():
    from ctypes import wintypes as w
    class Counters(ctypes.Structure):
        _fields_=[('size',w.DWORD),('faults',w.DWORD)]+[(s,ctypes.c_size_t) for s in ('peak','current','a','b','c','d','e','f')]
    mem=Counters()
    mem.size=ctypes.sizeof(mem)
    if not ctypes.windll.psapi.GetProcessMemoryInfo(ctypes.c_void_p(-1),ctypes.byref(mem),mem.size):
        raise OSError('Mesure mémoire indisponible')
    return mem.peak

def guard(fn):
    def run():
        try:
            return fn()
        except Exception:
            (OUT/'diagnostic.txt').write_text(traceback.format_exc(),encoding='utf-8')
            if auto:
                bpy.ops.wm.quit_blender()
            raise
    return run

def start():
    for cls in (Panel,Change,NextLip,FromFace,Paint):
        bpy.utils.register_class(cls)
    scene=bpy.types.Scene
    scene.odl_map=bpy.props.BoolProperty(name='Carte des raccords',update=redraw)
    scene.odl_pair=bpy.props.IntProperty(name='Association',min=0,update=redraw)
    scene.odl_pattern=bpy.props.EnumProperty(name='Motif',items=[(v,v,'') for v in ('ligne','courbe','bande','damier','logo','panneaux')])
    bpy.types.SpaceView3D.draw_handler_add(draw,('3D',),'WINDOW','POST_VIEW')
    bpy.types.SpaceImageEditor.draw_handler_add(draw,('UV',),'WINDOW','POST_PIXEL')
    lab.setup=guard(setup)
    lab.start()

if __name__=='__main__':
    import atelier
    bpy.app.timers.register(atelier.guard(atelier.start),first_interval=.6)

