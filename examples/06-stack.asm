li    $a0, 5
jal   fact
j     done
fact:
addiu $sp, $sp, -8
sw    $ra, 4($sp)
sw    $a0, 0($sp)
slti  $t0, $a0, 2
beq   $t0, $zero, recur
li    $v0, 1
j     leave
recur:
addiu $a0, $a0, -1
jal   fact
lw    $a0, 0($sp)
mult  $a0, $v0
mflo  $v0
leave:
lw    $ra, 4($sp)
addiu $sp, $sp, 8
jr    $ra
done:
sw    $v0, 0($zero)
