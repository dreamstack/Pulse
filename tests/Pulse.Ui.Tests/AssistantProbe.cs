using Pulse.Core;
using Pulse.Integrations;

namespace Pulse.Ui.Tests;

static class AssistantProbe
{
    internal static async Task<int> Run(bool send)
    {
        using var client=new AssistantClient();
        var list=await client.DiscoverAsync(default);
        foreach(var group in list.GroupBy(x=>x.Provider))
            Console.WriteLine($"{group.Key} available choices {group.Count(x=>x.Problem==null)}, {group.First().Problem}");
        if(!send)return 0;
        var choice=list.Single(x=>x.Provider==ChatProvider.ChatGpt);
        if(choice.Problem!=null)return 1;
        var result=await client.AskAsync(new(choice,"This is a synthetic connection test. Reply with the single word READY.","",[]),default);
        var ok=result.Success && result.Text.Trim(' ','.','!')=="READY";
        Console.WriteLine(ok?"PASS synthetic chat reply.":result.Success?"Unexpected reply.":result.Text);
        return ok?0:1;
    }
}
