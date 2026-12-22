# Multiplayer

Up to four people play 1v1, 2v2 or free for all, and computers can take empty seats.

## How it works

Every PC runs the whole simulation. Only orders travel, so a match needs a few KB per second whatever the army sizes.

* The interface gives orders to `World.Orders`. In an online match they go to the host as `PlayerCommand` data.
* The host puts all orders into numbered turns, one per simulation step (15 per second), and sends each turn to everyone.
  Every PC, the host included, carries out the same orders in the same step (`Simulation/Net/NetGame.cs`).
* Each PC keeps a few turns in hand to hide uneven delivery: more on a shaky connection, fewer on a steady one.
* Every 30 steps each PC sends a checksum of its battle to the host. A PC that differs is dropped, and the computer plays on
  for it.
* The simulation must give the same result on every PC. It uses its own sine, cosine and arctangent (`SMath`), its own
  random numbers and no engine code. **Interface code must never change the simulation or use `World.Rng`**, only
  give orders.

| What happens | Result |
|---|---|
| A PC is slow or silent | The others see who they wait for. The host can go on without it after 3 seconds; after 45 it is dropped |
| A connection is lost | The computer takes over that side |
| Somebody quits | With a teammate the computer takes over, otherwise the side surrenders |
| The host leaves | The match ends; the others can play on against the computer |
| Different builds | The host refuses the player with a message |

## Connections

`INetLink` carries messages between the host and the others.

* **Same network:** `TcpNetLink`, a direct connection on TCP port 47615. Windows may ask the host to allow it.
* **Internet:** `OnlineLink`, through Unity Relay and Unity Transport. The game sends only orders, so it uses the transport
  directly instead of a netcode package that syncs objects. It is compiled in when the package
  `com.unity.services.multiplayer` is installed, and needs a project linked to Unity Cloud:
  **Edit > Project Settings > Services** in the Unity Editor. The link is stored in `ProjectSettings/ProjectSettings.asset`.

## Trying it with two copies on one PC

```bat
AuriteFront.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -netTest C:\Temp\net -netRole host
AuriteFront.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720 -netTest C:\Temp\net -netRole join
```

Both play by themselves, write logs with checksums that must agree, save screenshots and quit. Add `-netOnline` to both and
`-onlineProfile second` to the second one to go through Unity Relay. Use an empty folder each time.
