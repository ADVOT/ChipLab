# ECO of only the serial-loading input path after clock-tree synthesis.
# No clock exception, false path, changed uncertainty or altered I/O constraint.
read_db $::env(CL_DB)
set b [ord::get_db_block]
set mux [$b findInst EI0000]
set a [$mux findITerm A1]
set net [$a getNet]
if {[llength [$net getITerms]] != 2 || [llength [$net getBTerms]] > 0} {error "expected one leaf on the serial input buffer"}
set im [$b findNet im_serial]
set driver [[lindex [$im getITerms] 0] getInst]
if {[[$driver findITerm X] getNet] ne $net && [[[$driver findITerm X] getNet] getName] ne [$net getName]} {error "program load net changed"}
set m [[ord::get_db] findMaster sky130_fd_sc_hd__buf_2]
lassign [$mux getLocation] x y
$a disconnect
for {set j 0} {$j < $::env(CL_BUFFER_COUNT)} {incr j} {
    set cell [odb::dbInst_create $b $m serial_hold_$j]
    $cell setPlacementStatus PLACED
    $cell setLocation [expr {$x+([$m getWidth]*($j+1))}] $y
    [$cell findITerm A] connect $net
    set net [odb::dbNet_create $b serial_data_$j]
    [$cell findITerm X] connect $net
    foreach {pin rail} {VPWR VPWR VGND VGND VPB VPWR VNB VGND} {
        [$cell findITerm $pin] connect [$b findNet $rail]
    }
}
$a connect $net
detailed_placement
check_placement -verbose
write_db serial.odb
write_def serial.def
write_verilog serial.nl.v
write_verilog -include_pwr_gnd serial.pnl.v
puts "ChipLab ECO: $::env(CL_BUFFER_COUNT) buffers on im_serial to EI0000 A1"
