using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Threading;
using Pulse.App.Controls;
using Pulse.Core;
using Pulse.Windows.Files;

namespace Pulse.App;
public sealed class AgeConverter : IValueConverter
{
    public object Convert(object v,Type t,object p,CultureInfo c)
    {
        if(v is not DateTimeOffset when) return "Age unavailable";
        var age=DateTimeOffset.Now - when;
        return age.TotalHours<0 ? "Future timestamp" : age.TotalDays>=2 ? $"{(long)age.TotalDays} days old" : $"{(long)age.TotalHours} h old";
    }
    public object ConvertBack(object v,Type t,object p,CultureInfo c)=>Binding.DoNothing;
}
public class SizeConverter : IValueConverter
{
    public object Convert(object v,Type t,object p,CultureInfo c) => Units.Size(v as long?);
    public object ConvertBack(object v,Type t,object p,CultureInfo c)=>Binding.DoNothing;
}

public sealed partial class Shell
{
    readonly ResourceDictionary templates=new() { Source=new Uri("/Pulse;component/Services/FileTemplates.xaml",UriKind.Relative) };
    DataTemplate FileTemplate(bool temporary)=>(DataTemplate)templates[temporary?"TemporaryFile":"StorageFile"];
    ScanResult storageScan=new([],0,State.Unknown,"Select a drive or folder, then scan.");
    readonly ListBox files=new() { SelectionMode=SelectionMode.Multiple,HorizontalContentAlignment=HorizontalAlignment.Stretch };
    readonly TextBlock storageStatus=Text("",13,"Muted"), picked=Text(), location=Text("",13,"Mint"), capacity=Text("",15);
    readonly ProgressBar used=new() { Maximum=1, Height=12, Margin=new Thickness(6,3,6,7) };
    readonly Grid map=new() { Height=155,ClipToBounds=true };
    readonly WrapPanel crumb=Row();
    readonly TextBox find=Input("Search files or .extension","",188);
    readonly ComboBox volumes=new() { Margin=new Thickness(4),MinWidth=100,MaxWidth=180 };
    Button recycle=null!, move=null!, folder=null!, scan=null!, duplicate=null!, cancelScan=null!;
    readonly ComboBox kinds=new() { MinWidth=100,MaxWidth=140,Margin=new Thickness(4) };
    readonly DispatcherTimer debounce=new(){Interval=TimeSpan.FromMilliseconds(200)};
    string? scanRoot,drill,lastComplete;
    long minimum;
    string order="Size";
    bool desc=true,settingList,settingKinds;
    int locationVersion, mapVersion;
    int generation;
    CancellationTokenSource? storageCancel;
    IReadOnlyList<FileEntry>? duplicates;
    readonly HashSet<FileEntry> fileSelection=[];
    FrameworkElement MakeStorage()
    {
        Ui.Name(files,"Storage results"); Ui.Name(kinds,"File type"); Ui.Name(volumes,"Drive");
        Ui.Color(used,Control.ForegroundProperty,"Mint");
        Ui.Color(used,Control.BackgroundProperty,"Border");
        files.Background=Brushes.Transparent;
        Ui.Color(files,Control.ForegroundProperty,"Text");
        files.BorderThickness=new Thickness(0);
        ScrollViewer.SetHorizontalScrollBarVisibility(files,ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(files,VirtualizationMode.Recycling);
        files.ItemTemplate=FileTemplate(false);
        files.SelectionChanged+=(_,e)=>
        {
            if(settingList) return;
            foreach(FileEntry f in e.RemovedItems) fileSelection.Remove(f);
            foreach(FileEntry f in e.AddedItems) fileSelection.Add(f);
            UpdateFiles();
        };
        files.MouseDoubleClick+=(_,_)=>{ if(files.SelectedItem is FileEntry f) OpenLocation(f.Path); };
        volumes.SelectionChanged+=(_,_)=>{ if(volumes.SelectedItem is Volume v && v!=Drive) Drive=v; };
        volumes.DisplayMemberPath="Path";
        scan=Button("Scan",async()=>await ScanStorage(),"PrimaryButton");
        cancelScan=Button("Cancel",()=>
        {
            storageCancel?.Cancel();
            cancelScan.IsEnabled=false;
            storageStatus.Text="Cancelling…";
        });
        duplicate=Button("Find duplicates",async()=>await FindDuplicates());
        folder=Button("Open folder",()=>OpenLocation(fileSelection.First().Path));
        move=Button("Move…",()=>ReviewFiles(fileSelection,false,true));
        recycle=Button("Move to Recycle Bin",()=>ReviewFiles(fileSelection),"DangerButton");
        find.TextChanged+=(_,_)=>{debounce.Stop();debounce.Start();};
        debounce.Tick+=(_,_)=>{debounce.Stop(); Filter();};
        kinds.SelectionChanged+=(_,_)=>{ if(!settingKinds) Filter(); };
        var threshold=Pick(["Any size","> 1 GB","> 10 GB","> 20 GB","> 100 GB"],"Any size","Minimum file size",s=>
        { minimum=s.StartsWith('>')?long.Parse(s.Split(' ')[1])*Units.GB:0; Filter(); });
        async void Folder()
        {
            if(ChooseFolder("Scan a local folder") is not string path) return;
            Drive=Volumes.FirstOrDefault(v=>path.StartsWith(v.Path,StringComparison.OrdinalIgnoreCase));
            ChangeRoot(path);
            await ScanStorage();
        }
        var choose=Button("Folder…",Folder);
        choose.ToolTip="Choose a local folder and start scanning it.";
        var fullDrive=Button("Whole drive",()=>ChangeRoot(Drive?.Path));
        var toolbar=Row(Text("Storage",25),volumes,choose,fullDrive,scan,cancelScan,Button("Temporary files",ShowTemp),capacity);
        toolbar.VerticalAlignment=VerticalAlignment.Center;
        var header=Sides(toolbar,MakeBinButton());
        void Controls()
        {
            choose.IsEnabled=volumes.IsEnabled=fullDrive.IsEnabled=storageCancel==null;
            fullDrive.Visibility=Drive!=null && Drive.Path!=scanRoot ? Visibility.Visible : Visibility.Collapsed;
        }
        refreshRootControls=Controls;
        Controls();
        var search=Row(Text("Largest files",21),Text("Search",13,"Muted"),find,kinds,threshold,duplicate);
        var head=Ui.Grid(Ui.Pixels(34),Ui.Star(1.3),Ui.Star(1.1),Ui.Pixels(115),Ui.Pixels(115));
        var columns=new[]{"Name","Folder","Allocated","Size"};
        var headers=new List<Button>();
        void Headings()
        {
            for(int i=0;i<columns.Length;i++)
            {
                bool active=columns[i]==order;
                headers[i].Content=columns[i]+(active?(desc?"  ↓":"  ↑"):"");
                Ui.Color(headers[i],Control.ForegroundProperty,active?"Mint":"Text");
            }
        }
        foreach(var key in columns)
        {
            var button=Button(key,()=>{desc=order!=key || !desc;order=key; Headings();Filter();});
            button.HorizontalContentAlignment=key is "Name" or "Folder"?HorizontalAlignment.Left:HorizontalAlignment.Right;
            headers.Add(button); Ui.Put(head,button,headers.Count);
        }
        Headings();
        var top=Stack(header,used,location,map,crumb,storageStatus,search,head);
        var bottom=Stack(Ui.Rule(),Row(picked,folder,move,recycle));
        var body=Card(Frame(top,files,bottom));
        body.MinHeight=595;
        body.SizeChanged+=(_,_)=>map.Height=body.ActualWidth<840?75:Math.Clamp(body.ActualHeight*.235,82,180);
        storageStatus.Text=storageScan.Message;
        UpdateFiles();
        var viewport=Scroll(body);
        viewport.IsVisibleChanged+=(_,_)=>{if(viewport.IsVisible)_=RefreshBin();};
        viewport.SizeChanged+=(_,_)=>body.Height=Math.Max(viewport.ActualWidth<720?835:595,viewport.ActualHeight-10);
        DrawMap();
        return viewport;
    }
    Action? refreshRootControls;
    async Task ReadVolumes()
    {
        var all=await Task.Run(volumeProvider ?? WindowsFileSystem.GetVolumes);
        SetVolumes(all);
    }
    internal void SetVolumes(IReadOnlyList<Volume> all)
    {
        Volumes=all;
        var previous=drive;
        var current=all.FirstOrDefault(v=>v.Path==previous?.Path)??all.FirstOrDefault();
        volumes.ItemsSource=all;
        Drive=current;
        volumes.SelectedItem=current;
        capacity.Text=current==null?"Drive unavailable":$"{Units.Size(current.Total-current.Free)} of {Units.Size(current.Total)} used";
        used.Value=current?.Total>0?(double)(current.Total-current.Free)/current.Total:0;
    }
    void ChangeRoot(string? path)
    {
        storageCancel?.Cancel();
        locationVersion++;
        generation++;
        scanRoot=path;lastComplete=null;
        location.Text=path;
        ApplyScan(new([],0,State.Unknown,path==null?"Choose an available local drive or folder.":"Ready to scan. The map shows allocated space and skips inaccessible locations."));
        refreshRootControls?.Invoke();
    }
    async Task ScanStorage()
    {
        if(storageCancel!=null || scanRoot==null) return;
        var root=scanRoot;
        var version=locationVersion;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        storageCancel=cancel;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var summary=Text("Preparing scan…",19,"Mint");
        var preview=Text("Waiting for the first files…",13,"Muted");
        preview.TextWrapping=TextWrapping.NoWrap;
        var activity=new ProgressBar { IsIndeterminate=true, Height=4, Margin=new Thickness(4,0,6,0) };
        Ui.Color(activity, Control.ForegroundProperty, "Mint");
        Ui.Color(activity, Control.BackgroundProperty, "Border");
        var live=Stack(summary,activity,preview);
        live.VerticalAlignment=VerticalAlignment.Center;
        mapVersion++;
        map.Children.Clear();
        crumb.Children.Clear();
        map.Children.Add(live);
        storageStatus.Text="Scan requested. Waiting for any other index operation to finish.";
        var progress=new Progress<ScanProgress>(p=>
        {
            if(storageCancel!=cancel || locationVersion!=version || cancel.IsCancellationRequested) return;
            summary.Text=$"Scanning   ·   {p.Files:N0} files   ·   {Units.Size(p.Bytes)} allocated";
            storageStatus.Text=$"{p.Skipped:N0} skipped  ·  {timer.Elapsed:mm\\:ss} elapsed  ·  Last complete {lastComplete??"none"}";
            if(!p.Largest.IsDefaultOrEmpty)
                preview.Text="Largest so far    "+string.Join("      ",p.Largest.Select(f=>$"{f.Name}  {Units.Size(f.Allocated)}"));
        });
        UpdateFiles();
        try
        {
            var result=await scanner.ScanAsync(Options([new Root(root,Source.Storage)]),progress,cancel.Token);
            if(version!=locationVersion) return;
            if(result.State==State.Cancelled && storageScan.Files.Length>0)
            {
                DrawMap();
                storageStatus.Text="Scan cancelled. Previous results retained.";
            }
            else
            {
                if(result.Complete)
                {
                    var bytes=await Task.Run(()=>FileQuery.Allocated(result.Files));
                    if(version!=locationVersion) return;
                    lastComplete=$"{DateTime.Now:t} · {Units.Size(bytes)} allocated";
                }
                ApplyScan(result);
            }
            storageStatus.Text+=$"  ·  {timer.Elapsed.TotalSeconds:0.0}s  ·  Last complete {lastComplete??"none"}";
            Notify();
        }
        catch(Exception ex)
        {
            if(version!=locationVersion) return;
            DrawMap();
            storageStatus.Text=ex switch
            {
                OperationCanceledException=>"Scan cancelled. Previous results retained.",
                UnauthorizedAccessException=>"Access denied. Choose a readable local folder.",
                IOException=>"Could not read this location. Check the drive and retry.",
                _=>"Scan interrupted. Choose another location or retry."
            };
        }
        finally { storageCancel=null;UpdateFiles(); }
    }
    internal void ApplyScan(ScanResult result)
    {
        duplicates=null;drill=null;
        storageScan=result;
        fileSelection.IntersectWith(result.Files);
        settingKinds=true;
        kinds.ItemsSource=new[]{"All types"}.Concat(result.Files.Select(f=>f.Category).Distinct().Order()).ToArray();
        kinds.SelectedIndex=0;
        settingKinds=false;
        storageStatus.Text=result.State==State.Unknown ? result.Message :
            $"{result.Message}  ·  {result.Files.Length:N0} files  ·  {result.Skipped:N0} skipped";
        DrawMap(); Filter(); UpdateFiles();
    }
    async void DrawMap()
    {
        var version=++mapVersion;
        map.Children.Clear();crumb.Children.Clear();
        var parent=(drill??scanRoot)?.TrimEnd('\\');
        if(parent==null) { map.Children.Add(Text("Choose a local drive or folder to begin.",17,"Muted"));return; }
        if(storageScan.Files.IsEmpty)
        {
            var message=storageScan.State switch
            {
                State.Unknown=>"Map the space used by files and folders",
                State.Cancelled=>"Scan cancelled before any files were found",
                State.Success when storageScan.Skipped==0=>"This location has no files",
                _=>"No readable files found. Check access and exclusions."
            };
            var start=Button(storageScan.State==State.Unknown?"Start scan":"Scan again",async()=>await ScanStorage(),"PrimaryButton");
            start.SetBinding(UIElement.IsEnabledProperty,new Binding("IsEnabled"){Source=scan});
            var welcome=Row(Text(message,16,"Text",true),start);
            welcome.HorizontalAlignment=HorizontalAlignment.Center;
            welcome.VerticalAlignment=VerticalAlignment.Center;
            map.Children.Add(welcome);
            return;
        }
        void Go(string? target){ drill=target; DrawMap();Filter(); }
        crumb.Children.Add(Button("All files",()=>{duplicates=null;Go(null);}));
        if(drill!=null)
        {
            var reviewScope=Button("Review files in this view…",()=>
            {
                if(storageCancel==null && files.Items.Count>0) ReviewFiles(files.Items.Cast<FileEntry>());
                else Info("Wait for a completed scan and choose a nonempty view.");
            });
            crumb.Children.Add(reviewScope);
            var path=scanRoot!.TrimEnd('\\');
            foreach(var part in drill[path.Length..].Split('\\',StringSplitOptions.RemoveEmptyEntries))
            {
                path+="\\"+part;
                string captured=path;
                crumb.Children.Add(Button("› "+part,()=>Go(captured)));
            }
        }
        var entries=storageScan.Files;
        (string Path,long Bytes)[] Aggregate()
        {
            var folders=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
            var counted=new HashSet<string>(StringComparer.Ordinal);
            string prefix=parent+"\\";
            foreach(var f in entries)
            {
                if(!f.Path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) || !counted.Add(f.FileId)
                    || f.Allocated is not > 0) continue;
                var i=f.Path.IndexOf('\\',parent.Length+1);
                var folderName=i<0?"":f.Path[..i];
                folders[folderName]=checked(folders.GetValueOrDefault(folderName)+f.Allocated.Value);
            }
            return folders.OrderByDescending(p=>p.Value).Select(p=>(p.Key,p.Value)).ToArray();
        }
        if(entries.Length>1000) map.Children.Add(Text("Building folder map…",16,"Muted"));
        var children=entries.Length>1000?await Task.Run(Aggregate):Aggregate();
        if(version!=mapVersion)return;
        map.Children.Clear();
        if(children.Length==0) { map.Children.Add(Text("No known allocated bytes in this folder",18,"Muted"));return; }
        var tiles=children.Take(11).ToList();
        if(children.Length>11) tiles.Add(("*",children.Skip(11).Sum(c=>c.Bytes)));
        string[] colors=["Mint","Cpu","Ram"];
        UIElement Split(int lo,int count,double aspect)
        {
            if(count==1)
            {
                var item=tiles[lo];
                var label=item.Path switch { ""=>"Here","*"=>"Other",_=>Path.GetFileName(item.Path) };
                var b=Button(label,()=>{ if(item.Path.Length>1) Go(item.Path); else if(item.Path=="*") Info(string.Join("\n",children.Skip(11).Take(30).Select(x=>x.Path+"   "+Units.Size(x.Bytes)))); else Go(drill); });
                var tileLabel=Ui.Label(label+"\n"+Units.Size(item.Bytes),23,"OnMint",FontWeights.SemiBold);
                b.Content=new Viewbox { StretchDirection=StretchDirection.DownOnly,Child=tileLabel };
                Ui.Color(b,Control.BackgroundProperty,colors[lo%colors.Length]);
                b.Margin=new Thickness(2);b.Padding=new Thickness(10,3,10,3);b.MinHeight=0;b.MinWidth=0;
                b.ToolTip=label+" · "+Units.Size(item.Bytes)+" allocated";
                return b;
            }
            long total=tiles.Skip(lo).Take(count).Sum(x=>x.Bytes), first=0;
            int n=0;
            do { first+=tiles[lo+n++].Bytes; } while(n<count-1 && first<total*.46);
            var fraction=(double)first/total;
            var g=new Grid{ClipToBounds=true};
            for(int i=0;i<2;i++)
            {
                var scale=i==0?fraction:1-fraction;
                var part=Split(i==0?lo:lo+n,i==0?n:count-n,aspect>=1?aspect*scale:aspect/scale);
                if(aspect>=1) {g.ColumnDefinitions.Add(new ColumnDefinition{Width=Ui.Star(scale)});Grid.SetColumn(part,i);}
                else {g.RowDefinitions.Add(new RowDefinition{Height=Ui.Star(scale)});Grid.SetRow(part,i);}
                g.Children.Add(part);
            }
            return g;
        }
        map.Children.Add(Split(0,tiles.Count,4));
    }
    async void Filter()
    {
        var version=++generation;
        var subset=duplicates??(IReadOnlyList<FileEntry>)storageScan.Files;
        var category=kinds.SelectedIndex>0?kinds.SelectedItem as string:null;
        var term=find.Text;
        var key=order; var down=desc; var prefix=drill;var min=minimum;
        FileEntry[] Query()=>FileQuery.Filter(subset,term,prefix,category,min,
            f=>key switch { "Allocated"=>f.Allocated??-1,"Folder"=>f.Folder,"Name"=>f.Name,_=>f.Length },down);
        var result=subset.Count>1000?await Task.Run(Query):Query();
        if(version!=generation) return;
        settingList=true;
        fileSelection.IntersectWith(result);
        files.ItemsSource=result;
        foreach(var f in result.Where(fileSelection.Contains)) files.SelectedItems.Add(f);
        settingList=false;
        UpdateFiles();
    }
    void UpdateFiles()
    {
        var eligible=fileSelection.Where(f=>f.Eligible).ToList();
        bool idle=storageCancel==null;
        picked.Text=fileSelection.Count==1 && eligible.Count==0?fileSelection.First().Refusal:
            $"{fileSelection.Count:N0} selected  ·  {Units.Size(eligible.Sum(f=>f.Length))} eligible";
        Enabled(scan,idle && scanRoot!=null,"Choose a drive or wait for the active scan.");
        scan.Content=idle ? storageScan.State==State.Unknown?"Scan":"Rescan" : "Working…";
        Ui.Name(scan,scan.Content.ToString()!);
        refreshRootControls?.Invoke();
        Enabled(cancelScan,!idle,"No active scan.");
        Enabled(duplicate,idle && storageScan.Files.Length>1,"Scan at least two files first.");
        Enabled(recycle,idle && eligible.Count>0,"Select eligible local files.");
        Enabled(move,idle && eligible.Count==1 && fileSelection.Count==1,"Select one eligible file. Same volume only.");
        Enabled(folder,fileSelection.Count==1,"Select one file.");
    }
    async Task FindDuplicates()
    {
        if(storageCancel!=null)return;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        storageCancel=cancel; UpdateFiles();storageStatus.Text="Comparing equal-size files byte by byte…";
        try
        {
            var result=await scanner.DuplicatesAsync(storageScan.Files,cancel.Token);
            if(cancel.IsCancellationRequested)return;
            duplicates=result.SelectMany(g=>g).ToArray();drill=null;DrawMap();Filter();
            storageStatus.Text=$"{result.Count} matching groups · {duplicates.Count} files · All files resets the view";
        }
        catch(OperationCanceledException) {storageStatus.Text="Comparison cancelled.";}
        finally{storageCancel=null;UpdateFiles();}
    }
}



