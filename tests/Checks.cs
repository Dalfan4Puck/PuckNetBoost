using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using PuckNetBoost;
using Unity.Netcode;
using System.Diagnostics;

internal static partial class Checks
{
    private static int checks;
    internal static void Require(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        ++checks;
    }

    static void Main(string[] args)
    {
        var dirs = Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(a => a.Key == "GameManaged" || a.Key == "PuckManaged").ToDictionary(a => a.Key, a => a.Value);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            foreach (var dir in new[] { dirs["PuckManaged"], dirs["GameManaged"] })
            {
                var path = Path.Combine(dir, name.Name + ".dll");
                if (File.Exists(path)) return context.LoadFromAssemblyPath(path);
            }
            return null;
        };
        UnitChecks();
        VelocityChecks();
        PluginChecks();
        if (args.Contains("--projection")) Projection.Run();
        Console.WriteLine($"PASS: {checks} assertions");
        foreach (string path in args.Where(arg => !arg.StartsWith("--")))
            Bench.Run(path, args.Contains("--model-100"));
    }

    private static void PluginChecks()
    {
        var plugin = typeof(PuckNetBoost.Plugin);
        Require(typeof(IPuckPlugin).IsAssignableFrom(plugin), "native plugin");
        var dependencies = plugin.Assembly.GetReferencedAssemblies().Select(a => a.Name);
        Require(!dependencies.Any(n => n == "PuckResponsiveness" || n == "PuckVelocityRecovery"), "standalone DLL");
        string root = Directory.CreateTempSubdirectory("PuckNetBoostTests-").FullName;
        try
        {
            Require(!PuckNetBoost.Plugin.HasLegacyPlugin(root, _ => false), "clean install");
            foreach (string name in new[]{"PuckResponsiveness","PuckVelocityRecovery"})
            {
                string dir = Directory.CreateDirectory(Path.Combine(root,name,"B1572")).FullName;
                string dll = Path.Combine(dir, name + ".dll");
                File.WriteAllBytes(dll, Array.Empty<byte>());
                Require(PuckNetBoost.Plugin.HasLegacyPlugin(root, _ => false), "legacy folder " + name);
                File.Delete(dll);
                Require(!PuckNetBoost.Plugin.HasLegacyPlugin(root, _ => false), "empty folder");
            }
            foreach (string id in new[]{"dalf.puck.responsiveness","dalf.puck.velocityrecovery"})
                Require(PuckNetBoost.Plugin.HasLegacyPlugin(root, actual => actual == id), "active owner");
        }
        finally
        {
            foreach (string name in new[]{"PuckResponsiveness","PuckVelocityRecovery"})
            {
                var dir = Path.Combine(root, name, "B1572");
                File.Delete(Path.Combine(dir, name + ".dll"));
                if (Directory.Exists(dir)) Directory.Delete(dir);
                if (Directory.Exists(Path.Combine(root, name))) Directory.Delete(Path.Combine(root, name));
            }
            Directory.Delete(root);
        }
    }

    static void UnitChecks()
    {
        Console.WriteLine($"Game {typeof(SynchronizedObjectData).Module.ModuleVersionId}");
        var args = new RpcParams();
        args.Receive.SenderClientId = 25;
        var immediate = Relay.Select(args,true);
        Require(immediate.Send.LocalDeferMode == LocalDeferMode.SendImmediate, "local mode");
        Require(immediate.Receive.SenderClientId == 25 && immediate.Send.Target == args.Send.Target, "preserve route");
        Require(Relay.Select(args,false).Send.LocalDeferMode == LocalDeferMode.Default, "stock");
        args.Send.LocalDeferMode = LocalDeferMode.Defer;
        Require(Relay.Select(args,true).Send.LocalDeferMode == LocalDeferMode.Defer, "explicit defer");
        Require(Bindings.Controls.Length == 12 && Bindings.Controls.Distinct().Count() == 12, "controls");
        Require(!Bindings.Controls.Intersect(new[]{"Jump","Dash","Twist","Stop","Talk"}).Any(), "events");
        var stream = new PuckNetBoost.Stream();
        stream.Accept(1,false);
        stream.Accept(2,false);
        Require(stream.Read(3).Time == 0 && stream.Commit(4).Time == 1, "deferred FIFO");
        Require(stream.Commit(5).Time == 2 && stream.Read(6).Time == 2, "newest commit");
        Require(stream.Read(7).Time == 0 && stream.Commit(8).Time == 0, "no duplicates");
        stream.Accept(9,true);
        Require(stream.Commit(10).Immediate && stream.Read(11).Immediate, "fast");
        stream.Accept(12,false);
        Require(stream.Commit(13+Stopwatch.Frequency).Time == 0, "stale");
        // Every adjacent pair around the crossing, including the signed endpoints.
        foreach (var (range, threshold, crossing) in new[] { (25f,0.002f,3), (50f,0.002f,2), (100f,0.05f,17), (100f,0.1f,33) })
        {
            float prev = float.NegativeInfinity;
            for (int x = short.MinValue; x <= short.MaxValue; x++)
            {
                float a = NetworkUtils.DecompressShortToFloat((short)x,-range,range);
                Require(a > prev,"monotone");
                prev = a;
                for (int d = crossing-1; d <= crossing && x+d <= short.MaxValue; d++)
                {
                    float b = NetworkUtils.DecompressShortToFloat((short)(x+d),-range,range);
                    Require((b-a > threshold) == (d == crossing),"crossing");
                }
            }
        }
        var random = new Random(1572);
        short Code() => (short)random.Next(-32768,32768);
        short Next(short x) => (short)(x + random.Next(-40,41));
        for (int i=0;i<150000;i++)
        {
            var a = new SynchronizedObjectData { X=Code(),Y=Code(),Z=Code(),Vx=Code(),Vy=Code(),Vz=Code(),Ax=Code(),Ay=Code(),Az=Code() };
            var b = new SynchronizedObjectData { X=Next(a.X),Y=Next(a.Y),Z=Next(a.Z),Vx=Next(a.Vx),Vy=Next(a.Vy),Vz=Next(a.Vz),Ax=Next(a.Ax),Ay=Next(a.Ay),Az=Next(a.Az) };
            int patched = Masks.Position(ref a,ref b) | Masks.Linear(ref a,ref b) | Masks.Angular(ref a,ref b);
            Require(a.GetChangeMask(b,(i&1)==1) == patched, "stock axis mask");
        }
    }
}
