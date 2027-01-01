"""SAT proof of a course instruction in the actual single-cycle RTL.

An arbitrary instruction memory, register file, data RAM, PC and external
data are provided. The decoder classifies a legal selected word. Every
architectural transition and externally meaningful write pin is checked.
"""
from state_cut import *
SCRIPT=Path(__file__)
SPEC=ASIC/'benches'/'course_reference.sv'

def registers(cs,start):
    suffixes=[f'GRF-Word@{260+i//8*590},{960+i%8*140}/Register@470,170' for i in range(31)]
    for i,tail in enumerate(suffixes):
        v=[x for name,x in cs.groups.items() if name.endswith('/'+tail)]
        require(v==[list(range(start+i*32,start+(i+1)*32))],tail)
        require([cs.ff[j][1][3] for j in v[0]]==list(range(32)),'gpr numbering')
    require(list(cs.groups.values())[0]==list(range(32)) and
        list(cs.groups)[0].startswith('CPU/PC@'),'physical PC order')

def check_single():
    d=Design('cpu');cs=StateCut(d);registers(cs,32)
    require(cs.q==2053 and cs.im==1024 and cs.groups['CPU/DM@1650,500/RAM@410,120']==list(range(1024,2053)),
         'private memory state')
    h=SPEC.read_text()+"""
module contract(
    input wire [2052:0] q,input wire [1023:0] program_q,
    input wire clk,rst,im_load,im_serial,use_cache,input wire [31:0] rd_data,
    output wire [31:0] pc,ir,next_ip,actual_ip,wb_data,result,wr_data,mem_addr,effective,a,b,
    output wire wb_we,mem_read,mem_write,output wire [4:0] wb_rd,dest,
    output wire bad_reset,bad_program,bad_fetch,bad_pc,bad_writeback,bad_regfile,bad_bus,bad_private,bad_latch,
    output wire [13:0] families,output wire link_plus_eight,wrong_high,zero_attempt,negative_load
);
wire [2052:0] d;
wire [1023:0] program_d;
chiplab_cpu_cut dut(.*);
wire [31:0] ip=q[31:0]^32'h3000;
wire [31:0] word=program_q[ip[6:2]*32+:32];
wire [1023:0] gpr={q[1023:32],32'b0};
assign a=gpr[word[25:21]*32+:32];
assign b=gpr[word[20:16]*32+:32];
wire [1023:0] dm=q[2052:1029];
wire normal,read_word,write_word,reg_write,redirect,early_a,early_b,ex_a,ex_b,late_b,source_a,source_b;
wire [31:0] read_result=use_cache ? rd_data : dm[effective[6:2]*32+:32];
course_reference isa(.*);
wire execute=!rst && !im_load && normal;
assign actual_ip=d[31:0]^32'h3000;
assign bad_reset=rst&&(|d);
assign bad_program=program_d!=(im_load?{program_q[1022:0],im_serial}:program_q);
assign bad_fetch=(!rst&&!im_load)&&(pc!=ip || ir!=word);
assign bad_pc=execute&&actual_ip!=next_ip;
assign bad_writeback=execute&&(wb_we!=reg_write || (reg_write&&(wb_rd!=dest||wb_data!=result)));
assign bad_bus=execute&&((mem_read!=(use_cache&&read_word))||(mem_write!=(use_cache&&write_word))||
              ((read_word||write_word)&&mem_addr!=effective)||(write_word&&wr_data!=b));
wire [31:1] greg;
wire [31:0] ram;
genvar n;
generate
    for(n=1;n<=31;n=n+1)begin: regs
        assign greg[n]=d[n*32+:32]!=(reg_write&&dest==n?result:gpr[n*32+:32]);
    end
    for(n=0;n<32;n=n+1)begin: stores
        assign ram[n]=d[1029+n*32+:32]!=((!use_cache&&write_word&&effective[6:2]==n)?b:dm[n*32+:32]);
    end
endgenerate
assign bad_regfile=execute&&(|greg);
assign bad_private=execute&&(|ram);
wire [31:0] last_result=(write_word||read_word)?effective:result;
wire driven=ex_a||word[31:26]==15;
assign bad_latch=execute&&d[1028:1024]!=(driven?last_result[6:2]:q[1028:1024]);
wire [31:0] inc=ip+4;
assign link_plus_eight=execute&&word[31:26]==3&&wb_data!=ip+8;
assign wrong_high=execute&&ip==32'h0ffffffc&&word[31:26]==2&&actual_ip[31:28]!=inc[31:28];
assign zero_attempt=execute&&wb_we&&wb_rd==0&&wb_data!=0&&!(|greg);
assign negative_load=execute&&word[31:26]==35&&word[15]&&use_cache&&mem_addr!=a+word[15:0];
endmodule
"""
    checks=[(n,n+' 0') for n in ('bad_reset','bad_program','bad_fetch','bad_pc','bad_bus',
                  'bad_writeback','bad_regfile','bad_private','bad_latch')]
    samples=[(n,n+' 0') for n in ('link_plus_eight','wrong_high','zero_attempt','negative_load')]
    return contract_run(d,cs.gate(),'course',h,checks,samples,
        'pc,ir,next_ip,actual_ip,a,b,wb_we,wb_rd,wb_data,dest,result,mem_addr,effective,mem_read,mem_write,wr_data,rd_data,use_cache,families',
        [SPEC,SCRIPT])

if __name__=='__main__':check_single()
