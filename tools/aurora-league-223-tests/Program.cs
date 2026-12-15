using System.IO;
using System.Net;
using System.Net.Http;
using System.Diagnostics;
using System.Drawing;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Settings;
using Common.Devices;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using AuroraRgb.Profiles.LeagueOfLegends;
using AuroraRgb.Profiles.LeagueOfLegends.GSI;
using AuroraRgb.Profiles.LeagueOfLegends.GSI.Nodes;
using Newtonsoft.Json;
internal static class Program
{
    static int passed,failed;
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Check(string name,bool ok){Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(ok)passed++;else failed++;}
    [STAThread]
    static int Main(string[] args)
    {
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();Rendering();Lifecycle();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");return failed==0?0:1;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        // Actual compiled UpdateTick, isolated in-memory state, no worker/HTTP/game processes.
        using var ev=new GameEventLoL();
        var data=typeof(GameEventLoL).GetField("_allGameData",Hidden)!;
        var updated=typeof(GameEventLoL).GetField("_updatedOnce",Hidden)!;
        updated.SetValue(ev,true);
        GameState_LoL Load(string json)
        {
            ev.SetGameState(new GameState_LoL());
            data.SetValue(ev,JsonConvert.DeserializeObject<_RootGameData>(json));
            updated.SetValue(ev,true);
            ev.UpdateTick();return (GameState_LoL)ev.GameState;
        }
        const string stats="\"championStats\":{\"currentHealth\":350,\"maxHealth\":500,\"resourceValue\":0,\"resourceMax\":300},\"abilities\":{\"Q\":{\"abilityLevel\":2}}";
        string Payload(string identity,string players)=>"{\"activePlayer\":{"+stats+","+identity+"},\"allPlayers\":"+players+",\"gameData\":{\"gameMode\":\"CLASSIC\",\"gameTime\":10}}";
        var modern=Load(Payload("\"riotId\":\"Test#NA1\"","[{\"riotId\":\"Test#NA1\",\"championName\":\"Lux\",\"scores\":{\"kills\":3}}]"));
        Check("documented Riot ID-only payload identifies active champion",modern.Player.Champion==Champion.Lux);
        Check("modern player scores resolve",modern.Player.Kills==3);
        Check("health and genuine zero resource retained",modern.Player.ChampionStats.HealthCurrent==350&&modern.Player.ChampionStats.ResourceCurrent==0);
        Check("ability level resolves",modern.Player.Abilities.Q.Level==2);
        var old=Load(Payload("\"summonerName\":\"Legacy\"","[{\"summonerName\":\"Legacy\",\"championName\":\"Ahri\"}]"));
        Check("legacy summoner name remains compatible",old.Player.Champion==Champion.Ahri);
        var conflict=Load(Payload("\"riotId\":\"Test#NA1\",\"summonerName\":\"Duplicate\"","[{\"riotId\":\"Test#EUW\",\"summonerName\":\"Duplicate\",\"championName\":\"Ahri\"},{\"riotId\":\"Test#NA1\",\"summonerName\":\"Duplicate\",\"championName\":\"Lux\"}]"));
        Check("full Riot ID wins over ambiguous legacy name",conflict.Player.Champion==Champion.Lux);
        var missing=Load(Payload("\"riotId\":\"Test#NA1\"","[{\"riotId\":\"Test#EUW\",\"championName\":\"Ahri\"}]"));
        Check("different tagline does not identify wrong player",missing.Player.Champion!=Champion.Ahri);
        Check("active player health available without matching roster",missing.Player.ChampionStats.HealthCurrent==350);
        var structured=Load(Payload("\"riotIdGameName\":\"Test\",\"riotIdTagLine\":\"NA1\"","[{\"riotId\":\"Test#NA1\",\"championName\":\"Lux\"}]"));
        Check("structured Riot game name and tag identify full ID",structured.Player.Champion==Champion.Lux);
        var ambiguity=Load(Payload("\"summonerName\":\"Same\"","[{\"summonerName\":\"Same\",\"championName\":\"Lux\"},{\"summonerName\":\"Same\",\"championName\":\"Ahri\"}]"));
        Check("ambiguous legacy identity remains unknown",ambiguity.Player.Champion!=Champion.Lux&&ambiguity.Player.Champion!=Champion.Ahri);
        var first=Load(Payload("\"riotId\":\"Test#NA1\"","[{\"riotId\":\"Test#NA1\",\"championName\":\"Lux\",\"isDead\":true,\"scores\":{\"kills\":3}}]"));
        data.SetValue(ev,JsonConvert.DeserializeObject<_RootGameData>(Payload("\"riotId\":\"Test#NA1\"","[]")));updated.SetValue(ev,true);ev.UpdateTick();
        var next=(GameState_LoL)ev.GameState;
        Check("missing roster clears old champion/death/scores",next.Player.Champion!=Champion.Lux&&!next.Player.IsDead&&next.Player.Kills==0);
        Check("previous state snapshot not mutated",first.Player.Champion==Champion.Lux&&first.Player.IsDead);
        ev.OnStop();
        Check("stop clears current game state immediately",ev.GameState is GameState_LoL stopped&&!stopped.Match.InGame&&stopped.Player.Abilities.Q.Level==0);

    }

