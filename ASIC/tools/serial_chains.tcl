# ECO of only the serial-loading input path after clock-tree synthesis.
# No clock exception, false path, changed uncertainty or altered I/O constraint.
read_db $::env(CL_DB)
set b [ord::get_db_block]
set mux [$b findInst EI0000]
set a [$mux findITerm A1]
set net [$a getNet]
if {[llength [$net getITerms]] != 2 || [llength [$net getBTerms]] > 0} {error "expected one leaf on the serial input buffer"}
set im [$b findNet im_serial]
# Resizer may already have inserted a hold buffer before the input buffer.
# Follow each driver back to im_serial and reject logic or branches.
set upstream $net
set cells {}
while {[$upstream getName] ne [$im getName]} {
    set found {}
    foreach t [$upstream getITerms] {
        if {[[$t getMTerm] getIoType] eq "OUTPUT"} { lappend found [$t getInst] }
    }
    if {[llength $found]!=1 || [llength $cells]>12} {error "unexpected serial driver count"}
    set drv [lindex $found 0]
    set name [[$drv getMaster] getName]
    if {![regexp {__([a-z]*buf)_[0-9]+$} $name] || [[[$drv findITerm X] getNet] getName] ne [$upstream getName]} {
        error "unexpected serial logic $name"
    }
    lappend cells [$drv getName]
    set upstream [[$drv findITerm A] getNet]
}
puts "Serial chain verified backwards from EI0000 to im_serial through $cells"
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
# Input -> register hold repair. Route through real cells, before the
# existing input buffer. Keep the previous loads and the clock tree intact.
foreach {signal amount} $::env(CL_PAD_HOLD) {
    if {![regexp {^(hw_irq|timer_irq|bus_wait|irq_after)\[[0-9]+\]$|^(im_load|bus_busy|rst)$} $signal]} {error "unsupported terminal $signal"}
    set prefix [string map [list "\[" "_" "\]" ""] $signal]
    set net [$b findNet $signal]
    set sinks [$net getITerms]
    if {[llength $sinks]!=1} {error "unexpected fanout at boundary $signal"}
    set sink [lindex $sinks 0]
    if {[[$sink getMTerm] getIoType] ne "INPUT"} {error "not an input sink"}
    lassign [[$sink getInst] getLocation] x y
    $sink disconnect
    for {set j 0} {$j<$amount} {incr j} {
        set cell [odb::dbInst_create $b $m hold_${prefix}_$j]
        $cell setPlacementStatus PLACED
        $cell setLocation [expr {$x+[$m getWidth]*($j+1)}] $y
        [$cell findITerm A] connect $net
        set net [odb::dbNet_create $b wait_${prefix}_$j]
        [$cell findITerm X] connect $net
        foreach {pin rail} {VPWR VPWR VGND VGND VPB VPWR VNB VGND} {
            [$cell findITerm $pin] connect [$b findNet $rail]
        }
    }
    $sink connect $net
    puts "ChipLab input hold ECO: $signal through $amount buffers before [[$sink getInst] getName]"
}
detailed_placement
check_placement -verbose
write_db serial.odb
write_def serial.def
write_verilog serial.nl.v
write_verilog -include_pwr_gnd serial.pnl.v
puts "ChipLab ECO: $::env(CL_BUFFER_COUNT) buffers on im_serial to EI0000 A1"
