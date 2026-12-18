# PuckNetBoost

A server-only networking mod for **Puck B1572**. One DLL handles input timing and recovery from missed velocity updates. Players can connect with an unmodified client.

[Download the B1572 beta](https://github.com/Dalfan4Puck/PuckNetBoost/releases/tag/v0.1.0-beta.1) · [Test results](#test-results) · [Build from source](#build-from-source)

## Install or upgrade

1. Stop the dedicated server. If you use **PuckResponsiveness** or **PuckVelocityRecovery**, move both standalone plugin folders outside `Plugins`. Disable any other copies of those mods. Keep the old folders for rollback.
2. Extract `PuckNetBoost-B1572.zip` in the server root. Check that the DLL is at `Plugins/PuckNetBoost/B1572/PuckNetBoost.dll`.
3. Start the server and check `Logs/Puck.log` for `[PuckNetBoost] B1572 enabled. 26 hooks, 12 input relays`. The plugin checks for existing copies of the two standalone components before patching.
4. Skate and move the stick for at least 30 seconds. The first 12 seconds after the first eligible movement or aim input use stock relay timing. Look for `[PuckNetBoost] Calibration complete` when immediate local execution begins.

For rollback, stop the server, move `PuckNetBoost` out of `Plugins`, restore any previously used standalone plugins and start the server. The mod patches game methods in memory and makes no persistent changes to game settings.

## How it works

**Input timing.** After Puck validates an eligible input, the server runs its own copy of the relay immediately. Remote recipients and message formats stay the same. This applies to twelve continuous controls for human players in play. Jump, dash and other one-shot actions keep their normal behavior. It reduces processing delay after an input reaches the server. Network round-trip time still depends on the connection.

**Velocity recovery.** When a velocity component changes, the next eligible movement update for that object can carry its current value one extra time. If the first update was lost, this gives the client another chance to receive the correction before the next full state. The mod uses existing updates and sends no additional RPCs. If an object has no next delta or the packet has insufficient room, there may be no repeat.

The limit is **64 extra bytes per recipient per tick**, with 128 bytes reserved for message overhead. The mod prioritizes linear velocity over angular velocity and clears pending repeats on full state, sleep, forced synchronization and despawn. Bot traffic is modeled only.

**Server processing.** The mod compares quantized position and velocity fields directly when selecting changed components. It also avoids redundant torso calculations and repeated blade position reads. Physics rate and client interpolation remain under the game's control.

## Test results

The combined beta passed **948,679 assertions** in the offline test suite. The Harmony tests emitted **26 distinct hooks** against copies of B1572 game methods. The optimized change mask matched the original across **3,993,819 consecutive pose pairs** from six local recordings in both rotation modes. In a simulated 100 Hz landing with the update at tick 10 dropped, the extra two bytes restored vertical velocity at tick 11. The stock planner restored it at tick 100.

The following live numbers come from the two standalone components running together on a one-player test server **before packaging them into one DLL**. The server alternated from 12 seconds of stock relay timing to 13 seconds of immediate execution. These are mean times from validated input to the named processing step. They overlap and should not be added.

| Server step | Stock | Immediate | Time saved |
| --- | ---: | ---: | ---: |
| Input field update | 4.19 ms | 0.01 ms | 4.18 ms |
| Stick target update | 6.31 ms | 2.20 ms | 4.11 ms |
| Movement refresh | 7.27 ms | 3.36 ms | 3.91 ms |

In a separate active minute, the velocity repeats added about 296 bytes/second for one client. The peak was 20 bytes in a tick. These figures exclude packet headers. Bandwidth depends on player count and motion. The combined DLL still needs live testing. These measurements do not establish a frame rate or ping improvement.

### Reading the logs

- `stock` and `immediate` report cumulative mean time and sample count for input writes (`commit`), movement (`moveRead`) and aim (`aimRead`).
- `cadence` reports server frame and physics timing. The game can run multiple physics steps in a frame.
- `velocity client` reports extra bytes per second (`extraBps`), the largest addition per tick (`peakB`) and bytes left out for lack of room (`skippedB`). Use `bot-model` lines only as estimates.

For a comparison, repeat the same skating and stickhandling drill through both timing phases. Check the client's Advanced debug overlay for tick gaps, loss, timeline snaps and extrapolation. A server tick count alone cannot confirm what a player sees.

## Build from source

Use the .NET 9 SDK and Windows PowerShell 5.1 with your own matching B1572 game assemblies. Run this command from the repository root on a machine with Puck installed in its default Steam location.

```powershell
.\Build-Beta.ps1
```

For a custom install or a separate dedicated server build, pass the client game root and the directory containing the server copies of `Puck.dll`, `Puck.Core.dll` and `Unity.Netcode.Runtime.dll`. The remaining Unity and Harmony references come from the client.

```powershell
.\Build-Beta.ps1 -GameDir 'D:\Games\Puck' -PuckManaged 'D:\Server\Puck_Data\Managed'
```

The script builds an optimized Debug test DLL without symbols, runs the tests, then verifies the single DLL in `artifacts/PuckNetBoost-B1572.zip` against the build. Game assemblies and recordings are excluded.

For the optional recorded-motion check, pass `-TraceDirectory` with a folder of `*.puckreplay.trace` files. The binary format is little-endian. Start with a 32-bit integer sample rate of 30. Each frame contains a 32-bit tick number and 32-bit object count. Each object contains a 16-bit unsigned ID followed by 13 single-precision values for position (XYZ), rotation (XYZW), linear velocity (XYZ) and angular velocity (XYZ).
