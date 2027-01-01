.data 128
A: .word 10, 20, 30, 40, 50
.text
addiu $s0,$zero,128   # [1]
addu $s1,$zero,$zero   # [2]
addu $s2,$zero,$zero   # [3]
loop: slti $t3,$s2,5   # [3]
beq $t3,$zero,done   # [3]
sll $t0,$s2,2   # [4]
addu $t1,$s0,$t0   # [4]
lw $t2,0($t1)   # [4]
addu $s1,$s1,$t2   # [4]
addiu $s2,$s2,1   # [5]
j loop   # [5]
done: addu $v0,$s1,$zero   # [6]
