using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pulse.App.Controls;
using Pulse.Core;
using Pulse.Integrations;

namespace Pulse.App.Views;

internal sealed class AssistantPanel : Border, IDisposable
{
    internal const string Spark="M 9,1 L 11,7 L 17,9 L 11,11 L 9,17 L 7,11 L 1,9 L 7,7 Z M 17,1 L 17,5 M 15,3 L 19,3";
    readonly IShell shell;
    readonly IAssistant client;
    readonly ComboBox targets=new(){MinWidth=0,HorizontalAlignment=HorizontalAlignment.Stretch};
    readonly StackPanel dialog=new();
    readonly ScrollViewer stream;
    readonly TextBlock state=Note("");
    readonly TextBlock hint=Note("");
    readonly TextBox input=Editor("Ask a question",2000);
    readonly TextBox preview=Editor("Diagnostic snapshot",8000);
    readonly Button send,attach,reset,refresh;
    readonly Grid review=new();
    readonly Grid content=new();
    readonly List<Exchange> history=[];
    CancellationTokenSource? running;
    bool closed;
    string snapshot="";
    ChatTarget? Current=>targets.SelectedItem as ChatTarget;

    static TextBlock Note(string value,double size=13,string color="Muted")
    {
        var t=Ui.Label(value,size,color);
        t.TextWrapping=TextWrapping.Wrap;
        t.TextTrimming=TextTrimming.None;
        return t;
    }
    static TextBox Editor(string label,int max)
    {
        var box=new TextBox{TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,MaxLength=max,
            VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            IsUndoEnabled=false,Padding=new Thickness(9,7,9,6)};
        AutomationProperties.SetName(box,label);
        return box;
    }
    static Button ActionButton(string label,string id,Action act,bool primary=false)
    {
        var b=Ui.Button(label,act,primary?"PrimaryButton":null);
        AutomationProperties.SetAutomationId(b,id);
        b.Padding=new Thickness(10,5,10,5);
        return b;
    }

    internal AssistantPanel(IShell source,Action dismiss,IAssistant? assistant=null)
    {
        shell=source;
        client=assistant??new AssistantClient();
        HorizontalAlignment=HorizontalAlignment.Right;
        Width=450;
        Margin=new Thickness(8,9,12,10);
        Padding=new Thickness(15,12,15,14);
        CornerRadius=new CornerRadius(15);
        BorderThickness=new Thickness(1);
        Ui.Color(this,BackgroundProperty,"Surface");
        Ui.Color(this,BorderBrushProperty,"Rim");
        AutomationProperties.SetAutomationId(this,"AssistantPanel");
        Visibility=Visibility.Collapsed;
        var layout=new Grid();
        Child=layout;
        Ui.Rows(layout,Ui.Auto,Ui.Star());
        var title=Ui.Grid(Ui.Auto,Ui.Star(),Ui.Auto,Ui.Auto);
        Ui.Put(title,Ui.Icon(Spark,21,21,"Mint",1.8));
        var brand=Ui.Label("Ask Pulse",20,"Text",FontWeights.SemiBold);
        brand.Margin=new Thickness(10,0,0,0);
        Ui.Put(title,brand,1);
        reset=ActionButton("New chat","ChatReset",Clear);
        reset.Margin=new Thickness(4,0,9,0);
        Ui.Put(title,reset,2);
        Ui.Put(title,Ui.IconButton("Close assistant",Ui.Close,dismiss),3);
        title.Margin=new Thickness(0,0,0,10);
        Ui.Put(layout,title);
        Ui.Put(layout,content,row:1);
        Ui.Rows(content,Ui.Auto,Ui.Auto,Ui.Star(),Ui.Auto,Ui.Auto,Ui.Auto);
        var provider=Ui.Grid(Ui.Star(),Ui.Auto);
        targets.SelectionChanged+=(_,_)=>{if(!suppressClear)Clear();};
        Ui.Name(targets,"Assistant provider and model");
        AutomationProperties.SetAutomationId(targets,"ChatProvider");
        Ui.Put(provider,targets);
        refresh=ActionButton("Refresh","ChatRefresh",()=>_=Discover());
        refresh.Margin=new Thickness(7,0,0,0);
        Ui.Put(provider,refresh,1);
        Ui.Put(content,provider);
        hint.Margin=new Thickness(2,6,0,5);
        Ui.Put(content,hint,row:1);
        stream=Ui.Scroll(dialog);
        Ui.Put(content,stream,row:2);
        state.Margin=new Thickness(2,4,0,5);
        AutomationProperties.SetAutomationId(state,"ChatStatus");
        Ui.Put(content,state,row:3);
        AutomationProperties.SetAutomationId(input,"ChatInput");
        input.Height=69;
        input.PreviewKeyDown+=(_,e)=>
        {
            if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.None)
            {e.Handled=true;if(running==null && send!.IsEnabled)_=Submit();}
        };
        input.TextChanged+=(_,_)=>UpdateButtons();
        Ui.Put(content,input,row:4);
        var bottom=Ui.Grid(Ui.Auto,Ui.Star(),Ui.Auto);
        bottom.Margin=new Thickness(0,9,0,0);
        attach=ActionButton("+ Snapshot","ChatAttach",EditSnapshot);
        Ui.Put(bottom,attach);
        send=ActionButton("Send","ChatSend",()=>_=Submit(),true);
        Ui.Put(bottom,send,2);
        Ui.Put(content,bottom,row:5);

