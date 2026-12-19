using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;
using FFXIVClientStructs.FFXIV.Client.System.Memory;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CustomTitle;

// Own the native parts independently of the addon's ULD resources.
// Never put our nodes in the addon's event or collision lists.
internal unsafe sealed class NativePicture : IDisposable
{
    private AtkImageNode* image;
    private AtkUldPartsList* list;
    private AtkUldPart* part;
    private AtkUldAsset* asset;
    public AtkResNode* Node => (AtkResNode*)image;
    public int Width => image->PartsList->Parts->Width;
    public int Height => image->PartsList->Parts->Height;

    // Borrow the sprite owner's parts. Dispose these nodes before the owner.
    public NativePicture(NativePicture owner, uint id)
    {
        image = IMemorySpace.GetUISpace()->Create<AtkImageNode>();
        if (image == null) throw new OutOfMemoryException();
        Initialise(owner.list, id);
    }

    public NativePicture(ITextureProvider provider, IDalamudTextureWrap texture, uint id)
    {
        try
        {
            var space = IMemorySpace.GetUISpace();
            image = space->Create<AtkImageNode>();
            list = space->Malloc<AtkUldPartsList>();
            part = space->Malloc<AtkUldPart>();
            asset = space->Malloc<AtkUldAsset>();
            if (asset != null) *asset = default;
            if (image == null || list == null || part == null || asset == null)
                throw new OutOfMemoryException();
            *list = default;
            *part = default;
            asset->AtkTexture.Ctor();
            var kernel = (Texture*)provider.ConvertToKernelTexture(texture, true);
            if (kernel == null) throw new InvalidOperationException("Could not create a game texture.");
            asset->AtkTexture.KernelTexture = kernel;
            asset->AtkTexture.TextureType = TextureType.KernelTexture;
            asset->Id = id;
            part->UldAsset = asset;
            part->Width = checked((ushort)texture.Width);
            part->Height = checked((ushort)texture.Height);
            list->Parts = part;
            list->PartCount = 1;
            list->Id = id;
            Initialise(list, id);
        }
        catch { Dispose(); throw; }
    }

    private void Initialise(AtkUldPartsList* parts, uint id)
    {
            image->Type = NodeType.Image;
            image->NodeId = id;
            image->NodeFlags = NodeFlags.AnchorTop | NodeFlags.AnchorLeft | NodeFlags.Visible;
            image->WrapMode = 2;
            image->PartId = 0;
            image->PartsList = parts;
            image->SetWidth((ushort)Width);
            image->SetHeight((ushort)Height);
            image->SetOrigin(0, 0);
            image->SetAlpha(255);
    }

    public void Place(AtkResNode* root, Rect screen)
    {
        image->SetPositionFloat((screen.X - root->ScreenX) / root->ScaleX,
                                (screen.Y - root->ScreenY) / root->ScaleY);
        image->SetScale(screen.W / Width / root->ScaleX, screen.H / Height / root->ScaleY);
    }

    public void Dispose()
    {
        if (image != null)
        {
            image->PartsList = null;
            image->Destroy(true);
            image = null;
        }
        if (asset != null)
        {
            if (asset->AtkTexture.TextureType == TextureType.KernelTexture)
                asset->AtkTexture.ReleaseTexture();
            IMemorySpace.Free(asset);
            asset = null;
        }
        if (part != null) { IMemorySpace.Free(part); part = null; }
        if (list != null) { IMemorySpace.Free(list); list = null; }
    }
}

internal unsafe sealed class NativeBackdrop : IDisposable
{
    private readonly IDalamudTextureWrap black;
    private readonly NativePicture matte;
    private NativePicture? bridge;
    public AtkUnitBase* BridgeHost { get; private set; }

    private NativePicture? spare;
    public string BridgeStats() => bridge == null || BridgeHost == null || bridge.Node->ParentNode == null ? "detached" :
        $"visible={bridge.Node->IsVisible()}, nodeAlpha={bridge.Node->Color.A}, rootAlpha={bridge.Node->ParentNode->Color.A}, unitAlpha={BridgeHost->Alpha}";

    public bool AttachBridge(AtkUnitBase* unit)
    {
        if (unit == null || unit == Host || unit == BridgeHost) return false;
        spare ??= new NativePicture(matte, 0x43540003);
        spare.Node->ToggleVisibility(false);
        if (!NodeChain.Prepend(unit->RootNode, spare.Node)) return false;
        unit->UldManager.UpdateDrawNodeList();
        DetachBridge();
        (bridge,spare) = (spare,bridge);
        BridgeHost = unit;
        return true;
    }

    public void DrawBridge(bool show)
    {
        if (BridgeHost == null || bridge == null) return;
        var root = BridgeHost->RootNode;
        var stage = AtkStage.Instance();
        if (!show || root == null || root != bridge.Node->ParentNode || stage == null ||
            root->ScaleX <= 0 || root->ScaleY <= 0 || root->Rotation != 0 ||
            stage->ScreenSize.Width == 0 || stage->ScreenSize.Height == 0)
        {
            bridge.Node->ToggleVisibility(false);
            return;
        }
        bridge.Place(root, new(0,0,stage->ScreenSize.Width,stage->ScreenSize.Height));
        bridge.Node->ToggleVisibility(true);
    }

