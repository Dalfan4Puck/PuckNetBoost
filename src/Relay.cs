using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Unity.Netcode;

namespace PuckNetBoost
{
    internal static class Relay
    {
        internal static int Channel(MethodBase method, string prefix)
        {
            int channel = Array.FindIndex(Bindings.Controls, c => method.Name == prefix + c + "InputRpc");
            if (channel < 0) throw new InvalidOperationException(method.Name);
            return channel;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int channel = Channel(original, "Client_");
            var echo = AccessTools.DeclaredMethod(typeof(PlayerInput), "Server_" + Bindings.Controls[channel] + "InputRpc");
            var code = instructions.ToList();
            int at = code.FindIndex(c => c.Calls(echo));
            if (at < 2 || code.Count(c => c.Calls(echo)) != 1 || code[at].labels.Count != 0 ||
                !code[at-2].LoadsField(AccessTools.Field(typeof(RpcTarget), "Everyone")) ||
                !(code[at-1].operand is MethodInfo convert) || convert.Name != "op_Implicit" ||
                convert.ReturnType != typeof(RpcParams)) throw new InvalidOperationException(original.Name);

            // Only the validated broadcast call site. Keep the original handlers and wire format.
            code.InsertRange(at, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldc_I4, channel),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Relay), nameof(Route)))
            });
            return code;
        }

        private static RpcParams Route(RpcParams args, PlayerInput input, int channel)
        {
            if (args.Send.LocalDeferMode != LocalDeferMode.Default || !input.IsServer || !input.IsSpawned ||
                input.OwnerClientId == 0 || !ReferenceEquals(args.Send.Target, input.RpcTarget.Everyone)) return args;
            var player = input.Player;
            if (!player || player.IsBot || player.IsReplay || player.Phase != PlayerPhase.Play || !player.PlayerBody)
                return args;
            return Select(args, Metrics.Accept(input, channel));
        }

        internal static RpcParams Select(RpcParams args, bool immediate)
        {
            if (immediate && args.Send.LocalDeferMode == LocalDeferMode.Default)
                args.Send.LocalDeferMode = LocalDeferMode.SendImmediate;
            return args;
        }
    }

    internal static class Commit
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            int channel = Relay.Channel(original, "Server_");
            var code = instructions.ToList();
            var store = code.Single(c => c.opcode == OpCodes.Stfld && c.operand is FieldInfo f && f.Name == "ServerValue");
            code.InsertRange(code.IndexOf(store) + 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldc_I4, channel),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Metrics), nameof(Metrics.Committed)))
            });
            return code;
        }
    }
}
