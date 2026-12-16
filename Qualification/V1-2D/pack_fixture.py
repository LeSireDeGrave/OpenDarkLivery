"""Copie locale de preuve. Ce dossier est exclu de l'installation."""
from pathlib import Path
import shutil,json,sys
bin=Path(sys.argv[1])
pack=bin/'Parc-local'
engine=bin/'Engine/resources/app'
key='formula-recette'
test=pack/'vehicles'/key
test.mkdir(exist_ok=True,parents=True)
p=json.loads((pack/'profiles.json').read_text('utf8'))['formula']
c=json.loads((engine/'catalogue.json').read_text('utf8'))['formula']
(test/'profile.json').write_text(json.dumps(p))
(test/'catalogue.json').write_text(json.dumps(c))
(test/'vehicle.json').write_text(json.dumps(dict(version=1,game='ac',nativeId='odl-formula-recette-rc',
    compatibility='qualified',label='Formula K - recette du registre',manufacturer='Kunos',
    simulator='Assetto Corsa',provenance='SDK local - témoin de registre'),ensure_ascii=False),encoding='utf8')
for f in ('mesh','texture'):
    shutil.copyfile(pack/p[f],test/p[f])
for name in ('base','guard','guide'):
    shutil.copyfile(engine/f'formula-{name}.png',test/(name+'.png'))
shutil.copyfile(engine/'formula-design.png',engine/f'{key}-design.png')
shutil.copyfile(pack/'formula-thumb.png',test/'thumbnail.png')