    public void DetachBridge()
    {
        if (BridgeHost == null || bridge == null) return;
        NodeChain.Unlink(bridge.Node);
        BridgeHost->UldManager.UpdateDrawNodeList();
        BridgeHost = null;
    }
    private readonly NativePicture picture;
    private AtkResNode* parent;
    public AtkUnitBase* Host { get; private set; }

    private readonly SnowOptions options;
    private readonly Snow snow = new();
    private const int NearStart=SnowOptions.Max, Bands=NearStart+16, Star=Bands+5;
    private const int Flash=Star+1, FirstHeart=Flash+1, FirstLamp=FirstHeart+Hearts.Max+Hearts.Motes;
    private readonly List<NativePicture> layers = new(FirstLamp+Lighting.Max+1);
    private readonly Lighting lights;
    private double lightTime;
    private readonly HeartOptions hearts;
    private readonly BurstClock clock=new();
    public void Replay() => clock.Replay();
    private readonly WinterOptions winter;
    private readonly Snow near = new(552);
    private double age, pulses;
    public void Restart() => age=0;
    private long lastTime;

    public NativeBackdrop(ITextureProvider provider, IDalamudTextureWrap source, SnowOptions options, WinterOptions winter, HeartOptions hearts,Lighting lights,byte[][] pixels)
    {
        this.lights=lights;
        this.hearts=hearts;
        this.winter=winter;
        this.options = options;
        black = provider.CreateFromRaw(RawImageSpecification.Bgra32(1, 1), new byte[]{0,0,0,255}, "Custom Title matte");
        try
        {
            matte = new(provider, black, 0x43540001);
            try { picture = new(provider, source, 0x43540002); }
            catch { matte.Dispose(); throw; }
        }
        catch { black.Dispose(); throw; }
        try
        {
            using var sprite = provider.CreateFromRaw(RawImageSpecification.Bgra32(Snow.Side, Snow.Side),
                Snow.Sprite(), "Custom Title snow");
            layers.Add(new NativePicture(provider, sprite, 0x43540100));
            for (uint i = 1; i < Bands; i++)
                layers.Add(new NativePicture(layers[0], 0x43540100+i));
            for(int i=0;i<5;i++)
            {
                bool vertical=i is 2 or 3;
                using var band=provider.CreateFromRaw(RawImageSpecification.Bgra32(
                    vertical?Winter.Width:Winter.Length, vertical?Winter.Length:Winter.Width),
                    pixels[i],"Custom Title winter edge");
                layers.Add(new NativePicture(provider,band,0x43540200+(uint)i));
            }
            using var glint=provider.CreateFromRaw(RawImageSpecification.Bgra32(Winter.Star,Winter.Star),
                Winter.Glint(),"Custom Title ice sparkle");
            layers.Add(new NativePicture(provider,glint,0x43540205));
            void Add(byte[] data)
            {
                using var tex=provider.CreateFromRaw(RawImageSpecification.Bgra32(96,96),data,"Custom Title illumination");
                layers.Add(new NativePicture(provider,tex,0x43540300+(uint)layers.Count));
            }
            Add(Lighting.Glow(hearts.Tint,hearts.Softness));
            for(int i=Hearts.Max-1;i>=0;i--) Add(pixels[5+i]);
            Add(Lighting.Glow(0xFFF4FF));
            for(uint i=1;i<Hearts.Motes;i++)
                layers.Add(new NativePicture(layers[FirstHeart+Hearts.Max],0x43540500+i));
            Add(Lighting.Glow(lights.Lantern.Colour));
            foreach(var bulb in lights.Bulbs) Add(Lighting.Glow(bulb.Colour));
        }
        catch { Dispose(); throw; }
    }

    // ChildNode starts the paint sequence. PrevSiblingNode advances toward the foreground.
    public bool Attach(AtkUnitBase* host)
    {
        var root = host->RootNode;
        if (Host != null || !NodeChain.TryLink(root, matte.Node, picture.Node)) return false;
        parent = root;
        Host = host;
        for(int i=layers.Count-1;i>=0;i--) NodeChain.InsertAbove(picture.Node, layers[i].Node);
        lastTime = System.Diagnostics.Stopwatch.GetTimestamp();
        host->UldManager.UpdateDrawNodeList();
        return true;
    }

    public void Show(bool show)
    {
        if (matte.Node->IsVisible() != show) matte.Node->ToggleVisibility(show);
        if (picture.Node->IsVisible() != show) picture.Node->ToggleVisibility(show);
        if (!show)
            foreach (var flake in layers) flake.Node->ToggleVisibility(false);
    }

