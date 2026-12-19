using CustomTitle;
using FFXIVClientStructs.FFXIV.Component.GUI;

int count = 0;
void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
    count++;
}

var imageBytes = Background.ReadAsync("", CancellationToken.None).GetAwaiter().GetResult();
Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(imageBytes)) ==
    "C1BE5D83225D105E7D3B44B58705B2B12CAAAA6437AC14A97AB9F12C71962EF3", "original embedded PNG");
try {
    Background.ReadAsync("relative.png", CancellationToken.None).GetAwaiter().GetResult();
    throw new Exception("Relative path accepted");
} catch (InvalidDataException) { Check(true, "reject relative paths"); }
foreach (var (w,h) in new[]{(1920,1080),(3440,1440),(1024,768),(3840,2160),(1080,1920),(5120,1440)})
foreach (var (x,y) in new[]{(1701,925),(1000,1000),(900,1600)})
foreach (var mode in Enum.GetValues<Scaling>())
{
    var r = Rect.Compute(w,h,x,y,mode);
    Check(Math.Abs(2*r.X+r.W-w)<.01 && Math.Abs(2*r.Y+r.H-h)<.01, "centering");
    Check(mode == Scaling.Stretch || Math.Abs(r.W/r.H-(float)x/y)<.001, "aspect ratio");
    Check(mode switch {
        Scaling.Fill => r.W >= w-.01 && r.H >= h-.01,
        Scaling.Fit => r.W <= w+.01 && r.H <= h+.01,
        _ => r.W==w && r.H==h
    }, "coverage");
}
foreach (var ext in new[]{".png",".jpg",".JPEG",".WebP"}) Check(Policy.Supported("a"+ext),ext);
Check(!Policy.Supported("bad.png.exe") && !Policy.Supported("file.svg"), "reject unsupported");
Check(!Policy.ValidSize(0,1) && !Policy.ValidSize(16384,16384) && Policy.ValidSize(3840,2160),"size limits");
for (int i=0;i<256;i++) Check(Policy.AtTitle(true,false,i,true)==(i==9),"stage");
Check(!Policy.AtTitle(true,true,9,true) && !Policy.AtTitle(false,false,9,true)
      && !Policy.AtTitle(true,false,9,false),"gate");
