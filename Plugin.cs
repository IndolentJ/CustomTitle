using Dalamud.Bindings.ImGui;
using Dalamud.Configuration;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Command;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using System.Numerics;

namespace CustomTitle;

[Serializable]
public sealed partial class Settings : IPluginConfiguration { }

public sealed partial class Plugin : IDalamudPlugin
{
    private const string Command = "/customtitle";
    private const string Logo = "_TitleLogo";
    private const string Menu = "_TitleMenu";
    private const string TitleRoot = "Title";
    private static readonly string[] Titles = [TitleRoot, Logo, Menu, "_TitleRights", "_TitleRevision"];
    private readonly IDalamudPluginInterface api;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IAddonLifecycle lifecycle;
    private readonly ITextureProvider textures;
    private readonly IGameGui gui;
    private readonly IClientState client;
    private readonly IPluginLog log;
    private readonly Settings settings;
    private readonly FileDialogManager dialog = new();
    private bool open, disposed, failed, reload;
    private string status = "Waiting for the title menu.";
    private string? error;
    private IDalamudTextureWrap? texture;
    private CancellationTokenSource? cancel;
    private Task<IDalamudTextureWrap>? loading;
    private NativeBackdrop? backdrop;
    private Task<byte[][]>? pixels;
    private string? firstDraw, host;
    private nint firstAddress;
    private readonly List<string> drawOrder = new(4);
    private string lastOrder = "";
    private int lobbyStage = -1;
    private string logoState = "";
    private long nextLogoCheck;
    private readonly Dictionary<string,ColourPass> passes=new() {
        [Menu]=new(), ["_TitleRevision"]=new(), ["_TitleRights"]=new()
    };
    private readonly Dictionary<string,string> colourStatus=new();

    private unsafe void CheckLogo(bool atTitle)
    {
        if (!atTitle) { logoState = ""; nextLogoCheck = 0; return; }
        var now = Environment.TickCount64;
        if (now < nextLogoCheck) return;
        nextLogoCheck = now + 1500;
        var unit = (AtkUnitBase*)gui.GetAddonByName(Logo).Address;
        var root = unit == null ? null : unit->RootNode;
        var state = unit == null ? "No native logo addon" :
            root == null ? "Native logo has no root" :
            $"ready={unit->IsReady}, visible={unit->IsVisible}, alpha={unit->Alpha}, root visible={root->IsVisible()}, children={root->ChildCount}, nodes={unit->UldManager.NodeListCount}";
        if (state == logoState) return;
        logoState = state;
        log.Information($"Native title logo: {state}. ShowLogo={settings.ShowLogo}.");
    }

