"""Build the editable tower and Unity exchange mesh. Run from Blender in background mode."""
import bpy
import bmesh
import math
import random
import sys
from mathutils import Vector
from pathlib import Path

root = Path(__file__).resolve().parents[2]
source = Path(__file__).resolve().parent
assets = root/'Assets/Hollow/Crooked Tower'
bpy.ops.wm.read_factory_settings(use_empty=True)
rng = random.Random(6811)
pi, sin, cos = math.pi, math.sin, math.cos
V=Vector
sys.path.insert(0,str(source))
from paint import PANELS as panels
image=bpy.data.images.load(str(assets/'Tower pigments.png'))
image.pack()
def material(name,glow=False):
    m=bpy.data.materials.new(name)
    m.use_nodes=True
    p=m.node_tree.nodes.get('Principled BSDF')
    p.inputs['Roughness'].default_value=.92
    if glow:
        p.inputs['Base Color'].default_value=(1,.56,.14,1)
        p.inputs['Emission Color'].default_value=(1,.47,.085,1)
        p.inputs['Emission Strength'].default_value=2.2
    else:
        t=m.node_tree.nodes.new('ShaderNodeTexImage')
        t.image=image
        t.interpolation='Closest'
        m.node_tree.links.new(t.outputs['Color'],p.inputs['Base Color'])
    return m
paint=material('Tower pigments')
glow=material('Honey glass',True)

class Section:
    def __init__(self,name):
        self.name=name
        self.v=[]; self.faces=[]; self.uv=[]; self.glass=[]
    def solid(self,rings,kind,cap_uv=None,variant=None,side_us=None,side_vs=None):
        rings=[[V(p) for p in ring] for ring in rings]
        start=len(self.v); n=len(rings[0])
        self.v.extend(p for ring in rings for p in ring)
        k=rng.randrange(8) if variant is None else variant
        row,w,h,_=panels.get(kind,panels['copper'])
        def face(ids,coords):
            self.faces.append([start+i for i in ids])
            self.uv.append([((64*k+4.5+u*(w-1))/512,1-(row+4.5+(1-v)*(h-1))/512) for u,v in coords])
            self.glass.append(kind=='glass')
        if cap_uv is None:
            cap_uv=[(.5+.47*cos(i*2*pi/n),.5+.47*sin(i*2*pi/n)) for i in range(n)]
        face(list(reversed(range(n))),cap_uv[::-1])
        for j in range(len(rings)-1):
            low=j/(len(rings)-1); high=(j+1)/(len(rings)-1)
            if side_vs: low,high=side_vs[j:j+2]
            for i in range(n):
                b=(i+1)%n
                left,right=side_us[i:i+2] if side_us else (0,1)
                face([j*n+i,j*n+b,(j+1)*n+b,(j+1)*n+i],[(left,low),(right,low),(right,high),(left,high)])
        face([(len(rings)-1)*n+i for i in range(n)],cap_uv)
    def finish(self):
        mesh=bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.v,[],self.faces); mesh.update()
        mesh.materials.append(paint)
        if any(self.glass): mesh.materials.append(glow)
        uv=mesh.uv_layers.new(name='Painted faces')
        for p,coords,lit in zip(mesh.polygons,self.uv,self.glass):
            p.material_index=int(lit)
            for loop,co in zip(p.loop_indices,coords): uv.data[loop].uv=co
        bm=bmesh.new(); bm.from_mesh(mesh)
        bmesh.ops.recalc_face_normals(bm,faces=bm.faces[:])
        bmesh.ops.triangulate(bm,faces=bm.faces[:])
        bm.to_mesh(mesh); bm.free()
        obj=bpy.data.objects.new(self.name,mesh); bpy.context.collection.objects.link(obj)
        return obj

