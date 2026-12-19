namespace CustomTitle;

public sealed class SnowOptions
{
    public const int Max = 96;
    public bool Enabled = true;
    public int Count = 96, Speed = 58, Wind = -12, Sway = 28, Size = 7, Opacity = 65;
    public bool Depth = true;

    internal void Clamp(int maxCount=Max,int maxSize=16)
    {
        Count = Math.Clamp(Count, 1, maxCount);
        Speed = Math.Clamp(Speed, 5, 180);
        Wind = Math.Clamp(Wind, -100, 100);
        Sway = Math.Clamp(Sway, 0, 60);
        Size = Math.Clamp(Size, 2, maxSize);
        Opacity = Math.Clamp(Opacity, 0, 100);
    }
}

internal sealed class Snow
{
    public const int Side = 24;
    private readonly record struct Seed(float X, float Y, float Z, float Phase);
    private readonly Seed[] seeds = new Seed[SnowOptions.Max];
    private double elapsed, fall, drift;
    public Snow(int seed=2412)
    {
        var r = new Random(seed);
        for (int i = 0; i < seeds.Length; i++)
            seeds[i] = new(r.NextSingle(), r.NextSingle(), r.NextSingle(), r.NextSingle()*MathF.Tau);
    }

    public static byte[] Sprite()
    {
        var pixels = new byte[Side*Side*4];
        for (int i = 0; i < Side*Side; i++)
        {
            float x = (i%Side+.5f)*2/Side-1, y = (i/Side+.5f)*2/Side-1;
            float a = Math.Max(0,1-x*x-y*y);
            pixels[4*i] = pixels[4*i+1] = pixels[4*i+2] = 255;
            pixels[4*i+3] = (byte)(255*a*a);
        }
        return pixels;
    }

    public void Advance(double seconds, SnowOptions options)
    {
        var dt = Math.Clamp(seconds, 0, .1);
        elapsed += dt;
        fall += dt*options.Speed;
        drift += dt*options.Wind;
    }

    private static float Wrap(double n) => (float)(n-Math.Floor(n));
    public (Rect Bounds, byte Alpha) Sample(int index, Rect area, SnowOptions options)
    {
        var s = seeds[index];
        float depth = options.Depth ? .55f + .85f*s.Z : 1;
        float scale = Math.Min(area.W/1920,area.H/1080);
        float size = Math.Min(options.Size*scale*depth, Math.Min(area.W,area.H));
        float wave = (float)Math.Sin(elapsed*(.55+.45*s.Z)+s.Phase);
        float x = Wrap(s.X + (drift + wave*options.Sway)*depth*scale/area.W);
        float y = Wrap(s.Y + fall*depth*scale/area.H);
        float fade = Math.Min(1,Math.Min(Math.Min(y,1-y)*14, Math.Min(x,1-x)*40));
        var alpha = (byte)Math.Round(255*options.Opacity/100d*fade*Math.Min(1,depth));
        return (new(area.X+x*(area.W-size),area.Y+y*(area.H-size),size,size),alpha);
    }
}
