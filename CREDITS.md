# Credits for the bundled server mods

Everything in `payload/mods/` is an UnrealScript package the server loads. Players who join
get the client-side ones downloaded automatically.

## Community mods by other authors

Shared here with thanks so a host gets a working server in one step. All credit and rights
stay with their authors. If you're one of them and want something changed or removed,
open an issue.

| File | What it is |
|---|---|
| `promod_v1rc7_b3.u` | **ProMod** for Tribes: Vengeance, by the ProMod authors. The competitive ruleset the community plays. |
| `xStats_c1.u` | **xStats** midair and accolade stats, by the xStats authors. This is a modified build: midair distance is measured from where the disc was fired rather than where the shooter is when it lands, and it adds Long Shot accolades. Renamed from `xStats_b2` so it can't clash with the original on other servers. |
| `TribesVengeanceServerStatus.u` | Match stats reporter for [stats.tribesrevengeance.net](http://stats.tribesrevengeance.net), by jkelin, built unchanged from [jkelin/TribesVengeanceServerStatus](https://github.com/jkelin/TribesVengeanceServerStatus). Server-side only. |

The settings templates in `payload/settings/` were assembled from the community's best-run
servers (Merc's settings among them) and tuned by the community's admins.

## Mods written for this tool

| File | What it does |
|---|---|
| `LagComp.u` | lag compensation for projectiles, so players up to ~150 ms ping hit what they aim at |
| `MoveRate.u` | fixed client move rate (120/s by default) for smoother play with many players, plus weapon-switch prediction |
| `ServerTick.u` | applies the server's own `set` command list (weapon values, hitboxes) on every map and measures the real tick rate |
| `NoFog.u` | reduced fog (light haze by default; players can toggle levels in game) |
| `QuickAdmin.u` | fast in-game admin panel (the stock one stalls loading the map list) |
| `BucklerDisc.u` | the buckler can deflect discs (idea from Oak) |
| `SuperTank.u` | super vehicles: a jump tank with boosted jump thrusters, and a super rover |
| `TestPanel.u` | admin-only slider panel (F7) for tuning damage, health, ammo and more on a live server |
