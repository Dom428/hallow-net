# Hallow Net

**What your connection is really doing - for gamers on Windows 11.** Live download / upload per adapter, which apps are online
(and, if you switch on the optional helper, how much each one uses), ping / jitter / loss to your router, your DNS server, a public
target and **the game's server**, a one-click **"Is it my Wi-Fi, my internet or the game?"** check, alerts that never pop up over a
game, and 24 hours of history. Part of the Hallow family: it lives in the tray (or in Hallow Hub's one Hallow icon), follows
theme.json light / dark and the Hallow accent, talks to the other Hallow apps over the family pipe, and keeps everything on this PC.

Runs as you - **no admin, no driver, no service**. The optional per-app helper is the only part that ever runs elevated, and only when
you switch it on and say yes at Windows' prompt.

**What's new in 1.7:** **A new look**: neutral black or clean white, rounder corners, and the pages as icons in a slim bar on the left (hover for the name) with More and Settings at its bottom. The page's title and **Diagnose now** stay in view while you scroll. Nothing else changed.

**What's new in 1.6:** **An outage log you can show your internet provider** (History > Outages, More > Outage log): every time the internet stopped answering - when, for how long, and whether your router still answered (then the break was past it: the modem or the provider's line) or was silent too (at home). Short **bad spells** (heavy packet loss) are listed apart from full outages. The last 7, 30 or 90 days with the number, total time down, the longest, the share of the **watched** time online, a strip of days and the time of day outages start. **Copy report / Save as text / Save as CSV** make the report for the provider, with local times and their UTC offset, how it was measured and how much was watched - no addresses, network names, apps or games in it. The PC sleeping, the cable out or Wi-Fi off, a VPN connecting or dropping, one silent address while another answers, or Hallow Net not running are never counted as an outage; that time is shown as not watched. **With a VPN connected**, silence is recorded too but listed apart as "Behind the VPN" (your line or the VPN's server - can't tell which), or as "VPN trouble" when the VPN's server itself still answered; neither is in the totals or held against your provider. No new notifications, no new servers. Switches, tabs and option buttons work for screen readers and other accessibility tools.

**What's new in 1.5:** **Upload bufferbloat** (Diagnose > Under load > **Check upload**): the same check while *your own* upload runs - a cloud backup, a video upload - reading the adapter's send counter instead of the receive counter (under 100 KB/s sent on average = "No upload was running, so this can't tell"); its grade sits **beside the download grade** at the top of the section, and the newest of the two is shown in full. **Results kept across restarts**: every check under load goes into `load.csv` (the last 500, on this PC only), and the section shows **the grade over the weeks** - the typical check of each week and its worst, downloads and uploads side by side. **IPv6 public target when IPv4 is CGNAT-only**: when the network has no IPv4 of its own to the internet (no IPv4 route, no usable IPv4 address, or only a shared carrier-grade NAT address in 100.64.0.0/10), the default 1.1.1.1 becomes `2606:4700:4700::1111` - said on the Ping page and in Settings, switchable (Settings > Ping targets), and never for an address you typed. **Toast actions**: the after-game summary toast has **Open Timeline** and **Run the check** buttons (a Windows toast's own buttons; the tray balloon fallback can't carry buttons - clicking it opens the Timeline).

**What's new in 1.4:** **Check under load** (Diagnose > Under load): does your ping rise when something downloads (bufferbloat)? Start a big download yourself - a Steam update, a game install - and click **Check under load**. Hallow Net takes the last quiet 20 seconds of its always-on pings from before the download (or measures 20 seconds idle first and tells you when to start it), then pings your router and the public target twice a second for 30 seconds while the download runs. It shows the idle median, the loaded median, the rise and a **grade** - **A** under 5 ms, **B** under 30, **C** under 60, **D** under 200, **F** 200 ms or more (or most pings lost) - and says whether the rise starts **at your router** (Wi-Fi / home network) or only **beyond it** (the internet line). It reads the adapter's receive counter meanwhile: under 500 KB/s on average means "No download was running, so this can't tell", and no grade. No speed-test server, and Hallow Net never downloads anything itself. Each result goes on the Timeline; the session's earlier checks are listed under the result.

**What's new in 1.3:** **Per-app history** (History > Per app, opt-in): with the helper on and "Keep a per-app history" switched on, the busiest 5 apps of every minute (bytes down / up) are kept for 24 hours - a chart of the day's top apps and a list with each app's totals and busiest minute; **off by default** because it stores app names, never sent anywhere or shown to other Hallow apps, **Delete history** asks first (undo until Hallow Net closes). **UDP game servers without the helper**: when a running game opens a new UDP port after it started (its match socket), the TCP connection that opened with it is pinged as the likely match server - labelled as a guess; if none opened, Hallow Net says the game is in a match and that the address can't be seen without the helper. Read-only - the same connection tables as the Apps page, nothing touches the game. **Performance Log Users**: Settings notes when your account is in that group (it may trace without the admin prompt) - detection only, the helper still asks through Windows.

