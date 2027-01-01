"""Course five-stage CPU, factored into functional Logisim subcircuits.
The compact view is an alternative implementation with a port contract.
The ASIC still uses the frozen leaf design. No new physical cells are implied.
"""
from logisim_blocks import *
from pipeline_wires import describe
from pipeline_detail import page
import build_pipeline as spec
import argparse

ROOT=spec.MODELS
MASTER=ROOT/'CPU-Pipeline.circ'
GROUPS=[
 ('Fetch','IF   ·   PC  /  NPC','PC F_PC4 F_STEP F_NPC F_ADV F_EN F_NotFlush F_Valid F_Low PAGE F_InPage F_Aligned F_Bounds'),
 ('IF_ID','IF / ID','D_PC D_IR D_V'),
 ('Decode','ID   ·   Decode  /  EXT','D_Op D_I16 D_I26 D_NPC D_Imm D_Dest DstSel LINK Class ClassBits BR D_Br D_UseB JR D_Jr D_Early'),
 ('RegisterFile','GRF   ·   W → D','R1 W_Z W_NZ W_CAN D_WA_EQ D_WA D_WB_EQ D_WB D_A D_B'),
 ('Interlock','Stall   ·   Load / Branch','DK_OK D_Advance E_D0 E_NZ E_Live DepA_EQ DepA DepB_EQ DepB Dep LoadUse E_CanWr E_Dep M_Live DM_A_EQ DM_A DM_B_EQ DM_B DM_Dep M_Late WaitData WaitID Interlock Stall'),
 ('Redirect','Branch   ·   NPC','DM_FwdA DM_FwdB D_CA D_CB D_Equal D_Cond D_Seq D_JB D_Direct D_Ok D_Redir Flush D_Target'),
 ('ID_EX','ID / EX','E_V E_PC E_IR E_RS E_RT E_A E_B E_Imm E_Dest E_RegWr E_Type E_Src E_Store E_Load E_Link'),
 ('Forward','Forward   ·   M > W','FW_A_EQ FW_A FM_A_EQ FM_A SelA E_FA FW_B_EQ FW_B FM_B_EQ FM_B SelB E_FB'),
 ('Execute','EX   ·   ALU','E_PC4 E_OpB E_ALU E_Result'),
 ('EX_MEM','EX / MEM','M_V M_PC M_IR M_RT M_ALU M_FB M_Result M_Dest M_RegWr M_Store M_Load'),
 ('Memory','MEM   ·   DM  /  W → M','M_Z M_NZ M_CAN M_NotLoad M_Bypass MemWrite MemRead WM_Rt_EQ WM_Rt WM_Bypass M_WD M_RD M_Value WordIndex'),
 ('MEM_WB','MEM / WB','W_V W_PC W_IR W_Dest W_RegWr RegData'),
 ('Writeback','WB   ·   GRF','RegWrite')]
COMMON={'ONE':(1,1),'Z':(1,0),'Z5':(5,0),'Z2':(2,0),'Z32':(32,0),'FOUR':(32,4)}
def schema():
    raw=describe(spec.components,ROOT/'pipe.json')
    devices={k:converted(t) for k,t in raw.items()}
    for op in 'AB':
        # The M bit is more significant. In particular 11 selects M and not W.
        devices['Sel'+op]=bundle('Sel'+op,[('FW_'+op,1),('FM_'+op,1)],True)
        devices['E_F'+op]=mux('E_F'+op,'Sel'+op,'E_'+op,'RegData','M_Result','M_Result')
    devices['DstSel']=bundle('DstSel',[('D_Dst',1),('D_R31',1)],True)
    devices['D_Dest']=mux('D_Dest','DstSel','D_RT','D_RD','LINK','LINK',w=5)
    # A four-bit type has only 16 possibilities. These are the original
    # operand-use, two-read and BNE predicates, all other entries defined.
    rows=[int(i not in (0,5,10,11)) | ((i in (1,2))<<1) | ((i==9)<<2) for i in range(16)]
    devices['Class']=table('Class','D_Type',4,3,rows)
    devices['ClassBits']=bundle('Class',[('D_UseA',1),('U_B0',1),('T9',1)])
    devices['D_Cond']=logic('XOR','D_Cond','D_Equal','T9')
    devices['E_CanWr']=logic('AND','E_CanWr','E_V','E_RegWr','E_NZ')
    devices['E_Live']=logic('AND','E_Live','E_V','E_Load','E_NZ')
    devices['M_CAN']=logic('AND','M_CAN','M_V','M_RegWr','M_NZ')
    return devices

