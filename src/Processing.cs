using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace PuckNetBoost
{
    internal static class Mesh
    {
        // The opening torso solve is overwritten in all three branches
        // that rotate a bone. Leave the original head/torso branches intact.
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var solve = AccessTools.Method(typeof(VectorMath), nameof(VectorMath.GetLocalLookRotation));
            var torso = AccessTools.Field(typeof(PlayerMesh), "torsoBone");
            if (code.Count < 5 || code[0].opcode != OpCodes.Ldarg_0 || !code[1].LoadsField(torso)
                || code[2].opcode != OpCodes.Ldarg_1 || !code[3].Calls(solve)
                || code[4].opcode != OpCodes.Stloc_0 || code.Count(c => c.Calls(solve)) != 4)
                throw new System.InvalidOperationException("PlayerMesh.LookAt");

            // Keep the existing labels, exception boundaries and local initialization.
            for (int i = 0; i < 3; ++i)
            {
                code[i].opcode = OpCodes.Nop;
                code[i].operand = null;
            }
            code[3].operand = AccessTools.PropertyGetter(typeof(Quaternion), nameof(Quaternion.identity));
            return code;
        }
    }

    internal static class Audio
    {
        internal static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var read = AccessTools.PropertyGetter(typeof(StickPositioner), nameof(StickPositioner.BladeTargetPosition));
            var indexes = Enumerable.Range(0,code.Count).Where(i => code[i].Calls(read)).ToArray();
            if (indexes.Length != 3 || indexes.Any(i => code[i-1].opcode != OpCodes.Ldarg_0))
                throw new System.InvalidOperationException("StickPositioner.UpdateAudio");
            var cached = generator.DeclareLocal(typeof(Vector3));
            foreach (int i in indexes.Skip(1))
            {
                code[i-1].opcode = OpCodes.Nop;
                code[i].opcode = OpCodes.Ldloc;
                code[i].operand = cached;
            }
            code.InsertRange(indexes[0]+1, new[] { new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Stloc, cached) });
            return code;
        }
    }
}
