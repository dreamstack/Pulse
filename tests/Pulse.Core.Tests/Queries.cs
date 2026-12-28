using Pulse.Core;
using Pulse.Integrations;
using static Checks;
using static Fixtures;

public static class Queries
{
    public static void Test_RoutingV2()
    {
        var a=Dashboard().Adapters[0] with { StableId="nvidia:00000000-0000-0000-0000-000000000001" };
        var b=a with { StableId="nvidia:00000000-0000-0000-0000-000000000002" };
        var target=new Pulse.Core.Target("worker.exe","CUDA");
        var rules=new GpuRules{Ai=Route.Pick(a.StableId!,b.StableId!)};
        var plan=GpuLaunch.Plan(target,rules.Effective(target),[b,a]);
        Equal("GPU-"+a.StableId![7..]+",GPU-"+b.StableId![7..],plan.Environment["CUDA_VISIBLE_DEVICES"]);
        rules.Overrides[target.Id]=Route.Native;
        Equal("default",rules.Effective(target).Mode);
        rules.Overrides.Clear();
        Equal(2,rules.Effective(target).Resolve([a,b],true).Length);
        foreach(var set in new[]{new[]{a},new[]{a,b,b}})
        {
            bool refused=false;
            try {rules.Ai.Resolve(set,true);} catch(InvalidOperationException){refused=true;}
            That(refused);
        }
        Equal(2,new Route("all",[]).Resolve([a,b,a with {StableId=null}],true).Length);
        Equal("serve",GpuLaunch.Plan(target with {Backend="Ollama"},Route.Native,[a]).ArgumentList.Single());
    }

