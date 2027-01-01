"""Build the original ChipLab teaching board in Blender. Units are illustrative."""
from pathlib import Path
from collections import defaultdict
from math import sin,cos,pi,tau,hypot,atan2,radians
from mathutils import Vector
import bpy,random,sys
root=Path(__file__).resolve().parents[1]
bpy.ops.wm.read_factory_settings(use_empty=True)
sc=bpy.context.scene
sc.unit_settings.system='METRIC'
sc.unit_settings.scale_length=0.01
sc.render.engine='BLENDER_EEVEE_NEXT'
sc.render.resolution_x=1600
sc.render.resolution_y=900
sc.render.resolution_percentage=100
sc.render.film_transparent=True
sc.view_settings.view_transform='AgX'
rng=random.Random(3107)
materials={}
def color(hex):
    def f(n):
        v=n/255
        return v/12.92 if v<=0.04045 else ((v+0.055)/1.055)**2.4
    return tuple(f(int(hex[i:i+2],16)) for i in (0,2,4))+(1,)
def mat(name,tint,metal=0,rough=.44):
    m=bpy.data.materials.new(name)
    m.use_nodes=True
    m.diffuse_color=color(tint)
    p=m.node_tree.nodes.get("Principled BSDF")
    p.inputs["Base Color"].default_value=m.diffuse_color
    p.inputs["Metallic"].default_value=metal
    p.inputs["Roughness"].default_value=rough
    materials[name]=m
for m in [
    ('FR4','122631',.2,.48),('Soldermask','174451',.29,.39),('Edge','366679',.38,.32),
    ('Printed','33707b',.35,.43),('Varnish','205360',.38,.40),('Copper','c4834c',.80,.34),
    ('Gold','efbb65',.72,.31),('Contact','a87f43',.68,.38),('Nickel','bac9d5',.82,.31),
    ('Aluminum','ccd7de',.68,.31),('Brushed','aebdc8',.69,.34),('Steel','62798a',.74,.34),
    ('Lacquer','1a2029',.26,.36),('Polymer','242e39',.13,.56),('Black','0c151f',.18,.46),
    ('Side','354557',.3,.37),('Darkmetal','263442',.65,.32),('Silkscreen','a4c8c6',.1,.58),
    ('Green','13705a',.22,.40),('Leaf','319671',.32,.42),('Teal','118882',.35,.32),
    ('Die','135167',.68,.18),('Logic','42aaa2',.57,.26),('Gates','bd9861',.70,.25),
    ('Amber','cf8338',.33,.34),('Ceramic','b99069',.22,.52),('Ink','101b23',.12,.50),
    ('Socket','546780',.43,.34),('BlackChip','232a33',.25,.39),('Rubber','10161c',.02,.62),
    ('LED','43d5b1',.2,.23),('Ivory','e2e2d9',.21,.51),('Signal','6ba59b',.35,.39)]:
    mat(*m)
groups={}
parts=defaultdict(lambda:[[],[]])
def group(name):
    global section
    section=name
    if name not in groups:
        g=bpy.data.objects.new(name,None)
        sc.collection.objects.link(g)
        g.empty_display_size=.12
        groups[name]=g
def prism(m,levels,closed=True,bottom=True):
    vs,fs=parts[(section,m)]
    n=len(levels[0])
    off=len(vs)
    for lv in levels:vs.extend(lv)
    if closed and bottom:fs.append(tuple(range(off+n-1,off-1,-1)))
    for j in range(len(levels)-1):
        a=off+j*n
        for i in range(n):
            b=(i+1)%n
            fs.append((a+i,a+b,a+b+n,a+i+n))
    if closed:
        a=off+(len(levels)-1)*n
        fs.append(tuple(range(a,a+n)))
def rectpts(x,y,z,w,h,c=0,rot=0):
    a=w/2;b=h/2
    c=min(c,a*.84,b*.84)
    ps=[(-a,-b),(a,-b),(a,b),(-a,b)] if c<=0 else [
        (-a+c,-b),(a-c,-b),(a,-b+c),(a,b-c),(a-c,b),(-a+c,b),(-a,b-c),(-a,-b+c)]
    if rot:
        C,S=cos(rot),sin(rot)
        return [(x+u*C-v*S,y+u*S+v*C,z) for u,v in ps]
    return [(x+u,y+v,z) for u,v in ps]
