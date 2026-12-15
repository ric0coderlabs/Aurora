using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using AuroraRgb.Modules.Layouts;
using AuroraRgb.Settings;
using AuroraDeviceManager.Devices.RGBNet.Implementations;
using AuroraDeviceManager.Devices.RGBNet;
using AuroraDeviceManager.Devices.Logitech;
using Common;
using Common.Devices;
using RGB.NET.Core;
using RGB.NET.Devices.Logitech;

internal static class Runner
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    static int passed,failed;
    static readonly SimpleColor Red=new(255,0,0), Blue=new(0,0,255), Green=new(0,255,0), Black=new(0,0,0), Transparent=new(0,0,0,0);
    static readonly DeviceKeys[] HeadKeys={DeviceKeys.HEADSET1,DeviceKeys.HEADSET2,DeviceKeys.HEADSET3,DeviceKeys.HEADSET4,DeviceKeys.HEADSET5};
    static void Check(string name,bool ok){Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(ok)passed++;else failed++;}
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    internal static int Execute(string path)
    {
        Run(path);
        Console.WriteLine($"RESULT passed={passed} failed={failed}");
        return failed==0?0:1;
    }
    sealed class Recorder:IUpdateQueue
    {
        public bool RequiresFlush=>false;
        public int ActiveReferenceCount{get;private set;}
        public readonly Dictionary<object,Color> Last=new();
        public int Calls;
        public void AddReferencingObject(object obj)=>ActiveReferenceCount++;
        public void RemoveReferencingObject(object obj)=>ActiveReferenceCount--;
        public void Reset()=>Last.Clear();
        public void Dispose(){}
        public void SetData(ReadOnlySpan<(object,Color)> dataSet){Calls++;foreach(var (key,color) in dataSet)Last[key]=color;}
    }
    static (IRGBDevice Device,Recorder Queue) Device(Type type,RGBDeviceType category,string model,string map,int zones=0,int offset=0)
    {
        var queue=new Recorder();
        var info=(LogitechRGBDeviceInfo)Activator.CreateInstance(typeof(LogitechRGBDeviceInfo),Hidden,null,new object[]{category,model,LogitechDeviceCaps.DeviceRGB,zones,offset},null)!;
        var maps=typeof(LogitechDeviceProvider).Assembly.GetType("RGB.NET.Devices.Logitech.LedMappings",true)!;
        var mapping=maps.GetProperty(map,BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        var dev=(IRGBDevice)Activator.CreateInstance(type,Hidden,null,new[]{(object)info,queue,mapping},null)!;
        return(dev,queue);
    }
    static (IRGBDevice,Recorder) Single()=>Device(typeof(LogitechPerDeviceRGBDevice),RGBDeviceType.Headset,"G733","Device");
    static (IRGBDevice,Recorder) Zone()=>Device(typeof(LogitechZoneRGBDevice),RGBDeviceType.Headset,"G633","ZoneHeadset",2);
    static Dictionary<DeviceKeys,SimpleColor> Frame(params (DeviceKeys,SimpleColor)[] colors)=>colors.ToDictionary(x=>x.Item1,x=>x.Item2);
    static bool ColorIs(Recorder q,int id,SimpleColor expected)=>q.Last.TryGetValue(id,out var c)&&Math.Abs(c.R-expected.R/255f)<.01&&Math.Abs(c.G-expected.G/255f)<.01&&Math.Abs(c.B-expected.B/255f)<.01;
    static bool Send(LogitechRgbNetDevice controller,Dictionary<DeviceKeys,SimpleColor> frame)
    {
        try {
            var m=controller.GetType().GetMethod("UpdateDevice",Hidden,null,new[]{typeof(Dictionary<DeviceKeys,SimpleColor>),typeof(DoWorkEventArgs),typeof(bool)},null)!;
            return ((Task<bool>)m.Invoke(controller,new object[]{frame,new DoWorkEventArgs(null),false})!).GetAwaiter().GetResult();
        }catch(Exception e){Console.WriteLine("ROUTE ERROR "+e.GetBaseException().GetType().Name+" "+e.GetBaseException().Message);return false;}
    }
    static void Run(string layouts)
    {
        Console.WriteLine("APP "+typeof(LayoutLoad).Assembly.Location);
        Console.WriteLine("MANAGER "+typeof(LogitechRgbNetDevice).Assembly.Location);
        Console.WriteLine("SDK "+typeof(LogitechPerDeviceRGBDevice).Assembly.FullName+" "+typeof(LogitechPerDeviceRGBDevice).Assembly.Location+" runtime="+Environment.Version);
        AuroraRgb.Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        AuroraRgb.Global.Configuration=new Configuration{KeyboardLocalization=PreferredKeyboardLocalization.us};
        AuroraDeviceManager.Global.Logger=AuroraRgb.Global.logger;
        AuroraDeviceManager.Global.DeviceConfig=new DeviceConfig();
        var method=typeof(LayoutLoad).GetMethod("LoadBrand",Hidden)!;
        var layoutManager=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(KeyboardLayoutManager));
        var calculate=typeof(KeyboardLayoutManager).GetMethod("CalculateBitmap",Hidden)!;
        var sequences=new Dictionary<PreferredHeadset,DeviceKeys[]>();
        foreach(var (preference,count) in new[]{(PreferredHeadset.None,0),(PreferredHeadset.OneLedHeadset,1),(PreferredHeadset.TwoLedHeadset,2),(PreferredHeadset.FourLedHeadset,4),(PreferredHeadset.FiveLedHeadset,5),(PreferredHeadset.None,0)})
        {
            var layout=new LayoutLoad(layouts,false);
            ((Task)method.Invoke(layout,new object[]{CancellationToken.None,PreferredKeyboard.None,PreferredMouse.None,PreferredMousepad.None,MouseOrientationType.RightHanded,preference,PreferredChromaLeds.None})!).GetAwaiter().GetResult();
            var keys=layout.VirtualKeyboardGroup.GroupedKeys.Select(x=>x.Tag).Where(HeadKeys.Contains).ToArray();
            sequences[preference]=keys;
            Check($"actual layout {preference} emits exactly {count} headset keys",keys.SequenceEqual(HeadKeys.Take(count)));
            calculate.Invoke(layoutManager,new object[]{layout.VirtualKeyboardGroup,layout.KeyboardWidth,layout.KeyboardHeight});
            var canvas=AuroraRgb.EffectsEngine.Effects.Canvas;
            Check($"actual canvas {preference} has expected distinct headset regions",canvas.Keys.Where(HeadKeys.Contains).ToHashSet().SetEquals(keys)&&keys.Select(k=>canvas.BitmapMap[k]).Distinct().Count()==count);
        }
        using var controller=new LogitechRgbNetDevice();
        var (single,sq)=Single();using var s=single;
        controller.DeviceList.Add(single);
        Check("actual per-device G733 provider exposes only Custom1",single.Count()==1&&single[LedId.Custom1]!=null);
        Check("None/CL1 sends one-color output",Send(controller,Frame((DeviceKeys.CL1,Green)))&&ColorIs(sq,0,Green));
        foreach(var preference in new[]{PreferredHeadset.OneLedHeadset,PreferredHeadset.TwoLedHeadset,PreferredHeadset.FourLedHeadset,PreferredHeadset.FiveLedHeadset})
        {
            var frame=Frame((DeviceKeys.CL1,Green));
            foreach(var k in sequences[preference])frame[k]=k==DeviceKeys.HEADSET1?Red:Blue;
            Check($"single-color G733 {preference} updates without unsupported LED allocation",Send(controller,frame)&&single.Count()==1&&ColorIs(sq,0,Red));
        }
        Check("None after layout uses CL1 again",Send(controller,Frame((DeviceKeys.HEADSET1,Transparent),(DeviceKeys.HEADSET2,Transparent),(DeviceKeys.CL1,Blue)))&&ColorIs(sq,0,Blue));
        Check("explicit opaque black is valid fallback",Send(controller,Frame((DeviceKeys.HEADSET1,Black),(DeviceKeys.CL1,Green)))&&ColorIs(sq,0,Black));
        Check("second explicit zone can drive single-color fallback when first absent",Send(controller,Frame((DeviceKeys.HEADSET2,Blue)))&&ColorIs(sq,0,Blue));
        controller.DeviceKeyRemap[single]=new Dictionary<LedId,DeviceKeys>{{LedId.Custom1,DeviceKeys.HEADSET2}};
        Check("user-defined remap takes priority",Send(controller,Frame((DeviceKeys.HEADSET1,Red),(DeviceKeys.HEADSET2,Blue),(DeviceKeys.CL1,Green)))&&ColorIs(sq,0,Blue));
        controller.DeviceKeyRemap.Clear();
        controller.DeviceList.Clear();
        var (zone,zq)=Zone();using var z=zone;
        controller.DeviceList.Add(zone);
        Check("actual zone-capable headset exposes two independent LEDs",zone.Count()==2&&zone[LedId.Headset1]!=null&&zone[LedId.Headset2]!=null);
        Check("zone-capable headset independent colors",Send(controller,Frame((DeviceKeys.HEADSET1,Red),(DeviceKeys.HEADSET2,Blue)))&&ColorIs(zq,0,Red)&&ColorIs(zq,1,Blue));
        Check("four/five-zone layout does not add unsupported provider zones",Send(controller,Frame((DeviceKeys.HEADSET1,Green),(DeviceKeys.HEADSET2,Red),(DeviceKeys.HEADSET3,Blue),(DeviceKeys.HEADSET4,Blue),(DeviceKeys.HEADSET5,Blue)))&&zone.Count()==2&&ColorIs(zq,0,Green)&&ColorIs(zq,1,Red));
        controller.DeviceList.Clear();
        var (mouse,mq)=Device(typeof(LogitechZoneRGBDevice),RGBDeviceType.Mouse,"G502","ZoneMouse",2);using var m=mouse;controller.DeviceList.Add(mouse);
        Check("other peripheral ignores headset IDs and retains mouse LEDs",Send(controller,Frame((DeviceKeys.HEADSET1,Blue),(DeviceKeys.PERIPHERAL_LIGHT1,Red),(DeviceKeys.PERIPHERAL_LIGHT2,Green),(DeviceKeys.PERIPHERAL_LIGHT3,Blue)))&&mouse.Count()==2&&ColorIs(mq,0,Red)&&ColorIs(mq,1,Green));
        controller.DeviceList.Clear();
        var (pad,pq)=Device(typeof(LogitechPerDeviceRGBDevice),RGBDeviceType.Mousepad,"POWERPLAY","Device");using var p=pad;controller.DeviceList.Add(pad);
        Check("single-color non-headset CL1 unchanged",Send(controller,Frame((DeviceKeys.CL1,Green),(DeviceKeys.HEADSET1,Red)))&&ColorIs(pq,0,Green)&&pad.Count()==1);
        controller.DeviceList.Clear();
        controller.DeviceList.Add(single);controller.DeviceList.Add(pad);controller.DeviceList.Add(zone);
        bool transitions=true;
        for(int i=0;i<20;i++)
        {
            var layoutFrame=i%2==0?Frame((DeviceKeys.HEADSET1,Blue),(DeviceKeys.HEADSET2,Red),(DeviceKeys.CL1,Green)):
                Frame((DeviceKeys.HEADSET1,Transparent),(DeviceKeys.HEADSET2,Transparent),(DeviceKeys.CL1,Green));
            transitions &= Send(controller,layoutFrame)&&single.Count()==1&&zone.Count()==2&&pad.Count()==1&&
                ColorIs(sq,0,i%2==0?Blue:Green)&&ColorIs(pq,0,Green)&&layoutFrame[DeviceKeys.CL1]==Green;
        }
        Check("twenty repeated layout frames isolate headset alias from other device and shared dictionary",transitions);
        controller.DeviceList.Clear();controller.DeviceList.Add(single);
        AuroraDeviceManager.Global.DeviceConfig.DisabledControllerDevices.Add(single.DeviceInfo.DeviceName);
        int calls=sq.Calls;
        Check("disabled subdevice receives no frame",Send(controller,Frame((DeviceKeys.HEADSET1,Red)))&&sq.Calls==calls);
        AuroraDeviceManager.Global.DeviceConfig.DisabledControllerDevices.Clear();
        controller.Disabled=true;calls=sq.Calls;
        Check("disabled controller receives no frame",!Send(controller,Frame((DeviceKeys.HEADSET1,Red)))&&sq.Calls==calls);
        controller.Disabled=false;controller.DeviceList.Clear();
        // Existing per-zone speakers use their provider declared IDs.
        var (speaker,spq)=Device(typeof(LogitechZoneRGBDevice),RGBDeviceType.Speaker,"G560","ZoneSpeaker",4);using var sp=speaker;controller.DeviceList.Add(speaker);
        var speakerFrame=Frame((DeviceKeys.HEADSET1,Red));
        var speakerKeys=new[]{DeviceKeys.CL2,DeviceKeys.CL3,DeviceKeys.CL4,DeviceKeys.CL5};
        controller.DeviceKeyRemap[speaker]=speaker.Select((led,i)=>(led.Id,Key:speakerKeys[i])).ToDictionary(x=>x.Id,x=>x.Key);
        foreach(var key in speakerKeys)speakerFrame[key]=Blue;
        Check("explicitly remapped speaker updates only declared LEDs, ignores headset IDs",Send(controller,speakerFrame)&&speaker.Count()==4&&spq.Last.Count==4);
        controller.DeviceKeyRemap.Clear();
        controller.DeviceList.Clear();
        // Verify existing legacy routing without any SDK invocation.
        var legacyType=typeof(LogitechDevice);
        var legacy=Activator.CreateInstance(legacyType)!;
        var update=legacyType.GetMethod("UpdateLed",Hidden)!;
        var zones=(SimpleColor[])legacyType.GetField("_headset",Hidden)!.GetValue(legacy)!;
        update.Invoke(legacy,new object[]{Red,DeviceKeys.HEADSET1});update.Invoke(legacy,new object[]{Blue,DeviceKeys.HEADSET2});
        Check("legacy headset zone cache keeps separate first two colors",zones[0]==Red&&zones[1]==Blue);
        update.Invoke(legacy,new object[]{Green,DeviceKeys.HEADSET5});
        Check("legacy fifth key does not overwrite four known zones",zones[0]==Red&&zones[1]==Blue);
        // Legacy is not initialized and must not call SDK shutdown.
        GC.KeepAlive(legacy);
    }
}

internal static class Program
{
    static int Main(string[] args){
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{
            foreach(string folder in new[]{Path.Combine(dir,"AuroraDeviceManager"),dir}){var f=Path.Combine(folder,n.Name+".dll");if(File.Exists(f))return AssemblyLoadContext.Default.LoadFromAssemblyPath(f);}
            return null;};
        try{return (int)typeof(Program).Assembly.GetType("Runner",true)!.GetMethod("Execute",BindingFlags.Static|BindingFlags.NonPublic)!.Invoke(null,new object[]{Path.GetFullPath(args[1])})!;}catch(Exception e){Console.WriteLine("HARNESS "+e);return 2;}
    }
}
