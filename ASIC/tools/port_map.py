"""Check the exported macro terminals against GDS 16/5 and connected metal.

The digital core boundary is not a package bond pad. Use actual top-level
pin-purpose polygons, not estimated endpoints or the LEF abstract.
"""
from atlas import LAYER, LABELS, field, clean, k
from foundation import *
from collections import defaultdict, Counter
import re, gzip, struct, argparse

def extract(d):
    base=d.out/d.name
    path=base.with_suffix('.gds');boundary=base.with_suffix('.def')
    g=load(d.out/'geometry.json')
    if g['gds']!=digest(path) or g['def']!=digest(boundary) or g.get('wireCheck')!='PASS':
        raise ValueError('unverified or changed GDS / DEF')
    dest=ASIC.parent/'Native/Silicon'
    with gzip.open(dest/(d.key+'.die.gz')) as f:
        if f.read(8)!=b'CLGDS004':raise ValueError('version')
        header=json.loads(f.read(struct.unpack('<I',f.read(4))[0]))
    if header['report']['gds']!=g['gds']:raise ValueError('stale net index')
    expected={}
    rows=field(boundary.read_text(),'PINS')
    for row in rows:
        name=clean(row.split()[0])
        nid={'VGND':0,'VPWR':1}.get(name,header['ports'].get(name))
        key=clean(re.search(r'\+\s+NET\s+(\S+)',row)[1])
        direction=re.search(r'\+\s+DIRECTION\s+(\w+)',row)[1]
        if name in expected or nid is None:raise ValueError('port key '+name)
        shapes=[]
        for fragment in re.split(r'\+\s+PORT\b',row)[1:]:
            xy=re.search(r'\+\s+(?:PLACED|FIXED)\s+\(\s*(-?\d+)\s+(-?\d+)\s*\)\s+(\w+)',fragment)
            if not xy or xy[3]!='N':raise ValueError('pin orientation')
            x,y=int(xy[1]),int(xy[2])
            for m in re.finditer(r'\+\s+LAYER\s+(\w+)[^(]*\(\s*(-?\d+)\s+(-?\d+)\s*\)\s+\(\s*(-?\d+)\s+(-?\d+)\s*\)',fragment):
                z=LABELS[m[1]]
                shapes.append((z,x+int(m[2]),y+int(m[3]),x+int(m[4]),y+int(m[5])))
        if not shapes or (nid>=2 and len(shapes)!=1):raise ValueError((name,shapes))
        expected[name]=dict(name=name,netName=key,net=nid,direction=direction,shapes=shapes)
    layout=k.Layout();layout.read(str(path))
    top=layout.top_cell()
    if top.name!=d.name or abs(layout.dbu-.001)>1e-12:raise ValueError('GDS precision')
    ports=Counter();labels=defaultdict(list)
    for z in (8,10,12,14,16,18):
        layer=LAYER[z][0]
        for s in top.shapes(layout.layer(layer,16)).each():
            if not s.is_box():raise ValueError('unexpected port shape')
            b=s.box;ports[z,b.left,b.bottom,b.right,b.top]+=1
        for s in top.shapes(layout.layer(layer,5)).each():
            if not s.is_text():raise ValueError('unexpected label')
            t=s.text;labels[clean(t.string)].append((z,t.x,t.y))
    if set(labels)!=set(expected):raise ValueError(('unmatched labels',sorted(set(labels)^set(expected))[:8]))
    expected_shapes=Counter(s for port in expected.values() for s in port['shapes'])
    if ports!=expected_shapes:raise ValueError(('GDS vs DEF pin mismatch',list((expected_shapes-ports).items())[:2],list((ports-expected_shapes).items())[:2]))
    for n,port in expected.items():
        for z,x,y in labels[n]:
            if not any(z==w and a<=x<c and b<=y<e for w,a,b,c,e in port['shapes']):raise ValueError('misplaced text '+n)
        port['labels']=labels[n]
    index={'VGND':0,'VPWR':1}|header['ports']
    if {n:t['net'] for n,t in expected.items()}!=index or len(set(index.values()))!=len(index):
        raise ValueError('non-unique or unindexed terminals')
    report=dict(result='PASS',key=d.key,gds=g['gds'],**{'def':g['def']},signals=len(expected)-2,
        pinShapes=ports.total(),texts=sum(map(len,labels.values())),terminals=list(expected.values()))
    save(dest/(d.key+'.ports.json'),report,None)
    save(d.out/'ports.json',report)
    print('PASS GDS/DEF',d.key,report['signals'],'signal pins',report['pinShapes'],'pin rectangles',report['texts'],'labels',flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='*')
    for key in ap.parse_args().keys or IDS:extract(Design(key))
