using System.Collections.Generic;
using System.Diagnostics;
using Unity.Netcode;
using Debug = UnityEngine.Debug;

namespace PuckNetBoost
{
    internal sealed class Clock : INetworkUpdateSystem
    {
        private long start, nextReport;
        private int frames, steps, physicsFrames;
        private bool stepped;

        public void NetworkUpdate(NetworkUpdateStage updateStage)
        {
            if (updateStage == NetworkUpdateStage.FixedUpdate)
            {
                Metrics.BeginStep();
                steps++;
                stepped = true;
                return;
            }
            long now = Stopwatch.GetTimestamp();
            Metrics.Poll(now);
            if (start == 0)
            {
                start = now + 8 * Stopwatch.Frequency;
                return;
            }
            if (now < start) return;
            if (nextReport != 0)
            {
                frames++;
                if (stepped) physicsFrames++;
                stepped = false;
                if (now < nextReport) return;
                double elapsed = (now - start) / (double)Stopwatch.Frequency;
                Debug.Log($"[PuckNetBoost] cadence {elapsed:F1}s frames={frames} mean={1000*elapsed/frames:F3}ms steps={steps} rate={steps/elapsed:F2}Hz framesWithPhysics={physicsFrames} ({100.0*physicsFrames/frames:F1}%)");
            }
            start = now;
            nextReport = now + (nextReport == 0 ? 15 : 60) * Stopwatch.Frequency;
            frames = steps = physicsFrames = 0;
            stepped = false;
        }
    }

    internal struct Stamp
    {
        internal long Time;
        internal bool Immediate;
    }

    // Old inputs superseded before a physics read count only towards commit latency.
    internal sealed class Stream
    {
        private readonly Queue<Stamp> pending = new Queue<Stamp>(8);
        private Stamp latest;
        internal void Accept(long now, bool fast)
        {
            if (pending.Count >= 256) pending.Clear();
            pending.Enqueue(new Stamp { Time = now, Immediate = fast });
        }
        internal Stamp Commit(long now)
        {
            while (pending.Count > 0)
            {
                var stamp = pending.Dequeue();
                if (now - stamp.Time <= Stopwatch.Frequency) return latest = stamp;
            }
            return default;
        }
        internal Stamp Read(long now)
        {
            var value = latest;
            latest = default;
            return now - value.Time <= Stopwatch.Frequency ? value : default;
        }
    }

    internal sealed class Sample
    {
        internal long Count, Ticks;
        internal void Add(long ticks) { Count++; Ticks += ticks; }
        public override string ToString() => Count == 0 ? "n/a" : $"{1000.0*Ticks/Stopwatch.Frequency/Count:F3}ms/{Count}";
    }

    internal sealed class Stats
    {
        internal readonly Sample Commit = new Sample(), Move = new Sample(), Aim = new Sample();
        public override string ToString() => $"commit={Commit} moveRead={Move} aimRead={Aim}";
    }

    internal static class Metrics
    {
        private static readonly Dictionary<PlayerInput, Stream[]> tracks = new Dictionary<PlayerInput, Stream[]>();
        private static readonly HashSet<Movement> movement = new HashSet<Movement>();
        private static readonly HashSet<StickPositioner> sticks = new HashSet<StickPositioner>();
        private static long switchAt, reportAt, moves, lateMoves, aims, lateAims, lastCount;
        private static bool fast;
        private static Stats stock, immediate;

        internal static void Reset()
        {
            tracks.Clear();
            BeginStep();
            stock = new Stats();
            immediate = new Stats();
            switchAt = reportAt = moves = lateMoves = aims = lateAims = lastCount = 0;
            fast = false;
        }

        internal static void Poll(long now)
        {
            if (switchAt == 0 || now < switchAt) return;
            if (!fast)
            {
                fast = true;
                Debug.Log("[PuckNetBoost] Calibration complete. Immediate local execution active.");
                reportAt = now + Stopwatch.Frequency;
            }
            if (now < reportAt) return;
            reportAt = now + (lastCount == 0 ? 12 : 60) * Stopwatch.Frequency;
            long count = stock.Commit.Count + immediate.Commit.Count;
            if (lastCount == count && count != 0) return;
            lastCount = count;
            Debug.Log($"[PuckNetBoost] cumulative mean/count stock {stock} immediate {immediate} movementBeforeRefresh={lateMoves}/{moves} pidBeforeAim={lateAims}/{aims}");
        }

        internal static bool Accept(PlayerInput input, int channel)
        {
            if (channel > 1) return fast;
            long now = Stopwatch.GetTimestamp();
            if (switchAt == 0)
            {
                Debug.Log("[PuckNetBoost] Stock calibration started.");
                now = Stopwatch.GetTimestamp();
                switchAt = now + 12 * Stopwatch.Frequency;
            }
            if (!tracks.TryGetValue(input, out var streams))
                tracks.Add(input, streams = new[] { new Stream(), new Stream() });
            streams[channel].Accept(now, fast);
            return fast;
        }

        internal static void Committed(PlayerInput input, int channel)
        {
            if (!tracks.TryGetValue(input, out var streams)) return;
            long now = Stopwatch.GetTimestamp();
            var stamp = streams[channel].Commit(now);
            if (stamp.Time != 0) (stamp.Immediate ? immediate : stock).Commit.Add(now - stamp.Time);
        }

        private static void Read(Stream stream, Sample normal, Sample quick)
        {
            long now = Stopwatch.GetTimestamp();
            var stamp = stream.Read(now);
            if (stamp.Time != 0) (stamp.Immediate ? quick : normal).Add(now - stamp.Time);
        }

        internal static void Remove(PlayerInput input) => tracks.Remove(input);
        internal static void BeginStep() { movement.Clear(); sticks.Clear(); }
        internal static void Moved(Movement instance) => movement.Add(instance);
        internal static void UsedStick(StickPositioner instance) => sticks.Add(instance);
        internal static void Body(PlayerInput input, Movement instance)
        {
            if (input == null || !tracks.TryGetValue(input, out var streams)) return;
            moves++;
            if (movement.Contains(instance)) lateMoves++;
            Read(streams[0], stock.Move, immediate.Move);
        }
        internal static void Aim(StickPositioner instance)
        {
            if (!instance.Player || !instance.Player.PlayerInput || !tracks.TryGetValue(instance.Player.PlayerInput, out var streams)) return;
            aims++;
            if (sticks.Contains(instance)) lateAims++;
            Read(streams[1], stock.Aim, immediate.Aim);
        }
    }

    internal static class Despawn { internal static void Prefix(PlayerInput __instance) => Metrics.Remove(__instance); }
    internal static class MovementRead { internal static void Prefix(Movement __instance) => Metrics.Moved(__instance); }
    internal static class StickRead { internal static void Prefix(Stick __instance) => Metrics.UsedStick(__instance.StickPositioner); }
    internal static class BodyRead
    {
        internal static void Postfix(PlayerBody __instance, PlayerInput playerInput) => Metrics.Body(playerInput, __instance.Movement);
    }
    internal static class AimRead { internal static void Postfix(StickPositioner __instance) => Metrics.Aim(__instance); }
}
