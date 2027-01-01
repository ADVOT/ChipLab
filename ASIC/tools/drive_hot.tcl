# Pre-detailed-route, post-RCX ECO. The Python stage performs deterministic
# one-site legalization. Run OpenROAD's own placement checker afterwards.
read_db $::env(CL_DB)
set block [ord::get_db_block]
proc connections {cell} {
    set result {}
    foreach pin [$cell getITerms] {
        set t [$pin getMTerm]
        lappend result [list [$t getName] [$t getIoType] [$t getSigType] [[$pin getNet] getName]]
    }
    return [list [$cell getOrient] [lsort $result]]
}
proc apply_move {name original replacement x y nx} {
    set cell [[ord::get_db_block] findInst $name]
    set prev [$cell getMaster]
    if {[$prev getName] ne $original || [$cell getLocation] ne [list $x $y]} {
        error "Mismatch between the guide database and DEF: $name"
    }
    set before [connections $cell]
    if {$original ne $replacement} {
        set next [[ord::get_db] findMaster $replacement]
        if {[$prev getHeight]!=[$next getHeight] || [$next getWidth]-[$prev getWidth] ni {0 460}} {
            error "Incompatible standard cell: $replacement"
        }
        $cell swapMaster $next
    }
    # swapMaster can move the lower left corner of a mirrored cell.
    $cell setLocation $nx $y
    if {[[$cell getMaster] getName] ne $replacement || [$cell getLocation] ne [list $nx $y] || $before ne [connections $cell]} {
        error "Electrical/physical mismatch after replacement: $name"
    }
    puts "REPAIR_OK $name $original $replacement $x $y $nx $before"
}
source repair_sites.tcl
check_placement -verbose
write_db resized.odb
write_def resized.def
write_verilog resized.nl.v
write_verilog -include_pwr_gnd resized.pnl.v
puts "REPAIR_DONE"
