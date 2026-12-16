import sys,time,json,traceback
import base64
from xml.sax.saxutils import escape
from pathlib import Path
import bpy
import numpy as np
from bpy_extras import view3d_utils
from bpy_extras.io_utils import ImportHelper
from mathutils import Vector
HERE=Path(__file__).resolve().parent
sys.path[:0]=[str(HERE),str(HERE.parent)]
import laboratoire as lab
from studio import Studio
from projectors import projector,frame,VIEWS
from document import Document,layer,sized_pose
from graphics import decode
from studio import encoded
from metrics import stats
OUT=HERE/'preuves'
AUTO='--captures003b' in sys.argv
S={}

def selected():
    layers=S['doc'].state['layers']
    if not layers:raise ValueError('Créer un calque')
    return layers[min(bpy.context.scene.b_index,len(layers)-1)]['id']

def present():
    start=time.perf_counter()
    img=S['studio'].render()
    h,w=img.shape[:2]
    im=S.get('image')
    if im is None or list(im.size)!=[w,h]:
        im=bpy.data.images.new('Atelier 003B',width=w,height=h,alpha=True)
        S['image']=im
        S['node'].image=im
        lab.image_editor(im)
    im.pixels.foreach_set((img.ravel().astype(np.float32)/255))
    im.update()
    for area in bpy.context.screen.areas:area.tag_redraw()
    return (time.perf_counter()-start)*1000

def load(path):
    d=Document.load(path);studio=Studio(d)
    if 'studio' in S:S['studio'].close()
    S.update(doc=d,studio=studio)
    bpy.context.scene.b_index=0
    present()
    sync()

def sync(scene=None,context=None):
    if 'doc' not in S or not S['doc'].state['layers']:return
    l=S['doc'].effective(selected());sc=bpy.context.scene
    sc.b_pose=l['pose'];sc.b_alpha=l['opacity'];sc.b_ratio=l['aspect'];sc.b_mirror=l['mirror']
    sc.b_origin=l['projector']['origin'];sc.b_axis=l['projector']['direction']
    sc.b_persp=l['projector']['perspective'];sc.b_quality=l['quality']
    sc.b_scope=','.join(map(str,l['scope']))

