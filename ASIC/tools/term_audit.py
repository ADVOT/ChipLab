"""Verify terminal ammeters from the binary ngspice data and GDS/Magic inputs.

No result is inferred from transistor threshold or from the digital on/off
mask. The current of a zero-volt branch follows the SPICE sign convention.
"""
import csv,io,json,math,re,zipfile
from itertools import chain


def residual(reference, observed):
    """Maximum absolute error at both integrators' own time points."""
    tx,x=reference
    ty,y=observed
    peak=0.
    j=0
    pairs=[(values,y[channel]) for channel,values in x.items()]
    for i,p in enumerate(tx):
        if not ty[0]<=p<=ty[-1]: continue
        while j+2<len(ty) and ty[j+1]<p:j+=1
        f=(p-ty[j])/(ty[j+1]-ty[j])
        peak=max(peak,max(abs(a[i]-(b[j]+f*(b[j+1]-b[j]))) for a,b in pairs))
    return peak


def ordered(values):
    # Match IEEE left-to-right additions in the exported .NET samples.
    # CPython 3.12+ sum() can differ in the last bits through compensation.
    value=0.
    for v in values:value+=v
    return value


def ammeters(root,trial,item,where,lookup,raw_table,sha,ok):
    # Bind both archives before examining any calculated values.
    with zipfile.ZipFile(root/item['archive']) as z,zipfile.ZipFile(root/trial['archive']) as original:
        ok(sorted(z.namelist())==['analysis.log','baseline.zip','device.csv','taps.json','terminals.cir','terminals.raw'],'probe archive contents')
        with zipfile.ZipFile(io.BytesIO(z.read('baseline.zip'))) as base:
            ok(sorted(base.namelist())==sorted(original.namelist()) and
               all(base.read(k)==original.read(k) for k in original.namelist()),'ammeters use another baseline')
        doc=json.loads(z.read('taps.json'));meta=json.loads(original.read('source.json'))
        initial=original.read('local.cir');deck=z.read('terminals.cir')
        ok(sha(initial)==trial['Hash']==doc['source']==item['source'] and sha(deck)==item['Hash']==doc['Hash'],'probe SHA')
        ok((doc['Gds'],doc['pre'],doc['corner'],doc['Driver'],doc['Vdd'])==
           (meta['gds'],meta['rawZeroPs'],meta['corner'],meta['Driver'],meta['Vdd']),'probe conditions')
        log=z.read('analysis.log')
        ok(b'active PDK include tree' in log and not re.search(rb'(?im)^(Error|Fatal|doAnalyses|run simulation\(s\) aborted)',log),'probe run status')
        old_raw=original.read('ngspice.raw');new_raw=z.read('terminals.raw')
        rows=list(csv.reader(io.StringIO(z.read('device.csv').decode('ascii'))))
    index,m,nets,ex,_,_=where[meta['cell']]
    labels=m['nodes'];vdd=meta['Vdd']
    source={stmt['line']:stmt for device in ex['devices'] for stmt in device['names']}
    order=sorted(source)
    records=[]
    for j,l in enumerate(order):
        statement=source[l];pins=statement['text'].split()[1:5]
        records.append(dict(Slot=j,Line=l,Name=statement['id'],Nodes=[ex['nodes'].index(p) for p in pins]))
    ok(doc['probes']==records and len(order)==item['devices']==len(m['mos']),'named DGSB taps')
    # Rebuild the entire measured deck. Every R, C, PWL, model, and analysis
    # option in the independently validated unmetered run must be unchanged.
    defined=['i(vdd)']+['i(v'+str(labels.index(name))+')' for name in m['input']]
    expect=[]
    for line in initial.decode('ascii').split('\n'):
        if line.startswith('X'):
            parts=line.split();number=parts[0][1:]
            for n,terminal in enumerate('dgsb',1):
                symbol=terminal+number
                expect.append('V'+symbol+' '+parts[n]+' p'+symbol+' 0')
                parts[n]='p'+symbol;defined.append('i(v'+symbol+')')
            line=' '.join(parts)
        if line.startswith('.tran '):
            expect.extend('.save '+' '.join(defined[n:n+10]) for n in range(0,len(defined),10))
        expect.append(line)
    ok(deck==('\n'.join(expect)).encode('ascii'),'voltage source orientation or altered baseline')
    volts=set(re.findall(r'v\(n\d+\)',initial.decode('ascii')))
    first=raw_table(old_raw,meta,volts)
    ts,signals=raw_table(new_raw,meta,volts.union(defined))
    count=len(ts)
    ok(count==doc['timePoints']==item['Count'] and (ts[0],ts[-1])==(doc['fromPs'],doc['untilPs']),'meter sampling grid')
    second=ts,{k:signals[k] for k in volts}
    err=max(residual(first,second),residual(second,first))
    raw={l:[signals['i(v'+ch+str(j)+')'] for ch in 'dgsb'] for j,l in enumerate(order)}
    root_pin=labels.index(m['output'][0])
    maxima=0.;kcl=0.
    nodes={pin:[] for pin,name in enumerate(labels) if name not in ('VGND','VPB','VNB') and pin!=root_pin}
    for name in m['input']:
        pin=labels.index(name);nodes[pin].append(signals['i(v'+str(pin)+')'])
    rail=labels.index('VPWR');nodes[rail].append(signals['i(vdd)'])
    for l,rec in zip(order,records):
        values=raw[l]
        maxima=max(maxima,max(map(abs,chain.from_iterable(values))))
        kcl=max(kcl,max(abs(ordered(row)) for row in zip(*values)))
        ok(all(abs(math.fsum(row))<=1e-11 for row in zip(*values)),'compensated device KCL')
        for pin,col in zip(rec['Nodes'],values):
            if labels[pin]=='VPB':pin=rail
            if pin in nodes:nodes[pin].append(col)
    other=max(abs(ordered(row)) for wires in nodes.values() for row in zip(*wires))
    ok(all(abs(math.fsum(row))<=1e-11 for wires in nodes.values() for row in zip(*wires)),'compensated node KCL')
    def close(x,y,tol=1e-21):return math.isclose(x,y,rel_tol=1e-11,abs_tol=tol)
    for key,val,tol in [('PeakAmp',maxima,1e-18),('DeviceResidual',kcl,1e-21),('NodeResidual',other,1e-21),('MaxPerturbation',err,2e-15)]:
        ok(close(doc[key],val,tol) and close(item[key],val,tol),'independent '+key)
    ok(doc['Stable'] and doc['AllowedDrop']==.0005 and doc['AllowedKcl']==1e-11 and
       max(kcl,other)<=1e-11 and err<=.0005 and maxima>0,'perturbation or KCL limits')
    # GDS records have a definite orientation. The Magic source-drain order
    # may differ, even for members of the same parallel equivalence class.
    origin=1+sum(len(lookup[j][1]['mos']) for j in range(index))
    ok(len(doc['groups'])==len(m['mos']) and doc['selected']==item['selected'],'selection')
    oriented={}
    for j,mos in enumerate(m['mos']):
        lines=sorted({v['line'] for v in ex['devices'][j]['names']})
        pins=[mos[k] for k in ('drain','gate','source','bulk')]
        ok(doc['groups'][j]==dict(DeviceId=origin+j,Lines=lines,Tags=pins),'GDS to Magic group')
        columns=[[] for _ in pins]
        for l in lines:
            rawpins=records[order.index(l)]['Nodes']
            perm=[0,1,2,3] if rawpins==pins else [2,1,0,3]
            ok([rawpins[q] for q in perm]==pins,'invalid source-drain pairing')
            for k,r in enumerate(perm):columns[k].append(raw[l][r])
        oriented[origin+j]=[list(map(ordered,zip(*series))) for series in columns]
    choose=max(oriented,key=lambda dev:(len(doc['groups'][dev-origin]['Lines'])==1,max(map(abs,oriented[dev][0]))))
    ok(choose==doc['selected'],'representative channel selection')
    supply=[-v for v in signals['i(vdd)']]
    energy=[0.]
    for n in range(1,count):
        energy.append(energy[-1]+(ts[n]-ts[n-1])*(supply[n-1]+supply[n])*vdd*500.)
    ok(close(energy[-1],doc['endingFj'],1e-10) and close(energy[-1],item['energy'],1e-10),'supply integral')
    def voltage(pin):
        if labels[pin] in ('VGND','VNB'):return [0.]*count
        if labels[pin] in ('VPWR','VPB'):return [vdd]*count
        return signals['v(n'+str(pin)+')']
    cols=[ts]+[voltage(k) for k in doc['groups'][choose-origin]['Tags']]+oriented[choose]+[supply,energy]
    ok(rows.pop(0)=='t_ps,D_V,G_V,S_V,B_V,Id_A,Ig_A,Is_A,Ib_A,supply_A,energy_fJ'.split(',') and len(rows)==count,'device CSV layout')
    for row,actual in zip(rows,zip(*cols)):
        values=tuple(map(float,row))
        ok(len(values)==11 and values[:-1]==actual[:-1] and close(values[-1],actual[-1],1e-10),'CSV terminal value, sign or integral')
    return count,len(order),err,kcl,other
