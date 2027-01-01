"""Two documented, distinct SKY130A vertical models for the desktop microscope.
No estimate of oxide growth, dopant depth or lithography from these numbers.
"""
from foundation import *
from decimal import Decimal as D
from xml.etree import ElementTree as ET
import re

MAGIC=PDK/'libs.tech/magic/sky130A-extract.tech'
D25=PDK/'libs.tech/klayout/d25/sky130.lyd25'
KEYS=[0,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18]
# 22 is a variant of GDS 66/44, on poly instead of diffusion or tap.
MAGNAMES=['nwell','alldiff','alldiff','allpoly','alldiffcont','allli','mcon','allm1',
          'v1','allm2','v2','allm3','v3','allm4','v4','allm5','pc']
GDS=['64/20','65/20','65/44','66/20','66/44','67/20','67/44','68/20',
     '68/44','69/20','69/44','70/20','70/44','71/20','71/44','72/20']
D25NAMES=['nw','diff','tap','poly','licon_not_over_poly','li','mcon','met1',
          'via1','met2','via2','met3','via3','met4','via4','met5','licon_over_poly']

def profile(name,file,table,ids):
    layers=[]
    top=sum(table[ids[1]])
    for i,n,gds in zip(KEYS+[22],ids,GDS+['66/44'],strict=True):
        z,h=table[n]
        if h<=0:raise ValueError(n)
        layers.append(dict(index=i,gds=gds,token=n,bottom=float(z-top),height=float(h)))
    dim={k['index']:k for k in layers}
    for a,b in [(4,7),(5,7),(6,22),(22,8)]+[(i,i+1) for i in range(7,18)]:
        gap=dim[b]['bottom']-dim[a]['bottom']-dim[a]['height']
        if abs(gap)>.101:raise ValueError((a,b,gap))
    return dict(name=name,file=str(file.relative_to(PDK)),sha256=digest(file),
                shift=float(top),layers=layers)

def magic():
    d={}
    for l in MAGIC.read_text().splitlines():
        parts=l.split()
        if parts[:1]!=['height']:continue
        for n in parts[1].split(','):d[n]=(D(parts[2])*1000,D(parts[3])*1000)
    return profile('Magic',MAGIC,d,MAGNAMES)

def d25():
    text=ET.parse(D25).findtext('text')
    layers={n:a+'/'+b for n,a,b in re.findall(r'(\w+)\s*=\s*input\((\d+),\s*(\d+)\)',text)}
    if [layers['licon' if n.startswith('licon_') else n] for n in D25NAMES]!=GDS+['66/44']:
        raise ValueError('wrong D25 input layers')
    d={};top=D(0)
    for s in text.splitlines():
        m=re.match(r'^\s*z\((\w+),\s*(?:zstart:\s*(-?\d+)\.nm,\s*)?height:\s*(\d+)\.nm',s)
        if not m:continue
        z=D(m[2]) if m[2] else top
        h=D(m[3])
        d[m[1]]=(z,h);top=z+h
    return profile('KLayout D25',D25,d,D25NAMES)

if __name__=='__main__':
    data={'version':1,'unit':'nm','origin':'top of diff','profiles':[magic(),d25()]}
    out=ASIC.parent/'Native'/'Silicon'/'stack.json'
    save(out,data)
    print('PASS',[(x['name'],x['layers'][-2]) for x in data['profiles']],digest(out))