def system_devices(parts,inputs):
    # The original ID controller is shared; only signed opcode/funct bit 0
    # changes. The ALU remains the very same combinational subcircuit.
    parts['D_NPC']=parts['D_NPC'].bind(dict(D_Fn='fn_cp',D_Op='op_cp'))
    parts['F_Bounds']=parts['F_Bounds'].pin('F_Bounds','base_window')
    parts['PC']=parts['PC'].pin('F_NPC','pc_input')
    parts['pc_input']=mux('pc_input','run','PC','next_pc')
    parts['R1']=parts['R1'].pin('RegWrite','wb_we')
    parts['liveALU']=table('alu_live','E_Type',4,1,[int(1<=i<=7)for i in range(16)])
    parts['addrOK']=logic('AND','addr_write','run','alu_live')
    parts['linkOK']=logic('OR','link_ok','E_Link','alu_live')
    parts['dataOK']=logic('AND','result_write','run','link_ok')
    for key,unit in list(parts.items()):
        if unit.kind!='Register':continue
        # Output, D, EN, CLK, reset are recorded by the course generator.
        mapping={}
        for s in unit.pins:
            if s.side!='L':continue
            if s.y==1:
                mapping[s.label]=('v_enable' if key=='D_V' else 'if_enable' if key in ('D_PC','D_IR') else
                                   'addr_write' if key=='M_ALU' else 'result_write' if key=='M_Result' else 'run')
            elif key in inputs:mapping[s.label]=inputs[key]
        parts[key]=unit.bind(mapping)
    parts.pop('M_RD') # linked cache data, not the private 128 B RAM
    parts.pop('WordIndex')

def interface(units):
    widths={};sources={};receivers=defaultdict(list)
    for name,unit in units.items():
        for p in unit.pins:
            n=p.label
            assert n and widths.setdefault(n,p.w)==p.w,(name,n,p.w,widths.get(n))
            if p.drive:
                assert n not in sources,(name,n,sources.get(n))
                sources[n]=name
            else:receivers[n].append(name)
    return widths,sources,receivers

def groups(extra=False):
    result={}
    for name,title,items in GROUPS:
        keys=items.split()
        if extra and name=='Fetch':keys.append('pc_input')
        if extra and name=='Memory':title='MEM   ·   W → M'
        if extra and name=='EX_MEM':keys.extend(['liveALU','addrOK','linkOK','dataOK'])
        result[name]=(title,keys)
    return result

def attach_children(root,system=False):
    for module in ET.parse(MASTER).findall('circuit'):
        if module.get('name') in (('Pipeline','IM','DM') if system else ('Pipeline',)):continue
        root.append(module)

