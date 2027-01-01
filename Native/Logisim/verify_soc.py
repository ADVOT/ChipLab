"""Certify the imported native SoC schematic, then write desktop bindings.

Verify after a real native re-save. Native input order (not XML order) is
re-derived from each component's actual port coordinates and its wire bits.
"""
import argparse,csv
from system_machine import *
from system_logic import gate
from prove_sections import prove
from verify_wired import key,need,save

def verify(source,folder,run,boot):
    model=read(folder/'soc.json')
    path=folder/model['original']
    assert model['sha256']==sha(path) and model['main']==BUILD and model['original']==BUILD+'.circ'
    meta=read(source/'soc.map.json');g=read(SRC/'fabric.json');cut=read(BENCH/'pipex.boundary.json')
    assert meta['generated']==sha(source/model['original']) and meta['fabric']==LOGIC==sha(SRC/'fabric.json')
    assert meta['boundary']==PORTMAP==sha(BENCH/'pipex.boundary.json')
    routes,ordinal,excluded,channels=links(g,cut)
    base=read(ROOT/'pipe.json');lru=read(ROOT/'lru.json')
    assert base['sha256']==BASE and lru['sha256']==meta['cache']
    labels={p['attrs']['label']:[i+2 for i in p['ports'][0]['bits']]
        for p in base['modules'][0]['parts'] if p['name']=='Tunnel'}
    cache=lru['modules'][0]
    # Negative values <= -2 encode real source Cache thread IDs. Resolve with
    # Fabric.Cache.Nets at runtime, not by guessing an offset into the ASIC.
    def cache_bits(label):
        p=next(p for p in cache['parts'] if p['attrs'].get('label')==label)
        return [-2-i for i in p['ports'][0]['bits']]
    buses={**labels,**channels}
    buses.update(core_stall=labels['Stall'],core_flush=labels['Flush'],
        found=cache_bits('Found'),hits=cache_bits('Hit'),requests=cache_bits('All'),
        M_RD=next(q['Bits']for q in g['ports']if q['Name']=='rd_data'),
        status=next(q['Bits']for q in g['ports']if q['Name']=='status'),
        cause=next(q['Bits']for q in g['ports']if q['Name']=='cause'))
    # Within FiveStage the raw requests keep the original case-sensitive names.
    pages={};origins={};parts={};checked=set()
    defs={m['name']:m for m in model['modules']}
    for label,m in defs.items():
        if label not in [BUILD,'FiveStage','Program64','CP0View','Cache',*routes,*course.groups()]:continue
        bits=[-1]*m['count']
        def link(q,actual):
            need(len(q['bits'])==len(actual),(label,q['at'],q['bits'],actual))
            for i,n in zip(q['bits'],actual):
                need(i>=0 and bits[i] in (-1,n),(label,q['at'],i,bits[i],n))
                bits[i]=n
        if label in routes:
            table=meta['sections'][label]
            rows,ins,outs=routes[label]
            assert table['inputs']==ins and table['outputs']==outs
            locs={(p['name'],*p['pos']):p for p in m['parts']}
            lanes=table['lanes'];lookup={tuple(v):k for k,v in lanes.items()}
            for p in m['parts']:
                if p['name']=='Tunnel':link(p['ports'][0],lanes[p['attrs']['label']])
            origins[label]={};parts[label]={}
            for block in table['cells']:
                x,y=block['xy'];shape=locs[block['op'],x,y]
                slots={tuple(q['at']):q for q in shape['ports']}
                for pin in gate(block,lambda b:lookup[tuple(b)]).pins:
                    q=slots[x+10*pin.x,y+10*pin.y]
                    wanted=lanes[pin.label]
                    need([bits[i]for i in q['bits']]==wanted,(label,block['xy'],pin,wanted))
                    if pin.drive:need(q['dir']==('io' if block['op']=='ROM' else 'o'),q)
                    else:need(q['dir']=='i',q)
                # Only an unconnected comparator flag, carry-out or ROM
                # output-enable pin may be left outside the exported graph.
                expect={(x+10*p.x,y+10*p.y)for p in gate(block,lambda b:lookup[tuple(b)]).pins}
                for at,q in slots.items():
                    if at not in expect:
                        need(block['op'] in ('Adder','Comparator','ROM') and all(bits[i]==-1 for i in q['bits']),(label,at,'unplanned terminal'))
                members=block['units']
                assert not checked.intersection(members)
                checked.update(members)
                origins[label][key(shape)]=members
                parts[label][key(shape)]=block.get('title',lookup[tuple(block['out'])])
        elif label=='Cache':
            now={key(p):p for p in m['parts']}
            for p in cache['parts']:
                if p['name']=='Text':continue
                same=now[key(p)]
                for q,t in zip(same['ports'],p['ports'],strict=True):
                    need(q['at']==t['at'] and q['dir']==t['dir'],key(p))
                    link(q,[-2-i for i in t['bits']])
        else:
            lookup=buses.copy()
            if label in ('FiveStage',*course.groups()):
                lookup.update(Stall=labels['Stall'],Flush=labels['Flush'])
            if label=='CP0View':lookup.update(Pad2=[0]*2,Pad3=[0]*3,Pad8=[0]*8,Pad15=[0]*15,Pad16=[0]*16)
            if label=='Program64':
                pc=labels['PC'];lookup.update(Bank=[pc[31]],Offset=pc[2:7],Address=pc[2:7]+[pc[31]])
            if label=='Forward':
                for reg in 'AB':lookup['Sel'+reg]=labels['FW_'+reg]+labels['FM_'+reg]
            if label=='Decode':
                lookup['DstSel']=labels['D_Dst']+labels['D_R31']
                lookup['Class']=labels['D_UseA']+labels['U_B0']+labels['T9']
            for p in m['parts']:
                if p['name']!='Tunnel':continue
                n=p['attrs']['label']
                if n in lookup:link(p['ports'][0],lookup[n])
                elif label in (BUILD,'FiveStage','Program64','CP0View'):raise ValueError((label,n))
            if label in (BUILD,'FiveStage','CP0View'):need(-1 not in bits,(label,'unnamed external bus'))
        pages[label]=bits
    assert checked=={ordinal[n]for n in cut['checks']if n not in excluded}
    assert len(checked)==3255 and len(origins)==7
    proof=prove(path,meta,defs,routes,ordinal)
    assert proof["sourceCells"]==len(checked) and proof["symbols"]==sum(x["symbols"]for x in meta["sections"].values())
    binding=dict(source=BASE,reference=sha(ROOT/'pipe.json'),modules=sha(path),drawing=sha(folder/'soc.json'),
        cache=meta['cache'],lru=sha(ROOT/'lru.json'),extension=sha(ROOT/'Pipeline-System.circ'),
        bits=pages.pop(BUILD),pages=pages,parts=parts,origins=origins)
    def rows(f):
        with f.open(encoding='utf8')as stream:return list(csv.DictReader(stream,delimiter='\t'))
    def samples(d):
        return [{k:int(n,10 if k in ('program','cycle')else 16)for k,n in row.items()}
                for row in rows(d/'soc.samples.tsv')]
    samples_all=samples(run)
    tests=rows(run/'soc.results.tsv');grf=rows(run/'soc.registers.tsv')
    assert [int(t['program'])for t in tests]==list(range(44))
    totals={k:sum(int(row[k])for row in tests) for k in tests[0] if k!='program'}
    assert totals==dict(clocks=1587,commits=635,traps=28,accepted=110,holds=166,returns=27,ramWords=45056)
    assert len(samples_all)==1587 and len(grf)==635
    def program(i):return [v for v in samples_all if v['program']==i]
    ov=program(2);irq=program(0)
    assert samples(boot)==ov
    assert [(v['M_PC'],v['post_epc'],(v['post_cause']>>2)&31,v['post_pc']) for v in ov if v['exception']]==[(0x3010,0x3010,12,0x80000180)]
    assert not any(v['wb_pc']==0x3010 and (v['wb_we'] or v['retire']) for v in ov)
    assert [v['post_pc']for v in ov if v['returning']]==[0x3014]
    assert [(v['post_epc'],v['post_pc'])for v in irq if v['interrupt']]==[(0x3010,0xbfc00400)]
    assert [v['post_pc']for v in irq if v['returning']]==[0x3010]
    assert [(v['M_PC'],v['mem_addr'],v['wr_data'])for v in irq if v['mem_write']]==[(0x3010,4,21)]
    # Do not assume every trap is followed by eret. A terminating handler
    # is legal. Keep separate counts and actual post-edge PCs.
    cases=[{k:v[k] if k in ('program','cycle') else f'{v[k]:08X}'for k in
         'program cycle M_PC M_IR exception interrupt returning post_epc post_pc post_cause mem_addr wr_data mem_write'.split()}
         for v in ov+irq if any(v[k]for k in ('interrupt','exception','returning','mem_write'))]
    names=['soc.samples.tsv','soc.results.tsv','soc.registers.tsv']
    info={k:{t:v[t]for t in ('sourceCells','symbols','kindCounts')}for k,v in meta['sections'].items()}
    save(folder/'soc.binding.json',binding)
    meta['saved']=sha(path)
    save(folder/'soc.index.json',meta)
    report=dict(result='PASS',source=sha(path),drawing=binding['drawing'],fabric=LOGIC,
        mapping=sha(folder/'soc.binding.json'),provenance=sha(folder/'soc.index.json'),bench=sha(BENCH/'soc.hex'),
        commitsReference=sha(BENCH/'commits.hex'),traces={n:sha(run/n)for n in names},
        programs=len(tests),**totals,sourceCells=len(checked),operators=sum(r['symbols']for r in info.values()),
        discarded=len(excluded),proof=proof,sections=info,examples=cases,bootMatchesP02=True)
    save(folder/'soc.audit.json',report)
    print('PASS standalone 2.7.1:',totals,report['operators'],'operators,',report['sourceCells'],'source cells')
if __name__=='__main__':
    p=argparse.ArgumentParser()
    for name in ['source','folder','run','boot']:p.add_argument(name,type=Path)
    a=p.parse_args()
    verify(a.source,a.folder,a.run,a.boot)
