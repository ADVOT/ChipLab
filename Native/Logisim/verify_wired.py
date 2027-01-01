"""Bind the new Logisim drawing to the locked ASIC revision, without re-numbering gates.
Run after extraction. Never infer electrical identity from similar names or distance.
"""
import argparse, collections, gzip, hashlib, json, struct
from pathlib import Path
from xml.etree import ElementTree as ET
import build_pipeline as spec
from pipeline_wires import describe

def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()

def key(p):
    x,y=p['pos']
    return f"{p['name']}@{x},{y}"

def need(ok,why):
    if not ok:raise ValueError(why)

def save(p,x):
    p.write_text(json.dumps(x,ensure_ascii=False,indent=2)+'\n',encoding='utf8')

def labels_clear(top):
    parts=top['parts']
    for p in parts:
        if p['name'] not in ('Text','Tunnel'):continue
        x,y,w,h=p['box']
        # The boundary / arrow tip intentionally touches the connected lead.
        def hit(a,b,c,d):
            return x+1<a+c and x+w-1>a and y+1<b+d and y+h-1>b
        for other in parts:
            need(other is p or not hit(*other['box']),f"{key(p)} overlaps {key(other)}")
        for wire in top['wires']:
            a,b,c,d=wire['ends']
            if p['name']=='Tunnel' and p['pos'] in ([a,b],[c,d]):continue
            need(not hit(min(a,c),min(b,d),abs(a-c),abs(b-d)),f"{key(p)} covers {wire}")

