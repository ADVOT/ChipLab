addiu $t0, $zero, 5
addiu $s0, $zero, 0
loop:
addu  $s0, $s0, $t0
addiu $t0, $t0, -1
bne   $t0, $zero, loop
sw    $s0, 64($zero)
