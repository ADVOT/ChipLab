"""Passive probe-pad extensions for educational GDS inspection.

Separate cell hierarchy and timing domain from the signed-off digital core.
These electrically direct research connections deliberately have no driver,
level shifter, ESD clamp, scribe, seal ring or package model. A probe card
must not be connected to unprotected core logic in a fabricated design.
"""
from foundation import *
from collections import defaultdict,Counter
import argparse,struct,math,re,gzip
import klayout.db as k
from itertools import chain

PAD_NAME='sky130_ef_io__bare_pad'
PAD=PDK/'libs.ref/sky130_fd_io/gds'/(PAD_NAME+'.gds')
LAYERS={12:(69,20),13:(69,44),14:(70,20),15:(70,44),16:(71,20),17:(71,44),18:(72,20)}
SIDES='WSEN'  # top view, counterclockwise from upper left
STEP=82000
PITCH=1600
SUPPLY=['VGND','VPWR']
SKY=ASIC.parent/'Native/Silicon'

def need(ok,*info):
    if not ok:raise ValueError(info)
def axis(side,u,r):
    return {'W':(-r,u),'E':(r,u),'N':(u,r),'S':(u,-r)}[side]
def run_u(side,f):
    return f if side in 'SE' else -f
def shortest(a,b,start,end,r):
    def dist(p,q):return abs(p[0]-q[0])+abs(p[1]-q[1])
    pts=[]
    for sign in (1,-1):
        arr=[start];side=a
        while side!=b:
            new=SIDES[(SIDES.index(side)+sign)%4]
            x,y=axis(side,0,r);dx,dy=axis(new,0,r)
            arr.append((x+dx,y+dy))
            side=new
        arr.append(end)
        pts.append((sum(dist(p,q) for p,q in zip(arr,arr[1:])),arr))
    return min(pts,key=lambda a:a[0])

