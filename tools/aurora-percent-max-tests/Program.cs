using System.IO;
using System.Drawing;
using System.Runtime.Loader;
using System.Runtime.CompilerServices;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles.LeagueOfLegends.GSI;
using AuroraRgb.Profiles.LeagueOfLegends;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Layers;
using Common.Devices;
internal static class Program
{
    static int pass,fail;
    static void Check(string n,bool b){Console.WriteLine((b?"PASS ":"FAIL ")+n);if(b)pass++;else fail++;}
    [STAThread] static int Main(string[] args){
        var dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={pass} failed={fail}");return fail==0?0:1;
    }
    static readonly DeviceKeys[] Keys=[DeviceKeys.F1,DeviceKeys.F2,DeviceKeys.F3,DeviceKeys.F4];
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(){
        Console.WriteLine("ASSEMBLY "+typeof(PercentLayerHandler).Assembly.Location+" runtime="+Environment.Version);
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        AuroraRgb.Global.Configuration=new Configuration();
        _=new System.Windows.Application();
        AuroraRgb.Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        Effects.Canvas=new EffectCanvas(64,16,Keys.Select((k,i)=>(k,r:new BitmapRectangle(i*16,0,16,16))).ToDictionary(x=>x.k,x=>x.r));
        using var app=new LoL();
        foreach(var mode in Enum.GetValues<PercentEffectType>()){
            using var h=new PercentLayerHandler();
            h.Properties.Sequence=new KeySequence(Keys);
            h.Properties.PrimaryColor=Color.Red;h.Properties.SecondaryColor=Color.Blue;
            h.Properties.PercentType=mode;
            h.Properties.VariablePath=new VariablePath("Player/ChampionStats/HealthCurrent");
            h.Properties.MaxVariablePath=new VariablePath("Player/ChampionStats/HealthMax");
            h.SetApplication(app);
            var s=new GameState_LoL();
            int[] Render(double v,double max){s.Player.ChampionStats.HealthCurrent=(float)v;s.Player.ChampionStats.HealthMax=(float)max;return Keys.Select(k=>h.Render(s).Get(k).ToArgb()).ToArray();}
            var initial=Render(0,100);
            Check(mode+" initial zero rendered", initial.Any(c=>Color.FromArgb(c).A>0));
            var full=Render(100,100);var half=Render(100,200);
            Check(mode+" max-only change updates pixels",!full.SequenceEqual(half));
            var invalid=Render(100,0);
            Check(mode+" zero maximum clears invalid output",invalid.All(c=>Color.FromArgb(c).A==0));
            Check(mode+" negative maximum remains clear",Render(100,-100).All(c=>Color.FromArgb(c).A==0));
            Check(mode+" NaN maximum remains clear",Render(100,double.NaN).All(c=>Color.FromArgb(c).A==0));
            Check(mode+" infinite maximum remains clear",Render(100,double.PositiveInfinity).All(c=>Color.FromArgb(c).A==0));
            Check(mode+" valid maximum recovers",Render(100,100).SequenceEqual(full));
            Check(mode+" nonfinite current clears",Render(double.NaN,100).All(c=>Color.FromArgb(c).A==0));
            Check(mode+" positive infinity current clears",Render(double.PositiveInfinity,100).All(c=>Color.FromArgb(c).A==0));
            Check(mode+" negative finite current clamps like zero",Render(-10,100).SequenceEqual(Render(0,100)));
            Check(mode+" over maximum clamps like full",Render(200,100).SequenceEqual(Render(100,100)));
        }
        using var constant=new PercentLayerHandler();
        constant.Properties.Sequence=new KeySequence(Keys);
        constant.Properties.PrimaryColor=Color.Red;constant.Properties.SecondaryColor=Color.Blue;
        constant.Properties.PercentType=PercentEffectType.AllAtOnce;
        constant.Properties.VariablePath=new VariablePath("50");
        constant.Properties.MaxVariablePath=new VariablePath("100");
        constant.SetApplication(app);
        var state=new GameState_LoL();
        var c=constant.Render(state).Get(Keys[0]);
        Check("constant path half color",c.R>=125&&c.R<=130&&c.B>=125&&c.B<=130);
        constant.Properties.MaxVariablePath=new VariablePath("200");
        var d=constant.Render(state).Get(Keys[0]);
        Check("constant maximum changes color",d.R>=62&&d.R<=65&&d.B>=190&&d.B<=193);
        constant.Properties.BlinkThreshold=1;
        var seen=new HashSet<int>();for(int i=0;i<10;i++){seen.Add(constant.Render(state).Get(Keys[0]).ToArgb());Thread.Sleep(65);}
        Check("steady value active blink animates",seen.Count>1);
        constant.Properties.BlinkThreshold=0;
        constant.Properties.PrimaryColor=Color.Green;
        Check("property invalidation updates unchanged sample",constant.Render(state).Get(Keys[0]).G>0);
        constant.Properties.SetOverride("_Value",75d);
        constant.Properties.SetOverride("_MaxValue",100d);
        Check("actual value and max overrides take precedence",constant.Render(state).Get(Keys[0]).G>=94);
        constant.Properties.SetOverride("_MaxValue",300d);
        Check("maximum override updates independent of current override",constant.Render(state).Get(Keys[0]).G<=34);
        constant.Properties.SetOverride("_MaxValue",null);
        constant.Properties.SetOverride("_Value",null);
        Check("removing overrides restores constant paths",constant.Render(state).Get(Keys[0]).G>=30&&constant.Render(state).Get(Keys[0]).G<=34);
        using var csApp=new AuroraRgb.Profiles.CSGO.CSGO();
        using var cs=new PercentLayerHandler();
        cs.Properties.Sequence=new KeySequence(Keys);cs.Properties.PrimaryColor=Color.Red;cs.Properties.SecondaryColor=Color.Blue;
        cs.Properties.PercentType=PercentEffectType.AllAtOnce;
        cs.Properties.VariablePath=new VariablePath("Player/State/Health");cs.Properties.MaxVariablePath=new VariablePath("Player/State/Armor");
        cs.SetApplication(csApp);
        var csState=new AuroraRgb.Profiles.CSGO.GSI.GameStateCsgo{Player=new AuroraRgb.Profiles.CSGO.GSI.Nodes.PlayerNode{State=new AuroraRgb.Profiles.CSGO.GSI.Nodes.PlayerStateNode{Health=50,Armor=100}}};
        var csHalf=cs.Render(csState).Get(Keys[0]);
        csState.Player.State.Armor=50;
        Check("second game generated GSI max-only change refreshes",csHalf.R>=125&&csHalf.R<=130&&cs.Render(csState).Get(Keys[0]).R==255);
        csState.Player.State.Armor=0;
        Check("second game zero max clears stale full bar",cs.Render(csState).Get(Keys[0]).A==0);
        csState.Player.State.Armor=100;
        Check("second game recovers to previous half",cs.Render(csState).Get(Keys[0]).ToArgb()==csHalf.ToArgb());
        var json=Newtonsoft.Json.JsonConvert.SerializeObject(cs.Properties);
        var restored=Newtonsoft.Json.JsonConvert.DeserializeObject<PercentLayerHandlerProperties>(json)!;
        Check("existing serialized variable paths and mode preserved",restored.VariablePath.GsiPath=="Player/State/Health"&&restored.MaxVariablePath.GsiPath=="Player/State/Armor"&&restored.PercentType==PercentEffectType.AllAtOnce);

    }
}
