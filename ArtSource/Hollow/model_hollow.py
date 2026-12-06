"""Build the editable Blender master and its Unity exchange mesh. Run with Blender -b -P."""
import bpy
import bmesh
import math
import random
import sys
from pathlib import Path
from mathutils import Vector, Matrix

random.seed(1031)
R = random.uniform
pick = random.choice
sin, cos, pi = math.sin, math.cos, math.pi
TAU = 2*pi
root = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
from surface_atlas import FAMILY, atlas_uv, bind_blender_material
bpy.ops.wm.read_factory_settings(use_empty=True)
palette = {}

def material(code):
    if code not in palette:
        rgb = code[:6]
        srgb = [int(rgb[i:i+2],16)/255 for i in (0,2,4)]
        linear = [((v+.055)/1.055)**2.4 if v>.04045 else v/12.92 for v in srgb]
        mat = bpy.data.materials.new("Paint_"+code)
        mat.diffuse_color = (*linear,1)
        mat.use_nodes=True
        bsdf=mat.node_tree.nodes.get("Principled BSDF")
        bsdf.inputs["Base Color"].default_value=(*linear,1)
        bsdf.inputs["Roughness"].default_value=.87
        if len(code)>6:
            bsdf.inputs["Emission Color"].default_value=(*linear,1)
            bsdf.inputs["Emission Strength"].default_value=3
        bind_blender_material(mat,code,root)
        palette[code] = mat
    return palette[code]

