"""Input views of the SKY130 HD library used by the microscope and validation."""
from foundation import *
from collections import Counter, defaultdict
from dataclasses import dataclass
import re

SPICE=HD/'spice/sky130_fd_sc_hd.spice'
GDS=HD/'gds/sky130_fd_sc_hd.gds'
POWER={'VGND':0,'VNB':0,'VPWR':1,'VPB':1}
OUTPUTS={'X','Q','Y','HI','LO'}
def nm(value):
    n=float(value[:-1])*1e-6 if value.endswith('u') else float(value)
    return round(n*1000)

@dataclass
class Mos:
    ident:str
    d:str
    g:str
    s:str
    b:str
    model:str
    width:int
    length:int
    @property
    def p(self):return self.model.removeprefix('special_').startswith('pfet')
    @property
    def signature(self):return (self.model,self.width,self.length,self.b)

class Master:
    def __init__(self,part):
        self.source=part
        lines=part.splitlines()
        full,*self.pins=lines[0].split()[1:]
        self.name=full.removeprefix(CELL)
        self.input=[p for p in self.pins if p not in POWER and p not in OUTPUTS]
        self.output=[p for p in self.pins if p in OUTPUTS]
        self.mos=[]
        self.other=[]
        for line in lines[1:]:
            if not line or not line.startswith('X'):continue
            q=line.split()
            if len(q)>6 and re.fullmatch('sky130_fd_pr__(?:special_)?[np]fet.*',q[5]):
                pars=dict(t.split('=',1) for t in q[6:] if '=' in t)
                self.mos.append(Mos(*q[:5],q[5].removeprefix('sky130_fd_pr__'),nm(pars['w']),nm(pars['l'])))
            else:self.other.append(q)
        self.nodes=list(dict.fromkeys(self.pins+[n for x in self.mos for n in [x.d,x.g,x.s,x.b]]))
        self.gates=list(dict.fromkeys(x.g for x in self.mos))
        self.seq=self.name.startswith(('dfxtp_','dfrtp_'))
    def logic(self,signals,prior=0):
        v=signals
        name=self.name.rsplit('_',1)[0]
        if name.startswith('clkdlybuf4s') or name in ('buf','clkbuf','dlygate4sd1','dlygate4sd2','dlygate4sd3','dlymetal6s2s','dlymetal6s4s','dlymetal6s6s'):
            return {'X':v['A']}
        if name in ('inv','clkinv','clkinvlp','bufinv'):return {'Y':1-v['A']}
        if name in ('and2','or2','xor2','nand2','nor2','xnor2'):
            base=name.lstrip('n');a,b=v['A'],v['B']
            k=a&b if base=='and2' else (a|b if base=='or2' else a^b)
            if name in ('nand2','nor2','xnor2'):k=1-k
            return {self.output[0]:k}
        if name=='mux2':return {'X':v['A1'] if v['S'] else v['A0']}
        if self.seq:return {'Q':0 if v.get('RESET_B')==0 else (v['D'] if v['CLK'] else prior)}
        if name=='conb':return {'HI':1,'LO':0}
        if not self.output:return {}
        raise ValueError('unsupported functional master '+self.name)

def library():
    src=SPICE.read_text()
    parts=re.findall(r'^\.subckt\s+sky130_fd_sc_hd__.*?^\.ends\b[^\n]*',src,re.M|re.S|re.I)
    db={}
    for part in parts:
        m=Master(part)
        if m.name in db:raise ValueError('duplicate model '+m.name)
        db[m.name]=m
    if len(db)<300:raise ValueError('incomplete HD deck')
    return db

def used():
    names=set()
    for tag in IDS:
        for file in ['synthesis','geometry']:
            p=ASIC/'runs'/tag/(file+'.json')
            if p.is_file():names.update(load(p)['masters'])
    return sorted(names)

def netlist(path):
    text=Path(path).read_text()
    for name,instance,pins in re.findall(r'sky130_fd_sc_hd__(\w+)\s+(\S+)\s*\((.*?)\)\s*;',text,re.S):
        yield name,instance,dict(re.findall(r'\.(\w+)\s*\(\s*([^()\s]+)\s*\)',pins))
