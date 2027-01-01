// Windows x64. The camera and every prism are in the same GDS nanometres.
// One instanced colour pass writes the frame and lossless picking IDs.
// An optional depth prepass rejects occluded samples at microscope scale.
// Interactive picks read one pixel. QA can digest the full integer surface.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <dxgi1_2.h>
#include <d3dcompiler.h>
#include <cstdint>
#include <cmath>
#include <cstring>
#include <cwchar>
#include <string>
#include <algorithm>
#include <stdexcept>
#include <vector>
#include <utility>
#define API extern "C" __declspec(dllexport)
static void check(HRESULT hr,const char *why){
    if(FAILED(hr)){char msg[240];snprintf(msg,sizeof msg,"%s (0x%08lx)",why,(unsigned long)hr);throw std::runtime_error(msg);}
}
template<class T> struct Obj {
    T *p=nullptr;
    Obj()=default; Obj(const Obj&)=delete; Obj& operator=(const Obj&)=delete;
    Obj(Obj&& from) noexcept:p(std::exchange(from.p,nullptr)){}
    Obj& operator=(Obj&& from) noexcept {if(this!=&from){reset();p=std::exchange(from.p,nullptr);}return *this;}
    T *operator->()const{return p;}
    void reset(){if(p)p->Release();p=nullptr;}
    T** out(){reset();return &p;}
    ~Obj(){reset();}
};
// Integer nanometre XY coordinates through 16 mm are exactly representable.
// Use camera-relative coordinates before projecting, including for deep zoom.
struct Box {float x0,y0,z0,x1,y1,z1;uint32_t material;};
static_assert(sizeof(Box)==28,"instance ABI");
static const char shaders[]=R"chip(
cbuffer Frame: register(b0){
    float4 center;  // xyz and vertical display gain
    float4 right;   // orthonormal vectors, w = reciprocal half-span
    float4 up;
    float4 back;
    float4 uvmap;   // left, top, reciprocal extents
    float4 config;  // world nm per pixel, texture contrast, ...
    float4 optical; // material pass, top of insulator (nm), coat strength, visibility pass
};
Texture2D dieMap:register(t0);
SamplerState clampLinear:register(s0);
struct Vertex {
    float4 pos:SV_Position;
    float3 norm:NORMAL;
    float2 uv:TEXCOORD0;
    float2 die:TEXCOORD1;
    nointerpolation uint code:TEXCOORD2;
    nointerpolation uint id:TEXCOORD3;
    float elevation:TEXCOORD4;
};
Vertex vs(float3 lo:LOW,float3 hi:HIGH,uint mat:MAT,uint id:SV_InstanceID,uint vi:SV_VertexID){
    uint face=vi/6,quad=vi%6;
    float2 uv=float2(quad==1||quad==2||quad==4,quad==2||quad==4||quad==5);
    // Orthographic camera. Exactly one side of each axis can face the
    // observer, independent of pitch, zoom or the instance position.
    uint axis=face;
    float s=back[axis]>0?1:0;
    float3 n=axis==0?float3(1,0,0):axis==1?float3(0,1,0):float3(0,0,1);
    float3 t=axis==0?float3(s,uv):axis==1?float3(uv.x,s,uv.y):float3(uv,s);
    float3 pt=lerp(lo,hi,t);
    float3 v=pt-center.xyz;
    v.z*=center.w;
    Vertex o;
    o.pos=float4(dot(right.xyz,v)*right.w,dot(up.xyz,v)*up.w,0.5-dot(back.xyz,v)*back.w,1);
    // Dielectric sidewalls share the exact cut plane with metal ends.
    // Resolve coplanarity behind conductors; do not move exported geometry.
    if(((mat>>24)&15)==7)o.pos.z+=0.000012;
    // All vertices of this orthographic face share one facing test.
    // Insulator lids have neither colour nor an ID. Collapse the entire
    // face before rasterization so no discarded fragment can write depth.
    if(back[axis]==0 || (axis==2 && s>0 && ((mat>>24)&15)==7))o.pos=float4(0,0,0,1);
    o.norm=n*(2*s-1);o.uv=uv;
    o.die=float2(pt.x-uvmap.x,uvmap.y-pt.y)*uvmap.zw;
    o.code=mat;o.id=id+1;o.elevation=pt.z;
    return o;
}
struct Pixel{float4 color:SV_Target0;uint id:SV_Target1;};
[earlydepthstencil]
Pixel ps(Vertex i){
    uint flags=i.code>>24;
    uint kind=flags&15;
    float3 c=float3((i.code>>16)&255,(i.code>>8)&255,i.code&255)*(1.0/255.0);
    float3 n=i.norm;
    float3 view=back.xyz;
    // A prism boundary need not be a mask boundary. No per-box edge
    // lighting: the composite uses the actual visible surface instead.
    float metal=kind==1?1:kind==4?0.135:0.025;
    float3 key=normalize(float3(-0.45,-0.60,0.81));
    float3 soft=normalize(float3(0.72,0.30,0.45));
    float3 reflectDir=reflect(-view,n);
    float spec=pow(saturate(dot(reflectDir,key)),20)+.61*pow(saturate(dot(reflectDir,soft)),12);
    float fresnel=pow(1-saturate(dot(view,n)),3);
    float env=pow(saturate(1-abs(dot(reflectDir,normalize(float3(0.31,-.91,-.25))))),8);
    float light=.326+.692*saturate(dot(key,n))+.272*saturate(dot(soft,n));
    light*=.855+.145*abs(n.z);
    float3 outColor=c*light+lerp(float3(.67,.81,.94),c,.38)*((.06+.30*metal)*spec+(.04+.20*metal)*env+.07*fresnel);
    // Broad studio reflections are camera dependent and use true mask normals.
    float2 loc=i.pos.xy*config.w;
    float band=1-smoothstep(.02,.53,abs(dot(loc,float2(.50,-.23))-.26+dot(reflectDir,float3(.21,.44,.13))));
    float3 windowLight=lerp(float3(.53,.71,1),float3(1,.89,.64),saturate(.38+loc.x*.9-loc.y*.42));
    float narrow=1-smoothstep(.01,.115,abs(loc.x*.82+loc.y*.35-.72+reflectDir.y*.19));
    float gloss=pow(saturate(dot(view,n)),5);
    float anisotropic=pow(saturate(1-abs(dot(reflectDir,normalize(float3(-.48,.83,.19)))+.16*loc.y)),5);
    // The far field and the physical ID pass never depend on inspection
    // lighting. Use the angular field of view, not a per-prism UV or ID.
    float detail=1-smoothstep(7,30,config.x);
    if(optical.x<=0 || kind==6){
        outColor+=windowLight*band*(metal*.116+.024);
        outColor+=windowLight*(.076*narrow+.037*gloss+.071*anisotropic)*metal;
        if(kind==1) {
            // A pair of broad panels in view space. The response is continuous
            // across all tessellation boundaries, including runs of abutting LI1.
            float ramp=dot(loc,float2(.97,.53))-.64+dot(reflectDir,float3(.17,.21,.12));
            float strip=exp2(-102*ramp*ramp);
            float dark=1-smoothstep(.02,.26,abs(ramp+.24));
            float accent=exp2(-530*(ramp-.083)*(ramp-.083));
            float face=.62+.38*abs(n.z);
            float3 highlight=lerp(float3(.70,.84,1),float3(1,.91,.80),smoothstep(.20,.86,loc.x));
            // Approximate a broad, cool reflection and a narrow warm one on
            // polished interconnect. One normal field for the whole mask plane.
            float skim=saturate(.32+.68*fresnel);
            float grazing=exp2(-53*(ramp+.29)*(ramp+.29));
            outColor*=.87+.071*band-.225*dark;
            outColor+=highlight*(.162*strip+.105*accent+.065*env)*face;
            outColor+=float3(.62,.81,1)*skim*(.091+.102*grazing);
            outColor=lerp(outColor,1-.24*exp(-max(0,outColor-.76)/.24),smoothstep(.74,.91,outColor));
        }
        if(kind==2)outColor*=.91+.075*band+.052*abs(n.z);
        if(kind==3)outColor+=windowLight*(.041*band+.048*env+.079*fresnel);
        if(kind==4)outColor+=float3(.86,.73,.62)*(.032*saturate(n.z)+.039*band+.03*spec);
        if(kind==5){
            // The optical colour is an illustrative shader over a uniform
            // substrate. It is independent of all circuit and mask decisions.
            outColor=c*(.43+.28*light)+float3(.10,.29,.45)*(.11*band+.24*fresnel);
            outColor*=lerp(float3(.58,.82,.96),float3(.91,.85,1),saturate(loc.x+.31*loc.y));
            outColor+=windowLight*(.021*gloss+.023*narrow+.104*spec);
        }
        if(kind==6&&n.z>.9){
            float3 sampleRGB=dieMap.Sample(clampLinear,i.die).rgb;
            // Both colour and density come from the same GDS projection. Keep
            // weakly coloured base films distinct from the signal overlay. No
            // procedural lines, simulated motion or screen-space circuit pattern.
            float chroma=max(sampleRGB.x,max(sampleRGB.y,sampleRGB.z))-min(sampleRGB.x,min(sampleRGB.y,sampleRGB.z));
            float ink=smoothstep(.125,.30,chroma);
            float3 graphite=pow(saturate(sampleRGB),float3(1.18,1.21,1.11))*float3(.965,.952,1.018);
            float3 density=lerp(graphite,sampleRGB*.93,ink);
            outColor=density*config.y*(.898+.131*band)+windowLight*(.015+.014*narrow+.045*env);
            outColor+=float3(.017,.022,.04)*(1-ink)*gloss;
        }
        if(kind==7)outColor=.76*c;
    }
    // Illustrative optical stack. No UVs derived from a bounding rectangle:
    // several prisms may belong to a single lithographic face. The reflecting
    // panels live in the viewing hemisphere, not in instance coordinates.
    if(optical.x>0 && kind!=6) {
        float mu=saturate(dot(view,n));
        float3 reflection=reflect(-view,n);
        float u=dot(loc,float2(.93,.34))-.53+dot(reflection,float3(.28,-.21,.12));
        float v=dot(loc,float2(-.30,.92))-.44+dot(reflection,float3(.08,.27,-.24));
        float bar=exp2(-49*u*u);
        float edge=exp2(-550*(u-.093)*(u-.093));
        float bounce=exp2(-28*(u+.34)*(u+.34));
        float softbox=exp2(-21*v*v);
        float aperture=1-smoothstep(.03,.17,abs(v+.30));
        float grazing=pow(1-mu,5);
        float3 pearl=lerp(float3(.76,.90,1),float3(1,.93,.81),saturate(.4+u+loc.x*.36));
        float3 cold=float3(.56,.76,1);
        float3 fill=float3(.97,.80,.61);
        float diffuse=.37+.55*saturate(dot(n,key))+.27*saturate(dot(n,soft));
        float front=.32+.68*abs(n.z);
        float3 sky=cold*(.12+.23*bounce+.08*aperture)+pearl*(.41*bar+.21*edge)+fill*.14*softbox;
        float3 film=cold*(.055+.125*grazing+.097*bounce)+pearl*(.08*band+.089*softbox+.046*edge);
        // A close, unmarked material does not need both lighting models.
        // The transition band evaluates both to keep zooming continuous.
        [branch] if(detail<1 || (flags&16)!=0 || kind==0){
            if(kind==1) {
                float trough=exp2(-58*(u+.158)*(u+.158));
                float3 conductor=c*diffuse*(.68+.14*band-.32*trough-.15*aperture+.072*gloss);
                float3 reflected=sky*(.38+.43*front+.26*grazing)+.12*spec;
                outColor=conductor+reflected*lerp(pearl,saturate(c*1.35),.32);
                outColor+=.075*cold*(1-front)*softbox;
            }else if(kind==4){
                // Rough poly. Broader and weaker lobe than interconnect.
                outColor=c*(.87*diffuse+.11*front+.08*band)+pearl*(.056*softbox+.04*bounce+.03*spec+.022*grazing);
            }else if(kind==7){
                // Insulating fill in an actual clipped opening. No top ID is
                // emitted, so a transparent coat cannot become a conducting pick.
                float height=saturate(i.elevation/max(1,optical.y));
                outColor=lerp(float3(.116,.189,.239),c,height*.46+.18);
                outColor+=film*(.58+height*.29)+pearl*.16*pow(height,12);
                outColor*=.53+.47*optical.z;
            }else if(kind==3){
                outColor=c*(.79*diffuse+.10*band)+film*(.53+.49*grazing);
            }else{
                // Implant, well, channel marker and substrate share an interface.
                // Doping affects the false colour, never the surface elevation.
                float3 base=c*(.75*diffuse+.137*front);
                outColor=base+film*(.41+.31*grazing)+cold*(.05*softbox+.031*gloss);
            }
        }
        if(detail>0){
            // A finite area source is reflected by the real plane normal.
            // Its broad shoulder, aperture reflection and darker return all
            // share the camera origin, also across adjacent GDS rectangles.
            float2 filmPos=loc-.5*min(float2(1,1),float2(up.w/right.w,right.w/up.w));
            float along=dot(filmPos,float2(.81,.44))+dot(reflection,float3(.53,-.29,.14))-.021;
            float across=dot(filmPos,float2(-.38,.91))+dot(reflection,float3(.28,.26,-.17));
            float panel=exp2(-25*along*along);
            float sweep=exp2(-26*across*across);
            float lower=exp2(-72*(along+.191)*(along+.191));
            float apertureEdge=exp2(-695*(along-.062)*(along-.062));
            float returnLight=exp2(-49*(along-.355)*(along-.355));
            float3 daylight=float3(.57,.79,1);
            float3 champagne=float3(1,.895,.715);
            float3 lamp=lerp(daylight,champagne,saturate(.52+filmPos.x*.85+.28*reflection.y));
            float3 surface=outColor;
            if(kind==1){
                float energy=.89+.13*sweep+.13*front;
                float3 root=c*(.47+.31*mu+.25*abs(n.z))*(.72-.40*lower-.185*aperture+.054*diffuse);
                float3 image=(lamp*(.268*panel+.26*apertureEdge)+daylight*(.169*returnLight+.042*sweep+.095*grazing))*energy;
                float3 tint=lerp(float3(.98,.98,1),c,.24);
                surface=root+image*tint+daylight*(.042+.049*spec);
                // Vertical flanks pick up less overhead light. The vertical
                // falloff is a shared Z field, never restarted per shape.
                float rise=saturate(i.elevation/max(optical.y,1));
                surface*=lerp(.54+.24*rise,1,abs(n.z));
                surface+=daylight*(1-abs(n.z))*(.115*sweep+.075*returnLight);
            }else if(kind==4){
                // A wider lobe on poly keeps the gate visibly distinct from LI.
                float satin=exp2(-11*(along+.08)*(along+.08));
                surface=c*(.52+.39*diffuse+.099*front-.15*lower-.095*aperture)
                    +lamp*(.119*satin+.041*sweep+.047*apertureEdge+.049*grazing);
                surface*=.79+.21*abs(n.z);
            }else if(kind==7){
                // The section is the only visible dielectric face. Evaluate
                // fill density with actual height, never add a slab or pick ID.
                float h=saturate(i.elevation/max(optical.y,1));
                float clear=.20+.57*sqrt(h)+.11*sweep;
                surface=lerp(float3(.057,.164,.226),c*float3(.70,1.04,1.1),clear);
                surface+=daylight*(.064*panel+.056*sweep+.135*grazing)+.12*lamp*pow(h,10);
                surface*=.61+.39*optical.z;
            }else if(kind==5||kind==2){
                float under=saturate(-i.elevation*.0023);
                float grainFree=(kind==5?.54:.83)+.14*abs(n.z)-.14*under;
                surface=c*grainFree*(.80+.174*diffuse-.099*lower);
                surface+=float3(.36,.61,.89)*(.088*panel+.037*returnLight+.054*grazing+.032*sweep);
            }else if(kind==3){
                surface=c*(.71+.19*diffuse)+daylight*(.097+.105*sweep+.067*grazing+.059*apertureEdge);
            }
            float strength=(flags&16)!=0?.54:1;
            outColor=lerp(outColor,surface,detail*strength);
        }
        if(kind!=7 && optical.z>0 && optical.y>0) {
            // Single-pass clear overburden. Film thickness comes from the Z
            // interval above the *visible* point, not the bounding-box centre.
            float distance=max(0,optical.y-max(i.elevation,0))/max(.22,view.z);
            float depth=1-exp2(-.00100*distance);
            float cover=optical.z*(.12+.88*depth);
            float f=.042+.958*pow(1-saturate(view.z),5);
            // Flat interface normal: the glint is continuous across all
            // submerged metal levels. Their silhouettes remain pickable.
            float h=loc.x*.74-loc.y*.50-.22+view.x*.35+view.y*.22;
            float skyband=exp2(-23*h*h);
            float glint=exp2(-910*(h+.074)*(h+.074));
            float3 sheen=lerp(float3(.34,.59,.83),float3(.69,.91,.96),skyband);
            outColor*=1-cover*float3(.25,.18,.115);
            outColor+=cover*sheen*(.079+.108*skyband+.060*glint+.25*f);
        }
        // Compress just the strong glints, preserving metal hue in highlights.
        outColor=lerp(outColor,.78+.22*(1-exp(-max(0,outColor-.78)/.22)),smoothstep(.78,.92,outColor));
    }
    // At microscope scale give poly a broad satin reflection and the
    // insulator a weaker grazing sheen. The lighting coordinates are shared
    // by the whole view, never normalized to a fragment of a physical mask.
    if(kind>=2 && kind<=4 && config.x<30) {
        float nearView=1-smoothstep(4,30,config.x);
        float angle=1-saturate(dot(n,view));
        float s=dot(loc,float2(.79,-.47))-.24+dot(reflectDir,float3(.16,.22,-.27));
        float broad=exp2(-18*s*s);
        float lineLight=exp2(-105*(s+.117)*(s+.117));
        float falloff=exp2(-21*(s-.3)*(s-.3));
        float3 glaze=lerp(float3(.54,.73,.97),float3(.99,.91,.77),saturate(.26+loc.x*.7+.4*n.z));
        float shine=kind==4?.91:kind==3?.73:.49;
        float weight=nearView*shine*(optical.x>0?1:.82);
        outColor*=1-weight*(.085+.125*falloff+.085*(1-abs(n.z)));
        outColor+=weight*glaze*(.126*broad+.041*lineLight+.054*soft.y+.145*angle*angle);
    }
    if(optical.x==0 && (kind==4 || kind==1) && detail>0){
        // Retain the teaching/original palette. Keep state tints out of
        // the bright shoulder and use a lower contrast than process view.
        float s=dot(loc,float2(.88,.34))-.58+dot(reflectDir,float3(.35,-.24,.16));
        float sheen=exp2(-32*s*s),fall=exp2(-56*(s+.185)*(s+.185));
        float fine=exp2(-450*(s-.072)*(s-.072));
        float power=detail*((flags&16)!=0?.23:.78);
        outColor*=1-power*(.075+.166*fall+.095*(1-abs(n.z)));
        outColor+=power*windowLight*(.131*sheen+.072*fine+.04*gloss);
    }
    if((flags&16)!=0)outColor=lerp(outColor,c,optical.x>0?.19:.12);
    if((flags&32)!=0)outColor*=.44;
    if((flags&64)!=0)outColor=lerp(outColor,float3(1,.83,.40),optical.x>0?.05:.14);
    if((flags&128)!=0)outColor=optical.x>0?outColor*.83:lerp(outColor,float3(.63,.68,.70),.12)*.78;
    // Alpha is an exact face normal and surface class until composition.
    uint normalTag=1+(n.x!=0?0:n.y!=0?2:4)+(n.x+n.y+n.z>0?1:0)+(kind<<3)+(flags&64);
    if(optical.x>0 && (flags&16)!=0)normalTag|=128u;
    Pixel result;result.color=float4(saturate(outColor),normalTag/255.0);result.id=i.id;return result;
}
#ifdef MULTI
Texture2DMS<float4,4> raw:register(t1);
Texture2DMS<float,4> depths:register(t2);
Texture2DMS<uint,4> objectIds:register(t3);
float depthAt(int2 xy){return depths.Load(xy,0);}
uint faceAt(int2 xy){return uint(raw.Load(xy,0).a*255+.5);}
#else
Texture2D<float4> raw:register(t1);
Texture2D<float> depths:register(t2);
Texture2D<uint> objectIds:register(t3);
float depthAt(int2 xy){return depths.Load(int3(xy,0));}
uint faceAt(int2 xy){return uint(raw.Load(int3(xy,0)).a*255+.5);}
#endif
float4 planeVertex(uint vid:SV_VertexID):SV_Position{
    return float4(vid==1?3:-1,vid==2?3:-1,0,1);
}
Texture2D<float4> shadeMap:register(t4);
float3 surfaceNormal(uint axis){
    uint sign=axis-1;
    return (sign<2?float3(1,0,0):sign<4?float3(0,1,0):float3(0,0,1))*(sign%2?1:-1);
}
// A half-resolution visibility field. R and G are diffuse and directional
// occlusion. B and A retain the unfiltered depth and normal for rejection on
// upsampling. No colour, transistor selection or electrical data are sampled.
float4 visibility(float4 position:SV_Position):SV_Target{
    uint w,h;
#ifdef MULTI
    uint ns;raw.GetDimensions(w,h,ns);
#else
    raw.GetDimensions(w,h);
#endif
    int2 texel=int2(position.xy),xy=texel*2;
    float z=depthAt(xy);
    uint normalCode=faceAt(xy)&7u;
    if(z>=1||normalCode==0)return float4(0,0,1,0);
    float3 normal=surfaceNormal(normalCode);
    float px=up.w*float(h)*.5;
    float reach=clamp(320*px,22,101);
    float invRange=1/(reach*reach);
    float scale=px/back.w;
    float3 key=float3(-.42,-.62,.66);
    float2 toward=float2(dot(right.xyz,key),-dot(up.xyz,key));
    // Deterministic interleaved quadrature. Every quartet spans the disk.
    // No spatial texture or time-varying offsets are used to hide steps.
    static const float2 disk[28]={
        float2(0.40339,0.10731),float2(-0.18485,0.09662),float2(0.23195,-0.64032),float2(0.05074,0.12200),
        float2(-0.49266,-0.22898),float2(0.29084,-0.09206),float2(-0.41408,0.71884),float2(-0.02263,-0.10167),
        float2(0.39238,0.27433),float2(-0.25244,0.03338),float2(0.48442,-0.57783),float2(0.00736,0.16729),
        float2(-0.43194,-0.43179),float2(0.35909,0.01566),float2(-0.69532,0.58332),float2(0.01228,-0.09311),
        float2(0.25665,0.36682),float2(-0.22553,-0.05012),float2(0.62134,-0.35820),float2(-0.04491,0.14206),
        float2(-0.24322,-0.52284),float2(0.30639,0.12729),float2(-0.81627,0.29601),float2(0.05420,-0.10378),
        float2(0.13145,0.49343),float2(-0.23535,-0.15046),float2(0.77969,-0.13610),float2(-0.11433,0.14842)
    };
    const uint count=config.z==1?8:config.z==2?12:28;
    float2 sum=0;
    float radius=clamp(178*px,11,35);
    [loop] for(uint i=0;i<count;i++){
        float2 q=disk[i];
        if(texel.x&1)q=float2(-q.y,q.x);
        if(texel.y&1)q=-q;
        int2 offset=int2(round(q*radius));
        int2 p=xy+offset;
        if(any(p<0)||p.x>=int(w)||p.y>=int(h))continue;
        float other=depthAt(p);
        if(other>=1)continue;
        float3 v=right.xyz*offset.x-up.xyz*offset.y+back.xyz*((z-other)*scale);
        float d2=dot(v,v);
        float height=dot(normal,v);
        // Subtract the receiver plane slope, including at grazing angles.
        float obscured=saturate(height*rsqrt(max(1,d2))-.043)*saturate(height-.12);
        float f=obscured/(1+d2*invRange);
        float weight=saturate(.46+.7*dot(toward,q)*rsqrt(max(.01,dot(q,q))));
        sum+=float2(f,weight*f);
    }
    sum/=float(count);
    return float4(min(.60,1.58*sum.x),min(.35,.90*sum.y),z,normalCode/7.0);
}
float2 shadeAt(int2 xy,float z,float3 n,uint axis,float scale,uint w,uint h){
    int2 centerPx=xy/2;
    int2 limit=int2(w-1,h-1)/2;
    float2 sum=0;float total=0;
    float3 slope=float3(dot(n,right.xyz),-dot(n,up.xyz),dot(n,back.xyz)*scale);
    float tolerance=1.0/(.9+abs(slope.z)/65535);
    // Shared GPUs and motion use a centred four-point reconstruction.
    // Resolve the plane test before weighting: do not interpolate the IDs.
    [branch] if(config.z>0){
        int2 direction=(xy&1)*2-1;
        [unroll] for(int k=0;k<4;k++){
            int2 delta=int2(k&1,k>>1);
            int2 tile=clamp(centerPx+direction*delta,int2(0,0),limit);
            float4 tap=shadeMap.Load(int3(tile,0));
            float error=dot(float3(tile*2-xy,z-tap.b),slope);
            float same=uint(tap.a*7+.5)==axis?saturate(1-abs(error)*tolerance):0;
            float2 weight=lerp(float2(.72,.72),float2(.28,.28),float2(delta));
            float wgt=weight.x*weight.y*same;
            sum+=wgt*tap.rg;total+=wgt;
        }
    }else{
        [unroll] for(int y=-1;y<=1;y++){
            [unroll] for(int x=-1;x<=1;x++){
                int2 tile=clamp(centerPx+int2(x,y),int2(0,0),limit);
                int2 offset=tile*2-xy;
                float4 tap=shadeMap.Load(int3(tile,0));
                float error=dot(float3(offset,z-tap.b),slope);
                float same=uint(tap.a*7+.5)==axis?saturate(1-abs(error)*tolerance):0;
                float2 weight=saturate(1-float2(offset*offset)/9.0);
                float wgt=weight.x*weight.y*same;
                sum+=wgt*tap.rg;total+=wgt;
            }
        }
    }
    return sum/max(.2,total);
}
float4 lightContact(int2 xy,float2 screen,uint w,uint h,float4 source,float z){
    if(z>=1){
        float2 uv=(screen-float2(w,h)*.5)/min(w,h);
        return float4(source.xyz*(.84+.52*saturate(1-dot(uv,uv))),1);
    }
    uint surface=uint(source.a*255+.5);
    uint axis=surface&7u,kind=(surface>>3)&7u;
    float3 normal=surfaceNormal(axis);
    float scale=up.w*float(h)*.5/back.w;
    float nearFilm=1-smoothstep(5,34,config.x);
    float3 c=source.rgb,color=c;
    float mixShadow=kind==6?0:optical.w;
    [branch] if(mixShadow>0){
        float2 shade=shadeAt(xy,z,normal,axis,scale,w,h);
        float contrast=(surface&192u)!=0u?.71:1;
        color*=1-shade.x*float3(.88,.80,.67);
        color*=1-contrast*shade.y*float3(.86,.76,.59);
    }
    [branch] if(mixShadow<1){
        float3 closeColor=color;
        float occ=0,contact=0;
        // Orthographic screen-space obscurance. The gradient of a planar
        // face is removed in world space. Colour and picking are independent.
        static const int2 offsets[32]={
           int2(2,0),int2(-2,0),int2(0,2),int2(0,-2),
           int2(2,2),int2(-2,2),int2(2,-2),int2(-2,-2),
           int2(6,2),int2(-6,-2),int2(-2,6),int2(2,-6),
           int2(3,6),int2(-3,-6),int2(-6,3),int2(6,-3),
           int2(15,-3),int2(-15,3),int2(3,15),int2(-3,-15),
           int2(12,9),int2(-12,-9),int2(-9,12),int2(9,-12),
           int2(29,11),int2(-29,-11),int2(11,-29),int2(-11,29),
           int2(11,28),int2(-11,-28),int2(-28,11),int2(28,-11)
        };
        // At most 32 depth reads. Uniform branches keep the software path usable.
        [loop] for(uint k=0;k<(config.z>0?8:32);k++){
            int2 t=xy+offsets[k];if(any(t<0)||t.x>=int(w)||t.y>=int(h))continue;
            float other=depthAt(t);if(other>=1)continue;
            float dz=(z-other)*scale;
            float3 v=right.xyz*offsets[k].x-up.xyz*offsets[k].y+back.xyz*dz;
            float distance2=dot(v,v);
            float weight=1/(1+distance2*.00015);
            float cosine=dot(normal,v)*rsqrt(max(distance2,.01));
            occ+=saturate(cosine-.034)*weight;
            // Reuse near depth samples for short range contact shadows. Remove
            // the face slope; adjacent triangles on the same plane contribute 0.
            if(k<8)contact+=saturate(cosine-.071)*saturate(1-distance2/2304);
            else if(k<16)contact+=.45*saturate(cosine-.071)*saturate(1-distance2/4096);
        }
        occ*=config.z>0?.125:.03125;
        float cavity=1-min(.61,occ*1.52);
        color=c*lerp(float3(.11,.16,.25),float3(1,1,1),cavity);
        if(kind!=6) {
            float shade=min(.255,contact*(config.z>0?.092:.070))*nearFilm;
            color*=1-shade*float3(1,.92,.77);
        }
        color=lerp(color,closeColor,mixShadow);
    }
    // A coplanar continuation with a different instance/triangle ID is
    // invisible to this filter. Only depth steps or material/normal changes
    // contribute. The gold trace is *inside* the picked gate, never an ID.
    if(kind!=6 && config.x<65 && ((surface&192u)!=0u||config.z!=1)){
        static const int2 side[4]={int2(0,1),int2(0,-1),int2(-1,0),int2(1,0)};
        float rim=0,foot=0;bool selected=(surface&64u)!=0u,signalEdge=(surface&128u)!=0u;
        [unroll] for(int j=0;j<4;j++){
            int stride=selected?3:signalEdge?2:1;
            int2 stepXY=side[j]*stride;
            int2 t=clamp(xy+stepXY,int2(0,0),int2(w-1,h-1));
            uint neighbor=faceAt(t);
            float dz=(z-depthAt(t))*scale;
            float3 v=right.xyz*stepXY.x-up.xyz*stepXY.y+back.xyz*dz;
            bool wall=(neighbor&63u)!=(surface&63u)||abs(dot(normal,v))>1.6;
            if(wall && optical.w>0){
                float h=dot(normal,v);
                foot+=saturate((h-.45)*.5)/(1+.001*dot(v,v));
            }
            if(selected && ((neighbor&64u)==0u||wall))rim=1;
            else if(!selected && signalEdge && ((neighbor&128u)==0u||wall))rim=1;
            else if(!selected && wall && dot(normal,v)<-.24)rim=1;
        }
        float nearness=1-smoothstep(14,65,config.x);
        if(!selected&&!signalEdge)color*=1-min(.17,.102*foot)*mixShadow;
        color=selected?lerp(color,float3(1,.82,.30),rim*.97):
            signalEdge?lerp(color,saturate(source.rgb*1.64+.12),rim*nearness):
            color+float3(.89,.94,1)*rim*nearness*(kind==1?.115:kind==4?.06:.027);
        // The lip is the actually visible convex edge, not a drawn wire.
        // Preserve the selection rim and the electrical overlays exactly.
        if(!selected&&!signalEdge&&(kind==2||kind==3||kind==4||kind==7)){
            float grazing=1-saturate(abs(dot(normal,back.xyz)));
            float3 fringe=kind==4?float3(1,.80,.57):float3(.51,.84,1);
            color+=fringe*rim*nearFilm*(.056+.077*grazing);
        }
    }
    return float4(color,1);
}
Pixel grade(float4 pos:SV_Position){
    int2 xy=int2(pos.xy);uint w,h;Pixel o;
#ifdef MULTI
    // Resolve coverage in colour space, never by filtering integer IDs.
    // A pick is an actual covered sample. Prefer majority coverage, then
    // the visible foreground. Subpixel leads never acquire fake geometry.
    uint samples;raw.GetDimensions(w,h,samples);
    uint4 ids=uint4(objectIds.Load(xy,0),objectIds.Load(xy,1),
                    objectIds.Load(xy,2),objectIds.Load(xy,3));
    float d=1;int selected=0;uint votes=0;float3 total=0;
    float3 background=0;float3 foreground=0;int covered=0;
    [unroll] for(int j=0;j<4;j++){
        float thisDepth=depths.Load(xy,j);
        float3 c=raw.Load(xy,j).rgb;
        if(ids[j]!=0){
            foreground+=c;covered++;
            uint count=uint(ids.x==ids[j])+uint(ids.y==ids[j])+uint(ids.z==ids[j])+uint(ids.w==ids[j]);
            if(count>votes||(count==votes&&thisDepth<d)){selected=j;votes=count;d=thisDepth;}
        }else background+=c;
    }
    // Geometric shading uses the same fixed MSAA sample as depthAt
    // and faceAt. A discarded/covered ID vote must not move a highlight.
    // Keep the original majority vote exclusively for the picking buffer.
    uint lightingSample=ids[0]!=0?0:ids[1]!=0?1:ids[2]!=0?2:3;
    float4 ref=raw.Load(xy,lightingSample);
    d=depths.Load(xy,lightingSample);
    float3 bg=lightContact(xy,pos.xy,w,h,float4(background/max(1,4-covered),1),1).rgb;
    float3 fg=lightContact(xy,pos.xy,w,h,float4(foreground/max(1,covered),ref.a),d).rgb;
    o.color=float4(lerp(bg,fg,.25*covered),1);
    o.id=ids[selected];
#else
    raw.GetDimensions(w,h);
    o.color=lightContact(xy,pos.xy,w,h,raw.Load(int3(xy,0)),depthAt(xy));
    o.id=objectIds.Load(int3(xy,0));
#endif
    return o;
}
)chip";
// Keep the display, resolve, depth and integer picking surfaces together.
// No previous colour or ID data is reused; every draw clears and replaces it.
struct Targets{
    Obj<ID3D11Texture2D> rgb,ids,subpixelIds,z,stage,finished,visibilityMap;
    Obj<ID3D11RenderTargetView> shadeOut;
    Obj<ID3D11ShaderResourceView> shadeView;
    Obj<ID3D11RenderTargetView> colorOut,idsOut,pickOut,output;
    Obj<ID3D11DepthStencilView> depth;
    Obj<ID3D11ShaderResourceView> linearDepth,scene,objectView;
    UINT w=0,h=0;
    bool stencil=false,triedStencil=false;
};
struct Renderer:Targets{
    // CPU-side costs in QPC ticks. The readback includes the GPU wait in Map.
    // This is not a GPU timestamp query. Do not change resource ownership.
    LARGE_INTEGER begin{},submitted{},mapped{},complete{};
    Obj<ID3D11Device> dev;Obj<ID3D11DeviceContext> dc;
    Obj<ID3D11VertexShader> vertex,quad;Obj<ID3D11PixelShader> pixel,composite,visibility;
    Obj<ID3D11InputLayout> input;Obj<ID3D11RasterizerState> rs;
    Obj<ID3D11Buffer> boxes,constants;
    Obj<ID3D11Texture2D> sample,overview;
    Obj<ID3D11ShaderResourceView> photo;
    Targets spare;
    bool cachePair=false;
    Obj<ID3D11SamplerState> sampler;
    UINT capacity=0,count=0,samples=1;
    std::wstring adapter;
    bool sharedGraphics=false;
    Obj<ID3D11DepthStencilState> nearestOnly,firstCover;
    void compile(Obj<ID3DBlob>& code,const char* entry,const char* target){
        Obj<ID3DBlob> message;
        D3D_SHADER_MACRO macro[]={{"MULTI","1"},{nullptr,nullptr}};
        HRESULT v=D3DCompile(shaders,sizeof(shaders)-1,"ChipLab",samples==4?macro:nullptr,nullptr,entry,target,
          D3DCOMPILE_OPTIMIZATION_LEVEL3,0,code.out(),message.out());
        if(FAILED(v)&&message.p)throw std::runtime_error((char*)message->GetBufferPointer());
        check(v,entry);
    }
    void init(bool warp,const wchar_t* requested=nullptr){
        unsigned mode=D3D11_CREATE_DEVICE_BGRA_SUPPORT;
        D3D_FEATURE_LEVEL level[]={D3D_FEATURE_LEVEL_11_0};
        HRESULT status=E_FAIL;
        if(!warp){
            Obj<IDXGIFactory1> factory;Obj<IDXGIAdapter1> best;
            if(SUCCEEDED(CreateDXGIFactory1(__uuidof(IDXGIFactory1),(void**)factory.out()))){
                SIZE_T ram=0;
                for(UINT i=0;;i++){
                    Obj<IDXGIAdapter1> a;
                    if(FAILED(factory->EnumAdapters1(i,a.out())))break;
                    DXGI_ADAPTER_DESC1 info={};a->GetDesc1(&info);
                    constexpr UINT softwareFlag=2; // DXGI_ADAPTER_FLAG_SOFTWARE in current Windows SDK
                    if(requested && std::wcscmp(requested,info.Description)!=0)continue;
                    if(!(info.Flags&softwareFlag)&&(!best.p||info.DedicatedVideoMemory>ram)){
                        ram=info.DedicatedVideoMemory;best.reset();best.p=a.p;a.p=nullptr;adapter=info.Description;
                    }
                }
            }
            if(best.p)status=D3D11CreateDevice(best.p,D3D_DRIVER_TYPE_UNKNOWN,nullptr,mode,level,1,D3D11_SDK_VERSION,dev.out(),nullptr,dc.out());
            if(best.p&&SUCCEEDED(status)){
                DXGI_ADAPTER_DESC1 info={};
                if(SUCCEEDED(best->GetDesc1(&info))){
                    sharedGraphics=info.DedicatedVideoMemory<(2ull<<30);
                    cachePair=info.DedicatedVideoMemory>=(6ull<<30)||
                        (sharedGraphics && info.SharedSystemMemory>=(2ull<<30));
                }
            }
            if(FAILED(status)&&requested)throw std::runtime_error("Requested Direct3D adapter unavailable");
            if(FAILED(status)){
                status=D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,mode,level,1,D3D11_SDK_VERSION,dev.out(),nullptr,dc.out());
                adapter=L"Direct3D 11";
            }
        }
        if(FAILED(status)){
            check(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,mode,level,1,D3D11_SDK_VERSION,dev.out(),nullptr,dc.out()),"D3D11 / WARP");
            adapter=L"Microsoft WARP";
        }
        if(adapter!=L"Microsoft WARP"){
            bool compatible=true;
            for(DXGI_FORMAT fmt:{DXGI_FORMAT_B8G8R8A8_UNORM,DXGI_FORMAT_D32_FLOAT,DXGI_FORMAT_R32_UINT}){
                UINT quality=0;
                if(FAILED(dev->CheckMultisampleQualityLevels(fmt,4,&quality))||quality==0)compatible=false;
            }
            if(compatible){samples=4;adapter+=L"  /  MSAA 4x";}
        }
        if(samples==4)setupDepthPass();
        Obj<ID3DBlob> v,p;compile(v,"vs","vs_5_0");compile(p,"ps","ps_5_0");
        check(dev->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,vertex.out()),"vertex program");
        check(dev->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,pixel.out()),"pixel program");
        Obj<ID3DBlob> q,g;compile(q,"planeVertex","vs_5_0");compile(g,"grade","ps_5_0");
        check(dev->CreateVertexShader(q->GetBufferPointer(),q->GetBufferSize(),nullptr,quad.out()),"composite triangle");
        check(dev->CreatePixelShader(g->GetBufferPointer(),g->GetBufferSize(),nullptr,composite.out()),"contact shadow program");
        if(adapter!=L"Microsoft WARP"){
            Obj<ID3DBlob> ao;compile(ao,"visibility","ps_5_0");
            check(dev->CreatePixelShader(ao->GetBufferPointer(),ao->GetBufferSize(),nullptr,visibility.out()),"surface visibility");
        }
        D3D11_INPUT_ELEMENT_DESC stream[]={
          {"LOW",0,DXGI_FORMAT_R32G32B32_FLOAT,0,0,D3D11_INPUT_PER_INSTANCE_DATA,1},
          {"HIGH",0,DXGI_FORMAT_R32G32B32_FLOAT,0,12,D3D11_INPUT_PER_INSTANCE_DATA,1},
          {"MAT",0,DXGI_FORMAT_R32_UINT,0,24,D3D11_INPUT_PER_INSTANCE_DATA,1}};
        check(dev->CreateInputLayout(stream,3,v->GetBufferPointer(),v->GetBufferSize(),input.out()),"input layout");
        D3D11_BUFFER_DESC cb={};cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;cb.ByteWidth=112;
        check(dev->CreateBuffer(&cb,nullptr,constants.out()),"frame parameters");
        D3D11_RASTERIZER_DESC raster={};raster.CullMode=D3D11_CULL_NONE;raster.FillMode=D3D11_FILL_SOLID;raster.DepthClipEnable=TRUE;raster.MultisampleEnable=samples>1;
        check(dev->CreateRasterizerState(&raster,rs.out()),"rasterizer");
        D3D11_SAMPLER_DESC desc={};desc.Filter=D3D11_FILTER_ANISOTROPIC;desc.MaxAnisotropy=4;
        desc.AddressU=desc.AddressV=desc.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
        desc.MaxLOD=D3D11_FLOAT32_MAX;desc.ComparisonFunc=D3D11_COMPARISON_NEVER;
        check(dev->CreateSamplerState(&desc,sampler.out()),"sampler");
    }
    void texture(Obj<ID3D11Texture2D>& dst,UINT a,UINT b,DXGI_FORMAT fmt,UINT flags,UINT coverage=1){
        D3D11_TEXTURE2D_DESC d={};
        d.Width=a;d.Height=b;d.Format=fmt;d.MipLevels=d.ArraySize=1;d.SampleDesc.Count=coverage;d.BindFlags=flags;
        if(!flags){d.Usage=D3D11_USAGE_STAGING;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;}
        check(dev->CreateTexture2D(&d,nullptr,dst.out()),"render surface");
    }
    // A prepass saves the most work on shared graphics when many masks
    // overlap. Both the standard and optional paths store 32-bit float Z.
    void setupDepthPass(){
        UINT quality=0;
        if(FAILED(dev->CheckMultisampleQualityLevels(DXGI_FORMAT_D32_FLOAT_S8X24_UINT,samples,&quality))||!quality)return;
        D3D11_DEPTH_STENCIL_DESC state={};
        state.DepthEnable=TRUE;state.DepthFunc=D3D11_COMPARISON_LESS;
        state.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ALL;
        state.StencilEnable=TRUE;
        state.StencilReadMask=state.StencilWriteMask=1;
        state.FrontFace=state.BackFace={D3D11_STENCIL_OP_KEEP,D3D11_STENCIL_OP_KEEP,
            D3D11_STENCIL_OP_REPLACE,D3D11_COMPARISON_ALWAYS};
        if(FAILED(dev->CreateDepthStencilState(&state,nearestOnly.out())))return;
        state.DepthFunc=D3D11_COMPARISON_EQUAL;
        state.DepthWriteMask=D3D11_DEPTH_WRITE_MASK_ZERO;
        state.FrontFace=state.BackFace={D3D11_STENCIL_OP_KEEP,D3D11_STENCIL_OP_KEEP,
            D3D11_STENCIL_OP_ZERO,D3D11_COMPARISON_EQUAL};
        if(FAILED(dev->CreateDepthStencilState(&state,firstCover.out())))nearestOnly.reset();
    }
    void allocateDepth(UINT a,UINT b,bool marked){
        // Keep the ordinary targets usable if a zoom-time upgrade fails.
        Obj<ID3D11Texture2D> buffer;
        Obj<ID3D11DepthStencilView> view;
        Obj<ID3D11ShaderResourceView> samplerView;
        texture(buffer,a,b,marked?DXGI_FORMAT_R32G8X24_TYPELESS:DXGI_FORMAT_R32_TYPELESS,
            D3D11_BIND_DEPTH_STENCIL|D3D11_BIND_SHADER_RESOURCE,samples);
        D3D11_DEPTH_STENCIL_VIEW_DESC ds={};
        ds.Format=marked?DXGI_FORMAT_D32_FLOAT_S8X24_UINT:DXGI_FORMAT_D32_FLOAT;
        ds.ViewDimension=samples>1?D3D11_DSV_DIMENSION_TEXTURE2DMS:D3D11_DSV_DIMENSION_TEXTURE2D;
        D3D11_SHADER_RESOURCE_VIEW_DESC sr={};
        sr.Format=marked?DXGI_FORMAT_R32_FLOAT_X8X24_TYPELESS:DXGI_FORMAT_R32_FLOAT;
        sr.ViewDimension=samples>1?D3D11_SRV_DIMENSION_TEXTURE2DMS:D3D11_SRV_DIMENSION_TEXTURE2D;
        if(samples==1)sr.Texture2D.MipLevels=1;
        check(dev->CreateDepthStencilView(buffer.p,&ds,view.out()),"depth");
        check(dev->CreateShaderResourceView(buffer.p,&sr,samplerView.out()),"depth sampler");
        z=std::move(buffer);depth=std::move(view);linearDepth=std::move(samplerView);
        stencil=marked;
    }
    void prepareDepth(UINT a,UINT b,bool close){
        if(close && firstCover.p && !triedStencil && a*b<=4250000u){
            triedStencil=true;
            try{allocateDepth(a,b,true);}
            catch(const std::exception&){/* Retain the standard pass. Retry only on resize. */}
        }
        if(!depth.p)allocateDepth(a,b,false);
    }
    void resize(UINT a,UINT b,bool close){
        if(!a||!b||a>6000||b>6000)throw std::runtime_error("viewport bounds");
        if(a==w&&b==h){prepareDepth(a,b,close);return;}
        dc->OMSetRenderTargets(0,nullptr,nullptr);
        auto& active=static_cast<Targets&>(*this);
        if(a==spare.w&&b==spare.h){std::swap(active,spare);prepareDepth(a,b,close);return;}
        // Only cache the last pair of motion/refinement resolutions at the
        // same aspect ratio. Cap the combined allocation even on large GPUs.
        bool pair=cachePair&&w&&h&&a*b+w*h<=(sharedGraphics?3000000u:6000000u)&&
            std::abs(int(a*h)-int(b*w))<=int(std::max(w,a))*2&&
            std::abs(int(w)-int(a))>int(std::min(w,a))/18;
        if(pair)spare=std::move(active);else spare=Targets{};
        w=h=0;stencil=triedStencil=false;
        linearDepth.reset();depth.reset();z.reset();
        shadeView.reset();shadeOut.reset();visibilityMap.reset();
        texture(rgb,a,b,DXGI_FORMAT_B8G8R8A8_UNORM,D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE,samples);
        texture(finished,a,b,DXGI_FORMAT_B8G8R8A8_UNORM,D3D11_BIND_RENDER_TARGET);
        texture(ids,a,b,DXGI_FORMAT_R32_UINT,D3D11_BIND_RENDER_TARGET);
        texture(subpixelIds,a,b,DXGI_FORMAT_R32_UINT,D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE,samples);
        texture(stage,a,b,DXGI_FORMAT_B8G8R8A8_UNORM,0);
        if(!sample.p)texture(sample,1,1,DXGI_FORMAT_R32_UINT,0);
        check(dev->CreateRenderTargetView(rgb.p,nullptr,colorOut.out()),"colour");
        check(dev->CreateRenderTargetView(subpixelIds.p,nullptr,idsOut.out()),"subpixel id");
        check(dev->CreateShaderResourceView(subpixelIds.p,nullptr,objectView.out()),"subpixel read");
        check(dev->CreateRenderTargetView(ids.p,nullptr,pickOut.out()),"object id");
        prepareDepth(a,b,close);
        check(dev->CreateShaderResourceView(rgb.p,nullptr,scene.out()),"scene sampler");
        check(dev->CreateRenderTargetView(finished.p,nullptr,output.out()),"composite view");
        w=a;h=b;
    }
    bool setupShadows(){
        if(shadeView.p)return true;
        try{
            texture(visibilityMap,(w+1)/2,(h+1)/2,DXGI_FORMAT_R16G16B16A16_UNORM,
                D3D11_BIND_RENDER_TARGET|D3D11_BIND_SHADER_RESOURCE);
            check(dev->CreateRenderTargetView(visibilityMap.p,nullptr,shadeOut.out()),"visibility target");
            check(dev->CreateShaderResourceView(visibilityMap.p,nullptr,shadeView.out()),"visibility map");
            return true;
        }catch(const std::exception&){
            // Keep the original full-resolution depth filter if the adapter
            // cannot reserve the optional light field. Never drop a shape.
            shadeView.reset();shadeOut.reset();visibilityMap.reset();
            visibility.reset();
            return false;
        }
    }
    void upload(const Box* shapes,UINT n){
        if(!shapes||!n||n>4000000)throw std::runtime_error("bad instance count");
        if(n>capacity){
            D3D11_BUFFER_DESC b={};b.BindFlags=D3D11_BIND_VERTEX_BUFFER;
            b.ByteWidth=((n+4095)/4096)*4096*sizeof(Box);
            b.Usage=D3D11_USAGE_DYNAMIC;b.CPUAccessFlags=D3D11_CPU_ACCESS_WRITE;
            check(dev->CreateBuffer(&b,nullptr,boxes.out()),"instance storage");
            capacity=b.ByteWidth/sizeof(Box);
        }
        D3D11_MAPPED_SUBRESOURCE mem;
        check(dc->Map(boxes.p,0,D3D11_MAP_WRITE_DISCARD,0,&mem),"map instances");
        memcpy(mem.pData,shapes,n*sizeof(Box));dc->Unmap(boxes.p,0);count=n;
    }
    void picture(const uint32_t* img,UINT width,UINT height){
        if(!img||width<1||height<1||width>6000||height>6000)throw std::runtime_error("map size");
        ID3D11ShaderResourceView *none=nullptr;dc->PSSetShaderResources(0,1,&none);
        D3D11_TEXTURE2D_DESC d={};d.Width=width;d.Height=height;d.ArraySize=d.SampleDesc.Count=1;
        d.Format=DXGI_FORMAT_B8G8R8A8_UNORM;d.MiscFlags=D3D11_RESOURCE_MISC_GENERATE_MIPS;
        d.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
        check(dev->CreateTexture2D(&d,nullptr,overview.out()),"GDS projection");
        dc->UpdateSubresource(overview.p,0,nullptr,img,width*4,0);
        check(dev->CreateShaderResourceView(overview.p,nullptr,photo.out()),"GDS sampler");
        dc->GenerateMips(photo.p);
    }
    void draw(UINT a,UINT b,const float *frame,uint8_t* target,UINT stride){
        if(!count||!frame||!target||stride<a*4)throw std::runtime_error("incomplete frame");
        bool nearSurface=frame[20]<30.0f;
        resize(a,b,nearSurface);
        float uniforms[28];memcpy(uniforms,frame,sizeof uniforms);
        // The reduced lighting kernel affects colour only. Four coverage IDs,
        // depth, stationary target resolution and all geometry remain intact.
        uniforms[22]=(adapter==L"Microsoft WARP"||frame[22]>0)?1.0f:sharedGraphics?2.0f:0.0f;
        uniforms[23]=1.0f/float(std::max(w,h));
        const bool closeView=visibility.p&&nearSurface&&setupShadows();
        float blend=std::clamp((30.f-frame[20])*.2f,0.f,1.f);
        uniforms[27]=closeView?blend*blend*(3.f-2.f*blend):0.f;
        dc->UpdateSubresource(constants.p,0,nullptr,uniforms,0,0);
        dc->VSSetConstantBuffers(0,1,&constants.p);dc->PSSetConstantBuffers(0,1,&constants.p);
        dc->VSSetShader(vertex.p,nullptr,0);dc->PSSetShader(pixel.p,nullptr,0);
        dc->PSSetSamplers(0,1,&sampler.p);dc->PSSetShaderResources(0,1,&photo.p);
        UINT step=sizeof(Box),offset=0;
        dc->IASetVertexBuffers(0,1,&boxes.p,&step,&offset);
        dc->IASetInputLayout(input.p);dc->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
        D3D11_VIEWPORT vp={0,0,float(w),float(h),0,1};dc->RSSetViewports(1,&vp);dc->RSSetState(rs.p);
        ID3D11RenderTargetView* views[]={colorOut.p,idsOut.p};dc->OMSetRenderTargets(2,views,depth.p);
        const float dark[]={.094f,.108f,.118f,1},zero[]={0,0,0,0};
        dc->ClearRenderTargetView(colorOut.p,dark);dc->ClearRenderTargetView(idsOut.p,zero);
        // Shade only winners when many layers overlap. Bit zero remembers
        // whether a sample was touched at z < 1. Clearing it on the first
        // equal fragment preserves LESS tie order, including coplanar gates.
        if(stencil && closeView){
            dc->ClearDepthStencilView(depth.p,D3D11_CLEAR_DEPTH|D3D11_CLEAR_STENCIL,1.0f,0);
            dc->OMSetRenderTargets(0,nullptr,depth.p);
            dc->OMSetDepthStencilState(nearestOnly.p,1);
            dc->PSSetShader(nullptr,nullptr,0);
            dc->DrawInstanced(18,count,0,0);
            dc->OMSetRenderTargets(2,views,depth.p);
            dc->OMSetDepthStencilState(firstCover.p,1);
            dc->PSSetShader(pixel.p,nullptr,0);
            dc->DrawInstanced(18,count,0,0);
            dc->OMSetDepthStencilState(nullptr,0);
        }else{
            dc->ClearDepthStencilView(depth.p,D3D11_CLEAR_DEPTH,1.0f,0);
            dc->DrawInstanced(18,count,0,0);
        }
        ID3D11RenderTargetView* results[]={output.p,pickOut.p};
        dc->IASetInputLayout(nullptr);dc->VSSetShader(quad.p,nullptr,0);
        ID3D11ShaderResourceView* inputs[]={scene.p,linearDepth.p,objectView.p},*clear[]={nullptr,nullptr,nullptr,nullptr};
        dc->OMSetRenderTargets(0,nullptr,nullptr);
        dc->PSSetShaderResources(1,3,inputs);
        if(closeView){
            D3D11_VIEWPORT halfSize={0,0,float((w+1)/2),float((h+1)/2),0,1};
            dc->RSSetViewports(1,&halfSize);
            dc->OMSetRenderTargets(1,&shadeOut.p,nullptr);
            dc->PSSetShader(visibility.p,nullptr,0);
            dc->Draw(3,0);
            dc->RSSetViewports(1,&vp);
        }
        dc->OMSetRenderTargets(2,results,nullptr);
        if(closeView)dc->PSSetShaderResources(4,1,&shadeView.p);
        dc->PSSetShader(composite.p,nullptr,0);
        dc->Draw(3,0);
        dc->PSSetShaderResources(1,4,clear);
        dc->OMSetRenderTargets(0,nullptr,nullptr);
        QueryPerformanceCounter(&submitted);
        dc->CopyResource(stage.p,finished.p);
        D3D11_MAPPED_SUBRESOURCE m;
        check(dc->Map(stage.p,0,D3D11_MAP_READ,0,&m),"read frame");
        QueryPerformanceCounter(&mapped);
        for(UINT y=0;y<h;y++)memcpy(target+size_t(y)*stride,(uint8_t*)m.pData+size_t(y)*m.RowPitch,w*4);
        dc->Unmap(stage.p,0);
        QueryPerformanceCounter(&complete);
    }
    int pick(UINT x,UINT y){
        if(x>=w||y>=h)return -1;
        D3D11_BOX region={x,y,0,x+1,y+1,1};
        dc->CopySubresourceRegion(sample.p,0,0,0,0,ids.p,0,&region);
        D3D11_MAPPED_SUBRESOURCE m;
        if(FAILED(dc->Map(sample.p,0,D3D11_MAP_READ,0,&m)))return -1;
        int id=*(int*)m.pData;dc->Unmap(sample.p,0);return id-1;
    }
    ~Renderer(){if(dc.p)dc->ClearState();}
};
static Renderer* createAdapter(int cpu,const wchar_t* requested,wchar_t* name,int size,char* error){
    Renderer* engine=nullptr;
    try{engine=new Renderer;engine->init(cpu!=0,requested);
        if(size>0){wcsncpy(name,engine->adapter.c_str(),size-1);name[size-1]=0;}
        return engine;
    }catch(const std::exception& e){snprintf(error,1024,"%s",e.what());delete engine;return nullptr;}
}
API Renderer* clv_create(int cpu,wchar_t* name,int size,char* error){
    return createAdapter(cpu,nullptr,name,size,error);
}
API Renderer* clv_create_named(const wchar_t* requested,wchar_t* name,int size,char* error){
    if(!requested||!*requested){snprintf(error,1024,"Empty adapter name");return nullptr;}
    return createAdapter(0,requested,name,size,error);
}
API int clv_low_memory(Renderer* r){return r&&r->sharedGraphics?1:0;}
API int clv_render2(Renderer* r,UINT w,UINT h,const Box* boxes,UINT n,const float* params,
    const uint32_t* image,UINT iw,UINT ih,uint8_t* result,UINT stride,char* error){
    try{
        if(!r)return -1;
        QueryPerformanceCounter(&r->begin);
        if(n)r->upload(boxes,n);
        if(image)r->picture(image,iw,ih);
        r->draw(w,h,params,result,stride);return 0;
    }catch(const std::exception& e){snprintf(error,1024,"%s",e.what());return -1;}
}
API void clv_times(Renderer* r, int64_t* elapsed){
    if(!r||!elapsed)return;
    elapsed[0]=r->submitted.QuadPart-r->begin.QuadPart;
    elapsed[1]=r->mapped.QuadPart-r->submitted.QuadPart;
    elapsed[2]=r->complete.QuadPart-r->mapped.QuadPart;
}
// Preserve the old 24-float entry point for archived teaching clients.
API int clv_render(Renderer* r,UINT w,UINT h,const Box* boxes,UINT n,const float* params,
    const uint32_t* image,UINT iw,UINT ih,uint8_t* result,UINT stride,char* error){
    if(!params)return -1;
    float frame[28]={};memcpy(frame,params,24*sizeof(float));
    return clv_render2(r,w,h,boxes,n,frame,image,iw,ih,result,stride,error);
}
// Offline conformance check only. Inspect the same R32_UINT result as a pick,
// including its unmodified majority-vote MSAA resolve. No per-frame readback.
API int clv_read_ids(Renderer* r,UINT w,UINT h,uint32_t* target,UINT capacity){
    if(!r||!r->ids.p||!target||!w||!h||r->w!=w||r->h!=h||size_t(w)*h!=capacity)return 0;
    try{
        Obj<ID3D11Texture2D> snapshot;
        r->texture(snapshot,w,h,DXGI_FORMAT_R32_UINT,0);
        r->dc->CopyResource(snapshot.p,r->ids.p);
        D3D11_MAPPED_SUBRESOURCE data={};
        check(r->dc->Map(snapshot.p,0,D3D11_MAP_READ,0,&data),"ID readback");
        for(UINT y=0;y<h;y++)
            memcpy(target+size_t(y)*w,static_cast<const uint8_t*>(data.pData)+size_t(y)*data.RowPitch,size_t(w)*4);
        r->dc->Unmap(snapshot.p,0);
        return 1;
    }catch(const std::exception&){return 0;}
}
API int clv_pick(Renderer* r,UINT x,UINT y){return r?r->pick(x,y):-1;}
API void clv_destroy(Renderer* r){delete r;}
