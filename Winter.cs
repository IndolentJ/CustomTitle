namespace CustomTitle;

public sealed class WinterOptions
{
    public bool Frost = true, Settled = false, Glints = true, Accumulate=true;
    public int Coverage = 9, FrostOpacity = 31, Depth = 2, SnowOpacity = 97, Seconds = 10;
    public int Brightness = 46, Frequency = 40, SparkSize = 24, Variation=45;
    public SnowOptions Near = Defaults();
    internal static SnowOptions Defaults() => new() { Count=10, Size=20, Speed=82, Wind=12, Sway=24, Opacity=30 };
    internal void Clamp()
    {
        Coverage = Math.Clamp(Coverage,1,20);
        FrostOpacity = Math.Clamp(FrostOpacity,0,100);
        Depth = Math.Clamp(Depth,1,12);
        SnowOpacity = Math.Clamp(SnowOpacity,0,100);
        Seconds = Math.Clamp(Seconds,10,900);
        Brightness = Math.Clamp(Brightness,0,100);
        Frequency = Math.Clamp(Frequency,1,40);
        SparkSize = Math.Clamp(SparkSize,4,36);
        Variation = Math.Clamp(Variation,0,90);
        Near ??= Defaults();
        Near.Clamp(16,48);
    }
}

// Four separate strips allow coverage changes without regenerating textures.
internal static class Winter
{
    public const int Length=1536, Width=144, Star=48;
    public static float Height(float x)
    {
        float edge = Math.Abs(2*x-1);
        float roll = .78f + .09f*MathF.Sin(17*x) + .06f*MathF.Cos(41*x)
            + .032f*MathF.Sin(95*x) + .018f*MathF.Cos(155*x);
        return roll*Math.Clamp((edge-.20f)*2.6f,0,1)*(.55f+.45f*edge);
    }

    public static byte[] Strip(int side)
    {
        bool vertical = side is 2 or 3, reverse = side is 1 or 3 or 4;
        var data = new byte[Length*Width*4];
        var r = new Random(151+side);
        void Ink(int x,int y,float a, int shade=0)
        {
            if (x<0 || x>=Length || y<0 || y>=Width) return;
            int k = reverse ? Width-1-y : y;
            int p = 4*(vertical ? x*Width+k : k*Length+x);
            byte alpha = (byte)(255*Math.Clamp(a,0,1));
            if(alpha<=data[p+3]) return;
            data[p]=255;
            data[p+1]=(byte)(248-shade/2);
            data[p+2]=(byte)(231-shade);
            data[p+3]=alpha;
        }
        for(int i=0;i<Length;i++)
        {
            float x=i/(Length-1f), edge=Math.Abs(2*x-1);
            float height=Height(x)*Width;
            float extent=Width*(.44f+.39f*edge*edge+.07f*MathF.Sin(x*38+side)+.04f*MathF.Cos(x*93));
            for(int j=0;j<Width;j++)
            {
                if(side==4)
                {
                    if(height<=0) continue;
                    float d=height-j;
                    Ink(i,j,Math.Clamp(d/5,0,1)*(.93f+.07f*r.NextSingle()),(int)Math.Clamp(d*.48f-6,0,40));
                }
                else
                {
                    float veil=Math.Max(0,1-j/extent);
                    float weight=vertical ? 1 : side==1 ? Math.Clamp((edge-.22f)*2,0,1) : .48f+.52f*edge;
                    Ink(i,j,veil*veil*weight*(.48f+.5f*r.NextSingle()));
                }
            }
        }
        if(side==4) return data;
        // Fern-like dendrites. Twin barbs branch at sixty degrees.
        void Branch(float x,float y,float angle,float length,int level)
        {
            float dx=MathF.Sin(angle),dy=MathF.Cos(angle);
            for(float t=0;t<length;t+=.6f)
                Ink((int)(x+t*dx),(int)(y+t*dy),(.94f-.47f*t/length)*(level==0?.75f:1));
            if(level==0) return;
            for(float f=.26f;f<.84f;f+=.16f)
                foreach(int sign in new[]{-1,1})
                    Branch(x+f*length*dx,y+f*length*dy,angle+sign*1.047f,length*(1-f)*.56f,level-1);
        }
        for(int i=0;i<92;i++)
        {
            float x=r.NextSingle(),edge=Math.Abs(2*x-1);
            if(side==1 && edge<.42f) continue;
            Branch(x*Length,0,r.NextSingle()*1.6f-.8f,(18+108*r.NextSingle())*(.27f+.73f*edge*edge),2);
        }
        return data;
    }

    public static byte[] Glint()
    {
        var data=new byte[Star*Star*4];
        for(int i=0;i<Star*Star;i++)
        {
            float x=Math.Abs((i%Star+.5f)*2/Star-1),y=Math.Abs((i/Star+.5f)*2/Star-1);
            float rays=MathF.Exp(-25*Math.Min(x,y))*Math.Max(0,1-Math.Max(x,y));
            data[4*i]=data[4*i+1]=data[4*i+2]=255;
            data[4*i+3]=(byte)(255*Math.Min(1,1.45f*rays+.65f*MathF.Exp(-18*(x*x+y*y))));
        }
        return data;
    }

    public static (Rect Bounds,int Light) Sparkle(Rect a,WinterOptions o,double age,double pulses)
    {
        if(!o.Glints) return default;
        double k=Math.Floor(pulses);
        double t=(pulses-k)*60/o.Frequency;
        if(t>=1.2) return default;
        float factor=1+o.Variation/100f*(float)(2*((k*.754877666+.5)%1)-1);
        float size=Math.Min(a.W/1920,a.H/1080)*o.SparkSize*factor;
        float u=(float)((k*.618033989+.17)%1);
        float x=(float)((k*.41421356+.11)%1)*.31f;
        if(k%2==1) x=1-x;
        float y;
        if(o.Settled && o.SnowOpacity>0 && (!o.Frost || o.FrostOpacity==0 || k%3==0))
            y=1-Band(a,4,o,age).H/a.H*Height(x)*.92f;
        else
        {
            float inset=(.05f+.22f*u)*o.Coverage/100;
            if(k%3==1) y=inset;
            else { x=x<.5f?inset:1-inset; y=.04f+.92f*u; }
        }
        float left=Math.Clamp(a.W*x-size/2,0,a.W-size);
        float top=Math.Clamp(a.H*y-size/2,0,a.H-size);
        double shine=Math.Pow(Math.Sin(Math.PI*t/1.2),3);
        return (new(a.X+left,a.Y+top,size,size),(int)(255*shine*o.Brightness/100));
    }

    public static Rect Band(Rect a,int side,WinterOptions o,double seconds)
    {
        float w=a.W*o.Coverage/100, h=a.H*o.Coverage/100;
        float growth=o.Accumulate ? (float)Math.Clamp(seconds/o.Seconds,0,1) : 1;
        float depth=a.H*o.Depth/100*growth;
        return side switch {
            0=>new(a.X,a.Y,a.W,h), 1=>new(a.X,a.Y+a.H-h,a.W,h),
            2=>new(a.X,a.Y,w,a.H), 3=>new(a.X+a.W-w,a.Y,w,a.H),
            _=>new(a.X,a.Y+a.H-depth,a.W,depth)
        };
    }
}
