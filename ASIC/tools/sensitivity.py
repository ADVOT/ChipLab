"""Negative controls for the geometry checks. Does not modify designs."""
from foundation import *
import struct
from extract_cells import isomorphism,library

def run():
    base=BASE/'controls'
    base.mkdir(exist_ok=True)
    graph=BASE/'metal_graph'
    cmd(['g++','-O3','-std=c++20',Path(__file__).with_name('metal_graph.cpp'),'-o',graph],base,'build.log')
    # Rectangles: same material, neighbouring edge, via, and perpendicular track.
    clean=[(10,1,-160,0,220,120),(10,-1,220,0,580,120),(11,-1,360,20,460,100),
        (12,1,345,-100,480,430),(12,2,0,360,120,580)]
    tests=dict(clean=clean,short=clean+[(12,2,0,360,400,410)],
        open=clean[:1]+[(10,-1,232,0,580,120)]+clean[2:],
        missing_upper=clean[:3]+[(12,1,345,148,480,430)]+clean[4:])
    checked={}
    for tag,rows in tests.items():
        with (base/'probe.bin').open('wb') as f:
            f.write(struct.pack('<iii',len(rows),len(rows),3))
            for r in rows:f.write(struct.pack('<6i',*r))
        cmd([graph,'probe.bin','probe.ids','report.json'],base,tag+'.log')
        r=load(base/'report.json')
        detected={'clean':not(r['conflicts'] or r['unbridged'] or r['unseeded']) and r['islands'][1:]==[1,1],
            'short':r['conflicts']>0,'open':r['islands'][1]==2,'missing_upper':r['unbridged']==1}[tag]
        if not detected:raise ValueError((tag,r))
        checked[tag]=r
    m=library()['inv_1']
    ref=[(t.signature,t.g,t.s,t.d) for t in m.mos]
    pin={n:n for n in m.pins}
    isomorphism(ref,m,pin)
    gate_fault=[(sig,'Y',s,d) for sig,g,s,d in ref]
    try:
        isomorphism(gate_fault,m,pin)
    except ValueError:checked['gate_miswire']='detected'
    else:raise ValueError('gate fault was not rejected')
    save(ASIC/'runs/library'/'negative-controls.json',checked)
    print('PASS negative controls: touching edges, short, open, via missing upper metal, wrong MOS gate.')
if __name__=='__main__':run()
