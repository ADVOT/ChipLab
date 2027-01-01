"""Small 2.7.1 circuit writer. Positions are multiples of Logisim's 10-unit grid.
The same named endpoint list feeds both the compact CPU and the system drawing.
"""
from collections import defaultdict, Counter
from dataclasses import dataclass,replace
from xml.etree import ElementTree as ET
from copy import deepcopy
from math import ceil
from pathlib import Path
import json
import wire_grid as routing

def at(x,y):
    return f'({10*x},{10*y})'

def comp(circuit,name,lib,x,y,**attrs):
    c=ET.SubElement(circuit,'comp',name=name,loc=at(x,y))
    if lib!=None:c.set('lib',str(lib))
    for k,v in attrs.items():
        a=ET.SubElement(c,'a',name=k)
        if k=='contents':a.text=v
        else:a.set('val',str(v))
    return c

def wire(c,x,y,s,t):
    assert x==s or y==t
    if (x,y)!=(s,t):
        return ET.SubElement(c,'wire',{'from':at(x,y),'to':at(s,t)})

def caption(c,x,y,text,size=16,alignment='left'):
    return comp(c,'Text',6,x,y,text=text,font=f'SansSerif bold {size}',halign=alignment,valign='base')

def circuit(root,name):
    m=ET.SubElement(root,'circuit',name=name)
    ET.SubElement(m,'a',name='circuit',val=name)
    return m

@dataclass(frozen=True)
class Socket:
    x:int
    y:int
    w:int
    label:str
    side:str='L'
    drive:bool=False

@dataclass
class Unit:
    kind:str
    lib:str|None
    attrs:dict
    pins:list
    width:int=4
    height:int=5
    def bind(self,mapping):
        return Unit(self.kind,self.lib,self.attrs,
            [replace(p,label=mapping.get(p.label,p.label))for p in self.pins],self.width,self.height)
    def pin(self,name,swap):
        assert any(p.label==name for p in self.pins),(self.kind,name)
        return self.bind({name:swap})
    def place(self,c,x,y):
        return comp(c,self.kind,self.lib,x,y,**self.attrs)
    def ins(self):return [p.label for p in self.pins if not p.drive]
    def outs(self):return [p.label for p in self.pins if p.drive]

def source(label,w,v):
    return Unit('Constant',0,dict(width=w,value=hex(v)),[Socket(0,0,w,label,'R',True)])

def logic(kind,out,*inputs,w=1):
    n=len(inputs)
    assert 1<=n<=3
    width=4 if kind=='XOR' else 2 if kind=='Buffer' else 3
    dy={1:[0],2:[-1,1],3:[-1,0,1]}[n]
    attrs=dict(width=w)
    if kind!='Buffer':attrs['size']=30
    if n>1:attrs['inputs']=n
    return Unit(kind+(''if kind=='Buffer'else ' Gate'),1,attrs,
              [Socket(-width,i,w,key)for i,key in zip(dy,inputs)]+[Socket(0,0,w,out,'R',True)])
def mux(out,sel,*values,w=32):
    assert len(values) in (2,4,8)
    if len(values)==8:
        return Unit('Multiplexer',2,dict(width=w,select=3,enable='false'),
            [Socket(-4,j-4,w,key)for j,key in enumerate(values)]+
            [Socket(-2,4,3,sel,'D'),Socket(0,0,w,out,'R',True)])
    m=len(values)//2
    return Unit('Multiplexer',2,dict(width=w,select=m,enable='false'),
        [Socket(-2-m,(j-m if m==2 else 2*j-1),w,key)for j,key in enumerate(values)]+
        [Socket(-2,2,m,sel,'D'),Socket(0,0,w,out,'R',True)])
def bundle(out,fields,pack=False):
    # First field is least significant, independent of presentation order.
    bits=[j for j,(label,w) in enumerate(fields)for _ in range(w)]
    assert 1<len(fields)<=32 and 1<len(bits)<=32
    attrs=dict(facing='east',fanout=len(fields),incoming=len(bits),appear='left',
               **{'bit'+str(k):s for k,s in enumerate(bits)})
    return Unit('Splitter',0,attrs,[Socket(0,0,len(bits),out,'L',pack)]+
          [Socket(2,j-len(fields),w,label,'R',not pack) for j,(label,w) in enumerate(fields)if label],
          2,len(fields)+1)
def table(name,addr,a,w,values):
    data=f'addr/data: {a} {w}\n'+' '.join(format(q,'x') for q in values)+'\n'
    return Unit('ROM',4,dict(addrWidth=a,dataWidth=w,contents=data),
                [Socket(-14,0,a,addr),Socket(0,0,w,name,'R',True)],14,9)
def pin(label,w,output=False,net=None):
    return Unit('Pin',0,dict(width=w,facing='west' if output else 'east',label=label,
          output=str(output).lower(),tristate='false',labelloc='east'if output else 'west'),
          [Socket(0,0,w,net or label,'L' if output else 'R',not output)])
def clock():
    return Unit('Clock',0,{},[Socket(0,0,1,'clk','R',True)])
def lead(c,x,y,key,w,side,dist=3):
    dx,dy=routing.SIDES[side]
    face=dict(R='west',L='east',D='north',U='south')[side]
    u,v=x+dx*dist,y+dy*dist
    wire(c,x,y,u,v)
    comp(c,'Tunnel',0,u,v,label=key,width=w,facing=face)
    return u,v

