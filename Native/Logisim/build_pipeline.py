"""Construct a stand-alone Logisim 2.7.1 five-stage derivative.
The original course modules are imported verbatim as circuit elements.
Coordinates are taken from the original appearance ports in the Logisim export.
"""
from pathlib import Path
from xml.etree import ElementTree as ET
from collections import defaultdict
import argparse
import pipeline_wires as drawing
import json
BASE = Path(__file__).resolve().parent
MODELS = BASE.parent / 'Models'
F = json.loads((MODELS/'cpu.json').read_text(encoding='utf8'))
ROOT = ET.parse(MODELS/F['original']).getroot()
ROOT.find('main').set('name', 'Pipeline')
TOP = ROOT.find("circuit[@name='main']")
splitters = {int(p.find("a[@name='fanout']").get('val')):p for p in TOP.findall("comp[@name='Splitter']")}
TOP.clear()
TOP.set('name', 'Pipeline')
ET.SubElement(TOP, 'a',name='circuit',val='Pipeline')
widths = {}
drivers = {}
inputs = defaultdict(list)
components = []
def loc(p):
    return '(%d,%d)' % tuple(p)
def part(name, pos, lib, **attrs):
    kv = dict(name=name, loc=loc(pos))
    if lib is not None:
        kv['lib']=str(lib)
    p=ET.SubElement(TOP,'comp',kv)
    for k,v in attrs.items():
        ET.SubElement(p,'a',name=k,val=str(v))
    if name != 'Text':
        components.append(dict(symbol=p, anchor=tuple(pos), ends=[]))
    return p
def connect(p,w,name,side,dist=20,out=False):
    # Collect electrical endpoints first. The source coordinates are stable
    # identifiers inside the previous Logisim/ASIC release, never routing hints.
    if not name:return
    assert name not in widths or widths[name]==w,(name,w,widths.get(name))
    widths[name]=w
    if out:
        assert name not in drivers,(p,name,drivers.get(name))
        drivers[name]=p
    else:inputs[name].append(p)
    components[-1]['ends'].append((p,w,name,side,out))
def text(x,y,t,size=17):
    part('Text',(x,y),6,text=t,font='SansSerif bold '+str(size),halign='center',valign='base')
x=0;y=0
def column(i,title):
    global x,y
    x=240+340*i;y=180
    text(x-20,60,title,19)
def row(h=130):
    global y
    p=x,y
    y+=h
    return p
def constant(name,w,v):
    a,b=row(70)
    part('Constant',(a,b),0,width=w,value=hex(v))
    connect((a,b),w,name,'R',30,True)
def io(name,w=1,output=True,sig=''):
    a,b=row(70)
    part('Pin',(a,b),0,width=w,facing='west' if output else 'east',label=name,output=str(output).lower(),tristate='false',labelloc='east' if output else 'west')
    connect((a,b),w,sig or name,'L' if output else 'R',30,not output)
def sub(name,names,sides,stagger=None,h=240):
    top=next(m for m in F['modules'] if m['name']=='main')
    spec=next(p for p in top['parts'] if p['name']==name and p['sub'])
    assert len(spec['ports'])==len(names)==len(sides)
    a,b=row(h)
    part(name,(a,b),None)
    for j,(t,n,d) in enumerate(zip(spec['ports'],names,sides)):
        px,py=t['at'][0]-spec['pos'][0]+a,t['at'][1]-spec['pos'][1]+b
        connect((px,py),len(t['bits']),n,d,stagger.get(j,20) if stagger else 20,t['dir']=='o')
def buf(out,v,w=1):
    # A two-input OR also gives a labelled logical connection.
    return gate('OR',out,v,'Z',w)
def gate(kind,out,u,v=None,w=1):
    a,b=row(95 if v else 80)
    attr=dict(width=w,size=30)
    if v:attr['inputs']=2
    part(kind+' Gate',(a,b),1,**attr)
    connect((a,b),w,out,'R',20,True)
    connect((a-30,b-(10 if v else 0)),w,u,'L',20)
    if v:connect((a-30,b+10),w,v,'L',20)
    return out
