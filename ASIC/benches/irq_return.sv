// Regression for taking an interrupt on the same retirement that clears
// Status.EXL. Drive real serial IM pins. No internal test override is used.
module return_test;
    reg [2047:0] image;
    reg clk=0,rst=0,im_load=0,im_serial=0;
    wire [1:0] bus_wait=0;wire bus_busy=0;
    reg [5:0] hw_irq=0;
    wire [5:0] timer_irq=6'h20;
    reg [15:0] irq_after=3;
    wire use_cache=1;
    wire [31:0] rd_data=0;
    wire [31:0] wb_pc,wb_ir,wb_data;
    wire [4:0] wb_rd;
    wire wb_valid,wb_we,exception,interrupt,bus_hold,mem_write;
    // PLACEHOLDER
    integer i,n,t,seen,retired,expected;
    task pulse;
        begin #3;clk=1;#3;clk=0;#3;end
    endtask
    initial begin
        image=0;
        // Enter EXL without changing EPC, latch a pending IP7 request.
        image[0+:32]=32'h3408fc03;
        image[32+:32]=32'h40886000;
        image[64+:32]=32'h3408fc01;
        image[96+:32]=32'h40886000;
        image[128+:32]=32'h24101111;
        image[1024+:32]=32'h401b7000; // mfc0 k1,EPC
        image[1056+:32]=32'h42000018;
        for(n=0;n<4;n=n+1)begin
            #1;rst=1;im_load=1;hw_irq=0;
            irq_after=n==0?3:n==1?4:0;
            for(i=2047;i>=0;i=i-1)begin im_serial=image[i];pulse();end
            im_load=0;im_serial=0;#3;rst=0;
            seen=0;retired=0;expected=0;
            for(t=0;t<55&&retired<7;t=t+1)begin
                hw_irq=(n>=2&&retired==(n==2?2:3))?6'h20:0;
                #4;
                if(exception!==0 || bus_hold!==0 || mem_write!==0)$fatal(1,"unexpected side effect");
                if(interrupt===1)seen=seen+1;
                if(wb_valid===1)begin
                    case(retired)
                        0,1,2,3:expected=32'h3000+retired*4;
                        4:expected=32'hbfc00400;
                        5:expected=32'hbfc00404;
                        6:expected=32'h3010;
                    endcase
                    $display("%0d %0d %08x %08x %01x %02x %08x %01x",n,t,wb_pc,wb_ir,wb_we,wb_rd,wb_data,interrupt);
                    if(wb_pc!==expected)$fatal(1,"unexpected commit PC");
                    if(retired==3 && interrupt!==1)$fatal(1,"did not sample pending IRQ");
                    if(retired==4 && {wb_we,wb_rd,wb_data}!=={1'b1,5'd27,32'h3010})
                        $fatal(1,"IRQ_RETURN_EPC expected 00003010, got %08x",wb_data);
                    if(retired==6 && {wb_we,wb_rd,wb_data}!=={1'b1,5'd16,32'h1111})$fatal(1,"resume");
                    retired=retired+1;
                end
                pulse();
            end
            if(seen!=1||retired!=7)$fatal(1,"incomplete interrupt service");
        end
        $display("PASS IRQ_RETURN scenarios=4 commits=28");$finish;
    end
endmodule
