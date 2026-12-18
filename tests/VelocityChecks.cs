using System;
using System.Collections.Generic;
using System.Reflection;
using PuckNetBoost;
using UnityEngine;

internal static partial class Checks
{
    private static void VelocityChecks()
    {
        Console.WriteLine($"Game assembly {typeof(SynchronizedObjectData).Module.ModuleVersionId}");
        var a = new VelocityHistory();
        var b = new VelocityHistory();
        var deltas = new List<SynchronizedObjectData>();
        var full = new List<SynchronizedObjectData>();
        Traffic traffic = default;
        ushort Step(VelocityHistory h, ushort mask, int mtu = 1296, bool apply = true, ushort id = 1)
        {
            deltas.Clear();
            deltas.Add(new SynchronizedObjectData { NetworkObjectId=id, ChangeMask=mask, Vy=1234 });
            h.Process(deltas,full,mtu,apply,ref traffic);
            return deltas[0].ChangeMask;
        }
        Require(Step(a,33)==33 && Step(b,1)==1 && Step(a,1,id:2)==1, "per recipient and object");
        deltas.Clear();
        a.Process(deltas,full,1296,true,ref traffic);
        Require(Step(a,1)==33 && deltas[0].Vy==1234, "LOD and current value");
        Require(Step(a,1)==1 && traffic.Extra==2, "one repeat only");
        Require(Step(a,17)==17 && Step(a,17)==17 && Step(a,1)==17 && traffic.Extra==4, "no duplicate bit cost");
        Step(a,33);
        a.Forget(1);
        Require(Step(a,1)==1, "despawn and reuse");
        Step(a,33);
        a.Clear();
        Require(Step(a,1)==1, "forced sync clears");
        foreach (ushort mask in new ushort[] {3071,8191})
        {
            Step(a,33);
            full.Add(new SynchronizedObjectData { NetworkObjectId=1,ChangeMask=mask });
            deltas.Clear();
            a.Process(deltas,full,1296,true,ref traffic);
            full.Clear();
            Require(Step(a,1)==1, "reliable full or sleep clears");
        }
        Step(a,33);
        Require(Step(a,1,135)==1 && Step(a,1)==1, "no room or catch-up burst");
        Step(a,33);
        Require(Step(a,1,136)==33, "exact MTU boundary");
        Step(a,161);
        Require(Step(a,1,136)==33, "linear before angular on partial fit");
        Step(a,33);
        Require(Step(a,1,apply:false)==1, "bot model never writes");
        for (int mask=0; mask<4096; ++mask)
        {
            int bytes = 4;
            for (int bit=0; bit<12; ++bit)
                if ((mask & (1<<bit)) != 0) bytes += bit switch
                {
                    3 => (mask & 1024)==0 ? 4 : 8,
                    10 => 0, 11 => 1, _ => 2
                };
            Require(VelocityHistory.RecordBytes(mask)==bytes, "record width");
        }
        for (int old=0; old<64; ++old)
        for (int next=0; next<64; ++next)
        {
            a.Clear();
            traffic = default;
            Step(a,(ushort)(1 | old<<4));
            int native = 1 | next<<4;
            int result = Step(a,(ushort)native);
            Require(result == (native | old<<4) && traffic.Extra ==
                VelocityHistory.RecordBytes(result)-VelocityHistory.RecordBytes(native), "all velocity transitions");
            Require(Step(a,1)==native && Step(a,1)==1, "no repeated repeats");
        }
        a.Clear();
        traffic = default;
        deltas.Clear();
        for (ushort id=1;id<=32;++id) deltas.Add(new SynchronizedObjectData{NetworkObjectId=id,ChangeMask=1009});
        a.Process(deltas,full,1296,true,ref traffic);
        for (int i=0;i<32;++i) deltas[i]=new SynchronizedObjectData{NetworkObjectId=(ushort)(i+1),ChangeMask=1};
        a.Process(deltas,full,1296,true,ref traffic);
        Require(traffic.MaxExtra <= 64 && traffic.Extra + traffic.SkippedBytes==32*12, "packet cap");
        long start = GC.GetAllocatedBytesForCurrentThread();
        for(int n=0;n<10000;++n) a.Process(deltas,full,1296,true,ref traffic);
        Require(GC.GetAllocatedBytesForCurrentThread()==start, "no steady-state allocations");
        LandingTest();
    }

    private static void LandingTest()
    {
        var planner = new Planner(100);
        var state = new SynchronizedObjectSendState { LodSelection = SynchronizedObjectLodSelection.Default };
        var recovery = new VelocityHistory();
        Traffic stats = default;
        SynchronizedObjectData stock=default, patched=default;
        int vanillaTime=-1, patchedTime=-1;
        for (int n=0;n<=100;++n)
        {
            planner.Start(n);
            var data = new SynchronizedObjectData {
                NetworkObjectId=100, TickRateDivisor=1, X=(short)(20*n), Vy=(short)(n<10?-500:0),
                ChangeMask=4095, Rw=32767
            };
            planner.Send(data,ref state,planner.Buffers);
            if (n!=10) foreach (var d in planner.Deltas) stock=stock.Merge(d);
            recovery.Process(planner.Deltas,planner.Reliables,1296,true,ref stats);
            if (n!=10) foreach (var d in planner.Deltas) patched=patched.Merge(d);
            foreach (var f in planner.Reliables) { stock=stock.Merge(f); patched=patched.Merge(f); }
            if(n<10)continue;
            if (stock.Vy==0 && vanillaTime<0) vanillaTime=n;
            if (patched.Vy==0 && patchedTime<0) patchedTime=n;
        }
        Require(vanillaTime==100 && patchedTime==11 && stats.Extra==2,"stock planner landing");
        Console.WriteLine($"Drop tick 10 at 100 Hz: base correction {vanillaTime}, mod {patchedTime}, {stats.Extra} B");
    }
}

internal class Planner
{
    internal delegate void Plan(SynchronizedObjectData data, ref SynchronizedObjectSendState state,
        SynchronizedObjectSendBuffers buffers);
    private const BindingFlags flags=BindingFlags.NonPublic|BindingFlags.Instance;
    private readonly SynchronizedObjectSendPlanner planner=new SynchronizedObjectSendPlanner();
    private readonly FieldInfo tick=typeof(SynchronizedObjectSendPlanner).GetField("tickCount",flags);
    internal readonly SynchronizedObjectSendBuffers Buffers=new SynchronizedObjectSendBuffers();
    internal readonly List<SynchronizedObjectData> Deltas, Reliables;
    internal readonly Plan Send;
    internal Planner(int rate)
    {
        typeof(SynchronizedObjectSendPlanner).GetField("tickRate",flags).SetValue(planner,rate);
        Send=typeof(SynchronizedObjectSendPlanner).GetMethod("PlanSend",flags).CreateDelegate<Plan>(planner);
        Deltas=(List<SynchronizedObjectData>)Buffers.GetType().GetField("deltas",flags).GetValue(Buffers);
        Reliables=(List<SynchronizedObjectData>)Buffers.GetType().GetField("reliables",flags).GetValue(Buffers);
    }
    internal void Start(int n)
    {
        tick.SetValue(planner,(uint)n);
        Buffers.Clear();
    }
}
