#nullable enable
using FFXIVClientStructs.FFXIV.Client.Graphics;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CustomTitle;

public sealed class MenuColours
{
    public int Preset = 1;
    public int Text=0xF0FCFF, Edge=0x112854, Highlight=0x98EBFF, Opacity=80;
    public int Revision=0xF0FCFF, Rights=0xF0FCFF;
    public bool Menu=true, Outline=true, Selection=true, VersionText=true, Copyright=true;

    internal static readonly string[] Names = ["Original","Frosted Winter","Starlight","Christmas","Midnight",
        "A Realm Reborn","Heavensward","Stormblood","Shadowbringers","Endwalker","Dawntrail","Custom"];
    internal const int Custom=11;
    internal MenuColours Copy() => (MenuColours)MemberwiseClone();
    internal void Choose(int index)
    {
        Preset=Math.Clamp(index,0,Custom);
        if(Preset is 0 or Custom) return;
        // Expansion colours and highlight texture baseline adapted from Title Edit UiColors.cs.
        (Text,Edge,Highlight)=Preset switch {
            1 => (0xF0FCFF,0x112854,0x98EBFF),
            3 => (0xFFFFFF,0x103D29,0xDC143C),
            4 => (0xDDE1ED,0x070710,0xA675FF),
            5 or 6 => (0xFFFFFF,0x0099FF,0x007FE0),
            7 => (0xFFFFFF,0xFE8E37,0xFF7F22),
            8 => (0xFFFFFF,0x5534C2,0x0000E0),
            9 => (0xFFFFFF,0x8D8800,0xFFFF60),
            10 => (0xFCDC97,0x4C342F,0xFF3F00),
            _ => (0xFFF3D8,0x59132C,0xFFC352)
        };
        Revision=Rights=Text;
        Opacity=80;
        Menu=Outline=Selection=VersionText=Copyright=true;
    }
    internal void Clamp()
    {
        if(Preset<0 || Preset>Custom) Preset=0;
        Opacity=Math.Clamp(Opacity,0,100);
    }
    internal static ByteColor Rgb(int value,byte alpha) => new() {
        R=(byte)(value>>16), G=(byte)(value>>8), B=(byte)value, A=alpha
    };
}

// Only touch nodes in the current title unit's live draw list. Restore on PostDraw.
// The dictionary keys are identities only, never dereferenced after a draw.
internal sealed unsafe class ColourPass
{
    private readonly record struct Original(uint Id,NodeType Type,ByteColor Text,ByteColor Edge,
        short R,short G,short B,short R2,short G2,short B2,byte A);
    private readonly Dictionary<nint,Original> saved=new();
    private readonly HashSet<nint> seen=new();
    public int Texts,Grids;
    public bool Pending => saved.Count!=0;
    private nint owner;
    public void Begin(AtkUnitBase* unit,string name,MenuColours c)
    {
        End(unit);
        if(c.Preset==0 || unit==null || unit->RootNode==null) return;
        owner=(nint)unit;
        Texts=Grids=0;
        seen.Clear();
        Walk(&unit->UldManager,name,c,0);
    }
    public void End(AtkUnitBase* unit)
    {
        if(!Pending || unit==null || owner!=(nint)unit) return;
        seen.Clear();
        Walk(&unit->UldManager,"",null,0);
        saved.Clear();
    }
    private void Walk(AtkUldManager* list,string name,MenuColours? c,int depth)
    {
        if(depth>8 || list->NodeList==null || list->NodeListCount>4096) return;
        for(int i=0;i<list->NodeListCount && seen.Count<4096;i++)
        {
            var n=list->NodeList[i];
            if(n==null || !seen.Add((nint)n)) continue;
            if((int)n->Type>=1000)
            {
                var component=((AtkComponentNode*)n)->Component;
                if(component!=null) Walk(&component->UldManager,name,c,depth+1);
                continue;
            }
            if(c==null)
            {
                if(!saved.TryGetValue((nint)n,out var s) || n->NodeId!=s.Id || n->Type!=s.Type) continue;
                if(n->Type==NodeType.Text)
                {
                    var text=(AtkTextNode*)n;
                    text->TextColor=s.Text;
                    text->EdgeColor=s.Edge;
                }
                else
                {
                    n->AddRed=s.R; n->AddGreen=s.G; n->AddBlue=s.B;
                    n->AddRed_2=s.R2; n->AddGreen_2=s.G2; n->AddBlue_2=s.B2;
                    n->Color.A=s.A;
                }
                continue;
            }
            if(n->Type==NodeType.Text)
            {
                bool enabled=name switch { "_TitleMenu"=>c.Menu, "_TitleRevision"=>c.VersionText, "_TitleRights"=>c.Copyright, _=>false };
                if(!enabled && (name!="_TitleMenu" || !c.Outline)) continue;
                var text=(AtkTextNode*)n;
                saved[(nint)n]=new(n->NodeId,n->Type,text->TextColor,text->EdgeColor,0,0,0,0,0,0,0);
                int rgb=name switch { "_TitleRevision"=>c.Revision, "_TitleRights"=>c.Rights, _=>c.Text };
                if(enabled) text->TextColor=MenuColours.Rgb(rgb,text->TextColor.A);
                if(c.Outline) text->EdgeColor=MenuColours.Rgb(c.Edge,text->EdgeColor.A);
                Texts++;
            }
            else if(n->Type==NodeType.NineGrid && name=="_TitleMenu" && c.Selection)
            {
                saved[(nint)n]=new(n->NodeId,n->Type,default,default,n->AddRed,n->AddGreen,n->AddBlue,
                    n->AddRed_2,n->AddGreen_2,n->AddBlue_2,n->Color.A);
                var h=MenuColours.Rgb(c.Highlight,255);
                n->AddRed=n->AddRed_2=h.R;
                n->AddGreen=n->AddGreen_2=(short)(c.Preset==8 ? -255 : h.G-127);
                n->AddBlue=n->AddBlue_2=(short)(c.Preset==10 ? -255 : h.B-224);
                n->Color.A=(byte)Math.Min(255,(n->Color.A*c.Opacity+50)/100);
                Grids++;
            }
        }
    }
}
