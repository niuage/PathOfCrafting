"""Build Briarwatch with Blender. Run paint.py first with Pillow installed."""
from pathlib import Path
import math
import random
import sys

import bpy
import bmesh
from mathutils import Vector


SOURCE = Path(__file__).resolve().parent
sys.path.insert(0,str(SOURCE))
sys.dont_write_bytecode=True
from stonework import ATLAS_SIZE, PANELS, PIXELS_PER_METRE, BED_ORIGIN, BED_TILE
ASSETS = SOURCE.parents[1] / "Assets/Hollow/Briarwatch"
R = random.Random(7310)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
materials = []
for name in ("Weathered ashlar", "Hewn limestone"):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    shader = mat.node_tree.nodes.get("Principled BSDF")
    shader.inputs["Roughness"].default_value = .95
    shader.inputs["Specular IOR Level"].default_value = .18
    tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
    tex.image = bpy.data.images.load(str(ASSETS/(name+".png")))
    tex.image.pack()
    tex.interpolation = 'Closest'
    mat.node_tree.links.new(tex.outputs["Color"],shader.inputs["Base Color"])
    mat.node_tree.nodes.active = tex
    materials.append(mat)


class Wall:
    def __init__(self, name, start, end, thickness=.82, keep=False, mitres=(0,0)):
        self.name=name
        self.origin=Vector((*start,0))
        along=Vector((*end,0))-self.origin
        self.length=along.length
        self.u=along.normalized()
        self.v=Vector((-self.u.y,self.u.x,0))
        self.half=thickness/2
        self.keep=keep
        self.mitres=mitres
        self.verts,self.faces,self.uvs,self.slots=[],[],[],[]
        self.phase=R.randrange(512)/512

    def point(self,p):
        x,y,z=p
        # Return the two wall skins to a shared 45-degree joint at tower corners.
        l=self.length
        x += y*(self.mitres[0]*max(0,1-abs(x)/.91)
                -self.mitres[1]*max(0,1-abs(l-x)/.91))
        pt=self.origin+self.u*x+self.v*y+Vector((0,0,z))
        if self.keep:
            pt.x-=z*.069
            pt.y+=z*.018
        return tuple(pt)

    def face(self,points,swatch=None,frame=None,bed=None):
        pts=[Vector(p) for p in points]
        # Strip boundaries can converge at a lancet tip or tapered fracture.
        pts=[p for i,p in enumerate(pts) if (p-pts[i-1]).length>1e-6]
        if len(pts)<3: return
        normal=(pts[1]-pts[0]).cross(pts[-1]-pts[0])
        if normal.length<1e-7: return
        n=max(range(3),key=lambda j:abs(normal[j]))
        if n==1: coords=[(p.x,p.z) for p in pts]
        elif n==0: coords=[(p.y,p.z) for p in pts]
        else: coords=[(p.x,p.y) for p in pts]
        if bed is not None:
            tile,cx,cy=bed
            u=BED_ORIGIN[0]+(tile%4+.5)*BED_TILE
            v=BED_ORIGIN[1]+(tile//4+.5)*BED_TILE
            uv=[((u+(p.x-cx)*PIXELS_PER_METRE)/ATLAS_SIZE,
                 (v+(p.y-cy)*PIXELS_PER_METRE)/ATLAS_SIZE) for p in pts]
        elif swatch is None:
            start=self.phase*(14-self.length)+1
            ox,oy=(start*PIXELS_PER_METRE,0)
            if n==1 and self.name in PANELS:
                ox,oy,*_=PANELS[self.name]
            uv=[((ox+x*PIXELS_PER_METRE)/ATLAS_SIZE,(oy+z*PIXELS_PER_METRE)/ATLAS_SIZE) for x,z in coords]
        else:
            if frame is not None and n==1:
                c,s=frame
                coords=[(x*c+z*s,-x*s+z*c) for x,z in coords]
            mx=sum(p[0] for p in coords)/len(coords)
            my=sum(p[1] for p in coords)/len(coords)
            # Keep each piece within its paint swatch, including the chamfer.
            span=max(max(abs(x-mx),abs(y-my)) for x,y in coords)
            scale=min(32,29/max(span,.01))
            uv=[((64*(swatch%4)+32+(x-mx)*scale)/256,
                 (64*(3-swatch//4)+32+(y-my)*scale)/256) for x,y in coords]
        i=len(self.verts)
        self.verts.extend(self.point(p) for p in pts)
        self.faces.append(tuple(range(i,i+len(pts))))
        self.uvs.append(uv)
        self.slots.append(int(swatch is not None))

    def stone(self,outline,front,back,swatch=None,edge=.035,frame=None,setback=0):
        """A dressed block with a hewn bevel on both exposed lips."""
        if swatch is None: swatch=R.randrange(10)
        if sum(x*z2-x2*z for (x,z),(x2,z2) in zip(outline,outline[1:]+outline[:1]))<0:
            outline=list(reversed(outline))
        cx=sum(x for x,z in outline)/len(outline)
        cz=sum(z for x,z in outline)/len(outline)
        wx=max(abs(x-cx) for x,z in outline)
        wz=max(abs(z-cz) for x,z in outline)
        edge=min(edge,(back-front)*.24,wx*.32,wz*.32)
        rings=[]
        for depth,inset in [(front,edge),(front+edge,0),(back-edge,0),(back,edge)]:
            ring=[(x+(cx-x)*inset/wx,depth,z+(cz-z)*inset/wz) for x,z in outline]
            if setback:
                low=min(z for x,z in outline)
                height=max(z for x,z in outline)-low
                rake=setback*(back-depth)/(back-front)
                ring=[(x,y+rake*(z-low)/height,z) for x,y,z in ring]
            rings.append(ring)
        self.face(rings[0],swatch,frame)
        self.face(rings[-1][::-1],swatch,frame)
        for a,b in zip(rings,rings[1:]):
            for i in range(len(a)):
                j=(i+1)%len(a)
                self.face([a[i],b[i],b[j],a[j]],swatch,frame)

    def block(self,a,b,lo,hi,front,back,swatch=None,chip=.065,setback=0):
        c=min(chip,(hi-lo)*.31,(b-a)*.22)
        cut=[c*R.uniform(.15,1.35) for _ in range(4)]
        p=[(a+cut[0],lo),(b-cut[1],lo),(b,lo+cut[1]),(b,hi-cut[2]),
           (b-cut[2],hi),(a+cut[3],hi),(a,hi-cut[3]),(a,lo+cut[0])]
        self.stone(p,front,back,swatch,setback=setback)

    def finish(self):
        mesh=bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts,[],self.faces)
        mesh.update()
        for mat in materials: mesh.materials.append(mat)
        uv=mesh.uv_layers.new(name="Stonework")
        for poly,coords,slot in zip(mesh.polygons,self.uvs,self.slots):
            poly.material_index=slot
            for idx,xy in zip(poly.loop_indices,coords): uv.data[idx].uv=xy
        obj=bpy.data.objects.new(self.name,mesh)
        scene.collection.objects.link(obj)
        # Weld adjoining polygon corners while preserving split UVs.
        bm=bmesh.new()
        bm.from_mesh(mesh)
        bmesh.ops.remove_doubles(bm,verts=bm.verts,dist=.00004)
        if self.keep or self.name.startswith("North watch •"):
            # All four walls share the tower's axis, including its existing lean.
            # Scale only in plan so each masonry course stays at its original height.
            cx,cy,height=(-6.2,4.4,10.22) if self.keep else (7.3,5.34,6.78)
            lean_x,lean_y=(-.069,.018) if self.keep else (0,0)
            base_scale,top_scale=.84,1.20
            for vert in bm.verts:
                x,y,z=vert.co
                scale=base_scale+(top_scale-base_scale)*z/height
                axis_x,axis_y=cx+lean_x*z,cy+lean_y*z
                vert.co=(axis_x+(x-axis_x)*scale,axis_y+(y-axis_y)*scale,z)
            bm.normal_update()
        bm.to_mesh(mesh)
        bm.free()
        mesh.update()


def arch(cx,bottom,spring,r,rise):
    # Two circular shoulders meet at a pointed crown, giving a real open reveal.
    arc=[]
    for i in range(13):
        t=i/12
        angle=t*math.pi/3
        arc.append((cx-r+(1-math.cos(angle))*2*r,spring+math.sin(angle)*rise/.8660254))
    arc += [(2*cx-x,z) for x,z in reversed(arc[:-1])]
    return (cx,bottom,spring,r,rise,arc)


def height_at(line,x):
    for (a,za),(b,zb) in zip(line,line[1:]):
        if a-1e-6<=x<=b+1e-6: return za+(zb-za)*(x-a)/(b-a)
    raise ValueError((x,line))


def shell(w,segments,openings):
    h=w.half
    def frontback(a,b,low,high):
        poly=[(a,-h,low[0]),(b,-h,low[1]),(b,-h,high[1]),(a,-h,high[0])]
        w.face(poly)
        w.face([(x,h,z) for x,y,z in reversed(poly)])
    def skin(a,za,b,zb):
        w.face([(a,-h,za),(a,h,za),(b,h,zb),(b,-h,zb)])
    for i,(a,b,za,zb) in enumerate(segments):
        line=[(a,za),(b,zb)]
        cuts=sorted({a,b}|{round(x,8) for *_,arc in openings for x,z in arc if a<x<b})
        for l,r in zip(cuts,cuts[1:]):
            if r-l<.00001: continue
            low=(0,0)
            for cx,bottom,spr,rad,rise,curve in sorted(openings,key=lambda o:o[1]):
                if cx-rad<(l+r)/2<cx+rad:
                    frontback(l,r,low,(bottom,bottom))
                    low=height_at(curve,l),height_at(curve,r)
            frontback(l,r,low,(height_at(line,l),height_at(line,r)))
        skin(b,zb,a,za)
        if i and abs(za-segments[i-1][3])>.001: skin(a,za,a,segments[i-1][3])
        if i==0: skin(a,za,a,0)
        if i==len(segments)-1: skin(b,0,b,zb)
        # Omit the underside of ground-level doorways.
        for l,r in zip(cuts,cuts[1:]):
            if not any(o[1]==0 and o[0]-o[3]<(l+r)/2<o[0]+o[3] for o in openings): skin(l,0,r,0)
    for cx,bottom,spr,rad,rise,curve in openings:
        outline=[(cx-rad,bottom),*curve,(cx+rad,bottom)]
        if bottom>0:outline.append(outline[0])
        for (x,z),(xx,zz) in zip(outline,outline[1:]): skin(x,z,xx,zz)


def dress_arch(w,o,width,monument=False):
    cx,bottom,spr,r,rise,curve=o
    h=w.half
    outer=arch(cx,bottom,spr,r+width,rise+width*1.25)[-1]
    stride=2 if monument else 3
    for i in range(0,24,stride):
        j=i+stride
        inner=curve[i:j+1]
        ext=outer[i:j+1]
        cx1=(inner[0][0]+inner[-1][0])*.5
        def part(points):
            return [(x+(cx1-x)*.025,z) for x,z in points]
        p=part(inner+list(reversed(ext)))
        v=Vector((inner[-1][0]-inner[0][0],inner[-1][1]-inner[0][1])).normalized()
        w.stone(p,-h-R.uniform(.13,.21),h+.092,edge=.026,frame=v)
    for sign in (-1,1):
        count=max(1,round((spr-bottom)/(.47 if monument else .39)))
        for j in range(count):
            lo=bottom+(spr-bottom)*j/count
            hi=bottom+(spr-bottom)*(j+1)/count
            a,b=sorted([cx+sign*r,cx+sign*(r+width*(1.12 if j%2==0 else .95))])
            w.block(a,b,lo+.012,hi-.008,-h-R.uniform(.09,.16),h+.09)
        a,b=sorted([cx+sign*(r-.04),cx+sign*(r+width+.11)])
        w.block(a,b,spr-.14,spr+.035,-h-.22,h+.14,2)
    if bottom>.2:
        w.block(cx-r-width-.09,cx+r+width+.09,bottom-.18,bottom+.025,-h-.22,h+.13,3)
    if monument:
        # A second, narrower hood mould follows the gate into two worn stops.
        out2=arch(cx,bottom,spr,r+width+.116,rise+width*1.25+.13)[-1]
        for i in range(0,24,3):
            w.stone(outer[i:i+4]+out2[i:i+4][::-1],-h-.115,-h+.055,4,edge=.025)


def band(w,a,b,z,depth=.17,height=.19):
    count=max(1,round((b-a)/1.12))
    for i in range(count):
        l=a+(b-a)*i/count+.009
        r=a+(b-a)*(i+1)/count-.009
        w.block(l,r,z,z+height,-w.half-depth,-w.half+.11,chip=.042)


def buttress(w,x,top,width=.62):
    h=w.half
    n=math.ceil(top/.70)
    for i in range(n):
        lo=top*i/n
        hi=top*(i+1)/n
        # Broad foundation stones step back to the slimmer upright shaft.
        width0=width*(1-.32*i/n)*([1.48,1.19][i] if i<2 else 1)
        extent=.78*(1-.59*i/n)+(.22 if i==0 else 0)
        w.block(x-width0/2,x+width0/2,lo+.006,hi-.006,-h-extent,-h+.13,
                R.choice([5,6,8,9,10,11]),chip=.069,setback=.15 if i==0 else 0)
        if i in {n//2,n-1}:
            # Slope the water table back towards the vertical shaft.
            a=x-width0*.58
            b=x+width0*.58
            p=[(a,hi-.13),(b,hi-.13),(b,hi+.04),(a,hi+.04)]
            first=len(w.verts)
            front=-h-extent-.065
            w.stone(p,front,-h+.09,2)
            for idx in range(first,len(w.verts)):
                pt=Vector(w.verts[idx])
                depth=(pt-w.origin).dot(w.v)
                pt.z+=.28*max(0,min(1,(depth-front)/(extent+.155)))
                w.verts[idx]=tuple(pt)


def crest_stone(w,a,b,front,back,seat,top,rng):
    # A bedded block. The outside face continues the exact UV projection of
    # the wall beneath it. The upper face has a level bed and one broken arris.
    cx,cy=(a+b)/2,(front+back)/2
    corners=[(a,front),(b,front),(b,back),(a,back)]
    damaged=rng.randrange(4)
    footprint=[]
    for i,(x,y) in enumerate(corners):
        cut=rng.uniform(.07,.24) if i==damaged else rng.uniform(.006,.033)
        for neighbor in (corners[i-1],corners[(i+1)%4]):
            dx,dy=neighbor[0]-x,neighbor[1]-y
            length=math.hypot(dx,dy)
            t=min(.35,cut*rng.uniform(.62,1.1)/length)
            footprint.append((x+t*dx,y+t*dy))
    tile=(rng.randrange(16),cx,cy)
    lip=rng.uniform(.012,.025)
    bottom=[(x,y,seat) for x,y in footprint]
    edge=[(x,y,top-lip) for x,y in footprint]
    bed=[(x+(cx-x)*lip/(cx-a),y+(cy-y)*lip/(cy-front),top) for x,y in footprint]
    for i in range(len(bed)):
        j=(i+1)%len(bed)
        w.face([bottom[i],bottom[j],edge[j],edge[i]])
        w.face([edge[i],edge[j],bed[j],bed[i]],bed=tile)
    w.face(bed,bed=tile)


def crest_course(w,a,b,seat,top,rng):
    # Most surviving blocks tie the full wall thickness together. In a few
    # stretches two narrower leaves survive to different heights.
    h=w.half
    n=max(1,math.ceil((b-a)/1.30))
    cuts=[a]+[a+(b-a)*(j+rng.uniform(-.16,.16))/n for j in range(1,n)]+[b]
    for left,right in zip(cuts,cuts[1:]):
        x,y=left+.007,right-.007
        f=-h+rng.uniform(-.014,.012)
        k=h+rng.uniform(-.014,.012)
        z=top+rng.uniform(-.022,.018)
        if rng.random()<.23:
            joint=rng.uniform(-.26,.26)*h
            loss=min((z-seat)*.57,rng.uniform(.09,.22))
            missing_front=rng.choice([True,False])
            crest_stone(w,x,y,f,joint-.008,seat,z-(loss if missing_front else 0),rng)
            crest_stone(w,x,y,joint+.008,k,seat,z-(0 if missing_front else loss),rng)
        else:
            crest_stone(w,x,y,f,k,seat,z,rng)


def crown(w,a,b,z,positions):
    band(w,a,b,z-.31,.20,.21)
    for i,x in enumerate(positions):
        w.block(x-.18,x+.18,z-.68,z-.30,-w.half-.14,-w.half+.07,9)
        if i==len(positions)-1 and len(positions)>1:
            w.stone([(x-.46,z-.02),(x+.46,z-.02),(x+.45,z+.21),
                     (x+.18,z+.29),(x+.08,z+.45),(x-.14,z+.46),
                     (x-.24,z+.64),(x-.46,z+.68)],-w.half-.07,w.half+.07,9,.033)
        else:
            w.block(x-.48,x+.48,z-.01,z+.72,-w.half-.08,w.half+.08,swatch=R.choice([4,5,8,10]))
            w.block(x-.52,x+.52,z+.70,z+.87,-w.half-.13,w.half+.12,chip=.08)


def build(name,start,end,profile,openings=(),keep=False,corners=(0,0),thick=.82):
    w=Wall(name,start,end,thick,keep,corners)
    assert abs(profile[-1][0]-w.length)<.02,(name,w.length)
    segments=[]
    courses=[]
    a=0
    for b,lo,hi in profile:
        # Place the surviving face in the nearest masonry course. At an intact
        # parapet retain the bearing height under the existing merlons.
        level=(lo+hi)*.5
        top=level+.13 if abs(lo-hi)<.065 else max(.31,round((level+.17)*2)*.5)
        seat=max(.045,top-.40)
        segments.append((a,b,seat,seat))
        courses.append((a,b,seat,top))
        a=b
    ops=[arch(*o[:5]) for o in openings]
    rough_openings=[arch(cx,max(0,bot-.06),spring,r+.072,rise+.079)
                    for cx,bot,spring,r,rise,_ in ops]
    shell(w,segments,rough_openings)
    for op,o in zip(ops,openings):dress_arch(w,op,o[5],len(o)>6)
    rng=random.Random(name)
    for a,b,seat,top in courses:
        crest_course(w,a,b,seat,top,rng)
    return w


def quoins(w,side,height):
    n=int(height/.53)
    for i in range(n):
        if i%5==2:continue
        edge=.03 if side==0 else w.length-.03
        length=(.74 if i%2==0 else .50)*R.uniform(.86,1.07)
        lo=i*.53+.02
        hi=(i+1)*.53-.012
        projection=.095
        setback=0
        if w.keep:
            if i==0:
                length+=.81
                projection=.51
                setback=.17
            elif i==1:
                length+=.59
                hi+=.49
                projection=.34
                setback=.13
            elif i%5==1:
                # A single tall bond stone occupies the vacant course above.
                length+=.36
                hi+=.44
                projection=.20
        a,b=sorted([edge,edge+length*(1 if side==0 else -1)])
        w.block(a,b,lo,hi,-w.half-projection,-w.half+.045,
                R.choice([3,5,6,8,9,10,11]),setback=setback)


def tracery(w,c,b,s,r,rise):
    # Two little lancet heads support a pierced stone roundel in the large light.
    f=-w.half-.045
    d=f+.25
    w.block(c-.085,c+.085,b,s+.04,f,d,1,chip=.02)
    for sign in (-1,1):
        mid=c+sign*r*.5
        inner=arch(mid,b,s,r*.5-.07,.60)[-1]
        outer=arch(mid,b,s,r*.5+.035,.72)[-1]
        for i in range(0,24,6):
            w.stone(inner[i:i+7]+outer[i:i+7][::-1],f,d,1,.015)
    z=s+.83
    for i in range(16):
        t0=2*math.pi*i/16
        t1=2*math.pi*(i+1)/16
        def pt(t,rad):return (c+math.cos(t)*rad,z+math.sin(t)*rad)
        w.stone([pt(t0,.19),pt(t1,.19),pt(t1,.278),pt(t0,.278)],f,d,1,.008)


# The upper storey of the western keep lists out above its much older base.
w=build("West keep • hall front",(-9,1.6),(-3.4,1.6),
        [(3.96,9.20,9.20),(4.52,8.94,8.79),(5.6,8.48,8.4)],
        [(2.78,0,1.39,.72,.84,.27),(2.80,5.27,6.76,1.03,1.32,.27)],True,(1,1),1.12)
tracery(w,2.8,5.27,6.76,1.03,1.32)
quoins(w,0,9.1);quoins(w,1,8.4)
band(w,0,5.6,3.54,.20,.23)
crown(w,0,3.96,9.29,[.60,2.1,3.57])
buttress(w,.97,3.44,.68)
w.finish()
w=build("West keep • torn east return",(-3.4,1.6),(-3.4,7.2),
        [(1.26,8.43,8.45),(1.8,7.72,7.51),(2.32,6.98,6.71),(3.10,5.93,5.54),
         (3.83,5.13,5.04),(4.45,5.76,6.05),(5.0,6.85,7.16),(5.6,7.62,7.86)],
        [(1.43,4.52,5.50,.34,.49,.15),(3.5,1.07,2.0,.29,.45,.13)],True,(1,1),1.12)
quoins(w,0,8.35);quoins(w,1,7.6);band(w,0,5.6,3.54);w.finish()
w=build("West keep • north parapet",(-3.4,7.2),(-9,7.2),
        [(1.3,7.87,7.9),(1.94,8.42,8.45),(2.62,8.87,8.89),(5.6,9.26,9.26)],
        [(3.46,5.52,6.64,.53,.76,.21)],True,(1,1),1.12)
quoins(w,0,7.86);quoins(w,1,9.22);crown(w,2.62,5.6,9.35,[3.2,4.78]);w.finish()
w=build("West keep • outer face",(-9,7.2),(-9,1.6),
        [(5.6,9.24,9.2)],
        [(2.09,2.14,3.15,.33,.52,.16),(3.46,5.73,6.90,.47,.68,.18)],True,(1,1),1.12)
quoins(w,0,9.22);quoins(w,1,9.2)
crown(w,0,5.6,9.33,[.64,2.22,3.8,5.1])
band(w,0,5.6,3.54);w.finish()

# Curtain walls break down in discrete courses, with inclined fracture faces between them.
w=build("North curtain",(-3.4,6.99),(5.55,6.99),
        [(.88,4.98,4.94),(1.47,4.5,4.4),(2.08,3.90,3.75),(2.81,3.31,3.24),
         (3.46,2.75,2.55),(4.18,2.36,2.16),(4.93,2.84,3.12),(5.54,3.72,3.77),
         (6.14,4.23,4.39),(8.95,4.66,4.68)],[(7.24,2.12,3.16,.33,.47,.17)])
buttress(w,1.1,3.30);crown(w,6.14,8.95,4.75,[6.65,8.12]);w.finish()
w=build("North watch • inward arch",(5.55,3.68),(9.05,3.68),[(.85,4.62,4.72),(1.4,5.27,5.4),(3.5,5.84,5.78)],
        [(1.79,0,1.53,.81,.95,.25)],corners=(1,1))
quoins(w,1,5.8);crown(w,1.4,3.5,5.91,[1.95,3.05]);w.finish()
w=build("North watch • east face",(9.05,3.68),(9.05,7.0),[(1.56,5.78,5.76),(2.28,5.27,5.1),(3.32,4.76,4.73)],
        [(1.2,2.38,3.27,.28,.40,.16)],corners=(1,1))
quoins(w,1,4.72);quoins(w,0,5.76);w.finish()
w=build("North watch • back wall",(9.05,7),(5.55,7),[(1.0,4.73,4.68),(1.68,4.25,4.04),(2.47,3.67,3.45),(3.5,3.01,2.8)],corners=(1,1));w.finish()
w=build("North watch • broken cheek",(5.55,7),(5.55,3.68),[(.84,2.80,2.85),(1.65,3.12,3.27),(2.40,3.74,3.90),(3.32,4.53,4.63)],corners=(1,1));w.finish()

w=build("East curtain • northern stump",(9.05,-1.62),(9.05,3.68),
        [(.67,.54,.79),(1.42,1.13,1.25),(2.21,1.64,1.74),(2.96,2.17,2.26),(3.62,2.82,2.98),(5.3,3.57,3.63)])
buttress(w,4.06,2.75);w.finish()
w=build("East curtain • south return",(9.05,-5.95),(9.05,-3.04),[(.95,3.98,3.87),(1.50,3.25,2.98),(2.05,2.39,2.13),(2.91,1.23,.94)],corners=(1,0));w.finish()
w=build("West breach • curtain foot",(-8.99,1.60),(-8.99,-5.81),
        [(1.35,4.57,4.48),(2.02,3.93,3.65),(2.72,3.16,2.88),(3.43,2.44,2.25),
         (4.11,1.79,1.68),(5.17,1.18,.92),(6.13,.53,.45),(7.41,.33,.28)])
buttress(w,1.26,3.01);w.finish()
w=build("Forewall • broken sill",(-8.99,-5.81),(-5.4,-5.81),[(.88,1.53,1.41),(1.64,1.15,.97),(2.49,.62,.54),(3.59,.32,.27)],thick=.68)
buttress(w,.55,1.25);w.finish()
w=build("Forewall • fractured approach",(-2.04,-5.95),(1.1,-5.95),[(.87,.52,.70),(1.52,1.11,1.26),(2.36,1.68,1.93),(3.14,2.49,2.71)],thick=.68);w.finish()

# Gatehouse with stepped shoulders, a moulded portal and the weathered moon escutcheon.
w=build("Moon gate",(1.10,-5.95),(9.05,-5.95),
        [(.75,3.13,3.20),(1.31,3.84,3.98),(1.92,4.81,4.92),(2.48,5.40,5.46),
         (5.64,5.94,5.94),(6.27,5.60,5.47),(6.91,4.92,4.81),(7.95,4.08,3.98)],
        [(3.97,0,1.99,1.46,1.65,.45,True),(6.84,1.90,2.73,.26,.38,.14)],corners=(0,1),thick=1.13)
buttress(w,1.73,4.20,.85);buttress(w,6.08,4.48,.85)
crown(w,2.48,5.64,6.02,[2.97,4.99])
quoins(w,1,3.98)
c=3.97
w.stone([(c-.105,3.54),(c+.105,3.54),(c+.22,4.27),(c,4.39),(c-.22,4.27)],-.81,-.52,2,.027)
shield=[(c-.48,5.34),(c-.31,5.30),(c,5.43),(c+.32,5.30),(c+.48,5.34),
        (c+.41,4.82),(c+.22,4.56),(c,4.41),(c-.27,4.59),(c-.42,4.86)]
w.stone(shield,-.80,-.53,9,.06)
# The crescent is carved in shallow relief, continuous across its strip segments.
for i in range(14):
    def moon(j,inset):
        t=math.radians(56+245*j/14)
        return (c+.23*math.cos(t)+(.112*math.sin(math.pi*j/14) if inset else 0),4.97+.245*math.sin(t))
    p=[moon(i,False),moon(i+1,False)]
    if i+1<14:p.append(moon(i+1,True))
    if i>0:p.append(moon(i,True))
    w.stone(p,-.843,-.783,2,.005)
w.stone([(c+.18,5.20),(c+.23,5.12),(c+.18,5.04),(c+.13,5.12)],-.849,-.786,2,.006)
w.finish()

# Detached stones sit only where the two curtain walls have collapsed.
for k,(x,y,angle,n) in enumerate([(-4.92,-5.68,19,3),(-3.30,-6.14,-26,2),(-7.93,-3.12,38,2),
                                  (8.80,-2.36,-23,3),(8.11,-1.86,22,2),(-2.28,5.94,-19,2)]):
    ang=math.radians(angle)
    w=Wall("Fallen masonry %02d"%(k+1),(x,y),(x+math.cos(ang),y+math.sin(ang)))
    for j in range(n):
        a=j*.54-.3;z=0 if j<2 else .26
        w.stone([(a,z),(a+.56,z+.02),(a+.73,z+.18),(a+.60,z+.37),(a+.15,z+.41),(a-.07,z+.21)],
                -.25+.10*j,.27+.13*j,R.randrange(6,16),.055)
    w.finish()

# Save a clean studio-ready model and export just its masonry.
models=list(scene.objects)
direction=Vector((15,-33,21)).normalized()
def fitted_view(view,aspect):
    q=(-view).to_track_quat('-Z','Y')
    local=[q.inverted() @ v.co for obj in models for v in obj.data.vertices]
    bounds=[(min(p[i] for p in local),max(p[i] for p in local)) for i in range(3)]
    focus=q @ Vector([(lo+hi)/2 for lo,hi in bounds])
    scale=max(bounds[0][1]-bounds[0][0],(bounds[1][1]-bounds[1][0])*aspect)*1.12
    return focus,scale
target,overview_scale=fitted_view(direction,1.42)
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type=='VIEW_3D':
            space=area.spaces.active
            space.region_3d.view_rotation=(-direction).to_track_quat('-Z','Y')
            space.region_3d.view_location=target
            space.region_3d.view_distance=31
            space.region_3d.view_perspective='ORTHO'
            space.overlay.show_overlays=False
            space.shading.color_type='TEXTURE'
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(SOURCE/"Briarwatch.blend"),compress=True)
bpy.ops.export_scene.fbx(filepath=str(ASSETS/"Briarwatch.fbx"),object_types={'MESH'},
                        axis_forward='-Z',axis_up='Y',apply_unit_scale=True,bake_anim=False,path_mode='STRIP')

# Preview rig stays outside both model deliverables.
scene.render.engine='CYCLES'
scene.cycles.samples=24
scene.cycles.use_denoising=True
scene.render.film_transparent=True
scene.world=bpy.data.worlds.new("Overcast")
scene.world.use_nodes=True
scene.world.node_tree.nodes['Background'].inputs[0].default_value=(.51,.52,.66,1)
scene.world.node_tree.nodes['Background'].inputs[1].default_value=.56
def light(name,location,power,color,size):
    data=bpy.data.lights.new(name,'AREA');data.energy=power;data.color=color;data.shape='DISK';data.size=size
    obj=bpy.data.objects.new(name,data);scene.collection.objects.link(obj);obj.location=location
    obj.rotation_euler=(Vector((0,0,3))-obj.location).to_track_quat('-Z','Y').to_euler()
light("West sun",(-12,-13,23),8700,(1,.85,.70),8)
light("Blue hour",(10,9,17),5900,(.72,.80,1),9)
cam=bpy.data.cameras.new("Study")
ob=bpy.data.objects.new("Study",cam);scene.collection.objects.link(ob);scene.camera=ob
scene.view_settings.view_transform='AgX'
scene.use_nodes=True
tree=scene.node_tree
over=tree.nodes.new('CompositorNodeAlphaOver')
over.inputs[1].default_value=(.044,.039,.053,1)
tree.links.new(tree.nodes.get('Render Layers').outputs['Image'],over.inputs[2])
tree.links.new(over.outputs[0],tree.nodes.get('Composite').inputs[0])
def render(name,focus,view,scale,size):
    ob.location=Vector(focus)+Vector(view).normalized()*44
    ob.rotation_euler=(-Vector(view)).to_track_quat('-Z','Y').to_euler()
    cam.type='ORTHO';cam.ortho_scale=scale
    scene.render.resolution_x,scene.render.resolution_y=size
    scene.render.resolution_percentage=100
    scene.render.filepath=str(SOURCE/name)
    bpy.ops.render.render(write_still=True)
render("Briarwatch.png",target,direction,overview_scale,(1536,1082))
render("Moon gate detail.png",(5.0,-5.9,3.02),(7,-28,6),10.75,(1200,900))
