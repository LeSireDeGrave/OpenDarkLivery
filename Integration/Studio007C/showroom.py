"""007C - contrôle CSP de livrées locales neuves, restauration du réglage de séance."""
from pathlib import Path
import sys,os,time,subprocess,base64,json,hashlib,shutil,uuid
from PIL import Image
ac=Path('C:/Program Files (x86)/Steam/steamapps/common/assettocorsa')
race=Path.home()/'Documents/Assetto Corsa/cfg/race.ini'
folder=Path(sys.argv[1])
key,skin,pose=sys.argv[2:5]
assert key in ('zhonghua','formula') and skin.startswith('ODL_007C_') and skin.isalnum()==False and all(c.isalnum() or c=='_' for c in skin)
car='snp_zhonghua_zidantou_wangan_spec' if key=='zhonghua' else 'odl_007c_formula_k'
root=ac/'content/cars'/car
file='BODY_D.dds' if key=='zhonghua' else 'SkinBase.dds'
if key=='formula' and not root.exists():
    source=ac/'sdk/dev/content/cars/formula_k'
    assert (source/'formula_K.kn5').exists()
    shutil.copytree(source,root)
    (root/'ODL_007C.txt').write_text('Local SDK test copy 007C')
if key=='formula':assert (root/'ODL_007C.txt').is_file()
target=root/'skins'/skin
def sha(f):return hashlib.sha256(f.read_bytes()).hexdigest()
def inventory():
    return {str(f.relative_to(root)):sha(f) for f in root.rglob('*') if f.is_file() and target not in f.parents}
before=inventory()
if not target.exists():
    target.mkdir()
    if key=='zhonghua':
        for name in ['ext_config.ini','metal_detail.dds']:
            preset='Zhonghua_White' if skin.endswith('BLANC') and name=='metal_detail.dds' else 'AUTOMATIONRED'
            shutil.copy2(root/'skins'/preset/name,target/name)
    shutil.copy2(folder/file,target/file)
    (target/'ui_skin.json').write_text(json.dumps(dict(skinname=skin,number='07',drivername='ODL',team='Studio 007C',country='France')))
    (target/'ODL_007C.txt').write_text(sha(target/file))
assert (target/'ODL_007C.txt').read_text()==sha(folder/file)==sha(target/file)
out=folder/(skin+'-'+pose+'.jpg')
assert not out.exists()
position={'droite':[-6.4,1.3,0],'flanc':[6.4,1.3,0],'avant':[3.45,2.25,-4.55],'dos':[3.45,2.25,4.55],'dessus':[.01,7,0]}[pose]
options=dict(CameraPosition=position,CameraLookAt=[0,.68 if key=='zhonghua' else .45,0],CameraFov=30,CameraTilt=0,Width=1920,Height=1080,AlignCar=True,AlignCameraHorizontally=True,AlignCameraVertically=True,Showroom='studio_white',SsaaMultiplier=1,UseFxaa=True)
options.update(AmbientBrightness=2.2,LightBrightness=2.8,BackgroundBrightness=1.2,AmbientUpColor='#FFFFFF',AmbientDownColor='#CBCDD4',LightColor='#FFFFFF',BackgroundColor='#CCCCCC',ToneMapping=2,ToneVersion=1,ToneGamma=1,ToneExposure=1,ToneWhitePoint=4,CarShadowsOpacity=1,LightDirection=[.55,.76,-.34],AlignCameraHorizontallyOffset=0,AlignCameraVerticallyOffset=0,AlignCameraHorizontallyOffsetRelative=False,AlignCameraVerticallyOffsetRelative=False)
def b64(s):return base64.b64encode(s.encode()).decode().rstrip('=')
cfg=f'''[__PREVIEW_GENERATION]
ACTIVE=1
HIDDEN=1
PRESET={b64(json.dumps(options))}
COMMENT={b64(skin)}
DESTINATION_0={out}
[RACE]
MODEL={car}
SKIN={skin}
TRACK=../showroom/studio_white
CONFIG_TRACK=
CARS=1
[CAR_0]
MODEL=-
SKIN={skin}
'''.encode()
original=race.read_bytes()
stamp=race.stat()
backup=folder/('sauvegarde-'+uuid.uuid4().hex+'.ini')
backup.write_bytes(original)
try:
    if race.read_bytes()!=original:raise RuntimeError('Séance modifiée')
    race.write_bytes(cfg)
    p=subprocess.Popen([ac/'acs.exe'],cwd=ac)
    try:ret=p.wait(timeout=100)
    except subprocess.TimeoutExpired:
        p.terminate();p.wait();raise
finally:
    if race.read_bytes()==cfg:
        race.write_bytes(original);os.utime(race,ns=(stamp.st_atime_ns,stamp.st_mtime_ns))
    assert race.read_bytes()==original
    backup.unlink()
assert before==inventory()
assert out.exists(),ret
with Image.open(out) as im:info=dict(size=im.size,format=im.format)
info.update(dds=sha(target/file),capture=sha(out),source=car,skin=skin,pose=pose,exit=ret,unchanged=len(before),sessionRestored=True)
out.with_suffix('.json').write_text(json.dumps(info,indent=2))
print(info)
