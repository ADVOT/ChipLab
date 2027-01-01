// Course pipeline proof. Each valid slot is identified by its PC and word.
// Values completing at MEM/WB and EX/MEM are outstanding *older* results.
// The witnesses below enforce consistency of decoded controls, operands
// and bypass availability on the very next edge. Invalid slots may contain
// arbitrary residual data. No assumption is made on ALU results, addresses,
// initial register values, incoming memory data, or hazard outcomes.
module describe(input wire [31:0] ip,word,a,b,
    output wire legal,load,store,wr,go,early_a,early_b,ex_a,ex_b,
    output wire [4:0] dst, output wire [31:0] target,alu,ea,
    output wire [8:0] control, output wire [31:0] imm);
wire [13:0] op;
course_reference u(.ip(ip),.word(word),.a(a),.b(b),.read_result(32'b0),.normal(legal),
    .read_word(load),.write_word(store),.reg_write(wr),.redirect(go),.dest(dst),
    .result(alu),.next_ip(target),.effective(ea),.early_a(early_a),.early_b(early_b),
    .ex_a(ex_a),.ex_b(ex_b),.families(op));
// The course controller numbers the operations 0..13 in the order of "op".
wire [3:0] code=op[12]?1:op[11]?2:op[10]?3:op[9]?4:op[8]?5:load?6:store?7:
                op[5]?8:op[4]?9:op[3]?10:op[2]?11:op[1]?12:op[0]?13:0;
wire link=op[2]||op[0],use_imm=op[10]||op[9]||op[8]||load||store;
wire signed_imm=op[10]||load||store;
assign control={link,load,store,use_imm,wr,code};
assign imm={{16{signed_imm&&word[15]}},word[15:0]};
endmodule

module contract(
    input wire [2574:0] prior,input wire [1023:0] program_q,
    input wire clk,rst,im_load,im_serial,use_cache,input wire [31:0] rd_data,
    output wire [31:0] pc,ir,di,ei,mi,wi,next_ip,wb_data,wr_data,mem_addr,
    output wire [4:0] wb_rd,output wire wb_valid,wb_we,mem_read,mem_write,stall,flush,
    output wire [5:0] live,
    output wire good,bad_clear,bad_fetch,bad_stall,bad_redirect,bad_decode,
    output wire bad_execute,bad_memory,bad_writeback,bad_progress,
    output wire stall_ex,stall_id,stall_m,fast_store,newest_wins,wb_to_id,wrong_path
);
wire [2574:0] d;
wire [1023:0] program_d;
wire [31:0] fpc=prior[31:0]^32'h3000;
wire [31:0] dpc=prior[63:32],epc=prior[1120:1089],mpc=prior[1306:1275],wpc=prior[2504:2473];
assign di=prior[95:64];
assign ei=prior[1152:1121];
assign mi=prior[1338:1307];
assign wi=prior[2536:2505];
wire dv=prior[96],ev=prior[1264],mv=prior[1274],wv=prior[2472];
wire [1023:0] regfile={prior[1088:97],32'b0};
wire [1023:0] ram=prior[2471:1448];
wire [4:0] drs=di[25:21],drt=di[20:16],ers=ei[25:21],ert=ei[20:16],mrt=mi[20:16];
wire [31:0] ma=prior[1370:1339],mval=prior[1444:1413],wval=prior[2574:2543];
wire [4:0] dd,ed,md,wd;
wire nd,ne,nm,nw,dl,el,ml,ds,es,ms,dw,ew,mw,ww,taken,da0,db0,da1,db1,ea1,eb1;
wire [31:0] destpc,evr,eaddr,dimm,eimm;
wire [8:0] dc,ec;
describe W(.ip(wpc),.word(wi),.a(32'b0),.b(32'b0),.legal(nw),.wr(ww),.dst(wd));
describe M(.ip(mpc),.word(mi),.a(32'b0),.b(32'b0),.legal(nm),.wr(mw),.load(ml),.store(ms),.dst(md));
wire wc=wv&&ww&&wd!=0,mc=mv&&mw&&md!=0,ecw=ev&&ew&&ed!=0;
wire [31:0] mrdata=use_cache?rd_data:ram[ma[6:2]*32+:32];
wire [31:0] mresult=ml?mrdata:mval;
function automatic [31:0] after_w(input [4:0] id);
    after_w=wc&&wd==id?wval:regfile[id*32+:32];
endfunction
function automatic [31:0] after_m(input [4:0] id);
    after_m=mc&&md==id?mresult:after_w(id);
endfunction
wire [31:0] ea=after_m(ers),eb=after_m(ert);
describe E(.ip(epc),.word(ei),.a(ea),.b(eb),.legal(ne),.wr(ew),.load(el),.store(es),.dst(ed),
           .ex_a(ea1),.ex_b(eb1),.alu(evr),.ea(eaddr),.control(ec),.imm(eimm));
// Decode sees the architectural register file after all older writers.
// It may use an E- or M-dependent value only once the interlock releases.
wire [31:0] da=ecw&&ed==drs?evr:after_m(drs);
wire [31:0] db=ecw&&ed==drt?evr:after_m(drt);
describe D(.ip(dpc),.word(di),.a(da),.b(db),.legal(nd),.wr(dw),.load(dl),.store(ds),.dst(dd),
           .go(taken),.target(destpc),.early_a(da0),.early_b(db0),.ex_a(da1),.ex_b(db1),.control(dc),.imm(dimm));
wire earlier=ecw && ((da0&&ed==drs)||(db0&&ed==drt));
wire late_load=mc && ml && ((da0&&md==drs)||(db0&&md==drt));
wire ex_load=ecw && el && ((da1&&ed==drs)||(db1&&ed==drt));
wire wait_id=dv && (earlier||late_load||ex_load);
wire issue=dv&&!wait_id;
assign live={wait_id,issue,dv,ev,mv,wv};
wire redirect=issue&&taken;
wire fetched=fpc[31:7]==25'h60&&fpc[1:0]==0;
wire [31:0] fetch_word=program_q[fpc[6:2]*32+:32];
wire [31:0] fetch_next=wait_id?fpc:redirect?destpc:fpc+4;
wire unready=ev&&mc&&ml&&((ea1&&md==ers)||(eb1&&md==ert));
// Invariant encoding. Normalize only live metadata. Invalid contents stay
// free. The store data can be stale if this cycle's WB will repair it.
wire [2574:0] q;
assign q[1152:0]=prior[1152:0];
assign q[1273:1153]=ev?
    {ec,1'b1,ed,eimm,regfile[ert*32+:32],regfile[ers*32+:32],ert,ers}:prior[1273:1153];
assign q[1370:1274]=prior[1370:1274];
assign q[1402:1371]=mv&&ms&&!(wc&&wd==mrt)?regfile[32*mrt+:32]:prior[1402:1371];
assign q[1412:1403]=mv?{md,mrt}:prior[1412:1403];
assign q[1444:1413]=mval;
assign q[1447:1445]=mv?{ml,ms,mw}:prior[1447:1445];
assign q[2536:1448]=prior[2536:1448];
assign q[2542:2537]=wv?{ww,wd}:prior[2542:2537];
assign q[2574:2543]=wval;
wire [31:0] wb_pc,wb_ir;
chiplab_pipe_cut dut(.*);
assign good=!rst&&!im_load&&(!dv||nd)&&(!ev||ne)&&(!mv||nm)&&(!wv||nw)&&!unready;
assign next_ip=d[31:0]^32'h3000;
assign bad_clear=(rst&&(|d)) || program_d!=(im_load?{program_q[1022:0],im_serial}:program_q);
assign bad_fetch=(!rst&&!im_load)&&(pc!=fpc||ir!=fetch_word);
assign bad_stall=good&&stall!=wait_id;
assign bad_redirect=good&&(flush!=redirect||next_ip!=fetch_next||
    (wait_id?d[96:32]!=prior[96:32]:d[96:32]!={fetched&&!redirect,fetch_word,fpc}));
wire [1023:0] newregs={d[1088:97],32'b0};
// The operand captured for next EX must equal the *post-WB* register file.
// A consumer requiring an unforwardable load cannot occupy next EX.
wire early_load_use=issue&&ecw&&el&&((da1&&ed==drs)||(db1&&ed==drt));
assign bad_decode=good&&(d[1264]!=issue||early_load_use||
    (issue&&d[1273:1089]!={dc,1'b1,dd,dimm,newregs[32*drt+:32],newregs[32*drs+:32],drt,drs,di,dpc}));
wire store_available=d[2542]&&d[2472]&&d[2541:2537]!=0&&d[2541:2537]==ert;
// When next WB writes the store source, the MEM bypass must be used.
// Otherwise the stored operand in MEM must be the post-WB register.
assign bad_execute=good&&(d[1274]!=ev || (ev&&(
    d[1338:1275]!={ei,epc}||d[1412:1403]!={ed,ert}||d[1447:1445]!={el,es,ew}||
    ((el||es)&&d[1370:1339]!=eaddr) || (ew&&!el&&d[1444:1413]!=evr) ||
    (es&&!store_available&&d[1402:1371]!=newregs[ert*32+:32]))));
wire [31:0] store_word=after_w(mrt);
wire [31:0] ram_error;
genvar j;
generate for(j=0;j<32;j=j+1)begin: Store
    assign ram_error[j]=d[1448+32*j+:32]!=((!use_cache&&mv&&ms&&ma[6:2]==j)?store_word:ram[32*j+:32]);
end endgenerate
assign bad_memory=good&&(d[2472]!=mv||
    (mv&&(d[2542:2473]!={mw,md,mi,mpc}||(mw&&d[2574:2543]!=mresult)))||
    mem_read!=(use_cache&&mv&&ml)||mem_write!=(use_cache&&mv&&ms)||
    (mv&&(ml||ms)&&mem_addr!=ma)||(mv&&ms&&wr_data!=store_word)||(|ram_error));
wire [31:1] reg_error;
generate for(j=1;j<=31;j=j+1)begin: Commit
    assign reg_error[j]=newregs[32*j+:32]!=after_w(j);
end endgenerate
assign bad_writeback=good&&((|reg_error)||wb_valid!=wv||wb_we!=(wv&&ww)||
    (wv&&(wb_pc!=wpc||wb_ir!=wi||(ww&&(wb_rd!=wd||wb_data!=wval)))));
wire [1:0] rank=ev?2:mv?1:0,rank_after=d[1264]?2:d[1274]?1:0;
assign bad_progress=good&&stall&&(rank_after>=rank||flush);
assign stall_ex=good&&stall&&ex_load&&!earlier;
assign stall_id=good&&stall&&earlier&&!late_load;
assign stall_m=good&&stall&&!earlier&&late_load;
assign fast_store=good&&ev&&el&&ed!=0&&issue&&ds&&ed==drt&&drt!=drs;
assign newest_wins=good&&mc&&wc&&md==wd&&!ml&&ev&&ea1&&ers==md&&mval!=wval;
assign wb_to_id=good&&wc&&issue&&drs==wd&&da1&&wval!=regfile[32*wd+:32];
assign wrong_path=good&&flush&&fetched&&fetch_word[31:26]==43&&d[96]==0;
endmodule
