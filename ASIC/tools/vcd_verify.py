"""Re-read the native scope's VCD independently with PyVCD, including equal-time events."""
from foundation import *
from vcd.reader import tokenize
from importlib.metadata import version
import re,csv,struct,sys

def need(value,text):
    if not value:raise ValueError('VCD: '+text)

def read(root,allnets):
    meta=load(root/'addu-wave.json')
    name='addu-all.vcd' if allnets else 'addu-scope.vcd'
    count=meta['networks'] if allnets else 0
    spec={};local={};sinks=[];scope=[];observed={}
    with (root/'addu-scope.csv').open() as src:
        rows=list(csv.reader(src));cols=rows[0][2:]
        reference=[(int(r[0]),int(r[1]),r[2:]) for r in rows[1:]]
    need(reference[0][0:2]==(-1,0) and len(set(cols))==len(cols),'CSV header')
    original=bytearray([255])*count
    first=None;epoch=-1;received=set();clock=-1;changes=0;logic=0
    h=hashlib.sha256()
    samples=[];touched=False;seenStamp=False;scale=False
    def flush():
        if touched:samples.append((epoch,stamp,[local[c] for c in cols]))
    stamp=0
    with (root/name).open('rb') as f:
        for token in tokenize(f):
            k=token.kind.name;v=token.data
            if k=='TIMESCALE':scale=str(v)=='1 ps'
            elif k=='SCOPE':scope.append(v.ident)
            elif k=='UPSCOPE':scope.pop()
            elif k=='VAR':
                need(v.id_code not in spec and v.size==1 and len(scope)==2 and scope[0]=='chiplab_cpu','wire scope or id')
                if scope[1]=='routed':
                    n=int(re.fullmatch(r'n([0-9]+)_.+',v.reference)[1])
                    need(n==len(sinks) and n<count,'net numbering')
                    sinks.append(v.reference);spec[v.id_code]=n
                else:
                    need(scope[1].startswith(meta['receiving']+'_') and v.reference in cols,'cell selection')
                    spec[v.id_code]=v.reference
            elif k=='COMMENT':
                if v.startswith('GDS '):
                    fields=v.split()
                    need(fields[1]==meta['gds'] and fields[3]==meta['corner'],'provenance')
                    need(digest(ASIC/'runs/cpu/timing'/(fields[3]+'.sdf.gz'))==fields[4] or
                        any(q.get('sdf')==fields[4] or q.get('sha256')==fields[4] for q in load(ASIC/'runs/cpu/delays.json')['corners']),'SDF')
                    seenStamp=True
                if v.startswith('event_group '):
                    flush();touched=False
                    ne=int(v.split()[1]);need(ne>epoch,'event order');epoch=ne
            elif k=='CHANGE_TIME':
                need(v>=clock,'time rewind');clock=v
            elif k=='END':
                first=hashlib.sha256(original).hexdigest()
            elif k=='CHANGE_SCALAR':
                ref=spec[v.id_code];value=v.value.lower()
                if epoch<0:
                    need(v.id_code not in received,'duplicate initial value')
                    received.add(v.id_code)
                if isinstance(ref,str):
                    need(value in '01z' and local.get(ref)!=value,'invalid local update')
                    if not touched:stamp=clock
                    need(clock==stamp,'event group time')
                    local[ref]=value;touched=True
                    if epoch>=0:logic+=1
                else:
                    need(value in '01' and original[ref]!=int(value),'invalid network transition')
                    if epoch>=0:
                        h.update(struct.pack('<iiiB',epoch,clock,ref,int(value)));changes+=1
                    original[ref]=int(value)
            else:need(k in ('ENDDEFINITIONS','VERSION','DUMPVARS'),'unknown record '+k)
    flush()
    need(len(spec)==len(received)==len(cols)+count and not scope and scale and seenStamp,'VCD structure')
    need(samples==reference,'CSV/VCD disagreement')
    if allnets:
        need(first==meta['initial'] and hashlib.sha256(original).hexdigest()==meta['final'],'stable endpoint')
        need(changes==meta['changes'] and h.hexdigest()==meta['events'],'drive event stream')
    idx=next(i for i,s in enumerate(samples) if s[0]==meta['group'])
    gate=cols.index(f"T{meta['device']}_G");source=cols.index(f"N{meta['net']}_drive")
    a=samples[idx];b=next(x for x in samples[idx+1:] if x[2][gate]!=a[2][gate])
    need(a[2][gate]!=a[2][source] and b[2][gate]==a[2][source] and b[1]-a[1]==meta['delay']>0,'skew')
    return dict(nets=count,driverFlips=changes,channels=len(cols),localFlips=logic,ps=clock,
        driver=a[1],gate=b[1],gap=meta['delay'],gds=meta['gds'],device=meta['device'])

if __name__=='__main__':
    base=ASIC.parent
    folder=base/'verification'/(sys.argv[1] if len(sys.argv)>1 else 'native-wave')
    a=read(folder,False);b=read(folder,True)
    need(all(a[k]==b[k] for k in a.keys()-{'nets','driverFlips'}),'local/full mismatch')
    inputs=[folder/f for f in ('addu-all.vcd','addu-scope.vcd','addu-scope.csv','addu-wave.json')]+[Path(__file__),
        base/'Native/Layout/EdgeScope.cs',base/'Native/Desktop/EdgeView.cs']
    data=dict(result='PASS',pyvcd=version('pyvcd'),**b,files={str(f.relative_to(base)):digest(f) for f in inputs})
    save(base/'Native/Evidence/scope-roundtrip.json',data)
    print('PASS',b)
