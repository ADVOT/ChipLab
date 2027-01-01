`timescale 1ns/1ps
`default_nettype none
module verify_chip #(
    parameter PIPELINED=0, parameter TESTS=1
);
    reg clk=0,rst=0,im_load=0,im_serial=0;
    reg [1:0] bus_wait;
    reg bus_busy=0;
    reg [5:0] hw_irq=0,timer_irq;
    reg [15:0] irq_after;
    wire [31:0] wb_pc,wb_ir,wb_data;
    wire [4:0] wb_rd;
    wire wb_valid,wb_we,bus_hold,exception,interrupt,mem_write;
    // Inject the actual top and physical-name read probes. No simulated
    // memory, CPU or cache is attached to this test fixture.
    `include "probe.vh"
    integer f,g,t,rc,testnum,length,handler,sc,pp,commits,ta;
    integer pi,ci,i,j,k,d,n,retired,cycles,accesses,total,events;
    reg [2047:0] image_bits;
    reg [31:0] x[0:32],gr[0:31];
    reg [31:0] expected,want_pc,want_ir;
    wire handler_pc=wb_pc[31:7]==25'h1000003 || wb_pc[31:7]==25'h1000000 || wb_pc[31:7]==25'h17f8008;
    wire retire=wb_valid && wb_pc[1:0]==0 && ((wb_pc>=32'h3000 && wb_pc<32'h3000+length*4) ||
         (handler_pc && wb_pc[6:2]<handler));
    task automatic match(input integer pin,input [31:0] bits);
        if(bits!==x[pin])$fatal(1,"P%0d cycle=%0d pin=%0d got=%h want=%h",testnum,n,pin,bits,x[pin]);
    endtask
    initial begin
        f=$fopen("soc.hex","r");g=$fopen("commits.hex","r");
        if(!f||!g)$fatal(1,"missing test inputs");
        t=$fopen("retired.log","w");
        total=0;cycles=0;accesses=0;events=0;
        for(k=0;k<TESTS;k=k+1)begin
            rc=$fscanf(f,"%d%d%d%d%d%d%d%d%d%h",testnum,length,handler,sc,pp,commits,bus_wait,irq_after,timer_irq,image_bits);
            if(rc!=10||testnum!=k)$fatal(1,"header");
            #2; rst=1; im_load=1;
            for(i=2047;i>=0;i=i-1)begin
                im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1;
            end
            im_load=0; im_serial=0; #3; rst=0; retired=0;
            for(d=0;d<2;d=d+1)begin
                for(n=0;n<(d?pp:sc);n=n+1)begin
                    for(i=0;i<33;i=i+1)begin
                        rc=$fscanf(f,"%h",x[i]);
                        if(rc!=1)$fatal(1,"vectors");
                    end
                    if(d==PIPELINED)begin
                        #5;
                        match(0,mon_pc);match(1,mon_ir);match(4,mon_mem_read);match(5,mem_write);
                        match(12,wb_pc);match(13,wb_ir);match(14,wb_valid);match(15,wb_we);
                        match(16,wb_rd);match(17,wb_data);match(18,retire);
                        match(21,mon_epc);match(22,mon_badvaddr);match(24,mon_tlb_hit);
                        match(25,exception);match(26,interrupt);match(30,bus_hold);
                        if(mon_addr!==x[2][11:2]||mon_vm!==x[19][16]||mon_exl!==x[19][1]||mon_exc_code!==x[20][6:2])
                            $fatal(1,"P%0d C%0d address/control CP0",testnum,n);
                        if(mem_write || mon_mem_read)accesses=accesses+1;
                        if(interrupt || exception)events=events+1;
                        ta=retire;
                        if(ta)begin
                            rc=$fscanf(g,"%d%d%h%h",pi,ci,want_pc,want_ir);
                            if(rc!=4||pi!=k||ci!=retired||want_pc!==wb_pc||want_ir!==wb_ir)$fatal(1,"commit order");
                            $fwrite(t,"%d %d %h %h",k,retired,wb_pc,wb_ir);
                            for(i=0;i<32;i=i+1)begin
                                rc=$fscanf(g,"%h",gr[i]);
                                if(rc!=1)$fatal(1,"expected registers");
                            end
                        end
                        clk=1; #4; clk=0; #2; cycles=cycles+1;
                        if(ta)begin
                            for(i=0;i<32;i=i+1)begin
                                if(actual_gpr[i]!==gr[i])$fatal(1,"P%0d C%0d R%0d actual=%h expect=%h",k,n,i,actual_gpr[i],gr[i]);
                                $fwrite(t," %h",actual_gpr[i]);
                            end
                            $fwrite(t,"\n");
                            retired=retired+1;
                            total=total+1;
                        end
                    end
                end
            end
            if(retired!=commits)$fatal(1,"missing commit");
            for(j=0;j<1024;j=j+1)begin
                rc=$fscanf(f,"%h",expected);
                if(rc!=1||actual_ram[j]!==expected)$fatal(1,"P%0d RAM %0d actual=%h expected=%h",k,j,actual_ram[j],expected);
            end
        end
        $fclose(t);
        $display("PASS Monolithic P%0d programs=%0d cycles=%0d commits=%0d traps=%0d accesses=%0d RAM=%0d",PIPELINED,TESTS,cycles,total,events,accesses,TESTS*1024);
        $finish;
    end
endmodule
`default_nettype wire
