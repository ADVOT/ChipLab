"""Pack a verified, optional passive extension for the WPF microscope."""
from probe_frame import *
import xml.etree.ElementTree as ET

def inline_check(out,v,graph):
    record=load(out/'binding.json')
    need(record['result']=='PASS' and record['raw']==v['files']['extracted.spice'] and
         record['ready']==v['files']['inline.spice'] and record['arguments']>=record['nets']>=record['external'] and
         record['external']==load(out/'design.json')['signals']+2 and record['instances']==sum(record['coverage'].values())
         and record['terminals']>record['instances'],'incomplete binding of hierarchical SPICE')
    source=out.parent/'origin/verified.json'
    ref=load(source)
    need(record['groundTruth']==digest(source) and record['instances']==ref['calls'] and
         record['terminals']==ref['pins'] and record['nets']+record['local']==graph['nets']+ref['unused'] and
         (record['nets']==graph['nets'] or (record['nets']==record['external']==record['arguments']
          and record['identicalPins'] and record['sourceSpice']==ref['spice'])),'core extraction boundary')

def export(d):
    out=d.out/'probe'
    design=load(out/'design.json')
    core=load(d.out/'geometry.json')
    audit=load(out/'continuity.json')
    pin=load(d.out/'ports.json')
    name=design['top'];layout=out/(name+'.gds')
    need(design['probe']==audit['probe']==digest(layout) and audit['result']=='PASS','continuity')
    need(audit['ports']==digest(d.out/'ports.json') and audit['design']==digest(out/'design.json'),'input digest')
    need(design['gds']==core['gds']==audit['core']==pin['gds'],'wrong core')
    need(audit['metal']==digest(ASIC/'tools/metal_graph.cpp') and audit['script']==digest(ASIC/'tools/probe_graph.py'),'wrong graph')
    need(audit['connected']==core['nets'] and audit['identicalHierarchy'] and audit['identicalMasks'] and
         audit['signals']==pin['signals'] and not any(audit[t] for t in ('conflicts','unseeded','unbridged')),'graph result')
    for check in ['klayout','magic','lvs']:
        r=load(out/(check+'.json'))
        need(r['result']=='PASS' and r['violations']==0 and r['core']==core['gds'] and r['probe']==design['probe'],'missing '+check)
        if check=='lvs' and r.get('positional'):
            need(r['script']==digest(ASIC/'tools/probe_inline.py'),'wrapper tool change')
            inline_check(out,r,core)
        else:need(r['script']==digest(ASIC/'tools/probe_drc.py'),'tool change')
        for n,h in r['files'].items():need(digest(out/n)==h,n)
        for n,h in r['libraries'].items():need(digest(n)==h,n)
    xml=ET.parse(out/'drc.lyrdb').getroot()
    need(xml.find('items') is not None and not xml.findall('items/item'),'KLayout')
    need((out/'drc.rpt').read_text().splitlines()==[name,'COUNT 0'] and not (out/'drc.feedback').stat().st_size,'Magic DRC')
    report=(out/'probe.rpt').read_text()
    need('Final result: Circuits match' in report and 'Cell pin lists are equivalent.' in report and 'treated as black boxes' not in report,'LVS')
    # Missing shorted source/drain warnings on decoupling capacitors are
    # archived, never silently dropped. Check every reconstructed terminal.
    feedback=(out/'lvs.feedback').read_text()
    ext=(out/'extract.log').read_text()
    pairs=re.findall(r'(?m)^sky130_fd_sc_hd__(\w+): (\d+) warnings?$',ext)
    feedback_names=re.findall(r'feedback add "(.*?)" ',feedback,re.S)
    caps=[z for z,n in pairs if z.startswith('decap_') and int(n)==2]
    diodes=[z for z,n in pairs if z=='diode_2' and int(n)==1]
    cap_msg=r'device missing 1 terminal;\s+connecting remainder to node (VGND|VPWR)'
    need(len(caps)+len(diodes)==len(pairs) and len(diodes)<=1 and len(feedback_names)==2*len(caps)+len(diodes)
         and feedback_names.count('Could not determine device boundary')==len(diodes)
         and sum(bool(re.fullmatch(cap_msg,s)) for s in feedback_names)==2*len(caps),'unexpected extraction feedback')
    spice=re.sub(r'\n\+\s*',' ',(out/'extracted.spice').read_text())
    diode=None
    if diodes:
        # Magic emits a boundary warning for the antenna diode. Require the
        # same single two-terminal device, order, model and parameter literals
        # as the PDK, then verify its marked junction directly in this GDS.
        full='sky130_fd_sc_hd__diode_2'
        def one_diode(s):
            b=re.search(r'(?ms)^\.subckt '+full+r' ([^\n]*)\n(.*?)^\.ends',s)
            need(b and b[1].split()==['DIODE','VGND','VNB','VPB','VPWR'],'diode terminal order')
            q=[l.split()[1:] for l in b[2].splitlines() if l.strip() and not l.startswith('*')]
            need(len(q)==1 and q[0][:3]==['VNB','DIODE','sky130_fd_pr__diode_pw2nd_05v5'],'diode wiring')
            return q[0]
        gold=HD/'spice/sky130_fd_sc_hd.spice'
        actual=one_diode(spice)
        need(actual==one_diode(gold.read_text()),'diode reference device')
        raw=dict(item.split('=') for item in actual[3:])
        source=k.Layout();source.read(str(layout))
        master=source.cell(full)
        need(master is not None and source.dbu==.001,'diode master')
        def film(z,purpose):return k.Region(master.shapes(source.layer(z,purpose)))
        diffusion=film(65,20)
        need(diffusion.count()==1 and (diffusion^film(81,23)).is_empty() and
             (diffusion-film(93,44)).is_empty() and (diffusion&film(64,20)).is_empty() and
             (film(66,44)&film(67,20)&diffusion).count()==4,'diode diffusion')
        area=diffusion.area();perimeter=diffusion.perimeter()
        need(float(raw['perim'])==perimeter*1e3 and float(raw['area'])==area*1e6,'diode geometry')
        diode=dict(master=full,areaNm2=area,perimeterNm=perimeter,contacts=4,
                   pdkSpice=digest(gold),reference=actual,warning='Could not determine device boundary')
    for master in caps:
        body=re.search(r'(?ms)^\.subckt sky130_fd_sc_hd__'+master+r'\s(.*?)^\.ends',spice)[1]
        rows=[s.split() for s in body.splitlines() if s.startswith('X')]
        need(len(rows)==2 and {tuple(s[1:5]) for s in rows}=={('VGND','VPWR','VGND','VNB'),('VPWR','VGND','VPWR','VPB')},'supply terminal',master)
    terminals=re.search(r'(?m)^\.subckt '+name+r' (.+)$',spice)[1].split()
    need(len(terminals)==pin['signals']+2 and set(terminals)=={v['name'] for v in pin['terminals']},'extracted terminals')
    # Send the proven route polygons and actual reusable master geometry.
    library=k.Layout();library.read(str(PAD));master=library.top_cell()
    need(design['source']==digest(PAD),'pad revision')
    header={n:design[n] for n in ('schema','key','top','gds','atlas','probe','offset','size','source','library','signals','pads','pitch','routes','deck')}
    geo=[]
    for z,layer in LAYERS.items():
        for shape in master.shapes(library.layer(*layer)).each():
            box=shape.box
            geo.append([z,box.left-30000,box.bottom-35000,box.right-30000,box.top-35000])
    header.update(masks=geo,cut=[76,20],result='PASS',decapWarnings=2*len(caps),diodeBoundary=diode,outerShapes=audit['outerShapes'],bridges=audit['bridges'])
    target=SKY/(d.key+'.probe.json')
    save(target,header,None)
    hashes={n:digest(out/n) for n in ['design.json','continuity.json','klayout.json','magic.json','lvs.json']}
    save(out/'verified.json',dict(result='PASS',key=d.key,top=name,core=core['gds'],probe=design['probe'],index=digest(target),hashes=hashes,
        pads=len(design['pads']),decapWarnings=2*len(caps),diodeBoundary=diode,nets=audit['connected'],outerShapes=audit['outerShapes'],bridges=audit['bridges'],
        signals=design['signals'],pitch=STEP,size=design['size'],supply=len(design['pads'])-design['signals'],
        longest=max(v.get('length',0) for v in design['pads']),limits=design['deck']))
    save(SKY.parent/'Evidence'/(d.key+'.probe.json'),load(out/'verified.json'))
    print('PASS',name,2*len(caps),'decap advisories and',len(diodes),'diode warnings checked.',len(terminals),'distinct labels.',len(geo),'masks/master.',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+',choices=IDS)
    for key in ap.parse_args().keys:export(Design(key))
