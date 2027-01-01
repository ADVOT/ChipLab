"""Standalone, clock-driven protected five-stage processor for Logisim 2.7.1.

Uses the course subcircuits + the real seven pipex sections. Its only inputs
are an editable instructional ROM, clock/reset, interrupt lines and bus wait
settings. No trace, lookup of expected outputs, C# host or boundary vectors.
"""
import argparse,hashlib
from logisim_blocks import *
import pipeline_modules as course
from system_logic import section,input_nodes,TITLE

NATIVE=Path(__file__).resolve().parents[1]
ROOT=NATIVE/'Models'
PROJECT=NATIVE.parent
SRC=PROJECT/'ASIC'/'src'/'pipex'
BENCH=PROJECT/'ASIC'/'benches'/'extended'
BASIC=ROOT/'CPU-Pipeline.circ'
BUILD='Pipeline-SoC'
BASE='137b6408eb2054659132609cda476f26893bf33a32a2452422c782fb4536ebad'
LOGIC='1e25188be78823ae303c93cc812f70ced79137325a3b16aa7ffaba72ee0db59f'
PORTMAP='053644445feadf5524fb31114311d2dc10f4b6d100b5f44346045585dd490173'
CORE=('PC F_NPC base_window D_PC D_IR D_V D_Advance E_PC E_IR E_FA E_OpB E_ALU E_V '
      'M_V M_PC M_IR M_ALU M_FB WM_Rt M_RegWr M_Dest M_Value W_V W_IR W_PC '
      'RegWrite RegData W_Dest F_EN F_Valid Stall Flush M_WD').split()
NEXT=dict(D_V='next_DV',E_V='next_EV',M_V='next_MV',W_V='next_WV',
          W_RegWr='next_WReg',W_Dest='next_WDest',RegData='next_WData')
CONFIG={'bus_wait':2,'bus_busy':1,'hw_irq':6,'timer_irq':6,'irq_after':16}
EXPOSE=('pc ir mem_addr wr_data mem_read mem_write rd_data found hits requests stall flush '
        'wb_pc wb_ir wb_valid wb_we wb_rd wb_data status cause epc badvaddr vaddr tlb_hit '
        'exception interrupt bus_valid bus_ready bus_accept bus_hold bus_store redirect').split()
ALIAS=dict(pc='PC',ir='Instr',wb_pc='W_PC',wb_rd='W_Dest',wb_data='RegData',wb_ir='W_IR',
           wr_data='M_WD',vaddr='M_ALU',rd_data='M_RD')
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def read(path):return json.loads(path.read_bytes())
def span(n,width):return list(range(n,n+width))

