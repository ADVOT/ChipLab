// Structural alternative to chiplab_memory.sv. Four uses of the SAME verified
// 256x32 FF bank. These instances are NOT a claim about the placement or
// propagation delay between the five/six separate physical macros.
`default_nettype none
module chiplab_memory(
    input wire clk,rst,found,mem_write,
    input wire [9:0] addr_word,
    input wire [31:0] wr_data,
    output wire [31:0] bank1,bank2,bank3,bank4
);
    wire [7:0] row = found && !mem_write ? 8'h00 : addr_word[9:2];
    wire [3:0] wen = mem_write ? (4'b0001 << addr_word[1:0]) : 4'b0000;
    chiplab_bank B0(.clk(clk),.rst(rst),.row(row),.wd(wr_data),.we(wen[0]),.rd(bank1));
    chiplab_bank B1(.clk(clk),.rst(rst),.row(row),.wd(wr_data),.we(wen[1]),.rd(bank2));
    chiplab_bank B2(.clk(clk),.rst(rst),.row(row),.wd(wr_data),.we(wen[2]),.rd(bank3));
    chiplab_bank B3(.clk(clk),.rst(rst),.row(row),.wd(wr_data),.we(wen[3]),.rd(bank4));
endmodule
`default_nettype wire
