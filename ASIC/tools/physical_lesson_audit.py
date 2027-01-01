"""Bind desktop placement, branch fault and volume experiments to a GDS release."""
from sky_cells import ASIC,Design,load,digest
from functools import lru_cache

BASE=ASIC.parent/'Native'
E=BASE/'Evidence'
SOURCES={
    'volume':'Silicon/stack.json Silicon/materials.json Layout/StackModel.cs Layout/Die.cs Layout/VolumeStack.cs Layout/ActiveEdges.cs Checks/VolumeChecks.cs',
    'optical':'Layout/OpticalPlate.cs Layout/Raster.cs Layout/Die.cs Layout/ProbeFrame.cs Checks/PlateChecks.cs',
    'modules':'Layout/ModuleAtlas.cs Layout/PhysicalState.cs Checks/ModuleChecks.cs Layout/LogicBench.cs Layout/ClockDie.cs',
    'faults':'Layout/FaultNetwork.cs Layout/FaultReadout.cs Layout/FaultCatalog.cs Layout/FaultTrace.cs Layout/DeviceFault.cs Layout/SwitchSurvey.cs Checks/FaultChecks.cs Checks/FaultStateChecks.cs'
}
@lru_cache(None)
def source_sha(name):
    return digest(BASE/name)

def verify(d,g,storage,add):
    k=d.key
    def need(ok,part):
        if not ok:raise ValueError(k+' desktop evidence: '+part)
    def record(tag):
        v=load(E/(k+'.'+tag+'.json'))
        need(v['result']=='PASS' and v['key']==k and v['gds']==g['gds'] and v['atlas']==g['atlasSha'],tag+' identity')
        source=v.get('sources',v.get('source'))
        need(source=={p:source_sha(p) for p in SOURCES[tag].split()},tag+' inputs')
        return v
    v=record('volume')
    need(v['devices']==g['transistors'] and v['profiles']==2 and v['localPrisms']>v['devices']
         and v['orientations']>0 and v['templatesChecked']>0,'volumetric index')
    add('三维坐标',f"{v['devices']:,} 个版图 MOS 逐号反查。按母版和方向核对两种高度表，栅窗、氧化层和沟道的平面投影一致。")
    need(v['flanks']==2*v['devices'] and v['shared']>=0 and v['tied']>=0,'diffusion adjacency')
    add('源漏和体端',f"逐实例核对 {v['flanks']:,} 条沟道侧边与 D/S 节点、镜像方向和体端电源。共享的有源区矩形 {v['shared']:,} 块。")
    if v['devices']>=100000:
        import gzip,hashlib,numpy as np
        frames=record('optical')['rows']
        required={'core':524287,'surface':65535,'modules':sum(1<<b for b in (0,4,5,6,7,10)),'ring':524287}
        need(len(frames)==len(required),'optical coverage')
        for sample in frames:
            kind=sample['name'].split('-')[-1].split('.')[0]
            mask=required.pop(kind)
            f=E/f'{k}.optical-{kind}.gz'
            need(sample['name']==f.name and digest(f)==sample['sha'] and sample['bytes']==f.stat().st_size and
                 sample['mask']==mask and sample['pixels']==sample['Width']*sample['Height'] and
                 sample['rejected'] and len(sample['sample'])==64,'optical exposure '+kind)
            probe=digest(BASE/'Silicon'/(k+'.probe.json')) if kind=='ring' else ''
            need((sample['probe'] or '')==probe,'probe image identity')
            with gzip.open(f,'rb') as stream:
                first=stream.read(1)[0]
                length=first if first<128 else (first&127)+128*stream.read(1)[0]
                head=stream.read(length).decode().split('/')
                need(head[:7]==['CLGDS-PLATE-1',k,g['atlasSha'],g['gds'],probe,str(sample['Width']),str(sample['Height'])]
                     and int(head[-2])==mask and stream.read(32).hex()==sample['raster'],'mask header')
                bits=stream.read(4*sample['pixels']+1)
                need(len(bits)==4*sample['pixels'],'raster bytes')
                image=np.bitwise_xor.accumulate(np.frombuffer(bits,'<u4').reshape((sample['Height'],sample['Width'])),axis=1)
                need(hashlib.sha256(image.tobytes()).hexdigest()==sample['raster'],'lossless image')
        add('全景投影',f"核心、焊盘、三维远景和模块图合计 {sum(b['pixels'] for b in frames):,} 像素。与直接绘制逐像素相同，错误层组合拒绝载入。")
    add('工艺近似','X、Y 取自版图。高度来自提取与显示技术文件。等效栅厚、截取的硅体和沟道标记不代表晶圆量测或器件物理仿真。','范围')
    if k not in ('grf','alu','adder'):
        m=record('modules')['facts']
        if k=='basics':
            need(m['vectors']==m['solves']==32 and m['clocks']==64 and m['devices']==4 and m['first']==91,'NAND2')
            add('基础门实验','32 组输入与 64 次时钟切换。两输入与非门的四只管为 T91–T94。')
        else:
            groups={r['id']:r for r in m['groups']}
            need(len(groups)==len(m['groups']) and m['epochs']>=4,'module map')
            need([sum(v[n] for v in groups.values()) for n in ('cells','Mos','Registers')]==
                 [g['instances'],g['transistors'],storage],'module populations')
            inbound={k:0 for k in groups};outbound=inbound.copy()
            for pair,count in m['links'].items():
                a,b=pair.split('>')
                need(a!=b and count>0,'module boundary')
                outbound[a]+=count;inbound[b]+=count
            need(all(v['inputs']==inbound[a] and v['outputs']==outbound[a] for a,v in groups.items()),'link conservation')
            if k in ('mx1','mx5'):
                need({'Tlb','Cp0','CacheLine','CacheTags','Lru','MemoryControl','Bus','Commit'}<=groups.keys()
                     and all(groups['Bank'+str(j)]['Registers']==8192 for j in range(4)),'monolithic RAM and CPU')
            add('功能分布',f"{len(groups)} 类单元共 {g['instances']:,} 个放置实例。按输入网络和接收分组去重，核对 {sum(inbound.values()):,} 项跨组连接。")
    if k=='basics':return
    t=record('faults')
    rows=t['report']
    need(t['rows']==len(rows)>0 and 1<=t['Device']<=g['transistors'] and t['Instance'],'fork source')
    need(t['VerifiedNets']==g['nets']*len(rows) and t['VerifiedStates']==storage*len(rows),'reference over all nets')
    need(rows[0]['Applies'] and sum(int(r['Applies']) for r in rows)==1 and rows[0]['UnresolvedNets']>0,'fault time')
    need(all(r['Cycle']==rows[0]['Cycle']+i and 0<=r['UnresolvedNets']<=r['Nets']<=g['nets']
             and 0<=r['UnresolvedQ']<=r['ChangedQ']<=storage for i,r in enumerate(rows)),'fault window')
    need(t['StateWords']>=1024 and t['VerifiedWords']==t['StateWords']*len(rows) and not t['TraceLimited'],'reference observers')
    consequence='这组样本未观测到提交差异。'
    if k not in ('grf','cache','bank'):
        cycle=8 if k in ('pipe','pipex','mx5') else 4
        hit=next(r for r in rows if r['Cycle']==cycle)
        need(t['first']==cycle and hit['clean'].endswith('0x80000000') and hit['x'].endswith('0xXXXX0000')
             and hit['if0'].endswith('0x7FFF0000') and hit['if1']==hit['clean'],'C16 writeback')
        path=t['carry']
        need(t['paths']==16 and len(path)>0 and path[0]['kind']=='Origin' and path[0]['instance']==t['Instance']
             and path[0]['Cycle']==rows[0]['Cycle'] and path[-1]['Cycle']==cycle and
             all(p['Trial']!=p['Normal'] for p in path) and
             all(0<=b['Cycle']-a['Cycle']<=1 for a,b in zip(path,path[1:]))
             and sum(p['kind']=='Sample' for p in path)==(2 if cycle==8 else 0),'C16 paths')
        c=t['consequence']
        need(c['mask']==0xffff0000 and c['if0']=='0x7FFF0000' and c['if1']=='0x80000000'
             and c['store']==(8 if cycle==8 else 5) and c['load']==c['store']+1 and c['writeback']==cycle+2
             and c['cache']=='Cache 0 组 3 路 · 字 0' and c['ram']=='主存 0x000 · B0 行 0' and c['chain']>0,'write through')
        consequence=f"第 {cycle} 拍 $t0 高 16 位不确定，分别列出按 0 和 1 处理的条件结果。"
        add('位级差异路径',f"C16 到写回位 16 经过 {len(path)} 步。随后核对写直达、Cache 与主存、回读和第 {c['writeback']} 拍 $s0。合计对照 {t['VerifiedWords']:,} 个命名状态字采样。")
        if k in ('mx1','mx5'):
            trials=t['injections']
            need(len(trials)==5 and {r['domain'] for r in trials}=={'Cp0','Translation','Memory','Cache','Program'} and
                 all(0<r['Device']<=g['transistors'] and r['after']==r['before']+1 and r['unknown']==1<<r['bit']
                     and r['VerifiedNets']==g['nets']*2 and r['VerifiedStates']==storage*2 and
                     r['VerifiedWords']==t['StateWords']*2 and r['d'] and r['q'] and r['if0']!=r['if1']
                     for r in trials),'D to Q')
            need(all(p['Cell']>=0 and p['Net']>=2 for p in path) and path[-1]['wire']=='wb_data[16]','integrated carry path')
            add('跨拍故障注入','在 EPC、DTLB、主存、Cache 有效位、指令存储五处的 D 输入驱动中各断开一只 MOS。下一拍逐项核对 Q 的未知位和两种假设读数。')
    else:need(t['first'] is None,'unexpected architectural divergence')
    add('单管故障对照',f"T{t['Device']} 固定断开一拍，正常分支对照 {t['VerifiedNets']:,} 个网值和 {t['VerifiedStates']:,} 个状态位次。"+consequence)
    add('故障范围','按开关可达性与未知值保守传播。只核对列出的样例，未穷举全芯片故障或求解浮空节点的瞬态电压。','范围')

if __name__=='__main__':
    import sys
    for k in sys.argv[1:]:
        d=Design(k)
        verify(d,load(d.out/'geometry.json'),load(d.out/'synthesis.json')['storage'],lambda *args:None)
        print('PASS',k,flush=True)
