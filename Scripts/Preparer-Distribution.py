"""Package an existing Windows x64 Release without restore, compilation or private assets."""
import argparse, hashlib, json, os, re, zipfile, sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parent/'Distribution'))
from PublicStudio import MODULES, ENGINE, EMPTY, keep_dependency

def sha(data): return hashlib.sha256(data).hexdigest()

def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('application',type=Path)
    ap.add_argument('output',type=Path)
    ap.add_argument('--version',required=True)
    args=ap.parse_args()
    repo=Path(__file__).resolve().parents[1]
    app=args.application.resolve()
    if not (app/'OpenDarkLivery.Candidate.exe').is_file(): raise ValueError('Release application missing')
    assembly=(app/'OpenDarkLivery.Candidate.dll').read_bytes()
    if any(symbol in assembly for symbol in (b'AutoMeshKnowledge',b'RunStudio007Proof',b'OpenAutomobileProject')):
        raise ValueError('Utiliser OdlPublicDistribution=true et OdlPrivateManufacturing=false')
    if args.output.exists(): raise ValueError('Output exists; preserve the previous package')
    args.output.parent.mkdir(parents=True,exist_ok=True)
    photos={'Parc-local/'+name for name in ('photo.js','photoPanel.js','photoSalon.js','photoSign.js',
                                           'alpine.jpg','paris.jpg','barfleur.jpg')}
    entries={};excluded=[]
    for folder,dirs,files in os.walk(app,followlinks=False):
        dirs[:]=[d for d in dirs if not (Path(folder)/d).is_junction() and not (Path(folder)/d).is_symlink()]
        for name in files:
            path=Path(folder)/name
            if path.is_symlink(): continue
            rel=path.relative_to(app).as_posix();q=rel.lower();parts=q.split('/')
            allowed=False
            if len(parts)==1:
                allowed=path.suffix.lower() in ('.exe','.dll') or q.endswith(('.deps.json','.runtimeconfig.json')) or q in ('license','vehicle_uv.py','native_kn5.py','studiolanguages.json')
            elif q in ('directxtex/texconv.exe','directxtex/directxtex-license.txt'): allowed=True
            elif parts[0] in ('notices','licenses'): allowed=True
            elif parts[:2]==['runtimes','win-x64']: allowed=True
            elif parts[0]=='parc-local':
                allowed=rel in photos or parts[1]=='three' or q in ('parc-local/index.html','parc-local/view.js','parc-local/materiaux.js','parc-local/license.txt','parc-local/courtyard.exr','parc-local/studio.exr')
            elif parts[:3]==['engine','resources','app']:
                tail=parts[3:]
                allowed=(tail[0] in ('python','licences') and keep_dependency(Path(*tail))) or rel[len(ENGINE)+1:] in MODULES
            if any(x in parts for x in ('__pycache__','candidate-state','vehicles','game-logos','qualification')) or q.endswith(('.pdb','.pyc')): allowed=False
            if allowed: entries[rel]=path
            else: excluded.append(rel)
    if photos-entries.keys(): raise ValueError(f'Showroom incomplet : {sorted(photos-entries.keys())}')
    for file in ('texconv.exe','DirectXTex-LICENSE.txt'):
        if 'DirectXTex/'+file not in entries: raise ValueError('DirectXTex missing: '+file)
    if sha(entries['DirectXTex/texconv.exe'].read_bytes())!='dcfdec10244e02cf5037fba089c55fb7e1326b1c8181742d77d15fa5cb5eef06':
        raise ValueError('Unexpected texconv binary')
    required={'native_kn5.py','vehicle_uv.py','StudioLanguages.json','WebView2Loader.dll',*(ENGINE+'/'+n for n in MODULES)}
    if required-entries.keys(): raise ValueError(sorted(required-entries.keys()))
    for rel in entries:
        if Path(rel).suffix.lower() in ('.glb','.gltf','.obj','.fbx','.kn5','.dds','.odl3b','.odlauto','.meb','.mtx','.bff','.mas','.gmt','.kspkg','.uasset','.ucas','.utoc','.i3d','.shapes'):
            raise ValueError('Asset excluded from public edition: '+rel)
    if b'temoins.json' in entries[ENGINE+'/worker.py'].read_bytes() or b'from essais' in entries[ENGINE+'/lot003a/scene.py'].read_bytes():
        raise ValueError('Use Scripts/Distribution/PublicStudio.py for the release runtime')
    generated={rel:b'{}\n' for rel in EMPTY}
    # Historical local deployment notes are not runtime licence texts or public documentation.
    entries.pop('Notices/Studio007C.md',None)
    generated['Notices/Studio-runtime.md']=('Runtime Studio : Python, NumPy et Pillow avec leurs textes dans Engine/resources/app/python et licences. '
        'Three.js : Parc-local/three/LICENSE. Environnements de Greg Zaal pour Poly Haven, CC0 : Parc-local/license.txt. '
        'WebView2 : WebView2-LICENSE.txt. acgltf de semiloker, MIT : Engine/resources/app/outils/LICENSE. '
        'Les modèles, textures de jeux, gabarits et ressources personnelles ne sont pas inclus.\n').encode('utf-8')
    manifest=[]
    # Match this workstation's actual profile, not Python's documented C:/Users/Barney example.
    username=re.escape(os.environ.get('USERNAME','').encode('utf-8'))
    private=re.compile(rb'(?:[A-Za-z]:[\\/]Users[\\/]'+username+rb'(?:[\\/]|\b)|C:[\\/]Dev[\\/]OpenDarkLivery)',re.I)
    with zipfile.ZipFile(args.output,'x',zipfile.ZIP_DEFLATED,compresslevel=5) as z:
        for rel,value in sorted({**entries,**generated}.items()):
            data=value if isinstance(value,bytes) else value.read_bytes()
            if Path(rel).suffix.lower() in ('.py','.json','.js','.html','.md','.txt','.xml','.config') and private.search(data):
                raise ValueError('Private local path in selected payload: '+rel)
            z.writestr('Application/'+rel,data)
            manifest.append({'path':rel.replace('/','\\'),'bytes':len(data),'sha256':sha(data)})
        z.writestr('Installer-Distribution.ps1',(repo/'Scripts/Installer-Distribution.ps1').read_text('utf-8-sig').encode('utf-8-sig'))
        z.write(repo/'Docs/MANUEL.md','README.md')
        z.write(repo/'LICENSE','LICENSE')
        z.write(repo/f'Docs/RELEASE-v{args.version}.md','NOTES-DE-VERSION.txt')
        z.writestr('payload-manifest.json',json.dumps({'product':'OpenDarkLivery','version':args.version,'architecture':'win-x64','files':manifest},ensure_ascii=False,indent=2).encode('utf-8'))
        z.writestr('INSTALLATION.txt',('OpenDarkLivery — Le Sire de Grave\nCandidate locale, non publiée.\n'
            'Extraire toute l’archive dans un dossier de préparation. Ouvrir PowerShell dans ce dossier puis exécuter .\\Installer-Distribution.ps1.\n'
            'Prérequis : Windows x64, runtime .NET 10 x64 et WebView2 pour le Studio.\n'
            'Destination par défaut : %LOCALAPPDATA%\\Programs\\OpenDarkLivery. Profil séparé ; celui du raccourci existant est repris.\n'
            'Les anciennes versions sont conservées. Pour retirer seulement les fichiers inchangés de la version installée : .\\Installer-Distribution.ps1 -Desinstaller.\n'
            'Les ressources automobiles et les logos sont à fournir séparément avec leurs droits.\n'
            'Publication externe interdite avant vérification et fourniture des sources correspondantes GPL/LGPL, notices et validation utilisateur.\n').encode('utf-8'))
    digest=sha(args.output.read_bytes())
    args.output.with_suffix('.sha256').write_text(digest+'  '+args.output.name+'\n',encoding='utf-8')
    args.output.with_suffix('.manifest.json').write_text(json.dumps({'version':args.version,'files':len(manifest),'bytes':sum(x['bytes'] for x in manifest),'sha256':digest,'excluded':excluded},indent=2),encoding='utf-8')
    print(json.dumps({'files':len(manifest),'archiveBytes':args.output.stat().st_size,'sha256':digest}))

if __name__=='__main__':main()
