"""Functional pages of the compact course CPU. Each point is a physical
terminal of a Logisim component. Labels are obstacles, never signal sources."""
from logisim_blocks import *

def book(name):
    # x,y in grid units. Port order to the user is independent of pin order in
    # the custom appearance. The appearance is always attached by coordinates.
    if name=='Forward':
        return (146,
            'M_Result 15 RegData 25 E_A 35 W_Dest 48 W_CAN 57 E_read 68 M_Dest 80 M_Bypass 90 E_B 105',
            'E_FA 37 E_FB 106',
            '''FW_A_EQ 65 47 FW_A 81 46 FM_A_EQ 65 64 FM_A 81 63 SelA 100 55 E_FA 121 37
               FW_B_EQ 65 84 FW_B 81 83 FM_B_EQ 65 99 FM_B 81 98 SelB 100 93 E_FB 121 106 E_read 42 69''',
            [(73,5,'选择 [M,W]      00   原值       01   写回       10 / 11   访存结果'),
             (65,42,'WB = rs'),(65,59,'MEM = rs'),(65,79,'WB = rt'),(65,94,'MEM = rt'),
             (98,48,'SelA'),(98,86,'SelB'),(121,31,'A   ·   4:1'),(121,100,'B   ·   4:1')])
    if name=='Execute':
        return (132,'E_FA 19 E_FB 33 E_Imm 45 EX_ctrl 59 E_PC 77','E_ALU 29 E_Result 47',
              'E_PC4 85 78 FOUR 64 79 Z 74 67 E_OpB 62 34 E_ALU 86 29 E_Result 111 47 EX_ctrl 43 59',
              [(72,6,'寄存器或立即数    →    ALU    →    运算值或链接地址'),(61,27,'Src'),(111,41,'Link'),(85,72,'PC + 4')])
    if name=='Memory':
        return (158,'M_Dest 17 M_V 29 MEM_ctrl 43 M_Result 58 M_ALU 70 M_FB 84 RegData 95 W_CAN 109 W_Dest 121 M_RT 133 clk 145 reset 154',
            'M_CAN 22 M_Bypass 38 MemRead 51 MemWrite 63 M_Value 78 M_WD 99 WordIndex 116',
            '''M_Z 58 18 Z5 44 24 M_NZ 71 18 M_CAN 88 22 M_NotLoad 89 40 M_Bypass 109 38
               MEM_ctrl 43 43 MemWrite 81 59 MemRead 109 51 WM_Rt_EQ 58 122 WM_Rt 73 121 WM_Bypass 90 120
               M_WD 97 85 M_RD 115 83 M_Value 137 78 WordIndex 118 116''',
            [(79,6,'写回选择    ·    Load 读 DM，其余指令使用 M_Result'),
             (88,16,'非零目的寄存器'),(110,32,'可前递'),(99,78,'存数旁路'),(114,76,'DM'),(136,72,'M_Value'),(66,115,'WB = rt')])
    if name=='RegisterFile':
        return (141,'RegWrite 17 W_Dest 29 D_read 51 RegData 74 clk 88 reset 100','W_CAN 22 D_A 51 D_B 76',
            '''R1 82 58 W_Z 51 30 W_NZ 64 30 W_CAN 95 22 D_read 37 51 D_WA_EQ 65 42 D_WA 100 41
               D_WB_EQ 65 88 D_WB 100 87 D_A 117 51 D_B 117 76 Z5 38 35 Z 82 75 Z32 71 75''',
            [(76,6,'同拍写回与译码读同一寄存器时，优先读写回值'),(77,48,'GRF'),(116,45,'读 rs'),(116,70,'读 rt')])
    if name=='Fetch':
        return (143,'D_Target 14 Stall 31 Flush 44 clk 62 reset 73','PC 28 F_EN 53 F_Valid 87',
             '''PC 48 29 F_PC4 72 28 F_STEP 98 29 F_NPC 119 28 F_ADV 83 52 F_EN 108 53
                F_NotFlush 108 74 F_Valid 126 87 F_Low 47 86 PAGE 63 94 F_InPage 81 93
                F_Aligned 81 80 F_Bounds 102 86 FOUR 59 33 Z 64 19 Z2 63 82''',
             [(80,6,'顺序取指    →    暂停保持    →    跳转重定向'),(72,23,'PC + 4'),(98,23,'Stall'),(119,22,'Flush'),
              (106,47,'IF/ID 写使能'),(81,73,'低两位为零'),(81,101,'程序窗口'),(102,80,'有效地址')])
    if name=='Decode':
        return (168,'D_IR 61','D_I26 15 D_I16 27 D_branch 42 D_test 58 D_read 72 ID_ctrl 91 D_Dest 111 D_Imm 132',
           '''D_Op 41 65 D_I16 55 27 D_I26 55 15 D_NPC 78 60 D_Imm 123 132 D_Dest 144 111
              DstSel 123 118 LINK 112 104 Class 102 58 ClassBits 113 58 BR 87 33 D_Br 105 32
              D_UseB 130 61 JR 87 45 D_Jr 105 44 D_Early 121 43 D_read 132 74
              ID_ctrl 119 91 D_test 145 58 D_branch 145 42''',
           [(83,6,'Class [2:0]    BNE   /   读双源   /   读 rs'),(72,51,'控制器'),(96,51,'指令分类'),(61,115,'写地址选择     rt  /  rd  /  $ra'),(122,126,'符号或零扩展')])
    if name=='Redirect':
        return (165,'D_A 21 M_Bypass 35 M_Result 47 D_B 60 DM_src 73 D_Advance 85 D_branch 100 D_PC 113 D_I26 125 D_I16 137',
            'Flush 74 D_Target 121',
            '''DM_src 42 73 DM_FwdA 59 33 DM_FwdB 59 71 D_CA 78 22 D_CB 78 61 D_Equal 95 42 D_Cond 113 43
               D_branch 43 100 Z2 66 96 D_Seq 83 95 D_JB 97 95 D_Direct 98 78 D_Ok 115 77
               D_Redir 129 78 Flush 143 74 D_Target 124 122''',
            [(80,6,'分支比较    ·    相等与 BNE 异或后决定是否跳转'),(78,16,'rs'),(78,55,'rt'),(95,36,'相等'),(113,37,'条件成立'),(122,113,'目标 PC')])
    if name=='Interlock':
        return (185,'D_V 14 E_V 27 EX_ctrl 40 E_Dest 54 D_read 76 D_test 90 M_Dest 108 M_CAN 127 MEM_ctrl 140',
             'D_Advance 22 Stall 69 DM_src 123',
             '''DK_OK 153 28 D_Advance 168 22 E_D0 63 45 E_NZ 79 45 E_Live 96 30 DepA_EQ 72 56 DepA 92 55
                DepB_EQ 72 74 DepB 92 73 Dep 108 63 LoadUse 122 47 E_CanWr 96 42 E_Dep 120 65 M_Live 108 136
                DM_A_EQ 72 103 DM_A 92 102 DM_B_EQ 72 120 DM_B 92 119 DM_Dep 108 112 M_Late 121 113
                WaitData 136 87 WaitID 146 88 Interlock 152 60 Stall 166 69 Z5 48 47 EX_ctrl 42 40
                MEM_ctrl 42 140 D_read 43 76 D_test 43 90 DM_src 153 123''',
             [(90,6,'Load-use 等待数据    ·    分支和 jr 在 ID 就需要操作数'),(122,40,'LoadUse'),(142,81,'WaitID'),
              (72,50,'EX = rs'),(72,68,'EX = rt'),(72,97,'MEM = rs'),(72,114,'MEM = rt'),(96,24,'EX 读存储器'),(118,106,'MEM 读存储器')])
    if name=='Writeback':
        return (80,'W_V 15 W_RegWr 28','RegWrite 19','RegWrite 51 19',[(52,6,'有效且允许写入')])