    public static void Test_ActiveGpuIndependentOfMemory()
    {
        var frame=Dashboard();
        var first=frame.Processes[0];
        ProcessReading Pair(int pid,Usage a,Usage b)=>first with {Id=first.Id with {Pid=pid},
            Gpus=first.Gpus.SetItem("adapter-A",a).SetItem("adapter-B",b)};
        var heavy=Pair(13,new(7L<<30,0),new(128L<<10,3,0,"3D"));
        var second=Pair(14,new(1L<<20,null),new(64L<<10,1,0,"Copy"));
        foreach(var sample in new[]{frame,frame with {Adapters=[..frame.Adapters.Reverse()]}})
        {
            var group=sample with {Processes=[heavy,second]};
            var row=Rows.Query(group).Single();
            var usage=GpuAttribution.Read(row,group,null);
            Equal("adapter-B",usage.Active.Single().Card.Key);
            Equal("3D",usage.Active.Single().Engine);
            Equal("adapter-A",usage.Dedicated.First().Card.Key);
            That(usage.Dedicated.First().MissingEngine);
            Equal(row.Vram,usage.Dedicated.Sum(d=>d.Vram));
            Equal(0,GpuAttribution.Read(row,group,"adapter-A").Active.Length);
        }
        var both=frame with { Processes=[Pair(20,new(32,.5),new(32,20))] };
        var split=GpuAttribution.Read(Rows.Query(both).Single(),both,null);
        Equal(2,split.Active.Length);
        Equal("adapter-B",split.Active.First().Card.Key);
        var idle=frame with { Processes=[Pair(21,new(2048,0,4096),new(long.MaxValue,double.NaN,1))] };
        var none=GpuAttribution.Read(Rows.Query(idle).Single(),idle,null);
        Equal(0,none.Active.Length);
        Equal("adapter-A",none.Dedicated.Single().Card.Key);
        Equal(2,none.Shared.Length);
    }
    public static void Test_GpuMembership()
    {
        var s = Dashboard();
        var b = Rows.OnDevice(s, "adapter-B");
        That(b.Processes.Select(p=>p.Name).Order().SequenceEqual(new[]{"Blender","Chrome"}));
        Equal(0,Rows.OnDevice(s,"adapter-B",true).Processes.Length);
        var p = s.Processes[0];
        ProcessReading With(int pid, Usage u) => p with { Id=p.Id with { Pid=pid },
            Gpus=p.Gpus.SetItem("adapter-B",u) };
        s = s with { Adapters=[..s.Adapters.Reverse()], Processes=[
            With(1,new(0,0,0)), With(2,new(null,.003)), With(3,new(null,0,65536)),
            With(4,new(long.MaxValue,double.NaN,-1)), With(5,new(1024,null)), With(6,new(null,101))
        ] };
        var used=Rows.OnDevice(s,"adapter-B");
        That(used.Processes.Select(x=>x.Id.Pid).SequenceEqual(new[]{2,3,5}));
        Equal(2, Rows.OnDevice(s,"adapter-B",true).Processes.Single().Id.Pid);
        Equal(1024L, Rows.Query(used,"adapter-B").Single().Vram);
        Equal(0, Rows.OnDevice(s,"removed").Processes.Length);
    }
    public static void Test_A01_SortReset()
    {
        var data=Dashboard();
        var expected=Fixture("dashboard").GetProperty("expected");
        void Order(string field,IEnumerable<AppRow> rows)=>That(rows.Select(r=>r.Name).SequenceEqual(expected.Strings(field)));
        Order("vramDescA",Rows.Query(data,"adapter-A"));
        Order("onDiskDesc",Rows.Query(data,sort:Column.Disk));
        Order("min100GB",Rows.Query(data,minBytes:100*Units.GB));
        Order("vramDescA",Rows.Query(data,"adapter-A"));
    }
    public static void Test_A02_UnknownAndGroup()
    {
        var s=Dashboard();var p=s.Processes[0];
        var same=p with { Id=p.Id with {Pid=500},Gpus=p.Gpus.Clear() };
        var other=same with { Id=same.Id with{Pid=8,Image="different.exe"} };
        s=s with { Processes=[..s.Processes,other,same] };
        foreach(bool desc in new[]{true,false})
        {
            var rows=Rows.Query(s,"adapter-A","oll",descending:desc);
            Equal(2,rows.Count);Equal(2,rows[0].Members.Count);Equal(p.Disk!.Bytes,rows[0].Disk);That(rows[1].Vram==null);
            That(rows[0].Partial);
        }
        var tied=Rows.Query(s,"adapter-A","oll",group:false);
        Equal(8,tied[1].Members[0].Id.Pid);Equal(500,tied[2].Members[0].Id.Pid);
        Equal(0,Rows.Query(s,"adapter-B","Chrome",drive:@"C:\").Count);
    }
    public static void Test_A03_AdapterIsolation()
    {
        var s=Dashboard();s=s with {Adapters=[..s.Adapters.Reverse()]};
        Equal(32L<<30,s.Adapters.Single(a=>a.Key=="adapter-A").Free);
        That(Rows.Query(s,"adapter-B").Take(2).Select(r=>r.Name).SequenceEqual(["Blender","Chrome"]));
        var p=s.Processes[0];
        p=p with {Gpus=p.Gpus.SetItem("adapter-A",new Usage(long.MaxValue,99,7654321))};
        s=s with {Processes=[p]};
        That(Rows.Query(s,"adapter-A")[0].Vram==null);
        Equal(0L,Rows.Query(s)[0].Vram);That(Rows.Query(s)[0].Partial);
    }
    public static void Test_A04_StaleAndBusiest()
    {
        var s=Dashboard();
        That(!Sampling.Stale(s,Now.AddSeconds(3),1000) && Sampling.Stale(s,Now.AddMilliseconds(3001),1000));
        var p=s.Processes[0];p=p with {Gpus=p.Gpus.SetItem("adapter-B",new(1,92))};
        Equal(92d,Rows.Query(s with {Processes=[p]})[0].Gpu); That(Rows.ValidPercent(110)==null);
    }
    public static void Test_A05_StrictBoundary()
    {
        var temp=new TempState();
        foreach(var c in Fixture("cleanup").GetProperty("boundaryCases").EnumerateArray())
        {
            temp.Update(new([Fixtures.File("tmp",c.N("bytes"))],0,State.Success,""));
            var settings=new Settings{Alerts=c.GetProperty("enabled").GetBoolean()};
            Equal(c.GetProperty("expectAlert").GetBoolean(),temp.Warning(settings)!=null);
            settings.TempGB=10000;That(temp.Warning(settings)==null);
        }
        Equal("1 B",Units.Size(1));
    }
    public static void Test_A06_Review()
    {
        var temp=new TempState(); temp.Update(Cleanup());
        var settings=new Settings();
        var data=Fixture("cleanup");var expected=data.GetProperty("expected");
        Equal(0L,temp.Selected);Equal(expected.N("totalBytes"),temp.Tracked);
        Equal(expected.N("eligibleBytes"),temp.Eligible);Equal(expected.N("skippedBytes"),temp.Tracked-temp.Eligible);
        Equal(expected.N("excessBytes"),temp.Excess(settings));That(temp.Warning(settings)!=null);
        temp.Selection.UnionWith(temp.Scan.Files.Where(f=>data.Strings("afterUserSelects").Contains(f.FileId)));
        Equal(expected.N("selectedBytes"),temp.Selected);
        temp.Update(temp.Scan with {Files=[..temp.Scan.Files.Except(temp.Selection)]});
        Equal(expected.N("remainingAfterBothMovedBytes"),temp.Tracked);That(temp.Warning(settings)==null);
    }
    public static void Test_A07_IncompleteScanAndDoubleSubmit()
    {
        var t=new TempState();t.Update(Cleanup());
        var plan=new Review(t.Scan.Files);
        Equal(3,plan.Files.Length);That(plan.TrySubmit() && !plan.TrySubmit());
        foreach(var state in new[]{State.Partial,State.Cancelled,State.Failed})
        {
            t.Update(new([Fixtures.File("left",6*Units.GB)],1,state,""));
            That(t.Warning(new())!.Contains("stale"));
        }
        t.Update(t.Scan with {State=State.Success}); That(t.Warning(new())==null);
    }
    public static void Test_A08_AliasFilterSelection()
    {
        var data=Fixture("storage");
        Equal(1400*Units.GB,data.N("totalBytes")-data.N("freeBytes"));
        var aliases=data.GetProperty("aliasSample").EnumerateArray().Select(a=>Fixtures.File(a.S("fileId"),a.N("allocatedBytes")));
        Equal(data.N("expectedUniqueAllocatedBytes"),FileQuery.Allocated(aliases));
        var files=Storage().Files;
        var selected=new HashSet<FileEntry>{files[0]};
        That(FileQuery.Filter(files,"",null,null,20*Units.GB).Select(f=>f.Name).SequenceEqual(data.Strings("expectedGreaterThan20GB")));
        Equal(files[0],FileQuery.Filter(files,"",null,null,0,descending:false).Single(selected.Contains));
    }
    public static void Test_A11_SettingsRecovery()
    {
        var root=Directory.CreateTempSubdirectory("Pulse-").FullName;
        var store=new Profile(root);
        foreach(var json in new[]{"{","{\"Version\":0}","{\"TempGB\":0}","{\"TempGB\":10001}","{\"ModelRoots\":null}"})
        {store.Write(json);Equal(10,store.Load().TempGB);That(store.Recovered);}
        store.Write("{\"TempGB\":41,\"Alerts\":false}");
        var s=store.Load();Equal(41,s.TempGB);That(!s.Alerts && s.ConfirmStop);
        That(!DesktopPolicy.Startup(new DeniedDesktop(),true).Ok);
    }
    public static void Test_A14_Hysteresis()
    {
        var state=new Thresholds();
        var s=new Settings{VramAlerts=new(){["A"]=90,["B"]=90}};
        bool Notify(string key,long? n)=>state.Crossed(new(key,key,100,n,null,null,null,"test"),s);
        That(Notify("A",90) && !Notify("A",95) && Notify("B",92) && !Notify("A",null));
        That(!Notify("A",86) && !Notify("A",90) && !Notify("A",85) && Notify("A",95));
        That(new TempState().Warning(s)==null);
    }
    class DeniedDesktop : IDesktop
    {
        public bool Startup=>false;
        public Outcome SetStartup(bool enabled)=>new(State.Denied,"Denied");
        public Outcome Folder(string path)=>throw new InvalidOperationException();
        public Outcome InstalledApps()=>throw new InvalidOperationException();
    }
}