def inv(out,a):return gate('NOT',out,a)
def both(out,a,b):return gate('AND',out,a,b)
def either(out,a,b):return gate('OR',out,a,b)
def eq(out,a1,a2,w=5):
    a,b=row(100)
    part('Comparator',(a,b),3,width=w,mode='unsigned')
    connect((a-40,b-10),w,a1,'L')
    connect((a-40,b+10),w,a2,'L')
    connect((a,b),1,out,'R',20,True)
    return out
def mux(out,u,v,sel,w=32):
    a,b=row(140)
    part('Multiplexer',(a,b),2,width=w,select=1,enable='false')
    connect((a-30,b-10),w,u,'L')
    connect((a-30,b+10),w,v,'L')
    connect((a-20,b+20),1,sel,'D',20)
    connect((a,b),w,out,'R',20,True)
    return out
def reg(out,v,w=32,en='ONE'):
    a,b=row(140)
    part('Register',(a,b),4,width=w)
    connect((a,b),w,out,'R',20,True)
    connect((a-30,b),w,v,'L',20)
    # Enable terminal is one grid below D, with a longer lead.
    connect((a-30,b+10),1,en,'L',110)
    connect((a-20,b+20),1,'clk','D',20)
    connect((a-10,b+20),1,'reset','D',70)
def ext(out,v,w):
    a,b=row(80)
    part('Bit Extender',(a,b),0,in_width=32,out_width=w,type='zero')
    connect((a,b),w,out,'R',20,True)
    connect((a-40,b),32,v,'L',20)
def add4(out,v):
    a,b=row(100)
    part('Adder',(a,b),3,width=32)
    connect((a-40,b-10),32,v,'L')
    connect((a-40,b+10),32,'FOUR','L')
    connect((a-20,b-20),1,'Z','U',10)
    connect((a,b),32,out,'R',20,True)
def split(v,outputs):
    a,b=row(140)
    sym=splitters[len(outputs)]
    attrs={e.get('name'):e.get('val') for e in sym.findall('a')}
    part('Splitter',(a,b),0,**attrs)
    connect((a,b),32,v,'L')
    for i,(s,w) in enumerate(outputs):
        if s:connect((a+20,b-10*(len(outputs)-i)),w,s,'R',20+(i%2)*100,True)
def writer(prefix,en,rd):
    nz=inv(prefix+'_NZ',eq(prefix+'_Z',rd,'Z5'))
    return both(prefix+'_CAN',en,nz)
def match(prefix,en,u,v):
    return both(prefix,en,eq(prefix+'_EQ',u,v))

# IF and the IF/ID clock enable. A redirect has priority over a data stall.
column(0,'01   IF   /   Fetch')
a,b=row(80)
part('Clock',(a,b),0)
connect((a,b),1,'clk','R',30,True)
io('reset',1,False)
constant('ONE',1,1);constant('Z',1,0);constant('Z5',5,0);constant('Z32',32,0)
constant('FOUR',32,4);constant('LINK',5,31)
sub('PC',['F_NPC','clk','reset','PC'],'LDDR',{2:70},170)
sub('IM',['PC','Instr'],'LR',h=110)
add4('F_PC4','PC')
mux('F_STEP','F_PC4','PC','Stall')
mux('F_NPC','F_STEP','D_Target','Flush')
inv('F_ADV','Stall')
either('F_EN','F_ADV','Flush')
inv('F_NotFlush','Flush')
both('F_Valid','F_NotFlush','F_Bounds')
column(1,'IF / ID   ·   取指寄存器')
reg('D_PC','PC',32,'F_EN')
reg('D_IR','Instr',32,'F_EN')
reg('D_V','F_Valid',1,'F_EN')
split('D_IR',[('D_Op',6),('D_RS',5),('D_RT',5),('D_RD',5),('',5),('D_Fn',6)])
ext('D_I16','D_IR',16)
ext('D_I26','D_IR',26)
sub('Controller',['D_Op','D_Fn','D_NPC','D_RegWr','D_Type','D_Sign','D_Src','D_Dst','D_Store','D_Load','D_Link','D_R31'],'LLRRRRRRRRRR',{j:20+(j%2)*90 for j in range(2,12)},210)
sub('EXT',['D_I16','D_Sign','D_Imm'],'LUR',h=130)
mux('D_DR','D_RT','D_RD','D_Dst',5)
mux('D_Dest','D_DR','LINK','D_R31',5)
column(2,'02   ID   /   GRF')
sub('GRF-32',['D_RS','D_RT','W_Dest','RegData','Z5','clk','Z5','reset','Z32','RegWrite','Z','R1','R2','R4'],
    'LLLLLUDUDUDRRR',{4:120,7:40,8:50,9:70},260)
