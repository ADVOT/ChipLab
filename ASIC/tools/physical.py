"""Implement already-mapped SKY130 HD netlists with the LibreLane Classic backend."""
from foundation import *
import argparse
from datetime import datetime

# Targets in ns and floorplan density (percentage).
TARGET={
    'basics':(45,24),'adder':(120,30),'alu':(140,37),'grf':(95,37),
    'cpu':(220,36),'pipe':(140,36),'cache':(110,36),'bank':(155,34),'corex':(300,35),'pipex':(220,35),'mx1':(480,37),'mx5':(380,37)
}
def prepare(d,threads=8,overrides=None):
    report=load(d.out/'synthesis.json')
    if digest(d.out/'mapped.v')!=report['verilog'] or report.get('liberty')!=digest(TT):
        raise ValueError(f'unverified synthesis input for {d.key}')
    if digest(d.rtl)!=report['rtl']:raise ValueError('stale RTL input')
    if (d.root/'mapped.v').resolve()!=(d.out/'mapped.v').resolve():
        shutil.copyfile(d.out/'mapped.v',d.root/'mapped.v')
    # LibreLane's ODB utilities consume a top-level JSON description, even for
    # a soft-macro design without nested memory macros.
    d.run_yosys(f'''read_liberty -lib -ignore_miss_func {TT}
read_verilog mapped.v
hierarchy -check -top {d.name}
write_json header.raw.json
''','header')
    raw=load(d.root/'header.raw.json')
    save(d.root/'header.json',{'creator':raw['creator'],'modules':{d.name:raw['modules'][d.name]}},None)
    save(d.root/'initial.json',{'nl':str(d.root/'mapped.v'),'json_h':str(d.root/'header.json'),'metrics':{}})
    shutil.copyfile(SRC/'course.sdc',d.root/'course.sdc')
    per,density=TARGET[d.key]
    isseq=report['storage']>0
    cfg={
        'DESIGN_NAME':d.name,'VERILOG_FILES':['dir::mapped.v'],
        'PDK':'sky130A','STD_CELL_LIBRARY':'sky130_fd_sc_hd',
        'CLOCK_PORT':'clk' if isseq else None,'CLOCK_PERIOD':per,
        'PNR_SDC_FILE':'dir::course.sdc','SIGNOFF_SDC_FILE':'dir::course.sdc',
        'FP_CORE_UTIL':density,'PL_TARGET_DENSITY_PCT':density+14,
        'RUN_CTS':isseq,'RUN_POST_CTS_RESIZER_TIMING':isseq,
        'RUN_POST_GRT_RESIZER_TIMING':isseq,'RUN_POST_GPL_DESIGN_REPAIR':True,
        'RUN_FILL_INSERTION':True,'RUN_TAP_ENDCAP_INSERTION':True,'RUN_MCSTA':True,
        'RUN_SPEF_EXTRACTION':True,'RUN_ANTENNA_REPAIR':True,
        'RUN_MAGIC_STREAMOUT':True,'RUN_KLAYOUT_STREAMOUT':True,'RUN_KLAYOUT_XOR':True,
        'RUN_MAGIC_DRC':True,'RUN_KLAYOUT_DRC':True,'RUN_LVS':True,
        'OPENROAD_THREADS':threads,'STA_THREADS':min(threads,4),
        'RUN_EQY':False, # Independent SAT before and after physical implementation in formal.py
        'MAX_FANOUT_CONSTRAINT':12,'MAX_CAPACITANCE_CONSTRAINT':0.2,
        'MAX_TRANSITION_CONSTRAINT':0.75,'PRIMARY_GDSII_STREAMOUT_TOOL':'klayout',
        'GRT_ALLOW_CONGESTION':False,
    }
    if d.key in ('basics','adder'):
        edge=62 if d.key=='basics' else 106
        cfg.update(FP_SIZING='absolute',DIE_AREA=[0,0,edge,edge],
            PDN_VPITCH=22.08,PDN_HPITCH=21.76,PDN_VOFFSET=6.44,PDN_HOFFSET=5.44,
            PL_TARGET_DENSITY_PCT=34 if d.key=='basics' else 38)
    if d.key=='alu':cfg.update(PDN_VPITCH=78.2,PDN_HPITCH=78.20)
    if d.key not in ('basics','adder'):
        # A clock-delay macro used for a data fanout can violate slew at SS.
        # Reserve it for explicit designs and re-check actual routed estimates.
        cfg.update(EXTRA_EXCLUDED_CELLS=[CELL+'clkdlybuf4s*',CELL+'dlygate*',CELL+'dlymetal*'],
            RUN_POST_GRT_DESIGN_REPAIR=True,GRT_DESIGN_REPAIR_MAX_SLEW_PCT=25,
            GRT_DESIGN_REPAIR_MAX_CAP_PCT=20,DESIGN_REPAIR_MAX_SLEW_PCT=30)
    if d.key in ('grf','cpu','pipe','cache','bank','corex','pipex','mx1','mx5'):
        # Leave room for post-route detours and loads added by antenna fixes.
        # The final nine-corner STA always runs the original course.sdc.
        s=(SRC/'course.sdc').read_text()
        strict=s.replace('set_max_transition 0.75','set_max_transition 0.44') \
            .replace('set_max_capacitance 0.20','set_max_capacitance 0.105') \
            .replace('set_max_fanout 12 ','set_max_fanout 7 ')
        (d.root/'guard.sdc').write_text(strict)
        d.stash(d.root/'guard.sdc')
        cfg.update(PNR_SDC_FILE='dir::guard.sdc',MAX_FANOUT_CONSTRAINT=7,
            MAX_TRANSITION_CONSTRAINT=0.44,MAX_CAPACITANCE_CONSTRAINT=0.105,
            DESIGN_REPAIR_MAX_WIRE_LENGTH=155,GRT_DESIGN_REPAIR_MAX_WIRE_LENGTH=170,
            CTS_CLK_MAX_WIRE_LENGTH=170,CTS_DISTANCE_BETWEEN_BUFFERS=110,
            CTS_SINK_CLUSTERING_SIZE=7,CTS_SINK_CLUSTERING_MAX_DIAMETER=130,
            RSZ_CORNERS=['max_ss_100C_1v60','min_ff_n40C_1v95','nom_tt_025C_1v80'],
            # LibreLane's intermediate power probe requires a single scene.
            # RSZ still optimizes over the three scenes above, STA over all nine.
            PNR_CORNERS=['nom_tt_025C_1v80'])
    # Keep a separate skew budget on CLK. Very short pre-tree wire limits
    # inserted three cascaded weak drivers at CLK on the cache core, costing
    # 1.27 ns at SS. Delay repair here keeps the external contract unchanged.
    if d.key in ('grf','cache','bank'):
        cfg['EXTRA_EXCLUDED_CELLS'] += [CELL+'buf_1',CELL+'clkbuf_1',CELL+'clkbuf_2']
        cfg['CTS_CLK_BUFFERS']=[CELL+'clkbuf_'+str(size) for size in [4,8,16]]
        cfg.update(CTS_CLK_MAX_WIRE_LENGTH=455,GRT_DESIGN_REPAIR_MAX_WIRE_LENGTH=160)
    if d.key=='bank':
        cfg.update(CTS_CLK_MAX_WIRE_LENGTH=650,CTS_SINK_CLUSTERING_SIZE=7)
    if d.key in ('cpu','pipe','corex','pipex'):
        cfg.update(CTS_CLK_MAX_WIRE_LENGTH=660 if d.key in SYSTEM_IDS else 525)
        cfg['EXTRA_EXCLUDED_CELLS'] += [CELL+'buf_1',CELL+'clkbuf_1']
        cfg['CTS_CLK_BUFFERS']=[CELL+'clkbuf_'+str(size) for size in [2,4,8,16]]
    if d.key in SOC_IDS:
        cfg['EXTRA_EXCLUDED_CELLS']+=[CELL+'buf_1',CELL+'clkbuf_1',CELL+'clkbuf_2']
        cfg['CTS_CLK_BUFFERS']=[CELL+'clkbuf_'+str(size) for size in (4,8,16)]
        cfg.update(CTS_CLK_MAX_WIRE_LENGTH=1200,CTS_DISTANCE_BETWEEN_BUFFERS=185,
            CTS_SINK_CLUSTERING_SIZE=7,CTS_SINK_CLUSTERING_MAX_DIAMETER=155,
            GRT_DESIGN_REPAIR_MAX_WIRE_LENGTH=160,STA_THREADS=2)
    if overrides:cfg.update(overrides)
    save(d.root/'config.json',cfg)
    d.stash(d.root/'config.json','physical-config.json')
    d.stash(d.root/'course.sdc')
    return cfg