def register_bank(name,items,inputs,outputs):
    order={'IF_ID':'D_PC D_IR D_V','ID_EX':'E_PC E_IR E_V E_RS E_RT E_A E_B E_Imm E_Dest E_RegWr E_Type E_Src E_Store E_Load E_Link',
           'EX_MEM':'M_PC M_IR M_V M_RT M_ALU M_FB M_Result M_Dest M_RegWr M_Store M_Load',
           'MEM_WB':'W_PC W_IR W_V W_Dest RegData W_RegWr'}[name].split()
    left={};right={};pos={};labels=[]
    for i,k in enumerate(order):
        y=17+i*11;pos[k]=(62,y)
        labels.append((62,y-4,k))
        p=items[k]
        if p.ins()[0] in inputs:left[p.ins()[0]]=y
        if k in outputs:right[k]=y
    for k,v in items.items():
        if k in order:continue
        pack=k in outputs
        names=v.ins() if pack else v.outs()
        taps=[i for i,reg in enumerate(order) if (reg if pack else items[reg].ins()[0]) in names]
        y=17+round((min(taps)+max(taps))*5.5)
        pos[k]=((82 if pack else 37),y+2)
        (right if pack else left)[k]=y
    m=17+len(order)*11
    for k in inputs:
        if k not in left:left[k]=m;m+=11
    if 'F_EN' not in inputs:pos['ONE']=(48,10)
    return 104,left,right,pos,labels

