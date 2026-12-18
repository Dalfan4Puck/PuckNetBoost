using System;
using System.IO;
using System.Linq;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace PuckNetBoost
{
    public sealed class Plugin : IPuckPlugin
    {
        private const string Owner = "dalf.puck.netboost";
        private Harmony harmony;
        private Clock clock;

        // Native plugins can load in either order. Detect the original folders
        // before any patches are installed, and check live owners for renamed copies.
        internal static bool HasLegacyPlugin(string plugins, Func<string,bool> hasPatches)
        {
            foreach (string name in new[] { "PuckResponsiveness", "PuckVelocityRecovery" })
            {
                string dir = Path.Combine(plugins, name, "B1572");
                if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.dll").Any()) return true;
            }
            return hasPatches("dalf.puck.responsiveness") || hasPatches("dalf.puck.velocityrecovery");
        }

        public bool OnEnable()
        {
            if (harmony != null || !ApplicationManager.IsDedicatedGameServer) return true;
            if (ApplicationManager.Version != 1572)
            {
                Debug.LogWarning("[PuckNetBoost] Requires a B1572 dedicated server.");
                return false;
            }
            try
            {
                if (HasLegacyPlugin(Path.GetFullPath("Plugins"), Harmony.HasAnyPatches) ||
                    Harmony.HasAnyPatches(Owner))
                {
                    Debug.LogError("[PuckNetBoost] Another copy or a standalone component is installed. Remove duplicate server plugins and restart.");
                    return false;
                }

                var entries = Bindings.All().ToArray();
                harmony = new Harmony(Owner);
                VelocityHooks.Initialize();
                Metrics.Reset();
                foreach (var entry in entries)
                {
                    var patch = new HarmonyMethod(entry.Patch);
                    switch (entry.Patch.Name)
                    {
                        case "Transpiler": harmony.Patch(entry.Target, transpiler: patch); break;
                        case "Prefix": harmony.Patch(entry.Target, prefix: patch); break;
                        case "Postfix": harmony.Patch(entry.Target, postfix: patch); break;
                        default: throw new InvalidOperationException(entry.Patch.Name);
                    }
                }
                clock = new Clock();
                NetworkUpdateLoop.RegisterNetworkUpdate(clock, NetworkUpdateStage.EarlyUpdate);
                NetworkUpdateLoop.RegisterNetworkUpdate(clock, NetworkUpdateStage.FixedUpdate);
                Debug.Log($"[PuckNetBoost] B1572 enabled. {entries.Length} hooks, {Bindings.Controls.Length} input relays, " +
                          $"12s calibration, velocity repeat limit {VelocityHistory.MaxExtra} B per recipient per tick.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.LogError("[PuckNetBoost] Enable failed: " + ex);
                OnDisable();
                return false;
            }
        }

        public bool OnDisable()
        {
            if (harmony == null && clock == null) return true;
            try
            {
                if (clock != null)
                {
                    NetworkUpdateLoop.UnregisterNetworkUpdate(clock, NetworkUpdateStage.EarlyUpdate);
                    NetworkUpdateLoop.UnregisterNetworkUpdate(clock, NetworkUpdateStage.FixedUpdate);
                    clock = null;
                }
            }
            finally
            {
                try
                {
                    harmony?.UnpatchSelf();
                    harmony = null;
                }
                finally
                {
                    Metrics.Reset();
                    VelocityHooks.Shutdown();
                }
            }
            return true;
        }
    }
}
