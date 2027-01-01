// A second simulator can exercise simple pins before the full SoC is built.
`default_nettype none
module vleaf(
  input wire clk, rst, en, cin,
  input wire [31:0] a, b,
  output wire [31:0] y,
  output wire cout, q, s, carry1,
  output wire [7:0] truth
);
  chiplab_basics bit_unit(.clk(clk),.rst(rst),.en(en),.a(a[0]),.b(b[0]),.cin(cin),
    .inv_a(truth[0]),.buf_a(truth[1]),.nand_ab(truth[2]),.nor_ab(truth[3]),
    .xor_ab(truth[4]),.and_ab(truth[5]),.or_ab(truth[6]),.sel_ab(truth[7]),
    .sum(s),.cout(carry1),.q(q));
  chiplab_adder add32(.a(a),.b(b),.cin(cin),.y(y),.cout(cout));
endmodule
`default_nettype wire
