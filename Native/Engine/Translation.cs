namespace ChipLab.Engine;

public sealed partial class Synthesis
{
    // A deliberately small data TLB for the 4 KiB teaching RAM. Eight slots,
    // two ways/set, 256 byte pages, 8 bit ASIDs. A separate occupied bit
    // distinguishes a tag miss from a matching entry whose V bit is clear.
    sealed record Translation(int[] Physical,int Miss,int Invalid,int Modified,
        int[] ProbeIndex,int[] ReadHi,int[] ReadLo);
    Translation DataTranslation(int[] va,int vm,int load,int store,int[] index,int[] hi,int[] lo,
        int useEntryHi,int wrIndex,int wrLru,int accepted){
        StartModule("DTLB");
        var s=SystemBus!;
        var slots=Enumerable.Range(0,8).Select(i=>s.Bind("slot"+i,Allocate(40))).ToArray();
        var lru=s.Bind("tlb_lru",Allocate(4));
        int[] probeKey=[..hi[..8],..va[8..]];
        // TLBWR and TLBP must both read the ways of EntryHi.VPN.
        // Selecting with the accepted write strobe would feed translation
        // back into its own exception check. Decode from the raw opcode.
        var key=Pick(probeKey,hi,useEntryHi);
        var set=s.Bind("tlb_set",key[8..10]);
        var way0=Choose(slots[..4],set);
        var way1=Choose(slots[4..],set);
        int Match(int[] e)=>All(e[39],Same(e[8..32],key[8..]),Or(e[32],Same(e[..8],key[..8])));
        int tag0=Match(way0),tag1=Match(way1),hit=Or(tag0,tag1),select1=And(tag1,Inv(tag0));
        s.Bind("match0",[tag0]);s.Bind("match1",[tag1]);s.Out("tlb_hit",hit);
        s.Bind("duplicate",[And(tag0,tag1)]);
        var entry=Pick(way0,way1,select1);
        s.Bind("resolved",entry);s.Bind("tlb_way",[select1]);
        int lookup=All(vm,Or(load,store));
        int miss=And(lookup,Inv(hit)),invalid=All(lookup,hit,Inv(entry[33]));
        int modified=All(vm,store,hit,entry[33],Inv(entry[34]));
        s.Bind("tlb_miss",[miss]);s.Bind("tlb_invalid",[invalid]);s.Bind("tlb_mod",[modified]);
        s.Bind("tlb_lookup",[lookup]);
        // Physical addresses are always masked to the 4 KiB bus, even in bypass.
        var physical=Expand([..va[..8],..Pick(va[8..12],entry[35..39],vm)]);
        var read=Choose(slots,index[..3]);
        int[] readLo=Expand([..read[32..35],0,0,0,0,0,..read[35..39]]);
        int[] probeIndex=[..set,select1,Inv(hit)];
        int victim=All(way0[39],Or(Inv(way1[39]),Select([..lru],set)));
        var writeAt=Pick(index[..3],[..hi[8..10],victim],wrLru);
        s.Bind("tlb_target",writeAt);s.Bind("tlb_victim",[victim]);
        int writing=Or(wrIndex,wrLru);
        int[] row=[..hi,..lo[..3],..lo[8..12],1];
        var wen=Decode(writeAt,writing);
        for(int j=0;j<8;j++)Dff(slots[j],row,wen[j]);
        int touch=And(vm,accepted);
        var update=Decode(Pick(set,writeAt[..2],writing),Or(touch,writing));
        int evict=Inv(Mux(select1,writeAt[2],writing));
        for(int k=0;k<4;k++)Dff(lru[k],evict,update[k]);
        EndModule(va,hi,lo,index,[vm],[useEntryHi],[wrIndex],[wrLru],[accepted],set,[tag0,tag1],physical,[miss,invalid,modified]);
        return new(physical,miss,invalid,modified,probeIndex,read[..32],readLo);
    }
}
