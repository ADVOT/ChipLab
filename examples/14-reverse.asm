.data 128
A: .asciiz "CHIPLAB"
.text
addiu $s0,$zero,128   # [1]
addiu $s1,$zero,1   # [2]
addiu $s2,$zero,5   # [2]
test: slt $t4,$s1,$s2   # [3]
beq $t4,$zero,done   # [3]
addu $t0,$s0,$s1   # [4]
lbu $t2,0($t0)   # [4]
addu $t1,$s0,$s2   # [5]
lbu $t3,0($t1)   # [5]
sb $t3,0($t0)   # [5]
sb $t2,0($t1)   # [6]
addiu $s1,$s1,1   # [7]
addiu $s2,$s2,-1   # [7]
j test   # [8]
done: nop   # [8]
