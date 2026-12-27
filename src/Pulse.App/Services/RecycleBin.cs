using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Pulse.App.Controls;
using Pulse.Core;

namespace Pulse.App;

public sealed partial class Shell
{
    private readonly BinPreferences binPreferences=new(profile);
    private readonly Image binPicture=new(){Width=31,Height=31,Margin=new Thickness(0,0,9,0)};
    private readonly TextBlock binAmount=Ui.Label("Checking…",17,"Mint",FontWeights.SemiBold);
    private readonly TextBlock binDetail=Ui.Label("All drives",11.5,"Muted");
    private readonly TextBlock binSchedule=Text("",13,"Muted");
    private readonly TextBlock binState=Text("",14,"Mint",true);
    private BinRetention? binRule;
    private bool binPaused;
    private CancellationTokenSource? binCancellation;
    private Button binButton=null!;
    private bool binLoading,binAgain;
    private DateTimeOffset nextBinCheck=DateTimeOffset.UtcNow.AddMinutes(1);

    private Button MakeBinButton()
    {
        binButton=Ui.Button("Recycle Bin",()=>
        {
            if(recycleBin==null)return;
            var status=recycleBin.Open();
            if(!status.Ok)Info(status.Message);
        });
        binButton.Margin=new Thickness(6,0,4,7);
        binButton.Padding=new Thickness(11,6,11,6);
        binButton.VerticalAlignment=VerticalAlignment.Center;
        AutomationProperties.SetAutomationId(binButton,"OpenRecycleBin");
        AutomationProperties.SetAutomationId(binAmount,"RecycleBinSize");
        AutomationProperties.SetAutomationId(binDetail,"RecycleBinCount");
        binPicture.Source=BinIcon.Get(false);
        var content=Ui.Grid(Ui.Auto,Ui.Auto,Ui.Auto,Ui.Auto,Ui.Auto);
        var text=Stack(Ui.Label("Recycle Bin",14,"Text",FontWeights.SemiBold),binDetail);
        var line=new Border{Width=1,Height=26,Margin=new Thickness(13,0,13,0)};
        Ui.Color(line,Border.BackgroundProperty,"Border");
        Ui.Put(content,binPicture); Ui.Put(content,text,1); Ui.Put(content,line,2); Ui.Put(content,binAmount,3);
        var open=Ui.Icon(Ui.Expand,10,10,"Muted");
        open.Margin=new Thickness(11,0,0,0);
        Ui.Put(content,open,4);
        binButton.Content=content;
        Enabled(binButton,recycleBin!=null,"Windows Recycle Bin is unavailable.");
        if(recycleBin==null)ShowBin(null);
        return binButton;
    }

    private void ShowBin(BinTotals? value)
    {
        var available=value is {Bytes:>=0,Items:>=0};
        binPicture.Source=BinIcon.Get(value?.Items>0);
        binAmount.Text=available ? Units.Size(value!.Bytes) : "Unavailable";
        binDetail.Text=available ? (value!.Items==1 ? "1 item" : $"{value.Items:N0} items")+" · All drives" : "All drives";
        var hint=available ? $"{value!.Bytes:N0} bytes · {binDetail.Text}" : "Windows could not report the current size.";
        AutomationProperties.SetHelpText(binButton,hint);
        binButton.ToolTip=recycleBin!=null ? "Open Windows Recycle Bin\n"+hint : "Windows Recycle Bin is unavailable.";
    }

    internal async Task RefreshBin()
    {
        if(recycleBin==null || exiting)return;
        if(binLoading){binAgain=true;return;}
        binLoading=true;
        try
        {
            do
            {
                binAgain=false;
                BinTotals? data;
                try { data=await recycleBin.ReadAsync(); }
                catch(Exception){ data=null; }
                if(!exiting)ShowBin(data);
            } while(binAgain && !exiting);
        }
        finally{binLoading=false;}
    }

