"""SAT proof of course DTLB logic extracted from each *actual* RTL, not
a restatement of that logic. All 324 state bits, VPN, ASID, physical page,
VM, flags, permission data, reset, chosen operation and bus grant are free.
The cut is at the decoded-operation interface. This is not a proof of the
whole MIPS ISA. Counterexample mode injects the former TLBP-only selector.
"""
from foundation import *
import re,argparse

def require(value,label):
    if not value:raise ValueError(label)

def generate(d,path,negative):
    block=load(d.src/'dtlb.json')
    blueprint=load(d.src/'fabric.json')
    require(digest(d.rtl)==blueprint['rtlSha']==block['rtlSha'],'stale inputs')
    w=block['wires']
    require(w['opcode4']==[w['ir'][30]],'instruction key')
    rows={f'U{k:06}':x for k,x in enumerate(blueprint['cells']) if x[2]==block['owner']}
    require([x[0] for x in rows.values()]==list(range(block['first'],block['end'])),'missing DTLB gate')
    state=sum((w['slot'+str(k)] for k in range(8)),[])+w['tlb_lru']
    require(len(set(state))==len(state)==324,'storage')
    specs={'va':32,'hi':32,'lo':32,'idx':32,'vm':1,'opcode4':1,'load':1,'store':1,'wi':1,'wr':1,'accepted':1}
    bindings={0:"1'b0",1:"1'b1"}
    for name,size in specs.items():
        require(len(w[name])==size,name)
        for k,node in enumerate(w[name]):
            if node<2:continue
            require(node not in bindings,'overlap '+str(node))
            bindings[node]=name+(f'[{k}]' if size>1 else '')
    code=[];after={}
    for k,q in enumerate(state):
        require(q not in bindings,'unintended state input')
        bindings[q]=f'q[{k}]'
    observed=set();driven=set();used=set();muxes=0
    for line in d.rtl.read_text().splitlines():
        m=re.match(r'  CL_(\w+) (U\d+) \((.*)\);',line)
        if not m or m[2] not in rows:continue
        name=m[2];cell=rows[name];require(name not in observed,name)
        observed.add(name);pins=dict(re.findall(r'\.(\w+)\((\w+)\)',m[3]))
        y=cell[4]
        require(pins.pop('Y')==f'n{y}',name+' output')
        for k,arg in pins.items():
            i='ABCK'.index(k)
            require(arg==('reset_n' if m[1]=='FlipFlop' and k=='C' else 'n'+str(cell[5+i])),name+' '+k)
            if k!='K' and arg!='reset_n':used.add(int(arg[1:]))
        if m[1]=='FlipFlop':
            require(y in state and pins['K']=='n'+str(blueprint['clk']) and pins['C']=='reset_n','sequential boundary')
            after[y]=f"(reset_n ? ({pins['B']} ? {pins['A']} : n{y}) : 1'b0)"
        else:
            if pins.get('C')==f"n{w['opcode4'][0]}":muxes+=1
            require(y not in bindings and y not in driven,'multiple drivers')
            driven.add(y);code.append(line)
    require(observed==set(rows) and set(after)==set(state) and muxes==24,'incomplete implementation')
    require(not used-driven-set(bindings),'unmodelled fan-in '+str(used-driven-set(bindings)))
    def cat(seq):return '{'+','.join(reversed(seq))+'}'
    def bits(seq):return cat(['n'+str(n) for n in seq])
    selector='(intent==3)' if negative else '(intent>=3)'
    lines=[f"""module check_dtlb(input [323:0] q,input [31:0] va,hi,lo,idx,input [2:0] intent,
    input reset_n,vm,grant,output bad,output [2:0] chosen,expected,
    output [3:0] badGroups);
wire opcode4={selector};
wire load=intent==1, store=intent==2, wi=intent==4, wr=intent==5;
wire accepted=grant&&(load||store);
"""]
    for n,v in bindings.items():lines.append(f'wire n{n}={v};')
    for n in sorted(driven):lines.append(f'wire n{n};')
    lines+=code
    lines.append('wire [323:0] observed_next='+cat([after[k] for k in state])+';')
    lines.append("""// Independent behavioral two-way reference, explicitly indexed.
wire [31:0] key = intent>=3 ? hi : {va[31:8],hi[7:0]};
wire [1:0] group_id=key[9:8];
wire [3:0] recency=q[323:320];
wire [39:0] pair0=q[group_id*40+:40],pair1=q[(group_id+4)*40+:40];
wire h0=pair0[39] && pair0[31:8]==key[31:8] && (pair0[32] || pair0[7:0]==key[7:0]);
wire h1=pair1[39] && pair1[31:8]==key[31:8] && (pair1[32] || pair1[7:0]==key[7:0]);
wire good=h0||h1;
wire second=!h0&&h1;
wire [39:0] matched=second ? pair1 : pair0;
wire evict=(!pair0[39]) ? 0 : ((!pair1[39]) ? 1 : recency[group_id]);
assign expected=wr ? {evict,hi[9:8]} : idx[2:0];
wire walk=vm&&(load||store);
wire [31:0] address={20'b0,(vm ? matched[38:35] : va[11:8]),va[7:0]};
wire [39:0] inserted={1'b1,lo[11:8],lo[2:0],hi};
wire [323:0] next_spec;""")
    for k in range(8):
        lines.append(f"assign next_spec[{k*40}+:40]= !reset_n ? 40'd0 : ((wi||wr) && expected=={k} ? inserted : q[{k*40}+:40]);")
    for k in range(4):
        lines.append(f"assign next_spec[{320+k}]= !reset_n ? 1'b0 : ((wi||wr) && expected[1:0]=={k} ? !expected[2] : (accepted && vm && group_id=={k} ? !second : recency[{k}]));")
    signals={'tlb_set':'group_id','match0':'h0','match1':'h1','duplicate':'h0&&h1','tlb_way':'second',
        'tlb_hit':'good','resolved':'matched','tlb_victim':'evict','tlb_lookup':'walk',
        'tlb_miss':'walk&&!good','tlb_invalid':'walk&&good&&!matched[33]',
        'tlb_mod':'vm&&store&&good&&matched[33]&&!matched[34]','physical':'address'}
    lines.append('assign chosen='+bits(w['tlb_target'])+';')
    lines.append('assign badGroups[0]=chosen!=expected;')
    lines.append('assign badGroups[1]=observed_next[319:0]!=next_spec[319:0];')
    lines.append('assign badGroups[2]=observed_next[323:320]!=next_spec[323:320];')
    lines.append('assign badGroups[3]='+' ||\n'.join('('+bits(w[n])+'!=('+value+'))' for n,value in signals.items())+';')
    lines.append('assign bad=|badGroups;\nendmodule')
    path.write_text('\n'.join(lines)+'\n')
    return dict(gates=len(rows),stateBits=len(after),verifiedSelectPins=muxes)

