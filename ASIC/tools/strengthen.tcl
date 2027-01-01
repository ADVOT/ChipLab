# Post-GRT, pre-detailed-route ECO. Changing from and2_0 to and2_1 keeps
# the same LEF footprint, logic, connections, row and placement. Pin metal
# differs, so all detailed routes and sign-off analyses are rebuilt.
read_db $::env(CL_DB)
set block [ord::get_db_block]
set master [[ord::get_db] findMaster sky130_fd_sc_hd__and2_1]
set original [[ord::get_db] findMaster sky130_fd_sc_hd__and2_0]
if {[$master getWidth]!=[$original getWidth] || [$master getHeight]!=[$original getHeight]} {
    error "PDK footprint changed"
}
proc bindings {cell} {
    set pairs {}
    foreach pin [$cell getITerms] {
        set t [$pin getMTerm]
        lappend pairs [list [$t getName] [$t getIoType] [$t getSigType] [[$pin getNet] getName]]
    }
    return [list [$cell getLocation] [$cell getOrient] [lsort $pairs]]
}
set changed 0
foreach id $::env(CL_AND_INSTANCES) {
    set cell [$block findInst $id]
    if {[[$cell getMaster] getName] ne "sky130_fd_sc_hd__and2_0"} {error "not minimum drive: $id"}
    set before [bindings $cell]
    $cell swapMaster $master
    if {[[$cell getMaster] getName] ne "sky130_fd_sc_hd__and2_1" || $before ne [bindings $cell]} {
        error "incompatible replacement: $id"
    }
    puts "DRIVE_OK $id $before"
    incr changed
}
check_placement -verbose
write_db resized.odb
write_def resized.def
write_verilog resized.nl.v
write_verilog -include_pwr_gnd resized.pnl.v
puts "DRIVE_COUNT $changed"
