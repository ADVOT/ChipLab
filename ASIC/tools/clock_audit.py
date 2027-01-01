"""Bind STA to actual per-corner clocks and propagated insertion delays.

In stock LibreLane 3.1.1 corner.tcl the is_propagated branch of the optional
clock.rpt header writes the is_virtual display variable. Preserve the tool's
unedited reports. Require the actual SDC, live unpropagated-clock query, timing
paths, clock endpoints and numerical latencies to agree independently.
"""
from foundation import *
from deep_lvs import state_for
import argparse,re
PHYSICAL={**dict.fromkeys(['basics','adder','alu'],''),**dict.fromkeys(['grf','cache'],'-drive'),
          **dict.fromkeys(['cpu','pipe','bank'],'-eco'),'corex':'-rev3','pipex':'-rev2'}
def audit(d,run=None):
    meta=load(d.out/'physical.json')
    if run is None:run=Path('/work/chiplab'+PHYSICAL.get(d.key,''))/d.key/'runs'/meta['physical']
    if run.name!=meta['physical']:raise ValueError('wrong route run')
    sta=state_for(run,'openroad-stapostpnr').parent
    out=d.out/'reports'/'clocks';out.mkdir(exist_ok=True)
    if digest(sta/'summary.rpt')!=meta['hashes']['reports/sta-9.rpt']:raise ValueError('different STA run')
    isseq=load(d.out/'synthesis.json')['storage']>0
    data={}
    for key in meta['timing']:
        p=sta/key;files={}
        for name in ['clock.rpt','unpropagated.rpt','resolved.sdc']:
            v=p/name
            placed=out/(key+'.'+name)
            if not placed.exists() or digest(placed)!=digest(v):shutil.copyfile(v,placed)
            files[name]=digest(placed)
        s=(p/'resolved.sdc').read_text();r=(p/'clock.rpt').read_text()
        t=(p/'unpropagated.rpt').read_text().split()
        c=re.findall(r'^create_clock -name CLCLK -period (\S+)([^\n]*)',s,re.M)
        if len(c)!=1 or float(c[0][0])!=meta['period']:raise ValueError(key+' clock')
        if ('[get_ports {clk}]' in c[0][1])!=isseq:raise ValueError('clock port '+key)
        if re.search(r'^set_(?:false_path|multicycle_path|disable_timing)\b',s,re.M):raise ValueError('timing exemption')
        flag='set_propagated_clock [get_clocks {CLCLK}]' in s
        if isseq!=(t==[]) or isseq!=flag or not isseq and t!=['CLCLK']:
            raise ValueError(key+' inconsistent propagation')
        wrong=False;lo=hi=None;paths={}
        if isseq:
            if not re.search(r'^Sources: clk *$',r,re.M):raise ValueError('missing clock source')
            wrong='Virtual: yes' in r or 'Propagated: no' in r
            for period in ('min','max'):
                x=(p/(period+'.rpt')).read_text()
                paths[period]=x.count('clock network delay (propagated)')
                if paths[period]==0 or 'clock network delay (ideal)' in x:raise ValueError('unexpected ideal clock '+key)
                if 'slack (VIOLATED)' in x:raise ValueError(key+' negative path')
            m=re.search(r'rise -> rise.*?\n\s*([-+0-9.]+)\s+([-+0-9.]+) latency\n',r,re.S)
            if not m:raise ValueError('no latency range '+key)
            lo,hi=map(float,m.groups())
            if lo<=0 or hi<lo:raise ValueError('clock latency '+key)
        data[key]=dict(physicalPort=isseq,propagated=flag,riseMinNs=lo,riseMaxNs=hi,propagatedSegments=paths,files=files,
                       inconsistentStockReportHeader=wrong)
    if len(data)!=9:raise ValueError('incomplete corners')
    result=dict(design=d.name,gds=meta['gds'],period=meta['period'],result='PASS',clock='clk' if isseq else 'virtual',
        method='Check SDC, unpropagated clock query, endpoint latency and paths in the actual signoff run. The raw clock.rpt header is retained, including any display error.',
        corners=data)
    save(d.out/'clock-audit.json',result)
    print('PASS',d.name,result['clock'],'9 corners','inconsistent display headers',sum(v['inconsistentStockReportHeader'] for v in data.values()),flush=True)
if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='+')
    ap.add_argument('--here',action='store_true')
    args=ap.parse_args()
    for key in args.keys:
        d=Design(key)
        audit(d,d.root/'runs'/load(d.out/'physical.json')['physical'] if args.here else None)
