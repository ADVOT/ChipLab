// The pins model the linked system. Arbitrary RAM response, arbitrary
// asynchronous interrupt samples, arbitrary bus readiness, CP0 and TLB data.
module contract(input wire clk,rst,im_load,im_serial,input wire [2530:0] q,
    input wire [2047:0] program_q,input wire [31:0] rd_data,
    input wire [1:0] bus_wait,input wire bus_busy,input wire [5:0] hw_irq,timer_irq,
    input wire [15:0] irq_after,
    output wire [31:0] pc,ir,wb_pc,wb_ir,wb_data,mem_addr,wr_data,status,cause,epc,badvaddr,vaddr,
    output wire [4:0] wb_rd,output wire wb_valid,wb_we,redirect,flush,bus_valid,bus_ready,
    output wire bus_accept,bus_hold,bus_store,stall,exception,interrupt,mem_read,mem_write,tlb_hit,
    output wire [31:0] a,b,ip,word,va,restart,next_ip,cp_epc,new_epc,expected_wb,
    output wire [4:0] number,output wire [5:0] choice,
    output wire bad_reset,bad_fetch,bad_status,bad_arbitration,bad_bus,bad_tlb,bad_counter,
    output wire bad_pending,bad_epc,bad_cp,bad_pc,bad_retire,bad_gpr,bad_hold,
    output wire wrong_unlock,wrong_overflow,miss_vs_invalid,mod_store,late_pending,nested,
                same_edge,trap_priority,read_probe,unmapped_idle
);
wire use_cache=1'b1;
wire [2530:0] d;
wire [2047:0] program_d;
chiplab_corex_cut DUT(.*);
assign ip=q[31:0]^32'h3000;
assign word=program_q[{ip[31],ip[6:2]}*32+:32];
wire valid=(ip&32'hffffff80)==32'h3000||(ip&32'hffffff80)==32'h80000180||
         (ip&32'hffffff80)==32'hbfc00400||(ip&32'hffffff80)==32'h80000000||(|ip[1:0]);
wire [1023:0] gpr={q[1023:32],32'b0};
wire [4:0] rs=word[25:21],rt=word[20:16],rd=word[15:11];
wire [5:0] op=word[31:26],fn=word[5:0];
assign a=gpr[rs*32+:32];
assign b=gpr[rt*32+:32];
wire [31:0] sx={{16{word[15]}},word[15:0]};
assign va=a+sx;
wire signop=op==8||(op==0&&(fn==32||fn==34));
wire [32:0] aa={a[31],a},bb=op==8?{sx[31],sx}:{b[31],b};
wire [32:0] math=op==0&&fn==34?aa-bb:aa+bb;
wire alu_overflow=signop&&(math[32]!=math[31]);
wire reg_write;
wire [4:0] dest;
wire [31:0] result;
course_reference BASE(.ip(ip),.word(word),.a(a),.b(b),.read_result(rd_data),
      .reg_write(reg_write),.dest(dest),.result(result),.next_ip(restart));
wire [31:0] sr,ca,saved,fault_address,pa,read_data,vector;
wire mfc,mtc,priv,eret,ld,st,issue,retire,fault,irq,request,ready,accept,hold,jump,status_unlock;
wire tlb_miss,tlb_invalid,tlb_modified,in_handler;
wire [477:0] after;
privilege_reference #(.PIPE(0)) REF(.ext(q[2530:2053]),.operand(b),.resume(restart),
                           .older_valid(1'b0),.older_eret(1'b0),.*);
wire sim=!rst&&!im_load;
wire enabled=issue&&(mfc||signop||reg_write);
wire [4:0] dst=mfc?rt:dest;
assign expected_wb=mfc?read_data:signop?math[31:0]:result;
assign next_ip=d[31:0]^32'h3000;
assign cp_epc=after[388:357];
assign new_epc=d[2441:2410];
assign bad_reset=(rst&&(|d))||program_d!=(im_load?{program_q[2046:0],im_serial}:program_q);
assign bad_fetch=sim&&(pc!=ip||ir!=word||wb_pc!=ip||wb_ir!=word);
assign bad_status=sim&&(status!=sr||cause!=ca||epc!=saved||badvaddr!=fault_address);
assign bad_arbitration=sim&&(exception!=fault||interrupt!=irq||redirect!=jump||wb_valid!=retire);
assign bad_bus=sim&&(bus_valid!=request||bus_ready!=ready||bus_accept!=accept||bus_hold!=hold||
    bus_store!=st||stall!=hold||mem_read!=(ld&&accept)||mem_write!=(st&&accept)||
    ((ld||st)&&(vaddr!=va||mem_addr!=pa))||(accept&&st&&wr_data!=b));
assign bad_tlb=sim&&after[323:0]!=d[2376:2053];
assign bad_counter=sim&&after[343:324]!=d[2396:2377];
assign bad_pending=sim&&after[356:344]!=d[2409:2397];
assign bad_epc=sim&&cp_epc!=new_epc;
assign bad_cp=sim&&after[477:389]!=d[2530:2442];
assign bad_pc=sim&&valid&&next_ip!=(jump?vector:hold?ip:restart);
assign bad_retire=sim&&(wb_we!=enabled||(enabled&&(wb_data!=expected_wb||wb_rd!=dst)));
genvar i;
wire [31:1] mismatch;
generate for(i=1;i<=31;i=i+1)begin: regs
    assign mismatch[i]=d[32*i+:32]!=(enabled&&dst==i?expected_wb:gpr[32*i+:32]);
end endgenerate
assign bad_gpr=sim&&(|mismatch);
assign bad_hold=sim&&((hold&&q[2052:0]!=d[2052:0])||q[2052:1029]!=d[2052:1029]);
// These properties intentionally have witnesses. Each one targets a
// plausible but incorrect simplification or distinct fault boundary.
assign wrong_unlock=sim&&status_unlock&&cp_epc!=saved&&new_epc==restart&&ip==32'h300c;
assign wrong_overflow=sim&&word[31:26]==8&&alu_overflow&&fault&&number==12&&math[31:0]!=0;
assign miss_vs_invalid=sim&&tlb_invalid&&!in_handler&&fault&&number==2&&next_ip==32'h80000180;
assign mod_store=sim&&tlb_modified&&fault&&number==1&&!mem_write;
assign late_pending=sim&&(|hw_irq)&&hold&&!irq&&(|after[355:344]);
assign nested=sim&&in_handler&&fault&&ip!=saved&&new_epc==saved;
assign same_edge=sim&&irq&&(|timer_irq)&&choice==32&&bus_accept&&mem_write&&wb_valid;
assign trap_priority=sim&&|ip[1:0]&&tlb_miss&&st&&fault&&number==4&&after[425:394]==ip;
assign read_probe=sim&&issue&&word==32'h42000008&&after[477]&&after[475:474]!=0;
assign unmapped_idle=sim&&!valid&&word==32'h42000018&&!retire&&!jump;
endmodule
