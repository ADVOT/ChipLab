# Add a data buffer to each short external path with <0.15 ns hold
# margin in the worst extracted SS scene. The reset path remains timed.
read_db $::env(CL_DB)
set b [ord::get_db_block]
set m [[ord::get_db] findMaster sky130_fd_sc_hd__buf_2]
foreach bit {19 12 29 7 18} {
    set port [$b findNet [format {wd[%d]} $bit]]
    set driver [[lindex [$port getITerms] 0] getInst]
    set net [[$driver findITerm X] getNet]
    set sinks {}
    foreach term [$net getITerms] {
        if {[[$term getMTerm] getIoType] eq "INPUT"} {lappend sinks $term}
    }
    if {[llength $sinks]!=1 || [llength [$net getITerms]]!=2} {error "unexpected wd leaf $bit"}
    set sink [lindex $sinks 0]
    lassign [$driver getLocation] x y
    lassign [[$sink getInst] getLocation] u v
    $sink disconnect
    for {set j 0} {$j < $::env(CL_BUFFER_COUNT)} {incr j} {
        set cell [odb::dbInst_create $b $m bank_hold_${bit}_$j]
        $cell setPlacementStatus PLACED
        $cell setLocation [expr {$x+($u-$x)*($j+1)/($::env(CL_BUFFER_COUNT)+1)}] [expr {$y+($v-$y)*($j+1)/($::env(CL_BUFFER_COUNT)+1)}]
        [$cell findITerm A] connect $net
        set net [odb::dbNet_create $b bank_data_${bit}_$j]
        [$cell findITerm X] connect $net
        foreach {pin rail} {VPWR VPWR VGND VGND VPB VPWR VNB VGND} {
            [$cell findITerm $pin] connect [$b findNet $rail]
        }
    }
    $sink connect $net
    puts "ChipLab bank hold ECO: bit $bit, $::env(CL_BUFFER_COUNT) buffers"
}
detailed_placement
check_placement -verbose
write_db serial.odb
write_def serial.def
write_verilog serial.nl.v
write_verilog -include_pwr_gnd serial.pnl.v