class Action(bpy.types.Operator):
    bl_idname='odl003b.action'
    bl_label='Modifier le document'
    action:bpy.props.StringProperty()
    def execute(self,ctx):
        sc=ctx.scene;d=S['doc'];action=self.action
        try:
            if action=='ouvrir':load(bpy.path.abspath(sc.b_path));return {'FINISHED'}
            if action=='sauver':d.save(bpy.path.abspath(sc.b_path));return {'FINISHED'}
            if action=='source':
                key=d.effective(selected())['source'];asset=d.state['assets'][key]
                if asset['ext']!='svg':raise ValueError('Sélectionner un SVG')
                tx=bpy.data.texts.get('Source du calque.svg') or bpy.data.texts.new('Source du calque.svg')
                tx.from_string(base64.b64decode(asset['bytes']).decode('utf-8-sig'))
                tx['calque']=selected()
                self.report({'INFO'},'Source du calque.svg ouverte dans les blocs de texte Blender')
                return {'FINISHED'}
            if action=='creer':
                from propositions import svg
                color='#'+''.join(f'{round(v*255):02x}' for v in sc.b_color)
                motif={'texte':f'<text x="400" y="160" text-anchor="middle" fill="{color}" font-family="sans-serif" font-weight="bold" font-size="152">{escape(sc.b_text)}</text>',
                       'forme':f'<path fill="{color}" d="M0 195L180 5H800L620 195Z"/>',
                       'degrade':f'<defs><linearGradient id="g"><stop stop-color="{color}"/><stop offset="1" stop-color="{color}" stop-opacity="0"/></linearGradient></defs><rect width="800" height="200" fill="url(#g)"/>',
                       'repetition':f'<defs><pattern id="r" width="70" height="40" patternUnits="userSpaceOnUse"><path d="M0 40L30 0H50L20 40Z" fill="{color}"/></pattern></defs><rect width="800" height="200" fill="url(#r)"/>'}[sc.b_kind]
                with d.edit():
                    l=layer(d.asset('svg',svg(800,200,motif)),projector(),S['studio'].seed)
                    l['pose'][2:4]=[1,.25];l['name']=sc.b_text if sc.b_kind=='texte' else sc.b_kind
                    d.state['layers'].append(l);present()
                sc.b_index=len(d.state['layers'])-1;sync();return {'FINISHED'}
            if action in ('undo','redo'):d.history(action=='redo')
            else:
                id=selected();l=d.effective(id)
                with d.edit():
                    if action=='appliquer':
                        pose=sized_pose(l['pose'],sc.b_pose,sc.b_ratio)
                        p=projector(direction=sc.b_axis,perspective=sc.b_persp)
                        p['origin']=list(sc.b_origin)
                        scope=[int(x) for x in sc.b_scope.split(',')]
                        if not scope or min(scope)<0 or max(scope)>=len(S['studio'].a.parts):raise ValueError('Faces hors modèle')
                        d.change(id,pose=pose,opacity=sc.b_alpha,aspect=sc.b_ratio,mirror=list(sc.b_mirror),projector=p,quality=sc.b_quality,scope=scope)
                    elif action=='sansmasque':d.change(id,mask=None)
                    elif action=='liretexte':
                        tx=bpy.data.texts.get('Source du calque.svg')
                        if not tx or tx.get('calque')!=id:raise ValueError('Ouvrir la source de ce calque')
                        d.change(id,source=d.asset('svg',tx.as_string().encode('utf-8')))
                    elif action in VIEWS:d.change(id,projector=projector(action,perspective=sc.b_persp))
                    elif action=='fit':d.change(id,pose=S['studio'].fit(l))
                    elif action in ('clone','copie'):
                        d.duplicate(id,action=='clone');sc.b_index=len(d.state['layers'])-1
                    elif action=='rompre':d.unlink(id)
                    elif action=='supprimer':d.delete(id)
                    elif action in ('visible','locked'):d.change(id,**{action:not l[action]})
                    elif action in ('haut','bas'):
                        d.order(id,1 if action=='haut' else -1);sc.b_index=d.state['layers'].index(d.get(id))
                    present()
            present();sync()
        except Exception as exc:
            self.report({'ERROR'},str(exc));return {'CANCELLED'}
        return {'FINISHED'}

class Import(bpy.types.Operator,ImportHelper):
    bl_idname='odl003b.importer'
    bl_label='Importer un graphisme'
    filter_glob:bpy.props.StringProperty(default='*.svg;*.png;*.jpg;*.jpeg;*.webp',options={'HIDDEN'})
    usage:bpy.props.StringProperty(default='nouveau',options={'HIDDEN'})
    def execute(self,ctx):
        path=Path(self.filepath);d=S['doc']
        try:
            with d.edit():
                key=d.asset(path.suffix,path.read_bytes())
                if self.usage=='masque':
                    bits=decode(d.state['assets'][key],max(d.state['size']))[::-1,:,3]!=0
                    if bits.shape!=S['studio'].mask.shape:raise ValueError('Masque RGBA aux dimensions du document attendu')
                    d.change(selected(),mask=encoded(np.packbits(bits)))
                elif self.usage=='remplacer':d.change(selected(),source=key)
                else:
                    l=layer(key,projector(),S['studio'].seed)
                    l['name']=path.stem;d.state['layers'].append(l)
                present()
            if self.usage=='nouveau':ctx.scene.b_index=len(d.state['layers'])-1
            sync()
        except Exception as e:self.report({'ERROR'},str(e));return {'CANCELLED'}
        return {'FINISHED'}

