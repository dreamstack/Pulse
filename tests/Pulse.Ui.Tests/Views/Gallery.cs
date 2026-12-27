using System.Windows.Controls;
using Pulse.App;
using Pulse.App.Controls;
using Pulse.App.Views;
using Pulse.Core;

namespace Pulse.Ui.Tests;

public static partial class UiChecks
{
    // Render just Pulse visuals. No desktop pixels or personal profile data.
    public static async Task<int> CaptureGallery()
    {
        try
        {
            profile=new Profile(Path.Combine(Output,"gallery-profile"));
            shell=new Shell(new Settings(),profile,fake,fake,fake,fake,fake,
                ()=>[new(@"D:\","Studio",2000*Units.GB,600*Units.GB)],fake,chat);
            shell.CreateWindows();
            shell.SetVolumes([new(@"D:\","Studio",2000*Units.GB,600*Units.GB)]);
            Fill();
            shell.ApplyTemp(new([],0,State.Success,""));
            await Task.Delay(350);
            await ResizeAndCheck(1280,720);
            shell.Main.Navigate("GPU");
            await ResizeAndCheck(1280,960);
            await Idle();
            Click(Main,"Adapter_adapter-A");
            await Capture(Main,"gpu");
            await ResizeAndCheck(1280,720);
            shell.Main.Navigate("AI models");
            await Idle();
            var now=DateTimeOffset.Now;
            shell.ApplyModels(new([
                new("studio-llm:32b","Ollama",true,null,24L<<30,null,now),
                new("code-assistant:14b","Ollama",true,null,10L<<30,null,now),
                new("vision:4b","Ollama",true,null,4L<<30,null,now)
            ],new(State.Success,"Running locally")));
            await Idle();
            var list=All<ListView>(Main).First(x=>x.IsVisible && x.Items.Count==3);
            list.SelectedIndex=0;
            await Capture(Main,"models");
            var row=(ListViewItem)list.ItemContainerGenerator.ContainerFromIndex(0);
            if(row.Template.FindName("Row",row) is not Border selected || selected.Background!=row.FindResource("Pulse.Selected"))
                throw new InvalidOperationException("Model selection must use the active palette.");
            foreach(var name in new[]{"Frost","Citrus","Amber","Coral","Rose","Orchid","Iris","Sky","Lagoon","Mint"})
            {
                shell.Main.Navigate("Settings");
                await Idle();
                Click(Main,name+" palette");
                await Idle();
                if(name=="Mint")await Capture(Main,"settings");
                shell.Main.Navigate("Overview");
                shell.Accept(Body());
                await Task.Delay(110);
                await Capture(Main,"theme-"+name.ToLowerInvariant());
            }
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{shell?.Dispose();}
    }
}