    static void Rendering()
    {
        AuroraRgb.Global.Configuration=new Configuration();
        _=new System.Windows.Application();
        AuroraRgb.Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        var keys=new[]{DeviceKeys.F1,DeviceKeys.F2,DeviceKeys.F3,DeviceKeys.F4,DeviceKeys.F5,DeviceKeys.F6,DeviceKeys.F7,DeviceKeys.F8,DeviceKeys.F9,DeviceKeys.F10,DeviceKeys.F11,DeviceKeys.F12,DeviceKeys.Z,DeviceKeys.X,DeviceKeys.C,DeviceKeys.V,DeviceKeys.B,DeviceKeys.N,DeviceKeys.M,DeviceKeys.COMMA,DeviceKeys.PERIOD,DeviceKeys.FORWARD_SLASH,DeviceKeys.Q,DeviceKeys.W,DeviceKeys.E,DeviceKeys.R};
        Effects.Canvas=new EffectCanvas(keys.Length*16,16,keys.Select((k,i)=>(k,r:new BitmapRectangle(i*16,0,16,16))).ToDictionary(x=>x.k,x=>x.r));
        using var app=new LoL();
        using var profile=new LoLGSIProfile();
        profile.SetApplication(app);
        var ev=(GameEventLoL)app.Config.Event;
        var data=typeof(GameEventLoL).GetField("_allGameData",Hidden)!;
        var updated=typeof(GameEventLoL).GetField("_updatedOnce",Hidden)!;
        GameState_LoL State(string payload)
        {
            data.SetValue(ev,JsonConvert.DeserializeObject<_RootGameData>(payload));updated.SetValue(ev,true);ev.UpdateTick();
            return (GameState_LoL)ev.GameState;
        }
        var live=State(Transport.Good);
        var health=profile.Layers.Single(l=>l.Name=="Health");
        var mana=profile.Layers.Single(l=>l.Name=="Resource");
        var q=profile.Layers.Single(l=>l.Name=="Ability Q");
        var w=profile.Layers.Single(l=>l.Name=="Ability W");
        var e=profile.Layers.Single(l=>l.Name=="Ability E");
        var r=profile.Layers.Single(l=>l.Name=="Ability R");
        var h=health.Render(live);var m=mana.Render(live);
        var hc=h.Get(DeviceKeys.F1);var he=h.Get(DeviceKeys.F12);
        var mc=m.Get(DeviceKeys.Z);var me=m.Get(DeviceKeys.FORWARD_SLASH);
        Console.WriteLine($"LIGHT health_first={hc.ToArgb():X8} health_last={he.ToArgb():X8} mana_first={mc.ToArgb():X8} mana_last={me.ToArgb():X8}");
        Check("real health layer lights early keys green, last key black",hc.G>0&&hc.R==0&&he.R==0&&he.G==0&&he.B==0&&!health.Error);
        Check("real mana layer lights early keys blue, last key black",mc.B>0&&mc.R==0&&me.R==0&&me.G==0&&me.B==0&&!mana.Error);
        Check("real Q E R ability overrides illuminate learned keys",new[]{(q,DeviceKeys.Q),(e,DeviceKeys.E),(r,DeviceKeys.R)}.All(x=>x.Item1.Render(live).Get(x.Item2).ToArgb()==Color.Orange.ToArgb()));
        Check("unlearned W has no light",w.Render(live).Get(DeviceKeys.W).A==0);
        // Same current value, changed maximum: shared percent-cache issue.
        var lower=State(Transport.Good.Replace("\"maxHealth\":500","\"maxHealth\":1000").Replace("\"resourceMax\":300","\"resourceMax\":600"));
        var lowerHealth=health.Render(lower).Get(DeviceKeys.F6);var lowerMana=mana.Render(lower).Get(DeviceKeys.C);
        Console.WriteLine($"MAX_CHANGE health_F6={lowerHealth.ToArgb():X8} mana_C={lowerMana.ToArgb():X8}");
        Console.WriteLine($"SHARED_CACHE_CHECK health_max_refresh={lowerHealth.G==0} mana_max_refresh={lowerMana.B>0&&lowerMana.B<Color.DarkBlue.B}");
        var zero=State(Transport.Good.Replace("\"currentHealth\":350","\"currentHealth\":0").Replace("\"resourceValue\":150","\"resourceValue\":0"));
        Check("genuine zero health and mana clear lit bar",health.Render(zero).Get(DeviceKeys.F1).G==0&&mana.Render(zero).Get(DeviceKeys.Z).B==0);
        var empty=State("{}");
        Check("missing match disables actual health mana and ability layers",health.Render(empty).Get(DeviceKeys.F1).A==0&&mana.Render(empty).Get(DeviceKeys.Z).A==0&&q.Render(empty).Get(DeviceKeys.Q).A==0);
        var events=State("""{"activePlayer":{"riotId":"Test#NA1","championStats":{"currentHealth":1,"maxHealth":100}},"allPlayers":[],"gameData":{"gameMode":"CLASSIC","gameTime":12},"events":{"Events":[{"EventName":"DragonKill","DragonType":"fire"},{"EventName":"BaronKill"}]}}""");
        Check("match events resolve even when roster missing",events.Match.DragonsKilled==1&&events.Match.InfernalDragonsKilled==1&&events.Match.BaronsKilled==1);
    }
    sealed class Transport:HttpMessageHandler
    {
        internal int Requests,Active,MaxActive;
        internal volatile int Mode;
        internal TaskCompletionSource<bool> Entered=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Release=new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal const string Good="""{"activePlayer":{"riotId":"Test#NA1","championStats":{"currentHealth":350,"maxHealth":500,"resourceValue":150,"resourceMax":300,"resourceType":"MANA"},"abilities":{"Q":{"abilityLevel":2,"displayName":"error is valid text"},"W":{"abilityLevel":0},"E":{"abilityLevel":1},"R":{"abilityLevel":1}}},"allPlayers":[{"riotId":"Test#NA1","championName":"Lux","scores":{"kills":3}}],"gameData":{"gameMode":"CLASSIC","gameTime":10}}""";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);int active=Interlocked.Increment(ref Active);MaxActive=Math.Max(MaxActive,active);
            try{
                int mode=Mode;
                if(mode==5){Entered.TrySetResult(true);await Release.Task;}
                else await Task.Delay(15,ct);
                if(mode==2)throw new HttpRequestException("fixture offline");
                return new HttpResponseMessage(mode==1?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK){Content=new StringContent(mode==3?"{":mode==4?"{\"errorCode\":\"NOT_FOUND\"}":Good)};
            }finally{Interlocked.Decrement(ref Active);}
        }
    }
    static bool Wait(Func<bool> f,int ms=3500){var sw=Stopwatch.StartNew();while(sw.ElapsedMilliseconds<ms){if(f())return true;Thread.Sleep(25);}return f();}
    static void Lifecycle()
    {
        var type=typeof(GameEventLoL);
        var ctor=type.GetConstructor(Hidden,null,new[]{typeof(HttpClient),typeof(Func<CancellationToken,Task<bool>>)},null);
        using var transport=new Transport();using var client=new HttpClient(transport);
        bool running=false;
        GameEventLoL ev;
        if(ctor==null){
            // Real monitor query with an isolated dictionary; no WMI watcher or real process.
            var monitorType=typeof(AuroraRgb.Modules.ProcessMonitor.RunningProcessMonitor);
            var monitor=RuntimeHelpers.GetUninitializedObject(monitorType);
            var dictionary=new Dictionary<string,int>();
            monitorType.GetField("_runningProcesses",Hidden)!.SetValue(monitor,dictionary);
            monitorType.GetField("_lock",Hidden)!.SetValue(monitor,new ReaderWriterLockSlim());
            var source=typeof(AuroraRgb.Modules.ProcessesModule).GetField("RunningProcess",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
            source.GetType().GetMethod("SetResult")!.Invoke(source,new[]{monitor});
            ev=new GameEventLoL();
            var old=(HttpClient)type.GetField("_client",Hidden)!.GetValue(ev)!;old.Dispose();type.GetField("_client",Hidden)!.SetValue(ev,client);
            ev.OnStart();Thread.Sleep(500);dictionary["league of legends.exe"]=1;
            Check("absent process then available automatically polls",Wait(()=>transport.Requests>0,1500));
            ev.OnStop();ev.Dispose();return;
        }
        ev=(GameEventLoL)ctor.Invoke(new object[]{client,(Func<CancellationToken,Task<bool>>)(_=>Task.FromResult(Volatile.Read(ref running)))});
        bool Live(){ev.UpdateTick();return ev.GameState is GameState_LoL s&&s.Match.InGame;}
        ev.OnStart();Thread.Sleep(650);Check("absent process makes no HTTP requests",transport.Requests==0&&!Live());
        Volatile.Write(ref running,true);
        Check("absent process then available automatically polls",Wait(Live));
        Check("valid payload containing error text retained",((GameState_LoL)ev.GameState).Player.Abilities.Q.Name=="error is valid text");
        Check("one worker and bounded polling",transport.MaxActive==1&&transport.Requests<=12);
        foreach(int mode in new[]{1,2,3,4}){
            transport.Mode=mode;Check("failure mode "+mode+" clears state",Wait(()=>!Live()));
            transport.Mode=0;Check("failure mode "+mode+" recovers",Wait(Live));
        }
        Volatile.Write(ref running,false);Check("process exit clears data",Wait(()=>!Live()));
        Volatile.Write(ref running,true);Check("process reappears recovers",Wait(Live));
        transport.Mode=5;Check("in-flight request entered",transport.Entered.Task.Wait(3500));
        ev.OnStop();Check("stop clears state while request held",!Live());
        ev.OnStart();ev.OnStart();transport.Mode=0;transport.Release.TrySetResult(true);
        Check("restart recovers without overlapping requests",Wait(Live)&&transport.MaxActive==1);
        ev.OnStop();int count=transport.Requests;Thread.Sleep(650);Check("stop prevents retry",transport.Requests==count&&!Live());
        ev.Dispose();ev.OnStart();Thread.Sleep(400);Check("disposed event cannot restart",transport.Requests==count&&!Live());
    }
}
