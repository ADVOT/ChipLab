"""Bind the microscope to the installed model files. No fit to a die photograph."""
from foundation import ASIC,PDK,load,save,digest
from height_profiles import magic,d25
import re,argparse,gzip
from decimal import Decimal

def sample(name):
    base='sky130_fd_pr__'+name
    directory=PDK/'libs.ref/sky130_fd_pr/spice'
    p=directory/(base+'.pm3.spice')
    tt=directory/(base+'__tt.corner.spice')
    model=p.read_text()
    def values(rx,text=model):
        return [Decimal(t) for t in re.findall(rx,text,flags=re.I|re.M)]
    toxm=values(r'^\+\s*toxm\s*=\s*([+e\d.-]+)')
    toxe=values(r'^\+\s*toxe\s*=\s*\{([+e\d.-]+)\*'+re.escape(base)+r'__toxe_mult')
    dtox=values(r'^\+\s*dtox\s*=\s*([+e\d.-]+)')
    multiplier=values(r'^\+\s*'+re.escape(base)+r'__toxe_mult\s*=\s*([+e\d.-]+)',tt.read_text())
    if not(toxm and len(toxm)==len(toxe)==len(dtox) and len(set(toxm+toxe))==1 and
           set(dtox)=={0} and set(multiplier)=={1}):
        raise ValueError('Review oxide model for '+name)
    return dict(equivalentNm=float(toxm[0]*Decimal('1e9')),bins=len(toxm),
                files={f.relative_to(PDK).as_posix():digest(f) for f in (p,tt)})

def data():
    folder=ASIC.parent/'Native'/'Silicon';z=folder/'stack.json'
    expected=dict(version=1,unit='nm',origin='top of diff',profiles=[magic(),d25()])
    if load(z)!=expected:raise ValueError('regenerate height_profiles.py first')
    masters=load(ASIC/'runs/library/cells.json')['masters']
    found={t['model'] for c in masters.values() for t in c['mos']}
    for file in folder.glob('*.die.gz'):
        with gzip.open(file,'rb') as g:
            if g.read(8)!=b'CLGDS004':raise ValueError(file)
            import json
            cells=json.loads(g.read(int.from_bytes(g.read(4),'little')))['library']
            found.update(t['model'] for c in cells for t in c['mos'])
    return dict(version=1,unit='nm',stack=digest(z),reader=digest(__file__),
                oxides={n:sample(n) for n in sorted(found)},substrateCropNm=1500,
                scope=['Z heights follow the selected PDK visualization or extraction profile.',
                       'TOXE at TT without mismatch is a compact-model equivalent, not physical metrology.',
                       'The lower cut through silicon, inversion surface, dopant profiles and dielectric fill are illustrations.',
                       'XY gate windows are the extracted poly and active intersections.'])

if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('--check',action='store_true')
    dest=ASIC.parent/'Native/Silicon/materials.json'
    info=data()
    if cli.parse_args().check:
        if load(dest)!=info:raise ValueError('process data mismatch')
    else:save(dest,info)
    print('SKY130A',[(k,v['equivalentNm'],v['bins']) for k,v in info['oxides'].items()],digest(dest))
