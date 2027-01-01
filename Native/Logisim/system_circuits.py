"""Executable Logisim 2.7.1 sheets for the seven new, connected processor sections.
Each primitive has a route to its RTL U name and a real component terminal.
These sheets do not replace the original classroom schematics.
"""
from pathlib import Path
from xml.etree import ElementTree as ET
import json, hashlib
from collections import Counter

NATIVE=Path(__file__).resolve().parents[1]
ASIC=NATIVE.parent/'ASIC'
ROOT=NATIVE/'Models'
V=ASIC/'benches'/'extended'
GN=['Buffer','NOT Gate','AND Gate','OR Gate','XOR Gate','Multiplexer','NAND Gate','NOR Gate','Register']
ARG=[1,1,2,2,2,3,2,2,4]
# Canonical A/B/C/CLK. The Register factory returns Q,D,CLK,R,EN.
POS=[ [(-20,0)], [(-30,0)], [(-30,-10),(-30,10)], [(-30,-10),(-30,10)],
      [(-40,-10),(-40,10)], [(-30,-10),(-30,10),(-20,20)],
      [(-40,-10),(-40,10)], [(-40,-10),(-40,10)], [(-30,0),(-30,10),(-10,20),(-20,20)] ]
TITLE={'PrivDecode':'特权指令及扩展译码','DataBus':'数据总线与等待','CP0':'系统控制寄存器',
       'Exceptions':'同步异常及优先级','DTLB':'两路组相联地址转换','Interrupts':'请求锁存与中断裁决','Retirement':'提交与重定向'}
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def loc(x,y):return f'({x},{y})'
def build(key):
    boundary=V/(key+'.boundary.json');origin=ASIC/'src'/key/'fabric.json'
    cut=json.loads(boundary.read_bytes());meta=json.loads(origin.read_bytes())
    assert meta['rtlSha'].lower()==sha(origin.parent/(meta['top']+'.v'))
    design='Single-System' if key=='corex' else 'Pipeline-System'
    circ=ROOT/(design+'.circ')
    root=ET.parse(ROOT/meta['logisim']).getroot()
    for old in root.findall('circuit'):root.remove(old)
    root.find('main').set('name',design)
    # Missing connections must never act like logical don't-cares.
    root.find("options/a[@name='gateUndefined']").set('val','error')
    top=ET.SubElement(root,'circuit',name=design)
    ET.SubElement(top,'a',name='circuit',val=design)
    def add(kind,x,y,lib,**props):
        c=ET.SubElement(top,'comp',lib=str(lib),loc=loc(x,y),name=kind)
        for item,v in props.items():ET.SubElement(c,'a',name=item,val=str(v))
    def text(x,y,s,size=14,bold=True):
        add('Text',x,y,6,text=s,font='SansSerif '+('bold' if bold else 'plain')+' '+str(size),halign='left',valign='base')
    placed={};driven=Counter();sinks=Counter()
    def lead(x,y,n,face='east',length=30,src=False):
        dx,dy={'east':(-length,0),'west':(length,0),'north':(0,length)}[face]
        assert all(v%10==0 for v in (x,y,dx,dy)),(x,y,face)
        assert (x+dx,y+dy) not in placed
        placed[x+dx,y+dy]=n
        (driven if src else sinks)[n]+=1
        ET.SubElement(top,'wire',{'from':loc(x,y),'to':loc(x+dx,y+dy)})
        add('Tunnel',x+dx,y+dy,0,width=1,label=f'N{n}',facing=face)
    def human(n):
        return cut['named'].get(str(n),'')
    text(80,65,design+'    /    '+meta['top'],26)
    text(80,103,'系统扩展电路  ·  N 为网络编号，U 为对应 RTL 实例。切换输入后等待稳定，上升沿写入，rst 高有效。',18)
    text(80,136,'输入来自原 CPU、Cache 和总线边界。片内七个区域依靠同名隧道连接。向下滚动查看各区。',16,False)
    for n in (0,1):
        x=1300+n*240
        add('Constant',x,90,0,width=1,value='0x'+str(n))
        lead(x,90,n,'west',src=True)
    y=210
    def pins(y,nets,is_out):
        text(80,y,'边界输出   /   OUT' if is_out else '边界输入   /   IN',18)
        for k,n in enumerate(nets):
            ix,iy=k%32,k//32
            x=230+ix*520;py=y+60+iy*50
            add('Pin',x,py,0,width=1,facing='west' if is_out else 'east',label='N'+str(n),
                output='true' if is_out else 'false',tristate='false',labelloc='east' if is_out else 'west')
            lead(x,py,n,'east' if is_out else 'west',src=not is_out)
            text(x+134,py+6,human(n) or ('N'+str(n)),16,False)
        return y+100+50*((len(nets)+31)//32)
    y=pins(y,cut['external'],False)
    y=pins(y,cut['observed'],True)
    index={};sections=[]
    for seq,part in enumerate(cut['sections'],1):
        name=meta['parents'][str(part)].split('/')[-1].split('@')[0]
        gates=[(j,row) for j,row in enumerate(meta['cells']) if row[2]==part]
        assert gates and name in TITLE
        text(80,y,f'{seq:02}   {name}    ·    {TITLE[name]}    /    {len(gates)} 个单元',23)
        sections.append({'name':name,'y':y,'count':len(gates)})
        y+=80
        for k,(ordinal,(canonical,kind,owner,lane,n,*args)) in enumerate(gates):
            x=250+(k%40)*420;py=y+k//40*180
            tag=f'U{ordinal:06}'
            assert n not in index
            index[n]=(x,py,tag,canonical,kind,owner,lane)
            attr={'width':1}
            lib=1
            if kind==5:lib=2;attr.update(select=1,enable='false')
            elif kind==8:
                lib=4
                assert args[3]==meta['clk'] and args[2]==meta['rst']
            elif kind!=0:
                attr['size']=30
                if kind>=2:attr['inputs']=2
            add(GN[kind],x,py,lib,**attr)
            lead(x,py,n,'west',src=True)
            for j,(dx,dy) in enumerate(POS[kind]):
                if kind==8 and j==1:lead(x+dx,py+dy,args[j],length=120)
                elif dy==20:lead(x+dx,py+dy,args[j],'north',90 if kind==8 and j==2 else 20)
                else:lead(x+dx,py+dy,args[j])
            text(x-152,py-32,tag+'    '+(human(n) or f'N{n}'),13)
        y+=180*((len(gates)+39)//40)+40
    assert set(index)==set(cut['checks'])
    assert all(v==1 for v in driven.values()) and set(sinks)<=set(driven)
    assert set(driven)==set(index)|set(cut['external'])|{0,1}
    ET.indent(root)
    ET.ElementTree(root).write(circ,xml_declaration=True,encoding='UTF-8')
    tap=V/(key+'.terminals.tsv')
    with tap.open('w',encoding='utf8',newline='\n') as f:
        print(cut['clk'],cut['rst'],len(cut['external']),len(index),sum(1 for x in index.values() if x[4]==8),file=f)
        print(*cut['external'],file=f)
        for n in cut['checks']: print(n,*index[n],sep='\t',file=f)
    report={'sheet':circ.name,'sha256':sha(circ),'rtl':meta['rtlSha'],'fabric':sha(origin),'boundary':sha(boundary),
            'vectors':sha(V/(key+'.edges.gz')),'terminals':sha(tap),'inputBits':len(cut['external']),
            'outputBits':len(cut['observed']),'gates':len(index),'sections':sections}
    (V/(key+'.sheet.json')).write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')
    print(key,circ.stat().st_size,'bytes',len(index),'gates',len(placed),'tunnels')
if __name__=='__main__':
    for part in ('corex','pipex'):build(part)
