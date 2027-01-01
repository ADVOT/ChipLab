"""Orthogonal Logisim router. A cross is always two uninterrupted wires.
Bends, terminals and real junctions are never shared by different nets.
"""
from collections import defaultdict
from dataclasses import dataclass
from heapq import heappush,heappop
from math import ceil,floor
import unicodedata
from xml.etree import ElementTree as ET

@dataclass(frozen=True)
class Port:
    owner:str
    at:tuple
    side:str
    net:str
    output:bool
    index:int

DELTAS=((1,0),(0,1),(-1,0),(0,-1))
SIDES=dict(zip('RDLU',DELTAS))
def shift(p,d,k=1):
    return (p[0]+d[0]*k,p[1]+d[1]*k)
def axis(d):
    return 1 if d[0] else 2
def loc(p):
    return f'({10*p[0]},{10*p[1]})'
def label_width(title,size):
    return ceil(sum((1.04 if unicodedata.east_asian_width(c) in 'WFA' else
        .33 if c in "il1 /·." else .77 if c.isupper() else .63) for c in title)*size)

class Board:
    def __init__(self,w,h,top,widths):
        self.w,self.h,self.top,self.widths=w,h,top,widths
        self.ports=[]
        self.solid={}
        self.vertices=defaultdict(dict)
        self.edges=defaultdict(lambda:defaultdict(set))
        self.port_points=set()
        self.connections=defaultdict(list)
        self.texts=[]
        self.tunnels=self.junctions=self.crossings=self.bends=0
    def protect(self,p,who):
        prior=self.solid.setdefault(p,who)
        if who!=prior:raise ValueError(('overlap',who,p,prior))
    def reserve(self,key,x,y,w,h):
        for i in range(ceil((x-2)/10),floor((x+w+1)/10)+1):
            for j in range(ceil((y-2)/10),floor((y+h+1)/10)+1):
                self.protect((i,j),key)
    def comp(self,name,at,lib,**attrs):
        s=ET.SubElement(self.top,'comp',name=name,loc=loc(at),lib=str(lib))
        for k,v in attrs.items():
            ET.SubElement(s,'a',name=k,val=str(v))
    def text(self,x,y,title,size=15):
        w=label_width(title,size)
        self.reserve(title,10*x-w//2,10*y-size,w,size+3)
        self.comp('Text',(x,y),6,text=title,font='SansSerif bold '+str(size),halign='center',valign='base')
        self.texts.append((x,y,title))
    def add(self,net,p,q):
        assert abs(p[0]-q[0])+abs(p[1]-q[1])==1
        graph=self.edges[net]
        for a,b in ((p,q),(q,p)):
            graph[a].add(b)
            self.vertices[a][net]=1 if a[1]==b[1] else 2
            if len(graph[a])>1:
                if len(graph[a])==2:
                    r,t=graph[a]
                    self.vertices[a][net]=1 if r[1]==t[1] else 2 if r[0]==t[0] else 3
                else:self.vertices[a][net]=3
    def stroke(self,net,*ps,terminal=False):
        for a,b in zip(ps,ps[1:]):
            assert a[0]==b[0] or a[1]==b[1],(net,a,b)
            dx=(b[0]>a[0])-(b[0]<a[0]);dy=(b[1]>a[1])-(b[1]<a[1])
            p=a
            while p!=b:
                q=p[0]+dx,p[1]+dy
                for point in [p,q]:
                    if point in self.solid and not (terminal and point==ps[0]):
                        raise ValueError(('wire blocked',net,point,self.solid[point]))
                self.add(net,p,q)
                p=q
    def pin(self,port,group,dist=2):
        self.port_points.add(port.at)
        p=shift(port.at,SIDES[port.side],dist)
        self.stroke(port.net,port.at,p,terminal=True)
        self.connections[(port.net,group)].append(p)
        return p
    def tunnel(self,net,p,d):
        face={'L':'east','R':'west','U':'south','D':'north'}[d]
        self.comp('Tunnel',p,0,width=self.widths[net],facing=face,label=net)
        self.port_points.add(p)
        self.tunnels+=1
    def marker(self,net,group,hints=None):
        # Attach a real same-net connector, away from devices, paths and captions.
        starts=hints or self.connections[net,group]
        for k in range(0,19):
            for p in starts:
                for side in 'RLDU':
                    dx,dy=SIDES[side];a=shift(p,(dx,dy),k)
                    cells={shift(p,(dx,dy),r) for r in range(1,k+1)}
                    if any(t in self.vertices or t in self.solid for t in cells):continue
                    size=ceil((label_width(net,12)+13)/10)
                    # North/south tunnels still have horizontal text in 2.7.1.
                    if dx:
                        box={(a[0]+r*dx,a[1]+s) for r in range(1,size+1) for s in (-1,0,1)}
                    else:
                        half=ceil(size/2)
                        box={(a[0]+s,a[1]+r*dy) for r in (1,2) for s in range(-half,half+1)}
                        # The flat edge also needs room at the connector row.
                        if any((a[0]+s,a[1]) in self.solid for s in range(1-half,half)):continue
                    if not k and len(self.edges[net][p])!=1:continue
                    if any(t in self.solid or t in self.vertices or not self.inside(t) for t in box):continue
                    if len(self.vertices.get(a,()))>1 or a in self.port_points:continue
                    if k:self.stroke(net,p,a)
                    self.tunnel(net,a,side)
                    for t in box:self.protect(t,'T:'+net)
                    return a
        raise ValueError(('no space for tunnel',net,group,starts))
    def inside(self,p):
        return 2<=p[0]<=self.w-2 and 2<=p[1]<=self.h-2
    def reach(self,n,start):
        # graph connectivity from a seed (before tunnel equivalence)
        graph=self.edges[n];seen={start};work=[start]
        while work:
            v=work.pop()
            for q in graph[v]:
                if q not in seen:seen.add(q);work.append(q)
        return seen
    def straight_at(self,n,p):
        ds=self.edges[n].get(p,())
        if len(ds)!=2:return 0
        a,b=ds
        return 1 if a[1]==b[1] else 2 if a[0]==b[0] else 0
    def connect(self,net,src,targets):
        # A* over (grid point, incoming direction). Do not end a wire at
        # a crossing: Logisim treats any wire end as a branch.
        solid=self.solid;occ=self.vertices;edges=self.edges
        if src in targets:return
        goals=set(t for t in targets if t not in solid and len(occ[t])==1 and t not in self.port_points)
        # Extend a raw lead through its tip. Once two pins meet, any
        # interior point on a straight section may become a true tee.
        free={q for q in goals if len(edges[net][q])==1}
        if free:goals=free
        if not goals:raise ValueError(('no route target',net,src))
        xmin=min(q[0] for q in goals);xmax=max(q[0] for q in goals)
        ymin=min(q[1] for q in goals);ymax=max(q[1] for q in goals)
        def h(x,y):return 10*(max(0,xmin-x,x-xmax)+max(0,ymin-y,y-ymax))
        cell=next(iter(edges[net][src]),None)
        seed=0 if cell is None or len(edges[net][src])!=1 else 1 if cell[1]==src[1] else 2
        queue=[(h(*src),0,src,seed)]
        cost={(src,seed):0};prev={};endpoint=None
        while queue:
            _,g,p,orient=heappop(queue)
            if cost[p,orient]!=g:continue
            if p in goals:
                endpoint=p,orient;break
            cross=any(n!=net for n in occ.get(p,()))
            for dx,dy in DELTAS:
                ax=1 if dx else 2
                if cross and ax!=orient:continue
                x=p[0]+dx;y=p[1]+dy;q=x,y
                if q in solid or not self.inside(q) or q in self.port_points:continue
                if q in occ:
                    at=occ[q]
                    if net in at:
                        if q not in goals:continue
                    elif len(at)!=1 or self.straight_at(next(iter(at)),q)!=3-ax:continue
                extra=0
                if q in occ and net not in occ[q]:
                    # A crossover costs more than a small jog around a terminal.
                    extra+=48
                if orient and ax!=orient:extra+=54
                for s in ((x+dy,y+dx),(x-dy,y-dx)):
                    if s in solid:extra+=2
                    near=occ.get(s)
                    if near and any(t!=net and v==ax for t,v in near.items()):extra+=5
                alt=g+10+extra
                key=q,ax
                if cost.get(key,1<<60)<=alt:continue
                cost[key]=alt;prev[key]=p,orient
                heappush(queue,(alt+h(x,y),alt,q,ax))
        if endpoint is None:raise ValueError(('disconnected',net,src,sorted(goals)[:6]))
        while endpoint in prev:
            old=prev[endpoint]
            self.add(net,old[0],endpoint[0])
            endpoint=old
    def join(self,net,group):
        ends=self.connections[net,group]
        while True:
            tree=self.reach(net,ends[0])
            others=[p for p in ends if p not in tree]
            if not others:return
            p=min(others,key=lambda q:min(abs(t[0]-q[0])+abs(t[1]-q[1]) for t in tree))
            self.connect(net,p,tree)
    def finish(self):
        # Split only at true nodes. Validate that every crossing has the two
        # original straight-through wires, no dangling stubs and no overlaps.
        for p,nets in self.vertices.items():
            if not nets:continue
            if len(nets)>1:
                if len(nets)!=2 or {self.straight_at(n,p) for n in nets}!={1,2}:
                    raise ValueError(('bad crossing',p,nets))
                self.crossings+=1
        for net,adj in self.edges.items():
            junctions=set()
            for p,links in adj.items():
                if len(links)==1 and p not in self.port_points:raise ValueError(('dangling',net,p))
                if len(links)>2:self.junctions+=1
                if not self.straight_at(net,p) or p in self.port_points:
                    junctions.add(p)
                    if len(links)==2:self.bends+=1
            for start in sorted(junctions):
                for step in sorted(adj[start]):
                    prev=start;cur=step
                    while cur not in junctions:
                        a,b=adj[cur];prev,cur=cur,a if prev==b else b
                    if cur>start:ET.SubElement(self.top,'wire',{'from':loc(start),'to':loc(cur)})
