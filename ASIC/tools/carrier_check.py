"""Reconstruct opening -> wire -> metal island -> via -> land from GDS.

The graph is seeded by physical contact, never by the pin id or a drawn
net label. A final permutation comparison uses the assigned pin table.
"""
import csv,math
from foundation import load
import klayout.db as k


def check(folder,plan,probe,probe_file,file):
    checked=0
    def test(v,why):
        nonlocal checked
        if not v:raise ValueError('carrier read-back: '+why)
        checked+=1
    ly=k.Layout();ly.read(str(file))
    top=ly.top_cell();qty=len(probe['pads']);h=plan['die']//2
    test(ly.dbu==.001 and len(ly.top_cells())==1 and top.name==plan['top'] and ly.cells()==1,'top or grid')
    test(set((i.layer,i.datatype) for i in ly.layer_infos())=={(i,0) for i in range(200,212)},'package-only mask set')
    test(plan['probe']==probe['probe'] and probe['size']==2*h and plan['gds']==probe['gds'] and
         len(plan['pins'])==qty,'design pairing')
    masks=load(folder/'layers.json')
    test(masks['sizes']==plan['size'] and list(sorted(masks['mask'].values()))==list(range(200,212)),'mask legend')
    def region(z):return k.Region(top.begin_shapes_rec(ly.layer(z,0))).merged()
    def rect(n):return k.Region(k.Box(-n//2,-n//2,n//2,n//2))
    def same(a,b):return (a^b).is_empty()
    base,die,openings,balls,wires,stitches,topmetal,via,lands,lid,dot=map(region,range(200,211))
    test(same(base,rect(plan['side'])) and same(die,rect(2*h)) and same(lid,rect(plan['cap'])) and
         (lid-base).is_empty() and (dot-base).is_empty() and (dot&lid).is_empty(),'carrier or cover outline')
    other=k.Layout();other.read(str(probe_file))
    test(other.dbu==.001 and other.top_cell().name==probe['top'],'wrapper top')
    pad=k.Region(other.top_cell().begin_shapes_rec(other.layer(76,20))).moved(-h,-h)
    test(same(pad,openings) and pad.count()==qty,'actual 76/20 apertures')
    del other
    for layer,name,spacing in [(openings,'opening',22000),(balls,'ball',35000),(wires,'bond',50000),
         (stitches,'stitch',40000),(topmetal,'metal',25000),(via,'feedthrough',300000),(lands,'land',200000)]:
        test(layer.count()==qty,name+' open or short')
        test(layer.isolated_check(spacing).is_empty(),name+' inter-island spacing')
    test((balls.sized(8000)-openings).is_empty() and (stitches.sized(10000)-topmetal).is_empty(),'ball or stitch enclosure')
    test((via.sized(30000)-topmetal).is_empty() and (via.sized(90000)-lands).is_empty(),'via enclosure')
    test((lands.sized(220000)-base).is_empty() and (topmetal.sized(220000)-base).is_empty(),'edge margin')
    test(topmetal.width_check(22000).is_empty(),'trace width')
    test((topmetal&die.sized(500000)).is_empty(),'finger keepout')
    test((wires.sized(10000)-rect(plan['cavity'])).is_empty() and
         (balls-rect(plan['cavity'])).is_empty() and (stitches-rect(plan['cavity'])).is_empty(),'wire loop cavity')
    test(plan['side']>plan['cap']>plan['cavity']>=2*h+900000,'mechanical clearance')
    # The cover crosses only protected thin-film traces on an insulated seat.
    test((via&lid).is_empty(),'feedthrough under lid')
    def point(poly):
        b=poly.bbox()
        return ((b.left+b.right)//2,(b.bottom+b.top)//2)
    def follow(layer,seed,label):
        hit=layer.overlapping(seed)
        test(hit.count()==1,'ambiguous '+label)
        return hit
    # Compare the rendered centerlines against masks read back from GDS
    # independently of the contact walk. An unrelated but connected detour
    # must not be rendered in place of the metal that was actually written.
    traces={}
    for shape in top.shapes(ly.layer(206,0)).each():
        if not shape.is_path():continue
        path=shape.path
        test(path.width==24000,'trace width in file')
        points=[(p.x,p.y) for p in path.each_point()]
        traces[points[0]]=points
    ids={}
    for s in top.shapes(ly.layer(211,0)).each():
        test(s.is_text(),'unexpected mask 211 geometry')
        p=s.text.trans.disp;ids[(p.x,p.y)]=s.text.string
    test(len(ids)==len(traces)==qty,'duplicate labels or origins')
    with (folder/'lands.csv').open(newline='') as f:rows=list(csv.reader(f))[1:]
    with (folder/'bonds.csv').open(newline='') as f:curves=list(csv.reader(f))[1:]
    test(len(rows)==len(plan['pins']) and len(curves)==len(plan['loop'])*qty,'exchange row count')
    a=plan['size'];reached=set();longest=0
    test((a['wire'],a['ball'],a['stitchW'],a['stitchL'],a['trace'],a['upperPad'],a['via'],a['land'])==
          (20000,42000,32000,60000,24000,150000,80000,280000),'nominal envelopes')
    test((a['die'],a['carrier'],a['attach'],a['lineHeight'])==(250000,250000,25000,8000),'stack')
    for ix,p in enumerate(probe['pads']):
        number=p['id'];label='P%03d'%number;model=plan['pins'][ix]
        b=k.Box(*(q-h for q in p['opening']))
        test(number==ix+1==model['id'] and sorted((b.width(),b.height()))==[60000,70000],'pad index or dimensions')
        start=k.Region(b)
        test(same(follow(openings,start,'opening'),start),'opening position')
        ball=follow(balls,start,'ball')
        line=follow(wires,ball,'wire')
        shoe=follow(stitches,line,'stitch')
        metal=follow(topmetal,shoe,'metal')
        hole=follow(via,metal,'via')
        land=follow(lands,hole,'land')
        u=point(ball);v=point(shoe);w=point(land)
        test(u==point(start) and w==point(hole) and w not in reached,'duplicate route or misalignment')
        reached.add(w)
        test(ids[w]==label and tuple(model['land'])==w and tuple(model['source'])==u and tuple(model['finger'])==v,
             'wrong landing '+label)
        test(sorted((line.bbox().width(),line.bbox().height()))==[20000,770000] and
             sorted((shoe.bbox().width(),shoe.bbox().height()))==[32000,60000] and
             ball.bbox().width()==42000 and hole.bbox().width()==80000 and land.bbox().width()==280000,'contact dimensions')
        path=traces[v]
        test(path==list(map(tuple,model['path'])) and path[-1]==w,'actual routed centerline')
        length=round(sum(math.dist(one,two) for one,two in zip(path,path[1:])))
        test(length==model['length'] and 0<=model['row']<4,'trace length')
        longest=max(longest,length)
        row=rows[ix]
        test(row[:5]==[label,p['name'],str(p['net']),p['direction'],p['side']] and
             list(map(int,row[5:]))==[model['row']+1,*u,*v,*w,280000,length],'contact map exchange')
        # All routes travel orthogonally outward in the bond sector. Their XY
        # projections are disjoint, so disjointness also holds in 3D.
        dx,dy=(v[0]-u[0],v[1]-u[1])
        test(abs(dx)+abs(dy)==770000 and not dx*dy and max(map(abs,v))>h,'bond direction')
        path3d=[];last=-1
        for j,(r,z) in enumerate(plan['loop']):
            point3d=(u[0]+r*dx//770000,u[1]+r*dy//770000,z)
            curve=curves[ix*len(plan['loop'])+j]
            test(curve[0]==label and list(map(int,curve[1:]))==[j,*point3d],'3D bond coordinates')
            test(r>last and 0<=z<=a['ceiling']-50000 and (r>75000 or z>=275000),'loop profile')
            if 50000<=r<=80000:test(z>=315000,'above edge')
            last=r;path3d.append(point3d)
        distance=round(sum(math.dist(x,y) for x,y in zip(path3d,path3d[1:])))
        test(path3d[0]==(*u,275000) and path3d[-1]==(*v,0) and
             distance==plan['wireLength'] and distance<4500000,'bond height and length')
    return dict(checks=checked,pads=qty,signals=probe['signals'],branches=len(reached),wireLength=plan['wireLength'],
        side=plan['side'],longest=longest,landDiameter=a['land'],minTopGap=25000,minLandGap=200000,
        pinLimitReview=qty>256,limits=masks['scope'])
