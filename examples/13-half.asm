.data 128
A: .word 0
.text
addiu $t0,$zero,128   # [1]
lui $t1,34884   # [1]
ori $t1,$t1,8721   # [1]
sw $t1,0($t0)   # [2]
lb $t2,3($t0)   # [3]
sh $t2,0($t0)   # [4]
lw $t3,0($t0)   # [5]
