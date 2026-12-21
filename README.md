# Ananke

Ananke is an open-source Windows x64 application for configuring and managing local AI model services. It supports Gufo, Gufo (Gemma-4), and llama.cpp. The controller runs independently of the inference engines and stores service configurations locally.

![Ananke Running dashboard with GPU memory monitoring and configured model services](ss00_main.png)

## Quick start

1. Open the [latest Windows release](https://github.com/ssgeejr/ananke/releases/latest) and download `Ananke-Setup-<version>-win-x64.exe` and its `.sha256` checksum. The installer supports Windows 10 (version 2004 or newer) and Windows 11 on x64. It includes the .NET runtime and WinSW, so no separate .NET installation is needed.
2. Verify the downloaded installer with PowerShell's `Get-FileHash` and compare the result to the published checksum. The installer is unsigned. Run it under your regular Windows account.
3. Open **Ananke** from the Start menu or desktop. A fresh installation has an empty model library and no configured engine paths. The dashboard is available at [the local management address](http://127.0.0.1:8090/).
4. Download a suitable Windows inference engine from [llama.cpp releases](https://github.com/ggml-org/llama.cpp/releases) or [Gufo releases](https://github.com/gufo-org/gufo/releases). Extract the engine and obtain the GGUF model you want to run.
5. Select **Add new model**, enter a name and an optional description, choose the engine and browse to its executable and GGUF. The executable's parent directory is suggested as the working directory. Select **Remember these engine paths for new models** to reuse the paths, or configure engines under Settings. Pick an available port.
6. Review and save the configuration. In **Manage**, select **Install**, approve the Windows service elevation prompt, then select **Start**. When the service reports Ready, copy its API address and served model ID into your client.

To upgrade, close the Ananke controller from Settings and run the newer installer. Existing model services can continue running. Setup backs up the previous controller and preserves model configurations, wrappers and weights. Removing Ananke via Windows Installed apps also preserves these files. Manage service uninstallations from Ananke before removing the controller if you want them removed.

If upgrading from version 1.2.0, uninstall its controller through Windows Installed apps first, then install the current version. Your per-user TOML and model service pairs are retained.

### Command-line options

The executable remains a desktop application. In PowerShell, pipe command output to the terminal so it waits for the GUI executable to finish.

```powershell
& "$env:LOCALAPPDATA\Ananke\Ananke.exe" --version | Out-Host
& "$env:LOCALAPPDATA\Ananke\Ananke.exe" --help | Out-Host
& "$env:LOCALAPPDATA\Ananke\Ananke.exe" --status | Out-Host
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

### Reference inference benchmark

On 2026-12-19, short tests with the same 25 GiB Gemma 4 26B-A4B Q8_0 GGUF produced the following results.

| Test | Observed throughput |
| --- | ---: |
| llama.cpp Vulkan, 99 GPU layers, flash attention, tg32 | 45.80 tokens/s |
| Gufo (Gemma-4), native HIP benchmark, tg8 | 0.83 tokens/s |
| Gufo (Gemma-4), HTTP completion, 16 generated tokens | 0.73 tokens/s |
| Gufo HIP device-copy bandwidth diagnostic | 206.2 GB/s median |

The same-model comparison establishes that this server can generate tens of tokens per second. The measured Gufo slowdown warrants investigation of the Gemma 4 extension, Windows HIP runtime and inference path. These are short diagnostic runs, so the exact underlying software cause remains to be established.

The controller listens on IPv4 loopback only. The model service's bind address is configured independently.

## Starting models

**User testing and normal operation go through Ananke only.** Use the Ananke UI to configure, install, start, stop, restart, switch and uninstall models.

**For developer testing, troubleshooting and debugging, use the simplest method that answers the question.** This can include launching an engine directly, invoking a WinSW wrapper, running a script or sending an API request. When verifying the user workflow, use Ananke from start to finish.

In **Running**, select **Install** if needed, then **Start**. Ananke sends the request through the model’s named WinSW wrapper. Windows starts the registered service, and WinSW reads the matching XML to find the engine, working directory and arguments. Ananke verifies readiness and the served model ID.

**Automatic startup at boot** lets Windows bring back installed services even when Ananke is closed. Closing the browser or choosing **Settings → Shut down Ananke** leaves model services running.

## Empty first launch

Installation creates the following per-user locations.

| Purpose | Path |
| --- | --- |
| Application and bundled WinSW | `%LOCALAPPDATA%\Ananke` |
| Application and engine settings | `%USERPROFILE%\config\ananke\config.toml` |
| Model service EXE/XML pairs | `%USERPROFILE%\config\ananke\models` |

Startup and Refresh read the top-level WinSW XML files in the models folder and check for matching executables. A fresh installation has an empty library. It does not discover model weights or existing Windows service registrations automatically.

- **Running** shows every configuration, including stopped and uninstalled pairs. Ananke checks listener ownership, readiness and served ID for managed services. **Manage** opens configuration and service controls.
- **Library** contains the configurations in this folder. External or modified XML is read-only. Review it before cloning settings into a new definition.
- **Settings** reads saved engine configurations from `config.toml`. The engine list starts empty. Use **Add engine**, **Edit** or **Delete** to manage saved paths. The optional picker location and context settings are stored in the same file.
- Model descriptions are stored in `config.toml`, displayed in the Running, Library, and Manage views, and included in library search. Edit a description independently of the Windows service configuration.

![Ananke Model Library showing searchable model configurations, descriptions and service status](ss01_library.png)

Existing pre-1.2 installations use a different configuration directory. Setup preserves those files and service registrations. To migrate a service, uninstall it using the previous controller, then import or recreate its configuration in the new controller. Review all arguments before installing again.

## Engine paths

Choose one of the supported engines. Each has its own configurable executable and working directory.

![Ananke Settings showing configuration locations, engine management and new model defaults](ss02_settings.png)

| Engine | Executable |
| --- | --- |
| Gufo | `gufo.exe` |
| Gufo (Gemma-4) | `gufo.exe` from the Gemma-4 build |
| llama.cpp | `llama-server.exe` |

On the first model, browse for the selected engine. Its paths can be saved as defaults for new models in the model form or Settings. Choose **Manual** to override them for one profile. Existing saved service definitions retain their own paths when defaults change. The XML preview shows the values used for launch.

## Create a service

**Browse** beside **Find Model** opens a local file picker in the form. It starts at your user profile, the starting folder saved in Settings, or the current file’s folder if one is already selected. Open folders, use **Up**, or enter a folder path and press **Go**. Filtering applies to the current folder. Choose any part of a split model to check its full set. The picker reads one folder at a time and never adds files to the library. **Cancel** returns to the form without changing the selection.

1. Choose **Add new model**, give it a unique filename, choose an engine and select a GGUF file. Ananke checks the named parts of a split model. Weights and companion files stay in place.
2. Review the served ID, port and launch options. Any free port from 1 to 65535 is permitted except 8090, which belongs to Ananke. The model API defaults to loopback. Selecting all interfaces changes the exposure of that model API.
3. **Run checks** examines files, naming, options, port use and memory. Static checks cannot establish whether a model fits in memory or works with a particular engine build.
4. **Preview XML** optionally shows the proposed definition. **Save model** copies the bundled [WinSW](https://github.com/winsw/winsw/releases/tag/v2.12.0) from the application directory to `<model name>.exe` in the models folder and writes `<model name>.xml` beside it. The XML contains the complete service configuration.
5. In Ananke, **Install** registers the named wrapper with Automatic startup and leaves it stopped. Select **Start** to load the model now. Avoid installing multiple automatic services on the same port. Windows may prompt for elevation for each service action. Ananke grants the [LocalService account](https://github.com/winsw/winsw/blob/v2.12.0/doc/xmlConfigFile.md#localservice-account) access to service files, selected engine files and weights, and write access to its log and cache directories as needed. If a protected engine directory requires additional permissions, an administrator must grant the required access. Ananke does not change firewall rules.

Only use trusted executables and a trusted local Windows account. Inspect the entire configuration before approving elevation. Imported XML is parsed for recognized fields only. Unsupported flags and service hooks are discarded.

## Manage an installed service

**Edit configuration → Save changes** backs up the EXE and XML under `backups`, updates the XML and flags installed services for **Re-Install**. The last installed XML hash is stored under the pair's backup folder. Stop a running service before editing its port.

**Re-Install** stops a running service, uninstalls it and installs it again. Select **Start service after re-installation** to start it immediately. Each step waits for verification. **Uninstall** removes the Windows registration and keeps the EXE, XML and weights. Service commands run through the named WinSW executable. Switching waits for port release and attempts to restart the previous service if the replacement fails.

Use **Manage → Delete** to remove an uninstalled model configuration from Ananke. Confirm the deletion to move its EXE and XML into the backups folder and remove its description from TOML. Model weights and logs remain on disk.

Ananke reads the largest hardware adapter's dedicated capacity through DXGI and matches it to the Windows GPU counters by adapter ID. Free VRAM is capacity minus current dedicated usage. Shared GPU usage and Windows RAM are separate. Preview and load checks compare the weight files with free VRAM when available. These checks cannot predict runtime allocations or cache size.

## Build and test the Ananke controller

See [BUILD_STEPS.md](BUILD_STEPS.md) for the full Windows build, test, deployment and verification procedure.

These developer commands restore dependencies, run isolated tests and publish the controller. They never launch an LLM engine. Use the Windows x64 [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) from the repository root in PowerShell.

```powershell
dotnet restore tests --source https://api.nuget.org/v3/index.json
dotnet run --project tests --no-restore
dotnet publish src -c Release --no-restore -o ".\AnankeBuild\publish"
```

Use the installer to deploy the controller to `%LOCALAPPDATA%\Ananke\Ananke.exe`. The local integration checks use a temporary folder and WinSW for a read-only status check. Set `ANANKE_TEST_WRAPPER` to a path to the verified WinSW 2.12.0 binary when testing before installation. The release workflow additionally exercises service registration and removal on an isolated Windows runner. For user acceptance testing, verify model loading and switch recovery through Ananke.
