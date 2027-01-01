"""Nominal single-layer thin-film carrier and bond map for each verified probe.

Masks here are in a separate GDSII file. They have no SKY130 meaning.
Coordinates use a 1 nm integer lattice, origin at package centre, viewed
from above, +x east, +y north, +z above the top of the bond fingers.
This file defines a proposed mechanical interconnect, not OSAT signoff.
"""
import argparse,csv,math
from foundation import ASIC,IDS,Design,load,save,digest
import klayout.db as k

SIL=ASIC.parent/'Native/Silicon'
EV=ASIC.parent/'Native/Evidence'
MASKS={'base':200,'die':201,'opening':202,'ball':203,'wire':204,'stitch':205,
       'topMetal':206,'via':207,'land':208,'lid':209,'indexMark':210,'legend':211}
SIZES=dict(wire=20000,ball=42000,stitchW=32000,stitchL=60000,
    trace=24000,fingerW=56000,fingerL=150000,upperPad=150000,via=80000,
    land=280000,along=125000,rows=4,spacing=500000,carrier=250000,attach=25000,die=250000,
    lineHeight=8000,cover=750000,ceiling=600000,ring=710000)
SOURCES=[
    ('EUROPRACTICE, ASIC package design rules 2024, pp. 1-2',
     'https://europractice-ic.com/wp-content/uploads/2020/06/ASIC_Prototype_Packaging_Design_Rules_2024.pdf',
     '20 um Au, table 2 compares opening, pitch and projected wire length. Quantities above 256 require separate discussion.'),
    ('Kulicke & Soffa, TeraCap',
     'https://www.kns.com/KnS/assets/product-docs/Capillaries/TeraCap.pdf',
     'Wire diameter and pitch context only. No capillary or assembly qualification.'),
    ('KYOCERA, ceramic thin-film technology',
     'https://global.kyocera.com/prdct/semicon/technology_strengths/detail/thinfilm_technology.html',
     'Topology reference for thin film traces and conductive through-vias. No dimensional design rules assumed.')]
LIMITS=['Custom nonstandard LGA with four staggered rows. Pin numbers follow openings counterclockwise from NW.',
    'The actual die pad cut layer is the interface. No foundry rules apply to the separate carrier GDS.',
    'Wire loops, ball and stitch envelopes, die thickness, adhesive, through-fills, lid and land sizes are nominal design choices.',
    'One ideal passive branch per opening. Supply branches join on the die. No buffering, ESD, seal ring, saw street or clock/load requalification.',
    'No OSAT process, pull, sweep, metallurgy, thermomechanical, power integrity, high-speed, signal integrity or board validation. Not a fabrication release.']


def require(test,condition):
    if not test:raise ValueError('carrier: '+condition)


