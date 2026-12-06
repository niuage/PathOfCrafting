"""Masonry atlas rectangles, measured from the lower left in paint pixels."""
PIXELS_PER_METRE = 32
ATLAS_SIZE = 1024
# Sixteen exposed stone beds in the unused upper-right quarter of the atlas.
BED_ORIGIN = (704, 736)
BED_TILE = 56
PANELS = {
    "West keep • hall front": (512, 0, 256, 352),
    "West keep • torn east return": (768, 0, 256, 352),
    "Moon gate": (0, 512, 320, 240),
    "North curtain": (320, 512, 336, 208),
}
