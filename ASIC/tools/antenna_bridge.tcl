# Incrementally route only the named nets. No cell placement or diode edits.
read_db $::env(CL_SOURCE)
set block [ord::get_db_block]
set tech [ord::get_db_tech]
set f [open bridge.def r]
set enc [odb::dbWireEncoder]
set name {}
while {[gets $f line]>=0} {
    if {[regexp {^    - ([a-zA-Z0-9_]+) } $line _ pin]} {
        if {$name ne {} || $pin ni $::env(CL_NETS)} {error "unexpected bridge header"}
        set name $pin
        set net [$block findNet $name]
        if {$net eq "NULL" || [$net getSigType] ne "SIGNAL"} {error "invalid signal $name"}
        set wire [$net getWire]
        if {$wire eq "NULL"} {error "missing signal route"}
        $enc begin $wire
        continue
    }
    if {$name eq {}} {continue}
    if {![regexp {^      (?:\+ ROUTED|NEW) (\w+) \( (\d+) (\d+) \) (.+)$} $line _ layer x y more]} {
        error "unsupported routing rectangle: $line"
    }
    $enc newPath [$tech findLayer $layer] ROUTED
    $enc addPoint $x $y
    if {[regexp {^\( ([0-9*]+) ([0-9*]+) \)( ;)?$} $more _ a b]} {
        if {$a eq "*"} {set a $x}
        if {$b eq "*"} {set b $y}
        $enc addPoint $a $b
    } elseif {[regexp {^(\w+)( ;)?$} $more _ via]} {
        set v [$tech findVia $via]
        if {$v eq "NULL"} {error "missing via $via"}
        $enc addTechVia $v
    } else {error "unsupported wire ending $more"}
    if {[string index $more end] eq ";"} {
        $enc end
        puts "REPLACED $name"
        set name {}
    }
}
close $f
if {$name ne {}} {error "incomplete bridge"}
check_placement -verbose
write_def fixed.def
write_verilog fixed.nl.v
write_verilog -include_pwr_gnd fixed.pnl.v
write_db fixed.odb
check_antennas -report_file bridge.rpt
puts "ROUTE_BRIDGE_COMPLETE"
