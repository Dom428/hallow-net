# Hallow Net roadmap

## Done

| Version | What it added |
|---|---|
| **1.0** | Overview: live down / up for the public-facing adapter (`GetBestInterface`) and every adapter (`GetIfTable2` 64-bit counters, wrap / reset handling), Wi-Fi details via `WlanQueryInterface` + the connected BSSID's frequency (SSID hidden unless ticked), Ethernet link speed, Hallow VPN and Hallow Torrents from their status.json. Apps: connections per app from the TCP / UDP owner-PID tables, icons, sort, remote ends with reverse DNS on click, "Ping this". Ping: router / DNS / public target / the game's server once a second (`IcmpSendEcho2Ex`), p50 / p95 / jitter / loss / spikes with graphs. Diagnose: 20-second side-by-side check with a TTL-limited route, plain-words verdicts (Wi-Fi, home, ISP, internet, game, VPN overhead, good, offline), outside-the-tunnel probe from the physical adapter's address. Alerts: toasts never over games (queued, one summary after), big-download-while-gaming, modes incl. none; Timeline. History: 24 h per-minute CSV. Optional per-app helper (UAC each start; ETW Kernel-Network; user-only pipe with token; exits with Net). Family: pipe (`ping status open diagnose menu invoke quit`), status.json numbers only, Hub's one icon, theme.json, crash reports, updater, `--snap`, `--net-check`, `--etl-check` |
| **1.1** | The Hallow Hub 2.28 look: top text tabs (`Tab` style, accent underline), Diagnose now / More (`ellipsis`, added to gen-icons.ps1) / Settings on the right; Overview tiles (download, upload, ping, loss) with sparklines (`Graph.Spark`) and a lost-ping strip; borderless `Panel` cards (10 px), muted upper-case section labels, `Pill` sort / mode toggles, `Ghost` secondary buttons, `Row` hover rows in Apps (the name column takes the room left), neutral tags, ping in lilac (`#B08CFF`) so the accent is only the main action / open tab / progress, neutral game bands, quieter graph grid; a slim status bar (check progress, last answer, helper, live numbers); Hub's slim scroll bars; `Dialog.Ask` for the update question; calmer notice. `--snap` writes `dark\` / `light\` subfolders and adds `-narrow` (900 px), `-window` (1100 x 800), `diagnose-running`, `dialog-update` and `notice` |
| **1.2** | Ping history per game (`GameHistoryBook`, `games.csv`): sessions with average / p50 / p95 / jitter / loss / spikes / worst reply and minute p95s, History > Per game (`open games`) with a game's tiles, p95 per session, worst time of day, worst minutes and sessions; clear with undo; Settings > Privacy switch. Upload limits per app as Windows QoS policies (`New-NetQosPolicy ... -PolicyStore ActiveStore`) through UAC, explained first, forgotten after a restart, Settings list with Remove / Remove all - uploads only (downloads need a driver: not done). Share a connection report (`open report`): plain text, scrubbed of addresses / SSIDs / user / PC names, save or copy. Update texts show patch versions (`Updater.Show`) |

## Ideas

| Idea | Notes |
|---|---|
| Run the helper on a real game | 1.0's ETW session was never started during development (safety rules). First real run: check event IDs 10/11/26/27/42/43/58/59 arrive with the expected payload, PID attribution, the bytes-per-second against the adapter counters, CPU cost at 1 Gbit/s |
| No-UAC path for Performance Log Users | Members of that group may start ETW sessions without elevation (the development account is one). Try the session in-process first and fall back to the UAC helper - still only when the user switches per-app bandwidth on |
| Per-app history | The helper's per-process totals rolled up per minute (top 5 apps), kept 24 h - opt-in, since it stores app names |
| UDP game servers without the helper | Watch `GetExtendedUdpTable` for the game's ports and match with a short ETW-free heuristic (e.g. ask the user to pick from the game's recent TCP + DNS answers) - probably not reliable enough |
| Packet-level jitter for the game | Ping the game server with UDP (if it echoes) or measure from the helper's send / receive timing - the real game path instead of ICMP |
| Bufferbloat check | Ping the router and public target while a big download runs (the user starts one) and show how much latency rises under load - no speed-test server, the user's own traffic |
| Wi-Fi roaming / band changes on the Timeline | BSSID / band / channel changes as events (needs location access; never stores the SSID) |
| IPv6 public target by default when IPv4 is CGNAT-only | Pick `2606:4700:4700::1111` when the active adapter only has IPv6 to the internet |
| Toast actions | "Open Timeline" / "Run the check" buttons on the after-game summary |
| Run an upload limit on a real PC | 1.2's QoS policy was never applied during development (no elevation allowed). First real run: the policy appears in `Get-NetQosPolicy -PolicyStore ActiveStore`, the app's upload is capped, Remove clears it, it's gone after a restart |
| Per-game ping history in Hub / Remote | Numbers only (average / p95 of the last session) - would need a privacy decision first, since it names games |
| Hub / Setup / Remote integration | See README "What Hub, Setup and Remote need to add later" |