**What's new in 1.2:** **Ping history per game** (History > Per game): every time you play, the ping to the game's server is kept as a session - average, p95, jitter, loss, spikes and the worst reply - and each game shows its averages, a p95-per-session graph, its **worst times** (the worst hours of the day and the worst minutes) and every session; switch it off in Settings > Privacy, clear it (asks first, undo until Hallow Net closes). **Upload limits per app** (Apps > an app > Limit uploads): a Windows QoS policy for that one program, explained first, added only through Windows' own permission prompt, ending by itself when Windows restarts and removable any time in Settings - uploads only, because Windows can't slow down downloads without a driver. **Share a connection report** (More, or under a check's result): a plain-text summary you read first and then save or copy - no IP addresses, Wi-Fi names, user or PC names. Update notices now show patch versions in full (v1.4.1).

**What's new in 1.1.1:** Cleaner wording: Hallow's own names on everyday screens; the parts that power it are listed under Settings > About

**What's new in 1.1 - a cleaner, calmer look matching Hallow Hub:** text tabs along the top (Overview, Apps, Ping, Diagnose, Timeline, History) with the accent underline, and Diagnose now, a **More** menu (...) and Settings on the right. The Overview starts with four **tiles** - download, upload, ping and packet loss, each with a small 2-minute graph - above the live graph. Cards are a slightly lighter surface with no borders, section labels are small and muted, sort orders and modes are quiet pills, secondary actions are quiet buttons, app rows light up under the mouse, ping is drawn in its own colour so the accent stays for the one main action (Run the check, Update now), the open tab and progress. A slim **status bar** at the bottom shows a running check's progress, the last answer, the helper and the live numbers. Slim scroll bars, the update question in the Hallow look instead of Windows' grey box, a calmer notice, and everything works down to the 900 px minimum width in light and dark.

## Features

1. **Overview** - live download / upload graph (5 minutes) for the adapter that faces the internet, and a small graph for every adapter
   with this session's totals. The public-facing adapter (and the physical one underneath when a VPN is up), **Wi-Fi details** when
   you're on Wi-Fi - shown as "Wi-Fi" + signal %, RSSI, band, channel, link rates and the Wi-Fi standard; the network name (SSID) only if
   you tick "Show the Wi-Fi network's name" - Ethernet link speed, **Hallow VPN** (connected / protocol / server, from its status.json)
   and **Hallow Torrents** (down / up, from its status.json), and whether a game is running.
2. **Apps** - every app with network connections right now (TCP / UDP tables -> process -> app, one row per app however many processes),
   its icon, TCP / UDP / remote host counts; with the helper on, live down / up per app and this session's totals. Sort by connections,
   download, upload, session total or name. Click an app for its **remote ends** (addresses as numbers; **reverse DNS only when you click
   "Look up names"**), live speed per remote end (helper), and **"Ping this"** to make any address the game target.
3. **Ping / jitter / loss** - once a second, continuously, to your router (default gateway), your DNS server, a public target (1.1.1.1
   by default - change it or switch it off) and **the game's server** while a game runs. Per target: p50, p95, jitter (mean absolute
   difference between consecutive replies), loss %, spikes; a 5-minute graph with p50 / p95 lines and a **spike marker** (a reply at
   least 80 ms - adjustable - above the usual *and* at least double it, or 3 losses in a row). A server that never answers ping is shown
   as "doesn't answer ping", never as 100% loss.
4. **"Is it my Wi-Fi, my internet or the game?"** - one click, 20 seconds: a tiny traceroute (TTL-limited pings) finds your ISP's first
   router, then your router, that ISP hop, the public target and the game's server are pinged side by side twice a second, and the result
   says where latency or loss **starts**, in plain words: *It's your Wi-Fi* / *between your PC and your router* / *your internet connection
   (your ISP)* / *out on the internet, past your ISP* / *the game's server* / *all good* / *the VPN adds N ms* / *nothing answered*. With
   Hallow VPN connected it also pings the public target **from the physical adapter's address (outside the tunnel)** and reports what the VPN
   adds; if the VPN's kill switch blocks that, it says so instead of guessing.
