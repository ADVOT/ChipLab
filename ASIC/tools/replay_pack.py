"""Make portable debugger cases from the signed-off digital test inputs.
No precomputed voltages, hidden RAM initialization or injected register state.
"""
from foundation import *
import gzip

ROOT=ASIC/'benches/stress'
EVIDENCE=ASIC.parent/'Native/Evidence'

def pack():
    suite=load(ROOT/'suite.json')
    verified=load(EVIDENCE/'stress.json')
    if verified['result']!='PASS' or digest(ROOT/'suite.json')!=verified['suite'] or digest(ROOT/'stress.hex')!=verified['stimulus']:
        raise ValueError('mismatched stimuli')
    if digest(ROOT/'cycles.hex')!=verified['timeline']:raise ValueError('timeline')
    items=[]
    with (ROOT/'stress.hex').open() as f:
        def row(n):
            words=[int(s,16) for s in f.readline().split()]
            if len(words)!=n:raise ValueError(('width',len(words),n))
            return words
        if row(1)!=[suite['programs']]:raise ValueError('case count')
        for label,timing in zip(suite['fixtures'],verified['traces'],strict=True):
            i,size,kern,wait,after,irq,busy,_,_,n,ex,rw=row(12)
            words=row(64);expected=[row(34) for _ in range(n)]
            traps=[row(5) for _ in range(ex)];mem=[row(5) for _ in range(rw)];ram=row(1024)
            regs=row(11);table=[row(3) for _ in range(8)]
            if (i,label['index'],n,ex,rw)!=(len(items),i,label['commits'],label['traps'],label['accesses']):
                raise ValueError('metadata')
            items.append(dict(Id=i,Name=label['name'],Wait=wait,After=after,IRQ=irq,Busy=busy,
                Main=words[:size],Kernel=words[32:32+kern],Clocks=timing,Commits=expected,
                Faults=traps,Requests=mem,FinalRAM=ram,FinalCP=regs,Entries=table))
        if f.read().strip():raise ValueError('unread input')
    body=json.dumps(items,separators=(',',':'),ensure_ascii=False).encode('utf8')
    path=EVIDENCE/'replays.gz'
    with path.open('wb') as s,gzip.GzipFile(fileobj=s,filename='',mode='wb',mtime=0) as stream:stream.write(body)
    save(EVIDENCE/'replays.json',dict(sha=digest(path),programs=len(items),source=digest(__file__),
        scenarios=digest(ROOT/'suite.json'),capture=digest(EVIDENCE/'stress.json'),seed=suite['seed']))
    print(path,len(items),path.stat().st_size,'bytes')
if __name__=='__main__':pack()