def prove(key):
    d=Design(key);work=d.root/'dtlb';work.mkdir(exist_ok=True)
    cert={}
    for negative in (False,True):
        name='legacy-selector' if negative else 'translation'
        top=work/(name+'.sv')
        tally=generate(d,top,negative)
        # The negative control must fail specifically on replacement, not
        # merely by exposing an invalid address in an idle debug signal.
        mode='-falsify -set intent 5 -set reset_n 1 -dump_json legacy-counterexample.json -prove badGroups[0] 0' if negative else '-verify -prove bad 0'
        ys=work/(name+'.ys')
        ys.write_text(f"""read_verilog -sv {SRC/'primitives.v'} {top.name}
hierarchy -check -top check_dtlb
proc
flatten
opt -full
check -assert
techmap
opt
abc -g AND
opt_clean
check -assert
sat {mode} -show-inputs -show-outputs check_dtlb
""")
        log=work/(name+'.log')
        elapsed=cmd(['yosys','-Q','-s',ys.name],work,log.name)
        text=log.read_text()
        msg='model found: FAIL!' if negative else 'no model found: SUCCESS!'
        warnings=[ln for ln in text.splitlines() if 'Warning:' in ln and not ln.startswith('ABC: Warning: The network is combinational (')]
        require(msg in text and not warnings,('Unexpected SAT outcome',warnings[:2]))
        files=[top,ys,log]+([work/'legacy-counterexample.json'] if negative else [])
        cert[name]=dict(result='COUNTEREXAMPLE' if negative else 'PASS',elapsed=elapsed,
            files={p.name:digest(d.stash(p,'dtlb-'+p.name)) for p in files})
        print(d.key,name,cert[name]['result'],tally,elapsed,flush=True)
    save(d.out/'dtlb-proof.json',dict(**tally,result='PASS',analysis=cert,
        sources={str(s.relative_to(ASIC)):digest(s) for s in [Path(__file__),d.rtl,d.src/'dtlb.json',d.src/'fabric.json',SRC/'primitives.v']}))

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('designs',nargs='*')
    for key in ap.parse_args().designs or SYSTEM_IDS+SOC_IDS:prove(key)
