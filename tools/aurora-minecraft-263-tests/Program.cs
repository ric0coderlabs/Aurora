using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AuroraRgb.Controls;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles;
using AuroraRgb.Profiles.Minecraft.GSI;
using AuroraRgb.Profiles.OBS;
using AuroraRgb.Profiles.Osu.GSI;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Overrides.Logic;
using AuroraRgb.Utils;
using Newtonsoft.Json.Serialization;
using AApp=AuroraRgb.Profiles.Application;
using JsonSerializer=System.Text.Json.JsonSerializer;
internal static class Program
{
    static int passed,failed;
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    const string Payload="""
    {"provider":{"name":"javaw.exe","appid":0},"game":{"controlsGuiOpen":true,"chatGuiOpen":false,"keys":[{"keyCode":30,"modifier":"NONE","context":"IN_GAME"}]},"player":{"inGame":true,"health":17.5,"healthMax":20,"armor":7,"foodLevel":13,"experience":0.25,"experienceLevel":9,"isDead":false,"isInWater":true,"playerEffects":{"has_poison":true}},"world":{"worldTime":1234,"isRaining":true,"rainStrength":0.5,"dimensionID":-1}}
    """;
    static void Check(string name,Func<bool> test)
    {
        bool ok=false;try{ok=test();}catch(Exception e){Console.WriteLine("EXCEPTION "+name+": "+e.GetType().Name+" "+e.Message);}
        Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(ok)passed++;else failed++;
    }
    [STAThread]
    static int Main(string[] args)
    {
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");return failed==0?0:1;
    }
    sealed class FixtureApp: AApp
    {
        public FixtureApp(Type state):base(new LightEventConfig{ID="isolated-"+Guid.NewGuid(),Name="Fixture",ProfileType=typeof(ApplicationProfile),GameStateType=state}){}
    }
    sealed class Context
    {
        public AApp App {get;set;}=null!;
    }
    static string Value(PropertyEntryToValueConverter c,GameStateParameterLookupEntry e)=>
        c.Convert(e,typeof(string),null,CultureInfo.InvariantCulture).ToString()!;
    static string Value(PropertyEntryToValueConverter c,AApp app,string path)=>Value(c,app.ParameterLookup[path]);
    static VariablePath V(string path)=>new(path);
    static GameStateMinecraft Typed(string json,JsonSerializerOptions opts)=>JsonSerializer.Deserialize<GameStateMinecraft>(json,opts)!;
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        Console.WriteLine("ASSEMBLY "+typeof(GameStateMinecraft).Assembly.Location+" runtime="+Environment.Version);
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        _=new System.Windows.Application();
        using var mc=new AuroraRgb.Profiles.Minecraft.Minecraft();
        using var obs=new FixtureApp(typeof(GameStateObs));
        using var legacy=new FixtureApp(typeof(GameState_Osu));
        var options=(JsonSerializerOptions)typeof(LightingStateManager).GetField("GameStateJsonSerializerOptions",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        var resolver=(IContractResolver)typeof(LightingStateManager).GetField("ContractResolver",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        var cv=new PropertyEntryToValueConverter{App=mc};
        var fields=new Dictionary<string,object>{{"Player/Health",17.5f},{"Player/Armor",7},{"Player/FoodLevel",13},{"Player/InGame",true},{"Player/Experience",.25f},{"Player/ExperienceLevel",9},{"Player/IsDead",false},{"World/IsRaining",true},{"World/RainStrength",.5f},{"World/DimensionId",-1},{"Player/MinecraftPlayerEffects/HasPoison",true},{"Game/ControlsGuiOpen",true}};
        Check("initial configured Minecraft state is typed",()=>mc.Config.Event.GameState is GameStateMinecraft);
        Check("metadata and generated accessors align for Minecraft variables",()=>fields.All(kv=>mc.ParameterLookup.IsValidParameter(kv.Key)&&mc.Config.Event.GameState.PropertyMap.ContainsKey(kv.Key)));
        var state=Typed(Payload,options);mc.SetGameState(state);
        foreach(var kv in fields)
            Check("typed payload and picker "+kv.Key,()=>Equals(state.ResolvePropertyPath(V(kv.Key)),kv.Value)&&Value(cv,mc,kv.Key)==kv.Value.ToString());
        Check("typed game keybinding preserves camel-case payload",()=>state.Game.KeyBindings.Length==1&&state.Game.KeyBindings[0].KeyCode==30);
        var gate=new BooleanGSIBoolean("Player/InGame");
        var calc=typeof(BooleanGSIBoolean).GetMethod("Calculate",Hidden)!;
        Check("actual override calculation reads typed InGame",()=>Equals(calc.Invoke(gate,new object[]{state}),true));
        var zero=Typed("""{"player":{"health":0,"armor":0,"inGame":false},"world":{"isRaining":false,"rainStrength":0}}""",options);mc.SetGameState(zero);
        Check("valid zero and false displayed and evaluated",()=>Value(cv,mc,"Player/Health")=="0"&&Value(cv,mc,"Player/InGame")=="False"&&Equals(calc.Invoke(gate,new object[]{zero}),false));
        Check("unknown path remains unknown",()=>Value(cv,new GameStateParameterLookupEntry{Name="Missing",Path="Player/Absent",IsFolder=false,ClrType=typeof(float),Type=GSIPropertyType.Number,Description=""})=="???");
        mc.ResetGameState();
        Check("reset returns typed initial state",()=>mc.Config.Event.GameState is GameStateMinecraft&&Value(cv,mc,"Player/Health")=="0");
        // Both production deserialization settings, not an invented JSON parser.
        var old=Newtonsoft.Json.JsonConvert.DeserializeObject<GameStateMinecraft>(Payload,new Newtonsoft.Json.JsonSerializerSettings{ContractResolver=resolver})!;
        mc.SetGameState(old);
        Console.WriteLine($"LEGACY health={old.Player.Health} food={old.Player.FoodLevel} ingame={old.Player.InGame} rain={old.World.RainStrength} keys={old.Game.KeyBindings.Length}");
        Check("legacy endpoint camelCase Minecraft mapping",()=>old.Player.Health==17.5f&&old.Player.FoodLevel==13&&old.Player.InGame&&old.World.RainStrength==.5f&&old.Game.KeyBindings.Length==1);
        Check("legacy nested effect and dimension",()=>old.Player.MinecraftPlayerEffects.HasPoison&&old.World.DimensionId==-1);
        Check("legacy explicit keyCode maps constructor parameter",()=>old.Game.KeyBindings.Length==1&&old.Game.KeyBindings[0].KeyCode==30);
        Check("fresh state independent of legacy payload",()=>new GameStateMinecraft().Player.Health==0&&new GameStateMinecraft().Game.KeyBindings.Length==0);
        mc.ResetGameState();
        Check("reset after legacy update does not retain previous state",()=>mc.Config.Event.GameState.GetNumber(V("Player/Health"))==0&&!mc.Config.Event.GameState.GetBool(V("Player/InGame")));
        var snake=Newtonsoft.Json.JsonConvert.DeserializeObject<GameStateMinecraft>("""{"player":{"in_game":true,"food_level":11,"minecraft_player_effects":{"has_poison":true}},"game":{"key_bindings":[{"key_code":30}]},"world":{"dimension_id":-1,"rain_strength":0.25}}""",new Newtonsoft.Json.JsonSerializerSettings{ContractResolver=resolver})!;
        Check("prior legacy snake_case payload remains supported",()=>snake.Player.InGame&&snake.Player.FoodLevel==11&&snake.Player.MinecraftPlayerEffects.HasPoison&&snake.Game.KeyBindings.Length==1&&snake.Game.KeyBindings[0].KeyCode==30&&snake.World.DimensionId==-1&&snake.World.RainStrength==.25f);
        mc.SetGameState(state);
        var picker=new GameStateParameterPicker();
        var resource=(PropertyEntryToValueConverter)picker.Resources["EntryToValueConverter"];
        var loaded=typeof(GameStateParameterPicker).GetMethod("GameStateParameterPicker_OnLoaded",Hidden)!;
        picker.SetValue(GameStateParameterPicker.ApplicationProperty,obs);loaded.Invoke(picker,new object[]{picker,new RoutedEventArgs()});
        obs.SetGameState(new GameStateObs{IsRecording=true});
        Check("actual picker initial OBS context",()=>Value(resource,obs,"IsRecording")=="True");
        var context=new Context{App=mc};
        BindingOperations.SetBinding(picker,GameStateParameterPicker.ApplicationProperty,new System.Windows.Data.Binding("App"){Source=context});
        Check("binding changes context and Minecraft value without reload",()=>ReferenceEquals(picker.Application,mc)&&ReferenceEquals(resource.App,mc)&&Value(resource,mc,"Player/Health")=="17.5");
        picker.SetValue(GameStateParameterPicker.ApplicationProperty,null);
        Check("clearing application clears converter context",()=>resource.App==null);
        picker.Application=mc;picker.PropertyType=GSIPropertyType.Boolean;picker.WorkingPath=V("Player");
        Check("picker lists InGame under correct type filter",()=>picker.CurrentParameterListItems.Any(e=>e.Path=="Player/InGame")&&!picker.CurrentParameterListItems.Any(e=>e.Path=="Player/Health"));
        picker.SelectedPath=V("Player/InGame");
        Check("persisted selected path unchanged",()=>picker.SelectedPath.GsiPath=="Player/InGame");
        var item=new GameStateParameterItem{Converter=resource,DataContext=mc.ParameterLookup["Player/InGame"]};
        typeof(GameStateParameterItem).GetMethod("TimerTick",Hidden)!.Invoke(item,new object?[]{null,EventArgs.Empty});
        Check("actual WPF item shows current true",()=>((TextBlock)item.FindName("ValueText")).Text=="True");
        mc.SetGameState(zero);
        typeof(GameStateParameterItem).GetMethod("TimerTick",Hidden)!.Invoke(item,new object?[]{null,EventArgs.Empty});
        Check("actual WPF item refreshes on updated false",()=>((TextBlock)item.FindName("ValueText")).Text=="False");
        var missing=Typed("""{"player":null,"world":null}""",options);mc.SetGameState(missing);
        Check("missing nested node shows unknown rather than crashing",()=>Value(cv,mc,"Player/Health")=="???");
        Check("missing node retains established runtime fallback",()=>missing.GetNumber(V("Player/Health"))==0&&!missing.GetBool(V("Player/InGame")));
        var legacyState=new GameState_Osu("""{"game":{"combo":42,"hp":0.5}}""");legacy.SetGameState(legacyState);
        cv.App=legacy;
        Check("legacy reflection resolves actual combo",()=>legacyState.GetNumber(V("Game/Combo"))==42);
        Check("legacy picker uses same reflection lookup",()=>Value(cv,legacy,"Game/Combo")=="42");
        cv.App=obs;
        Check("other typed game unchanged",()=>Value(cv,obs,"IsRecording")=="True");
        Check("static variable metadata retained",()=>state.PropertyMap.Keys.Any(k=>k.StartsWith("LocalPCInfo/"))&&obs.Config.Event.GameState.PropertyMap.Keys.Any(k=>k.StartsWith("LocalPCInfo/")));
    }
}
