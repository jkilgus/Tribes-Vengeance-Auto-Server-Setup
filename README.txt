Tribes: Vengeance - Server Host 1.0.5
=====================================

One program that sets up and runs a dedicated Tribes server with all of our
fixes and the best network settings built in: the same server we run live.
You pick a few options in a window, it sets everything up, and it starts.

It's one file, TribesServerHost.exe. No PowerShell, no batch files, nothing
to install (it uses the .NET 4.8 that's part of Windows 10 and 11).


What you need
- A Windows 10 or 11 PC with Tribes: Vengeance installed.
- The game port open to the internet for outside players (UDP 7777 by
  default), forwarded on your router to this PC.


Quick start
1. Unzip, then double-click TribesServerHost.exe.
2. It finds your Tribes install by itself (or click Browse and pick the
   folder with Program and Content in it).
   - Install outside Program Files: "Run the server from that folder" is
     quickest.
   - Install inside Program Files: it picks "Make a separate server copy"
     (for example C:\TribesServer), because Windows hides files a server writes
     in Program Files.
3. Type a server name, pick ProMod or Vanilla, tick the fixes you want. The
   defaults are what we run.
4. Click "Save and start". The status line turns green (RUNNING) and the
   server's messages show at the bottom. When it says "The server is up",
   players can join. It shows up in the in-game server list by itself.
5. On your router, forward UDP 7777 (or the port you chose) to this PC.

The server runs in the background: you can close the window and it keeps
going. Open the program again to see how it's doing, change settings or stop
it.


Windows warnings you may see (normal for a free community tool)
- "Windows protected your PC" (SmartScreen): the program isn't signed with a
  paid certificate. Click "More info", then "Run anyway". If you downloaded a
  zip, you can also right-click the zip, Properties, tick "Unblock" first.
- One permission prompt (UAC) when you tick "Start with Windows": that's the
  only step that needs administrator rights. It sets up a Windows task and
  firewall rules for the game, and nothing else. Say no and the server still
  runs; it just won't come up by itself after a reboot.
- On Windows 11 with "Smart App Control" switched on, unsigned programs are
  blocked outright. Most PCs have it off.
The full source code is in the source folder, so anyone can check what it
does, and rebuild it with build.bat (uses the compiler built into Windows).


The options
- Server name, players, port, password: the basics. Blank password = public.
- ProMod or Vanilla:
    ProMod   the competitive setup: promod hitboxes, weapon values and packs.
             Needs the promod pack in Program\Bin (promod_v1rc7.u,
             meta_cracked.u, AutoExec.u). If they're missing the window says
             so; get the promod pack from the community download, or use Vanilla.
    Vanilla  the original game's weapons, armor, packs and vehicles.
- Fixes and extras:
    Reduced fog       see across the whole map instead of into fog. Players still
                      step through no fog / a light haze / the map's own fog with
                      F11; light haze is the default. Server only. Untick to turn
                      the no-fog mod off entirely.
    Lag compensation  moves a player's shots forward by half their ping, so
                      there's much less need to lead a target. Server only.
    Move rate         how many times a second each player's game sends its
                      movement. 120 is smooth with a full server.
    Weapon switch     weapons come up on your screen the instant you switch,
    lag fix           instead of after a round trip to the server. Needs move rate
                      on. Server only.
    Buckler deflect   a held buckler bounces discs back for 25 energy.
    Super tank/rover  deployed repair stations drop a super vehicle.
    Test panel        admins press F7 for sliders that tune weapons live.
    xStats            midair, headshot and long-shot points (ProMod only).
    Stats to website  reports this server and its players to the leaderboard at
                      stats.tribesrevengeance.net at the end of each match.
                      Server only; players download nothing.
    Instant weapon    the spinfusor, grenade launcher, mortar, blaster and
    switch            burner can fire as soon as you switch to them (the
                      game's own wait is 0.3 s). Server only.
    Fast admin        the in-game admin panel (Esc > Admin) shows its map list at
    panel             once instead of scanning every installed map first, which
                      on a big map collection froze the game and stalled the
                      connection online. Works in ProMod and Vanilla. Server
                      only; players download it like any other server package.
- Tick rate: how often a second the server updates the game. 140 is fine (the
  game caps at 120). Lower it only if the messages say the PC can't keep up.
- Fast downloads (optional): players get mods and maps over the web instead of
  the game's slow ~5 KB/s. Put in the address players use to reach this PC,
  like http://your-address:7780/ , forward that TCP port on the router, and
  press "Make download files" once (again after adding maps or mods).
  If it can't be reached, players just download the slow way.
- Map rotation: played top to bottom (Move up / Move down). ProMod starts with
  our 17 community maps, Vanilla with the 11 stock CTF maps; every other map in
  your game folder is listed too. Maps that aren't there are skipped.
- Start with Windows: the server comes up on its own after a reboot, before
  anyone signs in. Either way it restarts itself after a crash, and stops
  (saving the log) if it crashes 3 times in a row or gets stuck changing maps.


The separate server copy
It copies only what a server uses. The single-player missions (SP-* maps and
the textures only they use), movies and caches are left out, which saves
gigabytes. It checks the free space first and tells you if it won't fit,
before copying anything. Short on space? Tick "Copy only the maps in the
rotation" (players can then vote only those maps), or pick another drive.
A copy that got stopped picks up where it left off.


Packages the server doesn't use
A server kicks a player with "corrupt game files" at map change when it holds
a package that player also has loaded in a different version: typically client
add-ons (FlagHUD, PingHUD, SpeedBar and the like, or *_old backups) that came
along when the server folder was copied from someone's game, or promod files
on a Vanilla server. So on every save the program moves anything in
Program\Bin that the server doesn't use (not a game file, not our mods, not
named by the settings or needed by a map) into unused-packages\. Nothing is
deleted. A separate server copy leaves them out from the start. When running
from a folder you might also play from, it asks first. Switching back to
ProMod brings the promod files back by itself.


The buttons
  Save and start      saves, then starts (or restarts) the server
  Save only           saves; restart the server to use the new settings
  Stop server         stops it
  Check maps          loads every map in the rotation once and says which work
  Make download files makes the compressed files for fast downloads
  Admin password      shows the admin login (adminlogin Admin <password> in the
                      game console). It's in settings\admin-password.txt.
  Open server folder


The files it writes in the server folder (all plain text, edit by hand if you like)
  settings\server.txt     name, players, port, mode, fixes, downloads, maps
  settings\commands.txt   the weapon and hitbox values. If you edit it, the
                          program keeps your edits (switching ProMod/Vanilla
                          saves your old file next to it first).
  settings\*.ini          the settings for each mod (edits are kept too)
  logs\server-output.txt  what the server's been saying
  logs\*.log              the game's log from each crash or failed map
  TribesServerHost.exe    a copy of this program, which the Windows task runs
  unused-packages\        packages moved out of Program\Bin (see above)
The game's own ini files in Program\Bin are written fresh from these at every
start, so a setting that went wrong can't stick.


For scripts and old hands
  TribesServerHost.exe --run             run the server in this folder, no window
  TribesServerHost.exe --check           check every map (writes logs\server-output.txt)
  TribesServerHost.exe --make-downloads  make the fast-download files
The Windows task is named "Tribes Server - <server name>".
Upgrading a folder set up by the old script version (0.1 to 0.3): just run
this in it and press Save and start. Your settings are read in, the task is
switched over to the program, and the old .bat/.ps1 files can be deleted.


If something's wrong
- Players can't join from outside: forward the game's UDP port on the router
  (and the download TCP port if you use fast downloads). If Windows Firewall
  asks about TV_CD_DVD.exe, allow it.
- The server keeps restarting: it stops after three quick crashes and saves
  the log in the logs folder. Send that log along.
- It only runs when started from the window, not after a reboot: a few PCs won't
  run the game under the background (SYSTEM) account. Untick "Start with
  Windows" and start it from the window instead.
- Files in extras\linux-download-server let a Linux PC hand out the fast
  downloads instead (then put that PC in "Files are on another PC").
