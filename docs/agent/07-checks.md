# 07 — Read-only diagnostic checks

There is no database. These are the read-only checks to run on (or ask the user to run on) the machine. Each answers
one named question. All commands are PowerShell and **only read**. None changes files, settings or processes.

<a id="q1"></a>
## Q1 — Is this Windows, and which version?

```powershell
[System.Environment]::OSVersion.VersionString; [System.Runtime.InteropServices.RuntimeInformation]::OSDescription
```
Not Windows → [P1](05-triage.md#p1) step 1.

<a id="q2"></a>
## Q2 — Classic console or Windows Terminal? **[external]**

Run **in the same kind of window the game opens in**:
```powershell
if ($env:WT_SESSION) { 'Windows Terminal' } else { 'Not Windows Terminal (likely conhost)' }
```
Windows Terminal sets `WT_SESSION`. A double-clicked exe opens in whatever the Windows "default terminal application"
setting says. Ask the user what that setting is. Windows Terminal → [P2](05-triage.md#p2) step 1. A game started with
`start-conhost.cmd` or `run-game.ps1` runs in conhost regardless.

<a id="q3"></a>
## Q3 — Is the working directory the game's output folder?

From the folder the game is launched in:
```powershell
Get-Location; Get-ChildItem -Name *.exe, ConsoleEngine.Logger.exe
```
Only matters for games with `EnableLogger`: the logger exe is started by relative name ([P1](05-triage.md#p1) step 4).
Map files no longer depend on it: they are read next to the exe ([Q17](#q17), [P1](05-triage.md#p1) step 5).

<a id="q4"></a>
## Q4 — Is the logger exe where `Log.Start` will look?

```powershell
Test-Path .\ConsoleEngine.Logger.exe
```
Run from the launch folder. `False` while `EnableLogger = true` → [P1](05-triage.md#p1) step 4.

<a id="q5"></a>
## Q5 — Is TCP port 11000 already taken?

```powershell
Get-NetTCPConnection -LocalPort 11000 -ErrorAction SilentlyContinue | Select-Object LocalAddress,State,OwningProcess
Get-Process -Id (Get-NetTCPConnection -LocalPort 11000 -ErrorAction SilentlyContinue).OwningProcess -ErrorAction SilentlyContinue | Select-Object Id,ProcessName
```
Any row with the game not running → [P1](05-triage.md#p1) step 3.

<a id="q6"></a>
## Q6 — Is this map file valid for `WorldLoader`?

```powershell
$f = '.\Assets\Maps\map1.txt'
$l = Get-Content $f
$h = $l | Where-Object { $_ -like '!*' }
$g = $l | Where-Object { $_ -notlike '!*' }
"headers:";  $h
"headers without ':'"; $h | Where-Object { $_ -notmatch ':' }
$w = [int](($h | Where-Object { $_ -match '^!width\s*:' }) -replace '.*:\s*','')
$ht = [int](($h | Where-Object { $_ -match '^!height\s*:' }) -replace '.*:\s*','')
"width=$w height=$ht rows=$($g.Count) maxRowLen=$(($g | Measure-Object Length -Maximum).Maximum)"
"S count=$((($g -join '').ToCharArray() | Where-Object { $_ -eq 'S' }).Count)  F count=$((($g -join '').ToCharArray() | Where-Object { $_ -eq 'F' }).Count)"
"last header line index=$([array]::LastIndexOf($l, ($h | Select-Object -Last 1)))  first grid line index=$([array]::IndexOf($l, ($g | Select-Object -First 1)))"
```
Expected for a loadable map ([04 § F6](04-flows.md#f6)):

| Check | Must be | Else |
|---|---|---|
| Headers without `:` | none | `IndexOutOfRangeException` |
| `!power`, `!sequences` | integers > 0 | `FormatException` / instant game over |
| `maxRowLen` ≤ width, `rows` ≤ height | yes | `IndexOutOfRangeException` |
| S count | ≥ 1 (the last one wins) | `NullReferenceException` |
| F count | ≥ 1, not adjacent | level can't be finished / double finish |
| last header index < first grid index | yes | rows silently dropped or wiped |

Key matching in `WorldLoader` lower-cases the key, so `!Width` works. The regex above assumes lower case.

<a id="q7"></a>
## Q7 — Is the .NET 11 runtime present?

```powershell
dotnet --list-runtimes | Select-String 'Microsoft.NETCore.App 11.'
```
All projects target `net11.0`. Nothing → install the .NET 11 runtime.

<a id="q8"></a>
## Q8 — What FPS is the user getting?

No in-game display exists. Options: (a) the logger title `Game FPS: n` in Asteroids.Ecs/ConsoleGame-style builds with
`ShowFps` + `EnableLogger`, or (b) ask about the machine. Use it in [03 § Power](03-rules.md#power):
power per TerraForM move ≈ `0.64 × (0.1 × FPS + 1)`.

<a id="q9"></a>
## Q9 — Does the code still say what these docs say? (developer checkout)

```powershell
git grep -n "RotateMap" -- Examples/TerraForM
git grep -n "11000\|ConsoleEngine.Logger.exe" -- ConsoleEngine
dotnet test --no-build
```

<a id="q10"></a>
## Q10 — Are the games where the launcher looks? (developer checkout)

```powershell
Get-ChildItem Examples\*\bin\*\net11.0\*.exe -Name
```
Each game in `GameCatalog.Games` needs
`Examples\<ProjectName>\bin\<same configuration as the launcher>\net11.0\<ProjectName>.exe` (no `.exe` on macOS/Linux). → [P16](05-triage.md#p16) step 2.

<a id="q11"></a>
## Q11 — Is there an EternalDigger save, and was one set aside?

```powershell
Get-ChildItem "$env:LOCALAPPDATA\EternalDigger" -ErrorAction SilentlyContinue | Select-Object Name, Length, LastWriteTime
```
On macOS: `ls -l ~/Library/Application\ Support/EternalDigger`; on Linux: `ls -l ~/.local/share/EternalDigger`.
`save.dat` is the slot (`SaveFile.DefaultPath`). `save.dat.bad` = a save that couldn't be read and was moved aside;
`save.dat.tmp` left behind = a save was interrupted (the old `save.dat` is intact). No folder = never saved. →
[P17](05-triage.md#p17) step 8.


<a id="q12"></a>
## Q12 — Are the Lua scripts and `lua54.dll` in the output folder?

From the game's output folder (the one holding the exe):
```powershell
Get-ChildItem -Recurse -Name -Include *.lua; Get-ChildItem -Recurse -Name -Filter lua54.dll
```
No `.lua` files → the `.csproj` lacks `CopyToOutputDirectory` for them ([P19](05-triage.md#p19) step 1). No
`runtimes\<rid>\native\lua54.dll` for this machine's architecture → [P19](05-triage.md#p19) step 2.

<a id="q13"></a>
## Q13 — Can this machine make the OpenGL 3.3 context `GlRenderer` needs?

From the output folder of the program that uses `GlRenderer`:
```powershell
Get-ChildItem -Recurse -Name -Filter glfw3.dll; Get-CimInstance Win32_VideoController | Select-Object Name, DriverVersion
```
No `runtimes\win-x64\native\glfw3.dll` (or the folder for this machine's architecture) → [P21](05-triage.md#p21)
step 1 (partial copy). A video controller named `Microsoft Basic Display Adapter`, or a remote desktop / VM session,
usually means no OpenGL 3.3 core profile **[external]**. In a developer checkout, `dotnet test
ConsoleEngine.Rendering3D.OpenGL.Tests` answers it: tests ignored with `OpenGL 3.3 not available` mean no context. Two video controllers (an integrated one and a discrete one) → which one OpenGL runs on is `GlRenderer.Description` ([P21](05-triage.md#p21) step 5).

<a id="q14"></a>
## Q14 — Can this console do 24-bit colour (VT sequences)?

In the same kind of window the game opens in:
```powershell
[System.Environment]::OSVersion.Version; Write-Host "$([char]27)[48;2;255;128;0m  orange?  $([char]27)[0m"
```
Build 14393 (Windows 10 1607) or newer and an orange block → VT works in that console, so `SetTrueColor` should
succeed. Literal `[48;2;...` text instead → VT is not available there ([P2](05-triage.md#p2) step 7). **[external]**:
PowerShell turns VT on for its own output, so an orange block is strong, not certain, evidence for the game.

macOS/Linux (`CrossPlatformConsoleHandler`): `echo $COLORTERM $CONSOLE_ENGINE_COLORS`. `truecolor` or `24bit` (or
`CONSOLE_ENGINE_COLORS=truecolor`) → 24-bit is used; anything else → 16 colours. `printf '\e[48;2;255;128;0m  orange?
\e[0m\n'` shows whether the terminal can, if the variable is missing.

<a id="q15"></a>
## Q15 — Can this checkout export Kartster tracks? (developer checkout)

From the repo root:
```powershell
Test-Path C:\Forse\kartster-server\src\Kartster\Kartster.csproj; Test-Path C:\Forse\kartster-server\src\Kartster\bin
```
`tools/KartsterExport` references the original Kartster's `Kartster.csproj` through `KartsterRoot` (default
`C:\Forse\kartster-server`; another folder needs `-p:KartsterRoot=<folder>`). `False` on the first line → no
original here, so no exporting; the game itself only needs the files already in `Examples/Kartster/Assets/Tracks`.
`False` on the second → build the original first (`dotnet build src/Kartster/Kartster.csproj` in its folder). Then
`dotnet run --project tools/KartsterExport -- list` prints the built-in track ids.

<a id="q16"></a>
## Q16 — Is there a saved Kartster time-trial ghost?

```powershell
Get-ChildItem "$env:LOCALAPPDATA\Kartster\ghosts" -ErrorAction SilentlyContinue | Select-Object Name, Length, LastWriteTime
```
One `<track>.<kart>.ghost` per track and kart with a best lap (`GhostFile.PathFor`), written the moment a lap beats
the best. Its size is 20 + 16 bytes per fixed step of the lap (about 77 KB for a 40 s lap). No folder or no file for
that track and kart = no best lap yet, so no ghost. A file that is there but shows no ghost is unreadable
(`GhostFile.Read`: damaged, cut short, or from another format version or step) and is ignored; the next best lap
overwrites it. `<file>.tmp` left behind = a save was interrupted (the old file is intact). Delete the file to drop
the ghost.

<a id="q17"></a>
## Q17 — Is the asset where `GameBase.Assets` looks?

`GameBase.Assets` reads `<exe folder>\Assets\<path>`, whatever the working directory is. From the game's output folder
(the one with the exe), with the path from the `Asset '…' not found at '…'` message:
```powershell
Test-Path .\Assets\Maps\map1.txt; Get-ChildItem -Recurse -Name .\Assets
```
`False` → the `.csproj` doesn't copy the file to the output (`CopyToOutputDirectory`), or the name differs. On macOS
and Linux compare the case of each folder and file name too. → [P22](05-triage.md#p22) step 1.

<a id="q18"></a>
## Q18 — Can Doom find a WAD?

From the Doom output folder (the one holding `Doom.exe`):
```powershell
$env:DOOM_WAD; Test-Path .\DOOM1.WAD; Test-Path .\wad\DOOM1.WAD; Test-Path .\wad\freedoom1.wad; if (Test-Path .\DOOM1.WAD) { (Get-Item .\DOOM1.WAD).Length }
```
All empty/False → no WAD where `WadLocator` looks ([P23](05-triage.md#p23) step 1). `Examples/Doom/get-freedoom.ps1` puts
`freedoom1.wad` in `Examples/Doom/wad/`; it reaches `wad\` here only after a rebuild. The shareware v1.9 `DOOM1.WAD`
is 4 196 020 bytes; a much smaller file is likely cut short ([P23](05-triage.md#p23) step 2).
