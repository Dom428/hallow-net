HALLOW NET 1.7 - what your connection is really doing, for gamers on Windows 11

HOW TO INSTALL
1. Right-click the zip > Properties > tick "Unblock" > OK
2. Right-click the zip > Extract All
3. Double-click INSTALL.bat (no admin needed)

WHAT'S NEW IN 1.7
- A new look: neutral black or clean white, rounder corners, the pages as icons in a slim bar on the left (hover for the name).
  More and Settings are at the bottom of the bar; Diagnose now stays at the top right. Nothing else changed.

WHAT'S NEW IN 1.6
- Outage log for your internet provider (History > Outages): every time the internet stopped answering - when, how long, and whether
  your router still answered (then it's the modem or the provider's line) or not (then it's at home). Heavy packet loss is listed
  apart. 7, 30 or 90 days, with the time of day it happens most.
- Copy report, Save as text or Save as CSV: dates with time zone, lengths, how it was measured and how much was watched. No
  addresses, network names, apps or games in it.
- With a VPN connected, silence is listed apart as "Behind the VPN" (your line or the VPN's server - can't tell which) or "VPN
  trouble" (its server still answered). These are not in the totals and not held against your provider.
- The PC sleeping, the cable out or Wi-Fi off, a VPN connecting or dropping, or Hallow Net not running never
  count as an outage - shown as not watched.
- No new notifications. Switch it off in Settings > Privacy.
- Switches, tabs and option buttons work for screen readers and other accessibility tools.

WHAT'S NEW IN 1.5
- Upload bufferbloat (Diagnose > Under load > Check upload): the same check while your own upload runs - a cloud backup or a video
  upload. Its grade sits beside the download grade. Hallow Net never uploads anything itself.
- Checks under load are kept (the last 500, on this PC only) and the Diagnose page shows the grade over the weeks.
- On a network with only IPv6 to the internet (or only a shared carrier-grade NAT IPv4 address), the public target becomes
  2606:4700:4700::1111 instead of 1.1.1.1 - switch it off in Settings > Ping targets. An address you typed is never changed.
- The summary after a game has two buttons: Open Timeline and Run the check (Windows notifications only - the tray balloon can't
  carry buttons; clicking it opens the Timeline).

WHAT'S NEW IN 1.4
- Check under load (Diagnose > Under load): does your ping rise when something downloads (bufferbloat)? Start a big download
  yourself - a Steam update or a game install - then click Check under load. Hallow Net compares 20 quiet seconds (from just before
  the download, or measured first) with 30 seconds while it runs, and shows the rise and a grade: A under 5 ms, B under 30, C under
  60, D under 200, F 200 ms or more (or most pings lost). It says whether the rise starts at your router (Wi-Fi / home network) or
  beyond it (the internet line), and says so plainly when no download was running. No speed-test server; Hallow Net never
  downloads anything itself.

WHAT'S NEW IN 1.3
- Per-app history (History > Per app): which apps used your connection most, minute by minute, for the last 24 hours - the
  busiest 5 apps of every minute, as a chart and a list. OFF unless you switch it on (it stores app names); needs per-app
  bandwidth (the helper). Kept on this PC only; "Delete history" asks first and can be undone until Hallow Net closes.
- UDP game servers without the helper: when a game opens its match socket, the connection that opened with it is pinged as the
  likely match server (shown as a guess). Read-only - nothing touches the game.
- Settings notes when your account is in Windows' Performance Log Users group (detection only; the helper still asks Windows).

WHAT'S NEW IN 1.2
- Ping history per game (History > Per game): average, p95, loss and the worst session for every game you play, the worst
  times of day and the worst minutes, every session. Kept on this PC; switch it off in Settings > Privacy.
- Upload limits per app (Apps > an app > Limit uploads): a Windows QoS policy for that one program. It needs admin, so Hallow Net
  explains it first and Windows asks; it ends by itself when Windows restarts, and Settings can remove it any time. Uploads only -
  Windows can't slow down downloads without a driver.
- Share a connection report (More > Share a connection report): plain text with no addresses, Wi-Fi names, user or PC names -
  read it, then save or copy it. Nothing is sent anywhere.
- Update notices show patch versions in full (v1.4.1).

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
- Diagnose: "Is it my Wi-Fi, my internet or the game?" - one click, 20 seconds, an answer in plain words. And the check under load.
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
- The only packets Hallow Net sends are pings (router, DNS, the public target, the game's server; while the public target is
  silent, and once after connecting, also 1.1.1.1 or 2606:4700:4700::1111 to be sure - behind a VPN the VPN's own server
  instead), a name lookup when you click
  "Look up names", and the daily update check on GitHub.
- Other Hallow apps only see numbers - never an address, a Wi-Fi name or an app name.
- Hallow Net never changes a network setting, firewall rule or adapter, and never turns on location access - except an upload
  limit you add yourself (through Windows' prompt; gone after a restart).

UNINSTALL
Windows Settings > Apps > Hallow Net > Uninstall. The history (the per-game and per-app history, and the checks under load) is always removed. Upload limits end
with the next Windows restart (or remove them in Settings first).

Icons: Font Awesome Free by Fonticons, Inc. (CC BY 4.0) - see FontAwesome-LICENSE.txt.
