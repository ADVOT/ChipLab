"""SAT, one arbitrary step: flattened SoC versus the physical block interfaces.

Preserve the actual protected board and RAM router, including the bank order
and miss gating. Expose only FF connections and back-annotated debug taps.
Each bit of the four words-per-line store is identified by probes.json, not
by the vertical order of RAM symbols on the schematic. Include the serial
instruction shift register. No reachable-state or timing assumptions.
"""
from state_cut import *
from formal import SWEEP
import argparse

def build(key):
    d=Design(key);pipe=key=='mx5';mx=StateCut(d)
    core=StateCut(Design('pipex'if pipe else'corex'))
    cache=StateCut(Design('cache'));bank=StateCut(Design('bank'))
    probes=d.src/'probes.json';p=load(probes)
    board=SRC/'chiplab_protected.sv';memory=SRC/'chiplab_memory_banks.sv'
    require(mx.im==core.im==2048 and cache.q==2212 and bank.q==8192,'storage capacities')
    occupied=set();links=[]
    ranges={'core':[],'lru':[],'banks':[]}
    private=0
    def mapping(label,name,soc,unit):
        require(len(soc)==len(unit)>0 and not set(soc)&occupied,'copy '+name)
        for v in (soc,unit):require(list(v)==list(range(v[0],v[0]+len(v))),'indices')
        occupied.update(soc)
        dst=f'[{soc[-1]}:{soc[0]}]';source=f'[{unit[-1]}:{unit[0]}]'
        links.append(f'assign {label}_q{source}=q{dst}; assign spec{dst}={label}_d{source};')
        ranges[label].append(f'(spec{dst}!=d{dst})')
    for label,unit in [('core',core),('lru',cache)]:
        for name,span in unit.groups.items():
            if name.startswith('CPU/DM@'):
                require(label=='core' and name not in mx.groups and not private,'unlinked private RAM')
                private=len(span)
                links.append(f'assign core_q[{span[-1]}:{span[0]}]=unconnected;')
                continue
            ords=mx.groups[name]
            mapping(label,name,ords,span)
            require([mx.ff[i][1][3] for i in ords]==[unit.ff[i][1][3] for i in span],name+' bit order')
    require(private==(1024 if pipe else 1029),'removed bits')
    words=p['words']
    require(len(words)==1024 and all(len(w)==32 for w in words),'4 KiB')
    for lane in range(4):
        line=[mx.indices[i]for w in words[lane::4]for i in w]
        require(all(mx.ff[bit][1][3]==n%32 for n,bit in enumerate(line)),('lane',lane))
        mapping('banks',f'RAM {lane}',line,list(range(lane*8192,lane*8192+8192)))
    require(occupied==set(range(mx.q)),'complete all FF correspondence')
    for i,v in enumerate(p['regs']):
        start=(97 if pipe else 32)+i*32
        require([mx.indices[j] for j in v]==list(range(start,start+32)),'reg mapping')
    # The same board that runs in Icarus, with cut-state ports added to each instance.
    # hierarchy -check also elaborates the default parameter before applying
    # the override. Both sensitizations must select this build's actual core.
    top=board.read_text()
    require(top.count('parameter PIPELINED=0')==1,'wrapper default')
    top=top.replace('parameter PIPELINED=0','parameter PIPELINED='+str(int(pipe)))
    ports=f"""input wire [{core.q-1}:0] core_q, output wire [{core.q-1}:0] core_d,
    input wire [2047:0] program_q, output wire [2047:0] spec_program,
    input wire [2211:0] lru_q, output wire [2211:0] lru_d,
    input wire [32767:0] banks_q, output wire [32767:0] banks_d,"""
    top=top.replace('input wire clk,rst,im_load,im_serial,use_cache,',ports+'\n    input wire clk,rst,im_load,im_serial,use_cache,')
    for stub,conn in [(core.d.name+' core(.*);',core.d.name+'_cut core(.q(core_q),.d(core_d),.program_d(spec_program),.*);'),
        ('chiplab_cache lru(.*);','chiplab_cache_cut lru(.q(lru_q),.d(lru_d),.*);')]:
        require(top.count(stub)==1,stub)
        top=top.replace(stub,conn)
    ram=memory.read_text().replace('module chiplab_memory(','module chiplab_memory(input wire [32767:0] banks_q,output wire [32767:0] banks_d,')
    for i in range(4):
        token=f'chiplab_bank B{i}('
        require(ram.count(token)==1,token)
        ram=ram.replace(token,f'chiplab_bank_cut B{i}(.q(banks_q[{8192*i}+:8192]),.d(banks_d[{8192*i}+:8192]),')
    # Attach the probes to the *actual* output of each named primitive and
    # verify their values with independent module connections.
    monitor={'pc':'pc','ir':'ir','mem_read':'mem_read','tlb_hit':'tlb_hit','epc':'epc','badvaddr':'badvaddr',
        'vm':'status[16]','exl':'status[1]','exc_code':'cause[6:2]','cache_hit':'found','wdata':'wr_data',
        'rdata':'rd_data','vaddr':'vaddr','addr':'mem_addr[11:2]','status_low':'status[1:0]',
        'mask':'status[15:10]','pending':'cause[15:10]'}
    terms=[];actual=[]
    for label,source in monitor.items():
        bits=p['signals'][label]
        if label=='addr':bits=bits[2:]
        actual+=['n'+str(mx.f['cells'][i][4])for i in reversed(bits)]
        terms.append(source)
    n=len(actual)
    first=mx.gate().replace(f'module {d.name}_cut(',f'module {d.name}_cut(output wire [{n-1}:0] taps,')
    require(first.count('endmodule')==1,'unique flat module')
    first=first.replace('endmodule','assign taps={'+','.join(actual)+'};\nendmodule')
    src='\n'.join([first,core.gate(),cache.gate(),bank.gate(),ram,top])
    ports=[v for v in mx.f['ports'] if v['Output']]
    port_decl='\n'.join(f"wire {width(len(v['Bits']))}mx_{v['Name']};"for v in ports)
    port_map=','.join(f".{v['Name']}(mx_{v['Name']})"for v in ports)
    mismatches='||'.join(f"(mx_{v['Name']}!={v['Name']})"for v in ports)
    h=f"""
module contract(input wire clk,rst,im_load,im_serial,bus_busy,input wire [1:0] bus_wait,
    input wire [5:0] hw_irq,timer_irq,input wire [15:0] irq_after,input wire [{private-1}:0] unconnected,
    input wire [{mx.q-1}:0] q,input wire [2047:0] program_q,
    output wire [31:0] pc,ir,mem_addr,wr_data,rd_data,wb_pc,wb_ir,wb_data,
    output wire [4:0] wb_rd,output wire wb_valid,wb_we,mem_read,mem_write,interrupt,exception,found,bus_hold,
    output wire bad_program,bad_core,bad_lru,bad_banks,bad_outputs,bad_monitors,
    output wire lane_mutant,memory_load,async_reset);
wire use_cache=1'b1;
wire [31:0] status,cause,epc,badvaddr,vaddr;
wire tlb_hit,bus_valid,bus_ready,bus_accept,bus_store,redirect,stall,flush;
wire [9:0] hits,requests;
wire [{core.q-1}:0] core_q,core_d;
wire [2047:0] program_d,spec_program;
wire [2211:0] lru_q,lru_d;
wire [32767:0] banks_q,banks_d;
wire [{mx.q-1}:0] d,spec;
wire [{n-1}:0] taps;
{port_decl}
{chr(10).join(links)}
chiplab_protected #(.PIPELINED({int(pipe)})) linked(.*);
{d.name}_cut die({port_map},.*);
assign bad_program=program_d!=spec_program;
assign bad_core={'||'.join(ranges['core'])};
assign bad_lru={'||'.join(ranges['lru'])};
assign bad_banks={'||'.join(ranges['banks'])};
assign bad_outputs={mismatches};
assign bad_monitors=taps!={{{','.join(terms)}}};
assign lane_mutant=!rst&&!im_load&&mem_write&&mem_addr[3:2]==3&&banks_d[32767:32736]!=banks_q[32767:32736]&&banks_d[8191:8160]!=wr_data;
assign memory_load=!rst&&!im_load&&mem_read&&!found&&mem_addr[11:2]==1023&&rd_data==32'h5216ab04;
assign async_reset=rst&&im_load&&im_serial&&program_d[0]&&d[0]==0&&q[0];
endmodule
"""
    files=[board,memory,probes,Path(__file__),Path(__file__).with_name('formal.py')]
    for cut in (core,cache,bank):files.extend((cut.d.rtl,cut.d.src/'fabric.json'))
    return d,src,h,files

def run(key):
    d,src,h,files=build(key)
    checks='bad_program bad_core bad_lru bad_banks bad_outputs bad_monitors'
    witnesses='lane_mutant memory_load async_reset'
    return contract_run(d,src,'composition',h,[(n,n+' 0')for n in checks.split()],
       [(n,n+' 0')for n in witnesses.split()],
       'pc,ir,wb_pc,wb_ir,wb_rd,wb_data,wb_valid,wb_we,mem_read,mem_write,mem_addr,rd_data,wr_data,found,bus_hold,interrupt,exception',
       files,abc='abc -g AND -script +'+SWEEP)
if __name__=='__main__':
    parser=argparse.ArgumentParser();parser.add_argument('key',choices=SOC_IDS)
    run(parser.parse_args().key)
