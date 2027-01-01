"""Independent pass. Compare devices extracted from the primary GDS to powered Verilog + PDK SPICE."""
from foundation import *
import argparse
from datetime import datetime

def state_for(path,step='misc-reportmanufacturability'):
    # An interrupted KLayout run can already contain a plausible .lyrdb.
    # Select the *last attempt*, not the first report returned by glob.
    # If the newest attempt is unfinished, never fall back to an older pass.
    attempts=[p for p in path.glob('*-'+step) if p.name.partition('-')[0].isdigit()
              and p.name.partition('-')[2]==step and p.is_dir()]
    if not attempts:raise FileNotFoundError(f'{path} / {step}')
    latest=max(attempts,key=lambda p:int(p.name.partition('-')[0]))
    state=latest/'state_out.json'
    if not state.is_file() or not isinstance(load(state).get('metrics'),dict):
        raise ValueError(f'incomplete {step} step at {latest}')
    return state

def physical_path(d):
    return d.root/'runs'/(d.root/'latest').read_text().strip()

def deep(d):
    primary=physical_path(d)
    statefile=state_for(primary)
    state=load(statefile)
    cfg=load(d.root/'config.json')
    if cfg['DESIGN_NAME']!=d.name:raise ValueError('config mismatch')
    if digest(state['gds'])!=digest(state['klayout_gds']):raise ValueError('expect KLayout GDS')
    cfg.update(MAGIC_EXT_USE_GDS=True,MAGIC_EXT_ABSTRACT=False)
    save(d.root/'deep.json',cfg)
    tag='X'+datetime.now().strftime('%Y%m%d_%H%M%S')
    print('Extracting transistor netlist from',d.key,tag,flush=True)
    (d.root/'extracted').write_text(tag+'\n')
    a=['librelane','--manual-pdk','--pdk-root',PDK_ROOT,'--pdk','sky130A',
       '--jobs','3','--run-tag',tag,'--condensed','--with-initial-state',statefile,
       '--from','Magic.SpiceExtraction','--to','Checker.LVS','deep.json']
    if d.key in SOC_IDS:a[:1]=['python3',Path(__file__).with_name('large_sta.py'),'--extract']
    cmd(a,d.root,tag+'.log')
    run=d.root/'runs'/tag
    actual=load(state_for(run,'checker-lvs'))
    report=(state_for(run,'netgen-lvs').parent/'reports/lvs.netgen.rpt').read_text()
    if not 'Final result: Circuits match' in report or actual['metrics']['design__lvs_error__count']!=0:
        raise RuntimeError('no explicit LVS match')
    print('Netgen matched',d.name,'from GDS, inspect exceptions for any remaining black boxes.',flush=True)

if __name__=='__main__':
    ap=argparse.ArgumentParser()
    ap.add_argument('designs',nargs='+',choices=IDS)
    for key in ap.parse_args().designs:deep(Design(key))
