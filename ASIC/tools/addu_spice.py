"""Transient measurements inside the routed CPU, for a replayable addu event.
All transistor lines here are Magic's extraction of the very same GDS as
the viewer. Only boundary *inputs* have SDF-derived stimulus. Never impose
intermediate results. Liberty capacitance is used only for outside loads.
"""
from extracted_spice import CORNERS,LIB,full_strength,read_binary,solve
from sky_cells import *
from magic_trace import split_models,logical_lines,DIES,must
from rc_spice import networks,pins
from functools import lru_cache
import numpy as np
import struct,gzip,argparse,math

RAMP=120
def decode_magic(path):
    with gzip.open(path,'rb') as f:
        must(f.read(8)==b'CLMAG001','invalid Magic profile')
        return json.loads(f.read(struct.unpack('<i',f.read(4))[0]))

def probed(d):
    out=d.out/'slice';case=load(out/'stimulus.json');phys=load(d.out/'physical.json')
    spice=d.out/(d.name+'.spice');magic=DIES/(d.key+'.magic.gz')
    origin=decode_magic(magic)
    must(case['key']==origin['key']==d.key and case['gds']==phys['gds']==origin['gds'] and
       case['atlas']==origin['atlas']==digest(DIES/(d.key+'.die.gz')) and case['origin']==digest(magic) and
       origin['spice']==digest(spice) and case['delay']==digest(DIES/(d.key+'.delay.gz')),'revision')
    must(case['op']==0x012a4021 and case['words'][3]==case['op'] and case['submitted']>=case['clock'] and
        case['result']=='PASS' and set(case['watches'])>={f'S{i}' for i in range(32)}|{f'C{i}' for i in range(1,32)},'addu')
    cells={e['Name']:e for e in case['cells']}
    sub,_=split_models(logical_lines(spice),d.name)
    wanted={e['master'] for e in cells.values()}
    local={k:Master('\n'.join(t for num,t in sub[k])) for k in wanted}
    logic={n:(master,w) for master,n,w in netlist(d.out/'routed.v') if n in cells}
    driven={};expected=set()
    for tag,item in cells.items():
        name=item['master'];m=local[name];pins=item['pins']
        must(set(pins)==set(m.pins) and m.mos and not m.other and not m.seq and len(m.output)==1 and
            logic[tag]==(name,{pin:w for pin,w in pins.items() if pin not in POWER}),'gate '+tag)
        for pin,power in POWER.items():must(pins[pin]==('VGND','VPWR')[power],'supply '+tag)
        w=pins[m.output[0]];must(w not in driven,'feedback');driven[w]=tag+':'+m.output[0]
    for tag,item in cells.items():
        for pin in local[item['master']].input:
            if item['pins'][pin] not in driven:expected.add(tag+':'+pin)
    for name,point in case['watches'].items():
        cell=point['cell'];net=point['net'];bit=int(name[1:])
        must(driven[net].split(':')[0]==cell and case['signals'][net]==[point['initial'],point['final']] and
             point['final']==int(bit==31 if name.startswith('S') else bit<=31),'expected '+name)
    return case,origin,local,cells,driven,expected