square=[(-1,-1),(1,-1),(1,1),(-1,1)]
def beam(s,path,width,depth,kind='wood',guide=None):
    points=list(map(V,path))
    main=(points[-1]-points[0]).normalized()
    g=V(guide) if guide else (V((0,0,1)) if abs(main.z)<.88 else V((0,1,0)))
    rings=[]
    for i,p in enumerate(points):
        tangent=(points[min(i+1,len(points)-1)]-points[max(i-1,0)]).normalized()
        a=tangent.cross(g).normalized(); b=tangent.cross(a).normalized()
        w=width[i] if isinstance(width,list) else width
        d=depth[i] if isinstance(depth,list) else depth
        rings.append([p+(u*w*a+v*d*b)*.5 for u,v in square])
    s.solid(rings,kind)

def prism(s,points,offset,kind,uv=None,variant=None):
    s.solid([points,[V(p)+V(offset) for p in points]],kind,uv,variant)
def rect(s,at,w,h,off,kind):
    prism(s,[at(-w/2,0),at(w/2,0),at(w/2,h),at(-w/2,h)],off,kind,[(0,0),(1,0),(1,1),(0,1)])
def lathe(s,path,radii,kind,n=12):
    s.solid([[(x+r*cos(a*2*pi/n),y+r*sin(a*2*pi/n),z) for a in range(n)] for (x,y,z),r in zip(path,radii)],kind)
def axis(z):
    return V((.12-.064*z+.055*sin(z*.94),.25+.039*z,z))
def radius(z):
    return 1.03+.16*max(0,1-z/3)+.11*max(0,(z-4.1)/2.6)
def surface(z,phi,r):
    return axis(z)+V((r*cos(phi),r*sin(phi),0))
def courses(s,z0,z1,rfun,count,kind,seed):
    # Adjacent wedge blocks share course height and follow the shaft's changing axis.
    step=2*pi/count
    angles=[step*(i+seed+rng.uniform(-.09,.09)) for i in range(count)]
    angles.append(angles[0]+2*pi)
    for i in range(count):
        a,b=angles[i]+.006,angles[i+1]-.006
        variation=rng.uniform(-.018,.027)
        rings=[]
        for z,inset in [(z0,.023),(z0+.036,0),(z1-.035,0),(z1,.024)]:
            rad=rfun(z)+variation-inset
            ring=[]
            for theta,depth in [(a,.25), (a,0),((a+b)*.5,0),(b,0),(b,.25)]:
                # Small course-wide tilt across neighbouring blocks.
                p=surface(z,theta,rad-depth)
                p.z+=.028*sin(2*theta+.34*z)+.019*cos(theta-.45*z)
                ring.append(p)
            rings.append(ring)
        s.solid(rings,kind,side_us=[.2,0,.5,1,.8,.2],side_vs=[0,.075,.925,1])

s=Section('01  •  Leaning fieldstone shaft')
# Recessed mortar behind the open joints.
levels=[0,2,4.2,6.35]
lathe(s,[axis(z) for z in levels],[radius(z)-.145 for z in levels],'dark',20)
z=0
for j,h in enumerate([.42,.54,.43,.58,.47,.52,.45,.57,.45,.49,.54,.46,.43]):
    courses(s,z,z+h-.012,radius,9 if j%3 else 10,'fieldstone',.46*(j%2)+.09*j)
    z+=h
base=z
courses(s,base-.17,base+.01,lambda z:1.21,12,'trimstone',.2)
courses(s,base-.015,base+.34,lambda z:1.29,11,'trimstone',.64)
s.finish()

