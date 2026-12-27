using Pulse.Core;
using System.Windows.Controls;
using static Checks;

namespace Pulse.Ui.Tests;

public static partial class UiChecks
{
    static readonly FakeChat chat=new();
    sealed class FakeChat:IAssistant
    {
        public List<ChatRequest> Calls=[];
        public bool Hang;
        public Task<IReadOnlyList<ChatTarget>> DiscoverAsync(CancellationToken token)=>
            Task.FromResult<IReadOnlyList<ChatTarget>>([new(ChatProvider.LmStudio,"studio","LM Studio · Local chat"),
                new(ChatProvider.Ollama,"","Ollama","Start Ollama locally."),new(ChatProvider.Claude,"","Claude · browser")]);
        public async Task<ChatResult> AskAsync(ChatRequest r,CancellationToken t)
        {
            Calls.Add(r);
            if(Hang)await Task.Delay(Timeout.Infinite,t);
            return new(true,"The PRO 6000 has 32 GiB free in this sample. Check the model’s memory needs and leave room for the context window.");
        }
    }

    public static async Task Test_U12_Assistant()
    {
        await ResizeAndCheck(1280,720);
        shell.Main.Navigate("Overview");
        shell.Accept(Body());
        Click(Main,"AskPulse");
        await Idle();
        await Capture(Main,"assistant");
        var search=Find<TextBox>(Main,"Search applications");
        That(search.IsEnabled && !search.IsHitTestVisible);
        var input=Find<TextBox>(Main,"ChatInput");
        var send=Find<Button>(Main,"ChatSend");
        That(!send.IsEnabled);
        input.Text="Which GPU has room for another model?";
        Click(Main,"ChatAttach");
        await Idle();
        var preview=Find<TextBox>(Main,"ChatSnapshot");
        That(preview.Text.Contains("GPU 0") && preview.Text.Contains("CPU") && !preview.Text.Contains(@"D:\"));
        await Capture(Main,"assistant-review");
        preview.Text="Edited snapshot";
        Click(Main,"ChatInclude");
        Click(Main,"ChatSend");
        await Idle();
        Equal("Edited snapshot",chat.Calls.Single().Snapshot);
        await Capture(Main,"assistant-reply");
        input.Text="What about memory?";
        Click(Main,"ChatSend");await Idle();
        Equal(1,chat.Calls.Last().Previous.Count);
        That(!chat.Calls.Last().Transcript.Contains("Edited snapshot"));
        chat.Hang=true;
        input.Text="Waiting";Click(Main,"ChatSend");await Idle();
        Equal("Stop",send.Content);
        Click(Main,"ChatSend");await Task.Delay(80);
        That(!input.IsReadOnly);
        chat.Hang=false;
        var targets=Find<ComboBox>(Main,"ChatProvider");
        targets.SelectedIndex=1;input.Text="question";
        That(!send.IsEnabled);
        targets.SelectedIndex=2;input.Text="question";
        Equal("Copy & open…",send.Content);
        targets.SelectedIndex=0;
        await ResizeAndCheck(854,480);
        await Capture(Main,"assistant-small");
        That(send.TranslatePoint(new(0,send.ActualHeight),Main).Y<=Main.ActualHeight);
        Click(Main,"Close assistant");
        await ResizeAndCheck(1280,720);
        That(Find<TextBox>(Main,"Search applications").IsHitTestVisible);
    }
}