def links(data,cut):
    # Pin IDs are stable only for this exact logical revision. The split
    # opcode/funct low bits drive the original Controller, not the signed
    # overflow detector. Keep all operand orders LSB first.
    pins={p['Name']:p['Bits']for p in data['ports']}
    labels={p['attrs']['label']:[a+2 for a in p['ports'][0]['bits']]
        for p in read(ROOT/'pipe.json')['modules'][0]['parts']if p['name']=='Tunnel'}
    labels['base_window']=[299463]
    channels={k:labels[k] for k in CORE+['clk','reset']}
    channels.update({k:pins[k]for k in [*CONFIG,'use_cache']})
    channels.update({
        'F_Bounds':[198],'op_cp':[299507]+labels['D_Op'][1:],'fn_cp':[299496]+labels['D_Fn'][1:],
        'overflow':[299558],'syscall':[299580],'break_op':[299589],'load':[299598],'bus_store':[299606],
        'cp_rd_sel':[299837,299845,299860,299867,299879],'mfc0':[299934],'mtc0':[299943],
        'eret':[300002],'tlbp':[300062],'tlbr':[300122],'priv':[300247],'illegal':[300251],
        'serialize':[300252],'tlbwi':[300253],'tlbwr':[300254],
        'cp_write':span(300255,32),'cp_read':span(300459,32),
        'tlb_set':span(300815,2),'tlb_hit':[301213],'tlb_way':[301215],'tlb_miss':[301260],
        'tlb_invalid':[301263],'tlb_mod':[301268],'pfn':span(301269,4),
        'tlb_hi':[301279+7*i for i in range(32)],'tlb_lo':[301503+7*i for i in range(7)],
        'probe_miss':[301553],
        'trap':[299159],'bad_fetch':[301595],'bad_data':[301598],'tlb_fault':[301600],
        'fault_code':span(301632,4),'exception':[301637],'normal':[301642],
        'mem_addr':pins['mem_addr'],'mem_write':[5022],'mem_read':[5023],
        'bus_hold':[299155],'bus_accept':[299156],'next_WV':[299157],'wb_valid':[299160],
        'outstanding':[301645],'bus_valid':[301647],'bus_ready':[301653],'run':[301657],'stall':[301674],
        'interrupt':[299158],'ip':span(299171,6),'status_we':[301676],'returning':[301677],
        'exl':[299161],'ie':[299162],'vm':[299163],'im':span(299165,6),'exc_code':span(299183,5),
        'epc':pins['epc'],'badvaddr':pins['badvaddr'],'entry_hi':span(299252,32),
        'entry_lo':span(299284,7),'index':span(299291,4),'vm_fault':[302153],
        'redirect':[302271],'next_pc':span(302394,32),'flush':[302427],
        'next_WReg':[302428],'next_WDest':span(302429,5),'next_WData':span(302434,32),
        'next_MV':[302467],'next_EV':[302468],'next_DV':[302469],'wb_we':[302471],
        'if_enable':[302473],'v_enable':[302474]})
    for k in EXPOSE:
        if k not in ('rd_data','ir','hits','found','requests','status','cause'):
            assert channels[ALIAS.get(k,k)]==pins[k],k
    assert pins['status']==[299162,299161]+[0]*8+channels['im']+[299163]+[0]*15
    assert pins['cause']==[0]*2+channels['exc_code']+[0]*3+channels['ip']+[0]*16
    ordinal={r[4]:i for i,r in enumerate(data['cells'])}
    byid={n:data['cells'][i]for n,i in ordinal.items()}
    # Prove the hand-off gates used by the classroom GRF and hold logic.
    for n in [302472,*range(302475,302541)]:
        assert byid[n][1]==2 and byid[n][6]==301657
    for name,src,en in (('D_V','next_DV','v_enable'),('D_IR','Instr','if_enable'),
                         ('E_V','next_EV','run'),('M_V','next_MV','run'),
                         ('W_V','next_WV','run'),('W_RegWr','next_WReg','run'),
                         ('W_Dest','next_WDest','run'),('RegData','next_WData','run')):
        for q,d in zip(labels[name],channels.get(src,labels.get(src)),strict=True):
            row=byid[q]
            assert row[1]==8 and row[5]==d and row[6] in ([302472,302506]if en=='run'else channels[en]),(name,row)
    sections={i:data['parents'][str(i)].split('/')[-1].split('@')[0]for i in cut['sections']}
    assert set(sections.values())==set(TITLE)
    owner={n:sections[r[2]]for n,r in byid.items()if r[2] in sections}
    assert set(owner)==set(cut['checks'])
    roots={n for k,b in channels.items()for n in b if n in owner}
    work=list(roots);used=set();external=set()
    while work:
        n=work.pop()
        if n not in owner:external.add(n);continue
        if n in used:continue
        used.add(n);work+=input_nodes(byid[n])
    assert external-{0,1}<=set(cut['external'])
    assert len(used)==3255,len(used)
    # Corrected op/Fn mix new and old bits. Shared old bits come from D_IR.
    src={n:k for k,b in channels.items()for n in b if k not in ('fn_cp','op_cp')}
    src.update({299496:'fn_cp',299507:'op_cp'})
    names={k:owner[b[0]]for k,b in channels.items() if b[0] in owner}
    routed={}
    for key in sections.values():
        rows={n:r for n,r in byid.items()if n in used and owner[n]==key}
        ins={n for r in rows.values()for n in input_nodes(r)if n not in rows and n>1}
        out={k:b for k,b in channels.items()if names.get(k)==key}
        ins|={n for b in out.values()for n in b if n not in rows and n>1}
        needed={src[n]for n in ins}
        inputs={k:v for k,v in channels.items()if k in needed}
        assert set(inputs).isdisjoint(out)
        routed[key]=(rows,inputs,out)
    return routed,ordinal,sorted(owner.keys()-used),channels

