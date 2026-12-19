#nullable enable
using System.Text.Json;
namespace CustomTitle;

public class Scene
{
    public bool Background=true, ShowLogo;
    public MenuColours Colours=new();
    public MenuColours? SavedCustom;
    public SnowOptions Snow=new();
    public WinterOptions Winter=new();
    public HeartOptions Hearts=new();
    // Initialise after deserialization so populating an existing list never doubles the bulbs.
    public Lighting Lights=null!;
    public Scaling Mode=Scaling.Fill;
    public string File="";
    private static readonly JsonSerializerOptions Json=new(){IncludeFields=true};
    public Scene Snapshot()=>JsonSerializer.Deserialize<Scene>(JsonSerializer.Serialize<Scene>(this,Json),Json)!;
    public void Apply(Scene source)
    {
        var s=source.Snapshot();
        Background=s.Background; ShowLogo=s.ShowLogo; Colours=s.Colours; SavedCustom=s.SavedCustom;
        Snow=s.Snow; Winter=s.Winter; Hearts=s.Hearts; Lights=s.Lights; Mode=s.Mode; File=s.File;
        Normalise();
    }
    public void Normalise()
    {
        (Snow??=new()).Clamp(); (Winter??=new()).Clamp(); (Hearts??=new()).Clamp();
        (Colours??=new()).Clamp(); (Lights??=Lighting.Festive()).Clamp();
        if(!Enum.IsDefined(Mode)) Mode=Scaling.Fill;
    }
}

public sealed class Theme
{
    public string Name="";
    public Scene Look=new();
    public bool Annual;
    public int From=1201,Through=1231;
    public static bool Valid(int day)=>day is >=101 and <=1231 && day%100>=1 &&
        day%100<=DateTime.DaysInMonth(2000,day/100);
    public bool Matches(int day)=>Annual && Valid(From) && Valid(Through) &&
        (From<=Through ? day>=From && day<=Through : day>=From || day<=Through);
}

public sealed class Schedule
{
    public List<Theme> Themes=new();
    public bool Enabled;
    public Scene? Previous;
    public string Active="";
    public bool Update(Scene scene,DateTime date)
    {
        var t=Enabled?Themes.FirstOrDefault(x=>x.Matches(date.Month*100+date.Day)):null;
        if((t?.Name??"")==Active) return false;
        if(t==null)
        {
            if(Previous!=null) scene.Apply(Previous);
            Previous=null; Active="";
        }
        else
        {
            Previous??=scene.Snapshot();
            scene.Apply(t.Look); Active=t.Name;
        }
        return true;
    }
}

public sealed class Lamp
{
    public float X=50,Y=50;
    public int Size=75, Power=65, Speed=25, Pulse=85, Colour=0xFFDB75;
    public bool Enabled=true;
    public void Clamp()
    {
        X=float.IsFinite(X)?Math.Clamp(X,0,100):50;
        Y=float.IsFinite(Y)?Math.Clamp(Y,0,100):50;
        Size=Math.Clamp(Size,8,900); Power=Math.Clamp(Power,0,100);
        Speed=Math.Clamp(Speed,1,120); Pulse=Math.Clamp(Pulse,0,100);
        Colour&=0xffffff;
    }
}

public sealed class Lighting
{
    public const int Max=20;
    public bool Enabled=true;
    public Lamp Lantern=new(){X=81.13208f,Y=33.308716f,Size=535,Power=39,Speed=11,Pulse=68,Colour=0xFFAC36};
    public List<Lamp> Bulbs=new();
    public static Lighting Festive()
    {
        var l=new Lighting();
        // Centres measured in the 2560 x 1440 Fill view, mapped back into the source.
        var rect=Rect.Compute(2560,1440,1701,925,Scaling.Fill);
        (int x,int y)[] centres=[(1912,118),(1968,142),(2020,160),(2198,182),(2303,178),
            (2414,160),(2525,138),(2172,377),(2305,378),(2438,372),(2550,361),
            (752,126),(908,321),(973,454),(1490,254)];
        foreach(var p in centres) l.Bulbs.Add(new Lamp{X=(p.x-rect.X)*100/rect.W,Y=p.y*100/rect.H,Speed=18+l.Bulbs.Count*7%19});
        return l;
    }
    internal void AlignOriginalBulbs()
    {
        var aligned=Festive();
        (float x,float y)[] pts=[(74.4f,8.6f),(77.7f,10.7f),(79.9f,11.6f),(88.7f,12.8f),
            (91.1f,12.6f),(93.4f,11.5f),(96.3f,9.9f),(90.1f,24.9f),(92.2f,26.2f),
            (94.3f,26.3f),(96.7f,25.6f),(27.5f,9.8f),(34.4f,22.4f),(36.4f,25.7f),(45.9f,18.7f)];
        for(int i=0;i<Math.Min(pts.Length,Bulbs.Count);i++)
        {
            var b=Bulbs[i];
            if(b.X!=pts[i].x || b.Y!=pts[i].y) continue;
            b.X=aligned.Bulbs[i].X; b.Y=aligned.Bulbs[i].Y;
        }
    }
    public void Clamp()
    {
        (Lantern??=new()).Clamp(); Bulbs??=new();
        if(Bulbs.Count>Max) Bulbs.RemoveRange(Max,Bulbs.Count-Max);
        foreach(var lamp in Bulbs) lamp.Clamp();
    }
    public static byte[] Glow(int colour,int softness=0)
    {
        var pixels=new byte[96*96*4];
        for(int i=0;i<96*96;i++)
        {
            float x=(i%96-47.5f)/48,y=(i/96-47.5f)/48;
            float r=x*x+y*y;
            float core=MathF.Exp(-35*r);
            for(int j=0;j<3;j++)
            {
                int channel=(colour>>(8*j))&255;
                pixels[4*i+j]=(byte)(channel+(255-channel)*core*.63f);
            }
            float mix=softness*.01f;
            float a=(1-mix)*(.68f*MathF.Exp(-5*r)+.32f*core-.005f)+mix*(MathF.Exp(-3.5f*r)-.031f);
            pixels[4*i+3]=(byte)(255*Math.Max(0,a));
        }
        return pixels;
    }
    internal static (Rect,int) Sample(Lamp l,Rect image,Rect area,double seconds,int index)
    {
        if(!l.Enabled) return default;
        float x=image.X+image.W*l.X/100,y=image.Y+image.H*l.Y/100;
        float edge=Math.Min(Math.Min(x-area.X,area.X+area.W-x),Math.Min(y-area.Y,area.Y+area.H-y));
        if(edge<=0) return default;
        float wave=.5f+.5f*(float)Math.Sin(seconds*Math.Tau*l.Speed/60+index*2.4);
        if(index>0) wave=wave*wave*wave;
        float strength=1-l.Pulse/100f*(1-wave);
        float size=Math.Min(2*edge,l.Size*image.H/1080*(.85f+.15f*strength));
        return (new(x-size/2,y-size/2,size,size),(int)(255*l.Power/100f*strength));
    }
}