writer('W','RegWrite','W_Dest')
match('D_WA','W_CAN','W_Dest','D_RS')
match('D_WB','W_CAN','W_Dest','D_RT')
mux('D_A','R1','RegData','D_WA')
mux('D_B','R2','RegData','D_WB')
both('D_Advance','D_V',inv('DK_OK','Stall'))
column(3,'ID   /   读端口使用条件')
for j in [0,1,2,5,9,10,11]:
    constant('K'+str(j),4,j)
    eq('T'+str(j),'D_Type','K'+str(j),4)
inv('D_UseA',either('SkipA',either('S_A0','T0','T5'),either('S_A1','T10','T11')))
constant('BR',2,3)
eq('D_Br','D_NPC','BR',2)
either('D_UseB',either('U_B0','T1','T2'),'D_Br')
# A store needs rs in EX, but its rt is consumed in MEM (lecture 05-2, p72).
constant('JR',2,2);eq('D_Jr','D_NPC','JR',2)
either('D_Early','D_Jr','D_Br')
column(4,'ID   /   Load-use interlock')
eq('E_D0','E_Dest','Z5')
both('E_LV','E_V','E_Load')
both('E_Live','E_LV',inv('E_NZ','E_D0'))
match('DepA','D_UseA','E_Dest','D_RS')
match('DepB','D_UseB','E_Dest','D_RT')
both('LoadUse','E_Live',either('Dep','DepA','DepB'))
# Keep the 32-word program window from aliasing address 0x3080 to 0x3000
# while the youngest instruction drains. A branch in slot 31 may still redirect.
split('PC',[('F_Low',2),('',5),('F_Page',25)])
constant('PAGE',25,0x3000 >> 7)
constant('Z2',2,0)
eq('F_InPage','F_Page','PAGE',25)
eq('F_Aligned','F_Low','Z2',2)
both('F_Bounds','F_InPage','F_Aligned')
text(x-20,y+40,'IF within 0x3000 – 0x307C',15)
column(5,'ID   /   Interlock')
both('E_Writes','E_V','E_RegWr')
both('E_CanWr','E_Writes','E_NZ')
both('E_Dep','E_CanWr','Dep')
both('M_Live','M_CAN','M_Load')
for op,regname in [('A','RS'),('B','RT')]:
    match('DM_'+op,'D_Use'+op,'M_Dest','D_'+regname)
    both('DM_Fwd'+op,'M_Bypass','DM_'+op)
either('DM_Dep','DM_A','DM_B')
both('M_Late','M_Live','DM_Dep')
either('WaitData','E_Dep','M_Late')
both('WaitID','D_Early','WaitData')
either('Interlock','LoadUse','WaitID')
both('Stall','D_V','Interlock')
text(x-20,y+40,'Hold PC + IF/ID',15)
text(x-20,y+80,'Clear ID/EX.Valid',15)
column(6,'ID   /   Compare + redirect')
mux('D_CA','D_A','M_Result','DM_FwdA')
mux('D_CB','D_B','M_Result','DM_FwdB')
eq('D_Equal','D_CA','D_CB',32)
inv('D_Diff','D_Equal')
mux('D_Cond','D_Equal','D_Diff','T9',1)
eq('D_Seq','D_NPC','Z2',2)
inv('D_JB','D_Seq')
inv('D_Direct','D_Br')
either('D_Ok','D_Direct','D_Cond')
both('D_Redir','D_JB','D_Ok')
both('Flush','D_Advance','D_Redir')
sub('NPC',['D_Target','D_PC','D_I26','D_CA','D_I16','D_NPC','D_Cond'],'LRRRRRR',{j:20+(j%2)*90 for j in range(1,7)},190)
text(x-20,y+50,'Taken: invalidate IF only',15)
column(7,'ID / EX   ·   数据')
for label,w in [('PC',32),('IR',32),('RS',5),('RT',5),('A',32),('B',32),('Imm',32),('Dest',5)]:
    reg('E_'+label,'D_'+label,w)