s=Section('02  •  Bell gallery and arched openings')
floor=base+.32; crown=floor+1.12
lathe(s,[axis(floor-.02),axis(floor+.06)],[1.16,1.15],'wood',12)
# Six open arches, with independent jambs and voussoirs around the curved heads.
for k in range(6):
    a=2*pi*k/6-pi/2
    out=V((cos(a),sin(a),0)); right=V((-sin(a),cos(a),0))
    def arch(x,z,depth=0): return axis(z)+out*(.962+depth)+right*x
    def stonequad(points,kind): prism(s,[arch(x,z) for x,z in points],-out*.24,kind,[(0,0),(1,0),(1,1),(0,1)])
    half=.556; opening=.306
    for side in (-1,1):
        for j in range(2):
            lo=floor+j*.33; hi=lo+.329
            stonequad([(side*opening,lo),(side*half,lo),(side*half,hi),(side*(opening-.018*j),hi)],'fieldstone')
    spring=floor+.66
    for j in range(7):
        a0=pi*j/7+.006; a1=pi*(j+1)/7-.006
        def inner(t): return (opening*cos(t),spring+.30*sin(t))
        def outer(t):
            dx,dz=cos(t),sin(t)
            scale=min(half/max(.001,abs(dx)),(crown-spring)/max(.001,dz))
            return (dx*scale,spring+dz*scale)
        stonequad([inner(a0),inner(a1),outer(a1),outer(a0)],'trimstone' if j==3 else 'fieldstone')
lathe(s,[axis(crown-.025),axis(crown+.12)],[1.16,1.20],'wood')
bell=axis(floor+.25)
lathe(s,[bell+V((0,0,h)) for h in [0,.055,.12,.32,.49,.53]],[.32,.34,.26,.195,.16,.08],'copper',10)
lathe(s,[bell+V((0,0,-.08)),bell+V((0,0,.03))],[.068,.055],'iron',8)
beam(s,[bell+V((0,0,.45)),axis(crown)],.065,.07,'iron')
s.finish()

