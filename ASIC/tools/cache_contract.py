"""Prove course Cache LRU and a four-bank write-through memory contract.

Whole-state SAT checks use the generated Logisim RTL with only FFs cut.
Verify the invariant base and step, the transition equation for every bit,
and coherence at an arbitrary watched word. A bank bypass mutation and a
bad replacement policy must give concrete counterexamples.
"""
from state_cut import *
from itertools import permutations
import argparse
SCRIPT=Path(__file__)

def names(cs):
    def index(label,count):
        z=cs.groups[label]
        require(len(z)==count and [cs.ff[j][1][3] for j in z]==list(range(count)),label)
        return z
    lanes=[]
    for s in range(4):
        root='Cache/Cache Group@'+['380,210','800,210','380,470','800,470'][s]
        for a in range(4):
            base=root+f'/Cache Block@530,{80+200*a}/Register@'
            bits=index(base+'230,130',1)+index(base+'230,300',6)
            for b in range(4):bits+=index(base+f'570,{480-120*b}',32)
            bits+=index(root+f'/LRU@650,920/Rank@{330+270*a},450/Register@850,470',2)
            lanes.append(bits)
    order=sum(lanes,[])+index('Cache/Counter@1280,380',10)+index('Cache/Counter@1280,510',10)
    require(len(order)==cs.q==2212 and sorted(order)==list(range(2212)),'LRU state coverage')
    return order

def cache_ports(order):
    # Re-express the packed FF order. Do not replace any gates in the DUT.
    a=["module ordered(input wire [2211:0] q, output wire [2211:0] d, input wire rst,",
       " input wire [9:0] addr_word, input wire mem_read,mem_write, input wire [31:0] wr_data,",
       " input wire [31:0] bank1,bank2,bank3,bank4, output wire [31:0] rd_data,",
       " output wire found, output wire [9:0] hits,requests);",
       " wire clk=1'b0; wire [2211:0] qi,di;"]
    for u,j in enumerate(order):a.append(f' assign qi[{j}]=q[{u}]; assign d[{u}]=di[{j}];')
    a+=[' chiplab_cache_cut dut(.q(qi),.d(di),.*);','endmodule']
    return '\n'.join(a)+'\n'

