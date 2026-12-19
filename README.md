# Ananke

Ananke is a local Windows controller for configuring and managing AI model services. It runs independently of the inference engines and keeps service configurations on your computer.

## Quick start

1. Open the [latest Windows release](https://github.com/ssgeejr/ananke/releases/latest) and download `Ananke-Setup-<version>-win-x64.exe` and its `.sha256` checksum. The installer supports Windows 10 (version 2004 or newer) and Windows 11 on x64. It includes the .NET runtime and WinSW, so no separate .NET installation is needed.
2. Verify the downloaded installer with PowerShell's `Get-FileHash` and compare the result to the published checksum. The installer is unsigned. Run it under your regular Windows account with access to `C:\dev\ai` and `C:\bin`.
3. Open **Ananke** from the Start menu or desktop. A fresh installation opens an empty library at [the local dashboard](http://127.0.0.1:8090/).
4. Download a suitable Windows inference engine from [llama.cpp releases](https://github.com/ggml-org/llama.cpp/releases) or [Gufo releases](https://github.com/gufo-org/gufo/releases). Extract the engine and obtain the GGUF model you want to run.
5. Select **Add new model**, enter a name, choose the engine and browse to the GGUF. If your engine is installed outside the default paths below, choose **Manual** and enter its executable and working directory. Pick an available port (for example, 8080 for Gufo or 8082 for a new llama.cpp model).
6. Review and save the configuration. In **Manage**, select **Install**, approve the Windows service elevation prompt, then select **Start**. When the service reports Ready, copy its API address and served model ID into your client.

To upgrade, close the Ananke controller from Settings and run the newer installer. Existing model services can continue running. Setup backs up the previous controller and preserves model configurations, wrappers and weights. Removing Ananke via Windows Installed apps also preserves these files. Manage service uninstallations from Ananke before removing the controller if you want them removed.

### Command-line options

The executable remains a desktop application. In PowerShell, pipe command output to the terminal so it waits for the GUI executable to finish.

```powershell
& 'C:\dev\ai\ananke\Ananke.exe' --version | Out-Host
& 'C:\dev\ai\ananke\Ananke.exe' --help | Out-Host
& 'C:\dev\ai\ananke\Ananke.exe' --status | Out-Host
```

`--status` reports the currently configured model services and management port without changing their state. `--no-browser` runs the local controller without opening a browser. Launching without arguments opens the dashboard.

## Reference system

> **Reference hardware:** AMD Strix Halo with 128 GiB of unified memory, configured for 32 GiB of Windows host memory and 96 GiB of dedicated AI graphics memory.

### Verified server hardware and memory allocation

The reference system uses an AMD Ryzen AI Max+ 395 (Strix Halo), Radeon 8060S integrated GPU and 128 GiB of physical LPDDR5X unified memory. Its configured memory split allocates 32 GiB for Windows and 96 GiB for AI workloads.

Local measurements on 2026-12-19 confirm this allocation.

| Hardware measurement | Actual reading | Source |
| --- | ---: | --- |
| Installed physical memory | 128.000 GiB (137,438,953,472 bytes) | Sum of `Win32_PhysicalMemory.Capacity` |
| Windows-visible physical memory | 31.647 GiB (33,981,009,920 bytes) | `Win32_ComputerSystem.TotalPhysicalMemory` |
| Dedicated GPU memory exposed by DXGI | 95.829 GiB (102,895,403,008 bytes) | Ananke `/api/memory`, Radeon 8060S |
| Processor | Ryzen AI Max+ 395, 16 cores / 32 threads | `Win32_Processor` |

The small differences between configured and reported capacities reflect reserved memory and usable capacity reporting. Both pools are carved from the same physical LPDDR5X memory. Use the dedicated GPU capacity and current GPU usage for model-fit calculations. Windows-visible RAM is the host-memory pool for the operating system and applications. Track its available memory separately from VRAM, without adding shared GPU memory to the installed physical total.

AMD confirms that Strix Halo supports up to 128 GB of unified memory with up to 96 GB assigned to graphics through Variable Graphics Memory. GMKtec explicitly documents the EVO-X2's adjustable 96 GB graphics-memory allocation for the 128 GB model.

- [AMD Ryzen AI Max+ 395 specifications](https://www.amd.com/en/products/processors/laptop/ryzen/ai-300-series/amd-ryzen-ai-max-plus-395.html)
- [AMD explanation of Variable Graphics Memory and the 128 GB / 96 GB configuration](https://www.amd.com/en/blogs/2025/amd-ryzen-ai-max-395-processor-breakthrough-ai-.html)
- [GMKtec EVO-X2 specifications](https://www.gmktec.com/products/amd-ryzen%E2%84%A2-ai-max-395-evo-x2-ai-mini-pc)
- [GMKtec graphics-memory configuration guide](https://www.gmktec.com/pages/guides-how-to-tutorial)

### Measured inference performance on this server

On 2026-12-19, short tests with the same 25 GiB Gemma 4 26B-A4B Q8_0 GGUF produced the following results.

| Test | Observed throughput |
| --- | ---: |
| llama.cpp Vulkan, 99 GPU layers, flash attention, tg32 | 45.80 tokens/s |
| Gufo (Gemma-4), native HIP benchmark, tg8 | 0.83 tokens/s |
| Gufo (Gemma-4), HTTP completion, 16 generated tokens | 0.73 tokens/s |
| Gufo HIP device-copy bandwidth diagnostic | 206.2 GB/s median |

The same-model comparison establishes that this server can generate tens of tokens per second. The measured Gufo slowdown warrants investigation of the Gemma 4 extension, Windows HIP runtime and inference path. These are short diagnostic runs, so the exact underlying software cause remains to be established.

Ananke is a local Windows controller for Gufo and [llama.cpp](https://github.com/ggml-org/llama.cpp) model services. Open the **Ananke** desktop shortcut to access [the local UI](http://127.0.0.1:8090/). The controller listens on IPv4 loopback only.

## Starting models

**User testing and normal operation go through Ananke only.** Use the Ananke UI to configure, install, start, stop, restart, switch and uninstall models.

**For developer testing, troubleshooting and debugging, use the simplest method that answers the question.** This can include launching an engine directly, invoking a WinSW wrapper, running a script or sending an API request. When verifying the user workflow, use Ananke from start to finish.

In **Running**, select **Install** if needed, then **Start**. Ananke sends the request through the model’s named WinSW wrapper. Windows starts the registered service, and WinSW reads the matching XML to find the engine, working directory and arguments. Ananke verifies readiness and the served model ID.

**Automatic startup at boot** lets Windows bring back installed services even when Ananke is closed. Closing the browser or choosing **Settings → Shut down Ananke** leaves model services running.

## Empty first launch

**The only configuration folder is `C:\dev\ai\ananke`.** Startup and Refresh read top-level WinSW XML files and check for matching executables. With only the controller executable present, there are no configured models, services or endpoints. Engine installations, GGUF files, old JSON drafts, nested backups, loose executables and Windows registrations never populate the inventory.

- **Running** shows every configuration, including stopped and uninstalled pairs. Ananke checks listener ownership, readiness and served ID for managed services. **Manage** opens configuration and service controls.
- **Library** contains the configurations in this folder. External or modified XML is read-only. Review it before cloning settings into a new definition.
- **Settings** shows both built-in engine paths. You can explicitly save the optional file picker location and context defaults to `settings.json`. The picker location only controls where the file dialog opens.

## Engine paths

Choosing an engine selects **Default** and fills in the two paths WinSW uses in the service XML. Selecting a path never launches the engine.

| Engine | Executable | Working directory |
| --- | --- | --- |
| Gufo | `C:\dev\ai\gufo\gufo.exe` | `C:\dev\ai\gufo` |
| Gufo (Gemma-4) | `C:\dev\ai\gufo-0.37.0-gemma4\bin\gufo.exe` | `C:\dev\ai\gufo-0.37.0-gemma4\bin` |
| llama.cpp | `C:\dev\ai\llama.cpp\build\bin\Release\llama-server.exe` | `C:\dev\ai\llama.cpp\build\bin\Release` |

Choose **Manual** under **Engine paths** to browse for a different build or enter a separate working directory. Switching back to **Default** restores the pair above. Changing engines also resets both paths. The XML preview shows the values used for launch.

## Create a service

**Browse** beside **Find Model** opens a local file picker in the form. It starts at `C:\dev\ai\models`, the starting folder saved in Settings, or the current file’s folder if one is already selected. Open folders, use **Up**, or enter a folder path and press **Go**. Filtering applies to the current folder. Choose any part of a split model to check its full set. The picker reads one folder at a time and never adds files to the library. **Cancel** returns to the form without changing the selection.

1. Choose **Add new model**, give it a unique filename, choose an engine and select a GGUF file. Ananke checks the named parts of a split model. Weights and companion files stay in place.
2. Review the served ID, port and launch options. Port 8080 is reserved for Gufo and 8081 for Qwen3.5 4B on llama.cpp. Other llama.cpp models need a free port. The model API defaults to loopback. Selecting all interfaces changes the exposure of that model API.
3. **Run checks** examines files, naming, options, port use and memory. Static checks cannot establish whether a model fits in memory or works with a particular engine build.
4. **Preview XML** optionally shows the proposed definition. **Save model** copies [WinSW](https://github.com/winsw/winsw/releases/tag/v2.12.0) from `C:\bin\WinSW-x64.exe` to `<model name>.exe` and writes `<model name>.xml` beside it. The XML includes editable settings in a comment. No model JSON file is needed.
5. In Ananke, **Install** registers the named wrapper with Automatic startup and leaves it stopped. Select **Start** to load the model now. Avoid installing multiple automatic services on the same port. Windows may prompt for elevation for each service action. The [LocalService account](https://github.com/winsw/winsw/blob/v2.12.0/doc/xmlConfigFile.md#localservice-account) needs read access to the engine and weights and write access to logs and cache. Ananke does not change firewall rules or file permissions.

Only use trusted executables and a trusted local Windows account. Inspect the entire configuration before approving elevation. Imported XML is parsed for recognized fields only. Unsupported flags and service hooks are discarded.

## Manage an installed service

**Edit configuration → Save changes** backs up the EXE and XML under `backups`, updates the XML and flags installed services for **Re-Install**. The last installed XML hash is stored under the pair's backup folder. Stop a running service before editing its port.

**Re-Install** stops a running service, uninstalls it and installs it again. Select **Start service after re-installation** to start it immediately. Each step waits for verification. **Uninstall** removes the Windows registration and keeps the EXE, XML and weights. Service commands run through the named WinSW executable. Switching waits for port release and attempts to restart the previous service if the replacement fails.

Use **Manage → Delete** to remove an uninstalled model configuration from Ananke. Confirm the deletion to move its EXE and XML into the backups folder. Model weights and logs remain on disk.

Ananke reads the largest hardware adapter's dedicated capacity through DXGI and matches it to the Windows GPU counters by adapter ID. Free VRAM is capacity minus current dedicated usage. Shared GPU usage and Windows RAM are separate. Preview and load checks compare the weight files with free VRAM when available. These checks cannot predict runtime allocations or cache size.

## Build and test the Ananke controller

See [BUILD_STEPS.md](BUILD_STEPS.md) for the full Windows build, test, deployment and verification procedure.

These developer commands restore dependencies, run isolated tests and publish the controller. They never launch an LLM engine. Use the Windows x64 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) from the repository root in PowerShell.

```powershell
dotnet restore tests --source https://api.nuget.org/v3/index.json
dotnet run --project tests --no-restore
dotnet publish src -c Release --no-restore -o "$env:LOCALAPPDATA\AnankeBuild\publish"
```

Deploy the published controller to `C:\dev\ai\ananke\Ananke.exe`. The integration checks use a temporary folder and a copy of the original WinSW binary for a read-only status check. They do not register or start model services. For user acceptance testing, verify model loading and switch recovery through Ananke.
