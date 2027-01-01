"""Prove one-clock transition and all outputs with Yosys SAT, including reset and clock.

Use a cut at every corresponding FF's Q, free to take *any* binary value. Both
sides must see the same primary inputs and prior state. Compare every D, clock
and active reset as well as the ports. Reject unexpected state elements, changed
edge polarity, different reset values or missing bits; no initial values assumed.
"""
from foundation import *
import argparse
import re

def cut(design,side,output):
    # Only modules with the explicitly supported primitive state may be cut.
    flops={}
    qlabels={}
    for label,net in design['netnames'].items():
        m=re.fullmatch(r'([IU]\d+)\.(Y|Q)',label)
        if m:
            qlabels.setdefault(net['bits'][0],[]).append(m[1])
    for name,cell in list(design['cells'].items()):
        kind=cell['type']
        if kind=='$scopeinfo':
            del design['cells'][name];continue
        primitive=re.fullmatch(r'\$_DFF_P(?:([PN])0)?_',kind)
        if primitive:
            c=cell['connections']
            c['CLK']=c['C']
            kind='$adff' if primitive[1] else '$dff'
            if primitive[1]:c['ARST']=c['R']
            cell['parameters']={'WIDTH':'1','CLK_POLARITY':'1','ARST_VALUE':'0',
                                  'ARST_POLARITY':'1' if primitive[1]=='P' else '0'}
        if kind not in ('$adff','$dff'):
            if not kind.startswith('$') or any(s in kind.lower() for s in ('ff','latch','mem','fsm','anyseq','anyconst','sr','assert','assume')):
                raise ValueError(f'{side}: unexpected cell {name} ({kind})')
            continue
        pins=cell['connections']
        attrs=cell['parameters']
        if int(attrs['WIDTH'],2)!=1 or int(attrs['CLK_POLARITY'],2)!=1:
            raise ValueError('edge/width mismatch '+name)
        q=pins['Q'][0]
        m=re.search(r'\\([IU]\d+)\.',name)
        if m: tag=m[1]
        else:
            tags=set(qlabels.get(q,[]))
            if len(tags)!=1:raise ValueError(f'cannot bind {name} {tags}')
            tag=next(iter(tags))
        if tag in flops:raise ValueError('duplicate FF '+tag)
        if kind=='$adff' and int(attrs['ARST_VALUE'],2)!=0:
            raise ValueError('asynchronous set not in the classroom model')
        reset= pins['ARST'][0] if kind=='$adff' else None
        positive=int(attrs.get('ARST_POLARITY','1'),2)
        flops[tag]=(q,pins['D'][0],pins['CLK'][0],reset,positive)
        del design['cells'][name]
    if design.get('memories') or design.get('processes'):
        raise ValueError('unexpected behavioral state')
    if any(v not in ('0','1') for cell in design['cells'].values() for bus in cell['connections'].values() for v in bus if type(v)==str):
        raise ValueError(side+' contains X/Z literal(s) at logic pins')
    ports=design['ports']
    def vector(name,kind,bits):
        if bits:
            if name in ports or name in design['netnames']:raise ValueError(name)
            ports[name]={'direction':kind,'bits':bits}
            design['netnames'][name]={'hide_name':0,'bits':bits,'attributes':{}}
    nxt=max([bit for net in design['netnames'].values() for bit in net['bits'] if type(bit)==int]+[1])+1
    ff=sorted(flops)
    resets=[tag for tag in ff if flops[tag][3] is not None]
    active=[]
    for tag in resets:
        v=flops[tag][3]
        if not flops[tag][4]:
            design['cells']['active_'+tag]={'hide_name':0,'type':'$not','parameters':{
                'A_WIDTH':'0'*31+'1','Y_WIDTH':'0'*31+'1','A_SIGNED':'0'*32},
                'attributes':{},'port_directions':{'A':'input','Y':'output'},'connections':{'A':[v],'Y':[nxt]}}
            v=nxt;nxt+=1
        active.append(v)
    vector('CL_prior_state','input',[flops[t][0] for t in ff])
    vector('CL_next_state','output',[flops[t][1] for t in ff])
    vector('CL_clock_pins','output',[flops[t][2] for t in ff])
    vector('CL_reset_active','output',active)
    design['attributes']={}
    for n in design['netnames'].values():
        n['attributes']={}
    save(output,{'modules':{side:design}},None)
    return ff,resets,{k:(x['direction'],len(x['bits'])) for k,x in ports.items()}

SWEEP="strash;&get,-n;&fraig,-C,200,-P,0,-R,4,-I,300,-v;&put;map"