def save_program(folder,number):
    # Import only the ROM image and permitted external device settings.
    with (BENCH/'soc.hex').open()as stream:
        for line in stream:
            cols=line.split()
            if len(cols)!=10:continue
            if int(cols[0])!=number:continue
            code=int(cols[9],16)
            words=[(code>>(32*k))&0xffffffff for k in range(64)]
            image=folder/f'program-{number:02}.hex'
            image.write_text('v2.0 raw\n'+'\n'.join(' '.join(f'{v:08x}' for v in words[i:i+8])for i in range(0,64,8))+'\n',encoding='ascii')
            return words,dict(bus_wait=int(cols[6]),irq_after=int(cols[7]),timer_irq=int(cols[8]))
    raise ValueError(number)

def assemble(root,channels):
    # One physical copy of all CPU registers. Same 13 subcircuits as the
    # teaching machine, but MEM/WB, flush, enables and GRF use protected pins.
    sheet=circuit(root,'FiveStage')
    modules,_=course.populate(root,True,CORE,NEXT)
    course.attach_children(root,True)
    w,driven,users=course.interface(modules)
    inputs={k:b for k,b in w.items() if k not in driven}
    outputs={k:w[k]for k in CORE}
    assert set(inputs)==set('clk reset Instr M_RD F_Bounds op_cp fn_cp wb_we run if_enable v_enable next_pc'.split())|set(NEXT.values())
    for k,width in {**inputs,**outputs}.items():
        if k not in ('Instr','M_RD'):assert width==len(channels[k])
    panel=Panel(sheet)
    caption(sheet,6,5,'FiveStage     ·     系统流水线',24)
    plan={'Fetch':(72,18),'IF_ID':(135,18),'Decode':(198,18),'RegisterFile':(261,18),
          'Interlock':(135,92),'Redirect':(198,92),'ID_EX':(261,92),
          'Forward':(72,166),'Execute':(135,166),'EX_MEM':(198,166),'Memory':(261,166),
          'MEM_WB':(198,240),'Writeback':(261,240)}
    for key,u in modules.items():panel.unit(u,*plan[key])
    caption(sheet,51,97,'暂停、重定向与有效位',18)
    caption(sheet,51,105,'run = 0      流水线保持',16)
    caption(sheet,51,112,'wb_we       寄存器堆写许可',16)
    caption(sheet,51,245,'访存经 DataBus 接入四路 Cache',17)
    caption(sheet,51,252,'M_RD 来自 Cache 的 OutData',16)
    caption(sheet,51,259,'异常和返回由 Retirement 选择 next_pc',16)
    port=expose(panel,'FiveStage',inputs,outputs,body=28,xout=298)
    panel.verify()
    return port

