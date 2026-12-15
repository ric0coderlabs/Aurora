using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles.Minecraft;
using AuroraRgb.Profiles.Minecraft.GSI;
using AuroraRgb.Profiles.Minecraft.Layers;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Layers;
using Common.Devices;
using Color=System.Drawing.Color;
using Slider=System.Windows.Controls.Slider;
using CheckBox=System.Windows.Controls.CheckBox;
using JsonSerializer=System.Text.Json.JsonSerializer;
internal static class Program
{
    static int pass,fail;
    static void Check(string n,Func<bool> f){bool b=false;try{b=f();}catch(Exception e){Console.WriteLine("EXCEPTION "+n+" "+e.GetBaseException().Message);}Console.WriteLine((b?"PASS ":"FAIL ")+n);if(b)pass++;else fail++;}
    [STAThread] static int Main(string[] args){
        var dir=Path.GetFullPath(args[0]);AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={pass} failed={fail}");return fail==0?0:1;
    }
    static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject{
        if(root is T t)yield return t;
        foreach(var obj in LogicalTreeHelper.GetChildren(root))if(obj is DependencyObject child)foreach(var c in Find<T>(child))yield return c;
    }
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(){
        Console.WriteLine("ASSEMBLY "+typeof(Control_Minecraft).Assembly.Location+" runtime="+Environment.Version);
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        AuroraRgb.Global.Configuration=new Configuration();
        _=new System.Windows.Application();SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        AuroraRgb.Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        var rows=new[]{
            new[]{DeviceKeys.F1,DeviceKeys.F2,DeviceKeys.F3,DeviceKeys.F4,DeviceKeys.F5,DeviceKeys.F6,DeviceKeys.F7,DeviceKeys.F8,DeviceKeys.F9,DeviceKeys.F10,DeviceKeys.F11,DeviceKeys.F12},
            new[]{DeviceKeys.ONE,DeviceKeys.TWO,DeviceKeys.THREE,DeviceKeys.FOUR,DeviceKeys.FIVE,DeviceKeys.SIX,DeviceKeys.SEVEN,DeviceKeys.EIGHT,DeviceKeys.NINE,DeviceKeys.ZERO},
            new[]{DeviceKeys.Q,DeviceKeys.W,DeviceKeys.E,DeviceKeys.R,DeviceKeys.T,DeviceKeys.Y,DeviceKeys.U,DeviceKeys.I,DeviceKeys.O,DeviceKeys.P},
            new[]{DeviceKeys.A,DeviceKeys.S,DeviceKeys.D,DeviceKeys.F,DeviceKeys.G,DeviceKeys.H,DeviceKeys.J,DeviceKeys.K,DeviceKeys.L,DeviceKeys.SEMICOLON},
            new[]{DeviceKeys.Z,DeviceKeys.X,DeviceKeys.C,DeviceKeys.V,DeviceKeys.B,DeviceKeys.N,DeviceKeys.M,DeviceKeys.COMMA,DeviceKeys.PERIOD,DeviceKeys.FORWARD_SLASH}
        };
        Effects.Canvas=new EffectCanvas(192,80,rows.SelectMany((row,y)=>row.Select((k,x)=>(k,r:new BitmapRectangle(x*16,y*16,16,16)))).ToDictionary(x=>x.k,x=>x.r));
        using var app=new Minecraft();using var profile=new MinecraftProfile();profile.SetApplication(app);
        typeof(AuroraRgb.Profiles.Application).GetProperty("Profile")!.SetValue(app,profile);
        var control=new Control_Minecraft(app);
        Slider SliderAt(int r,int c)=>Find<Slider>(control).Single(x=>Grid.GetRow(x)==r&&Grid.GetColumn(x)==c);
        CheckBox BoxAt(int r)=>Find<CheckBox>(control).Single(x=>Grid.GetRow(x)==r&&Grid.GetColumn(x)==1);
        GameStateMinecraft S()=>(GameStateMinecraft)app.Config.Event.GameState;
        Layer? L(string name)=>profile.Layers.SingleOrDefault(l=>l.Name==name);
        bool Paint(string name,DeviceKeys key,Func<Color,bool> f)=>L(name) is {} l&&f(l.Render(S()).Get(key));
        var opts=(JsonSerializerOptions)typeof(LightingStateManager).GetField("GameStateJsonSerializerOptions",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        GameStateMinecraft Parse(string json)=>JsonSerializer.Deserialize<GameStateMinecraft>(json,opts)!;
        var incoming=Parse("""{"player":{"inGame":true,"health":13,"healthMax":20},"world":{"dimensionID":-1,"worldTime":6000}}""");
        app.SetGameState(incoming);
        BoxAt(1).IsChecked=true;
        Check("preview owns independent state rather than mutating incoming packet",()=>!ReferenceEquals(S(),incoming)&&S().World.DimensionId==0&&incoming.Player.Health==13);
        Check("initial health and maximum match controls",()=>S().Player.Health==(float)SliderAt(2,1).Value&&S().Player.HealthMax==20);
        SliderAt(2,1).Value=10;
        Check("actual health half bar first red last transparent",()=>Paint("Health Bar",DeviceKeys.Z,c=>c.R==255&&c.A==255)&&Paint("Health Bar",DeviceKeys.FORWARD_SLASH,c=>c.A==0));
        SliderAt(3,1).Value=10;
        Check("absorption slider updates effect flag",()=>S().Player.Absorption==10&&S().Player.MinecraftPlayerEffects.HasAbsorption);
        Check("absorption bar renders visible partial gold",()=>Paint("Absorption Bar",DeviceKeys.ONE,c=>c.R>200&&c.G>150&&c.A==255)&&Paint("Absorption Bar",DeviceKeys.ZERO,c=>c.A==0));
        SliderAt(4,1).Value=10;SliderAt(5,1).Value=10;
        Check("food slider and default bar half progress",()=>S().Player.FoodLevel==10&&Paint("Food Bar",DeviceKeys.R,c=>c.A>0)&&Paint("Food Bar",DeviceKeys.P,c=>c.A==0));
        Check("armor slider and default bar half progress",()=>S().Player.Armor==10&&Paint("Armor Bar",DeviceKeys.F,c=>c.A>0)&&Paint("Armor Bar",DeviceKeys.SEMICOLON,c=>c.A==0));
        SliderAt(6,1).Value=.5;
        Check("experience half bar actual rendered color",()=>Paint("Experience Bar",DeviceKeys.F1,c=>c.R==255&&c.G==255&&c.A==255)&&Paint("Experience Bar",DeviceKeys.F12,c=>c.A==0));
        SliderAt(6,1).Value=0;
        Check("experience zero clears bar",()=>Paint("Experience Bar",DeviceKeys.F1,c=>c.A==0));
        SliderAt(3,1).Value=0;SliderAt(4,1).Value=0;SliderAt(5,1).Value=0;
        Check("absorption zero clears effect and bar",()=>!S().Player.MinecraftPlayerEffects.HasAbsorption&&Paint("Absorption Bar",DeviceKeys.ONE,c=>c.A==0));
        Check("food and armor zero clear bars",()=>Paint("Food Bar",DeviceKeys.R,c=>c.A==0)&&Paint("Armor Bar",DeviceKeys.F,c=>c.A==0));
        var rain=L("Raining")!;var rp=(SimpleParticleLayerProperties)rain.Handler.Properties;
        SliderAt(1,4).Value=.1;rain.Render(S());var light=rp.MinSpawnAmount+rp.MaxSpawnAmount;
        SliderAt(1,4).Value=1;rain.Render(S());var heavy=rp.MinSpawnAmount+rp.MaxSpawnAmount;
        Console.WriteLine($"RAIN light={light} heavy={heavy} spawning={rp.SpawningEnabled}");
        Check("rain strength increases actual particle spawn density",()=>heavy>light&&light>0&&rp.SpawningEnabled);
        int ParticleCount(Layer layer)
        {
            var t=layer.Handler.GetType();
            FieldInfo? field=null;
            while(t!=null&&field==null){field=t.GetField("_particles",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.DeclaredOnly);t=t.BaseType;}
            return ((System.Collections.ICollection)field!.GetValue(layer.Handler)!).Count;
        }
        // Actual compiled particle spawn/renderer, sampled after each 20ms step.
        (int Max,int Visible) Observe(Layer layer,int ms)
        {
            int max=0,visible=0;var timer=System.Diagnostics.Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<ms)
            {
                var rendered=layer.Render(S());max=Math.Max(max,ParticleCount(layer));
                if(rows.SelectMany(x=>x).Any(key=>rendered.Get(key).A>0))visible++;
                Thread.Sleep(20);
            }
            return (max,visible);
        }
        var high=Observe(rain,1300);
        SliderAt(1,4).Value=0;Observe(rain,1200);
        SliderAt(1,4).Value=.1;
        var low=Observe(rain,1300);
        Console.WriteLine($"RAIN_RENDER high_peak={high.Max} low_peak={low.Max} high_visible_frames={high.Visible} low_visible_frames={low.Visible}");
        Check("actual particle rendering has higher heavy-rain density",()=>high.Max>low.Max*2&&high.Visible>0&&low.Visible>0);
        SliderAt(1,4).Value=0;rain.Render(S());
        Check("rain zero stops spawning",()=>!rp.SpawningEnabled&&!S().World.IsRaining);
        var fire=L("On Fire")!;var fp=(SimpleParticleLayerProperties)fire.Handler.Properties;
        BoxAt(7).IsChecked=true;fire.Render(S());
        Check("burning starts actual fire spawning",()=>fp.SpawningEnabled&&S().Player.IsBurning);
        var burning=Observe(fire,600);
        Check("actual fire particles visibly render",()=>burning.Max>0&&burning.Visible>0);
        BoxAt(7).IsChecked=false;fire.Render(S());
        Check("burning false stops spawning",()=>!fp.SpawningEnabled&&!S().Player.IsBurning);
        Observe(fire,2200);
        Check("fire drains after spawning disabled",()=>ParticleCount(fire)==0);
        SliderAt(2,4).Value=.25;
        var top=L("Grass Block Top")!;var side=L("Grass Block Side")!;
        top.Render(S());side.Render(S());
        Check("overworld preview preserves original green and brown palette",()=>top.Handler.Properties.PrimaryColor.ToArgb()==Color.FromArgb(44,168,32).ToArgb()&&side.Handler.Properties.PrimaryColor.ToArgb()==Color.FromArgb(125,70,15).ToArgb());
        Check("background actual noon color",()=>{var h=(MinecraftBackgroundLayerHandler)side.Handler;h.Properties.Sequence=new KeySequence(new[]{DeviceKeys.F1});return h.Render(S()).Get(DeviceKeys.F1).ToArgb()==h.Properties.PrimaryColor.ToArgb();});
        Check("background wraps day cycle at 24000 ticks",()=>{var h=(MinecraftBackgroundLayerHandler)side.Handler;S().World.WorldTime=6000;var a=h.Render(S()).Get(DeviceKeys.F1);S().World.WorldTime=30000;return h.Render(S()).Get(DeviceKeys.F1).ToArgb()==a.ToArgb();});
        Check("sunrise at zero is between day and night",()=>{var h=(MinecraftBackgroundLayerHandler)side.Handler;S().World.WorldTime=0;var c=h.Render(S()).Get(DeviceKeys.F1);return c.ToArgb()!=h.Properties.PrimaryColor.ToArgb()&&c.ToArgb()!=h.Properties.SecondaryColor.ToArgb();});
        SliderAt(2,4).Value=.25;SliderAt(2,1).Value=15;SliderAt(6,1).Value=.75;SliderAt(1,4).Value=.8;BoxAt(7).IsChecked=true;
        BoxAt(1).IsChecked=false;
        Check("out of game hides bars",()=>Paint("Health Bar",DeviceKeys.Z,c=>c.A==0)&&Paint("Experience Bar",DeviceKeys.F1,c=>c.A==0));
        rain.Render(S());fire.Render(S());
        Check("out of game stops rain and fire spawning",()=>!rp.SpawningEnabled&&!fp.SpawningEnabled);
        BoxAt(1).IsChecked=true;
        Check("return to game retains preview sliders",()=>S().Player.Health==15&&Math.Abs(S().Player.Experience-.75)<.001&&S().World.RainStrength>.79);
        var malformed=Parse("""{"player":null,"world":null,"game":null}""");app.SetGameState(malformed);
        Check("missing game and world nodes do not crash custom layers",()=>{foreach(var l in profile.Layers.Where(l=>l.Handler.GetType().Namespace=="AuroraRgb.Profiles.Minecraft.Layers"))l.Handler.Render(malformed);return true;});
        Check("preview slider repairs null packet without mutating it",()=>{SliderAt(2,1).Value=12;return S().Player.Health==12&&malformed.Player==null;});
        app.SetGameState(incoming);control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Check("unload leaves replacement packet untouched",()=>ReferenceEquals(S(),incoming)&&incoming.Player.Health==13);
        // Repeated preview sessions do not mutate or retain obsolete packets.
        BoxAt(1).IsChecked=false;BoxAt(1).IsChecked=true;
        for(int i=1;i<=5;i++)
        {
            SliderAt(2,1).Value=i;SliderAt(4,1).Value=2*i;SliderAt(5,1).Value=i;
        }
        Check("repeated preview changes remain consistent",()=>S().Player.Health==5&&S().Player.FoodLevel==10&&S().Player.Armor==5&&incoming.Player.Health==13);
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
        Check("unload resets owned preview state",()=>!S().Player.InGame&&S().Player.Health==0);
        // Shared reset handler remains outside assignment. No dialog can be
        // opened with the missing selection; observe the actual exception.
        try{
            var manager=new AuroraRgb.Settings.Controls.Control_ProfileManager();
            typeof(AuroraRgb.Settings.Controls.Control_ProfileManager).GetMethod("btnProfileReset_Click",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(manager,new object?[]{null,new RoutedEventArgs()});
            Console.WriteLine("SHARED_RESET no exception");
        }catch(Exception e){Console.WriteLine("SHARED_RESET "+e.GetBaseException().GetType().Name);}
    }
}