def cache_check():
    d=Design('cache');cs=StateCut(d)
    sv=cache_ports(names(cs))+"""
module contract(
    input wire [2211:0] q, input wire rst,mem_read,mem_write,
    input wire [9:0] addr_word,focus,
    input wire [31:0] bank1,bank2,bank3,bank4,wr_data,mirror,
    output wire bad_reset,bad_transition,bad_outputs,bad_rank,bad_memory,
    output wire [3:0] wrong_newest, output wire [3:0] groups,output wire [3:0] invalid_sets,
    output wire bypass_missing,output wire can_wrap,output wire [3:0] probed,output wire [7:0] rank_state,
    output wire found,output wire [31:0] rd_data
);
wire [2211:0] d;
wire [9:0] hits,requests;
ordered impl(.*);
wire [1:0] which=addr_word[3:2], off=addr_word[1:0];
wire [5:0] tag=addr_word[9:4];
wire active=mem_read||mem_write;
wire [127:0] line={bank4,bank3,bank2,bank1};
wire [31:0] requested=line[32*off+:32];
wire [31:0] next_mirror=mem_write && addr_word==focus ? wr_data : mirror;
wire [3:0] valid_set,match_set,out_set,next_ok,coherence,prior_ok,mem_fail;
wire allowed=!rst && !(mem_read&&mem_write);
wire same_row=focus[9:2]==addr_word[9:2];
wire fill_ok=(!same_row || line[32*focus[1:0]+:32]==next_mirror);
wire [15:0] choice;
wire [31:0] ranks;
genvar s,a,b;
generate for(s=0;s<4;s=s+1) begin:Set
    wire [3:0] valid,nvalid,hit,victim,selected;
    wire [1:0] rank[0:3],nrank[0:3];
    wire [5:0] label[0:3],nlabel[0:3];
    wire [127:0] data[0:3],ndata[0:3];
    wire [3:0] step_error,unique_rank,unique_new,agree,consistent;
    wire [2:0] n={2'b0,valid[0]}+valid[1]+valid[2]+valid[3];
    wire [2:0] nn={2'b0,nvalid[0]}+nvalid[1]+nvalid[2]+nvalid[3];
    wire [1:0] oldrank=(hit[0]?rank[0]:2'd0)|(hit[1]?rank[1]:2'd0)|
                         (hit[2]?rank[2]:2'd0)|(hit[3]?rank[3]:2'd0);
    wire touch=which==s && active;
    wire [127:0] prior=(hit[0]?data[0]:128'd0)|(hit[1]?data[1]:128'd0)|
                       (hit[2]?data[2]:128'd0)|(hit[3]?data[3]:128'd0);
    wire [31:0] want=mem_write?wr_data:(|hit)?prior[32*off+:32]:requested;
    for(a=0;a<4;a=a+1) begin:Way
        localparam integer base=(s*4+a)*137;
        assign {rank[a],data[a],label[a],valid[a]}=q[base+:137];
        assign {nrank[a],ndata[a],nlabel[a],nvalid[a]}=d[base+:137];
        assign hit[a]=valid[a]&&label[a]==tag;
        // First free slot in decreasing lane number. In a full set select oldest.
        assign victim[a]=(&valid) ? rank[a]==0 : !valid[a] && &(valid | (4'b1111>>(3-a)));
        assign selected[a]=touch && ((|hit)?hit[a]:victim[a]);
        assign choice[s*4+a]=selected[a];
        assign ranks[8*s+2*a+:2]=rank[a];
        wire fill=selected[a] && (mem_write||!(|hit));
        wire [1:0] newer=selected[a]?2'd3:touch&&rank[a]>oldrank?rank[a]-2'd1:rank[a];
        wire [136:0] expected= {newer,fill?line:data[a],fill?tag:label[a],fill|valid[a]};
        assign step_error[a]=d[base+:137]!=expected;
        wire [3:0] distinct,distinct_after;
        for(b=0;b<4;b=b+1)begin:Other
            assign distinct[b]=a==b||!valid[a]||!valid[b]||(rank[a]!=rank[b] && label[a]!=label[b]);
            assign distinct_after[b]=a==b||!nvalid[a]||!nvalid[b]||(nrank[a]!=nrank[b] && nlabel[a]!=nlabel[b]);
        end
        // Valid ranks are the contiguous suffix of 0,1,2,3. Invalid ways are zero.
        assign unique_rank[a]=(&distinct)&&(valid[a]?({1'b0,rank[a]}+n>=3'd4):rank[a]==0);
        assign unique_new[a]=(&distinct_after)&&(nvalid[a]?({1'b0,nrank[a]}+nn>=3'd4):nrank[a]==0);
        assign agree[a]=!valid[a]||label[a]!=focus[9:4]||data[a][32*focus[1:0]+:32]==mirror;
        assign consistent[a]=!nvalid[a]||nlabel[a]!=focus[9:4]||ndata[a][32*focus[1:0]+:32]==next_mirror;
    end
    assign valid_set[s]=&unique_rank;
    assign next_ok[s]=&unique_new;
    assign match_set[s]=which==s && (|hit);
    assign out_set[s]=which==s && rd_data!=want;
    assign groups[s]=allowed && valid_set[s] && (|step_error);
    assign invalid_sets[s]=allowed&&valid_set[s]&&!next_ok[s];
    assign wrong_newest[s]=allowed && valid_set[s] && (&valid) && touch && !(|hit) &&
        (nlabel[0]!=((rank[0]==3)?tag:label[0]));
    assign prior_ok[s]=&agree;
    assign coherence[s]=&consistent;
    assign mem_fail[s]=allowed && valid_set[s] && prior_ok[s] && focus[3:2]==s &&
        (!coherence[s] || (mem_read&&addr_word==focus&&rd_data!=mirror));
end endgenerate
wire hit_any=|match_set;
wire [9:0] cnt=q[2192+:10],good=q[2202+:10];
wire [9:0] newcnt=cnt+active,newgood=good+(active&&hit_any);
assign bad_reset=rst && (|d);
assign bad_transition=(|groups) || (allowed && (&valid_set) && d[2211:2192]!={newgood,newcnt});
assign bad_rank=|invalid_sets;
assign bad_outputs=allowed&&(&valid_set)&&(found!=hit_any||requests!=cnt||hits!=good||(|out_set));
assign bad_memory=fill_ok&&(|mem_fail);
assign bypass_missing=mem_write&&addr_word==focus&&requested==mirror&&requested!=wr_data&&(&valid_set)&&(|mem_fail);
assign can_wrap=allowed&&active&&hit_any&&(&valid_set)&&(&cnt)&&(&good)&&d[2211:2192]==0;
assign probed=choice[4*which+:4];
assign rank_state=ranks[8*which+:8];
endmodule
"""
    claims=['bad_reset','bad_transition','bad_outputs','bad_rank','bad_memory']
    checks=[(k,k+' 0') for k in claims]
    cover=[('mutant_mru','wrong_newest 0'),('mutant_no_bypass','bypass_missing 0'),('counter_wrap','can_wrap 0')]
    return contract_run(d,cs.gate(),'lru',sv,checks,cover,'addr_word,mem_read,mem_write,found,groups,invalid_sets,probed,rank_state,rd_data,wr_data,focus,mirror,bank1,bank2,bank3,bank4',[SCRIPT])

if __name__=='__main__':cache_check()
