"""Require the app to replay the same exact four external stimuli and edges."""
from irq_public import *
def check(d,g,add):
    verify(d,g,add)
    bench=load(EV/(d.key+'.exception.json'))
    q=load(EV/(d.key+'.exception-check.json'))
    need(q['views']==bench['reports'] and q['key']==d.key and q['atlas']==g['atlasSha'] and
         q['gds']==g['gds'] and q['result']=='PASS' and q['rewind']==28 and q['probes']>0,'desktop stamp')
    single=d.key in SINGLE
    need(len(q['paths'])==len(q['gates'])==(2 if single else 0) and all(v>0 for v in q['paths']),'path count')
    if single:
        j=load(d.out/'irq-mask.json')
        need(j['name']==q['inst'] and len(set(q['gates']))==2 and all(w.startswith(q['inst']+'.A ')and w.endswith('.G')for w in q['gates']),'gate landing')
    need(len(q['rows'])==4 and all(len(sub)==7 for sub in q['rows']),'trials')
    need(sum(v[-1]['Cycle']for v in q['rows'])==q['edges'],'cycles')
    for i,row in enumerate(sum(q['rows'],[])):
        t,c,pc,w,we,rd,y,irq=bench['records'][i]
        need((row['Cycle']-1,row['Pc'],row['Word'],row['Irq'])==(c,pc,w,irq) and
            (row['Gpr']>=0)==bool(we) and (not we or (row['Gpr'],row['Data'])==(rd,y)),'physical playback')
        if single:need(row['Output']==1-row['Input'] and row['Input']==(row['Operand'] if row['Select']else row['Exl'])and
                       row['Conducting']in (0,1),'electrodes')
        if irq:need(row['After']==0x3010 and row['Before']==0 and row['Exl']==single,'EPC')
    add('EPC 复演',f"独立前进 {q['edges']} 拍，逐个回溯 28 次提交。物理门值、引脚与状态共核对 {q['probes']:,} 次。"+
        ('改线后从 MUX 源漏追到两个 MOS 栅极，逐个核对新增通孔。'if single else'流水线在 WB 读取已更新的 EXL。'))