# An angled local frame for each cottage. Positive v points from the rear towards its door.
def wing(label,origin,direction,length,width,eave,rise):
    s=Section(label)
    front=V((*direction,0)).normalized(); side=V((-front.y,front.x,0)); origin=V((*origin,0))
    def P(u,v,h): return origin+side*u+front*v+V((0,0,h))
    def lean(v): return .09*(v/length)-.06
    def sag(v): return .25*((v/length)*2-1)**2-.11
    def roof(u,v):
        t=abs(u)/(width+.28)
        return eave+sag(v)+rise*(1-min(1.05,t))**2+.09*u
    # Plastered wall with staggered rubble plinth, quoins and bowed eave plates.
    for sign in (-1,1):
        def wall(v,z): return P(sign*width+lean(v)*z/eave,v,z)
        for j in range(5):
            a,b=length*j/5,length*(j+1)/5
            za,zb=roof(sign*width,a)-.095,roof(sign*width,b)-.095
            prism(s,[wall(a,0),wall(b,0),wall(b,zb),wall(a,za)],-sign*side*.17,'plaster',[(0,0),(1,0),(1,1),(0,1)])
        for row in range(2):
            seq=[0]+[v for v in [length*(i+(row%2)*.5)/4 for i in range(5)] if .04<v<length-.04]+[length]
            for a,b in zip(seq,seq[1:]):
                lo=row*.24-.07; hi=lo+.23+rng.uniform(-.012,.012)
                q=[wall(a+.012,lo),wall(b-.01,lo),wall(b-.015,hi),wall(a+.018,hi+.012)]
                prism(s,q,sign*side*.065,'trimstone',[(0,0),(1,0),(1,1),(0,1)])
        # A few battered-through patches of render reveal the older masonry.
        for v,z,w in [(length*.17,.58,.34),(length*.26,.74,.28),(length*.88,1.30,.26)]:
            outline=[(-.5,.025),(-.39,0),(.46,.005),(.5,.10),(.36,.15),(-.47,.14)]
            q=[wall(v+x*w,z+h)+sign*side*.01 for x,h in outline]
            prism(s,q,sign*side*.022,'fieldstone',[(x+.5,h/.15) for x,h in outline])
        beam(s,[wall(v,roof(sign*width,v)-.14) for v in [0,length*.27,length*.52,length*.78,length]],.17,.16)
        for v in [0,length]:
            beam(s,[wall(v,0),wall(v+.012,eave*.63),wall(v,eave+.06)],[.18,.13,.21],.17)
    for v,sg in [(0,-1),(length,1)]:
        tip=eave+rise+sag(v)
        sec=[(-width,0),(width,0)]+[(u+lean(v),roof(u,v)-.115) for u in [width,.75*width,.5*width,.25*width,0,-.25*width,-.5*width,-.75*width,-width]]
        prism(s,[P(u,v,z) for u,z in sec],-front*sg*.18,'plaster',[(u/(2*width)+.5,z/tip) for u,z in sec])
        beam(s,[P(-width,v+.045*sg,eave),P(0,v+.055*sg,eave-.035),P(width,v+.045*sg,eave+.08)],.20,.18)
        for u in [-.48,0,.48]:
            h=roof(u,v)-.08
            if h>eave+.18: beam(s,[P(u*.90,v+.06*sg,eave),P(u+.04,v+.06*sg,h)],.125,.11)
    # Thick individual slates shingle the concave pitches. Their UV lip is always downhill.
    for sign in (-1,1):
        span=width+.28
        # A continuous timber lining closes the irregular bevels between separate tiles.
        for j in range(5):
            for k in range(6):
                edges=[(j,k),(j+1,k),(j+1,k+1),(j,k+1)]
                lining=[]
                for col,row in edges:
                    u=sign*span*col/5
                    v=-.225+(length+.56)*row/6
                    lining.append(P(u+lean(v),v,roof(u,v)-.094))
                prism(s,lining,(0,0,-.045),'dark',[(0,0),(1,0),(1,1),(0,1)])
        for j in range(5):
            out=span*(1-j/5); inn=max(0,span*(1-(j+1)/5)-.08)
            vmin,vmax=-.24,length+.36
            n=math.ceil((vmax-vmin)/.55)
            cuts=[vmin]+[vmin+(vmax-vmin)*(i+.5*(j%2))/n for i in range(n+1) if .02<(i+.5*(j%2))/n<.98]+[vmax]
            for a,b in zip(cuts,cuts[1:]):
                a+=.005;b-=.006
                lip=out+rng.uniform(-.035,.035); split=rng.uniform(.035,.10)
                outline=[(lip-split,a),(lip,a+.045),(lip+.012,(a+b)*.5),(lip-.012,b-.035),(lip-.045,b),(inn,b),(inn,a)]
                coords=[P(sign*u+lean(v),v,roof(sign*u,v)+.042*j) for u,v in outline]
                prism(s,coords,(0,0,-.084),'slate',[((v-a)/(b-a),(lip-u)/max(.03,lip-inn)) for u,v in outline])
        for end in [-.23,length+.355]:
            rr=[]
            for u in [span,.64*span,.32*span,0]:
                rr.append(P(sign*u+lean(end),end,roof(sign*u,end)+.03+.13*(1-u/span)))
            beam(s,rr,[.17,.145,.16,.19],[.18,.16,.16,.19])
    # The ridge log turns up at the gables, with heavy iron cuffs.
    ridge=lambda v:P(lean(v),v,roof(0,v)+.22)
    beam(s,[ridge(v) for v in [-.45,0,length*.35,length*.66,length,length+.55]],[.34,.27,.25,.24,.31,.37],[.34,.29,.26,.26,.31,.41])
    for v in [-.30,length+.38]:
        beam(s,[ridge(v-.045),ridge(v+.045)],.37,.38,'iron')
    def opening(frame,w,h,door=False):
        at,normal=frame
        rect(s,at,w+.12,h+.08,normal*.04,'dark')
        def pt(x,z,off):return at(x,z)+normal*off
        if door:
            for j in range(5):
                x=-w*.5+j*w/5
                q=[pt(x+.008,0,.051),pt(x+w/5-.004,0,.051),pt((x+w/5-.004)*1.08,h,.051),pt((x+.008)*1.08,h-.012,.051)]
                prism(s,q,-normal*.035,'door',[(0,0),(1,0),(1,1),(0,1)])
            for z in [h*.22,h*.77]:
                beam(s,[pt(-w*.50,z,.085),pt(.05,z+.025,.085)],.061,.055,'iron')
            lathe(s,[pt(w*.29,h*.47,.11),pt(w*.29,h*.47+.086,.11)],[.055,.046],'copper',7)
        else:
            rect(s,lambda x,z:pt(x,z,.055),w-.06,h-.025,normal*.025,'glass')
            beam(s,[pt(-.012,0,.10),pt(.023,h,.10)],.04,.054)
            beam(s,[pt(-w/2,h*.60,.10),pt(w/2,h*.62,.10)],.048,.052)
        for sign in (-1,1):
            beam(s,[pt(sign*w*.52,0,.083),pt(sign*w*.55,h,.083)],[.10,.14],[.10,.13])
        for z,d in [(0,.12),(h,.16)]:
            beam(s,[pt(-w*.67,z,.09),pt(w*.67,z+.025,.09)],d,d,'trimstone' if z==0 else 'wood')
    widthdoor=.86 if width>1 else .68
    opening((lambda x,z:P(x,length+.025,z+.21),front),widthdoor,eave-.31,True)
    # Side windows leave warm lights visible between the two wings.
    for sign in [-1,1]:
        v=length*.55
        opening((lambda x,z:P(sign*(width+.042),v+x,z+.70),side*sign),.55,.76)
    # Three broad stone steps and slightly splayed cheek stones.
    for j in range(3):
        h=.07+.085*j
        p=[P(u,v,h) for u,v in [(-.64+.03*j,length+.97-j*.29),(.68-.03*j,length+.97-j*.29),(.64,length+.64-j*.29),(-.62,length+.64-j*.29)]]
        prism(s,p,(0,0,-h-.05),'trimstone',[(0,0),(1,0),(1,1),(0,1)])
    # Small amber transom high in the larger gable.
    if width>1:
        z=eave+.26
        for r,kind,off in [(.272,'wood',.0),(.195,'glass',.035),(.064,'copper',.065)]:
            points=[P(r*cos(i*pi/4),length+.087+off,z+r*sin(i*pi/4)) for i in range(8)]
            prism(s,points,front*.032,kind)
        # A forged hook and a four-pane honey lantern beside the taller entrance.
        center=P(-.72,length+.31,1.42)
        beam(s,[P(-.72,length+.04,1.63),P(-.72,length+.14,1.81),P(-.72,length+.30,1.80),center+V((0,0,.24))],.041,.046,'iron')
        def lantern_point(x,y,h): return center+side*x+front*y+V((0,0,h))
        def lantern_ring(w,h): return [lantern_point(x*w,y*w,h) for x,y in square]
        s.solid([lantern_ring(.067,-.17),lantern_ring(.101,.113)],'glass')
        s.solid([lantern_ring(.116,.115),lantern_ring(.12,.14),lantern_ring(.045,.215)],'copper')
        s.solid([lantern_ring(.044,-.22),lantern_ring(.082,-.165)],'iron')
        for x,y in square:
            beam(s,[lantern_point(.069*x,.069*y,-.17),lantern_point(.104*x,.104*y,.12)],.018,.018,'iron')
    s.finish()