def populate(root,extra=False,need_outputs=(),new_inputs=None,listing=None):
    dev=schema()
    if extra:system_devices(dev,new_inputs)
    groupset=groups(extra)
    used={nk:group for group,(_,keys)in groupset.items()for nk in keys if nk in dev}
    units={k:dev[k]for k in used}
    widths,driven,rec=interface(units)
    expose_top=set(need_outputs) if extra else {u.ins()[0]for k,u in dev.items()if k.startswith('@')}
    if not extra:expose_top.add('PC')
    result={}
    for name,(title,group) in groupset.items():
        items={k:dev[k]for k in group if k in dev}
        inputs={k:widths[k]for u in items.values() for k in u.ins()
                if used.get(driven.get(k))!=name and k not in COMMON}
        outputs={k:widths[k] for u in items.values()for k in u.outs()
                 if k in expose_top or any(used[who]!=name for who in rec[k])}
        const={k:v for k,v in COMMON.items() if any(k in u.ins()for u in items.values())}
        if not extra:bundled(inputs,outputs,items,widths,name)
        sheet=circuit(root,name)
        if not extra:
            result[name]=page(sheet,name,title,items,inputs,outputs,const,listing if listing is not None else {})
            continue
        view=Panel(sheet)
        caption(sheet,5,5,title,22)
        if name=='Decode':caption(sheet,55,5,'Class [2:0]    BNE  /  读双源  /  读 rs',15)
        if name=='Forward':caption(sheet,55,5,'选择 [M,W]     00  源寄存器      01  写回      10 / 11  访存结果',15)
        if name=='Interlock':caption(sheet,55,5,'LoadUse  或  WaitID    →   保持取指，清除下一级有效位',15)
        if name=='EX_MEM' and extra:caption(sheet,55,5,'仅在 ALU 输出有驱动时采样地址，链接指令仍可保存 PC + 4',15)
        # Static row plan also supplies a deterministic debugging index.
        for i,(key,unit) in enumerate(items.items()):
            xc=71+59*(i%3);yc=19+26*(i//3)
            view.unit(unit,xc,yc,key)
        for j,(k,(w,val)) in enumerate(const.items()):
            view.unit(source(k,w,val),60+34*(j%5),26+26*((len(items)+2)//3)+10*(j//5))
        # Every declared input and driven output is checked on this subcircuit.
        port=expose(view,title,inputs,outputs,body=17,xout=228)
        view.verify()
        result[name]=port
    if not extra:result['IM']=dev['Instr']
    return result,dev

# Local packing only changes the wires crossing functional boundaries. The
# order in each list is low-to-high, also exported for the desktop hit test.
BUNDLES={
    'ID_ctrl':['D_RegWr','D_Type','D_Src','D_Store','D_Load','D_Link'],
    'EX_ctrl':['E_RegWr','E_Type','E_Src','E_Store','E_Load','E_Link'],
    'MEM_ctrl':['M_RegWr','M_Store','M_Load'],
    'D_read':['D_RS','D_RT'],'E_read':['E_RS','E_RT'],
    'D_test':['D_UseA','D_UseB','D_Early'],'D_branch':['D_NPC','D_Br','T9'],
    'DM_src':['DM_A','DM_B']}
ORDER={
 'Fetch':('D_Target Flush Stall clk reset','PC F_EN F_Valid'),
 'IF_ID':('PC Instr F_EN F_Valid clk reset','D_PC D_IR D_V'),
 'Decode':('D_IR','D_I26 D_I16 D_branch D_test D_read ID_ctrl D_Dest D_Imm'),
 'RegisterFile':('D_read clk reset RegWrite W_Dest RegData','W_CAN D_A D_B'),
 'ID_EX':('D_PC D_IR D_Advance D_read D_A D_B ID_ctrl D_Dest D_Imm clk reset',
          'E_PC E_IR E_V E_read E_A E_B EX_ctrl E_Dest E_Imm'),
 'Forward':('E_read E_A E_B M_Bypass M_Dest W_CAN W_Dest M_Result RegData','E_FA E_FB'),
 'Execute':('E_PC E_FA E_FB EX_ctrl E_Imm','E_ALU E_Result'),
 'EX_MEM':('E_PC E_IR E_V E_read E_ALU E_Result E_FB EX_ctrl E_Dest clk reset',
          'M_PC M_IR M_V M_RT M_ALU M_Result M_FB MEM_ctrl M_Dest'),
 'Memory':('M_V M_RT M_ALU M_Result M_FB MEM_ctrl M_Dest W_CAN W_Dest RegData clk reset',
          'M_CAN M_Bypass MemRead MemWrite M_Value M_WD WordIndex'),
 'MEM_WB':('M_PC M_IR M_V MEM_ctrl M_Value M_Dest clk reset','W_PC W_IR W_V W_RegWr RegData W_Dest'),
 'Writeback':('W_V W_RegWr','RegWrite')}
def bundled(inputs,outputs,items,widths,name):
    # The same packed trunk can feed several consumers. Each taps only its
    # own fields, without driving any source a second time.
    for trunk,signals in BUNDLES.items():
        for port,isout in ((inputs,False),(outputs,True)):
            uses=set(port).intersection(signals)
            if not uses:continue
            if isout:assert set(signals)<=set(outputs),(name,trunk,uses)
            fields=[(n if n in uses else None,widths[n])for n in signals]
            for n in uses:port.pop(n)
            port[trunk]=sum(w for _,w in fields)
            items[trunk]=bundle(trunk,fields,isout)
    if name in ORDER:
        for row,exp in zip((inputs,outputs),ORDER[name]):
            names=exp.split();assert set(names)==set(row),(name,row,names)
            for n in names:row[n]=row.pop(n)

def compact(folder):
    root=root_from(MASTER,'Pipeline')
    top=circuit(root,'Pipeline')
    listing={}
    units,all_units=populate(root,listing=listing)
    units.update({k:u for k,u in all_units.items() if k.startswith('@')or k in ('clk','reset')})
    attach_children(root)
    pos={
        'Fetch':(30,63),'IM':(45,65),'IF_ID':(73,63),'Decode':(107,65),
        'RegisterFile':(143,70),'ID_EX':(181,63),'Forward':(213,69),'Execute':(242,69),
        'EX_MEM':(272,63),'Memory':(306,67),'MEM_WB':(347,63),'Writeback':(384,67),
        'Redirect':(98,21),'Interlock':(153,21),'clk':(17,23),'reset':(17,33)}
    groups=[['FetchPC','Instr','Stall','Flush'],['DValid','EValid','MValid','WValid'],
            ['MemAddr','MemData','MemRead','MemWrite'],['WBPC','WBInstr','RegWrite','RegAddr','RegData']]
    for i,g in enumerate(groups):
        for j,key in enumerate(g):pos['@'+key]=(14+86*i+22*(j%3),145+12*(j//3))
    widths,drive,rec=interface(units)
    assert set(rec)<=set(drive),set(rec)-set(drive)
    board=routing.Board(400,168,top,widths)
    for k,u in units.items():
        x,y=pos[k];u.place(top,x,y)
        if k.startswith('@'):board.reserve(k,x*10,(y-4)*10,150,80)
        elif k in ('IM','clk','reset'):board.reserve(k,(x-4)*10,y*10-35,40,70)
        else:board.reserve(k,(x-u.width)*10,(y-4)*10,u.width*10,(u.height-1)*10+5)
        for p in u.pins:
            pt=(x+p.x,y+p.y);board.protect(pt,k)
            board.ports.append(routing.Port(k,pt,p.side,p.label,p.drive,0))
    for x,title in [(35,'IF   取指'),(121,'ID   译码与冲突检测'),(218,'EX   执行与前递'),
                    (294,'MEM   访存'),(373,'WB   写回')]:board.text(x,6,title,27)
    for x,title in [(36,'取指与控制'),(122,'流水有效位'),(208,'访存接口'),(294,'指令提交')]:
        board.text(x,135,title,18)
    for x,title in [(34,'时钟 / 复位'),(219,'前递优先级     M  >  W  >  ID/EX'),
                  (298,'读回值来自 DM 或执行结果')]:board.text(x,23 if x>180 else 16,title,17)
    # Drive observations locally. The actual data travels through the centre
    # of the page and writes back along the three protected return tracks.
    groups=defaultdict(set)
    def branch(n,key):
        if key.startswith('@'):return 'probe'
        if n in ('clk','reset'):return key
        if n in ('E_Dest','EX_ctrl','E_V','M_CAN','M_Dest','MEM_ctrl')and key=='Interlock':return 'wait'
        if n in ('M_Bypass','M_Result')and key=='Redirect':return 'id'
        if n in ('W_Dest','W_CAN')and key in ('Forward','Memory'):return 'fwd'
        return 'main'
    for p in board.ports:
        n=p.net;group=branch(n,p.owner);groups[n].add(group)
        board.pin(p,group,2)
    for key,rail,rx,lx in [('RegData',126,356,118),('W_Dest',120,360,116),('RegWrite',114,389,114)]:
        a,d=sorted(board.connections[key,'main'],reverse=True)[0],None
        # Writeback can feed forwarding muxes as well as the GRF.
        d=next(q for q in board.connections[key,'main'] if q[0]==124)
        board.stroke(key,a,(rx,a[1]),(rx,rail),(lx,rail),(lx,d[1]),d)
    def spread(key):
        s=board.connections[key]
        return sum(max(v)-min(v)for v in zip(*s))
    for (n,g),ps in board.connections.items():
        if len(ps)==1:board.marker(n,g)
    for n,g in sorted(board.connections,key=spread):
        ps=board.connections[n,g]
        if len(ps)==1:continue
        board.join(n,g)
        if len(groups[n])>1:
            pts=board.reach(n,ps[0])
            board.marker(n,g,sorted(pts,key=lambda p:(abs(p[0]-ps[0][0])+abs(p[1]-ps[0][1]),p)))
    board.finish()
    for x,y,key in [(201,112,'←   RegWrite     写使能'),(201,118,'←   W_Dest     写地址'),(201,124,'←   RegData     写回数据')]:
        board.text(x,y,key,18)
    folder.mkdir(exist_ok=True,parents=True)
    write(root,folder/'CPU-Pipeline-Modules.circ')
    data=dict(pages=listing,bundles=BUNDLES,modules={k:v[1]for k,v in {x:(t,k.split())for x,t,k in GROUPS}.items()},top=pos,
              tunnels=board.tunnels,crossings=board.crossings,segments=len(top.findall('wire')))
    (folder/'blocks.spec.json').write_text(json.dumps(data,indent=1)+'\n',encoding='utf8')
    print('Modular pipeline:',len(units),'components;',board.tunnels,'tunnels;',data['segments'],'segments')

if __name__=='__main__':
    p=argparse.ArgumentParser()
    p.add_argument('folder',type=Path)
    compact(p.parse_args().folder)