def serial_eco(d,parent,count,port_delays=None):
    port_delays=port_delays or {}
    if any(type(v)!=int or not 1<=v<=18 for v in port_delays.values()):raise ValueError('invalid input buffer count')
    parent=Path(parent)
    cfg=load(parent/'resolved.json')
    if cfg['DESIGN_NAME']!=d.name or digest(cfg['PNR_SDC_FILE'])!=digest(d.root/'guard.sdc'):
        raise ValueError('incompatible design / clock tree')
    if not 1<=count<=18:raise ValueError('serial input buffer count')
    incoming=sorted(parent.glob('*-openroad-stamidpnr-2/state_out.json'))[-1]
    state=load(incoming)
    initial=state['odb']
    bank=d.key=='bank'
    src=Path(__file__).with_name('bank_hold.tcl' if bank else 'serial_chains.tcl' if d.key in SYSTEM_IDS+SOC_IDS else 'serial_hold.tcl')
    cmd(['openroad','-no_init','-no_splash','-exit',src],d.root,'serial.log',
        env=os.environ|{'CL_DB':initial,'CL_BUFFER_COUNT':str(count),'CL_PAD_HOLD':' '.join(f'{n} {v}' for n,v in port_delays.items())})
    for k,suffix in [('odb','odb'),('def','def'),('nl','nl.v'),('pnl','pnl.v')]:
        state[k]=str(d.root/('serial.'+suffix))
    save(d.root/'serial.json',state)
    save(d.root/'serial-eco.json',dict(previous=str(incoming),clockTree=digest(initial),database=digest(state['odb']),
        logicBefore=digest(load(incoming)['nl']),logicAfter=digest(state['nl']),script=digest(src),
        inserted='sky130_fd_sc_hd__buf_2',fromPort=['wd[19]','wd[12]','wd[29]','wd[7]','wd[18]'] if bank else 'im_serial',
        destination='wd first leaf' if bank else 'EI0000/A1',countPerPath=count,extra=port_delays))
    d.stash(d.root/'serial-eco.json')
    d.stash(d.root/'serial.log')
    return d.root/'serial.json'