def connect(d,corner,design):
    vdd,temp,rc=CORNERS[corner]
    case,origin,local,cells,driven,expected=design
    scenario=case['events'][corner]
    must(set(scenario['inputs'])==expected and set(scenario['digital'])==set(driven) and
         scenario['corner'].startswith(rc+'_'+corner+'_'),'timing coverage')
    spef=d.out/'timing'/(rc+'.spef.gz')
    phys=load(d.out/'physical.json')
    must(digest(spef)==phys['hashes']['timing/'+spef.name],'SPEF hash')
    pvt=scenario['corner'].split('_',1)[1]
    liberty=HD/'lib'/(CELL+pvt+'.lib')
    caps=pins(pvt)
    raw=dict(networks(spef,driven))
    must(raw.keys()==driven.keys(),'network coverage')
    code={};parent={};all_rc={}
    deck=['ChipLab / '+d.name+' / ALU ripple network during addu 012a4021',
        f'.lib {LIB} {corner}', '.option scale=1u method=gear reltol=0.0001',
        f'.temp {temp}',f'VDD vdd 0 {vdd}']
    data={'resistors':0,'ground':0,'coupled':0,'quiet':0,'loads':0,'drivers':len(driven),'portCount':len(expected),'mos':0}
    for net,(terms,gnd,cs,rs) in raw.items():
        must(driven[net] in terms and set(terms)<=gnd.keys() and
             set(n for a,b,_ in rs for n in (a,b))==set(gnd),'routing '+net)
        for n in gnd:
            must(n not in code,'tied network')
            code[n]='r'+str(len(code));parent[code[n]]=net
        all_rc[net]=dict(driver=driven[net],terms=list(terms),nodes=list(gnd))
    inter=defaultdict(list)
    for net,(terms,gnd,cs,rs) in raw.items():
        for k,(role,full) in terms.items():
            if not full:
                must(role=='O','unexpected input')
                sink_ff=25.
            else:
                tag,pin=k.split(':')
                if tag in cells:
                    item=cells[tag]
                    must((role=='O')==(driven[net]==k) and item['pins'][pin]==net and full==CELL+item['master'],'pin '+k)
                    continue
                must(role=='I','unexpected driver')
                sink_ff=(caps[full,pin,True]+caps[full,pin,False])/2
            must(sink_ff>0,'outside load '+k)
            deck.append(f"Cp{data['loads']} {code[k]} 0 {sink_ff:.12g}f");data['loads']+=1
        for name,c in gnd.items():
            if c<=0:continue
            deck.append(f"Cg{data['ground']} {code[name]} 0 {c:.12g}f");data['ground']+=1
        for a,b,ohm in rs:
            must(ohm>0,'nonpositive resistance')
            deck.append(f"R{data['resistors']} {code[a]} {code[b]} {ohm:.12g}");data['resistors']+=1
        for l,r,c in cs:
            if c<=0:continue
            must((l in gnd)!=(r in gnd),'coupling coordinates')
            if l in code and r in code:
                inter[tuple(sorted([l,r]))].append((c,net))
            else:
                line=code[l] if l in code else code[r]
                deck.append(f"Cq{data['quiet']} {line} 0 {c:.12g}f");data['quiet']+=1
    for (l,r),twice in inter.items():
        must(len(twice)==2 and twice[0][0]==twice[1][0] and twice[0][1]!=twice[1][1],'reciprocal coupling')
        deck.append(f"Cc{data['coupled']} {code[l]} {code[r]} {twice[0][0]:.12g}f");data['coupled']+=1
    transitions=[]
    for i,(pin,wave) in enumerate(sorted(scenario['inputs'].items())):
        tag,p=pin.split(':')
        vals=case['signals'][cells[tag]['pins'][p]]
        must(wave[0]==[0,vals[0]] and wave[-1][1]==vals[-1] and pin not in code,'input '+pin)
        node=code[pin]='b'+str(i)
        pts=[f'0 {vdd*vals[0]}']
        for (old,a),(t,b) in zip(wave,wave[1:]):
            must(t>=old+RAMP and a!=b and b in (0,1),'ambiguous input ramp '+pin)
            pts.extend([f'{t-RAMP//2}p {vdd*a}',f'{t+RAMP//2}p {vdd*b}'])
            transitions.append(t)
        deck.append(f'Vb{i} {node} 0 '+('PWL('+' '.join(pts)+')' if len(pts)>1 else str(vdd*vals[0])))
    mapping={};view={};all_nodes=set(code.values())
    for j,(name,a) in enumerate(sorted(cells.items())):
        master=a['master'];ref=origin['masters'][master];m=local[master]
        wires={}
        for pos,n in enumerate(m.nodes):
            if n in POWER:wires[n]=['0','vdd'][POWER[n]]
            elif n in m.pins:
                k=name+':'+n;wires[n]=code[k]
                if n in m.input:must((k in expected)==(a['pins'][n] not in driven),'unspecified input')
            else:wires[n]=f'u{j}z{pos}';all_nodes.add(wires[n])
        mapping[name]=wires
        view[name]=dict(master=master,nodes=[wires[n] for n in ref['nodes']],magic=a['magic'],bit=a['bit'])
        deck.append('* '+name+'  '+a['magic']+'  .spice line '+str(a['reference']))
        for line,t in zip(m.source.splitlines()[1:-1],m.mos,strict=True):
            ident,*v=line.split();must(t.ident==ident,'instance')
            deck.append(' '.join([f'X{j}_{ident}',*[wires[z] for z in v[:4]],*v[4:]]))
            data['mos']+=1
    signals=sorted(all_nodes)
    for off in range(0,len(signals),10):deck.append('.save '+' '.join('v('+v+')' for v in signals[off:off+10]))
    stop=int(max(transitions)+{'tt':20000,'ss':36000,'ff':14000}[corner])
    deck.extend([f'.tran 10p {stop}p 0 10p','.end'])
    meta=dict(**data,signals=len(signals),cells=len(cells),corner=corner,rc=rc,vdd=vdd,temp=temp,first=min(transitions),
        last=max(transitions),events=len(transitions),ramp=RAMP,stop=stop,spef=digest(spef),liberty=digest(liberty),
        sdf=scenario['Sha256'],program=case['program'],op=case['op'],clock=case['clock'],submitted=case['submitted'])
    return dict(nodes=code,owners=parent,networks=all_rc,signals=signals,stop=stop,meta=meta,mapping=mapping,
                view=view),'\n'.join(deck)+'\n'