def cache(root):
    library=read(ROOT/'lru.json')
    file=ROOT/library['original']
    assert sha(file)==library['sha256'].lower()
    for block in ET.parse(file).findall('circuit'):
        root.append(block)
        if block.get('name')=='Cache':sheet=block
    # Route the two old decimal probe stubs clear of the Reset labels.
    for part in sheet.findall('wire'):
        for k in ('from','to'):
            if part.get(k) in ('(1310,380)','(1310,440)','(1310,510)','(1310,570)'):
                part.set(k,part.get(k).replace('(1310,','(1350,'))
    # Non-driving probe on the existing Found tunnel. Memory, counters, tags,
    # rank and the four actual RAM banks keep the supplied circuit unchanged.
    found=pin('Found',1,True)
    found.place(sheet,136,101)
    lead(sheet,136,101,'Found',1,'L')
    assert any(p['name']=='Tunnel' and p['attrs']['label']=='Found'for p in library['modules'][0]['parts'])
    terminals={p['attrs']['label']:(len(p['ports'][0]['bits']),','.join(map(str,p['pos'])))
               for p in library['modules'][0]['parts']if p['name']=='Pin'}
    terminals['Found']=(1,'1360,1010')
    def get(keys):return [(k,*terminals[k])for k in keys.split()]
    u=surface(sheet,'Cache  /  LRU',get('MemAddr MemData MemRead MemWrite Clk Reset'),get('OutData Found Hit All'),body=23,gap=3)
    return u.bind(dict(MemAddr='mem_addr',MemData='M_WD',MemRead='mem_read',MemWrite='mem_write',
        Clk='clk',Reset='reset',OutData='M_RD',Found='found',Hit='hits',All='requests'))

def im(root,words,program):
    sheet=circuit(root,'Program64')
    caption(sheet,7,6,'IM    ·    64 × 32 bit     /     P%02d'%program,22)
    caption(sheet,7,14,'PC[31] 选择程序或处理程序，PC[6:2] 为页内字地址',17)
    caption(sheet,7,21,'00 – 1F    用户程序              20 – 3F    异常与中断入口',16)
    panel=Panel(sheet)
    panel.unit(bundle('PC',[(None,2),('Offset',5),(None,24),('Bank',1)]),46,37)
    panel.unit(bundle('Address',[('Offset',5),('Bank',1)],True),46,56)
    panel.unit(table('Instr','Address',6,32,words),98,43)
    part=expose(panel,'IM   ·   64 words',{'PC':32},{'Instr':32},body=22,xout=120,y=43)
    panel.verify()
    return part

def readout(root):
    sheet=circuit(root,'CP0View')
    caption(sheet,7,5,'Status  /  Cause     ·    只读位域',21)
    panel=Panel(sheet)
    for j,(n,w) in enumerate((('Pad8',8),('Pad15',15),('Pad2',2),('Pad3',3),('Pad16',16))):
        panel.unit(source(n,w,0),53,14+12*j)
    panel.unit(bundle('status',[('ie',1),('exl',1),('Pad8',8),('im',6),('vm',1),('Pad15',15)],True),87,30)
    panel.unit(bundle('cause',[('Pad2',2),('exc_code',5),('Pad3',3),('ip',6),('Pad16',16)],True),87,55)
    u=expose(panel,'Status  /  Cause',dict(ie=1,exl=1,im=6,vm=1,exc_code=5,ip=6),dict(status=32,cause=32),body=21,xout=124)
    panel.verify()
    return u

