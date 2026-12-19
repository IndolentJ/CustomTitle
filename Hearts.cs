namespace CustomTitle;

public sealed class HeartOptions
{
    public bool Enabled=true;
    public float X=57.5f,Y=31.34521f;
    public int Count=10,Size=53,Opacity=72,Rise=19,Spread=97,Sway=14,Interval=7,Duration=3;
    public int Depth=78,Bloom=68,Glass=74,Tilt=36;
    public int Tint=0xFF6299;
    public int Sparks=12,TrailSize=26;
    public bool RandomTiming=true;
    public int Longest=12, Pink=48, HaloWidth=145, Softness=70, TrailBrightness=138;
    public int SizeVariation=60, Turn=32, Acceleration=42, Fade=34;
    internal void Clamp()
    {
        X=float.IsFinite(X)?Math.Clamp(X,0,100):58;
        Y=float.IsFinite(Y)?Math.Clamp(Y,0,100):36;
        Count=Math.Clamp(Count,1,Hearts.Max);
        Size=Math.Clamp(Size,10,96);
        Opacity=Math.Clamp(Opacity,0,100);
        Rise=Math.Clamp(Rise,1,65);
        Spread=Math.Clamp(Spread,0,240);
        Sway=Math.Clamp(Sway,0,100);
        Duration=Math.Clamp(Duration,1,12);
        Interval=Math.Clamp(Interval,Duration,60);
        Longest=Math.Clamp(Longest,Interval,60);
        Pink=Math.Clamp(Pink,0,100); HaloWidth=Math.Clamp(HaloWidth,50,200);
        Softness=Math.Clamp(Softness,0,100); TrailBrightness=Math.Clamp(TrailBrightness,0,200);
        SizeVariation=Math.Clamp(SizeVariation,0,85); Turn=Math.Clamp(Turn,0,90);
        Acceleration=Math.Clamp(Acceleration,0,95); Fade=Math.Clamp(Fade,5,75);
        Tint&=0xFFFFFF;
        Sparks=Math.Clamp(Sparks,0,Hearts.Motes);
        TrailSize=Math.Clamp(TrailSize,10,65);
        Depth=Math.Clamp(Depth,0,100); Bloom=Math.Clamp(Bloom,0,100);
        Glass=Math.Clamp(Glass,0,100); Tilt=Math.Clamp(Tilt,0,65);
    }
}

internal sealed class BurstClock
{
    private double roll=Random.Shared.NextDouble();
    public double Elapsed { get; private set; }
    public double Period(HeartOptions h)=>h.Interval+(h.RandomTiming?roll*(h.Longest-h.Interval):0);
    public void Replay() { Elapsed=0; roll=Random.Shared.NextDouble(); }
    public void Advance(double seconds,HeartOptions h)
    {
        if(!h.Enabled) return;
        Elapsed+=seconds;
        var period=Period(h);
        if(Elapsed>=period)
        {
            Elapsed=Elapsed-period<.11?Elapsed-period:0;
            roll=Random.Shared.NextDouble();
        }
    }
}

internal static class Hearts
{
    public const int Max=16,Side=96,Motes=16;
    // Half-profile in the supplied reference's proportions. Mirror about the centre.
    private static readonly System.Numerics.Vector2[] Profile=Build();
    private static System.Numerics.Vector2[] Build()
    {
        var points=new List<System.Numerics.Vector2>{new(0,-54)};
        void Curve(System.Numerics.Vector2 b,System.Numerics.Vector2 c,System.Numerics.Vector2 end)
        {
            var a=points[^1];
            for(int j=1;j<=16;j++)
            {
                float t=j/16f,u=1-t;
                points.Add(a*(u*u*u)+b*(3*u*u*t)+c*(3*u*t*t)+end*(t*t*t));
            }
        }
        Curve(new(12,-74),new(29,-84),new(50,-84));
        Curve(new(84,-84),new(103,-62),new(103,-29));
        Curve(new(103,15),new(48,60),new(0,84));
        return points.ToArray();
    }

