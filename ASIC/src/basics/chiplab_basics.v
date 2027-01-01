// The same static gates and bit slice as Synthesis.CompilePrimitive's ripple adder.
// Inputs can be stepped independently and the state bit is observable at Q.
`default_nettype none
module chiplab_basics(
    input wire clk, rst, en, a, b, cin,
    output wire inv_a, buf_a, nand_ab, nor_ab, xor_ab, and_ab, or_ab, sel_ab,
    output wire sum, cout, q
);
    wire prop, reset_n;
    CL_Invert U000000(.A(a),.Y(inv_a));
    CL_Buffer U000001(.A(a),.Y(buf_a));
    CL_Nand U000002(.A(a),.B(b),.Y(nand_ab));
    CL_Nor U000003(.A(a),.B(b),.Y(nor_ab));
    CL_Xor U000004(.A(a),.B(b),.Y(xor_ab));
    CL_And U000005(.A(a),.B(b),.Y(and_ab));
    CL_Or U000006(.A(a),.B(b),.Y(or_ab));
    CL_Mux U000007(.A(a),.B(b),.C(cin),.Y(sel_ab));
    CL_Xor U000008(.A(xor_ab),.B(cin),.Y(sum));
    CL_And U000009(.A(cin),.B(xor_ab),.Y(prop));
    CL_Or U000010(.A(and_ab),.B(prop),.Y(cout));
    CL_Invert ResetDriver(.A(rst),.Y(reset_n));
    CL_FlipFlop U000011(.A(sum),.B(en),.C(reset_n),.K(clk),.Y(q));
endmodule
`default_nettype wire
