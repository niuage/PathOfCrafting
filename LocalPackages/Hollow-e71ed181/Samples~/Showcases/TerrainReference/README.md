# Native reference demonstrations

Open **Native Terrain Demo** (the original saved flat terrain) or **Native Preset
Demo** (the original two sculpted chunks). Press Play. Q/E rotate the orthographic
camera by 45 degrees with the source half-second cubic easing. R toggles the
optional 15-degree/second automatic orbit, enabled by default. These examples
coexist with Demos/TerrainShowcase and Demos/PaletteShowcase.

Source data comes from Yūgen's Terrain Authoring Toolkit revision
428f7ef22bff58000e9c4733a0ed92cbfbfcf9c6, exported using Godot4.6. The supplied
Source/NativeResources.json records every saved height, ground/wall material,
grass mask, chunk shape, camera projection, source texture reference and image
checksum. Its source revision, Godot binary and export-script checksums are
included. Noise generation finishes before image extraction. Native .tres recipes
are retained alongside their lossless PNGs; they are reference data for Godot,
not scripts or runtime import requirements for Unity.

Core GrassSprite.png is an unchanged copy of the original source PNG. GrassLeafSprite.png
records Godot's decoded imported sprite; native import used compressed pixels.
GrassTerrainNoise.png / WallNoiseTexture.png retain every generated 512×512 L8 grass/wall noise pixel. Terrain
images import as sRGB, point filtered and lossless without mipmaps. Arrays preserve
their native resolution and convert top-origin rows explicitly; CPU grass sampling
retains native source dimensions. Ridge and wind images keep their separate linear
sampling contracts. Flat Toon uses solid colors; Biomes - Icey uses the actual
native noise instead of the former 128×128 Unity Perlin substitute.

The portable core includes the original MIT notice in
Resources/TerrainAuthoring/SourceLicense.txt, FastNoiseLite's MIT notice beside
its source, and no dependency on PixelDemo or Assets/ThirdParty. Reference camera
controls explicitly depend on Unity Input System. Core rendering requires URP.
See Documentation/TerrainAuthoring/PortablePackageManifest.txt for exact files.