def miter(sweep=False,counterexample=False):
    # Structural hashing + proved local equivalences. Candidates from random
    # simulation are *never* proof. Unresolved classes stay in the SAT query.
    # Small pattern batches avoid allocating a quadratic table for RAM bits.
    reduce=("opt_clean\nopt_expr\ntechmap\nopt_clean\nabc -g AND -script +"+SWEEP+
            "\nopt_clean\nopt_expr\nopt_clean") if sweep else "opt -full"
    mode="-falsify -dump_json witness.json" if counterexample else "-verify"
    return f"""read_json gold.cut.json
read_json impl.cut.json
check -assert
miter -equiv -flatten gold impl check_all
hierarchy -check -top check_all
{reduce}
check -assert
sat {mode} -prove trigger 0 -show-inputs -show-outputs check_all
"""

def prepare(d,gate,tag,clean_library=False):
    if not TT.is_file():raise ValueError('missing SKY130 Liberty')
    gold=f'read_verilog {SRC}/primitives.v {d.rtl}'
    impl=f'read_liberty -ignore_miss_func -ignore_miss_dir -ignore_miss_data_latch {TT}\nread_verilog {gate}'
    # Yosys 0.72 also expands the unused Liberty complementary state name
    # into an unconnected FF plus an inverter. Clean each library cell in
    # isolation, BEFORE importing the design. Do not discard any state of
    # the CPU, including unobserved storage. Every physical FF is still cut.
    if clean_library:impl=impl.replace('\nread_verilog ','\nopt_clean\nread_verilog ')
    specs=[]
    for side,reader in [('gold',gold),('impl',impl)]:
        script=f'''{reader}
hierarchy -check -top {d.name}
proc
flatten
dffunmap
write_json {side}.raw.json
'''
        d.run_yosys(script,tag+'_'+side)
        data=load(d.root/(side+'.raw.json'))['modules'][d.name]
        specs.append(cut(data,side,d.root/(side+'.cut.json')))
        del data  # release raw cell/attribute trees before running the miter
    if specs[0]!=specs[1]:
        for i in (0,1):
            if specs[0][i]!=specs[1][i]:
                raise ValueError(f'FF/reset mapping mismatch: {sorted(set(specs[0][i])^set(specs[1][i]))[:12]}')
        raise ValueError('different external ports')
    return specs[0]

def prove(d,gate=None,tag='mapped'):
    if not gate:
        # The P&R checkpoint under d.root may intentionally predate a logic ECO.
        # Bind the miter to the delivered map that synthesis actually certified.
        gate=d.out/'mapped.v'
        stamp=load(d.out/'synthesis.json')
        if digest(gate)!=stamp['verilog'] or digest(d.rtl)!=stamp['rtl'] or digest(TT)!=stamp['liberty']:
            raise ValueError('rebuild synthesis before formal verification')
    else:gate=Path(gate).resolve()
    start=time.monotonic()
    ff,rst,ports=prepare(d,gate,tag,d.key in SOC_IDS or 'Yosys 0.72' in subprocess.check_output(['yosys','-V'],text=True))
    # Compare with all primary and prior state bits free.
    script=miter(d.key in SOC_IDS)
    fn='proof_'+tag
    d.run_yosys(script,fn)
    log=(d.root/(fn+'.log')).read_text(errors='replace')
    if 'SAT proof finished - no model found: SUCCESS!' not in log:raise ValueError('solver did not certify equivalence')
    inbits=sum(n for k,(io,n) in ports.items() if io=='input' and not k.startswith('CL_'))
    outbits=sum(n for k,(io,n) in ports.items() if io=='output' and not k.startswith('CL_'))
    report={'result':'PASS','method':'Yosys SAT, all prior Q and external input combinations, combinational transition miter',
        'rtl':digest(d.rtl),'primitives':digest(SRC/'primitives.v'),'liberty':digest(TT),'implementation':digest(gate),
        'design':d.name,'yosys':subprocess.check_output(['yosys','-V'],text=True).strip(),
        'reduction':'ABC '+SWEEP if d.key in SOC_IDS else 'Yosys opt -full','stateBits':len(ff),'clockPins':len(ff),'asyncResetBits':len(rst),'primaryInputs':inbits,
        'primaryOutputs':outbits,'log':digest(d.root/(fn+'.log')),'elapsed':round(time.monotonic()-start,3)}
    save(d.root/(fn+'.json'),report)
    for suffix in ['.json','.log','.ys']:
        d.stash(d.root/(fn+suffix))
    print(f'PASS SAT {d.key}/{tag}: inputs={inbits} Q=D checks={len(ff)} CLK={len(ff)} RESET={len(rst)} outputs={outbits} time={report["elapsed"]}s',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='*')
    ap.add_argument('--routed',action='store_true')
    args=ap.parse_args()
    for k in args.designs or IDS:
        d=Design(k)
        if args.routed:prove(d,d.out/'routed.v','routed')
        else:prove(d)
