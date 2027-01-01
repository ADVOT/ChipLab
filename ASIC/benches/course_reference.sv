// Independent architectural transition for the teaching ISA. No delay slot.
// Operands must be the values before this instruction becomes visible.
// "normal" covers encodings emitted by the course assembler, including nop.
module course_reference(
    input wire [31:0] ip,word,a,b,read_result,
    output wire normal,read_word,write_word,reg_write,redirect,
    output wire [4:0] dest,
    output wire [31:0] result,next_ip,effective,
    output wire early_a,early_b,ex_a,ex_b,late_b,source_a,source_b,
    output wire [13:0] families
);
wire [5:0] op=word[31:26],fn=word[5:0];
wire [4:0] rs=word[25:21],rt=word[20:16],rd=word[15:11];
wire [31:0] sx={{16{word[15]}},word[15:0]},zx={16'b0,word[15:0]};
wire add_u=op==0&&fn==33,sub_u=op==0&&fn==35,jr=op==0&&fn==8,jalr=op==0&&fn==9;
wire lui=op==15,ori=op==13,add_iu=op==9,beq=op==4,bne=op==5,j=op==2,jal=op==3;
wire zero=word==0;
wire [31:0] inc=ip+32'd4;
assign read_word=op==35;
assign write_word=op==43;
assign families={zero,add_u,sub_u,add_iu,ori,lui,read_word,write_word,beq,bne,j,jal,jr,jalr};
assign normal=(|families) && (op!=0||word[10:6]==0) && (!lui||rs==0) &&
              (!(jr||jalr)||rt==0) && (!jr||rd==0);
assign reg_write=add_u||sub_u||add_iu||ori||lui||read_word||jal||jalr;
assign dest=jal?5'd31:op==0?rd:rt;
assign effective=a+sx;
assign result=add_u?a+b:sub_u?a-b:add_iu?effective:ori?a|zx:lui?{word[15:0],16'b0}:
              read_word?read_result:jal||jalr?inc:32'b0;
wire take=(beq&&a==b)||(bne&&a!=b);
assign redirect=jr||jalr||j||jal||take;
assign next_ip=jr||jalr?a:j||jal?{ip[31:28],word[25:0],2'b00}:take?inc+(sx<<2):inc;
assign early_a=beq||bne||jr||jalr;
assign early_b=beq||bne;
assign ex_a=add_u||sub_u||add_iu||ori||read_word||write_word;
assign ex_b=add_u||sub_u;
assign late_b=write_word;
assign source_a=early_a||ex_a;
assign source_b=early_b||ex_b||late_b;
endmodule
