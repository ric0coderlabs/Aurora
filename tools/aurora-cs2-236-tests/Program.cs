using System.IO;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles.CSGO;
using AuroraRgb.Profiles.CSGO.GSI;
using AuroraRgb.Profiles.CSGO.GSI.Nodes;
using AuroraRgb.Profiles.CSGO.Layers;
using AuroraRgb.Settings;
using Common.Devices;
using Button=System.Windows.Controls.Button;
using ComboBox=System.Windows.Controls.ComboBox;
using CheckBox=System.Windows.Controls.CheckBox;
using Color=System.Drawing.Color;
using JsonSerializer=System.Text.Json.JsonSerializer;
internal static class Program
{
    static int pass,fail;
    static readonly BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Check(string n,Func<bool> f){bool b=false;try{b=f();}catch(Exception e){Console.WriteLine("EXCEPTION "+n+" "+e.GetBaseException().Message);}Console.WriteLine((b?"PASS ":"FAIL ")+n);if(b)pass++;else fail++;}
    [STAThread] static int Main(string[] args){
        string dir=Path.GetFullPath(args[0]);AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={pass} failed={fail}");return fail==0?0:1;
    }
    static void Pump(int ms=30){var f=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};timer.Tick+=(_,_)=>{timer.Stop();f.Continue=false;};timer.Start();Dispatcher.PushFrame(f);}
    const string Payload="""{"provider":{"steamid":"fixture"},"player":{"steamid":"fixture","team":"CT","activity":"playing","state":{"health":75,"armor":40,"round_kills":0,"round_killhs":0,"flashed":0,"smoked":0,"burning":0},"weapons":{"weapon_0":{"name":"weapon_ak47","type":"Rifle","state":"active","ammo_clip":15,"ammo_clip_max":30}}},"round":{"phase":"live"},"map":{"phase":"live","team_ct":{"score":2},"team_t":{"score":1}},"previously":{"player":{"state":{"health":100,"round_kills":0,"round_killhs":0}},"round":{"phase":"live"}}}""";
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(){
        Console.WriteLine("ASSEMBLY "+typeof(ControlCsgo).Assembly.Location+" runtime="+Environment.Version);
        var sink=new Serilog.LoggerConfiguration();AuroraRgb.Global.logger=sink.CreateLogger();
        AuroraRgb.Global.Configuration=new Configuration();_=new System.Windows.Application();SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        AuroraRgb.Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        var keys=new[]{DeviceKeys.F1,DeviceKeys.F2,DeviceKeys.F3,DeviceKeys.F4,DeviceKeys.F5,DeviceKeys.F6,DeviceKeys.F7,DeviceKeys.F8,DeviceKeys.F9,DeviceKeys.F10,DeviceKeys.F11,DeviceKeys.F12,DeviceKeys.ONE,DeviceKeys.TWO,DeviceKeys.THREE,DeviceKeys.FOUR,DeviceKeys.FIVE,DeviceKeys.SIX,DeviceKeys.SEVEN,DeviceKeys.EIGHT,DeviceKeys.NINE,DeviceKeys.ZERO,DeviceKeys.MINUS,DeviceKeys.EQUALS,DeviceKeys.Z,DeviceKeys.X,DeviceKeys.C,DeviceKeys.V,DeviceKeys.B,DeviceKeys.N,DeviceKeys.M,DeviceKeys.COMMA,DeviceKeys.PERIOD,DeviceKeys.FORWARD_SLASH,DeviceKeys.G1,DeviceKeys.G2,DeviceKeys.G3,DeviceKeys.G4,DeviceKeys.G5};
        Effects.Canvas=new EffectCanvas(keys.Length*16,16,keys.Select((k,i)=>(k,r:new BitmapRectangle(i*16,0,16,16))).ToDictionary(x=>x.k,x=>x.r));
        var opts=(JsonSerializerOptions)typeof(LightingStateManager).GetField("GameStateJsonSerializerOptions",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        GameStateCsgo Parse(string json)=>JsonSerializer.Deserialize<GameStateCsgo>(json,opts)!;
        var fresh=new GameStateCsgo();var second=new GameStateCsgo();
        Check("fresh current and previous player state independent",()=>!ReferenceEquals(fresh.Player.State,second.Player.State)&&!ReferenceEquals(fresh.Player.State,fresh.Previously.Player.State)&&!ReferenceEquals(fresh.Previously.Player.State,second.Previously.Player.State));
        Check("fresh provider round map weapons independent",()=>!ReferenceEquals(fresh.Provider,second.Provider)&&!ReferenceEquals(fresh.Round,second.Round)&&!ReferenceEquals(fresh.Map,second.Map)&&!ReferenceEquals(fresh.Player.Weapons,second.Player.Weapons));
        Check("fresh missing current health stays unavailable",()=>fresh.Player.State.Health==-1&&fresh.Previously.Player.State.Health==-1);
        var parsed=Parse(Payload);
        Check("actual typed JSON preserves live health armor and ammo",()=>parsed.Player.State.Health==75&&parsed.Player.State.Armor==40&&parsed.Player.Weapons.ActiveWeapon.AmmoClip==15);
        Check("actual typed JSON preserves previous player state",()=>parsed.Previously.Player.State.Health==100&&parsed.Previously.Player.State.RoundKills==0);
        Check("null nested nodes normalized for generated access",()=>{var n=Parse("""{"provider":null,"player":{"state":null,"weapons":null,"match_stats":null},"round":null,"map":null,"previously":{"player":null,"round":null}}""");return n.Player.State.Health==-1&&n.Player.Weapons.Count==0&&n.Previously.Player.State.Health==-1&&n.Provider!=null&&n.Map!=null&&n.Round!=null;});
        Check("previous true markers preserve safe unknown nodes",()=>{var n=Parse("""{"previously":{"player":true,"round":true}}""");return n.Previously.Player.State.Health==-1&&n.Previously.Round.Phase==RoundPhase.Undefined;});
        Check("null weapon dictionary entries not enumerated",()=>Parse("""{"player":{"weapons":{"weapon_0":null}}}""").Player.Weapons.Count==0);
        using var app=new CSGO();
        using var frame=new EffectFrame();
        Check("fresh missing selected profile overlay safe",()=>{app.UpdateOverlayLights(frame);return frame.GetOverlayLayers().Count==0;});
        Check("application reset with absent profile safe",()=>{app.ResetProfile();return app.Profile==null;});
        using var profile=new CSGOProfile();
        profile.SetApplication(app);
        typeof(AuroraRgb.Profiles.Application).GetProperty("Profile")!.SetValue(app,profile);
        Check("default empty overlay renders safely",()=>{app.UpdateOverlayLights(frame);return frame.GetOverlayLayers().Count==0;});
        app.SetGameState(parsed);
        var health=profile.Layers.Single(l=>l.Name=="Health Indicator");
        var ammo=profile.Layers.Single(l=>l.Name=="Ammo Indicator");
        Check("actual default health layer renders live data",()=>health.Render(parsed).Get(DeviceKeys.F1).G==255&&health.Render(parsed).Get(DeviceKeys.F12).R==255);
        Check("actual default ammo layer renders live data",()=>ammo.Render(parsed).Get(DeviceKeys.ONE).B==255&&ammo.Render(parsed).Get(DeviceKeys.EQUALS).R==255);
        profile.OverlayLayers.Add(health);
        Check("enabled overlay layer renders one entry",()=>{frame.Reset();app.UpdateOverlayLights(frame);return frame.GetOverlayLayers().Count==1;});
        health.Enabled=false;
        Check("disabled overlay layer omitted",()=>{frame.Reset();app.UpdateOverlayLights(frame);return frame.GetOverlayLayers().Count==0;});
        health.Enabled=true;profile.OverlayLayers.Clear();
        app.ResetGameState();
        var control=new ControlCsgo(app);
        T Get<T>(string n) where T:class=>(T)control.FindName(n);
        void Click(string n)=>Get<Button>(n).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        GameStateCsgo S()=>(GameStateCsgo)app.Config.Event.GameState;
        var slider=Get<Slider>("preview_health_slider");
        slider.Value=60;
        Check("health slider activates live preview without requiring team selection",()=>S().Round.Phase==RoundPhase.Live&&S().Player.State.Health==60&&health.Render(S()).Get(DeviceKeys.F1).G>0);
        Get<ComboBox>("preview_team").SelectedItem=PlayerTeam.CT;
        slider.Value=50;
        Check("health slider after team selection renders both ends",()=>S().Player.State.Health==50&&health.Render(S()).Get(DeviceKeys.F1).G==255&&health.Render(S()).Get(DeviceKeys.F12).R==255);
        Check("armor slider exists and updates armor",()=>{var armor=Get<Slider>("preview_armor_slider");if(armor==null)return false;armor.Value=40;return S().Player.State.Armor==40;});
        Check("default armor layer renders preview",()=>{var a=profile.Layers.SingleOrDefault(x=>x.Name=="Armor Indicator");return a!=null&&a.Render(S()).Get(DeviceKeys.Z).A>0;});
        Get<Slider>("preview_ammo_slider").Value=45;
        Check("preview ammo uses real owned active weapon",()=>S().Player.Weapons.Count>0&&S().Player.Weapons.ActiveWeapon.AmmoClip==45&&S().Player.Weapons.ActiveWeapon.AmmoClipMax==100);
        Check("preview does not mutate other default game state",()=>second.Player.State.Health==-1&&second.Player.Weapons.ActiveWeapon.AmmoClip==0&&second.Round.Phase==RoundPhase.Undefined);
        Click("preview_respawn");
        Check("respawn produces independent current 100 previous 99",()=>S().Player.State.Health==100&&S().Previously.Player.State.Health==99);
        slider.Value=30;Pump(650);
        Check("respawn delay does not overwrite newer health edit",()=>S().Player.State.Health==30);
        Click("preview_respawn");Pump(650);
        Check("respawn settles to current slider with previous full health",()=>S().Player.State.Health==30&&S().Previously.Player.State.Health==100);
        var kill=profile.Layers.Single(x=>x.Name=="Kills Indicator");
        Click("preview_kills_reset");Pump(600);
        Click("preview_addkill");
        Check("regular kill preview paints actual first key",()=>kill.Render(S()).Get(DeviceKeys.G1).A>0&&S().Player.State.RoundKills==1);
        Click("preview_addkill_hs");
        Check("headshot preview paints actual second key red",()=>kill.Render(S()).Get(DeviceKeys.G2).R==255&&kill.Render(S()).Get(DeviceKeys.G2).G==0&&S().Player.State.RoundKillHS==1);
        Click("preview_kills_reset");Pump(600);
        Check("kill reset clears actual lit keys",()=>kill.Render(S()).Get(DeviceKeys.G1).A==0&&kill.Render(S()).Get(DeviceKeys.G2).A==0&&S().Player.State.RoundKills==0);
        var death=profile.Layers.Single(x=>x.Name=="Death Effect");
        slider.Value=70;slider.Value=0;
        Check("health transition to zero triggers actual death layer",()=>death.Render(S()).Get(DeviceKeys.F1).A>0);
        slider.Value=100;
        Check("respawn clears death effect immediately",()=>death.Render(S()).Get(DeviceKeys.F1).A==0);
        var malformed=Parse("""{"player":null,"round":null,"map":null,"provider":null,"previously":null}""");
        app.SetGameState(malformed);
        // Direct handlers catch errors, avoiding modal exception reporting paths.
        Check("all CS2-specific handlers accept missing or null nodes",()=>{foreach(var l in profile.Layers.Where(l=>l.Handler.GetType().Namespace=="AuroraRgb.Profiles.CSGO.Layers"))l.Handler.Render(malformed);return true;});
        // WPF async event exceptions trapped only inside isolated dispatcher.
        var errors=new List<Exception>();
        System.Windows.Application.Current.DispatcherUnhandledException+=(_,e)=>{errors.Add(e.Exception);e.Handled=true;};
        Click("preview_respawn");Click("preview_addkill");Pump(650);
        Check("respawn and kill controls do not crash on null state",()=>errors.Count==0);
        app.ResetGameState();
        Click("preview_addkill");app.ResetGameState();Pump(650);
        Check("reset cancels stale delayed kill state",()=>S().Player.State.RoundKills==-1);
        // Validate actual preview buttons and delayed timer callbacks against
        // a replaced GSI packet and unloaded control.
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Get<ComboBox>("preview_team").SelectedItem=PlayerTeam.CT;
        slider.Value=80;
        var armorSlider=Get<Slider>("preview_armor_slider");
        if(armorSlider!=null)armorSlider.Value=40;
        Check("armor actual selected keys and empty keys have distinct colors",()=>{
            var a=profile.Layers.SingleOrDefault(x=>x.Name=="Armor Indicator");if(a==null)return false;
            var layer=a.Render(S());return layer.Get(DeviceKeys.Z).ToArgb()==Color.FromArgb(0,128,255).ToArgb()&&layer.Get(DeviceKeys.FORWARD_SLASH).ToArgb()==Color.FromArgb(35,35,35).ToArgb();
        });
        Click("preview_bomb_start");
        Check("actual preview bomb start sets planted and enables defuse",()=>S().Round.Bomb==BombState.Planted&&Get<Button>("preview_bomb_defused").IsEnabled&&!Get<Button>("preview_bomb_start").IsEnabled);
        var replacement=Parse(Payload);app.SetGameState(replacement);
        Check("stale bomb timer cannot mutate replacement packet",()=>{
            typeof(ControlCsgo).GetMethod("preview_bomb_timer_Tick",Hidden)!.Invoke(control,new object?[]{null,EventArgs.Empty});
            return replacement.Round.Bomb==BombState.Undefined;
        });
        slider.Value=85;
        Click("preview_bomb_start");Click("preview_bomb_defused");
        Check("actual defuse button settles preview bomb",()=>S().Round.Bomb==BombState.Defused);
        typeof(ControlCsgo).GetMethod("preview_bomb_remove_effect_timer_Tick",Hidden)!.Invoke(control,new object?[]{null,EventArgs.Empty});
        Check("remove timer clears current preview bomb",()=>S().Round.Bomb==BombState.Undefined);
        Click("preview_respawn");Click("preview_addkill");Click("preview_addkill_hs");Click("preview_kills_reset");
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));Pump(650);
        Check("unload resets owned preview and blocks delayed updates",()=>S().Player.State.Health==-1&&S().Player.State.RoundKills==-1);
        // Settings-only gate test, no application settings saved.
        var settings=new NewJsonApplicationSettings{IsEnabled=true,IsOverlayEnabled=true};
        typeof(ObjectSettings<ApplicationSettings>).GetProperty("Settings")!.SetValue(app,settings);
        typeof(AuroraRgb.Profiles.Application).GetProperty("Initialized")!.SetValue(app,true);
        Check("profile and overlay enabled state available",()=>app.IsEnabled&&app.IsOverlayEnabled);
        settings.IsEnabled=false;settings.IsOverlayEnabled=false;
        Check("disabled profile and overlay report false",()=>!app.IsEnabled&&!app.IsOverlayEnabled);
        var old=profile.Layers.ToArray();app.ResetProfile();Pump();
        Check("application profile reset recreates default layers and empty overlay",()=>profile.Layers.Count>0&&profile.OverlayLayers.Count==0&&!ReferenceEquals(old[0],profile.Layers[0]));
        foreach(var l in old)l.Dispose();
        // Dispose pre-existing preview timers in baseline without opening a window.
        foreach(var name in new[]{"_previewBombTimer","_previewBombRemoveEffectTimer"})
            if(typeof(ControlCsgo).GetField(name,Hidden)?.GetValue(control) is IDisposable timer)timer.Dispose();
        control.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
    }
}
