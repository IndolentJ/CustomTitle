namespace CustomTitle;

public sealed partial class Settings
{
    public bool KeepDuringLogin = true;
    public bool AnimateDuringLogin = true;
    public bool KeepDuringErrors = true;
    public int FadeInMs = 500;
    public int FadeOutMs = 500;
    public bool EarlyFade = true;
    public int ExitDelayMs = 900;
    public bool BridgeGap = true;
    public bool UseLoading = true, UseScreenText = true, UseFadeBack = true;
    public bool CacheReturn = true;
    public int CacheSeconds = 60;
    public bool BlackOnReturn = true;
    public bool StableHost = true, PrepareEarly = true, SeamlessSwitch = true;
    public bool RetainBetweenStages = true, TraceBacking = true;
}

// A login handoff must originate at a visible title menu. Unknown stages fail closed.
internal sealed class LoginTransition
{
    internal bool Armed { get; private set; }
    internal bool Connecting { get; private set; }
    internal bool Visible { get; private set; }
    internal float Opacity { get; private set; }
    private long entered, leaving = -1;
    private float startAlpha;

    internal void BeginDrawing(long now)
    {
        if (!Armed || Connecting || leaving >= 0) return;
        entered = now;
        startAlpha = Opacity = 0;
    }

    internal static bool Loading(int stage) => stage is 9 or 11 or 12 or 26 or 27 or 28 or 15;
    // Fade the photo into its black backing, never through to the animated scene.
    internal bool HoldMatte => Visible && Connecting;
    private bool sawExit;
    private long exitAt = -1;
    internal static bool GapStage(int stage) => stage is 26 or 27 or 28 or 15;
    internal bool Prepare(Settings s, int stage, bool dialog, bool characters) =>
        Bridge(s,stage,dialog,characters) ||
        (s.PrepareEarly && stage == 12 && Bridge(s,26,dialog,characters));
    internal bool Bridge(Settings s, int stage, bool dialog, bool characters) =>
        s.BridgeGap && s.Enabled && s.Background && s.KeepDuringLogin && !s.ObserveOnly &&
        HoldMatte && sawExit && GapStage(stage) && !characters && !dialog;

    internal static bool Cache(Settings s, int stage, long elapsed, bool detached = false) =>
        s.CacheReturn && s.Enabled && s.Background && !s.ObserveOnly &&
        (stage is 2 or 30 or 31 or 6 or 7 or 8 ||
         (detached && s.RetainBetweenStages && stage >= 0)) &&
        elapsed >= 0 && elapsed < Math.Clamp(s.CacheSeconds, 1, 300) * 1000L;
    private static float Ramp(long elapsed, int ms)
        => ms <= 0 ? 1 : Math.Clamp(elapsed / (float)Math.Min(ms,3000), 0, 1);

    internal void Update(Settings options, int stage, bool menu, bool characters, bool dialog, long now)
    {
        if (!options.Enabled || !options.Background || options.ObserveOnly || characters ||
            !Loading(stage) || (stage == 26 && !sawExit) || (!options.KeepDuringLogin && !menu))
        {
            sawExit = false;
            exitAt = -1;
            Armed = Connecting = Visible = false;
            Opacity = 0;
            leaving = -1;
            return;
        }
        if (stage == 9 && menu && !(Connecting && dialog))
        {
            if (!Armed || leaving >= 0)
            {
                startAlpha = Visible ? Opacity : 0;
                entered = now;
            }
            Armed = true;
            sawExit = false;
            exitAt = -1;
            Connecting = false;
            leaving = -1;
        }
        else if (Armed) Connecting = true;
        Visible = Armed && (!dialog || options.KeepDuringErrors);
        if (!Armed) return;
        if (stage == 12 && !sawExit)
        {
            sawExit = true;
            exitAt = now;
        }
        var early = stage == 12 && options.EarlyFade &&
            now - exitAt >= Math.Clamp(options.ExitDelayMs, 0, 3000);
        if ((early || stage is 26 or 15) && leaving < 0)
        {
            leaving = now;
            startAlpha = Opacity;
        }
        Opacity = leaving >= 0
            ? startAlpha * (1 - Ramp(now - leaving, options.FadeOutMs))
            : startAlpha + (1 - startAlpha) * Ramp(now - entered, options.FadeInMs);
    }
}

