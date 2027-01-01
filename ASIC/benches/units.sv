`timescale 1ns/1ps
`default_nettype none
module check_basics;
    reg clk=0,rst=0,en=0,a=0,b=0,cin=0;
    wire inv_a, buf_a, nand_ab, nor_ab, xor_ab, and_ab, or_ab, sel_ab, sum, cout, q;
    chiplab_basics dut(.*);
    reg expected;
    integer i;
    initial begin
        #4; rst=1; #2; if(q!==0) $fatal(1,"reset");
        rst=0; expected=0;
        for(i=0;i<32;i=i+1) begin
            {rst,en,a,b,cin}=i[4:0]; #3;
            if({inv_a,buf_a,nand_ab,nor_ab,xor_ab,and_ab,or_ab,sel_ab}
                !== {~a,a,~(a&b),~(a|b),a^b,a&b,a|b,cin?b:a}) $fatal(1,"combinational %h",i);
            if({cout,sum}!==({1'b0,a}+b+cin)) $fatal(1,"adder %h",i);
            if(rst) expected=0;
            if(q!==expected) $fatal(1,"hold/reset %h",i);
            clk=1; #3; if(!rst && en)expected=a^b^cin;
            if(q!==expected)$fatal(1,"rising %h",i);
            a=~a; #1; clk=0; #3;
            if(q!==expected)$fatal(1,"falling %h",i);
        end
        $display("PASS basics: 8 logic functions, full-adder 8/8, 32 reset/enable/data vectors and both clock edges");
        $finish;
    end
endmodule

module check_adder;
    reg [31:0] a,b;
    reg cin;
    wire [31:0] y;
    wire cout;
    chiplab_adder dut(.*);
    integer i,j;
    initial begin
        for (i=0;i<4130;i=i+1) begin
            if(i<33)begin a=(33'h1<<i)-1; b=0; cin=1;end
            else if(i==33)begin a=32'h80000000;b=a;cin=0;end
            else begin a=$urandom; b=$urandom; cin=$urandom;end
            #4;
            if({cout,y}!==({1'b0,a}+b+cin))
                $fatal(1,"adder %h + %h + %b -> %b %h",a,b,cin,cout,y);
        end
        $display("PASS adder: 4130 vectors including 0..32-bit carry chains");
        $finish;
    end
endmodule

module check_alu;
    reg [31:0] a,b;
    reg [3:0] op;
    wire [31:0] y;
    wire branch;
    reg [31:0] ref_y;
    reg ref_branch;
    chiplab_alu dut(.*);
    integer i,j;
    initial begin
        for(i=0;i<256;i=i+1)begin
            a=$urandom; b=$urandom;
            if(i==0)begin a=32'hffffffff;b=1;end
            if(i==1)begin a=32'h7fffffff;b=1;end
            if(i%4==2)b=a;
            for(j=0;j<16;j=j+1)begin
                op=j; #3;
                case(op)
                    1,3,6,7: ref_y=a+b;
                    2: ref_y=a-b;
                    4: ref_y=a|b;
                    5: ref_y=b<<16;
                    default: ref_y=0;
                endcase
                ref_branch=op==8 ? a==b : (op==9 ? a!=b : 1'b0);
                if({branch,y}!=={ref_branch,ref_y})
                    $fatal(1,"op=%h a=%h b=%h got=%b,%h want=%b,%h",op,a,b,branch,y,ref_branch,ref_y);
            end
        end
        $display("PASS alu: 4096 vectors covering all 16 selector values, with deterministic NC policy");
        $finish;
    end
endmodule

module check_grf;
    reg clk=0, rst=0,we=0,we2=0;
    reg [4:0] a1=0,a2=0,a3=0,a3_2=0,a4=0;
    reg [31:0] wd=0,wd2=0;
    wire [31:0] rd1,rd2,rd4;
    chiplab_grf dut(.*);
    reg [31:0] model [0:31];
    integer i,k;
    task automatic verify_reads;
        if(rd1!==model[a1] || rd2!==model[a2] || rd4!==model[a4])
            $fatal(1,"sample=%d A1=%d A2=%d A4=%d got %h %h %h want %h %h %h",i,a1,a2,a4,rd1,rd2,rd4,model[a1],model[a2],model[a4]);
    endtask
    initial begin
        #2; rst=1;
        for(k=0;k<32;k=k+1)model[k]=0;
        #2; rst=0;
        for(i=0;i<1024;i=i+1)begin
            a3=i<96 ? i[4:0] : $urandom; a3_2=i<96 ? i[4:0] : $urandom;
            we=i<64 ? 1 : $urandom; we2=i<32 ? 0 : (i<96 ? 1 : $urandom);
            wd=$urandom; wd2=$urandom;
            a1=a3; a2=a3_2; a4=i[4:0]; #2; verify_reads();
            clk=1; #2;
            if(we && a3!=0)model[a3]=wd;
            if(we2 && a3_2!=0)model[a3_2]=wd2;
            verify_reads();
            clk=0; a1=$urandom; a2=$urandom; a4=$urandom; #3; verify_reads();
            if(i==511)begin
                rst=1; #2; for(k=0;k<32;k=k+1)model[k]=0;verify_reads(); rst=0;
            end
        end
        $display("PASS grf: 1024 clocks, three read ports, simultaneous writes, port-2 priority, hardwired zero and async clear");
        $finish;
    end
endmodule
`default_nettype wire
