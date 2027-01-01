// Yosys techmap. The replacement keeps each original identifier, including storage bit indices.
// Explicit enable feedback preserves the lab's "hold Q", with a separate active-low reset.
module CL_Buffer(input A, output Y);
    sky130_fd_sc_hd__buf_1 _TECHMAP_REPLACE_ (.A(A),.X(Y));
endmodule
module CL_Invert(input A, output Y);
    sky130_fd_sc_hd__inv_1 _TECHMAP_REPLACE_ (.A(A),.Y(Y));
endmodule
module CL_And(input A,B,output Y);
    sky130_fd_sc_hd__and2_1 _TECHMAP_REPLACE_ (.A(A),.B(B),.X(Y));
endmodule
module CL_Or(input A,B,output Y);
    sky130_fd_sc_hd__or2_1 _TECHMAP_REPLACE_ (.A(A),.B(B),.X(Y));
endmodule
module CL_Nand(input A,B,output Y);
    sky130_fd_sc_hd__nand2_1 _TECHMAP_REPLACE_ (.A(A),.B(B),.Y(Y));
endmodule
module CL_Nor(input A,B,output Y);
    sky130_fd_sc_hd__nor2_1 _TECHMAP_REPLACE_ (.A(A),.B(B),.Y(Y));
endmodule
module CL_Xor(input A,B,output Y);
    sky130_fd_sc_hd__xor2_1 _TECHMAP_REPLACE_ (.A(A),.B(B),.X(Y));
endmodule
module CL_Mux(input A,B,C,output Y);
    sky130_fd_sc_hd__mux2_1 _TECHMAP_REPLACE_ (.A0(A),.A1(B),.S(C),.X(Y));
endmodule
module CL_FlipFlop(input A,B,C,K,output Y);
    wire selected;
    sky130_fd_sc_hd__mux2_1 enable (.A0(Y),.A1(A),.S(B),.X(selected));
    sky130_fd_sc_hd__dfrtp_1 _TECHMAP_REPLACE_ (.D(selected),.CLK(K),.RESET_B(C),.Q(Y));
endmodule
module CL_Load(input A,B,K,output Y);
    wire selected;
    sky130_fd_sc_hd__mux2_1 enable (.A0(Y),.A1(A),.S(B),.X(selected));
    sky130_fd_sc_hd__dfxtp_1 _TECHMAP_REPLACE_ (.D(selected),.CLK(K),.Q(Y));
endmodule
