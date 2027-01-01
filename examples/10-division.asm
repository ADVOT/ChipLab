li    $t0, -37
li    $t1, 5
div   $t0, $t1
mflo  $s0
mfhi  $s1
mult  $s0, $t1
mflo  $t2
addu  $s2, $t2, $s1
