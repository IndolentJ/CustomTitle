namespace CustomTitle;

public enum Scaling { Fit, Fill, Stretch }

internal readonly record struct Rect(float X, float Y, float W, float H)
{
    public static Rect Compute(int width, int height, int sourceWidth, int sourceHeight, Scaling mode)
    {
        if (Math.Min(Math.Min(width, height), Math.Min(sourceWidth, sourceHeight)) <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (mode == Scaling.Stretch) return new(0, 0, width, height);
        var sx = (float)width / sourceWidth;
        var sy = (float)height / sourceHeight;
        var scale = mode == Scaling.Fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
        var w = sourceWidth * scale;
        var h = sourceHeight * scale;
        return new((width - w) / 2, (height - h) / 2, w, h);
    }
}

internal static class Policy
{
    public static bool AtTitle(bool enabled, bool loggedIn, int stage, bool menuVisible)
        => enabled && !loggedIn && stage == 9 && menuVisible;

    public static bool Supported(string file) => Path.GetExtension(file).ToLowerInvariant()
        is ".png" or ".jpg" or ".jpeg" or ".webp";

    public static bool ValidSize(int w, int h) => w is >0 and <=16384 && h is >0 and <=16384
        && (long)w * h <= 48_000_000;
}
