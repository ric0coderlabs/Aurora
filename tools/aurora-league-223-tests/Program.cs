using System.IO;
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
    static int Main(string[] args)
    {
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run();}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");return failed==0?0:1;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Run()
    {
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        // Actual compiled UpdateTick, isolated in-memory state, no worker/HTTP/game processes.
        var ev=(GameEventLoL)RuntimeHelpers.GetUninitializedObject(typeof(GameEventLoL));
        var data=typeof(GameEventLoL).GetField("_allGameData",Hidden)!;
        var updated=typeof(GameEventLoL).GetField("_updatedOnce",Hidden)!;
        updated.SetValue(ev,true);
        GameState_LoL Load(string json)
        {
            ev.SetGameState(new GameState_LoL());
            data.SetValue(ev,JsonConvert.DeserializeObject<_RootGameData>(json));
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
    }
}