    public Plugin(IDalamudPluginInterface api, IFramework framework, ICommandManager commands,
                  IAddonLifecycle lifecycle, ITextureProvider textures, IGameGui gui,
                  IClientState client, IPluginLog log)
    {
        this.api = api;
        this.framework = framework;
        this.commands = commands;
        this.lifecycle = lifecycle;
        this.textures = textures;
        this.gui = gui;
        this.client = client;
        this.log = log;
        settings = Settings.Resolve(api.GetPluginConfig() as Settings);
        settings.Normalise();
        if(settings.Version<2)
        {
            settings.Calendar.Themes.Add(new Theme{Name="Before lighting", Look=settings.Snapshot()});
            settings.Calendar.Themes[0].Look.Lights.Enabled=false;
            settings.Calendar.Themes[0].Look.Lights.Lantern.Enabled=false;
            var old=settings.Hearts;
            settings.Hearts=new HeartOptions{Enabled=old.Enabled,X=old.X,Y=old.Y,Tint=old.Tint,Interval=old.Interval};
            settings.Hearts.Clamp();
            settings.Version=2;
            Save();
        }
        if(settings.Version<3)
        {
            var old=settings.Snapshot();
            var h=old.Hearts;
            h.RandomTiming=false; h.Pink=0; h.HaloWidth=100; h.Softness=0;
            h.Turn=0; h.Acceleration=0; h.TrailBrightness=100; h.Fade=20; h.SizeVariation=37;
            string name="Before heart polish";
            for(int n=2;settings.Calendar.Themes.Any(t=>t.Name==name);n++) name=$"Before heart polish {n}";
            settings.Calendar.Themes.Add(new Theme{Name=name,Look=old});
            settings.Hearts.Interval=Math.Max(7,settings.Hearts.Duration);
            settings.Hearts.Longest=12;
            if(string.IsNullOrEmpty(settings.File)) settings.Lights.AlignOriginalBulbs();
            if(settings.Lights.Lantern.Power==30) settings.Lights.Lantern.Power=39;
            settings.Version=3;
            Save();
        }
        commands.AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = "Open Custom Title Screen settings." });
        lifecycle.RegisterListener(AddonEvent.PreDraw, Titles, OnTitleDraw);
        lifecycle.RegisterListener(AddonEvent.PostDraw, Titles, AfterTitleDraw);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, Titles, OnFinalize);
        lifecycle.RegisterListener(AddonEvent.PreDraw, BridgeUnits, OnBridgeDraw);
        lifecycle.RegisterListener(AddonEvent.PostDraw, BridgeUnits, TraceBridge);
        log.Information("Custom Title 0.6.8 loaded");
        lifecycle.RegisterListener(AddonEvent.PreFinalize, BridgeUnits, OnBridgeFinalize);
        framework.Update += Tick;
        api.UiBuilder.Draw += Draw;
        api.UiBuilder.OpenConfigUi += Open;
        api.UiBuilder.OpenMainUi += Open;
    }

    private void Open() => open = true;
    private void OnCommand(string command, string arguments) => Open();

    private readonly LoginTransition transition = new();
    private static readonly string[] BridgeUnits = ["NowLoading", "_ScreenText", "FadeBack"];
    private long cachedAt = -1;
    private bool returning;
    private string bridgeName = "";
    private bool bridgeShown;
    private string lastBacking = "";
    private long nextTrace;
    private unsafe void TraceBridge(AddonEvent type, AddonArgs args)
    {
        if (!settings.TraceBacking || backdrop == null || backdrop.BridgeHost == null ||
            (nint)backdrop.BridgeHost != args.Addon.Address) return;
        var now = Environment.TickCount64;
        var sample = $"{bridgeName} stage {lobbyStage}, {backdrop.BridgeStats()}";
        if (now < nextTrace && sample == lastBacking) return;
        nextTrace = now + 100;
        lastBacking = sample;
        log.Information($"Backing post-draw {sample}, photo={transition.Opacity:F2}");
    }

    private unsafe void OnBridgeFinalize(AddonEvent type, AddonArgs args)
    {
        if (backdrop != null && (nint)backdrop.BridgeHost == args.Addon.Address)
            ClearBridge();
    }

    private void ClearBridge()
    {
        backdrop?.DetachBridge();
        if (bridgeName.Length != 0) log.Information($"Login backing released from {bridgeName}");
        bridgeName = "";
        bridgeShown = false;
    }

    private unsafe void OnBridgeDraw(AddonEvent type, AddonArgs args)
    {
        if (backdrop == null || backdrop.BridgeHost == null ||
            (nint)backdrop.BridgeHost != args.Addon.Address) return;
        var lobby = AgentLobby.Instance();
        bool show = !disposed && !client.IsLoggedIn && lobby != null &&
            transition.Prepare(settings, lobby->LobbyUIStage, DialogUi(), CharacterUi()) &&
            (transition.Opacity <= 0 || backdrop.Host == null);
        backdrop.DrawBridge(show);
        if (show && !bridgeShown)
            log.Information($"Login backing draw requested on {bridgeName}, stage {lobby->LobbyUIStage}, unit alpha {backdrop.BridgeHost->Alpha}");
        bridgeShown = show;
    }

    private unsafe void UpdateBridge(bool dialogVisible, bool characters)
    {
        if (backdrop == null || !transition.Prepare(settings, lobbyStage, dialogVisible, characters))
        {
            if (bridgeName.Length != 0) ClearBridge();
            return;
        }
        bool sticky = settings.StableHost && bridgeName.Length != 0;
        for (int i = sticky ? -1 : 0; i < BridgeUnits.Length; i++)
        {
            string name = i < 0 ? bridgeName : BridgeUnits[i];
            if (i >= 0 && sticky && name == bridgeName) continue;
            if (name == "NowLoading" ? !settings.UseLoading :
                name == "_ScreenText" ? !settings.UseScreenText : !settings.UseFadeBack) continue;
            var unit = (AtkUnitBase*)gui.GetAddonByName(name).Address;
            if (unit == null || !unit->IsReady || !unit->IsVisible || unit->Alpha == 0) continue;
            var root = unit->RootNode;
            if (!NodeChain.CanHost(root) || !root->IsVisible() || root->Rotation != 0 ||
                root->ScaleX <= 0 || root->ScaleY <= 0) continue;
            if (unit == backdrop.BridgeHost) return;
            if (!settings.SeamlessSwitch) ClearBridge();
            if (!backdrop.AttachBridge(unit)) continue;
            bridgeShown = false;
            bridgeName = name;
            log.Information($"Login backing attached behind {name}, stage {lobbyStage}");
            return;
        }
        ClearBridge();
    }
    private string lastTransition = "";
    private bool watchingLogin;
    private int observedStage = -1;
    private long traceUntil;
    private readonly HashSet<string> seenLoginUnits = new();

    private void ObserveLoginDraw(AddonEvent type, AddonArgs args)
    {
        if (watchingLogin && seenLoginUnits.Count < 48 && seenLoginUnits.Add(args.AddonName))
            log.Information($"Login UI stage {lobbyStage} drew {args.AddonName}");
    }

    private void WatchLogin(bool watch)
    {
        if (watch == watchingLogin) return;
        watchingLogin = watch;
        seenLoginUnits.Clear();
        if (watch) lifecycle.RegisterListener(AddonEvent.PreDraw, ObserveLoginDraw);
        else lifecycle.UnregisterListener(ObserveLoginDraw);
    }
    private unsafe bool VisibleUnit(string name)
    {
        var unit = (AtkUnitBase*)gui.GetAddonByName(name).Address;
        return unit != null && unit->IsReady && unit->IsVisible && unit->RootNode != null &&
            unit->Alpha != 0 && unit->RootNode->IsVisible();
    }

    private bool CharacterUi() => VisibleUnit("_CharaSelectListMenu") || VisibleUnit("_CharaSelectInfo");
    private bool DialogUi() => VisibleUnit("SelectOk") || VisibleUnit("DialogOk");

    private void PositionBackground() => backdrop?.Position(settings.Mode, transition.Opacity,
        !transition.Connecting || settings.AnimateDuringLogin, transition.HoldMatte ||
        (returning && settings.BlackOnReturn));
    private unsafe bool AtTitle()
    {
        lobbyStage = -1;
        if (!settings.Enabled || client.IsLoggedIn || disposed) return false;
        var lobby = AgentLobby.Instance();
        if (lobby == null) return false;
        lobbyStage = lobby->LobbyUIStage;
        if (lobbyStage != 9) return false;
        var menu = (AtkUnitBase*)gui.GetAddonByName(Menu).Address;
        return Policy.AtTitle(settings.Enabled, client.IsLoggedIn, lobby->LobbyUIStage,
            menu != null && menu->IsReady && menu->IsVisible && menu->RootNode != null);
    }

    private unsafe void OnTitleDraw(AddonEvent type, AddonArgs args)
    {
        var addon = (AtkUnitBase*)args.Addon.Address;
        var title = AtTitle();
        if ((!title && (!transition.Visible || !settings.KeepDuringLogin || !LoginTransition.Loading(lobbyStage))) ||
            ((transition.Connecting || !title) && CharacterUi()))
        {
            if (backdrop != null && backdrop.Host == addon) backdrop.Show(false);
            return;
        }
        if (!drawOrder.Contains(args.AddonName)) drawOrder.Add(args.AddonName);
        if (settings.ObserveOnly) return;
        if (!settings.ShowLogo && args.AddonName == Logo)
        {
            args.PreventOriginal();
            return;
        }
        if (addon == null) return;
        if (title && passes.TryGetValue(args.AddonName,out var pass) && settings.Colours.Preset!=0 && addon->IsReady)
        {
            pass.Begin(addon,args.AddonName,settings.Colours);
            if(!colourStatus.ContainsKey(args.AddonName))
            {
                var state=$"{args.AddonName}: {pass.Texts} text, {pass.Grids} highlights";
                colourStatus[args.AddonName]=state;
                log.Information($"Title colours {MenuColours.Names[settings.Colours.Preset]} applied to {state}");
            }
        }
        if (!transition.Visible || !settings.Background || failed || addon->RootNode == null ||
            !addon->RootNode->IsVisible() || addon->Alpha == 0)
        {
            if (backdrop != null && backdrop.Host == addon) backdrop.Show(false);
            return;
        }

        // Prefer the parent title unit when it draws first and survives menu teardown.
        // Never make a loading spinner, modal dialog or character list a host.
        if (args.AddonName == TitleRoot &&
            (!settings.KeepDuringLogin || !addon->IsReady || !addon->IsVisible ||
             !NodeChain.CanHost(addon->RootNode) || addon->RootNode->Rotation != 0 ||
             addon->RootNode->ScaleX <= 0 || addon->RootNode->ScaleY <= 0))
        {
            if (backdrop != null && backdrop.Host == addon) backdrop.Show(false);
            return;
        }
        firstDraw ??= args.AddonName;
        if (firstAddress == 0) firstAddress = (nint)addon;
        if (backdrop == null || backdrop.Host != addon) return;
        // If a different unit now draws earlier, leave the scene visible for
        // one frame rather than covering a control. Rebind on the next tick.
        if (firstAddress != (nint)addon) backdrop.Show(false);
        else PositionBackground();
    }

    private unsafe void AfterTitleDraw(AddonEvent type, AddonArgs args)
    {
        if(passes.TryGetValue(args.AddonName,out var pass)) pass.End((AtkUnitBase*)args.Addon.Address);
    }

    private unsafe void OnFinalize(AddonEvent type, AddonArgs args)
    {
        AfterTitleDraw(type,args);
        colourStatus.Remove(args.AddonName);
        if (firstAddress == args.Addon.Address) { firstDraw = null; firstAddress = 0; }
        if (backdrop != null && (nint)backdrop.Host == args.Addon.Address)
        {
            backdrop.Detach();
            host = null;
        }
    }

    private unsafe void Tick(IFramework service)
    {
        var candidate = firstDraw;
        var address = firstAddress;
        firstDraw = null;
        firstAddress = 0;
        if (disposed || service.IsFrameworkUnloading) return;
        try
        {
            if(DateTime.Today!=lastDay)
                CheckCalendar();
            if (reload)
            {
                Release();
                failed = false;
                error = null;
                reload = false;
            }
            var title = AtTitle();
            CheckLogo(title);
            if (drawOrder.Count > 0)
            {
                var sequence = string.Join(" > ", drawOrder);
                if (sequence != lastOrder)
                    log.Information($"Title draw order (stage {lobbyStage}): {sequence}");
                lastOrder = sequence;
                drawOrder.Clear();
            }

            var now = Environment.TickCount64;
            if (title || lobbyStage < 0) traceUntil = 0;
            var tracked = transition.Armed || title || now < traceUntil;
            var characters = tracked && lobbyStage >= 0 && CharacterUi();
            var dialogVisible = tracked && LoginTransition.Loading(lobbyStage) && DialogUi();
            transition.Update(settings, lobbyStage, title, characters, dialogVisible, now);
            UpdateBridge(dialogVisible, characters);
            // Extra time is for diagnostics only. It never extends the image lifetime.
            if (transition.Connecting) traceUntil = now + 5000;
            if (characters || lobbyStage == 2) traceUntil = 0;
            if (observedStage != lobbyStage)
            {
                seenLoginUnits.Clear();
                observedStage = lobbyStage;
            }
            WatchLogin(transition.Connecting || now < traceUntil);
            var active = transition.Visible;
            if (tracked)
            {
                var state = $"stage {lobbyStage}, menu={title}, connecting={transition.Connecting}, dialog={dialogVisible}, character UI={characters}, active={active}, previous draw={candidate ?? "none"}, host={host ?? "none"}, matte={transition.HoldMatte}";
                if (state != lastTransition) log.Information($"Login transition: {state}");
                lastTransition = state;
            }
            if (!active)
            {
                if (backdrop != null && LoginTransition.Cache(settings, lobbyStage,
                    cachedAt < 0 ? 0 : now - cachedAt, cachedAt >= 0))
                {
                    if (cachedAt < 0)
                    {
                        backdrop.Detach();
                        host = null;
                        cachedAt = now;
                        log.Information("Title layers detached. Return cache ready.");
                    }
                    status = "Title textures cached for return";
                    return;
                }
                if (cachedAt >= 0 && settings.TraceBacking)
                    log.Information($"Cache cleared at stage {lobbyStage} after {now-cachedAt} ms");
                DropNative();
                status = !settings.Enabled ? "Disabled" : settings.ObserveOnly ? "Observing only" :
                    !settings.Background ? "Original background" : "Waiting for the title menu";
                if (!open) { Release(); return; }
            }
            else if (cachedAt >= 0)
            {
                cachedAt = -1;
                returning = true;
                log.Information("Reusing cached title textures.");
            }
            if (failed) return;
            if (texture == null)
            {
                if (loading == null)
                {
                    cancel = new();
                    loading = ReadImage(textures, settings.File, cancel.Token);
                }
                if (!loading.IsCompleted) return;
                var done = loading;
                loading = null;
                cancel?.Dispose();
                cancel = null;
                texture = done.GetAwaiter().GetResult();
            }
            if (!active) return;
            if(pixels==null)
            {
                var h=settings.Hearts;
                var (tint,tilt,glass)=(h.Tint,h.Tilt,h.Glass);
                var (pink,bright)=(h.Pink,h.TrailBrightness);
                pixels=Task.Run(()=>
                {
                    var data=new byte[5+Hearts.Max][];
                    for(int i=0;i<5;i++) data[i]=Winter.Strip(i);
                    for(int i=0;i<Hearts.Max;i++) data[5+i]=Hearts.Sprite(tint,i,tilt,glass,pink,bright);
                    return data;
                });
            }
            if(!pixels.IsCompleted) { status="Preparing winter effects"; return; }
            if (candidate == null || gui.GetAddonByName(candidate).Address != address)
            {
                backdrop?.Detach();
                host = null;
                status = "Waiting for native title draw order";
                return;
            }
            var addon = (AtkUnitBase*)address;
            bool newBackdrop = backdrop == null;
            backdrop ??= new NativeBackdrop(textures, texture, settings.Snow, settings.Winter, settings.Hearts,settings.Lights,pixels.GetAwaiter().GetResult());
            if (backdrop.Host != addon)
            {
                backdrop.Detach();
                host = null;
                if (!addon->IsReady || !addon->IsVisible || !backdrop.Attach(addon))
                {
                    status = "Unsupported title layout. Original background retained.";
                    return;
                }
                if (newBackdrop && settings.FadeInMs > 0) transition.BeginDrawing(Environment.TickCount64);
                host = candidate;
                log.Information($"Lighting attached: {settings.Lights.Bulbs.Count} bulbs, lantern={settings.Lights.Lantern.Enabled}, schedule={settings.Calendar.Enabled}, themes={settings.Calendar.Themes.Count}.");
                log.Information($"Heart layer enabled={settings.Hearts.Enabled}, count={settings.Hearts.Count}, origin={settings.Hearts.X:F1}%/{settings.Hearts.Y:F1}%. Glint variation={settings.Winter.Variation}%.");
                log.Information($"Winter layers attached. Frost={settings.Winter.Frost}, drifts={settings.Winter.Settled}, glints={settings.Winter.Glints}, foreground={settings.Winter.Near.Enabled}, accumulation={settings.Winter.Accumulate}.");
                log.Information($"Attached native title image behind {host} ({texture.Width}x{texture.Height}, {settings.Mode}). Snowflakes: {(settings.Snow.Enabled ? settings.Snow.Count : 0)}.");
            }
            PositionBackground();
            status = $"Native background attached to {host}";
        }
        catch (Exception ex)
        {
            Release();
            failed = true;
            error = ex.GetBaseException().Message;
            log.Error(ex, "Custom Title could not display the background.");
        }
    }

    private static async Task<IDalamudTextureWrap> ReadImage(ITextureProvider provider, string path, CancellationToken token)
    {
        var data = await Background.ReadAsync(path, token).ConfigureAwait(false);
        var wrap = await provider.CreateFromImageAsync(data, "Custom Title background", token).ConfigureAwait(false);
        if (Policy.ValidSize(wrap.Width, wrap.Height)) return wrap;
        wrap.Dispose();
        throw new InvalidDataException("Choose an image up to 48 megapixels and 16384 pixels per side.");
    }

    private void DropNative()
    {
        ClearBridge();
        cachedAt = -1;
        returning = false;
        backdrop?.Dispose();
        backdrop = null;
        host = null;
    }

    private void Release()
    {
        pixels=null;
        DropNative();
        texture?.Dispose();
        texture = null;
        if (loading != null)
        {
            cancel?.Cancel();
            var source = cancel;
            _ = loading.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result.Dispose();
                else if (t.IsFaulted) _ = t.Exception;
                source?.Dispose();
            }, TaskScheduler.Default);
            loading = null;
            cancel = null;
        }
    }

    private void Save() => api.SavePluginConfig(settings);
    private void Select(string file)
    {
        settings.File = file;
        reload = true;
        Save();
    }

    private static bool Picker(string label,ref bool enabled,ref int rgb)
    {
        bool changed=ImGui.Checkbox("##use"+label,ref enabled);
        ImGui.SameLine();
        var v=new Vector3(rgb>>16 & 255,rgb>>8 & 255,rgb & 255)/255f;
        ImGui.SetNextItemWidth(230);
        if(ImGui.ColorEdit3(label,ref v))
        {
            v=Vector3.Clamp(v,Vector3.Zero,Vector3.One)*255;
            rgb=((int)MathF.Round(v.X)<<16)|((int)MathF.Round(v.Y)<<8)|(int)MathF.Round(v.Z);
            enabled=true;
            changed=true;
        }
        return changed;
    }

    private void ColourControls()
    {
        if(!ImGui.CollapsingHeader("Menu colours")) return;
        var c=settings.Colours;
        int index=c.Preset;
        if(ImGui.Combo("Palette",ref index,MenuColours.Names,MenuColours.Names.Length))
        {
            if(index==MenuColours.Custom && settings.SavedCustom!=null)
                c=settings.Colours=settings.SavedCustom.Copy();
            c.Choose(index);
            c.Clamp();
            colourStatus.Clear();
            Save();
        }
        if(c.Preset==0) { ImGui.TextDisabled("Using original game colours."); return; }
        ImGui.TextWrapped("Untick a colour to keep the game setting. The native outline also controls the glow.");
        bool changed=Picker("Menu text",ref c.Menu,ref c.Text);
        changed |= Picker("Outline / glow",ref c.Outline,ref c.Edge);
        changed |= Picker("Selection highlight",ref c.Selection,ref c.Highlight);
        changed |= ImGui.SliderInt("Highlight opacity",ref c.Opacity,0,100,"%d%%");
        changed |= Picker("Version text",ref c.VersionText,ref c.Revision);
        changed |= Picker("Copyright",ref c.Copyright,ref c.Rights);
        if(changed) { c.Preset=MenuColours.Custom; c.Clamp(); settings.SavedCustom=c.Copy(); Save(); }
        if(ImGui.Button("Restore Frosted Winter")) { c.Choose(1); colourStatus.Clear(); Save(); }
    }

    private void HeartControls()
    {
        if(!ImGui.CollapsingHeader("Floating hearts")) return;
        var h=settings.Hearts;
        bool changed=ImGui.Checkbox("Show hearts",ref h.Enabled);
        if(changed) backdrop?.Replay();
        if(texture!=null)
        {
            ImGui.TextWrapped("Click or drag on the image to place the hearts. Fill mode may crop the edges.");
            float w=Math.Min(ImGui.GetContentRegionAvail().X,Math.Min(440f,240f*texture.Width/texture.Height));
            if(w>1)
            {
                var size=new Vector2(w,w*texture.Height/texture.Width);
                var origin=ImGui.GetCursorScreenPos();
                ImGui.InvisibleButton("##anchor",size);
                var draw=ImGui.GetWindowDrawList();
                draw.AddImage(texture.Handle,origin,origin+size);
                if(ImGui.IsItemActive())
                {
                    var uv=Vector2.Clamp((ImGui.GetMousePos()-origin)/size,Vector2.Zero,Vector2.One);
                    h.X=uv.X*100;
                    h.Y=uv.Y*100;
                }
                if(ImGui.IsItemDeactivated()) { changed=true; backdrop?.Replay(); }
                var pos=origin+size*new Vector2(h.X,h.Y)/100;
                draw.AddCircleFilled(pos,6,0xFF362131);
                draw.AddCircleFilled(pos,4,0xFFA480FF);
                draw.AddCircleFilled(pos,2,0xFFFFFFFF);
            }
        }
        changed |= ImGui.SliderFloat("Horizontal position",ref h.X,0,100,"%.1f%%");
        changed |= ImGui.SliderFloat("Vertical position",ref h.Y,0,100,"%.1f%%");
        if(ImGui.Button("Replay hearts")) backdrop?.Replay();
        ImGui.SameLine();
        if(ImGui.Button("Reset position")) { h.X=57.5f; h.Y=31.34521f; changed=true; backdrop?.Replay(); }
        changed |= ImGui.SliderInt("Perspective",ref h.Depth,0,100,"%d%%");
        changed |= ImGui.SliderInt("Pink glow",ref h.Bloom,0,100,"%d%%");
        changed |= ImGui.SliderInt("Pink edge",ref h.Pink,0,100,"%d%%");
        changed |= ImGui.SliderInt("Glow width",ref h.HaloWidth,50,200,"%d%%");
        changed |= ImGui.SliderInt("Glow softness",ref h.Softness,0,100,"%d%%");
        changed |= ImGui.SliderInt("Trail brightness",ref h.TrailBrightness,0,200,"%d%%");
        changed |= ImGui.SliderInt("Size variation",ref h.SizeVariation,0,85,"%d%%");
        changed |= ImGui.SliderInt("Trail rotation",ref h.Turn,0,90,"%d deg");
        changed |= ImGui.SliderInt("Acceleration",ref h.Acceleration,0,95,"%d%%");
        changed |= ImGui.SliderInt("Fade duration",ref h.Fade,5,75,"%d%%");
        changed |= ImGui.SliderInt("Trail heart size",ref h.TrailSize,10,65,"%d%%");
        changed |= ImGui.SliderInt("White sparks",ref h.Sparks,0,Hearts.Motes);
        changed |= ImGui.SliderInt("Heart translucency",ref h.Glass,0,100,"%d%%");
        changed |= ImGui.SliderInt("Tilt range",ref h.Tilt,0,65,"%d deg");
        changed |= ImGui.SliderInt("Hearts per burst",ref h.Count,1,Hearts.Max);
        changed |= ImGui.SliderInt("Heart size",ref h.Size,10,96,"%d px");
        changed |= ImGui.SliderInt("Heart opacity",ref h.Opacity,0,100,"%d%%");
        changed |= ImGui.SliderInt("Rise distance",ref h.Rise,1,65,"%d%%");
        changed |= ImGui.SliderInt("Spread",ref h.Spread,0,240,"%d px");
        changed |= ImGui.SliderInt("Heart sway",ref h.Sway,0,100,"%d px");
        changed |= ImGui.SliderInt("Burst duration",ref h.Duration,1,12,"%d s");
        h.Interval=Math.Max(h.Interval,h.Duration);
        changed |= ImGui.Checkbox("Randomise interval",ref h.RandomTiming);
        changed |= ImGui.SliderInt(h.RandomTiming?"Minimum interval":"Time between starts",ref h.Interval,h.Duration,60,"%d s");
        h.Longest=Math.Max(h.Interval,h.Longest);
        if(h.RandomTiming) changed |= ImGui.SliderInt("Maximum interval",ref h.Longest,h.Interval,60,"%d s");
        var col=new Vector3(h.Tint>>16 & 255,h.Tint>>8 & 255,h.Tint & 255)/255f;
        if(ImGui.ColorEdit3("Heart colour",ref col))
        {
            col=Vector3.Clamp(col,Vector3.Zero,Vector3.One)*255;
            h.Tint=((int)MathF.Round(col.X)<<16)|((int)MathF.Round(col.Y)<<8)|(int)MathF.Round(col.Z);
            changed=true;
        }
        if(changed) { h.Clamp(); Save(); }
        ImGui.TextWrapped("Apply to refresh colour, pink edge, softness, trail brightness, translucency and tilt.");
        if(ImGui.Button("Apply heart appearance")) reload=true;
        ImGui.SameLine();
        if(ImGui.Button("Reset hearts")) { settings.Hearts=new(); reload=true; Save(); }
    }

    private void WinterControls()
    {
        if (!ImGui.CollapsingHeader("Winter effects")) return;
        var w = settings.Winter;
        var n = w.Near;
        bool changed = ImGui.Checkbox("Frosted edges", ref w.Frost);
        changed |= ImGui.SliderInt("Frost coverage", ref w.Coverage,1,20,"%d%%");
        changed |= ImGui.SliderInt("Frost opacity", ref w.FrostOpacity,0,100,"%d%%");
        ImGui.Separator();
        changed |= ImGui.Checkbox("Settled snow", ref w.Settled);
        changed |= ImGui.SliderInt("Snow depth", ref w.Depth,1,12,"%d%%");
        changed |= ImGui.SliderInt("Drift opacity", ref w.SnowOpacity,0,100,"%d%%");
        if (ImGui.Checkbox("Gradually accumulate settled snow", ref w.Accumulate))
        { changed=true; backdrop?.Restart(); }
        if (w.Accumulate)
        {
            changed |= ImGui.SliderInt("Time to full depth", ref w.Seconds,10,900,"%d s");
            if (ImGui.Button("Restart accumulation")) backdrop?.Restart();
        }
        ImGui.Separator();
        changed |= ImGui.Checkbox("Ice sparkles", ref w.Glints);
        changed |= ImGui.SliderInt("Glints per minute", ref w.Frequency,1,40);
        changed |= ImGui.SliderInt("Brightness", ref w.Brightness,0,100,"%d%%");
        changed |= ImGui.SliderInt("Glint size", ref w.SparkSize,4,36,"%d px");
        changed |= ImGui.SliderInt("Glint size variation",ref w.Variation,0,90,"+/- %d%%");
        ImGui.Separator();
        changed |= ImGui.Checkbox("Soft foreground snow", ref n.Enabled);
        changed |= ImGui.SliderInt("Near flakes", ref n.Count,1,16);
        changed |= ImGui.SliderInt("Near speed", ref n.Speed,5,180,"%d px/s");
        changed |= ImGui.SliderInt("Near wind", ref n.Wind,-100,100,"%d px/s");
        changed |= ImGui.SliderInt("Near sway", ref n.Sway,0,60,"%d px");
        changed |= ImGui.SliderInt("Near size", ref n.Size,2,48,"%d px");
        changed |= ImGui.SliderInt("Near opacity", ref n.Opacity,0,100,"%d%%");
        changed |= ImGui.Checkbox("Vary foreground depth", ref n.Depth);
        if (changed) { w.Clamp(); Save(); }
        if (ImGui.Button("Reset winter effects")) { settings.Winter = new(); reload = true; Save(); }
    }

    private void Draw()
    {
        dialog.Draw();
        if (!open) return;
        ImGui.SetNextWindowSize(new Vector2(570, 520), ImGuiCond.FirstUseEver);
        var draw = ImGui.Begin("Custom Title Screen###CustomTitleConfig", ref open);
        try
        {
            if (!draw) return;
            if (ImGui.Checkbox("Enable Custom Title Screen", ref settings.Enabled)) Save();
            ImGui.Separator();
            if (ImGui.Checkbox("Use custom background", ref settings.Background)) Save();
            if (ImGui.Checkbox("Show original expansion logo", ref settings.ShowLogo)) Save();
            if (ImGui.CollapsingHeader("Transitions"))
            {
                bool changed = ImGui.Checkbox("Keep background during login", ref settings.KeepDuringLogin);
                changed |= ImGui.Checkbox("Continue animated effects during login", ref settings.AnimateDuringLogin);
                changed |= ImGui.Checkbox("Preserve background during connection errors", ref settings.KeepDuringErrors);
                changed |= ImGui.SliderInt("Fade in (ms)", ref settings.FadeInMs, 0, 3000);
                changed |= ImGui.SliderInt("Fade out (ms)", ref settings.FadeOutMs, 0, 3000);
                changed |= ImGui.Checkbox("Begin fading before the menu closes", ref settings.EarlyFade);
                if (settings.EarlyFade)
                    changed |= ImGui.SliderInt("Delay before fade (ms)", ref settings.ExitDelayMs, 0, 3000);
                changed |= ImGui.Checkbox("Keep black backing through the loading gap", ref settings.BridgeGap);
                if (settings.BridgeGap)
                {
                    changed |= ImGui.Checkbox("Keep the first working layer", ref settings.StableHost);
                    changed |= ImGui.Checkbox("Prepare backing during title fade", ref settings.PrepareEarly);
                    changed |= ImGui.Checkbox("Attach replacement before releasing old layer", ref settings.SeamlessSwitch);
                    ImGui.TextWrapped("Disable a layer if it obscures the loading indicator.");
                    changed |= ImGui.Checkbox("Behind loading indicator", ref settings.UseLoading);
                    changed |= ImGui.Checkbox("Screen text fallback", ref settings.UseScreenText);
                    changed |= ImGui.Checkbox("FadeBack fallback", ref settings.UseFadeBack);
                }
                changed |= ImGui.Checkbox("Cache image and effects at character selection", ref settings.CacheReturn);
                if (settings.CacheReturn)
                {
                    changed |= ImGui.SliderInt("Cache lifetime (seconds)", ref settings.CacheSeconds, 1, 300);
                    changed |= ImGui.Checkbox("Fade in from black on cached return", ref settings.BlackOnReturn);
                    changed |= ImGui.Checkbox("Retain detached textures between lobby stages", ref settings.RetainBetweenStages);
                }
                changed |= ImGui.Checkbox("Log backing visibility and opacity", ref settings.TraceBacking);
                ImGui.TextWrapped("Zero skips a fade. The game can shorten fades when closing title layers.");
                if (changed) Save();
            }
            ThemeControls();
            LightControls();
            ColourControls();
            HeartControls();
            var snow = settings.Snow;
            if (ImGui.Checkbox("Snowfall", ref snow.Enabled)) Save();
            if (ImGui.CollapsingHeader("Snowfall settings"))
            {
                ImGui.TextWrapped("Snow appears over the custom background. Pixel values scale with resolution.");
                bool changed = ImGui.SliderInt("Flakes", ref snow.Count, 1, SnowOptions.Max);
                changed |= ImGui.SliderInt("Fall speed", ref snow.Speed, 5, 180, "%d px/s");
                changed |= ImGui.SliderInt("Wind", ref snow.Wind, -100, 100, "%d px/s");
                changed |= ImGui.SliderInt("Sideways sway", ref snow.Sway, 0, 60, "%d px");
                changed |= ImGui.SliderInt("Flake size", ref snow.Size, 2, 16, "%d px");
                changed |= ImGui.SliderInt("Opacity", ref snow.Opacity, 0, 100, "%d%%");
                changed |= ImGui.Checkbox("Vary size, brightness and speed with depth", ref snow.Depth);
                if (changed) { snow.Clamp(); Save(); }
                if (ImGui.Button("Reset snowfall")) { settings.Snow = new(); reload = true; Save(); }
            }
            ImGui.Spacing();
            WinterControls();
            int mode = (int)settings.Mode;
            if (ImGui.Combo("Scaling", ref mode, new[]{"Fit", "Fill", "Stretch"}, 3))
            { settings.Mode = (Scaling)mode; Save(); }
            ImGui.TextWrapped(settings.Mode switch {
                Scaling.Fit => "Keep the entire image with black bars where needed.",
                Scaling.Fill => "Cover the screen, cropping equally on opposite edges.",
                _ => "Match the screen dimensions, changing the image proportions." });
            if (ImGui.Button("Choose image..."))
                dialog.OpenFileDialog("Choose title background", ".png,.jpg,.jpeg,.webp", (ok, path) => { if (ok) Select(path); });
            ImGui.SameLine();
            if (ImGui.Button("Use bundled image")) Select("");
            ImGui.SameLine();
            if (ImGui.Button("Reload")) reload = true;
            ImGui.TextWrapped(string.IsNullOrEmpty(settings.File) ? "Festive Sleighside Whisper (bundled)" : settings.File);
            if (error != null) ImGui.TextWrapped($"Image unavailable. {error}");
            else if (loading != null) ImGui.TextDisabled("Loading image...");
            else if (texture != null)
            {
                float width = Math.Min(ImGui.GetContentRegionAvail().X, 220f * texture.Width / texture.Height);
                if (width > 0) ImGui.Image(texture.Handle, new Vector2(width, width * texture.Height / texture.Width));
            }
            ImGui.Separator();
            ImGui.TextWrapped(status);
            if (ImGui.CollapsingHeader("Diagnostics"))
            {
                if (ImGui.Checkbox("Observe only (leave title unchanged)", ref settings.ObserveOnly)) Save();
                ImGui.TextWrapped(lobbyStage < 0 ? "Lobby inactive" : $"Lobby stage {lobbyStage}");
                ImGui.TextWrapped("Last observed title draw order: " + (lastOrder.Length == 0 ? "Waiting" : lastOrder));
                if (logoState.Length != 0) ImGui.TextWrapped("Native logo: " + logoState);
                foreach(var state in colourStatus.Values) ImGui.TextWrapped(state);
            }
            if (api.InstalledPlugins.Any(p => p.InternalName == "TitleEdit" && p.IsLoaded))
                ImGui.TextWrapped("Title Edit is active. Its scene or logo settings can conflict. Disable Title Edit for an isolated test.");
        }
        finally { ImGui.End(); }
    }

    public void Dispose()
    {
        disposed = true;
        WatchLogin(false);
        framework.Update -= Tick;
        lifecycle.UnregisterListener(OnTitleDraw);
        lifecycle.UnregisterListener(AfterTitleDraw);
        lifecycle.UnregisterListener(OnFinalize);
        lifecycle.UnregisterListener(OnBridgeDraw);
        lifecycle.UnregisterListener(TraceBridge);
        lifecycle.UnregisterListener(OnBridgeFinalize);
        api.UiBuilder.Draw -= Draw;
        api.UiBuilder.OpenConfigUi -= Open;
        api.UiBuilder.OpenMainUi -= Open;
        commands.RemoveHandler(Command);
        dialog.Reset();
        Release();
    }
}

