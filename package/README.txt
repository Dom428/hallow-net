HALLOW NET 1.1.1 - what your connection is really doing, for gamers on Windows 11

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

WHAT'S NEW IN 1.1.1
- Cleaner wording: Hallow's own names on everyday screens; the parts that power it are listed under Settings > About

WHAT'S NEW IN 1.1
- A cleaner, calmer look matching Hallow Hub: page tabs along the top, Diagnose now, More (...) and Settings on the right,
  four tiles on the Overview (download, upload, ping, packet loss) with small graphs, a slim status bar at the bottom with the
  check's progress and the live numbers, quieter buttons and cards, and the same look in light and dark.

WHAT IT SHOWS
- Overview: live download / upload for the adapter facing the internet and every other adapter; Wi-Fi signal, band, channel and
  link speed (the network's name only if you tick "Show the Wi-Fi network's name"); Ethernet link speed; Hallow VPN and Hallow
  Torrents if they run.
- Apps: which apps are online right now. Click one for the addresses it talks to ("Look up names" asks your DNS only when clicked).
- Ping: your router, your DNS server, a public target (1.1.1.1 - change it or switch it off) and the game's server while a game
  runs - typical (p50), 95th percentile, jitter, loss and spikes.
- Diagnose: "Is it my Wi-Fi, my internet or the game?" - one click, 20 seconds, an answer in plain words.
- Timeline and History: spikes, loss and big downloads, and 24 hours of ping / loss / speed per minute.

ALERTS NEVER POP UP OVER A GAME
While a game or any full-screen app runs, alerts wait on the Timeline; you get one summary when the game ends. You can also choose
"only a summary after games" or "no alerts at all".

PER-APP BANDWIDTH (OPTIONAL, OFF BY DEFAULT)
Windows only tells administrators how much each app sends. If you switch this on in Settings, Hallow Net starts a small helper
through Windows' normal permission prompt - every time it starts, never silently, no service, no driver. The helper reads Windows'
network counters per app and passes only numbers to Hallow Net over a private pipe only your account can open. It stops when Hallow
Net closes. Without it you still see which apps are online, all speeds per adapter, and every ping.

PRIVACY
- Everything stays on this PC. History is numbers per minute (%LOCALAPPDATA%\HallowNet) - no addresses, no names.
- The only packets Hallow Net sends are pings (router, DNS, the public target, the game's server), a name lookup when you click
  "Look up names", and the daily update check on GitHub.
- Other Hallow apps only see numbers - never an address, a Wi-Fi name or an app name.
- Hallow Net never changes a network setting, firewall rule or adapter, and never turns on location access.

UNINSTALL
Windows Settings > Apps > Hallow Net > Uninstall. The history is always removed.

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
