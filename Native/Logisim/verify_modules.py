"""Check the actual 2.7.1 modular drawing against the unmodified course CPU.

One clock record covers every external port, every inter-module connection
(including all packed fields) and all 31 GRF word registers. For internal
observations only bind old named nets. Never bind a selector or LUT that did
not exist in the original drawing to a guessed standard cell.
"""
import argparse, json, collections
from pathlib import Path
from verify_wired import key, need, save, labels_clear, Trace, digest
import pipeline_modules as design

def bind(models,folder,old,new):
    locked=json.loads((models/'pipe.json').read_text(encoding='utf8'))
    chart=json.loads((folder/'blocks.json').read_text(encoding='utf8'))
    need(locked['sha256'].lower()==digest(models/locked['original']),'wrong historical model')
    need(chart['sha256'].lower()==digest(folder/chart['original']),'wrong module model')
    sheet=chart['modules'][0]
    names={k for k,_,_ in design.GROUPS}
    for m in chart['modules']:
        if m['name'] in names|{'Pipeline'}:labels_clear(m)
    before=locked['modules'][0]['parts']
    bus={p['attrs']['label']:p for p in before if p['name']=='Tunnel'}
    after=[None]*sheet['count']
    lookup={p:i for i,p in enumerate(old.ports)}
    current={p:i for i,p in enumerate(new.ports)}
    pairs={}
    samples=collections.Counter()
    def check(port,fields,scope):
        refs=[];width=0
        for label in fields:
            p=bus[label];w=len(p['ports'][0]['bits'])
            refs.append((lookup['CPU/'+key(p)+':0',w],width));width+=w
        i=current[port,width]
        need(i not in pairs,port)
        pairs[i]=refs
        samples[scope]+=1
    pins={p['attrs']['label']:p for p in before if p['name']=='Pin'}
    leaf=design.schema()
    connected=collections.defaultdict(set)
    for p in sheet['parts']:
        kind=p['name']
        if kind=='Text':continue
        for i,q in enumerate(p['ports']):
            if kind=='Pin':
                title=p['attrs']['label']
                need(title in pins,title)
                prior=pins.pop(title)
                need(q['dir']==prior['ports'][0]['dir'],title)
                label='reset' if title=='reset' else leaf['@'+title].ins()[0]
            elif kind=='Tunnel':label=p['attrs']['label']
            elif kind=='Clock':label='clk'
            elif kind=='IM':label=['PC','Instr'][i]
            else:
                need(kind in names,kind)
                label=q['pin']
            keys=design.BUNDLES.get(label,[label])
            check('CPU/'+key(p)+':'+str(i),keys,'Module' if p['sub'] else kind)
            bits=[v for n in keys for v in bus[n]['ports'][0]['bits']]
            need(len(q['bits'])==len(bits),label)
            for k,j in zip(q['bits'],bits):
                need(k>=0 and after[k] in (None,j),(label,k,j,after[k]))
                after[k]=j
                if kind!='Tunnel':connected[k].add(q['dir'])
    need(not pins and None not in after,'incomplete port coverage')
    # Splitter taps become separate output pins on the new Decode/Memory
    # subcircuits. They are the only intentional many-to-one mappings.
    prefixes=[k for n in ('D_RS','D_RT','WordIndex') for k in bus[n]['ports'][0]['bits']]
    need(collections.Counter(after)-collections.Counter(set(after))==collections.Counter(prefixes),'unexpected alias')
    need(all(connected[k]=={'i','o'} for k in range(len(after))),'unpaired driver/receiver')
    grf=next(p for p in before if p['name']=='GRF-32')
    for i,(path,w) in enumerate(new.ports):
        if '/GRF-32@' in path and '/GRF-Word@' in path and '/Register@' in path and path.endswith(':0'):
            ref='CPU/'+key(grf)+'/GRF-Word@'+path.split('/GRF-Word@',1)[1]
            pairs[i]=[(lookup[ref,w],0)];samples['GRF.Q']+=1
    # Resolve the named attachment coordinates again after native save.
    # Pin order may differ from circuit generation order. A splitter may
    # expose the same logical bit under a narrower or packed alias.
    pages=json.loads((folder/'blocks.spec.json').read_text(encoding='utf8'))['pages']
    nested={};group_keys={}
    for m in chart['modules']:
        parent=m['name']
        if parent not in names:continue
        entry=next(x for x in sheet['parts'] if x['name']==parent)
        parts={(p['name'],*p['pos']):p for p in m['parts'] if p['name']!='Text'}
        local=[-1]*m['count'];observed=0
        keys={}
        for inst in pages[parent]:
            part=parts.pop((inst['kind'],*inst['xy']))
            keys[key(part)]=inst['key']
            declared={(x,y):n for x,y,n in inst['pins']}
            for idx,q in enumerate(part['ports']):
                n=declared.pop(tuple(q['at']),None)
                if not n:continue
                fields=design.BUNDLES.get(n,[n])
                if any(k not in bus for k in fields):continue
                canonical=[v for k in fields for v in bus[k]['ports'][0]['bits']]
                need(len(canonical)==len(q['bits']),n)
                for a,b in zip(q['bits'],canonical):
                    need(a>=0 and local[a] in (-1,b),(parent,n,a,b))
                    local[a]=b
                check('CPU/'+key(entry)+'/'+key(part)+':'+str(idx),fields,'Internal')
                observed+=1
            need(not declared,(parent,inst['key'],declared))
        need(not parts and observed,(parent,'unlisted component'))
        nested[parent]=local
        group_keys[parent]=keys
    need(samples['Pin']==18 and samples['GRF.Q']==31,dict(samples))
    info=dict(reference=digest(models/'pipe.json'),source=locked['sha256'],drawing=digest(folder/'blocks.json'),
              modules=chart['sha256'],bits=after,bundles=design.BUNDLES,pages=nested,parts=group_keys)
    return pairs,info,dict(samples)

