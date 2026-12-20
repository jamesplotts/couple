# Couple

A Railroader 0.6 mod: right-click a car, pick **Couple**.

Select an engine, right-click any car, and pick **Couple** from the menu. The engine's Auto Engineer takes the shortest route to whichever free end of the car is nearer by track (going round by switches and reversing as needed) and couples to it, as if you'd placed a coupling waypoint on the car yourself.

It works with the engine's whole train: the route is planned for the entire consist (its full length, through switches and reversals), and whichever end of the train comes up to the car couples to it. When pulling a consist of cars and the car could go on either end without a major detour, it's added to the far end of the consist rather than the engine's end; light locomotives (including a steam engine with its tender) simply take the shortest route.

- If the engine's train is right up against the car, it first pulls about 6 m away, then comes back to couple.
- It keeps the speed the Auto Engineer already has, or 15 mph if it was off.
- The menu item only shows when an engine is selected and the car isn't already in its train.
- If neither end can be reached, the console says why.

![Couple on a car's right-click menu](docs/menu.png)

## Changelog

### 0.1.2 (2026-12-20)
- Restore the locomotive's previous Auto Engineer speed limit after a 6 m pull-away maneuver instead of leaving it stuck at 5 mph.

### 0.1.1 (2026-12-19)
- Treat a steam locomotive + tender (or MU'd locomotives with no freight/passenger cars) as a light engine instead of a consist, so Couple takes the shortest route instead of sending a light steam locomotive kilometers away to a wye to couple tender-first.
- Cap the consist-end preference detour (up to 2.5× train length, clamped to 500–1000 m) so trains with cars behind them also avoid multi-kilometer wye detours when the engine end is right next to the target car.

### 0.1.0 (2026-12-12)
- Initial release.

## Install

1. In Railroader, turn on **Preferences > Features > Experimental > Allow Unsafe DLL Mods**, then restart the game.
2. Unzip into `Documents\Railroader\Mods\` (you should get `Mods\Couple\`).
3. On the main menu, open **Mods** and enable Couple.

## Building

Copy `Paths.user.example` to `Paths.user`, set `GameDir`, then `dotnet build Couple/Couple.csproj` (`-c Release` makes `bin/Couple_<version>.zip`).

## License

MIT