    private float opacity = 1;
    public void Position(Scaling mode, float strength, bool animate, bool holdMatte)
    {
        var stage = AtkStage.Instance();
        if (Host == null || stage == null || Host->RootNode != parent ||
            parent->ScaleX <= 0 || parent->ScaleY <= 0 || parent->Rotation != 0)
        { Show(false); return; }
        var w = (int)stage->ScreenSize.Width;
        var h = (int)stage->ScreenSize.Height;
        if (w <= 0 || h <= 0) { Show(false); return; }
        opacity = Math.Clamp(strength, 0, 1);
        matte.Node->SetAlpha(holdMatte ? (byte)255 : (byte)(255 * opacity));
        picture.Node->SetAlpha((byte)(255 * opacity));
        matte.Place(parent, new(0, 0, w, h));
        var rect = Rect.Compute(w,h,picture.Width,picture.Height,mode);
        picture.Place(parent, rect);
        Show(true);
        if (layers.Count == 0) return;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        double dt=Math.Clamp(System.Diagnostics.Stopwatch.GetElapsedTime(lastTime,now).TotalSeconds,0,.1);
        if (!animate) dt = 0;
        snow.Advance(dt,options);
        near.Advance(dt,winter.Near);
        if(winter.Settled) age+=dt;
        clock.Advance(dt,hearts);
        var heartTime=clock.Elapsed;
        pulses+=dt*winter.Frequency/60;
        lastTime = now;
        var area = mode == Scaling.Fit ? rect : new Rect(0,0,w,h);
        for (int i = 0; i < Bands; i++)
        {
            var o=i<NearStart?options:winter.Near;
            int index=i<NearStart?i:i-NearStart;
            if(!o.Enabled || index>=o.Count || o.Opacity==0) { Paint(i,default,0); continue; }
            var (bounds, alpha) = (i<NearStart?snow:near).Sample(index,area,o);
            Paint(i,bounds,alpha);
        }
        for(int side=0;side<5;side++)
        {
            int opacity=side==4 ? (winter.Settled?winter.SnowOpacity:0) : (winter.Frost?winter.FrostOpacity:0);
            Paint(Bands+side,Winter.Band(area,side,winter,age),opacity*255/100);
        }
        var (star,light)=Winter.Sparkle(area,winter,age,pulses);
        Paint(Star,star,light);
        lightTime+=dt;
        for(int i=0;i<layers.Count-FirstLamp;i++)
        {
            if(i>lights.Bulbs.Count || (i>0 && !lights.Enabled)) { Paint(FirstLamp+i,default,0); continue; }
            var (pos,power)=Lighting.Sample(i==0?lights.Lantern:lights.Bulbs[i-1],rect,area,lightTime,i);
            Paint(FirstLamp+i,pos,power);
        }
        float phase=(float)heartTime/hearts.Duration;
        var (flare,weight)=Hearts.Sample(0,heartTime,rect,area,hearts);
        float extra=Math.Max(0,Math.Min(flare.W*(1.02f*hearts.HaloWidth/100-.5f),
            Math.Min(Math.Min(flare.X-area.X,area.X+area.W-flare.X-flare.W),
                     Math.Min(flare.Y-area.Y,area.Y+area.H-flare.Y-flare.H))));
        Paint(Flash,new(flare.X-extra,flare.Y-extra,flare.W+extra*2,flare.H+extra*2),
            (int)(weight*hearts.Bloom/100f*(.88f+.12f*MathF.Sin(phase*12))));
        for(int i=0;i<Hearts.Max+Hearts.Motes;i++)
        {
            var (box,alpha)=Hearts.Sample(i,heartTime,rect,area,hearts);
            int id=FirstHeart+(i<Hearts.Max?Hearts.Max-1-i:i);
            if(i>0 && i<Hearts.Max && alpha>0)
            {
                float angle=hearts.Turn*.0174533f*MathF.Sin(phase*5+i*2.4f);
                var (s,c)=MathF.SinCos(angle);
                // Native pictures rotate about their upper left. Preserve the particle centre.
                box=box with { X=box.X+box.W*.5f*(1-c+s), Y=box.Y+box.H*.5f*(1-c-s) };
                layers[id].Node->SetRotation(angle);
            }
            Paint(id,box,alpha);
        }
    }

    private void Paint(int i,Rect bounds,int alpha)
    {
        var layer=layers[i];
        bool show=alpha>0 && bounds.W>0 && bounds.H>0;
        if(layer.Node->IsVisible()!=show) layer.Node->ToggleVisibility(show);
        if(!show) return;
        layer.Place(parent,bounds);
        layer.Node->SetAlpha((byte)(alpha * opacity));
    }

    public void Detach()
    {
        if (Host == null) return;
        foreach (var flake in layers) NodeChain.Unlink(flake.Node);
        NodeChain.Unlink(picture.Node);
        NodeChain.Unlink(matte.Node);
        Host->UldManager.UpdateDrawNodeList();
        Host = null;
        parent = null;
    }

    public void Dispose()
    {
        DetachBridge();
        spare?.Dispose();
        bridge?.Dispose();
        Detach();
        for (int i = layers.Count-1; i >= 0; i--) layers[i].Dispose();
        layers.Clear();
        picture.Dispose();
        matte.Dispose();
        black.Dispose();
    }
}



