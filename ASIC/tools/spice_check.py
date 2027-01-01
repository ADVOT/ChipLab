"""Run independent SKY130 ngspice transient checks on cell masters and a routed logic slice."""
from channels import *
from bisect import bisect_left
import argparse

def deck(masters,corner='tt',vdd=1.8,temp=25):
    db=library()
    work=BASE/'spice'/corner
    out=ASIC/'runs'/'spice'/corner
    work.mkdir(parents=True,exist_ok=True);out.mkdir(parents=True,exist_ok=True)
    lines=['ChipLab / SKY130 HD local device checks',
        f'.lib {PDK}/libs.tech/ngspice/sky130.lib.spice {corner}',
        '.option scale=1u method=gear reltol=1e-4', f'.temp {temp}',f'VDD vdd 0 {vdd}']
    supply={'VPWR':'vdd','VGND':'0','VPB':'vdd','VNB':'0'}
    jobs=[]
    probes={}
    drivers={}
    period=5
    def check(node,idx,value,kind,group):
        if node not in probes:probes[node]=len(probes)+1
        jobs.append((node,idx,value,kind,group))
    refs=set()
    def attach(m,instance,signals):
        refs.add(m.name)
        lines.append('X'+instance+' '+' '.join((supply|signals)[p] for p in m.pins)+' '+CELL+m.name)
    # Explicit low/high/hold order. Prepare each possible Q by a preceding edge,
    # then verify both data values with clock low and high, including async clear.
    for name in masters:
        m=db[name]
        if not m.input and not m.output:continue
        if not m.output:continue
        seq=[]
        if m.seq:
            for prior,data,reset in product((0,1),(0,1),([1,0] if 'RESET_B' in m.input else [1])):
                for clk,d,r,want in [(0,prior,1,None),(1,prior,1,prior),(0,prior,1,prior),(0,data,reset,prior*reset),
                        (1,data,reset,data*reset),(1,1-data,reset,data*reset),(0,1-data,reset,data*reset)]:
                    v={'D':d,'CLK':clk,'RESET_B':r}
                    seq.append(({pin:v[pin] for pin in m.input},want))
        else:
            for bits in product((0,1),repeat=len(m.input)):
                seq.append((dict(zip(m.input,bits)),None))
        wires={p:(name+'_'+p).lower() for p in m.input+m.output}
        for pin in m.input:drivers[wires[pin]]=[row[0][pin] for row in seq]
        for pin in m.output:lines.append('C'+wires[pin]+' '+wires[pin]+' 0 8f')
        attach(m,name,wires)
        for index,(v,held) in enumerate(seq):
            if m.seq and held is None:continue
            state=solve(m,v,held)
            for pin in m.output:check(wires[pin],index,state[pin],'pin',name)
            for pin in m.gates:
                if pin not in m.pins:check('x'+name+'.'+pin,index,state[pin],'internal-gate',name)
    # Actual mapped basic network, including the two XORs and its carry gates.
    instances=list(netlist(ASIC/'runs/basics/mapped.v'))
    if len(instances)!=14:raise ValueError('unexpected full-adder test structure')
    for master,tag,pins in instances:attach(db[master],'fa'+tag,{k:'fa_'+v for k,v in pins.items()})
    for key in ('sum','cout','q','sel_ab','buf_a','inv_a','and_ab','or_ab','nor_ab','nand_ab','xor_ab'):
        lines.append(f'Cfa_{key} fa_{key} 0 8f')
    seq=[]
    for a,b,c in product((0,1),repeat=3):
        row=dict(a=a,b=b,cin=c,clk=0,en=1,rst=0)
        for clk in (0,1,0):
            i=len(seq)
            seq.append(row|{'clk':clk})
            check('fa_sum',i,(a+b+c)&1,'full-adder','basics')
            check('fa_cout',i,(a+b+c)>>1,'full-adder','basics')
            if clk:check('fa_q',i,(a+b+c)&1,'FF-capture','basics')
    for pin in seq[0]:drivers['fa_'+pin]=[v[pin] for v in seq]
    for name,vector in drivers.items():
        points=[f'0 {vdd*vector[0]}']
        for j in range(1,len(vector)):
            if vector[j]!=vector[j-1]:
                points.extend([f'{j*period}n {vdd*vector[j-1]}',f'{j*period+.12}n {vdd*vector[j]}'])
        lines.append('V'+name+' '+name+' 0 PWL('+' '.join(points)+')')
    for ref in sorted(refs):lines.append(db[ref].source)
    stop=max(len(v) for v in drivers.values())*period
    lines.extend([f'.tran 50p {stop}n', '.control','set wr_singlescale','set wr_vecnames','run',
        'wrdata samples.tsv '+' '.join('v('+v+')' for v in probes),
        'quit','.endc','.end'])
    p=work/'bench.cir'
    p.write_text('\n'.join(lines)+'\n')
    rpt=work/'analysis.log'
    elapsed=cmd(['ngspice','-b','bench.cir'],work,rpt.name)
    if re.search(r'^(?:Error|Fatal|doAnalyses|run simulation\(s\) aborted)',rpt.read_text(),re.I|re.M):
        raise ValueError(f'failed transient, see {rpt}')
    import numpy as np
    data=np.loadtxt(work/'samples.tsv',skiprows=1)
    if data.shape[1]!=len(probes)+1 or data[-1,0]<stop*1e-9*.999:raise ValueError('short output')
    results=[]
    wrong=[]
    for node,i,value,kind,group in jobs:
        seconds=(i+.88)*period*1e-9
        measured=float(data[bisect_left(data[:,0],seconds),probes[node]])
        ok=measured>.8*vdd if value else measured<.2*vdd
        row=[group,kind,node,i,round(seconds*1e9,3),value,measured,ok]
        results.append(row)
        if not ok:wrong.append(row)
    with (out/'samples.csv').open('w') as w:
        w.write('cell,kind,node,step,time_ns,logic,voltage_V,pass\n')
        for row in results:w.write(','.join(map(str,row))+'\n')
    stats={'result':'FAIL' if wrong else 'PASS','corner':corner,'temp_C':temp,'vdd':vdd,
        'maxLow':max(q[6] for q in results if not q[5]),'minHigh':min(q[6] for q in results if q[5]),
        'cells':sorted(refs),'measurements':len(results),'checks':dict(Counter(a[1] for a in results)),'violations':len(wrong),
        'spice_sha256':digest(SPICE),'deck_sha256':digest(p),'elapsed':elapsed,
        'policy':'8 fF output load, 120 ps input ramp, settled 20%/80% bounds, no extracted interconnect'}
    save(out/'summary.json',stats)
    for f in [p,rpt]:shutil.copyfile(f,out/f.name)
    print(corner,stats['result'],stats['measurements'],stats['checks'],len(wrong),'failures',flush=True)
    if wrong:raise ValueError(wrong[:3])

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('--corners',nargs='+',default=['tt'])
    args=ap.parse_args()
    for c in args.corners:
        deck(used(),c,*{'tt':(1.80,25),'ss':(1.60,100),'ff':(1.95,-40)}[c])
