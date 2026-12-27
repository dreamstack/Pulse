using System.Windows;
using System.Windows.Controls;
using Pulse.App.Controls;
using Pulse.Core;
using Pulse.Integrations;
namespace Pulse.App;

public sealed partial class Shell
{
    readonly TextBlock provider=Text("",14,"Muted"), libraryStatus=Text("",14,"Muted");
    readonly ListView modelList=new();
    readonly RuntimePanel liveRuntimes=new();
    List<Model> catalog=[];
    string source="All sources", status="All states";
    Button unload=null!,openModel=null!;
    CancellationTokenSource? catalogCancel;
    bool modelBusy;
    FrameworkElement MakeModels()
    {
        var header=Stack(Text("AI models",26),liveRuntimes,Row(
            Pick(["All sources","Ollama","Hugging Face","ComfyUI"],source,"Provider",v=>{source=v;ShowModels();}),
            Pick(["All states","Running","Installed files"],status,"State",v=>{status=v;ShowModels();}),
            Button("Refresh running",async()=>await RefreshModels()),Button("Scan libraries",async()=>await ScanLibraries()),
            Button("Cancel scan",()=>catalogCancel?.Cancel()),Button("Manage folders",()=>Main.Navigate("Settings"))),
            provider,libraryStatus,Text("The list below shows Ollama sessions and installed files. Unload is available only for Ollama.",13,"Muted"));
        var table=new GridView();
        foreach(var (title,key,width) in new[]{("Model","Name",280),("Source","Source",125),("State","Status",112),("File type","Type",108),
            ("Size","Size",100),("VRAM","Vram",105),("Checked","When",105)})
            table.Columns.Add(new GridViewColumn{ Header=title, DisplayMemberBinding=new System.Windows.Data.Binding(key),Width=width });
        modelList.View=table;
        modelList.SetResourceReference(ItemsControl.ItemContainerStyleProperty,"ModelItem");
        modelList.SelectionChanged+=(_,_)=>ModelActions();
        unload=Button("Unload model",()=>{if(modelList.SelectedItem is ModelRow row) Unload(row.Item);},"PrimaryButton");
        openModel=Button("Show in folder",()=>{if(modelList.SelectedItem is ModelRow row) OpenLocation(row.Item.Path!);});
        ShowModels();
        var scroll=Scroll(header);
        scroll.MaxHeight=365;
        return Card(Frame(scroll,modelList,Row(openModel,unload)));
    }
    record ModelRow(Model Item)
    {
        public string Name=>Item.Name;
        public string Source=>Item.Source;
        public string Status=>Item.Running?"Running":"On disk";
        public string Type=>Item.Running?"—":Path.GetExtension(Item.Path) is {Length:>0} ext ? ext : "Blob";
        public string Size=>Units.Size(Item.Bytes);
        public string Vram=>Item.Vram is long bytes?$"{bytes/1073741824d:0.##} GiB":"—";
        public string When=>Item.Updated.LocalDateTime.ToString("T");
    }
    void ModelActions()
    {
        var row=modelList.SelectedItem as ModelRow;
        Enabled(unload,!modelBusy && row?.Item.Running==true && Running.Status.Ok,"Select a running local model when Ollama is available.");
        Enabled(openModel,row?.Item.Path!=null,"Select an installed file.");
    }
    void ShowModels()
    {
        var selected=(modelList.SelectedItem as ModelRow)?.Item;
        var rows=Running.Items.Concat(catalog).Where(m=>(source=="All sources" || source==m.Source)
            && (status=="All states" || (status=="Running")==m.Running)).Select(m=>new ModelRow(m))
            .OrderByDescending(r=>r.Item.Running).ThenBy(r=>r.Source).ThenBy(r=>r.Type).ThenByDescending(r=>r.Item.Bytes).ToArray();
        modelList.ItemsSource=rows;
        if(selected!=null) modelList.SelectedItem=rows.FirstOrDefault(r=>r.Name==selected.Name && r.Item.Path==selected.Path);
        provider.Text="Ollama · "+Running.Status.Message;
        if(settings.ModelRoots.Count==0) libraryStatus.Text="No libraries enabled. Add local folders in Settings.";
        ModelActions();
    }
    async Task RefreshModels()
    {
        if(modelBusy) return;
        modelBusy=true;
        try
        {
            Running=await models.ListAsync(lifetime.Token);
            if(modelState!=Running.Status.State) {modelState=Running.Status.State;Log("ollama",modelState.Value);}
        }
        finally {modelBusy=false;ShowModels();Notify();}
    }
    public async void Unload(Model model)
    {
        if(modelBusy || !model.Running || !Confirm("Unload model",$"Unload {model.Name}? This can interrupt active work. Weights stay on disk.")) return;
        modelBusy=true;ModelActions();
        try { var result=await models.UnloadAsync(model.Name,lifetime.Token);Info(result.Message); }
        finally { modelBusy=false; await RefreshModels(); }
    }
    async Task ScanLibraries()
    {
        if(catalogCancel!=null) return;
        if(settings.ModelRoots.Count==0) { Main.Navigate("Settings");return; }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        catalogCancel=cancel;
        var found=new List<Model>();
        bool partial=false;
        try
        {
            foreach(var (name,path) in settings.ModelRoots.ToArray())
            {
                libraryStatus.Text=$"Scanning {name}…";
                var scan=await scanner.ScanAsync(Options([new(path,Source.Model)]),null,cancel.Token);
                if(cancel.IsCancellationRequested) { libraryStatus.Text="Library scan cancelled.";return; }
                partial|=!scan.Complete;
                found.AddRange(await Task.Run(()=>Catalog.Identify(scan.Files,name,DateTimeOffset.Now).ToList()));
            }
            catalog=found;
            libraryStatus.Text=$"{(partial?"Partial scan · ":"")}{found.Count:N0} local files · {Units.Size(found.Sum(m=>m.Bytes??0))}";
            ShowModels();
        }
        finally {catalogCancel=null;}
    }
}
