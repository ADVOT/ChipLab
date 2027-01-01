"""Compose a Magic-extracted GDS transistor network with the OpenRCX
distributed SPEF. Only the two teaching macros supported here are accepted.
A pin is identified by the complete netlist connectivity, never by cell order.
"""
from extract_cells import isomorphism
from sky_cells import *
import gzip
import math

def require(ok,label):
    if not ok:raise ValueError(label)

def bijection(netlist_a,netlist_b,ports):
    """Find a total, one-to-one named-pin network match by constraint propagation.
    Reject unresolved automorphisms, even if a simulator might tolerate them.
    """
    def incidence(cells):
        wires=defaultdict(dict)
        for tag,(master,pins) in cells.items():
            for pin,net in pins.items():
                require((tag,pin) not in wires[net],'duplicate endpoint')
                wires[net][(tag,pin)]=(master,pin)
        return wires
    l=incidence(netlist_a);r=incidence(netlist_b)
    require(len(l)==len(r) and len(netlist_a)==len(netlist_b),'size')
    mapping={};nets={};reverse={};driven=set()
    todo=[(p,p) for p in sorted(ports)]
    while todo:
        a,b=todo.pop()
        if a in nets:
            require(nets[a]==b,'wiring conflict '+a);continue
        require(a in l and b in r and b not in reverse,'missing or repeated signal '+b)
        nets[a]=b;reverse[b]=a
        require(Counter(l[a].values())==Counter(r[b].values()),'incidence '+a+' / '+b)
        groups=Counter(l[a].values())
        for (tag,pin),entry in l[a].items():
            if groups[entry]!=1:continue
            match=next(u for (u,p),key in r[b].items() if key==entry)
            if tag in mapping:
                require(mapping[tag]==match,'inconsistent '+tag);continue
            require(match not in driven,'second driver')
            mapping[tag]=match;driven.add(match)
            p=netlist_a[tag][1];q=netlist_b[match][1]
            require(p.keys()==q.keys(),'pin names')
            todo.extend((net,q[t]) for t,net in p.items())
    require(set(netlist_a)==set(mapping) and set(l)==set(nets),'not a unique assignment of all cells and all wires')
    for tag,u in mapping.items():
        a,pins=netlist_a[tag]
        require((a,{p:nets[v] for p,v in pins.items()})==netlist_b[u],'round trip '+u)
    return mapping,nets

class RC:
    def __init__(self,d,corner,logic):
        self.file=d.out/'timing'/(corner+'.spef.gz')
        s=gzip.open(self.file,'rt').read()
        for literal in ('*DESIGN "'+d.name+'"','*C_UNIT 1 PF','*R_UNIT 1 OHM','*DELIMITER :','"PIN_CAP NONE"'):
            require(literal in s,literal)
        lookup=dict(re.findall(r'^(\*\d+)\s+(\S+)\s*$',s,flags=re.M))
        def label(token):
            if not token.startswith('*'):return token
            key,sep,pin=token.partition(':')
            return lookup[key]+sep+pin
        self.owner={};self.ports={};self.pins={};self.ground={};self.res=[]
        self.raw={};self.nodes={};coupled=defaultdict(list);self.nets=set()
        for token,value,body in re.findall(r'^\*D_NET (\S+) (\S+)\s+(.+?)^\*END',s,re.M|re.S):
            name=label(token)
            require(name not in self.nets,'duplicate '+name);self.nets.add(name)
            def attach(p):
                require(self.owner.setdefault(p,name)==name,'cross net resistor or endpoint '+p)
                if p not in self.nodes:self.nodes[p]='r'+str(len(self.nodes))
            conn,rest=body.strip().split('*CAP\n');caps,rs=rest.split('*RES\n')
            ends=set()
            for row in conn.splitlines():
                if row=='*CONN':continue
                k,w,direction,*kind=row.split()
                n=label(w);attach(n);ends.add(n)
                if k=='*P':
                    require(n==name and not kind and direction in ('I','O'),'wrong primary terminal '+n)
                    self.ports[n]=direction
                else:
                    inst,port=n.split(':')
                    master,pins=logic[inst]
                    require(k=='*I' and kind==['*D',CELL+master] and pins[port]==name,n)
                    require((inst,port) not in self.pins and direction==('O' if port in OUTPUTS else 'I'),'endpoint role '+n)
                    self.pins[inst,port]=self.nodes[n]
            adj=defaultdict(set)
            for l in rs.splitlines():
                i,a,b,x=l.split();a=label(a);b=label(b)
                attach(a);attach(b);adj[a].add(b);adj[b].add(a)
                require(float(x)>0 and a!=b,'invalid R')
                self.res.append((a,b,x))
            reached=set();pending=[next(iter(ends))]
            while pending:
                u=pending.pop()
                if u in reached:continue
                reached.add(u);pending.extend(adj[u]-reached)
            require(ends<=reached and set(adj)==reached,'R graph disconnected '+name)
            total=0
            for l in caps.splitlines():
                i,*w,x=l.split();parts=tuple(sorted(map(label,w)))
                require(float(x)>=0,'negative capacitor')
                if len(parts)==1:
                    a=parts[0];require(a in reached and a not in self.ground,'bad ground cap')
                    self.ground[a]=x
                else:
                    require(len(parts)==2 and len(set(parts)&reached)==1,'bad cross cap')
                    coupled[parts].append((name,x))
                total+=float(x)
            require(math.isclose(float(value),total,abs_tol=1e-11,rel_tol=1e-5),'cap totals '+name)
            self.raw[name]=value
        require(self.pins.keys()=={(u,p) for u,(m,b) in logic.items() for p in b},'incomplete SPEF endpoint set')
        self.coupling={}
        for pair,rows in coupled.items():
            require(len(rows)==2 and {self.owner[n] for n in pair}=={s for s,v in rows} and rows[0][1]==rows[1][1],
                 'nonreciprocal coupling '+str(pair))
            self.coupling[pair]=rows[0][1] # per physical pair, not per D_NET
    def elements(self):
        for i,(a,b,x) in enumerate(self.res):yield f'R{i} {self.nodes[a]} {self.nodes[b]} {x}'
        for i,(a,x) in enumerate(self.ground.items()):yield f'Cg{i} {self.nodes[a]} 0 {x}p'
        for i,((a,b),x) in enumerate(self.coupling.items()):yield f'Cc{i} {self.nodes[a]} {self.nodes[b]} {x}p'

