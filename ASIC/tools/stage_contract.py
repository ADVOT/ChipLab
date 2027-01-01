"""One arbitrary legal step of the actual five-stage core, including stalls."""
from instruction_contract import StateCut,Design,registers,SPEC,require,contract_run,ASIC,SCRIPT
from pathlib import Path

def run():
    d=Design('pipe');c=StateCut(d)
    registers(c,97)
    require(c.q==2575 and c.im==1024 and c.groups['CPU/DM@4320,895/RAM@410,120']==list(range(1448,2472)),'private state')
    order=[(580,32,[32,32,1]),(2620,1089,[32,32,5,5,32,32,32,5,1]),(2960,1265,[4,1,1,1,1,1]),
           (3980,1274,[1,32,32,32,32,5,5,32,1,1,1]),(4660,2472,[1,32,32,5,1,32])]
    for x,first,widths in order:
        for row,n in enumerate(widths):
            group=f'CPU/Register@{x},{180+row*140}'
            require(c.groups[group]==list(range(first,first+n)),group)
            first+=n
    path=ASIC/'benches'/'stage_contract.sv'
    sv=SPEC.read_text()+'\n'+path.read_text()
    claims=['bad_clear','bad_fetch','bad_stall','bad_redirect','bad_decode','bad_execute','bad_memory','bad_writeback','bad_progress']
    cover=['stall_ex','stall_id','stall_m','fast_store','newest_wins','wb_to_id','wrong_path']
    checks=[(a,a+' 0')for a in claims]
    samples=[(a,a+' 0')for a in cover]
    return contract_run(d,c.gate(),'stages',sv,checks,samples,
        'good,pc,ir,di,ei,mi,wi,next_ip,wb_we,wb_valid,wb_rd,wb_data,mem_addr,mem_read,mem_write,wr_data,stall,flush,live',
        [SPEC,SCRIPT,Path(__file__),path])
if __name__=='__main__':run()
