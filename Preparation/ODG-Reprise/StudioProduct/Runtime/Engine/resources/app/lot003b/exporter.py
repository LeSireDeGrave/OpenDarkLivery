"""Reconstruction autonome d'un document artistique."""
import argparse
from pathlib import Path
from studio import Studio
from document import Document

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('projet',type=Path);p.add_argument('sortie',type=Path);p.add_argument('--cpu',action='store_true')
    a=p.parse_args()
    s=Studio(Document.load(a.projet),gpu=not a.cpu)
    try:s.export(a.sortie)
    finally:s.close()

