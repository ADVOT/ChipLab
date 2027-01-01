// The testbench drives only the physical input ports of chiplab_mx{1,5}.
// All mon_* wires are read-only observations of named RTL unit outputs.
#include "Vchip.h"
#include "taps.h"
#include <array>
#include <cstdint>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <memory>
#include <sstream>
#include <stdexcept>
#include <vector>

using u32=std::uint32_t;
using u64=std::uint64_t;
struct Run {
    std::ifstream data{"stress.hex"},pins{"cycles.hex"};
    std::ofstream actual{"actual.log"},timing{"latency.hex"},observations{"extension.bin",std::ios::binary};
    std::unique_ptr<Vchip> model=std::make_unique<Vchip>();
    Vchip& d=*model;
    unsigned id=0,cycle=0,total=0,events=0,reads=0,stores=0,cycles=0,hits=0,holds=0;
    unsigned mode;
    explicit Run(unsigned pipe):mode(pipe) {
        if(mode>1||!data||!pins||!actual||!timing||!observations)throw std::runtime_error("test files/mode");
        data>>std::hex;pins>>std::hex;
        d.clk=d.rst=d.im_load=d.im_serial=d.hw_irq=d.timer_irq=d.bus_busy=d.bus_wait=d.irq_after=0;
        d.eval();
    }
    template<size_t N> static std::array<u32,N> words(std::istream& f){
        std::array<u32,N> x;
        for(u32& v:x)if(!(f>>v))throw std::runtime_error("incomplete vectors");
        return x;
    }
    void eq(u64 a,u64 b,const char* label,unsigned sub=0) const {
        if(a==b)return;
        std::ostringstream msg;
        msg<<"fixture "<<id<<" cycle "<<cycle<<" "<<label<<"["<<sub<<"] got 0x"<<std::hex<<a<<" expected 0x"<<b;
        throw std::runtime_error(msg.str());
    }
    void clock(){
        d.clk=1;d.eval();d.clk=0;d.eval();
    }
    static bool inside(u32 pc,u32 n,u32 h){
        const u32 page=pc&~127u;
        return !(pc&3)&&((pc>=0x3000&&pc<0x3000+n*4)||
            ((page==0x80000000||page==0x80000180||page==0xbfc00400)&&(pc&127)<4*h));
    }
    void fixture(){
        cycle=0;
        auto x=words<12>(data);eq(x[0],id,"index");
        auto image=words<64>(data);
        std::vector<std::array<u32,34>> expected(x[9]);
        std::vector<std::array<u32,5>> exceptions(x[10]),requests(x[11]);
        for(auto& row:expected)row=words<34>(data);
        for(auto& row:exceptions)row=words<5>(data);
        for(auto& row:requests)row=words<5>(data);
        d.bus_wait=x[3];d.irq_after=x[4];d.timer_irq=x[5];d.bus_busy=0;
        d.rst=1;d.im_load=1;
        for(int k=2047;k>=0;k--){
            d.im_serial=(image[k/32]>>(k&31))&1;
            d.eval();clock();
        }
        d.im_serial=0;d.im_load=0;d.eval();
        for(unsigned i=0;i<1024;i++)eq(d.actual_ram[i],0,"reset RAM",i);
        for(unsigned i=0;i<32;i++)eq(d.actual_gpr[i],0,"reset GPR",i);
        d.rst=0;
        unsigned commits=0,access=0,traps=0,stalled=0;
        for(unsigned which=0;which<2;which++){
            auto header=words<3>(pins);
            eq(id,header[0],"timeline test");eq(which,header[1],"timeline mode");
            const u32 count=header[2];
            if(x[7+which])eq(count,x[7+which],"legacy timeline");
            for(u32 step=0;step<count;step++){
                auto ref=words<20>(pins);
                if(mode!=which)continue;
                cycle=step+1;
                d.bus_busy=(x[6]>>(step%32))&1;d.eval();
                u32 vals[]={d.mon_pc,d.mon_ir,d.wb_pc,d.wb_ir,d.wb_valid,d.wb_we,d.wb_rd,d.wb_data,
                    d.bus_hold,d.exception,d.irq_taken,d.mem_write,d.mon_mem_read,d.mon_addr,d.mon_tlb_hit,
                    d.mon_exc_code,d.mon_epc,d.mon_badvaddr,d.mon_vm,d.mon_exl};
                for(unsigned i=0;i<20;i++)eq(vals[i],ref[i],"pre-edge",i);
                for(unsigned n=0;n<TAP_CHUNKS;n++){
                    const u32 word=d.mon_sheet[n];
                    for(unsigned shift=0;shift<32;shift+=8)observations.put(char((word>>shift)&255));
                }
                bool retire=d.wb_valid && inside(d.wb_pc,x[1],x[2]);
                bool event=d.exception||d.irq_taken;
                bool request=d.mem_write||d.mon_mem_read;
                if(d.bus_hold){
                    eq(d.wb_valid||d.wb_we||request,0,"hold side effect");
                    stalled++;
                }
                if(request){
                    auto& bus=requests.at(access++);
                    eq(d.mem_write,bus[0],"store");
                    eq(d.mon_mem_read,bus[0]^1,"load");
                    eq(d.mon_vaddr,bus[1],"VA");eq(u32(d.mon_addr)<<2,bus[2],"PA");
                    eq(d.mem_write?d.mon_wdata:d.mon_rdata,bus[3],"data");
                    eq(d.mon_cache_hit,bus[4],"LRU");
                    hits+=d.mon_cache_hit;stores+=d.mem_write;reads+=d.mon_mem_read;
                }
                if(event){
                    auto& fault=exceptions.at(traps);
                    eq(d.irq_taken,fault[0]==0,"event kind");
                    eq(d.exception,fault[0]!=0,"sync fault");
                    if(!d.irq_taken)eq(d.mon_issue_pc,fault[1],"faulting PC");
                }
                u32 pc=d.wb_pc,ir=d.wb_ir;
                clock();
                if(request){
                    auto& b=requests.at(access-1);
                    eq(d.actual_ram[b[2]/4],b[3],"RAM at transaction",b[2]/4);
                }
                if(retire){
                    auto& row=expected.at(commits);
                    eq(pc,row[0],"PC");eq(ir,row[1],"machine word");
                    actual<<std::dec<<id<<" "<<commits<<std::hex<<std::setfill(' ')
                          <<" "<<std::setfill('0')<<std::setw(8)<<pc<<" "<<std::setw(8)<<ir;
                    for(unsigned i=0;i<32;i++){
                        eq(d.actual_gpr[i],row[2+i],"GPR",i);
                        actual<<" "<<std::setw(8)<<d.actual_gpr[i];
                    }
                    actual<<"\n";commits++;total++;
                }
                if(event){
                    auto& fault=exceptions.at(traps++);
                    eq(d.mon_exc_code,fault[0],"excCode");
                    eq(d.mon_epc,fault[2],"EPC");eq(d.mon_pc,fault[3],"vector");
                    eq(d.mon_badvaddr,fault[4],"badVAddr");eq(d.mon_exl,1,"EXL");
                    events++;
                }
                cycles++;
            }
        }
        eq(commits,expected.size(),"commits");eq(traps,exceptions.size(),"exceptions");
        eq(access,requests.size(),"memory");
        holds+=stalled;
        timing<<std::hex<<id<<" "<<cycle<<" "<<stalled<<" "<<commits<<" "<<traps<<" "<<access<<"\n";
        auto ram=words<1024>(data);
        for(unsigned addr=0;addr<1024;addr++)eq(d.actual_ram[addr],ram[addr],"RAM",addr);
        auto cp=words<11>(data);
        eq((d.mon_cp_index&7)|(u32(d.mon_cp_index>>3)<<31),cp[0],"Index");
        eq((d.mon_entry_lo&7)|((d.mon_entry_lo>>3)<<8),cp[1],"EntryLo");
        eq(d.mon_badvaddr,cp[2],"BadVAddr");eq(d.mon_entry_hi,cp[3],"EntryHi");
        eq(d.mon_status_low|(d.mon_mask<<10)|(d.mon_vm<<16),cp[4],"Status");
        eq((d.mon_pending<<10)|(d.mon_exc_code<<2),cp[5],"Cause");eq(d.mon_epc,cp[6],"EPC");
        for(unsigned s=0;s<4;s++)eq((d.mon_tlb_lru>>s)&1,cp[7+s],"TLB LRU",s);
        u64 slots[]={d.mon_slot0,d.mon_slot1,d.mon_slot2,d.mon_slot3,d.mon_slot4,d.mon_slot5,d.mon_slot6,d.mon_slot7};
        for(unsigned s=0;s<8;s++){
            auto slot=words<3>(data);
            eq(slots[s]>>39,slot[0],"present",s);eq(u32(slots[s]),slot[1],"tag",s);
            eq(((slots[s]>>32)&7)|((slots[s]>>35&15)<<8),slot[2],"frame",s);
        }
        if((id+1)%50==0)std::cout<<"Completed "<<id+1<<" images, "<<cycles<<" cycles\n"<<std::flush;
    }
    void all(){
        auto n=words<1>(data)[0];
        for(id=0;id<n;id++)fixture();
        data>>std::ws;pins>>std::ws;timing.close();actual.close();observations.close();
        if(!data.eof()||!pins.eof()||!actual||!timing||!observations)throw std::runtime_error("vector counts / write");
        d.final();
        std::cout<<"PASS Verilator mode="<<mode<<" programs="<<n<<" clocks="<<cycles<<" commits="<<total
                 <<" traps="<<events<<" loads="<<reads<<" stores="<<stores<<" hits="<<hits
                 <<" held="<<holds<<" words="<<n*1024<<" shift="<<n*2048<<"\n";
    }
};
int main(int argc,char** argv){
    Verilated::commandArgs(argc,argv);
    try{
        if(argc!=2)return 2;
        Run run(std::stoul(argv[1]));run.all();return 0;
    }catch(std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
