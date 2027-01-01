// Color each pipeline slot by PC and machine word. Uncommitted M/W results
// and the M-stage overflow bit are payload, not arbitrary decoder controls.
// Only live inputs of active operations are constrained. A preceding load
// creates a bubble unless the late MEM bypass can repair the operand.
module decode_system(input wire [31:0] ip,word,a,b,read_result,
    output wire load,store,wr,link,taken,earlyA,earlyB,exA,exB,mtc,mfc,signedop,ov,
    output wire [4:0] dst,output wire [8:0] control,output wire [31:0] imm,target,alu,addr);
wire [5:0] op=word[31:26],fn=word[5:0];
wire [4:0] rt=word[20:16],rd=word[15:11],rs=word[25:21];
wire add=op==0&&fn==32,sub=op==0&&fn==34,addi=op==8;
assign signedop=add||sub||addi;
wire [31:0] decoded=word|(add||sub?1:0)|(addi?32'h04000000:0);
wire [13:0] fam;
course_reference ISA(.ip(ip),.word(decoded),.a(a),.b(b),.read_result(read_result),
    .read_word(load),.write_word(store),.reg_write(wr),.redirect(taken),.dest(dst),
    .result(alu),.next_ip(target),.effective(addr),.early_a(earlyA),.early_b(earlyB),
    .ex_a(exA),.ex_b(exB),.families(fam));
wire cp=op==16&&word[10:0]==0&&(rd==0||rd==2||rd==8||rd==10||rd==12||rd==13||rd==14||rd==15);
assign mfc=cp&&rs==0;
assign mtc=cp&&rs==4;
assign link=fam[2]||fam[0];
wire [3:0] kind=fam[12]?1:fam[11]?2:fam[10]?3:fam[9]?4:fam[8]?5:load?6:store?7:
                fam[5]?8:fam[4]?9:fam[3]?10:fam[2]?11:fam[1]?12:fam[0]?13:0;
wire use_imm=fam[10]||fam[9]||fam[8]||load||store;
assign control={link,load,store,use_imm,wr,kind};
assign imm={{16{(fam[10]||load||store)&&word[15]}},word[15:0]};
wire [32:0] aa={a[31],a},bb=addi?{imm[31],imm}:{b[31],b};
wire [32:0] math=sub?aa-bb:aa+bb;
assign ov=signedop&&(math[32]!=math[31]);
endmodule
module contract(input wire clk,rst,im_load,im_serial,input wire [3053:0] prior,
    input wire [2047:0] program_q,input wire [31:0] rd_data,
    input wire [1:0] bus_wait,input wire bus_busy,input wire [5:0] hw_irq,timer_irq,
    input wire [15:0] irq_after,
    output wire [31:0] pc,ir,wb_pc,wb_ir,wb_data,mem_addr,wr_data,status,cause,epc,badvaddr,vaddr,
    output wire [4:0] wb_rd,output wire wb_valid,wb_we,redirect,flush,bus_valid,bus_ready,
    output wire bus_accept,bus_hold,bus_store,stall,exception,interrupt,mem_read,mem_write,tlb_hit,
    output wire [31:0] a,b,ip,word,va,restart,next_ip,cp_epc,new_epc,expected_wb,di,ei,mi,wi,
    output wire [4:0] number,output wire [5:0] choice,live,
    output wire bad_reset,bad_fetch,bad_status,bad_arbitration,bad_bus,bad_tlb,bad_counter,
    output wire bad_pending,bad_epc,bad_cp,bad_pc,bad_retire,bad_gpr,bad_hold,
    output wire bad_e,bad_m,bad_w,bad_d,bad_progress,
    output wire older_irq,mfc_consumer,late_status,forwarded_status,trap_priority,mod_store,
                repair_hold,extended_ex,late_return,serial_flush
);
wire use_cache=1'b1;
wire [3053:0] q,d;
wire [2047:0] program_d;
wire [31:0] fpc=prior[31:0]^32'h3000,dpc=prior[63:32],ep=prior[1120:1089],wp=prior[2504:2473];
assign ip=prior[1306:1275];
assign di=prior[95:64];
assign ei=prior[1152:1121];
assign mi=prior[1338:1307];
assign wi=prior[2536:2505];
assign word=mi;
wire dv=prior[96],ev=prior[1264],mv=prior[1274],wv=prior[2472];
wire [1023:0] gpr={prior[1088:97],32'b0};
wire [4:0] drs=di[25:21],drt=di[20:16],ers=ei[25:21],ert=ei[20:16],mrt=mi[20:16];
wire [31:0] mval=prior[1444:1413],wval=prior[2574:2543];
assign va=prior[1370:1339];
wire [4:0] dd,ed,md,wd,wd0;
wire dw,ew,mw,ww,ww0,wmfc,ml,ms,mtc0,msign,el,es,et,eo,da0,db0,da1,db1,ea1,eb1,take;
wire [31:0] destpc,evr,eaddr,dimm,eimm;
wire [8:0] dc,ec;
decode_system W(.ip(wp),.word(wi),.a(32'b0),.b(32'b0),.read_result(32'b0),.wr(ww0),.dst(wd0),.mfc(wmfc));
assign wd=wmfc?wi[20:16]:wd0;
assign ww=ww0||wmfc;
decode_system M(.ip(ip),.word(mi),.a(32'b0),.b(32'b0),.read_result(32'b0),.wr(mw),.load(ml),.store(ms),
    .dst(md),.mtc(mtc0),.signedop(msign));
wire wc=wv&&ww&&wd!=0,mc=mv&&mw&&md!=0,ecw=ev&&ew&&ed!=0;
wire [31:0] mresult=ml?rd_data:mval;
function automatic [31:0] after_w(input [4:0] id);
    after_w=wc&&wd==id?wval:gpr[id*32+:32];
endfunction
function automatic [31:0] after_m(input [4:0] id);
    after_m=mc&&md==id?mresult:after_w(id);
endfunction
assign a=after_m(ers);
assign b=after_m(ert);
decode_system E(.ip(ep),.word(ei),.a(a),.b(b),.read_result(32'b0),.wr(ew),.load(el),.store(es),.dst(ed),
    .exA(ea1),.exB(eb1),.alu(evr),.addr(eaddr),.control(ec),.imm(eimm),.ov(eo),.mtc(et));
wire [31:0] da=ecw&&ed==drs?evr:after_m(drs);
wire [31:0] db=ecw&&ed==drt?evr:after_m(drt);
decode_system D(.ip(dpc),.word(di),.a(da),.b(db),.read_result(32'b0),.wr(dw),.dst(dd),.taken(take),
     .target(destpc),.earlyA(da0),.earlyB(db0),.exA(da1),.exB(db1),.control(dc),.imm(dimm));
wire earlier=ecw&&((da0&&ed==drs)||(db0&&ed==drt));
wire late_load=mc&&ml&&((da0&&md==drs)||(db0&&md==drt));
wire ex_load=ecw&&el&&((da1&&ed==drs)||(db1&&ed==drt));
wire wait_id=dv&&(earlier||late_load||ex_load);
wire unready=ev&&mc&&ml&&((ea1&&md==ers)||(eb1&&md==ert));
assign live={wait_id,unready,dv,ev,mv,wv};
// Derive live control fields directly from instruction encodings. An
// inactive bank uses arbitrary bits, including arbitrary stale flags.
assign q[1152:0]=prior[1152:0];
assign q[1273:1153]=ev?{ec,1'b1,ed,eimm,gpr[ert*32+:32],gpr[ers*32+:32],ert,ers}:prior[1273:1153];
assign q[1370:1274]=prior[1370:1274];
assign q[1402:1371]=mv&&(ms||mtc0)&&!(wc&&wd==mrt)?gpr[32*mrt+:32]:prior[1402:1371];
assign q[1412:1403]=mv?{md,mrt}:prior[1412:1403];
assign q[1444:1413]=mval;
assign q[1447:1445]=mv?{ml,ms,mw}:prior[1447:1445];
assign q[2536:1448]=prior[2536:1448];
assign q[2542:2537]=wv?{ww,wd}:prior[2542:2537];
assign q[2574:2543]=wval;
assign q[2575]=mv?msign&&prior[2575]:prior[2575];
assign q[3053:2576]=prior[3053:2576];
chiplab_pipex_cut DUT(.*);
assign restart=mv?ip:ev?ep:dv?dpc:fpc;
wire [31:0] sr,ca,saved,fault_address,pa,read_data,vector;
wire mfc,mtc,priv,eret,ld,st,issue,retire,fault,irq,request,ready,accept,hold,jump,status_unlock;
wire tlb_miss,tlb_invalid,tlb_modified,in_handler;
wire [477:0] after;
privilege_reference #(.PIPE(1)) REF(.ext(q[3053:2576]),.valid(mv),.alu_overflow(q[2575]),
          .operand(after_w(mrt)),.resume(restart),.older_valid(wv),.older_eret(wi==32'h42000018),.*);
wire sim=!rst&&!im_load&&!unready;
wire step=sim&&!hold;
wire advance=dv&&!wait_id&&!jump;
wire branch=advance&&take;
wire bounds=(fpc&32'hffffff80)==32'h3000||(fpc&32'hffffff80)==32'h80000180||
         (fpc&32'hffffff80)==32'hbfc00400||(fpc&32'hffffff80)==32'h80000000||(|fpc[1:0]);
wire [31:0] fetched=program_q[{fpc[31],fpc[6:2]}*32+:32];
assign next_ip=d[31:0]^32'h3000;
assign cp_epc=after[388:357];
assign new_epc=d[2964:2933];
assign expected_wb=mfc?read_data:mresult;
assign bad_reset=(rst&&(|d))||program_d!=(im_load?{program_q[2046:0],im_serial}:program_q);
assign bad_fetch=sim&&(pc!=fpc||ir!=fetched);
assign bad_status=sim&&(status!=sr||cause!=ca||epc!=saved||badvaddr!=fault_address);
assign bad_arbitration=sim&&(exception!=fault||interrupt!=irq||redirect!=jump||wb_valid!=retire||
                   flush!=(jump||(!hold&&branch))||stall!=(hold||wait_id));
assign bad_bus=sim&&(bus_valid!=request||bus_ready!=ready||bus_accept!=accept||bus_hold!=hold||
    bus_store!=st||mem_read!=(ld&&accept)||mem_write!=(st&&accept)||
    ((ld||st)&&(vaddr!=va||mem_addr!=pa))||(accept&&st&&wr_data!=after_w(mrt)));
assign bad_tlb=sim&&after[323:0]!=d[2899:2576];
assign bad_counter=sim&&after[343:324]!=d[2919:2900];
assign bad_pending=sim&&after[356:344]!=d[2932:2920];
assign bad_epc=sim&&cp_epc!=new_epc;
assign bad_cp=sim&&after[477:389]!=d[3053:2965];
assign bad_pc=sim&&next_ip!=(hold?fpc:jump?vector:wait_id?fpc:branch?destpc:fpc+4);
assign bad_retire=sim&&(wb_we!=(retire&&ww)||(retire&&(wb_pc!=wp||wb_ir!=wi||
                                             (ww&&(wb_data!=wval||wb_rd!=wd)))));
genvar i;
wire [31:1] mismatch;
generate for(i=1;i<=31;i=i+1)begin: regs
    assign mismatch[i]=d[97+32*(i-1)+:32]!=(retire&&ww&&wd==i?wval:gpr[32*i+:32]);
end endgenerate
assign bad_gpr=sim&&(|mismatch);
assign bad_hold=sim&&((hold&&q[2575:0]!=d[2575:0])||q[2471:1448]!=d[2471:1448]);
assign bad_d=step&&(jump?d[96]:wait_id?d[96:32]!=q[96:32]:d[96:32]!={bounds&&!branch,fetched,fpc});
wire [1023:0] updated={d[1088:97],32'b0};
assign bad_e=step&&(d[1264]!=advance||(advance&&(d[1273:1265]!=dc||
      (dw&&d[1263:1259]!=dd)||(dc[5]&&d[1258:1227]!=dimm)||
      d[1226:1089]!={updated[32*drt+:32],updated[32*drs+:32],drt,drs,di,dpc})));
wire store_available=d[2542]&&d[2472]&&d[2541:2537]!=0&&d[2541:2537]==ert;
assign bad_m=step&&(d[1274]!=(ev&&!jump)||(ev&&!jump&&(
    d[1338:1275]!={ei,ep}||d[1407:1403]!=ert||(ew&&d[1412:1408]!=ed)||d[1447:1445]!={el,es,ew}||
    d[2575]!=eo||((el||es)&&d[1370:1339]!=eaddr)||(ew&&!el&&d[1444:1413]!=evr)||
    ((es||et)&&!store_available&&d[1402:1371]!=updated[ert*32+:32]))));
assign bad_w=step&&(d[2472]!=issue||(issue&&(
    d[2536:2473]!={mi,ip}||d[2542]!=(mfc||mw)||
    ((mfc||mw)&&(d[2541:2537]!=(mfc?mrt:md)||d[2574:2543]!=expected_wb)))));
wire [1:0] rank=ev?2:mv?1:0,rank_after=d[1264]?2:d[1274]?1:0;
assign bad_progress=step&&((wait_id&&!jump&&rank_after>=rank)||(advance&&ex_load));
assign older_irq=sim&&irq&&mv&&ms&&(|va[1:0])&&ip!=saved&&wb_valid&&!exception&&!mem_write;
assign mfc_consumer=sim&&issue&&mfc&&dv&&mrt!=0&&mrt==drs&&jump&&!d[1264];
assign late_status=sim&&wv&&wi[31:21]==11'h204&&wi[15:11]==12&&irq&&sr[1:0]==1&&new_epc==restart;
assign forwarded_status=sim&&issue&&mtc&&mi[15:11]==12&&wc&&mrt==wd&&wval[0]!=gpr[mrt*32]&&after[426]!=wval[0];
assign trap_priority=sim&&mv&&|ip[1:0]&&tlb_miss&&st&&fault&&number==4&&after[425:394]==ip;
assign mod_store=sim&&tlb_modified&&fault&&number==1&&!mem_write;
assign repair_hold=sim&&hold&&wv&&ww&&wd==mrt&&st&&wval!=gpr[wd*32+:32]&&!wb_valid;
assign extended_ex=step&&ev&&eo&&!jump&&ei[31:26]==8&&d[2575];
assign late_return=sim&&issue&&eret&&q[2932]&&(|hw_irq)&&!irq;
assign serial_flush=sim&&issue&&mi==32'h42000006&&ev&&dv&&!d[1274]&&!d[1264]&&!d[96];
endmodule
