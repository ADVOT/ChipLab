# Run outside the flow against the archived design; compare global slacks.
set d $::env(CL_CASE)
set name $::env(CL_TOP)
set corner $::env(CL_SCENE)
set ::env(CLOCK_PERIOD) $::env(CL_PERIOD)
if {$::env(CL_FF) > 0} {set ::env(CLOCK_PORT) clk} else {unset -nocomplain ::env(CLOCK_PORT)}
unset -nocomplain ::env(OPENLANE_SDC_IDEAL_CLOCKS)
set_cmd_units -time ns -capacitance pF -current mA -voltage V -resistance kOhm -distance um
define_corners $corner
read_liberty -corner $corner $::env(CL_TIMING)
read_verilog $d/routed.v
link_design $name
read_sdc $d/course.sdc
read_spef $d/timing/$::env(CL_RC).spef.gz
report_worst_slack -max -digits 8
report_worst_slack -min -digits 8
set from [all_registers -clock_pins]
set to [all_registers -data_pins]
if {[llength $from] != $::env(CL_FF)} {error "register inventory"}
set cfg [list -no_line_splits -group_path_count 1 -endpoint_path_count 1 -digits 8 -format full_clock_expanded -fields {capacitance slew fanout net input_pin}]
set regs [list -from $from -to $to]
foreach kind {min max} {
    report_checks -path_delay $kind -path_group CLCLK {*}$cfg > ports-$kind.rpt
    if {$::env(CL_FF)>0} {
        report_checks -path_delay $kind {*}$regs {*}$cfg > storage-$kind.rpt
        if {[llength [all_registers -async_pins]]>0} {
            report_checks -path_delay $kind -path_group asynchronous {*}$cfg > reset-$kind.rpt
        }
    }
}
if {$::env(CL_TAP) ne ""} {
    set pin [get_pins $::env(CL_TAP)]
    if {[llength $pin]!=1} {error "carry tap not unique"}
    report_checks -path_delay max {*}$regs -through $pin {*}$cfg > carry-max.rpt
}
puts "TIMED $name $corner [llength $from]"
exit
