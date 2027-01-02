"""Préparer les entrées natives Inno depuis un ZIP Release déjà extrait, sans compilation."""
import argparse, hashlib, json
from pathlib import Path

VERSION = '1.1.0'
def sha(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest()

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('package_root', type=Path)
    args = parser.parse_args()
    root = args.package_root.resolve()
    manifest = json.loads((root/'payload/payload-manifest.json').read_text('utf-8-sig'))
    assert manifest['version'] == VERSION and manifest['architecture'] == 'win-x64'
    components = json.loads((root/'dist/THIRD-PARTY-MANIFEST.json').read_text('utf-8-sig'))
    if components['applicationVersion'] != VERSION or components['binaryVersion'] != VERSION:
        raise ValueError('Versions de distribution incohérentes')
    for runtime in components['installerRuntimes']:
        if sha(root/'work'/runtime['file']) != runtime['sha256']:
            raise ValueError(runtime['file'])
    files = []
    for row in manifest['files']:
        rel = row['path'].replace('\\', '/')
        assert not rel.startswith('/') and '..' not in rel.split('/') and ':' not in rel
        source = root/'payload/Application'/rel
        assert sha(source) == row['sha256'], rel
        files.append((source, f'Versions/{VERSION}/{rel}', row['sha256']))
    state = f'Installation/{VERSION}'
    files.append((root/'work/OpenDarkLivery.ico',state+'/OpenDarkLivery.ico',sha(root/'work/OpenDarkLivery.ico')))
    for name in ['LICENSE','SOURCES.md','THIRD-PARTY-NOTICES.txt','INFORMATIONS-INSTALLATION.txt','NOTES-DE-VERSION.txt','LIMITATIONS.txt','MANUEL.md','THIRD-PARTY-MANIFEST.json']:
        source = root/'dist'/name
        files.append((source,state+'/Documentation/'+name,sha(source)))
    for source in sorted((root/'dist/Licences').rglob('*')):
        if source.is_file():
            files.append((source,state+'/Documentation/Licences/'+source.relative_to(root/'dist/Licences').as_posix(),sha(source)))
    # Manifeste utilisé par la désinstallation sélective ; son empreinte est figée dans l'EXE.
    text = ''.join(digest+'|'+dest.replace('/','\\')+'\n' for _,dest,digest in files)
    hashes = root/'work/files.sha256'
    hashes.write_text(text,encoding='utf-8')
    digest = sha(hashes)
    (root/'work/Manifest.iss').write_text('#define OdlManifestSha256 "'+digest+'"\n',encoding='utf-8')
    files.append((hashes,state+'/files.sha256',digest))
    dirs = {'Installation',state,'Versions',f'Versions/{VERSION}'}
    lines = ['[Files]']
    for source,dest,digest in files:
        target = Path(dest)
        parent = target.parent.as_posix()
        # Hash contrôle également l'entrée du compilateur Inno, sans modifier le fichier.
        lines.append('Source: "'+str(source)+'"; DestDir: "{app}\\'+parent.replace('/','\\')+'"; Hash: "'+digest+'"; Flags: ignoreversion uninsneveruninstall')
        while parent != '.':
            dirs.add(parent)
            parent = Path(parent).parent.as_posix()
    lines.append('[Dirs]')
    for directory in sorted(dirs):
        lines.append('Name: "{app}\\'+directory.replace('/','\\')+'"; Flags: uninsneveruninstall')
    (root/'work/Payload.iss').write_text('\n'.join(lines)+'\n',encoding='utf-8-sig')
    (root/'integrity-before.json').write_text(json.dumps({'applicationFiles':len(manifest['files']),'installedManagedFiles':len(files),'manifestSha256':digest},indent=2),encoding='utf-8')
    print(f'{len(manifest["files"])} fichiers applicatifs identiques ; entrées Inno et manifeste préparés.')

if __name__ == '__main__':
    main()
