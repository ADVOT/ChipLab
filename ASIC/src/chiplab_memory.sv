// Board-side storage for the classroom LRU experiment. Unclocked read and
// write-through forwarding match the RAM subcircuit on the Logisim sheet.
// Its four RAMs use only locations (4*r + bank), so four independent 256-word
// banks cover all reachable locations of the original four 1024-entry symbols.
// Deliberately outside the three hardened cores.
`default_nettype none
module chiplab_memory(
    input wire clk,rst,found,mem_write,
    input wire [9:0] addr_word,
    input wire [31:0] wr_data,
    output wire [31:0] bank1,bank2,bank3,bank4
);
    wire [7:0] row = found && !mem_write ? 8'h00 : addr_word[9:2];
    wire [3:0] wen = mem_write ? (4'b0001 << addr_word[1:0]) : 4'b0000;
    reg [31:0] bank0_array[0:255],bank1_array[0:255],bank2_array[0:255],bank3_array[0:255];
    assign bank1=wen[0] ? wr_data : bank0_array[row];
    assign bank2=wen[1] ? wr_data : bank1_array[row];
    assign bank3=wen[2] ? wr_data : bank2_array[row];
    assign bank4=wen[3] ? wr_data : bank3_array[row];
    integer j;
    always @(posedge clk or posedge rst) begin
        if(rst) begin
            for(j=0;j<256;j=j+1) begin
                bank0_array[j]<=0;
                bank1_array[j]<=0;
                bank2_array[j]<=0;
                bank3_array[j]<=0;
            end
        end else begin
            if(wen[0]) bank0_array[row]<=wr_data;
            if(wen[1]) bank1_array[row]<=wr_data;
            if(wen[2]) bank2_array[row]<=wr_data;
            if(wen[3]) bank3_array[row]<=wr_data;
        end
    end
endmodule
`default_nettype wire
