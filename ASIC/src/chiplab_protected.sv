// Protected course variants share the LRU and four bank interfaces.
`default_nettype none
module chiplab_protected #(
    parameter PIPELINED=0
)(
    input wire clk,rst,im_load,im_serial,use_cache,
    input wire [1:0] bus_wait,
    input wire bus_busy,
    input wire [5:0] hw_irq,timer_irq,
    input wire [15:0] irq_after,
    output wire [31:0] status,cause,epc,badvaddr,vaddr,
    output wire tlb_hit,exception,interrupt,bus_valid,bus_ready,bus_accept,bus_hold,bus_store,redirect,
    output wire [31:0] pc,ir,mem_addr,wr_data,rd_data,wb_pc,wb_ir,wb_data,
    output wire [4:0] wb_rd,
    output wire [9:0] hits,requests,
    output wire mem_read,mem_write,found,stall,flush,wb_valid,wb_we
);
    wire [9:0] addr_word=mem_addr[11:2];
    wire [31:0] bank1,bank2,bank3,bank4;
    generate if(PIPELINED)begin: multistage
        chiplab_pipex core(.*);
    end else begin: single
        chiplab_corex core(.*);
    end endgenerate
    chiplab_cache lru(.*);
    chiplab_memory ram(.*);
endmodule
`default_nettype wire
