"""Lower pipex sections to native Logisim registers, comparators and MUXes.

This file operates on the logical N/U graph, not a VCD recording. Grouping
never crosses section boundaries. For a bank the lane list is LSB first.
Comparator folding is deliberately limited to a complete conjunction of
distinct, consecutive bits of one input bus, each possibly complemented.
"""
from functools import lru_cache
from logisim_blocks import *
from system_fold import decode,selectors,associative,Ports
from system_circuits import GN,ARG,POS,TITLE

def input_nodes(row):return row[5:5+ARG[row[1]]]
def lower(group,rows,inputs,outputs,ids):
    # rows is keyed by driven N. Register feedback is cut only for the sort.
    users=Counter(m for r in rows.values()for m in input_nodes(r))
    users.update(m for bus in outputs.values()for m in bus)
    bits={n:(label,k)for label,net in inputs.items()for k,n in enumerate(net)}
    @lru_cache(None)
    def depth(n):
        if n not in rows or rows[n][1]==8:return 0
        return 1+max(depth(m)for m in input_nodes(rows[n]))
    def literal(n,root,leaves,removed):
        if n in bits:
            leaves.append((n,1));return True
        if n not in rows or (n!=root and users[n]!=1):return False
        row=rows[n]
        if row[1]==1 and row[5] in bits:
            removed.add(n);leaves.append((row[5],0));return True
        if row[1]!=2:return False
        removed.add(n)
        return all(literal(m,root,leaves,removed)for m in input_nodes(row))
    groups=[];taken=set();merges=defaultdict(list)
    def emit(op,result,operands,used,**attr):
        assert not (taken & set(used))
        taken.update(used)
        groups.append(dict(op=op,out=list(result),inputs=[list(x) for x in operands],
                           units=[ids[n] for n in used],**attr))
    # An incrementer is NOT(x0), then XOR(xi, carry) with the next carry
    # given by AND(xi, carry). All suppressed carries must be private.
    def increment(first,operand,title):
        start=operand[0]
        assert rows[first][1]==1 and input_nodes(rows[first])==[start]
        y=[first];used=[first];carry=start;p=first+1
        for i,x in enumerate(operand[1:],1):
            assert rows[p][1]==4 and input_nodes(rows[p])==[x,carry]
            y.append(p);used.append(p);p+=1
            if i==len(operand)-1:break
            assert rows[p][1]==2 and input_nodes(rows[p])==[x,carry] and users[p]==(2 if i+2<len(operand)else 1)
            carry=p;used.append(p);p+=1
        emit('Adder',y,[operand,[1]+[0]*(len(operand)-1),[0]],used,title=title)
    if group=='Retirement':increment(302272,inputs['M_PC'][2:],'PC[31:2] + 1')
    if group=='DataBus':increment(301658,[301643,301644],'wait + 1')
    if group=='Interrupts':increment(301694,list(range(301678,301694)),'commits + 1')
    for n in sorted(rows,key=depth,reverse=True):
        if n in taken or rows[n][1]!=2:continue
        leaves=[];cone=set()
        if not literal(n,n,leaves,cone) or len(leaves)<3 or cone & taken:continue
        if len({bits[s][0]for s,b in leaves})!=1:continue
        leaves.sort(key=lambda p:bits[p[0]][1])
        shift=bits[leaves[0][0]][1]
        if any(bits[s][1]!=i+shift for i,(s,b)in enumerate(leaves)):continue
        bus=bits[leaves[0][0]][0]
        val=sum(b<<i for i,(s,b) in enumerate(leaves))
        emit('Comparator',[n],[[s for s,b in leaves],[b for s,b in leaves]],sorted(cone),
             title=f'{bus}[{shift+len(leaves)-1}:{shift}] = 0x{val:X}')
    replacement={n:g['inputs'] for g in groups for n in g['out']}
    @lru_cache(None)
    def level(n):
        if n not in rows or rows[n][1]==8:return 0
        incoming=([v for b in replacement[n]for v in b] if n in replacement else input_nodes(rows[n]))
        return 1+max(level(v)for v in incoming)
    # A balanced OR of pairwise XOR followed by NOT is an equality test.
    # Retain every leaf if any partial comparison drives a second consumer.
    def different(n,pairs,internal):
        if n not in rows or n in taken or users[n]!=1:return False
        k=rows[n][1]
        internal.add(n)
        if k==4:
            pairs.append(input_nodes(rows[n]));return True
        return k==3 and all(different(u,pairs,internal) for u in input_nodes(rows[n]))
    for n,row in rows.items():
        if n in taken or row[1]!=1:continue
        pairs=[];internal={n}
        if not different(row[5],pairs,internal) or not 2<=len(pairs)<=32:continue
        emit('Comparator',[n],list(zip(*pairs)),sorted(internal),title=f'Equal   ·   {len(pairs)} bit')
    decode(groups,rows,taken,users,ids)
    selectors(rows,taken,users,inputs,level,emit)
    associative(rows,taken,users,inputs,depth,emit)
    for n,row in rows.items():
        if n in taken:continue
        k=row[1]
        # Only lanes with identical controls may share a Logisim component.
        if k in (8,0):
            ctrl=tuple(row[6:9])if k==8 else ()
            merges[k,ctrl,level(n) if k!=0 else -1].append(n)
        else:emit(GN[k],[n],[[m]for m in input_nodes(row)],[n])
    for (k,ctrl,_),ns in merges.items():
        ns.sort()
        for j in range(0,len(ns),32):
            lanes=ns[j:j+32]
            operands=[[rows[n][5]for n in lanes]]
            operands.extend([[n]for n in ctrl])
            for i,n in enumerate(lanes):
                assert [b[i] if len(b)>1 else b[0] for b in operands]==input_nodes(rows[n])
            emit(GN[k],lanes,operands,lanes)
    assert taken==set(rows)
    return sorted(groups,key=lambda q:(q['op'] not in ('Comparator','Register','Multiplexer'),
                                       len(q['out'])<2,min(q['units'])))