class Drag(bpy.types.Operator):
    bl_idname='odl003b.drag'
    bl_label='Placer sur la carrosserie'
    def invoke(self,ctx,event):
        self.id=selected();self.l=S['doc'].effective(self.id)
        if self.l['locked']:return {'CANCELLED'}
        self.old=S['doc'].state
        from copy import deepcopy
        S['doc'].state=deepcopy(self.old)
        self.x=event.mouse_x;self.y=event.mouse_y
        ctx.window_manager.modal_handler_add(self)
        return {'RUNNING_MODAL'}

    def modal(self,ctx,e):
        d=S['doc']
        if e.type in ('ESC','RIGHTMOUSE'):
            d.state=self.old;present();sync();return {'CANCELLED'}
        if e.type=='LEFTMOUSE' and e.value=='RELEASE':
            if d.state!=self.old:d.past.append(self.old);d.future.clear()
            sync();return {'FINISHED'}
        if e.type!='MOUSEMOVE':return {'RUNNING_MODAL'}
        for area in ctx.screen.areas:
            if area.type!='VIEW_3D':continue
            reg=next(r for r in area.regions if r.type=='WINDOW')
            mx,my=e.mouse_x-reg.x,e.mouse_y-reg.y
            if not (0<=mx<reg.width and 0<=my<reg.height):continue
            rv=area.spaces.active.region_3d
            origin=view3d_utils.region_2d_to_origin_3d(reg,rv,(mx,my))
            ray=view3d_utils.region_2d_to_vector_3d(reg,rv,(mx,my))
            ok,pos,normal,face,obj,_=ctx.scene.ray_cast(ctx.evaluated_depsgraph_get(),origin,ray)
            if not ok or obj.original!=lab.body:continue
            atlas=S['studio'].a
            tri=S['faces_body'].get(face)
            if tri is None or tri in atlas.blocked or atlas.parts[tri] not in atlas.parts[self.l['scope']]:continue
            pose=list(self.l['pose']);p=self.l['projector']
            if e.shift:pose[4]+=(e.mouse_x-self.x)*.35
            elif e.ctrl:
                scale=np.exp(np.clip((e.mouse_y-self.y)/250,-3,3));pose[2]*=scale;pose[3]*=scale
            else:
                if e.alt:p=projector(direction=normal,center=pos)
                point=frame(p)@(np.asarray(pos)-p['origin'])
                if p['perspective'] and point[2]>=0:continue
                pose[:2]=(point[:2]*(p['focale']/-point[2] if p['perspective'] else 1)).tolist()
            d.change(self.id,pose=pose,projector=p);present()
            if AUTO and S.get('phase')=='move':
                S['phase']='draw';S['face_hit']=face
        return {'RUNNING_MODAL'}

class Decisions(bpy.types.Operator,ImportHelper):
    bl_idname='odl003b.decisions'
    bl_label='Reprendre les décisions de raccord 002'
    filter_glob:bpy.props.StringProperty(default='*.json',options={'HIDDEN'})
    def execute(self,ctx):
        import hashlib
        try:
            data=json.loads(Path(self.filepath).read_text(encoding='utf-8'))
            surface=S['studio'].a.s
            signature=hashlib.sha256(surface.xyz.tobytes()+surface.uv.tobytes()).hexdigest()
            if data['empreinte']!=signature:raise ValueError('Couple maillage–atlas différent')
            with S['doc'].edit():
                S['doc'].state['decisions']=data['operations'];present()
        except Exception as exc:self.report({'ERROR'},str(exc));return {'CANCELLED'}
        return {'FINISHED'}