def top_level(sheet,units):
    view=Panel(sheet)
    # Distinguish the core's request from the system-qualified action even
    # when tunnel names are compared case-insensitively.
    aliases={'Flush':'core_flush','Stall':'core_stall'}
    def net(k):return aliases.get(k,k)
    header=[(6,6,'Pipeline  /  SoC     ·     MIPS 32',28),(7,14,'时钟与外部输入',18),
        (45,14,'01    取指与流水线',21),(111,14,'02    特权译码',21),(182,14,'03    地址转换',21),
        (253,14,'04    访存与等待',21),(326,14,'05    Cache 与主存',21),
        (45,156,'06    同步异常',21),(111,156,'07    中断',21),(182,156,'08    CP0',21),
        (253,156,'09    提交与清空',21),(326,156,'10    只读观测',21)]
    for x,y,s,z in header:caption(sheet,x,y,s,z)
    view.unit(clock(),19,24)
    for i,(k,w) in enumerate({'reset':1,**CONFIG}.items()):view.unit(pin(k,w),20,35+13*i)
    view.unit(source('use_cache',1,1),20,118)
    pos={'Program64':(75,25),'FiveStage':(75,50),'PrivDecode':(145,25),'DTLB':(216,25),
         'DataBus':(287,25),'Cache':(358,25),'Exceptions':(75,167),'Interrupts':(145,167),
         'CP0':(216,167),'Retirement':(287,167),'CP0View':(358,167)}
    assert units.keys()==pos.keys()
    for k,u in units.items():view.unit(u.bind(aliases),*pos[k])
    for x,y,text in [(111,120,'op_cp / fn_cp     有符号指令复用原控制器'),
        (183,87,'mem_addr    物理地址'),(183,94,'M_ALU          虚拟地址'),
        (253,87,'bus_accept    此拍允许访存'),(253,94,'bus_hold        保持各级状态'),
        (326,87,'OutData  →  M_RD  →  M_Value'),(326,94,'4 组 × 4 路    /    4 KiB'),
        (45,227,'trap   →   CP0 与提交控制'),(111,233,'ip   待处理中断'),(111,240,'returning   执行 eret'),
        (326,201,'默认程序    P02   有符号溢出'),(326,208,'先将 reset 置 1 再置 0'),(326,215,'双击 IM 可修改程序和处理程序'),
        (326,222,'下一上升沿采样当前组合输出')]:
        caption(sheet,x,y,text,16)
    for col,(label,fields) in enumerate([
        ('取指与冒险','pc ir stall flush redirect'),
        ('访存','vaddr mem_addr wr_data rd_data mem_read mem_write'),
        ('总线','bus_store bus_valid bus_ready bus_accept bus_hold'),
        ('命中和请求数','tlb_hit found hits requests'),
        ('写回','wb_pc wb_ir wb_valid wb_we wb_rd wb_data'),
        ('异常与中断','exception interrupt status cause epc badvaddr')]):
        x=35+61*col
        caption(sheet,x-12,285,label,20)
        for j,k in enumerate(fields.split()):
            internal=net(ALIAS.get(k,k))
            view.unit(pin(k,view.widths[internal],True,internal),x,298+13*j)
    view.verify()
    assert all(view.loads[n]for n in view.drives),[n for n in view.drives if not view.loads[n]]

def make(out):
    out.mkdir(exist_ok=True,parents=True)
    assert sha(BASIC)==BASE and sha(SRC/'fabric.json')==LOGIC and sha(BENCH/'pipex.boundary.json')==PORTMAP
    data=read(SRC/'fabric.json');cut=read(BENCH/'pipex.boundary.json')
    assert data['logisimSha'].lower()==BASE and sha(SRC/(data['top']+'.v'))==data['rtlSha'].lower()
    routed,ordinal,omitted,channels=links(data,cut)
    index={}
    root=root_from(BASIC,BUILD)
    main=circuit(root,BUILD)
    default=2
    extern={}
    for n in range(44):
        words,config=save_program(out,n)
        extern[n]=config
        if n==default:
            boot=words
            assert not any(config.values())
    modules={'Program64':im(root,boot,default),'FiveStage':assemble(root,channels)}
    for name,(rows,inputs,outputs)in routed.items():
        modules[name]=section(root,name,rows,inputs,outputs,ordinal,index)
    modules.update(Cache=cache(root),CP0View=readout(root))
    top_level(main,modules)
    dest=out/(BUILD+'.circ')
    write(root,dest)
    record=dict(design=BUILD,source=BASE,fabric=LOGIC,boundary=PORTMAP,rtl=data['rtlSha'],cache=read(ROOT/'lru.json')['sha256'],
                default=default,stimuli=extern,generated=sha(dest),discardedOutputs=omitted,
                sections=index,aliases=ALIAS,next=NEXT)
    (out/'soc.map.json').write_text(json.dumps(record,ensure_ascii=False,indent=1)+'\n',encoding='utf8')
    print(BUILD,[(k,d['sourceCells'],d['symbols']) for k,d in index.items()])

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('folder',type=Path)
    make(parser.parse_args().folder)