def slots(names,signals,info):
    n=math.ceil((len(names)+8)/4);power=4*n-len(names)
    result=[];p=0
    for side in SIDES:
        count=(power+int(side=='W'))//2 if side in 'WE' else 0
        power_slots={int((j+.5)*n/count) for j in range(count)}
        for i in range(n):
            u=run_u(side,(2*i-n+1)*(STEP//2))
            item=[side,u,None]
            if i in power_slots:
                item[-1]=SUPPLY[p%2];p+=1
            result.append(item)
    vacant=[r for r in result if r[2] is None]
    need(len(vacant)==len(names),'pin distribution')
    if info['key'] in SOC_IDS:
        # One common fixture for the two monolithic systems even though the
        # place-and-route pin assignment (notably WB) is radically different.
        buses={'N':'wb_data','W':'wb_pc','E':'wb_ir'}
        pool=set(names)
        for side,bus in buses.items():
            available=[t for t in vacant if t[0]==side]
            for bit in range(32):
                net=f'{bus}[{bit}]'
                pool.remove(net);available[bit][2]=net
        for slot,name in zip([r for r in vacant if r[2] is None],sorted(pool),strict=True):slot[2]=name
    else:
        seq=sorted(names,key=lambda name:(SIDES.index(signals[name][0]),run_u(*signals[name][:2])))
        def score(shift):
            length=0
            for j,(side,u,_) in enumerate(vacant):
                a,v,*_=signals[seq[(shift+j)%len(seq)]]
                diff=abs(SIDES.index(side)-SIDES.index(a))
                length+=min(diff,4-diff)*n*STEP+(abs(u-v) if not diff else 0)
            return length
        shift=min(range(len(seq)),key=score)
        for j,slot in enumerate(vacant):slot[2]=seq[(j+shift)%len(seq)]
    return n,result

def frame(d):
    g=load(d.out/'geometry.json')
    ports=load(d.out/'ports.json');source=d.out/(d.name+'.gds')
    need(g['gds']==ports['gds']==digest(source) and ports['result']=='PASS','layout changed')
    need(digest(SKY/(d.key+'.die.gz'))==g['atlasSha'],'atlas changed')
    out=d.out/'probe';out.mkdir(exist_ok=True)
    origin=(g['width']//10*5,g['height']//10*5)
    lookup={p['name']:p for p in ports['terminals']}
    signals={};banned=defaultdict(list);rows={}
    for name,p in lookup.items():
        if name in SUPPLY:
            rows[name]=[(x,(y+b)//2-origin[1],a) for z,x,y,a,b in p['shapes'] if z==18 and b-y==1600]
            need(rows[name],'no top straps')
            continue
        (z,x,y,a,b),=p['shapes']
        side='W' if x==0 else 'S' if y==0 else 'E' if a==g['width'] else 'N' if b==g['height'] else '?'
        need(z==(14 if side in 'WE' else 12) and side!='?',side,name,z)
        u=(y+b)//2-origin[1] if side in 'WE' else (x+a)//2-origin[0]
        signals[name]=side,u,((x+a)//2-origin[0],(y+b)//2-origin[1])
        banned[side].append(u)
    n,order=slots(sorted(signals),signals,ports)
    r0=max(max(origin)+70000,(n-1)*(STEP//2)+49000)
    r0=(r0+999)//1000*1000
    radius=r0+len(signals)*PITCH+81000
    offset=radius+60000
    shift=(offset-origin[0],offset-origin[1])
    size=2*offset
    layout=k.Layout();layout.read(str(source))
    need(layout.dbu==.001 and layout.top_cell().name==d.name,'dbu/top')
    lib=k.Layout();lib.read(str(PAD));master=lib.top_cell()
    need(lib.dbu==.001 and master.name==PAD_NAME,'bare pad')
    original=layout.cell(d.name)
    die=layout.create_cell(d.name+'_probe')
    die.insert(k.CellInstArray(original.cell_index(),k.Trans(*shift)))
    # Copy the PDK masks verbatim. The local template text "PAD" is
    # replaced at the top by the actual external name of each terminal.
    pad=layout.create_cell(PAD_NAME)
    for s in lib.layer_indexes():
        dest=layout.layer(lib.get_info(s))
        for item in master.shapes(s).each():
            if item.is_text():
                need(item.text.string=='PAD','unexpected PDK label');continue
            need(item.is_box(),'unexpected PDK polygon')
            pad.shapes(dest).insert(item.box)
    need(master.bbox()==k.Box(-2700,-2700,62700,72700),'pad dimensions')
    polygons=defaultdict(list)
    def box(z,name,x,y,r,t):
        r0=(x+offset,y+offset,r+offset,t+offset)
        need(x<r and y<t and min(r0)>=0 and max(r0)<=size and not any(v%5 for v in r0),'grid',r0,z,name)
        die.shapes(layout.layer(*LAYERS[z])).insert(k.Box(*r0))
        polygons[name].append([z,*r0])
    def wire(z,name,a,b,width):
        x,y=a;r,t=b
        need(x==r or y==t,'non-Manhattan segment')
        h=width//2
        box(z,name,min(x,r)-h,min(y,t)-h,max(x,r)+h,max(y,t)+h)
    def cut(z,name,pt):
        x,y=pt;h=400 if z==17 else 100
        box(z,name,x-h,y-h,x+h,y+h)
    def adjust(u,avoid,spacing=1200):
        # Shift the feed on the inside edge of a real pad. Leave all pad
        # centres at exactly the same pitch.
        # Last possible feed leaves 1 um to the edge of a 60 um pad,
        # including 600 nm beyond a 0.8 um wide signal trace.
        for i in range(117 if spacing==1200 else 101):
            for sign in (1,-1):
                x=u+i*250*sign
                if all(abs(v-x)>=spacing for v in avoid):return x
        raise ValueError(('no clearance',u))
    pads=[];rail=defaultdict(list);lane=0
    yrails=[y for name in SUPPLY for _,y,_ in rows[name]]
    for pos,(side,center,name) in enumerate(order,1):
        x,y=axis(side,center,radius)
        px,py=x+offset,y+offset
        rotate=int(side in 'WE')
        t=k.Trans(rotate,False,px+(35000 if rotate else -30000),py-(30000 if rotate else 35000))
        die.insert(k.CellInstArray(pad.cell_index(),t))
        c=k.Box(0,0,60000,70000).transformed(t)
        need(c.center()==k.Point(px,py),'pad centre')
        die.shapes(layout.layer(72,5)).insert(k.Text(name,k.Trans(px,py)))
        die.shapes(layout.layer(72,16)).insert(c)
        pin=lookup[name]
        record=dict(id=pos,side=side,name=name,net=pin['net'],direction=pin['direction'],
                    opening=[c.left,c.bottom,c.right,c.top],orientation=rotate)
        pads.append(record)
        if name in SUPPLY:
            tap=adjust(center,yrails,4800)
            rail[side,name].append(tap)
            wire(18,name,axis(side,tap,origin[0]+12000+7200*pin['net']),axis(side,tap,radius-34800),2000)
            continue
        r=r0+PITCH*lane;lane+=1
        enter,u,port=signals[name]
        tap=adjust(center,banned[side])
        start=axis(enter,u,r);end=axis(side,tap,r)
        _,path=shortest(enter,side,start,end,r)
        pts=[port,*path,axis(side,tap,radius-36000)]
        length=0
        for step,(a,b) in enumerate(zip(pts,pts[1:])):
            finish=step==len(pts)-2
            if finish:
                if side in 'WE':
                    cut(13,name,a)
                    wire(14,name,a,a,640)
                cut(15,name,a)
            elif step:cut(13,name,a)
            z=16 if finish else 12 if a[0]==b[0] else 14
            wire(z,name,a,b,{12:400,14:560,16:800}[z])
            length+=abs(a[0]-b[0])+abs(a[1]-b[1])
        record.update(length=length,entry=enter,port=[port[0]+offset,port[1]+offset])
    for side in 'WE':
        for name in SUPPLY:
            axis_x=axis(side,0,origin[0]+12000+7200*lookup[name]['net'])[0]
            turns=rail[side,name];need(turns,'no rail')
            for lx,v,rx in rows[name]:
                wire(18,name,(axis_x,v),((lx+1000 if side=='W' else rx-1000)-origin[0],v),1600)
                turns.append(v)
            wire(16,name,(axis_x,min(turns)),(axis_x,max(turns)),2000)
            for y in turns:cut(17,name,(axis_x,y))
    need(lane==len(signals) and len(rail)==4,'port distribution')
    saveopt=k.SaveLayoutOptions()
    saveopt.gds2_write_timestamps=False
    file=out/(die.name+'.gds')
    layout.write(str(file),saveopt)
    draft=dict(schema=1,key=d.key,core=d.name,top=die.name,gds=g['gds'],atlas=g['atlasSha'],probe=digest(file),
        offset=list(shift),size=size,source=digest(PAD),library=PAD_NAME,signals=len(signals),pads=pads,pitch=STEP,
        routes=dict(polygons),deck='Direct passive probe pads. No GPIO, clamps or complete package. Core STA does not cover this extension.')
    save(out/'design.json',draft,None)
    print('PASS probe assembled',d.key,len(pads),'pads',size/1000,'um',sum(len(v) for v in polygons.values()),'geometries',flush=True)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('keys',nargs='+',choices=IDS)
    for key in parser.parse_args().keys:frame(Design(key))
