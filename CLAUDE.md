# Bluetooth Audio Manager

A Windows tray app (C#, WPF, .NET 10) for Bluetooth headphones: battery levels, connecting, the system output, volume, AirPods ear detection and Jabra headsets. Projects: App, Core, Installer, Shared, Tests and Updater, in `BluetoothAudioManager.slnx`, plus tools under `tools/`.

## Code style

### Layout
- One class, record, enum or interface per file, named after it.
- Files go in folders by kind: `Models`, `Services`, `Helpers`, `Enums`, `Interfaces`, `Interop`, `Views`, `Extensions`, `Parsers`, `Workers`.
- Use file-scoped namespaces that match the folder, such as `namespace BluetoothAudioManager.Core.Services;`.
- Members go in this order: constants, static fields, fields, constructor, public members, then private ones. `Dispose` comes last.
- Indent with 4 spaces. Braces go on lines of their own (Allman style).
- Nullable reference types and implicit usings are on. Put `System.*` usings first, then the project's own, then aliases.

### Naming
- PascalCase for types, methods, properties, events, constants and static readonly fields.
- `_camelCase` for private instance fields.
- `Async` at the end of every method that returns a `Task`.
- XAML event handlers are named `Element_Event`, such as `CheckNowButton_Click`.

### var
- Use `var` for every local the compiler can infer, including `foreach`, `for` and `using` variables. Write `var point = new Point(1, 2);`, not `Point point = new(1, 2);`.
- Write one declaration per line. Give a literal the right type rather than naming the type: `var score = 200.0;`.
- Write the type only where `var` can't express it:
  - The local starts as `null`: `string? path = null;`
  - The local has no value yet: `bool switched;`
  - The local is set from a collection expression: `List<string> removed = [];`
  - A ternary picks between two different types: `IAudioDeviceConnection connection = isUsb ? new A() : new B();`
  - The number type matters: `for (uint i = 0; i < count; i++)`
  - `dynamic`
  - A `foreach` over a non-generic collection that needs a cast: `foreach (UIElement row in panel.Children)`
- In `out` arguments, write `out var x`.

### if, else and loops
- Never put the body on the same line as the condition. Write neither `if (x) return;` nor `if (x) { y(); }`.
- A body of one statement on one line has no braces and goes on the next line:
  ```csharp
  if (!_checking)
      CheckNowButton.Content = "Check now";
  ```
- A body longer than one line keeps braces, each on its own line. This includes bodies with a comment and a single statement that wraps onto more lines.
- The exception is a one-line body that declares a variable (`var x = ...;`): it needs braces, as C# requires them.
- Ternaries (`a ? b : c`) are fine and used widely.

### async
- Never use `async void`, including async lambdas on events (`x.Click += async (_, _) => ...`).
- Write the work as `async Task XAsync()`. Wherever it has to start without waiting (a XAML handler, a timer tick, an `Action` callback), call `XAsync().Forget()` from a plain method or lambda:
  ```csharp
  private void CheckNowButton_Click(object sender, RoutedEventArgs e) => CheckNowAsync().Forget();
  ```
- `Forget()` is in `BluetoothAudioManager.Shared/Extensions/TaskExtensions.cs`. It raises a failure again where the task started, so nothing fails silently.

### Other conventions
- Use expression-bodied members (`=>`) for one-line methods and properties.
- Write `is null` and `is not null`, and use patterns (`is { } value`, `is { State: UpdateState.Ready }`).
- Use collection expressions (`[]`, `[a, b]`) where the type is already given, such as in fields, arguments and return values.
- Every public member gets a `<summary>` doc comment.
- Comments explain why, in plain language, not what the next line does.
- `catch (Exception)` with no handling needs a comment saying why the failure is fine.

### NuGet packages
- Versions live only in `Directory.Packages.props` (Central Package Management, with transitive pinning). Projects name a package without a version: `<PackageReference Include="xunit" />`.
- To add or update a package, change its `PackageVersion` there. To pin a package that only comes in through another one, add it there too.
- `Directory.Build.props` turns on NuGet Audit for every package, including ones that come in through other packages. A known vulnerability of any severity fails the build (NU1901–NU1904). Being offline (NU1900) stays a warning.
- Each project has a `packages.lock.json` with the exact version and content hash of every package it gets. A local restore updates it, and it's committed with the change that caused it. GitHub Actions restores in locked mode, so the build fails if a lock file is missing or out of date.
- `global.json` pins the exact .NET SDK (no roll-forward), and CI installs that same one. The SDK chooses the version of packages it adds by itself, such as `Microsoft.NET.ILLink.Tasks` for the single-file installer, so a different SDK would change the lock files. To move to a newer SDK, change `global.json`, restore locally and commit the updated lock files.

### UI
- Header buttons use the `CaptionButton` style, 46 × 32.
- The Settings page has no descriptions under its settings. Don't add them back.
- User-facing text is plain language. Refer to people as they/them.

## Working on this project

- **Design changes go to the draft first:** https://claude.ai/artifact/4VwCC2omZBSoLuQ1LtCNYc. They reach the app only after the user says "Yes, add to app". If a change reaches the app first, bring the draft back in line.
- **Keeping the draft tidy:**
  - Once the user picks one of several design options, delete the others from the draft.
  - A new setting goes into the existing Settings picture, never a new section or settings mockup of its own.
  - The draft is ordered: the app's basic functionality, then settings, then icons, then device support.
- **The user builds, runs and tests the app.** Don't do it yourself, and say when changes are unbuilt.
- **The user commits and pushes.** Don't offer to.
- **No Claude attribution** in commits or PRs: no `Co-Authored-By: Claude`, no "Generated with Claude Code".
- **Secrets:**
  - The Jabra partner key lives only in `%AppData%\BluetoothAudioManager\settings.json` (`JabraPartnerKey`), never in code or the repository.
  - Tokens never go in the repository or the chat.
  - `UPDATE_TOKEN` stays read-only, and `VARIABLES_TOKEN` is only for CI.
- **Logs** for checking updates and startup, with matching clocks so they can be read side by side:
  - `C:\ProgramData\BluetoothAudioManager\updater.log`: every request the updater gets (but the regular status question), who sent it, its answer and how long it took, and why it refused to install.
  - `%LocalAppData%\BluetoothAudioManager\app.log`, then `app.old.log`: startup timing, who runs the app, and every question it asks the updater with the answer, or why there was none.
- Log through `AppLog` in the app and `UpdaterLog` in the updater. Logging must never throw.
- **Size on disk:**
  - The updater is published trimmed, so it can't use reflection: JSON goes through a source-generated `JsonSerializerContext`, such as `UpdaterSettingsJson`. Check its publish for trim warnings (IL2xxx).
  - `Uninstall.exe` is the installer published without `AppPackage`, carried in the package. A copy of the full installer would add 200 MB.
  - Only English satellite resources ship (`SatelliteResourceLanguages` in `Directory.Build.props`), and `Microsoft.Windows.SDK.NET.dll` isn't precompiled.
