// Small course examples evaluated exhaustively by Icarus, independently
// of the interactive C# implementations. Time units are testbench steps.
`timescale 1ns/1ps
module half_bit(input wire a,b, output wire s,c);
    assign s=a^b;
    assign c=a&b;
endmodule
module full_bit(input wire a,b,cin, output wire sum,cout);
    wire p,g,h;
    half_bit u0(.a(a),.b(b),.s(p),.c(g));
    half_bit u1(.a(p),.b(cin),.s(sum),.c(h));
    assign cout=g|h;
endmodule
module lesson_vectors;
    reg [7:0] x;
    wire [3:0] a=x[7:4], b=x[3:0];
    wire sum,cout;
    full_bit dut(.a(x[2]),.b(x[1]),.cin(x[0]),.sum(sum),.cout(cout));
    reg d0,d1;
    wire resolved;
    assign resolved=d0;
    assign resolved=d1;
    function automatic symbol(input [1:0] k);
        case(k)
            0:symbol=0;1:symbol=1;2:symbol=1'bx;default:symbol=1'bz;
        endcase
    endfunction
    function automatic [3:0] ones(input [7:0] byte_in);
        integer i;
        begin
            ones=0;
            for(i=0;i<8;i=i+1)ones=ones+byte_in[i];
        end
    endfunction

    reg [3:0] left_b,right_b,left_n,right_n;
    reg clk,init;
    always @(posedge clk) begin
        if(init)begin left_b=a; right_b=b; end
        else begin left_b=right_b; right_b=left_b; end
    end
    always @(posedge clk) begin
        if(init)begin left_n<=a;right_n<=b;end
        else begin left_n<=right_n;right_n<=left_n;end
    end
    reg en;
    reg [3:0] input_d, missing, complete;
    always @* begin
        if(en)missing=input_d;
        if(en)complete=input_d;
        else complete=0;
    end

    integer k;
    initial begin
        clk=0;
        for(k=0;k<256;k=k+1)begin
            x=k[7:0];init=1;en=1;
            d0=symbol(k[3:2]);d1=symbol(k[1:0]);
            #1;input_d=a;clk=1;#1;clk=0;init=0;
            #1;en=0;input_d=b;#1;clk=1;#1;clk=0;
            $display("V %0d %b%b %b %b %0d %0d %0d %0d %0d %0d %0d %0d %0d %0d %0d",
                k,cout,sum,resolved,d0&d1,a&b,a&&b,^a,{a,b},ones(x),
                left_b,right_b,left_n,right_n,missing,complete);
            if(k<8)$display("H %0d %0d %0d %0d %0d",k,dut.p,dut.g,dut.h,{cout,sum});
            en=1;#1;$display("E %0d %0d %0d",k,missing,complete);
        end
        $display("DONE 256");
    end
endmodule
