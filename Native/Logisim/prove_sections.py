"""Local two-valued checks on the *saved* pipeline extension operators.

Canonical ordered binary decision diagrams are local to one replacement.
No clock/analog claims follow from this comparison. Register groups are
checked structurally (D, enable, reset and clock) instead. Ports, labels and
native component attributes are checked on the Logisim re-import.
"""
from functools import lru_cache,reduce
from itertools import chain
from xml.etree import ElementTree as ET
from system_circuits import ARG

def check(ok,where):
    if not ok:raise ValueError('extension equivalence: '+str(where))

class Decisions:
    """ROBDD for AND, OR, XOR. Node IDs 0/1 are the constant functions."""
    def __init__(self,inputs):
        self.rank={n:i for i,n in enumerate(dict.fromkeys(k for k in inputs if k>=2))}
        self.nodes=[(len(self.rank),0,0),(len(self.rank),1,1)]
        self.ids={}
        self.memo={}
    def node(self,i,lo,hi):
        if lo==hi:return lo
        key=i,lo,hi
        if key not in self.ids:
            self.ids[key]=len(self.nodes);self.nodes.append(key)
        return self.ids[key]
    def signal(self,n):
        return n if n<2 else self.node(self.rank[n],0,1)
    def apply(self,k,a,b):
        if b<a:a,b=b,a
        key=(k,a,b)
        if key in self.memo:return self.memo[key]
        if b<2:return (a&b,a|b,a^b)[k-2]
        i,l,h=self.nodes[a];j,s,t=self.nodes[b]
        if i<j:s=t=b
        if j<i:l=h=a
        out=self.node(min(i,j),self.apply(k,l,s),self.apply(k,h,t))
        self.memo[key]=out
        return out
    def inv(self,x):return self.apply(4,x,1)
    def choose(self,sel,a,b):
        return self.apply(3,self.apply(2,a,self.inv(sel)),self.apply(2,b,sel))
    def many(self,k,items):return reduce(lambda a,b:self.apply(k,a,b),items)

def saved_rom(text):
    header,*data=text.splitlines()
    shape=header.split()
    check(shape[:1]==['addr/data:'],header)
    a,w=map(int,shape[1:])
    values=[]
    for token in ' '.join(data).split():
        times,_,item=token.rpartition('*')
        values.extend([int(item,16)]*int(times or '1'))
    check(len(values)<=1<<a and all(0<=v<1<<w for v in values),header)
    return a,w,values+[0]*((1<<a)-len(values))

