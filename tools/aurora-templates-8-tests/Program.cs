using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AuroraRgb;
using AuroraRgb.Settings;
using AuroraRgb.Settings.Overrides.Logic;
using Application=System.Windows.Application;
using Button=System.Windows.Controls.Button;
using Size=System.Windows.Size;
using Point=System.Windows.Point;
using Control=System.Windows.Controls.Control;
using TabControl=System.Windows.Controls.TabControl;
using Color=System.Windows.Media.Color;

internal static class Program
{
    private static int passed,failed;
    private const int TemplateCount=81;
    private static string LongName => "Long template with spaces "+string.Concat(Enumerable.Repeat("extended descriptive name ",7));
    [STAThread]
    private static int Main(string[] args)
    {
        string dir=Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving+=(_,n)=>{
            string path=Path.Combine(dir,n.Name+".dll");
            return File.Exists(path)?AssemblyLoadContext.Default.LoadFromAssemblyPath(path):null;
        };
        try{Run();}catch(Exception ex){Console.WriteLine("HARNESS "+ex);return 2;}
        Console.WriteLine($"RESULT passed={passed} failed={failed}");
        return failed==0?0:1;
    }
    private static void Check(string name,bool ok)
    {Console.WriteLine($"{(ok?"PASS":"FAIL")} {name}");if(ok)passed++;else failed++;}
    private static IEnumerable<T> Desc<T>(DependencyObject root) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){
            var child=VisualTreeHelper.GetChild(root,i);
            if(child is T t)yield return t;
            foreach(var nested in Desc<T>(child))yield return nested;
        }
    }
    private static T Anc<T>(DependencyObject child) where T:DependencyObject
    {
        for(DependencyObject? p=VisualTreeHelper.GetParent(child);p!=null;p=VisualTreeHelper.GetParent(p))
            if(p is T t)return t;
        throw new InvalidOperationException("Missing ancestor "+typeof(T).Name);
    }
    private static void Pump()
    {
        var frame=new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
        Dispatcher.PushFrame(frame);
    }
    private static void Layout(FrameworkElement root)
    {
        for(int i=0;i<3;i++){
            root.Measure(new Size(root.Width,root.Height));root.Arrange(new Rect(0,0,root.Width,root.Height));
            root.UpdateLayout();Pump();
        }
    }
    private static void Populate()
    {
        var templates=Global.Configuration.EvaluatableTemplates;
        foreach(var key in templates.Select(x=>x.Key).ToArray())templates.Remove(key);
        for(int i=0;i<TemplateCount-1;i++)templates[$"Template {i:D2} - sample"]=new NumberConstant(i);
        templates[LongName]=new NumberConstant(80);
    }
    private static void Resources()
    {
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        // Same resource keys and actual compiled style dictionaries as App.xaml.
        // Do not instantiate AuroraRgb.App or run its startup/native IPC.
        var colors=new ResourceDictionary();
        colors[typeof(double)]=new SolidColorBrush(Color.FromArgb(0x55,0x34,0xdb,0x4c));
        colors[typeof(bool)]=new SolidColorBrush(Color.FromArgb(0x55,0x34,0x98,0xdb));
        colors[typeof(string)]=new SolidColorBrush(Color.FromArgb(0x55,0xdb,0x34,0x53));
        app.Resources["OverridesTypeColors"]=colors;
        app.Resources["OverridesTypeFallbackColor"]=new SolidColorBrush(Color.FromArgb(0x88,0xdb,0xdb,0xdb));
        app.Resources["DrawingToMediaColorConv"]=new AuroraRgb.Utils.DrawingMediaColorConverter();
        app.Resources["EffectToMediaBrushConv"]=new AuroraRgb.Utils.EffectMediaBrushConverter();
        foreach(string uri in new[]{
            "pack://application:,,,/FluentWPF;component/Styles/Controls.xaml",
            "pack://application:,,,/AuroraRgb;component/Themes/MetroDark/MetroDark.MSControls.Core.Implicit.xaml",
            "pack://application:,,,/AuroraRgb;component/Themes/MetroDark/MetroDark.MSControls.Toolkit.Implicit.xaml"})
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri(uri,UriKind.Absolute)});
        Console.WriteLine("RESOURCES actual compiled FluentWPF and MetroDark dictionaries loaded");
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run()
    {
        Console.WriteLine("ASSEMBLY "+typeof(Control_EvaluatableToolbox).Assembly.Location+" runtime="+Environment.Version);
        Global.logger=new Serilog.LoggerConfiguration().CreateLogger();
        Global.Configuration=new Configuration();
        Resources();
        // Supply the same UI synchronization service that normal startup
        // supplies, but without invoking Global.Initialize or Aurora.App.
        typeof(Global).GetProperty("WpfSyncContext")!.SetValue(null,new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        Populate();
        foreach(string kind in new[]{"dynamic","lookup"})Exercise(kind);
        Check("template data remains unchanged after layout and scroll",Global.Configuration.EvaluatableTemplates.Count()==TemplateCount);
    }
    private static (ScrollViewer Scroll,ItemsControl Items) Content(TabControl tab,FrameworkElement root,int count)
    {
        Layout(root);
        var items=Desc<ItemsControl>(tab).Where(x=>x!=tab&&x.Items.Count==count&&x.ItemsPanel!=null).ToArray();
        // ItemsControl in the selected tab (not a default tab or scrollbar).
        var control=items.Single(x=>x.GetType()==typeof(ItemsControl));
        return (Anc<ScrollViewer>(control),control);
    }
    private static ScrollContentPresenter Viewport(ScrollViewer sv)
    {
        sv.ApplyTemplate();
        return Desc<ScrollContentPresenter>(sv).First();
    }
    private static Rect Bounds(FrameworkElement child,FrameworkElement viewport)=>
        child.TransformToAncestor(viewport).TransformBounds(new Rect(new Point(0,0),child.RenderSize));
    private static bool Inside(Rect r,FrameworkElement v)=>r.Width>0&&r.Height>0&&r.Left>=-1&&r.Top>=-1&&r.Right<=v.ActualWidth+1&&r.Bottom<=v.ActualHeight+1;
    private static bool ButtonsVisible(FrameworkElement item,ScrollViewer sv, string label)
    {
        var vp=Viewport(sv);
        var buttons=Desc<Button>(item).Where(b=>Equals(b.Content,"X")||Equals(b.Content,"R")).ToArray();
        bool ok=buttons.Length==2&&buttons.All(b=>b.IsVisible&&b.IsEnabled&&Inside(Bounds(b,vp),vp));
        Console.WriteLine($"BUTTONS {label} count={buttons.Length} viewport={vp.ActualWidth:F1}x{vp.ActualHeight:F1} "+string.Join(" ",buttons.Select(b=>$"{b.Content}:{Bounds(b,vp)}"))+" visible="+ok);
        return ok;
    }
    private static FrameworkElement ItemAt(ItemsControl items,int index)=>(FrameworkElement)items.ItemContainerGenerator.ContainerFromIndex(index);
    private static void Reach(FrameworkElement root,ScrollViewer sv,FrameworkElement item)
    {
        var vp=Viewport(sv);var bounds=Bounds(item,vp);
        sv.ScrollToVerticalOffset(Math.Clamp(sv.VerticalOffset+bounds.Top,0,sv.ScrollableHeight));Layout(root);
    }
    private static void Exercise(string kind)
    {
        FrameworkElement editor=kind=="dynamic"?new Control_OverrideDynamicValue(new OverrideDynamicValue(typeof(double))):
            new Control_OverrideLookupTable(new OverrideLookupTable(typeof(double)));
        var root=new Grid{Width=760,Height=600};root.Children.Add(editor);
        // Hidden HWND supplies a real presentation source and layout;
        // never show or activate a window in the user's desktop.
        using var hwnd=new HwndSource(new HwndSourceParameters("Aurora template layout fixture"){
            Width=760,Height=600,WindowStyle=unchecked((int)0x80000000)});
        hwnd.RootVisual=root;
        Layout(root);
        var toolbox=Desc<Control_EvaluatableToolbox>(editor).Single();
        var tab=Desc<TabControl>(toolbox).Single();
        int custom=Enumerable.Range(0,tab.Items.Count).Single(i=>((IGrouping<EvaluatableCategory,EvaluatableRegistry.EvaluatableTypeContainer>)tab.Items[i]).Key==EvaluatableCategory.Custom);
        int normal=Enumerable.Range(0,tab.Items.Count).Where(i=>i!=custom).MaxBy(i=>((IGrouping<EvaluatableCategory,EvaluatableRegistry.EvaluatableTypeContainer>)tab.Items[i]).Count());
        Check($"{kind} actual editor contains real custom and default categories",tab.Items.Count>1&&custom>=0&&normal>=0&&ReferenceEquals(toolbox.TemplateSource,Global.Configuration.EvaluatableTemplates));
        tab.SelectedIndex=custom;
        foreach(var (width,height,label) in new[]{(760d,600d,"normal"),(460d,450d,"small"),(850d,720d,"resized")})
        {
            root.Width=width;root.Height=height;Layout(root);
            var (sv,items)=Content(tab,root,TemplateCount);
            var vp=Viewport(sv);
            sv.ScrollToHome();Layout(root);
            var first=ItemAt(items,0);var last=ItemAt(items,TemplateCount-1);
            int longIndex=Enumerable.Range(0,TemplateCount).Single(i=>((KeyValuePair<string,IEvaluatable>)items.Items[i]).Key==LongName);
            var longItem=ItemAt(items,longIndex);
            var rows=Enumerable.Range(0,TemplateCount).Select(i=>Bounds(ItemAt(items,i),vp).Top).Distinct().Count();
            Console.WriteLine($"LAYOUT {kind}/{label} root={width}x{height} toolbox={toolbox.ActualWidth:F2}x{toolbox.ActualHeight:F2} viewport={sv.ViewportWidth:F2}x{sv.ViewportHeight:F2} extent={sv.ExtentWidth:F2}x{sv.ExtentHeight:F2} scroll={sv.ScrollableHeight:F2} horizontal={sv.ScrollableWidth:F2} rows={rows} items={items.Items.Count} bar={sv.ComputedVerticalScrollBarVisibility}");
            Check($"{kind}/{label} actual overflow and bounded vertical viewport",sv.ScrollableHeight>1&&sv.ViewportHeight>20&&sv.ViewportHeight<toolbox.ActualHeight&&sv.ComputedVerticalScrollBarVisibility==Visibility.Visible&&sv.ScrollableWidth<1);
            Check($"{kind}/{label} all templates realized in wrapping rows",rows>1&&Desc<WrapPanel>(items).Any()&&items.Items.Count==TemplateCount);
            Check($"{kind}/{label} scroll starts at top",sv.VerticalOffset<1);
            Reach(root,sv,first);
            Check($"{kind}/{label} first template rename/delete reachable",ButtonsVisible(first,sv,kind+"/"+label+"/first"));
            sv.ScrollToEnd();Layout(root);
            Check($"{kind}/{label} scroll to bottom reaches last template",Math.Abs(sv.VerticalOffset-sv.ScrollableHeight)<1&&ButtonsVisible(last,sv,kind+"/"+label+"/last"));
            Reach(root,sv,longItem);
            Check($"{kind}/{label} long-name template retains both action buttons",ButtonsVisible(longItem,sv,kind+"/"+label+"/long"));
            sv.ScrollToHome();Layout(root);
            Check($"{kind}/{label} return to top restores initial offset",sv.VerticalOffset<1);
            Reach(root,sv,first);
            Check($"{kind}/{label} returning to first item restores access",ButtonsVisible(first,sv,kind+"/"+label+"/return"));
        }
        root.Width=460;root.Height=450;
        tab.SelectedIndex=normal;Layout(root);
        int defaultCount=((IGrouping<EvaluatableCategory,EvaluatableRegistry.EvaluatableTypeContainer>)tab.Items[normal]).Count();
        var (ds,di)=Content(tab,root,defaultCount);
        Console.WriteLine($"DEFAULT {kind} count={defaultCount} viewport={ds.ViewportHeight:F2} extent={ds.ExtentHeight:F2} scroll={ds.ScrollableHeight:F2}");
        ds.ScrollToEnd();Layout(root);
        Check($"{kind} default category actual scroll and reachable last item",defaultCount>0&&ds.ScrollableHeight>0&&Math.Abs(ds.VerticalOffset-ds.ScrollableHeight)<1&&Inside(Bounds(ItemAt(di,defaultCount-1),Viewport(ds)),Viewport(ds)));
        tab.SelectedIndex=custom;Layout(root);
        var (back,bi)=Content(tab,root,TemplateCount);
        Check($"{kind} switch back to populated templates retains binding and scroll",bi.Items.Count==TemplateCount&&back.ScrollableHeight>0);
        foreach(var key in Global.Configuration.EvaluatableTemplates.Select(x=>x.Key).ToArray())Global.Configuration.EvaluatableTemplates.Remove(key);Layout(root);
        var (empty,ei)=Content(tab,root,0);
        empty.ScrollToHome();Layout(root);
        var emptyStack=(StackPanel)empty.Content;
        Console.WriteLine($"EMPTY {kind} viewport={empty.ViewportHeight:F2} extent={empty.ExtentHeight:F2} instruction={emptyStack.Children[0].RenderSize.Height:F2} scroll={empty.ScrollableHeight:F2}");
        Check($"{kind} empty templates no stale items or scroll extent",ei.Items.Count==0&&empty.VerticalOffset<1&&empty.ExtentHeight<=emptyStack.DesiredSize.Height+1&&ei.ActualHeight<1&&empty.ExtentHeight<100);
        Populate();Layout(root);
        var (filled,fi)=Content(tab,root,TemplateCount);
        Check($"{kind} repopulating same bound collection restores scrolling",fi.Items.Count==TemplateCount&&filled.ScrollableHeight>0);
        hwnd.RootVisual=null;Pump();
    }
}
