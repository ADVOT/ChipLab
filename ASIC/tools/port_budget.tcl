# Estimate data arrival on every real input at the slow-cell corner using
# placed signal and clock trees. Estimates guide buffers only. No timing
# exception, waiver or change to the signoff SDC is made here.
set_cmd_units -time ns -capacitance pF -current mA -voltage V -resistance kOhm -distance um
read_liberty $::env(CL_LIB)
read_db $::env(CL_DB)
set ::env(CLOCK_PORT) clk
read_sdc $::env(CL_SDC)
set_wire_rc -signal -layer met2
set_wire_rc -clock -layer met2
estimate_parasitics -placement
set sta_report_default_digits 6
report_clock_latency
puts "==== DESIGN ESTIMATE ===="
report_worst_slack -min
report_worst_slack -max
report_checks -path_delay min -fields {slew cap input net fanout} -format full_clock_expanded -group_path_count 3 -sort_by_slack
report_checks -from [all_registers -clock_pins] -to [all_registers -data_pins] -path_delay min -format full_clock_expanded -group_path_count 1
puts "==== PORT ESTIMATES ===="
foreach p [all_inputs] {
    set name [get_property $p full_name]
    if {$name eq "clk"} { continue }
    set paths [find_timing_paths -from $p -path_delay min -sort_by_slack -group_path_count 1]
    if {[llength $paths] == 0} { puts "NO_PATH $name"; continue }
    set worst [lindex $paths 0]
    set end [get_property [get_property $worst endpoint] full_name]
    set slack [get_property $worst slack]
    puts "BUDGET $name $end $slack"
}
puts "==== LIMIT ESTIMATES ===="
report_check_types -max_slew -max_capacitance -max_fanout -violators
