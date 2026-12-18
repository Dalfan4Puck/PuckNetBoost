using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Unity.Netcode;
using Debug = UnityEngine.Debug;

namespace PuckNetBoost
{
    internal sealed class Recipient
    {
        internal readonly VelocityHistory History = new VelocityHistory();
        internal readonly ulong Id;
        internal readonly bool Bot;
        private Traffic traffic;
        private long start = Stopwatch.GetTimestamp();
        private int interval = 20;
        private bool botMeasured;

        internal Recipient(Player player)
        {
            Id = player.OwnerClientId;
            Bot = player.IsBot;
        }

        internal void Plan(List<SynchronizedObjectData> deltas, List<SynchronizedObjectData> reliable, NetworkManager manager)
        {
            if (botMeasured) return;
            int mtu = manager.MaximumTransmissionUnitSize;
            if (!Bot) mtu = Math.Min(mtu, manager.GetPeerMTU(Id));
            History.Process(deltas, reliable, mtu, !Bot, ref traffic);
            long now = Stopwatch.GetTimestamp();
            if (now - start >= interval * Stopwatch.Frequency) Report(now);
        }

        internal void Report(long now)
        {
            if (traffic.Ticks == 0) return;
            double seconds = Math.Max(0.001, (double)(now - start) / Stopwatch.Frequency);
            Debug.Log(FormattableString.Invariant(
                $"[PuckNetBoost] velocity {(Bot ? "bot-model" : "client")} peer={Id} seconds={seconds:F2} ticks={traffic.Ticks} baseRecordB={traffic.BaseBytes} linearB={traffic.LinearBytes} angularB={traffic.AngularBytes} extraB={traffic.Extra} extraBps={traffic.Extra / seconds:F1} peakB={traffic.MaxExtra} skippedB={traffic.SkippedBytes}"));
            traffic = default;
            start = now;
            if (Bot && interval == 60) botMeasured = true;
            interval = 60;
        }
    }

    internal static class VelocityHooks
    {
        private static readonly Dictionary<SynchronizedPlayerState, Recipient> peers =
            new Dictionary<SynchronizedPlayerState, Recipient>();
        private static AccessTools.FieldRef<SynchronizedObjectSendBuffers, List<SynchronizedObjectData>> deltas, reliable;
        private static bool disabled;

        internal static void Initialize()
        {
            deltas = AccessTools.FieldRefAccess<SynchronizedObjectSendBuffers, List<SynchronizedObjectData>>("deltas");
            reliable = AccessTools.FieldRefAccess<SynchronizedObjectSendBuffers, List<SynchronizedObjectData>>("reliables");
            if (deltas == null || reliable == null) throw new MissingFieldException("B1572 send buffers");
            disabled = false;
        }

        internal static void Shutdown()
        {
            disabled = true;
            foreach (var peer in peers.Values) peer.Report(Stopwatch.GetTimestamp());
            peers.Clear();
        }

        internal static class PlanPatch
        {
            static void Postfix(SynchronizedPlayerState playerState, SynchronizedObjectSendBuffers buffers, bool __runOriginal)
            {
                if (disabled || !__runOriginal) return;
                try
                {
                    if (!peers.TryGetValue(playerState, out var peer))
                    {
                        if (!playerState.Player || playerState.RpcTarget == null) return;
                        peers.Add(playerState, peer = new Recipient(playerState.Player));
                    }
                    peer.Plan(deltas(buffers), reliable(buffers), NetworkManager.Singleton);
                }
                catch (Exception ex)
                {
                    disabled = true;
                    Debug.LogError("[PuckNetBoost] Velocity repeats disabled. Original sync continues. " + ex);
                }
            }
        }

        internal static class ForgetPatch
        {
            static void Prefix(SynchronizedPlayerState __instance, ulong networkObjectId)
            {
                if (peers.TryGetValue(__instance, out var peer)) peer.History.Forget(networkObjectId);
            }
        }

        internal static class DisposePatch
        {
            static void Prefix(SynchronizedPlayerState __instance)
            {
                if (!peers.TryGetValue(__instance, out var peer)) return;
                peers.Remove(__instance);
                peer.Report(Stopwatch.GetTimestamp());
            }
        }

        internal static class ForcePatch
        {
            static void Prefix(ulong clientId)
            {
                foreach (var peer in peers.Values)
                    if (peer.Id == clientId) peer.History.Clear();
            }
        }
    }
}