def strengthen(d,parent,measurement=None):
    """Re-use only the floorplan, CTS and guides, then re-route actual pin shapes."""
    import re
    if d.key not in SOC_IDS:raise ValueError('SoC ECO only')
    parent=Path(parent)
    cfg=load(parent/'resolved.json')
    if cfg['DESIGN_NAME']!=d.name or digest(cfg['PNR_SDC_FILE'])!=digest(d.root/'guard.sdc') or \
       digest(cfg['SIGNOFF_SDC_FILE'])!=digest(d.root/'course.sdc') or \
       digest(parent.parent.parent/'mapped.v')!=digest(d.root/'mapped.v'):
        raise ValueError('incompatible guide set / constraints')
    incoming=next(parent.glob('*-openroad-stamidpnr-3/state_out.json'))
    state=load(incoming)
    original=state['odb']
    before=Path(state['nl']).read_text()
    if d.key=='mx5':
        from repair_sites import plan
        src,cells,info=plan(d,parent,state,before,measurement)
    else:
        cells=re.findall(r'(?m)^\s*sky130_fd_sc_hd__and2_0\s+([a-zA-Z0-9_]+)\s*\(',before)
        if not cells or len(cells)!=len(set(cells)):raise ValueError('min drive inventory')
        src=Path(__file__).with_name('strengthen.tcl')
        cmd(['openroad','-no_init','-no_splash','-exit',src],d.root,'strengthen.log',
            env=os.environ|{'CL_DB':original,'CL_AND_INSTANCES':' '.join(cells)})
        log=(d.root/'strengthen.log').read_text()
        if f'DRIVE_COUNT {len(cells)}' not in log or re.findall(r'(?m)^DRIVE_OK (\w+) ',log)!=cells:
            raise ValueError('incomplete swaps')
        info=dict(old=CELL+'and2_0',new=CELL+'and2_1')
    for k,suffix in [('odb','odb'),('def','def'),('nl','nl.v'),('pnl','pnl.v')]:
        state[k]=str(d.root/('resized.'+suffix))
    after=Path(state['nl']).read_text()
    if d.key!='mx5' and before.replace(CELL+'and2_0 ',CELL+'and2_1 ')!=after:
        raise ValueError('unintended logic changes')
    # Inherited views come from the first work volume. Use local copies for
    # cross-filesystem snapshot hardlinks. SDF will be re-extracted later.
    for t in ('sdc','vh','json_h'):
        if state.get(t):
            srcfile=Path(state[t]);dst=d.root/('guides-'+srcfile.name)
            shutil.copyfile(srcfile,dst);state[t]=str(dst)
    state['sdf']=None
    save(d.root/'resized.json',state)
    save(d.root/'strengthen.json',dict(previous=str(incoming),prior=digest(original),database=digest(state['odb']),
         priorVerilog=digest(load(incoming)['nl']),verilog=digest(state['nl']),script=digest(src),
         replaced=cells,**info,sdc=digest(d.root/'course.sdc')))
    d.stash(d.root/'strengthen.json')
    d.stash(d.root/'strengthen.log')
    return d.root/'resized.json'

