using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using PuckNetBoost;
using UnityEngine;

internal static class Bench
{
    static Vector3 V(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    static Quaternion Q(BinaryReader r) => new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),r.ReadSingle());

    readonly record struct Pose(Vector3 P, Quaternion Q, Vector3 V, Vector3 W)
    {
        internal Pose At(Pose b, float t)
        {
            var second = b.Q;
            if (Quaternion.Dot(Q,second)<0)
                second = new Quaternion(-second.x,-second.y,-second.z,-second.w);
            var rotation=Quaternion.Normalize(new Quaternion(Q.x+t*(second.x-Q.x), Q.y+t*(second.y-Q.y),
                Q.z+t*(second.z-Q.z), Q.w+t*(second.w-Q.w)));
            return new Pose(P+(b.P-P)*t, rotation, V+(b.V-V)*t, W+(b.W-W)*t);
        }
    }

    // The optional model changes sampling cadence only. It cannot recreate
    // unrecorded physics events between the original 30 Hz replay frames.
    internal static void Run(string path, bool interpolate)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        int sourceHz=r.ReadInt32();
        int hz=interpolate ? 100 : sourceHz;
        var planner=new Planner(hz);
        var history=new VelocityHistory();
        var states=new SynchronizedObjectSendState[65536];
        var seen=new int[65536];
        var times=new List<int>();
        Traffic traffic=default;
        int frame=0, activeFrames=0;
        long objects=0;
        var current=new Dictionary<ushort,Pose>();
        var previous=new Dictionary<ushort,Pose>();
        int last=-1;
        while (r.BaseStream.Position<r.BaseStream.Length)
        {
            int sourceTick=r.ReadInt32(), count=r.ReadInt32();
            current.Clear();
            for(int j=0;j<count;++j)
                current.Add(r.ReadUInt16(),new Pose(V(r),Q(r),V(r),V(r)));
            if (!interpolate) Sample(sourceTick,current,1f);
            else if(last>=0 && sourceTick==last+1)
            {
                for(int tick=(last*hz+sourceHz-1)/sourceHz;tick*sourceHz<sourceTick*hz;++tick)
                    Sample(tick,previous,(tick*sourceHz-last*hz)/(float)hz);
            }
            else if (last>=0)
            {
                history.Clear();
                ++frame;
            }
            (previous,current)=(current,previous);
            last=sourceTick;
        }

        void Sample(int tick, Dictionary<ushort,Pose> poses, float t)
        {
            planner.Start(tick);
            ++frame;
            foreach (var item in poses)
            {
                ushort id=item.Key;
                var pose=item.Value;
                if (interpolate && t>0 && current.TryGetValue(id,out var next)) pose=pose.At(next,t);
                var data=new SynchronizedObjectData(id,pose.P,pose.Q,pose.V,pose.W);
                if(frame==1 || seen[id]!=frame-1)
                {
                    history.Forget(id);
                    states[id]=new SynchronizedObjectSendState { LodSelection =
                        new SynchronizedObjectLodSelection { TickRateDivisor=1, UseHighPrecisionRotation=true, BandIndex=-1 } };
                }
                seen[id]=frame;
                planner.Send(data,ref states[id],planner.Buffers);
            }
            // Process every tick to keep the history even outside populated play.
            var delta=planner.Deltas;
            var reliable=planner.Reliables;
            int before=delta.Sum(o=>VelocityHistory.RecordBytes(o.ChangeMask));
            int baseline=before + reliable.Sum(o=>VelocityHistory.RecordBytes(o.ChangeMask));
            Traffic sample=default;
            history.Process(delta,reliable,1296,true,ref sample);
            int after=delta.Sum(o=>VelocityHistory.RecordBytes(o.ChangeMask));
            if(after-before!=sample.Extra || baseline!=sample.BaseBytes) throw new Exception("byte counter mismatch");
            if(poses.Count < 21)return;
            ++activeFrames;
            objects+=poses.Count;
            times.Add(after-before);
            traffic.LinearBytes+=sample.LinearBytes;
            traffic.AngularBytes+=sample.AngularBytes;
            traffic.SkippedBytes+=sample.SkippedBytes;
            traffic.BaseBytes+=sample.BaseBytes;
        }
        if(activeFrames==0)throw new Exception("no populated samples");
        times.Sort();
        double seconds=(double)activeFrames/hz;
        Console.WriteLine(FormattableString.Invariant(
            $"{Path.GetFileName(path)} rate={hz} all={frame} active={activeFrames} objects={objects} baseB={traffic.BaseBytes} linearB={traffic.LinearBytes} angularB={traffic.AngularBytes} extraB={traffic.Extra} Bps={traffic.Extra/seconds:F2} pct={100.0*traffic.Extra/traffic.BaseBytes:F2} p95={times[(int)(times.Count*.95)]} peak={times.Last()} skippedB={traffic.SkippedBytes}"));
    }
}