def box(m,x,y,z,w,h,t,c=0,bevel=0,rot=0):
    b=min(bevel,t*.48,w*.23,h*.23)
    def ring(a,l):
        return rectpts(x,y,l,w-2*a,h-2*a,max(.00005,c-.47*a) if c else 0,rot)
    ls=[ring(b,z-t/2),ring(0,z-t/2+b),ring(0,z+t/2-b),ring(b,z+t/2)] if b else [ring(0,z-t/2),ring(0,z+t/2)]
    prism(m,ls)
def cyl(m,x,y,z,r,t,n=16,b=0):
    b=min(t*.48,r*.5,b)
    def ring(l,a):return [(x+(r-a)*cos(tau*j/n),y+(r-a)*sin(tau*j/n),l) for j in range(n)]
    lv=[ring(z-t/2,0),ring(z+t/2,0)] if not b else [ring(z-t/2,b),ring(z-t/2+b,0),ring(z+t/2-b,0),ring(z+t/2,b)]
    prism(m,lv)
def trace(m,a,b,w=.012,z=.007):
    x,y=a;u,v=b
    l=hypot(u-x,v-y)
    if l<.001:return
    vs,fs=parts[(section,m)];start=len(vs)
    vs.extend(rectpts((x+u)/2,(y+v)/2,z,l+w*.35,w,0,atan2(v-y,u-x)))
    fs.append(tuple(range(start,start+4)))
def path(m,points,w=.012,z=.007):
    for a,b in zip(points,points[1:]):trace(m,a,b,w,z)
def square(m,x,y,w,h,z=.007,t=.012):
    path(m,[(x-w/2,y-h/2),(x+w/2,y-h/2),(x+w/2,y+h/2),(x-w/2,y+h/2),(x-w/2,y-h/2)],t,z)
def via(x,y,r=.033,top=.008):
    cyl('Contact',x,y,top,r,.005,8)
    cyl('Black',x,y,top+.004,r*.57,.005,8)
def cap(x,y,z=0,scale=1,vertical=False):
    w=.14*scale;h=.07*scale
    if vertical:w,h=h,w
    box('Ceramic' if rng.random()<.62 else 'BlackChip',x,y,z+.029*scale,w,h,.056*scale)
    for s in (-1,1):
        box('Nickel',x if vertical else x+s*w*.47,y+s*h*.47 if vertical else y,z+.031*scale,w if vertical else w*.22,h*.22 if vertical else h,.06*scale)
def screw(x,y,z,scale=1):
    r=.14*scale
    cyl('Black',x,y,z+.025,r*1.35,.05,20)
    cyl('Gold',x,y,z+.048,r*1.25,.038,24,.009)
    cyl('Steel',x,y,z+.085,r,.076,24,.016)
    cyl('Aluminum',x,y,z+.121,r*.85,.016,20,.005)
    theta=rng.uniform(0,pi)
    for j in (0,pi/2):box('Darkmetal',x,y,z+.131,r*1.13,r*.22,.005,rot=j+theta)
def ic(x,y,w,h,count,z=0):
    box('Rubber',x,y,z+.021,w+.09,h+.06,.032,.025)
    box('BlackChip',x,y,z+.104,w,h,.158,.034,.02)
    for s in (-1,1):
        for i in range(count):
            off=(i-(count-1)/2)*(w-.12)/count
            box('Nickel',x+off,y+s*(h/2+.024),z+.045,.032,.094,.05)
    cyl('Steel',x-w/2+.07,y-h/2+.065,z+.185,.024,.006,8)
group('BOARD')
# Layered PCB stack, chamfered edges and copper plating
box('FR4',0,0,-.144,12.6,5.6,.27,.21,.028)
box('Copper',0,0,-.162,12.604,5.604,.018,.214)
box('Edge',0,0,-.074,12.605,5.605,.032,.214)
box('Soldermask',0,0,-.021,12.6,5.6,.042,.21,.009)
box('Black',0,0,-.28,12.42,5.42,.055,.172,.017)
for x in (-5.94,5.94):
    for y in (-2.45,2.45):
        screw(x,y,.004,1.14)
        cyl('Rubber',x,y,-.383,.178,.16,24,.018)
for s in (-1,1):
    trace('Printed',(-5.6,2.64*s),(5.6,2.64*s),.013)
    trace('Printed',(-6.16*s,-2.1),(-6.16*s,2.1),.013)
