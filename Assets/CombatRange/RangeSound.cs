using UnityEngine;

namespace Hollow.Combat
{
    // Short synthesized transients keep casts, cuts and impacts distinct in a rapid volley.
    public sealed class RangeSound
    {
        readonly AudioSource source;
        readonly AudioClip bolt, skip, weave, swing, stab, tap, thump;

        public RangeSound(AudioSource output)
        {
            source=output;
            bolt=Make("Spark",.11f,720,290,.21f);
            skip=Make("Skip",.12f,300,680,.12f);
            weave=Make("Wisps",.13f,570,900,.13f);
            swing=Make("Hew",.16f,240,52,.88f);
            stab=Make("Needles",.10f,430,145,.67f);
            tap=Make("Wood tap",.095f,186,64,.60f);
            thump=Make("Wood thump",.16f,147,42,.71f);
        }

        static AudioClip Make(string name,float seconds,float start,float end,float grit)
        {
            const int rate=24000;
            float[] pcm=new float[Mathf.CeilToInt(rate*seconds)];
            double phase=0;
            float noise=0;
            var random=new System.Random(42);
            for (int i=0;i<pcm.Length;i++)
            {
                float t=(float)i/pcm.Length;
                float freq=Mathf.Lerp(start,end,1-(1-t)*(1-t));
                phase+=freq*2*System.Math.PI/rate;
                noise=Mathf.Lerp(noise,(float)random.NextDouble()*2-1,.52f-.40f*t);
                float tone=(float)(System.Math.Sin(phase)+.28*System.Math.Sin(2.04*phase));
                float env=Mathf.Min(1,t*38)*(1-t)*(1-t)*(1-t);
                pcm[i]=Mathf.Lerp(tone,noise*2.1f,grit)*env*.60f;
            }
            var clip=AudioClip.Create(name,pcm.Length,1,rate,false);
            clip.SetData(pcm,0);
            return clip;
        }

        public void Cast(Trajectory path)
        {
            var clip=path switch { Trajectory.Cleave=>swing, Trajectory.Thrust=>stab,
                Trajectory.Skip=>skip, Trajectory.Weave=>weave, _=>bolt };
            source.PlayOneShot(clip,.40f);
        }
        public void Impact(bool heavy) => source.PlayOneShot(heavy ? thump : tap,heavy ? .78f : .59f);
        public void Dispose()
        {
            foreach (var clip in new[]{bolt,skip,weave,swing,stab,tap,thump}) Object.Destroy(clip);
        }
    }
}
