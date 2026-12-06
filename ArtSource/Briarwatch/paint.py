"""Paint the repeating wall bond and the cut-stone swatches at 32 pixels/metre."""
from pathlib import Path
import math
import random

from PIL import Image, ImageDraw
from stonework import ATLAS_SIZE, PANELS, PIXELS_PER_METRE, BED_ORIGIN, BED_TILE


ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Assets/Hollow/Briarwatch"
OUT.mkdir(parents=True, exist_ok=True)
rng = random.Random(48702)
grain_rng = random.Random(8151)


def shift(col, amount):
    return tuple(max(0, min(255, c + amount)) for c in col)


def cluster(draw, x, y, w, h, color):
    draw.polygon([(x, y+1), (x+w//3, y+1), (x+w//3, y),
                  (x+w-1, y), (x+w-1, y+1), (x+w, y+1),
                  (x+w, y+h-1), (x+w//2, y+h-1), (x+w//2, y+h),
                  (x+1, y+h), (x+1, y+h-1), (x, y+h-1)], fill=color)


def fracture(draw, x, y, n, base):
    direction = rng.choice([-1, 1])
    for j in range(n):
        draw.point((x, y), fill=shift(base, -19 + j))
        if j < n//2:
            draw.point((x+1, y), fill=shift(base, 9))
        x += direction if rng.random() < .61 else 0
        y += 1


wall = Image.new("RGB", (512, 512), (77, 70, 81))
palette = [(120,113,127), (124,116,125), (117,111,125), (122,117,129),
           (129,121,127), (111,106,119), (119,115,124), (124,119,124)]
row_y = 0
for row, h in enumerate([15,17,14,18,16,15,16,17,15,16,18,14,17,15,16,17]*2):
    cuts = [0] + [round(i*512/16)+rng.randint(-5,5) for i in range(1,16)] + [512]
    stagger = (row % 2)*16 + rng.randint(-4,4)
    for start, end in zip(cuts, cuts[1:]):
        w = end-start
        base = shift(rng.choice(palette), rng.randint(-3,3))
        humidity=max(0,(row-25+2*math.cos(start/512*6*math.pi))/8)
        base=tuple(round(c+(d-c)*humidity*.65) for c,d in zip(base,(90,91,92)))
        stone = Image.new("RGB", (w,h), shift(base,-31))
        d = ImageDraw.Draw(stone)
        tl,tr,br,bl = [rng.choice([1,1,1,2,2,3]) for _ in range(4)]
        contour = [(tl,0),(w-tr-2,0),(w-2,tr),(w-2,h-br-2),
                   (w-br-2,h-2),(bl,h-2),(0,h-bl-2),(0,tl)]
        d.polygon(contour,fill=base)
        # Broad broken colour fields with empty midtone between them.
        for _ in range(rng.randint(3,6)):
            cw,ch=rng.randint(3,8),rng.randint(2,4)
            x,y=rng.randint(2,w-cw-4),rng.randint(2,h-ch-3)
            cluster(d,x,y,cw,ch,shift(base,rng.choice([-8,-5,4,7])))
        # A few blocky grains within the face, underneath the chips and lip paint.
        for _ in range(grain_rng.randint(1,3)):
            x=grain_rng.randint(3,w-7)
            y=grain_rng.randint(3,h-6)
            grain=shift(stone.getpixel((x,y)),grain_rng.choice([-7,-5,5,7]))
            d.line((x,y,x+grain_rng.randint(1,3),y),fill=grain)
            d.line((x+1,y+1,x+grain_rng.randint(1,2),y+1),fill=grain)
        d.line([(0,h-bl-2),(bl,h-2),(w-br-2,h-2),(w-2,h-br-2)],fill=shift(base,-16))
        d.line([(0,tl),(tl,0),(w-tr-3,0)],fill=shift(base,10))
        d.line([(tl+1,1),(rng.randint(tl+4,w-5),1)],fill=shift(base,15))
        if rng.random()<.54:
            x=rng.randint(5,w-6)
            d.polygon([(x,0),(x+3,0),(x+2,1),(x+1,2)],fill=shift(base,-21))
            if rng.random()<.38:
                fracture(d,x+1,2,rng.randint(3,7),base)
        stain=.5+.24*math.sin(start/512*4*math.pi+row*.14)+.24*math.sin(start/512*10*math.pi)
        if rng.random()<.09+.35*humidity+.12*stain:
            x,y=rng.randint(3,w-10),rng.randint(3,h-7)
            shade=rng.choice([(118,119,103),(125,121,108),(131,126,112)])
            for dx,dy,cw,ch in [(0,2,5,2),(4,1,3,2),(2,0,2,2),(7,0,2,1)]:
                cluster(d,x+dx,y+dy,cw,ch,shade)
            d.line([(x+2,y+1),(x+3,y+1)],fill=shift(shade,11))
            d.point((x+6,y),fill=shift(shade,8))
        if rng.random()<.13:
            x=rng.randint(4,w-9)
            tone=shift(base,-12)
            for j in range(rng.randrange(3,7)):
                d.line([(x+j//2,h-3-j),(x+j//2+2,h-3-j)],fill=tone)
        for dx in (-512,0,512):
            wall.paste(stone,(start+stagger+dx,row_y))
    row_y += h
assert row_y == 512
# Slightly uneven bedding. All offsets are integer pixels and periodic in X.
straight=wall.copy()
for x in range(512):
    offset=round(1.05*math.sin(x*math.tau/128)+.82*math.sin(x*math.tau/64+.5))
    for y in range(512):
        wall.putpixel((x,y),straight.getpixel((x,(y-offset)%512)))
atlas=Image.new("RGB",(ATLAS_SIZE,ATLAS_SIZE))
for ax in (0,512):
    for ay in (0,512):
        atlas.paste(wall,(ax,ay))


def patina(panel, paths, leaks):
    """Paint damaged masonry around particular openings, in their local metres."""
    w,h=panel.size
    px=PIXELS_PER_METRE
    # Broken washes below a sill, an open joint, or a projecting string course.
    for x,z,breadth,drop in leaks:
        for i in range(round(breadth*px*1.6)):
            u=round(x*px+rng.triangular(-breadth*px/2,breadth*px/2,0))
            y0=h-1-round(z*px)+rng.randrange(4)
            length=round(drop*px*rng.uniform(.25,1.1))
            for j in range(length):
                y=y0+j
                if 0<=u<w and 0<=y<h:
                    c=panel.getpixel((u,y))
                    a=.17*(1-j/length)
                    panel.putpixel((u,y),tuple(round(v+(target-v)*a) for v,target in zip(c,(82,75,78))))
    for path in paths:
        pts=[(round(x*px),h-1-round(z*px)) for x,z in path]
        for j,(p,q) in enumerate(zip(pts,pts[1:])):
            steps=max(abs(q[0]-p[0]),abs(q[1]-p[1]),1)
            for i in range(steps):
                t=i/steps
                x=round(p[0]*(1-t)+q[0]*t);y=round(p[1]*(1-t)+q[1]*t)
                if not (1<=x<w-2 and 1<=y<h-2):continue
                base=panel.getpixel((x,y))
                depth=round(34-18*(j+t)/(len(pts)-1))
                panel.putpixel((x,y),shift(base,-depth))
                if (i+j)%7 not in (0,1):
                    panel.putpixel((x+1,y),shift(panel.getpixel((x+1,y)),9))
                if j==0 and i<steps*.32:
                    panel.putpixel((x-1,y),shift(base,-21))
    # Lichen gathers in islands in the damp lower courses.
    for i in range(w//15):
        x=rng.randrange(3,w-12);y=h-4-round(rng.triangular(0,66,8))
        if y<0:continue
        for j in range(rng.randrange(2,7)):
            u=x+rng.randrange(-2,8);v=y+rng.randrange(-3,4)
            if not (0<=u<w-5 and 0<=v<h-4):continue
            c=panel.getpixel((u,v))
            hue=tuple(round(a*.52+b*.48) for a,b in zip(c,(136,132,100)))
            cluster(ImageDraw.Draw(panel),u,v,rng.randrange(1,5),rng.randrange(1,3),hue)


damage={
    "West keep • hall front": (
        [[(4.05,9.24),(4.03,8.98),(3.91,8.90),(3.86,8.64),(3.69,8.58),(3.65,8.37)],
         [(1.74,5.23),(1.70,4.95),(1.49,4.91),(1.46,4.72),(1.29,4.60),(1.28,4.31)],
         [(1.48,4.73),(1.60,4.64),(1.65,4.43)]],
        [(1.7,5.16,.54,1.37),(3.96,5.16,.32,.94),(.71,3.54,.56,1.1)]),
    "West keep • torn east return": (
        [[(2.87,5.8),(2.93,5.54),(3.15,5.46),(3.18,5.17),(3.32,5.05),(3.26,4.80)],
         [(4.91,7.15),(4.84,6.83),(4.63,6.77),(4.59,6.52)]],
        [(3.12,5.15,.85,1.26),(1.1,4.43,.30,.62)]),
    "Moon gate": (
        [[(1.26,4.06),(1.29,3.84),(1.11,3.66),(1.08,3.47),(.87,3.45),(.82,3.23),(.68,3.12),(.63,2.89)],
         [(1.11,3.66),(1.21,3.55),(1.25,3.35)],
         [(5.69,5.79),(5.62,5.55),(5.4,5.49),(5.37,5.25),(5.18,5.15),(5.12,4.96)],
         [(6.59,1.72),(6.51,1.44),(6.27,1.42),(6.24,1.20)]],
        [(5.46,5.57,.60,1.29),(4.10,4.49,.52,.69),(1.28,3.82,.38,.99),(6.80,1.84,.85,.98)]),
    "North curtain": (
        [[(4.84,3.20),(4.79,2.89),(4.58,2.79),(4.55,2.53),(4.36,2.44),(4.33,2.21)]],
        [(4.77,3.11,.8,1.33),(7.22,2.06,1.12,.91)]),
}
for name,(x,y,width,height) in PANELS.items():
    offset=rng.randrange(512-width)
    panel=wall.crop((offset,512-height,offset+width,512))
    patina(panel,*damage[name])
    atlas.paste(panel,(x,ATLAS_SIZE-y-height))
# Paint the exposed beds with the same ashlar pigments, grain and pixel size.
# Keep a quiet centre with occasional weathering spreading from one edge.
bed_rng=random.Random(31531)
for i in range(16):
    base=shift(palette[i%len(palette)],bed_rng.randint(-5,1))
    bed=Image.new("RGB",(BED_TILE,BED_TILE),base)
    d=ImageDraw.Draw(bed)
    for j in range(34):
        x,y=bed_rng.randrange(BED_TILE),bed_rng.randrange(BED_TILE)
        cluster(d,x,y,bed_rng.randint(3,8),bed_rng.randint(2,4),
                shift(base,bed_rng.choice([-8,-5,4,7])))
    for j in range(15):
        x,y=bed_rng.randrange(BED_TILE),bed_rng.randrange(BED_TILE)
        d.line((x,y,x+bed_rng.randint(1,3),y),fill=shift(base,bed_rng.choice([-7,5])))
    if i%3==0:
        x,y=bed_rng.randint(12,34),bed_rng.randint(19,33)
        for dx,dy in [(0,0),(4,-1),(2,2),(7,1)]:
            cluster(d,x+dx,y+dy,3,2,(124,123,110))
    left=BED_ORIGIN[0]+(i%4)*BED_TILE
    bottom=BED_ORIGIN[1]+(i//4)*BED_TILE
    atlas.paste(bed,(left,ATLAS_SIZE-bottom-BED_TILE))
atlas.save(OUT/"Weathered ashlar.png")

# Sixteen individual swatches. Faces sample them in the stone's own frame.
trim = Image.new("RGB",(256,256))
tones=[(119,112,123),(117,112,123),(123,115,124),(116,111,123),
       (113,108,119),(118,110,120),(114,109,120),(121,115,124),
       (108,104,115),(111,105,117),(114,108,119),(110,106,118),
       (118,114,118),(115,111,116),(109,107,114),(113,109,117)]
for i,base in enumerate(tones):
    tile=Image.new("RGB",(64,64),base)
    d=ImageDraw.Draw(tile)
    for j in range(55):
        x,y=rng.randrange(64),rng.randrange(64)
        cluster(d,x,y,rng.randint(2,9),rng.randint(1,4),shift(base,rng.choice([-7,-5,4,6])))
    for j in range(3):
        x,y=rng.randrange(57),rng.randrange(58)
        d.line([(x,y+2),(x+2,y+2),(x+2,y+1),(x+4,y+1),(x+4,y),(x+6,y)],fill=shift(base,-10))
    trim.paste(tile,(i%4*64,i//4*64))
trim.save(OUT/"Hewn limestone.png")