class Pex:
    def __init__(self,key,rc):
        require(key in ('basics','adder'),'only named teaching macros')
        self.d=d=Design(key)
        self.g=load(d.out/'geometry.json')
        self.db=library()
        self.layout=load(d.out/'physical.json')
        self.magic=file=d.out/(d.name+'.spice')
        self.logic=logic={u:(master,pins) for master,u,pins in netlist(d.out/'routed.v')}
        coeff=self.rc=RC(d,rc,logic)
        text=re.sub(r'\n\+\s*',' ',file.read_text())
        masters={}
        for block in re.findall(r'^\.subckt .*?^\.ends\b[^\n]*',text,re.S|re.M):
            name=block.split()[1]
            if name==d.name:top=block;continue
            m=Master(block)
            require(m.name not in masters and m.mos and not m.other,'non-MOS master '+m.name)
            require(all(l.startswith('X') for l in block.splitlines()[1:-1]),'unsupported extracted device '+m.name)
            masters[m.name]=m
        ports=set(top.splitlines()[0].split()[2:])-{'VGND','VPWR'}
        require(ports==set(coeff.ports),'GDS vs SPEF terminals')
        bycell={};project={};meta={};count=0
        for line in top.splitlines()[1:-1]:
            tag,*pins,full=line.split();name=full.removeprefix(CELL)
            require(tag.startswith('X') and tag not in bycell,'non-instance or duplicate')
            m=masters[name]
            require(len(m.pins)==len(pins),'subckt arity')
            local=dict(zip(m.pins,pins))
            for pin,power in POWER.items():
                require(local[pin]==['VGND','VPWR'][power],name+' body tie '+pin)
            bycell[tag]=(name,local);count+=len(m.mos)
            if not name.startswith('decap_'):
                project[tag]=(name,{k:w for k,w in local.items() if k not in POWER})
        require(count==self.g['transistors'],'lost physical device')
        self.mapping,self.nets=bijection(project,logic,ports)
        require(set(self.nets.values())==coeff.nets,'net binding incomplete')
        for name,m in masters.items():
            ref=self.db[name]
            require(set(m.pins)==set(ref.pins),'master pin names')
            links,pairs=isomorphism([(t.signature,t.g,t.s,t.d) for t in m.mos],ref,{p:p for p in m.pins})
            meta[name]=dict(nodes=links,devices={a.ident:b.ident for a,b in zip(m.mos,pairs)})
        self.chips={};self.devs=[]
        for j,(tag,(name,local)) in enumerate(bycell.items()):
            m=masters[name];wires={};u=self.mapping.get(tag)
            for pos,a in enumerate(m.nodes):
                if a in POWER:wires[a]=['0','vdd'][POWER[a]]
                elif a in local:wires[a]=coeff.pins[u,a]
                else:wires[a]=f'u{j}z{pos}'
            if u:
                mapped={meta[name]['nodes'].get(a,a):v for a,v in wires.items()}
                require(set(mapped)==set(self.db[name].nodes),'internal endpoint '+u)
                self.chips[u]=dict(magic=tag,master=name,signals=mapped)
            for raw,t in zip(m.source.splitlines()[1:-1],m.mos,strict=True):
                idx,*nodes=raw.split()
                require(idx==t.ident,'MOS name')
                # Preserve instance geometry, device model, source/drain choice,
                # area and perimeter exactly as emitted by the GDS extractor.
                self.devs.append(' '.join([f'X{j}_{idx}',*[wires[w] for w in nodes[:4]],*nodes[4:]]))
        require(len(self.devs)==count,'flat device inequality')
        self.meta=meta
        self.corner=rc
        self.inputs={}
        for p in (file,d.out/(d.name+'.gds'),d.out/'routed.v',coeff.file):
            val=digest(p)
            require(self.layout['hashes'].get(str(p.relative_to(d.out)))==val,'artifact '+p.name)
            self.inputs[str(p.relative_to(ASIC))]=val
        require(self.g['gds']==self.layout['gds']==digest(d.out/(d.name+'.gds')),'gds')
    def summary(self):
        c=self.rc
        return dict(key=self.d.key,gds=self.g['gds'],inputs=self.inputs,devices=len(self.devs),signals=len(c.nets),
            endpoints=len(c.pins),ports=len(c.ports),logic=len(self.chips),R=len(c.res),Cg=len(c.ground),Cc=len(c.coupling))
    def bindings(self):
        return dict(summary=self.summary(),masters=self.meta,signals=self.nets,instances=self.chips,
                    spefNodes=self.rc.nodes,spefOwner=self.rc.owner)
if __name__=='__main__':
    for k in ('basics','adder'):
        for rc in ('nom','min','max'):
            p=Pex(k,rc)
            print('PASS',k,rc,{n:v for n,v in p.summary().items() if type(v)==int})
