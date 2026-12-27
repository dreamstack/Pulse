using Pulse.App.Controls;
using Pulse.Core;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Immutable;

namespace Pulse.App;

public sealed partial class Shell
{
    readonly TempState temp=new();
    bool fileBusy;
    CancellationTokenSource? actionToken;
    IEnumerable<Root> TempRoots()
    {
        yield return new(Path.GetTempPath(),Source.UserTemp);
        yield return new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"Temp"),Source.WindowsTemp);
        foreach(var source in settings.Sources) yield return source;
    }
    ScanOptions Options(IEnumerable<Root> roots,bool cleanup=false)
    {
        IEnumerable<string> managed=settings.ModelRoots.Values;
        if(!cleanup) managed=managed.Concat(TempRoots().Select(r=>r.Path));
        return new([..roots],TimeSpan.FromHours(settings.AgeHours),[..settings.Exclusions],[..managed]);
    }
    async void ReviewFiles(IEnumerable<FileEntry> selection,bool cleanup=false,bool move=false)
    {
        if (fileBusy) return;
        var original=selection.ToArray();
        var plan=new Review(original);
        if (plan.Files.IsEmpty) { Info("No eligible files selected."); return; }
        var destination=move ? ChooseFolder("Choose an existing folder on the same volume") : "Recycle Bin";
        if(destination==null || (move && plan.Files.Length!=1)) return;
        var options=Options(cleanup?TempRoots():[new Root(scanRoot!,Source.Storage)],cleanup);
        var dialog=Dialog("Review files");
        var items=new ListBox { ItemsSource=plan.Files.Select(f=>$"{Units.Size(f.Length)}   {f.Path}").ToArray() };
        var submit=Button(move?"Move file":"Move to Recycle Bin",()=>dialog.DialogResult=true,"DangerButton");
        var summary=$"{plan.Files.Length:N0} files  ·  {Units.Size(plan.Files.Sum(f=>f.Length))}  ·  {original.Length-plan.Files.Length} excluded";
        dialog.Content=Card(Frame(Stack(Text(summary,20),Text("Destination  ·  "+destination,16),
            Text(move?"An existing file will never be replaced.":"NTFS only. Each file passes through a private .Pulse-review- folder next to the original. Restore from the Bin into that folder and move back manually. Recycling may leave disk space unchanged.",13,"Muted")),
            items,Row(Button("Cancel",dialog.Close),submit)));
        fileBusy=true;
        try
        {
            if(dialog.ShowDialog()!=true || !plan.TrySubmit()) return;
            using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            actionToken=cancel;
            var progress=Dialog("File operation",490,300);
            progress.Content=Card(Stack(Text("Rechecking reviewed identities…",18),
                Text("Cancel leaves remaining files in place."),Button("Cancel remaining",cancel.Cancel)));
            progress.Closing+=(_,_)=>cancel.Cancel();
            progress.Show();
            IReadOnlyList<FileOutcome> results;
            try
            {
                results=move ? [new(plan.Files[0],await actions.MoveAsync(plan.Files[0],destination,options,cancel.Token))]
                    : await actions.RecycleAsync(plan.Files,options,cancel.Token);
            }
            finally { progress.Close(); actionToken=null; }
            var done=results.Where(o=>o.Result.Ok).ToArray();
            if(!move)_=RefreshBin();
            var report=Dialog("File operation results");
            report.Content=Card(Frame(Stack(Text($"Moved {done.Length:N0} of {plan.Files.Length:N0}  ·  {Units.Size(done.Sum(f=>f.File.Length))}",22),
                Text(string.Join("    ",results.GroupBy(o=>o.Result.State).Select(g=>$"{g.Key} {g.Count()}")))),
                new ListBox{ItemsSource=results.Select(o=>$"{o.Result.Message}   {o.File.Path}").ToList()},Button("Done",report.Close)));
            report.ShowDialog();
            await ReadVolumes();
            if(cleanup) await ScanTemp(); else await ScanStorage();
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OperationCanceledException or System.Runtime.InteropServices.COMException)
        { Info("Operation interrupted. The outcome may be incomplete. Rescan before taking further action."); }
        finally { actionToken=null; fileBusy=false; }
    }
    readonly StackPanel groups=Stack();
    readonly TextBlock tempTotal=Text("",42), excess=Text("",17,"WarningText",true), selected=Text("",20),
        tempStatus=Text("",13,"Muted"), breakdown=Text("",13,"Muted");
    TextBox limit=null!;
    CheckBox alertToggle=null!;
    Button review=null!;
    CancellationTokenSource? tempCancel;
    FrameworkElement MakeTemp()
    {
        limit=Input("Threshold in decimal GB",settings.TempGB.ToString(),76);
        limit.FontSize=18; limit.TextAlignment=TextAlignment.Center;
        limit.LostFocus+=(_,_)=>EditLimit();
        limit.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter) EditLimit();};
        alertToggle=Check("Alerts",settings.Alerts,value=>{ settings.Alerts=value; ThresholdChanged(); });
        review=Button("Review & delete",()=>ReviewFiles(temp.Selection,true),"DangerButton");
        review.FontSize=17; review.Padding=new Thickness(20,11,20,11);
        var close=Ui.IconButton("Close temporary files",Ui.Close,()=>Main.SetTempOpen(false));
        var title=Sides(Text("Temporary files",29),Row(Button("Rescan",async()=>await ScanTemp()),Button("Cancel scan",()=>tempCancel?.Cancel()),close));
        var controls=Row(Text("Alert above",18),Button("−",()=>EditLimit(-1)),limit,Text("GB",16),Button("+",()=>EditLimit(1)),alertToggle);
        var body=Stack(title,Row(tempTotal,excess),controls,tempStatus,Ui.Rule(),Text("Select files to remove",20),groups);
        tempTotal.Margin=new Thickness(4,14,18,12);
        var bottom=Stack(Ui.Rule(),breakdown,Sides(selected,review));
        var panel=Frame(new Border(),Scroll(body),bottom);
        panel.Margin=new Thickness(14);
        return panel;
    }
    void EditLimit(int delta=0)
    {
        if(int.TryParse(limit.Text,out var n) && n is >=1 and <=10000)
        { settings.TempGB=Math.Clamp(n+delta,1,10000); ThresholdChanged(); }
        else tempStatus.Text="Enter a whole number from 1 to 10,000 GB.";
        limit.Text=settings.TempGB.ToString();
    }
    void ThresholdChanged()
    {
        Save(); RenderTemp(); Notify();
    }
    void RenderTemp()
    {
        tempTotal.Text=(temp.Scan.Complete?"":"≥ ")+Units.Size(temp.Tracked);
        excess.Text=temp.Excess(settings)>0 ? Units.Size(temp.Excess(settings))+" over limit" : TempWarning!=null?"Stale · last scan incomplete":"";
        alertToggle.IsChecked=settings.Alerts;
        limit.Text=settings.TempGB.ToString();
        tempStatus.Text=$"{temp.Scan.Message}  ·  {temp.Scan.Skipped:N0} skipped  ·  minimum age {settings.AgeHours} h";
        groups.Children.Clear();
        foreach(var group in temp.Scan.Files.GroupBy(f=>f.Category).OrderBy(g=>g.All(f=>!f.Eligible)).ThenByDescending(g=>g.Sum(f=>f.Length)))
        {
            var files=group.ToArray();
            var eligible=files.Where(f=>f.Eligible).ToArray();
            var children=Stack();
            var expand=new Expander { Content=children,Margin=new Thickness(2,8,0,8) };
            Ui.Color(expand,Control.ForegroundProperty,"Text");
            var label=group.Key+"  ·  "+files.Length.ToString("N0");
            var check=Check(label,eligible.Length>0 && eligible.All(temp.Selection.Contains),on=>
            {
                foreach(var f in eligible) { if(on) temp.Selection.Add(f); else temp.Selection.Remove(f); }
                if(expand.IsExpanded) { expand.IsExpanded=false; expand.IsExpanded=true; }
                UpdateSelection();
            });
            check.FontSize=16;
            Ui.Name(check,label);
            Enabled(check,eligible.Length>0,"Skipped · no eligible files");
            check.ToolTip=string.Join("\n",files.Select(f=>f.Root.Path).Distinct(StringComparer.OrdinalIgnoreCase))+
                (eligible.Length==0?"\nNo eligible files. Expand for details.":"");
            expand.Header=check;
            expand.Expanded+=(_,_) =>
            {
                children.Children.Clear();
                var list=new ListBox { MaxHeight=200, ItemsSource=files, SelectionMode=SelectionMode.Multiple };
                Ui.Color(list,Control.BackgroundProperty,"Background");
                Ui.Color(list,Control.ForegroundProperty,"Text");
                ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
                list.ItemTemplate=FileTemplate(true);
                foreach(var f in eligible.Where(temp.Selection.Contains)) list.SelectedItems.Add(f);
                list.SelectionChanged+=(_,e)=>
                {
                    foreach(FileEntry f in e.RemovedItems) temp.Selection.Remove(f);
                    foreach(FileEntry f in e.AddedItems)
                        if(f.Eligible) temp.Selection.Add(f); else list.SelectedItems.Remove(f);
                    check.IsChecked=eligible.Length>0 && eligible.All(temp.Selection.Contains);
                    UpdateSelection();
                };
                children.Children.Add(list);
            };
            groups.Children.Add(Sides(expand,Text((eligible.Length==0?"Skipped   ":"")+Units.Size(files.Sum(f=>f.Length)),16)));
            groups.Children.Add(Ui.Rule());
        }
        UpdateSelection();
    }
    void UpdateSelection()
    {
        selected.Text=Units.Size(temp.Selected)+" selected";
        breakdown.Text=$"{Units.Size(temp.Eligible)} eligible   ·   {Units.Size(temp.Tracked-temp.Eligible)} unavailable   ·   {temp.Selection.Count:N0} selected";
        Enabled(review,temp.Selection.Count>0 && tempCancel==null,"Select eligible files after the scan.");
    }
    async Task ScanTemp()
    {
        if(tempCancel!=null) return;
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        tempCancel=cancel;
        lastTemp=DateTimeOffset.Now;
        temp.Selection.Clear(); UpdateSelection();
        tempStatus.Text="Scanning configured temporary folders…";
        var progress=new Progress<ScanProgress>(p=>{if(tempCancel==cancel) tempStatus.Text=$"Checking {p.Files:N0} files  ·  {p.Skipped:N0} skipped";});
        var warning=TempWarning;
        try { temp.Update(await scanner.ScanAsync(Options(TempRoots(),true),progress,cancel.Token)); }
        catch { temp.Update(new([],0,State.Failed,"Scan failed. Previous warning retained.")); }
        finally { tempCancel=null; }
        if(warning==null && TempWarning!=null && tray?.Visible==true) tray.ShowBalloonTip(4000,"Pulse",TempWarning,System.Windows.Forms.ToolTipIcon.Warning);
        RenderTemp(); Notify();
    }
}