wing('03  •  West cottage',(-.08,.42),(-.94,-.35),2.74,.90,1.76,1.08)
wing('04  •  East porch',(.13,.74),(.70,-.715),2.72,1.07,2.01,1.57)

s=Section('05  •  Corbelled oriel and candle windows')
def tower_window(angle,z,w,h,balcony=False):
    a=math.radians(angle); out=V((cos(a),sin(a),0)); right=V((-sin(a),cos(a),0))
    c=axis(z)+out*(radius(z)+(.275 if balcony else .045))
    def p(x,y,up):return c+right*x+out*y+V((0,0,up))
    if balcony:
        prism(s,[p(-w*.76,.06,-.07),p(w*.76,.06,-.07),p(w*.76,.06,h+.07),p(-w*.76,.06,h+.07)],-out*.57,'wood',[(0,0),(1,0),(1,1),(0,1)])
        for k in (-1,1):
            beam(s,[p(k*w*.56,-.44,-.69),p(k*w*.64,-.18,-.21),p(k*w*.64,.22,-.03)],[.18,.15,.20],[.19,.19,.24])
    def pane(w,h,y,kind):
        xy=[(-w*.5,0),(w*.5,0),(w*.5,h*.70),(w*.31,h*.91),(0,h),(-w*.31,h*.91),(-w*.5,h*.70)]
        prism(s,[p(x,y,u) for x,u in xy],out*.043,kind,[(x/w+.5,u/h) for x,u in xy])
    pane(w+.15,h+.12,.075,'wood'); pane(w,h,.127,'glass')
    for x in [-w*.53,w*.53]:
        beam(s,[p(x,.15,0),p(x*.99,.15,h*.76)],.084,.086,'trimstone')
    beam(s,[p(0,.177,0),p(.014,.177,h-.02)],.042,.05)
    beam(s,[p(-w/2,.177,h*.53),p(w/2,.177,h*.54)],.048,.05)
    beam(s,[p(-w*.72,.115,-.035),p(w*.72,.115,-.012)],.21,.13,'trimstone')
    if balcony:
        for sign in (-1,1):
            for j in range(3):
                outer=(w*.99)*(1-j/3); inner=max(0,(w*.99)*(1-(j+1)/3)-.03)
                for k in range(2):
                    def sh(u,v):return p(sign*u,v,h+.54-.65*u+.18*v*v+j*.025)
                    y0=-.54+k*.50;y1=y0+.495
                    prism(s,[sh(outer,y0),sh(outer+.015,y1),sh(inner,y1),sh(inner,y0)],(0,0,-.07),'slate',[(0,0),(1,0),(1,1),(0,1)])
        beam(s,[p(0,-.55,h+.68),p(0,.05,h+.60),p(0,.52,h+.70)],[.17,.14,.21],[.16,.14,.22])