def run(d,args):
    t=datetime.now().strftime('P%Y%m%d_%H%M%S') if args.tag is None else args.tag
    tag=d.root/'runs'/t
    if tag.exists() and not args.resume:
        raise ValueError('use a new tag or --resume')
    cfg=prepare(d,args.jobs,json.loads(args.set))
    if args.prepare:return
    a=['librelane','--manual-pdk','--pdk-root',PDK_ROOT,'--pdk','sky130A',
       '--jobs',str(args.jobs),'--run-tag',t,'--condensed']
    if args.after_tree:
        staged=serial_eco(d,args.after_tree,args.serial_buffers,json.loads(args.input_buffers))
        a+=['--from','OpenROAD.GlobalRouting','--with-initial-state',staged]
    elif args.entryhi:
        from entryhi_eco import reconnect
        staged=reconnect(d,args.entryhi)
        if args.eco_only:return
        a+=['--from','OpenROAD.GlobalRouting','--with-initial-state',staged]
    elif args.after_guides:
        staged=strengthen(d,args.after_guides,args.measurement)
        if args.eco_only:return
        a+=['--from','OpenROAD.DetailedRouting','--with-initial-state',staged]
    elif args.after_place:
        parent=d.root/'runs'/args.after_place
        staged=next(parent.glob('*-openroad-detailedplacement/state_out.json'))
        prev=load(parent/'resolved.json')
        if prev['DESIGN_NAME']!=d.name or digest(prev['PNR_SDC_FILE'])!=digest(d.root/'guard.sdc'):
            raise ValueError('incompatible placement')
        if not load(staged).get('odb'):raise ValueError('no placement')
        a+=['--from','OpenROAD.CTS','--with-initial-state',staged]
    elif not args.resume:
        a+=['--from','OpenROAD.CheckSDCFiles','--with-initial-state',d.root/'initial.json']
    else:a+=['--from',args.resume]
    if args.to:a+=['--to',args.to]
    a+=['config.json']
    if d.key in SOC_IDS:
        a[:1]=['python3',Path(__file__).with_name('large_sta.py')]
    print('Starting',d.name,t,flush=True)
    log=t+('_'+args.resume if args.resume else '')+'.log'
    (d.root/'latest').write_text(t+'\n')
    try:
        elapsed=cmd(a,d.root,log,tail=26)
        print(f'LibreLane finished {d.name} in {elapsed:.1f}s at {tag}',flush=True)
    finally:
        print('Log',d.root/log,flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='+',choices=IDS)
    ap.add_argument('--tag')
    ap.add_argument('--to')
    ap.add_argument('--resume')
    ap.add_argument('--after-place')
    ap.add_argument('--after-guides')
    ap.add_argument('--entryhi')
    ap.add_argument('--measurement',type=Path,help='previous routed checkpoint used only for estimating loads')
    ap.add_argument('--eco-only',action='store_true')
    ap.add_argument('--after-tree')
    ap.add_argument('--serial-buffers',type=int,default=2)
    ap.add_argument('--input-buffers',default='{}')
    ap.add_argument('--prepare',action='store_true')
    ap.add_argument('--set',default='{}')
    ap.add_argument('--jobs',type=int,default=8)
    args=ap.parse_args()
    for k in args.designs:run(Design(k),args)