# Fine solder mask routes with diagonal escape, BGA pads and interleaved vias
for k in range(39):
    x=-5.69+.28*k
    for sign in (1,-1):
        if -1.52<x<1.62 and sign<0:continue
        v=sign*rng.uniform(2.1,2.56)
        x1=x+rng.choice([-1,1])*rng.uniform(.08,.23)
        path('Printed' if k%2 else 'Varnish',[(x,sign*1.46),(x,sign*1.86),(x1,sign*(1.86+abs(x-x1))),(x1,v)],.014)
        via(x1,v,.024)
for side in (-1,1):
    for j in range(14):
        x=(-5.98+j*.048) if side<0 else 5.99-j*.04
        y=-1.84+j*.16
        path('Printed',[(side*5.12,y),(x-.09*side,y),(x,y+.09),(x,1.52+j*.023)],.012)
for j in range(28):
    y=(j-13.5)*.088
    for i,(x0,x1) in enumerate([(-2.25,-.93),(1.02,2.21)]):
        mid=x0+.41+.021*(j%7)
        off=.17 if j<14 else -.17
        path('Gold' if j%6==1 else 'Signal' if j%3 else 'Copper',[(x0,y),(mid,y),(mid+abs(off),y+off),(x1,y+off)],.016,.011)
for y in (-1,1):
    for n in range(6):
        y0=y*(1.42+n*.061);y1=y*(1.80+n*.061)
        x0=-1.40-n*.057
        path('Printed' if n%2 else 'Contact',[(-2.2,y0),(x0-.18,y0),(x0+.2,y1),(1.18-n*.052,y1),(1.6-n*.052,y0),(2.1,y0)],.018)
for x,y,w,h in [(-3.78,0,3.88,3.89),(0,0,2.42,3.68),(3.73,.08,4.30,3.81)]:
    corners=[(-1,-1),(1,-1),(-1,1),(1,1)]
    for sx,sy in corners:
        a=x+sx*w/2;b=y+sy*h/2
        path('Silkscreen',[(a-sx*.23,b),(a,b),(a,b-sy*.23)],.023,.014)
for n in range(45):
    x=-1.65+n*.075
    box('Gold',x,-2.51,.011,.053,.54 if n not in (6,11,36) else .38,.018,.01)
    if n%3==0:via(x,-2.18,.021)
for s in (-1,1):
    for j in range(3):
        x=s*(2.05+.58*j)
        ic(x,-2.30,.46,.35,5)
    for j in range(7):cap(s*(4.09+.20*j),-2.27,0,1.1,True)
    for j in range(9):cap(s*(3.35+.22*j),2.27,0,1.08,True)
for j in range(9):
    x=-5.36+j*.373
    box('Black',x,2.32,.068,.318,.32,.123,.029,.014)
    cyl('Side',x,2.32,.238,.142,.34,18,.011)
    cyl('Aluminum',x,2.32,.411,.131,.03,18,.009)
    for a in (0,pi/2):box('Steel',x,2.32,.428,.19,.012,.005,rot=a)
for j in range(7):
    x=-1.82+.54*j
    box('Lacquer',x,2.44,.118,.462,.57,.216,.047,.016)
    box('Side',x,2.44,.218,.405,.49,.05,.028,.008)
    box('Gold',x,2.43,.287,.08,.08,.24,.01,.009)
for j in range(8):cap(-5.925,-1.73+j*.43,0,1.13)
for j in range(6):
    x=1.97+.196*j
    box('Darkmetal',x,2.31,.029,.125,.22,.054)
    box('LED' if j<4 else 'Amber',x,2.31,.084,.094,.175,.072,.012,.008)
for s in (-1,1):
    for j in range(15):via(s*(5.54+.056*(j%2)),-1.73+j*.238,.025)
# CPU socket, plated contacts, silicon floor plan and removable heat spreader
cpu=-3.73
group('SOCKET')
box('Black',cpu,0,.091,3.62,3.63,.181,.116,.03)
box('Socket',cpu,0,.184,3.52,3.52,.106,.114,.024)
box('Lacquer',cpu,0,.251,3.43,3.43,.11,.095,.019)
for side in (-1,1):
    for j in range(34):
        loc=(j-16.5)*.091
        for x,y in ((loc,side*1.696),(side*1.696,loc)):
            box('Gold',cpu+x,y,.309,.051,.052,.055)
    box('Steel',cpu+side*1.77,0,.233,.096,2.54,.14,.017,.012)
    for sy in (-1,1):screw(cpu+side*1.602,sy*1.606,.308,.56)