class Panel(bpy.types.Panel):
    bl_label='Atelier artistique 003B';bl_idname='DATA_PT_atelier003b'
    bl_space_type='PROPERTIES';bl_region_type='WINDOW';bl_context='data'
    def draw(self,ctx):
        ui=self.layout;sc=ctx.scene
        if 'doc' not in S:return
        def row(items):
            r=ui.row(align=True)
            for key,title in items:r.operator('odl003b.action',text=title).action=key
        ui.prop(sc,'b_path');row([('ouvrir','Ouvrir'),('sauver','Enregistrer')])
        ui.operator('odl003b.decisions');ui.operator('odl003b.importer');ui.prop(sc,'b_index')
        ui.prop(sc,'b_kind');ui.prop(sc,'b_color')
        if sc.b_kind=='texte':ui.prop(sc,'b_text')
        row([('creer','Créer le graphisme')])
        if S['doc'].state['layers']:
            l=S['doc'].effective(selected());ui.label(text=l.get('name','Graphisme'))
            ui.operator('odl003b.drag')
            ui.label(text='Maj rotation · Ctrl échelle · Alt normale')
            row([('copie','Dupliquer'),('clone','Symétrie'),('rompre','Dissocier')])
            row([('haut','Monter'),('bas','Descendre'),('supprimer','Supprimer')])
            row([('visible','Masquer' if l['visible'] else 'Afficher'),('locked','Déverrouiller' if l['locked'] else 'Verrouiller')])
            for keys in [('avant','arriere','dessus'),('gauche','droit','dessous')]:row([(k,k) for k in keys])
            ui.operator('odl003b.importer',text='Remplacer la source').usage='remplacer'
            row([('source','Éditer le SVG'),('liretexte','Reprendre le texte SVG')])
            ui.operator('odl003b.importer',text='Masque RGBA du calque').usage='masque'
            row([('sansmasque','Retirer le masque')])
            for key in ('b_scope','b_origin','b_axis','b_persp','b_pose','b_ratio','b_mirror','b_alpha','b_quality'):ui.prop(sc,key)
            row([('appliquer','Appliquer'),('fit','Ajuster')])
        row([('undo','Annuler'),('redo','Rétablir')])

def captures():
    timings=[]
    for name in ('Sprint-71','Aurel-28'):
        load(HERE/'projets'/(name+'.odl3b'))
        for label,vec in dict(avant=(0,-1,.12),arriere=(0,1,.12),gauche=(1,0,.09),droit=(-1,0,.09),dessus=(0,0,1),trois_quarts=(2,-3,1.7)).items():
            for area in bpy.context.screen.areas:
                if area.type=='VIEW_3D':
                    reg=area.spaces.active.region_3d
                    reg.view_rotation=Vector(vec).to_track_quat('Z','Y')
                    reg.view_perspective='ORTHO';reg.view_distance=6.6;reg.view_location=(0,0,.5)
            t=time.perf_counter()
            bpy.ops.wm.redraw_timer(type='DRAW_WIN_SWAP',iterations=2)
            timings.append((time.perf_counter()-t)*500)
            bpy.ops.screen.screenshot(filepath=str(OUT/f'{name}-{label}.png'))
    S.update(phase='open',gesture=0,delays=[],draw_times=timings)
    bpy.context.scene.b_index=5
    bpy.types.SpaceView3D.draw_handler_add(drawn,(),'WINDOW','POST_PIXEL')
    bpy.app.timers.register(guard(test_drag),first_interval=.1)

def drawn():
    if S.get('phase')=='draw':
        S['delays'].append(dict(geste=['translation','rotation','echelle'][S['gesture']],
            face_blender=S['face_hit'],evenement_vers_dessin_ms=(time.perf_counter()-S['when'])*1000))
        S['phase']='release'