    private FrameworkElement MakeBinSettings()
    {
        binRule=binPreferences.Read(DateTimeOffset.UtcNow);
        binPaused=profile.Recovered && binRule!=null;
        var days=Input("Recycle Bin retention days",(binRule?.Days??30).ToString(),78);
        var existing=Check("Include files already in the Recycle Bin",binRule?.IncludeExisting==true,_=>{});
        var apply=Button("Enable timer…",()=>{},"PrimaryButton");
        var off=Button("Turn off timer",()=>{});
        var icon=new Image{Source=BinIcon.Get(false),Width=26,Height=26,Margin=new Thickness(4,0,4,0)};
        var validation=Text("",13,"WarningText");
        AutomationProperties.SetAutomationId(apply,"ApplyBinTimer");
        AutomationProperties.SetAutomationId(off,"DisableBinTimer");
        AutomationProperties.SetAutomationId(binState,"BinTimerState");
        AutomationProperties.SetAutomationId(days,"BinTimerDays");
        void UpdateState()
        {
            binState.Text=binRule==null ? "Off" : binPaused ? "Paused" : $"On · {binRule.Days} {(binRule.Days==1?"day":"days")}";
            off.Visibility=binRule==null?Visibility.Collapsed:Visibility.Visible;
            apply.Content=binRule==null?"Enable timer…":"Save changes…";
            Ui.Name(apply,(string)apply.Content);
            binSchedule.Text=binPaused ? "Preferences could not be read. Save your choice again or turn the timer off before restarting Pulse." :
                binRule==null ? "No automatic deletion by Pulse." :
                "First check in about a minute, then hourly while Pulse is running.";
            Validate();
        }
        bool Validate()
        {
            var valid=int.TryParse(days.Text,out int n) && n is >=1 and <=BinRetention.MaximumDays;
            validation.Text=valid?"":"Enter a whole number from 1 to 3,650 days.";
            validation.Visibility=valid?Visibility.Collapsed:Visibility.Visible;
            Enabled(apply,valid && recycleBin!=null,recycleBin==null?"Windows Recycle Bin unavailable.":validation.Text);
            return valid;
        }
        void Apply(bool disable)
        {
            BinRetention? proposed=null;
            if(!disable)
            {
                if(!Validate() || recycleBin==null)return;
                int count=int.Parse(days.Text);
                bool include=existing.IsChecked==true;
                var scope=include ? "Files already in the Bin are included. Old files may be permanently deleted at the first check." :
                    "Only files recycled after this timer was first enabled are included.";
                if(!Confirm("Confirm permanent deletion",
                    $"Permanently delete individual files after {count} full {(count==1?"day":"days")} in your Recycle Bin on all local fixed drives?\n\n{scope}\n\nPulse checks hourly while running. There is no further prompt or undo. Folders and files that cannot be verified are skipped."))return;
                proposed=new(count,binRule?.EnabledUtc??DateTimeOffset.UtcNow,include);
            }
            if(!SaveBinRule(proposed))
            {
                Info("Pulse could not save the timer. The previous setting is still in effect.");
                return;
            }
            if(disable)existing.IsChecked=false;
            UpdateState();
        }
        apply.Click+=(_,_)=>Apply(false);
        off.Click+=(_,_)=>Apply(true);
        days.TextChanged+=(_,_)=>Validate();
        UpdateState();
        return Card(Stack(Row(icon,Text("Recycle Bin",19),binState),
            Text("Permanently delete individual files after they’ve been in the Bin for the number of days you choose. This cannot be undone.",13,"Muted"),
            Row(Text("Keep files for"),days,Text("days"),apply,off),validation,existing,
            Text("Applies to local fixed drives. Folders and unverified items stay in the Bin. Windows Storage Sense may remove items earlier.",13,"Muted"),binSchedule));
    }

    internal bool SaveBinRule(BinRetention? rule)
    {
        var now=DateTimeOffset.UtcNow;
        if(!binPreferences.Write(rule,now))return false;
        binCancellation?.Cancel();
        binRule=rule;
        binPaused=false;
        nextBinCheck=now.AddMinutes(1);
        return true;
    }

    internal async Task CheckBinTimer(DateTimeOffset now)
    {
        if(exiting || fileBusy || binPaused || binCancellation!=null || recycleBin==null || binRule is not { } rule ||
            now<nextBinCheck || !rule.Valid(now))return;
        nextBinCheck=now.AddHours(1);
        // Recheck persisted consent before each run. A missing or unreadable preference disables work.
        if(binPreferences.Read(now)!=rule)
        {
            binPaused=true;
            binState.Text="Paused";
            binSchedule.Text="Timer paused. Save the retention setting again to resume.";
            return;
        }
        using var cancel=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        binCancellation=cancel;
        try
        {
            binSchedule.Text="Checking Recycle Bin…";
            var result=await recycleBin.ExpireAsync(rule,cancel.Token);
            if(exiting || cancel.IsCancellationRequested)return;
            binSchedule.Text=$"{(result.Complete?"Last check":"Incomplete check")} · {DateTime.Now:g} · {result.Removed:N0} removed · {result.Skipped:N0} skipped";
            await RefreshBin();
            if(result.Removed>0)await ReadVolumes();
        }
        catch(Exception)
        {
            if(!exiting && !cancel.IsCancellationRequested)binSchedule.Text="Recycle Bin check unavailable. Pulse will retry in an hour.";
        }
        finally{binCancellation=null;}
    }
}
