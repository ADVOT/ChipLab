.data 32
.word 8, 13, 21, 34, 55, 89, 144, 233
.text
lw    $t0, 40($zero)
lw    $t1, 44($zero)
lw    $t2, 48($zero)
addu  $t3, $t0, $t1
sw    $t3, 52($zero)
lw    $s0, 52($zero)
subu  $s1, $s0, $t2
