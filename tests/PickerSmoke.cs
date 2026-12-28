using System.Collections.Immutable;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Pulse.App.Controls;
using Pulse.Core;

internal static class PickerSmoke
{
    public static int Run()
    {
        try
        {
            var app=new Application();
            Pulse.App.Views.Dashboard.InstallTheme();
            Environment.SetEnvironmentVariable("LOCALAPPDATA",Directory.CreateTempSubdirectory().FullName);
            var cards=new[]{"NVIDIA GeForce RTX 3080","NVIDIA RTX PRO 6000 Blackwell Workstation Edition","AMD Radeon(TM) Graphics"}
                .Select((name,i)=>new Adapter("d"+i,name,48L<<30,12L<<30,54,55,100,"demo",i==2?"amd":"nvidia:"+Guid.NewGuid())).ToImmutableArray();
            var frame=new Snapshot(DateTimeOffset.UtcNow,0,0,0,cards,
                [new ProcessReading(new(123,1,1,"demo.exe",""),"Example",0,0,0,0,ImmutableDictionary<string,Usage>.Empty.Add("d1",new(12L<<30,54,0,"Compute")))],"",State.Success);
            var panel=new GpuPanel(()=>(frame,false));panel.Update(frame,false);
            var root=new StackPanel{Width=1120,Margin=new Thickness(14)};
            root.Children.Add(Ui.Card(panel));
            var table=new GpuProcesses();table.Update(frame,cards[1],false);
            root.Children.Add(Ui.Card(table));
            void Pump()=>app.Dispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var w=new Window{Content=new Viewbox{Child=root,Stretch=Stretch.Uniform},Width=940,Height=310,Background=(Brush)app.FindResource("Pulse.Background"),WindowStyle=WindowStyle.None};
            w.Show();w.UpdateLayout();Pump();
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var button=(Button)typeof(GpuPanel).GetField("ai",flags)!.GetValue(panel)!;
            typeof(GpuPanel).GetMethod("Pick",flags)!.Invoke(panel,[null,true,button]);
            var menu=(ContextMenu)typeof(GpuPanel).GetField("testMenu",flags)!.GetValue(panel)!;
            Pump();menu.UpdateLayout();
            if(menu.Items.Count!=7 || ((MenuItem)menu.Items[5]).IsEnabled)throw new Exception("Eligibility");
            foreach(int i in new[]{3,4})
                typeof(MenuItem).GetMethod("OnClick",flags)!.Invoke(menu.Items[i],null);
            Pump();menu.UpdateLayout();
            if(!Equals(button.Content,"2 GPUs selected"))throw new Exception("Draft selection not visible");
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())
            {
                dc.DrawRectangle(w.Background,null,new Rect(0,0,1150,430));
                dc.DrawRectangle(new VisualBrush(root){ViewboxUnits=System.Windows.Media.BrushMappingMode.Absolute,Viewbox=new Rect(0,0,root.ActualWidth,root.ActualHeight)},null,new Rect(12,12,root.ActualWidth,root.ActualHeight));
                var pt=button.TranslatePoint(new Point(0,button.ActualHeight+4),root);
                dc.DrawRectangle(new VisualBrush(menu),null,new Rect(pt.X+12,pt.Y+12,menu.ActualWidth,menu.ActualHeight));
            }
            var bmp=new RenderTargetBitmap(1150,430,96,96,PixelFormats.Pbgra32);bmp.Render(visual);
            var enc=new JpegBitmapEncoder{QualityLevel=88};enc.Frames.Add(BitmapFrame.Create(bmp));
            using(var file=File.Create("picker.jpg"))enc.Save(file);
            menu.IsOpen=false;Pump();
            var saved=System.Text.Json.JsonSerializer.Deserialize<GpuRules>(File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("LOCALAPPDATA")!,"Pulse","gpu-routing-v2.json")))!;
            if(saved.Ai.Keys.Length!=2)throw new Exception("Saved rule missing");
            if(!Equals(button.Content,"2 GPUs selected"))throw new Exception("Multi select: "+button.Content);
            w.Close();
            return 0;
        }
        catch(Exception ex){File.WriteAllText("picker-error.txt",ex.ToString());return 1;}
    }
}