.data 128
A: .word 10, 20, 30, 40, 50
.text
addiu $a0,$zero,128   # [1]
addiu $a1,$zero,1   # [2]
jal swap   # [2]
j done   # [2]
swap: sll $t0,$a1,2   # [4]
addu $t0,$a0,$t0   # [4]
lw $t1,0($t0)   # [4]
lw $t2,4($t0)   # [5]
sw $t2,0($t0)   # [5]
sw $t1,4($t0)   # [6]
jr $ra   # [7]
done: nop   # [7]
