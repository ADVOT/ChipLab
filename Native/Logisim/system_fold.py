"""Bit-preserving cuts for the pipex classroom drawing.

Only consume a node if all suppressed fanout stays in its replacement.
A group can expose more than one existing output (e.g. instruction decode).
NO temporary, invented N or U numbers are used. See prove_sections.py for
the independent local Boolean comparison against the exported gate graph.
"""
from collections import defaultdict,Counter
from functools import lru_cache

def decode(groups,rows,taken,users,ids):
    """Small fields -> ROM. Pack all retained results of one address together.

    Folding e.g. six private funct comparisons + OR into a single ROM bit
    avoids a second layer of ORs. Shared predicates remain separate ROM bits.
    """
    columns=defaultdict(list)
    for cell in groups:
        if cell["op"]!="Comparator" or cell.get("relation","eq")!="eq":continue
        addr,pattern=cell["inputs"]
        if 2<=len(addr)<=6 and all(n<2 for n in pattern):
            columns[tuple(addr)].append(cell)
    for addr,cols in columns.items():
        if len(cols)<3:continue
        columns_out={}
        for c in cols:
            columns_out[c["out"][0]]=({sum(n<<i for i,n in enumerate(c["inputs"][1]))},c["units"])
            groups.remove(c)
        # Merge private unions of very same field. An intermediate result with
        # another consumer must be kept, even if the second user is a probe.
        while True:
            before=len(columns_out)
            for n,r in rows.items():
                if n in taken or r[1]!=3:continue
                a,b=r[5:7]
                if a==b or a not in columns_out or b not in columns_out or users[a]!=1 or users[b]!=1:continue
                ca,ua=columns_out.pop(a);cb,ub=columns_out.pop(b)
                columns_out[n]=(ca|cb,ua+ub+[ids[n]])
                taken.add(n)
            if before==len(columns_out):break
        order=sorted(columns_out)
        assert 1<=len(order)<=32
        values=[sum((a in columns_out[n][0])<<i for i,n in enumerate(order))for a in range(1<<len(addr))]
        groups.append(dict(op='ROM',out=order,inputs=[list(addr)],values=values,
                    units=sorted(u for n in order for u in columns_out[n][1]),
                    title=cols[0]['title'].split(' =')[0]+'   ·   '+str(len(values))+' × '+str(len(order))))

def selectors(rows,taken,users,inputs,level,emit):
    """Fold uniform AND enables and binary MUX trees, lowest select first."""
    vectors={tuple(bus):key for key,bus in inputs.items()if len(bus)>1}
    # A bank with a common enable is exactly mux(enable,0,data) at
    # digital 0/1. Never reinterpret unrelated ANDs as a data selector.
    fan=defaultdict(list)
    for n,r in rows.items():
        if n not in taken and r[1]==2:
            a,b=r[5:7]
            fan[a].append((b,n));fan[b].append((a,n))
    for sel,terms in sorted(fan.items(),key=lambda pair:-len(pair[1])):
        if not 4<=len(terms)<=32 or sel<2:continue
        data,out=zip(*sorted(terms))
        if taken.intersection(out):continue
        # Accept only complete input buses or adjacent Qs of one FF bank.
        if data in vectors:source=vectors[data]
        elif (data==tuple(range(data[0],data[0]+len(data))) and
              all(n in rows and rows[n][1]==8 for n in data) and
              len({tuple(rows[n][6:9]) for n in data})==1):source='Q'
        else:continue
        emit('Multiplexer',out,[[0]*len(data),data,[sel]],list(out),
             title='EN → '+source+'   ·   '+str(len(data))+' bit',fold='enable')

    # A tree may lose a level only if both arms are private and have
    # the same number and order of inner selects. Preserve tapped branches.
    @lru_cache(None)
    def tree(n):
        if n not in rows or rows[n][1]!=5:return (),(),()
        a,b,sel=rows[n][5:8]
        if users[a]==users[b]==1 and a!=b:
            left,la,lu=tree(a);right,ra,ru=tree(b)
            if left and right==left and len(left)<3 and sel not in left:
                return left+(sel,),la+ra,lu+ru+(n,)
        return (sel,),(a,b),(n,)
    tasks=defaultdict(list)
    for n in sorted((n for n in rows if rows[n][1]==5),key=lambda n:-level(n)):
        if n in taken:continue
        controls,leaves,cone=tree(n)
        assert len(leaves)==1<<len(controls) and not taken.intersection(cone)
        # Reserve the private arms before processing lower levels.
        taken.update(cone)
        tasks[level(n),controls].append((n,leaves,cone))
    for (_,controls),tasks_for_level in tasks.items():
        tasks_for_level.sort()
        for j in range(0,len(tasks_for_level),32):
            outputs,values,cones=zip(*tasks_for_level[j:j+32])
            original=[v for row in cones for v in row]
            taken.difference_update(original)
            emit('Multiplexer',outputs,[*zip(*values),controls],original,fold='tree' if len(controls)>1 else 'lanes')

