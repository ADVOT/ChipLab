"""Mathematical interface checks independent of the gate mapping proof."""
from state_cut import *
SCRIPT=Path(__file__)

def basic_cut(d):
    source=d.rtl.read_text()
    line='    CL_FlipFlop U000011(.A(sum),.B(en),.C(reset_n),.K(clk),.Y(q));'
    require(source.count(line)==source.count('CL_FlipFlop')==1,'example cell pins')
    return source.replace('module chiplab_basics(','module chiplab_basics(input wire last,output wire next,').replace(line,
           "    assign q=last; assign next=!reset_n?1'b0:en?sum:last;")

def basics():
    d=Design('basics')
    h="""
module contract(input wire a,b,cin,rst,clk,last,en,output wire sum,cout,next,bad,wrong_carry);
wire inv_a,buf_a,nand_ab,nor_ab,xor_ab,and_ab,or_ab,sel_ab,q;
chiplab_basics gates(.*);
wire [1:0] n={1'b0,a}+b+cin;
assign bad=({cout,sum}!=n)||q!=last||next!=(rst?1'b0:(en?n[0]:last))||
    {inv_a,buf_a,nand_ab,nor_ab,xor_ab,and_ab,or_ab,sel_ab}!={~a,a,~(a&b),~(a|b),a^b,a&b,a|b,(cin?b:a)};
assign wrong_carry=cout!=(a&b);
endmodule
"""
    contract_run(d,basic_cut(d),'truth',h,[('comb_and_state','bad 0')],[('mutant_ignore_cin','wrong_carry 0')],
                 'a,b,cin,sum,cout,last,en,next,rst',[SCRIPT])

def adder():
    d=Design('adder')
    h="""
module contract(input wire [31:0] a,b,input wire cin,output wire [31:0] y,output wire cout,bad,carry_all);
chiplab_adder dut(.*);
assign bad={cout,y}!=({1'b0,a}+{1'b0,b}+cin);
assign carry_all=cin&&(&a)&&!b&&cout&&!y;
endmodule
"""
    contract_run(d,d.rtl.read_text(),'sum',h,[('sum_and_carry','bad 0')],[('cross_all_bits','carry_all 0')],
                 'a,b,cin,y,cout',[SCRIPT])

def alu():
    d=Design('alu')
    h="""
module contract(input wire [31:0] a,b,input wire [3:0] op,
      output wire [31:0] y,output wire branch,bad,lui);
chiplab_alu dut(.*);
wire addition=op==1||op==3||op==6||op==7;
wire [31:0] expected=addition?a+b:op==2?a-b:op==4?a|b:op==5?{b[15:0],16'd0}:32'd0;
wire compare=(op==8 && a==b)||(op==9 && a!=b);
assign bad=expected!=y||compare!=branch;
assign lui=op==5&&(&b[15:0])&&y==32'hffff0000;
endmodule
"""
    contract_run(d,d.rtl.read_text(),'operations',h,[('all_selectors','bad 0')],[('lui_high','lui 0')],
                 'a,b,op,y,branch',[SCRIPT])

def grf():
    d=Design('grf');c=StateCut(d)
    require(c.q==992 and sum(map(len,c.groups.values()))==992,'GRF count')
    for i in range(31):
        name=f'CPU/GRF-32@1000,520/GRF-Word@{260+i//8*590},{960+i%8*140}/Register@470,170'
        require(c.groups[name]==list(range(32*i,32*i+32)),name)
    h="""
module contract(input wire [991:0] q,input wire clk,rst,we,we2,input wire [4:0] a1,a2,a3,a3_2,a4,
   input wire [31:0] wd,wd2,output wire [31:0] rd1,rd2,rd4,newval,output wire bad_read,bad_write,bad_reset,collide,zero);
wire [991:0] d;
chiplab_grf_cut dut(.*);
wire [1023:0] words={q,32'd0},later={d,32'd0};
wire [31:1] errors;
genvar j;
generate for(j=1;j<=31;j=j+1)begin: write_check
    assign errors[j]=later[32*j+:32]!=(we2&&a3_2==j?wd2:we&&a3==j?wd:words[32*j+:32]);
end endgenerate
assign newval=later[32*a3+:32];
assign bad_read=!rst&&(rd1!=words[32*a1+:32]||rd2!=words[32*a2+:32]||rd4!=words[32*a4+:32]);
assign bad_write=!rst&&(|errors);
assign bad_reset=rst&&(|d);
assign collide=!rst&&we&&we2&&a3==a3_2&&a3!=0&&wd!=wd2&&newval==wd2;
assign zero=!rst&&we&&we2&&a3==0&&a3_2==0&&a1==0&&wd!=0&&wd2!=0&&!rd1&&!newval&&q==d;
endmodule
"""
    contract_run(d,c.gate(),'registers',h,[(v,v+' 0') for v in ('bad_reset','bad_write','bad_read')],
                 [('write_collision','collide 0'),('zero_immutable','zero 0')],
                 'a1,a2,a3,a3_2,a4,wd,wd2,rd1,rd2,rd4,rst,we,we2,newval',[SCRIPT])
if __name__=='__main__':
    basics();adder();alu();grf()
