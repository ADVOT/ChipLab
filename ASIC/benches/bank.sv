`timescale 1ns/1ps
`default_nettype none
module check_bank;
    reg clk=0,rst=0,we=0;
    reg [7:0] row;
    reg [31:0] wd;
    wire [31:0] rd;
    chiplab_bank dut(.*);
    reg [31:0] mem[0:255];
    integer i,j;
    task access(input [7:0] addr,input wr,input [31:0] data);
    begin
        row=addr;we=wr;wd=data; #3;
        if(rd!==(wr?data:mem[addr]))$fatal(1,"bypass before clock row %d",addr);
        clk=1; #4;
        if(wr)mem[addr]=data;
        we=0; wd=~wd; #3;
        if(rd!==mem[addr])$fatal(1,"storage row %d",addr);
        clk=0; #3;
        if(rd!==mem[addr])$fatal(1,"fall row %d",addr);
    end
    endtask
    initial begin
        row=0;wd=0;#3;rst=1; #3; rst=0;
        for(j=0;j<256;j=j+1)mem[j]=0;
        for(i=0;i<256;i=i+1)access(i,0,0);
        for(i=0;i<256;i=i+1)access(i,1,(32'h91b7ab1d*i)^32'hff000001);
        for(i=255;i>=0;i=i-1)access(i,0,0);
        for(i=0;i<1024;i=i+1)access($urandom,$urandom,$urandom);
        for(i=0;i<256;i=i+1)access(i,0,0);
        rst=1; #3;if(rd!==0)$fatal(1,"clear did not take effect between clocks");rst=0;
        for(j=0;j<256;j=j+1)mem[j]=0;
        for(i=0;i<256;i=i+1)access(i,0,0);
        $display("PASS bank: 256 x 32, 2304 vectors checking decode, write-through, edges, retention and asynchronous clear");
        $finish;
    end
endmodule
`default_nettype wire
