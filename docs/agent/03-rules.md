# 03 — Rules users can dispute

Each rule quotes the identifier that implements it. "Works as coded" is a valid triage outcome when one of these
rules explains the report. Say which rule applies.

## Engine

<a id="frame-loop"></a>
### Frame loop order (`GameBase.Start`)

Every frame, in this order: `GameTime.Update()` → `Input.Instance.Update()` → `_console.Clear()` (only if
`ClearScreenOnEachFrame`) → `Scenes.Update()` → game `OnUpdate()` → `Scenes.Render()` → game `OnRender()` →
`_console.Display()` → `Scenes.Cleanup()`.

- Game-level `OnUpdate`/`OnRender` run **every frame regardless of scene**, after the scene, so they draw on top.
- `Thread.Sleep(100)` runs once before the loop. There is **no frame cap**: the loop runs as fast as the machine
  allows.

<a id="console-output"></a>
### Console output (`ConsoleHandler.Render`, Windows)

- `Display` hands the whole frame to `ConsoleHandler.Render`, which converts it to `CharInfo`s and compares it with the
  frame it wrote last (`ConsoleHandler.FindChangedRows`). It writes only the rows from the **first to the last changed
  row**, in one `WriteConsoleOutput`. A frame equal to the last one writes nothing.
- All rows are written on the first frame, after `InitializeConsole`, and after a failed `WriteConsoleOutput`.
- Anything else that writes into the console buffer (e.g. `System.Console.Write`) is not noticed: those cells stay
  wrong until the game draws something different there.
- Why: conhost's cost scales with the rows written, unchanged or not, and it is almost the whole cost of a frame
  (numbers in `AGENTS.md` § Performance).
- **24-bit colour** (`SetTrueColor(true)`): `GetConsoleMode`, then `SetConsoleMode` with
  `ENABLE_VIRTUAL_TERMINAL_PROCESSING` and `ENABLE_PROCESSED_OUTPUT` on and `ENABLE_WRAP_AT_EOL_OUTPUT` off (writing
  the last column never scrolls). Either call failing returns false (console stays as it was, palette output). The
  16 colours for `PaletteColor` cells are read from the console's colour table (`GetConsoleScreenBufferInfoEx`, again
  after `SetPalette`). `SetTrueColor(false)` gives the original mode back; so do `Close()` and `ProcessExit`.
- While it is on, `Render(pixels, foregroundRgb, backgroundRgb)` builds the frame with `VtFrame.Build`: only cells
  whose character or colours changed since the last written frame, `ESC[row;colH` before each run of changed cells,
  `ESC[38;2;r;g;b` / `48;2;r;g;b` only when the colour differs from the previous written cell (only the layer that
  changed), control characters and NUL as spaces. One `WriteConsoleW`; a failed or short write makes the next frame
  write every cell. A frame equal to the last one writes nothing. Switching between palette and VT output rewrites
  everything on the next frame.

<a id="true-colour"></a>
### True colour (`RenderConsole.TrueColor`, `DrawRgb`)

- Off by default: palette games never call `IConsoleHandler.SetTrueColor` and render through `Render(pixels)`.
- `RenderConsole.TrueColor = true` asks for 24-bit colour: in `Initialize` (after `SetPalette`) or, while the game
  runs, right away. `TrueColorActive` is the handler's answer (`SetTrueColor`); setting `TrueColor = false` turns it
  off again.
- While `TrueColorActive`: `DrawRgb(x, y, char, foregroundRgb, backgroundRgb)` stores `0xRRGGBB` (top byte dropped)
  per cell; every `ConsoleColor` draw (`Draw`, `DrawLine`, `Draw(Span<string>)`, `Clear`, `GlyphRenderSystem`,
  `SpriteRenderSystem`, Lua `console.draw`) stores `IConsoleHandler.PaletteColor`, so the last draw of a cell wins.
  Turning it on marks every cell `PaletteColor`. `Display` calls `Render(pixels, foregroundRgb, backgroundRgb)`.
- While not active (off, or the console can't): `DrawRgb` stores the nearest `ConsoleColor` by squared RGB distance,
  over `Palette` or, without one, the Windows defaults (Campbell). Out-of-screen `DrawRgb` is ignored, like `Draw`.
- Handlers: `IConsoleHandler.SetTrueColor` and the RGB `Render` are default interface methods (`false`, and
  `Render(pixels)`). `CrossPlatformConsoleHandler.SetTrueColor(true)` is true only on a true-colour terminal
  (`CONSOLE_ENGINE_COLORS=truecolor`, or else `COLORTERM` = `truecolor`/`24bit`, read once in the constructor);
  elsewhere it returns false and `DrawRgb` shows the nearest palette colour. While on, its RGB `Render` writes each
  changed cell's `38;2;r;g;b;48;2;r;g;b` (`PaletteColor` = the pixel's `ConsoleColor` from its `SetPalette`
  palette, by default Campbell), diffed against the last frame like palette frames; in half-block (pixel) mode the
  top pixel's RGB is the foreground of `▀`, the bottom one's the background. A switch between palette and RGB frames
  redraws the whole screen. No allocation per frame once the frame text has reached its size
  (`CrossPlatformConsoleHandlerTests`).

<a id="fps"></a>
### Frame-rate dependence

- `GameTime.Delta` = wall time since the previous frame. `GameTime.Fps = (int)(1f / Delta.TotalSeconds)`, which is
  instantaneous rather than averaged, so it jumps around.