5. **Alerts** - Windows toasts (AppUserModelID `Hallow.Net` on Hallow Net's own Start menu shortcut, like Hallow Gear; tray balloon or
   Hub's `notify` as fallback) - **never while a game or any full-screen app runs**: then everything goes on the Timeline and you get one
   summary when the game ends ("While you played VALORANT: 3 ping spikes, 1 big download..."). Rules: ping spikes and packet loss while
   gaming; **"something started a big download while you're gaming"** (5 s above 2 MB/s, adjustable) - naming the app with the helper,
   adapter-level ("download traffic jumped to 6 MB/s") without it; losing packets / connection dropped outside games. Modes: toasts /
   only a summary after games / **no alerts at all** (the Timeline still records).
6. **History** - the last 24 hours, one row a minute: ping p95 and loss to the main target, average down / up, and whether a game ran -
   in `%LOCALAPPDATA%\HallowNet\history.csv`, never sent anywhere. The Timeline (spikes, loss, downloads, network changes, checks) is kept
   24 hours in `timeline.csv` next to it.
7. **Ping history per game** (1.2, History > Per game) - while a game runs, its server's pings (or, when no server is found or it
   ignores ping, the public target's - the session says "public target") go into a session; when the game ends the session keeps its
   average, p50, p95, jitter, loss, spikes, the worst reply and when it came, and the p95 of every minute. Per game: average ping
   (every reply), typical p95 (the middle session), loss, the worst session, a p95-per-session graph, the **worst time of day** (the
   worst stretch of hours, average p95 per hour) and the worst minutes, and every session. Sessions under 30 pings are dropped; a
   long gap (sleep) starts a new one. In `%LOCALAPPDATA%\HallowNet\games.csv` (180 days, game names and numbers, no addresses).
8. **Upload limits per app** (1.2) - Windows gives normal users no per-app bandwidth control, and Hallow Net installs no driver. The
   one built-in way is a **Windows QoS policy**, which needs administrator rights, so it's an explicit action: Apps > an app > *Limit
   uploads...* explains what happens (uploads only; admin prompt; how to undo; applies to every copy of that exe), shows the exact
   command, and only then runs `New-NetQosPolicy -Name 'Hallow Net - <app>.exe' -AppPathNameMatchCondition '<app>.exe'
   -ThrottleRateActionBitsPerSecond <n> -PolicyStore ActiveStore` in a hidden PowerShell started through UAC. **ActiveStore** policies
   end when Windows restarts (nothing is left behind); Settings > Upload limits lists them with *Remove* / *Remove all* (also through
   UAC). Windows' own processes (svchost, explorer, ...) can't be limited. Downloads can't be limited without a driver - Hallow Net says
   so instead. *Not run on a real PC during development* (the safety rules forbid elevating): the scripts are checked in tests with a
   fake runner; treat it as beta.
9. **Share a connection report** (1.2, More > Share a connection report, or under a check's result; pipe `open report`) - a plain-text
   summary (connection type, Wi-Fi quality, ping per target, the last check, the last 24 hours, ping per game, timeline counts) shown
   in full before you *Save as a text file...* or *Copy to clipboard*. Written without addresses, Wi-Fi / access point names, user or
   PC names or folders, and a last pass scrubs anything that looks like an IPv4 / IPv6 / MAC / e-mail address, a user folder, or your
   user / PC / Wi-Fi name anyway. Nothing is sent anywhere.

10. **Per-app history** (1.3, History > Per app; More > Per-app history; pipe `open app-history`) - **opt-in** (Settings > Privacy >
   *Keep a per-app history*, or the button on the page; off by default because it stores app names). While the helper runs, its bytes
   per process are added up per app (exe name, an app's processes together) each minute and the **busiest 5 apps** of every minute are
   kept for **24 hours** in `%LOCALAPPDATA%\HallowNet\apps.csv` (app name, readable name, bytes down, bytes up - no addresses, no paths).
   The page shows the day's top 5 apps as lines (average KB/s per minute; gaps = not among the busiest that minute) and every app with
   its download / upload totals and busiest minute. **Delete history...** asks first and can be undone until Hallow Net closes, then
   it's gone. Switching it off stops recording; what's kept ages out after 24 hours. Never in status.json, the pipe or the report.
11. **UDP game servers without the helper** (1.3) - Windows' UDP table only has the game's *local* ports, but it shows **when** a game
   opens one. The game's UDP ports at the first look (game start, or Hallow Net start) are its start-up sockets; a port that appears
   later and is still there at the next look is its **match socket**. The game's TCP connection to a public, non-web address that
   **opened within 45 seconds** of it (not one it had at the start) is taken as the likely match server, closest in time first, and pinged
   - shown as "a guess without the helper". If no connection opened with it, the Ping page says the game is in a match (UDP port N)
   and that the address can't be seen without the helper - no address is invented. With the helper on, its real UDP view wins.
   Read-only: only `GetExtendedUdpTable` / `GetExtendedTcpTable` (already read for Apps) - no handle to the game, nothing injected,
   no packet to the game, nothing for anti-cheat to see.
12. **Performance Log Users check** (1.3, Settings > Per-app bandwidth) - reads the enabled groups of your own sign-in token and, if it
   has `S-1-5-32-559`, says that Windows may let this account start network traces without the admin prompt. Detection only: the
   helper still always starts through UAC (see ROADMAP).
13. **Check under load (bufferbloat)** (1.4, Diagnose > Under load) - you start the download, Hallow Net measures. Idle readings: the
   most recent 20 seconds of the last 5 minutes in which the public-facing adapter received under 200 KB/s **every** second, taken from
   the always-on router / public target pings (at least 15 readings each); if there is no such window, 20 seconds are measured first
   ("keep the download paused"). Then 30 seconds under load, router and public target pinged side by side twice a second, while the
   adapter's receive counter is read every round (a counter that goes backwards is a reset: that round doesn't count). Medians use the
   replies only; lost pings are counted and said. Grade = how much the **median** ping to the public target rises (the router when the
   public target is off): **A** < 5 ms, **B** < 30, **C** < 60, **D** < 200, **F** 200+ or 50%+ lost under load. **Where**: grade A =
   nothing to fix; the router's own rise at least half the public target's = **at home** (the Wi-Fi link or the router fills up);
   otherwise **the internet line** (the modem / ISP queue - Smart Queue / SQM or a download limit a bit below the line's speed helps).
   Under 500 KB/s received on average while loaded (or the counter can't be read) = "No download was running, so this can't tell" -
   no grade. If something was already downloading during a measured idle part, the result says the real rise is probably bigger.
   Results go on the Timeline ("Check under load: grade C, +47 ms (the internet line)"); the session's last 10 are listed on the page.
   Not while the 20-second check runs (and the other way round).
14. **Upload bufferbloat** (1.5, Diagnose > Under load > *Check upload*) - the same check while **your own** upload runs (a cloud backup,
   a video upload, a big folder syncing); Hallow Net never uploads anything itself. It reads the public-facing adapter's **send** counter
   (`OutOctets`) instead of the receive counter; under **100 KB/s** sent on average (upload lines are slower than download lines) =
   "No upload was running, so this can't tell". A reused idle window must be quiet **both ways** (under 200 KB/s received and under
   50 KB/s sent every second). Same grades, same at home / internet line split, its own advice (limit uploads a bit below the line's
   upload speed). The download and upload grades are shown **side by side** at the top of the section (with when they ran); the newest
   finished check of the two is shown in full below them; the session's earlier checks say "Download:" / "Upload:". On the Timeline as
   "Check under load (upload): grade D, +87 ms (the internet line)".
15. **Checks under load kept across restarts** (1.5) - every finished check (graded, or "nothing was running") is a line in
   `%LOCALAPPDATA%\HallowNet\load.csv` (time, download / upload, grade, rise, the router's rise, where, average speed, no-load, most-lost;
   **the last 500 checks**, no addresses or names). Diagnose > Under load > **Over the weeks**: the last 8 weeks with checks (weeks start
   on Monday), per week the **typical** grade (the middle check, its rise) and the worst, for downloads and uploads.
16. **IPv6 public target when IPv4 is CGNAT-only** (1.5) - Windows' routing table is asked (no packet) where `1.1.1.1` **and**
   `2606:4700:4700::1111` would go (`GetBestInterface` / `GetBestInterfaceEx`). When the active adapter has native IPv6 (a global 2000::/3
   address, not Teredo / 6to4, and an IPv6 gateway) but no IPv4 of its own to the internet - no IPv4 route, no IPv4 gateway or address,
   only a self-assigned 169.254.x.x, or only a **carrier-grade NAT** address (100.64.0.0/10, or DS-Lite's 192.0.0.0/29) - the public
   target becomes **2606:4700:4700::1111** (Cloudflare's IPv6 address). An IPv6-only network is also found as the active adapter now
   (1.4 only looked at the IPv4 route and called it offline). Only while the target is the default 1.1.1.1 and Settings > Ping targets >
   *Use 2606:4700:4700::1111 (IPv6) when this network only has IPv6* is on (the default); an address you type is never changed. The Ping
   page and Settings say why; the switch both ways goes on the Timeline. Your router is still pinged over IPv4 only (when it has an IPv4
   address).
17. **Toast actions** (1.5) - the after-game summary ("While you played VALORANT: 3 ping spikes...") is a Windows toast with two buttons:
   **Open Timeline** and **Run the check** (the 20-second check, then Diagnose; not started while a game or another check runs). The
   buttons are the toast's own (`<actions>`, foreground activation into the running Hallow Net); other toasts stay as they were (a click
   opens the Timeline). When Windows toasts aren't available (no Start menu shortcut with Hallow Net's ID, or Hub's icon is used), the
   summary falls back to the tray balloon / Hub's `notify`, **which can't carry buttons** - clicking it opens the Timeline, where Diagnose
   is one tab away. (Hallow Net's own small notice is click-through on purpose, so it never gets buttons either.)

## How it measures

The family rule is that Hallow apps run **without admin**. What Windows gives a normal user, and what it doesn't:

| What | API | Admin? | Used for |
|---|---|---|---|
| Adapter byte counters | `GetIfTable2` (`MIB_IF_ROW2` - 64-bit `InOctets` / `OutOctets`) | no | speeds per adapter, every second |
| Adapter names, kinds, gateways, DNS, link speed | `NetworkInterface` (GetAdaptersAddresses) | no | Overview, ping targets |
| Which adapter faces the internet | `GetBestInterface(<public target>)` - a routing-table lookup, no packet; 1.5: `GetBestInterfaceEx` for IPv6 | no | the "active" graph, the IPv6 public target |
| Who has connections | `GetExtendedTcpTable` / `GetExtendedUdpTable` (`*_OWNER_PID`) | no | Apps; TCP gives remote addresses, **UDP only the local port** |
| TCP bytes per connection | `GetPerTcpConnectionEStats` | **reading no, enabling yes** (`SetPerTcpConnectionEStats` needs admin) | read-only, only if something else already switched collection on |
| Bytes per app, all protocols, UDP remote ends | ETW `Microsoft-Windows-Kernel-Network` real-time session | **yes** (or Performance Log Users) | the optional helper |
| Ping, TTL-limited probes, source-bound probes | `IcmpSendEcho2Ex` (IPv4), `Icmp6SendEcho2` via .NET `Ping` (IPv6) | no | Ping, Diagnose |
| Wi-Fi signal / PHY / rates / channel / RSSI | `WlanQueryInterface`; band from `WlanGetNetworkBssList`'s centre frequency for the connected BSSID | no, **but** Windows 11 withholds Wi-Fi details from desktop apps when location access is off | Overview |

**Decisions:**

- **Without the helper (the default):** speeds per adapter, the public-facing adapter, every ping, Diagnose, the Wi-Fi details Windows
  allows, and **connections per app without bytes**. Per-app *speed* isn't available to a normal user, and Hallow Net says so on the Apps
  page instead of estimating. If extended TCP statistics happen to be switched on already (some admin tools do it), Hallow Net reads
  them (TCP over IPv4 only, bytes since each connection opened) - it never switches them on, because that needs admin and changes a
  system-wide setting.
- **Per-app bandwidth (optional helper)** - see below. Chosen over enabling TCP ESTATS because ETW covers UDP (games, voice), IPv6 and
  every process, gives the **UDP game server's address**, and changes no system setting (the trace ends when the helper exits).
- **The game's server:** while a game runs (same detection as Hallow Display / Mixer: an exe in a game library folder), its remote ends
  are ranked: with the helper, **the public address the game sends the most UDP to** (the match server; DNS / NTP / STUN ports and LAN
  addresses are skipped); without it, the game's established TCP connections to public addresses, non-web ports first - honestly labelled
  "may be the match server, may be matchmaking", and HTTPS-only connections are labelled "probably a login or store server" (1.3: a
  connection that opened together with the game's new UDP match socket comes first, labelled as a guess). Without the
  helper a UDP-only game shows "no server found" with the two ways out: switch on the helper, or pick an address in Apps > the game >
  Ping this.
- **Honesty in Diagnose:** routers answer TTL-expired probes on a slow path, so a hop that looks slow or lossy only counts when the hops
  after it share the problem. Thresholds: router p95 >= 30 ms on Wi-Fi (10 ms wired), loss >= 2%, jitter >= 8 ms (4 ms wired); later
  segments count what they *add* (>= 40 ms p95, >= 2-3% loss, >= 10 ms jitter) and only when it carries on downstream. A far but steady
  game server (high but flat ping) is not called a fault.
- **Spikes:** a reply >= the usual + 80 ms (adjustable) and >= 2x the usual, where "usual" is the median of the previous 30 replies (needs
  5); or 3 losses in a row.
- **Rates from counters:** 64-bit counters (`GetIfTable2`); a counter that goes backwards is a wrap only if that's plausible for its width
  and the link speed (x1.5), otherwise a reset - that second gets **no reading** instead of a fake spike. Adapters that vanish (USB pulled,
  tunnel closed) are dropped; new ones start from a fresh baseline; switching the active adapter is noted on the Timeline.

Verified on this PC during development (read-only, numbers only): the `GetIfTable2` counters equal .NET's own statistics for the same
adapters (0 KB apart), the routing lookup picks the VPN tunnel when it's up and Hallow Net finds the physical adapter underneath, 5/5
pings to the default gateway (p50 0.5 ms), TTL-1 probe OK, 140 TCP rows / 69 UDP endpoints read, extended TCP statistics off on 20 of 20
connections (as expected). The helper's ETW *consumer* code (OpenTrace / ProcessTrace / `EVENT_RECORD` offsets) was checked by reading
two existing `.etl` files read-only (`--etl-check`, 306 and 460 events parsed); the session properties block was accepted by
`StartTrace` (`--etw-selfcheck`, which stops the empty session at once).

## The per-app helper and UAC - honestly

- **You switch it on** (Settings > Per-app bandwidth): "When I turn it on" (one UAC prompt per Hallow Net session) or "Ask each time
  Hallow Net starts" (a UAC prompt at every start - **deferred while a game or full-screen app runs**, because the prompt would pull you out
  of the game). Off by default. **Nothing elevates silently**: no service, no driver, no scheduled task, no auto-elevation trick.
- What runs: `HallowNet.exe --helper <pipe> <token> <pid>` started with ShellExecute's `runas` verb - Windows shows its prompt, you
  answer. Saying no leaves it off ("You said no at the Windows prompt").
- What it does: one ETW session (`HallowNet-PerApp`) with only the Kernel-Network provider (IPv4 + IPv6 keywords), sums bytes per process
  ID and keeps the busiest 6 remote ends per process, and writes one small text frame a second (`p <pid> <in> <out>`, `r <pid> <t|u>
  <address> <port> <in> <out>`) to Hallow Net. It sees **traffic counts and addresses only, never contents**.
- The pipe: **Hallow Net creates it** (random name, one-time 128-bit token the helper must echo), DACL = **only your Windows user**
  (allow) + **network logons denied**, no inherited entries. The helper reads nothing from it except `stop`. Arguments are validated
  strictly (pipe-name and token patterns, a PID) before anything else.
- Lifetime: exits when you turn it off, when Hallow Net exits (it waits on Hallow Net's process handle), when the pipe breaks, or after
  6 hours - and stops its ETW session on the way out. If it ever crashes, the next helper start stops the stale session first; otherwise
  Windows drops it at the next reboot.
- **Limits:** if your account isn't an administrator, UAC asks for another account's password and the elevated helper then runs as that
  other user - it can't open your pipe (only your user may), so it stops and Hallow Net says the helper stopped. ETW events attribute some
  traffic to `System` (PID 4) or `svchost` - shown as such. The helper's real ETW session was **not run during development** (the safety
  rules forbid starting the elevated helper); its parsing, totals, protocol and pipe were tested with made-up events in-process, and its
  ETW structs were checked as described above. Treat per-app bandwidth as **beta** until it has been run on a real game.
- Note seen on the development PC: the account is a member of **Performance Log Users**, which may start ETW sessions without
  elevation. Hallow Net still goes through UAC (it doesn't rely on group membership); 1.3 only *says* so in Settings when it sees the
  group in your token. See ROADMAP.

## How the outage log decides (1.6)

- It reads the pings that are sent anyway, once a second: the public target, your router, and your DNS server / the game's server when
  those are on the internet. **An outage** = 10 seconds or more in which nothing on the internet answered; it starts at the first silent
  second and ends when answers come for 3 seconds in a row. **A bad spell** = 10% or more of the pings (at least 6) lost within a minute.
- **One address silent proves nothing** while another answers. When the public target is silent, the app's other built-in address (1.1.1.1
  or 2606:4700:4700::1111, whichever isn't the target and can be reached on this network) is pinged too - every 2 to 5 seconds, only while the silence lasts,
  and once after connecting to know that it answers. With only one address to ask (an IPv4-only network and the default target), silence
  while more than 100 KB/s still arrive is "couldn't tell".
- **At home or past the router:** the router answered at least half of its pings during the outage = past the router; else at home. A router
  that never answers pings = not known.
- **Not watched, never an outage:** Hallow Net not running, the PC asleep (a hole of more than 8 seconds), the first 30 seconds after
  starting / waking / reconnecting, no adapter with a route to the internet, and silence while a VPN is connecting or dropping. After a
  VPN or network change the internet has to answer once (10 seconds later or more) before silence counts again - a VPN's kill switch
  looks exactly like a dead line.
- **Behind a VPN:** once the internet has answered through a connected VPN (10 seconds or more after it connected), 10 seconds of silence are a
  row of their own: *Behind the VPN* - your line or the VPN's server, can't tell which. Router silent too = at home, counted as always.
  *Behind the VPN* and *VPN trouble* are in no total, not in "past the router" and not in the online share. When the VPN drops, reconnects
  or switches, or the PC sleeps, the row ends there ("at least"); if that happens within 15 seconds of the first silent second, the change
  itself was the reason and there is no row.
- **VPN trouble:** Windows keeps a route to the VPN's own server outside the tunnel. When Windows' connection list names that server **and**
  the routing table has exactly one host route to it through the physical adapter and its gateway (Hallow VPN's compatible tunnel, IKEv2;
  not the fast tunnel), Hallow Net pings that one address while the VPN is silent, and once after connecting to know that it answers. It answering at least
  4 times out of 5 = the line worked. Never answered (some servers and kill switches block it) = it says nothing. Nothing else is
  ever sent around the tunnel; routes, the VPN and its firewall rules are only read or left alone.
- An outage that's still going when the app closes or the PC sleeps goes on as the same one when it's still silent within 30 minutes; the hole
  isn't counted ("at least"). `outages.csv` is written when an outage starts, every minute of it, when it ends and every 5 minutes
  (whole file, swapped in); 120 days, at most 5000 outages and 2000 bad spells.

## Privacy

- Everything Hallow Net measures stays on this PC. History and Timeline are in `%LOCALAPPDATA%\HallowNet` (local, never roams); history
  is numbers per minute only - **no addresses, no names**. The Timeline has the words you see (it may name an app or game). The
  per-game history (`games.csv`) has game names and ping numbers, never an address; switch it off in Settings > Privacy. The per-app
  history (`apps.csv`, 1.3) is **off unless you switch it on**; it has app names and byte counts per minute (24 hours), never an address,
  and History > Per app can delete it. The checks under load (`load.csv`, 1.5) are grades, rises and speeds - the last 500, no addresses
  or names. The outage log (`outages.csv`, 1.6) is times, lengths, home / line and watched seconds per hour - no addresses or names;
  switch it off in Settings > Privacy, clear it on its page.
- Hallow Net never changes a network setting by itself. The one exception is an upload limit **you** add (a Windows QoS policy, through
  Windows' permission prompt, gone after a restart or when you remove it).
- **Packets Hallow Net sends itself:** ICMP echoes to your router, your DNS server, the public target (1.1.1.1 unless you change it or
  switch it off - 1.5: 2606:4700:4700::1111 on a network with only IPv6; 1.6: the other of the two as well while the target is silent, and once after connecting; behind a VPN instead the VPN's own server, when it's certain which that is) and the game's server; TTL-limited echoes toward the public target during Diagnose; a reverse-DNS lookup **only when
  you click "Look up names"**; the daily update check on GitHub (asks before installing). Nothing else - no telemetry, no speed test server.
- The Wi-Fi network name is never saved and only shown when you tick "Show the Wi-Fi network's name" (off by default). Hallow Net never
  turns on location access to get Wi-Fi details.
- Other Hallow apps see **numbers only** (pipe `status` and status.json): ping, p95, jitter, loss, down / up KB/s, which target is the
  main one ("game" / "public" / "router"), helper on / off, whether a game target exists, adapter kind ("wifi" / "ethernet" / "vpn"),
  Wi-Fi signal %, VPN on / off, the last check's verdict word, alert count today. **Never an IP address, a Wi-Fi name or an app / game
  name.**
- Crash reports (`%APPDATA%\HallowNet\crashes`) hold only what broke - stay on this PC.

## Hallow family

- Single instance; tray icon (left click opens, menu: Open, Diagnose now, Ping, Settings, Quit) - or **Hallow Hub's one Hallow icon** when
  Hub hosts it (`tray-host` checked every 5 s; balloons then go through Hub's `notify`).
- **Pipe** `HallowFamily.Net.<user>` (this user only, never over the network) and `HallowNet.exe --cmd <line>` (exit 0 ok / 1 error /
  2 not running):

  | Command | Reply |
  |---|---|
  | `ping` | `ok {"app":"Net","version":"1.0","look":"dark"}` |
  | `status` | `ok <the same JSON as status.json>` |
  | `open [overview\|apps\|ping\|diagnose\|timeline\|history\|settings\|games\|report\|app-history\|outages]` | `ok` (1.2: `games` = History > Per game, `report` = the connection report; 1.3: `app-history` = History > Per app; 1.6: `outages` = History > Outages) |
  | `diagnose` | `ok {"started":true,"running":true,"seconds":20}` (`started` false if one is already running; the result shows in the window, status.json's `verdict` gets the word) |
  | `menu` / `invoke <id>` | Hub's tray menu: `open`, `diagnose`, `ping`, `settings` |
  | `quit` | `ok` (stops the helper, saves history, exits) |

- **status.json** in `%APPDATA%\HallowNet` (written every 5 s, atomically): `app, version, updated, running, pingMs, pingP95Ms, jitterMs,
  lossPct, downKBps, upKBps, pingTarget, gameTarget, gaming, helper, helperState, adapter, wifiSignalPct, vpn, diagnosing, verdict,
  alertsToday, trayHosted, look, lastCrash` - 1.6 adds `outages7d, outageSeconds7d, watchedSeconds7d, outageNowSeconds` (confirmed outages only) and `vpnSilences7d` (silent behind a VPN), always numbers.
- Reads **Hallow VPN**'s `%APPDATA%\HallowVPN\status.json` (`running, connected, connecting, protocol, server, updated`; adapters named
  "Hallow VPN" / "HallowNordLynx" are recognised as the VPN) and **Hallow Torrents**' `%APPDATA%\HallowTorrents\status.json` (`running,
  downKBps, upKBps, active`). Files older than 2 minutes or `running: false` count as not running. They're never started or written.
- theme.json light / dark + accent (`%APPDATA%\Hallow\theme.json`); own accent lime `#A3E048`; title bar follows light / dark.
- Updates from GitHub releases of `Dom428/hallow-net` (asks first, checks SHA-256).
- `--snap <folder>` renders every page in dark and light from made-up data.

### What Hub, Setup and Remote need to add later (not done here)

- **Hallow Hub**
  - `src\Family.cs` - add `"Net"` to `FamilyTray.Newer` so it gets a submenu in a fixed place (generic pipe discovery already works:
    Net answers `menu` / `invoke`). `Family.DataDir("Net")` is `%APPDATA%\HallowNet` (roaming, the default branch).
  - `src\FamilyPage.cs` - `FamilyBoard.Layout`: `"Net"` in the gaming group; `Icon`: `"gauge-high"` (or `"heart-pulse"`); `Blurb`:
    "Speeds, apps, ping - and whether it's your Wi-Fi, your internet or the game"; `WithSettings`: add `"Net"` (`open settings` works);
    privacy filter `Allowed`: `{ "Net", new[] { "running b", "pingMs n", "pingP95Ms n", "jitterMs n", "lossPct n", "downKBps n", "upKBps n", "pingTarget s", "gameTarget b", "gaming b", "helper b", "helperState s", "adapter s", "wifiSignalPct n", "vpn b", "diagnosing b", "verdict s", "alertsToday n" } }`.
  - Card: "ping 34 ms · 0% loss · 12.4 MB/s down", a "Diagnose" button (`diagnose`, greyed while `diagnosing`), the last `verdict` as a
    word (wifi / home / isp / internet / game / vpn / good / offline). Hub's "playing" detection can reuse `gaming`.
  - `FamilyRestart` restarts it after updates with `--tray` (send `quit` first: it stops the helper and saves the history).
- **Hallow Setup**
  - `src\Setup.cs` - `Apps`: `new HallowApp { Name = "Net", Icon = "gauge-high", Desc = "What your connection is really doing: speeds per adapter, apps online, ping / jitter / loss to the game's server, and a one-click Wi-Fi vs internet vs game check - no admin" }`;
    repo `Dom428/hallow-net`; start with Windows = `"<exe>" --tray`.
  - `src\icons\net.png` for the catalogue. `Uninstall.cs`: besides `%APPDATA%\HallowNet`, remove **`%LOCALAPPDATA%\HallowNet`**
    (history.csv, timeline.csv, games.csv, apps.csv, load.csv, outages.csv) - say so. Call `HallowNet.exe --cmd quit` before stopping the process (it stops the helper cleanly; the
    package's `Uninstall.ps1` does both). Setup must **never** start the helper or pre-approve it.
- **Hallow Remote** - a small "Net" panel from `status` (ping, loss, down / up, verdict) and a "Run the check" button (`diagnose`; poll
  `status` until `diagnosing` is false, then show `verdict`). No addresses, Wi-Fi names or app names are available over the pipe, on
  purpose - a per-app list on the phone would need an explicit opt-in in Net first. Never offer to turn the helper on remotely (it needs
  the UAC prompt on the PC).
- **Hallow VPN** (optional) - could read Net's `pingMs` / `lossPct` while connected to suggest a closer server; nothing required.

## Build and test

```powershell
.\build.ps1          # HallowNet.exe (Windows' own .NET Framework 4.8 csc, C# 5 - nothing to install)
.\build.ps1 -Tests   # also tests\NetTests.exe
tests\NetTests.exe   # 504 checks, ~60 s
HallowNet.exe --snap snaps        # snaps\dark + snaps\light: every page from made-up data, plus the 900 px minimum width, a check in progress, the update question and the notice; 1.2: History > Per game and a game's detail, the upload limit dialog, an app with a limit, the report; 1.3: History > Per app (on and off), the delete question, a match socket on the Ping page and the game's page, Settings with the Performance Log Users note; 1.4: Diagnose with a finished check under load (`diagnose-load-line`, `-home`, `-none`, `-lost`, `-line-narrow`) and one in progress (`diagnose-load-running`); 1.5: upload checks (`diagnose-load-up-line`, `-narrow`, `-window`, `diagnose-load-up-home`, `diagnose-load-up-none`, `diagnose-load-up-running`), nothing checked yet (`diagnose-load-empty`), every load snapshot with the download / upload grades and the made-up weeks, and an IPv6-only network (`ping-v6`, `settings-v6`, `settings-v6-narrow`)
HallowNet.exe --net-check         # developer: read-only look at this PC's network, numbers only; pings only the default gateway
HallowNet.exe --etl-check <file>  # developer: parses an existing .etl file read-only (checks the helper's ETW consumer layout)
```

Test mode (`HALLOW_NET_TESTDIR` = data **and** history folder) uses a **fake network layer** (`FakeNet`: made-up adapters, apps, Wi-Fi
and connection tables with documentation-range addresses; `FakePinger`: scripted replies and a scripted route), its own pipe and mutex,
no tray, **no toasts** (they go to `notice.log`), no update check, and the helper **never elevates** (`--fake-etw` without `runas`; the
tests run it in-process). The only real packets in the tests are ICMP echoes to `127.0.0.1` and `::1`. Tests cover: rate math (normal,
32-/64-bit wraps, resets, impossible jumps, adapters appearing / vanishing / switching), ping statistics (p50 / p95 nearest rank, jitter,
loss, spikes, no-reply), the classifier on synthetic hop data (Wi-Fi, wired home, ISP, ICMP-deprioritised hop ignored, internet, game,
far-but-steady server, no-ping server, VPN overhead, kill switch, offline) and full 20-second runs on scripted networks, game-server
picking from fake tables (with and without helper flows), table / Wi-Fi byte layouts, the helper (Kernel-Network payload parsing, totals,
protocol round trip, malformed input, argument checks, pipe ACL, end-to-end over a real pipe, wrong token, parent exit, UAC "no"), alert
queueing during games and modes, history roll-up and 24 h pruning, Hallow VPN / Torrents status.json reading, the engine end-to-end on
a fake clock, pipe / status contents (no IPs, SSIDs or app names), and every page drawing in light and dark. 1.2 adds: game sessions
(stats, minute p95s, the public stand-in replaced by the server, short sessions dropped, sleep gaps, game switches, summaries, worst
minutes / hours, games.csv round trip and pruning, clear + undo, switched off), upload limits (exe checks, refused names and Windows
processes, the exact add / remove scripts, a fake runner for yes / no / failure / remove all, forgotten after a restart, --snap never
runs anything, old and broken settings files), the report scrubber and a report from made-up data, the new screens, and update
version text (1.4 / 1.4.1 / 1.4.0). 1.3 adds: per-app history (top 5 per minute, processes added up, minute closing without frames,
chart series, totals, 24 h pruning, apps.csv round trip and clean lines, delete + undo, off by default and in old settings files, the
engine records only when switched on, never in status / report), the UDP match socket (start-up ports ignored, two looks needed,
loopback / short-lived ports ignored, start-up / web / LAN / other apps' connections never picked, the 45 s window, closing, game
switch, merging with the TCP and helper candidates, the engine pinging the guess and forgetting it when the game ends), the Performance
Log Users check on made-up group lists (and that it never changes how the helper starts), and the new screens in light and dark.
1.4 adds: the check under load on scripted pings and a fake receive counter (no packets, no download): the grade thresholds, A / C / F
runs, at home vs the internet line (and the 50% rule), lost pings under load and most pings lost, every ping timing out, no download,
an unreadable counter, the public target off, reused idle readings (only the loaded part pinged), the quiet-window search, the engine
reusing the quiet seconds before a download / measuring idle when there are none / logging to the Timeline, and the Diagnose page.
1.5 adds: the upload check on scripted pings and a fake send counter (only the send counter read, the 100 KB/s threshold, at home / the
line, an upload already running, the both-ways quiet window, the engine keeping the upload grade beside the download one), load.csv
(what's kept, line round trip, broken lines, the 500 cap on add and on load, the data folder), the weeks (Monday starts, the typical /
worst check, downloads apart from uploads), the IPv6 decision on made-up addresses (CGNAT / DS-Lite ranges, native global IPv6, no IPv4
route / gateway / usable address, dual stack kept on IPv4, your own address never changed, the switch on / off and in old settings
files) and the engine on a made-up IPv6-only routing table, toast XML with the two buttons (escaping, routing a click), only the
after-game summary getting them, and the new screens in light and dark.
1.6 adds (`tests\OutageTests.cs`): the outage log on made-up seconds (start / end / length, home / line / not known, bad spells, sleeping,
unplugging, VPNs and kill switches, one address silent, data still arriving, networks that block pings, the clock set back, midnight,
ranges, time of day), outages.csv (a restart in the middle of an outage, broken lines, a locked file, the caps, clear + undo), the text and
CSV reports over a clock change, the engine on scripted pings, the status numbers, and the page in light and dark. Behind a VPN
(all on made-up adapters, routes and pings): the line dying, the VPN's server dying, a deliberate disconnect, a server switch, the kill
switch, sleep, Tailscale only, the routing-table and connection-status bytes, and that nothing is sent around the tunnel.

## Honest limits

- The outage log sees what one PC sees. It can't tell the modem from the provider's line, it can't tell a router without power from a pulled
  cable (the PC just has no connection then - shown as "no connection", not as an outage), and with a VPN on
  it usually can't tell the line from the VPN's server (listed apart as "Behind the VPN"). If only one internet address can be asked, a failure of just that address looks like an outage; the report says how many
  were silent. Not yet seen on a real outage: tested on scripted pings only.
- Without the helper there are **no per-app speeds** (Windows doesn't give them to normal users) and **UDP game servers can't be seen**
  directly - 1.3's match-socket guess only works when the game opens a TCP connection together with its match socket, and it can
  be wrong (a matchmaking or voice server that connects at the same moment). It's labelled as a guess; the helper is the sure way.
  Not yet seen on a real game (development never touches games): tested on made-up tables only.
- Per-app history needs the helper (bytes per app come only from it); it keeps only the busiest 5 apps per minute.
- The check under load is only as big as your download: a download that doesn't fill the line shows less bufferbloat than there
  is, and the receive (1.5: send) counter is the whole adapter's, not one app's. Hallow Net never sends a load itself, so uploads are
  only checked while your own upload runs. Tested on scripted pings only - not yet run during a real download or upload.
- The IPv6 public target is chosen from the adapter's own addresses and Windows' routing table. A PC behind a home router whose *WAN*
  side is carrier-grade NAT still has a normal 192.168.x.x address, so Hallow Net can't see that CGNAT and keeps 1.1.1.1 (type the IPv6
  address in Settings if you prefer it). Only tested on made-up adapters - not yet on a real IPv6-only network.
- Toast buttons work while Hallow Net runs (they come back to its process); a summary clicked in the Action Center after Hallow Net
  closed does nothing. Not yet clicked on a real toast during development (the tests check the toast XML and the click routing).
- ICMP isn't game traffic: some servers ignore ping, and some networks treat ICMP differently from UDP. Diagnose measures the path, not
  the game's own protocol.
- Wi-Fi details need Windows' location permission for desktop apps on Windows 11 24H2+; without it Hallow Net shows only "Wi-Fi" + the
  link speed and explains why.
- The band comes from the connected access point's frequency; without it (location off) it's guessed from the channel, and 6 GHz channel
  numbers overlap 2.4 / 5 GHz ones.
- Measuring "outside the VPN" needs the tunnel to allow traffic from the physical adapter's address; Hallow VPN's kill switch (correctly)
  blocks it.
- Wi-Fi parsing and the band lookup are tested on hand-made bytes; on the development PC the active link was Ethernet (under a VPN), so
  they haven't been seen on a live Wi-Fi connection yet.
