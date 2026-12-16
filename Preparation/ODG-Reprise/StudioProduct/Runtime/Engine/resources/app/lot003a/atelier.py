"""Adaptateur de contrôle visuel. Le moteur et la recette CLI n'importent pas bpy."""
import json
import math
import sys
import time
import traceback
from pathlib import Path
import bpy
import numpy as np
from mathutils import Vector

HERE=Path(__file__).resolve().parent
sys.path[:0]=[str(HERE),str(HERE.parent)]
import laboratoire as lab
from scene import model, MOTIFS
from engine import Canvas, SceneIndex
from opencl import Device
from metrics import stats
OUT=HERE/'preuves'
AUTO='--recette003' in sys.argv
state={}


def draw_pose(pose,quality):
    c=state['hq' if quality else 'quick']
    im=state['large' if quality else 'small']
    t=time.perf_counter()
    c.render(bpy.context.scene.odl003_motif,pose,aa=2 if quality else 1)
    projection=time.perf_counter()-t
    rgb=c.image.view(np.uint8).reshape(-1).astype(np.float32)
    rgb*=1/255
    im.pixels.foreach_set(rgb)
    im.update()
    if state['node'].image!=im:
        state['node'].image=im
        lab.image_editor(im)
        for area in bpy.context.screen.areas:
            if area.type=='IMAGE_EDITOR':
                with lab.override(area): bpy.ops.image.view_all(fit_view=True)
    for area in bpy.context.screen.areas:
        if area.type in ('VIEW_3D','IMAGE_EDITOR'): area.tag_redraw()
    return projection*1000,(time.perf_counter()-t-projection)*1000


class Manip(bpy.types.Operator):
    bl_idname='odl003.manip'
    bl_label='Manipuler le motif 003A'
    def invoke(self,ctx,event):
        self.origin=(event.mouse_x,event.mouse_y)
        if AUTO: state['origine_evenement']=self.origin
        self.initial=state['pose']
        self.pose=self.initial
        ctx.window_manager.modal_handler_add(self)
        return {'RUNNING_MODAL'}
    def modal(self,ctx,event):
        if event.type=='MOUSEMOVE':
            x=(event.mouse_x-self.origin[0])/500
            y=(event.mouse_y-self.origin[1])/500
            dx,dy,angle,scale=self.initial
            if event.shift: angle+=x*math.pi
            elif event.ctrl: scale*=math.exp(max(-3,min(3,y)))
            else: dx+=x;dy+=y
            self.pose=(dx,dy,angle,scale)
            draw_pose(self.pose,False)
            if AUTO and state.get('phase')=='mouvement':
                state['pose_observee']=self.pose
                state['phase']='dessin'
        elif event.type in ('RIGHTMOUSE','ESC'):
            draw_pose(self.initial,True)
            return {'CANCELLED'}
        elif (event.type=='LEFTMOUSE' and event.value=='RELEASE') or event.type=='RET':
            state['pose']=self.pose
            draw_pose(self.pose,True)
            return {'FINISHED'}
        return {'RUNNING_MODAL'}


class Panel(bpy.types.Panel):
    bl_idname='DATA_PT_odl003'
    bl_label='Projection 003A'
    bl_space_type='PROPERTIES'
    bl_region_type='WINDOW'
    bl_context='data'
    def draw(self,ctx):
        ui=self.layout
        ui.prop(ctx.scene,'odl003_motif')
        ui.operator('odl003.manip')
        ui.label(text='Souris : déplacer · Maj : tourner')
        ui.label(text='Ctrl : échelle · Entrée : valider en 4K')


def capture(name):
    bpy.ops.wm.redraw_timer(type='DRAW_WIN_SWAP',iterations=2)
    bpy.ops.screen.screenshot(filepath=str(OUT/name))


def recipe():
    capture('avant-manipulation.png')
    latency=[]; projection=[]; upload=[]; swap=[]
    for i in range(52):
        step=i/51
        pose=(step*.16,-step*.07,step*.42,1-.28*step)
        start=time.perf_counter()
        p,u=draw_pose(pose,False)
        display=time.perf_counter()
        bpy.ops.wm.redraw_timer(type='DRAW_WIN_SWAP',iterations=1)
        end=time.perf_counter()
        if i>=4:
            latency.append((end-start)*1000);projection.append(p);upload.append(u);swap.append((end-display)*1000)
    capture('apercu-manipule.png')
    start=time.perf_counter()
    p,u=draw_pose(pose,True)
    bpy.ops.wm.redraw_timer(type='DRAW_WIN_SWAP',iterations=1)
    elapsed=(time.perf_counter()-start)*1000
    capture('apres-validation-4k.png')
    report=dict(backend=state['device'].name if state['device'] else 'CPU',pose=pose,
                entree_logicielle_vers_swap_ms=stats(latency),projection_ms=stats(projection),
                mise_a_jour_image_ms=stats(upload),dessin_swap_ms=stats(swap),fps=1000/np.mean(latency),
                validation_HQ_4k_ms=elapsed,projection_HQ_4k_ms=p,mise_a_jour_HQ_ms=u)
    state.update(rapport=report,geste=0,phase='ouvrir',observations=[])
    bpy.types.SpaceView3D.draw_handler_add(frame_presented,(),'WINDOW','POST_PIXEL')
    bpy.app.timers.register(guard(event_recipe),first_interval=.1)


