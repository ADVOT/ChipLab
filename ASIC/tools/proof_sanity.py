"""Inject guarded one-bit faults at four distinct physical cut boundaries.
Never edit either CPU, the clean GRF netlist, or any proof's source files.
"""
from formal import prepare, miter, SWEEP
from foundation import *

TARGETS={'next':'CL_next_state','clock':'CL_clock_pins',
         'clear':'CL_reset_active','external':'rd1'}

def mutated(source,port):
    doc=load(source)
    m=doc['modules']['impl'];pins=m['ports'];cells=m['cells']
    if pins[port]['direction']!='output':raise ValueError(port)
    i=max(x for net in m['netnames'].values() for x in net['bits'] if type(x)==int)+1
    def gate(name,op,a,b,y):
        if name in cells:raise ValueError(name)
        cells[name]={'hide_name':0,'type':'$_'+op+'_','parameters':{},'attributes':{},
            'port_directions':{'A':'input','B':'input','Y':'output'},'connections':{'A':[a],'B':[b],'Y':[y]}}
    def src(k,n=0):return pins[k]['bits'][n]
    # The incorrect result is visible only with we AND wd[31]. It must be
    # rediscovered independently in the SAT witness for each mutated output.
    gate('guard','AND',src('we'),src('wd',31),i)
    gate('invert_one','XOR',src(port),i,i+1)
    pins[port]['bits'][0]=m['netnames'][port]['bits'][0]=i+1
    return doc

def run():
    d=Design('grf');out=ASIC/'runs'/'controls'
    d.root=BASE/'controls'/'sat'
    d.root.mkdir(parents=True,exist_ok=True);out.mkdir(parents=True,exist_ok=True)
    gate=d.out/'routed.v'
    ff,reset,ports=prepare(d,gate,'baseline',True)
    if len(ff)!=992 or ff!=reset:raise ValueError('wrong GRF')
    report={'design':d.name,'rtl':digest(d.rtl),'netlist':digest(gate),
            'liberty':digest(TT),'primitives':digest(SRC/'primitives.v'),'script':digest(Path(__file__)),
            'formal':digest(Path(__file__).with_name('formal.py')),'state':len(ff),'sweep':SWEEP,
            'yosys':subprocess.check_output(['yosys','-V'],text=True).strip(),'trials':{}}
    orig=d.root
    for test,port in {'clean':None,**TARGETS}.items():
        d.root=orig/test;d.root.mkdir(exist_ok=True)
        shutil.copyfile(orig/'gold.cut.json',d.root/'gold.cut.json')
        if port:save(d.root/'impl.cut.json',mutated(orig/'impl.cut.json',port),None)
        else:shutil.copyfile(orig/'impl.cut.json',d.root/'impl.cut.json')
        sec=d.run_yosys(miter(True,bool(port)),'check')
        log=(d.root/'check.log').read_text(errors='replace')
        case={'port':port,'seconds':sec,'files':{}}
        files=['check.log','check.ys']
        if port:
            if 'SAT proof finished - model found: FAIL!' not in log:raise ValueError(test+' undetected')
            data=load(d.root/'witness.json')
            waves={s['name']:s['data'][0] if s.get('data') else s['wave'][0] for s in data['signal']}
            if any(waves[k][0]!='1' for k in ['in_we','in_wd','trigger']):raise ValueError('guard not reproduced '+test)
            files+=['witness.json']
            case['status']='counterexample'
        else:
            if 'SAT proof finished - no model found: SUCCESS!' not in log:raise ValueError('false positive')
            case['status']='equivalent'
        for file in files:
            p=out/(test+'-'+file);shutil.copyfile(d.root/file,p)
            case['files'][p.name]=digest(p)
        report['trials'][test]=case
        print('PASS',test,port,case['status'],sec,flush=True)
    report['status']='PASS'
    save(out/'proof-sanity.json',report)

if __name__=='__main__':run()