class Panel:
    """Arrange labelled gates on independent rows. Stagger adjacent primitives'
    leads so that two 10-unit spaced pins never share a label or an endpoint."""
    def __init__(self,c):
        self.c=c
        self.placed=set()
        self.drives=Counter()
        self.loads=Counter()
        self.widths={}
    def unit(self,unit,x,y,title=None):
        if title:caption(self.c,x-unit.width-11,y-5,title,14)
        unit.place(self.c,x,y)
        rows=defaultdict(list)
        for p in unit.pins:
            assert self.widths.setdefault(p.label,p.w)==p.w,(self.c.get('name'),p)
            (self.drives if p.drive else self.loads)[p.label]+=1
            rows[p.side].append(p)
        for side,pins in rows.items():
            pins.sort(key=lambda p:p.y if side in 'LR' else p.x)
            # Fan adjacent clock/reset and small selector bundles out before
            # placing tunnel captions. No output wire should run through a label.
            if side in 'UD' and len(pins)>1:
                sign=1 if side=='D' else -1
                middle=len(pins)//2
                for i,p in enumerate(pins):
                    px=x+p.x;py=y+p.y
                    xx=px+5*(i-middle)
                    wire(self.c,px,py,px,py+sign*2)
                    wire(self.c,px,py+sign*2,xx,py+sign*2)
                    dst=lead(self.c,xx,py+sign*2,p.label,p.w,side,2)
                    assert dst not in self.placed
                    self.placed.add(dst)
                continue
            prev=-100
            distance=3
            for p in pins:
                t=p.y if side in 'LR' else p.x
                if t-prev==1:
                    distance=3 if distance>3 else 3+max(10,ceil(max(routing.label_width(l.label,12)for l in pins)/10)+3)
                else:distance=3
                prev=t
                dst=lead(self.c,x+p.x,y+p.y,p.label,p.w,side,distance)
                assert dst not in self.placed,(self.c.get('name'),unit.kind,dst,p.label)
                self.placed.add(dst)
        return (10*x,10*y)
    def verify(self):
        dup=[n for n,k in self.drives.items() if k!=1]
        missing=self.loads.keys()-self.drives.keys()
        if dup or missing:raise ValueError((self.c.get('name'),dup,missing))

def surface(c,title,inputs,outputs,body=20,gap=2,display=None):
    # Custom appearance. Pin order is explicit in <circ-port>, not guessed
    # from a library's automatic port layout or its internal component sort.
    show=display or {}
    appearance=c.find('appear')
    if appearance is not None:c.remove(appearance)
    a=ET.Element('appear');c.insert(1,a)
    nr=max(len(inputs),len(outputs))
    x0=50;xr=x0+body*10;yt=50;start=yt+40;yb=start+gap*10*(nr-1)+15
    ET.SubElement(a,'rect',x=str(x0),y=str(yt),width=str(xr-x0),height=str(yb-yt),
                  fill="none",stroke="#222222",**{'stroke-width':'2'})
    def text(x,y,s,size=11,anchor='middle'):
        k=ET.SubElement(a,'text',x=str(x),y=str(y),**{'font-family':'SansSerif','font-size':str(size),
                        'text-anchor':anchor,'fill':'#202020'})
        k.text=s
    text((xr+x0)//2,yt+20,title,15)
    points=[]
    for side,keys in enumerate((inputs,outputs)):
        xx=xr if side else x0
        for i,(net,w,pin_pos) in enumerate(keys):
            yy=start+i*gap*10
            r=5 if side else 4
            text(xx+(-8 if side else 8),yy+4,show.get(net,net),11,'end' if side else 'start')
            ET.SubElement(a,'circ-port',x=str(xx-r),y=str(yy-r),width=str(r*2),height=str(r*2),pin=pin_pos)
            points.append(Socket(0 if side else -body,gap*i,w,net,'R' if side else 'L',bool(side)))
    ET.SubElement(a,'circ-anchor',x=str(xr-3),y=str(start-3),width='6',height='6',facing='east')
    return Unit(c.get('name'),None,{},points,body,(nr-1)*gap+6)

def expose(board,title,inputs,outputs,body=20,display=None,xin=24,xout=218,y=15,step=12):
    banks=[]
    for driving,group,x in ((False,inputs,xin),(True,outputs,xout)):
        points=[]
        for i,(n,w) in enumerate(group.items()):
            a,b=board.unit(pin(n,w,driving),x,y+i*step)
            points.append((n,w,f"{a},{b}"))
        banks.append(points)
    return surface(board.c,title,*banks,body=body,display=display)

def converted(info):
    s=info['xml']
    atts={k.get('name'):k.get('val',k.text) for k in s.findall('a')}
    pins=[Socket(dx//10,dy//10,w,n,d,out)for dx,dy,w,n,d,out,_ in info['ends']]
    box=info['source']['box']
    return Unit(s.get('name'),s.get('lib'),atts,pins,ceil(box[2]/10),ceil(box[3]/10))

def root_from(path,name):
    root=ET.parse(path).getroot()
    for c in root.findall('circuit'):root.remove(c)
    root.find('main').set('name',name)
    return root
def write(root,path):
    ET.indent(root,'  ')
    ET.ElementTree(root).write(path,encoding='UTF-8',xml_declaration=True)
