"""Mesh-fitted pigment masks for The Hollow. Run with Python/Pillow to bake the Unity PNGs.
UVs and the atlas writer share texel centres, gutters and variant numbering.
"""
from pathlib import Path
from random import Random

SIZE = {"Door": (12, 80), "Weatherboard": (112, 10), "Slate": (24, 28),
        "Glass": (22, 30), "Masonry": (32, 14), "Birch": (32, 56), "Needles": (48, 36)}
GUTTER = 3
INKS = {
    "Door": "685950 79695e 6a5a55 75655c a096a2 463340",
    "Weatherboard": "726878 807383 695e70 796b78 655f72 887984 897076 9a8c95 8d8391 4f4848 4c3944",
    "Slate": "343047 3c374f 302d44 403b51 353047 2d293e 443e55 39344b",
    "Glass": "ffb952E ffc761E ffae48E 34344b",
    "Masonry": "885c61 98676b 825763 795563 895b60 976568 7d5661 a57272",
    "Birch": "aeb0b8 bdafad aaa1ae c4b6b0 5d4850",
    "Needles": "954d43 a25444 89434a ad5b48 783c43 914a40",
}
FAMILY = {ink: family for family, inks in INKS.items() for ink in inks.split()}


def atlas_uv(family, tile, u, v):
    w, h = SIZE[family]
    sx, sy = w + 2*GUTTER, h + 2*GUTTER
    return (((tile % 4)*sx + GUTTER + .5 + (w-1)*max(0, min(1, u))) / (4*sx),
            ((tile // 4)*sy + GUTTER + .5 + (h-1)*max(0, min(1, v))) / (2*sy))


def bind_blender_material(mat, ink, project):
    """Use the same UV sheet and sRGB paint as the Unity material in the editable master."""
    import bpy
    kind = FAMILY.get(ink)
    if not kind:
        return
    path = project/"Assets/Hollow/Textures"/(kind+".png")
    # Use the known master location even when the generator is run in a fresh Blender session.
    image = bpy.data.images.get("Hollow surface - "+kind)
    if not image:
        image = bpy.data.images.load(str(path), check_existing=True)
        image.name = "Hollow surface - "+kind
    image.filepath = "//../../Assets/Hollow/Textures/"+kind+".png"
    nodes, links = mat.node_tree.nodes, mat.node_tree.links
    bsdf = nodes.get("Principled BSDF")
    tex = nodes.get("Surface sheet") or nodes.new("ShaderNodeTexImage")
    tex.name,tex.image,tex.interpolation = "Surface sheet",image,"Closest"
    tex.location = (-620,120)
    paint = nodes.get("Paint tint") or nodes.new("ShaderNodeMixRGB")
    paint.name,paint.blend_type = "Paint tint","MULTIPLY"
    paint.inputs[0].default_value = 1
    lift = 1.9 if kind=="Slate" else 1.27 if kind=="Birch" else 1.55
    tint = [min(1,int(ink[j:j+2],16)/255*lift) for j in (0,2,4)]
    paint.inputs[2].default_value = (*[((v+.055)/1.055)**2.4 if v>.04045 else v/12.92 for v in tint],1)
    paint.location = (-320,120)
    links.new(tex.outputs["Color"],paint.inputs[1])
    links.new(paint.outputs["Color"],bsdf.inputs["Base Color"])
    if ink.endswith("E"):
        links.new(paint.outputs["Color"],bsdf.inputs["Emission Color"])


def paint_face_noise(image, kind, variant, base):
    """Lay two scales of quantized noise under the hand-painted cuts and rims."""
    from PIL import Image
    cluster = {"Door": (2, 7), "Weatherboard": (6, 2), "Slate": (3, 3)}
    if kind not in cluster:
        return
    w, h = image.size
    dx, dy = cluster[kind]
    rng = Random(f"hollow/{kind}/{variant}")

    def field(width, height):
        samples = Image.new("L", (width, height))
        samples.putdata([rng.randrange(256) for _ in range(width * height)])
        return samples.resize((w, h), Image.Resampling.BILINEAR).load()

    broad = field(max(2, w // dx), max(2, h // dy))
    fine = field(max(2, 2*w // dx), max(2, 2*h // dy))
    pixels = image.load()
    for y in range(1, h-1):
        for x in range(1, w-1):
            signal = .63*broad[x,y] + .28*fine[x,y] + .09*rng.randrange(256)
            shade = round((signal-127.5)/22)
            pixels[x,y] = base + 5*shade


def panel_image(kind, i):
    from PIL import Image, ImageDraw
    w, h = SIZE[kind]
    # Values modulate the original Unity paint. The edge accents share the scene lighting.
    base = {"Door": 164, "Weatherboard": 161, "Slate": 157, "Glass": 207,
            "Masonry": 155, "Birch": 188, "Needles": 158}[kind]
    image = Image.new("L", (w, h), base)
    paint_face_noise(image, kind, i, base)
    pen = ImageDraw.Draw(image)
    line, poly, rect = pen.line, pen.polygon, pen.rectangle
    # Paint the quiet face detail first; the existing rim, seam and knot masks go over it.
    rng = Random(91+i)
    if kind == "Door":
        for band in range(4):
            x = rng.randrange(3,9)
            y = band*18+rng.randrange(3,9)
            length = rng.randrange(7,15)
            shade = base + (-8,5,-5,7)[band]
            line([(x,y),(x,y+length//2),(x+1,y+length//2+2),(x+1,y+length)],shade)
        # Five narrow timbers. One warm arris, a shaded opposite return and an occasional check.
        rect((0, 0, 1, h-1), 202)
        line([(0, 3+i), (0, 40+(i*7)%28)], 237)
        line([(1, 10+i*2), (1, 24+i*2)], 215)
        line([(w-2, 1), (w-2, h-2)], 142)
        line([(w-1, 0), (w-1, h-1)], 105)
        line([(2, 0), (w-3, 0)], 192)
        # Broad, stepped runout follows the length of the board.
        x = (4, 6, 4, 7, 5, 6, 4, 5)[i]
        y = (12, 38, 53, 7, 26, 44, 32, 18)[i]
        poly([(x, y), (x+1, y+8), (x+1, y+18), (x, y+24)], 150)
        if i in (1, 4, 6):
            line([(x, y+9), (x-1, y+12), (x, y+15)], 132)
        line([(0, h-1), (w-1, h-1)], 126)
    elif kind == "Weatherboard":
        top = 2+i%2
        for band in range(4):
            x = band*27+rng.randrange(3,12)
            y = rng.randrange(top+1,7)
            length = rng.randrange(9,20)
            shade = base + (6,-7,4,-5)[band]
            line([(x,y),(x+length//2,y),(x+length//2+2,y+1),(x+length,y+1)],shade)
        rect((0, 0, w-1, top-1), 135)
        start = (7, 44, 23, 1, 57, 32, 15, 42)[i]
        line([(0,h-2), (w-1,h-2)], 180)
        line([(start,h-2), (min(110,start+32+i%4*4),h-2)], 207)
        line([(0,h-1), (w-1,h-1)], 123)
        line([(start+8,top+2), (start+23,top+2), (start+24,top+1),
              (start+33,top+1)], 150)
        if i in (2, 6):
            line([(75,5),(79,4),(85,4),(88,5),(81,5)], 142)
    elif kind == "Slate":
        for band in range(3):
            x = rng.randrange(2,15)
            y = 10+band*4+rng.randrange(2)
            length = rng.randrange(3,8)
            # Short cleavage planes have a broken diagonal and a slightly thicker heel.
            poly([(x,y+1),(x+2,y),(x+length,y-1),(x+length-1,y),
                  (x+2,y+1)],base + (-7,6,-5)[(band+i)%3])
        # An overlapping tile reads through its cast shadow and its worn, chipped lower lip.
        poly([(0,0),(23,0),(23,5+i%3),(12,5+i%3),(10,7+i%2),(0,7+i%2)], 139)
        start = (1,4,0,9,2,6,12,3)[i]
        end = (15,21,10,22,18,16,22,13)[i]
        line([(1,26),(22,26)], 178)
        line([(start,25),(end,25)], 214)
        line([(start+1,24),(min(end,start+4),24)], 228)
        line([(0,27),(23,27)], 114)
        if i in (0,3,6):
            line([(20,27),(19,25),(19,23),(18,22)], 122)
        if i in (1,4,7):
            line([(3,17+i%3),(7,17+i%3),(9,16+i%3)], 173)
    elif kind == "Glass":
        rect((0,0,1,h-1), 167)
        rect((2,0,w-1,1), 179)
        poly([(1,h-4),(w-2,h-12),(w-2,h-8),(4,h-2),(1,h-2)], 216)
        if i%3 != 0:
            x,y = 4+i%3, 9+i%7
            line([(x,y),(x+2,y),(x+3,y-1),(x+5,y-1)], 242)
    elif kind == "Masonry":
        rect((0,h-2,w-1,h-1), 132)
        line([(2,1),(13+i%5,1)], 190)
        line([(1,2),(1,5+i%3)], 177)
        if i%3==0:
            poly([(w-7,0),(w-1,0),(w-1,4),(w-4,3)], 140)
        if i in (1,5):
            line([(9,9),(12,9),(13,8),(15,8)], 145)
    elif kind == "Birch":
        # Exposed pale bark and sparse lenticels; the trunk already has modeled peel marks.
        for x,y,length in [(4+i,12+i%4,5), (17-i%4,36+i%5,8), (22,49,4)]:
            line([(x,y),(x+length,y),(x+length+1,y-1)], 146)
            line([(x+1,y+1),(x+length-1,y+1)], 210)
    elif kind == "Needles":
        # Layer-specific drooping bough silhouettes; leave open space between them.
        points=[(0,26),(6,27),(10,24),(16,27),(21,24),(27,28),(33,25),(38,27),(43,24),(47,26)]
        poly(points+[(47,35),(0,35)], 142)
        for x,y,length in [(3+i%4,24,6), (20+i%5,26,8), (35+i%3,23,5)]:
            line([(x,y-2),(x+2,y-1),(x+4,y-1),(x+length,y+1)], 182)
        if i%2==0:
            line([(15,17),(18,19),(22,19)], 169)
    return image.convert("RGB")


def bake():
    from PIL import Image
    target = Path(__file__).resolve().parents[2]/"Assets/Hollow/Textures"
    for kind,(w,h) in SIZE.items():
        sx,sy=w+2*GUTTER,h+2*GUTTER
        sheet=Image.new("RGB",(4*sx,2*sy))
        for tile in range(8):
            image=panel_image(kind,tile)
            # Extrude all four edges for mip sampling, including the corner gutters.
            padded=Image.new("RGB",(sx,sy))
            src, dst=image.load(), padded.load()
            for y in range(sy):
                for x in range(sx):
                    dst[x,y]=src[min(w-1,max(0,x-GUTTER)),min(h-1,max(0,y-GUTTER))]
            sheet.paste(padded,((tile%4)*sx,(1-tile//4)*sy))
        sheet.save(target/(kind+".png"))


if __name__ == "__main__":
    bake()