def gate(cell,name):
    op=cell['op'];out=name(cell['out']);args=[name(b)for b in cell['inputs']]
    width=len(cell['out'])
    if op=='Adder':
        return Unit(op,3,dict(width=width),[Socket(-4,-1,width,args[0]), Socket(-4,1,width,args[1]),
                    Socket(-2,-2,1,args[2],'U'), Socket(0,0,width,out,'R',True)])
    if op=='ROM':
        return table(out,args[0],len(cell['inputs'][0]),width,cell['values'])
    if op in ('AND Gate','OR Gate')and len(args)>2:
        q=len(args);dy=[j for j in range(-(q//2),q//2+1) if j!=0 or q%2]
        return Unit(op,1,dict(width=1,size=30,inputs=q),
                    [Socket(-3,y,1,a) for y,a in zip(dy,args,strict=True)]+[Socket(0,0,1,out,'R',True)])
    if op=='Comparator':
        y=-1 if cell.get('relation')=='gt' else 0
        w=len(cell['inputs'][0])
        return Unit(op,3,dict(width=w,mode='unsigned'),
            [Socket(-4,-1,w,args[0]),Socket(-4,1,w,args[1]),Socket(0,y,1,out,'R',True)])
    i=GN.index(op)
    if i==5:return mux(out,args[-1],*args[:-1],w=width)
    attrs=dict(width=width)
    if i not in (0,8):
        attrs['size']=30
        if i>=2:attrs['inputs']=2
    return Unit(op,4 if i==8 else 1,attrs,[
        Socket(x//10,y//10,width if j==0 or i!=8 else 1,args[j],'D' if y==20 else 'L')
        for j,(x,y)in enumerate(POS[i])]+[Socket(0,0,width,out,'R',True)])

def section(root,key,rows,inputs,outputs,ids,index):
    cells=lower(key,rows,inputs,outputs,ids)
    links=Ports(inputs,outputs,cells)
    sheet=circuit(root,key)
    stage=Panel(sheet)
    title=TITLE[key]
    columns=max(4,min(18,ceil((len(cells)*.60)**.5)))
    caption(sheet,6,5,key+'   ·   '+title,25)
    caption(sheet,68,5,'U 为源网表单元号，位序见 SoC 映射表',16)
    edge=63+columns*48
    external=[]
    for output,ports,x in ((False,inputs,24),(True,outputs,edge)):
        side=[]
        for j,(net,bus) in enumerate(ports.items()):
            ix,iy=stage.unit(pin(net,len(bus),output,links.name(bus)),x,18+12*j)
            side.append((net,len(bus),f'{ix},{iy}'))
        external.append(side)
    for j,group in enumerate(cells):
        x=75+j%columns*48;y=20+j//columns*21
        group['xy']=[x*10,y*10]
        label='U%06d'%group['units'][0]
        if 'title' in group:label+='    '+group['title']
        elif group['op']=='Multiplexer'and len(group['inputs'])>3:
            label+=f"    {len(group['inputs'])-1}:1 MUX   ·   {len(group['out'])} bit"
        elif len(group['out'])>1:label+=f"   {len(group['out'])} bit  ·  {links.name(group['out'])}"
        unit=gate(group,links.name)
        if group['op'] in ('Adder','ROM')or min(p.y for p in unit.pins)<=-3:
            caption(sheet,x-17,y-8,label,14)
            label=None
        stage.unit(unit,x,y,label)
    y0=21*ceil(len(cells)/columns)+29
    caption(sheet,51,y0-6,'总线拼接与拆位    /    低位在前',19)
    # Variable-height shelves for 1..32-bit branches.
    x=0;y=y0;h=0
    for tag,unit in sorted(links.packers,key=lambda p:-p[1].height):
        deep=unit.height if unit.kind=='Splitter' else 3
        if x==columns:x=0;y+=h+10;h=0
        stage.unit(unit,72+48*x,y+deep)
        h=max(h,deep);x+=1
    stage.verify()
    index[key]=dict(inputs=inputs,outputs=outputs,sourceCells=len(rows),symbols=len(cells),
                    kindCounts=Counter(c['op'] for c in cells),cells=cells,
                    lanes={label:list(bus)for bus,label in links.keys.items()})
    return surface(sheet,key,external[0],external[1],body=26,gap=3)
