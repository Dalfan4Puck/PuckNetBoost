using System;
using System.Collections.Generic;

namespace PuckNetBoost
{
    internal struct Traffic
    {
        internal long Ticks, BaseBytes, LinearBytes, AngularBytes, SkippedBytes;
        internal int MaxExtra;
        internal long Extra => LinearBytes + AngularBytes;
    }

    // One history per recipient. Never write to the game's LastSentData.
    internal sealed class VelocityHistory
    {
        private const int Linear = SynchronizedObjectData.CHANGE_MASK_LINEAR_VELOCITY;
        private const int Angular = SynchronizedObjectData.CHANGE_MASK_ANGULAR_VELOCITY;
        private const int Velocity = Linear | Angular;
        internal const int MaxExtra = 64;
        // Room for the tick header, array length, RPC, message and batch envelopes.
        internal const int Reserve = 128;
        private readonly Dictionary<ushort, ushort> pending = new Dictionary<ushort, ushort>(32);

        internal void Clear() => pending.Clear();
        internal void Forget(ulong id)
        {
            if (id <= ushort.MaxValue) pending.Remove((ushort)id);
        }

        // The B1572 serializer writes two bytes for every selected scalar.
        private static int TripleBytes(int bits) =>
            2 * ((bits & 1) + ((bits >> 1) & 1) + ((bits >> 2) & 1));

        internal static int RecordBytes(int mask)
        {
            int rotation = (mask & 8) == 0 ? 0 : ((mask & 1024) != 0 ? 8 : 4);
            return 4 + TripleBytes(mask) + rotation + TripleBytes(mask >> 4)
                + TripleBytes(mask >> 7) + ((mask >> 11) & 1);
        }

        internal void Process(List<SynchronizedObjectData> deltas, List<SynchronizedObjectData> reliables,
            int mtu, bool apply, ref Traffic stats)
        {
            int baseBytes = 0;
            for (int i = 0; i < deltas.Count; ++i)
                baseBytes += RecordBytes(deltas[i].ChangeMask);
            int available = Math.Min(MaxExtra, Math.Max(0, mtu - Reserve - baseBytes));
            int extra = 0;
            for (int i = 0; i < deltas.Count; ++i)
            {
                var data = deltas[i];
                ushort id = data.NetworkObjectId;
                pending.TryGetValue(id, out ushort previous);
                // Remember only Puck's native bits. Missed LOD ticks have no
                // delta, so they do not consume the repeat opportunity.
                pending[id] = (ushort)(data.ChangeMask & Velocity);
                int missing = previous & ~data.ChangeMask;
                if (missing == 0) continue;

                int linear = TripleBytes(missing >> 4);
                int angular = TripleBytes(missing >> 7);
                if (extra + linear + angular > available)
                {
                    stats.SkippedBytes += angular;
                    angular = 0;
                    missing &= Linear;
                    if (extra + linear > available)
                    {
                        stats.SkippedBytes += linear;
                        continue;
                    }
                }
                if (apply && missing != 0)
                {
                    // WithComponentMask retains the current quantized fields,
                    // including fields absent from this tick's native mask.
                    data.ChangeMask |= (ushort)missing;
                    deltas[i] = data;
                }
                extra += linear + angular;
                stats.LinearBytes += linear;
                stats.AngularBytes += angular;
            }

            // Native full/sleep records supersede every pending field. Also
            // handles a full record duplicated into deltas by another mod.
            for (int i = 0; i < reliables.Count; ++i)
            {
                var data = reliables[i];
                pending.Remove(data.NetworkObjectId);
                baseBytes += RecordBytes(data.ChangeMask);
            }
            stats.BaseBytes += baseBytes;
            stats.MaxExtra = Math.Max(stats.MaxExtra, extra);
            stats.Ticks++;
        }
    }
}