def outline(x,y,width,height):
    return k.Box(x-width//2,y-height//2,x+width//2,y+height//2)


def circle(pos,diameter):
    return k.Polygon.ellipse(outline(*pos,diameter,diameter),48)


def build(d,r):
    total=len(r['pads']);n=total//4;h=r['size']//2
    require(total%4==0 and r['pitch']==82000,'expects 82 um pad pitch')
    a=SIZES;pitch=a['along'];thin=a['trace']
    # Fan out gradually before the first row. The four interleaved rows
    # avoid routing a second signal layer across the physical via fences.
    sweep=(n-1)*(pitch-r['pitch'])//2
    neck=h+870000
    fan=neck+max(700000,(sweep*3+1)//2)
    row0=((fan+249999)//50000)*50000
    half=row0+(a['rows']-1)*a['spacing']+400000
    cavity=h+950000;cap=cavity+200000
    loop=[]
    for j in range(33):
        u=j/32;v=1-u
        x=round(3*v*u*u*190000+u**3*(a['ring']+60000))
        z=round(v**3*(a['attach']+a['die'])+3*v*v*u*550000+3*v*u*u*460000)
        loop.append([x,z])
    layout=k.Layout();layout.dbu=.001
    top=layout.create_cell(d.name+'_lga')
    planes={name:top.shapes(layout.layer(layer,0)) for name,layer in MASKS.items()}
    planes['base'].insert(k.Box(-half,-half,half,half))
    planes['die'].insert(k.Box(-h,-h,h,h))
    planes['lid'].insert(k.Box(-cap,-cap,cap,cap))
    planes['indexMark'].insert(circle((-half+450000,half-450000),264000))
    records=[]
    for p in r['pads']:
        number=p['id'];side=p['side']
        ordinal=(number-1)%n
        sign=1 if side in 'SE' else -1
        u=sign*(2*ordinal+1-n)*r['pitch']//2
        v=sign*(2*ordinal+1-n)*pitch//2
        row=ordinal%a['rows']
        def pair(t,r):
            return {'W':[-r,t],'S':[t,-r],'E':[r,t],'N':[t,r]}[side]
        def block(point,w,l):
            if side in 'WE':return outline(*point,l,w)
            return outline(*point,w,l)
        die=[x-h for x in p['opening']]
        source=pair(u,h-60000)
        require(block(source,60000,70000)==k.Box(*die),'pad order or position')
        finger=pair(u,h+a['ring'])
        land=pair(v,row0+row*a['spacing'])
        path=[finger,pair(u,neck),pair(v,fan),land]
        planes['opening'].insert(k.Box(*die))
        planes['ball'].insert(circle(source,a['ball']))
        planes['wire'].insert(k.Path([k.Point(*source),k.Point(*finger)],a['wire']))
        planes['stitch'].insert(block(finger,a['stitchW'],a['stitchL']))
        planes['topMetal'].insert(block(finger,a['fingerW'],a['fingerL']))
        planes['topMetal'].insert(k.Path([k.Point(*p) for p in path],thin))
        planes['topMetal'].insert(outline(*land,a['upperPad'],a['upperPad']))
        planes['via'].insert(circle(land,a['via']))
        planes['land'].insert(circle(land,a['land']))
        planes['legend'].insert(k.Text('P%03d'%number,k.Trans(*land)))
        records.append(dict(id=number,source=source,finger=finger,path=path,land=land,row=row,
            length=round(sum(math.dist(x,y) for x,y in zip(path,path[1:])))))
    plan=dict(schema=1,top=top.name,key=d.key,die=r['size'],side=half*2,cavity=cavity*2,cap=cap*2,
        size=a,loop=loop,wireLength=round(sum(math.dist(x,y) for x,y in zip(loop,loop[1:]))),
        probe=r['probe'],gds=r['gds'],pins=records)
    return layout,plan


def positions(pin,plan):
    x,y=pin['source']
    dx,dy=(pin['finger'][0]-x,pin['finger'][1]-y)
    length=abs(dx)+abs(dy)
    for q,z in plan['loop']:
        yield x+q*dx//length,y+q*dy//length,z


def exchange(folder,plan,probe):
    with (folder/'lands.csv').open('w',newline='',encoding='ascii') as c,(folder/'bonds.csv').open('w',newline='',encoding='ascii') as w:
        rows=csv.writer(c);xyz=csv.writer(w)
        rows.writerow('pad,name,net,direction,side,row,die_x_nm,die_y_nm,finger_x_nm,finger_y_nm,top_x_nm,top_y_nm,land_diameter_nm,trace_length_nm'.split(','))
        xyz.writerow(['pad','point','x_nm','y_nm','z_nm'])
        for pin,p in zip(plan['pins'],probe['pads']):
            label='P%03d'%pin['id']
            rows.writerow([label,p['name'],p['net'],p['direction'],p['side'],pin['row']+1,*pin['source'],*pin['finger'],*pin['land'],plan['size']['land'],pin['length']])
            for j,pos in enumerate(positions(pin,plan)):xyz.writerow([label,j,*pos])
    save(folder/'layers.json',dict(unit='nm',view='TOP +X east +Y north Z=0 at finger metal',mask=MASKS,
         purpose='custom carrier only, no SKY130 layers',sizes=SIZES,scope=LIMITS,references=SOURCES))


def generate(d,verify_only=False):
    from carrier_check import check
    folder=d.out/'carrier'
    ref=d.out/'probe'/'verified.json';cert=load(ref)
    source=SIL/(d.key+'.probe.json');probe=load(source)
    require(cert['result']=='PASS' and cert['index']==digest(source) and cert['probe']==probe['probe'] and
            cert['core']==probe['gds'] and cert['pads']==len(probe['pads']),'passive probe certificate')
    file=folder/(d.name+'_lga.gds')
    model=SIL/(d.key+'.carrier.json')
    probe_file=ref.parent/(probe['top']+'.gds')
    if not verify_only:
        folder.mkdir(exist_ok=True)
        layout,plan=build(d,probe)
        opts=k.SaveLayoutOptions();opts.gds2_write_timestamps=False
        layout.write(str(file),opts)
        exchange(folder,plan,probe)
        plan.update(carrier=digest(file),index=cert['index'])
    else:plan=load(model)
    require(plan['carrier']==digest(file) and plan['index']==digest(source) and probe['probe']==digest(probe_file),'geometry identity')
    results=check(folder,plan,probe,probe_file,file)
    if not verify_only:save(model,plan,indent=None)
    report=dict(key=d.key,result='PASS',scope='carrier geometry and ideal branch identity only',probe=probe['probe'],gds=probe['gds'],
       index=digest(model),source=cert['index'],carrier=plan['carrier'],schema=1,validatedBy=k.__version__,
       hashes={name:digest(folder/name) for name in [file.name,'lands.csv','bonds.csv','layers.json']},
       tools={name:digest(ASIC/'tools'/name) for name in ['carrier.py','carrier_check.py']},
       **results)
    proof=EV/(d.key+'.carrier.json')
    if verify_only:require(load(proof)==report and load(folder/'geometry.json')==report,'geometry report mismatch')
    else:
        save(folder/'geometry.json',report);save(proof,report)
    print('PASS',d.key,len(probe['pads']),'branches',plan['side']/1e6,'mm',report['wireLength']/1e3,'um bonds,',report['checks'],'checks',flush=True)


if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',choices=IDS,nargs='+')
    ap.add_argument('--verify-only',action='store_true')
    args=ap.parse_args()
    for key in args.keys:generate(Design(key),args.verify_only)
