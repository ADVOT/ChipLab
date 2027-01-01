// Independent architectural arbitration and data translation for one edge.
// ext contains physical FF Q in serial order. A port on this module denotes
// the raw *issue* slot; in the pipeline an older retiring WB may supersede it.
module privilege_reference #(parameter PIPE=0)(
    input wire [477:0] ext, input wire [31:0] ip,word,va,operand,resume,
    input wire valid,alu_overflow,older_valid,older_eret,
    input wire [1:0] bus_wait,input wire bus_busy,input wire [5:0] hw_irq,timer_irq,
    input wire [15:0] irq_after,
    output wire [477:0] after,
    output wire [31:0] sr,ca,saved,fault_address,pa,read_data,vector,
    output wire mfc,mtc,priv,eret,ld,st,issue,retire,fault,irq,request,ready,accept,hold,jump,
    output wire status_unlock,tlb_miss,tlb_invalid,tlb_modified,in_handler,
    output wire [4:0] number,output wire [5:0] choice
);
wire [319:0] table_q=ext[319:0];
wire [3:0] lru=ext[323:320];
wire [1:0] waited=ext[325:324];
wire open_bus=ext[326];
wire [15:0] retired=ext[342:327];
wire timer_done=ext[343],servicing=ext[356];
wire [5:0] pending,active;
genvar line;
generate for(line=0;line<6;line=line+1)begin: irq_lines
    assign pending[line]=ext[344+2*line];
    assign active[line]=ext[345+2*line];
