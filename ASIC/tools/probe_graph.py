"""Check the GDS probe extension without using pad labels as connectivity seeds.

Repeat the geometric union-find on all original cell pins and conductors,
plus the new GDS strap, via, pad and signal masks. Only after extraction
compare every new shape with the intended net. Export only read-back data.
"""
from probe_frame import *
from array import array
import gc
import numpy as np

def check_graph(d):
    out=d.out/'probe';plan=load(out/'design.json')
    file=out/(plan['top']+'.gds')
    original=d.out/(d.name+'.gds')
    geom=load(d.out/'geometry.json');pins=load(d.out/'ports.json')
    terms={p['name']:p['net'] for p in pins['terminals']}
    need(plan['gds']==digest(original)==geom['gds']==pins['gds'] and plan['probe']==digest(file),'inputs')
    need(plan['source']==digest(PAD) and digest(SKY/(d.key+'.die.gz'))==plan['atlas']==geom['atlasSha'],'atlas or pad')
    layout=k.Layout();layout.read(str(file))
    gold=k.Layout();gold.read(str(original))
    # Compare the complete hierarchical core, including stored text, cell
    # transforms, instance arrays and mask coordinates with zero tolerance.
    for layer in layout.layer_infos():gold.layer(layer)
    for layer in gold.layer_infos():layout.layer(layer)
    core=layout.cell(d.name);top=layout.top_cell();pad=layout.cell(PAD_NAME)
    need(top.name==plan['top'] and layout.dbu==.001 and core is not None and pad is not None,'GDS hierarchy')
    need(k.LayoutDiff().compare(gold.top_cell(),core,k.LayoutDiff.Silent,0),'modified core layout')
    del gold
    template=k.Layout();template.read(str(PAD))
    def boxes(c,lay,z):
        boxes=[]
        for s in c.shapes(lay.layer(*z)).each():
            if s.is_text():continue
            need(s.is_box(),'non rectangle',str(s)[:120])
            b=s.box
            boxes.append((b.left,b.bottom,b.right,b.top))
        return boxes
    def rows(c,lay,layer):
        return [s.text for s in c.shapes(lay.layer(*layer)).each() if s.is_text()]
    for tag in layout.layer_indexes():
        i=layout.get_info(tag);z=(i.layer,i.datatype)
        need(sorted(boxes(template.top_cell(),template,z))==sorted(boxes(pad,layout,z)),'different pad mask',z)
        if z not in [*LAYERS.values(),(72,16),(72,5)]:
            need(top.shapes(tag).size()==0,'unknown top geometry',z)
    master=[(z,box) for z,gid in LAYERS.items() for box in boxes(pad,layout,gid)]
    (opening,)=boxes(pad,layout,(76,20))
    via4=sum(z==17 for z,_ in master)
    need(len(master)==175 and via4==170,'PDK geometry')
    pads={tuple(p['opening']):p for p in plan['pads']}
    need(len(pads)==len(plan['pads']) and set(terms)=={p['name'] for p in pads.values()},'coverage')
    seen=Counter(p['name'] for p in pads.values())
    need(all(a==1 for n,a in seen.items() if n not in SUPPLY) and all(seen[n]>=2 for n in SUPPLY),'power / signal coverage')
    need(set(pads)==set(boxes(top,layout,(72,16))),'terminal openings')
    labels=rows(top,layout,(72,5))
    desired={(name['name'],(r[0]+r[2])//2,(r[1]+r[3])//2) for r,name in pads.items()}
    need(len(labels)==len(pads) and {(t.string,t.x,t.y) for t in labels}==desired,'port labels')
    # Compare all top-off masks, then reconstruct routing using geometries
    # from the GDS file. The intended net is kept in a separate array.
    drawn=Counter((z,*b) for z,gid in LAYERS.items() for b in boxes(top,layout,gid))
    intended=Counter(tuple(b) for seq in plan['routes'].values() for b in seq)
    need(drawn==intended,'route mask mismatch')
    raw=[];wanted=[]
    dx,dy=plan['offset']
    def append(z,b,n):
        l,u,r,t=b
        raw.append([z,-1,l-dx,u-dy,r-dx,t-dy]);wanted.append(n)
    for name,items in plan['routes'].items():
        for z,*b in items:append(z,b,terms[name])
    route_count=len(raw)
    def coords(b):return b.left,b.bottom,b.right,b.top
    place=[]
    for inst in top.each_inst():
        need(not inst.is_complex() and not inst.is_regular_array(),'unexpected array')
        t=inst.trans
        if inst.cell.name==d.name:
            need(t==k.Trans(dx,dy),'core placement');place.append(None);continue
        need(inst.cell.name==PAD_NAME and not t.is_mirror(),'unexpected component')
        loc=coords(k.Box(*opening).transformed(t))
        item=pads[loc];name=item['name']
        need(item['net']==terms[name] and t.angle==item['orientation'],'pad placement')
        place.append(item['id'])
        for z,b in master:append(z,coords(k.Box(*b).transformed(t)),terms[name])
    need(place.count(None)==1 and sorted(v for v in place if v is not None)==list(range(1,len(pads)+1)),'pad numbering')
    del top,core,pad,layout
    gc.collect()
    phys=load(d.out/'physical.json')
    root=d.root
    if not (root/'runs'/phys['physical']).is_dir():
        roots=[r.parent.parent for r in BASE.parent.glob('chiplab*/'+d.key+'/runs/'+phys['physical'])]
        need(len(roots)==1,'rebuild atlas in this CL_WORK')
        root=roots[0]
    work=d.root/'probe';work.mkdir(exist_ok=True)
    code=ASIC/'tools/metal_graph.cpp';exe=work/'graph'
    cmd(['g++','-std=c++20','-O3',code,'-o',exe],work,'compile.log')
    old=load(d.out/'metal-check.json')
    with (root/'shapes.bin').open('rb') as src:
        cnt,top_count,nets=struct.unpack('<3i',src.read(12))
        need(cnt==old['shapes'] and top_count==old['routing']==geom['routingRectangles'] and
            nets==geom['nets'] and old['connected']==nets,'core metal data')
        with (work/'graph.log').open('w') as f,subprocess.Popen([exe,'/dev/stdin','graph.ids','geometric.json'],cwd=work,stdin=subprocess.PIPE,stdout=f,stderr=f) as proc:
            proc.stdin.write(struct.pack('<3i',cnt+len(raw),top_count+len(raw),nets))
            proc.stdin.write(np.array(raw,dtype='<i4').tobytes())
            shutil.copyfileobj(src,proc.stdin,1024*1024)
            proc.stdin.close()
            need(proc.wait()==0,'metal analysis failed')
    results=load(work/'geometric.json')
    print(d.key,(work/'graph.log').read_text().strip(),flush=True)
    islands=results.pop('islands')
    need(not any(results[x] for x in ['conflicts','unbridged','unseeded']) and islands==[1]*nets,'geometry',results['examples'])
    ids=np.fromfile(work/'graph.ids',dtype='<i4')
    need(len(ids)==top_count+len(raw) and np.array_equal(ids[len(raw):],np.fromfile(root/'metal.ids',dtype='<i4')),'inner nets changed')
    for i,(actual,expect) in enumerate(zip(ids[:len(raw)],wanted)):
        need(actual==expect,'wrong pad or route network',i,raw[i],int(actual),expect)
    manifest=dict(**results,key=d.key,core=plan['gds'],probe=plan['probe'],identicalHierarchy=True,identicalMasks=True,
        connected=nets,pads=len(pads),coreRouting=top_count,outerRouting=route_count,outerShapes=len(raw),bridges=sum(z%2 for z,*_ in raw),
        signals=plan['signals'],ports=digest(d.out/'ports.json'),design=digest(out/'design.json'),metal=digest(code),
        script=digest(__file__),result='PASS')
    save(out/'continuity.json',manifest)
    print('PASS',d.key,len(pads),'actual PDK pads,',len(raw),'new masks,',nets,'net labels, no opens or shorts',flush=True)
if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('keys',nargs='+',choices=IDS)
    for key in parser.parse_args().keys:check_graph(Design(key))