def test_drag():
    ctx=bpy.context
    area=next(a for a in ctx.screen.areas if a.type=='VIEW_3D')
    reg=next(r for r in area.regions if r.type=='WINDOW')
    i=S['gesture']
    if S['phase']=='open':
        target=view3d_utils.location_3d_to_region_2d(reg,area.spaces.active.region_3d,Vector((.18+i*.06,-1.34,.66)))
        x,y=int(reg.x+target.x),int(reg.y+target.y)
        S['before']=S['studio'].render().copy()
        with lab.override(area):assert bpy.ops.odl003b.drag('INVOKE_DEFAULT')=={'RUNNING_MODAL'}
        S.update(when=time.perf_counter(),phase='move',pointer=(x,y))
        ctx.window.event_simulate(type='MOUSEMOVE',value='NOTHING',x=x,y=y,shift=i==1,ctrl=i==2)
    elif S['phase']=='release':
        x,y=S['pointer'];S['phase']='history'
        ctx.window.event_simulate(type='LEFTMOUSE',value='RELEASE',x=x,y=y)
    elif S['phase']=='history' and S['doc'].past:
        final=S['studio'].render().copy()
        assert np.any(final!=S['before'])
        assert bpy.ops.odl003b.action(action='undo')=={'FINISHED'}
        assert np.array_equal(S['studio'].render(),S['before'])
        assert bpy.ops.odl003b.action(action='redo')=={'FINISHED'}
        assert np.array_equal(S['studio'].render(),final)
        S['doc'].past.clear()
        S['gesture']+=1
        if S['gesture']==3:
            (OUT/'affichage.json').write_text(json.dumps(dict(dessin_ms=stats(S['draw_times']),gestes=S['delays']),indent=2))
            bpy.ops.wm.quit_blender()
            return None
        S['phase']='open'
    if time.perf_counter()-S['when']>8:raise TimeoutError(S['phase'])
    return .02

def guard(fn):
    def run():
        try:return fn()
        except Exception:
            (OUT/'erreur-interface.txt').write_text(traceback.format_exc(),encoding='utf-8')
            if AUTO:bpy.ops.wm.quit_blender()
            raise
    return run

def setup():
    lab.configure();bpy.ops.object.mode_set(mode='OBJECT')
    faces=json.loads((HERE.parent/'lot002/preuves/carte.json').read_text())['faces_body']
    S['faces_body']={face:i for i,face in enumerate(faces)}
    S['node']=lab.bridge.overlay_node(lab.body.active_material,lab.body.active_material[lab.bridge.MATERIAL])
    for area in bpy.context.screen.areas:
        if area.type=='VIEW_3D':area.spaces.active.overlay.show_overlays=False
    load(HERE/'projets/Sprint-71.odl3b')
    for area in bpy.context.screen.areas:
        if area.type=='IMAGE_EDITOR':
            with lab.override(area):bpy.ops.image.view_all(fit_view=True)
    if AUTO:bpy.app.timers.register(guard(captures),first_interval=1)

def start():
    for cls in (Action,Import,Decisions,Drag,Panel):bpy.utils.register_class(cls)
    sc=bpy.types.Scene;p=bpy.props
    sc.b_index=p.IntProperty(name='Calque (depuis 0)',min=0,update=sync)
    sc.b_path=p.StringProperty(name='Document',subtype='FILE_PATH',default=str(HERE/'projets/session.odl3b'))
    sc.b_pose=p.FloatVectorProperty(name='X Y largeur hauteur angle',size=5)
    sc.b_alpha=p.FloatProperty(name='Opacité',min=0,max=1)
    sc.b_quality=p.IntProperty(name='Qualité SVG',min=1,default=1)
    sc.b_ratio=p.BoolProperty(name='Proportions liées');sc.b_mirror=p.BoolVectorProperty(name='Miroirs H/V',size=2)
    sc.b_origin=p.FloatVectorProperty(name='Origine du projecteur',size=3)
    sc.b_axis=p.FloatVectorProperty(name='Axe du projecteur',size=3)
    sc.b_scope=p.StringProperty(name='Faces des composantes')
    sc.b_persp=p.BoolProperty(name='Perspective')
    sc.b_text=p.StringProperty(name='Texte ou numéro',default='18')
    sc.b_color=p.FloatVectorProperty(name='Couleur',subtype='COLOR',size=3,min=0,max=1,default=(1,1,1))
    sc.b_kind=p.EnumProperty(name='Graphisme',items=[(v,v,'') for v in ('texte','forme','degrade','repetition')])
    lab.setup=guard(setup);lab.start()

if __name__=='__main__':
    import importlib.util
    spec=importlib.util.spec_from_file_location('odl003b_ui',__file__)
    module=importlib.util.module_from_spec(spec);sys.modules[spec.name]=module;spec.loader.exec_module(module)
    bpy.app.timers.register(module.guard(module.start),first_interval=.6)

