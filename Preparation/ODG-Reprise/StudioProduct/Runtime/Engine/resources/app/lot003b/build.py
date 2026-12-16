"""Spécialisation perspective du noyau 003A. Un seul point d'insertion vérifié."""
from pathlib import Path
import os,subprocess
here=Path(__file__).resolve().parent
src=here.parent/'lot003a'
out=here/'build'
out.mkdir(exist_ok=True)
target=out/'perspective.dll'
inputs=[Path(__file__),src/'cpu.c',src/'projection.cl']
if not target.exists() or target.stat().st_mtime<max(p.stat().st_mtime for p in inputs):
    kernel=(src/'projection.cl').read_text(encoding='utf-8')
    hook='        int box=cell('
    if kernel.count(hook)!=1:raise RuntimeError('Vérifier le contrat 003A')
    kernel=kernel.replace(hook,'        z = -1.0 / z; x *= z; y *= z;\n'+hook)
    (out/'projection.cl').write_text(kernel,encoding='utf-8')
    (out/'cpu.c').write_bytes((src/'cpu.c').read_bytes())
    bin=Path('C:/msys64/ucrt64/bin')
    env=dict(os.environ,PATH=str(bin)+';'+os.environ['PATH'],TEMP=str(out),TMP=str(out))
    subprocess.run([bin/'gcc.exe','-O3','-ffp-contract=off','-fopenmp','-shared','cpu.c','-lpng16','-o',target],cwd=out,env=env,check=True)

