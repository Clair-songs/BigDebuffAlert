<img src="images/icon.png" width="96" align="right" alt="BigDebuffAlert icon">

# BigDebuffAlert

A [Dalamud](https://github.com/goatcorp/Dalamud) plugin for Final Fantasy XIV that:

- **makes your own buffs and debuffs bigger** on the target bar, so your DoTs stand out from everyone else's;
- **plays a warning sound** a few seconds before one of your DoTs runs out.

## Install

1. In game, type `/xlsettings` and open the **Experimental** tab.
2. Under **Custom Plugin Repositories**, add this URL, tick **Enabled**, then press **Save and Close**:

   ```
   https://raw.githubusercontent.com/Clair-songs/BigDebuffAlert/main/pluginmaster.json
   ```

3. Open the plugin installer (`/xlplugins`), search for **BigDebuffAlert** and install it.

Open the settings with `/bdalert` (or `/bigdebuffalert`).

## What it does

**Bigger icons.** The game lists your own statuses first on the target bar. BigDebuffAlert scales those up (1x to 3x) and moves the second row down so nothing overlaps. It works with both the merged target bar and the separate status frame. If [BigPlayerDebuffs](https://github.com/rgd87/BigPlayerDebuffs) is also running, this part pauses so the two don't fight; turn one of them off.

**Warning sound.** When one of your DoTs drops below the time you pick (3 s by default), you hear a sound once. Refresh it and it's ready to warn again.

- Seven built-in sounds, or the game's own `<se.1>` to `<se.16>`.
- Watch your target, your target and focus target, or every enemy you've hit.
- Optional sound when a DoT falls off.
- No list of DoTs to keep up to date: every debuff you use shows up in the settings with its icon, and you can untick any of them or give each its own sound. Debuffs shorter than 10 s start unticked.
- Off in PvP by default.

**Extras (off by default):** a countdown tick every second after the warning, and only one sound when several DoTs run low together.

BigDebuffAlert only reads what's already on your screen (the target's status timers) and turns it into a sound. It never acts for you.

## Building

You need the .NET 10 SDK and Dalamud installed through XIVLauncher.

```
dotnet build -c Release
```

The plugin lands in `bin/Release/BigDebuffAlert/`. To try it in game, add `bin/Release/BigDebuffAlert.dll` under **Dev Plugin Locations** in `/xlsettings`.

## License

[GNU AGPL-3.0](LICENSE). BigDebuffAlert was inspired by BigPlayerDebuffs by d87 but shares none of its code.