end endgenerate
assign saved=ext[388:357];
wire [4:0] exception_code=ext[393:389];
assign fault_address=ext[425:394];
wire ie=!ext[426],vm=ext[433],exl=ext[434];
assign in_handler=exl;
wire [5:0] mask=~ext[432:427];
wire [31:0] hi=ext[466:435],lo={20'b0,ext[473:470],5'b0,ext[469:467]};
wire [31:0] idx={ext[477],28'b0,ext[476:474]};
assign sr={15'b0,vm,mask,8'b0,exl,ie};
assign ca={16'b0,pending,3'b0,exception_code,2'b0};
wire [5:0] op=word[31:26],fn=word[5:0];
wire [4:0] rd=word[15:11],rs=word[25:21];
wire general=word==0||(op==0&&(fn==33||fn==35||fn==32||fn==34||fn==8||fn==9))||
      op==8||op==9||op==13||op==15||op==35||op==43||op==4||op==5||op==2||op==3;
wire services=op==0&&fn==12,stop=op==0&&fn==13;
wire cp=op==16&&word[10:0]==0&&(rd==0||rd==2||rd==8||rd==10||rd==12||rd==13||rd==14||rd==15);
assign mfc=cp&&rs==0;
assign mtc=cp&&rs==4;
assign eret=word==32'h42000018;
wire tlbr=word==32'h42000001,tlbp=word==32'h42000008;
wire indexed=word==32'h42000002,replace_lru=word==32'h42000006;
assign priv=mfc||mtc||eret||tlbr||tlbp||indexed||replace_lru;
wire unknown_insn=!(general||services||stop||priv);
assign read_data=rd==0?idx:rd==2?lo:rd==8?fault_address:rd==10?hi:
                  rd==12?sr:rd==13?ca:rd==14?saved:32'h101;
assign ld=valid&&op==35;
assign st=valid&&op==43;
// Do the associative search by index. Lower numbered way wins a duplicate.
wire [31:0] key=tlbp||replace_lru?hi:{va[31:8],hi[7:0]};
wire [1:0] set_no=key[9:8];
wire [7:0] matches0;
genvar j;
generate for(j=0;j<8;j=j+1)begin: ways
    wire [39:0] page=table_q[40*j+:40];
    assign matches0[j]=set_no==j%4&&page[39]&&page[31:8]==key[31:8]&&
                       (page[32]||page[7:0]==key[7:0]);
end endgenerate
wire found=|matches0;
wire which=!(|matches0[3:0])&&found;
wire [39:0] page=table_q[40*{which,set_no}+:40];
wire [39:0] selected=table_q[40*idx[2:0]+:40];
wire mapped=vm&&(ld||st);
assign tlb_miss=mapped&&!found;
assign tlb_invalid=mapped&&found&&!page[33];
assign tlb_modified=mapped&&found&&page[33]&&st&&!page[34];
assign pa={20'b0,vm?page[38:35]:va[11:8],va[7:0]};
wire wrong_pc=|ip[1:0],wrong_address=(ld||st)&&(|va[1:0]);
wire address_trap=wrong_pc||wrong_address;
wire translation=tlb_miss||tlb_invalid||tlb_modified;
wire sync=valid&&(address_trap||translation||services||stop||unknown_insn||alu_overflow);
assign number=wrong_pc?4:wrong_address?(st?5:4):tlb_modified?1:translation?(st?3:2):
              services?8:stop?9:unknown_insn?10:12;
// In the single-cycle CPU interrupt sampling sees the retiring Status write.
// In the pipeline the same instruction has already executed at MEM.
assign ready=!bus_busy&&waited==bus_wait;
wire can_issue=valid&&!sync&&(!(ld||st)||ready);
wire sample=PIPE?older_valid:can_issue;
wire status_write=mtc&&rd==12&&can_issue;
wire bypass_status=!PIPE&&status_write;
wire permit=bypass_status?operand[0]:ie;
wire protected_now=bypass_status?operand[1]:exl;
wire [5:0] allow=bypass_status?operand[15:10]:mask;
wire [15:0] increment=retired+16'd1;
wire pulse=sample&&!timer_done&&irq_after!=0&&increment==irq_after;
wire [5:0] events=hw_irq|(pulse?timer_irq:6'b0);
wire [5:0] eligible=(pending|events)&allow;
assign choice=eligible[5]?32:eligible[4]?16:eligible[3]?8:eligible[2]?4:eligible[1]?2:eligible[0]?1:0;
assign irq=sample&&!(PIPE?older_eret:eret)&&permit&&!protected_now&&(|eligible)&&(!PIPE||!open_bus);
assign status_unlock=bypass_status&&exl&&!protected_now&&irq;
assign fault=sync&&(!PIPE||!irq);
wire trap=irq||fault,kill=PIPE&&irq;
assign request=(ld||st)&&!sync&&!kill;
assign accept=request&&ready;
assign hold=request&&!ready;
assign issue=can_issue&&!kill;
assign retire=PIPE?older_valid&&!hold:issue;
wire returning=issue&&eret;
assign jump=trap||(PIPE?issue&&priv:returning);
wire vm_fault=fault&&translation&&!address_trap;
assign vector=irq?32'hbfc00400:fault?(vm_fault&&tlb_miss&&!exl?32'h80000000:32'h80000180):
              returning?saved:ip+4;
// DTLB uses EntryHi for indexed writes, probes and replacement. No way can
// be touched by a speculative or aborted transfer.
wire update=issue&&(indexed||replace_lru);
wire [39:0] first=table_q[40*hi[9:8]+:40],second=table_q[160+40*hi[9:8]+:40];
wire victim=!first[39]?0:(!second[39]?1:lru[hi[9:8]]);
wire [2:0] target=replace_lru?{victim,hi[9:8]}:idx[2:0];
generate for(j=0;j<8;j=j+1)begin: slots
    assign after[40*j+:40]=update&&target==j?{1'b1,lo[11:8],lo[2:0],hi}:table_q[40*j+:40];
end
for(j=0;j<4;j=j+1)begin: ranks
    assign after[320+j]=update&&target[1:0]==j?!target[2]:
                          vm&&accept&&set_no==j?!which:lru[j];
end endgenerate
assign after[325:324]=!hold?0:waited==bus_wait?waited:waited+1;
assign after[326]=hold;
assign after[342:327]=retire?increment:retired;
assign after[343]=timer_done||pulse;
generate for(line=0;line<6;line=line+1)begin: interrupt_next
    assign after[344+2*line]=events[line]||(pending[line]&&!(returning&&servicing&&active[line]));
    assign after[345+2*line]=returning?0:irq?choice[line]:active[line];
end endgenerate
assign after[356]=returning?0:irq||servicing;
wire cpwrite=issue&&mtc;
wire save_epc=trap&&!protected_now;
assign after[388:357]=save_epc?(irq?resume:ip):cpwrite&&rd==14?operand:saved;
assign after[393:389]=irq?0:fault?number:exception_code;
assign after[425:394]=fault&&wrong_pc?ip:fault&&(wrong_address||translation)?va:fault_address;
assign after[426]=cpwrite&&rd==12?!operand[0]:!ie;
assign after[432:427]=cpwrite&&rd==12?~operand[15:10]:~mask;
assign after[433]=cpwrite&&rd==12?operand[16]:vm;
assign after[434]=trap?1:returning?0:cpwrite&&rd==12?operand[1]:exl;
assign after[466:435]=vm_fault?{va[31:8],hi[7:0]}:
                     issue&&tlbr?selected[31:0]:cpwrite&&rd==10?operand:hi;
assign after[473:467]=issue&&tlbr?selected[38:32]:cpwrite&&rd==2?{operand[11:8],operand[2:0]}:ext[473:467];
assign after[477:474]=issue&&tlbp?{!found,which,set_no}:cpwrite&&rd==0?{1'b0,operand[2:0]}:ext[477:474];
endmodule
