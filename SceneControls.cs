using Dalamud.Bindings.ImGui;
using System.Numerics;
namespace CustomTitle;

public sealed partial class Plugin
{
    private int lampIndex,themeIndex;
    private string themeName="";
    private DateTime lastDay;
    private void CheckCalendar()
    {
        lastDay=DateTime.Today;
        if(settings.Calendar.Update(settings,lastDay))
        {
            reload=true;
            colourStatus.Clear();
            Save();
        }
    }

    private void ThemeControls()
    {
        if(!ImGui.CollapsingHeader("Themes and seasons")) return;
        var cal=settings.Calendar;
        var all=cal.Themes;
        if(ImGui.Checkbox("Use annual schedule",ref cal.Enabled)) { CheckCalendar(); Save(); }
        ImGui.TextWrapped("Local dates, inclusive. First match wins. When a season ends your previous look returns. Save edits before switching.");
        if(cal.Active!="") ImGui.Text("Scheduled theme: "+cal.Active);
        ImGui.InputText("New theme name",ref themeName,49);
        var name=themeName.Trim();
        if(name.Length>0 && !name.Contains('#') && !all.Any(t=>string.Equals(t.Name,name,StringComparison.OrdinalIgnoreCase)))
        {
            if(ImGui.Button("Save current look as new theme"))
            {
                all.Add(new Theme{Name=name,Look=settings.Snapshot()});
                themeName=""; themeIndex=all.Count-1; Save();
            }
        }
        else ImGui.TextDisabled("Enter a unique name without # to save this look.");
        if(all.Count==0) return;
        themeIndex=Math.Clamp(themeIndex,0,all.Count-1);
        var names=all.Select(t=>t.Name).ToArray();
        ImGui.Combo("Saved theme",ref themeIndex,names,names.Length);
        var t=all[themeIndex];
        if(ImGui.Button("Load and pause schedule"))
        {
            cal.Enabled=false; cal.Update(settings,DateTime.Today);
            settings.Apply(t.Look); colourStatus.Clear(); reload=true; Save();
        }
        ImGui.SameLine();
        if(ImGui.Button("Update...")) ImGui.OpenPopup("Update theme");
        ImGui.SameLine();
        if(ImGui.Button("Remove...")) ImGui.OpenPopup("Remove theme");
        if(ImGui.BeginPopup("Update theme"))
        {
            if(ImGui.Button("Replace "+t.Name+" with current look")) { t.Look=settings.Snapshot(); Save(); ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
        }
        if(ImGui.BeginPopup("Remove theme"))
        {
            if(ImGui.Button("Confirm removal of "+t.Name))
            { all.RemoveAt(themeIndex); CheckCalendar(); Save(); ImGui.CloseCurrentPopup(); }
            ImGui.EndPopup();
            return;
        }
        bool changed=ImGui.Checkbox("Include this theme in schedule",ref t.Annual);
        if(t.Annual)
        {
            ImGui.TextWrapped("Month and day as MMDD. Use 201 for February 1. Dates can span New Year.");
            changed |= ImGui.InputInt("Start MMDD",ref t.From);
            changed |= ImGui.InputInt("End MMDD",ref t.Through);
            if(ImGui.Button("December")) { t.From=1201;t.Through=1231;changed=true; }
            ImGui.SameLine();
            if(ImGui.Button("Valentione (Feb 1-14)")) { t.From=201;t.Through=214;changed=true; }
            if(!Theme.Valid(t.From)||!Theme.Valid(t.Through)) ImGui.Text("Invalid date. This rule is skipped.");
        }
        if(changed) { CheckCalendar(); Save(); }
    }

    private void LightControls()
    {
        if(!ImGui.CollapsingHeader("Twinkling lights and lantern")) return;
        var lights=settings.Lights;
        var bulbs=lights.Bulbs;
        if(ImGui.Checkbox("Twinkling lights",ref lights.Enabled)) Save();
        lampIndex=Math.Clamp(lampIndex,0,bulbs.Count);
        var names=Enumerable.Range(0,bulbs.Count+1).Select(i=>i==0?"Lantern":"Light "+i).ToArray();
        ImGui.Combo("Edit light",ref lampIndex,names,names.Length);
        var lamp=lampIndex==0?lights.Lantern:bulbs[lampIndex-1];
        bool changed=false;
        if(texture!=null)
        {
            ImGui.TextWrapped("Select a light above, then click or drag on the picture to move it.");
            var w=Math.Min(ImGui.GetContentRegionAvail().X,Math.Min(530f,290f*texture.Width/texture.Height));
            if(w>1)
            {
                var size=new Vector2(w,w*texture.Height/texture.Width);
                var origin=ImGui.GetCursorScreenPos();
                ImGui.InvisibleButton("##lamp",size);
                var draw=ImGui.GetWindowDrawList();
                draw.AddImage(texture.Handle,origin,origin+size);
                if(ImGui.IsItemActive())
                {
                    var uv=Vector2.Clamp((ImGui.GetMousePos()-origin)/size,Vector2.Zero,Vector2.One);
                    lamp.X=uv.X*100; lamp.Y=uv.Y*100;
                }
                changed=ImGui.IsItemDeactivated();
                for(int i=0;i<=bulbs.Count;i++)
                {
                    var b=i==0?lights.Lantern:bulbs[i-1];
                    var p=origin+size*new Vector2(b.X,b.Y)/100;
                    draw.AddCircleFilled(p,i==lampIndex?6:3,0xFF111122);
                    draw.AddCircleFilled(p,i==lampIndex?4:2,i==lampIndex?0xFF68FF82u:0xFF9ADFFFu);
                }
            }
        }
        changed |= ImGui.Checkbox("This light enabled",ref lamp.Enabled);
        changed |= ImGui.SliderFloat("Light X",ref lamp.X,0,100,"%.2f%%");
        changed |= ImGui.SliderFloat("Light Y",ref lamp.Y,0,100,"%.2f%%");
        changed |= ImGui.SliderInt("Glow diameter",ref lamp.Size,8,900,"%d px");
        changed |= ImGui.SliderInt("Light brightness",ref lamp.Power,0,100,"%d%%");
        changed |= ImGui.SliderInt("Pulse strength",ref lamp.Pulse,0,100,"%d%%");
        changed |= ImGui.SliderInt("Pulses per minute",ref lamp.Speed,1,120);
        var rgb=new Vector3(lamp.Colour>>16&255,lamp.Colour>>8&255,lamp.Colour&255)/255;
        if(ImGui.ColorEdit3("Light colour",ref rgb))
        {
            rgb=Vector3.Clamp(rgb,Vector3.Zero,Vector3.One)*255;
            lamp.Colour=((int)MathF.Round(rgb.X)<<16)|((int)MathF.Round(rgb.Y)<<8)|(int)MathF.Round(rgb.Z);
            changed=true;
        }
        if(changed) { lamp.Clamp(); Save(); }
        if(ImGui.Button("Apply light colour")) reload=true;
        if(bulbs.Count<Lighting.Max)
        {
            ImGui.SameLine();
            if(ImGui.Button("Add light")) { bulbs.Add(new Lamp()); lampIndex=bulbs.Count; reload=true; Save(); }
        }
        if(lampIndex>0)
        {
            ImGui.SameLine();
            if(ImGui.Button("Remove light")) { bulbs.RemoveAt(lampIndex-1); lampIndex--; reload=true; Save(); }
        }
        if(ImGui.Button("Reset festive lighting")) { settings.Lights=Lighting.Festive(); lampIndex=0; reload=true; Save(); }
    }
}
