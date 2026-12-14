using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
internal static class Program
{
    static int passed,failed;
    static void Check(string name,bool ok){Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(ok)passed++;else failed++;}
    sealed class Fixture:IDisposable
    {
        internal readonly string Root=Path.Combine(Path.GetTempPath(),"aurora-279-"+Guid.NewGuid().ToString("N"));
        internal string Archive=>Path.Combine(Root,"update.zip");
        internal Fixture(){Directory.CreateDirectory(Root);}
        internal string P(string p)=>Path.Combine(Root,p);
        internal void Put(string p,string value){Directory.CreateDirectory(Path.GetDirectoryName(P(p))!);File.WriteAllText(P(p),value);}
        internal void Zip(params (string name,string value)[] entries)
        {
            using var z=ZipFile.Open(Archive,ZipArchiveMode.Create);
            foreach(var (name,value) in entries){var e=z.CreateEntry(name);using var w=new StreamWriter(e.Open());w.Write(value);}
        }
        internal bool Is(string p,string text)=>File.Exists(P(p))&&File.ReadAllText(P(p))==text;
        public void Dispose(){try{Directory.Delete(Root,true);}catch(IOException){}}
    }
    static int Main(string[] args)
    {
        try{if(args.Length==0)BaselineTests();else FixedTests(args[0]);}
        catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");return failed==0?0:1;
    }
    static void BaselineTests()
    {
        var baseline=new Baseline();
        using(var f=new Fixture()){
            f.Zip(("AuroraDeviceManager/CroccatTalkWrapper/",""),("AuroraDeviceManager/CroccatTalkWrapper/driver.dll","new"));
            Check("current upstream skips directory entries and extracts nested file",baseline.Run(f.Root,f.Archive,_=>{})&&f.Is("AuroraDeviceManager/CroccatTalkWrapper/driver.dll","new"));
        }
        using(var f=new Fixture()){
            f.Put("AuroraDeviceManager/driver.dll","old");f.Zip(("AuroraDeviceManager/driver.dll","new"));
            using var locked=File.Open(f.P("AuroraDeviceManager/driver.dll"),FileMode.Open,FileAccess.Read,FileShare.None);
            var calls=new List<bool>();
            bool ok=baseline.Run(f.Root,f.Archive,calls.Add);
            Console.WriteLine("BASELINE root_lock callbacks="+calls.Count+" device="+calls.Count(x=>x)+" success="+ok);
            Check("root device lock routes only to device manager",!ok&&calls.Count>0&&calls.All(x=>x));
            Check("current upstream retry budget bounds first permanent failure",!ok&&calls.Count==8&&File.Exists(f.Archive));
        }
        using(var f=new Fixture()){
            f.Put("driver.dll","old");f.Zip(("driver.dll","new"));
            using var locked=File.Open(f.P("driver.dll"),FileMode.Open,FileAccess.Read,FileShare.None);
            int calls=0;bool ok=baseline.Run(f.Root,f.Archive,_=>{calls++;locked.Dispose();});
            Console.WriteLine($"BASELINE reused exhausted counter callbacks={calls} success={ok}");
            Check("each extraction resets retry budget",ok&&calls==1&&(int)typeof(Baseline).GetField("_processQuitTries",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(baseline)! == 7);
        }
        using(var f=new Fixture()){
            f.Put("driver.dll","old");f.Put("driver.dll.updateremove","older");f.Zip(("driver.dll","new"));
            bool ok=new Baseline().Run(f.Root,f.Archive,_=>{});
            Check("stale backup does not block update or overwrite older backup",ok&&f.Is("driver.dll","new")&&f.Is("driver.dll.updateremove","older"));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");Directory.CreateDirectory(f.P("bad.dll"));f.Zip(("first.dll","new"),("bad.dll","new"));
            bool ok=new Baseline().Run(f.Root,f.Archive,_=>{});
            Check("permanent collision leaves earlier installed file unchanged",!ok&&f.Is("first.dll","old")&&File.Exists(f.Archive));
        }
        using(var f=new Fixture()){
            Directory.CreateDirectory(f.P("child"));f.Zip(("child/../outside.dll","new"));
            Check("noncanonical traversal rejected before writing",!new Baseline().Run(f.Root,f.Archive,_=>{})&&!File.Exists(f.P("outside.dll")));
        }
    }
    private static MethodInfo? extract;
    private static MethodInfo? classify;
    private sealed record Result(bool Success,bool Recovery,List<string> Logs,List<bool> Stops,List<string> Progress);
    static Result Run(Fixture f,Action<bool>? stop=null,Action<string>? before=null,string[]? ignored=null)
    {
        var logs=new List<string>();var stops=new List<bool>();var progress=new List<string>();
        object?[] args={f.Root,f.Archive,ignored??Array.Empty<string>(),
            (Action<bool>)(dm=>{stops.Add(dm);stop?.Invoke(dm);}),
            before??(_=>{}),
            (Action<string,bool>)((msg,error)=>{logs.Add(msg);Console.WriteLine("LOG "+(error?"ERROR ":"")+msg);}),
            (Action<int,int,string>)((i,n,path)=>progress.Add(path)),false};
        var ok=(bool)extract!.Invoke(null,args)!;
        return new(ok,(bool)args[7]!,logs,stops,progress);
    }
    static bool Classify(string path)=>(bool)classify!.Invoke(null,new object[]{path})!;
    static bool NoStage(Fixture f)=>!Directory.EnumerateDirectories(f.Root,".aurora-update-*").Any();
    static void FixedTests(string assembly)
    {
        string full=Path.GetFullPath(assembly),dir=Path.GetDirectoryName(full)!;
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{
            string p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        var type=AssemblyLoadContext.Default.LoadFromAssemblyPath(full).GetType("Aurora_Updater.UpdateArchiveExtractor",true)!;
        extract=type.GetMethod("Extract",BindingFlags.Static|BindingFlags.NonPublic)!;
        classify=type.GetMethod("IsDeviceManagerPath",BindingFlags.Static|BindingFlags.NonPublic)!;
        Console.WriteLine("ASSEMBLY "+type.Assembly.Location+" RUNTIME "+Environment.Version);
        using(var f=new Fixture()){
            f.Put("keep.txt","unrelated");f.Put("AuroraRgb.exe","old");
            f.Zip(("AuroraDeviceManager/CroccatTalkWrapper/",""),("AuroraDeviceManager/CroccatTalkWrapper/driver.dll","new"),("AuroraRgb.exe","new-main"),("Nested\\",""),("Nested\\file.dll","nested"));
            var r=Run(f);
            Check("normal archive replaces old file and extracts nested directory entries",r.Success&&f.Is("AuroraRgb.exe","new-main")&&f.Is("AuroraDeviceManager/CroccatTalkWrapper/driver.dll","new")&&f.Is("Nested/file.dll","nested"));
            Check("normal success removes archive and only own staging",!File.Exists(f.Archive)&&NoStage(f)&&f.Is("keep.txt","unrelated")&&r.Stops.Count==0&&r.Progress.Count==3);
        }
        Check("device-manager root, nested, case and backslash classification",
            Classify("AuroraDeviceManager/driver.dll")&&Classify("root/AuroraDeviceManager/driver.dll")&&Classify("auroradevicemanager\\driver.dll")&&!Classify("NotAuroraDeviceManager/driver.dll")&&!Classify("AuroraDeviceManager.dll"));
        foreach(var path in new[]{"AuroraDeviceManager/driver.dll","nested/AuroraDeviceManager/driver.dll","AuroraRgb.exe"}){
            using var f=new Fixture();f.Put(path,"old");f.Zip((path,"new"));
            using var locked=File.Open(f.P(path),FileMode.Open,FileAccess.Read,FileShare.None);
            var r=Run(f,_=>locked.Dispose());
            Check("transient lock releases and retries "+path,r.Success&&r.Stops.SequenceEqual(new[]{Classify(path)})&&f.Is(path,"new")&&!File.Exists(f.Archive)&&NoStage(f));
        }
        for(int i=0;i<2;i++){
            using var f=new Fixture();f.Put("AuroraDeviceManager/driver.dll","old");f.Zip(("AuroraDeviceManager/driver.dll","new"));
            var bytes=File.ReadAllBytes(f.Archive);
            using(var locked=File.Open(f.P("AuroraDeviceManager/driver.dll"),FileMode.Open,FileAccess.Read,FileShare.None)){
                var watch=System.Diagnostics.Stopwatch.StartNew();var r=Run(f);
                Check($"permanent lock bounded, one correct callback and archive retained run {i}",!r.Success&&r.Recovery&&r.Stops.SequenceEqual(new[]{true})&&r.Logs.Count(x=>x.Contains("attempt "))==2&&watch.ElapsedMilliseconds<5000&&File.ReadAllBytes(f.Archive).SequenceEqual(bytes)&&NoStage(f));
            }
            Check("locked original remains intact",f.Is("AuroraDeviceManager/driver.dll","old"));
            Check("same archive can be retried after unlock",Run(f).Success&&f.Is("AuroraDeviceManager/driver.dll","new"));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("second.dll","old-two");f.Zip(("first.dll","new"),("added.dll","added"),("second.dll","new-two"));
            using(var locked=File.Open(f.P("second.dll"),FileMode.Open,FileAccess.Read,FileShare.None)){
                var r=Run(f);
                Check("late lock rolls back earlier replacement and newly added file",!r.Success&&r.Recovery&&f.Is("first.dll","old")&&!File.Exists(f.P("added.dll"))&&File.Exists(f.Archive)&&NoStage(f));
            }
            Check("late locked original intact",f.Is("second.dll","old-two"));
            Check("complete retry after late failure",Run(f).Success&&f.Is("first.dll","new")&&f.Is("second.dll","new-two")&&f.Is("added.dll","added"));
        }
        using(var f=new Fixture()){
            f.Put("driver.dll","old");f.Put("driver.dll.updateremove","older");f.Put("orphan.updateremove","only copy");
            f.Zip(("driver.dll","new"));
            Check("stale and orphan backups preserved, no collision",Run(f).Success&&f.Is("driver.dll","new")&&f.Is("driver.dll.updateremove","older")&&f.Is("orphan.updateremove","only copy"));
        }
        foreach(bool parent in new[]{false,true}){
            using var f=new Fixture();f.Put("first.dll","old");
            if(parent)f.Put("blocked","original");else Directory.CreateDirectory(f.P("blocked"));
            f.Zip(("first.dll","new"),(parent?"blocked/child.dll":"blocked","new"));
            var r=Run(f);
            Check("permanent existing file/directory collision preflight "+parent,!r.Success&&r.Recovery&&r.Stops.Count==0&&r.Progress.Count==0&&f.Is("first.dll","old")&&File.Exists(f.Archive)&&NoStage(f));
        }
        foreach(var bad in new[]{"child/../outside.dll","../escape.dll","/absolute.dll","C:/absolute.dll","file.dll:stream","dir//file.dll","NUL.txt","file.dll.","file.dll ","update.zip","backup.updateremove","../bad/"}){
            using var f=new Fixture();f.Put("first.dll","old");f.Zip(("first.dll","new"),(bad,"bad"));
            var r=Run(f);
            Check("invalid archive destination rejected before install "+bad,!r.Success&&r.Recovery&&r.Progress.Count==0&&r.Stops.Count==0&&f.Is("first.dll","old")&&File.Exists(f.Archive)&&NoStage(f));
        }
        foreach(var second in new[]{"FILE.dll","file.dll/","file.dll/child.dll"}){
            using var f=new Fixture();f.Zip(("file.dll","first"),(second,"second"));
            var r=Run(f);Check("duplicate/colliding archive destination "+second,!r.Success&&r.Progress.Count==0&&File.Exists(f.Archive)&&NoStage(f));
        }
        using(var f=new Fixture()){
            f.Put("existing.dll","old");File.WriteAllText(f.Archive,"not a zip");
            var r=Run(f);Check("corrupt archive preserved and original untouched",!r.Success&&r.Recovery&&f.Is("existing.dll","old")&&File.Exists(f.Archive)&&NoStage(f));
        }
        using(var f=new Fixture()){
            f.Zip(("ignored.dll","new"),("actual.dll","new"));
            var r=Run(f,ignored:new[]{"ignored.dll"});
            Check("ignore list still honored",r.Success&&!File.Exists(f.P("ignored.dll"))&&f.Is("actual.dll","new"));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("second.dll","old-two");f.Zip(("first.dll","new"),("second.dll","new-two"));
            var r=Run(f,before:path=>{if(path=="second.dll")throw new IOException("injected pre-install failure");});
            Check("callback failure rolls back earlier file, archive remains",!r.Success&&r.Recovery&&f.Is("first.dll","old")&&f.Is("second.dll","old-two")&&File.Exists(f.Archive)&&NoStage(f));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("second.dll","old-two");f.Zip(("first.dll","new"),("second.dll","new-two"));
            var r=Run(f,before:path=>{if(path=="second.dll"){f.Put("first.dll","external edit");throw new IOException("injected external writer");}});
            var staged=Directory.EnumerateDirectories(f.Root,".aurora-update-*").SingleOrDefault();
            Check("rollback conflict preserves external edit and recoverable original backup",!r.Success&&!r.Recovery&&f.Is("first.dll","external edit")&&staged!=null&&File.ReadAllText(Path.Combine(staged,"backup","first.dll"))=="old"&&File.Exists(f.Archive)&&r.Logs.Any(x=>x.Contains("Rollback incomplete")));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("second.dll","old-two");f.Zip(("first.dll","new"),("second.dll","new-two"));
            // Force a late destination collision after full preflight.
            var r=Run(f,before:path=>{if(path=="second.dll"){File.Delete(f.P("second.dll"));Directory.CreateDirectory(f.P("second.dll"));}});
            Check("late collision cannot report success or remove unrelated directory",!r.Success&&f.Is("first.dll","old")&&Directory.Exists(f.P("second.dll"))&&File.Exists(f.Archive));
        }
        using(var f=new Fixture()){
            // Original counter was shared across files; nine distinct
            // transient sharing violations must not exhaust the next file.
            var names=Enumerable.Range(1,9).Select(i=>$"AuroraDeviceManager/file{i}.dll").ToArray();
            foreach(var name in names)f.Put(name,"old");
            f.Zip(names.Select(n=>(n,"new")).ToArray());
            var locks=new Queue<FileStream>(names.Select(n=>File.Open(f.P(n),FileMode.Open,FileAccess.Read,FileShare.None)));
            try{
                var r=Run(f,_=>locks.Dequeue().Dispose());
                Check("nine independent file locks each get fresh bounded retry",r.Success&&r.Stops.Count==9&&r.Stops.All(x=>x)&&names.All(n=>f.Is(n,"new"))&&NoStage(f));
            }finally{foreach(var stream in locks)stream.Dispose();}
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Zip(("first.dll","new"),("damaged.dll","payload"));
            // Unsupported compression method on the second central-directory
            // record, while the first payload is still readable.
            var bytes=File.ReadAllBytes(f.Archive);int entries=0;
            for(int i=0;i<bytes.Length-12;i++)
                if(bytes[i]==0x50&&bytes[i+1]==0x4b&&bytes[i+2]==1&&bytes[i+3]==2&&++entries==2){bytes[i+10]=99;bytes[i+11]=0;break;}
            File.WriteAllBytes(f.Archive,bytes);
            var r=Run(f);
            Check("bad second payload detected while staging before any installed files change",entries==2&&!r.Success&&r.Recovery&&r.Progress.Count==0&&f.Is("first.dll","old")&&!File.Exists(f.P("damaged.dll"))&&File.ReadAllBytes(f.Archive).SequenceEqual(bytes)&&NoStage(f));
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("second.dll","old-two");f.Zip(("first.dll","new"),("second.dll","new-two"));
            FileStream? locked=null;
            try{
                var r=Run(f,before:path=>{if(path=="second.dll"){locked=File.Open(f.P("first.dll"),FileMode.Open,FileAccess.Read,FileShare.None);throw new IOException("rollback lock");}});
                var staged=Directory.EnumerateDirectories(f.Root,".aurora-update-*").SingleOrDefault();
                Check("inaccessible rollback target retains original backup and archive",!r.Success&&!r.Recovery&&staged!=null&&File.ReadAllText(Path.Combine(staged,"backup","first.dll"))=="old"&&File.Exists(f.Archive));
            }finally{locked?.Dispose();}
        }
        using(var f=new Fixture()){
            f.Put("first.dll","old");f.Put("outside/sentinel.dll","unrelated");
            f.Zip(("first.dll","new"),("alias/sentinel.dll","bad"));
            // Junction target is another directory in this disposable fixture.
            // No admin, no external path, and remove junction without recursion.
            using var command=System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/d /c mklink /J \"{f.P("alias")}\" \"{f.P("outside")}\""){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true})!;
            command.WaitForExit(5000);
            if(command.ExitCode!=0)throw new IOException("fixture junction creation failed: "+command.StandardError.ReadToEnd());
            try{
                var r=Run(f);
                Check("existing junction rejected before changing either path",!r.Success&&r.Recovery&&r.Progress.Count==0&&f.Is("first.dll","old")&&f.Is("outside/sentinel.dll","unrelated")&&File.Exists(f.Archive));
            }finally{Directory.Delete(f.P("alias"),false);}
        }
        using(var f=new Fixture()){
            f.Zip(("only-dir/",""));
            Check("directory-only archive cannot report complete update",!Run(f).Success&&File.Exists(f.Archive));
        }
    }
}
