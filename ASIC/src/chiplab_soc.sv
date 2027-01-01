// Shared board wiring for the two classroom implementations and their LRU core.
// The three top-level hardened views are chiplab_cpu, chiplab_pipe and chiplab_cache.
// The selected processor, LRU, and board RAM all sample the same rising edge.
`default_nettype none
module chiplab_soc #(
    parameter PIPELINED=0
)(
    input wire clk,rst,im_load,im_serial,use_cache,
    output wire [31:0] pc,ir,mem_addr,wr_data,rd_data,wb_pc,wb_ir,wb_data,
    output wire [4:0] wb_rd,
    output wire [9:0] hits,requests,
    output wire mem_read,mem_write,found,stall,flush,wb_valid,wb_we
);
    wire [9:0] addr_word=mem_addr[11:2];
    wire [31:0] bank1,bank2,bank3,bank4;
    generate if(PIPELINED)begin: multistage
        chiplab_pipe core(.*);
    end else begin: single
        chiplab_cpu core(.*);
        assign wb_pc=pc;
        assign wb_ir=ir;
        assign wb_valid=1;
        assign stall=0;
        assign flush=0;
    end endgenerate
    chiplab_cache lru(.*);
    chiplab_memory ram(.*);
endmodule
`default_nettype wire
