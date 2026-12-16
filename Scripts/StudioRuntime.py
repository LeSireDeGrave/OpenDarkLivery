"""Assemble the versioned Studio sources with explicitly validated local inputs."""
from pathlib import Path
import argparse, hashlib, json, os, shutil, subprocess

def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f,'sha256').hexdigest()

def copy_from(root,target,entries):
    for name,h in entries.items():
        relative=Path(name)
        if relative.is_absolute() or '..' in relative.parts:
            raise ValueError(f'Chemin de ressource invalide {relative}')
        src=root/relative
        if not src.is_file() or digest(src)!=h:
            raise ValueError(f'Entrée absente ou différente {src}')
        dst=target/relative
        dst.parent.mkdir(parents=True,exist_ok=True)
        if not dst.exists() or digest(dst)!=h:
            shutil.copyfile(src,dst)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('local',type=Path,help='Répertoire contenant les entrées locales autorisées')
    parser.add_argument('output',type=Path)
    parser.add_argument('--gcc',type=Path,default=Path('C:/msys64/ucrt64/bin/gcc.exe'))
    parser.add_argument('--exact',action='store_true',help='Réutilise les DLL natives de référence vérifiées pour comparer à la RC installée')
    args=parser.parse_args()
    source=Path(__file__).resolve().parents[1]/'Preparation/ODG-Reprise/StudioProduct/Runtime'
    manifest=json.loads((source/'manifest.json').read_text('utf8'))
    if args.output.resolve() in (args.local.resolve(),source):
        raise ValueError('Choisissez un répertoire de fabrication distinct')
    copy_from(args.local,args.output,manifest['localInputs'])
    copy_from(source,args.output,manifest['sources'])
    if args.exact:
        copy_from(args.local,args.output,manifest['referenceNative'])
    else:
        engine=args.output.resolve()/'Engine/resources/app'
        gcc=args.gcc.resolve()
        env=dict(os.environ,PATH=str(gcc.parent)+os.pathsep+os.environ.get('PATH',''))
        ortho=engine/'lot003a'
        args_native=[str(gcc),'-O3','-ffp-contract=off','-fopenmp','-shared']
        subprocess.run([*args_native,'cpu.c','-lpng16','-o','cpu.dll'],cwd=ortho,env=env,check=True)
        perspective=engine/'lot003b/build'
        perspective.mkdir(exist_ok=True)
        kernel=(ortho/'projection.cl').read_text('utf8')
        hook='        int box=cell('
        if kernel.count(hook)!=1:
            raise ValueError('Le point d’insertion perspective a changé')
        (perspective/'projection.cl').write_text(kernel.replace(hook,'        z = -1.0 / z; x *= z; y *= z;\n'+hook),'utf8')
        shutil.copyfile(ortho/'cpu.c',perspective/'cpu.c')
        subprocess.run([*args_native,'cpu.c','-lpng16','-o','perspective.dll'],cwd=perspective,env=env,check=True)

if __name__=='__main__':
    main()