reg('E_V','D_Advance',1)
column(8,'ID / EX   ·   控制')
for label,w in [('Type',4),('RegWr',1),('Src',1),('Store',1),('Load',1),('Link',1)]:
    reg('E_'+label,'D_'+label,w)
add4('E_PC4','E_PC')

column(9,'03   EX   /   Forwarding')
writer('M','M_Write','M_Dest')
both('M_Bypass','M_CAN',inv('M_NotLoad','M_Load'))
for d,r in [('A','RS'),('B','RT')]:
    match('FW_'+d,'W_CAN','W_Dest','E_'+r)
    match('FM_'+d,'M_Bypass','M_Dest','E_'+r)
    mux('E_W'+d,'E_'+d,'RegData','FW_'+d)
    mux('E_F'+d,'E_W'+d,'M_Result','FM_'+d)
column(10,'EX   /   ALU + link')
mux('E_OpB','E_FB','E_Imm','E_Src')
sub('ALU',['E_Type','E_FA','E_OpB','E_ALU','E_Zero'],'LLLRR',{4:120},140)
mux('E_Result','E_ALU','E_PC4','E_Link')
column(11,'EX / MEM   ·   访存寄存器')
for label,w in [('V',1),('PC',32),('IR',32),('ALU',32),('FB',32),('RT',5),('Dest',5),('Result',32),('RegWr',1),('Store',1),('Load',1)]:
    reg('M_'+label,'E_'+label,w)
column(12,'04   MEM   /   DM')
both('M_Write','M_V','M_RegWr')
both('MemWrite','M_V','M_Store')
both('MemRead','M_V','M_Load')
match('WM_Rt','W_CAN','W_Dest','M_RT')
both('WM_Bypass','MemWrite','WM_Rt')
mux('M_WD','M_FB','RegData','WM_Bypass')
sub('DM',['M_ALU','M_WD','MemWrite','clk','reset','M_RD'],'LLDDDR',{3:60,4:100},220)
mux('M_Value','M_Result','M_RD','M_Load')
split('M_ALU',[('',2),('WordIndex',5),('',25)])
text(x-20,y+45,'M_ALU[6:2] → DM',16)
text(x-20,y+85,'WB / M_FB → WD',16)
column(13,'MEM / WB   ·   写回寄存器')
for label,w in [('V',1),('PC',32),('IR',32),('Dest',5),('RegWr',1)]:
    reg('W_'+label,'M_'+label,w)
reg('RegData','M_Value')
both('RegWrite','W_V','W_RegWr')
column(14,'05   WB   /   观测端口')
for label,w,signal in [
    ('Instr',32,'Instr'),('RegWrite',1,'RegWrite'),('RegAddr',5,'W_Dest'),('RegData',32,'RegData'),
    ('MemWrite',1,'MemWrite'),('MemRead',1,'MemRead'),('MemAddr',5,'WordIndex'),('MemData',32,'M_WD'),
    ('FetchPC',32,'PC'),('DValid',1,'D_V'),('EValid',1,'E_V'),('MValid',1,'M_V'),('WValid',1,'W_V'),
    ('Stall',1,'Stall'),('Flush',1,'Flush'),('WBPC',32,'W_PC'),('WBInstr',32,'W_IR')]:
    io(label,w,True,signal)
missing=set(inputs)-set(drivers)
assert not missing, missing
def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument('--out', type=Path, default=BASE/'wired', help='Independent import directory')
    options = cli.parse_args()
    drawing.generate(ROOT,TOP,components,widths,MODELS/'pipe.json',options.out)

if __name__ == '__main__':
    main()
