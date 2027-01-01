# Replace only the verified distribution-tree inputs for EntryHi. The database
# at this point has a clock tree but no signal routes; GRT and DRT run again.
read_db $::env(CL_DB)
set b [ord::get_db_block]
proc tap {name port old new} {
    global b
    set i [$b findInst $name]
    set t [$i findITerm $port]
    if {[[$t getMTerm] getIoType] ne "INPUT" || [[$t getNet] getName] ne $old} {
        error "unexpected terminal or source $name $port $old"
    }
    set next [$b findNet $new]
    if {$next eq "NULL" || [$next getSigType] ne "SIGNAL"} {error "bad source $new"}
    $t disconnect
    $t connect $next
    if {[[$t getNet] getName] ne $new} {error "failed to connect $name $port"}
    puts "REWIRED $name $port $old $new"
}
source entryhi-nets.tcl
check_placement -verbose
write_db entryhi.odb
write_def entryhi.def
write_verilog entryhi.nl.v
write_verilog -include_pwr_gnd entryhi.pnl.v
puts "ENTRYHI_COMPLETE"