group('CPU')
box('Green',cpu,0,.375,3.09,3.09,.147,.075,.021)
box('Teal',cpu,0,.454,3.02,3.02,.028,.066)
for side in (-1,1):
    for j in range(22):
        offs=(j-10.5)*.124
        for x,y in ((offs,side*1.43),(side*1.43,offs)):
            box('Gold',cpu+x,y,.472,.07,.048,.022)
            if j%3==0:cap(cpu+x*.93,y*.93,.47,.49,abs(x)>abs(y))
box('Darkmetal',cpu,0,.521,2.43,2.43,.135,.064,.019)
box('Die',cpu,0,.601,2.335,2.335,.035,.021,.007)
for i in range(4):
    for j in range(5):
        x=cpu+(i-1.5)*.558;y=(j-2)*.446
        box(['Logic','Gates','Teal','Edge'][(i*2+j)%4],x,y,.623,.52,.412,.015,.008)
        for k in range(5):
            trace('Gates' if i%2 else 'Die',(x-.238,y-.16+k*.076),(x+.235,y-.16+k*.076),.017,.635)
group('LID')
box('Steel',cpu,0,.696,2.64,2.64,.095,.184,.035)
box('Nickel',cpu,0,.793,2.676,2.676,.147,.176,.043)
box('Aluminum',cpu,0,.892,2.522,2.522,.115,.136,.041)
for x,y,r in [(-1.276,0,0),(1.276,0,0),(0,1.276,pi/2),(0,-1.276,pi/2)]:
    box('Brushed',cpu+x,y,.877,.083,.432,.04,.015,.007,r)
for s in (-1,1):
    for j in range(9):
        a=cpu-1.04+j*.077
        trace('Steel',(a,s*.958),(a+.029,s*1.01),.015,.95)

# Separate the SRAM package bank from its interposer to reveal the contacts.
group('SOCKET')
box('Black',0,0,.085,2.27,3.51,.165,.094,.026)
box('Contact',0,0,.167,2.215,3.45,.023,.073)
box('Polymer',0,0,.197,2.18,3.42,.05,.05,.013)
for j in range(4):
    for s in (-1,1):
        for k in range(13):
            cyl('Gold',(k-6)*.13,(j-1.5)*.806+s*.277,.234,.031,.05,8)
group('CACHE')
box('FR4',0,0,.271,2.13,3.34,.088,.068,.014)
box('Amber',0,0,.324,2.136,3.345,.027,.069,.006)
box('Darkmetal',0,0,.349,2.079,3.287,.032,.044)
for j in range(4):
    y=(j-1.5)*.792
    box('Rubber',0,y,.408,1.79,.61,.087,.044,.013)
    box('BlackChip',0,y,.525,1.73,.578,.196,.042,.025)
    for s in (-1,1):
        for k in range(15):
            x=(k-7)*.106
            box('Gold',x,y+s*.318,.403,.053,.124,.065)
            box('Nickel',x,y+s*.292,.464,.044,.054,.11)
        cap(s*.957,y,.365,.73,True)
    cyl('Gold',-.756,y-.175,.626,.038,.006,12)
    box('Amber',.766,y,.625,.055,.386,.006,.012)
    for k in range(6):trace('Steel',(.349+k*.049,y-.15),(.349+k*.049,y+.151),.018,.626)
