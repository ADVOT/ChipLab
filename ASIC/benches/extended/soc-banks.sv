`timescale 1ns/1ps
`default_nettype none
module check_soc #(
    parameter PIPELINED=0, parameter TESTS=1
);
    reg clk=0,rst=0,im_load=0,im_serial=0,use_cache=1;
    wire [31:0] pc,ir,mem_addr,wr_data,rd_data,wb_pc,wb_ir,wb_data;
    wire [4:0] wb_rd;
    wire [9:0] hits,requests;
    wire mem_read,mem_write,found,stall,flush,wb_valid,wb_we;
    reg [1:0] bus_wait;
    reg bus_busy=0;
    reg [5:0] hw_irq=0,timer_irq;
    reg [15:0] irq_after;
    wire [31:0] status,cause,epc,badvaddr,vaddr;
    wire tlb_hit,exception,interrupt,bus_valid,bus_ready,bus_accept,bus_hold,bus_store,redirect;
    chiplab_protected #(.PIPELINED(PIPELINED)) board(.*);
    reg [7:0] probe;
    integer f,g,t,rc,testnum,length,handler,sc,pp,commits;
    integer pi,ci,i,j,k,d,n,retired,cycles,accesses,total;
    reg [2047:0] image_bits;
    reg [31:0] regfile[0:31],x[0:32];
    reg [31:0] actual,expected,want_pc,eir;
    wire handler_pc=wb_pc[31:7]==25'h1000003 || wb_pc[31:7]==25'h1000000 || wb_pc[31:7]==25'h17f8008;
    wire retire=wb_valid && wb_pc[1:0]==0 && ((wb_pc>=32'h3000 && wb_pc<32'h3000+length*4) ||
         (handler_pc && wb_pc[6:2]<handler));
    task automatic match(input integer pin,input [31:0] bits);
        if(bits!==x[pin])$fatal(1,"P%0d cycle=%0d signal=%0d got=%h want=%h",testnum,n,pin,bits,x[pin]);
    endtask
    initial begin
        f=$fopen("soc.hex","r");g=$fopen("commits.hex","r");
        if(!f||!g)$fatal(1,"missing test inputs");
        t=$fopen("retired.log","w");
        total=0;cycles=0;accesses=0;
        for(k=0;k<TESTS;k=k+1)begin
            rc=$fscanf(f,"%d%d%d%d%d%d%d%d%d%h",testnum,length,handler,sc,pp,commits,bus_wait,irq_after,timer_irq,image_bits);
            if(rc!=10 || testnum!=k)$fatal(1,"header");
            #2; rst=1; im_load=1;
            for(i=2047;i>=0;i=i-1)begin
                im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1;
            end
            im_load=0; im_serial=0; #3; rst=0;
            for(i=0;i<32;i=i+1)regfile[i]=0;
            retired=0;
            for(d=0;d<2;d=d+1)begin
                for(n=0;n<(d?pp:sc);n=n+1)begin
                    for(i=0;i<33;i=i+1)begin
                        rc=$fscanf(f,"%h",x[i]);
                        if(rc!=1)$fatal(1,"vectors");
                    end
                    if(d==PIPELINED)begin
                        #5;
                        match(0,pc); match(1,ir); match(2,mem_addr); match(3,wr_data);
                        match(4,mem_read); match(5,mem_write); match(6,rd_data); match(7,found);
                        match(8,hits); match(9,requests); match(10,stall); match(11,flush);
                        match(12,wb_pc); match(13,wb_ir); match(14,wb_valid); match(15,wb_we);
                        match(16,wb_rd); match(17,wb_data); match(18,retire);
                        match(19,status);match(20,cause);match(21,epc);match(22,badvaddr);
                        match(23,vaddr);match(24,tlb_hit);match(25,exception);match(26,interrupt);
                        match(27,bus_valid);match(28,bus_ready);match(29,bus_accept);match(30,bus_hold);
                        match(31,bus_store);match(32,redirect);
                        if(bus_accept!==(mem_read || mem_write) || bus_accept!==(bus_valid && bus_ready))
                            $fatal(1,"non-atomic bus access");
                        if(bus_hold && (wb_valid || wb_we || bus_accept))$fatal(1,"stalled side effect");
                        if(exception && bus_accept)$fatal(1,"fault with a side effect");
                        if(mem_read || mem_write)accesses=accesses+1;
                        if(retire)begin
                            if(wb_we && wb_rd!=0)regfile[wb_rd]=wb_data;
                            rc=$fscanf(g,"%d%d%h%h",pi,ci,want_pc,eir);
                            if(rc!=4 || pi!=k || ci!=retired || want_pc!==wb_pc || eir!==wb_ir)
                                $fatal(1,"wrong architectural commit at P%0d, step %0d",k,retired);
                            $fwrite(t,"%d %d %h %h",k,retired,wb_pc,wb_ir);
                            for(i=0;i<32;i=i+1)begin
                                rc=$fscanf(g,"%h",expected);
                                if(rc!=1 || regfile[i]!==expected)$fatal(1,"architectural mismatch R%0d",i);
                                $fwrite(t," %h",regfile[i]);
                            end
                            $fwrite(t,"\n");
                            retired=retired+1;
                            total=total+1;
                        end
                        clk=1; #4; clk=0; #2; cycles=cycles+1;
                    end
                end
            end
            if(retired!=commits)$fatal(1,"missing commit");
            if(clk!==0)$fatal(1,"clock at debug port");
            force board.ram.wen=4'b0000;
            for(j=0;j<1024;j=j+1)begin
                if((j&3)==0)begin
                    probe=j[9:2];
                    force board.ram.row=probe;
                    #1;
                end
                rc=$fscanf(f,"%h",expected);
                case(j&3)
                    0:actual=board.ram.bank1;
                    1:actual=board.ram.bank2;
                    2:actual=board.ram.bank3;
                    3:actual=board.ram.bank4;
                endcase
                if(rc!=1 || actual!==expected)$fatal(1,"RAM read mismatch P%0d word %0d got %h expected %h",k,j,actual,expected);
            end
            release board.ram.row;
            release board.ram.wen;
        end
        $fclose(t);
        $display("PASS Linked P%0d programs=%0d cycles=%0d commits=%0d accesses=%0d RAM=%0d",PIPELINED,TESTS,cycles,total,accesses,TESTS*1024);
        $finish;
    end
endmodule
`default_nettype wire