def connections(models,folder,place):
    old=models/'pipe.json'; new=folder/'wired.json'
    left,right=map(lambda p:json.loads(p.read_bytes()),(old,new))
    for d,base in ((left,models),(right,folder)):
        need(d['sha256']==digest(base/d['original']),'wrong source digest')
    need(place['base']==digest(old),'wrong reference snapshot')
    need(left['main']==right['main']=='Pipeline','wrong top circuit')
    # Logisim excludes ROM contents from the JSON attributes: check actual files, too.
    def rom(p):
        return [(c.get('name'),p.get('loc'),a.get('val',a.text)) for c in ET.parse(p).findall('circuit')
                for p in c.findall("comp[@name='ROM']") for a in p.findall("a[@name='contents']")]
    need(rom(models/left['original'])==rom(folder/right['original']),'ROM changed')
    a,b=left['modules'][0],right['modules'][0]
    for x,y in zip(left['modules'][1:],right['modules'][1:],strict=True):
        need(dict(x,diagram='')==dict(y,diagram=''),f"changed subcircuit {x['name']}")
    labels_clear(b)
    oldnames=collections.defaultdict(list)
    for k,p in enumerate(a['parts']):
        if p['name']=='Tunnel':oldnames[p['attrs']['label']].append(k)
    refs=describe(spec.components,old)
    need(place['parts'].keys()==refs.keys(),'missing components')
    placed={}
    ports={}
    for tag,r in place['parts'].items():
        id=r['index'];item=refs[tag]
        need(id==item['src'],tag)
        oldpart=a['parts'][id]
        where=(oldpart['name'],*r['pos'])
        need(where not in placed,where)
        placed[where]=id
        for _,__,width,name,direction,out,i in item['ends']:
            bits=oldpart['ports'][i]['bits']
            need(bits==a['parts'][oldnames[name][0]]['ports'][0]['bits'] and width==len(bits),(name,tag,i))
            if out:
                need(name not in ports,'duplicate driver '+name)
                ports[name]=[id,i]
    need(ports.keys()==oldnames.keys(),'unbound net')
    original=[];p2q={};q2p={};pathmap={}
    compared=bits=0
    for q in b['parts']:
        if q['name']=='Text':
            original.append(-1)
            continue
        if q['name']=='Tunnel':
            n=q['attrs']['label'];j=oldnames[n].pop()
        else:
            j=placed.pop((q['name'],*q['pos']))
        p=a['parts'][j]
        original.append(j)
        pathmap[key(q)]=key(p)
        need((p['name'],p['sub'])==(q['name'],q['sub']),key(p))
        if q['name']=='Tunnel':continue
        need(p['attrs']==q['attrs'],key(q)+' changed attributes')
        for k,(u,v) in enumerate(zip(p['ports'],q['ports'],strict=True)):
            need(all(u[t]==v[t] for t in ('dir','pin','inside')),f"terminal {key(q)}:{k}")
            compared+=1
            for m,n in zip(u['bits'],v['bits'],strict=True):
                need(p2q.setdefault(m,n)==n and q2p.setdefault(n,m)==m,('short or open',key(q),k,m,n))
                bits+=1
    need(not placed and len(p2q)==a['count']==b['count']==len(q2p),'incomplete bijection')
    # Check retained tunnels against the map derived from logic terminals alone.
    for part,idx in zip(b['parts'],original,strict=True):
        if part['name']=='Tunnel':
            need([q2p[n] for n in part['ports'][0]['bits']]==a['parts'][idx]['ports'][0]['bits'],key(part))
    pts={tuple(p['pos']) for p in b['parts'] if p['name']=='Tunnel'}
    arrows={tuple(p['pos'])for p in b['parts'] if p['name']=='Text'}
    need(not pts.intersection(arrows),'covered tunnel')
    direct=0;span=collections.defaultdict(lambda:collections.defaultdict(set))
    for w in b['wires']:
        s=tuple(w['ends'][:2]);t=tuple(w['ends'][2:])
        need(bool(w['bits']) and (s[0]==t[0])!=(s[1]==t[1]),('wire',w))
        if s not in pts and t not in pts:direct+=1
        group=span[tuple(q2p[n] for n in w['bits'])]
        group[s].add(t);group[t].add(s)
    # Prove continuous paths using actual wire endpoints; do not cross through
    # a tunnel, through another device, or across a bare geometric crossing.
    at={idx:q for idx,q in zip(original,b['parts'])if idx>=0}
    def loc(tag,port):
        return tuple(at[refs[tag]['src']]['ports'][port]['at'])
    source={k:tuple(at[idx]['ports'][i]['at']) for k,(idx,i) in ports.items()}
    tested={}
    for signal,loads in {
        'PC':['Instr','D_PC','F_PC4'],'Instr':['D_IR'],'D_IR':['D_Op','D_I16','D_I26','E_IR'],
        'D_RS':['R1','E_RS'],'D_RT':['R1','E_RT'],'D_Fn':['D_NPC'],'D_Op':['D_NPC'],
        'D_A':['E_A'],'D_B':['E_B'],'D_Imm':['E_Imm'],'E_A':['E_WA'],'E_B':['E_WB'],
        'E_WA':['E_FA'],'E_WB':['E_FB'],'E_FA':['E_ALU'],'E_FB':['E_OpB','M_FB'],
        'E_OpB':['E_ALU'],'E_ALU':['M_ALU','E_Result'],'E_Result':['M_Result'],
        'M_ALU':['M_RD'],'M_FB':['M_WD'],'M_WD':['M_RD'],'M_RD':['M_Value'],
        'M_Result':['M_Value','E_FA','E_FB','D_CA','D_CB'],'M_Value':['RegData'],
        'RegData':['R1','E_WA','E_WB','M_WD','D_A','D_B'],'W_Dest':['R1'],'RegWrite':['R1'],
        'Stall':['F_STEP','F_ADV','DK_OK'],'F_EN':['D_V','D_IR','D_PC'],'D_Advance':['E_V','Flush'],
        'Flush':['F_NPC','F_EN','F_NotFlush'],'F_Valid':['D_V'],'D_Target':['F_NPC']
    }.items():
        idx,i=ports[signal]
        group=span[tuple(a['parts'][idx]['ports'][i]['bits'])]
        seen={source[signal]};work=list(seen)
        while work:
            for r in group[work.pop()]:
                if r not in seen:seen.add(r);work.append(r)
        for tag in loads:
            pin=next(lead[-1]for lead in refs[tag]['ends'] if lead[3]==signal and not lead[5])
            need(loc(tag,pin) in seen,('requires direct wires',signal,tag))
        tested[signal]=loads
    mapping=dict(reference=digest(old),drawing=digest(new),source=left['sha256'],wired=right['sha256'],
                 anchors=original,bits=[q2p[n]for n in range(len(q2p))],signals=ports)
    save(folder/'wired.binding.json',mapping)
    stats=dict(source=left['sha256'],wired=right['sha256'],topology=digest(new),binding=digest(folder/'wired.binding.json'),
               vectors=digest(folder/'wired.vectors.gz'),parts=len(refs),pins=compared,terminalBits=bits,threads=len(q2p),
               unalteredSubcircuits=len(left['modules'])-1,tunnels=len(pts),segments=len(b['wires']),ordinarySegments=direct,
               crossings=place['crossings'],junctions=place['junctions'],signals=len(ports),verifiedRoutes=tested,
               continuous=sum(len(ll)for ll in tested.values()))
    return stats,pathmap

