# BluetoothAudioManager

A Windows app that shows the battery of each AirPod and the case, and connects or disconnects your paired Bluetooth headphones.

![The window with both devices disconnected](docs/images/1-disconnected.png)

![Battery badges in green, yellow and red, with a green charging bolt next to the right pod's badge](docs/images/2-colors-and-charging.png)

![AirPods settings open, showing ear detection and low battery notification](docs/images/3-settings.png)

![The window with only AirPods paired](docs/images/4-one-device.png)

![The message shown when no headphones are paired](docs/images/5-no-devices.png)

## How it works

### Battery levels

The app listens for the Bluetooth LE messages AirPods broadcast, so it doesn't need a driver. Apple doesn't document this format, so a firmware update could break it. It listens all the time while the window is open, or while the AirPods are connected and ear detection is on. Otherwise it listens for 15 seconds every 5 minutes, enough for low battery notifications, so it isn't handling every nearby broadcast in the background.

- Readings come in 10% steps. The badge is green above 20%, yellow from 10% to 20%, and red below 10%.
- A green bolt next to a badge shows that part is charging. AirPods and Jabra headsets report charging. Windows stores only a level for other headphones, so they never show the bolt.
- The case usually reports only with a pod inside and the lid open.
- A level clears after 1 minute without an update, and all levels clear when the AirPods disconnect. Broadcasts are ignored until they reconnect.
- Broadcasts aren't tied to a paired device, so the app shows the strongest signal nearby. It could show someone else's AirPods if yours aren't broadcasting.
- AirPods Max broadcasts aren't read. AirPods Max appear like other headphones, with their own picture, which changes with the app's theme: Space Gray or Silver for the 2020 Lightning model, and Midnight or Starlight for the others. The picture doesn't follow the color of your pair.
- For other headphones, the app reads the level Windows stores, if there is one, using a property Microsoft doesn't document. A device with a level gets a battery badge and a settings button with its own low battery notification. A device without one, like the Marshall Major IV, shows neither.

### Connections

The app lists every paired Bluetooth audio device, connected or not, and updates as soon as Windows reports a change, such as a device being paired, unpaired or renamed, or a USB adapter being plugged in or out. It reads them from what Windows keeps for each pairing, so they're listed even when the app starts with Bluetooth off. Devices keep their place when they connect or disconnect. To reorder them, hover over a device's name and drag the six-dot handle that appears to its left. Only the handle moves a device. The device lifts off the list and follows the pointer, the others slide aside to show where it will land, and it settles into place when you let go. The order is saved, and a device you unpair keeps its place for when you pair it again. A newly paired device goes last. The pencil next to the gear opens the list in edit mode: every paired device in one short list, hidden ones too, each with a six-dot handle to drag it to another place and a switch to show or hide it. Clicking the pencil again goes back to the devices, as the gear does for the settings, and saves the changes. Opening the settings or hiding the window saves them too. A hidden device is only left out of this app's window: it stays paired in Windows, keeps working, and stays hidden if you unpair it and pair it again. If every device is hidden, the window says so and points to the pencil. AirPods are recognized by "AirPods" in their Windows name, so a renamed pair appears as generic headphones with no battery levels. If you've paired more than one set of AirPods, they share one row. AirPods Max are recognized by "AirPods Max" in their name or by their product ID, and get a row of their own. Each row is titled with the device's name in Windows. Every row is the same height, keeping space for a battery badge even on headphones that don't report one. The window shows two devices by default, then scrolls. Drag its top or bottom edge to fit anywhere from one device to all of them, and it remembers that height. With only one device, the window is that device's size. When the window gets taller or shorter by itself, such as when a device is hidden or shown again or the update bar appears, it keeps its place this way: in its default spot in the bottom-right corner, its bottom edge stays against the taskbar and its top moves, and anywhere you've dragged it, its top edge stays where you put it and its bottom moves. Either way it stays on screen. While the list is being edited, the window keeps its size, and fits the devices once editing ends.

The connection state comes from Windows' Bluetooth status for those devices.

The Connect button becomes Disconnect while a device is connected, and the Reconnect icon button next to it disconnects the device and connects it again. The settings button only works while the device is connected, and open settings close when it disconnects.

At the bottom of its card, under its pictures and batteries, each device has a volume slider: Windows' own volume for that device's sound output, the stereo one if it has two, so it follows the keyboard's volume keys and the taskbar, and changing it here changes it there. Windows keeps a volume for each output and uses it whenever that output plays, so a device's volume can be set before making it the system output. The slider goes from 0 to 100% in steps of 2%, the mouse wheel over it moves a step, and the level shows to its right. The speaker button to its left mutes and unmutes, and muting keeps the level. Windows has no volume for a disconnected device, so the app remembers each device's last one in its settings. A disconnected device's slider shows it and still works: a change made then, to the level or muting, is set as soon as Windows adds the device's sound output when it connects, so it doesn't start louder than you chose. Its tooltip says "Set when it connects". A device the app has never seen connected has no level to show, so its slider is greyed out until it connects, and keeps its space so rows don't change height. While a device's settings are open, its slider is hidden and the settings take its place, so the row keeps its height. A headset on a Jabra Link adapter uses the adapter's volume, as that's what Windows plays through.

Jabra headsets that connect through a Jabra Link USB adapter aren't paired with Windows, so the app finds the adapter among the sound outputs instead, and lists it while it's plugged in. With Jabra's kit running, the row shows the headset as connected while it's linked to the adapter, and as disconnected when it's off or out of range. If the kit supports the adapter, the row also gets Connect, Disconnect and Reconnect, which ask the adapter to connect the headset last seen on it. Jabra lists this for the Link 380 and Link 390, so other adapters may not get these buttons. Without the kit, the row has only the system output button, and shows as connected whenever the adapter is plugged in. A Jabra Link 370 shows the Jabra Evolve 65 picture, as that's the headset it comes with. The Evolve 65, Evolve 65 Mono and Evolve2 65 Flex have their own pictures, matched by the name Windows or Jabra's kit shows. Other adapters, such as the Link 380, which comes with several Evolve2 headsets, show the generic picture until the kit names the headset, then switch to that headset's picture, along with the row's title.

The headset's name, battery level and charging come from Jabra's own kit, which needs a partner key. Jabra gives one free to anyone registered on [developer.jabra.com](https://developer.jabra.com/site/global/docs/partner-key.gsp). Add it to the settings file as `"JabraPartnerKey": "your-key"`, then restart the app. Without a key, or for a headset the kit can't read, the row shows the adapter's name and no battery. Charging from a USB cable makes the headset appear a second time, over USB, so the row uses whichever copy reports a level, and keeps the last level if neither does. With a level, the row also gets a settings button for its low battery notification. These buttons ask the Windows Bluetooth audio driver to make the change, wait up to 15 seconds for each step, and show a failure message for a few seconds if it doesn't happen.

### Ear detection

The AirPods settings have a toggle that pauses media when a pod comes out, off by default. Media resumes when the pods that were in are back, but only if the app paused it and the AirPods are the system output. It reads in-ear status from the same broadcasts as the battery levels, so someone else's AirPods nearby could trigger it. 

### Low battery notification

The AirPods settings also have a toggle and a slider, from 10% to 50%, for a Windows notification when the left pod, right pod or case reaches that level. It's off by default and set to 20%. Each part alerts once, then again only after it has charged back above the level, and a part that's charging doesn't alert.
Settings are saved in `%AppData%\BluetoothAudioManager\settings.json`, and device readings are never saved.

### System output

The headphones button to the left of Connect makes that device the system sound output, using its stereo output if it has one. It's highlighted on the device currently in use. It stays greyed out while a device is still connecting, until Windows has its sound output ready. Windows has no public API for this, so the app uses an undocumented interface that an update could change.

### System tray

The app runs from the system tray, where its icon is a Bluetooth symbol in front of a gray speaker. The window and the program file use the same icon, drawn in `Assets/TrayIcon.svg` and `Assets/AppIcon.svg`, which the `.ico` files are made from. Click the tray icon to show or hide the window above the bottom-right of the taskbar. Clicking elsewhere or pressing the window's X hides it, and the app keeps running. Right-click the icon for **Start with the System**, **Check for updates** and the installed version, and **Exit**.

The gear next to the window's X shows the app's settings in place of the devices, and clicking it again goes back. **Theme**, the first setting, switches the window between dark and light, straight away, and is dark by default. It doesn't follow the Windows theme or change the tray icon. **Blue icon when connected**, under it and off by default, turns the tray icon's Bluetooth symbol blue while any headphones are connected: AirPods, other Bluetooth headphones, or a Jabra headset linked to its USB adapter. It goes back to white once the last one disconnects. **Start with the System** there is the same setting as in the tray menu. The installer adds one entry that starts the app hidden in the tray for everyone who signs in to the PC, so it's on for everyone. It's also listed in Task Manager's **Startup apps** tab and in **Settings → Apps → Startup**, and the switch is the same setting as there, for the whole PC: turning it off or on in either place shows in the other. Changing it for the whole PC needs administrator rights, so the app asks the updater service, which only ever changes this app's entry. A build run from Visual Studio has no such entry, so its switch adds or removes one just for the current person. **Remember app position**, off by default, opens the window where you last dragged it by its title bar, even after a restart, instead of in the bottom-right corner above the taskbar. If that spot is no longer on a screen, such as after unplugging a monitor, it opens in the corner. Turning the setting off leaves the window where it is, and it opens in the corner again the next time it's shown. **Check for updates automatically**, in the installed app only, is described under updates below. **Transparency** sets how see-through the window is, from solid to 100% in steps of 5%, and is 25% by default. It never goes further, so the window always stays a frosted panel behind its contents. It applies straight away, also to the card lifted while dragging a device, and is saved with the other settings.

Starting with Windows opens the app hidden in the tray. The setting stores the path of the build you turned it on from, so turn it on again if that build moves. The installed app keeps the same path through updates, and uninstalling it turns the setting off for everyone.

### Install and updates

Install the app by running `BluetoothAudioManager-Setup.exe` from the latest release. It's one file that needs nothing else installed, not even .NET. Windows asks for administrator permission once, as it opens. Its page asks where to install, with `C:\Program Files\BluetoothAudioManager` filled in, or the folder it's already in. Picking a folder with **Browse…** installs into a `BluetoothAudioManager` folder inside it. **Install** then shows its progress page while it copies the app, adds Start menu shortcuts for the app and its uninstaller, adds an entry in **Installed apps**, and sets up the updater. Then it opens the app, without administrator rights. It's installed for everyone on the PC. Running a newer installer over it replaces it. Until releases are signed, and for a while after, as Windows learns to trust a new signature from its downloads, Microsoft Defender SmartScreen may warn that the installer isn't commonly downloaded. In Edge, open the download's **…** menu and choose **Keep**, then click the arrow next to **Delete** and choose **Keep anyway**. When Windows warns as the installer opens, choose **More info**, then **Run anyway**.

The install folder holds `app`, the app itself, `updater`, the updater service, `Uninstall.exe`, the installer without the app inside it, so it's much smaller, and the hidden `.update` folder, where the updater keeps the latest version's installer until that version is installed and the next check finds nothing newer. Only administrators and Windows can change any of it, which the installer makes sure of for a folder other than Program Files too. The installer is its own small app, in `BluetoothAudioManager.Installer`, and carries the app and the updater zipped inside it. A copy built anywhere but the pipeline has nothing inside to install, and says so.

**Updates.** Programs in Program Files can only be changed with administrator rights, so a Windows service, **Bluetooth Audio Manager Updater** in `BluetoothAudioManager.Updater`, does it. It starts with Windows and checks the latest release when it starts and every 4 hours. To change how often, set `CheckEvery`, as hours:minutes:seconds such as `"04:00:00"` and at least 10 seconds, in `C:\ProgramData\BluetoothAudioManager\updater.json`, which it reads before each wait. **Check for updates automatically** in the app's settings turns this checking off or on again, for everyone on the PC, as there's one updater for the whole PC. **Check now**, under it, only asks GitHub whether there's a newer version, like **Check for updates** in the tray menu, and reads **Checking…** meanwhile. If there is one, the line next to it says "Version *x* is available" and the button becomes **Install**, without downloading anything yet. **Install** reads **Installing…** while the new version is downloaded, checked, unpacked and got ready beside the app. Then the line says "Version *x* is ready" and the button becomes **Restart**, which reads **Restarting…** as the app closes and opens again on the new version. If the download fails, the button goes back to **Install**, and if the restart fails, back to **Restart**, and the line says so. A version the updater already got ready by itself shows as **Restart** straight away, and one it's still getting ready shows as **Installing…** when settings are opened. Settings never shows the update bar, as its Updates row does the same; the bar shows on the device list only. A new version is only offered once it's unpacked, so installing it just switches folders. The app asks the updater to save it there as `CheckAutomatically`, and only the installed app may ask. Off, nothing is checked, downloaded or offered by itself, and turning it on checks straight away. **Check for updates** in the tray menu checks straight away, and says if there's nothing new or GitHub can't be reached. If there's a newer version, a notification says so and the tray menu gets **Install *version*** at the top, which downloads it and installs it. The updater downloads a new version's installer, the same `BluetoothAudioManager-Setup.exe`, to the install folder's hidden `.update` folder, and checks it against the SHA-256 checksum GitHub lists for the release file. There's only ever that one file, so each newer download replaces the one before. It writes what it does to `updater.log` beside `updater.json`.

The app asks the updater every minute whether a version is ready. Then a Windows notification offers **Update now** and **Later**, the tray menu gets **Update to *version*** at the top, and the window shows a bar with **Update now**. The bar's **X** dismisses that version: the updater deletes its downloaded and unpacked files, and doesn't download or offer it again until a newer version comes out, which is offered as usual, or you click **Check now** or **Check for updates**, which offers it again, and dismissing applies to everyone on the PC, as there's one updater. Right after each download, the updater has the installer unpack the new app into the hidden `.update` folder in the background. Updating then closes the app, and the updater swaps the app's folder for the unpacked one, putting the old one back if that fails, and opens the app again for you straight away, with the window showing if it was. The installer then replaces the updater itself and records the new version in the background, with the app already open. If the new app isn't unpacked yet, the installer does it all as it goes, which takes a few seconds longer. The app and the updater are precompiled, so they start without compiling themselves first. To see where the time goes or why an update didn't start, `C:\ProgramData\BluetoothAudioManager\updater.log` times each step of an update to the millisecond and notes every request it gets, who sent it and why it refused, and `%LocalAppData%\BluetoothAudioManager\app.log` times the app's own start and notes every question it asks the updater, with the answer or why there was none, on the same clock. A version that fails to install isn't offered again until a newer one comes out. If someone else signed in to the PC has the app open, the update waits until they close it. Only the app restarts: connected headphones stay connected, the sound output stays the same and playing audio carries on, as Windows holds those, not the app. If ear detection has paused media, the update waits until it resumes, so the pause isn't forgotten. An update only installs when someone chooses **Update now**: after **Later**, or once Windows restarts, it stays offered and waits. If it can't reach GitHub, it shows nothing and tries again at the next check. The app only asks for the status, a check, or the install or dismissal of what the updater downloaded and checked itself, and only the installed app can ask for an install, so nothing can use the updater to run its own files with administrator rights. Builds that weren't installed, like one run from the code, never ask.

**Uninstalling.** Uninstall from **Installed apps**, or with **Uninstall Bluetooth Audio Manager** in the Start menu. After Windows asks for permission, its page lists what goes, and **Uninstall** closes the app for everyone and removes:

- the app, the updater service, the downloaded installer, and the settings and log in `C:\ProgramData\BluetoothAudioManager`
- the shortcuts, the entry in Installed apps, the entry that starts it with Windows for everyone, and the app's keys in the registry
- for everyone on the PC, including people who aren't signed in: their settings in `%AppData%\BluetoothAudioManager`, the app's log in `%LocalAppData%\BluetoothAudioManager`, their **Start with the System** choice and any entry from an earlier version, and what Windows keeps for the app's notifications

Bluetooth pairings and the sound output stay, as they belong to Windows. Only the app's own files are removed from the install folder, then the folder if it's empty. The uninstaller runs from a temporary copy, which Windows deletes when it next restarts.

The repository is private, so the updater downloads releases with a read-only GitHub token built in by the pipeline. It's never in the code, and the app doesn't carry it. To set it up:

1. On GitHub, open **Settings**, **Developer settings**, **Personal access tokens**, **Fine-grained tokens**, then **Generate new token**. Give it access to only this repository, with **Contents** set to **Read-only**, and copy it.
2. In this repository, open **Settings**, **Secrets and variables**, **Actions**, then **New repository secret**. Name it `UPDATE_TOKEN` and paste the token.

The Build workflow stops if the secret is missing. Anyone with the installed app could take the token out of the updater and read this repository, though not change it. Before the token expires, make a new one, replace the secret and run Build: installed copies download that update with the old token and get the new one with it. A copy that stays offline until the old token expires has to be installed again by hand.

### Product images

The AirPods pictures in `Assets` come from Apple, the Marshall pictures (`MajorIV.png` and the other Major, Mid, Milton, Monitor, Minor, Mode and Motif files) from Marshall, and the Jabra pictures (`JabraEvolve65.png`, `JabraEvolve65Mono.png` and `JabraEvolve2_65Flex.png`) from Jabra, and the Sony pictures (the `WH`, `WF`, `MDR`, `LinkBuds`, `Inzone`, `ULTWear` and `Sony1000XTheCollexion` files) from Sony's stores, websites and manuals, and those companies own them. The Minor II bud comes from a Marshall retailer's studio photo. The pod, Marshall and Sony images are edited cut-outs, and each right earbud is its left one mirrored. They're here for private use only, so remove them before publishing this repo or sharing the app.

The AirPods pictures are chosen by the product ID Windows stores for the paired AirPods. AirPods 1 and 2, which look the same and share their pictures, AirPods 3, AirPods 4 and AirPods Pro have their own pictures, and all AirPods Pro use the AirPods Pro 1 pictures. Models not recognized yet, such as AirPods 5 and AirPods Pro 3, show the AirPods 4 pictures.

Other headphones get the picture whose entry in `DevicePictures` matches part of their Windows name, such as "MAJOR IV", or a generic headphones placeholder if none does. Names match as whole words, ignoring capitals and dots, and the longest match wins, so "MID ANC" and "MID", or "MONITOR III" and "MONITOR II", each get their own picture. Every Marshall Bluetooth headphone and earbud model has one, and so does every Sony one from 2016 on, such as "WH-1000XM5", "WF-C510", "LinkBuds S" and "INZONE H9 II". Brackets count as spaces, so "WH-H910N (h.ear)" matches "WH-H910N", and the second "LE_" entry some headphones show, such as "LE_WH-1000XM4", matches like the name without "LE_". Earbuds, such as the Marshall Minor, Mode and Motif, are shown like the AirPods: left bud, right bud and case, with one battery badge under the buds if Windows reports a level. To add a device, put its pictures in the brand subfolder under `Assets` and add a line to `BluetoothAudioManager.Core/Helpers/DevicePictures.cs` with that folder name.

## Requirements

- Windows 10 version 2004 or later
- .NET 10 SDK
- A Bluetooth adapter that supports Bluetooth LE

## Run

```bash
dotnet run --project BluetoothAudioManager.App
```

In VS Code, open this folder and press F5. This needs the C# Dev Kit extension, which VS Code recommends when you open the folder.

## Test

```bash
dotnet test
```

## Build on GitHub

The **Build** workflow in `.github/workflows/build.yml` builds the app in Release mode on a GitHub-hosted Windows machine, runs the tests, publishes the app and the updater self-contained so they run without .NET installed, and makes the installer with both inside it. Start it from the repository's **Actions** tab: choose **Build**, then **Run workflow**. Build output is never committed.

Each build that passes gets a version, which the app's files carry, and its commit is tagged with it, such as `v0.0.3`. Leave **Version** empty to add 1 to the last number of the highest version so far, starting at 0.0.1. To change it, enter a version such as `2.0.0` when you start the run, and later builds count up from there. A version can be used only once. A build that fails doesn't use up its version. Builds on your own PC are 1.0.0. `.github/scripts/Get-NextVersion.ps1` works the version out.

Each run is titled with its version in the Actions list, such as **Build 0.0.5**. GitHub sets a run's title as it starts, before anything inside it runs, and it can only read what you type and the repository's variables. So each run that passes saves the following version in the repository variable `NEXT_VERSION`, for the next run's title. GitHub's own token can't change variables, so this needs a second token:

1. On GitHub, create another fine-grained token as for `UPDATE_TOKEN`, with access to only this repository, and with **Variables** set to **Read and write** and nothing else. Don't give `UPDATE_TOKEN` this, as it's built into the updater on every PC.
2. Add it as a repository secret named `VARIABLES_TOKEN`.

The first run after that creates the variable. Without the secret, or once the token expires, releases are still made, and the run only warns that it couldn't save the next version. The next title then shows **(next version)**, or the last version it saved. The version itself always comes from the tags, so only the title can be off.

The installer is signed through [SignPath](https://about.signpath.io/), with a free certificate from the [SignPath Foundation](https://signpath.org/) for open-source projects, so Windows names a publisher instead of "Unknown". [docs/code-signing-policy.md](docs/code-signing-policy.md) says what's signed, who approves it and what the app sends over the network. After the installer is made, the workflow uploads it, SignPath asks for approval on signpath.io, and the run waits up to an hour for it, then checks the signature before tagging and releasing. A run that isn't approved in time fails without using up its version. Signing needs these, from the SignPath project once the Foundation has accepted it:

1. A repository secret named `SIGNPATH_API_TOKEN`: the API token of a SignPath user allowed to submit signing requests for the project.
2. A repository variable named `SIGNPATH_ORGANIZATION_ID`: the SignPath organization's ID.
3. If the project's names in SignPath differ from the defaults, the variables `SIGNPATH_PROJECT_SLUG` (default `BluetoothAudioManager`), `SIGNPATH_SIGNING_POLICY_SLUG` (default `release-signing`) and `SIGNPATH_ARTIFACT_CONFIGURATION_SLUG` (default `setup`). The artifact configuration to paste into SignPath is in `.signpath/artifact-configurations/setup.xml`.

Without the secret, releases are still made, unsigned, and the run warns about it. The repository only allows actions from GitHub and verified creators, so if GitHub refuses `signpath/github-action-submit-signing-request`, add it to the allowed actions in **Settings → Actions → General**.

Each version also gets a release, shown in the **Releases** box on the repository's main page, with the newest marked **Latest**. Its page lists the commits since the previous release. Its one file is `BluetoothAudioManager-Setup.exe`, for installing and for the updater to download, kept until you delete the release. The updater only looks at the latest release, so deleting it makes the one before it the latest.

## License

The code is under the [MIT License](LICENSE). The product pictures in `BluetoothAudioManager.App/Assets` are not: they belong to the companies named under [Product images](#product-images).
