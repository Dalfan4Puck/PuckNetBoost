using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace PuckNetBoost
{
    internal static class Masks
    {
        // First integer delta exceeding the stock threshold at each B1572 quantization scale.
        internal static ushort Position(ref SynchronizedObjectData a, ref SynchronizedObjectData b)
            => (ushort)((Math.Abs(a.X-b.X) >= 3 ? 1 : 0) | (Math.Abs(a.Y-b.Y) >= 2 ? 2 : 0) | (Math.Abs(a.Z-b.Z) >= 2 ? 4 : 0));

        internal static ushort Linear(ref SynchronizedObjectData a, ref SynchronizedObjectData b)
            => (ushort)((Math.Abs(a.Vx-b.Vx) >= 17 ? 16 : 0) | (Math.Abs(a.Vy-b.Vy) >= 17 ? 32 : 0) | (Math.Abs(a.Vz-b.Vz) >= 17 ? 64 : 0));

        internal static ushort Angular(ref SynchronizedObjectData a, ref SynchronizedObjectData b)
            => (ushort)((Math.Abs(a.Ax-b.Ax) >= 33 ? 128 : 0) | (Math.Abs(a.Ay-b.Ay) >= 33 ? 256 : 0) | (Math.Abs(a.Az-b.Az) >= 33 ? 512 : 0));

        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var compare = AccessTools.Method(typeof(SynchronizedObjectData), "GetAxisChangeMask");
            if (code.Count(c => c.Calls(compare)) != 3) throw new InvalidOperationException("GetChangeMask");
            Replace("GetPosition", 0.002f, 1, nameof(Position));
            Replace("get_LinearVelocity", 0.05f, 16, nameof(Linear));
            Replace("get_AngularVelocity", 0.1f, 128, nameof(Angular));
            return code;

            void Replace(string getter, float threshold, int bit, string helper)
            {
                var method = AccessTools.Method(typeof(SynchronizedObjectData), getter);
                int i = code.FindIndex(c => c.Calls(method)) - 1;
                if (i < 0 || i+8 >= code.Count || code[i].opcode != OpCodes.Ldarg_0 ||
                    code[i+2].opcode != OpCodes.Ldarga_S || !code[i+3].Calls(method) ||
                    !Equals(code[i+4].operand, threshold) || !code[i+5].LoadsConstant(bit) ||
                    !code[i+6].LoadsConstant(bit*2) || !code[i+7].LoadsConstant(bit*4) || !code[i+8].Calls(compare))
                    throw new InvalidOperationException(getter);
                // Leave the original two struct addresses on the stack. Preserve labels.
                for (int j=1; j<8; j++)
                {
                    if (j == 2) continue;
                    code[i+j].opcode = OpCodes.Nop;
                    code[i+j].operand = null;
                }
                code[i+8].operand = AccessTools.Method(typeof(Masks), helper);
            }
        }
    }
}