def crossings(time,w,vdd):
    half=vdd*.5
    ix=np.flatnonzero((w[:-1]<half)!=(w[1:]<half))
    return [[round(float(time[i]+(time[i+1]-time[i])*(half-w[i])/(w[i+1]-w[i])),5),int(w[i+1]>half)] for i in ix]

def measure(d,corner,design,bindings,time,waves):
    case,origin,local,cells,driven,expected=design
    meta=bindings['meta'];vdd=meta['vdd'];scenario=case['events'][corner]
    mapping=bindings['mapping']
    ss=defaultdict(int)
    weak=0;floating=0;weakOutside=0;hr=math.inf;lo=-math.inf
    results={};excluded=[];failure=[]
    def compare(node,t,v,tag):
        nonlocal hr,lo
        val=waves[node][t];ss[tag]+=1
        if v==1:hr=min(hr,float(val))
        elif v==0:lo=max(lo,float(val))
        else:raise ValueError('indeterminate '+str(node))
        if abs(val-v*vdd)>.2*vdd:failure.append((node,tag,v,val))
    for epoch,t in [(0,0),(1,-1)]:
        for point,net in bindings['owners'].items():
            compare(point,t,case['signals'][net][epoch],'rc')
        for name,a in cells.items():
            m=local[a['master']];pins=a['pins']
            values=solve(m,{pin:case['signals'][pins[pin]][epoch] for pin in m.input})
            strong=full_strength(m,values)
            for o in m.output:must(values[o]==case['signals'][pins[o]][epoch],'static solve vs routed '+name)
            for label,node in mapping[name].items():
                if label in POWER:continue
                expected=values[label]
                if label in m.input:tag='boundary' if node.startswith('b') else 'input'
                elif label in m.output:tag='output'
                elif label in m.gates:tag='gate'
                elif expected<0:
                    excluded.append([name,label,epoch,'floating',float(waves[node][t])]);floating+=1;continue
                elif label not in strong:
                    val=float(waves[node][t])
                    excluded.append([name,label,epoch,'pass',val])
                    weak+=1;weakOutside+=int(abs(val-vdd*expected)>.2*vdd);continue
                else:tag='strong'
                compare(node,t,expected,tag)
    must(not failure,'settled rail disagreement '+str(failure[:8]))
    for net,tag in driven.items():
        pt=bindings['nodes'][tag];w=waves[pt]
        edges=crossings(time,w,vdd)
        initial,end=case['signals'][net]
        must((edges[-1][1] if edges else initial)==end,'last crossing '+net)
        digital=scenario['digital'][net][1:]
        results[net]=dict(tag=tag,node=pt,initial=initial,final=end,analog=edges,digital=digital)
    watch={k:results[v['net']] for k,v in case['watches'].items()}
    summary=dict(samples=dict(ss),floatingExcluded=floating,passLimited=weak,passOutsideRails=weakOutside,
                 maxLow=lo,minHigh=hr,wrong=0,edges=[],differentCounts=sum(len(v['analog'])!=len(v['digital']) for v in results.values()),
                 latest=max((k[0] for r in results.values() for k in r['analog']),default=0),
                 totalAnalog=sum(len(v['analog']) for v in results.values()),totalDigital=sum(len(v['digital']) for v in results.values()))
    return dict(nets=results,watched=watch,excluded=excluded,summary=summary)

