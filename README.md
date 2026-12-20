# LLMmonitor

LLMmonitor is a native macOS app for keeping a clear, persistent view of the LLM machines on a local network. It is designed for a mixed fleet: Ollama hosts, OpenAI-compatible `llama-server` instances, and LM Studio servers can all appear in one place.

The app answers the practical questions quickly: which configured LLM services are reachable, what service each machine is running, which models its API reports, and when it was last seen. A remembered machine remains in the library when it is offline, along with its last-known model inventory and hardware profile.

## How it works

**Discovery** scans the IPv4 `/24` subnet of the first non-loopback interface it finds, on ports 11434, 11435, 1234, and 8080. It does not scan additional subnets, other ports, or machines without a responding LLM API; those machines can be added manually. Discovery uses read-only requests and does not send prompts or credentials.

**Inventory polling** checks remembered machines when the window opens, then waits 30 seconds after each completed check before starting the next one. A failed endpoint check marks a machine offline without discarding its last-known models or hardware profile. **Refresh** checks remembered machines and also probes hardware over SSH. **Scan LAN** discovers new services and then rechecks remembered machines, including those absent from the scan; it does not probe hardware. Automatic checks do not run SSH hardware probes. Model coverage depends on the server API: Ollama's tags endpoint reports its model inventory, while a `llama-server` instance generally reports its loaded model, not every GGUF installed on disk.

The HTTP endpoints are:

- Ollama: `GET /api/tags`
- OpenAI-compatible servers: `GET /v1/models`
- llama-server compatibility: accepts both the normal `data` response and its `models` response; when its read-only `GET /props` endpoint identifies a loaded GGUF path, the library shows that file's model name rather than the API alias (the alias remains visible in the inspector). Sharded filenames are shown without the `-00001-of-00012` suffix. Servers without `/props` retain their reported model IDs.
- LM Studio: `GET /api/v0/models`

Known fleet addresses are given their machine names automatically. Other hosts can be added by hand, with a name, address, port, and server type.

For machines with a built-in SSH host mapping, a manual Refresh or the initial window check makes a read-only `nvidia-smi` request. It records GPU model, VRAM capacity and use, driver version, temperature, utilization, and power when the NVIDIA utility supplies them. If that produces no GPU inventory, it falls back over the same authenticated connection to `system_profiler SPHardwareDataType SPDisplaysDataType -json` for macOS machines. The SSH host alias selects the key configured in the user’s SSH configuration; the app never prompts for or stores a password or key. A failed probe preserves the last successful hardware profile, or shows unknown hardware if none has been obtained.

## Library and export

The left Library table can be sorted by **Machine** or **IP Address**. Selecting a machine opens its detail inspector with connection information, installed models, and the last successful hardware snapshot. NVIDIA telemetry is sampled on refresh and timestamped; it is not a continuous stream. A saved snapshot remains visible if the machine later goes offline. Use **All Machines** in the inspector to return to the fleet-wide table. Click a fleet-table heading to sort by that column; click it again to reverse the order. Addresses sort by their numeric IP values, and Last Seen sorts by observation time.

Choose **File → Save…** to export the remembered machines as CSV or a readable plain-text report. The export includes machine name, status, server, address, installed-model summary, last-seen time, and any last error; it does not include the on-screen GPU column or follow the current table sort order. The app does not export credentials because it does not collect them.

## Build and run

```sh
./Scripts/build-app.sh
open dist/LLMmonitor.app
```

The build script creates a standard application bundle, embeds the icon, stamps the About window with the build timestamp, ad-hoc signs the bundle, and writes the result to `dist/LLMmonitor.app`. The project targets macOS 14 or later.

For Xcode development, open `LLMmonitor.xcodeproj` and choose the **LLMmonitor** scheme. Xcode builds the same application target and stamps the About build number during each build.

## Local data

The machine library is stored at:

```text
~/Library/Application Support/LLMmonitor/machines.json
```

## Bundle identifier

This project uses `net.quantumpenguin.LLMmonitor`. Use the `net.quantumpenguin.*` namespace for new app and extension targets.

## Windows companion

The `Windows/` directory contains a Windows 11 WPF companion targeting .NET 9. It polls Ollama, llama.cpp/OpenAI-compatible, and LM Studio inventories; stores a per-user machine list; scans the active IPv4 `/24`; and can query NVIDIA telemetry over an existing SSH alias. Windows-specific build, test, and installation instructions are in [Windows/README.md](Windows/README.md).

The self-contained `win-x64` build includes native-library extraction required by WPF. The installer places the app under `%LOCALAPPDATA%\Programs\LLMmonitor`, creates desktop and Start menu shortcuts, and registers LLMmonitor under the current Windows user's Installed apps. The machine list remains under `%LOCALAPPDATA%\LLMmonitor\machines.json`.

### Current deployment status (2026-12-20)

The Windows version is installed for the `root` Windows account on all three hosts below. The installed executables were verified to have the same SHA-256, `F923AAFDEBA03B4D9675B66917112722058A5E667313220274A7B574899D9FAB`. Windows Installed apps registration and both shortcuts were present on each host.

| Host | Address used | Deployment status |
| --- | --- | --- |
| Hal | `192.168.4.78` | Installed and file hash verified |
| Cheyenne | `192.168.4.54` | Installed and file hash verified; `.101` was unreachable during deployment |
| Cartouche | `192.168.5.239` | Installed and file hash verified; SSH host key matched the previously recorded Cartouche key |

The four Windows monitor smoke tests passed on Hal. Cheyenne's initial single-file build failed during WPF startup with `DllNotFoundException`; enabling native-library extraction fixed that packaging fault. A later launch in Cheyenne's logged-in session stayed alive for at least 15 seconds without a new crash, although its window visibility could not be confirmed over SSH. The latest desktop launch should be confirmed interactively on Cheyenne.