class Trace:
    def __init__(self,p,digest):
        self.stream=gzip.open(p,'rb')
        need(self.text()=='ChipLab/Logisim/2' and self.text()==digest and self.text()=='Pipeline','wrong trace source')
        self.cases=self.word();self.count=self.word()
        self.ports=[(self.text(),self.word())for _ in range(self.count)]
    def word(self):return int.from_bytes(self.stream.read(4),'little')
    def text(self):return self.stream.read(self.word()).decode('utf8')
    def header(self):return self.text(),self.word(),self.stream.read(self.word()*4)
    def read(self):
        return list(struct.iter_unpack('<III',self.stream.read(self.count*12)))

def compare(before,after,stats,keys):
    old,new=Trace(before,stats['source']),Trace(after,stats['wired'])
    need(old.cases==new.cases==13,'wrong vector count')
    lookup={p:i for i,p in enumerate(old.ports)}
    def remap(name):
        part,port=name.rsplit(':',1)
        root,first,*rest=part.split('/')
        return '/'.join([root,keys[first],*rest])+':'+port
    refs=[lookup[remap(name),width] for name,width in new.ports]
    omitted=set(range(old.count))-set(refs)
    need(len(set(refs))==new.count and all(old.ports[i][0].startswith('CPU/Tunnel@')for i in omitted),'omitted real pins')
    clocks=known=unknown=errors=mismatch=0
    detail=[]
    width=sum(w for p,w in new.ports)
    for i in range(new.cases):
        title,n,data=new.header()
        need((title,n,data)==old.header(),title+' stimulus')
        changes=valid=err=0
        for c in range(n):
            a=old.read();b=new.read()
            need(len(a)==old.count and len(b)==new.count,'short frame')
            for r,value in zip(refs,b):
                if a[r]!=value:changes+=1
                valid+=value[1].bit_count();err+=value[2].bit_count()
        clocks+=n;known+=valid;unknown+=n*width-valid-err;errors+=err;mismatch+=changes
        detail.append(dict(program=title,clocks=n,known=valid,unknown=n*width-valid-err,errors=err,disagreements=changes))
    need(not old.stream.read(1) and not new.stream.read(1),'extra data')
    row=dict(oldTrace=digest(before),newTrace=digest(after),programs=len(detail),clocks=clocks,
             terminalBuses=new.count,oldBuses=old.count,removedTunnelCopies=len(omitted),
             known=known,unknown=unknown,errors=errors,mismatches=mismatch,runs=detail)
    print({k:v for k,v in row.items()if k not in ('runs','oldTrace','newTrace')})
    need(not errors and not mismatch and clocks==336,'terminal mismatch')
    return row

def main():
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('folder',type=Path)
    cli.add_argument('--placement',type=Path)
    cli.add_argument('--before',type=Path,default=spec.BASE.parent/'Checks/pipe.trace.gz')
    args=cli.parse_args()
    place=json.loads((args.placement or args.folder/'placement.json').read_bytes())
    result,keys=connections(spec.MODELS,args.folder,place)
    result['reference']=compare(args.before,args.folder/'wired.trace.gz',result,keys)
    save(args.folder/'electrical.json',result)
    print('PASS',result['threads'],'threads,',result['continuous'],'continuous connections,',result['ordinarySegments'],'non-tunnel segments')

if __name__=='__main__':main()