    private static float Distance(System.Numerics.Vector2 p)
    {
        p.X=Math.Abs(p.X);
        float best=float.MaxValue;
        bool inside=false;
        var a=Profile[0];
        for(int i=1;i<Profile.Length;i++)
        {
            var b=Profile[i];
            var v=b-a;
            var q=p-a;
            if((a.Y>p.Y)!=(b.Y>p.Y) && q.X<v.X*q.Y/v.Y) inside=!inside;
            var d=q-v*Math.Clamp(System.Numerics.Vector2.Dot(q,v)/v.LengthSquared(),0,1);
            best=Math.Min(best,d.LengthSquared());
            a=b;
        }
        return MathF.Sqrt(best)*(inside?-1:1);
    }

    public static byte[] Sprite(int tint,int index=0,int tilt=36,int glass=74,int pink=48,int brightness=138)
    {
        bool lead=index==0;
        float turn=tilt*.0174533f*MathF.Sin(index*2.4f);
        var rot=System.Numerics.Matrix3x2.CreateRotation(turn);
        byte[] pixels=new byte[Side*Side*4];
        for(int i=0;i<Side*Side;i++)
        {
            var p=System.Numerics.Vector2.Transform(new System.Numerics.Vector2(
                i%Side+.5f-Side/2,i/Side+.5f-Side/2)*3.65f,rot);
            float d=Distance(p);
            float core=1/(1+MathF.Exp(d/(lead?1.9f:4.2f)));
            float halo=MathF.Exp(-Math.Max(0,d)/(lead?22:14));
            float hot=MathF.Exp(-p.LengthSquared()/2350);
            float white=lead ? .95f*core+.23f*halo+.3f*hot : .27f+.36f*core+.17f*hot;
            if(lead) white-=pink*.012f*(1-hot)*Math.Clamp(1+d/60,0,1);
            else white+=Math.Max(0,brightness-100)*.002f;
            white=Math.Clamp(white,0,1);
            for(int j=0;j<3;j++)
            {
                int channel=(tint>>(j*8))&255;
                if(j==0) channel=Math.Min(255,channel+42);
                pixels[4*i+j]=(byte)(channel+(255-channel)*white);
            }
            float alpha=core*(1-glass*(lead?.00065f:.0036f))+(1-core)*halo*(lead?.49f:.27f);
            pixels[4*i+3]=(byte)(255*alpha);
        }
        return pixels;
    }


    public static (Rect Bounds,int Alpha) Sample(int i,double time,Rect image,Rect area,HeartOptions o)
    {
        bool spark=i>=Max;
        if(!o.Enabled || (spark?i-Max>=o.Sparks:i>=o.Count)) return default;
        float t=(float)time/o.Duration;
        float stagger=i==0?0:.085f+.27f*((i*13)%31)/31f;
        float p=(t-stagger)/(i==0?.86f:.64f);
        if(p<=0 || p>=1) return default;
        float scale=Math.Min(area.W/1920,area.H/1080);
        float direction=MathF.Sin(i*2.4f);
        float depth=o.Depth/100f;
        float perspective=1/(1-depth*p*(i==0?.39f:.38f*MathF.Cos(i*4)));
        float travel=p*(1-o.Acceleration*.01f*(1-p));
        float variation=.78f*(1+o.SizeVariation*.01f*(2*((i*7)%11)/10f-1));
        float fraction=i==0?1:spark?.38f*variation:o.TrailSize/100f*variation;
        float size=o.Size*1.7f*scale*perspective*fraction*Math.Min(1,.23f+5*p);
        float drift=i==0?0:direction*o.Spread*.52f*p+o.Sway*MathF.Sin(p*6+i*2)*p;
        float x=image.X+image.W*o.X/100+scale*drift;
        float y=image.Y+image.H*o.Y/100-area.H*o.Rise/100*travel*(i==0?1:.73f+.20f*MathF.Cos(i*1.8f));
        float margin=Math.Min(Math.Min(x-area.X,area.X+area.W-x),Math.Min(y-area.Y,area.Y+area.H-y));
        float tail=Math.Clamp((1-p)*100/o.Fade,0,1);
        float fade=Math.Clamp((margin-size/2)/(.22f*size),0,1)*Math.Min(p*7,tail*tail*(3-2*tail));
        if(spark) fade*=.55f+.45f*MathF.Sin(13*p+i);
        float gain=i==0?1.33f:spark?1:o.TrailBrightness*.01f;
        return (new(x-size/2,y-size/2,size,size),(int)(255*fade*Math.Min(1,o.Opacity/100f*gain)));
    }
}
