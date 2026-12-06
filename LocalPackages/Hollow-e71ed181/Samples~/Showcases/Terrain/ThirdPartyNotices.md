# Third-party notices

FastNoiseLite C# version 1.1.0, Jordan Peck and contributors, MIT license.
Original: https://github.com/Auburn/FastNoiseLite/blob/v1.1.0/CSharp/FastNoiseLite.cs

Runtime/ThirdParty/FastNoiseLite.cs retains the full license. Adaptations are
namespace TerrainAuthoring.Noise and explicit single-operation float helpers to
preserve native arithmetic under Unity Mono. Equations, integer hashing and
tables are unchanged. The pinned, reproducible semantic rewriter is in
Tools/TerrainAuthoring/FastNoisePrecision. TerrainNoiseSettings matches
the Godot 4.6 wrapper defaults and independent domain-warp generator:
https://github.com/godotengine/godot/blob/4.6-stable/modules/noise/fastnoise_lite.cpp
https://github.com/godotengine/godot/blob/4.6-stable/modules/noise/fastnoise_lite.h

The original terrain toolkit license and attribution remain in ThirdParty assets.