        Ui.Rows(review,Ui.Auto,Ui.Auto,Ui.Star(),Ui.Auto);
        Ui.Put(review,Ui.Label("Review snapshot",18,"Text",FontWeights.SemiBold));
        var help=Note("Edit before attaching. Includes device, process and model names. No paths, file listings, clipboard or command lines. This attachment is sent once.");
        help.Margin=new Thickness(0,6,0,10);
        Ui.Put(review,help,row:1);
        AutomationProperties.SetAutomationId(preview,"ChatSnapshot");
        Ui.Put(review,preview,row:2);
        var choices=Ui.Grid(Ui.Auto,Ui.Star(),Ui.Auto,Ui.Auto);
        choices.Margin=new Thickness(0,8,0,0);
        Ui.Put(choices,ActionButton("Remove","ChatRemove",()=>FinishEdit("")));
        var cancel=ActionButton("Back","ChatBack",()=>FinishEdit(snapshot));
        cancel.Margin=new Thickness(0,0,6,0);
        Ui.Put(choices,cancel,2);
        Ui.Put(choices,ActionButton("Attach once","ChatInclude",()=>FinishEdit(preview.Text.Trim()),true),3);
        Ui.Put(review,choices,row:3);
        review.Visibility=Visibility.Collapsed;
        Ui.Put(layout,review,row:1);
        SizeChanged+=(_,_)=>input.Height=ActualHeight<500?51:69;
    }

    public void Open()
    {
        Visibility=Visibility.Visible;
        if(targets.Items.Count==0)_=Discover();
        input.Focus();
    }
    public void HidePanel()
    {
        running?.Cancel();
        FinishEdit(snapshot);
        Visibility=Visibility.Collapsed;
    }
    public void Dispose()
    {
        closed=true;
        running?.Cancel();
        (client as IDisposable)?.Dispose();
    }
    void EditSnapshot()
    {
        preview.Text=snapshot.Length>0?snapshot:DiagnosticBrief.Build(shell.Current,shell.Running,shell.Volumes,shell.DeviceKey,
            Ui.IsStale(shell.Current,shell.Settings.IntervalMs));
        content.Visibility=Visibility.Collapsed;
        review.Visibility=Visibility.Visible;
        preview.Focus();
        preview.ScrollToHome();
    }
    void FinishEdit(string value)
    {
        snapshot=value;
        review.Visibility=Visibility.Collapsed;
        preview.Clear();
        content.Visibility=Visibility.Visible;
        UpdateButtons();
        if(IsVisible)input.Focus();
    }

    void Clear()
    {
        history.Clear();
        snapshot="";
        input.Clear();
        preview.Clear();
        review.Visibility=Visibility.Collapsed;
        content.Visibility=Visibility.Visible;
        dialog.Children.Clear();
        state.Text="";
        var choice=Current;
        hint.Text=choice?.Problem??choice?.Provider switch
        {
            ChatProvider.ChatGpt=>"Uses your ChatGPT plan through Codex. Review before sending to OpenAI.",
            ChatProvider.Browser or ChatProvider.Claude=>"Copy a reviewed prompt and paste it into your signed-in browser. Replies stay there.",
            null=>"Checking local servers…",
            _=>"Local server · Sending may load the model into memory."
        };
        var intro=Ui.Label("What’s slowing things down?",17,"Text",FontWeights.SemiBold);
        intro.Margin=new Thickness(1,11,0,6);
        dialog.Children.Add(intro);
        dialog.Children.Add(Note("Ask a question or add a snapshot for specific advice. Shift + Enter adds a line."));
        foreach(var question in new[]{"Which GPU has room for another model?","Why is VRAM high while GPU activity is low?","What should I check before freeing disk space?"})
        {
            var b=Ui.Button(question,()=>{input.Text=question;input.Focus();input.CaretIndex=input.Text.Length;});
            b.Content=Note(question,13,"Text");
            b.HorizontalContentAlignment=HorizontalAlignment.Left;
            b.Margin=new Thickness(0,7,4,0);
            dialog.Children.Add(b);
        }
        stream.ScrollToHome();
        UpdateButtons();
    }
    void UpdateButtons()
    {
        bool busy=running!=null;
        refresh.IsEnabled=targets.IsEnabled=reset.IsEnabled=attach.IsEnabled=!busy;
        input.IsReadOnly=busy;
        attach.Content=snapshot.Length==0?"+ Snapshot":"✓ Review snapshot";
        Ui.Name(attach,(string)attach.Content);
        send.Content=busy?"Stop":Current?.Handoff==true?"Copy & open…":Current?.Provider==ChatProvider.ChatGpt?"Review & send…":"Send";
        send.IsEnabled=busy || Current is { Problem:null } && !string.IsNullOrWhiteSpace(input.Text);
        Ui.Name(send,(string)send.Content);
        send.ToolTip=send.IsEnabled?send.Content:Current?.Problem??"Enter a question first.";
    }
    async Task Discover()
    {
        if(running!=null || closed)return;
        var old=Current;
        using var task=new CancellationTokenSource();
        running=task;
        UpdateButtons();
        state.Text="Checking Ollama and LM Studio…";
        try
        {
            var found=await client.DiscoverAsync(task.Token);
            if(task.IsCancellationRequested || closed)return;
            var keep=found.FirstOrDefault(x=>x==old);
            suppressClear=true;
            try
            {
                targets.ItemsSource=found;
                targets.SelectedItem=keep
                    ??found.FirstOrDefault(x=>x.Problem==null && x.Provider is ChatProvider.Ollama or ChatProvider.LmStudio)
                    ??found.FirstOrDefault(x=>x.Problem==null && x.Provider==ChatProvider.ChatGpt)
                    ??found.FirstOrDefault();
            }
            finally{suppressClear=false;}
            if(keep==null)Clear();else state.Text="Providers refreshed.";
        }
        catch(Exception){state.Text=task.IsCancellationRequested?"Stopped.":"Could not check providers. Refresh to retry.";}
        finally{running=null;UpdateButtons();}
    }
    bool suppressClear;
    void AddMessage(string author,string text,bool user)
    {
        var stack=new StackPanel();
        stack.Children.Add(Ui.Label(author,12,user?"Muted":"Mint",FontWeights.SemiBold));
        var answer=Editor("Conversation",24000);
        answer.Text=text;
        answer.IsReadOnly=true;
        answer.Background=Brushes.Transparent;
        answer.BorderThickness=new Thickness(0);
        answer.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
        answer.Padding=new Thickness(0,5,0,1);
        stack.Children.Add(answer);
        var card=Ui.Card(stack,new Thickness(10));
        card.Margin=new Thickness(user?24:0,5,6,6);
        dialog.Children.Add(card);
        while(dialog.Children.Count>16)dialog.Children.RemoveAt(0);
        stream.ScrollToEnd();
    }
    bool ConfirmTransfer(ChatRequest request)
    {
        var win=new Window{Owner=Window.GetWindow(this),Title="Review sharing",WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=560,Height=465,MaxHeight=SystemParameters.WorkArea.Height,MaxWidth=SystemParameters.WorkArea.Width,
            ShowInTaskbar=false,MinWidth=320,MinHeight=270};
        Ui.Color(win,Window.BackgroundProperty,"Surface");
        var box=new Grid{Margin=new Thickness(15)};
        Ui.Rows(box,Ui.Auto,Ui.Star(),Ui.Auto);
        bool hand=request.Target.Handoff;
        var label=Note(hand?"Copy this text to the clipboard and open the provider. You choose when to paste and send.":
            "Send the text below to OpenAI through the signed-in Codex app? Your plan limits apply. Earlier replies may mention previous readings.",14,"Text");
        label.Margin=new Thickness(0,0,0,10);
        Ui.Put(box,label);
        var full=Editor("Exact conversation",int.MaxValue);
        full.Text=request.Transcript;
        full.IsReadOnly=true;
        Ui.Put(box,full,row:1);
        var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,10,0,0)};
        var back=ActionButton("Cancel","CancelShare",()=>win.DialogResult=false);
        back.IsCancel=true;
        back.Margin=new Thickness(0,0,8,0);
        bar.Children.Add(back);
        bar.Children.Add(ActionButton(hand?"Copy & open":"Send to OpenAI","ConfirmShare",()=>win.DialogResult=true,true));
        Ui.Put(box,bar,row:2);
        win.Content=box;
        return win.ShowDialog()==true;
    }

    async Task Submit()
    {
        if(running!=null){running.Cancel();return;}
        if(Current is not {Problem:null} target || string.IsNullOrWhiteSpace(input.Text) || closed)return;
        var request=new ChatRequest(target,input.Text.Trim(),snapshot,history.TakeLast(4).ToArray());
        if((target.Handoff || target.Provider==ChatProvider.ChatGpt) && !ConfirmTransfer(request))return;
        if(target.Handoff)
        {
            try
            {
                Clipboard.SetText(request.Transcript);
                using var launch=Process.Start(new ProcessStartInfo(target.Provider==ChatProvider.Claude?"https://claude.ai/new":"https://chatgpt.com/"){UseShellExecute=true});
                state.Text="Copied. Paste into the browser when ready.";
                input.Clear();
                FinishEdit("");
            }
            catch(Exception){state.Text="Check your browser or clipboard and try again.";}
            return;
        }
        using var task=new CancellationTokenSource();
        running=task;
        UpdateButtons();
        state.Text="Waiting for a reply…";
        try
        {
            var reply=await client.AskAsync(request,task.Token);
            if(task.IsCancellationRequested || closed){state.Text="Stopped.";return;}
            if(!reply.Success){state.Text=reply.Text;return;}
            if(history.Count==0)dialog.Children.Clear();
            history.Add(new(request.Question,reply.Text));
            if(history.Count>4)history.RemoveAt(0);
            AddMessage("You"+(snapshot.Length>0?" · Snapshot attached":""),request.Question,true);
            AddMessage(target.Provider==ChatProvider.ChatGpt?"ChatGPT via Codex":target.Model,reply.Text,false);
            input.Clear();
            snapshot="";
            state.Text="Last four exchanges used for follow-ups.";
        }
        catch(Exception){state.Text=task.IsCancellationRequested?"Stopped.":"No answer received. Check the provider and try again.";}
        finally{running=null;UpdateButtons();if(IsVisible)input.Focus();}
    }
}
