# YARG Mobile (iOS port)

An unofficial iPhone build of YARG for sideloading. Made by Claude Strife - X, then changed for
the Polybar Mini, 120 fps and automatic song import. See `POLYBAR-SETUP.md` for how to use it.

- `.github/workflows/ios-port.yml` builds an unsigned IPA (Actions > "YARG iOS build").
  It needs the repository secrets `UNITY_EMAIL` and `UNITY_PASSWORD` (no license file).
- `build-natives.sh` fetches the BASS iOS frameworks (free for non-commercial
  use, from un4seen.com; never stored here) and builds `yarg_audio.framework`.
- `PatchPInvoke` points the managed BASS and SQLite bindings at the linked
  libraries (`__Internal`), as IL2CPP on iOS requires.
- `Assets/Editor/IosPort` exports the Xcode project, embeds the frameworks and
  turns on the Files-app song folder.

Not on iOS: VLC video playback (Unity's VideoPlayer is used instead), Discord status, USB lighting.
Songs: the app makes Files > On My iPhone > YARG > Songs and adds it as a song
folder automatically. Copy song folders or .sng files there (from iCloud Drive, a USB
drive, AirDrop...). They are scanned when the app starts or is returned to.

Menus are padded clear of the Dynamic Island and rounded corners (the game itself still
fills the screen). Settings > Graphics > Menu Size (100-140%, default 110%) makes menu
text and buttons bigger. In Profiles > Bindings, each controller type lists the devices
the phone detects, and the list opens on a type that is actually connected.

Touch: lists (the music library, profiles, history...) scroll by dragging and keep going
when flicked. In the music library the first tap on a song selects it (details and
preview) and a tap on the selected song plays it. Menu buttons press when the finger
lifts, so dragging across them never presses one. Main menu and game mode entries are
full-width cards.

Playing without a controller: on-screen pads (`Assets/Script/Input/Touch/TouchGuitarOverlay.cs`)
appear during gameplay as a virtual gamepad — five frets bottom-left, strum up/down
bottom-right, star power above the strum. A pause button near the top right works at any time during a
song (also with only a bot playing). The "PADS" pill (top centre) shows or
hides them anywhere. Make a five-fret guitar profile once, bind it to the on-screen
gamepad ("Default Gamepad as 5F Guitar" works as-is), then tap a pad to connect it.
Controllers: Bluetooth gamepads iOS recognises (Xbox, PlayStation, Switch Pro, MFi) work,
including a CRKD neck (binding mode "CRKD Guitar (Mode 1)"). Guitars that present as a
keyboard over Bluetooth or USB (e.g. Santroller in keyboard mode) are turned into a five-fret
guitar by `ios-port/Native/YargKeyboard.m` and `Assets/Script/Input/Polybar`. Wired XInput (Xbox 360-style) devices are generally not recognised by iOS; test before relying on one.

Build: Actions > "YARG iOS build" > Run workflow. The IPA is the run's `YARG-iPhone-ipa-buildN` artifact.

Wi-Fi Remote: Settings > Graphics > Wi-Fi Remote turns on a small web server
(`Assets/Script/Persistent/IosRemote.cs`, port 8080). A toast shows the address, for example
http://192.168.1.20:8080. From a browser on the same Wi-Fi you can browse, upload (drag in
song folders), download and delete files in the app's folder, follow the log live and take
screenshots. It is off by default; turn it off when done (anyone on the network can use it
while it is on).