def cell_check(cell,shape,local,images):
    """The two evaluators share variables, never each other's expressions."""
    op=cell['op'];pins=cell['inputs'];out=cell['out'];attr=shape['attrs']
    tag=(op,cell['xy'])
    check(shape['name']==op and len(local)==len(cell['units']) and set(out)<=local.keys(),tag)
    check(len(set(out))==len(out)and all(not x.startswith('negate')or v=='false'for x,v in attr.items()),tag)
    if op!='ROM':
        width=len(pins[0]) if op=='Comparator' else len(out)
        check(int(attr['width'])==width and attr.get('facing','east')=='east',tag)
    if op=='Register':
        check(attr['trigger']=='rising' and len(out)==len(local) and len(pins)==4,tag)
        for i,n in enumerate(out):
            check(local[n][1]==8 and local[n][5:9]==[pins[0][i],pins[1][0],pins[2][0],pins[3][0]],(tag,n))
        return 0
    # Use an interleaved order for equality and a select-first order for MUXes.
    order=chain.from_iterable(pins)
    if op=='Comparator':order=chain.from_iterable(zip(*pins,strict=True))
    if op=='Multiplexer':order=chain(pins[-1],chain.from_iterable(pins[:-1]))
    d=Decisions(order)
    visited=set()
    @lru_cache(None)
    def origin(n):
        if n not in local:
            check(n in (0,1) or n in d.rank,(tag,'hidden input',n))
            return d.signal(n)
        visited.add(n)
        row=local[n];k=row[1]
        args=[origin(x)for x in row[5:5+ARG[k]]]
        if k==0:return args[0]
        if k==1:return d.inv(args[0])
        if k in (2,3,4):return d.apply(k,*args)
        if k==5:return d.choose(args[2],args[0],args[1])
        if k in (6,7):return d.inv(d.apply(k-4,*args))
        raise ValueError((tag,'state hidden by combinational logic',n))
    # Evaluate the saved native operator at its ordered ports. For a ROM
    # re-read the Logisim RLE data. Never evaluate the generated table alone.
    operands=[[d.signal(x) for x in b]for b in pins]
    if op=='ROM':
        a,w,content=images[tuple(cell['xy'])]
        check((len(pins[0]),len(out),cell['values'])==(a,w,content),tag)
        check((int(attr['addrWidth']),int(attr['dataWidth']))==(a,w),tag)
        expected=[]
        for i in range(w):
            values=[(q>>i)&1 for q in content]
            for s in operands[0]:
                values=[d.choose(s,x,y)for x,y in zip(values[::2],values[1::2],strict=True)]
            expected.append(values[0])
    elif op=='Comparator':
        check(attr['mode']=='unsigned',tag)
        if cell.get('relation')=='gt':
            check(not any(operands[1]),tag)
            expected=[d.many(3,operands[0])]
        else:expected=[d.inv(d.many(3,(d.apply(4,a,b)for a,b in zip(*operands,strict=True))))]
    elif op=='Multiplexer':
        sel=operands[-1];leaves=operands[:-1]
        check(int(attr['select'])==len(sel) and len(leaves)==1<<len(sel) and attr['enable']=='false',tag)
        expected=[]
        for choices in zip(*leaves,strict=True):
            for s in sel:
                choices=[d.choose(s,x,y)for x,y in zip(choices[::2],choices[1::2],strict=True)]
            expected.append(choices[0])
    elif op=='Adder':
        x,y,carry=operands
        c=carry[0];expected=[]
        for a,b in zip(x,y,strict=True):
            expected.append(d.many(4,(a,b,c)))
            c=d.many(3,(d.apply(2,a,b),d.apply(2,a,c),d.apply(2,b,c)))
    elif op=='Buffer':expected=operands[0]
    elif op=='NOT Gate':expected=[d.inv(n)for n in operands[0]]
    else:
        k={'AND Gate':2,'OR Gate':3,'XOR Gate':4}[op]
        check(int(attr['inputs'])==len(pins) and attr['out']=='01',tag)
        expected=[d.many(k,lane)for lane in zip(*operands,strict=True)]
    for n,ref in zip(out,expected,strict=True):
        check(origin(n)==ref,(tag,'mismatched bit',n))
    check(visited==local.keys(),(tag,'unused source',local.keys()-visited))
    return len(d.nodes)

def prove(file,table,models,routes,ordinal):
    xml=ET.parse(file)
    inverse={u:n for n,u in ordinal.items()}
    totals=dict(symbols=0,booleanBits=0,registerBits=0,sourceCells=0,
                lutEntries=0,peakBdd=0,enableBanks=[],muxTrees=[])
    for label,(rows,ins,outs) in routes.items():
        info=table['sections'][label]
        native=models[label]
        parts={(p['name'],*p['pos']):p for p in native['parts']}
        section=xml.find("circuit[@name='"+label+"']")
        images={tuple(map(int,p.get('loc')[1:-1].split(','))):
                saved_rom(p.find("a[@name='contents']").text)for p in section.findall("comp[@name='ROM']")}
        owners={n:i for i,c in enumerate(info['cells'])for n in c['out']}
        declared=set(owners)|{n for b in ins.values()for n in b}|{0,1}
        check(all(n in declared for b in outs.values()for n in b),(label,'missing output'))
        kept=set()
        for c in info['cells']:
            p=parts[c['op'],*c['xy']]
            original={inverse[u]:rows[inverse[u]]for u in c['units']}
            check(not kept.intersection(original),label)
            check(all(n in declared for b in c['inputs']for n in b),(label,'missing input',c['xy']))
            kept.update(original)
            size=cell_check(c,p,original,images)
            totals['symbols']+=1
            totals['sourceCells']+=len(original)
            totals['peakBdd']=max(totals['peakBdd'],size)
            totals['registerBits' if c['op']=='Register' else 'booleanBits']+=len(c['out'])
            if c['op']=='ROM':totals['lutEntries']+=len(c['values'])
            if c.get('fold') in ('tree','enable'):
                totals['muxTrees' if c['fold']=='tree' else 'enableBanks'].append(dict(
                    section=label,location=c['xy'],width=len(c['out']),choices=len(c['inputs'])-1,
                    source=len(c['units']),select=c['inputs'][-1]))
        check(kept==rows.keys(),label)
    return totals
