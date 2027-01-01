li    $t0, 0x87654321
srl   $t1, $t0, 4
sra   $t2, $t0, 4
andi  $t3, $t0, 0xff
sll   $t4, $t3, 16
ori   $s0, $t4, 0x00ff
slt   $s1, $t0, $zero
sltu  $s2, $t0, $zero