def encode(d,corner,design,bindings,time,waves,measured,experiment=''):
    case=design[0];meta=bindings['meta']
    names=sorted(waves)
    ids={k:i for i,k in enumerate(names)}|{'0':-1,'vdd':-2}
    lib=load(ASIC/'runs/library/cells.json')['masters']
    chips={}
    for name,a in bindings['view'].items():
        m=a['master'];order=lib[m]['nodes']
        chips[name]=dict(master=m,pins={k:ids[n] for k,n in zip(order,a['nodes'],strict=True)})
    sources={k:ids[bindings['nodes'][k]] for k in case['events'][corner]['inputs']}
    block=dict(**meta,experiment=experiment,watches={label:z['net'] for label,z in case['watches'].items()},origin=case['origin'],delay=case['delay'],
        outputs=measured['nets'],inputs=case['events'][corner]['inputs'],cellsByBit={k:v['bit'] for k,v in bindings['view'].items()},
        windows=measured['summary']['differentCounts'],totalDigital=measured['summary']['totalDigital'],totalAnalog=measured['summary']['totalAnalog'])
    header=dict(schema=1,key=d.key,top=d.name,gds=case['gds'],atlas=case['atlas'],measure='ps',stepV=.0001,
        nsamples=len(time),vdd=meta['vdd'],temp=meta['temp'],corner=corner,rc=meta['rc'],load=0,ramp=RAMP,
        chips=chips,ports=sources,labels=names,source=[],summary=measured['summary'],slice=block)
    dest=DIES/(d.key+'.'+corner+('.'+experiment if experiment else '')+'.slice.gz')
    data=json.dumps(header,sort_keys=True,separators=(',',':')).encode()
    with dest.open('wb') as raw,gzip.GzipFile(fileobj=raw,mode='wb',compresslevel=4,mtime=0) as f:
        f.write(b'CLPEX001'+struct.pack('<I',len(data))+data)
        f.write(time.astype('<f8').tobytes())
        for n in names:
            v=np.rint(waves[n]*10000)
            must(v.min()>=-32768 and v.max()<32768,'sample out of range')
            f.write(v.astype('<i2').tobytes())
        f.write(b'PEND')
    return dest

def run(key,corners,again=False,build=False):
    d=Design(key);design=probed(d);case=design[0]
    for corner in corners:
        work=BASE/'alu_pex'/key/corner
        out=d.out/'slice'/corner
        for folder in (work,out):folder.mkdir(exist_ok=True,parents=True)
        bindings,deck=connect(d,corner,design)
        save(out/'bindings.json',bindings,None)
        meta=bindings['meta']
        circuit=work/'slice.cir';log=work/'analysis.log';raw=work/'transient.raw'
        print('Extracted',key,corner,meta['cells'],'cells',meta['mos'],'MOS',meta['resistors'],'R',meta['coupled'],'mutual C',meta['loads'],'outside sink loads',flush=True)
        if build and not again:
            circuit.write_text(deck);continue
        if again:
            must(circuit.read_text()==deck and log.exists() and raw.exists(),'not the original deck')
            previous=out/'verified.json'
            elapsed=load(previous).get('elapsed') if previous.exists() and load(previous)['raw']==digest(raw) else None
        else:
            circuit.write_text(deck)
            elapsed=cmd(['ngspice','-n','-b','-r',raw.name,circuit.name],work,log.name)
        must(not re.search(r'^(?:Error|Fatal|doAnalyses|run simulation\(s\) aborted)',log.read_text(),re.I|re.M),'ngspice error')
        time,waves=read_binary(raw,bindings['signals'],meta['stop'])
        measured=measure(d,corner,design,bindings,time,waves)
        save(out/'readings.json',measured)
        index=encode(d,corner,design,bindings,time,waves,measured)
        for p in (circuit,log):shutil.copyfile(p,out/p.name)
        policy='120 ps linear ramps centered on SDF arrivals at the ALU-adder input pins. Actual extracted MOS and internal OpenRCX networks. Mutual caps within the slice. Outside neighbours quiet. Outside sink load = mean rise/fall Liberty pin C, supply rails ideal. No internal drives or full-die analog claim.'
        report=dict(**meta,atlas=case['atlas'],gds=case['gds'],delay=case['delay'],origin=case['origin'],samples=len(time),
             result='PASS',key=key,trace=digest(index),input=digest(out.parent/'stimulus.json'),raw=digest(raw),
             summary=measured['summary'],policy=policy,source={n:digest(Path(__file__).with_name(n)) for n in
               ['addu_spice.py','extracted_spice.py','magic_trace.py','rc_spice.py','channels.py','sky_cells.py']},
             files={n:digest(out/n) for n in ['slice.cir','bindings.json','analysis.log','readings.json']},
             library=digest(LIB),elapsed=elapsed)
        save(out/'verified.json',report)
        summary=report['summary']
        print('PASS',key,corner,elapsed,'s',len(time),'samples',summary['totalAnalog'],'MOS /',summary['totalDigital'],'SDF crossings',
            {k:measured['watched'][k]['analog'] for k in ('C1','C16','C31','S31')},flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('ids',nargs='+',choices=['cpu','pipe']+SYSTEM_IDS+SOC_IDS)
    ap.add_argument('--corners',nargs='+',choices=CORNERS,default=list(CORNERS));ap.add_argument('--rescore',action='store_true')
    ap.add_argument('--deck-only',action='store_true')
    a=ap.parse_args()
    for key in a.ids:run(key,a.corners,a.rescore,a.deck_only)
