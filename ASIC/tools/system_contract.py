"""Survey the entire linked core, incl. every privileged state bit."""
from instruction_contract import *
from formal import SWEEP
import argparse
MODEL=ASIC/'benches'/'privilege_reference.sv'
def run(key):
    d=Design(key);c=StateCut(d)
    pipe=key=='pipex'
    registers(c,97 if pipe else 32)
    require(c.im==2048 and c.q==(3054 if pipe else 2531),'state bits')
    first=c.q-478
    for module,size in [('DTLB',324),('DataBus',3),('Interrupts',30),('CP0',121)]:
        require(c.groups['CPU/'+module+'@0,0']==list(range(first,first+size)),module)
        first+=size
    svfile=ASIC/'benches'/('system_pipeline.sv' if pipe else 'system_single.sv')
    common=[SPEC,MODEL,svfile]
    test='\n'.join(p.read_text()for p in common)
    names='bad_reset bad_fetch bad_status bad_arbitration bad_bus bad_tlb bad_counter bad_pending bad_epc bad_cp bad_pc bad_retire bad_gpr bad_hold'
    if pipe:
        names+=' bad_e bad_m bad_w bad_d bad_progress'
        scenarios='older_irq mfc_consumer late_status forwarded_status trap_priority mod_store repair_hold extended_ex late_return serial_flush'
    else:
        scenarios='wrong_unlock wrong_overflow miss_vs_invalid mod_store late_pending nested same_edge trap_priority read_probe unmapped_idle'
    debug='ip,word,va,a,b,expected_wb,wb_valid,wb_we,wb_rd,wb_data,status,cause,epc,badvaddr,exception,interrupt,redirect,pc,next_ip,restart,cp_epc,new_epc,number,choice,bus_hold,mem_read,mem_write,wr_data,mem_addr'
    if pipe:debug+=',di,ei,mi,wi,live'
    return contract_run(d,c.gate(),'privilege',test,[(a,a+' 0')for a in names.split()],
         [(a,a+' 0')for a in scenarios.split()],debug,common+[Path(__file__),SCRIPT,Path(__file__).with_name('formal.py')],
         abc='abc -g AND -script +'+SWEEP)
if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('key',choices=SYSTEM_IDS)
    run(ap.parse_args().key)