def frame_presented():
    if state.get('phase')=='dessin':
        state['delai_evenement']=(time.perf_counter()-state['debut_geste'])*1000
        state['phase']='relacher'


def event_recipe():
    window=bpy.context.window_manager.windows[0]
    area=next(a for a in window.screen.areas if a.type=='VIEW_3D')
    phase=state['phase']
    if phase=='ouvrir':
        with lab.override(area):
            assert bpy.ops.odl003.manip('INVOKE_DEFAULT')=={'RUNNING_MODAL'}
        i=state['geste']
        x,y=state['origine_evenement']
        # Rester dans la fenêtre même si le pointeur démarre près du bord.
        x+=40 if x<window.width-50 else -40
        y+=30 if y<window.height-50 else -30
        state.update(phase='mouvement',debut_geste=time.perf_counter(),position=(x,y),pose_avant=state['pose'])
        window.event_simulate(type='MOUSEMOVE',value='NOTHING',x=x,y=y,shift=i==1,ctrl=i==2)
    elif phase=='relacher':
        i=state['geste']
        previous=np.array(state['pose_avant'])
        current=np.array(state['pose_observee'])
        changed=(abs(current-previous)>1e-8).tolist()
        assert changed==[[True,True,False,False],[False,False,True,False],[False,False,False,True]][i],changed
        state['observations'].append(dict(geste=['translation','rotation','echelle'][i],pose=current.tolist(),
                                           evenement_vers_dessin_ms=state['delai_evenement']))
        state['phase']='validation'
        x,y=state['position']
        window.event_simulate(type='LEFTMOUSE',value='RELEASE',x=x,y=y)
    elif phase=='validation' and state['pose']==state['pose_observee']:
        state['geste']+=1
        if state['geste']==3:
            state['rapport']['operateur_modal']=state['observations']
            (OUT/'interaction.json').write_text(json.dumps(state['rapport'],indent=2))
            bpy.ops.wm.quit_blender()
            return None
        state['phase']='ouvrir'
    if time.perf_counter()-state['debut_geste']>8: raise TimeoutError(phase)
    return .015


def setup():
    lab.configure()
    bpy.ops.object.mode_set(mode='OBJECT')
    corrections=HERE.parent/'lot002/preuves/corrections-session.json'
    a,o,k,_=model(edits=corrections if corrections.exists() and not AUTO else None)
    index=SceneIndex(a,o,k)
    try: device=Device()
    except (OSError,RuntimeError): device=None
    state.update(device=device,quick=Canvas(index,512,512,device),hq=Canvas(index,4096,4096,device),pose=(0,0,0,1))
    state['node']=lab.bridge.overlay_node(lab.body.active_material,lab.body.active_material[lab.bridge.MATERIAL])
    for key,n in [('small',512),('large',4096)]:
        state[key]=bpy.data.images.new('Projection '+str(n),width=n,height=n,alpha=True)
    for area in bpy.context.screen.areas:
        if area.type=='VIEW_3D':
            area.spaces.active.region_3d.view_rotation=Vector((2,-3,4)).to_track_quat('Z','Y')
            area.spaces.active.region_3d.view_distance=5.6
            area.spaces.active.overlay.show_overlays=False
    draw_pose(state['pose'],False)
    for area in bpy.context.screen.areas:
        if area.type=='IMAGE_EDITOR':
            with lab.override(area): bpy.ops.image.view_all(fit_view=True)
    if AUTO: bpy.app.timers.register(guard(recipe),first_interval=2)


def guard(fn):
    def wrapped():
        try: return fn()
        except Exception:
            (OUT/'diagnostic-interface.txt').write_text(traceback.format_exc(),encoding='utf-8')
            if AUTO: bpy.ops.wm.quit_blender()
            raise
    return wrapped


def start():
    OUT.mkdir(exist_ok=True)
    bpy.utils.register_class(Manip)
    bpy.utils.register_class(Panel)
    bpy.types.Scene.odl003_motif=bpy.props.EnumProperty(name='Motif',items=[(v,v,'') for v in MOTIFS],default='bande')
    lab.setup=guard(setup)
    lab.start()


if __name__=='__main__':
    # Nom unique: le module du lot 002 s'appelle également atelier.
    import importlib.util
    spec=importlib.util.spec_from_file_location('odl003_view',__file__)
    module=importlib.util.module_from_spec(spec)
    sys.modules[spec.name]=module
    spec.loader.exec_module(module)
    bpy.app.timers.register(module.guard(module.start),first_interval=.6)

