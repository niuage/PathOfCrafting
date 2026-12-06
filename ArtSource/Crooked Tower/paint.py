"""Paint the Crooked Tower atlas in sRGB. Run with Python and Pillow."""
from pathlib import Path
from random import Random

ROOT = Path(__file__).resolve().parents[2]
DEST = ROOT / 'Assets/Hollow/Crooked Tower/Tower pigments.png'
# Atlas rows and face sizes in texels. Each variant has a four-pixel bleed.
PANELS = {
    'fieldstone': (0, 40, 22, (127, 120, 128)),
    'trimstone': (32, 38, 22, (105, 102, 119)),
    'slate': (64, 34, 30, (63, 61, 82)),
    'wood': (112, 16, 86, (82, 65, 73)),
    'door': (208, 14, 86, (89, 92, 83)),
    'plaster': (304, 48, 48, (151, 139, 137)),
    'copper': (368, 24, 34, (113, 90, 67)),
    'iron': (416, 16, 52, (62, 57, 69)),
    'dark': (480, 28, 19, (49, 44, 54)),
}
def color(base, v):
    return tuple(max(0, min(255, round(c + v * s))) for c, s in zip(base,(1,.94,.89)))

def panel(kind, k, w, h, palette):
    from PIL import Image, ImageDraw
    r = Random(213 + k*733 + sum(map(ord,kind)))
    delta = (0,5,-4,2,-5,6,-2,3)[k]
    base = color(palette, delta)
    if kind=='fieldstone':
        tints=[(3,2,-2),(-2,1,1),(3,1,-2),(0,0,0),(-5,-1,3),(3,3,1),(-2,-2,3),(2,0,-1)]
        base=tuple(c+t for c,t in zip(base,tints[k]))
    im = Image.new('RGB',(w,h),base)
    d = ImageDraw.Draw(im)
    timber = kind in ('door','wood')
    for _ in range(w*h//13):
        x,y = r.randrange(w),r.randrange(h)
        dx,dy = (r.choice([0,0,1]), r.randint(2,8)) if timber else (r.randint(1,4), r.randint(0,2))
        shade = color(base,r.choice([-5,-3,3,5]))
        d.rectangle((x,y,x+dx,y+dy),fill=shade)
        if dx>1: d.line((x+1,y-1,x+dx-1,y-1),fill=shade)
    if timber:
        d.line((0,0,0,h),fill=color(base,14))
        d.line((w-1,0,w-1,h),fill=color(base,-17))
        d.line((1,7+k,1,29+k),fill=color(base,20))
        x=r.randrange(3,w-4)
        d.line([(x,h-1),(x,h-8),(x+1,h-10),(x+1,h-r.randrange(14,32))],fill=color(base,-14))
        if k in (1,4,7):
            y=r.randrange(19,h-22)
            d.line([(x,y-11),(x,y-4),(x-2,y),(x-2,y+5),(x,y+9),(x,y+16)],fill=color(base,-10))
            d.ellipse((x-1,y-1,x+2,y+5),fill=color(base,-19),outline=color(base,7))
    if kind in ('slate','fieldstone','trimstone'):
        d.line((1,0,w-1,0),fill=color(base,-8 if kind=='slate' else 11))
        d.line((w-1,1,w-1,h-1),fill=color(base,-12))
        edge=h-2 if kind=='slate' else 1
        d.line((1,edge,w-3,edge),fill=color(base,14))
        d.line((2+k,edge,8+2*k,edge),fill=color(base,23))
        d.line((0,h-1,w-1,h-1),fill=color(base,-12))
        if k in (1,3,6):
            x=w//2+k
            d.polygon([(x-2,h-1),(x,h-4),(x+3,h-2),(x+4,h-1)],fill=color(base,-17))
            d.line([(x,h-4),(x+1,h-6),(x+1,h-8),(x+3,h-10)],fill=color(base,-10))
        if kind!='slate' and k in (2,5):
            d.polygon([(0,2),(4,0),(9,0),(5,2),(2,5),(0,5)],fill=color(base,18))
    return im

if __name__ == '__main__':
    from PIL import Image
    atlas = Image.new('RGB',(512,512))
    for kind,(row,w,h,palette) in PANELS.items():
        for k in range(8):
            im=panel(kind,k,w,h,palette)
            x,y=k*64+4,row+4
            # Extend the actual perimeter colour into its gutter for mip filtering.
            atlas.paste(im.resize((w+8,h+8),Image.Resampling.NEAREST),(x-4,y-4))
            atlas.paste(im,(x,y))
    atlas.save(DEST)

