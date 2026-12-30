# Building RONIN Community

This Windows 11 x64 preview supports local commands and text replies. The setup package adds local dictation. Private voice files, credentials and user profiles stay outside the build.

## Clean build

Use a fresh local checkout and a standard Windows account. Install Windows updates for .NET Framework 4.8.1 and Windows SQLite. Use PowerShell 7.2 or newer, Git, Python 3.11 or newer, Node.js 24 with npm, and Inno Setup 6 for packaging. Internet access is required for uncached dependencies. WebView2 and the Visual C++ x64 runtime support scenes and native components.

The build restores the [offline resources](docs/OFFLINE-UPDATE.md) with `scripts/restore-offline.py`. It verifies the WordNet archive and selected model data, caches the inputs in `local/offline` and creates `core/wordnet.pack` and `core/surfaces.pack`. Keep the generated files out of Git. See [sources and credits](docs/OFFLINE-SOURCES.md).

From the project root, run these commands individually. Stop if any command fails.

~~~powershell
npm.cmd ci --prefix apps/scene --ignore-scripts --no-audit --no-fund
pwsh -NoProfile -File scripts/build.ps1
.\out\RONIN.exe
~~~

Type **What's 15% of 250?** and check for **37.50** or its numeric equivalent. Press **F1** and try **Show off a mechanical pen**. Close RONIN before packaging. Keep the output folder together. For another clean build, use a new checkout or move your previous output aside.

## Package and review

Replace the placeholder with the full path to the Inno Setup compiler.

~~~powershell
pwsh -NoProfile -File installer/community/build-setup.ps1 -InnoCompiler '<ISCC.exe path>'
Get-FileHash -Algorithm SHA256 .\release\RONIN-Community-Setup.exe
~~~

Review that exact executable on a clean Windows 11 x64 test account. Record its hash, Windows version, selected components, results and errors. A successful build alone doesn't establish a successful installation.

- **Offline path** — Deselect downloads. Verify Start menu launch, local arithmetic and the setup guide. Silent installation skips the online components.
- **Online path** — On a fresh test account, review each selected download before agreeing. Test the 3D view, local dictation and a complete chat turn. Check optional tools separately. Only enable the microphone with permission.
- **Recovery** — Try a failed download and retry just that component using the installed **RONIN Community setup guide**. Restart Windows for code 3010. Leave signature checks and Windows protections enabled.
- **Removal** — Exit RONIN, back up the isolated profile at %LOCALAPPDATA%\RONIN Community and uninstall through Windows Settings. Confirm the shortcuts are gone and the profile survives. The next installation needs a fresh program folder.

Ollama, Qwen, Microsoft runtimes and optional tools are separate installations. They remain after uninstall. Never include a populated profile, local model cache, personal recordings or diagnostic logs in a distribution.


### Web installer

Use Inno Setup 6.5 or later with download and SHA-256 support. Add `-Web` to the build-setup.ps1 command for `web-release/RONIN-Community-Web-Setup.exe`. This smaller installer retrieves seven models (372,314,494 bytes in total) over HTTPS and checks each digest, including when run silently. Only the full setup allows installation with no recognition downloads.

The release directory and web-release directory must be fresh. Keep the published checksum next to its matching installer. The fixture variant `-Fixture` is for isolated testing only. Never distribute a test installer or a private build.
