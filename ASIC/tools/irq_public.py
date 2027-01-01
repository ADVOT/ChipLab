"""Bind edge-accurate, serial-input interrupt logs to packaged die data."""
from foundation import *
import gzip,re,argparse
EV=ASIC.parent/'Native'/'Evidence'
SINGLE=('mx1','corex')
WORDS=[0x3408fc03,0x40886000,0x3408fc01,0x40886000,0x401b7000,0x42000018,0x24101111]
ADDR=[0x3000,0x3004,0x3008,0x300c,0xbfc00400,0xbfc00404,0x3010]
def need(ok,label):
    if not ok:raise ValueError('EXL bench: '+str(label))
def report(d,v):
    path=d.out/'irq-return';t=path/(v+'.json')
    r=load(t);prior=v=='rtl-r4'
    net=d.rtl if v=='rtl' else d.out/(v+'.v')
    if prior:
        with gzip.open(path/'rtl-r4.v.gz','rb') as f:h=hashlib.sha256(f.read()).hexdigest()
    else:h=digest(net)
    need(r['result']==('COUNTEREXAMPLE'if prior else'PASS') and r['key']==d.key and r['net']==h and
        r['bench']==digest(ASIC/'benches/irq_return.sv') and r['script']==digest(Path(__file__).with_name('irq_return.py'))
        and r['view']==v.split('-')[0],v)
    need(set(r['files'])=={'actual.log','build.log','exercise.sv'},'report files')
    for n,h in r['files'].items():need(digest(path/(v+'-'+n))==h,n)
    for n,h in r['libraries'].items():need(digest(n)==h,n)
    text=(path/(v+'-actual.log')).read_text()
    rows=[]
    for line in text.splitlines():
        if re.match(r'^\d',line):
            a,b,*fields=line.split()
            need(len(fields)==6,'column count')
            rows.append([int(a),int(b)]+[int(s,16)for s in fields])
    if prior:
        need('IRQ_RETURN_EPC expected 00003010, got 00000000'in text and len(rows)==5 and
            rows[-1][4:]==[1,27,0,0],'negative old version')
    else:need('PASS IRQ_RETURN scenarios=4 commits=28'in text and len(rows)==28,'pass marker')
    for n,(scenario,edge,ip,word,we,rd,value,irq) in enumerate(rows):
        j=n%7
        need(scenario==n//7 and (ip,word,irq)==(ADDR[j],WORDS[j],int(j==3)) and (j==0 or edge>rows[n-1][1]),(n,ip))
        if j in (0,2,4,6):
            need((we,rd,value)==(1,*{0:(8,0xfc03),2:(8,0xfc01),4:(27,0 if prior else 0x3010),6:(16,0x1111)}[j]),'GPR')
        else:need(not we,'no write')
    return rows,digest(t)
def pack(d,preview=False):
    k=d.key;allrows=None;old=None;files={}
    for v in (['rtl','mapped']if preview else ['rtl','mapped','routed']):
        rows,files[v]=report(d,v)
        if allrows is not None:need(rows==allrows,'view mismatch '+v)
        allrows=rows
    if k in SINGLE:
        old,files['rtl-r4']=report(d,'rtl-r4')
        need(old[:4]==rows[:4] and old[4][:6]==rows[4][:6],'old and new boundary')
    return dict(key=k,gds=None if preview else load(d.out/'geometry.json')['gds'],
        records=allrows,prior=old,bench=digest(ASIC/'benches/irq_return.sv'),tools=digest(__file__),reports=files)
def record(d):
    if d.key in SINGLE:
        f=BASE/'before/ASIC/src'/d.key/d.rtl.name
        archive=d.out/'irq-return/rtl-r4.v.gz'
        if not archive.exists():archive.write_bytes(gzip.compress(f.read_bytes(),compresslevel=7,mtime=0))
    q=pack(d);save(EV/(d.key+'.exception.json'),q,indent=None)
    print('Published',d.key,len(q['records']),'commits per view',list(q['reports']))
def verify(d,g,add):
    data=pack(d)
    need(data==load(EV/(d.key+'.exception.json')) and data['gds']==g['gds'],'stale evidence')
    add('中断返回','串行引脚装载，4 种 IP7 时序，分别在 RTL、映射和布线后检查 28 次提交，均从 0x3010 恢复。'+
        ('保留修复前 EPC 为 0 的反例。'if data['prior']else'流水线按真实 WB 周期核对。'))
if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('keys',nargs='+',choices=SYSTEM_IDS+SOC_IDS)
    for k in p.parse_args().keys:record(Design(k))
