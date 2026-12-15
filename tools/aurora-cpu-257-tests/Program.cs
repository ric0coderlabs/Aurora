using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using AuroraRgb;
using AuroraRgb.Controls;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Modules.HardwareMonitor;
using AuroraRgb.Nodes;
using AuroraRgb.Profiles.Desktop;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Layers;
using AuroraRgb.Utils;
using Common.Devices;
using LibreHardwareMonitor.Hardware;
using Updater=AuroraRgb.Modules.HardwareMonitor.HardwareMonitor.CpuUpdater;

internal static class Program
{
    private const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    private static int passed,failed;
    private static readonly VariablePath Usage=new("LocalPCInfo/CPU/Usage");
    private static readonly DeviceKeys[] Keys={DeviceKeys.A,DeviceKeys.B,DeviceKeys.C,DeviceKeys.D};
    [STAThread]
    private static int Main(string[] args)
    {
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run(args.Contains("--candidate"));}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");
        return failed==0?0:1;
    }
    private static void Check(string name,bool ok){Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(ok)passed++;else failed++;}
    private static bool Until(Func<bool> test,int ms=5000)
    {
        var sw=Stopwatch.StartNew();while(!test()&&sw.ElapsedMilliseconds<ms)Thread.Sleep(30);return test();
    }
    public class Proxy:DispatchProxy
    {
        public Dictionary<string,object?> Values=new();
        protected override object? Invoke(MethodInfo? method,object?[]? args)
        {
            string n=method!.Name;
            if(n.StartsWith("get_")&&Values.TryGetValue(n[4..],out var value))return value;
            if(n.StartsWith("set_")){Values[n[4..]]=args![0];return null;}
            if(method.ReturnType==typeof(void))return null;
            return method.ReturnType.IsValueType?Activator.CreateInstance(method.ReturnType):null;
        }
    }
    private static T Mock<T>(params (string name,object? value)[] properties) where T:class
    {
        var item=DispatchProxy.Create<T,Proxy>();
        foreach(var (n,v) in properties)((Proxy)(object)item).Values[n]=v;
        return item;
    }
    private static ISensor Sensor(string name,SensorType type,int id,float? value)=>Mock<ISensor>(
        ("Name",name),("Identifier",new Identifier("cpu","0",type.ToString().ToLowerInvariant(),id.ToString())),("SensorType",type),("Value",value));
    private static void Set(ISensor sensor,float? value)=>((Proxy)(object)sensor).Values["Value"]=value;
    private static IHardware Cpu(params ISensor[] sensors)=>Mock<IHardware>(
        ("Name","Isolated CPU"),("HardwareType",HardwareType.Cpu),("Sensors",sensors),("Identifier",new Identifier("cpu","0")));
    private static void Cleanup(Updater u)
    {
        // Existing base class has no disposal contract; isolate its timers
        // rather than modifying common hardware lifecycle in this job.
        foreach(var n in new[]{"_useTimer","_updateTimer"})
            ((System.Timers.Timer)typeof(Updater).BaseType!.GetField(n,Hidden)!.GetValue(u)!).Dispose();
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(bool candidate)
    {
        Console.WriteLine("ASSEMBLY "+typeof(CPUInfo).Assembly.Location+" runtime="+Environment.Version);
        Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        Global.Configuration=new Configuration{EnableHardwareInfo=false,HardwareMonitorUseAverageValues=false,HardwareMonitorUpdateRate=250};
        _=new System.Windows.Application();
        Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        Effects.Canvas=new EffectCanvas(64,16,Keys.Select((k,i)=>(k,r:new BitmapRectangle(i*16,0,16,16))).ToDictionary(x=>x.k,x=>x.r));
        using var app=new Desktop();
        var state=app.Config.Event.GameState;
        var noop=new NoopHardwareMonitor();
        LocalPcInformation.HardwareMonitor=noop;
        Check("actual desktop generated map and path valid",state.PropertyMap.ContainsKey(Usage.GsiPath)&&app.ParameterLookup.IsValidParameter(Usage.GsiPath));
        var cv=new PropertyEntryToValueConverter{App=app};
        string Preview()=>cv.Convert(app.ParameterLookup[Usage.GsiPath],typeof(string),null,CultureInfo.InvariantCulture).ToString()!;
        using var layer=new PercentLayerHandler();
        layer.Properties.Sequence=new AuroraRgb.Settings.KeySequence(Keys);
        layer.Properties.PrimaryColor=Color.Red;layer.Properties.SecondaryColor=Color.Blue;
        layer.Properties.PercentType=PercentEffectType.AllAtOnce;
        layer.Properties.VariablePath=Usage;layer.Properties.MaxVariablePath=new VariablePath("100");
        layer.SetApplication(app);
        double value=state.GetNumber(Usage);
        var color=layer.Render(state).Get(Keys[0]);
        Console.WriteLine($"DISABLED initial={value} preview={Preview()} color={color.ToArgb():X8}");
        if(!candidate){
            Check("disabled hardware still provides valid CPU utilization",value>=0&&value<=100);
            Check("disabled hardware real percentage layer shows utilization",color.R>0);
        }else{
            Check("initial sampling missing sentinel or real bounded utilization",value==-1||(value>=0&&value<=100));
            Check("disabled hardware obtains driver-independent utilization",Until(()=>state.GetNumber(Usage)>=0));
            Check("CPU node returns real percent range",state.GetNumber(Usage)>=0&&state.GetNumber(Usage)<=100);
            Check("actual preview and percentage layer advance from missing",Until(()=>{var c=layer.Render(state).Get(Keys[0]);return c.R>0;}));
            Console.WriteLine($"NATIVE node={CPUInfo.Usage:F3} preview={Preview()} color={layer.Render(state).Get(Keys[0]).ToArgb():X8}");
        }
        // No hardware driver is opened. Existing no-op CPU accessed only
        // for temp/power; its timers explicitly disposed after fixture.
        if(candidate)
        {
            var lazy=typeof(NoopHardwareMonitor).GetField("_cpu",Hidden)!.GetValue(noop)!;
            Check("node load never constructs optional no-op CPU updater",!(bool)lazy.GetType().GetProperty("IsValueCreated")!.GetValue(lazy)!);
        }
        Check("disabled temperature and power stay unavailable",CPUInfo.Temperature==-1&&CPUInfo.PowerUsage==-1);
        Cleanup(noop.Cpu);
        var core=Sensor("CPU Core #1",SensorType.Load,0,5);
        var total=Sensor("CPU Total",SensorType.Load,9,70);
        var temp=Sensor("CPU Package",SensorType.Temperature,0,48);
        var power=Sensor("CPU Package",SensorType.Power,0,19);
        var u=new Updater(new[]{Cpu(core,total,temp,power)});
        try{
            Console.WriteLine($"SENSORS load={u.CpuLoad} temp={u.CpuTemp} power={u.CpuPower}");
            Check("temperature and power preserve existing sensor values",u.CpuTemp==48&&u.CpuPower==19);
            if(!candidate){
                Check("selects CPU total rather than first core",u.CpuLoad==70);
                Set(core,null);Check("null load is missing not fabricated reading",u.CpuLoad==-1);
                Set(core,60);_ =u.CpuLoad;Set(core,0);
                Check("genuine idle zero is not replaced with old nonzero reading",u.CpuLoad==0);
            }else{
                var before=CPUInfo.Usage;var fromUpdater=u.CpuLoad;var after=CPUInfo.Usage;
                Check("driver core/total sensor order cannot alter OS utilization",fromUpdater==before||fromUpdater==after);
                Set(core,null);Set(total,1000);Check("invalid driver load sensors cannot override OS sample",u.CpuLoad>=0&&u.CpuLoad<=100);
            }
        }finally{Cleanup(u);}
        if(candidate)Candidate(state,layer);
    }
    private sealed class FixtureSampler
    {
        private static readonly Type Times=typeof(Updater).DeclaringType!.GetNestedType("CpuTimes",BindingFlags.NonPublic)!;
        private static readonly Type Sampler=typeof(Updater).DeclaringType!.GetNestedType("CpuUsageSampler",BindingFlags.NonPublic)!;
        private readonly object instance;
        private readonly MethodInfo read=Sampler.GetMethod("Read",Hidden)!;
        internal long Now;
        internal bool Reject,ThrowSource;
        internal int Samples;
        internal readonly Queue<Action> Pending=new();
        internal (ulong Idle,ulong Kernel,ulong User)? Current;
        internal FixtureSampler()
        {
            var sourceType=typeof(Func<>).MakeGenericType(typeof(Nullable<>).MakeGenericType(Times));
            var source=Expression.Lambda(sourceType,
                Expression.Convert(Expression.Call(Expression.Constant(this),
                    typeof(FixtureSampler).GetMethod(nameof(Source),Hidden)!),
                    typeof(Nullable<>).MakeGenericType(Times))).Compile();
            instance=Activator.CreateInstance(Sampler,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic,null,
                new object[]{source,(Func<long>)(()=>Now),(Func<Action,bool>)(a=>{if(Reject)return false;Pending.Enqueue(a);return true;})},null)!;
        }
        private object? Source()
        {
            Samples++;
            if(ThrowSource)throw new IOException("fixture source failed");
            return Current is { } c?Activator.CreateInstance(Times,c.Idle,c.Kernel,c.User):null;
        }
        internal float Read(int interval=100,bool average=false,int capacity=8)=>
            (float)read.Invoke(instance,new object[]{interval,average,capacity})!;
        internal void Run()=>Pending.Dequeue()();
        internal float Next(long time,ulong idle,ulong kernel,ulong user,bool avg=false,int cap=8)
        {
            Now=time;Current=(idle,kernel,user);Read(100,avg,cap);Run();return Read(100,avg,cap);
        }
    }
    private static void Candidate(AuroraRgb.Profiles.IGameState state,PercentLayerHandler layer)
    {
        // These fixtures invoke the actual compiled internal sampler, not a
        // reimplementation of its arithmetic or scheduling.
        var s=new FixtureSampler{Current=(100,200,100)};
        Check("startup unavailable before first two counters",s.Read()==-1&&s.Pending.Count==1);
        Parallel.For(0,2000,_=>s.Read());
        Check("concurrent render reads coalesce to one pending sample",s.Pending.Count==1&&s.Samples==0);
        s.Run();
        Check("first counter establishes baseline not a fabricated zero",s.Read()==-1&&s.Samples==1);
        s.Now=99;Check("bounded rate prevents early worker scheduling",s.Read()==-1&&s.Pending.Count==0);
        Check("counter delta returns 50 percent busy",s.Next(100,150,280,120)==50);
        Check("genuine idle transitions to zero",s.Next(200,250,380,120)==0);
        Check("full busy returns 100",s.Next(300,250,430,170)==100);
        Check("zero elapsed counter returns missing",s.Next(400,250,430,170)==-1);
        Check("invalid idle greater than total returns missing",s.Next(500,450,440,180)==-1);
        Check("counter reset/decrease returns missing",s.Next(600,1,2,1)==-1);
        Check("valid delta after reset recovers",s.Next(700,51,82,21)==50);
        s.Now=800;s.Current=null;s.Read();s.Run();Check("source unavailable distinct from zero",s.Read()==-1);
        Check("recovery requires new first sample",s.Next(900,100,200,100)==-1);
        Check("recovery second sample valid",s.Next(1000,150,280,120)==50);
        s.Now=1100;s.ThrowSource=true;s.Read();s.Run();Check("source exception returns unavailable",s.Read()==-1);s.ThrowSource=false;
        Check("restart after exception first sample missing",s.Next(1200,200,400,200)==-1);
        Check("restart after exception valid next delta",s.Next(1300,250,480,220)==50);
        s.Now=8000;
        int samplesBefore=s.Samples;
        Check("inactivity invalidates cached reading and only schedules on demand",s.Read()==-1&&s.Pending.Count==1&&s.Samples==samplesBefore);
        s.Current=(400,900,400);s.Run();
        Check("resume cannot average across inactivity",s.Read()==-1&&s.Next(8100,450,980,420)==50);
        s.Now=8200;s.Read();s.Now=15000;s.Run();Check("late worker discarded instead of publishing stale utilization",s.Read()==-1);
        // Consume new pending work after late discard; re-prime.
        if(s.Pending.Count>0)s.Run();
        var a=new FixtureSampler();
        Check("averaging first sample still missing",a.Next(0,0,0,0,true,2)==-1);
        Check("averaging starts with one valid reading",a.Next(100,0,50,50,true,2)==100);
        Check("average includes genuine zero sample",a.Next(200,100,150,50,true,2)==50);
        Check("average retains only requested capacity",a.Next(300,200,250,50,true,2)==0);
        Check("disable averaging restores raw sample",a.Next(400,200,300,100,false,2)==100);
        var r=new FixtureSampler{Reject=true,Current=(0,0,0)};
        Check("rejected queue leaves unavailable",r.Read()==-1&&r.Pending.Count==0);
        r.Reject=false;r.Now=100;r.Read();r.Run();Check("queue rejection recovers",r.Next(200,50,80,20)==50);
        var bound=new FixtureSampler{Current=(0,0,0)};
        bound.Read(0);bound.Run();bound.Now=99;bound.Read(0);
        Check("invalid interval clamps to safe minimum",bound.Pending.Count==0);
        bound.Now=100;bound.Read(0);Check("minimum interval reached",bound.Pending.Count==1);bound.Run();

        using var uHolder=new NullHardwareHolder();
        var native=state.GetNumber(Usage);
        Check("null hardware enumeration safe and usage shared",uHolder.Updater.CpuLoad>=0&&uHolder.Updater.CpuTemp==-1&&uHolder.Updater.CpuPower==-1&&native>=0);
        var nativeValues=new double[2000];
        var sw=Stopwatch.StartNew();
        Parallel.For(0,nativeValues.Length,i=>nativeValues[i]=state.GetNumber(Usage));
        sw.Stop();
        Check("concurrent real node reads bounded and finite",nativeValues.All(x=>x>=0&&x<=100&&double.IsFinite(x)));
        Console.WriteLine($"READS count={nativeValues.Length} elapsed_ms={sw.Elapsed.TotalMilliseconds:F3} distinct={nativeValues.Distinct().Count()}");

        // Actual Windows performance counter is independently sampled over
        // overlapping windows; no correctness claim for exact instantaneous
        // equality or for different Windows counter definitions.
        object? counter=null;
        try
        {
            var type=Type.GetType("System.Diagnostics.PerformanceCounter, System.Diagnostics.PerformanceCounter",true)!;
            counter=Activator.CreateInstance(type,"Processor","% Processor Time","_Total",true)!;
            var next=type.GetMethod("NextValue")!;
            _=next.Invoke(counter,null);
            for(int phase=0;phase<2;phase++)
            {
                using var cancel=new CancellationTokenSource();
                var load=phase==0?Task.CompletedTask:Task.Run(()=>{
                    // At most one thread, 20% duty cycle, under two seconds.
                    while(!cancel.IsCancellationRequested){var timer=Stopwatch.StartNew();while(timer.ElapsedMilliseconds<20&&!cancel.IsCancellationRequested)Thread.SpinWait(30);Thread.Sleep(80);}
                });
                var observed=new List<double>();
                try
                {
                    var timer=Stopwatch.StartNew();
                    while(timer.ElapsedMilliseconds<1500){var v=state.GetNumber(Usage);if(v>=0)observed.Add(v);Thread.Sleep(50);}
                    float independent=(float)next.Invoke(counter,null)!;
                    double mean=observed.Average();
                    Console.WriteLine($"WINDOW phase={(phase==0?"ambient":"bounded-single-thread")} count={observed.Count} aurora_mean={mean:F3} min={observed.Min():F3} max={observed.Max():F3} independent={independent:F3} delta={Math.Abs(mean-independent):F3}");
                    Check("native and independent counter produce bounded data phase "+phase,observed.Count>0&&observed.All(v=>v>=0&&v<=100)&&float.IsFinite(independent)&&independent>=0&&independent<=100);
                }
                finally{cancel.Cancel();load.Wait(2000);}
            }
        }
        catch(Exception e){Console.WriteLine("INDEPENDENT COUNTER UNAVAILABLE "+e.GetBaseException().Message);}
        finally{(counter as IDisposable)?.Dispose();}
        var v1=state.GetNumber(Usage);var c=layer.Render(state).Get(Keys[0]);var v2=state.GetNumber(Usage);
        Console.WriteLine($"PERCENT value_before={v1:F3} value_after={v2:F3} color={c.ToArgb():X8}");
        Check("actual percentage layer produces color from OS usage",c.A>0&&(Math.Abs(c.R-255*v1/100)<=4||Math.Abs(c.R-255*v2/100)<=4));
    }
    private sealed class NullHardwareHolder:IDisposable
    {
        internal readonly Updater Updater=new Updater(null!);
        public void Dispose()=>Cleanup(Updater);
    }
}
