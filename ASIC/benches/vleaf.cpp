#include "Vleaf.h"
#include <cstdint>
#include <cstdio>
#include <random>
int main(){
    Vleaf top;
    top.clk=0; top.rst=0; top.en=0; top.a=0; top.b=0; top.cin=0; top.eval();
    top.rst=1; top.eval();
    std::mt19937 gen(7531);
    unsigned q=0;
    constexpr unsigned count=1048576;
    for(unsigned i=0;i<count;i++){
        const uint32_t a=i<128?(i&1):gen();
        const uint32_t b=i<128?((i>>1)&1):gen();
        const unsigned ci=(i>>2)&1, en=(i>>3)&1, rst=(i&63)>=48;
        const unsigned x=a&1,y=b&1;
        const unsigned r=(!x)|(x<<1)|((!(x&y))<<2)|((!(x|y))<<3)|
                   ((x^y)<<4)|((x&y)<<5)|((x|y)<<6)|((ci?y:x)<<7);
        top.a=a;top.b=b;top.cin=ci;top.en=en;top.rst=rst;
        top.eval();if(rst)q=0;
        uint64_t sum=uint64_t(a)+b+ci;
        if(top.truth!=r||top.s!=(sum&1)||top.carry1!=(x+y+ci)/2||
           top.y!=uint32_t(sum)||top.cout!=(sum>>32)||top.q!=q)return 1;
        top.clk=1;top.eval();if(!rst&&en)q=sum&1;
        if(top.q!=q)return 2;
        top.clk=0;top.eval();if(top.q!=q)return 3;
    }
    top.final();std::printf("PASS Verilator leaves samples=%u\n",count);
}