def associative(rows,taken,users,inputs,depth,emit):
    """Flatten private AND / OR chains. Keep genuine conditions as conditions."""
    for n in sorted(rows,key=depth,reverse=True):
        k=rows[n][1]
        if n in taken or k not in (2,3):continue
        def grow(limit):
            used=[n];args=list(rows[n][5:7])
            while len(args)<limit:
                for i,v in enumerate(args):
                    if v in taken or v not in rows or rows[v][1]!=k or users[v]!=1:continue
                    args[i:i+1]=rows[v][5:7];used.append(v);break
                else:break
            return args,used
        full,full_used=grow(32)
        if k==3 and len(full)>=4 and len(set(full))==len(full):
            label=next((key for key,b in inputs.items() if Counter(b)==Counter(full)),None)
            if label:
                emit('Comparator',[n],[inputs[label],[0]*len(full)],full_used,
                     title=label+' > 0',relation='gt')
                continue
        args,used=grow(8)
        if len(args)>2:
            emit('AND Gate' if k==2 else 'OR Gate',[n],[[m]for m in args],used,fold='reduce')

class Ports:
    """Share bus slices instead of splitting everything into individual bits.

    Accumulate cut points from all consumers, split each driver exactly once
    into its coarsest contiguous lanes, and join only the required slices.
    """
    def __init__(self,inputs,outputs,cells):
        from logisim_blocks import bundle,source
        self.keys={}
        self.names={tuple(b):k for k,b in {**inputs,**outputs}.items()}
        self.packers=[]
        producers={}
        for bus in list(inputs.values())+[g['out']for g in cells]:
            for i,n in enumerate(bus):
                assert n not in producers and n>1,n
                producers[n]=(tuple(bus),i)
        needs=dict.fromkeys(tuple(v)for v in [*outputs.values(),*(v for c in cells for v in c['inputs'])])
        spans=defaultdict(list);cuts=defaultdict(set)
        for b in needs:
            i=0
            while i<len(b):
                n=b[i];j=i+1
                if n<2:
                    while j<len(b)and b[j]<2:j+=1
                    spans[b].append((None,b[i:j],None))
                else:
                    parent,start=producers[n]
                    while j<len(b)and start+j-i<len(parent)and parent[start+j-i]==b[j]:j+=1
                    stop=start+j-i
                    if b!=parent:cuts[parent].update((0,len(parent),start,stop))
                    spans[b].append((parent,start,stop))
                i=j
        required=set();constants={}
        for b in needs:
            if b[0]>1 and b==producers[b[0]][0]:continue
            pieces=[]
            for parent,start,stop in spans[b]:
                if parent is None:
                    pieces.append(start);constants[start]=True;continue
                if start==0 and stop==len(parent):
                    pieces.append(parent);continue
                pts=sorted(k for k in cuts[parent]if start<=k<=stop)
                for i,j in zip(pts,pts[1:]):
                    required.add(parent[i:j]);pieces.append(parent[i:j])
            assert tuple(n for seg in pieces for n in seg)==b
            if len(pieces)>1:
                label=self.name(b)
                self.packers.append((label,bundle(label,[(self.name(p),len(p))for p in pieces],True)))
        for b,pts in cuts.items():
            ticks=sorted(pts)
            if len(ticks)<3:continue
            segments=[b[a:d] for a,d in zip(ticks,ticks[1:])]
            fields=[(self.name(p)if p in required else None,len(p))for p in segments]
            label=self.name(b)
            self.packers.append((label,bundle(label,fields)))
        for b in constants:
            key=self.name(b)
            self.packers.append((key,source(key,len(b),sum(n<<i for i,n in enumerate(b)))))

    def name(self,b):
        t=tuple(b)
        if t not in self.keys:
            label=self.names.get(t)
            if not label:
                if len(t)==1:label='N'+str(t[0])
                elif all(n<2 for n in t):label='K'+str(len(t))+'_'+format(sum(q<<i for i,q in enumerate(t)),'X')
                else:label='B'+str(len(self.keys))
            assert label not in self.keys.values(),label
            self.keys[t]=label
        return self.keys[t]
