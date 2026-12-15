using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AuroraRgb;
using AuroraRgb.EffectsEngine;
using AuroraRgb.Profiles;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Controls;
using AuroraRgb.Settings.Layers;
using Common.Devices;
using ListBox=System.Windows.Controls.ListBox;
using AApp=AuroraRgb.Profiles.Application;
using Keys=System.Windows.Forms.Keys;
internal static class Program
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int pass,fail;
    static void Check(string name,Func<bool> f){
        bool ok=false;try{ok=f();}catch(Exception e){Console.WriteLine("EXCEPTION "+name+" "+e.GetBaseException());}
        Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(ok)pass++;else fail++;
    }
    [STAThread] static int Main(string[] args){
        var dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{var p=Path.Combine(dir,n.Name+".dll");return File.Exists(p)?AssemblyLoadContext.Default.LoadFromAssemblyPath(p):null;};
        try{Run(args.Contains("--baseline"));}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
        Console.WriteLine($"RESULT passed={pass} failed={fail}");return fail==0?0:1;
    }
    static void Set(object obj,Type type,string prop,object? value)=>type.GetProperty(prop,Hidden|BindingFlags.Public)!.SetValue(obj,value);
    static void Drain(){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));Dispatcher.PushFrame(frame);}
    sealed class FixtureApp: AApp
    {
        readonly string dir;
        public FixtureApp(string root,string id):base(new LightEventConfig{ID=id,Name=id,ProfileType=typeof(AuroraRgb.Profiles.Generic_Application.GenericApplicationProfile)}){
            dir=Path.Combine(root,id);Directory.CreateDirectory(dir);
            Set(this,typeof(ObjectSettings<ApplicationSettings>),"Settings",new ApplicationSettings());
            Ready(true);
        }
        public override string GetProfileFolderPath()=>dir;
        public void Ready(bool ready)=>Set(this,typeof(AApp),"Initialized",ready);
        public void DisposedFlag(bool disposed)=>Set(this,typeof(AApp),"Disposed",disposed);
        public void Current(ApplicationProfile? p)=>Set(this,typeof(AApp),"Profile",p);
        public ApplicationProfile Add(string name){
            var p=new AuroraRgb.Profiles.Generic_Application.GenericApplicationProfile{ProfileName=name,ProfileFilepath=Path.Combine(dir,name+".json")};
            Profiles.Add(p);return p;
        }
    }
    static ListBox List(Control_ProfileManager c)=>(ListBox)c.FindName("lstProfiles");
    static void Select(Control_ProfileManager c,FixtureApp app,ApplicationProfile p){
        c.FocusedApplication=app;app.SwitchToProfile(p);List(c).SelectedItem=p;Drain();
    }
    static Layer Marker(string name)=>new(name,new SolidColorLayerHandler{Properties=new LayerHandlerProperties{PrimaryColor=Color.Magenta,Sequence=new KeySequence(new[]{DeviceKeys.A})}});
    static void Button(Control_ProfileManager c)=>typeof(Control_ProfileManager).GetMethod("btnProfileReset_Click",Hidden)!.Invoke(c,new object?[]{null,new RoutedEventArgs()});
    static bool Confirm(Control_ProfileManager c,Func<string,bool>? confirm)=>(bool)typeof(Control_ProfileManager).GetMethod("ResetSelectedProfile",Hidden)!.Invoke(c,new object?[]{confirm})!;
    [MethodImpl(MethodImplOptions.NoInlining)] static void Run(bool baseline){
        Console.WriteLine("ASSEMBLY "+typeof(Control_ProfileManager).Assembly.Location+" runtime="+Environment.Version);
        Global.logger=new Serilog.LoggerConfiguration().CreateLogger();Global.Configuration=new Configuration();
        _=new System.Windows.Application();SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Global.kbLayout=new AuroraRgb.Modules.Layouts.KeyboardLayoutManager(Task.FromResult<AuroraRgb.Modules.Razer.ChromaSdkManager>(null!));
        Effects.Canvas=new EffectCanvas(32,16,new Dictionary<DeviceKeys,BitmapRectangle>{{DeviceKeys.A,new(0,0,16,16)},{DeviceKeys.B,new(16,0,16,16)}});
        string root=Path.Combine(Path.GetTempPath(),"aurora-reset-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try{
            var c=new Control_ProfileManager();
            using var a=new FixtureApp(root,"first");
            using var b=new FixtureApp(root,"second");
            Check("actual reset button missing application returns without exception or modal",()=>{Button(c);return true;});
            c.FocusedApplication=a;
            Check("actual reset button missing current profile returns without exception or modal",()=>{Button(c);return true;});
            a.Ready(false);
            Check("actual reset button unready app with no profile returns safely",()=>{Button(c);return true;});
            a.Ready(true);a.DisposedFlag(true);
            Check("actual reset button disposed app with no profile returns safely",()=>{Button(c);return true;});
            a.DisposedFlag(false);
            if(baseline)return; // Never open a historical destructive modal.
            var p=a.Add("Selected");var other=a.Add("Other");var remote=b.Add("Remote");
            p.Layers.Add(Marker("Keep until confirmed"));p.OverlayLayers.Add(Marker("Overlay marker"));
            p.TriggerKeybind=new Keybind(new[]{Keys.F10});
            other.Layers.Add(Marker("Other marker"));remote.Layers.Add(Marker("Remote marker"));
            Select(c,a,p);
            int calls=0;bool Yes(string message){calls++;return true;}
            bool Untouched()=>p.Layers.Any(x=>x.Name=="Keep until confirmed")&&p.OverlayLayers.Any(x=>x.Name=="Overlay marker")&&p.TriggerKeybind.ToArray().Length>0;
            Check("offscreen actual button does not reset valid selected profile",()=>{Button(c);return Untouched();});
            Check("missing consent defaults to no reset",()=>!Confirm(c,null)&&Untouched());
            Check("explicit cancellation leaves layers overlay and shortcut unchanged",()=>!Confirm(c,m=>{calls++;return false;})&&calls==1&&Untouched());
            List(c).SelectedItem=null;calls=0;
            Check("missing list selection with valid current profile no confirmation",()=>!Confirm(c,Yes)&&calls==0&&Untouched());
            Select(c,a,p);a.Ready(false);
            Check("unready selected application no confirmation",()=>!Confirm(c,Yes)&&calls==0&&Untouched());
            a.Ready(true);a.DisposedFlag(true);
            Check("disposed selected application no confirmation",()=>!Confirm(c,Yes)&&calls==0&&Untouched());
            a.DisposedFlag(false);
            // Mismatch without user selection: current profile could change before queued UI refresh.
            a.Current(other);
            Check("mismatched current and displayed profile no confirmation",()=>!Confirm(c,Yes)&&calls==0&&Untouched());
            a.Current(p);Select(c,a,p);
            Check("focus change inside confirmation aborts",()=>!Confirm(c,m=>{Select(c,b,remote);return true;})&&Untouched()&&remote.Layers.Any(x=>x.Name=="Remote marker"));
            Select(c,a,p);
            Check("same app profile switch inside confirmation aborts",()=>!Confirm(c,m=>{Select(c,a,other);return true;})&&Untouched()&&other.Layers.Any(x=>x.Name=="Other marker"));
            Select(c,a,p);
            Check("selection cleared inside confirmation aborts",()=>!Confirm(c,m=>{List(c).SelectedItem=null;return true;})&&Untouched());
            Select(c,a,p);
            Check("application becomes unready during confirmation aborts",()=>!Confirm(c,m=>{a.Ready(false);return true;})&&Untouched());
            a.Ready(true);Select(c,a,p);
            Check("application disposed during confirmation aborts",()=>!Confirm(c,m=>{a.DisposedFlag(true);return true;})&&Untouched());
            a.DisposedFlag(false);Select(c,a,p);
            Check("reentrant reset blocked and outer cancel preserves state",()=>!Confirm(c,m=>!Confirm(c,Yes)&&false)&&Untouched()&&calls==0);
            Check("profile removed during confirmation aborts",()=>!Confirm(c,m=>{a.Profiles.Remove(p);return true;})&&Untouched());
            a.Profiles.Add(p);Select(c,a,p);
            var layers=p.Layers;var overlays=p.OverlayLayers;string identity=p.ProfileFilepath;
            calls=0;string? prompt=null;
            Check("explicit confirm resets intended actual profile exactly once",()=>Confirm(c,m=>{calls++;prompt=m;return true;})&&calls==1&&prompt!.Contains("Selected")&&ReferenceEquals(a.Profile,p)&&p.ProfileFilepath==identity&&p.ProfileName=="Selected"&&!ReferenceEquals(p.Layers,layers)&&!ReferenceEquals(p.OverlayLayers,overlays)&&p.OverlayLayers.Count==0&&p.TriggerKeybind.ToArray().Length==0);
            Check("confirmed reset leaves other profiles untouched",()=>other.Layers.Any(x=>x.Name=="Other marker")&&remote.Layers.Any(x=>x.Name=="Remote marker"));
            // Reset again after adding new overlay, to ensure guard is released.
            p.OverlayLayers.Add(Marker("New overlay"));Select(c,a,p);calls=0;
            Check("repeated confirmed reset clears new overlay",()=>Confirm(c,Yes)&&calls==1&&p.OverlayLayers.Count==0);
            Check("confirmation failure releases reentrancy guard",()=>{try{Confirm(c,_=>throw new InvalidOperationException("test"));}catch(TargetInvocationException){} Select(c,a,p);return Confirm(c,Yes);});
            foreach(var l in layers.Concat(overlays))l.Dispose();
            c.FocusedApplication=null;Drain();
        }finally{Drain();try{Directory.Delete(root,true);}catch(IOException){}}
    }
}