tower_window(-104,4.91,.37,.75)
tower_window(-33,3.98,.60,.69,True)
tower_window(117,4.6,.38,.72)
s.finish()

s=Section('06  •  Swept slate cap and curled finial')
z0=crown+.045
c=axis(z0)
# As the taper turns downward its rings turn with it, leaving the hook open against the sky.
profile=[(0,0,1.64),(-.035,.25,1.48),(-.13,.58,1.22),(-.24,.94,.98),
         (-.30,1.34,.76),(-.31,1.76,.58),(-.23,2.16,.46),(-.04,2.47,.38),
         (.18,2.78,.30),(.38,3.04,.245),(.68,3.04,.205),(.98,2.94,.17),
         (1.095,2.68,.145),(1.14,2.40,.126),(1.015,2.245,.107),
         (.82,2.22,.082),(.735,2.34,.061),(.82,2.445,.029),(.887,2.411,.008)]
def cap(p,t,extra=0):
    i=min(len(profile)-2,max(0,math.floor(p))); f=p-i
    def knot(index):
        x,z,r=profile[index]
        l=profile[max(0,index-1)]; h=profile[min(len(profile)-1,index+1)]
        tx,tz=h[0]-l[0],h[1]-l[1]
        norm=math.hypot(tx,tz); tx/=norm;tz/=norm
        uneven=(.145*cos(t-.26)+.115*sin(2*t+.45))*max(0,1-index/5)
        return c+V((x+(r+extra)*tz*cos(t),(r+extra)*sin(t)*.95-.023*index,z-(r+extra)*tx*cos(t)+uneven))
    return knot(i).lerp(knot(i+1),f)
# Under-eave soffit and scalloped fascia.
s.solid([[cap(.0,i*2*pi/20,-.065)-V((0,0,.115)) for i in range(20)],
         [cap(.0,i*2*pi/20,.005) for i in range(20)]],'wood')
