// Physical connectivity check on the rectilinear conductor/via masks in final GDS.
// Seeds are the real, SPICE-matched pin polygons of placed standard cells.
// Equality of names is never used to connect two geometrically separate islands.
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstdio>
#include <fstream>
#include <iostream>
#include <numeric>
#include <set>
#include <span>
#include <stdexcept>
#include <vector>
using namespace std;
struct Shape { int z,net,x0,y0,x1,y1; };
static_assert(sizeof(Shape)==24);
struct Set {
  vector<int> parent, size;
  vector<uint8_t> ports;
  explicit Set(int n): parent(n),size(n,1),ports(n,0){iota(parent.begin(),parent.end(),0);}
  int root(int i){
    while(parent[i]!=i){parent[i]=parent[parent[i]];i=parent[i];}
    return i;
  }
  void merge(int i,int j){
    i=root(i);j=root(j);
    if(i==j)return;
    if(size[i]<size[j])swap(i,j);
    size[i]+=size[j];parent[j]=i;
  }
};
static int floor_tile(int v){return v<0?(v-3999)/4000:v/4000;}
int main(int argc,char**argv){
  if(argc!=4)return 2;
  ifstream f(argv[1],ios::binary);
  int count,top,nets;
  auto read=[&](auto& n){f.read(reinterpret_cast<char*>(&n),sizeof(n));};
  read(count);read(top);read(nets);
  if(!f||count<=0 || top<0 || count<top || count>30000000 || nets<1)throw runtime_error("bad geometry header");
  vector<Shape> s(count);f.read(reinterpret_cast<char*>(s.data()),count*sizeof(Shape));
  if(!f)throw runtime_error("truncated geometry");
  Set cc(count);
  int minx=0,miny=0,maxx=0,maxy=0;
  for(auto a:s){
    if(a.z<8 || a.z>18 || a.x1<=a.x0 || a.y1<=a.y0 || a.net>=nets)throw runtime_error("invalid mask");
    minx=min(minx,floor_tile(a.x0));miny=min(miny,floor_tile(a.y0));
    maxx=max(maxx,floor_tile(a.x1));maxy=max(maxy,floor_tile(a.y1));
  }
  int cols=maxx-minx+1;
  vector<array<vector<int>,11>> grid(size_t(cols)*(maxy-miny+1));
  // A via is a conducting cut only if it overlaps both adjacent metal levels.
  for(int i=0;i<count;++i){
    auto a=s[i];bool via=(a.z&1)!=0;
    for(int y=floor_tile(a.y0);y<=floor_tile(a.y1);++y)
      for(int x=floor_tile(a.x0);x<=floor_tile(a.x1);++x){
        auto& bin=grid[(y-miny)*cols+(x-minx)];
        for(int z=max(8,a.z-1);z<=min(18,a.z+1);++z){
          if(via && z==a.z)continue;
          for(int j:bin[z-8]){
            const auto b=s[j];
            int dx=min(a.x1,b.x1)-max(a.x0,b.x0);
            if(dx<0)continue;
            int dy=min(a.y1,b.y1)-max(a.y0,b.y0);
            if(dy<0)continue;
            if(a.z!=z){
              if(!dx||!dy)continue;
              if(via)cc.ports[i]|=z<a.z?1:2;
              else cc.ports[j]|=z<a.z?2:1;
            } else if(dx==0 && dy==0) continue;
            cc.merge(i,j);
          }
        }
        bin[a.z-8].push_back(i);
      }
  }
  vector<int> labels(count,-1),out(top,-1),islands(nets,0);
  vector<vector<int>> examples;
  int conflicts=0,not_bridged=0,floating=0,groups=0;
  for(int i=0;i<count;i++){
    int r=cc.root(i);const auto a=s[i];
    if((a.z&1)&&cc.ports[i]!=3){
      ++not_bridged;
      if(examples.size()<12)examples.push_back({1,i,a.z,a.x0,a.y0,cc.ports[i]});
    }
    if(a.net<0)continue;
    if(labels[r]>=0&&labels[r]!=a.net){
      if(examples.size()<12)examples.push_back({2,i,a.z,a.x0,a.y0,a.net,labels[r]});
      ++conflicts;continue;
    }
    labels[r]=a.net;
  }
  for(int i=0;i<count;i++){
    int r=cc.root(i);
    if(r==i&&labels[r]>=0) {++groups;++islands[labels[r]];}
    if(i<top){
      out[i]=labels[r];
      if(out[i]<0){
        ++floating;
        if(examples.size()<12)examples.push_back({3,i,s[i].z,s[i].x0,s[i].y0});
      }
    }
  }
  ofstream bin(argv[2],ios::binary);
  bin.write(reinterpret_cast<char*>(out.data()),out.size()*sizeof(int));
  if(!bin)throw runtime_error("graph output");
  ofstream report(argv[3]);
  report<<"{\"shapes\":"<<count<<",\"routing\":"<<top<<",\"components\":"<<groups<<",\"conflicts\":"<<conflicts
        <<",\"unbridged\":"<<not_bridged<<",\"unseeded\":"<<floating<<",\"islands\":[";
  for(int i=0;i<nets;i++)report<<(i?",":"")<<islands[i];
  report<<"],\"examples\":[";
  for(int i=0;i<(int)examples.size();i++){
    if(i)report<<",";
    report<<"[";
    for(int j=0;j<(int)examples[i].size();j++)report<<(j?",":"")<<examples[i][j];
    report<<"]";
  }
  report<<"]}\n";
  cout<<"Conductor graph "<<count<<" shapes, "<<top<<" routes, "<<groups<<" labelled islands, "
      <<conflicts<<" net conflicts, "<<not_bridged<<" unbridged cuts, "<<floating<<" unseeded\n";
}
