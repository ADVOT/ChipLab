"""Hand placement for the course pipeline. Coordinates are 10-unit Logisim grid points.

Keep the drawing separately addressable from the ASIC source. Each occurrence of a
logic primitive has one source anchor. Only text, wire geometry and named tunnels
are allowed to change. See verify_wired.py for the independent bit-level check.
"""
from collections import defaultdict, Counter
from pathlib import Path
import hashlib
import json
from xml.etree import ElementTree as ET
from wire_grid import Board, Port

# Indexed by a component's driven signal (pins use @). Numbers in this file
# describe the schematic only, never a transistor or a mask co-ordinate.
def floorplan():
    pos = {}
    def place(y,*pairs):
        for x,name in pairs:
            assert name not in pos, name
            pos[name]=(x,y)
    # IF: next address, retaining the PC, and the checked instruction window.
    place(18,(12,'clk'),(34,'reset'),(51,'ONE'))
    place(25,(12,'Z'),(34,'Z5'),(51,'Z32'))
    place(38,(18,'F_Low'),(34,'F_Aligned'),(50,'F_Bounds'))
    place(44,(22,'Z2'))
    place(47,(34,'F_InPage'))
    place(50,(22,'PAGE'))
    place(69,(13,'F_NPC'),(46,'F_ADV'),(54,'F_EN'))
    place(76,(36,'F_STEP'))
    place(84,(16,'FOUR'),(28,'F_PC4'))
    place(102,(24,'PC'),(44,'Instr'))
    place(114,(32,'F_NotFlush'),(46,'F_Valid'))
    place(91,(62,'D_PC'))
    place(102,(62,'D_IR'))
    place(116,(62,'D_V'))

    # Decode and read. D_RS and D_RT run from the splitter to A1 and A2.
    place(102,(74,'D_Op'))
    place(109,(118,'R1'))
    place(110,(149,'D_A'))
    place(124,(149,'D_B'))
    place(139,(87,'D_I16'),(118,'D_Imm'))
    place(131,(87,'D_I26'))
    place(154,(137,'D_DR'),(159,'D_Dest'))
    place(158,(146,'LINK'))
    place(172,(100,'D_NPC'))
    place(93,(127,'D_WA_EQ'),(140,'D_WA'))
    place(135,(129,'D_WB_EQ'),(140,'D_WB'))
    # Branch operands, priority and target. NPC's output is on the left.
    place(79,(108,'D_Target'),(158,'D_CA'),(170,'D_Equal'))
    place(89,(158,'D_CB'),(176,'D_Diff'))
    place(82,(184,'D_Cond'))
    place(68,(144,'D_Seq'),(153,'D_JB'),(174,'D_Redir'),(183,'Flush'))
    place(73,(155,'D_Direct'),(164,'D_Ok'))
    place(56,(160,'DK_OK'),(180,'D_Advance'))

    # Detect reads and early consumers at ID. Keep the load interlock distinct
    # from the two-cycle wait of branch/jr. Each constant feeds its comparator.
    for r,k in enumerate([0,5,10,11,1,2,9]):
        place(15+6*r,(66,'K'+str(k)),(77,'T'+str(k)))
    place(18,(86,'S_A0'))
    place(30,(86,'S_A1'))
    place(24,(95,'SkipA'),(103,'D_UseA'))
    place(42,(86,'U_B0'),(101,'D_UseB'))
    place(49,(90,'BR'),(98,'D_Br'),(109,'D_Early'))
    place(55,(90,'JR'),(98,'D_Jr'))
    place(15,(119,'E_D0'),(128,'E_NZ'),(139,'E_Live'))
    place(21,(128,'E_LV'))
    place(28,(119,'DepA_EQ'),(130,'DepA'),(154,'LoadUse'))
    place(37,(119,'DepB_EQ'),(130,'DepB'))
    place(33,(142,'Dep'))
    place(14,(154,'E_Writes'),(166,'E_CanWr'))
    place(21,(178,'E_Dep'))
    place(44,(119,'DM_A_EQ'),(130,'DM_A'),(144,'DM_FwdA'))
    place(52,(119,'DM_B_EQ'),(130,'DM_B'),(144,'DM_FwdB'))
    place(48,(154,'DM_Dep'),(177,'M_Late'))
    place(42,(166,'M_Live'))
    place(36,(189,'WaitData'),(200,'WaitID'))
    place(28,(209,'Interlock'),(222,'Stall'))

    # Each y-lane is shared by the downstream latches wherever possible.
    for prefix,x,lane in (
        ('E',198,dict(V=68,PC=78,IR=88,RS=96,RT=103,A=110,B=124,Imm=139,
                      Dest=154,RegWr=166,Type=174,Src=182,Store=190,Load=198,Link=206)),
        ('M',300,dict(V=68,PC=78,IR=88,RT=103,ALU=112,FB=124,Result=140,Dest=154,
                      RegWr=166,Store=190,Load=198)),
        ('W',382,dict(V=68,PC=78,IR=88,Dest=154,RegWr=166))):
        for name,y in lane.items():place(y,(x,prefix+'_'+name))
    place(111,(382,'RegData'))

    # EX and bypass. Nearer (M) has priority over older (W) data.
    place(78,(226,'E_PC4'))
    for i,op in enumerate('AB'):
        place(20+22*i,(241,'FW_'+op+'_EQ'),(255,'FW_'+op))
        place(29+22*i,(241,'FM_'+op+'_EQ'),(255,'FM_'+op))
        place(111+14*i,(222,'E_W'+op))
        place(112+14*i,(238,'E_F'+op))
    place(127,(253,'E_OpB'))
    place(112,(272,'E_ALU'))
    place(140,(285,'E_Result'))
    place(22,(281,'M_Z'),(290,'M_NZ'),(301,'M_CAN'),(316,'M_Bypass'))
    place(31,(303,'M_NotLoad'))
    place(45,(317,'M_Write'))
    # Load, store bypass, writeback and the register-file write qualifier.
    place(46,(343,'W_Z'),(353,'W_NZ'),(366,'W_CAN'))
    place(91,(322,'WordIndex'))
    place(112,(346,'M_RD'))
    place(111,(361,'M_Value'))
    place(122,(327,'M_WD'))
    place(168,(321,'WM_Rt_EQ'),(335,'WM_Rt'),(349,'WM_Bypass'))
    place(190,(327,'MemWrite'))
    place(198,(327,'MemRead'))
    place(165,(397,'RegWrite'))

    # The original observation interface is separate from the teaching path.
    groups = [
        ['FetchPC','Instr','WBPC','WBInstr'],
        ['DValid','EValid','MValid','WValid','Stall','Flush'],
        ['MemRead','MemWrite','MemAddr','MemData'],
        ['RegWrite','RegAddr','RegData']]
    for index,group in enumerate(groups):
        for i,name in enumerate(group):
            place(144+22*index+10*(i//3),(12+21*(i%3),'@'+name))
    return pos

def legend():
    # Logisim Text labels, not geometric effects in the desktop renderer.
    for x,label in [(32,'IF    取指'),(133,'ID    译码与读寄存器'),(251,'EX    前递与执行'),
                    (339,'MEM    访存'),(390,'WB    写回')]:
        yield x,5,label,27
    for x,y,title in [
        (61,82,'IF / ID'),(198,63,'ID / EX'),(300,63,'EX / MEM'),(382,63,'MEM / WB'),
        (30,134,'观测端口   /   输出'),(83,10,'源寄存器使用条件'),(135,10,'加载相关'),
        (179,10,'分支等待'),(249,12,'W / M → EX'),(299,13,'非零写口'),
        (335,158,'W → MEM  存储旁路'),(346,103,'DM'),(268,104,'ALU'),
        (106,100,'GRF'),(99,162,'Controller'),(42,95,'IM'),(23,96,'PC'),
        (110,72,'NPC'),(116,132,'EXT'),(162,96,'分支比较'),
        (28,32,'取指范围   3000 – 307C'),(13,10,'时钟与复位'),
        (224,103,'A'),(224,118,'B'),(358,103,'读数据选择'),
        (383,120,'写回'),(28,123,'错路取指无效')]:
        yield x,y,title,17

def key_of(device):
    s=device['symbol']
    if s.get('name')=='Pin':
        name=s.find("a[@name='label']").get('val')
        return name if name=='reset' else '@'+name
    return next(n for p,w,n,d,out in device['ends'] if out)

def describe(parts,source):
    """Derive pins by component and position, never by alphabetical bus order."""
    layout=json.loads(source.read_bytes())['modules'][0]
    by_pos={(part['name'],tuple(part['pos'])):(j,part) for j,part in enumerate(layout['parts'])}
    result={}
    for item in parts:
        key=key_of(item)
        assert key not in result,key
        symbol=item['symbol']
        name=symbol.get('name')
        ox,oy=item['anchor']
        idx,part=by_pos[name,(ox,oy)]
        ends=[]
        for pt,w,net,side,out in item['ends']:
            pin=next(j for j,p in enumerate(part['ports']) if tuple(p['at'])==pt)
            assert w==len(part['ports'][pin]['bits']),(key,net)
            ends.append((pt[0]-ox,pt[1]-oy,w,net,side,out,pin))
        result[key]=dict(xml=symbol,src=idx,kind=name,ends=ends,source=part)
    assert len(result)==sum(p['name'] not in ('Text','Tunnel') for p in layout['parts'])
    return result

def generate(root,top,parts,widths,source,out):
    out.mkdir(exist_ok=True,parents=True)
    parts=describe(parts,source)
    places=floorplan()
    assert parts.keys()==places.keys(),(parts.keys()-places.keys(),places.keys()-parts.keys())
    for e in list(top):
        if e.tag!='a':top.remove(e)
    board=Board(410,238,top,widths)
    binding={}
    for key,c in parts.items():
        x,y=places[key];s=c['xml']
        pos=10*x,10*y
        sym=c['source']
        s.set('loc',f'({pos[0]},{pos[1]})')
        top.append(s)
        binding[key]={'index':c['src'],'pos':pos}
        ox,oy=sym['pos']
        bx,by,bw,bh=sym['box']
        board.reserve(key,pos[0]+bx-ox,pos[1]+by-oy,bw,bh)
        for pin in sym['ports']:
            board.protect(((pin['at'][0]-ox)//10+x,(pin['at'][1]-oy)//10+y),key)
        for dx,dy,w,n,d,drive,k in c['ends']:
            assert dx%10==0 and dy%10==0
            board.ports.append(Port(key,(x+dx//10,y+dy//10),d,n,drive,k))
    for x,y,label,size in legend():board.text(x,y,label,size)
    draw(board,parts,places)
    board.finish()
    annotate(board)
    ET.indent(root,space='  ')
    ET.ElementTree(root).write(out/'Wired-source.circ',encoding='UTF-8',xml_declaration=True)
    route={'base':hashlib.sha256(source.read_bytes()).hexdigest(),'parts':binding,'widths':widths,
           'junctions':board.junctions,'crossings':board.crossings,
           'tunnels':board.tunnels, 'bends':board.bends}
    (out/'placement.json').write_text(json.dumps(route,ensure_ascii=False,indent=1)+'\n',encoding='utf8')
    print('Pipeline:',len(parts),'real parts,',len(widths),'nets,',board.tunnels,'tunnels,',
          len(top.findall('wire')),'segments,',board.crossings,'crossings')

def draw(b,parts,places):
    # Shared power/clock pins have one bus per bank. Keep far-away debug pins
    # and consumers of control predicates named; local data never uses portals.
    regs=defaultdict(list)
    for p in b.ports:
        if p.output:continue
        if parts[p.owner]['kind']=='Register' and p.net in ('clk','reset','ONE','F_EN'):
            regs[p.net,places[p.owner][0]].append(p)
    skip=set()
    for (net,x),ports in regs.items():
        xp=x-{'clk':7,'reset':9,'ONE':5,'F_EN':5}[net]
        ys=[]
        for p in ports:
            skip.add(p)
            tip=b.pin(p,x,2 if net=='reset' else 1)
            b.stroke(net,tip,(xp,tip[1]))
            ys.append(tip[1])
        b.stroke(net,(xp,min(ys)),(xp,max(ys)))
        if net=='F_EN':
            b.connections[net,'main']=b.connections.pop((net,x))
        else:
            bottom=(xp,max(ys)+5)
            b.stroke(net,(xp,max(ys)),bottom)
            b.connections[net,x]=[bottom]
    def branch(p):
        n=p.net;key=p.owner;x,y=places[key]
        if key.startswith('@'):return 'port'
        if n=='Z5' and key=='R1':return str(p.index)
        if n in ('clk','reset','Z5','Z','ONE','Z32','Z2','FOUR'):return key
        # Long fan-out reaching across stages: group all consumers locally.
        if n in ('E_Dest','E_RegWr','E_V','E_Load'):return 'id' if y<55 else 'main'
        if n in ('E_RS','E_RT'):return 'fwd' if y<55 else 'main'
        if n in ('M_Dest','M_CAN','M_Bypass','M_Load'):
            return 'id' if x<208 else 'fwd' if y<57 else 'main'
        if n in ('W_CAN','W_Dest'):
            return 'decode' if n=='W_CAN' and x<180 else 'fwd' if 205<x<280 else 'end' if y<58 else 'main'
        if n in ('DM_FwdA','DM_FwdB','D_UseA','D_UseB','Dep','D_Early'):return 'main'
        if n in ('D_RS','D_RT','D_Type','D_NPC'):return 'interlock' if y<58 else 'main'
        if n in ('FM_A','FM_B','FW_A','FW_B'):return key
        if n in ('T9','D_Br','D_V'):return key if (n=='T9' or y<40) else 'main'
        return 'main'

    groups=defaultdict(set)
    for n,g in b.connections:groups[n].add(g)
    for port in b.ports:
        if port in skip:continue
        tag=branch(port);groups[port.net].add(tag)
        b.pin(port,tag,7 if parts[port.owner]['kind']=='Register' and port.index==1 else
              6 if port.owner in ('D_NPC','D_Op') and port.output else
              5 if (port.owner=='M_RD' and port.net=='clk') or port.net=='R4' else 3 if port.owner.startswith('@') else 2)
    def group_marker(n):
        return len(groups[n])>1 or n in ('R4','E_Zero')
    # These waypoints are also assertions: the data path remains visibly
    # continuous, regardless of the order used by the obstacle router.
    paths={
        'D_Op':[(82,96),(84,96),(84,93)],
        'D_RS':[(82,97),(96,97),(96,108),(103,108)],
        'D_RT':[(82,98),(92,98),(92,110),(103,110)],
        'D_RegWr':[(106,173),(115,173),(115,166),(188,166)],
        'D_Type':[(106,174),(188,174)],
        'D_Src':[(106,176),(146,176),(146,182),(188,182)],
        'D_Store':[(106,178),(141,178),(141,190),(188,190)],
        'D_Load':[(106,179),(131,179),(131,198),(188,198)],
        'D_Link':[(106,180),(126,180),(126,206),(188,206)],
        'PC':[(26,102),(38,102)],
        'Instr':[(46,102),(57,102)],
        'D_IR':[(64,102),(72,102)],
        'M_ALU':[(302,112),(339,112)],
        'M_RD':[(348,112),(356,112)],
        'M_Value':[(363,111),(372,111)],
        'M_WD':[(329,122),(336,122),(336,114),(339,114)],
        'M_Result':[(302,140),(354,140),(354,110),(356,110)],
        'RegData':[(384,111),(386,111),(386,231),(78,231),(78,114),(103,114)],
        'W_Dest':[(384,154),(389,154),(389,224),(80,224),(80,112),(103,112)],
        'RegWrite':[(399,165),(402,165),(402,217),(121,217),(121,100),(114,100),(114,103)],
        'Stall':[(224,28),(227,28),(227,59),(39,59),(39,69),(41,69)],
        'Flush':[(185,68),(186,68),(186,61),(5,61),(5,73),(11,73)],
        'F_NPC':[(15,69),(17,69),(17,102)],
    }
    for name,pts in paths.items():
        b.stroke(name,*pts)
    # A pin with no nearby peer gets a labelled connector before long wiring.
    for (n,g),points in b.connections.items():
        if group_marker(n) and len(points)==1:b.marker(n,g)
    primary='F_NPC PC Instr D_IR M_ALU M_RD M_Value M_WD RegData W_Dest RegWrite Stall Flush D_Advance D_Target F_EN F_Valid M_Result R1 R2 D_A E_A D_B E_B E_WA E_WB E_FA E_FB E_OpB E_ALU E_Result M_FB D_Imm E_Imm D_Dest E_Dest E_PC M_PC M_IR E_IR D_RS D_RT W_V D_V E_V M_V'.split()
    rank={name:i for i,name in enumerate(primary)}
    def priority(pair):
        pts=b.connections[pair]
        spread=sum(max(z)-min(z) for z in zip(*pts))
        return (rank.get(pair[0],1000),spread)
    for n,g in sorted(b.connections,key=priority):
        ps=b.connections[n,g]
        if len(ps)==1:continue
        b.join(n,g)
        if group_marker(n):
            pts=b.reach(n,ps[0])
            b.marker(n,g,sorted(pts,key=lambda p:(abs(p[0]-ps[0][0])+abs(p[1]-ps[0][1]),p)))

def annotate(board):
    """Label existing horizontal runs only. Never displace a wire for text."""
    from wire_grid import label_width
    def field(net,text,x,y,reach=34,dymax=10,side=-1,size=14):
        span=label_width(text,size)/20
        half=int(span+.5)
        graph=board.edges[net]
        options=[]
        for u,v in graph:
            if abs(u-x)>reach or abs(v-y)>dymax:continue
            if any(board.straight_at(net,(a,v))!=1 or len(board.vertices.get((a,v),{}))!=1
                   for a in range(u-half,u+half+1)):continue
            for d in (side,-side):
                # The font baseline is 6-10 units above the horizontal bus.
                z=v-1 if d==-1 else v+2
                rows=(v-2,v-1) if d<0 else (v+1,v+2)
                if any((a,r) in board.solid or (a,r) in board.vertices for a in range(u-half-1,u+half+2) for r in rows):continue
                if z+1>=board.h:continue
                options.append((abs(u-x)+abs(v-y)*4+(0 if d==side else 12),u,z))
        if not options:return False
        _,u,z=min(options)
        board.text(u,z,text,size)
        return True
    # Priority labels follow a load from the address adder to the write port.
    for args in [
        ('RegData','←   RegData     写回数据   [31:0]',240,231,85,0,-1,18),
        ('W_Dest','←   W_Dest     写地址   [4:0]',240,224,85,0,-1,16),
        ('RegWrite','←   RegWrite     写使能',240,217,85,0,-1,16),
        ('M_ALU','M_ALU   地址',316,112,19,0),('M_RD','M_RD',351,112,5,0,1,13),
        ('M_Value','M_Value',367,111,6,0,-1,12),
        ('M_Result','M_Result',318,140),('M_WD','M_WD',333,122,6,0,-1,12),
        ('M_Load','M_Load',341,198),('MemWrite','写使能',333,190),
        ('Stall','←   Stall    暂停',126,59,85,0,-1,16),
        ('Flush','←   Flush    冲刷',115,61,75,0,1,16),
        ('D_Target','分支目标',78,78,44,14),
        ('M_Result','←   M 前递',265,133),('RegData','←   W 前递',168,116,38,6),
        ('RegData','←   W 存储旁路',355,129),('D_Advance','允许进入 EX',185,56,13,11),
        ('F_NPC','NPC',17,102,8,7),('PC','PC',31,102,7,1),('Instr','Instr',52,102,7,1),
        ('F_EN','保持 / 使能',52,69,18,6),('D_IR','D_IR',76,90,50,8),
        ('D_RS','rs',88,97,4,2),('D_RT','rt',88,98,5,2,1),
        ('R1','RD1',133,109,12,2),('R2','RD2',132,112,10,2,1),
        ('E_FA','前递 A',252,112),('E_OpB','B',259,127),('E_ALU','E_ALU',284,112),
        ('E_Result','运算结果',291,140,10,2),('D_I16','imm16',101,139),
        ('M_FB','存储数据',313,124),('E_FB','前递 B',268,124),
        ('M_V','M_V',334,68),('M_PC','M_PC',334,78),('M_IR','M_IR',334,88),
        ('E_V','E_V',265,68),('E_PC','E_PC',265,78),('E_IR','E_IR',265,88),
        ('D_V','D_V',110,116,64,55),('M_Dest','M_Dest',339,154),
        ('M_RegWr','M_RegWr',338,166),('M_Store','M_Store',313,190),
        ('E_Dest','E_Dest',254,154),('E_RegWr','E_RegWr',254,166),
        ('E_Load','E_Load',254,198),('E_Store','E_Store',254,190),
        ('E_Type','E_Type',241,174),('E_Src','E_Src',241,182),('E_Link','E_Link',241,206),
        ('D_A','D_A',174,110),('D_B','D_B',174,124),('D_Imm','D_Imm',171,139),
        ('D_Dest','D_Dest',176,154),('D_Store','D_Store',167,190),
        ('D_Load','D_Load',167,198),('D_RegWr','D_RegWr',167,166),
        ('D_Type','D_Type',167,174),('D_Src','D_Src',167,182),('D_Link','D_Link',167,206),
        ('LoadUse','LoadUse',189,28),('WaitID','WaitID',205,36),('D_CA','A',158,79,9,4),
        ('D_CB','B',158,89,10,3),('F_PC4','PC + 4',29,84,15,2),
    ]:
        field(*args)
