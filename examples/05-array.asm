.data 128
array: .word 2,3,5,7,11,13,17,19
.text
la    $t0, array
li    $t1, 8
move  $s0, $zero
loop:
lw    $t2, 0($t0)
addu  $s0, $s0, $t2
addiu $t0, $t0, 4
addiu $t1, $t1, -1
bne   $t1, $zero, loop
sw    $s0, 0($t0)
