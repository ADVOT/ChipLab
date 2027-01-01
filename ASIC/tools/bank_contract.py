"""Prove storage row decode, synchronous writes and same-word forwarding.
The separate routing claim checks the actual board wrapper, including idle/hit.
"""
from state_cut import *
SCRIPT=Path(__file__)
def bank():
    d=Design('bank');cs=StateCut(d)
    require(cs.q==8192 and all(v[3]==i%32 for i,(_,v) in enumerate(cs.ff)),'word mapping')
    harness="""
module contract(input wire [8191:0] q,input wire rst,we,
    input wire [31:0] wd,input wire [7:0] row,
    output wire [31:0] rd,observed,output wire bad_storage,bad_bypass,bad_read,bad_reset,missing_bypass);
wire [8191:0] d;
wire clk=1'b0;
chiplab_bank_cut dut(.*);
wire [255:0] err;
genvar j;
generate for(j=0;j<256;j=j+1) begin: update
    assign err[j]=d[32*j+:32]!=(we&&row==j ? wd : q[32*j+:32]);
end endgenerate
assign observed=q[32*row+:32];
assign bad_reset=rst && |d;
assign bad_storage=!rst&&(|err);
assign bad_read=!rst&&!we&&rd!=observed;
assign bad_bypass=!rst&&we&&rd!=wd;
assign missing_bypass=!rst&&we&&rd!=observed;
endmodule
"""
    checks=[(k,k+' 0') for k in ['bad_reset','bad_storage','bad_read','bad_bypass']]
    return contract_run(d,cs.gate(),'bank',harness,checks,[('mutant_no_bypass','missing_bypass 0 -set row 255')],
                        'row,wd,rd,observed,rst,we',[SCRIPT])
def decoder():
    d=Design('bank')
    mux=SRC/'chiplab_memory_banks.sv'
    # Expose each bank's actual inputs at a combinational cut. Independent
    # data input per bank stops optimizations from obscuring lane swaps.
    src=mux.read_text()
    src=src.replace('module chiplab_memory(','''module chiplab_memory(
    input wire [127:0] grant, output wire [127:0] writes, output wire [31:0] rr,
    output wire [3:0] cc,ww,zz,''')
    for i in range(4):
        key=f'chiplab_bank B{i}('
        require(src.count(key)==1,'bank instance')
        src=src.replace(key,key+f'.ret(grant[{32*i}+:32]),.bw(writes[{32*i}+:32]),.br(rr[{8*i}+:8]),.bc(cc[{i}]),.be(ww[{i}]),.bz(zz[{i}]),')
    test="""
module chiplab_bank(input wire [31:0] ret,wd,input wire clk,we,rst,input wire [7:0] row,
    output wire [31:0] bw,rd,output wire [7:0] br,output wire bc,be,bz);
assign bw=wd;assign br=row;assign bc=clk;assign be=we;assign bz=rst;assign rd=ret;
endmodule
module contract(input wire [9:0] addr_word, input wire clk,rst,found,mem_write,
    input wire [31:0] wr_data,input wire [127:0] grant,
    output wire [3:0] ww,output wire [31:0] rr,output wire bad,pin_swap);
wire [31:0] bank1,bank2,bank3,bank4;
wire [3:0] cc,zz;
wire [127:0] writes;
chiplab_memory link(.*);
wire [3:0] expected;
genvar j;
generate for(j=0;j<4;j=j+1)begin:per_word
    assign expected[j]=(j==addr_word[1:0])&&mem_write;
end endgenerate
wire [7:0] row=(!found||mem_write)?addr_word[9:2]:0;
assign bad=ww!=expected||cc!={4{clk}}||zz!={4{rst}}||rr!={4{row}}||
    writes!={4{wr_data}}||{bank4,bank3,bank2,bank1}!=grant;
assign pin_swap=mem_write && !rst && ww!={expected[2:0],expected[3]};
endmodule
"""
    return contract_run(d,src,'router',test,[('bank_decode','bad 0')],[('mutant_lane_shift','pin_swap 0')],
                        'mem_write,addr_word,found,ww,rr',[SCRIPT,mux])

if __name__=='__main__':
    decoder()
    bank()