def map_pixel_surfaces(mesh, name):
    """Fit the hand-painted panels to the silhouettes of the disconnected timbers and slates."""
    if not name.startswith(('Cabin -', 'Gable -', 'Roof -', 'Dormer -', 'Chimney -',
                            'Birch ', 'Fir ', 'Clearing -')):
        return
    uv = mesh.uv_layers.get("Surface") or mesh.uv_layers.new(name="Surface")

    # Each plank, slate, pane or branch is a disconnected solid, even after triangulation.
    parent = list(range(len(mesh.vertices)))
    def root_of(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for edge in mesh.edges:
        a,b = edge.vertices
        parent[root_of(b)] = root_of(a)
    groups = {}
    for face in mesh.polygons:
        ink = mesh.materials[face.material_index].name[6:]
        kind = FAMILY.get(ink)
        if kind:
            groups.setdefault((kind, root_of(face.vertices[0])), []).append(face)
        else:
            nx,ny,nz = map(abs,face.normal)
            for li in face.loop_indices:
                x,y,z = mesh.vertices[mesh.loops[li].vertex_index].co
                u,v = (x,y) if nz >= max(nx,ny) else (y,z) if nx>ny else (x,z)
                span = 2.5 if name.startswith('Clearing -') else 1.85
                uv.data[li].uv = (u/span,v/span)
    for (kind,key), faces in groups.items():
        ids = sorted({i for f in faces for i in f.vertices})
        points = [mesh.vertices[i].co for i in ids]
        lo = [min(p[k] for p in points) for k in range(3)]
        hi = [max(p[k] for p in points) for k in range(3)]
        center = [(l+h)*.5 for l,h in zip(lo,hi)]
        variant = sum(round(v*s) for v,s in zip(center,(47,61,83))) % 8
        if kind in ('Birch','Needles'):
            # Part.add writes rings in order. Duplicate the angular seam per face.
            sides = (len(ids)//3 if kind=='Needles' else
                     7 if name.startswith('Fir ') else
                     8 if len(ids)==64 else 5)
            rank = {v:i for i,v in enumerate(ids)}
            rings = len(ids)//sides
            centres = [sum(points[j*sides:(j+1)*sides],Vector())/sides for j in range(rings)]
            height = [0.]
            for a,b in zip(centres,centres[1:]):
                height.append(height[-1]+(b-a).length)
            for face in faces:
                indices = [rank[mesh.loops[li].vertex_index] for li in face.loop_indices]
                seam = any(i%sides==0 for i in indices) and any(i%sides==sides-1 for i in indices)
                for li,i in zip(face.loop_indices,indices):
                    u = i%sides/sides
                    if seam and u==0: u=1.
                    uv.data[li].uv = atlas_uv(kind,variant,u,height[i//sides]/max(.001,height[-1]))
            continue
        horizontal = 0 if hi[0]-lo[0] >= hi[1]-lo[1] else 1
        if kind=='Slate':
            horizontal = 1 if name.startswith('Roof -') else 0
        if kind=='Door' and name.startswith('Gable -') and hi[2]-lo[2]>1.7:
            variant = max(0,min(4,round((center[0]+.38)/.211)))
        # Trace the actual upper and lower outline at each vertex column. This lets
        # the highlight follow bowed siding and nicked corners of a tapered shingle.
        silhouette = [f for f in faces if f.normal.z>.12] if kind=='Slate' else faces
        edges = {tuple(sorted(edge)) for f in (silhouette or faces) for edge in f.edge_keys}
        extent = {}
        for idx in ids:
            p = mesh.vertices[idx].co
            h = p[horizontal]
            if h in extent: continue
            zs=[]
            for a,b in edges:
                pa,pb=mesh.vertices[a].co,mesh.vertices[b].co
                ha,hb=pa[horizontal],pb[horizontal]
                if min(ha,hb)-1e-6 <= h <= max(ha,hb)+1e-6:
                    if abs(hb-ha)<1e-6: zs.extend((pa.z,pb.z))
                    else: zs.append(pa.z+(pb.z-pa.z)*(h-ha)/(hb-ha))
            extent[h] = (min(zs),max(zs)) if zs and max(zs)-min(zs)>.01 else (lo[2],hi[2])
        for face in faces:
            for li in face.loop_indices:
                p = mesh.vertices[mesh.loops[li].vertex_index].co
                h = p[horizontal]
                bottom,top=extent[h]
                u=(h-lo[horizontal])/max(.001,hi[horizontal]-lo[horizontal])
                v=(p.z-bottom)/max(.001,top-bottom)
                uv.data[li].uv=atlas_uv(kind,variant,u,v)

class Part:
    def __init__(self,name):
        self.name=name
        self.verts=[]; self.faces=[]; self.inks=[]; self.smooth=[]
    def add(self, rings, ink, smooth=False):
        n=len(rings[0]); first=len(self.verts)
        for ring in rings:
            self.verts.extend((p[0],p[2],p[1]) for p in ring)
        def face(indices, shade):
            self.faces.append([first+i for i in indices])
            self.inks.append(shade); self.smooth.append(smooth and len(indices)==4)
        face(range(n), ink)
        for j in range(len(rings)-1):
            for i in range(n):
                k=(i+1)%n
                face((j*n+i,j*n+k,(j+1)*n+k,(j+1)*n+i),ink)
        face(range((len(rings)-1)*n,len(rings)*n),ink)
    def finish(self):
        mesh=bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts,[],self.faces); mesh.update()
        inks=list(dict.fromkeys(self.inks))
        for ink in inks: mesh.materials.append(material(ink))
        for poly,ink,smooth in zip(mesh.polygons,self.inks,self.smooth):
            poly.material_index=inks.index(ink); poly.use_smooth=smooth
        bm=bmesh.new(); bm.from_mesh(mesh)
        if self.name.startswith('Clearing -'):
            bmesh.ops.remove_doubles(bm,verts=bm.verts[:],dist=.00001)
        bmesh.ops.recalc_face_normals(bm,faces=bm.faces[:])
        bmesh.ops.triangulate(bm,faces=bm.faces[:],quad_method='BEAUTY',ngon_method='BEAUTY')
        bm.to_mesh(mesh); bm.free()
        map_pixel_surfaces(mesh, self.name)
        center=sum((Vector(v) for v in self.verts),Vector())/len(self.verts)
        mesh.transform(Matrix.Translation(-center))
        obj=bpy.data.objects.new(self.name,mesh); obj.location=center
        family=self.name.split(' ')[0]
        group='Woodland' if family in ('Fir','Birch') else 'Visitors' if family in ('Bat','Wisp','Jack') else 'Cottage' if family in ('Cabin','Dormer','Roof','Porch','Chimney','Gable') else 'Clearing'
        collection=bpy.data.collections.get(group)
        if not collection:
            collection=bpy.data.collections.new(group);bpy.context.scene.collection.children.link(collection)
        collection.objects.link(obj)
        return obj

def tube(part, path, radii, ink, sides=7, smooth=False):
    axis=(Vector(path[-1])-Vector(path[0])).normalized()
    u=axis.cross(Vector((0,0,1)) if abs(axis.z)<.85 else Vector((1,0,0))).normalized()
    v=axis.cross(u)
    part.add([[Vector(p)+r*(u*cos(TAU*i/sides)+v*sin(TAU*i/sides)) for i in range(sides)]
              for p,r in zip(path,radii)],ink,smooth)

def beam(part,a,b,width,depth,ink):
    a,b=Vector(a),Vector(b); axis=(b-a).normalized()
    u=axis.cross(Vector((0,0,1)) if abs(axis.z)<.9 else Vector((0,1,0))).normalized()
    v=axis.cross(u)
    part.add([[p+u*width*x/2+v*depth*y/2 for x,y in [(-1,-1),(1,-1),(1,1),(-1,1)]] for p in [a,b]],ink)

def box(part,center,size,ink):
    x,y,z=center; w,h,d=[v/2 for v in size]
    part.add([[(x+i*w,y+j*h,z+k*d) for i,k in [(-1,-1),(1,-1),(1,1),(-1,1)]] for j in (-1,1)],ink)

def blob(part,c,rad,ink,n=9,rows=6,rough=.1,smooth=False):
    x,y,z=c; a,b,d=rad; rings=[]; angle=R(-1,1)
    for j in range(rows+1):
        lat=-pi/2+.035+(pi-.07)*j/rows
        ring=[]
        for i in range(n):
            t=TAU*i/n+angle+.08*(j%2); f=R(1-rough,1+rough)
            ring.append((x+a*f*cos(t)*cos(lat),y+b*sin(lat)*f,z+d*f*sin(t)*cos(lat)))
        rings.append(ring)
    part.add(rings,ink,smooth)

def plate(part,points,offset,ink):
    part.add([points,[Vector(p)+Vector(offset) for p in points]],ink)

wood=['726878','807383','695e70','796b78','655f72','887984']
trim=['483b4a','514151','604956','594756']
slate=['343047','3c374f','302d44','403b51','353047','2d293e','443e55','39344b']
stone=['767383','86808b','69687d','6e7180','7a7584']
bark=['aeb0b8','bdafad','aaa1ae','c4b6b0']
rust=['954d43','a25444','89434a','ad5b48','783c43','914a40']
earth=['796057','805e52','765956','725655','805f57']
def ground(x,z):
    return .12*sin(x*.51+z*.28)+.085*cos(z*.87-x*.24)+.052*sin(1.34*x+.68*z)
def pathx(z):
    return .1-1.5*sin((z+2.5)*.76)-.22*(z+2.5)

def make_ground():
    p=Part('Clearing - hewn earth and leaf mould')
    nx,nz=25,21; rows=[]
    for j in range(nz):
        row=[]
        for i in range(nx):
            x=18*(i/(nx-1)-.5); z=15*(j/(nz-1)-.5)
            if i not in (0,nx-1): x+=R(-.21,.21)
            if j not in (0,nz-1): z+=R(-.20,.20)
            x*=1-.048*(abs(z)/7.5)**7; z*=1-.045*(abs(x)/9)**8
            row.append((x,ground(x,z),z))
        rows.append(row)
    def surface(points,ink):
        k=len(p.verts);p.verts.extend((x,z,y) for x,y,z in points)
        p.faces.append(list(range(k,k+len(points))));p.inks.append(ink);p.smooth.append(False)
    for j in range(nz-1):
        for i in range(nx-1):
            pts=[rows[j][i],rows[j][i+1],rows[j+1][i+1],rows[j+1][i]]
            surface(pts,pick(earth))
    edges=rows[0]+[row[-1] for row in rows[1:]]+list(reversed(rows[-1][:-1]))+[row[0] for row in reversed(rows[1:-1])]
    for a,b in zip(edges,edges[1:]+edges[:1]):
        def low(pt,h,s): return (pt[0]*s,h,pt[2]*s)
        surface([a,b,low(b,-.25,1.006),low(a,-.25,1.006)],'70544f')
        surface([low(a,-.25,1.006),low(b,-.25,1.006),low(b,-.99,.985),low(a,-.99,.985)],'514251')
        surface([low(a,-.99,.985),low(b,-.99,.985),low(b,-1.08,.965),low(a,-1.08,.965)],'423a4c')
        surface([low(a,-1.08,.965),low(b,-1.08,.965),(0,-1.08,0)],'423a4c')
    p.finish()
    p=Part('Path - stepping stones and scattered leaves')
    for j in range(23):
        a=-2.89-.201*j;b=a-.207
        pts=[]
        for zz,k in [(a,-1),(a,1),(b,1),(b,-1)]:
            xx=pathx(zz)+k*(.70+.09*sin(zz*6+k))
            pts.append((xx,ground(xx,zz)+.026,zz))
        plate(p,pts,(0,-.011,0),['795043','795146','7d5548'][j%3])
    for j in range(12):
        z=-2.95-.379*j
        for i in (-1,1):
            x=pathx(z)+i*R(.24,.40); zz=z+R(-.13,.13)
            blob(p,(x,ground(x,zz)+.046,zz),(R(.26,.38),.075,R(.18,.27)),pick(['58617a','596a7e','646a7d','626b82','515c72']),7,3,.16)
    for _ in range(830):
        x,z=R(-8.6,8.6),R(-7.2,7.2)
        if abs(x)<2.4 and abs(z)<2.8: continue
        y=ground(x,z)+.026; t=R(0,TAU); a=R(.047,.12); b=a*.42
        u=Vector((cos(t)*a,0,sin(t)*a)); v=Vector((-sin(t)*b,0,cos(t)*b)); c=Vector((x,y,z))
        plate(p,[c-u,c+v,c+u,c-v],(0,.006,0),pick(['c18153','a15442','b56845','88504b','b19667']))
    p.finish()

def ridge(z): return 6.82+.14*(z/3)**2-.034*z
def roofx(side,t,z): return .09+.09*z/3+side*(2.7*t+.14*sin(t*pi))
def roofy(t,z): return ridge(z)*(1-t)+1.14*t-.43*sin(t*pi)
def roofpt(side,t,z,lift=0):
    return Vector((roofx(side,t,z)+side*lift*.9,roofy(t,z)+lift*.43,z))

def cabin():
    p=Part('Cabin - adzed weatherboards and fieldstone sill')
    for z in [-2.46,2.46]:
        for j in range(27):
            y=.23+j*.245
            width=2.40 if y<1.32 else max(.08,2.52*(6.91-y)/5.65)
            if width<.08: continue
            d=R(.09,.145); lean=.06*sin(j*.75); x=.06*y/6
            # beveled lap hides a narrow dark shadow beneath each board
            shape=[(-.13,-d*.43),(-.095,-d*.97),(-.045,-d*1.19),(.05,-d*1.15),(.104,-d*.88),(.135,d*.42),(-.12,d*.61)]
            p.add([[(x+width*k,y+dy+lean*k*.35+.016*sin(j+k*2),z+dz-.012*cos(j*2+k*3))
                    for dy,dz in shape] for k in [-1,-.31,.42,1]],pick(wood))
        plate(p,[(-2.37,.1,z),(2.37,.1,z),(2.37,1.48,z),(.07,6.97,z),(-2.37,1.48,z)],(0,.01,.10 if z<0 else -.10),'4b4352')
    for side in [-1,1]:
        box(p,(2.34*side,.72,0),(.13,1.40,4.93),'403746')
        for j in range(6):
            beam(p,(2.38*side,.25+j*.23,-2.48),(2.37*side,.25+j*.23,2.51),.25,.22,pick(wood))
    for z in [-2.55,2.54]:
        for i in range(10):
            blob(p,(-2.23+i*.50,.15,z),(R(.27,.36),R(.16,.23),.18),pick(stone),7,3)
    p.finish()
    p=Part('Gable - grain checks, knots and hand forged nails')
    rng=random.Random(570)
    for j in range(26):
        y=.23+j*.245; half=2.36 if y<1.32 else max(.09,2.5*(6.91-y)/5.65)
        for k in range(3):
            x=rng.uniform(-half*.81,half*.81);length=min(half*.32,rng.uniform(.12,.57))
            yy=y+rng.uniform(-.059,.055);zz=-2.611
            plate(p,[(x-length,yy,zz),(x-.03,yy+.015,zz),(x+length,yy+.006,zz),(x+.04,yy-.009,zz)],(0,0,.005),'5b5364')
        if j%4==2:
            x=rng.uniform(-half*.69,half*.69)
            for a,b,col in [(.128,.033,'625968'),(.069,.019,'958590'),(.038,.012,'554d5e')]:
                blob(p,(x,y,-2.612-.007/a*.02),(a,b,.007),col,9,3,.05)
    p.finish()
    p=Part('Roof - split slate shingles and saddle caps')
    for side in (-1,1):
        for row in range(10):
            t=row/10
            for k in range(8):
                a=-2.95+k*.7375;b=a+.740
                plate(p,[roofpt(side,t,a,-.025),roofpt(side,t,b,-.025),roofpt(side,t+.1,b,-.025),roofpt(side,t+.1,a,-.025)],(-side*.09,-.08,0),'343044')
        for row in range(13):
            t0=row/13; t1=(row+1.19)/13
            edges=[-2.94]; zp=-2.94+(.27 if row%2 else .56)
            while zp<2.82:
                edges.append(zp+R(-.055,.055));zp+=.54
            edges.append(2.94)
            for a,b in zip(edges,edges[1:]):
                t=t1+R(-.012,.012); f=.013
                # a chipped corner and gentle overlap cast an individual lip shadow
                outline=[(t0,a+f),(t0,b-f),(t-.015,b),(t,b-R(.015,.075)),(t+R(-.007,.006),a+R(.025,.085)),(t-.014,a)]
                pts=[roofpt(side,tt,zz,.055+.062*(tt-t0)*13) for tt,zz in outline]
                plate(p,pts,(-side*.066,-.053,0),pick(slate))
                for face in range(-7,-1): p.inks[face]='292636'
        for end in (-3.0,3.0):
            for j in range(8):
                beam(p,roofpt(side,j/8,end),roofpt(side,(j+1)/8,end),.15,.16,pick(trim))
        beam(p,roofpt(side,1,-3.03),roofpt(side,1,3.03),.20,.23,'4c4051')
    for j in range(13):
        z=-3.04+j*.474
        def cap(zz,offset):
            x=roofx(1,0,zz);y=ridge(zz)+offset
            return [(x+dx,y+dy,zz) for dx,dy in [(-.20,-.21),(-.19,-.085),(-.07,.127),(.05,.155),(.17,-.032),(.20,-.18),(.14,-.19),(.01,.012),(-.127,-.20)]]
        p.add([cap(z,.085),cap(z+.497,.055)],pick(['746d80','81788a','6e657b']))
    p.finish()
    p=Part('Dormer - crooked gable over the honey window')
    # profile across Z, emerging from the west roof slope
    cx,cz=-2.16,-.12
    profile=[(cz-.79,2.58),(cz+.80,2.58),(cz+.77,4.53),(cz+.02,5.65),(cz-.76,4.48)]
    p.add([[(x,y,z) for z,y in profile] for x in [cx,-.55]],'62505c')
    for j in range(11):
        y=2.72+.24*j
        w=.77 if y<4.46 else .75*max(.08,(5.64-y)/1.18)
        box(p,(cx-.042,y,cz),(.09,.212,w*2),pick(wood))
    for side in (-1,1):
        for j in range(5):
            t=j/5; end=(j+1.18)/5
            for k in range(5):
                xa=-2.49+k*.415; xb=xa+.40
                def pt(x,u): return (x,5.76-1.49*u-.06*sin(pi*u)+.065*(x+2.4),cz+side*(.96*u))
                plate(p,[pt(xa,t),pt(xb,t),pt(xb,end),pt(xa,end+R(-.015,.015))],(0,-.087,0),pick(slate))
        beam(p,(-2.50,5.75,cz),(-2.50,4.23,cz+side*.98),.115,.135,'5b4c60')
    for j in range(5):
        beam(p,(-2.53+j*.43,5.79,cz),(-2.08+j*.43,5.83,cz),.14,.19,'686073')
    # frame cross bars standing proud of lit panes
    box(p,(-2.24,3.72,cz),(.11,1.42,1.18),'493340')
    for i in (-1,1):
        for j in (-1,1):
            box(p,(-2.32,3.73+j*.291,cz+i*.230),(.055,.515,.399),pick(['ffb952E','ffc761E','ffae48E']))
    beam(p,(-2.378,3.14,cz-.022),(-2.378,4.32,cz+.025),.052,.063,'463340')
    beam(p,(-2.382,3.70,cz-.49),(-2.38,3.74,cz+.49),.060,.055,'4c3944')
    box(p,(-2.34,3.02,cz),(.30,.12,1.36),'897076')
    for j,zz in enumerate([cz-.70,cz+.71]):
        tube(p,[(-2.90+j*.12,.10,zz-.14),(-2.71,1.53,zz+.06),(-2.45,3.08,zz)],[.090,.077,.085],pick(trim),6)
        beam(p,(-2.78,1.89,zz),(-2.26,2.84,zz+.09),.094,.086,'5a4958')
    p.finish()
    p=Part('Gable - loft sash and plank door')
    z=-2.64
    box(p,(.08,3.82,z),(.99,1.18,.105),'463f54')
    box(p,(.08,3.82,z-.062),(.77,.97,.06),'34344b')
    for x in [-.342,.50,.08]:
        beam(p,(x,3.27,z-.126),(x+.025,4.40,z-.126),.065,.087,'a096a2')
    for y in [3.24,3.83,4.41]:
        beam(p,(-.38,y,z-.14),(.55,y+.029,z-.14),.075,.09,'9a8c95')
    box(p,(.08,3.20,z-.14),(1.12,.088,.23),'8d8391')
    box(p,(.03,1.03,z),(1.13,2.17,.16),'473b4b')
    for j in range(5):
        box(p,(-.38+j*.211,.99,z-.106),(.201,1.93,.083),pick(['685950','79695e','6a5a55','75655c']))
    for y in [.44,1.59]: box(p,(.02,y,z-.161),(.96,.09,.067),'4f4848')
    blob(p,(.37,.96,z-.22),(.052,.057,.04),'c29561')
    for j in range(2):
        box(p,(.06,.095-j*.044,-2.90-j*.29),(1.45+j*.19,.17,.38),pick(stone))
    skew_front_joinery(p.finish())
    front_deck()

def skew_front_joinery(obj):
    # Deform the finished mesh so grain, glass, rails and hardware keep their UVs.
    mesh=obj.data
    step_verts={v for f in mesh.polygons if mesh.materials[f.material_index].name[6:] in stone
                for v in f.vertices}
    for v in mesh.vertices:
        if v.index in step_verts:
            continue
        x,depth,h=v.co+obj.location
        if h>3:
            t=(h-3.2)/1.23
            xx=.08-.065*t+(x-.08)*(.97+.11*t)
            hh=3.18+(h-3.2)*1.04+(.075+.10*t)*(x-.08)
        else:
            t=h/2.12
            xx=.03+.14*t+(x-.03)*(.96+.19*t)
            hh=.28+.98*h+.25*t*(x-.03)
        v.co=Vector((xx,depth,hh))-obj.location
    mesh.update()

def front_deck():
    p=Part('Porch - splintered landing and sleepers')
    # Boards run out from the wall. The missing outer pieces expose both cross bearers.
    lengths=(.69,.99,1.20,.79,1.28,1.38,1.34,1.39,1.32,1.21,.66,1.05,.82)
    wood='79695e'
    rng=random.Random(926)
    spans=[]
    for j,length in enumerate(lengths):
        x=(j-6)*.326
        width=rng.uniform(.286,.310)
        back=-2.56+rng.uniform(-.02,.02)
        yaw=rng.uniform(-.048,.048)
        tilt=rng.uniform(-.028,.018)
        if j in (0,3,10):
            tilt-=.037
        tip=rng.uniform(.65,.83)
        # A long split runs back from the leading edge of three of the planks.
        split=.24 if j in (2,7,11) else .045
        outline=[(0,0),(1,0),(1,.95),(.89,1),(tip,1.01),
                 (tip-.08,1-split),(tip-.15,.988),(.14,.97),(0,.91)]
        first=len(p.verts)
        rings=[]
        for lift,inset in [(-.092,0),(-.012,0),(0,.014)]:
            ring=[]
            for u,v in outline:
                u=inset+(1-2*inset)*u
                ring.append((x+(u-.5)*width+yaw*v,.295+tilt*v+lift,back-v*length))
            rings.append(ring)
        p.add(rings,wood)
        spans.append((first,len(p.verts),x,width,back,length,yaw,j%8))
    supports={}
    for z in (-2.72,-3.47):
        first=len(p.verts)
        box(p,(0,.128,z),(4.20,.15,.14),wood)
        supports.update(dict.fromkeys(range(first,len(p.verts)),(True,0,z)))
        for x in (-1.79,-.67,.67,1.79):
            first=len(p.verts)
            box(p,(x,.015,z),(.14,.31,.16),wood)
            supports.update(dict.fromkeys(range(first,len(p.verts)),(False,x,z)))
    for j in (1,3,4,6,8,11):
        x=(j-6)*.326+.085
        tube(p,[(x,.284,-2.78),(x,.304,-2.78)],[.016,.020],wood,5)
    for x,z in [(-1.97,-3.12),(1.33,-3.01)]:
        tube(p,[(x,.23,z),(x+.012,.34,z),(x-.028,.36,z+.018)],[.011,.010,.009],wood,5)
    obj=p.finish()
    uv=obj.data.uv_layers.new(name="Surface")
    # The long axis of each horizontal plank uses the upright timber's grain sheet.
    for f in obj.data.polygons:
        span=next((s for s in spans if s[0]<=f.vertices[0]<s[1]),None)
        support=supports.get(f.vertices[0])
        for li in f.loop_indices:
            px,pz,h=obj.data.vertices[obj.data.loops[li].vertex_index].co+obj.location
            if span:
                _,_,x,width,back,length,yaw,variant=span
                v=(back-pz)/length
                u=(px-x-yaw*v)/width+.5
            elif support:
                bearer,x,z=support
                if bearer:
                    u=((pz-z)/.14 if abs(f.normal.z)>.5 else (h-.128)/.15)+.5
                    v=px/4.2+.5
                else:
                    u=((pz-z)/.16 if abs(f.normal.x)>.5 else (px-x)/.14)+.5
                    v=(h-.015)/.31+.5
                variant=3
            else:
                # The nail heads pick up the dark edge of the same wood atlas.
                u,v,variant=1,.5,0
            uv.data[li].uv=atlas_uv('Door',variant,u,v)
    return obj

def chimney():
    p=Part('Chimney - leaning clinker brick and black flue')
    box(p,(.59,6.84,.63),(.73,1.74,.64),'624956')
    for j in range(9):
        y=6.02+j*.20; x=.53+.11*j/8; z=.58+.11*j/8
        for i in [-1,1]:
            if j%2: box(p,(x+i*.213,y,z),(.418,.191,.72),pick(['885c61','98676b','825763','795563']))
            else: box(p,(x,y,z+i*.182),(.85,.19,.35),pick(['895b60','976568','7d5661']))
    for x,z,w,d in [(0,.40,1.05,.14),(0,-.40,1.05,.14),(-.45,0,.15,.71),(.45,0,.15,.71)]:
        box(p,(.64+x,7.77,.68+z),(w,.18,d),'a57272')
    box(p,(.64,7.76,.68),(.78,.04,.68),'312c41');p.finish()

def birch(x,z,h,variant):
    p=Part('Birch %02d - peeling bark'%variant)
    y=ground(x,z); radius=h*R(.012,.020); dx,dz=R(-.62,.62),R(-.48,.48)
    def center(t): return Vector((x+dx*t+.19*sin(t*5)*t,y+h*t,z+dz*t+.15*sin(t*6)*t))
    pts=[center(i/7) for i in range(8)]
    ink=pick(bark)
    tube(p,pts,[radius*(1-i/7)**.84+.008 for i in range(8)],ink,8)
    for _ in range(int(h*3.1)):
        t=R(.025,.94); r=radius*(1-t)**.84+.009; a=R(0,TAU); w=R(.54,2.2); c=center(t)
        # fragmented charcoal lenticels wrapping partway round the trunk
        q=[c+Vector((r*1.015*cos(a+w*i/3),dy,r*1.015*sin(a+w*i/3))) for dy,i in
           [(0,0),(.014,1),(.019,2),(.007,3),(-.007,2),(-.022,1)]]
        plate(p,q,(0,.004,0),pick(['594e59','645660','796a70']))
    for j in range(random.randint(5,9)):
        t=.28+j*.077+R(-.03,.03)
        a=R(0,TAU); reach=h*R(.065,.16)*(1-.58*t)
        d=Vector((cos(a)*reach,0,sin(a)*reach)); c=center(t)
        joint=c+d*.70+Vector((0,h*.044,0)); tip=c+d+Vector((0,h*R(.10,.21),0))
        tube(p,[c,joint,tip],[radius*(1-t)*.58+.019,.032,.008],ink,5)
        if j%2==0:
            fork=joint+d*.52+Vector((-.14,.18,.11))
            tube(p,[joint,fork],[.025,.006],ink,5)
    p.finish()

def pine(x,z,h,index):
    p=Part('Fir %02d - copper needles'%index); y=ground(x,z)
    dx,dz=R(-.36,.36),R(-.23,.23)
    def c(t): return Vector((x+dx*t*t,y+t*h,z+dz*t*t))
    tube(p,[c(0),c(.46),c(.95)],[h*.023,h*.015,.018],'5d4850',7)
    layers=random.choice([2,3,3,4]); spread=h*R(.091,.145)
    for j in range(layers):
        start=.23+j*(.53/layers); end=min(1.05,start+.48-j*.015) if j<layers-1 else 1.04
        rad=spread*(1-j/(layers+1)); n=random.choice([7,8,9]); a=R(0,1)
        ring=[]; mid=[]; apex=[]
        for k in range(n):
            t=TAU*k/n+a; f=R(.85,1.12); off=Vector((cos(t)*rad*f,R(-.10,.12),sin(t)*rad*f))
            ring.append(c(start)+off); mid.append(c(start+.073)+off*.86)
            apex.append(c(end)+Vector((.012*cos(t),0,.012*sin(t))))
        p.add([ring,mid,apex],pick(rust))
    p.finish()

def woods():
    loc=[]
    for n in range(1250):
        x,z=R(-8.6,8.6),R(-7.05,7.05)
        if max(abs(x)/3.75,abs(z)/3.55)<1 or (z<0 and abs(x-pathx(z))<1.85): continue
        # protect the camera's sightline to the roof, dormer and doorway
        sx=.827*x-.562*z; depth=.562*x+.827*z
        if depth<1.7 and abs(sx)<4.05: continue
        if depth<-2.3 and abs(sx)<5.7: continue
        if any((x-a)**2+(z-b)**2<1.10**2 for a,b in loc): continue
        loc.append((x,z))
        if len(loc)>=83: break
    for i,(x,z) in enumerate(loc):
        d=.562*x+.827*z; sx=.827*x-.562*z
        maxh=4.25 if d<1 else (7.15 if abs(sx)>2.4 else 5.75)
        if i%5 in (0,2):
            birch(x,z,R(maxh*.52,maxh)*(1.18 if d>2 else 1.05),i)
        else: pine(x,z,R(maxh*.40,maxh*.87),i)
    for i,(x,z,h) in enumerate([(-7.8,2.9,8.05),(6.4,-1.9,7.1),(-4,6.4,7.8),(-2.5,6.6,8.15),
                                (-.85,5.85,8.35),(.56,6.62,7.73),(2.42,5.77,7.8),(4.73,4.8,7.13),
                                (-5.70,-1.12,4.93),(-4.5,-2.27,2.65)]):
        birch(x,z,h,90+i)

def fences():
    p=Part('Split rail fence - lashed twigs')
    for line in [[(-8.05,-5.8),(-8.10,-3.4),(-8.36,-1.35),(-8.27,1.0),(-8.10,3.1)],
                 [(-7.99,-6.3),(-5.92,-6.45),(-3.82,-6.57)],
                 [(3.12,-6.75),(5.08,-6.56),(7.12,-6.69),(8.30,-5.81),(8.15,-3.78)],
                 [(7.93,3.42),(8.02,5.66),(6.5,6.43),(4.3,6.55)]]:
        prev=None
        for x,z in line:
            y=ground(x,z); post=Vector((x+R(-.12,.12),y+R(.92,1.27),z+R(-.14,.14)))
            foot=Vector((x,y-.09,z)); tube(p,[foot,post],[.073,.048],pick(trim),5)
            if prev:
                a,b=prev
                for j in [.36,.73]:
                    u=a.lerp(b,j);v=foot.lerp(post,j+R(-.10,.10))
                    tube(p,[u,(u+v)*.5+Vector((.06,-.09,.03)),v],[.047,.053,.031],pick(trim),5)
            prev=(foot,post)
    p.finish()

def pumpkin(x,y,z,s,angle,index):
    p=Part('Jack o lantern %02d - lobes, stem and cut grin'%index)
    ribs=10; n=ribs*4; rings=[]
    def point(lat,t,extra=0):
        rad=s*(1+.085*cos(t*ribs))*(cos(lat)**.88)+extra
        return Vector((x+rad*sin(t+angle),y+s*.84*sin(lat),z-rad*cos(t+angle)))
    for j in range(12):
        lat=-1.53+3.06*j/11
        rings.append([point(lat,TAU*k/n) for k in range(n)])
    p.add(rings,pick(['bf6038','c56a3b','b75836','d27843']),True)
    for j in range(0,len(p.inks)-2):
        if j>0 and ((j-1)%4 in [1,2]):p.inks[j]='ab4d34'
    tube(p,[(x,y+s*.75,z),(x-.05*s,y+s*1.06,z+.04*s),(x+.13*s,y+s*1.25,z+.08*s)],
         [.19*s,.125*s,.066*s],'756748',7)
    def mark(coords,ink):
        poly=[point(lat,t,s*.046) for t,lat in coords];plate(p,poly,(0,.002,0),ink)
    for sign in [-1,1]:
        mark([(sign*.58,.52),(sign*.73,.12),(sign*.22,.14)],'ffd065E')
    mark([(-.09,.045),(.02,.21),(.14,.04)],'ffb548E')
    xs=[-.79,-.56,-.34,-.18,.02,.24,.42,.59,.77]
    upper=[-.09,-.22,-.20,-.34,-.22,-.20,-.31,-.18,-.07]
    lower=[-.13,-.39,-.49,-.53,-.52,-.51,-.45,-.36,-.10]
    for i in range(len(xs)-1):
        mark([(xs[i],upper[i]),(xs[i+1],upper[i+1]),(xs[i+1],lower[i+1]),(xs[i],lower[i])],'ffba4eE')
    p.finish()

def ghost(x,y,z,s,index):
    p=Part('Wisp %02d - scalloped shroud'%index); n=32; rings=[]; angle=-.53
    def world(u,v,d):
        return Vector((x+s*(u*cos(angle)+d*sin(angle)),y+s*v,z+s*(u*sin(angle)-d*cos(angle))))
    # Smooth hood rising out of a broad rippling mantle; points swept up at the sides.
    for j,(w,h,d) in enumerate([(.47,-.57,.29),(.64,-.26,.35),(.72,.12,.38),
                                  (.59,.27,.34),(.31,.38,.295),(.277,.63,.26),(.19,.82,.18),(.024,.89,.026)]):
        ring=[]
        for k in range(n):
            t=TAU*k/n; wing=abs(cos(t))**7
            lift=[.43,.51,.62,.60,.04,0,0,0][j]*wing*(1+.24*cos(t))
            hem=(.14*cos(5*t+.8)+.085*sin(3*t))*(1-j/3) if j<3 else 0
            ring.append(world(w*cos(t)+.20*(1-j/7)**3,h+lift+hem,d*sin(t)*(1+.16*cos(5*t))))
        rings.append(ring)
    p.add(rings,'948599',True)
    for u,v,w,h in [(-.105,.61,.044,.074),(.102,.63,.047,.078),(.014,.455,.055,.071)]:
        c=world(u,v,.251 if v>.55 else .285)
        blob(p,c,(w*s,h*s,.034*s),'443c52',9,5,.02,True)
    p.finish()

def bat(x,y,z,s,rot,index):
    p=Part('Bat %02d - folded wings'%index)
    def v(a,b,c):
        u=a*cos(rot)-b*sin(rot); h=a*sin(rot)+b*cos(rot)
        return (x+s*u*.91,y+s*h,z+s*(-.42*u+c))
    for side in [-1,1]:
        def pt(a,b,c): return v(a*side,b,c)
        elbow=pt(.50,.45,0)
        for a,b,c,d in [(0,.12,.12,-.22),(.12,-.22,.29,-.02),(.29,-.02,.48,-.10),(.48,-.10,.62,.07),(.62,.07,.99,-.15)]:
            plate(p,[elbow,pt(a,b,.05),pt(c,d,.095)],(0,-.018,0),pick(['5c3547','673b4b','4f3345']))
    blob(p,v(0,0,0),(.09*s,.22*s,.075*s),'403143')
    for a in [-.07,.07]: tube(p,[v(a,.11,0),v(a*1.5,.30,0)],[.05*s,.008*s],'483346',4)
    p.finish()

def foxfire_beam(lantern):
    # Model the light as a closed, soft-sided spindle from the lantern's front pane.
    # Here coordinates are Blender world space: Z is up and negative Y faces the path.
    origin=Vector((-.48,-2.975,1.58))
    axis=Vector((.37,-1,-.17)).normalized()
    right=axis.cross(Vector((0,0,1))).normalized()
    up=axis.cross(right)
    rings=[(0,.038,.07),(.045,.100,.156),(.12,.150,.197),(.32,.260,.256),
           (.55,.363,.333),(.77,.434,.382),(.90,.397,.355),(.97,.265,.238),(1,.018,.018)]
    n=24
    verts=[origin+axis*(2.08*t)+right*(a*cos(TAU*j/n))+up*(b*sin(TAU*j/n))
           for t,a,b in rings for j in range(n)]
    faces=[tuple(reversed(range(n)))]
    for k in range(len(rings)-1):
        for j in range(n):
            i=k*n+j; nxt=k*n+(j+1)%n
            faces.append((i,nxt,nxt+n,i+n))
    faces.append(tuple(range(len(verts)-n,len(verts))))
    mesh=bpy.data.meshes.new("Foxfire shaft")
    mesh.from_pydata(verts,[],faces);mesh.update()
    mesh.transform(Matrix.Translation(-origin))
    uv=mesh.uv_layers.new(name="Falloff")
    for f in mesh.polygons:
        f.use_smooth=len(f.vertices)==4
        for li in f.loop_indices:
            i=mesh.loops[li].vertex_index
            uv.data[li].uv=(i%n/n,rings[i//n][0])
    mat=bpy.data.materials.new("Foxfire shaft")
    mat.use_nodes=True
    nodes,links=mat.node_tree.nodes,mat.node_tree.links
    nodes.remove(nodes.get("Principled BSDF"))
    split=nodes.new("ShaderNodeSeparateXYZ"); links.new(nodes.new("ShaderNodeTexCoord").outputs["UV"],split.inputs[0])
    fade=nodes.new("ShaderNodeMath");fade.operation='SUBTRACT';fade.inputs[0].default_value=1
    links.new(split.outputs["Y"],fade.inputs[1])
    geo=nodes.new("ShaderNodeNewGeometry")
    facing=nodes.new("ShaderNodeVectorMath");facing.operation='DOT_PRODUCT'
    links.new(geo.outputs["Normal"],facing.inputs[0]);links.new(geo.outputs["Incoming"],facing.inputs[1])
    mask=nodes.new("ShaderNodeMath");mask.operation='MULTIPLY';mask.use_clamp=True
    links.new(facing.outputs["Value"],mask.inputs[0]);links.new(fade.outputs[0],mask.inputs[1])
    emission=nodes.new("ShaderNodeEmission");emission.inputs["Color"].default_value=(.35,.76,.24,1)
    emission.inputs["Strength"].default_value=.55
    mix=nodes.new("ShaderNodeMixShader");links.new(mask.outputs[0],mix.inputs[0])
    links.new(nodes.new("ShaderNodeBsdfTransparent").outputs[0],mix.inputs[1])
    links.new(emission.outputs[0],mix.inputs[2])
    links.new(mix.outputs[0],nodes.get("Material Output").inputs["Surface"])
    mesh.materials.append(mat)
    obj=bpy.data.objects.new("Porch - foxfire shaft",mesh)
    lantern.users_collection[0].objects.link(obj)
    obj.visible_shadow=False
    obj.parent=lantern;obj.location=origin-lantern.location
    return obj

def props():
    pumpkin(-2.10,5.88,-.15,.47,-.81,0)
    for i,(x,z,s) in enumerate([(-4.5,-3.1,.45),(3.93,-4.55,.47),(4.55,-4.37,.26),(-3.18,-5.91,.28),(-5.32,1.1,.32),(4.85,2.31,.36)]):
        pumpkin(x,ground(x,z)+.74*s,z,s,R(-.79,-.24),i+1)
    ghost(-3.55,3.92,.32,.75,1); ghost(5.11,1.54,-4.04,.99,2)
    for i,(x,y,z,s,a) in enumerate([(1.64,7.61,-1,.53,.17),(2.26,7.21,-2.26,.40,-.21),(2.65,6.62,-1.31,.29,.28),(-3.46,4.98,1.56,.38,.43),(-3.74,4.46,1.71,.26,.61)]):
        bat(x,y,z,s,a,i)
    p=Part('Porch - verdigris lantern and forged bracket')
    x,y,z=-.48,1.58,-2.91
    for yy,w in [(y+.28,.32),(y-.24,.24)]:
        box(p,(x,yy,z),(w,.073,w),'4d5550')
    p.add([[(x+a*w,yy,z+b*w) for a,b in [(-1,-1),(1,-1),(1,1),(-1,1)]]
           for yy,w in [(y-.20,.086),(y+.22,.13)]],'bdffb1M')
    for i in [-1,1]:
        for k in [-1,1]:
            beam(p,(x+i*.09,y-.21,z+k*.09),(x+i*.133,y+.24,z+k*.133),.018,.018,'445c54')
    tube(p,[(x,y+.30,z),(x-.025,y+.45,z),(x,y+.48,z+.24)],[.035,.027,.032],'494b49',6)
    foxfire_beam(p.finish())
    p=Part('Forest floor - fly agarics and creek stones')
    for cx,cz in [(-3.75,-4.85),(3.51,-3.93),(5.73,-2.58),(-4.47,1.54),(-2.90,-5.6),(6.18,2.9)]:
        for j in range(random.randint(3,6)):
            x=cx+R(-.35,.35);z=cz+R(-.30,.30);y=ground(x,z);h=R(.13,.33)
            tube(p,[(x,y,z),(x+.025,y+h,z)],[h*.14,h*.10],'c4b397',7)
            blob(p,(x+.025,y+h,z),(h*.56,h*.29,h*.54),'ba6248',9,4,.05)
            for k in range(3):
                a=R(0,TAU)
                blob(p,(x+.025+cos(a)*h*.27,y+h*1.23,z+sin(a)*h*.27),(h*.066,h*.042,h*.068),'dbc6a3',5,3,.03)
    for j in range(110):
        x,z=R(-8.6,8.6),R(-7.15,7.15)
        if abs(x)<2.9 and abs(z)<3:continue
        s=R(.05,.24);blob(p,(x,ground(x,z),z),(s,s*.55,s*.77),pick(stone),7,4,.17)
    p.finish()
    for i,(dx,dy,dz,s) in enumerate([(0,0,0,.32),(-.09,.24,.03,.35),(-.21,.44,.08,.29),
            (-.40,.60,.17,.31),(-.57,.82,.21,.25),(-.37,1.07,.28,.22),(-.68,1.29,.36,.20),
            (-.55,1.64,.42,.155),(-.85,1.97,.51,.13),(-.70,2.46,.55,.074),(-1.02,2.83,.61,.04)]):
        p=Part('Chimney wisp %02d'%i)
        blob(p,(.64+dx,7.95+dy,.69+dz),(s*1.10,s*.86,s),
             pick(['a391a1','ad97a5','b6a3af','ab9caa']),7,4,.17)
        p.finish()

make_ground();cabin();chimney();woods();fences();props()
bpy.context.scene.world=bpy.data.worlds.new('Hollow dusk')
bpy.context.scene.world.color=(.045,.065,.13)
view_direction=Vector((.68,.733,-.275))
for screen in bpy.data.screens:
    for area in screen.areas:
        if area.type=='VIEW_3D':
            view=area.spaces.active
            view.region_3d.view_rotation=view_direction.to_track_quat('-Z','Y')
            view.region_3d.view_distance=24
            view.region_3d.view_location=(0,0,3.55)
            view.region_3d.view_perspective='ORTHO'
            view.shading.color_type='MATERIAL'
            view.shading.show_cavity=True
            view.overlay.show_overlays=False
bpy.context.preferences.filepaths.save_version=0
bpy.ops.wm.save_as_mainfile(filepath=str(root/'ArtSource/Hollow/The Hollow.blend'),relative_remap=False)
bpy.ops.export_scene.fbx(filepath=str(root/'Assets/Hollow/Models/The Hollow.fbx'),use_selection=False,
    object_types={'MESH','EMPTY'},add_leaf_bones=False,apply_unit_scale=True,axis_forward='-Z',axis_up='Y',bake_anim=False)