def pairs(s):
    it=iter(s.split())
    return {k:int(next(it))for k in it}

def locations(s):
    it=iter(s.split())
    return {k:(int(next(it)),int(next(it)))for k in it}

def page(sheet,name,title,items,inputs,outputs,const,listing):
    """Place and route each unit. No aliases are moved into subcircuits."""
    if book(name):
        edge,left,right,positions,headings=book(name)
        left=pairs(left);right=pairs(right);positions=locations(positions)
    else:
        edge,left,right,positions,headings=register_bank(name,items,inputs,outputs)
    assert set(left)==set(inputs) and set(right)==set(outputs),(name,left,inputs,right,outputs)
    placed={**items,**{k:source(k,w,v)for k,(w,v) in const.items()}}
    assert placed.keys()==positions.keys(),(name,positions.keys()^placed.keys())
    external=[]
    for output,ports,which,x in ((False,inputs,left,21),(True,outputs,right,edge)):
        group=[]
        for k,w in ports.items():
            y=which[k]
            placed['@'+k]=pin(k,w,output)
            positions['@'+k]=(x,y)
            group.append((k,w,f'{x*10},{y*10}'))
        external.append(group)
    top=routing.Board(edge+20,max(y for x,y in positions.values())+12,sheet,{})
    loads=Counter();drivers=Counter()
    for k,u in placed.items():
        x,y=positions[k]
        u.place(sheet,x,y)
        if u.kind=='Pin':
            dx=0 if u.pins[0].side=='L' else -19
            top.reserve(k,(x+dx)*10,y*10-43,190,86)
        elif u.kind=='Constant':top.reserve(k,(x-u.width)*10,y*10-10,u.width*10,20)
        elif u.kind=='Splitter':top.reserve(k,x*10,(y-int(u.attrs['fanout']))*10,20,int(u.attrs['fanout'])*10)
        elif u.kind=='ROM':top.reserve(k,(x-14)*10,(y-4)*10,140,80)
        else:
            l=min(p.x for p in u.pins);r=max(p.x for p in u.pins)
            a=min(-1,min(p.y for p in u.pins));b=max(1,max(p.y for p in u.pins))
            if u.kind=='Controller':a,b=-3,11
            if u.kind in ('DM','ALU','EXT','PC','NPC'):a=min(a,-3);b=max(b,3)
            if u.kind in ('Adder','Comparator','Bit Extender','Multiplexer'):a,b=-2,2
            top.reserve(k,(x+l)*10,(y+a)*10,(r-l)*10,(b-a)*10)
        for i,p in enumerate(u.pins):
            pt=x+p.x,y+p.y
            top.protect(pt,k)
            top.ports.append(routing.Port(k,pt,p.side,p.label,p.drive,i))
            (drivers if p.drive else loads)[p.label]+=1
            assert top.widths.setdefault(p.label,p.w)==p.w,(name,p)
    assert not loads.keys()-drivers.keys() and all(j==1 for j in drivers.values())
    top.text(20,5,title,21)
    for x,y,tag in headings:top.text(x,y,tag,15)
    for p in top.ports:
        if loads[p.net]:
            dense=sorted([q.at for q in top.ports if q.owner==p.owner and q.side==p.side and loads[q.net]])
            spread=len(dense)>=3 and p.side=='R' and placed[p.owner].kind in ('Splitter','Controller','NPC')
            i=dense.index(p.at)
            distance=2+2*min(i,len(dense)-1-i) if spread else 2
            top.pin(p,'all',distance)
            if spread and (dy:=2*i-len(dense)+1):
                s=top.connections[p.net,'all'].pop()
                out=(s[0],s[1]+dy)
                top.stroke(p.net,s,out)
                top.connections[p.net,'all'].append(out)
    for n,g in sorted(top.connections,key=lambda key:sum(max(a)-min(a)for a in zip(*top.connections[key]))):
        top.join(n,g)
    top.finish()
    listing[name]=[dict(key=k,kind=u.kind,xy=[10*i for i in positions[k]],
        pins=[[(positions[k][0]+p.x)*10,(positions[k][1]+p.y)*10,p.label]for p in u.pins])
        for k,u in placed.items()]
    return surface(sheet,title,*external,body=17)