- Anything that adds per frame without multiplying by `Delta` runs faster on faster machines. In this repo that is
  **TerraForM `Rover`** (`Position += Velocity`, and power cost per `ApplyForce` call; TerraForM.Ecs scales by `Delta`, see
  [§ TerraForM.Ecs](#terraform-ecs)) and **Asteroids `Player`**
  (`Position += Velocity`). Snake uses a time threshold and does not depend on FPS.

<a id="intervals"></a>
### Intervals (`GameTime.SetInterval(ms, callback)`)

- Run on the game thread, at most **once per frame**, when the accumulated `Delta` reaches `ms`. The accumulator is
  then reset to 0, so the remainder is dropped and the real period is always ≥ `ms` and drifts longer at low FPS.
- `Interval.Pause = true` skips accumulation. `GameTime.ClearInterval` removes it.
- `ShowFps` registers a **100 ms** interval that calls `Log.ReportFps` (`GameBase.Initialize`).

<a id="keys"></a>
### Keys (`InputHandler.Update`, `KeyState`)

| Property | True when |
|---|---|
| `Held` | The key is down (bit `0x8000` of `GetAsyncKeyState`) |
| `Pressed` | **Exactly one frame**: the state changed this frame, the key is down, and it was not `Held` before |
| `Released` | One frame: the state changed and the key is not down |

Gotchas:
- **Global keyboard.** `GetAsyncKeyState` reads the physical keyboard whatever window has focus **[external]**. The
  game reacts to keys typed in other windows.
- **Very quick taps can be missed.** If a key goes down and up between two polls, only the low "pressed since last
  call" bit is set **[external]**. The code treats any change without `0x8000` as a release, so `Pressed` never fires.
  More likely at low FPS.
- `Key` enum (`ConsoleEngine.Abstractions/Inputs/Key.cs`) covers 0–9, A–Z, F1–F12, arrows, ENTER, ESCAPE, SPACE,
  BACKSPACE, TAB (0x09), numpad and a few others. **No Shift/Ctrl/Alt and no OEM keys** (æ, ø, å, punctuation). Raw codes
  0–255 can be read with `GetKey(int)`. 256 or more throws `IndexOutOfRangeException`.
- `Input.GetPressedKeyCodesSpace09AZ()` returns pressed codes that are `32` or `48..90`, i.e. space, digits and
  upper-case letters only.

<a id="scenes"></a>
### Scenes (`SceneManager`)

| Call | Effect |
|---|---|
| `Push(scene)` / `Push<T>()` | Pauses the current top scene, sets `scene.Game` and the scene's asset manager, calls `scene.OnLoad()` **immediately**, pushes it |
| `Pop()` | Removes the top scene, queues it for unload, unpauses the new top. Returns `null` if the stack is empty |
| `Set(scene)` / `Set<T>()` | Queues **every** scene for unload, then `Push(scene)` |
| `Cleanup()` (end of frame) | Calls `OnUnload()` on queued scenes, then disposes each one's `Scene.Assets` scope (if it used one), then `GC.Collect()` |

- Only the **top** scene is updated and rendered. A paused scene neither updates **nor renders**, so whatever is under
  a menu disappears (the screen was cleared).
- On `Set`, the new scene's `OnLoad` runs **before** the old scene's `OnUnload`, which happens at end of frame. So an
  asset both scenes load (a restarted level's map) is never released in between and isn't read from disk again.
- `PreviousScene` throws if the stack is empty, because it calls `Stack.Pop()` unguarded.

### Drawing (`RenderConsole`)

- `Draw(x, y, char…)` and everything built on it (`Draw(string)`, `Draw(Sprite)`, `DrawLine`) **silently clips**
  off-screen cells.
- `Draw(int x, int y, Span<string> rows, …)` has **no bounds check**. Off the right edge it wraps onto the next row.
  Off the bottom/top it throws `IndexOutOfRangeException`.
- `Sprite.Draw(x, y, str, …)` (writing into a sprite) has no bounds check either.
- `Sprite.FromString` splits on `Environment.NewLine` (`\r\n` on Windows). A string with bare `\n` becomes one row.
- Colours: only the 16 `ConsoleColor` values (`GetColorValue` packs fg | bg<<4). More colours is GitHub issue 6.

<a id="logger"></a>
### Logger (`Log`)

- `Log.WriteLine` / `Log.ReportFps` silently drop messages unless the game has `EnableLogger = true`
  (`EnqueueMessage` guard).
- FPS is shown **only in the logger window's title** (`Game FPS: n`), never in the game window.
- Port 11000 and the exe name `ConsoleEngine.Logger.exe` are hard-coded.

<a id="assets"></a>
### Assets (`GameBase.Assets`, `ConsoleEngine.Assets.AssetManager`)

Used by TerraForM (`Load<string[]>` of `Maps/mapN.txt`, [04 § F6](04-flows.md#f6), and its screens
`Sprites/*.sprite`), TerraForM.Ecs (its own `MapLoader`, the same sprites) and Platformer.Ecs (`Maps/level.txt`,
`Sprites/player.sprite`, `Sprites/tile.sprite`) and Kartster (karts, tracks and scenery models, its own `ObjLoader`;
see the last bullet). Plan and phases: `docs/design/asset-loader-plan.md`. Flow:
[04 § F17](04-flows.md#f17).

- `GameBase.Assets` reads from `Assets/` next to the exe (`AppContext.BaseDirectory`), **not** the working directory
  (`DirectoryAssetSource.CreateDefault`, `DefaultFolder = "Assets"`).
- Paths (`AssetPath`) are relative to that folder. `\` becomes `/`, `.` and empty segments are dropped, `..` removes the
  segment before it. Empty, rooted (`/x`, `C:\x`), containing `:`, or leaving the root (`../x`) → `ArgumentException`.
- The cache key is path **and** type, compared ordinally (case matters): `Load<string>("a.txt")` and
  `Load<string[]>("a.txt")` are two entries. The source itself follows the file system, so on Windows `maps/map1.txt`
  opens `Maps/map1.txt` but is cached separately.
- The loader is picked by the asset type and the path's extension, lower-cased. Built in, registered by the
  `AssetManager` ctor: `TextLoader` (`string`, `txt`), `LinesLoader` (`string[]`, `txt`) and `SpriteLoader`
  (`Sprite`, `sprite`). `JsonLoader<T>` (`json`) is not registered by default: it needs the game's source-generated
  `JsonTypeInfo<T>`. A second loader for the same type and extension → `InvalidOperationException`, and none of its
  extensions are registered.
- **Lifetime.** Every cached asset has owners: each `AssetScope` that loaded it (counted once per scope), and each
  cached asset that loaded it as a dependency (`AssetLoadContext.Load`). When the last owner lets go it is removed from
  the cache, disposed if it is `IDisposable`, its dependencies are released, and its handles go stale.
  - `Game.Assets.Load` (and `TryLoad`, `LoadHandle`) loads into the manager's root scope: kept until
    `AssetManager.Clear()`. Use it for what the whole game shares (TerraForM.Ecs `HudSystem`'s game-over screen).
  - `Scene.Assets` is the scene's own scope, created on first use and disposed when the scene is unloaded (after
    `OnUnload`, at `Cleanup`). A paused scene under a pushed menu keeps its assets. Using `Scene.Assets` before the
    scene is pushed → `InvalidOperationException`. A scope used after `Dispose` → `ObjectDisposedException`.
  - `AssetManager.Clear()` drops everything whoever owns it; existing scopes stay usable and load afresh.
- Cached assets are shared. Drawing into a loaded `Sprite` changes it for every user: take `Sprite.Clone()` first
  (TerraForM's `MenuScene`).
- **Handles.** `LoadHandle<T>` returns an `AssetHandle<T>` (index + generation, `unmanaged`, fits in an ECS
  component). `Get(handle)` on the manager or a scope, or `store.Get(handle)` on an `AssetStore<T>` kept from
  `GetStore<T>()` (fastest), allocates nothing and is the frame-loop lookup. A handle doesn't keep its asset loaded:
  after release, `Get` throws even if the slot was reused (generation check, always on). `AssetHandle<T>.Null`
  (`default`) is never loaded.
- `Load` on a cached asset still costs a dictionary lookup (~175 ns, `AssetBenchmarks`): load once in
  `OnLoad`/`OnCreate`, keep the asset or handle in a field.
- `.sprite` format (`SpriteLoader`): if the first line starts with `!` or is `---`, lines up to the first line that is
  exactly `---` are the header: blank lines or `!fg: <ConsoleColor>` / `!bg: <ConsoleColor>` (keys and colour names
  case-insensitive; defaults `White` on `Black`; any other key → error). Otherwise the whole file is rows. Every row is
  kept as written (spaces included) and padded with spaces to the widest. No rows → error. One colour pair per sprite.
  `.editorconfig` keeps trailing spaces in `*.sprite`.
- A failed load caches nothing, so the next `Load` tries again.
- `TryLoad` returns `false` **only** when the source has no such file. A missing loader or a loader error still throws.
- `Enumerate(directory, extension)` lists only that folder (no subfolders), exact extension, sorted ordinally.
  `EnumerateDirectories(directory)` lists the folders directly in it, sorted ordinally (`MemoryAssetSource`: every
  folder that holds a file, at any depth below). Both are empty for a missing folder.
- **Kartster** (`Examples/Kartster/Loading`): `KartsterAssets.Register` adds `ObjLoader` (`ObjGeometry`, `obj`, read by
  `ObjFile.Read`). Karts are the folders in `Karts` (`EnumerateDirectories`), tracks the `Tracks/<id>.ribbon.obj`
  files; the `.txt` files are read as `string[]` and parsed by their own classes; optional files (`terrain`,
  `scenery`, `powerups`, `collision`) go through `TryLoad`. `Track.Load`, `KartModel.Load`, `KartLamps.Load`,
  `RaceMarkers.Load`, `TrackCollision.Load`, `PowerUpPads.Load` and `Scenery.Parse` each read inside their own
  `AssetScope` and dispose it, so nothing they read stays cached (`AssetManager.Count` is 0 afterwards): the track
  and kart meshes are built from copies and are not assets. A karts or tracks folder given on the command line gets
  its own `AssetManager` rooted at the folder's **parent** (`KartsterAssets.OpenFolder`), so `../Scenery` beside a
  tracks folder still resolves; `KartsterGame.KartAssets` / `TrackAssets` are that manager or `Assets`.

<a id="ecs"></a>
### ECS (`ConsoleEngine.Ecs.World`)

`GameBase` and plain `Scene`s don't use it. An `EcsScene<TGame>` owns a `World` and runs it (example:
`Examples/Asteroids.Ecs`, plan: `docs/design/ecs-plan.md`). A game can also create a `World` and `SystemGroup`s
itself.

- Components are `unmanaged` structs. A struct with no instance fields and a size of 1 byte (what the runtime gives an
  empty struct) is a **tag** (`ComponentType<T>.IsTag`): it changes the archetype but has no data, so `Get<T>` on a
  tag throws. A field-less struct with an explicit `[StructLayout(Size = n)]` is stored as data.
- `Add<T>` throws if the entity already has `T`. `Remove<T>`, `Get<T>` and `Set<T>` throw if it doesn't.
  `Set<T>` never adds.
- `Create(...)` with the same component type twice throws `ArgumentException`.
- Every operation on a destroyed entity, a stale handle (old `Version`) or `Entity.Null` throws "is not alive".
  `IsAlive` is the non-throwing check.
- After `World.Dispose()` every operation (`Create`, `Destroy`, `Get`, `Set`, `Has`, `Add`, `Remove`) throws
  `ObjectDisposedException`, `IsAlive` is false, `ArchetypeCount` is 0, and existing queries yield nothing. There is
  **no finalizer**: a world that is never disposed leaks its native chunks (a finalizer could free memory still
  written through a `Get<T>` ref).
- Destroying an entity bumps its id's `Version` and puts the id on a free list. The next `Create` reuses it. When the
  version is already `int.MaxValue`, the id is **retired** instead (version −1, never reused), so old handles can
  never become valid again through wrap-around.
- The `ref` from `Get<T>` is only valid until the next structural change (`Create`, `Add`, `Remove`, `Destroy`) in
  that archetype: swap-back removal moves the archetype's last row into the freed row.
- At most 256 component types per process (`ComponentMask.Capacity`). A type gets its id the first time **any** ECS
  API names it, including read-only ones (`Has<T>`, `Get<T>`, `Remove<T>`, `Query.With<T>`), and keeps it. The 257th
  type throws `TypeInitializationException` and stays unusable for the rest of the process.
- An archetype whose row (8-byte `Entity` plus every component) doesn't fit in one 16 384-byte chunk throws on first
  use. `Create` reaches its archetype by walking add-edges from the empty archetype, so the first `Create` of a
  component set also creates the (empty) archetypes for its prefixes, e.g. {Position} for {Position, Velocity}.
- `World.Query(description)` matches archetypes with every `With<T>` and no `Without<T>` component. Describe it
  with `Query.With<…>()` or `Query.Without<T>()` and chain `.With`/`.Without` (no `new QueryDescription()`). A query also
  picks up archetypes created after it, on its next use.
- **No structural change while a query is iterated** (`GetChunks` or `ForEach`, any query on that world). From the
  start of the `foreach` until it ends (also on `break`, `return` or an exception), `World.Create`/`Destroy`/`Add`/
  `Remove` and `CommandBuffer.Playback` throw `InvalidOperationException`. `Get`/`Set` are allowed. Record changes
  in a `CommandBuffer` instead.
- `EntityChunk.GetSpan<T>()` throws if `T` is not in that chunk. Use `EntityChunk.Has<T>()` for optional components.

**Command buffer** (`CommandBuffer`):
- Commands are applied in recording order by `Playback(world)`, which then clears the buffer (also when it throws).
- At playback, `Destroy`/`Add`/`Remove` for an entity that is **no longer alive are skipped silently**: destroying
  twice is safe. `Add` of a component the entity already has, or `Remove` of one it lacks, still throws.
- `Create(...)` returns a **deferred handle**: an `Entity` with a negative `Id` and the buffer's current generation
  as `Version`. The entity exists only after playback, and the world treats the handle as not alive. Later
  `Add`/`Remove`/`Destroy` calls on the **same** buffer accept it, and playback swaps it for the created entity. A
  deferred handle from another buffer, or from before this buffer's last `Playback`/`Clear`, throws at playback.
- Duplicate component types in `Create` throw `ArgumentException` when recorded.
- Deferring costs roughly 2× a direct create+destroy and 1.25× a direct add/remove (`CommandBufferBenchmarks`).

**Systems** (`EntitySystem`, `SystemGroup`):
- `SystemGroup.Add` calls the system's `OnCreate` (where it builds its queries) with `World` and the group's
  `Commands` already set.
- `SystemGroup.Update(delta)` runs enabled systems in `RunOrder`, then plays back `Commands`. That playback is the
  only sync point: entities created by a system become visible to the **next** group, not to later systems in the
  same group.
- `RunOrder` is `Add` order, except where `[UpdateBefore(typeof(X))]` / `[UpdateAfter(typeof(X))]` on a system's class
  says otherwise. Among systems that are free to run, the one added first goes first. A constraint naming a type
  not in the group is ignored. Constraints that form a cycle throw `InvalidOperationException` on the first
  `Update` (or `RunOrder` read) after the systems were added.

**`EcsScene<TGame>`**: `OnLoad` creates `World`, `FixedSimulation`, a default `FixedTimestep`, `Simulation` and
`Presentation`, then calls `OnCreate` (which may replace `FixedTimestep`). The scene's `OnUpdate` first runs
`FixedSimulation` as many times as `FixedTimestep.Advance(delta)` returns, each time with `FixedTimestep.StepSeconds`,
then `Simulation` once. `OnRender` runs `Presentation`. `Simulation` and `Presentation` get
`(float)GameTime.Delta.TotalSeconds`. `OnUnload` calls `OnDestroy`, then disposes the world. A paused scene (another
scene pushed on top) runs no group, and its paused time is not added to the fixed-step accumulator. While
`EcsScene.IsSimulationPaused` is true (a pause menu; set it from game code), `RunSimulation` returns at once:
neither `FixedSimulation` nor `Simulation` runs and `FixedTimestep.Advance` is not called, so `Alpha` stays frozen and
resuming runs only the new frame's time (no backlog, `EcsSceneTests`). `Presentation` still runs, so the keys that
resume must be read by a system there.

**`FixedTimestep`** (default `DefaultStepSeconds` = 1/60 s, `DefaultMaxStepsPerFrame` = 4): `Advance` adds the delta
and returns the whole steps that fit; the rest carries over to the next frame (`Alpha` = carried time / step). If more
than `MaxStepsPerFrame` steps are due, it returns `MaxStepsPerFrame` and **drops** the backlog, so after a long stall
the game slows down instead of catching up. A delta ≤ 0 or NaN adds nothing. At a high frame rate most frames run 0
fixed steps, so a system in `FixedSimulation` that reads a key's `Pressed` edge directly misses most presses: latch
input in `Simulation`, consume it in `FixedSimulation`. Asteroids.Ecs runs its physics there.

<a id="physics"></a>
**Physics** (assembly and namespace `ConsoleEngine.Physics`, optional: a game references it only if it needs physics;
plan `docs/design/physics-plan.md`, phases 0–5 done). Units are console cells on both axes (a circle looks twice as tall
as wide on screen unless the font is square, as in PhysicsSandbox and PhysicsShowcase).
- `RigidBody` (`RigidBody.Dynamic(mass, gravityScale, linearDamping, angularDamping)`, `.Kinematic()`, `.Static()`;
  `default` is static). `Collider` (`Collider.Circle(radius, offset)`, `Collider.Box(halfExtents, offset)`,
  `Collider.Polygon(polygonId)`, then `with { … }`): shape, `Category`/`Mask` bits (factory default: category 1,
  collides with all), `IsSensor`, `Friction` (factory default `DefaultFriction` 0.6), `Restitution` (default 0). A
  `Collider` without a `RigidBody` is a static body. `default(Collider)` has `Mask` 0 and collides with nothing.
- **Polygons**: convex, at most 8 corners, added once with `PhysicsSystem.Polygons.Add(vertices)` (the convex hull is
  kept; vertices are relative to `Position`). Fewer than 3 points, points on one line, or more than 8 hull corners throw
  `ArgumentException`.
- **Rotation**: a body turns only if it has a `Rotation` **and** an `AngularVelocity`; without them its rotation stays
  fixed (a `Rotation` alone still turns its shape, e.g. a static ramp). Rotation is clockwise on screen, around
  `Position`; the rotational inertia comes from the shape and mass (uniform density, about `Position`). Kinematic
  bodies with an `AngularVelocity` turn at that speed.
- Game systems read the events through `IPhysicsEvents` (`PhysicsSystem` implements it), so another physics engine
  could stand in behind the same components and events.
- A dynamic or kinematic body needs a `Velocity`; without one it is handled as **static** (never moves, never pushed).
- Broadphase: two `SpatialHashGrid`s. Moving bodies' grid is rebuilt every step; the static bodies' grid only when a
  static body is added or removed, or its body index or bounding box changed (moving, turning or changing the
  `Collider` of a static from game code works, it is compared every step). Static pairs are never tested. Queries
  look in both grids.
- Unchanged static bodies skip `Gather`'s work (no sin/cos, transform or bounds): each body index remembers what its
  static was filled from (`StaticInput`: entity, `Position`, `Rotation` radians, the `Collider` bytes, and the step).
  If the same entity is static at the same index with the same values as the previous step, its slots in the body
  arrays are reused. Anything else (a new, moved, turned or reshaped static, a shifted body index, a static turned
  dynamic) reads it again. Statics still take a slot in the body arrays, so the solver loops still pass over them.
- `PhysicsSystem` (add it to `FixedSimulation`; `DefaultCellSize` 8 cells; `Gravity` default 0; `SubstepCount` 4;
  `ContactHertz` 30, capped at a quarter of the substep rate, doubled for contacts with a static or kinematic body;
  `ContactDampingRatio` 10; `ContactPushMaxSpeed` 3 cells/s; `RestitutionThreshold` 1 cell/s; `EnableSleep` on;
  `TimeToSleep` 0.5 s — all Box2D's defaults with 1 cell = 1 Box2D length unit). Each step is split into `SubstepCount`
  substeps of `h = step / SubstepCount`; per substep, dynamic bodies get
  `v = v / (1 + h * LinearDamping) + (Gravity * GravityScale + Force.Value * InverseMass) * h` (and
  `w = w / (1 + h * AngularDamping) + Force.Torque * InverseInertia * h`), contacts push, and non-static bodies move
  and turn. Rigid bodies without a `Collider` get the same substeps without contacts.
- **Forces** (`Force` component, as Box2D v3 `b2Body_ApplyForce`/`ApplyTorque`, Unity `AddForce`/`AddTorque`): `Value`
  in world axes (mass × cells/s²) acts at `Position`; `Torque` is clockwise on screen like `Rotation`. Add to them with
  `Add`, `AddTorque` or `AddAtPoint(force, point, center)` (torque `+= cross(point - center, force)`: pushing down on
  the right side turns clockwise). `PhysicsSystem` holds them constant through every substep of the next step, then
  zeroes every `Force` (`ClearForces`), whatever the body. Only awake or woken dynamic bodies are pushed: a non-zero
  force or torque wakes a sleeping body (`ReadBody`); static and kinematic bodies ignore it. Torque is ignored by bodies
  without `Rotation` + `AngularVelocity` and by bodies without a `Collider` (no inertia). Systems that add forces run
  before `PhysicsSystem` in the same group (`[UpdateBefore(typeof(PhysicsSystem))]`); a force added after it in a
  step is applied in the next step.
- A pair is tested only if `(a.Category & b.Mask) != 0` and `(b.Category & a.Mask) != 0`, not both static, not both
  sensors, and, if neither is a sensor, at least one is dynamic (kinematic–kinematic and kinematic–static never touch).
- Contact response: dynamic bodies don't pass through each other, through static/kinematic ones or through solid
  tiles. Static and kinematic bodies are never pushed. A contact has up to 2 points (boxes and polygons resting flat get
  2), so turned bodies tip over and lie flat. Overlaps are pushed out at most `ContactPushMaxSpeed`, and that push adds
  no velocity. Bodies settle about `LinearSlop` (0.005 cells) into each other per contact, so a stack sinks a little.
  Friction per pair = `sqrt(a.Friction * b.Friction)` (a tile contact uses the body's), restitution =
  `max(a.Restitution, b.Restitution)`; impacts slower than `RestitutionThreshold` don't bounce. Friction makes balls
  roll. Contacts start before the shapes touch (speculative: when the gap is less than how far both can move this
  step), so fast bodies don't tunnel through thin walls.
- **Tile grid**: `PhysicsSystem.TileGrid` (optional `TileGrid`: columns × rows of solid/empty tiles, `TileSize`,
  `Origin`, `Category`). Dynamic bodies whose `Mask` includes the grid's `Category`, the queries and `CharacterMover`
  collide with it. Outside the grid is empty. Touching a tile's edge is not overlapping it. A tile face that touches
  another solid tile is never collided with, so bodies slide over seams: boxes and polygons are only ever pushed out
  through a tile's open faces (`Collision.PolygonTile`), whatever their angle; a circle's contact is dropped when it would
  push out through a closed face. Tile contacts have **no events**.
- **Sleeping** (`EnableSleep`): a dynamic body is still while slower than `LinearSleepTolerance` (0.05 cells/s) and
  `AngularSleepTolerance` (2°/s). Touching dynamic bodies form an island; an island whose bodies have all been still
  for `TimeToSleep` sleeps: `RigidBody.IsSleeping` is set, velocities are zeroed, and its bodies aren't simulated.
  It wakes when a moving body of the island or a moving kinematic body touches it, when one of its contacts ends (a
  support moved away or was destroyed), when game code gives one of its bodies a velocity, or when `IsSleeping` is
  cleared. **Changing `Gravity` doesn't wake sleeping bodies** (as Box2D): clear `IsSleeping` yourself.
  `SleepingBodyCount` counts them. Sleeping bodies still cost their gather and broadphase each step.
- **Interpolation** (opt-in): a body with `Interpolation` and the engine's `RenderOffset` gets `PreviousPosition` and
  `PreviousRadians` set each step; `InterpolationSystem(FixedTimestep)` in the presentation group (before the render
  systems) sets `RenderOffset = (previous - current) × (1 - FixedTimestep.Alpha)`, so the body is drawn between its last
  two steps (up to one step behind, without jumps). Nothing is offset before the first step (`HasPrevious`). After a
  teleport, call `Interpolation.Reset()`.
- **Queries** (`IPhysicsQueries`, implemented by `PhysicsSystem`): `Raycast` (closest collider or tile; shapes that
  contain the origin are ignored; a ray starting inside solid tiles hits the first solid tile after it leaves them),
  `CastBox` (an axis-aligned box swept along a translation, against circles, turned boxes and polygons too; a shape it
  already overlaps is hit at fraction 0 when moving further in and ignored when moving out; tile faces that touch
  another solid tile are never hit, so boxes don't catch on seams), `OverlapBox`/`OverlapCircle` (colliders only, up to
  the span's length). A collider is reported if its `Category` has a bit in the query mask; sensors never. Queries see
  the world **as at the end of the last physics step**.
- **`CharacterMover.MoveAndSlide`** (Godot `move_and_slide`): sweeps a box by `velocity * delta` with `CastBox`, stops
  `SkinWidth` (0.01 cells) before what it hits, removes the velocity part into the surface and slides with the rest, at
  most `MaxSlides` (4) hits per move. Returns `SlideCollisions`: `Floor` (normal within 45° of `up`, default
  `(0, -1)`), `Ceiling`, `Wall`. A character has no `RigidBody`, so the physics never moves it.
- "Touching" (for events and `TouchingPairCount`) = separation below `TouchDistance` (0.02 cells), so a resting
  contact stays touching instead of flickering.
- Events (`ContactBeginEvents`, `ContactEndEvents`, `SensorBeginEvents`, `SensorEndEvents`) hold the last step's
  changes only and are replaced every step. A begin fires once when a pair starts touching; an end fires when it stops
  **or when either entity was destroyed** (the entity in the event is then dead). A sleeping pair stays touching (no
  end). In contact events `A` has the lower entity id. Read them from a system added after `PhysicsSystem` in
  `FixedSimulation`; a system in `Simulation` sees the same events again in frames without a fixed step.

**Built-in systems** (namespace `ConsoleEngine.Ecs.Systems`, components in `ConsoleEngine.Ecs.Components`):
- `MovementSystem`: `Position += Velocity * delta` for every entity with both, or only those that also match the
  filter passed to its constructor (`new MovementSystem(Query.Without<X>())`). No wrapping, no bounds. The engine knows
  nothing about physics: a game that uses `PhysicsSystem` must add `new MovementSystem(Query.Without<RigidBody>())`,
  otherwise rigid bodies are moved twice (once per frame here, once per fixed step there).
- `GlyphRenderSystem`: draws `Glyph.Character` at `floor(Position - Camera.Position)`. Off-screen cells are clipped
  by `RenderConsole.Draw`.
- All three render systems add the entity's `RenderOffset` (position, and radians for outlines) when it has one: drawn
  there, not moved (used by physics interpolation, or for effects).
- `OutlineRenderSystem`: draws the `OutlineLibrary` polygon for `Outline.Id` around the position, rotated clockwise
  by `Rotation.Radians` if the entity has a `Rotation`. Skipped when its bounding circle (`OutlineLibrary.GetRadius`)
  is entirely off-screen.
- `SpriteRenderSystem`: draws the `SpriteLibrary` sprite for `SpriteRef.Id` with its top-left cell at
  `floor(Position - Camera.Position) + SpriteRef.Offset`. Skipped when the whole sprite is off-screen. The optional
  `QueryDescription` filter picks a layer (e.g. `With<Tile>()`): add one instance per layer in drawing order, because
  a query visits archetypes in no defined order.

<a id="lua"></a>
### Lua scripting (`ConsoleEngine.Scripting`)

- **Scripts are ECS behaviour.** `LuaRuntime.Load(path)` returns a `LuaScript`. Its `Component` (a `Script { Id }`
  component) on an entity makes that entity run the script. Nothing runs without the systems:
  `LuaScriptSystem(runtime)` in a simulation group runs `on_start`/`on_update`, `LuaRenderSystem(scriptSystem)` in a
  presentation group runs `on_render`. Use one `LuaScriptSystem` per `World`. In an `EcsScene` it goes in
  `Simulation` (once per frame, `dt` = frame delta) or, for scripts that steer physics bodies every step,
  `FixedSimulation` (`dt` = the fixed step). `Examples/Scripted` uses `Simulation`.
- A script file must **return a table** (its module). The module may define `on_start(self)`, `on_update(self, dt)`
  and `on_render(self)`. Missing hooks are skipped. Each entity gets its own `self` with metatable
  `{ __index = module, __newindex = guard }`, so `self:method()` calls module functions.
- `on_start` runs **once per entity, the first time `LuaScriptSystem` sees it**, in the same frame and just before its
  first `on_update`. An entity counts as started only when `on_start` succeeds (or the script has none): if
  `on_start` faults, it runs again after the script is reloaded. `on_render` is skipped until then. Entities created through a command buffer start in the next
  simulation group run.
- **`self`'s fields are the entity's components.** A field exists only when the entity has the component:

| Field | Type | Component |
|---|---|---|
| `self.x`, `self.y` | number | `Position.Value` (stored as `float`) |
| `self.vx`, `self.vy` | number, cells per second | `Velocity.Value` (applied by `MovementSystem` if the scene has it) |
| `self.char` | string (first character used) or code point | `Glyph.Character` |
| `self.color`, `self.background` | number (`colors.*`, masked to 0–15) | `Glyph.Foreground`, `Glyph.Background` |
| `self.data` | table owned by the script, starts empty, kept across reloads | — |

- The fields are copied into `self` **before every hook** and back into the components **after `on_start` and
  `on_update`**. Changes made in `on_render` are not copied back. Other components (`Rotation`, `SpriteRef`, game
  components) are not visible to Lua.
- When an entity loses a component, its fields are removed from `self` on the next hook.
- Writing a field of a component the entity lacks is an error: `self.vx needs a Velocity component on the entity`.
  Writing any other unknown field (`self.X = 1`, `self.speed = 2`) is an error:
  `unknown field '<key>' on an entity, put script data in self.data`. Reading an unknown field returns the module's
  value or `nil` (no error).
- If a hook stores the wrong type in a field (`self.x = "left"`), no component is written and the entity faults with
  `self.<field> must be a number` or `self.char must be a string or a code point`.
- `dt` is the delta the group passes to its systems: the frame delta in `Simulation`, the fixed step in
  `FixedSimulation`. Scripts must scale movement by it ([§ FPS](#fps)).
- **Sandbox.** Scripts get only the Lua 5.4 base library and `coroutine`, `string`, `table`, `math` and `utf8`
  (`LuaRuntime.OpenSandboxedLibraries`). `io`, `os`, `debug`, `package` and `require` do not exist, and
  `LuaRuntime.RemovedGlobals` removes `dofile`, `loadfile`, `load` and `collectgarbage` from the base library. Using
  one is a normal Lua error (`attempt to index a nil value (global 'os')`, `attempt to call a nil value (global
  'load')`) and faults the entity. Scripts cannot reach the file system, start processes, exit the game or load
  other code; time comes from `dt`.
- Lua API:

| Lua | Behaviour |
|---|---|
| `input.held(key)`, `input.pressed(key)`, `input.released(key)` | `KeyState.Held`/`Pressed`/`Released` of that virtual key ([§ Keys](#keys)). A key outside 0–255 returns `false` |
| `keys.LEFT`, `keys.A`, … | Every `Key` enum name → its virtual key code |
| `colors.Red`, … | Every `ConsoleColor` name → its number |
| `console.draw(x, y, char, fg, bg)` | `RenderConsole.Draw`. `x`/`y` are **floored**. `char` is a string (its first character is used) or a code point. `fg` defaults to White, `bg` to Black. Characters outside the BMP become `?`. Off-screen is clipped |
| `console.text(x, y, text, fg, bg)` | Draws a string or number left to right, **at most 256 characters** (the rest is dropped) |
| `console.width`, `console.height` | Set once when the runtime is created |
| `print(...)` | `Log.WriteLine("Lua: " + args joined by tab)`. Dropped unless `EnableLogger` ([§ Logger](#logger)) |

- **Errors.** A Lua error in a hook, or a .NET exception in a host function, **faults the entity**: the error text
  (Lua's `name:line: message`, or `ExceptionType: message`) is kept for `LuaScriptSystem.GetError(entity)`,
  `Log.WriteLine("Lua: " + error)` is called, and the tag `ScriptFaulted` is added through the group's command
  buffer. The script query excludes `ScriptFaulted`, so none of its hooks run. Its components keep their last good
  values and C# systems (movement, rendering) still process it. A host-function exception does not stop the Lua code
  immediately: the hook runs to its end with the failing call returning nothing, then the entity faults.
- `ScriptFaulted` is removed (and the error cleared) in the first `LuaScriptSystem` update after a successful
  `Reload` of that entity's script. The entity runs again in the frame after that. Game code may also remove the tag
  itself (`Remove<ScriptFaulted>`): the entity then runs again and its error is cleared.
- **Reload.** `LuaScript.Reload` / `LuaRuntime.ReloadAll` re-read the file from `FullPath` (the copy in the output
  folder, not the project source), run it, and make the existing module table equal to the new one: fields
  **removed** from the new version are removed from the module (also values a script stored on the module at run
  time), then every new field is copied in. Running entities keep their `self.data` and use the new functions.
  `on_start` does **not** run again for started entities. A failing reload throws (`ReloadAll` returns the failures)
  and the previous version stays active.
- Lua shortens chunk names longer than 60 bytes in error messages to `...<end of path>`.
- A UTF-8 byte order mark at the start of a script is skipped.
- **Entity lifetime.** `self` is kept per `Entity.Id` and `Entity.Version`. A destroyed entity's `self` is freed when
  its id is reused; a reused id gets a new `self` and runs `on_start` again. Giving an entity a `Script` for another
  script also starts fresh. Removing `Script` and adding the same one back keeps the old `self` (no new `on_start`).

<a id="terraform"></a>
## TerraForM

<a id="power"></a>
### Power

- Start: `Rover.RemainingPower = MaxPower = World.MaxPower` (map `!power`).
- Every call of `Rover.ApplyForce(force)` costs `force.LengthSquared()`. A move costs `Thrust² = 0.8² = 0.64`.
  Power is deducted **even when already depleted**, so it goes negative. Acceleration is applied only if power is
  still above 0 after the deduction.
- A `Move` command lasts **100 ms** (`Move(direction, float duration = 100)`) and calls `MoveEast`/`MoveWest`/`MoveNorth`/`MoveSouth` **once per frame**
  while active. **Cost per move ≈ 0.64 × (frames in 100 ms + 1)**. Approximate figures: ~4.5 at 60 FPS, ~65 at
  1000 FPS. With map1's 3500 power that is ~770 moves at 60 FPS but only ~54 at 1000 FPS. *A fast PC drains power
  much faster.*
- Distance also depends on FPS. `Velocity += Acceleration * dt` (FPS-independent), but `Position += Velocity` runs per
  frame without `dt`, so the rover travels further per move on a faster machine. `Drag = 5`.
- `Craves` contact sets `RemainingPower = 0`.
- `BonusPoint` adds **+1000** once (`HasBeenConsumed`). There is no cap, so power can exceed `MaxPower`.
- HUD (`Hud.GetPowerColor`): ≥ 75 % of `MaxPower` green, ≥ 50 % yellow, otherwise red. At ≤ 0 it shows `!OUT OF POWER!`.

### Damage

- Each frame the rover overlaps a `Rock` adds **+10** per overlapping rock. Motion stops and the position reverts
  (`Rover.HandleCollision`). The map border is rocks.
- Damage **never** causes game over. It only lowers the finish bonus and changes the HUD colour (> 75 red, > 50 yellow,
  > 25 dark green, otherwise green).
- Quirk: `MoveNorth` (only) moves the rover 1 more cell north if it is touching a `Rock`/`Craves` at that moment.

<a id="sequences"></a>
### Command sequences

- Arrows add `Move` commands and `P` adds `Plant` to the HUD queue (`Hud.OnUpdate`, uses `Pressed`).
- **SPACE commits** the queue (`GameScene.CommitCommands`) **only if no commands are still executing**
  (`!_currentCommands.Any()`). Keys typed meanwhile are kept and shown after `QUEUED COMMANDS`, and the next SPACE
  sends them.
- `RemainingSequences` starts at map `!sequences` and drops by 1 per non-empty commit.
- Commands run one at a time, in order, each until `_elapsed > DurationInMilliseconds` (`Command.IsDone`).

<a id="game-over"></a>
### Game over

- Computed **every frame** at the top of `GameScene.OnUpdate`:
  `GameOver = Rover.PowerDepleted() || Rover.RemainingSequences < 0`. It is **not latched**: it clears again if power
  rises above 0.
- With `!sequences: N`, commits 1…N are fine. Commit **N+1** makes it −1, so game over, **but that commit still
  executes**.
- Game over **only changes the HUD**: `Hud.Draw` shows `game-over.sprite` (`SpritePaths.GameOver`) ("PRESS R TO RESTART") instead of the HUD.
  Input, commands, movement, planting, bonus and **finish all keep working**. A rover with power left can still
  reach `F` and score ([P10](05-triage.md#p10)).
- `R` (`Pressed`) at any time restarts the same map with `Scenes.Set(new GameScene(_worldName))`.

<a id="score"></a>
### Score (`TerraformGame.Score`)

| Event | Change | Where |
|---|---|---|
| Plant a not-yet-planted `PlantSpot` | +10 000 | `Rover.Plant` |
| Collect a `BonusPoint` (once) | +10 000 (and +1000 power) | `Rover.HandleBonusPointCollision` |
| Reach `FinishPoint` | `+ (int)RemainingPower − DamageTaken + AthmosphereGeneratorsPlanted × 10 000` | `GameScene.RoverOnOnFinishReached` |

- Every planted spot therefore counts **twice** if the level is finished: 20 000 in total.
- The finish term can be **negative** (damage > remaining power).
- Score is **never reset**, not on `R` restart, game over or a new level. Points from a failed attempt stay
  ([P7](05-triage.md#p7)).
- Each frame the rover overlaps a finish tile fires `OnFinishReached` once per overlapping `FinishPoint`. Two adjacent
  `F` tiles can award the finish bonus twice and rotate the map twice in one frame. Of the shipped maps only `map4`
  has two `F`s, and map4 is never loaded.

<a id="planting"></a>
### Planting

- `Rover.Plant()` acts only if `StandingOnPlantingSpot` is true. That flag is set by collision in the **previous**
  `Rover.Update`, because `UpdateCurrentCommand` runs before `Rover.Update` in `GameScene.OnUpdate`.
- It plants every overlapping `PlantSpot` with `HasBeenPlanted == false`. A spot can be planted once per level attempt.
- A `Plant` command lasts 1 ms (`Plant() : Command(1.0f)`), usually one or two frames.
- Overlap uses bounding boxes. The rover box is `Position` + sprite size (4×6 facing N/S, 6×4 facing E/W). The
  `PlantSpot` box is 10×10 from its tile position. **The rover sprite is drawn 1 cell up-left of its box**
  (`Rover.Draw` uses `screenPos - 1`), so it can look on the spot and not be, or the reverse.

<a id="map-rotation"></a>
### Map rotation (`TerraformGame.RotateMap`)

- `CurrentMap` starts at **1**. Menu `H` (first time) loads `map{CurrentMap}`, which is map1.
- On finish: `CurrentMap++`, and if `CurrentMap >= Maps.Length` (4) it becomes **0**. The map loaded is
  `$"map{CurrentMap}"`. **The `Maps` array's contents are ignored.**
- Resulting order: **map1 → map2 → map3 → map0 → map1 → …** `map4` ("Leviathan Falls") is **never** played, and
  `map0` ("Map Name", commented out in `Maps`) **is**.

### Name entry (`InputNameScene`)

- Letters are appended from `GetPressedKeyCodesSpace09AZ()`: **upper-case A–Z, digits 0–9 (top row only), space**.
  No lower case, æøå, punctuation or numpad digits. `BACKSPACE` deletes one, `ENTER` accepts. An empty name is allowed.
- The global keyboard applies ([§ Keys](#keys)): text typed in other windows is captured.
- `MenuScene.OnLoad` writes the first **30** characters over the `###` placeholder in a copy (`Clone()`) of `story.sprite` (row 22,
  column 32). It does not clear first, so a 1–2 character name leaves `#`/`##` visible. An empty name leaves `###`.

### Menu

- `ESC` (`Held`) in a level pushes `MenuScene`, which pauses the level and hides it ([§ Scenes](#scenes)).
- `H` in the menu: if it is the only scene (`Scenes.Count == 1`), start `map{CurrentMap}`. Otherwise `Pop()` back to
  the level.
- There is **no quit key**. Close the window.

<a id="terraform-ecs"></a>
### TerraForM.Ecs (`Examples/TerraForM.Ecs`)

The same game on the ECS. It shares the map and sprite files, `SpritePaths` and `HudTexts` with `Examples/TerraForM` through linked
files, so every rule above applies, except:

- **Movement and power are scaled by `Delta`.** The port plays like the original at 300 FPS
  (`CommandSystem.ReferenceFrameRate`):
  - Thrust is 240 cells/s². Drag is unchanged at 5/s.
  - Power drops by 192 per second of thrust (`PowerPerThrustSecond`). A move (100 ms) costs about **19.2** at any
    FPS, and the rover travels about 5 cells (one tile).
  - Map1's 3500 power is therefore about 176 moves.
- Unchanged and still applied per frame: the north-move nudge, +10 damage per overlapping rock, a crater setting
  power to 0, and the finish bonus.
- Debug mode (WASD free move, overlay), `TerraformGame.GameOver` and the `Wait` command are removed (unreachable in
  the original).
- Sprites are drawn by the engine's `SpriteRenderSystem`, which floors screen positions. The original truncates, so a
  sprite partly left of or above the screen edge is drawn one cell further left/up than in TerraForM.
- Window title is `"TerraForM (ECS)"`. A map without `S` throws `InvalidOperationException` instead of
  `NullReferenceException`.
- Map files are parsed by `MapLoader` through `GameBase.Assets`, so a parse error (`IndexOutOfRangeException`,
  `FormatException`) arrives wrapped in `AssetLoadException` ("Failed to load asset 'Maps/mapN.txt' as Map with
  MapLoader: …"). The parsed `Map` is cached: `R` and the next round of the rotation reuse it without reading the file.
- Systems run in the original order: `LevelInputSystem` → `CommandSystem` → `RoverPhysicsSystem` → `MovementSystem` →
  `RoverCollisionSystem` → `PlantEmitterSystem` → `RestartSystem` → `CameraFollowSystem`. Drawing: tiles → grass →
  rover → `HudSystem`.

## Other examples

| Game | Rule | Identifier |
|---|---|---|
| Snake | Moves one cell every **150 ms** (`UpdateThreshold`). FPS-independent | `SnakeGame.OnUpdate` |
| Snake | Reversing direction is ignored. **No wall or self collision**: the snake leaves the screen and is clipped forever | `SnakeGame.OnUpdate` |
| Snake | Food x and y both use `Random.Next(0, Console.Width - 1)`, so never the last column/row. It retries while the cell is not `' '`, up to `Area` times. Never-drawn cells hold `'\0'`, so the retry rarely succeeds and food can land on the snake | `SnakeGame.SpawnFood` |
| Snake | `ClearScreenOnEachFrame = false`. The tail cell is blanked manually | `SnakeGame.OnInitialize`, `OnRender` |
| Snake.Ecs | Same steering, 150 ms step (timer reset to 0 on each step) and **no wall or self collision** as Snake | `SteeringSystem`, `SnakeMovementSystem` |
| Snake.Ecs | Each step leaves a new `SnakeSegment` where the head was and destroys the oldest one (lowest `Order`), unless the head landed on food: then the food is destroyed and the snake grows by one | `SnakeMovementSystem.Step` |
| Snake.Ecs | Differs from Snake: when no food exists, new food is placed on a uniformly random **free** on-screen cell (never on the snake, any column/row). It appears after the simulation group's playback. The whole screen is redrawn each frame | `FoodSpawnSystem` |
| Platformer | `F1` toggles `IsDebugMode`, which **starts true** (`Program.cs`). Draws the player **before** the world, so tiles overwrite the player | `PlatformerGame.OnUpdate`, `OnRender` |
| Platformer | `ShowFps = true` but no `EnableLogger`, so no FPS anywhere | `PlatformerGame.OnInitialize` |
| Platformer.Ecs | Same keys, start state (debug on) and draw order (debug text, player, then tiles on top) as Platformer. Velocity is in cells/s: gravity 200, run 150 (ground) / 75 (air) cells/s², drag (3, 0.1)/s, jump speed 50 cells/s (about 6 cells high at any FPS). The player moves in fixed steps of 1/60 s; A/D and SPACE are read every frame and latched (`PlayerBody.RunDirection`, `JumpRequested`) | `PlayerControlSystem`, `PlayerPhysicsSystem`, `PlatformerScene` |
| Platformer.Ecs | Collisions go through the engine physics: the level is a `TileGrid` (`TileMap.ToTileGrid`, 4×4-cell tiles, outside the map is empty) and the player a 3×3 box moved by `CharacterMover.MoveAndSlide`, which stops at walls and slides along them. Landing (a `Floor` hit) ends `IsAirborne`. Differs from Platformer: horizontal speed under 1 cell/s is zeroed only when A/D is not held; `Position` is rounded to whole cells after every move (the exact remainder is kept in `PlayerBody.SubCell`), so the player is drawn touching walls and floors although the mover stops `SkinWidth` (0.01) before them. Kept from the original: walking off a ledge does not make the player airborne, and a jump pressed in the air happens on landing | `PlayerPhysicsSystem`, `CharacterMover`, `TileGrid` |
| Asteroids | Steer `A`/`D`, thrust `W`. No collisions, no objective. Logger enabled but nothing is logged | `AsteroidsGame` |
| Asteroids.Ecs | Steer `A`/`D` (`Ship.SteeringSpeed` 2π rad/s), thrust `W` (`Ship.Thrust` 60 cells/s²), drag `Ship.Drag` 1.5/s. All movement is scaled by `Delta` | `ShipControlSystem` |
| Asteroids.Ecs | `SPACE` (Pressed) fires one bullet: 80 cells/s plus the ship's velocity, lives 1.5 s | `ShipControlSystem`, `Spawner.CreateBullet`, `LifetimeSystem` |
| Asteroids.Ecs | A bullet (kinematic sensor, `CollisionLayers.Bullets`) that touches an asteroid (dynamic, `CollisionLayers.Asteroids`) destroys both, on the `SensorBeginEvents` of the fixed step. One bullet touching two asteroids in the same step destroys both. Asteroids pass through each other. The ship has no collider and never collides. No score, no objective | `PhysicsSystem` (engine), `CollisionSystem`, `Spawner` |
| Asteroids.Ecs | Asteroids drift up to 6 cells/s. Asteroids and bullets move in fixed steps of 1/60 s (`PhysicsSystem`), the ship every frame (`MovementSystem`). Everything wraps around a playfield three screens wide and high, so the camera jumps when the ship crosses an edge | `PhysicsSystem`, `MovementSystem` (engine), `WrapSystem`, `Playfield.Wrap`, `CameraSystem` |
| Asteroids.Ecs | Ship and asteroids are outlines, bullets are `*` glyphs. Hits disappear at the end of the fixed step and expired bullets at the end of the simulation group (command buffer playback), so they are never drawn in the frame they die | `AsteroidsScene.OnCreate`, `OutlineRenderSystem`, `GlyphRenderSystem` |
| ConsoleGame | Recolours all cells every **500 ms**. `ESC` calls `Stop()`, which exits | `Game.OnInitialize`, `OnUpdate` |
| ConsoleGame.Ecs | One entity per cell (4096). Every **500 ms** (timer reset to 0) each gets a random colour of the same five. Cells are black until the first recolour. `ESC` quits | `RecolorSystem`, `ColorGridScene`, `ConsoleEcsGame.OnUpdate` |
| Swarm | Particles are pulled towards a point moving on a Lissajous curve, each with its own `Agility.Pull` (30–180 cells/s²), drag 0.3/s, and bounce off the screen edges. Colour by speed: dark blue < 15, blue < 30, cyan < 50 cells/s, else white. The HUD on row 0 shows the count | `AttractorSystem`, `BounceSystem`, `ColorBySpeedSystem`, `HudSystem` |
| Swarm | `SPACE` adds 10 000 particles, `BACKSPACE` removes up to 10 000 (both through the command buffer, applied at the end of the simulation group). `ESC` quits | `SpawnControlSystem`, `SwarmGame.OnUpdate` |
| Scripted | ECS scene. Arrows move the player (`@`, yellow, starts at `Console.ScreenCenter`) at 20 cells/s, kept inside rows 1 to height−2. 30 fireflies (`•`, positions from `Random(1)`): `on_start` gives each a random `Velocity` (`math.randomseed(1)`), `MovementSystem` moves them, the script reverses `vx`/`vy` at the edges and switches `self.color` Green/DarkGreen every 0.3 s. Which glyph wins where player and firefly overlap is not defined (archetype order). No collisions, no objective. `ESC` quits | `player.lua`, `firefly.lua`, `ScriptedScene.OnCreate`, `ScriptedGame.OnUpdate` |
| Scripted | `F5` (`Pressed`) calls `LuaRuntime.ReloadAll()`. Failures go to `Log.WriteLine`, which is dropped because `EnableLogger` is off. The error of the first `ScriptFaulted` entity found is drawn on the bottom row (white on dark red) | `ScriptReloadSystem`, `ScriptErrorSystem` |
| Kartster | Flow (all `Scenes.Set`): starts on `TitleScene` → Enter `SelectKartScene` (the kart loads as it is highlighted: `KartsterGame.SelectKart`, tuning `KartCatalog.ForKart(folder name)`) → Enter `SelectTrackScene` → Enter `KartsterGame.StartRace(track, laps, mode)` (loads `<id>.ribbon.obj`/`spline`/`scenery` and `<id>.race.txt` when the track changes; `Markers` null without race.txt) → `TrackScene(laps)`, or for `RaceMode.TimeTrial` `TrackScene(laps, botCount: 0, new TimeTrial(GhostFile.PathFor(track, kart)))` (see the time-trial row). Race end (see the race-end row): autopilot for the finished player, `FINISHED` for `RaceReport.ResultsDelaySeconds` = 4 s (Kartster's `RacingScreen.ResultsDelaySeconds`), then `RaceFinish` runs the karts still out to the line (or to the cap: DNF), then `ResultsScene(RaceReport.Results)`: one row per kart in race order (position, name, finish time, best lap, `Finished`). In the race R restarts `TrackScene` with the same laps, Enter or Esc pauses (see the pause row). `TitleScene` Space → `GarageScene`; garage Esc → `TitleScene`, Tab → next kart (chosen for the race too). G and C are the only keys `KartsterGame.OnUpdate` reads, in every scene; a scene's other keys act only in it. Track mode: an `EcsScene` with the player and `TrackScene.DefaultBotCount` (5) bots, each kart one physics body (`KartEntity.Create`: `Position` = (world X, world Z), `Rotation`, `Velocity`, `AngularVelocity`, `RigidBody.Dynamic(Mass, gravityScale 0)`, `Collider.Box(chassis width/2, length/2)` with `Restitution` 0.1 and `Friction` 0.3 (Kartster's `RigidBodyKartTuning`), `Force`, `Interpolation`, `RenderOffset`, `Kart` (`Index` = grid slot = index into the per-kart `KartDynamics`, plans and meshes), `KartControls`; plus `PlayerKart` or `Bot`), each with a `RaceProgress`, all standing still on the grid (see the grid row). `FixedTimestep(1/120 s, 8)`; fixed step (`TrackScene.AddDriving`): `BotDriverSystem` (bots' `KartControls`) → `KartPhysicsSystem` (Kartster's model, one `KartDynamics` per kart, `KartDynamics.ComputeForces`, once per step, into `Force`) → `PhysicsSystem` (`SubstepCount = 1`, `EnableSleep = false`, no gravity) → `KartGroundSystem` (every kart: clamps it 1 m inside the grass square and zeroes the outward velocity, sets `Kart.Height` and `Kart.Surface`: Asphalt above an up-facing road triangle (`Track.TryGetRoadHeight`, every triangle tested), else Grass, used by the next step) → `RaceSystem` (see the race row). Frames (`KartFrame`): heading = −`Rotation.Radians`, kart yaw rate = −`AngularVelocity`, physics torque = −kart torque ÷ `YawInertiaScale` (box inertia m(w²+l²)/12 = `KartDynamics.YawInertia` at scale 1), forces unchanged. Every frame `KartInputSystem` latches (all zero, wheel straight, while `RaceSession.CanDrive` is false), for the `PlayerKart` only, W (throttle 1), S (brake 1, reverse once stopped), Space (handbrake) and A/D into `KartControls`: steering ramps 0.25 s centre to full lock, 0.12 s back towards centre, at most 0.1 s of ramp per frame (`KartInputSystem.RampSteer`). No walls; karts collide with each other through their boxes (the solver's soft contacts: 30 Hz at one substep, damping ratio 10, push-out at most 3 m/s; head-on and pushing karts gain no energy, `RaceTests`). Chase camera 5.5 m behind and 2.2 m up, looks 4 m ahead, eases towards its place at stiffness 6/s, follows the player's interpolated kart (`InterpolationSystem`); every kart is drawn, each with its own mesh (`KartRenderSystem`). Road triangles facing up are asphalt, others wall colour; flat chequered grass (8 m tiles) 0.3 m under the lowest road point, 40 m beyond it | `KartsterGame`, `TrackScene`, `KartPhysicsSystem`, `KartGroundSystem`, `KartInputSystem`, `KartRenderSystem`, `KartFrame`, `Track` |
| Kartster | Kart catalog (`Driving/KartCatalog`, `KartModel`): `Assets/Karts` ships 20 of Kartster's 22 karts, one folder each, OBJ copied from Kartster's `Content/3D/Rendered/Karts` with vertices rounded to 4 decimals, comments dropped, LF (olabil and wagon as they were): `Kart`, baffi, banana, delorelei, elephant, halden, hektor, hotdog, itg, kitcar, lasagna, lightcycle, olabil, oleg, pooper, raleur, rolf, trike, wagon, whosp (about 10 MB; 740 to 39 600 triangles a kart, the real cars 20 000 to 40 000). Menus list every folder, bots take them in turn (`KartsterGame.KartFolders`). `KartCatalog.ForKart(folder)` (any case) gives each its tuning: Kartster's `Tune*` and `Chassis` field by field (mass, power, rolling resistance, centre of mass, drive layout, gears and final drive, tyre/traction grip, brakes and front share, handbrake and slide yaw damping, steer locks, high-speed steer scale, yaw inertia scale, load transfer, chassis box, axles, track), then Joyride (power × 1.275, tyres, traction and brakes × 1.2). banana, hotdog, kitcar, lightcycle and trike are `TuneGoKart` on the default chassis, so they get `KartCatalog.Kart`. Notable: elephant 700 kg truck (2 × 2.4 × 4.6 m); hektor 600 kg, 6.32 m long, four gears; itg 450 kg, 6 m, traction 1.72 under its 2.0 grip (drifts on the throttle), no handbrake damping; raleur and lasagna rally cars that drift the same way; pooper and rolf front-wheel drive; whosp, baffi and raleur rear heavy; oleg 0.64 m wide, three gears. Not modelled, so these drive differently from Kartster: body roll and tipping (olabil, elephant, whosp, baffi, hektor), elephant's wheel lock (`CanLockWheels`), lightcycle leaning instead of steering and its light wall, banana hovering (immune to hazards in Kartster), delorelei flying, hektor's ghost and whosp's robot on a boost (their `on_boost` and `robot` parts are not drawn), pedalled/pushed karts' power sources (sound only in Kartster). Left out: **unicycle** (one wheel and no axles, Kartster's `KartUnicycle` and pitch/face-plant model; the planar model needs a wheelbase) and **mcluring** (its grip is downforce, `DownforceSpeedMetersPerSecond` 14 m/s, which `KartDynamics` lacks: it would corner at its bare 0.84 g at every speed; its tuning is in `KartCatalog.McLuring` for when downforce is). `KartModel`: colour words as Kartster's `KartPartColors` plus `lamp_yellow`, `glass` (opacity 0.25) and `glass_tinted` (0.65) see-through via `Mesh.TriangleOpacity`, `contrast` and `sticker` white (Kartster: the player's contrast colour, a picture), `muted` = Kartster's `GetMutedColor` of the player colour (followed by `Recolor`), `lacquer`, `glow` and parts without a word in the player colour; not drawn: names starting `seat`, `eye`, `wall`, `exhaust`, `muffler`, `thrust`, `light_`, `radar_pivot`, `pose_`, `joint_`, and names containing `on_boost` or `robot` |
| Kartster | Starting grid (`TrackScene.StartingSlot`): slot = `Kart.Index` = race id, the track's exported grid (`RaceMarkers.Grid`, `grid x y heading` lines of `<id>.race.txt`, front first; Star Circuit: 8 slots in two staggered columns 3 m apart, 1.5 m between slots, behind the start line), position (world X, world Z) and heading as exported, `Kart.Height` from `Track.TryGetRoadHeight`. Past the exported slots (as Kartster's `ExtendGrid`): 6 m (`GridRowSpacing`) behind the kart two slots ahead. A track without `race.txt` (`KartsterGame.Markers` null) uses `TrackScene.StandInGridSlot`: two karts a row, even slots 2 m left of the centerline, odd 2 m right, rows 6 m apart, row 0 at route distance −3 m, facing along the route, and a start line 20 m either side of route distance 0 with no checkpoints (`TrackScene.CreateSession`). The player takes slot 0 (`TrackScene.PlayerSlot`, pole), as Kartster puts the keyboard player before the bots (`QuickRace.AddBots`, `RaceSimulation.LayOutStartingGrid` in player order); bots slots 1..5. Kartster's moving back for long karts (`StartingGrid.GetShifts`) is not done. Bot karts take the game's kart folders (`KartsterGame.KartFolders`, the first argument's sub-folders) in turn, `KartCatalog.ForKart(folder name)` tuning, each folder loaded once (`KartModel.Load` with a key colour) and recoloured per bot (`KartModel.Recolor`) in `ScenePalette` colours, by bot number: brown `0xB06A30`, white `0xF0F0F0`, near-black `0x2B2B2D`, navy `0x0F2A78`, pale blue `0xA2BEF0`; the player keeps the chosen kart in blue | `TrackScene`, `KartModel` |
| Kartster | Bots (`BotDriverSystem`, fixed step before `KartPhysicsSystem`; a simple Earl–Merlin of Kartster's built-in bots). `Bot.Skill` = 0.8 at the front bot down to 0.3 at the last (`TopBotSkill`, `BotSkillSpread`); each skill lerps Earl→Merlin-like numbers: throttle cap 0.85→1, corner speed factor 0.7→0.85, braking share 0.6→0.75, lookahead 0.6→0.45 s (at least 5 m), reaction 0.8→0.4 s, rejoin speed 8→14 m/s. Lanes (`Bot.LaneOffset`, metres right of the centerline, by bot number): −1.2, 1.2, −0.4, 0.4, −2, 2. Road (`BotRoad`, made once in `BotDriverSystem.OnCreate`, shared by every plan): centerline samples ~2 m apart (`BotRoad.SampleSpacing`), each with its direction and the asphalt's reach left and right (probed with `Track.TryGetRoadHeight`: last sample's edge ±0.1 m, else 0.5 m steps out to 15 m and 3 halvings; Star Circuit 654 samples, 10.4–10.5 m each side, ~55 ms). Plan (`BotRoutePlan`, made on the bot's first step): per road sample, corner speed √(`TyreFriction` × 9.81 / curvature) × corner factor, curvature = turn over 10 m each way, capped at the kart's top speed, then walked backwards twice round so it can brake to the next at braking share × `BrakeForceNewtons` / `Mass`. Each step: nearest sample (searched 8 behind to 24 ahead of the last, everywhere when > 15 m off); steer by pure pursuit at the lane point lookahead ahead (wheel angle atan(2 × wheelbase × sin α / distance) ÷ the lock at that speed, `KartDynamics.GetSteerAngleDegrees`), ramped by `KartInputSystem.RampSteer`; target speed = lower of the plan here and 0.25 s ahead; full throttle 2 m/s under, full brake 3 m/s over, linear between; no handbrake. Off asphalt longer than reaction: aims 12 m ahead at the centerline, at most rejoin speed. Aim behind: full lock towards it, at most 6 m/s. Stuck (throttle ≥ 0.3 and under 1 m/s for 1.5 s): brake (= reverse) 1.2 s with the steering mirrored. During the race countdown (`RaceSession.CanDrive` false) every bot's `KartControls` are zero and it decides nothing. Traffic: see the next row. Power-ups: `BotPowerUps` (Kartster's `Simple` bot rules, see the power-ups row). Pace on Star Circuit (1 308 m), olabil alone from standing, measured before traffic and wander: skill 0 ≈ 61 s, 0.5 ≈ 57 s, 1 ≈ 54 s a lap (first lap included) | `BotDriverSystem`, `BotRoad`, `BotRoutePlan`, `Bot` |
| Kartster | Bot traffic (`BotTraffic`, after Kartster's `BotTraffic`, `BotBumping`, `BotRubberBand`). Each fixed step (not during the countdown) `BotDriverSystem` first places every kart, player too, on the `BotRoad` (`TrafficKart` per `Kart.Index`, preallocated: sample, metres along, metres right, speed along the road, route metres driven); then per bot (`BotTrafficState` per slot, seeded by slot, so deterministic): line = `Bot.LaneOffset` + wander (`Wanders`, on: `WanderMeters` 1→0.4 m by skill × (0.7 sin + 0.3 sin) at 0.15 and 0.345 turns/s, Kartster's Earl/Merlin wander), kept between `EdgeMargin` 1.2 m inside the narrowest asphalt over the next 5 samples (10 m) on either side. `Avoid`: a kart alongside (\|gap\| < 3.5 m along) less than a lane (`LaneWidth` 2.2 m) across: a lane away on the side the bot is on; a kart ahead from 3.5 m to the window (`AheadWindow` = 1.2 s × speed, 8–30 m) within a lane of the line and over 0.5 m/s slower than the bot's plan speed: a lane to the bot's side of it, else the other side, each only on the road and with no other kart within a lane of it from 3.5 m behind to the window; any kart ahead in the window within 1.8 m across (`PathWidth`, its path now) caps the speed at max(its speed, 0) + (gap − 3.6 m) / 0.5 s (`FollowMeters`, `FollowSeconds`): it follows rather than rear-ends when there is no way past. `Lean` (mild bumping): a kart from 1 m behind to 3.5 m ahead, 1.2–2.2 m across, once per 3 s (`LeanCooldownSeconds`) with chance `Aggression` = 0→0.4 by skill: aims 0.9 m from that kart's centre (`LeanMeters`, karts are 1.6 m wide, so they touch) for 1 s; never while the plan wants > 1 m/s under its speed (`BrakingMargin`), never past the edge margin, never on a kart that is invulnerable or heavier than built (`TrafficKart.IsUnbumpable`: `KartEffects.IsInvulnerable` or `Mass` > 1, set from `BotDriverSystem.PowerUps`; Kartster's `BotBumping.CanBump`/`IsWorthIt`; a lean or bump back on one ends at once), still follows it rather than run into it, lets go 3 m behind or 6 m ahead. Bumping back (Kartster's `BotBumping` with `BotProfile.BumpsBack`: Merlin, Stag, The Dagg; not the autopilot): `BotDriverSystem.Contacts` (the `PhysicsSystem`, set by `TrackScene.AddDriving`) is read at the start of each step; for each `ContactBeginEvents` pair of two karts, judged by both karts' position and velocity before that step, the closing speed along the line between their centres must be ≥ 2 m/s (`MinBumpSpeed`, Kartster's `KartBumpTuning.MinClosingSpeed`) and the bumper is the one that brought more of it. The bumped kart, if it is a bot without `PlayerKart` and `BumpsBack(skill)` (skill ≥ `BumpBackSkill` 0.5, nearer Merlin than Earl), goes for the bumper (`BotTraffic.BumpedBy`) unless it is already leaning on someone or that kart was its last target and its 3 s cooldown runs: a lean on it for 1.2 s (`BumpBackSeconds`) aimed 0.6 m past the bumper's line (`BumpThroughMeters`), with the lean's limits; it ends early when the bot bumps that kart (`BotTraffic.Bumped`). `IsBumpingBack(slot)` tells. The lane moves to the wanted one at 3 m/s across (`LaneChangeSpeed`). Rubber-banding (`RubberBanding`, off as in Kartster): pace = 1 − clamp((driven − leading human's driven) / 200 m, −1, 1) × 0.1, times target speed (corners at most 97% of grip, `0.97 / CornerSpeedFactor`) and throttle cap (≤ 1); 1 without a human. Measured (`BotTrafficTests`): a 32 kW bot 16 m behind an 8 kW one on Star Circuit's 148 m straight changes lane (2.2 m) and is 4 m past after 3.1 s, never closer than 4.6 m behind it; behind nine karts abreast it brakes and follows at 3.8 m; six bots for 90 s: positions change, no bot stuck, every lane ≥ 1 m inside the asphalt, no allocation. Cost: `BotDriverSystem` ≈ 2 µs a step for 6 bots (≈ 1.3–2.3 µs before traffic). Not done: Kartster's per-kart cooldowns (only the last target is remembered), its "can't bump" checks (invulnerable, ghost, respawning), power-ups | `BotTraffic`, `BotTrafficState`, `TrafficKart`, `BotDriverSystem` |
| Kartster | Renderer: the CPU `Rasterizer` unless started with `--gpu` or switched with G. G makes the `GlRenderer` the first time (`GlRenderer.TryCreate`, on the game-loop thread) and disposes it when switched off; if OpenGL 3.3 is missing it stays on the CPU and the title says `CPU (no GPU)`. Both draw the same picture. The title's `3D … ms` is the time from `Renderer.Clear` (end of `OnUpdate`) to after `Renderer.Finish` (start of `OnRender`), smoothed 5 % per frame | `KartsterGame` |
| Kartster | Colours: 16 (`ScenePalette`, dithered sky and shading, screen-door smoke) by default; 24-bit with `--truecolor` or C, which flips `Console.TrueColor`. Each frame `KartsterGame.MatchConsoleColors` makes both renderers match `Console.TrueColorActive`, recreating the `Rasterizer` (and the `GlRenderer`, if on) with `trueColor` when it differs, so a console without 24-bit stays on 16 colours (title `16 colours (no 24-bit)`). In 24-bit the sky is `KartsterGame.SkyRgb` (gradient `SkyTop` → `SkyHorizon`, no dither), smoke is alpha-blended and still drawn last, and `OnRender` copies `Renderer.Rgb` with `Console.DrawRgb` | `KartsterGame` |
| Kartster | Garage (`GarageScene`, Space on the title): camera orbits the kart's bounding-box centre: yaw, pitch clamped 0.05–1.5 rad, distance clamped 1.5–12 m, FOV 50°, near 0.2, far 400. Auto-spin 0.5 rad/s (on at start). Kartster axes: 1 unit = 1 m, +Y up, -Z forward. Sun from (0.5, 0.8, 0.3), flat light = 0.35 + 0.65 × max(0, n·sun) per triangle. A new `GarageScene` starts at yaw 0.8, pitch 0.35, distance 5 | `GarageScene` |
| Kartster | Tracks: the track menu lists every `<id>.ribbon.obj` in the tracks folder (shipped, all closed loops exported by `tools/KartsterExport`: flat `eight-ball`, `prism-loop`, `star-circuit`, `star-rally` with the chequer; on the original's terrain `norbergring` (road 0–9.8 m, a figure of eight with a bridge 7 m over its own road), `dunsfold-neon` (0–9.2 m, two 8 m bridges, glass ground), `kinnekulle` (0.1–15.8 m) and `brands-hatch-indy` (0.8–25.9 m); every track has its walls, the last four also trees, buildings and lamps, see the walls row). Not yet: city tracks whose buildings, lamps and tunnel ceilings the scenery export leaves out (`downtown`, `neon-city`), the mountain tracks (`col-de-turini`, `pikes-peak`, …, to 470 m), banked `speedway` (2 MB of signs) and open routes (no `race.txt`). `Track.Load` takes the centerline from `<id>.spline.obj` in file order up to the first step longer than 2 m (`Track.MaxPointSpacing`; the spline has a point per metre): the points after such a jump are another branch, not the route (Prism Loop's `north-section-*`, whose road is still in the ribbon and drivable). Closed = first and last point within 1 m |
| Kartster | Height (`docs/design/kart-physics-plan.md` § 11; the physics body stays planar). Ground: `Track.TryGetGround(x, z, top)` = the highest up-facing road triangle (normal y > 0.5) under (x, z) no higher than `top`, else the terrain (`Terrain.TryGetHeight`: the four grid heights blended bilinearly, normal from the blend, as Kartster's `TrackTerrain`; false outside the grid or next to a NaN), else, on a track without terrain, the chequer at `GroundHeight`. Road triangles sit in a 4 m grid built once in the `Track` constructor (`TryGetRoadHeight` = highest road, no limit). `KartGroundSystem` each fixed step: `VerticalSpeed` −= 9.81 × dt, `Height` += `VerticalSpeed` × dt, ground looked for from `Height` + `StepHeight` (0.5 m), so a deck over the kart never counts and a kerb up to 0.5 m is climbed. At or below the ground, or grounded last step and leaving the road for ground at most 0.5 m lower (the chequer is 0.3 m down, the terrain 5 cm): put on it, `VerticalSpeed` = −(n.x vx + n.z vz) / max(n.y, 0.2). Above it: in the air, `Airborne` once more than `GroundedTolerance` (0.05 m) up. Past the terrain's edge the kart goes back on the axis that left it and that velocity is zeroed (as at the square's edge). `Slope` (normal x, z) eases to the ground's at 1 − e^(−dt/0.06) (`UprightingSeconds`) and is kept in the air. `KartPhysicsSystem`: `support` = n.y on the ground, 0 in the air, into `KartDynamics.ComputeForces` (wheel loads and rolling drag × support; 0 = only the angular damping), plus m × 9.81 × support × (n.x, n.z) downhill. Drawn: `KartFrame.ToWorld` tilts the kart onto `Kart.Normal`, heading kept; the camera follows `Height`. Measured (`HeightTests`): 3 s full throttle on a 15 % ramp: 25.3 m/s uphill, 27.2 flat, 29.2 downhill; a 60 m crest throws a kart at 30 m/s, not at 15; 6 karts with bots on Norbergring 25–50 µs a fixed step, no allocation |
| Kartster | Scenery: `Track.Load` reads `<id>.scenery.txt` beside the ribbon if it exists (no file: `Scenery.Empty`), models from the `Scenery` folder beside the tracks folder (asset path `../Scenery` from the tracks folder, `Scenery/<name>.obj` by default). Lines: `model <name> x y z yawDegrees scaleX scaleY scaleZ r g b` (`<name>.obj`, scale, then yaw counter-clockwise seen from above, then move; colour 0..1) and `tri x1 y1 z1 x2 y2 z2 x3 y3 z3 r g b` (counter-clockwise from the front); `#` starts a comment, blank lines are skipped. One `Mesh` per (model, colour); `tri`s go into 32 m square cells (by centroid), one mesh each. A point or instance at \|y\| < 1 mm (Kartster's ground) moves down to `Track.GroundHeight`, except on a track with terrain, whose heights are the original's. Drawn by `KartRenderSystem` after the road, before skid marks, kart and smoke: `Scenery.Draw` skips a mesh whose bounding sphere is farther than `Scenery.DrawDistance` (200 m) plus its radius from the eye, or outside the frustum's left/right/bottom/top/near planes; no allocation. Drawn only: what karts hit is the collision file (Walls row). Star Circuit's file (written by Kartster's own `TrackFenceMesh`, `TrackPipes.Place`, `TrackSigns.Place` + `TrackSignMesh`, `RaceMarkings.Place` + `RaceLineMesh`, `GridMarkMesh`): fences baked into 1 m tiles of the fence texture's four colours (top in their average), 10 pipes, the sign (plate colour, no text), the chequered start/finish band (0.4 m squares), grid marks, 9 no power-up boxes any more: the pads are in `<id>.powerups.txt` and drawn by `PowerUpView` (Power-ups row) | `Scenery`, `Track`, `KartRenderSystem` |
| Kartster | Walls (`Collision/TrackCollision`, one call in `TrackScene.OnCreate`): `TrackCollision.Load` reads `<id>.collision.txt` beside the ribbon if it exists (no file: `TrackCollision.Empty`, no walls). Lines (metres, plane x = world X, y = world Z; `#` comments, blank lines skipped): `segment x1 y1 x2 y2 halfThickness` (a wall box centred on the line, ending at its end points) and `circle x y radius` (a post). `AddTo(World)` makes each a static body (`Position` + `Collider`, no `RigidBody`): a box of half extents (length / 2, halfThickness) turned by `Rotation` = atan2(dy, dx), or a circle. Kartster resolves its collision mesh (`RaceSimulation.ResolveKartVsCollisionMesh`: impulses against a zero-mass body, deepest point, 4 solver iterations) with the kart's own `RigidBodyKartTuning.Restitution` 0.1 and `Friction` 0.3, so walls carry `TrackCollision.Friction` 0.3 and `Restitution` 0.1: the pair gets sqrt(0.3 × 0.3) = 0.3 and max(0.1, 0.1) = 0.1. (`WallFriction` 0.6 is Kartster's for its road-edge walls, `KartWallConstraint`; here they get the same 0.3 as every wall.) No other speed-loss rule: speed goes through restitution and Coulomb friction only. Height is ignored (Kartster's fences are 1.2 m, pipes 3 m tall; nothing on the shipped tracks jumps them), so the exporter leaves out what a kart passes over or under (`DeckClearance` 1 m, roads = the frames' edges, `RoadDecks`): a collider with a road more than 1 m over its foot (every bridge pillar: Norbergring 4, Dunsfold Neon 16; karts under the bridge drive through where the pillars stand), one whose foot is more than 1 m over the lowest road or terrain there (Kinnekulle's footbridge deck and railings, built as buildings: 426 m of wall), and edge walls and building walls, tested every frame / metre, where they pass over a lower road or under a deck (Norbergring 102 frames, Dunsfold Neon 146 frames and 72 m of wall). Every shipped track has a file, exported by `CollisionExporter` (`tools/KartsterExport`, Kartster's own code): the outer wall (the `TrackGround` square) and fences (`TrackGround.Fences`), 0.25 m half thick (`TrackFenceMesh.ThicknessMeters`); boundaries (`TrackBoundaryMesh.BuildWalls`, zero-thick in Kartster) as 0.25 m half-thick segments centred on each stretch; road-edge walls of sections with `WallHeight` > 0 (the ribbon's `*_wall_left/right` strips, `TrackExportFrameBuilder` frames) as 0.25 m half-thick segments just outside each edge, so the inner face is Kartster's wall plane, a run of frames within 0.02 m of a line being one segment; start gate poles (`RaceMarkings.PlaceGates` + `StartGateMesh`) as 0.3 m squares; pipes (`TrackPipes.Place`) as circles of radius 1.2 m (Kartster: an eight-sided post with its corners on that radius); the scenery `LoadCollisionMesh` keeps (in `TrackGraph.Corridor` or 3 m past it, `CorridorReachMeters`; no shipped track has a corridor, so all of it): tree trunks (`TrackTreeMesh.AddColliders`: trunk 0.25 m, rock 0.75, cactus 0.35, derrick 3, times the tree's scale) and lamp posts (`TrackLampMesh.AddColliders`, 0.09 m) as circles, building walls (each `TrackBuilding.Footprint` edge, zero-thick in Kartster) as 0.25 m half-thick segments centred on the edge, street and bridge pillars (`TrackStreetMesh.BuildPillars`) as squares. Star Circuit: 4 outer-wall segments, 15 fences, 10 pipes. Prism Loop: the 2 start gate poles only (no ground, fences or pipes). Eight Ball: 4 outer-wall segments and 140 boundary segments (3 boundaries). Star Rally: 4 outer-wall segments, 19 fences, 22 edge-wall segments (the wooden bridge's railings) and 8 pipes. Norbergring: 929 edge-wall segments, 8 building-wall segments (2 buildings), 320 trees. Dunsfold Neon: 132 edge-wall segments, 976 building-wall segments (111 buildings), 38 lamps. Kinnekulle: 80 building-wall segments (23 buildings), 1607 trees. Brands Hatch Indy: 32 building-wall segments (8 buildings), 1693 trees. The exporter skips (`skipped: not exported yet: …`) a track with route ends, roadblocks, medians, guardrails, tunnel ceilings, street drops or direction signs. Power-up boxes are not walls. Measured (`TrackCollisionTests`): at 32 m/s full throttle into a fence the kart stops at the face and rebounds under 4.8 m/s (3.5); at 25 m/s onto a 45° wall it slides on (29 m along it in 1.5 s, 23 m/s); a pipe hit 0.8 m off centre pushes it aside; 3 bots lap every shipped track with its walls, with no more than 2 reversals each (`Race_ThreeBotsWithWalls_EveryBotCompletesALapWithoutGettingStuck`: all lapped after 59 s on Star Circuit, 94 s Prism Loop, 21 s Eight Ball, 59 s Star Rally, 69 s Norbergring, 105 s Dunsfold Neon, 88 s Kinnekulle, 88 s Brands Hatch Indy, none reversing); a 6-kart fixed step, no allocation (`FixedStep_SixKartsWithWalls_DoesNotAllocate`, Release; these vary run to run): Star Circuit 27 µs without walls, 37 with (29 bodies); Brands Hatch Indy 16 / 60 µs (1725); Dunsfold Neon 40 / 308 µs (1146). Most of that was `PhysicsSystem.Gather` reading every static body every step (a turned wall 110–260 ns, a circle about 25 ns). It now skips unchanged static bodies (§ Physics): about 8 ns each, and Dunsfold Neon measures 31 / 113–160 µs, Brands Hatch Indy 28 / 68–87 µs (a shared, noisy machine; the runs are short, about 1 300 steps per world, so JIT tiering adds to them). No trees are dropped for distance | `TrackCollision`, `WallSegment`, `WallPost`, `TrackScene` |
| Kartster | Power-ups (`PowerUps/`; Kartster's `PowerUpSystem`, `PowerUpCatalog`, `PowerUpSetCatalog`, `HazardSimulation`, `ProjectileSimulation`, `ThrowSimulation`, `KartEffectTuning`, `BotPowerUps`). Wired by `PowerUpSystem.Add` (one call in `TrackScene.OnCreate`): pads from `<id>.powerups.txt` (`pad x y z setId`, written with Kartster's `TrackPowerUpPadResolver`, its `IsExtra` pads left out: Star Circuit has 9 in 4 rows, all set `normal`; Prism Loop 12, Eight Ball 9, Star Rally 9; every file by `PowerUpExporter` in `tools/KartsterExport`, which keeps them out of `scenery.txt`), one `PowerUpField` per race seeded by `Environment.TickCount`, `PowerUpSystem` in the fixed step after `RaceSystem`. **Pads**: a kart with an empty slot whose chassis box (seen from above) touches the 1.2 m circle round a pad takes it, and the pad is dormant 5 s; a kart holding something (or with its reel spinning) leaves the pad, checked per pad, so in a row only the first is taken. **Draw**: a reel of 48 faces, each a weighted roll from Kartster's `normal` set at the kart's place in the field ((`RaceProgress.Position` − 1) / (karts − 1), 0 = leader; unranked counts as the leader), weights front → back: Speed Boost 2 → 6, Engine Tune 2 → 3, Grip Tune 2 → 3, Bananas 4 → 1, Roadblock 2.5 → 0.5, Concrete Roadblock 1 → 0.2, Fake Power-up 1.5 → 0.5, Fake Finish 1.5 → 0.5, Smoke Bomb 2 → 0.5, Invulnerable 1.5 → 0.5, Anvil 1.5 → 0.3, Lapskaus 0 → 2.5, Triple Lapskaus 0 → 1, Homing Joika 0 → 2, Triple Homing Joika 0 → 0.8, Lightning 0 → 0.8, Magnet 0 → 2, Vampire 0 → 2, Earthquake 0 → 1.5, Glitch 0 → 1, Locomotive 0 → 2.5 (Trampoline 1.5 → 0.5, Bug Splat 0.3 → 1.5 and Smudge 0 → 1.5 are left out, so the rest keep their ratios: of 21.5 at the front and 32.1 at the back; the leader draws 9% speed boost, 19% bananas, nothing offensive; the last kart 19% speed boost, 20% cans, 8% locomotive). The reel spins 2.5 s (a face 0.04 s at first, 0.34 s at the end, on progress²) and lands on the face shown; a press while it spins stops it there without firing. **Use**: one power-up held; each press fires one charge (Bananas 5, the triples 3, the rest 1), the slot empties after the last; E its own way, T ahead (bananas, smoke bomb, fake power-up and roadblocks are thrown), B behind (a can is dropped, a locomotive sent back); presses do nothing during the countdown. **Effects** (`KartEffects`): magnitudes known by power-up, channel and whether it is the user's half (the vampire's gain); the same power-up again refreshes, different ones combine as Kartster's `GetModifiers` (power, grip, steering scale, mass multiply; steering noise adds; magnet the strongest; shrink and top speed the lowest), a diminishing one walks back to neutral. Speed Boost: +9 m/s along the heading at once, then 1.6× engine power and 1.2× grip for 10 s; Engine Tune 1.35× power, Grip Tune 1.3× grip, 10 s each. They reach the kart model only through `KartPhysicsSystem.Effects` (`KartEffectTuning.Get`): the kart's own tuning with power × the power multiplier, both frictions × the grip multiplier × the surface's grip, the surface's rolling drag, then the surface governor at its boosted share during a speed boost (gravel 0.75, grass 0.9 of top speed; otherwise 0.4 and 0.5) times the top-speed multiplier, multipliers rounded to 0.01 (power, top speed) and 0.05 (grip), each combination built once. **Invulnerable**: 5 s; bananas, dropped cans and fake pads it drives over are skipped (not used up), cans and Joikas fly through it, smoke blasts, magnets, roadblock crashes and trains pass it by; timed effects still land (not a cleanse). In kart contacts it is 1000× its mass (`PowerUpCatalog.ImmovableMass`; Kartster: immovable) and Anvil (8 s) 4×: `PowerUpContactSystem`, between `KartPhysicsSystem` and `PhysicsSystem`, divides the body's `InverseMass` by `PowerUpField.ContactMass` and multiplies its `Force` and torque by it, so it drives exactly as before and walls stop it as before; `PowerUpSystem` puts the real mass back after the step (rear-ended at 15 m/s: plain 7.3, anvil 3.0, invulnerable 0.02 m/s a second later). Kartster's ≥ 0.7 restitution against an anvil kart is left out. **Magnet**: 5 s, pulls every other kart within 26 m (not the invulnerable) at 14 m/s² towards it. **Lightning**: every other kart 6 s at 0.667 of its top speed (the surface governor) and `KartEffects.DrawScale` 0.5 (only drawn: `KartRenderSystem.PlaceKarts` scales the kart's world matrix, shadow and lenses with it). **Vampire**: the kart one place ahead 0.75× power, the user 1.25×, 8 s; from the lead (or unranked) spent with nothing. **Glitch** / **Earthquake**: every other kart 5 s, steering × −1 / ± up to 0.3 of full lock at random each step (`PowerUpField.Steer`), applied by `PowerUpSteeringSystem` after `BotDriverSystem` and before `KartPhysicsSystem` and undone by `PowerUpContactSystem` after it, so the keys' and bots' steering ramps go on from the driver's own; the player's view is flipped left to right while `SteeringScale` < 0 (`KartsterGame.MirrorView`, `Ui/ViewEffects.Mirror` on the 3D frame before the HUD, as Kartster leaves the HUD alone) and the chase camera's view shakes by `SteeringNoise` × `KartRenderSystem.ShakePerSteeringNoise` (0.35 m at 0.3) × `KartRenderSystem.Shake(t)` (two sines, 7.3 and 11.9 Hz, of drawn time: the same at any frame rate; the camera itself does not move), and glitched bots do not steer back (Kartster's Earl). **Smoke Bomb**: dropped 2.5 m behind (or thrown), goes off when its 0.8 s fuse runs out: every kart within 8 m but the invulnerable (the dropper too), strength 1 − distance / 8: speed × lerp(1, 0.6), +5 rad/s spin, shoved 10 m/s away from the middle, grip 0.3 back over 1.2 s, all × strength (no hop); then a cloud for 10 s (radius 9 m × (0.35 + 0.55 smoothstep(age / 1.5 s) + 0.2 age / 10.8 s), density thinning over the last 3 s; `PowerUpField.SmokeCover` gives Kartster's view cover, darkness 0.85; `KartRenderSystem` sets it at the eye as `KartsterGame.ViewDarkness` and `ViewEffects.Wash` lerps the 3D frame towards Kartster's `SmokeTint` #1C1C20 by it before the HUD: 24-bit per pixel, 16 colours through a per-frame lookup of each palette colour's nearest washed shade). **Fake Power-up**: dropped (or thrown) like a banana, 1.2 m, armed after 1 s, until hit: a dropped can's hit. **Roadblock** / **Concrete Roadblock**: put down 3.5 m behind (or thrown, landing across the throw) across the kart's heading: plastic 2.4 × 0.5 m, 45 kg (`RigidBody`, restitution 0.3), slides to a stop at 6 m/s², turn damped 3/s, gone after 30 s; concrete 2 × 0.6 m, a static body (restitution 0.05), for the race; `PowerUpSystem` makes and removes the bodies (16 slots, the oldest goes). A kart closing on one faster than 4 m/s within the next step (the field runs after the physics) crashes once a second (not the invulnerable): plastic keeps 75% of its speed, concrete none (no jolt up). Measured: into concrete at 15 m/s the kart stops at its face; at 20 m/s through plastic it keeps 11 m/s and knocks the block 3.6 m on. **Fake Finish**: a band of 0.4 m black and white squares, two deep, painted across the road (its full width at the kart's route sample) where the kart is; only drawn; off the road, or without a route, spent with nothing; 8 at most. **Locomotive**: engine 3 × 13 m and cart 3 × 8 m 0.8 m behind, 70 m/s along the route's centerline (Kartster: a minimum-curvature line), sent ahead (E, T) or back (B), its near end 4 m from the kart, starting in the kart's lane and easing onto the centerline over 60 m; each kart its boxes touch is hit once (not the invulnerable; the owner too): 30% of its velocity kept, +6 rad/s, shoved 22 m/s along and 12 m/s off its side (no hop, no solid body: karts are not pushed in front of it); fades when its tail is 40 m past the leader (back: the last kart; the owner left out, so sent by the leader, or back by the last, it fades at once), after 40 s or off the end of an open route, over 1.2 s, hitting nobody; 4 at a time. Measured: sent from 100 m behind the leader it hits it after 1.0 s (25 m/s). **Bananas**: dropped 2.5 m behind, or thrown (1.5 m ahead, 1.4 m up, the kart's velocity plus 25 m/s ahead and 8.5 m/s up, 9.81 m/s² down, hits nobody in the air: about 48 m ahead from a standstill), armed 0.4 s after landing, 1.3 m radius, until somebody hits it; the first kart inside (the dropper too) gets +6 rad/s of yaw the way it is turning (left when straight), keeps its speed, and its grip drops to 0.1 and climbs back over 2.5 s. **Lapskaus**: fired 2 m ahead along the heading at 50 m/s for 4 s, flat, armed after 0.1 s, hits the kart nearest along the step's segment within 1.6 m of its centre (the shooter too), gone when it leaves the ground square; the kart hit keeps 40% of its velocity, gets +9 rad/s, is shoved 8 m/s across the can's path away from the shooter (shooter less than 0.5 m across, or hit by its own: away from the centerline), grip 0.2 climbing back over 1.5 s. **Homing Joika**: the same at 44 m/s for 8 s, turning at most 4 rad/s towards the kart one place ahead at launch (from the lead it flies straight), aiming 12 m ahead of itself on the centerline while that kart is more than 25 m away. **Dropped can** (B): 2.5 m behind, 1.3 m, armed after 1 s, until hit: the kart stops dead, +9 rad/s, the can's grip loss. Pools: 64 hazards (the oldest goes when full), 32 cans in flight. **Bots** (`BotPowerUps`, Kartster's `Simple` skill): press only with something held, at most every 0.4 s, and anything held 20 s is used anyway; boost and engine tune when the route plan's speed stays ≥ 85% of the bot's speed (at least 15 m/s) for 60 m; grip tune, fake finish, lightning, earthquake and glitch at once; bananas, smoke bomb, fake power-up and roadblocks with a kart 2–25 m behind along the route; Joika and vampire with anybody ahead; Lapskaus with a kart 3–80 m ahead within 2.5 m of the heading; invulnerable with an armed hazard on the road 0–30 m ahead or a kart within 8 m; anvil with a kart within 8 m; magnet with a kart 3–20 m ahead and none 3–20 m behind; locomotive with a kart 5–250 m ahead. **Drawn** by `PowerUpView` (`KartRenderSystem.PowerUps`, after the karts): pads as unlit 1.2 m boxes (0.2, 0.45, 0.72) turning at 0.6 rad/s and bobbing 0.15 m every 2.6 s, each at its own phase; a dormant pad at 0.45 growing to 0.7 of the size and tinted (0.35, 0.45, 0.62) (Kartster's `PowerUpPadRenderer`); bananas as yellow 0.6 × 0.2 × 0.36 m boxes, cans 0.9 × 0.9 × 1 m (lapskaus brown, Joika red), half as bright while arming, cans in flight 0.6 m over the road; a fake pad as a pad at 70% (1 m up); a smoke bomb as a dark 0.6 m box, then five dark grey puffs of 0.9 × the cloud's radius × √density; plastic roadblocks white under red, concrete grey; trains as a dark engine and a red cart, blinking every 0.12 s while they fade; an invulnerable kart's gold unlit plate (0.8 m wider and longer than the chassis) under it, blinking every 0.12 s, every 0.06 s in its last 1.5 s (drawn at the fixed-step pose, not interpolated). **Left out**: Trampoline (a launch needs height), Bug Splat and Smudge (they only change a screen), the bike's Light Wall (in no set), hops (`KartImpact` up speed: the port is planar), cans and throws following the surface, fences and road-edge walls for cans, talcum, flames and announcements, bots seeking pads or dodging hazards, bots not leaning on invulnerable or anvil karts (`BotTraffic`), the lightning bolt, magnet and anvil looks, the smoke's screen wash, the category switches and the "A lot" amount. Runs in the fixed step (Kartster: once a frame) | `PowerUpField`, `PowerUpCatalog`, `KartEffects`, `KartEffectTuning`, `BotPowerUps`, `PowerUpSystem`, `PowerUpSteeringSystem`, `PowerUpContactSystem`, `PowerUpInputSystem`, `PowerUpView`, `PowerUpPads` |
| Kartster | Kart parts: one OBJ per part, colour by the part's file-name prefix (`KartModel.PartColors`, Kartster's `KartPartColors` plus `wheel` = tyre, `dark`, `lamp_red`, `lamp_white`), others the player colour (blue). Parts starting with `seat`, `eye`, `wall`, `exhaust` or `light_` are markers and not drawn. Level of detail (`KartLod`, built once per kart by `KartRenderSystem`): the full mesh plus vertex-clustered meshes on grids of `KartLod.CellMeters` 0.04, 0.1 and 0.25 m (vertices in a cell move to their average, collapsed and repeated triangles dropped, each triangle keeps its colour and opacity); every kart but the player's is drawn at the coarsest level whose cell covers at most `PixelsPerCell` 0.75 px at its distance from the eye (`KartLod.LevelFor`; at 320×180 and 50°: 0.04 m from 10.4 m, 0.1 m from 26 m, 0.25 m from 65 m). Six of the heaviest karts 10–35 m ahead on Star Circuit: 217 436 to 78 059 triangles, CPU frame 9.1 to 4.2 ms by day, 15 to 8.6 ms at night (4 ms of that is the night scene without karts), GPU 1.8 to 0.8 ms (`KartLodTests.Frame_SixHeavyKarts_ReportsTheRenderTimes`, Release) | `KartModel`, `KartLod` |
| Kartster | Rasterizer (`ConsoleEngine.Rendering3D`, behind `IRenderer3D`; `KartsterGame.OnRender` calls `Finish` before copying `Colors`): back faces culled (OBJ counter-clockwise = front) before they are shaded, a mesh's triangles only test the lights whose bounds touch its world bounding box, depth test per pixel, triangles crossing the near plane are clipped to it (one or two triangles). Colours go to the 16 console colours by a 4×4 Bayer dither (strength 0.12) and a 32³ nearest-colour table of the palette in use. Kartster gives the console its own palette (`KartsterGame.ScenePalette`: 6 greys, 3 greens, 3 sky blues, 2 player blues, 1 brown `0xB06A30`, 1 yellow `0xFFD23F` = `UiColors.Selected`, so the UI's selection, logo and needle and the scenery's yellow kerbs stay yellow in 16 colours; the mid grey `0x949497` it replaced is dithered from `0x6B6B6E` and `0xC4C4C6`) through `RenderConsole.Palette`; a console that ignores it shows those indices as its default colours | `ConsoleEngine.Rendering3D`: `Rasterizer`, `ConsolePalette` |
| 3D (any game) | True-colour mode: `new Rasterizer(w, h, palette, trueColor: true)`, `new GlRenderer(…, trueColor: true)` or `GlRenderer.TryCreate(w, h, palette, true, out …)`; `IRenderer3D.TrueColor` is fixed at construction. The frame is `IRenderer3D.Rgb` (`0xRRGGBB`, `index = y * Width + x`, after `Finish`) and `Colors` is empty; in palette mode `Rgb` is empty. Frames start with `Clear(ReadOnlySpan<uint>)`; the `ConsoleColor` overload in true-colour mode, or the `uint` overload in palette mode, throws `InvalidOperationException`. Same light as palette mode, no dither or palette: pixel = clamp(colour, 0, 1) × 255 rounded. Per mesh the opaque triangles are drawn first, then those with `TriangleOpacity` < 1, blended `dst = src × o + dst × (1 − o)`, depth-tested but writing no depth (opacity ≤ 0 is skipped), so a farther opaque mesh drawn later covers the blend: draw see-through meshes last. CPU: a float RGB buffer, packed in `Finish`. GPU: an `RGBA8` framebuffer and its own fragment shader; `Clear` uploads the background to a texture and blits it in, blending is `SRC_ALPHA, ONE_MINUS_SRC_ALPHA` with `DepthMask(false)` in a second draw of meshes that have `TriangleOpacity`; `Finish` reads `BGRA`/`UnsignedInt8888Rev` straight into `Rgb` and masks off alpha. GPU and CPU differ by at most 1 per channel (8-bit blending) | `Rasterizer`, `GlRenderer` |
| 3D (any game) | `GlRenderer` (`ConsoleEngine.Rendering3D.OpenGL`) draws what `Rasterizer` draws, on the GPU: OpenGL 3.3 core in a hidden GLFW window, an `R8UI` framebuffer of palette indices (255 = nothing drawn, replaced by the `Clear` background after the read-back in `Finish`) and 24-bit depth (`Less`, cleared to 1), back faces culled (counter-clockwise = front), z remapped `2z − w` so OpenGL's near-plane clipping matches. Shaders: light `Ambient` + `SunColor` × max(0, n·toLight) (0.35 + 0.65 without `Lighting`, see the lighting row) with n = normalised `mat3(world)` × the triangle's model-space normal (or the colour as is when `Mesh.IsUnlit`), then the palette's own dither offsets and 32³ nearest-colour table (a 3D texture), screen-door discard where `(bayer + 0.5) / 16 ≥ opacity`, with the Bayer cell counted from the top-left like the CPU. The vertex shader mirrors y (and the front face is set to clockwise to match), so the framebuffer's row 0 is the picture's top row and `Finish` reads it back without flipping rows. Each mesh is uploaded once and again when `Mesh.Version` changed, as an indexed buffer: a triangle's flat normal, colour and opacity come from its first vertex (`ProvokingVertex(FirstVertexConvention)`), so triangles share vertices (`GlRenderer.Build`: one vertex per position, a triangle takes over a corner no other triangle has taken or gets an extra vertex; about one vertex per triangle on a closed mesh, never more than positions + triangles); meshes stay on the GPU until `Dispose`. Must be used from the thread that created it. `GlRenderer.PreferDiscreteGpu` (static, default true, read before the process's first renderer): on Windows the ctor loads `nvapi64.dll` once, which makes NVIDIA's driver run OpenGL on the discrete GPU of a laptop that also has an integrated one; without an NVIDIA driver the load fails silently and the driver's default GPU is used. `GlRenderer.Description` names the adapter and driver (`<GL_RENDERER> (OpenGL <GL_VERSION>)`) | `GlRenderer` |
| 3D (any game) | Lighting (`IRenderer3D.Lighting`, a `SceneLighting`; null = today's light, ambient 0.35 and sun 0.65, both white, byte-identical to before it existed). Both `Clear`s set it back to null, so set it after `Clear` each frame; each `Draw` reads it (the default interface member, for renderers written before it, ignores it). A lit triangle: flat `albedo × (Ambient + SunColor × max(0, n·toLight))` (`toLight` is still `Draw`'s argument), plus per pixel `albedo × Σ` of up to `SceneLighting.MaxLights` (16) `PointLight`s (`Add` returns false past that): `PointLight(Position, Color, Radius, Direction, ConeCosine = -1)`, each adding `Color × (1 − d²/r²)² × clamp(n·toLight, 0, 1) × cone`, cone = 1 for `ConeCosine` < −0.5 (point light), else `smoothstep(ConeCosine, ConeCosine + 0.08, dot(−toLight, Direction))` (spotlight, `PointLight.ConeSoftness`), i.e. Kartster's `PointLightPS`; `SceneLighting.Contribution` is the reference. Unlit meshes ignore all of it. Colour may exceed 1 (true colour clamps per pixel; palette mode dithers and quantises the lit colour per pixel as before). CPU: lights only on triangles they can reach (the light on the triangle's front side and its `SceneLighting.Bounds` sphere touching the triangle's), and per 8×8-pixel tile (bounds projected, rebuilt when `SceneLighting.Version` or the view-projection change), at the perspective-correct world position (world/w and 1/w interpolated); 0 bytes per frame. GPU: same formula in both fragment shaders (`LightsShader`), lights as uniform arrays uploaded on each `Draw` (count 0 for unlit meshes). GPU-vs-CPU tests: 100 % agree in palette mode, within 1 per channel in 24-bit | `SceneLighting`, `PointLight`, `Rasterizer`, `GlRenderer` |
| 3D (any game) | Textures (`Mesh.TriangleTextures`, a `MeshTexture` or null per triangle, with `Mesh.TextureCoordinates` per vertex: 0..1 across, v down, wrapping). `MeshTexture(width, height, pixels)` takes `0xAARRGGBB` row by row; alpha below 128 is a hole. CPU `Rasterizer`: textured triangles (and lit triangles under fog) go through `FillPerPixel`: texture coordinates interpolated perspective-correct (uv/w over 1/w), nearest texel, holes not drawn and no depth written; the pixel is texel × the triangle's colour (a tint; white = the texture) × its light, point lights use texel × tint as albedo. Fog (`SceneLighting.FogColor`, `FogStart`, `FogEnd`; off while `FogEnd` ≤ `FogStart`, the default): lit pixels move linearly towards `FogColor` with their distance along the view (w), after the lights; unlit meshes never fog. Flat triangles without fog keep the old loop. 0 bytes per frame. **`GlRenderer` doesn't do textures or fog yet**: it draws a textured triangle in its tint colour | `MeshTexture`, `Mesh`, `SceneLighting`, `Rasterizer` |
| Kartster | Lights and mood (`Lighting/KartLights`, made and called by `KartRenderSystem`; Kartster's `SceneLighting`, `SceneLights`, `BlobShadowRenderer`). Frame: `KartRenderSystem.PlaceKarts` (each kart's world matrix by `Kart.Index`) → `KartLights.Begin` → ground, road, scenery, skid marks → `DrawShadows` → karts → `DrawLenses` → power-ups, smoke. **Shadows** (day and night): a black unlit disc per kart (16 segments; opacity 0.5 out to 0.8 of the radius, 0.25 to the rim), 1.4 × the kart mesh's x extent wide, 1.3 × its z extent long, 0.04 m above the kart's ground point, in the kart's world matrix (screen-door in 16 colours). **Night**: on by default on `KartLights.NightTracks` (`prism-loop`, Kartster's `Mood = TrackMood.Night`), N toggles it during the race (also while paused); per `TrackScene`, so R or a new race goes back to the track's default. At night `Begin` clears again with a night sky gradient (`0.02, 0.03, 0.08` at the top to `0.08, 0.1, 0.2` at the bottom), sets `Lighting` (ambient `NightAmbient` 0.12/0.13/0.2, moon `MoonColor` 0.16/0.18/0.3 from `KartsterGame.ToSun`) and adds every kart's lights, karts nearest the camera first, until 16: `light_front…` marker → spotlight colour (1, 0.95, 0.8) × 6, radius 30 m, cone cos 0.85, beam = kart forward tipped 0.12 down; `light_long…` → × 7, 42 m, 0.945, 0.07; `light_rear…` → point light (1, 0.05, 0.05) × 0.5, 4 m (Kartster's `SceneLights` numbers; no brake brightening). Lenses glow: `lamp_white…`/`lamp_yellow…`/`lamp_red…` parts drawn again unlit in (1, 1, 0.9) / (1, 0.85, 0.25) / (0.95, 0.1, 0.08), puffed out 1 cm (`KartLamps.LensLift`) along their vertex normals so they cover the lit lens. By day lamps are off (no lights, no glow). `KartLamps.Load(folder)` reads the markers (middle of each part's bounds) and lenses; a kart mesh finds its folder among `KartsterGame.KartFolders` by containing the lens files' corners (`KartLamps.IsPartOf`): a kart without lens parts gets no lights | `Lighting/KartLights`, `Lighting/KartLamps`, `Systems/KartRenderSystem` |
| Kartster | Slide effects, once per frame for every kart from its `KartDynamics.FrontSlip`/`RearSlip` (Kartster's `KartAxleSlip`) at the drawn pose (`KartEffectsSystem`); all karts share one ring of marks and one pool of puffs (strips and puff rates kept per kart), so the cost doesn't grow with the karts. Skid marks (`SkidMarks`): from 2 m/s of rear slip, on asphalt only, a 0.25 m strip behind both rear wheels, the front wheels too when front slip ≥ 0.75 × rear (a spin); front slip alone (turning hard) leaves none; 0.5 m segments, a new strip after a jump > 5 m, 2 cm above the road, darkest (road colour × 0.35) at 10 m/s; a ring of 1 500 segments. Slide smoke (`SlideSmoke`): each wheel of an axle slipping past 0.1 m/s puffs up to 55 a second (full at 6.1 m/s), thrown out of the corner (slip × 0.3 m/s) and up (0.8–1.6 m/s), rising 0.4 m/s², drag 2.5/s, 0.7–1.1 s, growing 0.25 → 1.1 m, unlit, screen-door opacity 0.35 → 0; a pool of 300. Rasterizer: `Mesh.TriangleOpacity` draws a pixel where the 4×4 Bayer threshold is below the opacity; `Mesh.IsUnlit` skips the light | `SkidMarks`, `SlideSmoke`, `Rasterizer` |
| Kartster | Race rules (`Race/`, run by `TrackScene`), as Kartster's `RaceSession`, `RaceProgressTracker`, `RaceGatePlane` and `RacePositions`: countdown `RaceSession.CountdownSeconds` = 3 s, nobody may drive (`CanDrive` false; a finished kart still may), the clock starts at 0 on the step it runs out (overshoot dropped). Laps: the `TrackScene` lap count (`<id>.race.txt` has the track's, Star Circuit: 3, Kartster's `track.LapCount ?? GameState.LapCount` (3)). Gates (`RaceGate`) are upright walls across the road, crossed when the step from the last position to this one goes through the gate's line within `Left`/`Right` of its point, at a kart height (`Kart.Height`, given by `RaceSystem` to `RaceSession.Update`) from `RaceGate.Bottom` to `Top`. `TrackScene.CreateSession` stands every gate on its road (`RaceGate.StandOn`, Kartster's `RaceGatePlane.Create`): the road is the centerline sample nearest the gate's point running its way; `DepthMeters` 2 m under it to `MaxHeightMeters` 60 m over it, or `HeadroomMeters` 1.5 m under a road more than 3 m over it within the gate's reach (dunsfold-neon has a gate by its bridge; a jumping kart still crosses). A gate not stood on a road (tests) has no height limits. Taken in order: start line, checkpoints, start line again. The first start crossing only starts lap 1; only the next gate counts forwards; back through the last gate passed takes it back (a checkpoint, the unstarted start, or the line after a lap, which takes the lap back, and the lap is not counted again: only a rise of the lap count counts); a step over `MaxStepMeters` = 10 m crosses nothing; passing the gate after next with the next still owed adds 1 to `MissedCheckpoints`. Lap time = race time since the last lap (lap 1 from the green light, grid run included); best lap = shortest. Finish at lap count: `FinishPosition` in order, `FinishTimeSeconds`. Race ends (`Finished`): with a person (`isHuman`) when every racer has finished; bots only when one is left racing (none in a race of one or with `WaitsForEverybody`); `Stop()` ends it with the rest unfinished (DNF). Positions (`UpdatePositions`): finished first in finishing order, then gates passed (`laps × (checkpoints + 1) + next checkpoint`, −1 before the start), then straight-line distance to the next gate, ties in registration order (`TrackScene` registers in grid order, so the grid is the order before the start). Gaps (`GapToLeader`, Kartster's gaps per gate): the race time a kart reached its last gate (`Racer.GateSeconds`) minus the time the first kart reached that gate; finished karts: finish time minus the winner's; 0 before the first gate. `RaceSystem` (fixed step, after `KartGroundSystem`) feeds every kart with `Components.Kart`, `Position` and `RaceProgress` (must be registered by `Kart.Index`) and mirrors its `Racer` into `RaceProgress`; `RaceProgress.Forget()` after a teleport | `RaceSession`, `RaceGate`, `RaceMarkers`, `RaceSystem`, `RaceProgress` |
| Kartster | UI font (`Ui/PixelFont`): 3×5 glyphs drawn as pixels (one console cell each, the screen is 320×180 cells of a 3×3 font), monospaced, advance 4, line height 6, `scale` multiplies each font pixel. Glyphs: `PixelFont.Characters` = A–Z, 0–9, space and `. , : / - + % ! ? ( ) # > <`; lower case draws as upper case, any other character leaves a gap. `MeasureText` = (chars × 4 − 1) × scale (`LAP 2/3` = 27 px, 54 at scale 2). `DrawTextOutlined` adds a 1-px ring (`UiColors.TextShadow`). Numbers go through `TextFormat` into a caller's `char` buffer: `Time` = `m:ss.t` (tenths cut, below 0 shows `0:00.0`), `Gap` = `+m:ss.t`, `Ratio` = `n/m`. Colours (`UiColors`, after Kartster's `UiPalette`) are `0xRRGGBB`; `PaletteTarget` maps each to the nearest palette colour (squared RGB distance, no dither), `RgbTarget` writes it as is. Nothing allocates per frame | `PixelFont`, `TextFormat`, `UiColors`, `PaletteTarget`, `RgbTarget`, `Shapes` |
| Kartster | HUD (`Ui/Hud.Draw(target, in HudState)`), margin 4 px: bottom-left `LAP n/m` at scale 2 (lap clamped to 1…m) with the race clock after it (scale 1, sky blue, bottoms aligned); `LapCount` ≤ 1 shows only the clock at scale 2. Standings above it, one 7-px row each: position, name (first 10 chars), the leader's time or everybody else's `+gap`; the player's row (`IsPlayer`) yellow. No standings and `KartCount` > 1: `POS p/n`. Bottom-right: dial of radius 20, 9 ticks over 270° (last 2 red), yellow needle pinned at 140 km/h, speed (rounded, scale 2) and `KM/H`. Top-right: the power-up in a 20-px box (first letter) with its name under it, right-aligned; nothing when `PowerUp` is null or empty. Top-centre at y 30: `Countdown` > 0 at scale 8, else `GO!` (`ShowGo`) at scale 8, else `FINISHED` (`Finished`) at scale 3. Top-left: the minimap (see the minimap row). In the race `TrackScene.DrawUi` fills `HudState` each frame through `RaceReport.FillHud` (no allocation): speed = player's `Velocity` × 3.6 km/h, `Lap` = `Racer.CurrentLap`, `LapCount` = the race's, `RaceSeconds` = race clock (the player's finish time once finished), `Position`/`KartCount` from the session, standings = top 3 (`RaceReport.TopStandings`) plus the player's row when further back (leader: its `GateSeconds`, or finish time; others: `RaceSession.GapToLeader`), `Countdown` = ⌈countdown left⌉ (3, 2, 1), `ShowGo` for the first second of racing (`RaceReport.GoSeconds`), `Finished` = the player has finished, `PowerUp` = `PowerUpSystem.HudName(PlayerSlot)` (the held power-up, or the reel's face while it spins; null when empty). Names: the player's kart folder name, bots `<KART FOLDER> <n>` (bot number from 1), upper case, built once. `KartsterGame.OnRender` calls `IUiLayer.DrawUi` after `Renderer.Finish`, on a `PaletteTarget` over `Renderer.Colors` (nearest `ScenePalette` colour, no dither) or, in 24-bit, an `RgbTarget` over `Renderer.Rgb` | `Hud`, `HudState`, `HudStanding`, `RaceReport`, `TrackScene` |
| Kartster | Minimap (`Ui/Minimap`, drawn by `TrackScene.DrawUi` after the HUD; made once per race by `TrackScene.CreateMinimap`): a 48×48 px box (`Minimap.DefaultSize`) at the HUD margin (4, 4), north (−Z) up, the whole track scaled to fit inside `Minimap.Padding` = 3 px along its longer side and centred along the shorter. Centerline: 128 points of `Track.Sample` projected to pixels once (`Minimap.FromTrack`), drawn as a white line over a 1-px dark drop shadow (`UiColors.Text` on `TextShadow`), joined end to start on a closed track. Start tick: white, ±2 px across the route at `RaceMarkers.Start` (no markers: route distance 0). Other karts: a 3-px dot in their body colour (`TrackScene.BotRgb`) on a 3×3 dark square at their `Position` (physics, not interpolated). Player: a yellow (`UiColors.Selected`) filled arrow along its `Rotation` (tip 3 px ahead, back corners 2 px behind and 2 px aside). No allocation per frame (`MinimapTests`). Kartster's own map instead turns with the player and shows 110 m round them (`HudMinimap.RangeMeters`) | `Minimap`, `TrackScene` |
| Kartster | Pause (`Scenes/PauseMenu`, in `TrackScene.UpdateFlow`): Enter (Kartster's keyboard pause key) or Esc (in Kartster: back to the lobby) opens it on RESUME; while open Esc resumes (as Kartster), Up/Down move, Enter picks RESUME (closes), RESTART (new `TrackScene`, same laps) or QUIT TO TITLE (`TitleScene`). The key that opens it does nothing else that frame. While paused `TrackScene.SetPaused` sets `EcsScene.IsSimulationPaused`, so neither the fixed step nor `Simulation` runs: physics, bots, autopilot, race clock, laps and `KartInputSystem` stop, and the timestep keeps its accumulator, so resuming neither jumps nor catches up (`RaceEndingTests`); `KartEffectsSystem` (smoke) is disabled. `TrackScene`'s flow system (pause keys, R, race end) runs first in `Presentation`, so it still runs while paused. Drawing goes on: the frozen scene, the HUD, every other pixel dark (`TextShadow`; the console has no alpha) and the menu over it. G and C still work; R does nothing while paused | `PauseMenu`, `TrackScene` |
| Kartster | Race end, as Kartster's `Docs/race-finish.md`: on the fixed step the player finishes, `AutopilotSystem` (fixed step, after `RaceSystem`) gives the `PlayerKart` a `Bot` (`Skill` = `AutopilotSystem.Skill` = 1, Merlin, lane 0) through the command buffer; from the next step `BotDriverSystem` drives it and `KartInputSystem` (query without `Bot`) lets go. A race with the player in it runs until everybody has finished. `RaceReport.Update` counts `ResultsDelaySeconds` = 4 s of `FINISHED` (scene drawn, autopilot driving), then every frame `RaceFinish.Update` runs the fixed step (`FixedSimulation`) in slices of `StepsPerSlice` = 10 steps for `BudgetMilliseconds` = 20 ms of wall-clock time (Kartster's `FinishRemaining`, `FinishBotsBudget`) and `TrackScene.DrawUi` draws only `RaceFinish.Draw` (menu backdrop, `FINISHING RACE`, `<home>/<karts> HOME`). It ends when the race is `Finished` or the race clock reaches `RaceFinish.CapSeconds` = min(30 min, winner's time × 2 + 30 s) (Kartster's `GetFinishBotsCapSeconds`), which calls `RaceSession.Stop()` (stragglers: DNF). Then `ResultsScene` with real times for everyone home. Difference: Kartster fast-forwards as soon as every person is done and shows the delay after; here `FINISHED` comes first, so the autopilot is seen | `AutopilotSystem`, `RaceFinish`, `RaceReport`, `TrackScene` |
| Kartster | Menus (`Scenes/Menus/`, the game starts on `TitleScene`, `KartsterGame` is the `IKartsterMenus`): `MenuScreen` takes `MenuKeys` (from `Input`: arrows, Enter = confirm, Esc = back, on the frame pressed). Up/Down move the selection and wrap; Left/Right step a changeable item's value and wrap; one action per frame, Esc before Enter before moves. Selected item: yellow text on a bar; changeable items show `LABEL  < VALUE >`; long lists scroll to keep the selection in view (8 rows at 180 px). `TitleScene`: Enter → `SelectKartScene`, Space → `GarageScene`, Esc → `Game.Stop()`; `PRESS ENTER` shows 0.65 s of every 1 s. `SelectKartScene`: one item per kart, moving loads it (`SelectKartScene.ChooseHighlighted` → `IKartsterMenus.SelectKart`), the menu opens on the chosen kart, the kart spins at 0.6 rad/s beside the list; Enter → `SelectTrackScene`, Esc → `TitleScene`. `SelectTrackScene`: `TRACK`, `LAPS` (1–5, starts on 3), `MODE` (`RACE` or `TIME TRIAL`, `SelectTrackScene.ModeChoices` by `RaceMode`; starts on `RACE` every time the menu opens), `START RACE`; Enter on any row → `SelectTrackScene.StartRace` → `IKartsterMenus.StartRace(track, laps, mode)` (nothing without tracks), Esc → `SelectKartScene`. `ResultsScene(RaceResults)`: up to 8 rows, `DNF` when not finished; Enter → `SelectTrackScene`, Esc → `TitleScene`. Scenes draw their UI in `IUiLayer.DrawUi`, which `KartsterGame.OnRender` calls after `Renderer.Finish` | `MenuScreen`, `MenuKeys`, `MenuItem`, `TitleScene`, `SelectKartScene`, `SelectTrackScene`, `ResultsScene`, `IKartsterMenus`, `IUiLayer` |
| Kartster | Time trial (`Modes/`, `RaceMode.TimeTrial` from the `MODE` row; Kartster has no time trial, the ghost looks like its see-through ghost karts): `TrackScene` with `botCount` 0, so the race has one racer (the player; `RaceSession` finishes when they do), power-ups and pads as in a race. `TimeTrial` lives across attempts (R and pause RESTART pass the same one to the new `TrackScene`; `TimeTrial.AddTo`, called in `TrackScene.OnCreate`, starts a new attempt with `Reset`). Recording: `TimeTrialSystem` (fixed step, after `RaceSystem`) hands `TimeTrial.Step` the `PlayerKart`'s `GhostPose` (Position X/Y as world X/Z, `Kart.Height`, `Rotation.Radians`) every step: nothing during the countdown; a lap's poses start on the step it began (lap 1: the step the countdown ran out, on the grid; later laps: the step the line was crossed); a lap ends on the step `Racer.CurrentLap` changes or `HasFinished` goes true, with `Racer.LastLapSeconds` as its time; recording stops once the player has finished. Each lap goes into a preallocated `GhostLap` (`TimeTrial.MaxLapSteps` = 72 000 steps = 10 min; a longer lap is `Overflowed` and can't be the ghost, its time still shows). A lap faster than `Best` (or the first) becomes `Best` (the two buffers swap) and is saved at once (`GhostFile.Save`; a failed save sets `TimeTrial.SaveFailed` and the ghost still shows this session). Ghost: `GhostRenderSystem` (presentation, after `KartRenderSystem`, through its `ViewProjection`) draws `Best` at the step the current lap is on (step n of the lap = pose n of the best lap), interpolated between that pose and the one before by the race timestep's `Alpha` like the karts; not during the countdown, past the best lap's end, or after the player finishes. The mesh is the chosen kart's (`TimeTrial.CreateGhostMesh`) with every triangle at `TimeTrial.GhostOpacity` 0.35 (Kartster's `KartGhost.GhostOpacity`): alpha-blended in 24-bit, screen-door in 16 colours. It is no entity, so nothing collides with it. HUD: `TimeTrial.DrawUi` (from `TrackScene.DrawUi`) sets `HudState.StandingCount` 0 and draws bottom-left over the lap line this attempt's lap times (`n  m:ss.cc`, at most `TimeTrial.MaxLaps` 9; a lap equal to the best in yellow) and `BEST m:ss.cc` (`BEST -` without one) in light blue. File: `GhostFile.PathFor(track, kart)` = `%LOCALAPPDATA%\Kartster\ghosts\<track>.<kart>.ghost`, read by the `TimeTrial` constructor; see the ghost-file row | `RaceMode`, `TimeTrial`, `TimeTrialSystem`, `GhostRenderSystem`, `GhostLap`, `GhostPose`, `GhostFile` |
| Kartster | Ghost file (`Modes/GhostFile`): binary, little-endian: int magic `KGHO` (0x4F48474B), int version (`GhostFile.Version` 1), float step seconds (must equal `TrackScene.StepSeconds`), float lap seconds (finite, > 0), int pose count (1…`MaxLapSteps`), then per pose float X, Z, height, radians (finite). Written to `<file>.tmp` then moved over the file. Anything else (missing, cut short, trailing bytes, another magic/version/step, bad numbers, I/O error) reads as no best lap and never throws; the file is left as it is and the next best lap overwrites it. Split-screen: not built (design in `docs/design/kartster-game-plan.md` § 9) | `GhostFile` |
| PhysicsSandbox | Gravity 30 cells/s² down. Static floor (3 rows), side walls and two ledges (`█`), a kinematic platform (`▒`, 16×1) that moves at 12 cells/s between 20 % and 80 % of the width. `PhysicsSystem` cell size 2 | `SandboxScene`, `PatrolSystem` (fixed step, `[UpdateBefore(typeof(PhysicsSystem))]`) |
| PhysicsSandbox | `SPACE` drops a ball (`●`, radius 0.5, restitution 0.6, mass 1), `B` a box (`■`, 1×1, mass 3, no bounce), `ENTER` 50 balls stacked 1.2 cells apart, all at random x on row 3 with a random sideways speed up to 8 cells/s. `R` removes every dropped body. `ESC` quits. Dropping goes through the command buffer: the bodies appear at the end of the simulation group and move from the next fixed step. The HUD on row 0 shows the count | `DropSystem`, `BodySpawner`, `HudSystem`, `PhysicsSandboxGame.OnUpdate` |
| PhysicsShowcase | One scene with every physics feature. Gravity 40 cells/s² down, 120 × 60 tiles of 1×1 (`Level.CreateTiles`: ceiling rows 0–2 (under the HUD, so it is three tiles thick), floor rows 57–59, side walls, two shelves, two steps). Static turned ramp (`▓`), ice ledge without friction (`═`), kinematic platform patrolling at 10 cells/s (`▒`), kinematic windmill turning at 1.2 rad/s (`#`), static sensor zone (`·`) whose count is on the HUD. Outlines are drawn with every corner moved half a cell towards the body's origin (`OutlineShape.ThroughCellCentres`), so a body resting on a tile isn't drawn one row into it. `PhysicsSystem` cell size 3, sleep and interpolation on | `ShowcaseScene`, `Level`, `PatrolSystem`, `EventCounterSystem` |
| PhysicsShowcase | Keys: `1` bouncy ball (`●`), `2` turning 2×2 box (`#`), `3` triangle (`▲`), `4` pentagon (`*`), `5` ghost ball (`○`, category `Layers.Ghost`: passes through solid bodies, not through tiles or other ghosts); `ENTER` 30 random shapes; `R` removes every dropped body. Sleeping bodies are drawn dark grey. The player `@` (1×1, `CharacterMover`, `A`/`D` run 18 cells/s, `W` jumps from a floor) is a static obstacle for bodies. Standing on a kinematic body (within 0.5 cells below its feet), it first moves with the point under its feet (velocity plus spin), so the platform and the windmill carry it instead of moving into it. Its laser is a `Raycast` 60 cells in the facing direction (× on the hit). `E` blasts every dynamic body within 10 cells (`OverlapCircle`) outwards and spins it. `G` flips gravity and wakes everything, `I` switches interpolation | `DropSystem`, `BodyFactory`, `PlayerMoveSystem`, `LaserSystem`, `BlastSystem`, `SwitchSystem`, `TintSystem`, `HudSystem` |
| Starguard | `LEFT`/`A` and `RIGHT`/`D` (Held) move the cannon at 30 cells/s, scaled by `Delta`, clamped to the screen. `SPACE` (Held) fires a shot (50 cells/s up) only when no player shot is in flight, so holding it is auto-fire. `ENTER` (Pressed) restarts after game over. No quit key | `ControlsSystem`, `CannonSystem`, `Spawner.CannonSpeed`, `PlayerShotSpeed` |
| Starguard | The formation is 5 rows × 11 aliens. All aliens step together: 2 cells sideways, or 1 row down and turn around when the step would cross a screen edge. The pause between steps falls linearly from 0.45 s (whole wave alive) to 0.03 s (one left). Each step flips the animation frame. The timer resets to 0 on a step, so a long frame gives one step, not several | `FormationSystem`, `Formation.StepSeconds` |
| Starguard | Wave n starts with its top row at row 6 + min(n − 1, 8). A new wave starts the frame after the last alien is gone. Shields are **not** repaired between waves | `WaveSystem`, `Spawner.CreateFormation` |
| Starguard | Points: top row 30, rows 2–3 20, rows 4–5 10. A saucer crosses row 3 every 15–25 s (random side, 12 cells/s, one at a time) worth a random 50, 100, 150 or 300 | `Spawner.AlienForRow`, `SaucerSystem`, `Spawner.CreateSaucer` |
| Starguard | Every `AlienFireSystem.ShotInterval(wave)` s (1.1 s in wave 1, 0.1 s less per wave, at least 0.35 s) the lowest alien in the column of a random alien drops a shot (18 cells/s), unless 3 alien shots are already falling. No alien fire while the cannon is down | `AlienFireSystem` |
| Starguard | Shots are tested along the whole path they moved this frame, so they can not skip a row at low FPS. A shot stops at its first hit: the nearest shield cell first, then an alien, then the saucer (player shots), or the cannon (alien shots). Shots do not hit each other | `CollisionSystem`, `Collide.ShotHits` |
| Starguard | Four shields of 22 cells, each cell 4 health shown as `█▓▒░`. Both kinds of shot take 1 health. Aliens erase every shield cell they cover | `Spawner.CreateShields`, `CollisionSystem.TryChipShield`, `CrushShields` |
| Starguard | 3 lives. A hit shows the wreck for 1.5 s, during which the cannon can not move, fire or be hit, then it is rebuilt in the middle. Losing the last life, or an alien reaching the cannon row (bottom edge below row `Playfield.CannonTop`), is game over: lives go to 0 and aliens, cannon and saucer timer stop. Shots already in flight finish | `Match.HitCannon`, `Match.Invade`, `CannonSystem.Rebuild`, `FormationSystem` |
| Starguard | The high score is the best score since the exe started (`StarguardGame.HighScore`, set while game over). It is not saved to disk. `ENTER` loads a new `BattleScene`: score, lives, wave and shields start over | `RestartSystem`, `HudSystem.DrawScoreLine` |

<a id="launcher"></a>
## Launcher (`Examples/Launcher`)

| Rule | Identifier |
|---|---|
| Keys (read with `Console.ReadKey`, so only while the launcher window has focus): Up/Down or W/S or K/J move and wrap around, Home/End jump, Enter/Space start the selected game, digit 1–9 selects **and** starts that entry (digits above the entry count are ignored), Esc/Q quit | `LauncherMenu.HandleKey` |
| A game is "built" when its exe exists at the `GameLocator` path. Checked again before every redraw. Starting an unbuilt game shows `LauncherTexts.NotBuilt` and starts nothing | `LauncherApp.RefreshBuilt`, `LauncherApp.Launch` |
| On Windows games start in their **own classic console window** (`conhost.exe`). On macOS and Linux the game runs in the **launcher's own terminal** (the exe has no `.exe` extension, started directly, so a crash prints its exception into that terminal and no `pause` is needed). Working directory = the exe's folder, with no arguments (Asteroids.Ecs and Swarm use their default counts). The launcher blocks until the game exits; keys typed into the launcher meanwhile are discarded | `GameRunner.Run`, `LauncherApp.DiscardBufferedKeys` |
| (Windows) `conhost.exe` always exits with 0, so the launcher cannot tell a crash from a normal quit: it always shows `LauncherTexts.Closed`. A game that exits non-zero (crash) leaves its window open on `pause` with the exception text above it. The logger window that a game opens (`Log.Start`, `UseShellExecute`) still follows the default terminal setting | `GameRunner.BuildArguments` |
| The launcher finds games only from its own build output: it walks up from `AppContext.BaseDirectory` to the folder holding `Launcher.csproj` and uses the same relative output path (configuration + framework) for each game | `GameLocator.FromLauncherOutput` |

<a id="eternal-digger"></a>
## EternalDigger (`Examples/EternalDigger`)

Full contract: [`docs/design/eternal-digger.md`](../design/eternal-digger.md). Coordinates are tile columns/rows; a
tile is 4 × 2 cells (`Layout.TileWidth`/`TileHeight`). Row 0 is the top of the sky.

| Rule | Value | Identifier |
|---|---|---|
| World | 30 columns (`Mine.Columns`), endless downwards. Rows 0–9 sky, row 10 grass (`Mine.SurfaceRow`, depth 0). Depth = `row - 10` m, HUD shows at least 0 | `Mine`, `Mine.Depth` |
| Generation | Same seed → same mine. Rows are generated on first touch in blocks of 64 (`Mine.RowsPerBlock`) | `Mine.Generate`, `Mine.Underground` |
| Unbreakable | Grass (the whole surface row except the shaft), bedrock (columns 0 and 29 below the surface, and everything outside the 30 columns, also beside the sky). Digging them does nothing | `Tiles.IsBreakable`, `Mine.At` |
| Shaft | Column 21 (`Mine.ShaftColumn`): rows 10 and 11 start dug out with ladders. The only way down | `Mine.Create` |
| Hits to break | Dirt 2, Stone 4, Copper 4, Silver 6, Granite 7, Gold 8, Slate 6, Quartzite 8, Gem 9, plus 1 per 25 m of depth (`Tiles.DepthPerExtraHit`), minus 1 per pickaxe tier (min 1). Obsidian: the shovel can't break it | `Tiles.HitsToBreak`, `Tiles.IsBreakable` |
| Where things appear | Copper from 2 m, silver from 12 m, gold from 30 m, caves (air) from 6 m, granite from 40 m. Veins get richer deeper | `Tiles.CopperDepth`…`CaveDepth`, `Mine.Underground` |
| The wall | Obsidian from 110 m (`Tiles.WallDepth`), 3–5 tiles thick per column (`Mine.WallBottomDepth`), in every column but the bedrock walls. A shovel hit on it: sparks, a small shake, red floating `TOO HARD` (at most once per `TooHardInterval` = 1 s), no damage | `Mine.Create`, `Tiles.IsBlastOnly`, `MinerControlSystem.Clank` |
| Act 2 | Below the wall only slate, quartzite (25% → 50% of the rock), gem veins (4% → 7%) and caves. No dirt, stone, granite, copper, silver or gold | `Mine.BelowTheWall` |
| Rare finds | Single tiles, checked first: fossil (`Noise < 0.15%`) in act 1 from 15 m, relic (`< 0.1%`) in act 2. Hits: fossil 5, relic 7 (+ depth). Breaking one: double star ring, sparks, `FOSSIL!`/`RELIC!`; into the bag (`Fossils`/`Relics`) and counted for good (`FossilsFound`/`RelicsFound`). They pulse slowly when sampled by the glint system | `Tiles.IsRareFind`, `Mine.Underground`, `Mine.BelowTheWall`, `EffectSpawner.RareFind`, `GlintSystem` |
| Gem hint | From 95 m (`Tiles.HintDepth`), 3 extra samples per glint tick in the 16 rows below the wall's top + 3; a gem there on screen glints at any distance from the miner | `GlintSystem.SampleBelowTheWall` |
| Ore value | Copper 15g, silver 40g, gold 100g, gem 250g; rare finds fossil 300g, relic 750g | `Tiles.CopperValue/SilverValue/GoldValue/GemValue` |
| Start | 0 gold, 8 ladders, column 15 on row 9 | `Shop.StartGold`, `Shop.StartLadders`, `Layout.SpawnColumn`, `Layout.GroundRow` |
| Support / falling | The miner stands still if their tile has a ladder, or the tile below is solid or has a ladder. Otherwise they fall one tile at a time (0.06 s per tile) **before any key is read**. No fall damage | `Mine.IsSupported`, `MinerControlSystem.Control` |
| Moves | One tile per move: walk 0.13 s, climb 0.17 s. Holding Up on ladders speeds up after 4 tiles, down to 0.06 s per tile after 10 more (`ClimbUpDuration`); any other action or letting go resets it (`Miner.ClimbStreak`). **No keys are read while a move plays** (except the rescue key) | `MinerControlSystem` constants, `Miner.IsMoving` |
| Side keys | Air → walk. Solid and breakable → one hit every 0.16 s (`DigInterval`) while held. Left and right both held cancel out | `MinerControlSystem.MoveOrDig` |
| Jump | Up held with Left/Right while idle and supported (also on a ladder): if the side tile and the tile beyond (`JumpTiles` = 2) are both air, the miner moves 2 tiles in 0.28 s (`JumpDuration`), drawn in a sine arc of 2 cells (1 if the tile above the gap is solid). On landing: dust; unsupported → falls. Otherwise the side key acts as usual | `MinerControlSystem.CanJump`, `MinerMotionSystem.JumpLift` |
| Down key | Below solid → dig it. Below air → step down (then the fall rule applies if there's no ladder) | same |
| Up key | Only works on a ladder tile: above air → climb, above solid → dig. Without a ladder in the miner's own tile, up does nothing | same |
| Ore | Breaking an ore tile puts one piece in the bag (`CopperOre`/`SilverOre`/`GoldOre`/`GemOre`). No bag limit | `Shop.Collect` |
| Ladders | `SPACE` (pressed) places one in the miner's own tile if: ladders > 0, row > 10 (underground), the tile is air and has no ladder. `SPACE` in a tile that has a ladder (row > 10) takes it back instead: ladders +1, dust (`Mine.TryTakeLadder`); the fall rule then applies. A shaft of N dug tiles needs a ladder in every one of them to climb out | `Mine.TryPlaceLadder`, `TryTakeLadder`, `MinerControlSystem.PlaceLadder` |
| Deliver | `E` (pressed), miner idle at columns 3–6 on row 9 (the door): all ore is sold, the bag empties. Empty bag: only a dust puff | `InteractionSystem`, `Shop.Deliver`, `Layout.IsAtDeliverSpot` |
| Shop counter | Miner idle at columns 8–11 on row 9 (`Layout.IsAtShop`). `↑`/`↓` (pressed) move the selection through `ShopCounter.Items`, wrapping; it starts on ladders and isn't saved. `E` (pressed) buys one of the selected item at `Shop.Price`. Not enough gold or sold out → dust puff, nothing bought; the panel price is red | `ShopCounter`, `Shop.TryBuy`, `InteractionSystem.Interact` |
| Rescue | Hold `R` 1.5 s (`RescueDuration`), anywhere, even mid-move: back to column 15, row 9. **The bag (ore) is lost**, gold and ladders are kept. Releasing early resets the timer | `MinerControlSystem.UpdateRescue` |
| Light | `LightMap` levels `Dark`/`Dim`/`Lit`/`Bright`. Sky and grass rows bright. Daylight: depth 1 lit, depth 2–3 dim, only in dug-out tiles and the tiles touching them. Headlamp: tiles within 1.5 tiles bright (also rock), a cone of ±40° up to 8 tiles (+2 per lamp tier, `Upgrades.LampReach`; shorter when the oil is low, none when empty): within half the reach bright, ¾ lit, else dim. Solid tiles block the lamp. The lamp points along the last move or dig | `LightMap.Compute`, `Miner.LampDirection` |
| Darkness | Lit tiles are remembered (`TileCell.Seen`) and drawn as faint grey outlines when dark, **without ore colour**. Never-seen dark tiles are black | `TerrainRenderSystem` |
| Glints | Ore within 9 tiles of the miner (+3 per detector tier) and on screen twinkles, also through rock and in the dark (more in the dark). Gold most often, then silver, then copper. Sampled at a fixed rate (every 0.08 s), so not FPS-dependent | `GlintSystem` |
| Camera | Follows the miner vertically (miner at 40% of the screen height), eased; never above the sky. Always on whole cells. Breaking tiles and falls of 3+ rows shake it | `CameraSystem`, `ScreenShake` |
| Miner visibility | The miner is drawn after particles. No particle is drawn on his 4 × 2 cells; in the one-tile ring around him at most 6 particles per frame (`NearMinerCap`) are drawn, in their darker colour | `ParticleRenderSystem`, `MineScene` (Presentation order) |
| Effects | Debris on hits, bursts and dust on breaks, foot/landing dust, mist in lit caves (max 40), coins + star pop + `+<gold>g` on delivery, pop + `-10g` on buying. All scaled by `Delta` | `EffectSpawner`, `ParticlePhysicsSystem`, `ParticleLifetimeSystem`, `MistSystem` |
| Lift: buying | `E` idle at columns 23–24 on row 9 (`Layout.IsAtLiftSign`): one 10 m segment for 200g + 100g per segment already built. Digs out the next 10 tiles of column 21; ore there goes into the bag, ladders stay. Obsidian in those tiles blocks it (` LIFT BLOCKED BY OBSIDIAN `, nothing charged), so the lift ends at 100 m until the shaft's obsidian is blasted. Not enough gold → dust puff, nothing built. Every purchase saves | `Elevator.TryBuild`, `InteractionSystem` |
| Lift: landings and riding | Landings: row 9 and the bottom row. `E` idle on a landing in column 21: car there → get in, else call it (the caller gets in on arrival). On the bottom landing while carrying dynamite this happens on the release of a short tap (< 0.5 s), because holding `E` plants. In the stopped car: Up → top, Down → bottom, 0.04 s per tile, no keys while it moves; Left/Right (or Down at the bottom) get out and act as usual. A rescue gets out too | `Elevator`, `MinerControlSystem.Control`, `ElevatorSystem.Carry` |
| Lamp oil | Tank 100 (`LampOil.TankSize`), full in a new mine. Burns 1 unit per 3 s only while the miner's row is below the grass (the lift too), ×0.8 per lamp tier, ×(1 + 0.5 per bag weight step) while climbing up. Below 30: the cone reach falls linearly to 3 tiles at empty, flicker stretches of 0.04–0.12 s dim all lamp light one level (20–70% of them, more when emptier), dark-yellow lamp glyph, `°` smoke every 0.45 s. At 0: no cone, the close radius one level darker (`Lit`), grey lamp glyph, no glow. Never harms. `FILL LAMP` at the counter: 2g per missing whole unit; `FULL` when nothing is missing. `OIL FLASK` at the counter: 60g, max 5 carried (`FULL`); below the surface a flask pours itself in when the oil is below 30: +40 (capped at 100), smoke + floating `OIL +40` (`LampOil.TryPour` in `LampSystem`, after the burn) | `LampOil`, `LampSystem`, `Headlamp`, `LightMap.Compute` |
| Bag weight | Weight: copper 1, silver 1, gold 2, gem 2, rare find 3. Capacity 20 + 10 per bag tier. Each 10 over (rounded up) is a step: climbing up takes +20% per step (max 3×, on top of the climb ramp) and burns +50% oil per step. Walking, climbing down, falls and the lift are unaffected. Heavy: HUD bag value yellow, backpack `▓` | `Shop.BagWeight`, `WeightSteps`, `ClimbLoad`, `OilLoad`, `MinerControlSystem.Control`, `LampSystem.LoadFactor` |
| Upgrades | At the counter: shovel 300/900/2500g (−15% dig interval per tier), pickaxe 350/1000/2800g (−1 hit per tier on every breakable tile, min 1: `Upgrades.FewerHits` → `Mine.Hit`/`Tiles.HitsToBreak`, cracks drawn with the same count), lamp 250/750/2000g (+2 tiles reach and oil burn ×0.8 per tier; bright/lit bands at ½ and ¾ of the reach), bag 200/600/1500g (+10 carried weight per tier, used by bag weight), detector 400/1200/3000g (+3 glint radius, glint interval ×0.8 per tier). Max tier 3: the panel shows `MAX`, `E` gives a dust puff | `Upgrades`, `Shop.TryBuy` |
| Deep camp | `DEEP CAMP` at the surface counter, 1500g once (`Miner.HasDeepCamp`): digs out columns 22–24 on rows 109–110 (ore → bag, ladders kept) and turns open tiles on row 111 there into stone. Counter: idle on row 110 at columns 22–24; `↑`/`↓` select (no climbing or digging there), `E` trades, holding `E` doesn't plant. Items (`ShopCounter.CampItems`): `SELL BAG` = 70% of `Shop.BagValue` rounded down (empty bag → dust puff), ladder 15g, fill lamp 3g per missing unit, flask 90g, stick 150g with the kit (else `KIT: SURFACE ONLY`): surface × 1.5 rounded up. Every trade saves. The lantern lights tiles within 2.6 tiles of (23.5, 110) `Lit`, to 3.9 `Dim`, and marks them seen | `DeepCamp`, `Shop.CampPrice`, `Shop.TryBuyAtCamp`, `InteractionSystem.TradeAtCamp`, `LightMap.AddLantern` |
| Blasting at the counter | The counter's blasting slot: without the kit, buys it for 2500g; with it, one stick for 100g. The `BLASTING` shed (columns 26–28) is scenery | `Shop.TryBuyBlasting` |
| Planting dynamite | Hold `E` 0.5 s (`PlantDuration`) while idle, supported and underground: a lit stick in the tile `LampDirection` faces. An arrow held with `E` sets `LampDirection` first (`↓` wins, then `↑`, then `←`/`→`; `MinerControlSystem.Aim`). On a lift landing only with the kit and ≥ 1 stick (`MinerControlSystem.CanPlant`); there `E` uses the lift on a tap released before 0.5 s instead of on the press (`InteractionSystem.IsTapToUseLift`, `MinerInput.UseReleased`). Needs the kit, ≥ 1 stick, and breakable rock or obsidian there, else dust puff. While `E` is held nothing else happens; after a plant (or a refusal) `E` must be released first | `MinerControlSystem.UpdatePlanting` |
| Blast | After the 2 s fuse (`FuseDuration`): the 3 × 3 around the stick becomes air if it's breakable rock or obsidian (not bedrock, grass, rows ≤ 10). Ore in it → bag. Ladders in it are removed. Other sticks in it: fuse set to ≤ 0.12 s (`ChainDelay`). A standing, idle miner inside slides one tile away from the stick (sideways first) if that tile is open; never hurt. Biggest screen shake | `DynamiteSystem.Blast`, `Push` |
| Inventory | `TAB` (pressed) toggles a centred panel (gold, ladders, oil %, flasks, dynamite, lift, bag lines `count × price = worth`, weight/capacity, upgrade pips, finds ever found). While open, every `MineScene.Simulation` system has `Enabled = false`: nothing moves, no oil burns, no autosave. `ESC` still saves and quits | `InventorySystem.Toggle` |
| Gas | From 50 m (`Tiles.GasDepth`) the generated air tiles of 2 × 2 noise areas with `Noise < 0.3` (`GasChance`) have `TileCell.HasGas`. `GasSystem` (after `DynamiteSystem`, before `LampSystem`): with the lamp lit (`LampOut` 0 and oil > 0) and the miner below the grass, the nearest gas tile within 2 tiles (Euclidean, tile units) of the miner's tile flares: up to 24 4-connected gas tiles lose their gas (`GasPockets.MaxPocket`; the rest keep it), fire particles, shake 0.6, `GAS!`; `Miner.LampOut` = 3 s (headlamp dark as if empty, no burning) and oil −5. Shimmer particles over gas within 9 tiles, max 30, also in the dark. A blast ignites up to 6 pockets within 3 tiles of the stick (big flare, no lamp effect). Never harms | `GasSystem.Check`, `GasPockets`, `DynamiteSystem.IgniteGas`, `LampSystem` |
| Darkness | Below the wall (`Mine.IsBelowTheWall`: depth > the column's `WallBottomDepth`) the headlamp reach is 2 tiles less, min 1 (`LampOil.ActTwoAbsorb`). Black damp (`Mine.IsBlackDamp`): an open tile below the wall in a 4 × 4 noise area with `Noise < 0.12` (`Tiles.BlackDampChance`); with the miner's tile in it the reach is then halved (min 1) and oil burns ×2 (`LampOil.DarkReach`, `BlackDampBurn`); entering floats `BLACK DAMP`. No mist spawns there; lit solid tiles touching it draw `░` dark grey | `LampSystem`, `MistSystem`, `TerrainRenderSystem`, `Mine.IsBlackDampEdge` |
| Surface progression | `Progress.Track` (every frame, start of `MinerMotionSystem.Move`): `DepthRecord` = max(record, depth); first frame with the miner's tile below the wall (`Mine.IsBelowTheWall`) sets `PassedTheWall` and floats `TOOL SHOP OPEN`. `GoldEarned` += every door and camp sale (`Progress.Earn`). House level from `GoldEarned`: ≥ 2000 flag, ≥ 8000 yellow windows, ≥ 20000 second floor (`Progress.HouseLevel`); the sale crossing one floats `HOUSE UPGRADE!`. Trophy case: 10 slots, relics then fossils, `+` in the last slot over 10. Record plank only when the record > 0 | `Progress`, `HouseRenderSystem` |
| Tool shop | Column 13 on row 9 (`Layout.IsAtToolShop`), open only with `PassedTheWall`: `↑`/`↓` select, `E` buys `DYNAMITE x5` 400g (needs the kit, else sold out) or `LADDERS x10` 80g; saves. Closed: prompt only | `ShopCounter.ToolShopItems`, `Shop.TryBuyBundle`, `InteractionSystem.BuyTools` |
| Quit | `ESC` in the mine saves (`MineScene.Save`), then `Stop()`. On the title screen it only quits | `EternalDiggerGame.OnUpdate` |
| Title | Starts on `TitleScene`. With a loaded save: `CONTINUE`, `NEW MINE`; else only `NEW MINE`. `↑`/`W`, `↓`/`S` (pressed) move the selection (wraps), `E` picks. NEW MINE with a save asks `NO` / `YES, START OVER` (NO selected); NO goes back. NEW MINE uses the command-line seed (or `TickCount`) and writes its first save at once | `TitleScene`, `TitleMenu` |
| Saving | Saves after a sale that earned gold, after a ladder, lift, kit or dynamite purchase, every 60 s underground (`GameSaver.AutosaveInterval`, timer counts only below the surface and resets on every save), and on `ESC`. Never per frame. A failed write shows ` SAVE FAILED` and play goes on | `InteractionSystem`, `SaveSystem`, `GameSaver` |
| Loading | CONTINUE rebuilds the mine from the saved seed plus the saved changed tiles, and puts the miner standing on the saved tile with the saved facing and inventory. Unreadable save: red message on the title, only NEW MINE, file moved to `save.dat.bad` | `SaveFile.Load`, `SaveData.ApplyTo`, `SaveData.ToMiner` |
| Save hint | After each save (or failed save), ` SAVED ` (Gray for 0.75 s, then DarkGray for 0.75 s) or ` SAVE FAILED` (red) at the right end of HUD row 1 | `HudSystem.DrawSavedHint`, `HudSystem.SavedHintSeconds` |


<a id="skystack"></a>
## SkyStack (`Examples/SkyStack`)

An original tower climber drawn in pixels: every console cell shows two square pixels, one above the other (`▀` with
foreground = upper pixel, background = lower pixel; `PixelCanvas.Present`), with a 6 × 12 font. The tower is an
84 × 120 pixel canvas (`Layout.TowerWidth` × `Layout.ViewHeight`); the HUD right of it is plain text. All numbers below
are pixels and seconds. World pixels grow downwards: floor `n` lies on world row `-n * Layout.FloorSpacing` (16).

| Rule | Value | Identifier |
|---|---|---|
| Tower | Inside pixel columns 4–79 (`Layout.InnerLeft`/`InnerRight`), 4-pixel stone walls. Platforms are 3 pixels thick (`Layout.PlatformThickness`). Floor 0 and every 50th floor (`Tower.MilestoneEvery`) span the whole inside (milestones drawn white). Other floors: width `30 - floor / 10` (`StartWidth`, `NarrowEvery`) ± 4 (`WidthSpread`), at least 12 (`MinWidth`), at a random column. Each floor comes from a hash of seed and floor number: nothing is stored, the same seed gives the same tower. Every 10th floor (`LabelEvery`) has its number in the 3 × 5 `PixelFont` under the platform | `Tower.GetFloor`, `TowerRenderSystem` |
| Zones | Every 50 floors a new colour zone: STONE, MOSS, BRICK, CRYSTAL, SKY, GOLD, then again from STONE. A row takes the zone of the platform above it. The HUD shows the zone of the floor last landed on | `TowerLooks.Zones`, `Tower.ZoneOf` |
| Running | Climber is 6 × 10 pixels (`ClimbPhysics.BodyWidth`/`BodyHeight`). Held ← → / A D: 170 px/s² on a floor, 115 in the air, max 114 px/s. No key on a floor: friction 230 px/s²; in the air the speed is kept. The sprite looks the way it last ran (`Climber.Facing`) | `ClimbPhysics.Run` |
| Walls | Hitting a wall reflects the climber and keeps 90 % of the speed (`WallBounce`), with a 0.15 s spark | `ClimbPhysics.BounceOffWalls` |
| Jumping | While SPACE / ↑ / W is held and the climber stands on a floor, it jumps with `136 + 1.6 × |run speed|` px/s (`BaseJumpSpeed`, `RunJumpBonus`). Gravity 480 px/s², max fall 320 px/s. From standing still a jump reaches 19 px (one floor); at full speed about 106 px (6 floors) | `ClimbPhysics.JumpSpeed`, `Step` |
| Landing | Platforms are one-way: only a falling climber lands, on the highest platform row passed this step that has at least one of its 6 pixel columns over it. Walking off an edge falls. A landing faster than 120 px/s raises dust | `ClimbPhysics.Fall`, `Floor.Supports`, `ClimberRenderSystem` |
| Score | `HighestFloor × 10` (`RunStats.PointsPerFloor`) + combo points | `RunStats.Score` |
| Combo | A landing 2+ floors above the last landing (`ComboMinFloors`) adds a combo jump and refills a 3 s timer (`ComboWindowSeconds`). Any other landing (also on the same or a lower floor) or the timer running out ends it. A combo of 2+ jumps (`ComboMinJumps`) pays `floors × jumps × 5` (`ComboPointsFactor`) and shows `COMBO <floors> FLOORS  +<points>` for 2 s. While a combo runs the jacket flashes and a trail follows. The end of a run pays a running combo | `RunStats.Land`, `Tick`, `EndCombo` |
| Rising view | Still until the climber has landed on floor 5 (`Scroller.StartFloor`), then rises at 10 px/s (`BaseSpeed`), +6 px/s every 30 s (`SpeedPerLevel`, `LevelSeconds`) up to level 6. A climber less than 48 px (`CatchUpPixels`) below the top edge pulls the view up. Start and each level-up show `THE TOWER RISES!` / `FASTER!` for 2 s | `Scroller.Update` |
| Game over | The whole climber below the bottom edge (`Scroller.HasLost`) ends the run (`RunStats.Finish`): the climber freezes red, the box shows floor, score and best combo, `NEW BEST!` when the score is the session's best. SPACE / ENTER after 0.75 s (`RestartSystem.DelaySeconds`) starts a new run with a new seed | `ScrollSystem`, `MessageRenderSystem`, `RestartSystem` |
| Best score | Only in memory for the running process (`SkyStackGame.RecordRun` at game over). Leaving a run with ESC does not record it | `SkyStackGame.BestScore`, `BestFloor` |
| Order | Fixed step (60/s): `ClimberMotionSystem` → `ScrollSystem` (combo timer, view, game over). Every frame: `ClimberInputSystem` → `RestartSystem`. Drawing: `TowerRenderSystem` → `ClimberRenderSystem` (both into the canvas) → `CanvasPresentSystem` → `MessageRenderSystem` → `HudRenderSystem` (text) | `TowerScene.OnCreate` |

<a id="doom"></a>
## Doom (`Examples/Doom`)

Plays the maps of a Doom WAD. The WAD is **not part of the repository** (`*.wad` is gitignored): the user puts the
shareware `DOOM1.WAD` next to `Doom.exe`, runs `Examples/Doom/get-freedoom.ps1` (downloads Freedoom 0.13.0, checks the zip's SHA-256,
extracts `freedoom1.wad` to `Examples/Doom/wad/`, which the build copies to `wad/` next to `Doom.exe`), or sets
`DOOM_WAD` to its path. `WadLocator.Candidates` order: `DOOM_WAD`, then `DOOM1.WAD`, then `FREEDOOM1.WAD`, each in upper
and lower case, in the exe folder, the working directory and a `wad` folder in either. Every level,
texture, flat, sprite, palette and light table comes from that file at start-up (`GameAssets.Load`). The renderer and
game rules are the example's own code, approximating Doom's; units are Doom's world units and tics (1/35 s).

| Rule | Value | Identifier |
|---|---|---|
| Screen | Before the game starts, `ResolutionPrompt.Choose` asks in the plain console for 1 = 160 × 100 (`Layout.Standard`, 6 × 12 font; also ENTER) or 2 = 320 × 200 (`Layout.High`, 3 × 6 font), with a note to zoom the terminal out with Ctrl/Cmd + "-" if 320 columns don't fit; `--resolution 160x100`/`320x200` answers it, redirected input gets 160 × 100. The view (`Layout.ViewWidth`/`ViewHeight`) is shown as `▀` half blocks, 6 HUD text rows below. Every renderer reads its size from the `FrameBuffer` (the weapon scales by width / 320; the automap starts at `Automap.DefaultZoom` 8 world units per pixel divided by `Layout.PixelScale`, so both sizes show the same area). `DoomGame.OnInitialize` sets `RenderConsole.TrueColor = true`; while `TrueColorActive`, `Presenter` draws each pixel in its exact WAD colour (`ConsoleShades.Rgb`, after gamma, `DrawRgb`). Otherwise (C toggles `TrueColor`, in `DoomGame.OnUpdate`, on every scene; or the console can't) each WAD colour is matched to a pair of console colours and a mix, dithered with a 4 × 4 Bayer pattern. Both have one table per `PLAYPAL` palette (pain, pickup and radiation-suit tints). F11 cycles gamma 1.0/1.3/1.6/2.0/2.5 (starts at 1.3) | `Presenter`, `ConsoleShades`, `ConsoleShades.GammaLevels`, `DoomGame` |
| Renderer | BSP front to back, 90° field of view; walls per column with per-column clip windows, floors and ceilings textured per pixel, the sky by view angle (`SKY1`-`SKY4` by episode, `GameAssets.SkyFor`). See-through middle textures and sprites are drawn afterwards against a depth buffer. Light: `COLORMAP` table `(255 - sector light) / 8`, darker with distance (1 table per 96 units, 4 brighter up close); horizontal/vertical lines ∓16. Full-bright things (lamps, fireballs, keys) ignore light | `WorldRenderer`, `WorldRenderer.LightIndex` |
| View (V) | V in a level switches `DoomGame.ViewMode` between `Bsp` (`WorldRenderer`, above) and `Mesh` (`MeshRenderer`), kept across maps; the HUD shows `VIEW BSP` or `VIEW 3D MESH` and the frame rate. The mesh view is built the first time it is switched to in a level (about 0.2 s for E1M1). It draws the level as textured `ConsoleEngine.Rendering3D` meshes on the CPU `Rasterizer` in 24-bit, three per subsector (`LevelMeshes`): floor and ceiling as one fan each with the flat (texture coordinates x / 64, −y / 64, as `WorldRenderer.DrawPlane`), the walls of its segs as one quad per upper/lower/middle part with the wall texture (u from the seg offset plus `Side.XOffset`, v from the pegging anchor, repeating; see-through middle textures cut to the texture's height, holes from the texture); sky ceilings untextured, unlit, in key colour `0xFF00FF`, swapped for the sky picture. Textures come from `TextureCache` (palette 0, undrawn texels as holes, made on first use). Floor shapes come from cutting a box by the BSP partitions and each subsector's segs (`SubsectorPolygons`). A sector's subsectors are rebuilt when its or a neighbour's heights, its flats, wall textures or offsets change (`MeshBuilder`). Only visible subsectors are drawn (`Visibility`: the BSP walked front to back over the view's columns, solid walls and shut openings closing them, no height clipping; things only in a visible sector), each also culled by its bounds. Things are one textured quad facing the view plane (`SpriteMeshes`; mirrored rotations flip u; full-bright things unlit). Light: each subsector and thing gets `1 − (table − 4) / 32` with Doom's table `(255 − light) / 8` (its brightness right in front), times fog to black from 0 to (32 + 4) × 96 = 3456 units (`MeshRenderer.FogEnd`), as Doom's tables fade one per 96 units; full-bright things 1, no fog; lines along x/y tinted ×1.1/×0.9. The frame is matched back to palette 0 (`PaletteQuantizer`, 6 bits per channel), then fixed light (light amp, invulnerability) applies as a light table and turns the fog off, so tints, gamma and both colour modes work as in the BSP view. The automap marks the lines of visible segs, as the BSP view does. Measured at 320 × 200 from every thing's spot in four directions on an Apple-silicon Mac (E1M1, E1M4, E1M7): about 70–120 triangles and 1.3–1.5 ms per frame in Release (worst 5.6 ms), about 8.5 ms in Debug; the BSP view 0.2–0.3 ms | `ViewMode`, `MeshRenderer`, `LevelMeshes`, `Visibility`, `TextureCache`, `SpriteMeshes`, `PaletteQuantizer` |
| Game loop | Fixed tics of 1/35 s (`Level.TicRate`), at most 5 per frame (`LevelScene.MaxTicsPerFrame`). Order per tic: movers, lights, switch timers, scrolling walls (special 48), the player, then the thing systems (`PickupSystem`, `MonsterSystem`, `MissileSystem`, `DyingSystem`, `StaticThingSystem`). Things removed during the tic are destroyed after the systems and things spawned during the tic join at its end; then animated textures/flats step every 8 tics. Things are ECS entities in `Level.World`; the BSP renderer and map collision are plain code on `Level` | `Level.Tick`, `Level.Spawn` |
| Skill | Things flagged for medium skill (flag bit 2) spawn; multiplayer-only things (bit 16) never | `Level.Create` |
| Moving | Thrust 0.78 (forward) / 0.75 (strafe) units per tic per tic, ×2 while running (default; R toggles), friction ×0.90625 per tic on the ground, turning 0.085 rad per tic. Radius 16, height 56, eyes 41 above the feet. Steps up to 24 units; openings lower than the body block. Blocked moves slide along the wall. Gravity 1 unit per tic² | `Level.PlayerThink`, `Level.TryMove`, `Level.MaxStepHeight` |
| Use | E or ENTER presses the first line within 64 units ahead; a door or switch works from its front side. A solid wall stops the search | `Level.UseLines`, `Level.ActivateLine` |
| Line specials | Doors (manual 1, 26-28 keyed, 31-34; tagged 2-4, 16, 29, 42, 46, 50, 61, 63, 75, 76, 86, 90, 103 …), floors, lifts (10, 21, 62, 88, 120-123), stairs (7, 8, 100, 127), ceilings and crushers, exits (11, 52; secret 51, 124), teleports (39, 97), lights. Other numbers do nothing. Door: opens to the lowest neighbouring ceiling - 4 at 2 units/tic, waits 150 tics, closes; a thing under a closing door reopens it. Lift: lowers to the lowest neighbouring floor at 4 units/tic, waits 105 tics, rises. Single-use specials clear the line; switches swap `SW1…`/`SW2…` (repeatable ones swap back after 35 tics) | `LineActions`, `Level.Specials`, `SectorMover` |
| Keys | Keyed doors need the key card or skull of that colour; without it the HUD says `You need a blue key to open this.` (yellow, red). Keys don't carry over to the next map | `LineAction.Key`, `Player.Keys` |
| Sectors | Special 9: secret (counts once, `SECRET FOUND`). 5: 10 damage, 7: 5, 4/16: 20, 11: 20 and exit at 10 health, every 32 tics while standing on the floor; the radiation suit blocks it (special 16 still hurts 5/256 of the time). Light effects: 1 random flicker, 2/4/13 fast strobe, 3/12 slow strobe, 8 glow, 17 fire flicker | `Level.TickSectorSpecial`, `Level.StartLightEffect` |
| Weapons | 1 fist/chainsaw, 2 pistol, 3 shotgun, 4 chaingun, 5 rocket launcher, 6 plasma gun, 7 BFG (as a plain big missile). SPACE fires while held; out of ammo switches to the best weapon with ammo. Bullets hit the nearest shootable thing on the 2D aim line (Doom-style auto-aim) unless a wall or closed door is nearer. Pistol and chaingun: the first shot of a burst is exact. Start: fist, pistol, 50 bullets, 100 health | `Weapons.All`, `Level.FireWeapon`, `Level.Hitscan`, `PlayerLoadout` |
| Damage | Green armor (class 1) takes a third, blue (class 2) half, until the armor runs out. 0 health: dead; the view sinks, and use or fire restarts the map with the loadout it began with | `Level.DamagePlayer`, `LevelScene` |
| Monsters | Wake on sight (in front, or within 64 units) or when the player fires a non-fist weapon in a sector the sound reaches (through open two-sided lines, at most one sound-blocking line); ambush-flagged ones only on sight. They walk towards their target in 8 directions, open manual doors in their way, and attack when the dice and range allow; hurt monsters may flinch (pain chance) and turn on whoever hurt them. Known kinds: zombieman 3004, shotgun guy 9, imp 3001, demon 3002, spectre 58, lost soul 3006, cacodemon 3005, Baron of Hell 3003, Cyberdemon 16 (4000 health, radius 40, height 110; `MonsterAttack.Missile`: a volley of three rockets, one per `F` frame of `EFEFEF`, `MonsterInfo.FireFrames`), Spider Mastermind 7 (3000 health, radius 128, height 100; 3-pellet hitscan, four volleys per attack on the `G`/`H` frames of `AGHGH`). The Cyberdemon and the Spider Mastermind are `ThingFlags.NoRadiusDamage`: explosions skip them (`Level.RadiusDamage`). Map things of other numbers are skipped | `MonsterSystem`, `Level.Wake`, `Level.Damage`, `ThingTypes` |
| Boss deaths | When a monster's death animation ends (`DyingSystem` → `Level.OnMonsterDead`) and no other thing of its kind is alive and the player lives: E1M8, Barons of Hell: floors tagged 666 lower to the lowest neighbouring floor (`FloorSpeed`); E2M8, Cyberdemon, and E3M8, Spider Mastermind: the level ends (`Exited`); E4M6, Cyberdemon: doors tagged 666 open fast and stay open; E4M8, Spider Mastermind: floors tagged 666 lower. Nothing on other maps or for Doom II | `BossDeath.Find`, `BossDeath.SectorTag`, `Level.OnMonsterDead` |
| Pickups | Touching an item takes it if it helps (health below 100 for stimpack/medikit, ammo below the maximum, armor below its amount). Ammo from monsters gives half. A backpack doubles the maximum ammo | `PickupSystem`, `Player.Give`, `Weapons.MaxAmmo` |
| Maps | ExMy order; M8 ends the episode, the secret exit leads to M9, M9 returns to M4/M6/M7/M3 by episode (Doom II: MAP15 → 31 → 32 → 16). After the last map in the WAD the intermission shows `EPISODE COMPLETE - thanks for playing!` | `MapNames.Next`, `IntermissionScene` |
| Scenes | `TitleScene` (↑ ↓ pick a map, ENTER/SPACE start with a pistol-start loadout, ESC quit) → `LevelScene` (ESC back to the title; TAB automap, PAGE UP/DOWN zoom) → `IntermissionScene` (ENTER/SPACE/E on, ESC title). No WAD or an unreadable one → `MissingWadScene` (ESC quit) | `DoomGame.OnInitialize` |
| Not saved | No save games, no sound, no mouse, no menus beyond the title | — |
