using System;

namespace Eloise.Grass
{
    [Serializable]
    public sealed class GrassBrushSettings
    {
        public float radius = 1.5f;
        public float density = 60;
        public float strength = 1;
        public float softness = .4f;
        public float maximumSlope = 45;
        public bool erase;
    }
}