def verify(models,folder,oldtrace):
    old=Trace(oldtrace,digest(models/'CPU-Pipeline.circ'))
    new=Trace(folder/'blocks.trace.gz',digest(folder/'CPU-Pipeline-Modules.circ'))
    pairs,info,samples=bind(models,folder,old,new)
    need(new.cases==old.cases==13,'expected original programs')
    width=sum(new.ports[i][1]for i in pairs)
    totals=collections.Counter();detail=[]
    for _ in range(new.cases):
        title,n,data=new.header()
        need((title,n,data)==old.header(),'different stimulus '+title)
        good=err=changes=0
        for c in range(n):
            a=old.read();b=new.read()
            for i,fields in pairs.items():
                if len(fields)==1:v=a[fields[0][0]]
                else:v=tuple(sum(a[k][j]<<offset for k,offset in fields) for j in range(3))
                if v!=b[i]:
                    if changes<5 and totals['mismatches']==0:print(title,c,new.ports[i],fields,v,b[i])
                    changes+=1
                good+=b[i][1].bit_count()
                err+=b[i][2].bit_count()
        row=dict(clocks=n,known=good,unknown=n*width-good-err,errors=err,mismatches=changes)
        totals.update(row);detail.append(dict(program=title,**row))
    need(totals['clocks']==336 and totals['errors']==totals['mismatches']==0,dict(totals))
    need(not old.stream.read(1) and not new.stream.read(1),'trailing trace')
    save(folder/'blocks.binding.json',info)
    stats=dict(source=info['source'],modules=info['modules'],baseline=digest(oldtrace),trace=digest(folder/'blocks.trace.gz'),
               programs=new.cases,threads=len(info['bits']),samples=samples,**totals)
    print(json.dumps(stats))
    save(folder/'module-check.json',dict(**stats,runs=detail))

if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('folder',type=Path)
    cli.add_argument('--models',type=Path,default=design.ROOT)
    cli.add_argument('--old',type=Path,default=Path(__file__).resolve().parents[1]/'Checks'/'pipe.trace.gz')
    args=cli.parse_args()
    verify(args.models,args.folder,args.old)
