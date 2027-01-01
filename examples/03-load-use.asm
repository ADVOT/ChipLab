.data 0
.word 21, 9, 0
.text
lw    $t0, 0($zero)
subu  $t1, $t0, $zero
addu  $t2, $t1, $t0
lw    $t3, 4($zero)
addu  $s0, $t2, $t3
sw    $s0, 8($zero)
