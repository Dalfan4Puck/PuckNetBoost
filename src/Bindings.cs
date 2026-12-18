using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace PuckNetBoost
{
    internal sealed class Binding
    {
        internal readonly MethodInfo Target, Patch;
        internal Binding(Type type, string name, Type hook, string patch = "Transpiler")
        {
            Target = AccessTools.DeclaredMethod(type, name) ?? throw new MissingMethodException(type.Name, name);
            Patch = AccessTools.DeclaredMethod(hook, patch) ?? throw new MissingMethodException(hook.Name, patch);
        }
    }

    internal static class Bindings
    {
        internal static readonly string[] Controls = {
            "Move", "RaycastOriginAngle", "BladeAngle", "LookAngle", "Slide", "Sprint",
            "Track", "Look", "ExtendLeft", "ExtendRight", "LateralLeft", "LateralRight"
        };

        internal static IEnumerable<Binding> All()
        {
            foreach (string name in Controls)
                yield return new Binding(typeof(PlayerInput), "Client_" + name + "InputRpc", typeof(Relay));
            foreach (string name in new[] { "Move", "RaycastOriginAngle" })
                yield return new Binding(typeof(PlayerInput), "Server_" + name + "InputRpc", typeof(Commit));
            yield return new Binding(typeof(PlayerInput), "OnNetworkDespawn", typeof(Despawn), "Prefix");
            yield return new Binding(typeof(PlayerBody), "ApplyInputs", typeof(BodyRead), "Postfix");
            yield return new Binding(typeof(Movement), "FixedUpdate", typeof(MovementRead), "Prefix");
            yield return new Binding(typeof(StickPositioner), "FixedUpdate", typeof(AimRead), "Postfix");
            yield return new Binding(typeof(Stick), "Server_UpdatePidControllers", typeof(StickRead), "Prefix");
            yield return new Binding(typeof(SynchronizedObjectData), "GetChangeMask", typeof(Masks));
            yield return new Binding(typeof(PlayerMesh), "LookAt", typeof(Mesh));
            yield return new Binding(typeof(StickPositioner), "UpdateAudio", typeof(Audio));
            yield return new Binding(typeof(SynchronizedObjectSendPlanner), nameof(SynchronizedObjectSendPlanner.Plan), typeof(VelocityHooks.PlanPatch), "Postfix");
            yield return new Binding(typeof(SynchronizedPlayerState), nameof(SynchronizedPlayerState.Forget), typeof(VelocityHooks.ForgetPatch), "Prefix");
            yield return new Binding(typeof(SynchronizedPlayerState), nameof(SynchronizedPlayerState.Dispose), typeof(VelocityHooks.DisposePatch), "Prefix");
            yield return new Binding(typeof(SynchronizedObjectManager), nameof(SynchronizedObjectManager.Server_ForceSynchronizeClientId), typeof(VelocityHooks.ForcePatch), "Prefix");
        }
    }
}