unsafe
{
    AtkResNode root=default, a=default, b=default, matte=default, picture=default;
    root.Type=NodeType.Res;
    Check(!NodeChain.TryLink(&root,&matte,&picture),"empty root");
    root.ChildNode=&a;
    root.ChildCount=2;
    a.ParentNode=b.ParentNode=&root;
    a.PrevSiblingNode=&b;
    b.NextSiblingNode=&a;
    const int pool=SnowOptions.Max+16+6+Hearts.Max+Hearts.Motes+2+Lighting.Max;
    var flakes = stackalloc AtkResNode[pool];
    for(int i=0;i<100;i++)
    {
        Check(NodeChain.Prepend(&root,&matte) && root.ChildNode==&matte &&
              matte.PrevSiblingNode==&a && a.NextSiblingNode==&matte && root.ChildCount==3,"temporary black backing");
        Check(!NodeChain.Prepend(&root,&matte),"no duplicate backing");
        NodeChain.Unlink(&matte);
        Check(root.ChildNode==&a && root.ChildCount==2 && a.NextSiblingNode==null &&
              matte.ParentNode==null && matte.PrevSiblingNode==null,"restore loading UI");
        Check(NodeChain.TryLink(&root,&matte,&picture),"link");
        Check(!NodeChain.TryLink(&root,&matte,&picture),"duplicate link");
        Check(root.ChildCount==4 && root.ChildNode==&matte && matte.PrevSiblingNode==&picture &&
            picture.PrevSiblingNode==&a && a.PrevSiblingNode==&b && b.NextSiblingNode==&a &&
            a.NextSiblingNode==&picture && picture.NextSiblingNode==&matte,"paint links");
        for(int j=pool-1;j>=0;j--) NodeChain.InsertAbove(&picture,flakes+j);
        Check(root.ChildCount==4+pool && picture.PrevSiblingNode==flakes &&
            flakes[pool-1].PrevSiblingNode==&a && a.NextSiblingNode==flakes+pool-1,"snow behind UI");
        for(int j=0;j<pool;j++) NodeChain.Unlink(flakes+j);
        Check(picture.PrevSiblingNode==&a && a.NextSiblingNode==&picture,"snow removed");
        NodeChain.Unlink(&picture);
        NodeChain.Unlink(&matte);
        NodeChain.Unlink(&matte);
        Check(root.ChildCount==2 && root.ChildNode==&a && a.NextSiblingNode==null &&
            a.PrevSiblingNode==&b && b.NextSiblingNode==&a && picture.ParentNode==null && matte.ParentNode==null,
            "restore original chain");
    }
    a.NextSiblingNode=&b;
    Check(!NodeChain.TryLink(&root,&matte,&picture),"unexpected structure");
}
var options = new SnowOptions {Count=999,Wind=-999,Size=999,Opacity=150};
options.Clamp();
Check(options.Count==96 && options.Wind==-100 && options.Size==16 && options.Opacity==100,"limits");
var snow = new Snow();
var area = Rect.Compute(1024,768,1701,925,Scaling.Fit);
var other = new Snow();
for(int i=0;i<600;i++) snow.Advance(1d/60,options);
for(int i=0;i<300;i++) other.Advance(1d/30,options);
for(int i=0;i<96;i++)
{
    var (p,alpha) = snow.Sample(i,area,options);
    var q = other.Sample(i,area,options).Bounds;
    Check(Math.Abs(p.X-q.X)<.001 && Math.Abs(p.Y-q.Y)<.001,"frame independence");
    Check(p.X>=area.X && p.Y>=area.Y && p.X+p.W<=area.X+area.W && p.Y+p.H<=area.Y+area.H,"fit bars");
}
options.Opacity=0;
Check(snow.Sample(0,area,options).Alpha==0,"transparent");
Check(Snow.Sprite()[3]==0 && Snow.Sprite()[4*12*25+3]>240,"sprite falloff");
var winter=new WinterOptions { Accumulate=true,Frequency=10,Seconds=120 };
for(int side=0;side<5;side++)
{
    var strip=Winter.Strip(side);
    Check(strip.Length==Winter.Length*Winter.Width*4 && strip.Any(p=>p!=0),"winter pixels");
    if(side is 1 or 4)
        for(int j=0;j<Winter.Width;j++)
            Check(strip[(j*Winter.Length+Winter.Length/2)*4+3]==0,"clear bottom centre");
    var b=Winter.Band(area,side,winter,120);
    Check(b.X>=area.X && b.Y>=area.Y && b.X+b.W<=area.X+area.W+.001 && b.Y+b.H<=area.Y+area.H+.001,"winter fit");
}
Check(Winter.Band(area,4,winter,60).H*2==Winter.Band(area,4,winter,600).H,"growth cap");
Check(Winter.Band(area,4,winter,0).H==0,"start empty");
Check(Winter.Sparkle(area,winter,120,.1).Light>0 && Winter.Sparkle(area,winter,120,.5).Light==0,"spark pulse");
winter.Glints=false;
Check(Winter.Sparkle(area,winter,120,.1).Light==0,"spark off");
winter.Near.Count=90;
winter.Clamp();
Check(winter.Near.Count==16 && winter.Near.Size==20,"near pool");
Check(new SnowOptions() is { Count:96,Speed:58,Wind:-12,Sway:28,Size:7,Opacity:65,Depth:true },"snow defaults");
Check(new WinterOptions() is { Settled:false,FrostOpacity:31,Coverage:9,Frequency:40,Near.Count:10 },"winter defaults");
unsafe
{
    var c=new MenuColours();
    Check(c.Preset==1 && c.Text==0xF0FCFF && c.Edge==0x112854 && c.Highlight==0x98EBFF,"Frosted Winter");
    c.Choose(2);
    Check(c.Preset==2 && c.Text==0xFFF3D8 && c.Edge==0x59132C && c.Highlight==0xFFC352,"Starlight");
    var pass=new ColourPass();
    AtkUnitBase unit=default;
    AtkResNode root=default,grid=default;
    AtkTextNode label=default;
    label.Type=NodeType.Text;
    label.TextColor=MenuColours.Rgb(0xABCDEF,213);
    label.EdgeColor=MenuColours.Rgb(0x123456,240);
    grid.Type=NodeType.NineGrid;
    grid.AddRed=-10;
    grid.AddBlue_2=51;
    grid.Color.A=255;
    AtkResNode** nodes=stackalloc AtkResNode*[3];
    nodes[0]=nodes[2]=(AtkResNode*)&label;
    nodes[1]=&grid;
    unit.RootNode=&root;
    unit.UldManager.NodeList=nodes;
    unit.UldManager.NodeListCount=3;
    for(int i=0;i<MenuColours.Names.Length;i++)
    {
        c.Choose(i);
        pass.Begin(&unit,"_TitleMenu",c);
        Check(pass.Pending==(i!=0),"original bypass");
        if(i!=0)
        {
            Check(pass.Texts==1 && pass.Grids==1,"unique nodes");
            Check(label.TextColor.R==(byte)(c.Text>>16) && label.TextColor.A==213 && label.EdgeColor.B==(byte)c.Edge,"palette text");
            Check(grid.Color.A==204 && grid.AddRed==(byte)(c.Highlight>>16),"selection");
        }
        pass.End(&unit);
        Check(!pass.Pending && label.TextColor.R==0xAB && label.EdgeColor.G==0x34 && grid.AddRed==-10 &&
            grid.AddBlue_2==51 && grid.Color.A==255,"native colours restored");
    }
    c.Menu=c.Outline=c.Selection=false;
    c.Revision=0x112233;
    c.Rights=0x445566;
    var custom=c.Copy();
    c.Choose(2);
    pass.Begin(&unit,"_TitleMenu",custom);
    Check(!pass.Pending,"preserved custom toggles");
    pass.Begin(&unit,"_TitleRevision",custom);
    Check(label.TextColor.R==17 && label.EdgeColor.B==0x56,"version only");
    pass.End(&unit);
    pass.Begin(&unit,"_TitleRights",custom);
    Check(label.TextColor.R==68,"copyright");
    pass.End(&unit);
}
{
var h=new HeartOptions();
var fit=Rect.Compute(2560,1440,1701,925,Scaling.Fill);
var canvas=new Rect(0,0,2560,1440);
var first=Hearts.Sample(0,.6,fit,canvas,h);
var timer=new BurstClock();
Check(first.Alpha>0 && Hearts.Sample(0,7.6,fit,canvas,h).Alpha==0,"no early repeat");
for(int j=0;j<64;j++)
{
    var period=timer.Period(h);
    Check(period>=7 && period<=12 && timer.Period(h)==period,"stable random interval");
    timer.Advance(period,h);
    Check(timer.Elapsed==0,"cycle");
}
h.RandomTiming=false;
Check(timer.Period(h)==7,"fixed interval");
timer.Advance(7,h);timer.Advance(.6,h);
Check(first==Hearts.Sample(0,timer.Elapsed,fit,canvas,h),"repeat");
float CentreY(double t) { var r=Hearts.Sample(0,t,fit,canvas,h).Bounds; return r.Y+r.H/2; }
Check(CentreY(.5)-CentreY(1)<CentreY(1.5)-CentreY(2),"accelerates");
Check(Hearts.Sample(0,2.5,fit,canvas,h).Alpha<Hearts.Sample(0,2.2,fit,canvas,h).Alpha,"fade");
var bulbs=Lighting.Festive();
bulbs.Bulbs[0].X=74.4f; bulbs.Bulbs[0].Y=8.6f;
bulbs.Bulbs[1].X=15;
bulbs.AlignOriginalBulbs();
Check(Math.Abs(fit.X+fit.W*bulbs.Bulbs[0].X/100-1912)<.1 && bulbs.Bulbs[1].X==15,"align original only");
Check(Hearts.Sample(2,.2,fit,canvas,h).Alpha==0 && Hearts.Sample(2,2,fit,canvas,h).Alpha>0,"stagger");
Check(Hearts.Sample(0,2,fit,canvas,h).Bounds.Y<first.Bounds.Y,"rise");
Check(Hearts.Sample(0,5,fit,canvas,h).Alpha==0 && Hearts.Sample(h.Count,2,fit,canvas,h).Alpha==0,"quiet time and count");
for(int step=1;step<85;step++)
{
    var lead=Hearts.Sample(0,step*.01*h.Duration,fit,canvas,h).Bounds;
    Check(Math.Abs(lead.X+lead.W/2-(fit.X+fit.W*h.X/100))<.001,"vertical path");
}
Check(Hearts.Sample(Hearts.Max,1.5,fit,canvas,h).Alpha>0,"spark");
h.Sparks=0;
Check(Hearts.Sample(Hearts.Max,1.5,fit,canvas,h).Alpha==0,"spark off");
h.X=42;
Check(Hearts.Sample(0,.6,fit,canvas,h).Bounds.X<first.Bounds.X,"move");
h.Enabled=false;
Check(Hearts.Sample(0,.6,fit,canvas,h).Alpha==0,"off");
var px=Hearts.Sprite(h.Tint);
Check(px[3]==0 && px[4*48*97+3]>220 && px[4*(58*96+48)+3]>220,"bright heart");
int Bright(int x,int y)=>px[4*(y*96+x)+3];
Check(Bright(48,28)<100 && Bright(33,28)>200 && Bright(62,28)>200,"rounded lobes");
Check(Bright(48,67)>200 && Bright(30,67)<100,"tapered bottom");
if(args.Contains("--preview")) File.WriteAllBytes("heart-preview.bgra",px);
Check(!px.SequenceEqual(Hearts.Sprite(h.Tint,1)),"alternate projection");
var scene=new Scene();
scene.Normalise();
var snapshot=scene.Snapshot();
scene.Lights.Bulbs[0].Power=1;
Check(snapshot.Lights.Bulbs[0].Power==65 && snapshot.Lights.Bulbs.Count==15,"independent theme");
var cal=new Schedule{Enabled=true};
cal.Themes.Add(new Theme{Name="Winter",Look=snapshot,Annual=true,From=1220,Through=105});
Check(cal.Update(scene,new DateTime(2026,12,20)) && scene.Lights.Bulbs[0].Power==65,"start season");
Check(!cal.Update(scene,new DateTime(2027,1,5)) && cal.Active=="Winter","span new year");
Check(cal.Update(scene,new DateTime(2027,1,6)) && scene.Lights.Bulbs[0].Power==1,"restore original");
Check(!Theme.Valid(231) && Theme.Valid(229) && !Theme.Valid(1301),"validate dates");
var lamp=scene.Lights.Lantern;
Check(Lighting.Sample(lamp,fit,canvas,1,0).Item2!=Lighting.Sample(lamp,fit,canvas,4,0).Item2,"lantern breathing");
lamp.Enabled=false;
Check(Lighting.Sample(lamp,fit,canvas,0,0).Item2==0,"lantern off");
var glints=new WinterOptions();
Check(glints.SparkSize==24 && glints.Brightness==46 && glints.Depth==2 && glints.SnowOpacity==97 && glints.Seconds==10 && glints.Accumulate,"saved defaults");
float WidthAt(double p)=>Winter.Sparkle(canvas,glints,0,p).Bounds.W;
Check(WidthAt(.2)==WidthAt(.4) && WidthAt(.2)!=WidthAt(1.2),"stable per glint");
glints.Variation=0;
Check(WidthAt(.2)==WidthAt(1.2),"fixed glint");
}
{
    var fresh=Settings.Resolve(null);
    fresh.Normalise();
    var json=new System.Text.Json.JsonSerializerOptions { IncludeFields=true };
    using var defaults=typeof(Settings).Assembly.GetManifestResourceStream("CustomTitle.ChristmasDefaults.json");
    var original=System.Text.Json.Nodes.JsonNode.Parse(defaults);
    var actual=System.Text.Json.JsonSerializer.SerializeToNode(fresh,json);
    Check(System.Text.Json.Nodes.JsonNode.DeepEquals(original,actual),"all bundled settings survive initialisation");
    Check(fresh.Calendar.Themes.Count==2 && fresh.Lights.Bulbs.Count==15 && fresh.File=="","first launch");
    fresh.Hearts.Enabled=false;
    Check(ReferenceEquals(fresh,Settings.Resolve(fresh)) && !fresh.Hearts.Enabled,"existing settings win");
    Check(Settings.Resolve(null).Hearts.Enabled,"independent first launches");
}
{
    var s = Settings.Resolve(null);
    var flow = new LoginTransition();
    Check(s.KeepDuringLogin && s.AnimateDuringLogin && s.KeepDuringErrors && s.FadeInMs==500 && s.FadeOutMs==500,"transition defaults");
    flow.Update(s,12,false,false,false,0);
    Check(!flow.Armed,"no entry mid-login");
    flow.Update(s,9,true,false,false,100);
    flow.BeginDrawing(100);
    flow.Update(s,9,true,false,false,350);
    Check(flow.Visible && flow.Opacity==.5f,"fade in");
    foreach(int stage in new[]{9,11,12,27,28})
    {
        flow.Update(s,stage,false,false,false,600);
        Check(flow.Visible && flow.Connecting && flow.Opacity==1,"stay through loading");
    }
    flow.Update(s,28,false,false,true,60000);
    Check(flow.Visible && flow.Opacity==1,"no connection timeout");
    s.KeepDuringErrors=false;
    flow.Update(s,28,false,false,true,60100);
    Check(!flow.Visible && flow.Armed,"dialog preference");
    flow.Update(s,15,false,false,false,60200);
    flow.Update(s,15,false,false,false,60450);
    Check(flow.Visible && flow.Opacity==.5f,"fade out");
    flow.Update(s,15,false,true,false,60500);
    Check(!flow.Armed && flow.Opacity==0,"early character UI override");
    s.FadeInMs=s.FadeOutMs=0;
    foreach(int stage in new[]{-1,0,1,2,3,4,6,7,8,14,16,18,19,20,21,22,24,25,30,31,99})
    {
        flow.Update(s,9,true,false,false,61000);
        Check(flow.Opacity==1,"instant return");
        flow.Update(s,stage,false,false,false,61001);
        Check(!flow.Visible && !flow.Armed,"stop outside approved stages");
    }
    flow.Update(s,9,true,false,false,62000);
    flow.Update(s,15,false,false,false,62001);
    Check(flow.Opacity==0,"instant exit");
    s.KeepDuringLogin=false;
    flow.Update(s,9,true,false,false,62002);
    flow.Update(s,12,false,false,false,62003);
    Check(!flow.Visible,"login disabled");
}
{
    var s = Settings.Resolve(null);
    var flow = new LoginTransition();
    void Step(int stage, long ms, bool characters=false)
        => flow.Update(s,stage,stage==9,characters,false,ms);
    Step(26,0);
    Check(!flow.Visible,"never enter at 26");
    Step(9,10);
    Step(26,100);
    Check(!flow.Armed,"26 without observed exit");
    foreach (bool connect in new[]{true,false})
    {
        Step(9,1000);
        if(connect) Step(11,1600);
        Step(12,7000);
        Step(26,8637);
        Check(flow.Visible && flow.HoldMatte && flow.Opacity==1,"handoff at 26");
        Step(26,8887);
        Check(flow.HoldMatte && flow.Opacity==.5f,"fade to black");
        Step(27,9137);
        Check(flow.HoldMatte && flow.Opacity==0,"hidden original scene");
        Step(15,9200);
        Check(flow.Opacity==0,"never restart fade");
        Step(2,9300);
        Check(!flow.Armed && !flow.HoldMatte,"picker takes priority");
    }
    Step(9,10000);
    Step(12,11000);
    Step(26,12000,true);
    Check(!flow.Armed && !flow.HoldMatte,"early picker on 26");
    Step(9,13000);
    Step(12,14000);
    Step(26,15000);
    Step(9,15500);
    Check(flow.Visible && !flow.Connecting && !flow.HoldMatte,"cancel login");
}
{
    var s = Settings.Resolve(null);
    var flow = new LoginTransition();
    void Step(int stage, long ms) => flow.Update(s,stage,stage==9,false,false,ms);
    Step(9,0);
    Step(11,600);
    Step(12,1000);
    Step(12,1899);
    Check(flow.Prepare(s,12,false,false),"backing prepared during exit");
    Check(!flow.Prepare(s,12,true,false) && !flow.Prepare(s,12,false,true),"no preparation over dialogs or picker");
    s.PrepareEarly=false;
    Check(!flow.Prepare(s,12,false,false),"optional late preparation");
    s.PrepareEarly=true;
    Check(flow.Opacity==1 && !flow.Bridge(s,12,false,false),"delay before fade");
    Step(12,1900);
    Step(12,2150);
    Check(flow.Opacity==.5f && flow.HoldMatte,"early fade midpoint");
    Step(12,2400);
    Check(flow.Opacity==0 && flow.HoldMatte,"black before teardown");
    foreach(var (stage,time) in new[]{(26,2636),(27,2642),(27,2745),(28,3042),(15,3048)})
    {
        Step(stage,time);
        Check(flow.Opacity==0 && flow.Bridge(s,stage,false,false),"stay black during gap");
        Check(!flow.Bridge(s,stage,true,false) && !flow.Bridge(s,stage,false,true),"protect dialogs and picker");
        s.BridgeGap=false;
        Check(!flow.Bridge(s,stage,false,false),"gap disabled");
        s.BridgeGap=true;
    }
    Step(2,3054);
    Check(!flow.Bridge(s,2,false,false) && !flow.Bridge(s,27,false,false),"release bridge at selection");
    foreach(int stage in new[]{2,30,31,6,7,8})
        Check(LoginTransition.Cache(s,stage,59999) && !LoginTransition.Cache(s,stage,60000),"return cache expiry");
    foreach(int stage in new[]{-1,0,1,3,9,12,16,18,99})
        Check(!LoginTransition.Cache(s,stage,0),"exclude non-return states");
    s.CacheReturn=false;
    Check(!LoginTransition.Cache(s,2,0),"cache disabled");
    s.EarlyFade=false;
    Step(9,4000);
    Step(12,5000);
    Step(12,6600);
    Check(flow.Opacity==1,"early fade disabled");
}
{
    var s = Settings.Resolve(null);
    Check(s.StableHost && s.SeamlessSwitch && s.PrepareEarly && s.TraceBacking,"handoff defaults");
    foreach(var stage in new[]{0,1,9,30,31})
        Check(LoginTransition.Cache(s,stage,28000,true),"retain detached cache between stages");
    Check(!LoginTransition.Cache(s,-1,1,true) && !LoginTransition.Cache(s,9,60000,true),"login and expiry clear cache");
    s.RetainBetweenStages=false;
    Check(!LoginTransition.Cache(s,9,1,true),"strict cache policy");
}
Console.WriteLine($"PASS {count} offline assertions");


