"""Allow the offline desktop to locate every stage of a specific physical build."""
from foundation import *
import argparse

EV=ASIC.parent/'Native/Evidence'

def emit(k):
    d=Design(k);out=d.out
    report=EV/(k+'.validation.json')
    data=load(report);p=load(out/'physical.json');g=load(out/'geometry.json')
    wrapper=load(out/'probe/verified.json')
    preview=load(EV/(k+'.overview.json'))
    if not (data['status']==wrapper['result']==p['results']=='PASS' and
        data['gds']==wrapper['core']==g['gds']==p['gds']==preview['Gds'] and
        preview['Hash']==g['atlasSha']==data['atlas']==digest(EV.parent/'Silicon'/(k+'.die.gz')) and
        preview['Image']==digest(EV/(k+'.overview.png')) and data['key']==preview['key']==k and
        data['generation']==p['physical'] and data['mos']==g['pmos']+g['nmos']):
        raise ValueError('stale gallery '+k)
    files=[]
    def add(section,label,path,want=None):
        path=(out/path).resolve()
        entry=str(path.relative_to(ASIC.parent))
        h=digest(path)
        if want and h!=want:raise ValueError('wrong version '+entry)
        files.append(dict(group=section,label=label,relative=entry,bytes=path.stat().st_size,sha=h))
    top=d.name
    a='语言与逻辑'
    from contract_catalog import TASKS, TITLES
    add('功能性质','求解器实例与检查前提',EV/(k+'.contracts.json'),data['properties'])
    for task,_,_ in TASKS[k]:
        folder='contracts/'+task+'/'
        for name,what in [('harness.sv','独立模型'),('run.ys','命令'),('run.log','求解日志'),('proof.json','证据索引')]:
            add('功能性质',TITLES[task]+' · '+what,folder+name)
    if k in SYSTEM_IDS+SOC_IDS:
        add('中断返回','串行激励',ASIC/'benches/irq_return.sv')
        add('中断返回','三种网表记录',EV/(k+'.exception.json'))
        add('中断返回','沿前复演与回溯',EV/(k+'.exception-check.json'))
        for v in ['rtl','mapped','routed']:add('中断返回',v+' · IP7 记录','irq-return/'+v+'-actual.log')
    if k in ('corex','mx1'):
        add('中断返回','旧版反例','irq-return/rtl-r4-actual.log')
        add('中断返回','旧版 RTL 归档','irq-return/rtl-r4.v.gz')
        add('中断返回','局部改线与网表核对','irq-eco.json')
        add('中断返回','局部 GDS 差分','irq-mask.json')
        add('中断返回','改线后的天线检查','irq-irq.log')
    if g['logisim']:
        add(a,'Logisim 底图',EV.parent/'Models'/g['logisim'],g['logisimSha'])
    if k in SYSTEM_IDS+SOC_IDS:
        key=SYSTEM_IDS[SOC_IDS.index(k)] if k in SOC_IDS else k
        m=load(ASIC/f'benches/extended/{key}.sheet.json')
        add(a,'系统扩展图',EV.parent/'Models'/m['sheet'],load(Design(key).out/'logisim-extension.json')['sheet'])
    add(a,'结构 RTL',d.rtl,g['rtlSha'])
    add(a,'综合后门级网表','mapped.v',p['synthesis'])
    add(a,'布局布线后网表','routed.v')
    add(a,'含电源连接的网表',top+'.pnl.v')
    a='几何与器件'
    add(a,'核心 GDSII',top+'.gds',data['gds'])
    add(a,'探针版 GDSII','probe/'+wrapper['top']+'.gds',wrapper['probe'])
    add(a,'单元与物理布线',top+'.def',g['def'])
    add(a,'器件提取 SPICE',top+'.spice')
    add(a,'跨层导通检查','metal-check.json')
    add(a,'三维坐标与逐管源漏检查',EV/(k+'.volume.json'))
    add(a,'工艺近似与模型出处',EV.parent/'Silicon/materials.json')
    add(a,'工艺高度表',EV.parent/'Silicon/stack.json')
    if g['transistors']>=100000:add(a,'四种远景逐像素核对',EV/(k+'.optical.json'))
    if k not in ('grf','alu','adder'):add(a,'模块归属与端口守恒',EV/(k+'.modules.json'))
    if k!='basics':add(a,'单管故障与差异见证',EV/(k+'.faults.json'))
    if k=='mx1':
        add('中断返回','M3 缺口修复前后对照',EV.parent/'Silicon/mx1.notch.json')
    a='验证与约束'
    add(a,'综合前后形式等价','proof_mapped.log')
    add(a,'布线后形式等价','proof_routed.log')
    add(a,'Magic 设计规则','reports/drc.magic.rpt')
    add(a,'KLayout 设计规则','reports/drc.klayout.lyrdb')
    add(a,'晶体管级 LVS','reports/lvs-transistor.rpt')
    add(a,'时序约束','course.sdc',p['sdc'])
    add(a,'九角 STA 汇总','physical.json')
    add('时序路径','逐路径重算报告','path-lab.json')
    add('时序路径','版图、SDF 与时钟路径',EV/(k+'.sta-check.json'))
    for file,label in [('ports-max','全组建立'),('ports-min','全组保持'),('storage-max','寄存器建立'),('storage-min','寄存器保持'),
                       ('carry-max','进位路径'),('reset-max','恢复'),('reset-min','移除')]:
        rpt='path-lab/nom_tt_025C_1v80/'+file+'.rpt'
        if (out/rpt).exists():add('时序路径',label+' · 典型条件',rpt)
    if k in SOC_IDS:
        add('金属跳线','修复前天线报告','antenna-before.rpt')
        add('金属跳线','改线局部 DEF','bridge.def')
        add('金属跳线','全网复检日志','bridge.log')
        add('金属跳线','局部 GDS 掩膜比对','bridge-mask.json')
        for net in load(out/'bridge-mask.json')['windows']:
            add('金属跳线',net['pin']+' · 修复后','antenna/'+net['net']+'.rpt')
        add('金属跳线','逐网重查日志','antenna/report.log')
        add('金属跳线','通孔与栅极核对',EV/(k+'.jumper-check.json'))
    add(a,'典型寄生 RC','timing/nom.spef.gz')
    add(a,'典型条件 SDF','timing/nom_tt_025C_1v80.sdf.gz')
    if k in SYSTEM_IDS+SOC_IDS:
        add(a,'TLB 形式检查','dtlb-proof.json')
        add(a,'300 组上电执行',EV/(k+'.clock-suite.json'))
    if k in SOC_IDS:
        add(a,'Verilator 整片验证','verilator.json')
        add(a,'指令提交逐条记录','verilated-actual.log')
    if k in ['basics','adder']:add(a,'独立版图 SPICE 瞬态','pex/tt/macro.cir')
    if k in ['cpu','pipe']+SYSTEM_IDS+SOC_IDS:add(a,'加法路径 SPICE 瞬态','slice/tt/slice.cir')
    if data['storage']:
        add('时钟树','版图与触发器时钟树',EV/(k+'.cts.json'))
        add('时钟树','时钟分支双沿记录',EV/(k+'.cts.gz'))
        add('时钟树','SDF 与 STA 交叉检查',EV/(k+'.cts-audit.json'))
    if k!='basics':
        add(a,'器件向量复演',EV/(k+'.live.json'))
        add(a,'时钟到达与采样',EV/(k+'.sdf.json'))
        add(a,'逐门 SPICE 验证',EV/(k+'.local.json'))
        q=load(EV/(k+'.local.json'))
        for result in q['results']+([q['counterexample']] if q['counterexample'] else []):
            f='verification/native-spice/'+result['archive']
            label='主存超界对照' if 'expected' in result else result['gate']+'   '+result['corner'].split('_')[1].upper()
            add('局部电路和原始波形',label,ASIC.parent/f,q['files'][f])
            sample=next(v for v in q['terminalTests'] if v['source']==result['Hash'])
            f='verification/native-spice/'+sample['archive']
            add('四端电流与插表对照',label+'   T'+str(sample['selected']),ASIC.parent/f,q['files'][f])
    if k in ['cpu','pipe']+SYSTEM_IDS+SOC_IDS:
        add(a,'相反电平求解',EV/(k+'.cut.json'))
        add(a,'静态约束 CNF','mos-cut.cnf.gz')
        for label,sfx in [('程序与外部引脚','.reach.json'),('触发器变化记录','.reach.gz'),('时序检查与归纳证明','.reach-check.json'),('按沿定位复演','.reach-play.json')]:
            add('复位与栅极可达性',label,EV/(k+sfx))
    bundle=load(out/'carrier/geometry.json')
    group='定制 LGA 几何设计'
    add(group,'几何与逐根连通复核','carrier/geometry.json')
    for name,label in [(top+'_lga.gds','载板 GDSII'),('bonds.csv','键合线三维坐标'),('lands.csv','触点与网络'),('layers.json','设计尺寸与边界')]:
        add(group,label,'carrier/'+name,bundle['hashes'][name])
    add(a,'本次验证报告',report)
    doc=dict(design=top,key=k,title=data['topic'],preview=preview['Image'],report=digest(report),gds=data['gds'],
        atlas=data['atlas'],nmos=g['nmos'],pmos=g['pmos'],decap=g['decapMos'],storage=data['storage'],
        nets=g['nets'],width=g['width'],height=g['height'],instances=g['instances'],timing=p['timing'],
        period=p['period'],pads=wrapper['pads'],frame=wrapper['size'],files=files)
    save(EV/(k+'.artifacts.json'),doc)
    print(k,len(files),'files',digest(report)[:14],flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('keys',nargs='*')
    for k in ap.parse_args().keys or IDS:emit(k)
