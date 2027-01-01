// Shared digital RTL leaves. A, B, C, K are the ordered inputs of a bit cell.
// Mux selects B when C=1. FlipFlop C is the inverted clear, shared by the bank.
`default_nettype none
module CL_Buffer(input wire A, output wire Y); assign Y=A; endmodule
module CL_Invert(input wire A, output wire Y); assign Y=~A; endmodule
module CL_And(input wire A,B, output wire Y); assign Y=A&B; endmodule
module CL_Or(input wire A,B, output wire Y); assign Y=A|B; endmodule
module CL_Nand(input wire A,B, output wire Y); assign Y=~(A&B); endmodule
module CL_Nor(input wire A,B, output wire Y); assign Y=~(A|B); endmodule
module CL_Xor(input wire A,B, output wire Y); assign Y=A^B; endmodule
module CL_Mux(input wire A,B,C, output wire Y); assign Y=C?B:A; endmodule
module CL_FlipFlop(input wire A,B,C,K, output reg Y);
    always @(posedge K or negedge C) begin
        if(!C) Y<=1'b0;
        else if(B) Y<=A;
    end
endmodule
module CL_Load(input wire A,B,K, output reg Y);
    always @(posedge K) if(B) Y<=A;
endmodule
`default_nettype wire
