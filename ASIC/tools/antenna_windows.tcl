# Read the post-filler database, without modifying or writing any geometry.
read_db $::env(CL_AUDIT_DB)
set block [ord::get_db_block]
if {[$block getName] ne $::env(CL_AUDIT_TOP)} { error "wrong ODB top" }
write_def routed.def
foreach name $::env(CL_AUDIT_NETS) {
    set net [$block findNet $name]
    if {$net eq "NULL" || [$net getWire] eq "NULL" || [$net getSigType] ne "SIGNAL"} {
        error "expected a routed signal net: $name"
    }
    puts "BEGIN_WINDOW $name"
    check_antennas -net $name -verbose -report_file $name.rpt
    puts "END_WINDOW $name"
}
puts "ANTENNA_WINDOWS_COMPLETE"
