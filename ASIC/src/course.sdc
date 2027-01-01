# ChipLab, SKY130 HD, nanoseconds and picofarads. Use a virtual timing
# reference on the combinational macros. Keep external reset checks timed.
set period $::env(CLOCK_PERIOD)
set data_inputs [all_inputs]
if {[info exists ::env(CLOCK_PORT)] && $::env(CLOCK_PORT) ne ""} {
    set clk_port [get_ports $::env(CLOCK_PORT)]
    create_clock -name CLCLK -period $period $clk_port
    set idx [lsearch -exact $data_inputs $clk_port]
    if {$idx < 0} {error "Clock input is missing"}
    set data_inputs [lreplace $data_inputs $idx $idx]
    set_driving_cell -lib_cell sky130_fd_sc_hd__clkbuf_4 -pin X $clk_port
} else {
    create_clock -name CLCLK -period $period
}
set clk [get_clocks CLCLK]
set_clock_transition 0.10 $clk
set_clock_uncertainty -setup 0.25 $clk
set_clock_uncertainty -hold 0.06 $clk
set_input_delay -max [expr {0.15*$period}] -clock $clk $data_inputs
set_input_delay -min 2.50 -clock $clk $data_inputs
set_output_delay -max [expr {0.15*$period}] -clock $clk [all_outputs]
set_output_delay -min -0.05 -clock $clk [all_outputs]
set_driving_cell -lib_cell sky130_fd_sc_hd__buf_2 -pin X $data_inputs
set_load 0.025 [all_outputs]
set_max_transition 0.75 [current_design]
set_max_capacitance 0.20 [current_design]
set_max_fanout 12 [current_design]
if {[info exists ::env(OPENLANE_SDC_IDEAL_CLOCKS)] && $::env(OPENLANE_SDC_IDEAL_CLOCKS)} {
    unset_propagated_clock [all_clocks]
} else {
    set_propagated_clock [all_clocks]
}
