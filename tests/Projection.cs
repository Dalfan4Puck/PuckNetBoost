using System;
using UnityEngine;

// No Unity scene needed. Query the real interpolator after the newest sample
// with zero angular velocity, before transform smoothing is applied.
internal static class Projection
{
    public static void Run()
    {
        Timeline(0);
        Timeline(11);
        foreach (var (label, previous, current) in new[]
        {
            ("steady", 10f, 10f), ("stop", 10f, 0f), ("reverse", 5f, -5f)
        })
        {
            var interp = new SynchronizedObjectInterpolator(8);
            const float dt = 0.01f;
            var identity = Quaternion.identity;
            var zero = Vector3.zero;
            Checks.Require(interp.Append(new Vector3(-previous*dt,0,0), identity,
                new Vector3(previous,0,0), zero, 0.99,dt,1), "first");
            Checks.Require(interp.Append(zero, identity, new Vector3(current,0,0), zero, 1.0,dt,1), "newest");
            var defaults = SynchronizedObjectNetworkSmoothingSettings.Default;
            foreach(int ms in new[] { 0, 5, 10, 15, 20 })
            {
                float time = ms / 1000f;
                var pose = interp.Evaluate(1.0 + time,0,defaults.MaxPositionExtrapolationTicks,
                    defaults.MaxRotationExtrapolationTicks,out var playback);
                Checks.Require(playback == SynchronizedObjectPlayback.Extrapolated,"projection");
                float error = pose.Position.x - current*time;
                if(ms == 0) Checks.Require(error == 0,"sample position");
                if(label=="stop" && ms > 0) Checks.Require(pose.Position.x < 0, "stock overshoot");
                Console.WriteLine($"{label} past newest={ms}ms x={100*pose.Position.x:F2}cm error={100*error:F2}cm");
            }
        }
    }

    // Distinguish a packet gap with an advancing server clock from a
    // simulation stall. This does not reconstruct a live packet's contents.
    private static void Timeline(int missingSteps)
    {
        var settings = SynchronizedObjectNetworkSmoothingSettings.Default;
        var clock = new SynchronizedObjectTimeline();
        clock.Configure(100, settings.TimescaleCorrectionGain, settings.MaxTimescaleCorrection,
            settings.DriftEmaDuration, settings.MaxTimelineDriftTime);
        for (int i = 0; i < 500; ++i)
        {
            clock.Adjust(i*0.01);
            clock.Step(0.01);
        }
        // 140 ms between arrivals, rounded to the physics grid.
        clock.Step(0.13);
        double resume = (499+14-missingSteps)*0.01;
        int within10 = -1, within50 = -1, snaps = 0;
        double start = clock.Time - resume;
        for (int i=0; i<=600; i++)
        {
            double server = resume + 0.01*i;
            if (clock.Adjust(server)) snaps++;
            double drift = Math.Abs(clock.Time-server);
            if (within10<0 && drift<0.010) within10=i;
            if (within50<0 && drift<0.050) within50=i;
            clock.Step(0.01);
        }
        Checks.Require(Math.Abs(start-missingSteps*0.01)<1e-6 && within10>=0,"timeline");
        Console.WriteLine($"140ms gap, {missingSteps} missed steps, initial drift={start*1000:F1}ms, first within 50ms={within50*10}ms, within 10ms={within10*10}ms, snaps={snaps}");
    }
}