# Two removable dual inline memory modules, each with contact fingers, key and latches.
mid=3.72
for slot in range(2):
    y=-.81+slot*1.68
    group('SOCKET')
    box('Black',mid,y,.10,4.17,.48,.197,.037,.024)
    box('Socket',mid,y,.203,4.12,.383,.116,.039,.018)
    box('Black',mid,y,.25,3.925,.16,.063,.025,.008)
    for s in (-1,1):
        x=mid+s*2.016
        box('Polymer',x,y,.42,.184,.39,.652,.019,.024)
        box('Ivory',x+s*.043,y,.779,.225,.32,.217,.035,.02)
        box('Ivory',x+s*.104,y,.682,.117,.32,.205,.029,.012)
        for k in range(24):
            box('Nickel',mid+(k-11.5)*.153,y+s*.246,.071,.062,.12,.075)
    group('DIMM'+str(slot))
    box('Green',mid,y,.958,3.895,.106,1.425,.017,.015)
    box('Leaf',mid,y,1.662,3.87,.106,.037,.015,.009)
    for side in [-1,1]:
        for k in range(50):
            x=mid+(k-24.5)*.075
            if k==21:continue
            box('Gold',x,y+side*.056,.394,.056,.011,.267)
            if side==-1:
                box('Leaf',x,y-.056,.664,.013,.012,.255+.055*(k%4))
        for k in range(8):
            x=mid+(k-3.5)*.456
            box('Rubber',x,y+side*.086,1.124,.422,.087,.787,.015,.011)
            box('Lacquer',x,y+side*.14,1.125,.389,.104,.754,.024,.016)
            if side==-1:
                for j in range(3):
                    box('Steel',x-.049,y-.195,1.279-j*.057,.184-.021*j,.009,.013)
                box('Side',x,y-.195,.931,.23,.01,.068)
                box('Gold',x-.126,y-.194,.808,.026,.009,.026)
                for j in range(3):
                    box('Nickel',x-.12+j*.091,y-.077,1.576,.05,.036,.042)
    for side in (-1,1):
        for i in range(6):
            box('Nickel',mid+side*1.868,y-.065,.698+i*.155,.058,.03,.091)
    box('Black',mid-.26,y-.054,.364,.067,.015,.228)
group('BOARD')
# Data and address traces on the underside.
for n in range(12):
    d=(n-5.5)*.17
    box('Varnish',0,d,-.311,8.2,.031,.012)
    for s in (-1,1):
        box('Contact',s*4.10,d,-.318,.072,.061,.02)
# Batch repeated components by material. Each labelled module remains independently movable.
for (key,m),(verts,faces) in parts.items():
    mesh=bpy.data.meshes.new(key+'_'+m)
    mesh.from_pydata(verts,[],faces)
    mesh.update()
    obj=bpy.data.objects.new(key+'_'+m,mesh)
    sc.collection.objects.link(obj);obj.parent=groups[key]
    mesh.materials.append(materials[m])
board=[o for o in sc.objects]
for o in board:o.select_set(True)
sc.world=bpy.data.worlds.new('Studio')
sc.world.use_nodes=True
sc.world.node_tree.nodes['Background'].inputs[0].default_value=(.37,.45,.58,1)
sc.world.node_tree.nodes['Background'].inputs[1].default_value=.52
def aim(o):o.rotation_euler=(Vector((0,0,0))-o.location).to_track_quat('-Z','Y').to_euler()
for name,loc,power,size,col in [('Key',(-5,-5,9),1320,7,(.97,1,1)),('Rim',(4,6,6),1580,6,(.72,.87,1)),('Warm',(6,-5,2),490,5,(1,.87,.73))]:
    light=bpy.data.lights.new(name,'AREA');light.energy=power;light.size=size;light.color=col
    obj=bpy.data.objects.new(name,light);sc.collection.objects.link(obj);obj.location=loc;aim(obj)
def camera():
    cam=bpy.data.cameras.new('Bench camera');cam.type='ORTHO';cam.ortho_scale=15
    ob=bpy.data.objects.new('Bench camera',cam);sc.collection.objects.link(ob)
    ob.location=(-5,-18,16);aim(ob);sc.camera=ob
camera()
for area in bpy.context.screen.areas if bpy.context.screen else []:
    if area.type=='VIEW_3D':
        area.spaces.active.region_3d.view_distance=14
        area.spaces.active.region_3d.view_perspective='CAMERA'
        area.spaces.active.shading.color_type='MATERIAL'
        area.spaces.active.overlay.show_overlays=False
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(root/'art'/'ChipLab.blend'),compress=True)
status=bpy.ops.export_scene.gltf(filepath=str(root/'assets'/'board.glb'),export_format='GLB',use_selection=True,export_texcoords=False,export_normals=True,export_yup=True,export_animations=False,export_cameras=False,export_lights=False,export_materials='EXPORT')
assert 'FINISHED' in status
print('ChipLab',len(parts),'batches',sum(len(a) for a,b in parts.values()),'mesh vertices')
