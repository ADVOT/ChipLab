`timescale 1ns/1ps
`default_nettype none
module check_logisim;
  reg clk=0;
  reg rst=0;
  reg im_load=0;
  reg im_serial=0;
  reg use_cache=0;
  reg [31:0] rd_data=0;
  wire [31:0] mem_addr;
  wire [31:0] wr_data;
  wire mem_read;
  wire mem_write;
  wire [31:0] pc;
  wire [31:0] ir;
  wire wb_we;
  wire [4:0] wb_rd;
  wire [31:0] wb_data;
  wire [31:0] wb_pc;
  wire [31:0] wb_ir;
  wire wb_valid;
  wire stall;
  wire flush;
  chiplab_pipe dut(.*);
  reg [1023:0] image_bits;
  localparam integer W=235;
  reg [W-1:0] golden,mask;
  integer fd,rc,frame,i,j,bad,ones;
  wire [W-1:0] probe={flush,stall,wb_valid,wb_ir,wb_pc,wb_data,wb_rd,wb_we,ir,pc,mem_write,mem_read,wr_data,mem_addr};
  task automatic sample;
    begin #4;
      rc=$fscanf(fd,"%h %h",golden,mask);
      if(rc!=2) $fatal(1,"Trace ended at %d",frame);
      if((probe & mask) !== (golden & mask)) begin
        bad=0;
        for(j=0;j<W;j=j+1) if(mask[j] && probe[j]!==golden[j]) begin
          if(bad<12) $display("Mismatch frame=%0d index=%0d expected=%b actual=%b",frame,j,golden[j],probe[j]);
          bad=bad+1;
        end
        $fatal(1,"Mismatches %0d",bad);
      end
      ones=ones+$countones(mask);
      frame=frame+1; clk=1; #4; clk=0; #3;
    end
  endtask
  initial begin
    fd=$fopen("logisim-ports.hex","r"); if(!fd) $fatal(1,"missing Logisim oracle"); frame=0; ones=0; #2;
    // forward
    rst=1; #3;
    image_bits=1024'h08000c072405ffff10840001006220218c230000ac2200002402002a24010020;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(16) sample();
    // alu
    rst=1; #3;
    image_bits=1024'h08000c0d8c090000ac0800008c08007cac07007c3407ffff24a6002a2405ffd60042002100612023002218212402ffff3421f1233c018001;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(21) sample();
    // branches
    rst=1; #3;
    image_bits=1024'h08000c0a8c060024ac020024142000022405ff85102000011420fffd2421ffff004110212402000024010004;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(32) sample();
    // calls
    rst=1; #3;
    image_bits=1024'h08000c0c02200008244200042402ffff03e000080084102108000c0c005090210100880934083028245000010c000c072404000b;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(32) sample();
    // edge-words
    rst=1; #3;
    image_bits=1024'h1000ffe00000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000008000c1f2409005a115f00018c0a007cac1f007c341fffff;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(18) sample();
    // store-bypass
    rst=1; #3;
    image_bits=1024'h08000c07ac000004102300018c030004ac0200048c020000ac01000024010025;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(18) sample();
    // load-address
    rst=1; #3;
    image_bits=1024'h08000c07ac000010146000018c430000ac4100008c020000ac01000024010010;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(20) sample();
    // id-hold
    rst=1; #3;
    image_bits=1024'h08000c07ac020000144100012402000cac010008102000012401000024010009;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(17) sample();
    // rom-window
    rst=1; #3;
    image_bits=1024'h24210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001242100012421000124210001ac010000;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(39) sample();
    // jump-src
    rst=1; #3;
    image_bits=1024'h08000c0624040004ac000018004018098c020018ac01001834013014;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(18) sample();
    // stream0
    rst=1; #3;
    image_bits=1024'h08000c1cac00002c00c33021ac05007834c730ed00c418233c0913073c06ee2034c8ab57004208213c074654ac03005024c40923ac0600343c0657e9346157f2010208238c08000c24c4bc2e2521230600c4182300234821348180c98c03005c008418238c0300400004482100e00023ac090054;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(35) sample();
    // stream1
    rst=1; #3;
    image_bits=1024'h08000c1c002528233446d09c00444023246047f8ac0300083c02b3108c07006c2443242f3c06dde03508ff430123482134c8c01b8c010074006140238c070050242251673c076c370040202100a620213c04c1378c03001424a36e2c24a9cd1724a78f9f3c0765e58c0100383c090f15ac030064;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(35) sample();
    // stream2
    rst=1; #3;
    image_bits=1024'h08000c1c8c0500408c0400003c0325da0123402300c93021008130213c027ea934240ee800803021006530238c020024ac080044ac02007c34e10d45010120238c060018ac030000008040233c041fa324e4c9aa3485f115ac06007c34e7e6a6ac02002424440651ac050014ac0400383c025543;
    im_load=1; for(i=1023;i>=0;i=i-1)begin im_serial=image_bits[i]; #1; clk=1; #1; clk=0; #1; end
    im_load=0; im_serial=0; #3; rst=0; repeat(35) sample();
    $display("PASS Logisim pipe-ports cycles=%0d known_bits=%0d mismatches=0",frame,ones); $finish;
  end
endmodule
`default_nettype wire