s.solid([[cap(j,i*2*pi/20,-min(.038,profile[j][2]*.12)) for i in range(20)] for j in range(len(profile))],'dark')
for j,(lo,hi,n) in enumerate([(0,1.56,19),(1.25,2.72,16),(2.43,3.86,14),(3.55,5,12),(4.68,6.14,10),
                                 (5.84,7.36,9),(7.02,8.52,8),(8.2,9.68,7),(9.4,10.76,7),
                                 (10.49,11.86,7),(11.62,13,6),(12.79,14.18,6),(13.99,15.38,6),
                                 (15.22,16.56,5),(16.44,17.63,5),(17.52,18,5)]):
    delta=2*pi/n
    for i in range(n):
        a=(i+.47*(j%2))*delta; b=a+delta*.99
        lip=lo+rng.uniform(-.07,.08)*(1 if j<9 else .3)
        lip=max(-.05,lip)
        outline=[(a,lip+.095),(a+.11*delta,lip+.014),((a+b)*.5,lip-.035),(b-.10*delta,lip+.025),(b,lip+.098),(b,hi),((a+b)*.5,hi+.018),(a,hi)]
        thick=min(.075,profile[min(int(lo),len(profile)-1)][2]*.16)
        # Each course stands proud at its free lip and slips below the next.
        rings=[[cap(v,t,thick*(1-(v-lo)/(hi-lo))*.91-off) for t,v in outline] for off in [thick,0]]
        s.solid(rings,'slate',[((t-a)/(b-a),max(0,min(1,(v-lip)/(hi-lip)))) for t,v in outline])
# Exposed bracket tails under the wide brim.
for i in range(12):
    a=i*2*pi/12
    beam(s,[surface(crown-.24,a,1.02),surface(crown-.12,a,1.22),cap(0,a,-.11)-V((0,0,.10))],[.11,.145,.16],[.14,.16,.17])
s.finish()

s=Section('07  •  Wayside moon sign')
# A small hammered crescent hangs beside the steps.
foot=V((2.99,-1.89,-.035))
def pole(x,y,z):return foot+V((x,y,z))
beam(s,[pole(0,0,0),pole(-.07,.02,.74),pole(-.13,0,1.36)],[.15,.105,.13],[.16,.12,.15])
beam(s,[pole(-.22,0,1.17),pole(.11,0,1.21),pole(.47,0,1.17)],[.13,.10,.12],.11)
beam(s,[pole(-.06,0,.89),pole(.20,0,1.19)],.074,.08)
for x in [.12,.34]:
    beam(s,[pole(x,0,1.16),pole(x,0,.99)],.028,.027,'iron')
outline=[(-.03,.96),(.48,.99),(.51,.68),(.24,.57),(-.045,.69)]
prism(s,[pole(x,0,z) for x,z in outline],(0,-.065,0),'wood',[(z-.5,x+.1) for x,z in outline])
# Form the crescent with a strip of convex facets to retain the cutout on import.
for j in range(10):
    def moon(i,inside):
        angle=math.radians(65+230*i/10)
        inset=(sin(pi*i/10)*.075 if inside else 0)
        return pole(.23+.139*cos(angle)+inset,-.071,.803+.139*sin(angle))
    if j in (0,9):
        pts=[moon(j,False),moon(j+1,False),moon(j+1 if j==0 else j,True)]
    else: pts=[moon(j,False),moon(j+1,False),moon(j+1,True),moon(j,True)]
    prism(s,pts,(0,-.013,0),'copper')
s.finish()

# The authored front faces -Y in Blender. It faces +Z in the imported Unity model.
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type=='VIEW_3D':
            view=area.spaces.active
            view.region_3d.view_rotation=V((-.17,1,-.38)).to_track_quat('-Z','Y')
            view.region_3d.view_distance=19
            view.region_3d.view_location=(0,0,5.25)
            view.region_3d.view_perspective='ORTHO'
            view.overlay.show_overlays=False
            view.shading.color_type='TEXTURE'
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(source/'Crooked Tower.blend'))
bpy.ops.export_scene.fbx(filepath=str(assets/'Crooked Tower.fbx'),object_types={'MESH'},
    axis_forward='-Z',axis_up='Y',apply_unit_scale=True,bake_anim=False,add_leaf_bones=False,path_mode='STRIP')


